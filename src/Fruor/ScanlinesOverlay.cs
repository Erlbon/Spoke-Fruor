// Lightweight optional CRT scanlines + subtle curved phosphor vignette WPF overlay over libVLC video.
// Click-through (WS_EX_TRANSPARENT) and redrawn ONLY on resize/toggle (0% CPU overhead during video playback).
using System.Windows;
using System.Windows.Media;

namespace Fruor;

internal sealed class ScanlinesOverlay(Window owner) : CrtOverlayWindow(owner, clickThrough: true)
{
    private static readonly Brush ScanBrush = BrushOf(38, 0, 0, 0);
    private static readonly RadialGradientBrush Vignette = MakeVignette();

    private double _cornerRadius = 12;

    public void SyncBounds(Rect crtDipRect, double cornerRadius)
    {
        bool changed = Math.Abs(_cornerRadius - cornerRadius) > 0.25;
        _cornerRadius = cornerRadius;
        SyncRect(crtDipRect);
        if (changed && IsVisible) Redraw();
    }

    protected override void RenderSurface(DrawingContext dc, double width, double height)
    {
        if (_cornerRadius > 0.5)
            dc.PushClip(RoundedRect(new Rect(0, 0, width, height), _cornerRadius));

        for (double y = 0; y < height; y += 3)
            dc.DrawRectangle(ScanBrush, null, new Rect(0, y, width, 1));

        dc.DrawRectangle(Vignette, null, new Rect(0, 0, width, height));

        if (_cornerRadius > 0.5) dc.Pop();
    }

    private static RadialGradientBrush MakeVignette()
    {
        var b = new RadialGradientBrush
        {
            RadiusX = 0.72,
            RadiusY = 0.68,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.58),
                new GradientStop(Color.FromArgb(62, 0, 0, 0), 1.0),
            },
        };
        b.Freeze();
        return b;
    }
}
