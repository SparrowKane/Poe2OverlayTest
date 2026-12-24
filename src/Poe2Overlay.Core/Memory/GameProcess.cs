using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Poe2Overlay.Core.Memory;

/// <summary>
/// Handle to the game process. Opens with PROCESS_VM_READ, PROCESS_VM_WRITE,
/// PROCESS_VM_OPERATION, and PROCESS_QUERY_INFORMATION, so memory can be read,
/// queried and written.
/// </summary>
public sealed class GameProcess : IDisposable
{
    private IntPtr _handle;

    public Process Process { get; }
    public ProcessModule MainModule { get; }
    public nint BaseAddress => MainModule.BaseAddress;
    public int ModuleSize => MainModule.ModuleMemorySize;

    private GameProcess(Process process, IntPtr handle)
    {
        Process = process;
        _handle = handle;
        MainModule = process.MainModule ?? throw new InvalidOperationException("No main module.");
    }

    /// <summary>True if the most recent <see cref="Attach(IEnumerable{string})"/> call found a matching process but was denied access (e.g. game runs elevated).</summary>
    public static bool LastAttachAccessDenied { get; private set; }

    /// <summary>Process name that triggered <see cref="LastAttachAccessDenied"/>, if any.</summary>
    public static string? LastAttachAccessDeniedProcess { get; private set; }

    public static GameProcess? Attach(string processName) => Attach(new[] { processName });

    /// <summary>Tries each executable name in order and attaches to the first process that can be opened.</summary>
    public static GameProcess? Attach(IEnumerable<string> processNames)
    {
        LastAttachAccessDenied = false;
        LastAttachAccessDeniedProcess = null;

        foreach (var name in processNames)
        {
            GameProcess? attached = null;
            foreach (var proc in Process.GetProcessesByName(name))
            {
                if (attached is null) attached = TryAttach(proc);
                if (!ReferenceEquals(attached?.Process, proc)) proc.Dispose();
            }
            if (attached is not null)
            {
                LastAttachAccessDenied = false;
                LastAttachAccessDeniedProcess = null;
                return attached;
            }
        }
        return null;
    }

    private static GameProcess? TryAttach(Process proc)
    {
        const int ErrorAccessDenied = 5;
        var handle = IntPtr.Zero;
        try
        {
            handle = NativeMethods.OpenProcess(
					NativeMethods.PROCESS_VM_READ | 
					NativeMethods.PROCESS_VM_WRITE | 
					NativeMethods.PROCESS_VM_OPERATION | 
					NativeMethods.PROCESS_QUERY_INFORMATION, 
					false, 
					proc.Id);
            if (handle == IntPtr.Zero)
            {
                if (Marshal.GetLastWin32Error() == ErrorAccessDenied)
                {
                    LastAttachAccessDenied = true;
                    LastAttachAccessDeniedProcess = proc.ProcessName;
                }
                return null;
            }
            return new GameProcess(proc, handle);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            if (ex is Win32Exception { NativeErrorCode: ErrorAccessDenied })
            {
                LastAttachAccessDenied = true;
                LastAttachAccessDeniedProcess = proc.ProcessName;
            }
            // MainModule can throw while the process is starting, exiting, or not accessible. Retry next poll.
            if (handle != IntPtr.Zero) NativeMethods.CloseHandle(handle);
            return null;
        }
    }

    private IntPtr _window;
    private long _windowCheckedAt;

    /// <summary>Main window handle, re-queried about once a second (it is 0 until the window exists).</summary>
    public IntPtr GetWindowHandle()
    {
        var now = Environment.TickCount64;
        if (_window == IntPtr.Zero || now - _windowCheckedAt > 1000)
        {
            _windowCheckedAt = now;
            try { Process.Refresh(); _window = Process.MainWindowHandle; } catch (InvalidOperationException) { _window = IntPtr.Zero; }
        }
        return _window;
    }

    /// <summary>
    /// Screen position and size of a window's client area: the game picture without title bar or borders, which is
    /// what the overlay covers. Null when it cannot be read or is empty (for example while minimised).
    /// </summary>
    public static (int X, int Y, int Width, int Height)? GetClientArea(IntPtr window)
    {
        if (window == IntPtr.Zero || !NativeMethods.GetClientRect(window, out var r)) return null;
        var origin = new NativeMethods.POINT();
        if (!NativeMethods.ClientToScreen(window, ref origin)) return null;
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        return w > 0 && h > 0 ? (origin.X, origin.Y, w, h) : null;
    }

