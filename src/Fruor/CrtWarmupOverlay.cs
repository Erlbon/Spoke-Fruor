// 1968 CRT power-on (horizontal scan line -> vertical expansion -> phosphor settle) and power-off (vertical collapse
// -> horizontal line -> fading center dot) animation in pure WPF locked to CompositionTarget.Rendering.
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Fruor;

internal sealed class CrtWarmupOverlay(Window owner) : CrtOverlayWindow(owner, clickThrough: true)
{
    private const double PowerOnMs = 540.0;
    private const double PowerOffMs = 340.0;
    private static readonly Brush DarkGlass = BrushOf(255, 8, 10, 12);

    private bool _isPowerOff;
    private bool _active;
    private bool _subscribed;
    private long _startTick;
    private double _progress;
    private double _cornerRadius = 12;
    private Action? _onFinished;

    public bool IsPoweringOff => _active && _isPowerOff;

    public void SyncBounds(Rect crtDipRect, double cornerRadius)
    {
        _cornerRadius = cornerRadius;
        SyncRect(crtDipRect);
    }

    public void PlayOn(Rect crtDipRect, double cornerRadius)
    {
        _onFinished = null;
        _isPowerOff = false;
        _progress = 0;
        _active = true;
        _startTick = Stopwatch.GetTimestamp();
        SyncBounds(crtDipRect, cornerRadius);
        if (!IsVisible) Show();
        Redraw();
        StartLoop();
    }

    public void PlayOff(Rect crtDipRect, double cornerRadius, Action? onFinished)
    {
        _onFinished = onFinished;
        _isPowerOff = true;
        _progress = 0;
        _active = true;
        _startTick = Stopwatch.GetTimestamp();
        SyncBounds(crtDipRect, cornerRadius);
        if (!IsVisible) Show();
        Redraw();
        StartLoop();
    }

    public void Cancel()
    {
        StopLoop();
        _active = false;
        _onFinished = null;
        if (IsVisible) Hide();
    }

    private void StartLoop()
    {
        if (_subscribed) return;
        _subscribed = true;
        CompositionTarget.Rendering += OnRenderFrame;
    }

    private void StopLoop()
    {
        if (!_subscribed) return;
        _subscribed = false;
        CompositionTarget.Rendering -= OnRenderFrame;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (!_active) { StopLoop(); return; }
        double elapsedMs = (Stopwatch.GetTimestamp() - _startTick) * 1000.0 / Stopwatch.Frequency;
        double dur = _isPowerOff ? PowerOffMs : PowerOnMs;
        _progress = Math.Clamp(elapsedMs / dur, 0.0, 1.0);
        Redraw();

        if (_progress >= 1.0)
        {
            StopLoop();
            _active = false;
            Action? cb = _onFinished;
            _onFinished = null;
            if (!_isPowerOff && IsVisible) Hide();
            cb?.Invoke();
            if (_isPowerOff && IsVisible) Hide();
        }
    }

