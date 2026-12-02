using System.Runtime.InteropServices;

namespace PoESlotOptimizer.Core.PoB;

public enum SystemActivityState
{
    /// <summary>Fullscreen game, fullscreen video/media, or user actively interacting with another app.</summary>
    OtherAppOrGame = 0,

    /// <summary>PoE Drafter itself owns the foreground window (user is waiting on results).</summary>
    AppFocused = 1,

    /// <summary>No fullscreen game/media is running and user has been idle >= 25 seconds.</summary>
    SystemIdle = 2
}

public enum PerformanceProfile
{
    /// <summary>Balanced speed and system responsiveness; yields automatically to games and active apps.</summary>
    Auto = 0,

    /// <summary>Low fan noise and low memory footprint; runs in Windows EcoQoS efficiency mode.</summary>
    Quiet = 1,

    /// <summary>Higher worker concurrency when PoE Drafter is focused; still yields to fullscreen games.</summary>
    MaxSpeed = 2
}

/// <summary>
/// Hardware-aware Windows CPU scheduler for PoB LuaJIT compute workers across 4-core laptops,
/// hybrid P+E core CPUs (Intel 12th-15th Gen / Core Ultra), and 16-64+ thread workstations:
/// - Calibrated to real measured PoB LuaJIT memory (~300 MB/worker) so 8-16 GB PCs never page alongside PoE.
/// - Respects Windows 11 Thread Director on hybrid P+E CPUs and multi-group >64-thread CPUs (never pins
///   threads off P-core 0 or restricts to Group 0); excludes Core 0-1 on homogeneous 8-64T CPUs for smooth DWM/audio.
/// - Runs workers at ThreadPriority.Lowest always, toggling Windows 11 EcoQoS + dynamic concurrency based on
///   foreground game/app activity and the user's PerformanceProfile (Auto / Quiet / MaxSpeed).
/// </summary>
public sealed class DynamicCpuScheduler
{
    public const long EstimatedBytesPerWorker = 300L * 1024 * 1024; // Measured ~270-320 MB per PoB 3.30 LuaJIT VM

    private const uint IdleThresholdMs = 25_000;
    private const long ProbeIntervalMs = 500;
    private const int ThreadPowerThrottling = 4;
    private const uint ThreadPowerThrottlingCurrentVersion = 1;
    private const uint ThreadPowerThrottlingExecutionSpeed = 0x1;

    private const int QunsNotPresent = 1;
    private const int QunsBusy = 2;
    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    private static readonly Lazy<(bool IsHybrid, int GroupCount)> HostTopology = new(DetectHostTopology);

    private readonly int _totalWorkers;
    private readonly Func<SystemActivityState>? _customProbe;
    private long _lastProbeTick;
    private volatile int _lastState = (int)SystemActivityState.AppFocused;
    private volatile int _profile = (int)PerformanceProfile.Auto;
    private int _activeWorkers;

    public DynamicCpuScheduler(
        int totalWorkers,
        Func<SystemActivityState>? customProbe = null,
        PerformanceProfile profile = PerformanceProfile.Auto)
    {
        _totalWorkers = Math.Max(1, totalWorkers);
        _customProbe = customProbe;
        _profile = (int)profile;
    }

    public PerformanceProfile Profile
    {
        get => (PerformanceProfile)_profile;
        set => _profile = (int)value;
    }

    public static bool IsHostHybridCpu => HostTopology.Value.IsHybrid;
    public static int HostProcessorGroupCount => HostTopology.Value.GroupCount;

    public SystemActivityState CurrentState => ProbeActivityState();

