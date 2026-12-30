// 1968 CRT power-on (horizontal scan line -> vertical expansion -> phosphor settle) and power-off (vertical collapse
// -> horizontal line -> fading center dot) animation floating cleanly over libVLC's native HWND via UpdateLayeredWindow.
// Click-through (WS_EX_TRANSPARENT) and completely hidden when idle (0% overhead during playback).
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Fruor;

internal sealed class CrtWarmupOverlay : LayeredFlyout
{
    private const int WsExTransparent = 0x00000020;
    private const double PowerOnMs = 540.0;
    private const double PowerOffMs = 340.0;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private bool _isPowerOff;
    private bool _active;
    private long _startTick;
    private double _progress;
    private float _cornerRadius = 12f;
    private Action? _onFinished;

    public bool IsPoweringOff => _active && _isPowerOff;

    public CrtWarmupOverlay(Form owner) : base(owner)
    {
        _timer.Tick += (_, _) => OnFrame();
    }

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
        _cornerRadius = cornerRadius;
        if (screenRectOnDesktop.Width <= 0 || screenRectOnDesktop.Height <= 0) return;
        if (Bounds != screenRectOnDesktop) Bounds = screenRectOnDesktop;
    }

    public void PlayOn(Rectangle screenRectOnDesktop, float cornerRadius)
    {
        _onFinished = null;
        _isPowerOff = false;
        _progress = 0;
        _active = true;
        _startTick = Stopwatch.GetTimestamp();
        SyncBounds(screenRectOnDesktop, cornerRadius);
        if (!Visible) Show();
        Redraw();
        _timer.Start();
    }

    public void PlayOff(Rectangle screenRectOnDesktop, float cornerRadius, Action? onFinished)
    {
        _onFinished = onFinished;
        _isPowerOff = true;
        _progress = 0;
        _active = true;
        _startTick = Stopwatch.GetTimestamp();
        SyncBounds(screenRectOnDesktop, cornerRadius);
        if (!Visible) Show();
        Redraw();
        _timer.Start();
    }

    public void Cancel()
    {
        _timer.Stop();
        _active = false;
        _onFinished = null;
        if (Visible) Hide();
    }

    private void OnFrame()
    {
        if (!_active || IsDisposed) { _timer.Stop(); return; }
        double elapsedMs = (Stopwatch.GetTimestamp() - _startTick) * 1000.0 / Stopwatch.Frequency;
        double dur = _isPowerOff ? PowerOffMs : PowerOnMs;
        _progress = Math.Clamp(elapsedMs / dur, 0.0, 1.0);
        Redraw();

        if (_progress >= 1.0)
        {
            _timer.Stop();
            _active = false;
            Action? cb = _onFinished;
            _onFinished = null;
            if (!_isPowerOff && Visible) Hide();
            cb?.Invoke();
            if (_isPowerOff && !IsDisposed && Visible) Hide();
        }
    }

    protected override void RenderSurface(Graphics g)
    {
        if (!_active || Width <= 0 || Height <= 0) return;
        float w = Width, h = Height;
        float cx = w / 2f, cy = h / 2f;

        using GraphicsPath? clipPath = _cornerRadius > 0.5f ? Rounded(new RectangleF(0, 0, w, h), _cornerRadius) : null;
        if (clipPath != null) g.SetClip(clipPath);

        double p = _progress;
        using var darkGlass = new SolidBrush(Color.FromArgb(255, 8, 10, 12));

        if (!_isPowerOff)
        {
            // POWER ON (540 ms):
            // 0.00 -> 0.28: Black glass; center dot stretches into a glowing full-width horizontal line
            // 0.28 -> 0.78: Horizontal line expands vertically (ease-out cubic) revealing the picture underneath
            // 0.78 -> 1.00: Subtle warm-tube phosphor bloom fades cleanly away
            if (p < 0.28)
            {
                double q = EaseOutCubic(p / 0.28);
                g.FillRectangle(darkGlass, 0, 0, w, h);
                float lineW = Math.Max(8f, (float)(w * q));
                float lineH = 2.2f + (float)((1.0 - q) * 3.5);
                DrawPhosphorLine(g, cx, cy, lineW, lineH, 0.96f);
            }
            else if (p < 0.78)
            {
                double q = EaseOutCubic((p - 0.28) / 0.50);
                float openH = Math.Max(2f, (float)(h * q));
                float topY = cy - openH / 2f;
                float botY = cy + openH / 2f;

                int flashA = ClampAlpha((1.0 - q) * 0.54);
                if (flashA > 0)
                {
                    using var flash = new SolidBrush(Color.FromArgb(flashA, 255, 246, 232));
                    g.FillRectangle(flash, 0, topY, w, openH);
                }

                if (topY > 0) g.FillRectangle(darkGlass, 0, 0, w, topY);
                if (botY < h) g.FillRectangle(darkGlass, 0, botY, w, h - botY);

                float seamA = (float)Math.Max(0.0, (1.0 - q) * 0.92);
                DrawSeamGlow(g, 0, topY, w, seamA);
                DrawSeamGlow(g, 0, botY, w, seamA);
            }
            else
            {
                double q = (p - 0.78) / 0.22;
                int bloomA = ClampAlpha((1.0 - q) * 0.16);
                if (bloomA > 0)
                {
                    using var bloom = new SolidBrush(Color.FromArgb(bloomA, 255, 245, 230));
                    g.FillRectangle(bloom, 0, 0, w, h);
                }
            }
        }
        else
        {
            // POWER OFF (340 ms):
            // 0.00 -> 0.55: Picture collapses vertically into a bright horizontal line
            // 0.55 -> 0.82: Line shrinks horizontally into a glowing center phosphor dot
            // 0.82 -> 1.00: Center dot fades into dark glass
            if (p < 0.55)
            {
                double q = EaseInOutQuad(p / 0.55);
                float openH = Math.Max(2f, (float)(h * (1.0 - q)));
                float topY = cy - openH / 2f;
                float botY = cy + openH / 2f;

                int flashA = ClampAlpha(q * 0.50);
                if (flashA > 0)
                {
                    using var flash = new SolidBrush(Color.FromArgb(flashA, 235, 248, 255));
                    g.FillRectangle(flash, 0, topY, w, openH);
                }

                if (topY > 0) g.FillRectangle(darkGlass, 0, 0, w, topY);
                if (botY < h) g.FillRectangle(darkGlass, 0, botY, w, h - botY);

                float seamA = (float)(0.35 + q * 0.60);
                DrawSeamGlow(g, 0, topY, w, seamA);
                DrawSeamGlow(g, 0, botY, w, seamA);
            }
            else if (p < 0.82)
            {
                double q = EaseOutCubic((p - 0.55) / 0.27);
                g.FillRectangle(darkGlass, 0, 0, w, h);
                float lineW = Math.Max(8f, (float)(w * (1.0 - q)));
                float lineH = 2.5f + (float)(q * 3.0);
                DrawPhosphorLine(g, cx, cy, lineW, lineH, 1.0f);
            }
            else
            {
                double q = (p - 0.82) / 0.18;
                g.FillRectangle(darkGlass, 0, 0, w, h);
                float r = Math.Max(1.5f, (float)(7.5 * (1.0 - q)));
                float halo = r * 3.6f;
                using var gp = new GraphicsPath();
                gp.AddEllipse(cx - halo, cy - halo, halo * 2f, halo * 2f);
                using var pgb = new PathGradientBrush(gp)
                {
                    CenterColor = Color.FromArgb(ClampAlpha(1.0 - q), 255, 252, 245),
                    SurroundColors = [Color.FromArgb(0, 185, 238, 255)],
                };
                g.FillPath(pgb, gp);
            }
        }
    }

    private static void DrawPhosphorLine(Graphics g, float cx, float cy, float lineW, float lineH, float alpha)
    {
        float haloH = Math.Max(10f, lineH * 6.5f);
        var haloRect = new RectangleF(cx - lineW / 2f, cy - haloH, lineW, haloH * 2f);
        using (var br = new LinearGradientBrush(haloRect, Color.Transparent, Color.Transparent, 90f))
        {
            br.InterpolationColors = new ColorBlend
            {
                Positions = [0f, 0.35f, 0.5f, 0.65f, 1f],
                Colors = [
                    Color.FromArgb(0, 155, 220, 255),
                    Color.FromArgb(ClampAlpha(alpha * 0.28), 160, 226, 255),
                    Color.FromArgb(ClampAlpha(alpha), 255, 252, 245),
                    Color.FromArgb(ClampAlpha(alpha * 0.28), 255, 198, 145),
                    Color.FromArgb(0, 110, 200, 255),
                ],
            };
            g.FillRectangle(br, haloRect);
        }
        using var core = new SolidBrush(Color.FromArgb(ClampAlpha(alpha), 255, 255, 255));
        g.FillRectangle(core, cx - lineW / 2f, cy - lineH / 2f, lineW, lineH);
    }

    private static void DrawSeamGlow(Graphics g, float x, float y, float w, float alpha)
    {
        const float half = 8f;
        var rect = new RectangleF(x, y - half, w, half * 2f);
        using var br = new LinearGradientBrush(rect, Color.Transparent, Color.Transparent, 90f);
        br.InterpolationColors = new ColorBlend
        {
            Positions = [0f, 0.5f, 1f],
            Colors = [
                Color.FromArgb(0, 180, 235, 255),
                Color.FromArgb(ClampAlpha(alpha), 255, 244, 225),
                Color.FromArgb(0, 180, 235, 255),
            ],
        };
        g.FillRectangle(br, rect);
    }

    private static double EaseOutCubic(double x) => 1.0 - Math.Pow(1.0 - x, 3.0);
    private static double EaseInOutQuad(double x) => x < 0.5 ? 2.0 * x * x : 1.0 - Math.Pow(-2.0 * x + 2.0, 2.0) / 2.0;
    private static int ClampAlpha(double frac) => Math.Clamp((int)Math.Round(frac * 255.0), 0, 255);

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

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
