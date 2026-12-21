using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Host;

public sealed class OverlayWindow : Form, IOverlayCanvas
{
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint processId);

    private const int WS_EX_TRANSPARENT = 0x20;      // clicks pass through
    private const int WS_EX_TOOLWINDOW  = 0x80;      // hide from Alt-Tab
    private const int WS_EX_NOACTIVATE  = 0x08000000; // never steal focus

    private readonly Func<IntPtr> _gameWindow;
    private readonly Action<IOverlayCanvas> _render;
    private readonly Func<bool> _keepPluginsOnTop;
    private Graphics? _g;
    private bool _gameFocused; // overlay is drawn only while the game is the foreground window
    private readonly Font _font = new("Segoe UI", 10f);

    // Brushes and pens are cached by color (and width), because plugins draw many items every frame.
    // Only used on the UI thread; the cache is emptied at the start of a paint when it gets large.
    private const int MaxCachedDrawObjects = 256;
    private readonly Dictionary<uint, SolidBrush> _brushes = new();
    private readonly Dictionary<(uint Color, float Width), Pen> _pens = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };

    public OverlayWindow(Func<IntPtr> gameWindow, Action<IOverlayCanvas> render, Func<bool>? keepPluginsOnTop = null)
    {
        _gameWindow = gameWindow;
        _render = render;
        _keepPluginsOnTop = keepPluginsOnTop ?? (() => false);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;   // magenta pixels become see-through
        DoubleBuffered = true;
        _timer.Tick += (_, _) =>
        {
            var handle = _gameWindow();
            FollowGameWindow(handle);

            // Repaint every frame while the game has focus, and once more when focus changes so the overlay is
            // either drawn or cleared. While the game is in the background nothing is repainted at all.
            var focused = IsGameForeground(handle) || _keepPluginsOnTop();
            if (focused || focused != _gameFocused)
            {
                _gameFocused = focused;
                Invalidate();
            }
        };
        _timer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; return cp; }
    }

    /// <summary>True while the game's window (or another window of the game's process) is the foreground window.</summary>
    private static bool IsGameForeground(IntPtr gameWindow)
    {
        if (gameWindow == IntPtr.Zero) return false;
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        if (foreground == gameWindow) return true;

        GetWindowThreadProcessId(gameWindow, out var gameProcess);
        GetWindowThreadProcessId(foreground, out var foregroundProcess);
        return gameProcess != 0 && gameProcess == foregroundProcess;
    }

    private void FollowGameWindow(IntPtr handle)
    {
        if (handle != IntPtr.Zero && GetWindowRect(handle, out var r))
        {
            Location = new Point(r.L, r.T);
            Size = new Size(r.R - r.L, r.B - r.T);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // The background (magenta, which is see-through) has already been painted: drawing nothing hides the overlay.
        if (!_gameFocused) return;

        TrimDrawCache();
        _g = e.Graphics;
        _g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit; // avoids magenta fringes
        _render(this);
    }

    private void TrimDrawCache()
    {
        if (_brushes.Count + _pens.Count <= MaxCachedDrawObjects) return;
        foreach (var b in _brushes.Values) b.Dispose();
        foreach (var p in _pens.Values) p.Dispose();
        _brushes.Clear();
        _pens.Clear();
    }

    private SolidBrush GetBrush(uint c)
    {
        if (!_brushes.TryGetValue(c, out var brush)) _brushes[c] = brush = new SolidBrush(Color.FromArgb((int)c));
        return brush;
    }

    private Pen GetPen(uint c, float width)
    {
        if (!_pens.TryGetValue((c, width), out var pen)) _pens[(c, width)] = pen = new Pen(Color.FromArgb((int)c), width);
        return pen;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _font.Dispose();
            foreach (var b in _brushes.Values) b.Dispose();
            foreach (var p in _pens.Values) p.Dispose();
            _brushes.Clear();
            _pens.Clear();
        }
        base.Dispose(disposing);
    }

    // IOverlayCanvas
    public new void Text(float x, float y, string text, uint c = 0xFFFFFFFF)
    { _g?.DrawString(text, _font, GetBrush(c), x, y); }

    public void Rect(float x, float y, float w, float h, uint c, bool filled = false)
    {
        if (_g is null) return;
        if (filled) _g.FillRectangle(GetBrush(c), x, y, w, h);
        else _g.DrawRectangle(GetPen(c, 1f), x, y, w, h);
    }

    public void Line(float x1, float y1, float x2, float y2, uint c, float t = 1f)
    { _g?.DrawLine(GetPen(c, t), x1, y1, x2, y2); }
}