    protected override void RenderSurface(DrawingContext dc, double w, double h)
    {
        if (!_active || w <= 0 || h <= 0) return;
        double cx = w / 2.0, cy = h / 2.0;

        if (_cornerRadius > 0.5)
            dc.PushClip(RoundedRect(new Rect(0, 0, w, h), _cornerRadius));

        double p = _progress;
        if (!_isPowerOff)
        {
            if (p < 0.28)
            {
                double q = EaseOutCubic(p / 0.28);
                dc.DrawRectangle(DarkGlass, null, new Rect(0, 0, w, h));
                double lineW = Math.Max(8, w * q);
                double lineH = 2.2 + (1.0 - q) * 3.5;
                DrawPhosphorLine(dc, cx, cy, lineW, lineH, 0.96);
            }
            else if (p < 0.78)
            {
                double q = EaseOutCubic((p - 0.28) / 0.50);
                double openH = Math.Max(2, h * q);
                double topY = cy - openH / 2.0;
                double botY = cy + openH / 2.0;
                byte flashA = ClampAlpha((1.0 - q) * 0.54);
                if (flashA > 0) dc.DrawRectangle(BrushOf(flashA, 255, 246, 232), null, new Rect(0, topY, w, openH));
                if (topY > 0) dc.DrawRectangle(DarkGlass, null, new Rect(0, 0, w, topY));
                if (botY < h) dc.DrawRectangle(DarkGlass, null, new Rect(0, botY, w, h - botY));
                double seamA = Math.Max(0, (1.0 - q) * 0.92);
                DrawSeamGlow(dc, 0, topY, w, seamA);
                DrawSeamGlow(dc, 0, botY, w, seamA);
            }
            else
            {
                double q = (p - 0.78) / 0.22;
                byte bloomA = ClampAlpha((1.0 - q) * 0.16);
                if (bloomA > 0) dc.DrawRectangle(BrushOf(bloomA, 255, 245, 230), null, new Rect(0, 0, w, h));
            }
        }
        else
        {
            if (p < 0.55)
            {
                double q = EaseInOutQuad(p / 0.55);
                double openH = Math.Max(2, h * (1.0 - q));
                double topY = cy - openH / 2.0;
                double botY = cy + openH / 2.0;
                byte flashA = ClampAlpha(q * 0.50);
                if (flashA > 0) dc.DrawRectangle(BrushOf(flashA, 235, 248, 255), null, new Rect(0, topY, w, openH));
                if (topY > 0) dc.DrawRectangle(DarkGlass, null, new Rect(0, 0, w, topY));
                if (botY < h) dc.DrawRectangle(DarkGlass, null, new Rect(0, botY, w, h - botY));
                double seamA = 0.35 + q * 0.60;
                DrawSeamGlow(dc, 0, topY, w, seamA);
                DrawSeamGlow(dc, 0, botY, w, seamA);
            }
            else if (p < 0.82)
            {
                double q = EaseOutCubic((p - 0.55) / 0.27);
                dc.DrawRectangle(DarkGlass, null, new Rect(0, 0, w, h));
                double lineW = Math.Max(8, w * (1.0 - q));
                double lineH = 2.5 + q * 3.0;
                DrawPhosphorLine(dc, cx, cy, lineW, lineH, 1.0);
            }
            else
            {
                double q = (p - 0.82) / 0.18;
                dc.DrawRectangle(DarkGlass, null, new Rect(0, 0, w, h));
                double r = Math.Max(1.5, 7.5 * (1.0 - q));
                double halo = r * 3.6;
                var dot = new RadialGradientBrush(
                    Color.FromArgb(ClampAlpha(1.0 - q), 255, 252, 245),
                    Color.FromArgb(0, 185, 238, 255));
                dc.DrawEllipse(dot, null, new Point(cx, cy), halo, halo);
            }
        }

        if (_cornerRadius > 0.5) dc.Pop();
    }

    private static void DrawPhosphorLine(DrawingContext dc, double cx, double cy, double lineW, double lineH, double alpha)
    {
        double haloH = Math.Max(10, lineH * 6.5);
        var halo = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 155, 220, 255), 0),
                new GradientStop(Color.FromArgb(ClampAlpha(alpha * 0.28), 160, 226, 255), 0.35),
                new GradientStop(Color.FromArgb(ClampAlpha(alpha), 255, 252, 245), 0.5),
                new GradientStop(Color.FromArgb(ClampAlpha(alpha * 0.28), 255, 198, 145), 0.65),
                new GradientStop(Color.FromArgb(0, 110, 200, 255), 1),
            },
        };
        dc.DrawRectangle(halo, null, new Rect(cx - lineW / 2.0, cy - haloH, lineW, haloH * 2));
        dc.DrawRectangle(BrushOf(ClampAlpha(alpha), 255, 255, 255), null, new Rect(cx - lineW / 2.0, cy - lineH / 2.0, lineW, lineH));
    }

    private static void DrawSeamGlow(DrawingContext dc, double x, double y, double w, double alpha)
    {
        const double half = 8;
        var seam = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 180, 235, 255), 0),
                new GradientStop(Color.FromArgb(ClampAlpha(alpha), 255, 244, 225), 0.5),
                new GradientStop(Color.FromArgb(0, 180, 235, 255), 1),
            },
        };
        dc.DrawRectangle(seam, null, new Rect(x, y - half, w, half * 2));
    }

    private static double EaseOutCubic(double x) => 1.0 - Math.Pow(1.0 - x, 3.0);
    private static double EaseInOutQuad(double x) => x < 0.5 ? 2.0 * x * x : 1.0 - Math.Pow(-2.0 * x + 2.0, 2.0) / 2.0;
    private static byte ClampAlpha(double frac) => (byte)Math.Clamp((int)Math.Round(frac * 255.0), 0, 255);
}
