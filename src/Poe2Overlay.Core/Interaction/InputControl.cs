using System.Runtime.InteropServices;
using Poe2Overlay.Core.Api;

namespace Poe2Overlay.Core.Interaction;

/// <summary>
/// The one sender every interaction with the game goes through. It counts the owner's presses with Windows input
/// hooks, sends plugin input, and gates plugin memory writes. It only works while the Input Limiter plugin keeps it
/// alive: without that, the owner's input passes untouched and plugin actions are refused.
/// </summary>
public sealed class InputControl
{
    public static InputControl Shared { get; } = new();

    private const long AliveMs = 3000;
    private const uint QuitMessage = 0x0012;
    private const uint TimerMessage = 0x0113;
    private const uint ReinstallMs = 2000;
    private static readonly nint OwnEvent = 0x50324F56; // marks input sent here, which is already counted

    private readonly HashSet<int> _held = new();    // used on the hook thread only
    private readonly HashSet<int> _blocked = new(); // used on the hook thread only
    private HookProc? _keyboardProc, _mouseProc;    // kept so they are not collected while hooked
    private Thread? _thread;
    private nint _keyboardHook, _mouseHook;         // used on the hook thread only
    private uint _threadId;
    private volatile bool _hooked;
    private long _aliveAt = -AliveMs;
    private int _gameProcessId;

    public ActionLimiter Limiter { get; } = new();
    public string? GameLogPath { get; private set; }

    /// <summary>True while input is being counted, so plugin actions are allowed.</summary>
    public bool Active => _hooked && Environment.TickCount64 - Interlocked.Read(ref _aliveAt) < AliveMs;

    public void SetGame(int processId, string? gameFolder)
    {
        _gameProcessId = processId;
        GameLogPath = gameFolder is null ? null : Path.Combine(gameFolder, "logs", "Client.txt");
    }

    public void KeepAlive() => Interlocked.Exchange(ref _aliveAt, Environment.TickCount64);