    public string HardwareSummary
    {
        get
        {
            int threads = Environment.ProcessorCount;
            double ramGb = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024));
            string topo = IsHostHybridCpu ? "Hybrid P+E" : (HostProcessorGroupCount > 1 ? $"{HostProcessorGroupCount} CPU groups" : "Standard");
            return $"{threads} threads ({topo}) · {ramGb:0} GB RAM · {_totalWorkers} workers";
        }
    }

    /// <summary>
    /// Computes the optimal PoB LuaJIT worker count from logical cores, installed RAM, and PerformanceProfile,
    /// using the measured ~300 MB/worker memory footprint so 8-16 GB gaming PCs stay completely page-free.
    /// </summary>
    public static int ComputeOptimalWorkerCount(
        int? logicalCores = null,
        long? totalMemoryBytes = null,
        PerformanceProfile profile = PerformanceProfile.Auto)
    {
        int cores = Math.Max(1, logicalCores ?? Environment.ProcessorCount);
        long ramBytes = totalMemoryBytes ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

        double cpuRatio = profile switch
        {
            PerformanceProfile.Quiet => 0.30,
            PerformanceProfile.MaxSpeed => 0.70,
            _ => 0.50
        };
        double ramRatio = profile switch
        {
            PerformanceProfile.Quiet => 0.08,
            PerformanceProfile.MaxSpeed => 0.18,
            _ => 0.12
        };
        int maxWorkers = profile == PerformanceProfile.Quiet ? 6 : 16;

        int cpuCap = cores <= 4
            ? (profile == PerformanceProfile.Quiet ? 2 : Math.Max(2, cores - 1))
            : Math.Max(2, (int)Math.Floor(cores * cpuRatio));
        int ramCap = ramBytes > 0
            ? (int)Math.Max(2, (long)(ramBytes * ramRatio) / EstimatedBytesPerWorker)
            : cpuCap;

        return Math.Clamp(Math.Min(cpuCap, ramCap), 2, maxWorkers);
    }

    /// <summary>
    /// Computes worker thread affinity bitmask.
    /// Excludes logical CPUs 0 and 1 on homogeneous single-group 8-64T CPUs so DWM/input/audio stay uncontested.
    /// Leaves affinity untouched on hybrid P+E CPUs (Windows 11 Thread Director) and >64-thread multi-group CPUs.
    /// </summary>
    public static ulong ComputeWorkerAffinityMask(
        ulong processAffinityMask,
        bool isHybridCpu = false,
        int processorGroupCount = 1)
    {
        if (isHybridCpu || processorGroupCount > 1)
            return processAffinityMask;
        if (System.Numerics.BitOperations.PopCount(processAffinityMask) < 8)
            return processAffinityMask;

        ulong masked = processAffinityMask & ~0b11UL;
        return masked != 0 ? masked : processAffinityMask;
    }

    /// <summary>
    /// Pins the calling compute worker thread off logical CPUs 0 and 1 on homogeneous single-group >= 8-thread CPUs.
    /// Safe no-op on hybrid P+E CPUs, multi-group >64-thread CPUs, non-Windows OSes, or < 8-thread machines.
    /// </summary>
    public void ApplyWorkerAffinityToCurrentThread()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (IsHostHybridCpu || HostProcessorGroupCount > 1) return;
        try
        {
            if (GetProcessAffinityMask(GetCurrentProcess(), out nuint procMask, out _))
            {
                ulong curMask = (ulong)procMask;
                ulong workerMask = ComputeWorkerAffinityMask(curMask, isHybridCpu: false, processorGroupCount: 1);
                if (workerMask != 0 && workerMask != curMask)
                    SetThreadAffinityMask(GetCurrentThread(), (nuint)workerMask);
            }
        }
        catch
        {
            // Safe fallback if affinity is restricted by OS policy or job object
        }
    }

    public bool IsYieldingToForegroundApp => GetPolicy().EnableEcoQos;

    public string CurrentStateSummary
    {
        get
        {
            var state = ProbeActivityState();
            var p = GetPolicyForState(state);
            string label = Profile switch
            {
                PerformanceProfile.Quiet => "Quiet",
                PerformanceProfile.MaxSpeed => state == SystemActivityState.OtherAppOrGame ? "Max Speed (Yielding)" : "Max Speed",
                _ => state switch
                {
                    SystemActivityState.OtherAppOrGame => "Auto (Yielding)",
                    SystemActivityState.SystemIdle => "Auto (Idle)",
                    _ => "Auto"
                }
            };
            return $"{label} · {p.TargetActiveWorkers}/{_totalWorkers} workers";
        }
    }

    public (ThreadPriority Priority, bool EnableEcoQos, int TargetActiveWorkers) GetPolicy()
        => GetPolicyForState(ProbeActivityState());

    private (ThreadPriority Priority, bool EnableEcoQos, int TargetActiveWorkers) GetPolicyForState(SystemActivityState state)
    {
        var prof = Profile;
        if (prof == PerformanceProfile.Quiet)
        {
            int quietWorkers = state == SystemActivityState.OtherAppOrGame
                ? Math.Max(1, _totalWorkers / 3)
                : Math.Max(1, _totalWorkers / 2);
            return (ThreadPriority.Lowest, true, quietWorkers);
        }

        if (state == SystemActivityState.OtherAppOrGame)
        {
            return (ThreadPriority.Lowest, true, Math.Max(1, _totalWorkers / 2));
        }

        if (state == SystemActivityState.SystemIdle || prof == PerformanceProfile.MaxSpeed)
        {
            return (ThreadPriority.Lowest, false, _totalWorkers);
        }

        // Auto + AppFocused: full pool up to ProcessorCount - 2 headroom
        return (ThreadPriority.Lowest, false, Math.Clamp(_totalWorkers, 1, Math.Max(2, Environment.ProcessorCount - 2)));
    }

    /// <summary>
    /// Applies current dynamic priority and Windows 11 EcoQoS to the calling worker thread,
    /// only issuing OS syscalls when state actually changes.
    /// </summary>
    public void ApplyToCurrentThread(ref ThreadPriority lastPriority, ref bool lastEcoQos)
    {
        var (priority, ecoQos, _) = GetPolicy();
        if (priority != lastPriority)
        {
            try { Thread.CurrentThread.Priority = priority; } catch { }
            lastPriority = priority;
        }

        if (ecoQos != lastEcoQos)
        {
            SetCurrentThreadEcoQos(ecoQos);
            lastEcoQos = ecoQos;
        }
    }

    /// <summary>
    /// Dynamic concurrency gate: guarantees at most TargetActiveWorkers execute Lua simultaneously
    /// (zero starvation regardless of which worker is dequeued from the channel), and smoothly
    /// scales up/down within ~50ms whenever the user switches apps, launches a game, or goes idle.
    /// </summary>
    public IDisposable AcquireExecutionSlot(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (_, _, target) = GetPolicy();
            int cur = Volatile.Read(ref _activeWorkers);
            if (cur < target)
            {
                if (Interlocked.CompareExchange(ref _activeWorkers, cur + 1, cur) == cur)
                    return new SlotLease(this);
                continue;
            }
            Thread.Sleep(50);
        }
        ct.ThrowIfCancellationRequested();
        return NoopLease.Instance;
    }

    private sealed class SlotLease : IDisposable
    {
        private DynamicCpuScheduler? _owner;
        public SlotLease(DynamicCpuScheduler owner) => _owner = owner;
        public void Dispose()
        {
            var o = Interlocked.Exchange(ref _owner, null);
            if (o is not null) Interlocked.Decrement(ref o._activeWorkers);
        }
    }

    private sealed class NoopLease : IDisposable
    {
        public static readonly NoopLease Instance = new();
        public void Dispose() { }
    }

    private SystemActivityState ProbeActivityState()
    {
        if (_customProbe is not null)
            return _customProbe();

        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastProbeTick);
        if (now - prev < ProbeIntervalMs)
            return (SystemActivityState)_lastState;

        if (Interlocked.CompareExchange(ref _lastProbeTick, now, prev) != prev)
            return (SystemActivityState)_lastState;

        var computed = ProbeWindowsActivityState();
        _lastState = (int)computed;
        return computed;
    }

    private static SystemActivityState ProbeWindowsActivityState()
    {
        if (!OperatingSystem.IsWindows())
            return SystemActivityState.AppFocused;

        try
        {
            // 1. Check if PoE Drafter itself owns the foreground window
            nint fgHwnd = GetForegroundWindow();
            if (fgHwnd != 0)
            {
                GetWindowThreadProcessId(fgHwnd, out uint fgPid);
                if (fgPid == (uint)Environment.ProcessId)
                    return SystemActivityState.AppFocused;
            }

            // 2. Official Windows game / fullscreen media / presentation detection:
            //    even if keyboard/mouse appear idle (controller play, cutscene, fullscreen video),
            //    yield aggressively so games and media never stutter.
            if (SHQueryUserNotificationState(out int quns) == 0)
            {
                if (quns == QunsRunningD3DFullScreen || quns == QunsBusy || quns == QunsPresentationMode)
                    return SystemActivityState.OtherAppOrGame;
                if (quns == QunsNotPresent)
                    return SystemActivityState.SystemIdle; // Lock screen / screensaver / away
            }

            // 3. No fullscreen game/media active — check if PC has been idle >= 25 seconds
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (GetLastInputInfo(ref lii))
            {
                uint idleMs = unchecked((uint)Environment.TickCount - lii.dwTime);
                if (idleMs >= IdleThresholdMs)
                    return SystemActivityState.SystemIdle;
            }

            // 4. Another app (windowed game, browser, video editor, OBS) is focused & user is active
            return SystemActivityState.OtherAppOrGame;
        }
        catch
        {
            return SystemActivityState.AppFocused;
        }
    }

    private static void SetCurrentThreadEcoQos(bool enable)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var state = new THREAD_POWER_THROTTLING_STATE
            {
                Version = ThreadPowerThrottlingCurrentVersion,
                ControlMask = ThreadPowerThrottlingExecutionSpeed,
                StateMask = enable ? ThreadPowerThrottlingExecutionSpeed : 0u
            };
            SetThreadInformation(
                GetCurrentThread(),
                ThreadPowerThrottling,
                ref state,
                (uint)Marshal.SizeOf<THREAD_POWER_THROTTLING_STATE>());
        }
        catch
        {
            // Older Windows 10 builds without EcoQoS silently ignore and rely on ThreadPriority.Lowest
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct THREAD_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessAffinityMask(
        nint hProcess,
        out nuint lpProcessAffinityMask,
        out nuint lpSystemAffinityMask);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nuint SetThreadAffinityMask(
        nint hThread,
        nuint dwThreadAffinityMask);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadInformation(
        nint hThread,
        int threadInformationClass,
        ref THREAD_POWER_THROTTLING_STATE threadInformation,
        uint threadInformationSize);

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation(
        nint information,
        uint bufferLength,
        out uint returnedLength,
        nint process,
        uint flags);

    private static (bool IsHybrid, int GroupCount) DetectHostTopology()
    {
        if (!OperatingSystem.IsWindows())
            return (false, 1);

        int groups = 1;
        try { groups = Math.Max(1, (int)GetActiveProcessorGroupCount()); } catch { }

        bool isHybrid = false;
        try
        {
            GetSystemCpuSetInformation(0, 0, out uint needed, 0, 0);
            if (needed > 0 && needed < 1024 * 1024)
            {
                nint buf = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (GetSystemCpuSetInformation(buf, needed, out uint actual, 0, 0))
                    {
                        var effClasses = new HashSet<byte>();
                        int offset = 0;
                        while (offset + 32 <= actual)
                        {
                            int entrySize = Marshal.ReadInt32(buf, offset);
                            int entryType = Marshal.ReadInt32(buf, offset + 4);
                            if (entrySize <= 0 || offset + entrySize > actual) break;
                            // CpuSetInformation (type == 0): EfficiencyClass is byte at offset + 18 in SYSTEM_CPU_SET_INFORMATION
                            if (entryType == 0 && entrySize >= 20)
                                effClasses.Add(Marshal.ReadByte(buf, offset + 18));
                            offset += entrySize;
                        }
                        isHybrid = effClasses.Count > 1;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }
        catch
        {
            isHybrid = false;
        }

        return (isHybrid, groups);
    }
}
