// Lightweight optional CRT scanlines + subtle curved phosphor vignette layered overlay floating over libVLC video.
// Click-through (WS_EX_TRANSPARENT) and redrawn ONLY on resize/toggle (0% CPU overhead during video playback).
using System.Drawing.Drawing2D;

namespace Fruor;

internal sealed class ScanlinesOverlay : LayeredFlyout
{
    private const int WsExTransparent = 0x00000020;
    private float _cornerRadius = 12f;

    public ScanlinesOverlay(Form owner) : base(owner) { }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExTransparent;
            return cp;
        }
    }

    public void SyncBounds(Rectangle screenRectOnDesktop, float cornerRadius)
    {
        bool changed = Math.Abs(_cornerRadius - cornerRadius) > 0.5f || Bounds != screenRectOnDesktop;
        _cornerRadius = cornerRadius;
        if (screenRectOnDesktop.Width <= 0 || screenRectOnDesktop.Height <= 0) return;
        if (Bounds != screenRectOnDesktop) Bounds = screenRectOnDesktop;
        else if (changed && Visible) Redraw();
    }

    protected override void RenderSurface(Graphics g)
    {
        if (Width <= 0 || Height <= 0) return;
        float w = Width, h = Height;
        using GraphicsPath? clip = _cornerRadius > 0.5f ? Rounded(new RectangleF(0, 0, w, h), _cornerRadius) : null;
        if (clip != null) g.SetClip(clip);

        // Subtle horizontal 1968 aperture-grille scanlines (every 3px, ~14% darkening — crisp without dimming video)
        using (var line = new SolidBrush(Color.FromArgb(38, 0, 0, 0)))
            for (int y = 0; y < Height; y += 3) g.FillRectangle(line, 0, y, Width, 1);

        // Soft curved CRT perimeter vignette
        using var gp = new GraphicsPath();
        gp.AddRectangle(new RectangleF(-w * 0.12f, -h * 0.12f, w * 1.24f, h * 1.24f));
        using var vig = new PathGradientBrush(gp)
        {
            CenterColor = Color.FromArgb(0, 0, 0, 0),
            SurroundColors = [Color.FromArgb(62, 0, 0, 0)],
            FocusScales = new PointF(0.68f, 0.62f),
        };
        g.FillRectangle(vig, 0, 0, w, h);
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Clamp(2 * radius, 1f, Math.Max(1f, Math.Min(r.Width, r.Height)));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