    public void Start()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => RunHooks(ready)) { IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait(2000);
    }

    public void Stop()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, QuitMessage, 0, 0);
        _thread.Join(2000);
        _thread = null;
    }

    public bool TryPluginAction() => Active && GameInFront() && Limiter.TryPluginAction(Environment.TickCount64);

    /// <summary>Presses and releases a key in the game. False when the game is not in front or the limit is used up.</summary>
    public bool TryTapKey(Keys key)
    {
        if (!GameInFront() || !TryPluginAction()) return false;
        var vk = (ushort)key;
        var scan = (ushort)MapVirtualKey(vk, 0);
        return Send(
            new INPUT { Type = 1, Data = new InputData { Keyboard = new KEYBDINPUT { Vk = vk, Scan = scan, Extra = OwnEvent } } },
            new INPUT { Type = 1, Data = new InputData { Keyboard = new KEYBDINPUT { Vk = vk, Scan = scan, Flags = 2, Extra = OwnEvent } } });
    }

    /// <summary>Clicks where the pointer is. False when the game is not in front or the limit is used up.</summary>
    public bool TryClick(bool right = false)
    {
        if (!GameInFront() || !TryPluginAction()) return false;
        return Send(
            new INPUT { Data = new InputData { Mouse = new MOUSEINPUT { Flags = right ? 0x0008u : 0x0002u, Extra = OwnEvent } } },
            new INPUT { Data = new InputData { Mouse = new MOUSEINPUT { Flags = right ? 0x0010u : 0x0004u, Extra = OwnEvent } } });
    }

    private static bool Send(INPUT down, INPUT up) =>
        SendInput(2, new[] { down, up }, Marshal.SizeOf<INPUT>()) == 2;

    private bool GameInFront()
    {
        var window = GetForegroundWindow();
        if (window == 0) return false;
        GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)_gameProcessId;
    }

    private void RunHooks(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _keyboardProc = Keyboard;
        _mouseProc = Mouse;
        PeekMessage(out _, 0, 0, 0, 0); // creates the message queue, so Stop can post to it
        InstallHooks();
        ready.Set();
        // Windows silently removes a hook that answers too slowly and gives no way to ask, so both are renewed regularly.
        var timer = SetTimer(0, 0, ReinstallMs, 0);
        while (GetMessage(out var message, 0, 0, 0) > 0)
        {
            if (message.Message != TimerMessage) continue;
            RemoveHooks();
            ForgetReleasedKeys();
            InstallHooks();
        }
        KillTimer(0, timer);
        _hooked = false;
        RemoveHooks();
        _held.Clear();
        _blocked.Clear();
    }

    private void InstallHooks()
    {
        var module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(13, _keyboardProc!, module, 0); // WH_KEYBOARD_LL
        _mouseHook = SetWindowsHookEx(14, _mouseProc!, module, 0);       // WH_MOUSE_LL
        _hooked = _keyboardHook != 0 && _mouseHook != 0;
    }

    private void RemoveHooks()
    {
        if (_keyboardHook != 0) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook);
        (_keyboardHook, _mouseHook) = (0, 0);
    }

    // A release missed while a hook was gone would make the next press look like auto-repeat. Refused presses are left
    // alone: Windows does not show them as down.
    private void ForgetReleasedKeys() =>
        _held.RemoveWhere(key => !_blocked.Contains(key)
            && (GetAsyncKeyState(key >= 0x1000 ? key - 0x1000 + 4 : key) & 0x8000) == 0); // side buttons are keys 5 and 6

    private nint Keyboard(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
            if (info.Extra != OwnEvent)
            {
                var down = message is 0x100 or 0x104;
                if (Handle((int)info.Vk, down, CanBlock((int)info.Vk))) return 1;
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private nint Mouse(int code, nint message, nint data)
    {
        if (code >= 0 && message != 0x200) // moving the pointer is not an action
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data);
            if (info.Extra != OwnEvent)
            {
                var x = 0x1000 + (int)(info.MouseData >> 16); // which side button
                var (button, down) = (int)message switch
                {
                    0x201 => (1, true), 0x202 => (1, false),
                    0x204 => (2, true), 0x205 => (2, false),
                    0x207 => (4, true), 0x208 => (4, false),
                    0x20B => (x, true), 0x20C => (x, false),
                    _ => (0, false),
                };
                if (button != 0 && Handle(button, down, true)) return 1;
                // Each wheel notch is one action.
                if ((int)message is 0x20A or 0x20E && Active && GameInFront()
                    && !Limiter.TryOwnerAction(Environment.TickCount64)) return 1;
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    // True when the event must not reach the game.
    private bool Handle(int key, bool down, bool canBlock)
    {
        if (!down)
        {
            _held.Remove(key);
            return _blocked.Remove(key); // the release of a refused press is dropped with it
        }
        if (!_held.Add(key)) return _blocked.Contains(key); // auto-repeat is not another press
        if (!Active || !GameInFront()) return false;
        if (Limiter.TryOwnerAction(Environment.TickCount64) || !canBlock) return false;
        _blocked.Add(key);
        return true;
    }

    // Esc, Tab, Shift, Ctrl, Alt and the Windows keys are never held back.
    private static bool CanBlock(int vk) => vk is not (0x09 or 0x10 or 0x11 or 0x12 or 0x1B or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5));

    private delegate nint HookProc(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint Vk, Scan, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MSLLHOOKSTRUCT { public int X, Y; public uint MouseData, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public nint Window; public uint Message; public nint W, L; public uint Time; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int X, Y; public uint MouseData, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct InputData { [FieldOffset(0)] public MOUSEINPUT Mouse; [FieldOffset(0)] public KEYBDINPUT Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public InputData Data; }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out MSG message, nint window, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out MSG message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint threadId, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint SetTimer(nint window, nint id, uint ms, nint proc);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint window, nint id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