    /// <summary>Size of the monitor a window is on, or null when there is no window.</summary>
    public static (int Width, int Height)? GetMonitorSize(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        const uint nearest = 2; // MONITOR_DEFAULTTONEAREST
        var info = new NativeMethods.MONITORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(window, nearest), ref info)) return null;
        return (info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top);
    }

    /// <summary>Size of the game picture in pixels, matching the overlay's size, so UI and world-to-screen results line up.</summary>
    public (int Width, int Height)? GetWindowSize() =>
        GetClientArea(GetWindowHandle()) is { } area ? (area.Width, area.Height) : null;

    public bool IsAlive => !Process.HasExited;

    /// <summary>The game's exit code, or null while it is running or when it cannot be read.</summary>
    public uint? ExitCode =>
        _handle != IntPtr.Zero && !IsAlive && NativeMethods.GetExitCodeProcess(_handle, out var code) ? code : null;

    public bool TryRead(nint address, Span<byte> destination)
    {
        if (address == 0 || destination.IsEmpty) return false;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var ok = NativeMethods.ReadProcessMemory(_handle, address, ref destination[0], destination.Length, out var read)
                 && read == destination.Length;
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (ms >= SlowReadMs) SlowRead?.Invoke(ms, destination.Length);
        return ok;
    }

    private const double SlowReadMs = 20;

    /// <summary>Told about a single memory read that took 20 ms or more: its time and size in bytes.</summary>
    public Action<double, int>? SlowRead { get; set; }

    /// <summary>Whether the whole range is committed, writable memory right now. Changes nothing.</summary>
    public WriteResult CheckWrite(nint address, int length) =>
        IsAlive ? WriteCheck.Range(address, length, QueryRegion) : WriteResult.NotRunning;

    private MemoryRegion? QueryRegion(long address)
    {
        var infoSize = (nuint)Marshal.SizeOf<NativeMethods.MEMORY_BASIC_INFORMATION>();
        return NativeMethods.VirtualQueryEx(_handle, (IntPtr)address, out var mbi, infoSize) == 0
            ? null
            : new MemoryRegion(mbi.BaseAddress, (long)mbi.RegionSize, mbi.State, mbi.Protect);
    }

    // Internal so that every write from outside Core goes through MemoryReader's fresh address lookup and checks.
    internal WriteResult TryWrite(nint address, ReadOnlySpan<byte> source)
    {
        var check = CheckWrite(address, source.Length);
        if (check != WriteResult.Ok) return check;
        return NativeMethods.WriteProcessMemory(_handle, address, in source[0], source.Length, out var written)
               && written == source.Length
            ? WriteResult.Ok
            : WriteResult.Failed;
    }

    public byte[]? ReadBytes(nint address, int length)
    {
        var buf = new byte[length];
        return TryRead(address, buf) ? buf : null;
    }

    /// <summary>
    /// Lists committed, readable memory regions. With privateOnly, only heap-style
    /// (MEM_PRIVATE) regions are returned, which is where game objects live.
    /// </summary>
    public List<(nint Base, long Size)> ReadableRegions(bool privateOnly)
    {
        const uint MEM_COMMIT = 0x1000;
        const uint MEM_PRIVATE = 0x20000;
        const uint PAGE_GUARD = 0x100;
        const uint READABLE = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
        const long MaxAddress = 0x7FFFFFFEFFFF;

        var result = new List<(nint, long)>();
        var infoSize = (nuint)Marshal.SizeOf<NativeMethods.MEMORY_BASIC_INFORMATION>();
        long address = 0;

        while (address < MaxAddress)
        {
            if (NativeMethods.VirtualQueryEx(_handle, (IntPtr)address, out var mbi, infoSize) == 0) break;

            var size = (long)mbi.RegionSize;
            var readable = mbi.State == MEM_COMMIT
                           && (mbi.Protect & PAGE_GUARD) == 0
                           && (mbi.Protect & READABLE) != 0;
            if (readable && (!privateOnly || mbi.Type == MEM_PRIVATE))
                result.Add((mbi.BaseAddress, size));

            var next = (long)mbi.BaseAddress + size;
            if (size <= 0 || next <= address) break;
            address = next;
        }
        return result;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero) { NativeMethods.CloseHandle(_handle); _handle = IntPtr.Zero; }
    }
}
