using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Host;

public sealed class OverlayWindow : Form, IOverlayCanvas
{
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);

    private const int WS_EX_TRANSPARENT = 0x20;      // clicks pass through
    private const int WS_EX_TOOLWINDOW  = 0x80;      // hide from Alt-Tab
    private const int WS_EX_NOACTIVATE  = 0x08000000; // never steal focus

    private readonly Func<IntPtr> _gameWindow;
    private readonly Action<IOverlayCanvas> _render;
    private Graphics? _g;
    private readonly Font _font = new("Segoe UI", 10f);
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };

    public OverlayWindow(Func<IntPtr> gameWindow, Action<IOverlayCanvas> render)
    {
        _gameWindow = gameWindow;
        _render = render;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;   // magenta pixels become see-through
        DoubleBuffered = true;
        _timer.Tick += (_, _) => { FollowGameWindow(); Invalidate(); };
        _timer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; return cp; }
    }

    private void FollowGameWindow()
    {
        var handle = _gameWindow();
        if (handle != IntPtr.Zero && GetWindowRect(handle, out var r))
        {
            Location = new Point(r.L, r.T);
            Size = new Size(r.R - r.L, r.B - r.T);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _g = e.Graphics;
        _g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit; // avoids magenta fringes
        _render(this);
    }

    // IOverlayCanvas
    public new void Text(float x, float y, string text, uint c = 0xFFFFFFFF)
    { using var b = new SolidBrush(Color.FromArgb((int)c)); _g?.DrawString(text, _font, b, x, y); }

    public void Rect(float x, float y, float w, float h, uint c, bool filled = false)
    {
        if (_g is null) return;
        if (filled) { using var b = new SolidBrush(Color.FromArgb((int)c)); _g.FillRectangle(b, x, y, w, h); }
        else { using var p = new Pen(Color.FromArgb((int)c)); _g.DrawRectangle(p, x, y, w, h); }
    }

    public void Line(float x1, float y1, float x2, float y2, uint c, float t = 1f)
    { using var p = new Pen(Color.FromArgb((int)c), t); _g?.DrawLine(p, x1, y1, x2, y2); }
}