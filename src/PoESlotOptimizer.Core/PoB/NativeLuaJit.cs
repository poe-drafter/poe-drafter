using System.Runtime.InteropServices;
using System.Text;

namespace PoESlotOptimizer.Core.PoB;

/// <summary>
/// Minimal P/Invoke wrapper for PoB Community's bundled 64-bit LuaJIT (lua51.dll).
/// Each LuaJitVm instance owns an isolated native lua_State* so multiple VMs run
/// concurrently across .NET threads with zero process-spawning or IPC overhead.
/// </summary>
public sealed class LuaJitVm : IDisposable
{
    private const string LuaDll = "lua51";
    private const int LUA_GLOBALSINDEX = -10002;
    private const int LUA_OK = 0;

    private static readonly object ResolverLock = new();
    private static string? _runtimeDir;
    private static bool _resolverRegistered;

    private IntPtr _L;
    private bool _disposed;

    public static void ConfigureRuntimeDirectory(string runtimeDir)
    {
        lock (ResolverLock)
        {
            _runtimeDir = Path.GetFullPath(runtimeDir);
            if (!_resolverRegistered)
            {
                // Add runtime dir to Windows DLL search path so lua-utf8.dll / zlib1.dll / vcruntime resolve cleanly
                SetDllDirectory(_runtimeDir);
                NativeLibrary.SetDllImportResolver(typeof(LuaJitVm).Assembly, (name, assembly, searchPath) =>
                {
                    if (name == LuaDll && _runtimeDir is not null)
                    {
                        string candidate = Path.Combine(_runtimeDir, "lua51.dll");
                        if (File.Exists(candidate))
                            return NativeLibrary.Load(candidate);
                    }
                    return IntPtr.Zero;
                });
                _resolverRegistered = true;
            }
        }
    }

    public LuaJitVm()
    {
        _L = luaL_newstate();
        if (_L == IntPtr.Zero)
            throw new InvalidOperationException("luaL_newstate() returned NULL.");
        luaL_openlibs(_L);
    }

    public void DoString(string luaCode, string chunkName = "chunk")
    {
        ThrowIfDisposed();
        byte[] bytes = Encoding.UTF8.GetBytes(luaCode);
        int loadStatus = luaL_loadbuffer(_L, bytes, (nuint)bytes.Length, chunkName);
        if (loadStatus != LUA_OK)
        {
            string err = PopString();
            throw new InvalidOperationException($"Lua load error ({chunkName}): {err}");
        }

        int callStatus = lua_pcall(_L, 0, 0, 0);
        if (callStatus != LUA_OK)
        {
            string err = PopString();
            throw new InvalidOperationException($"Lua runtime error ({chunkName}): {err}");
        }
    }

    /// <summary>
    /// Calls a global Lua function `funcName(argString)` and returns its string result.
    /// </summary>
    public string CallGlobalString(string funcName, string arg)
    {
        ThrowIfDisposed();
        lua_getfield(_L, LUA_GLOBALSINDEX, funcName);
        byte[] argBytes = Encoding.UTF8.GetBytes(arg);
        lua_pushlstring(_L, argBytes, (nuint)argBytes.Length);

        int status = lua_pcall(_L, 1, 1, 0);
        string result = PopString();
        if (status != LUA_OK)
            throw new InvalidOperationException($"Lua error in {funcName}: {result}");

        return result;
    }

    private string PopString()
    {
        IntPtr ptr = lua_tolstring(_L, -1, out nuint len);
        string text = ptr == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(ptr, (int)len) ?? "";
        lua_settop(_L, -2); // pop 1
        return text;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed || _L == IntPtr.Zero)
            throw new ObjectDisposedException(nameof(LuaJitVm));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_L != IntPtr.Zero)
        {
            lua_close(_L);
            _L = IntPtr.Zero;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr luaL_newstate();

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void luaL_openlibs(IntPtr L);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void lua_close(IntPtr L);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int luaL_loadbuffer(
        IntPtr L,
        [In] byte[] buff,
        nuint sz,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int lua_pcall(IntPtr L, int nargs, int nresults, int errfunc);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void lua_getfield(
        IntPtr L,
        int idx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string k);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void lua_pushlstring(IntPtr L, [In] byte[] s, nuint len);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr lua_tolstring(IntPtr L, int idx, out nuint len);

    [DllImport(LuaDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void lua_settop(IntPtr L, int idx);
}
