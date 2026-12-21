namespace Poe2Overlay.Core.Api;

/// <summary>
/// Virtual-key codes. Names and values match System.Windows.Forms.Keys (and Win32 VK_*), so ExileCore plugins
/// only need to change their using directive. Only the commonly used keys are listed; any other code can be
/// cast: (Keys)0xBA.
/// </summary>
public enum Keys
{
    None = 0,
    LButton = 0x01, RButton = 0x02, MButton = 0x04,
    Back = 0x08, Tab = 0x09, Enter = 0x0D,
    ShiftKey = 0x10, ControlKey = 0x11, Menu = 0x12, // Menu is the Alt key
    Pause = 0x13, CapsLock = 0x14, Escape = 0x1B, Space = 0x20,
    PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24,
    Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
    Insert = 0x2D, Delete = 0x2E,
    D0 = 0x30, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    A = 0x41, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    NumPad0 = 0x60, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5, NumPad6, NumPad7, NumPad8, NumPad9,
    F1 = 0x70, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
}
