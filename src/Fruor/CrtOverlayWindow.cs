// Owned transparent WPF overlay window that floats smoothly over libVLC's native HWND (replacing raw Win32 layered
// windows with GPU-composited per-pixel alpha transparency, crisp Per-Monitor DPI, and optional click-through).
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Fruor;

internal abstract class CrtOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    private readonly bool _clickThrough;
    protected readonly OverlayCanvas Canvas;

    protected CrtOverlayWindow(Window owner, bool clickThrough)
    {
        _clickThrough = clickThrough;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Canvas = new OverlayCanvas(RenderSurface);
        Content = Canvas;

        SourceInitialized += (_, _) =>
        {
            nint hwnd = new WindowInteropHelper(this).Handle;
            int ex = GetWindowLong(hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate;
            if (_clickThrough) ex |= WsExTransparent;
            SetWindowLong(hwnd, GwlExStyle, ex);
        };
    }

    public void SyncRect(Rect dipRect)
    {
        if (dipRect.Width <= 0 || dipRect.Height <= 0) return;
        bool changed = Math.Abs(Left - dipRect.Left) > 0.25 || Math.Abs(Top - dipRect.Top) > 0.25
            || Math.Abs(Width - dipRect.Width) > 0.25 || Math.Abs(Height - dipRect.Height) > 0.25;
        if (!changed) return;
        Left = dipRect.Left;
        Top = dipRect.Top;
        Width = dipRect.Width;
        Height = dipRect.Height;
        if (IsVisible) Canvas.InvalidateVisual();
    }

    public void Redraw() => Canvas.InvalidateVisual();

    protected abstract void RenderSurface(DrawingContext dc, double width, double height);

    protected sealed class OverlayCanvas(Action<DrawingContext, double, double> render) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth > 0 && ActualHeight > 0)
                render(dc, ActualWidth, ActualHeight);
        }
    }

    protected static StreamGeometry RoundedRect(Rect r, double radius)
    {
        double rad = Math.Clamp(radius, 0, Math.Min(r.Width, r.Height) / 2.0);
        var g = new StreamGeometry();
        using StreamGeometryContext ctx = g.Open();
        ctx.BeginFigure(new Point(r.Left + rad, r.Top), true, true);
        ctx.LineTo(new Point(r.Right - rad, r.Top), true, false);
        ctx.ArcTo(new Point(r.Right, r.Top + rad), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(r.Right, r.Bottom - rad), true, false);
        ctx.ArcTo(new Point(r.Right - rad, r.Bottom), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(r.Left + rad, r.Bottom), true, false);
        ctx.ArcTo(new Point(r.Left, r.Bottom - rad), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(r.Left, r.Top + rad), true, false);
        ctx.ArcTo(new Point(r.Left + rad, r.Top), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true, false);
        g.Freeze();
        return g;
    }

    protected static SolidColorBrush BrushOf(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    protected static Pen PenOf(byte a, byte r, byte g, byte b, double thickness = 1.0)
    {
        var p = new Pen(BrushOf(a, r, g, b), thickness);
        p.Freeze();
        return p;
    }
}
