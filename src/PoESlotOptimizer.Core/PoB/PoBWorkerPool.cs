using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.PoB;

/// <summary>
/// Thread-safe pool of persistent in-process Path of Building Community LuaJIT workers.
/// Each worker owns a dedicated background Thread managed by DynamicCpuScheduler
/// (ThreadPriority.Lowest + Core 0-1 affinity exclusion always; Windows EcoQoS + throttled concurrency
/// when another foreground app like a game or video editor is active) so the solver never starves the system or UI.
/// </summary>
public sealed class PoBWorkerPool : IDisposable
{
    private sealed class DedicatedWorker : IDisposable
    {
        private sealed record WorkItem(string Json, TaskCompletionSource<string> Tcs, CancellationToken Ct, bool BypassThrottle);

        private readonly int _index;
        private readonly DynamicCpuScheduler _scheduler;
        private readonly BlockingCollection<WorkItem> _queue = new(boundedCapacity: 2);
        private readonly Thread _thread;
        private readonly TaskCompletionSource<bool> _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DedicatedWorker(int index, string initScript, DynamicCpuScheduler scheduler, SemaphoreSlim? initGate = null, CancellationToken initCt = default)
        {
            _index = index;
            _scheduler = scheduler;
            _thread = new Thread(() => RunLoop(initScript, initGate, initCt))
            {
                IsBackground = true,
                Name = $"PoBWorker-{index}",
                Priority = ThreadPriority.Lowest
            };
            _thread.Start();
        }

        public Task WaitReadyAsync(CancellationToken ct) => _readyTcs.Task.WaitAsync(ct);

        public Task<string> ExecuteAsync(string jsonRequest, CancellationToken ct, bool bypassThrottle = false)
        {
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add(new WorkItem(jsonRequest, tcs, ct, bypassThrottle), ct);
            return tcs.Task;
        }

        private void RunLoop(string initScript, SemaphoreSlim? initGate, CancellationToken initCt)
        {
            LuaJitVm? vm = null;
            ThreadPriority lastPriority = ThreadPriority.Lowest;
            bool lastEco = false;
            try
            {
                _scheduler.ApplyWorkerAffinityToCurrentThread();
                _scheduler.ApplyToCurrentThread(ref lastPriority, ref lastEco);

                // Stagger LuaJIT VM boot so startup never spikes all cores, L3 cache, and disk I/O simultaneously
                bool acquiredInitGate = false;
                try
                {
                    if (initGate is not null)
                    {
                        initGate.Wait(initCt);
                        acquiredInitGate = true;
                    }
                    vm = new LuaJitVm();
                    vm.DoString(initScript, $"pob_bridge_{_index}");
                }
                finally
                {
                    if (acquiredInitGate)
                    {
                        try { initGate!.Release(); } catch (ObjectDisposedException) { }
                    }
                }

                _readyTcs.TrySetResult(true);

                foreach (var item in _queue.GetConsumingEnumerable())
                {
                    if (item.Ct.IsCancellationRequested)
                    {
                        item.Tcs.TrySetCanceled(item.Ct);
                        continue;
                    }
                    try
                    {
                        using var slotLease = item.BypassThrottle
                            ? null
                            : _scheduler.AcquireExecutionSlot(item.Ct);

                        if (item.Ct.IsCancellationRequested)
                        {
                            item.Tcs.TrySetCanceled(item.Ct);
                            continue;
                        }

                        _scheduler.ApplyToCurrentThread(ref lastPriority, ref lastEco);
                        string result = vm.CallGlobalString("pob_dispatch", item.Json);
                        item.Tcs.TrySetResult(result);
                    }
                    catch (OperationCanceledException oce)
                    {
                        item.Tcs.TrySetCanceled(oce.CancellationToken);
                    }
                    catch (Exception ex)
                    {
                        item.Tcs.TrySetException(ex);
                    }
                }
            }
            catch (Exception ex)
            {
                _readyTcs.TrySetException(ex);
            }
            finally
            {
                vm?.Dispose();
            }
        }

        public void Dispose()
        {
            try { _queue.CompleteAdding(); } catch { }
            try { _thread.Join(1500); } catch { }
            try { _queue.Dispose(); } catch { }
        }
    }

    private readonly Channel<DedicatedWorker> _pool;
    private readonly List<DedicatedWorker> _allWorkers = new();
    private readonly object _workersLock = new();
    private readonly SemaphoreSlim _broadcastLock = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly string _pobSrcDir;
    private readonly string _pobRuntimeDir;
    private readonly string _bridgeLuaPath;
    private Task _backgroundWarmupTask = Task.CompletedTask;
    private int _readyWorkerCount;
    private bool _disposed;

    private static readonly HttpClient SharedPobbinHttp = new(new SocketsHttpHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    static PoBWorkerPool()
    {
        SharedPobbinHttp.DefaultRequestHeaders.UserAgent.ParseAdd("PoEDrafter/0.36.0");
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public int WorkerCount { get; }
    public int ReadyWorkerCount => Volatile.Read(ref _readyWorkerCount);
    public Task BackgroundWarmupTask => _backgroundWarmupTask;
    public event Action<int, int>? WorkerWarmupProgressed;
    public DynamicCpuScheduler CpuScheduler { get; }
    public string CatalogCacheKey { get; }

    private PoBWorkerPool(string pobSrcDir, string pobRuntimeDir, string bridgeLuaPath, int workerCount, PerformanceProfile profile)
    {
        _pobSrcDir = Path.GetFullPath(pobSrcDir);
        _pobRuntimeDir = Path.GetFullPath(pobRuntimeDir);
        _bridgeLuaPath = Path.GetFullPath(bridgeLuaPath);
        WorkerCount = Math.Max(1, workerCount);
        CpuScheduler = new DynamicCpuScheduler(WorkerCount, profile: profile);
        _pool = Channel.CreateBounded<DedicatedWorker>(WorkerCount);
        CatalogCacheKey = ComputeCatalogCacheKey(_pobSrcDir, _bridgeLuaPath);
    }

    private static string ComputeCatalogCacheKey(string pobSrcDir, string bridgeLuaPath)
    {
        try
        {
            var bInfo = new FileInfo(bridgeLuaPath);
            var hInfo = new FileInfo(Path.Combine(pobSrcDir, "HeadlessWrapper.lua"));
            var dInfo = new FileInfo(Path.Combine(pobSrcDir, "Data", "Gems.lua"));
            string sig = $"{Economy.EvalCacheRepository.PhysicsSchemaVersion}|{bInfo.Length}:{bInfo.LastWriteTimeUtc.Ticks}|{hInfo.Length}:{hInfo.LastWriteTimeUtc.Ticks}|{(dInfo.Exists ? dInfo.Length : 0)}";
            byte[] hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sig));
            return Convert.ToHexString(hash, 0, 12);
        }
        catch
        {
            return Economy.EvalCacheRepository.PhysicsSchemaVersion;
        }
    }

    /// <summary>
    /// Locates PoB's src/ and runtime/ directories either bundled next to the executable
    /// or inside the development repository.
    /// </summary>
    public static (string SrcDir, string RuntimeDir, string BridgePath) ResolvePoBPaths(string? customPoBRoot = null)
    {
        string baseDir = AppContext.BaseDirectory;
        var candidateRoots = new List<string>();
        if (!string.IsNullOrWhiteSpace(customPoBRoot))
            candidateRoots.Add(customPoBRoot);

        // 1. Bundled next to the packaged .exe
        candidateRoots.Add(Path.Combine(baseDir, "pob"));
        // 2. Development repo relative paths (walking up from bin/Debug/net8.0)
        string? dir = baseDir;
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            candidateRoots.Add(Path.Combine(dir, "data", "pob-repo"));
            candidateRoots.Add(Path.Combine(dir, "pob"));
            dir = Directory.GetParent(dir)?.FullName;
        }

        string? foundSrc = null;
        string? foundRuntime = null;
        foreach (var root in candidateRoots)
        {
            string s = Path.Combine(root, "src");
            string r = Path.Combine(root, "runtime");
            if (File.Exists(Path.Combine(s, "HeadlessWrapper.lua")) && File.Exists(Path.Combine(r, "lua51.dll")))
            {
                foundSrc = s;
                foundRuntime = r;
                break;
            }
        }

        if (foundSrc is null || foundRuntime is null)
            throw new DirectoryNotFoundException(
                "Could not locate Path of Building src/HeadlessWrapper.lua and runtime/lua51.dll. Checked: "
                + string.Join("; ", candidateRoots.Distinct()));

        // Locate pob_bridge.lua
        string[] bridgeCandidates =
        [
            Path.Combine(baseDir, "PoB", "pob_bridge.lua"),
            Path.Combine(baseDir, "pob_bridge.lua"),
            Path.Combine(Directory.GetParent(foundSrc)!.Parent!.Parent!.FullName, "src", "PoESlotOptimizer.Core", "PoB", "pob_bridge.lua")
        ];

        string? foundBridge = bridgeCandidates.FirstOrDefault(File.Exists);
        if (foundBridge is null)
            throw new FileNotFoundException("Could not locate pob_bridge.lua. Checked: " + string.Join("; ", bridgeCandidates));

        return (foundSrc, foundRuntime, foundBridge);
    }

    public static async Task<PoBWorkerPool> CreateAsync(
        int workerCount = 4,
        string? customPoBRoot = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        bool waitForAllWorkers = false,
        PerformanceProfile profile = PerformanceProfile.Auto)
    {
        var (srcDir, runtimeDir, bridgePath) = ResolvePoBPaths(customPoBRoot);
        var pool = new PoBWorkerPool(srcDir, runtimeDir, bridgePath, workerCount, profile);
        await pool.InitializeAsync(progress, waitForAllWorkers, ct);
        return pool;
    }

    private async Task InitializeAsync(IProgress<string>? progress, bool waitForAllWorkers, CancellationToken ct)
    {
        LuaJitVm.ConfigureRuntimeDirectory(_pobRuntimeDir);
        Environment.CurrentDirectory = _pobSrcDir;

        string bridgeCode = await File.ReadAllTextAsync(_bridgeLuaPath, ct);
        string srcLua = _pobSrcDir.Replace("\\", "/");
        string rtLua = _pobRuntimeDir.Replace("\\", "/");
        string initScript = $"POB_SRC_DIR = \"{srcLua}\"\nPOB_RUNTIME_DIR = \"{rtLua}\"\n" + bridgeCode;

        progress?.Report("Starting Path of Building engine...");

        // Staged startup: boot Worker 0 immediately (~5s) so the UI becomes interactive right away,
        // while remaining workers warm quietly in the background and join the channel as each completes.
        var firstWorker = new DedicatedWorker(0, initScript, CpuScheduler, initGate: null, _disposeCts.Token);
        lock (_workersLock) { _allWorkers.Add(firstWorker); }
        await firstWorker.WaitReadyAsync(ct);

        Interlocked.Exchange(ref _readyWorkerCount, 1);
        await _pool.Writer.WriteAsync(firstWorker, ct);
        WorkerWarmupProgressed?.Invoke(1, WorkerCount);

        if (WorkerCount > 1)
        {
            _backgroundWarmupTask = Task.Run(async () =>
            {
                int maxConcurrentBoots = Math.Max(2, (WorkerCount - 1) / 2);
                using var initGate = new SemaphoreSlim(maxConcurrentBoots, maxConcurrentBoots);
                var bgTasks = new List<Task>(WorkerCount - 1);

                for (int idx = 1; idx < WorkerCount; idx++)
                {
                    if (_disposeCts.IsCancellationRequested) break;
                    var w = new DedicatedWorker(idx, initScript, CpuScheduler, initGate, _disposeCts.Token);
                    lock (_workersLock) { _allWorkers.Add(w); }
                    bgTasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            await w.WaitReadyAsync(_disposeCts.Token);
                            if (_disposeCts.IsCancellationRequested) return;
                            int ready = Interlocked.Increment(ref _readyWorkerCount);
                            await _pool.Writer.WriteAsync(w, _disposeCts.Token);
                            WorkerWarmupProgressed?.Invoke(ready, WorkerCount);
                        }
                        catch (OperationCanceledException) { }
                        catch { /* Background worker boot failure does not break primary worker */ }
                    }));
                }

                await Task.WhenAll(bgTasks);
            });

            if (waitForAllWorkers)
                await _backgroundWarmupTask.WaitAsync(ct);
        }

        progress?.Report(ReadyWorkerCount >= WorkerCount
            ? $"Path of Building ready ({WorkerCount} workers)"
            : $"Path of Building ready (warming {ReadyWorkerCount}/{WorkerCount} workers)");
    }

    private async Task<string> DispatchRawAsync(string jsonRequest, CancellationToken ct)
    {
        var worker = await _pool.Reader.ReadAsync(ct);
        try
        {
            return await worker.ExecuteAsync(jsonRequest, ct);
        }
        finally
        {
            await _pool.Writer.WriteAsync(worker, CancellationToken.None);
        }
    }

    public async Task<PoBCatalog> LoadCatalogAsync(CancellationToken ct = default)
    {
        string json = await DispatchRawAsync("{\"Cmd\":\"catalog\"}", ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var okProp) && okProp.ValueKind == JsonValueKind.False)
        {
            string err = root.TryGetProperty("Error", out var errProp) ? errProp.GetString() ?? "Unknown Lua error" : "Unknown Lua error";
            throw new InvalidOperationException($"PoB catalog load failed: {err}");
        }

        var catalog = new PoBCatalog
        {
            PoBVersion = root.TryGetProperty("PoBVersion", out var v) ? v.GetString() ?? "PoB Community" : "PoB Community",
            LoadedAtUtc = DateTime.UtcNow
        };

        if (root.TryGetProperty("ActiveSkills", out var skillsEl))
        {
            foreach (var el in skillsEl.EnumerateArray())
            {
                var s = JsonSerializer.Deserialize<ActiveSkillInfo>(el.GetRawText(), JsonOpts);
                if (s is not null) catalog.ActiveSkills.Add(s);
            }
        }

        if (root.TryGetProperty("SupportGems", out var supEl))
        {
            foreach (var el in supEl.EnumerateArray())
            {
                var sup = JsonSerializer.Deserialize<SupportGemInfo>(el.GetRawText(), JsonOpts);
                if (sup is not null) catalog.SupportGems.Add(sup);
            }
        }

        if (root.TryGetProperty("Uniques", out var uEl))
        {
            foreach (var el in uEl.EnumerateArray())
            {
                string slotStr = el.TryGetProperty("SlotName", out var sn) ? sn.GetString() ?? "" : "";
                var slot = GearSlotExtensions.FromPoBSlotName(slotStr);
                if (slot is null) continue;

                var u = new UniqueItemInfo
                {
                    Name = el.GetProperty("Name").GetString() ?? "",
                    BaseType = el.GetProperty("BaseType").GetString() ?? "",
                    ItemClass = el.GetProperty("ItemClass").GetString() ?? "",
                    Slot = slot.Value,
                    IsTwoHanded = el.TryGetProperty("IsTwoHanded", out var th) && th.GetBoolean(),
                    ReqStr = (int)GetDouble(el, "ReqStr"),
                    ReqDex = (int)GetDouble(el, "ReqDex"),
                    ReqInt = (int)GetDouble(el, "ReqInt"),
                    RawText = el.GetProperty("RawText").GetString() ?? "",
                    ModLines = el.TryGetProperty("ModLines", out var ml) && ml.ValueKind == JsonValueKind.Array
                        ? ml.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                        : new List<string>(),
                    SynergyTags = el.TryGetProperty("SynergyTags", out var st) && st.ValueKind == JsonValueKind.Array
                        ? st.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                        : new List<string>()
                };
                catalog.Uniques.Add(u);
            }
        }

        if (root.TryGetProperty("AllGemNames", out var agArr) && agArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in agArr.EnumerateArray())
            {
                var gn = el.GetString();
                if (!string.IsNullOrWhiteSpace(gn)) catalog.AllGemNames.Add(gn);
            }
        }

        catalog.ActiveSkills = catalog.ActiveSkills.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        catalog.SupportGems = catalog.SupportGems.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        catalog.Uniques = catalog.Uniques.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return catalog;
    }

    public async Task<List<string>> GetCompatibleSupportsAsync(
        string skillGemName,
        string weaponBaseCategory,
        bool useTwoHandBaseline,
        Dictionary<string, string>? equippedUniqueRawBySlot = null,
        BaselineConfig? baseline = null,
        CancellationToken ct = default)
    {
        var payload = new
        {
            Cmd = "compat_supports",
            SkillGemName = skillGemName,
            WeaponBaseCategory = weaponBaseCategory,
            UseTwoHandBaseline = useTwoHandBaseline,
            EquippedUniqueRawBySlot = equippedUniqueRawBySlot ?? new Dictionary<string, string>(),
            Baseline = baseline ?? new BaselineConfig()
        };

        string raw = await DispatchRawAsync(JsonSerializer.Serialize(payload), ct);
        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.TryGetProperty("Success", out var okProp) && okProp.ValueKind == JsonValueKind.False)
        {
            string err = doc.RootElement.TryGetProperty("Error", out var errProp) ? errProp.GetString() ?? "Unknown" : "Unknown";
            throw new InvalidOperationException($"compat_supports failed: {err}");
        }
        var list = new List<string>();
        if (doc.RootElement.TryGetProperty("Supports", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                var name = el.GetString();
                if (!string.IsNullOrWhiteSpace(name)) list.Add(name);
            }
        }
        return list;
    }

    private static PoBEvalResult ParseEvalResult(JsonElement root)
    {
        var res = new PoBEvalResult
        {
            Success = root.TryGetProperty("Success", out var ok) && ok.GetBoolean(),
            Error = root.TryGetProperty("Error", out var er) ? er.GetString() : null,
            CombinedDps = GetDouble(root, "CombinedDps"),
            TotalDps = GetDouble(root, "TotalDps"),
            FullDps = GetDouble(root, "FullDps"),
            AverageDamage = GetDouble(root, "AverageDamage"),
            Speed = GetDouble(root, "Speed"),
            CritChance = GetDouble(root, "CritChance"),
            CritMultiplier = GetDouble(root, "CritMultiplier"),
            HitChance = GetDouble(root, "HitChance"),
            Life = GetDouble(root, "Life"),
            LifeUnreserved = GetDouble(root, "LifeUnreserved"),
            EnergyShield = GetDouble(root, "EnergyShield"),
            Ward = GetDouble(root, "Ward"),
            FireResist = GetDouble(root, "FireResist"),
            ColdResist = GetDouble(root, "ColdResist"),
            LightningResist = GetDouble(root, "LightningResist"),
            ChaosResist = GetDouble(root, "ChaosResist"),
            EffectiveHealthPool = GetDouble(root, "EffectiveHealthPool"),
            PhysMaxHit = GetDouble(root, "PhysMaxHit"),
            EleMaxHit = GetDouble(root, "EleMaxHit"),
            ChaosMaxHit = GetDouble(root, "ChaosMaxHit"),
            SpellSuppressChance = GetDouble(root, "SpellSuppressChance"),
            ManaCost = GetDouble(root, "ManaCost"),
            LifeCost = GetDouble(root, "LifeCost"),
            EsCost = GetDouble(root, "EsCost"),
            EsRecovery = GetDouble(root, "EsRecovery"),
            ManaUnreserved = GetDouble(root, "ManaUnreserved"),
            NetManaRegen = GetDouble(root, "NetManaRegen"),
            ManaLeechGainRate = GetDouble(root, "ManaLeechGainRate"),
            LifeRegenRecovery = GetDouble(root, "LifeRegenRecovery"),
            NetLifeRegen = GetDouble(root, "NetLifeRegen"),
            LifeLeechGainRate = GetDouble(root, "LifeLeechGainRate"),
            NetEsRegen = GetDouble(root, "NetEsRegen"),
            EsLeechGainRate = GetDouble(root, "EsLeechGainRate"),
            EsRecharge = GetDouble(root, "EsRecharge"),
            BlockChance = GetDouble(root, "BlockChance"),
            SpellBlockChance = GetDouble(root, "SpellBlockChance"),
            LifeOnBlock = GetDouble(root, "LifeOnBlock"),
            EsOnBlock = GetDouble(root, "EsOnBlock"),
            LifeRecoup = GetDouble(root, "LifeRecoup"),
            EsRecoup = GetDouble(root, "EsRecoup"),
            MovementSpeedMod = GetDouble(root, "MovementSpeedMod") > 0.05 ? GetDouble(root, "MovementSpeedMod") : 1.0,
            ActiveBrandLimit = GetDouble(root, "ActiveBrandLimit"),
            BrandAttachmentRange = GetDouble(root, "BrandAttachmentRange"),
            Str = GetDouble(root, "Str"),
            Dex = GetDouble(root, "Dex"),
            Int = GetDouble(root, "Int"),
            ReqStr = GetDouble(root, "ReqStr"),
            ReqDex = GetDouble(root, "ReqDex"),
            ReqInt = GetDouble(root, "ReqInt"),
            AreaOfEffectRadius = GetDouble(root, "AreaOfEffectRadius"),
            ProjectileCount = GetDouble(root, "ProjectileCount"),
            ChainCount = GetDouble(root, "ChainCount"),
            PierceCount = GetDouble(root, "PierceCount"),
            ForkCount = GetDouble(root, "ForkCount"),
            SplitCount = GetDouble(root, "SplitCount"),
            StrikeTargets = GetDouble(root, "StrikeTargets"),
            SkillCooldown = GetDouble(root, "SkillCooldown"),
            TriggerRate = GetDouble(root, "TriggerRate"),
            GuardUptimePct = GetDouble(root, "GuardUptimePct"),
            ActiveTotemLimit = GetDouble(root, "ActiveTotemLimit"),
            ActiveTrapLimit = GetDouble(root, "ActiveTrapLimit"),
            ActiveMineLimit = GetDouble(root, "ActiveMineLimit"),
            ActiveMinionLimit = GetDouble(root, "ActiveMinionLimit"),
            MinionCombinedDps = GetDouble(root, "MinionCombinedDps"),
            FreezeAvoidChance = GetDouble(root, "FreezeAvoidChance"),
            ShockAvoidChance = GetDouble(root, "ShockAvoidChance"),
            IgniteAvoidChance = GetDouble(root, "IgniteAvoidChance"),
            ChillAvoidChance = GetDouble(root, "ChillAvoidChance"),
            StunAvoidChance = GetDouble(root, "StunAvoidChance"),
            CorruptedBloodImmune = root.TryGetProperty("CorruptedBloodImmune", out var cb) && cb.ValueKind == JsonValueKind.True,
            BleedAvoidChance = GetDouble(root, "BleedAvoidChance"),
            PoisonAvoidChance = GetDouble(root, "PoisonAvoidChance")
        };

        if (root.TryGetProperty("AuraGemLevels", out var agl) && agl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in agl.EnumerateObject())
                if (prop.Value.TryGetInt32(out int lv))
                    res.AuraGemLevels[prop.Name] = lv;
        }

        if (root.TryGetProperty("ValidSupportNames", out var vs) && vs.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in vs.EnumerateArray())
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) res.ValidSupportNames.Add(s);
            }
        }

        if (root.TryGetProperty("SkillDpsBreakdown", out var sdb) && sdb.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in sdb.EnumerateArray())
            {
                res.SkillDpsBreakdown.Add(new SkillDpsEntry
                {
                    Name = el.TryGetProperty("Name", out var nm) ? nm.GetString() ?? "" : "",
                    Dps = GetDouble(el, "Dps"),
                    Count = Math.Max(1, (int)GetDouble(el, "Count")),
                    Trigger = el.TryGetProperty("Trigger", out var tr) ? tr.GetString() ?? "" : ""
                });
            }
        }

        if (root.TryGetProperty("ExportXml", out var xmlProp) && xmlProp.ValueKind == JsonValueKind.String)
        {
            string? xml = xmlProp.GetString();
            if (!string.IsNullOrWhiteSpace(xml))
                res.PoBExportCode = EncodePoBImportCode(xml);
        }

        return res;
    }

    public async Task<PoBEvalResult> EvaluateAsync(PoBEvalRequest request, CancellationToken ct = default)
    {
        var payload = new
        {
            Cmd = "eval",
            request.SkillGemName,
            request.GrantedByUniqueName,
            request.GrantedSkillId,
            request.GrantedSkillLevel,
            request.SupportGemNames,
            request.MainSkillSlot,
            request.SecondaryGroups,
            request.UseFullDps,
            request.MainSkillStageCount,
            request.MainSkillCount,
            request.MainActiveSkillIndex,
            request.EquippedUniqueRawBySlot,
            request.WeaponBaseCategory,
            request.UseTwoHandBaseline,
            request.OffhandMode,
            request.IncludeExportCode,
            request.SolvedTree,
            request.Baseline
        };

        string raw = await DispatchRawAsync(JsonSerializer.Serialize(payload), ct);
        using var doc = JsonDocument.Parse(raw);
        return ParseEvalResult(doc.RootElement);
    }

    /// <summary>
    /// Generates an authentic Path of Building import code (zlib + base64url) for any evaluated build.
    /// </summary>
    public async Task<string> ExportBuildToPoBCodeAsync(EvaluatedBuild build, BaselineConfig baseline, CancellationToken ct = default)
    {
        var req = new PoBEvalRequest
        {
            SkillGemName = build.SkillName,
            GrantedByUniqueName = build.GrantedByUniqueName,
            GrantedSkillId = build.GrantedSkillId,
            GrantedSkillLevel = build.GrantedSkillLevel,
            SupportGemNames = build.SupportGemNames.ToList(),
            MainSkillSlot = string.IsNullOrWhiteSpace(build.MainSkillSlot) ? "Body Armour" : build.MainSkillSlot,
            SecondaryGroups = build.SecondaryGroups.ToList(),
            UseFullDps = build.SecondaryGroups.Count > 0 || build.SkillGroups.Count > 1,
            MainSkillStageCount = build.MainSkillStageCount,
            MainSkillCount = build.MainSkillCount,
            MainActiveSkillIndex = build.MainActiveSkillIndex,
            EquippedUniqueRawBySlot = new Dictionary<string, string>(build.EquippedUniqueRawBySlot),
            WeaponBaseCategory = string.IsNullOrWhiteSpace(build.WeaponBaseCategory) ? "Staff" : build.WeaponBaseCategory,
            UseTwoHandBaseline = build.UseTwoHandBaseline,
            OffhandMode = build.OffhandMode,
            IncludeExportCode = true,
            SolvedTree = build.SolvedTree,
            Baseline = baseline.CloneForTier(build.GearTier, build.MainGemLevel, build.MainGemQuality, build.CharacterLevel > 0 ? build.CharacterLevel : null)
        };
        var res = await EvaluateAsync(req, ct);
        if (!res.Success || string.IsNullOrWhiteSpace(res.PoBExportCode))
            throw new InvalidOperationException(res.Error ?? "Path of Building returned empty export XML.");
        return res.PoBExportCode;
    }

    /// <summary>
    /// Evaluates multiple shells in ONE batched LuaJIT call on a single worker,
    /// reusing parsed item caches and eliminating per-eval JSON/channel round-trips.
    /// </summary>
    public async Task<List<PoBEvalResult>> BatchEvaluateAsync(IReadOnlyList<PoBEvalRequest> requests, CancellationToken ct = default)
    {
        if (requests.Count == 0) return new List<PoBEvalResult>();

        var payload = new
        {
            Cmd = "batch_eval",
            Cases = requests.Select(r => new
            {
                r.SkillGemName,
                r.GrantedByUniqueName,
                r.GrantedSkillId,
                r.GrantedSkillLevel,
                r.SupportGemNames,
                r.MainSkillSlot,
                r.SecondaryGroups,
                r.UseFullDps,
                r.MainSkillStageCount,
                r.MainSkillCount,
                r.MainActiveSkillIndex,
                r.EquippedUniqueRawBySlot,
                r.WeaponBaseCategory,
                r.UseTwoHandBaseline,
                r.OffhandMode,
                r.SolvedTree,
                r.Baseline
            })
        };

        string raw = await DispatchRawAsync(JsonSerializer.Serialize(payload), ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        var results = new List<PoBEvalResult>(requests.Count);
        if (root.TryGetProperty("Results", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
                results.Add(ParseEvalResult(el));
        }
        return results;
    }

    public sealed record SupportScoreResult(string Name, double Dps, double GainPct);
    public sealed record BatchSupportScreenResponse(double BaseDps, List<SupportScoreResult> Scores);
    public sealed record UniqueCandidateInput(string Name, string SlotName, string RawText);
    public sealed record UniqueScreenResult(string Name, string SlotName, double Dps, double GainPct, double Life, double MinEleRes);
    public sealed record BatchUniqueScreenResponse(double BaseDps, PoBEvalResult BaseMetrics, List<UniqueScreenResult> Results);

    /// <summary>
    /// Screens all compatible (or shortlisted) supports for a skill in a single batched LuaJIT call.
    /// </summary>
    public async Task<BatchSupportScreenResponse> BatchScreenSupportsAsync(
        string skillGemName,
        string weaponBaseCategory,
        bool useTwoHandBaseline,
        BaselineConfig baseline,
        IEnumerable<string> excludeNames,
        bool excludeAwakened,
        bool excludeExceptional,
        Dictionary<string, string>? equippedUniqueRawBySlot = null,
        List<string>? candidateSupports = null,
        CancellationToken ct = default)
    {
        var payload = new
        {
            Cmd = "batch_screen_supports",
            SkillGemName = skillGemName,
            WeaponBaseCategory = weaponBaseCategory,
            UseTwoHandBaseline = useTwoHandBaseline,
            EquippedUniqueRawBySlot = equippedUniqueRawBySlot ?? new Dictionary<string, string>(),
            Baseline = baseline,
            ExcludeNames = excludeNames.ToList(),
            ExcludeAwakened = excludeAwakened,
            ExcludeExceptional = excludeExceptional,
            CandidateSupports = candidateSupports ?? new List<string>()
        };

        string raw = await DispatchRawAsync(JsonSerializer.Serialize(payload), ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
            return new BatchSupportScreenResponse(0, new List<SupportScoreResult>());

        double baseDps = GetDouble(root, "BaseDps");
        var scores = new List<SupportScoreResult>();
        if (root.TryGetProperty("Scores", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                string name = el.GetProperty("Name").GetString() ?? "";
                scores.Add(new SupportScoreResult(name, GetDouble(el, "Dps"), GetDouble(el, "GainPct")));
            }
        }
        return new BatchSupportScreenResponse(baseDps, scores);
    }

    /// <summary>
    /// Screens a batch of candidate uniques in a single LuaJIT call using PoB's native slot override.
    /// </summary>
    public async Task<BatchUniqueScreenResponse> BatchScreenUniquesAsync(
        string skillGemName,
        List<string> supportGemNames,
        string weaponBaseCategory,
        bool useTwoHandBaseline,
        BaselineConfig baseline,
        List<UniqueCandidateInput> candidates,
        Dictionary<string, string>? equippedUniqueRawBySlot = null,
        CancellationToken ct = default)
    {
        var payload = new
        {
            Cmd = "batch_screen_uniques",
            SkillGemName = skillGemName,
            SupportGemNames = supportGemNames,
            WeaponBaseCategory = weaponBaseCategory,
            UseTwoHandBaseline = useTwoHandBaseline,
            EquippedUniqueRawBySlot = equippedUniqueRawBySlot ?? new Dictionary<string, string>(),
            Baseline = baseline,
            Candidates = candidates
        };

        string raw = await DispatchRawAsync(JsonSerializer.Serialize(payload), ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
            return new BatchUniqueScreenResponse(0, new PoBEvalResult { Success = false }, new List<UniqueScreenResult>());

        double baseDps = GetDouble(root, "BaseDps");
        var baseMetrics = new PoBEvalResult { Success = true, CombinedDps = baseDps };
        if (root.TryGetProperty("BaseMetrics", out var bm) && bm.ValueKind == JsonValueKind.Object)
        {
            baseMetrics.CombinedDps = GetDouble(bm, "CombinedDps");
            baseMetrics.TotalDps = GetDouble(bm, "TotalDps");
            baseMetrics.Speed = GetDouble(bm, "Speed");
            baseMetrics.CritChance = GetDouble(bm, "CritChance");
            baseMetrics.CritMultiplier = GetDouble(bm, "CritMultiplier");
            baseMetrics.Life = GetDouble(bm, "Life");
            baseMetrics.EnergyShield = GetDouble(bm, "EnergyShield");
            baseMetrics.FireResist = GetDouble(bm, "FireResist");
            baseMetrics.ColdResist = GetDouble(bm, "ColdResist");
            baseMetrics.LightningResist = GetDouble(bm, "LightningResist");
            baseMetrics.ChaosResist = GetDouble(bm, "ChaosResist");
        }

        var results = new List<UniqueScreenResult>();
        if (root.TryGetProperty("Results", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                results.Add(new UniqueScreenResult(
                    el.GetProperty("Name").GetString() ?? "",
                    el.GetProperty("SlotName").GetString() ?? "",
                    GetDouble(el, "Dps"),
                    GetDouble(el, "GainPct"),
                    GetDouble(el, "Life"),
                    GetDouble(el, "MinEleRes")));
            }
        }
        return new BatchUniqueScreenResponse(baseDps, baseMetrics, results);
    }

    /// <summary>
    /// Exports PoB's own tag-preserving ModList features for every support gem and unique item once at startup.
    /// Preserves ModFlag, KeywordFlag, SkillType, SocketedIn, and GemProperty tags for exact per-skill resolution.
    /// </summary>
    private static List<TaggedModDelta> ParseTaggedDeltas(JsonElement arr)
    {
        var list = new List<TaggedModDelta>();
        foreach (var dEl in arr.EnumerateArray())
        {
            var td = new TaggedModDelta
            {
                ModFlags = (uint)GetDouble(dEl, "ModFlags"),
                KeywordFlags = (uint)GetDouble(dEl, "KeywordFlags"),
                ModFlagOr = (uint)GetDouble(dEl, "ModFlagOr"),
                KeywordFlagAnd = (uint)GetDouble(dEl, "KeywordFlagAnd"),
                SocketedInSlot = dEl.TryGetProperty("SocketedInSlot", out var sis) && sis.ValueKind == JsonValueKind.String ? sis.GetString() : null,
                RequiredConditions = (uint)GetDouble(dEl, "RequiredConditions"),
                ExcludedConditions = (uint)GetDouble(dEl, "ExcludedConditions"),
                BilinearAxis = dEl.TryGetProperty("BilinearAxis", out var ba) && ba.ValueKind == JsonValueKind.String ? ba.GetString() : null,
                BilinearDiv = dEl.TryGetProperty("BilinearDiv", out var bd) && bd.ValueKind == JsonValueKind.Number ? (float)bd.GetDouble() : 1f,
                BilinearMaxStacks = dEl.TryGetProperty("BilinearMaxStacks", out var bm) && bm.ValueKind == JsonValueKind.Number ? (float)bm.GetDouble() : 0f,
                Delta = dEl.TryGetProperty("Delta", out var dv) ? ParseModFeatureVec(dv) : default
            };
            if (dEl.TryGetProperty("RequiredSkillTypes", out var rst) && rst.ValueKind == JsonValueKind.Array)
                td.RequiredSkillTypes = rst.EnumerateArray().Select(x => x.GetInt32()).ToArray();
            if (dEl.TryGetProperty("ExcludedSkillTypes", out var est) && est.ValueKind == JsonValueKind.Array)
                td.ExcludedSkillTypes = est.EnumerateArray().Select(x => x.GetInt32()).ToArray();
            if (dEl.TryGetProperty("RequiredGemTags", out var rgt) && rgt.ValueKind == JsonValueKind.Array)
                td.RequiredGemTags = rgt.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToArray();
            list.Add(td);
        }
        return list;
    }

    /// <summary>
    /// Exports PoB 3.30's live passive tree graph (classes, ascendancies, connected nodes + ModList features)
    /// and standard Aura/Herald gems ONCE at startup for C# matrix + Steiner-tree solving.
    /// </summary>
    public async Task<Engine.TreeDataExport> ExportTreeDataAsync(CancellationToken ct = default)
    {
        string raw = await DispatchRawAsync("{\"Cmd\":\"export_tree_data\"}", ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
        {
            string err = root.TryGetProperty("Error", out var e) ? e.GetString() ?? "Unknown" : "Unknown";
            throw new InvalidOperationException($"export_tree_data failed: {err}");
        }

        var result = new Engine.TreeDataExport();
        if (root.TryGetProperty("Classes", out var cArr) && cArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var cEl in cArr.EnumerateArray())
            {
                var cls = new Engine.TreeClassExport
                {
                    ClassId = (int)GetDouble(cEl, "ClassId"),
                    Name = cEl.TryGetProperty("Name", out var nm) ? nm.GetString() ?? "" : "",
                    StartNodeId = (int)GetDouble(cEl, "StartNodeId")
                };
                if (cEl.TryGetProperty("Ascendancies", out var aArr) && aArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var aEl in aArr.EnumerateArray())
                    {
                        cls.Ascendancies.Add(new Engine.TreeAscendancyExport
                        {
                            AscendClassId = (int)GetDouble(aEl, "AscendClassId"),
                            Name = aEl.TryGetProperty("Name", out var anm) ? anm.GetString() ?? "" : "",
                            StartNodeId = (int)GetDouble(aEl, "StartNodeId")
                        });
                    }
                }
                result.Classes.Add(cls);
            }
        }

        if (root.TryGetProperty("Nodes", out var nArr) && nArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var nEl in nArr.EnumerateArray())
            {
                var node = new Engine.TreeNodeExport
                {
                    Id = (int)GetDouble(nEl, "Id"),
                    Name = nEl.TryGetProperty("Name", out var nm) ? nm.GetString() ?? "" : "",
                    Type = nEl.TryGetProperty("Type", out var tp) ? tp.GetString() ?? "Normal" : "Normal",
                    AscendancyName = nEl.TryGetProperty("AscendancyName", out var an) ? an.GetString() ?? "" : "",
                    GroupId = (int)GetDouble(nEl, "GroupId"),
                    BaseVec = nEl.TryGetProperty("BaseVec", out var bv) ? ParseModFeatureVec(bv) : default,
                    Deltas = nEl.TryGetProperty("Deltas", out var dl) && dl.ValueKind == JsonValueKind.Array ? ParseTaggedDeltas(dl) : new List<TaggedModDelta>(),
                    IncLife = (float)GetDouble(nEl, "IncLife"),
                    FlatLife = (float)GetDouble(nEl, "FlatLife"),
                    IncArmour = (float)GetDouble(nEl, "IncArmour"),
                    IncEvasion = (float)GetDouble(nEl, "IncEvasion"),
                    IncEs = (float)GetDouble(nEl, "IncEs"),
                    SpellSuppress = (float)GetDouble(nEl, "SpellSuppress"),
                    FlatAcc = (float)GetDouble(nEl, "FlatAcc"),
                    IncAcc = (float)GetDouble(nEl, "IncAcc"),
                    ManaResEff = (float)GetDouble(nEl, "ManaResEff"),
                    Str = (float)GetDouble(nEl, "Str"),
                    Dex = (float)GetDouble(nEl, "Dex"),
                    Int = (float)GetDouble(nEl, "Int"),
                    ManaSustain = (float)GetDouble(nEl, "ManaSustain"),
                    BlockChance = (float)GetDouble(nEl, "BlockChance"),
                    SpellBlockChance = (float)GetDouble(nEl, "SpellBlockChance"),
                    BlockChanceMax = (float)GetDouble(nEl, "BlockChanceMax"),
                    ShieldBlockChance = (float)GetDouble(nEl, "ShieldBlockChance"),
                    ShieldSpellBlockChance = (float)GetDouble(nEl, "ShieldSpellBlockChance"),
                    DualWieldBlockChance = (float)GetDouble(nEl, "DualWieldBlockChance"),
                    StaffBlockChance = (float)GetDouble(nEl, "StaffBlockChance"),
                    StaffSpellBlockChance = (float)GetDouble(nEl, "StaffSpellBlockChance"),
                    MaxFireRes = (float)GetDouble(nEl, "MaxFireRes"),
                    MaxColdRes = (float)GetDouble(nEl, "MaxColdRes"),
                    MaxLightRes = (float)GetDouble(nEl, "MaxLightRes"),
                    MaxChaosRes = (float)GetDouble(nEl, "MaxChaosRes"),
                    PhysTakenAsEle = (float)GetDouble(nEl, "PhysTakenAsEle"),
                    LifeRegenPct = (float)GetDouble(nEl, "LifeRegenPct"),
                    EnduranceMax = (float)GetDouble(nEl, "EnduranceMax"),
                    MoveSpeed = (float)GetDouble(nEl, "MoveSpeed"),
                    X = (float)GetDouble(nEl, "X"),
                    Y = (float)GetDouble(nEl, "Y"),
                    IsMultipleChoice = nEl.TryGetProperty("IsMultipleChoice", out var imc) && imc.ValueKind == JsonValueKind.True,
                    IsMultipleChoiceOption = nEl.TryGetProperty("IsMultipleChoiceOption", out var imco) && imco.ValueKind == JsonValueKind.True,
                    GrantedTriggerSkillId = nEl.TryGetProperty("GrantedTriggerSkillId", out var gts) && gts.ValueKind == JsonValueKind.String ? gts.GetString() ?? "" : ""
                };
                if (nEl.TryGetProperty("Neighbors", out var nbArr) && nbArr.ValueKind == JsonValueKind.Array)
                    node.Neighbors = nbArr.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                if (nEl.TryGetProperty("KeystonesInRadius", out var krArr) && krArr.ValueKind == JsonValueKind.Array)
                    node.KeystonesInRadius = krArr.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                result.Nodes.Add(node);
            }
        }

        if (root.TryGetProperty("Masteries", out var mArr) && mArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var mEl in mArr.EnumerateArray())
            {
                var mastery = new Engine.TreeMasteryExport
                {
                    Id = (int)GetDouble(mEl, "Id"),
                    Name = mEl.TryGetProperty("Name", out var mnm) ? mnm.GetString() ?? "" : "",
                    GroupId = (int)GetDouble(mEl, "GroupId")
                };
                if (mEl.TryGetProperty("Effects", out var fxArr) && fxArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var fxEl in fxArr.EnumerateArray())
                    {
                        mastery.Effects.Add(new Engine.TreeMasteryEffectExport
                        {
                            EffectId = (int)GetDouble(fxEl, "EffectId"),
                            Description = fxEl.TryGetProperty("Description", out var dsc) ? dsc.GetString() ?? "" : "",
                            SpecialTag = fxEl.TryGetProperty("SpecialTag", out var stg) ? stg.GetString() ?? "" : "",
                            BaseVec = fxEl.TryGetProperty("BaseVec", out var bv) ? ParseModFeatureVec(bv) : default,
                            Deltas = fxEl.TryGetProperty("Deltas", out var dl) && dl.ValueKind == JsonValueKind.Array ? ParseTaggedDeltas(dl) : new List<TaggedModDelta>(),
                            IncLife = (float)GetDouble(fxEl, "IncLife"),
                            FlatLife = (float)GetDouble(fxEl, "FlatLife"),
                            IncArmour = (float)GetDouble(fxEl, "IncArmour"),
                            IncEvasion = (float)GetDouble(fxEl, "IncEvasion"),
                            IncEs = (float)GetDouble(fxEl, "IncEs"),
                            SpellSuppress = (float)GetDouble(fxEl, "SpellSuppress"),
                            ManaResEff = (float)GetDouble(fxEl, "ManaResEff"),
                            BlockChance = (float)GetDouble(fxEl, "BlockChance") + (float)GetDouble(fxEl, "ShieldBlockChance"),
                            SpellBlockChance = (float)GetDouble(fxEl, "SpellBlockChance") + (float)GetDouble(fxEl, "ShieldSpellBlockChance"),
                            MaxEleRes = MathF.Max((float)GetDouble(fxEl, "MaxFireRes"), MathF.Max((float)GetDouble(fxEl, "MaxColdRes"), (float)GetDouble(fxEl, "MaxLightRes"))),
                            PhysTakenAsEle = (float)GetDouble(fxEl, "PhysTakenAsEle"),
                            LifeRegenPct = (float)GetDouble(fxEl, "LifeRegenPct")
                        });
                    }
                }
                if (mastery.Effects.Count > 0)
                    result.Masteries.Add(mastery);
            }
        }

        if (root.TryGetProperty("Auras", out var auArr) && auArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var auEl in auArr.EnumerateArray())
            {
                result.Auras.Add(new Engine.AuraExport
                {
                    Name = auEl.TryGetProperty("Name", out var nm) ? nm.GetString() ?? "" : "",
                    IsDefensive = auEl.TryGetProperty("IsDefensive", out var def) && def.GetBoolean(),
                    ReservationPct = GetDouble(auEl, "ReservationPct"),
                    ReservationFlat20 = GetDouble(auEl, "ReservationFlat20"),
                    BaseVec = auEl.TryGetProperty("BaseVec", out var bv) ? ParseModFeatureVec(bv) : default,
                    Deltas = auEl.TryGetProperty("Deltas", out var dl) && dl.ValueKind == JsonValueKind.Array ? ParseTaggedDeltas(dl) : new List<TaggedModDelta>()
                });
            }
        }

        return result;
    }

    public async Task<string> AuditModCoverageJsonAsync(CancellationToken ct = default)
        => await DispatchRawAsync("{\"Cmd\":\"audit_mod_coverage\"}", ct);

    public async Task<ModFeatureTable> ExportModFeaturesAsync(CancellationToken ct = default)
    {
        string raw = await DispatchRawAsync("{\"Cmd\":\"export_mod_features\"}", ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
        {
            string err = root.TryGetProperty("Error", out var e) ? e.GetString() ?? "Unknown" : "Unknown";
            throw new InvalidOperationException($"export_mod_features failed: {err}");
        }

        static TaggedItemFeature ParseTaggedItem(JsonElement obj)
        {
            var item = new TaggedItemFeature
            {
                BaseVec = obj.TryGetProperty("BaseVec", out var bv) ? ParseModFeatureVec(bv) : default,
                MaxSockets = (int)GetDouble(obj, "MaxSockets"),
                WeaponModFlags = (uint)GetDouble(obj, "WeaponModFlags"),
                IsWeapon = obj.TryGetProperty("IsWeapon", out var iw) && iw.GetBoolean(),
                IsTwoHand = obj.TryGetProperty("IsTwoHand", out var i2) && i2.GetBoolean(),
                IsShield = obj.TryGetProperty("IsShield", out var ish) && ish.GetBoolean()
            };

            if (obj.TryGetProperty("ExtraSupports", out var esArr) && esArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var esEl in esArr.EnumerateArray())
                {
                    item.ExtraSupports.Add(new ExtraSupportInfo
                    {
                        Name = esEl.TryGetProperty("Name", out var nm) ? nm.GetString() ?? "" : "",
                        SkillId = esEl.TryGetProperty("SkillId", out var sid) ? sid.GetString() ?? "" : "",
                        Level = Math.Max(1, (int)GetDouble(esEl, "Level")),
                        Slot = esEl.TryGetProperty("Slot", out var sl) ? sl.GetString() ?? "Body Armour" : "Body Armour",
                        IsTrigger = esEl.TryGetProperty("IsTrigger", out var it) && it.GetBoolean(),
                        Cooldown = GetDouble(esEl, "Cooldown"),
                        TriggerCondition = esEl.TryGetProperty("TriggerCondition", out var tc) ? tc.GetString() ?? "" : ""
                    });
                }
            }

            if (obj.TryGetProperty("AllowedWeaponTypes", out var awtArr) && awtArr.ValueKind == JsonValueKind.Array)
            {
                item.AllowedWeaponTypes = awtArr.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToArray();
            }

            if (obj.TryGetProperty("TaggedDeltas", out var tdArr) && tdArr.ValueKind == JsonValueKind.Array)
            {
                item.TaggedDeltas = ParseTaggedDeltas(tdArr);
            }
            return item;
        }

        var table = new ModFeatureTable();
        if (root.TryGetProperty("Supports", out var supObj) && supObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in supObj.EnumerateObject())
                table.Supports[prop.Name] = ParseTaggedItem(prop.Value);
        }
        if (root.TryGetProperty("Uniques", out var uniObj) && uniObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in uniObj.EnumerateObject())
                table.Uniques[prop.Name] = ParseTaggedItem(prop.Value);
        }
        return table;
    }

    /// <summary>
    /// Measures a single active skill's exact base damage channels, speed, crit, and compatible supports in 1 PoB call.
    /// </summary>
    public async Task<SkillBaseProfile?> GetSkillBaseProfileAsync(
        string skillGemName,
        string weaponBaseCategory,
        bool useTwoHandBaseline,
        BaselineConfig baseline,
        IEnumerable<string> excludeNames,
        bool excludeAwakened,
        bool excludeExceptional,
        CancellationToken ct = default,
        string offhandMode = "",
        string grantedByUniqueName = "",
        string grantedSkillId = "",
        int grantedSkillLevel = 0)
    {
        var payload = new
        {
            Cmd = "skill_base_profile",
            SkillGemName = skillGemName,
            GrantedByUniqueName = grantedByUniqueName,
            GrantedSkillId = grantedSkillId,
            GrantedSkillLevel = grantedSkillLevel,
            WeaponBaseCategory = weaponBaseCategory,
            UseTwoHandBaseline = useTwoHandBaseline,
            OffhandMode = offhandMode,
            Baseline = baseline,
            ExcludeNames = excludeNames.ToList(),
            ExcludeAwakened = excludeAwakened,
            ExcludeExceptional = excludeExceptional
        };

        string raw = await DispatchRawAsync(JsonSerializer.Serialize(payload), ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
            return null;

        var compat = new List<string>();
        if (root.TryGetProperty("CompatibleSupports", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) compat.Add(s);
            }
        }

        var skillTypes = new List<int>();
        if (root.TryGetProperty("SkillTypes", out var stArr) && stArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in stArr.EnumerateArray())
                if (el.ValueKind == JsonValueKind.Number) skillTypes.Add(el.GetInt32());
        }

        var gemTags = new List<string>();
        if (root.TryGetProperty("GemTags", out var gtArr) && gtArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in gtArr.EnumerateArray())
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) gemTags.Add(s);
            }
        }

        var statElasticities = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("StatDpsElasticities", out var elObj) && elObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in elObj.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Number)
                {
                    float val = (float)prop.Value.GetDouble();
                    if (MathF.Abs(val) > 0.01f)
                        statElasticities[prop.Name] = val;
                }
            }
        }

        return new SkillBaseProfile
        {
            SkillName = skillGemName,
            WeaponBaseCategory = weaponBaseCategory,
            UseTwoHandBaseline = useTwoHandBaseline,
            IsAttack = root.TryGetProperty("IsAttack", out var ia) && ia.GetBoolean(),
            IsSpell = root.TryGetProperty("IsSpell", out var isp) && isp.GetBoolean(),
            IsMelee = root.TryGetProperty("IsMelee", out var im) && im.GetBoolean(),
            IsProjectile = root.TryGetProperty("IsProjectile", out var ip) && ip.GetBoolean(),
            IsArea = root.TryGetProperty("IsArea", out var iar) && iar.GetBoolean(),
            IsDoT = root.TryGetProperty("IsDoT", out var idot) && idot.GetBoolean(),
            IsMinion = root.TryGetProperty("IsMinion", out var imin) && imin.GetBoolean(),
            IsRetaliation = root.TryGetProperty("IsRetaliation", out var iret) && iret.GetBoolean(),
            IsTriggered = root.TryGetProperty("IsTriggered", out var itrig) && itrig.GetBoolean(),
            IsTotem = root.TryGetProperty("IsTotem", out var itot) && itot.GetBoolean(),
            IsBrand = root.TryGetProperty("IsBrand", out var ibrd) && ibrd.GetBoolean(),
            IsTrap = root.TryGetProperty("IsTrap", out var itrp) && itrp.GetBoolean(),
            IsMine = root.TryGetProperty("IsMine", out var imne) && imne.GetBoolean(),
            BaseDuration = (float)GetDouble(root, "BaseDuration"),
            BaseCooldown = (float)GetDouble(root, "BaseCooldown"),
            ActionCostPerSec = root.TryGetProperty("ActionCostPerSec", out var acp) && acp.ValueKind == JsonValueKind.Number ? (float)acp.GetDouble() : 1.0f,
            GrantedByUniqueName = root.TryGetProperty("GrantedByUniqueName", out var gbu) ? gbu.GetString() ?? "" : grantedByUniqueName,
            GrantedSkillId = root.TryGetProperty("GrantedSkillId", out var gsid) ? gsid.GetString() ?? "" : grantedSkillId,
            GrantedSkillLevel = (int)GetDouble(root, "GrantedSkillLevel"),
            SkillModFlags = (uint)GetDouble(root, "SkillModFlags"),
            SkillKeywordFlags = (uint)GetDouble(root, "SkillKeywordFlags"),
            SkillTypes = skillTypes,
            GemTags = gemTags,
            BasePhysHit = (float)GetDouble(root, "BasePhysHit"),
            BaseFireHit = (float)GetDouble(root, "BaseFireHit"),
            BaseColdHit = (float)GetDouble(root, "BaseColdHit"),
            BaseLightHit = (float)GetDouble(root, "BaseLightHit"),
            BaseChaosHit = (float)GetDouble(root, "BaseChaosHit"),
            BaseSpeed = (float)GetDouble(root, "BaseSpeed"),
            BaseCritChance = (float)GetDouble(root, "BaseCritChance"),
            AddedDamageEffectiveness = (float)GetDouble(root, "AddedDamageEffectiveness"),
            BasePoisonChance = (float)GetDouble(root, "BasePoisonChance"),
            BaseIgniteChance = (float)GetDouble(root, "BaseIgniteChance"),
            BaseBleedChance = (float)GetDouble(root, "BaseBleedChance"),
            BaseCombinedDps = (float)GetDouble(root, "BaseCombinedDps"),
            BaselineWeaponPhysAvg = (float)GetDouble(root, "BaselineWeaponPhysAvg"),
            BaselineWeaponAps = (float)GetDouble(root, "BaselineWeaponAps"),
            BaselineWeaponCrit = (float)GetDouble(root, "BaselineWeaponCrit"),
            CompatibleSupports = compat,
            StatDpsElasticities = statElasticities
        };
    }

    private static ModFeatureVec ParseModFeatureVec(JsonElement el) => new()
    {
        FlatPhys = (float)GetDouble(el, "FlatPhys"),
        FlatFire = (float)GetDouble(el, "FlatFire"),
        FlatCold = (float)GetDouble(el, "FlatCold"),
        FlatLight = (float)GetDouble(el, "FlatLight"),
        FlatChaos = (float)GetDouble(el, "FlatChaos"),
        IncGeneric = (float)GetDouble(el, "IncGeneric"),
        IncPhys = (float)GetDouble(el, "IncPhys"),
        IncFire = (float)GetDouble(el, "IncFire"),
        IncCold = (float)GetDouble(el, "IncCold"),
        IncLight = (float)GetDouble(el, "IncLight"),
        IncChaos = (float)GetDouble(el, "IncChaos"),
        IncEle = (float)GetDouble(el, "IncEle"),
        IncDot = (float)GetDouble(el, "IncDot"),
        IncPoison = (float)GetDouble(el, "IncPoison"),
        IncIgnite = (float)GetDouble(el, "IncIgnite"),
        IncBleed = (float)GetDouble(el, "IncBleed"),
        LogMoreHitGeneric = (float)GetDouble(el, "LogMoreHitGeneric"),
        LogMoreHitPhys = (float)GetDouble(el, "LogMoreHitPhys"),
        LogMoreHitFire = (float)GetDouble(el, "LogMoreHitFire"),
        LogMoreHitCold = (float)GetDouble(el, "LogMoreHitCold"),
        LogMoreHitLight = (float)GetDouble(el, "LogMoreHitLight"),
        LogMoreHitChaos = (float)GetDouble(el, "LogMoreHitChaos"),
        LogMoreHitEle = (float)GetDouble(el, "LogMoreHitEle"),
        LogMoreAilmentGeneric = (float)GetDouble(el, "LogMoreAilmentGeneric"),
        LogMorePoison = (float)GetDouble(el, "LogMorePoison"),
        LogMoreIgnite = (float)GetDouble(el, "LogMoreIgnite"),
        LogMoreBleed = (float)GetDouble(el, "LogMoreBleed"),
        PhysToLight = (float)GetDouble(el, "PhysToLight"),
        PhysToCold = (float)GetDouble(el, "PhysToCold"),
        PhysToFire = (float)GetDouble(el, "PhysToFire"),
        PhysToChaos = (float)GetDouble(el, "PhysToChaos"),
        LightToCold = (float)GetDouble(el, "LightToCold"),
        ColdToFire = (float)GetDouble(el, "ColdToFire"),
        PhysExtraFire = (float)GetDouble(el, "PhysExtraFire"),
        PhysExtraCold = (float)GetDouble(el, "PhysExtraCold"),
        PhysExtraLight = (float)GetDouble(el, "PhysExtraLight"),
        PhysExtraChaos = (float)GetDouble(el, "PhysExtraChaos"),
        EleExtraChaos = (float)GetDouble(el, "EleExtraChaos"),
        PoisonChance = (float)GetDouble(el, "PoisonChance"),
        IgniteChance = (float)GetDouble(el, "IgniteChance"),
        BleedChance = (float)GetDouble(el, "BleedChance"),
        IncAilmentDuration = (float)GetDouble(el, "IncAilmentDuration"),
        IncSpeed = (float)GetDouble(el, "IncSpeed"),
        LogMoreSpeed = (float)GetDouble(el, "LogMoreSpeed"),
        FlatCrit = (float)GetDouble(el, "FlatCrit"),
        IncCrit = (float)GetDouble(el, "IncCrit"),
        LogMoreCrit = (float)GetDouble(el, "LogMoreCrit"),
        CritMulti = (float)GetDouble(el, "CritMulti"),
        PenFire = (float)GetDouble(el, "PenFire"),
        PenCold = (float)GetDouble(el, "PenCold"),
        PenLight = (float)GetDouble(el, "PenLight"),
        PenChaos = (float)GetDouble(el, "PenChaos"),
        ImpaleChance = (float)GetDouble(el, "ImpaleChance"),
        ImpaleEffect = (float)GetDouble(el, "ImpaleEffect"),
        DoubleDamage = (float)GetDouble(el, "DoubleDamage"),
        GemLevels = (float)GetDouble(el, "GemLevels"),
        IncCooldownRecovery = (float)GetDouble(el, "IncCooldownRecovery"),
        IncAuraEffect = (float)GetDouble(el, "IncAuraEffect"),
        IncAreaOfEffect = (float)GetDouble(el, "IncAreaOfEffect"),
        FlatLife = (float)GetDouble(el, "FlatLife"),
        IncLife = (float)GetDouble(el, "IncLife"),
        TotalEleRes = (float)GetDouble(el, "TotalEleRes"),
        FlatWard = (float)GetDouble(el, "FlatWard"),
        IncWard = (float)GetDouble(el, "IncWard"),
        PhysTakenAsEle = (float)GetDouble(el, "PhysTakenAsEle"),
        LifeRecoup = (float)GetDouble(el, "LifeRecoup"),
        EsRecoup = (float)GetDouble(el, "EsRecoup"),
        WeaponPhysAvg = (float)GetDouble(el, "WeaponPhysAvg"),
        WeaponFireAvg = (float)GetDouble(el, "WeaponFireAvg"),
        WeaponColdAvg = (float)GetDouble(el, "WeaponColdAvg"),
        WeaponLightAvg = (float)GetDouble(el, "WeaponLightAvg"),
        WeaponEleAvg = (float)GetDouble(el, "WeaponEleAvg"),
        WeaponChaosAvg = (float)GetDouble(el, "WeaponChaosAvg"),
        WeaponAps = (float)GetDouble(el, "WeaponAps"),
        WeaponCrit = (float)GetDouble(el, "WeaponCrit"),
        Flags = (FeatureFlags)(uint)GetDouble(el, "Flags")
    };

    /// <summary>
    /// Decodes a standard Path of Building export code (base64url + zlib), raw PoB XML,
    /// or a pobb.in link (auto-fetching /raw) into clean PoB XML text.
    /// </summary>
    public static async Task<string> DecodePoBInputAsync(string rawInput, CancellationToken ct = default)
    {
        string trimmed = (rawInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Paste a Path of Building export code or pobb.in link first.");

        // Support pobb.in links automatically
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                throw new ArgumentException("Invalid URL.");

            string fetchUrl = trimmed.TrimEnd('/');
            if (uri.Host.EndsWith("pobb.in", StringComparison.OrdinalIgnoreCase)
                && !fetchUrl.EndsWith("/raw", StringComparison.OrdinalIgnoreCase))
            {
                fetchUrl += "/raw";
            }

            trimmed = (await SharedPobbinHttp.GetStringAsync(fetchUrl, ct)).Trim();
        }

        if (trimmed.StartsWith("<", StringComparison.Ordinal))
            return trimmed;

        return DecodePoBImportCode(trimmed);
    }

    public static string DecodePoBImportCode(string code)
    {
        string b64 = code.Trim().Replace('-', '+').Replace('_', '/');
        int mod = b64.Length % 4;
        if (mod > 0) b64 += new string('=', 4 - mod);

        byte[] compressed = Convert.FromBase64String(b64);
        using var input = new MemoryStream(compressed);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// <summary>
    /// Loads a user's PoB character XML onto EVERY worker VM in the pool so parallel optimization
    /// uses their exact passive tree, ascendancy, jewels, flasks, auras, and gear.
    /// </summary>
    public async Task<ImportedCharacterInfo> SetImportedBuildOnAllWorkersAsync(string xmlText, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(new { Cmd = "set_imported_build", Xml = xmlText, Name = "Imported" });
        string firstRaw = await BroadcastToAllWorkersAsync(payload, ct);

        using var doc = JsonDocument.Parse(firstRaw);
        var root = doc.RootElement;
        if (root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
        {
            string err = root.TryGetProperty("Error", out var e) ? e.GetString() ?? "Unknown import error" : "Unknown import error";
            throw new InvalidOperationException($"PoB import failed: {err}");
        }

        var info = new ImportedCharacterInfo
        {
            ClassId = (int)GetDouble(root, "ClassId"),
            AscendClassId = (int)GetDouble(root, "AscendClassId"),
            ClassName = root.TryGetProperty("ClassName", out var cn) ? cn.GetString() ?? "" : "",
            AscendancyName = root.TryGetProperty("AscendancyName", out var an) ? an.GetString() ?? "" : "",
            Level = (int)GetDouble(root, "Level"),
            AllocatedNodes = (int)GetDouble(root, "AllocatedNodes"),
            AnointNotable = root.TryGetProperty("AnointNotable", out var anN) ? anN.GetString() ?? "" : "",
            MainSkillName = root.TryGetProperty("MainSkillName", out var ms) ? ms.GetString() ?? "" : "",
            MainSkillSlot = root.TryGetProperty("MainSkillSlot", out var msl) ? msl.GetString() ?? "Body Armour" : "Body Armour",
            MainSkillCount = Math.Max(1, (int)GetDouble(root, "MainSkillCount")),
            MainSkillStageCount = Math.Max(0, (int)GetDouble(root, "MainSkillStageCount")),
            MainActiveSkillIndex = Math.Max(1, (int)GetDouble(root, "MainActiveSkillIndex")),
            WeaponBaseCategory = root.TryGetProperty("WeaponBaseCategory", out var wc) ? wc.GetString() ?? "None" : "None",
            UseTwoHandBaseline = root.TryGetProperty("UseTwoHandBaseline", out var th) && th.GetBoolean(),
            BuildHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(xmlText)), 0, 8)
        };

        if (root.TryGetProperty("AllocatedNodeIds", out var nidArr) && nidArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in nidArr.EnumerateArray())
                if (el.TryGetInt32(out int nid)) info.AllocatedNodeIds.Add(nid);
        }

        if (root.TryGetProperty("MasterySelections", out var mastObj) && mastObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in mastObj.EnumerateObject())
                if (int.TryParse(prop.Name, out int mid) && prop.Value.TryGetInt32(out int eid))
                    info.MasterySelections[mid] = eid;
        }

        if (root.TryGetProperty("AllocatedKeystones", out var ksArr) && ksArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in ksArr.EnumerateArray())
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) info.AllocatedKeystones.Add(s);
            }
        }

        if (root.TryGetProperty("MainSupportNames", out var supArr) && supArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in supArr.EnumerateArray())
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) info.MainSupportNames.Add(s);
            }
        }

        if (root.TryGetProperty("EquippedItems", out var eqArr) && eqArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in eqArr.EnumerateArray())
            {
                info.EquippedItems.Add(new ImportedItemEntry
                {
                    Slot = el.TryGetProperty("Slot", out var sl) ? sl.GetString() ?? "" : "",
                    Name = el.TryGetProperty("Name", out var nm) ? nm.GetString() ?? "" : "",
                    BaseType = el.TryGetProperty("BaseType", out var bt) ? bt.GetString() ?? "" : "",
                    Rarity = el.TryGetProperty("Rarity", out var rr) ? rr.GetString() ?? "" : ""
                });
            }
        }

        if (root.TryGetProperty("ActiveAuras", out var auArr) && auArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in auArr.EnumerateArray())
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) info.ActiveAuras.Add(s);
            }
        }

        if (root.TryGetProperty("Config", out var cfgEl) && cfgEl.ValueKind == JsonValueKind.Object)
        {
            static bool GetBool(JsonElement e, string k) => e.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.True;
            info.Config = new PoBConfigState
            {
                EnemyIsBoss = cfgEl.TryGetProperty("EnemyIsBoss", out var eb) ? eb.GetString() ?? "Pinnacle" : "Pinnacle",
                UsePowerCharges = GetBool(cfgEl, "UsePowerCharges"),
                UseFrenzyCharges = GetBool(cfgEl, "UseFrenzyCharges"),
                UseEnduranceCharges = GetBool(cfgEl, "UseEnduranceCharges"),
                BuffOnslaught = GetBool(cfgEl, "BuffOnslaught"),
                BuffUnholyMight = GetBool(cfgEl, "BuffUnholyMight"),
                BuffTailwind = GetBool(cfgEl, "BuffTailwind"),
                ConditionFullLife = GetBool(cfgEl, "ConditionFullLife"),
                ConditionLowLife = GetBool(cfgEl, "ConditionLowLife"),
                ConditionLeeching = GetBool(cfgEl, "ConditionLeeching"),
                ConditionOnConsecratedGround = GetBool(cfgEl, "ConditionOnConsecratedGround"),
                ConditionEnemyChilled = GetBool(cfgEl, "ConditionEnemyChilled"),
                ConditionEnemyFrozen = GetBool(cfgEl, "ConditionEnemyFrozen"),
                ConditionEnemyShocked = GetBool(cfgEl, "ConditionEnemyShocked"),
                ShockEffectPct = Math.Clamp((int)GetDouble(cfgEl, "ShockEffectPct"), 0, 100),
                ConditionEnemyIgnited = GetBool(cfgEl, "ConditionEnemyIgnited"),
                ConditionEnemyBleeding = GetBool(cfgEl, "ConditionEnemyBleeding"),
                ConditionEnemyPoisoned = GetBool(cfgEl, "ConditionEnemyPoisoned"),
                ConditionEnemyIntimidated = GetBool(cfgEl, "ConditionEnemyIntimidated"),
                ConditionEnemyUnnerved = GetBool(cfgEl, "ConditionEnemyUnnerved"),
                ConditionEnemyCoveredInAsh = GetBool(cfgEl, "ConditionEnemyCoveredInAsh"),
                ConditionEnemyMaimed = GetBool(cfgEl, "ConditionEnemyMaimed"),
                WitheredStacks = Math.Clamp((int)GetDouble(cfgEl, "WitheredStacks"), 0, 15),
                CustomMods = cfgEl.TryGetProperty("CustomMods", out var cm) ? cm.GetString() ?? "" : ""
            };
        }

        return info;
    }

    public async Task ClearImportedBuildOnAllWorkersAsync(CancellationToken ct = default)
    {
        await BroadcastToAllWorkersAsync("{\"Cmd\":\"clear_imported_build\"}", ct);
    }

    /// <summary>
    /// Exports PoB's full PoE-agnostic Algebraic Universe (raw ModList atoms, SkillType bitmasks,
    /// passive nodes, masteries, native ModEldritch.lua and WatchersEye.lua pools) once for caching.
    /// </summary>
    public async Task<Algebra.AlgebraicUniverse> ExportAlgebraicUniverseAsync(CancellationToken ct = default)
    {
        string raw = await DispatchRawAsync("{\"Cmd\":\"export_algebraic_ir\"}", ct);
        var universe = JsonSerializer.Deserialize<Algebra.AlgebraicUniverse>(raw, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new Algebra.AlgebraicUniverse { Success = false, Error = "Empty response from export_algebraic_ir" };
        if (!universe.Success)
            throw new InvalidOperationException($"export_algebraic_ir failed: {universe.Error ?? "Unknown"}");
        return universe;
    }

    /// <summary>
    /// Runs the fast in-process LuaJIT Sensitivity Jacobian Oracle on either a skill/build spec
    /// or the currently imported character, returning exact d(ln FullDPS)/dm, d(ln eHP)/dm, and d(ln MaxHit)/dm.
    /// </summary>
    public async Task<Algebra.SensitivityJacobian> CalcSensitivityAsync(
        PoBEvalRequest? req = null,
        bool useCurrentBuild = false,
        CancellationToken ct = default)
    {
        object payload = useCurrentBuild || req is null
            ? new { Cmd = "calc_sensitivity", UseCurrentBuild = true }
            : new
            {
                Cmd = "calc_sensitivity",
                UseCurrentBuild = false,
                req.SkillGemName,
                req.GrantedByUniqueName,
                req.GrantedSkillId,
                req.GrantedSkillLevel,
                req.SupportGemNames,
                req.MainSkillSlot,
                req.SecondaryGroups,
                req.MainSkillStageCount,
                req.MainSkillCount,
                req.MainActiveSkillIndex,
                req.EquippedUniqueRawBySlot,
                req.WeaponBaseCategory,
                req.UseTwoHandBaseline,
                req.OffhandMode,
                req.SolvedTree,
                req.Baseline
            };
        string json = JsonSerializer.Serialize(payload);
        string raw = await DispatchRawAsync(json, ct);
        var jac = JsonSerializer.Deserialize<Algebra.SensitivityJacobian>(raw, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new Algebra.SensitivityJacobian { Success = false, Error = "Empty response from calc_sensitivity" };
        if (!jac.Success)
            throw new InvalidOperationException($"calc_sensitivity failed: {jac.Error ?? "Unknown"}");
        return jac;
    }

    private async Task<string> BroadcastToAllWorkersAsync(string jsonPayload, CancellationToken ct)
    {
        await _broadcastLock.WaitAsync(ct);
        try
        {
            if (!_backgroundWarmupTask.IsCompleted)
                await _backgroundWarmupTask.WaitAsync(ct);

            int targetCount = Volatile.Read(ref _readyWorkerCount);
            var acquired = new List<DedicatedWorker>(targetCount);
            try
            {
                for (int i = 0; i < targetCount; i++)
                    acquired.Add(await _pool.Reader.ReadAsync(ct));

                var results = await Task.WhenAll(acquired.Select(w => w.ExecuteAsync(jsonPayload, ct, bypassThrottle: true)));
                return results.Length > 0 ? results[0] : "{\"Success\":false}";
            }
            finally
            {
                foreach (var w in acquired)
                    await _pool.Writer.WriteAsync(w, CancellationToken.None);
            }
        }
        finally
        {
            _broadcastLock.Release();
        }
    }

    /// <summary>
    /// Converts PoB XML into the standard Path of Building shareable import code (zlib + base64url).
    /// </summary>
    public static string EncodePoBImportCode(string xmlText)
    {
        byte[] inputBytes = Encoding.UTF8.GetBytes(xmlText);
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(inputBytes, 0, inputBytes.Length);
        }
        return Convert.ToBase64String(ms.ToArray()).Replace('+', '-').Replace('/', '_');
    }

    private static double GetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0.0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _disposeCts.Cancel(); } catch { }
        _pool.Writer.TryComplete();
        List<DedicatedWorker> snapshot;
        lock (_workersLock)
        {
            snapshot = _allWorkers.ToList();
            _allWorkers.Clear();
        }
        foreach (var w in snapshot)
            w.Dispose();
        try { _disposeCts.Dispose(); } catch { }
        try { _broadcastLock.Dispose(); } catch { }
    }
}
