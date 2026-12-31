// Pure WPF translucent flyouts floating cleanly over libVLC's HWND:
// - ChannelFlyout: wide vertical round-dot raster channel list + Favourites star + Full TV Guide EPG view
// - ControlFlyout: 5 vertical translucent sliders (VOL + Mute, BRIT, CONT, SAT, GLASS 0-100%)
// - PlayerFlyout: full-width black/translucent transport bar above | R O D A | (Prev | Play/Pause | Stop | Next, seek bar, Fill, Fullscreen)
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Fruor;

internal static class FlyoutChrome
{
    public static readonly Typeface UiBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    public static readonly Typeface UiSemi = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static readonly Typeface UiReg = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface MonoBold = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    public static readonly Typeface MonoReg = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public static SolidColorBrush B(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    public static Pen P(byte a, byte r, byte g, byte b, double thickness = 1.0, bool roundCap = false)
    {
        var p = new Pen(B(a, r, g, b), thickness);
        if (roundCap) { p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; p.LineJoin = PenLineJoin.Round; }
        p.Freeze();
        return p;
    }

    public static void DrawBarMenu(DrawingContext dc, Rect r, string label, bool hover, bool active, double fontSize, double dpi)
    {
        if (hover || active)
            dc.DrawRectangle(active ? B(85, 34, 118, 145) : B(65, 255, 255, 255), null, new Rect(r.X + 2, r.Y + 1, Math.Max(0, r.Width - 4), Math.Max(0, r.Height - 2)));

        Pen barPen = active ? P(245, 112, 232, 252, 1.3) : hover ? P(230, 235, 240, 244, 1.3) : P(165, 198, 194, 184, 1.3);
        Brush txtBrush = active ? B(255, 214, 252, 255) : hover ? Brushes.White : B(238, 234, 224, 224);
        double y0 = r.Top + 3, y1 = r.Bottom - 3;
        dc.DrawLine(barPen, new Point(r.Left + 2, y0), new Point(r.Left + 2, y1));
        dc.DrawLine(barPen, new Point(r.Right - 2, y0), new Point(r.Right - 2, y1));

        var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, UiBold, fontSize, txtBrush, dpi);
        var ftShadow = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, UiBold, fontSize, B(180, 0, 0, 0), dpi);
        double tx = r.Left + (r.Width - ft.Width) / 2.0;
        double ty = r.Top + (r.Height - ft.Height) / 2.0;
        dc.DrawText(ftShadow, new Point(tx + 0.7, ty + 0.7));
        dc.DrawText(ft, new Point(tx, ty));
    }
}

internal sealed class ChannelFlyout : CrtOverlayWindow
{
    private const double HeaderH = 26;
    private const double EpgBarH = 38;

    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private IReadOnlyList<EpgItem> _epg = Array.Empty<EpgItem>();
    private int _activeIndex;
    private int _scrollTop;
    private int _hoverRow = -1;
    private int _epgScroll;
    private bool _glowing = true;
    private bool _favMode;
    private bool _starred;
    private bool _guideMode;
    private int _glassAlpha = 178;
    private string? _hoverBtn;

    public event Action<int>? TuneRequested;
    public event Action? FavModeRequested;
    public event Action? FavToggleRequested;
    public event Action? GuideModeChanged;

    public ChannelFlyout(Window owner) : base(owner, clickThrough: false)
    {
        Canvas.MouseMove += OnCanvasMove;
        Canvas.MouseLeave += (_, _) => { _hoverRow = -1; _hoverBtn = null; Cursor = Cursors.Arrow; Redraw(); };
        Canvas.MouseLeftButtonDown += OnCanvasClick;
        Canvas.MouseWheel += OnCanvasWheel;
    }

    public bool IsGlowing => _glowing;
    public bool GuideMode => _guideMode;
    public bool HasEpg => _epg.Count > 0;

    public void SetGlassAlpha(int alpha)
    {
        int clamped = Math.Clamp(alpha, 0, 255);
        if (_glassAlpha == clamped) return;
        _glassAlpha = clamped;
        if (IsVisible) Redraw();
    }

    public void SetGlowing(bool glowing)
    {
        _glowing = glowing;
        if (IsVisible) Redraw();
    }

    public void SetFavState(bool favMode, bool starred)
    {
        _favMode = favMode;
        _starred = starred;
        if (IsVisible) Redraw();
    }

    public void SetEpg(IReadOnlyList<EpgItem> items)
    {
        _epg = items ?? Array.Empty<EpgItem>();
        _epgScroll = 0;
        if (_epg.Count == 0 && _guideMode)
        {
            _guideMode = false;
            GuideModeChanged?.Invoke();
        }
        if (IsVisible) Redraw();
    }

    public bool ToggleGuideMode()
    {
        if (_epg.Count == 0 && !_guideMode) return false;
        _guideMode = !_guideMode;
        _epgScroll = 0;
        GuideModeChanged?.Invoke();
        if (IsVisible) Redraw();
        return _guideMode;
    }

    public void UpdateData(IReadOnlyList<string> channels, int activeIndex)
    {
        _channels = channels;
        _activeIndex = Math.Clamp(activeIndex, 0, Math.Max(0, channels.Count - 1));
        EnsureVisible();
        if (IsVisible) Redraw();
    }

    public void SetActive(int activeIndex)
    {
        if (_channels.Count == 0) return;
        _activeIndex = Math.Clamp(activeIndex, 0, _channels.Count - 1);
        EnsureVisible();
        if (IsVisible) Redraw();
    }

    private int VisibleRows => Math.Clamp((int)((Math.Max(100, ActualHeight - HeaderH - (_epg.Count > 0 && !_guideMode ? EpgBarH : 0) - 8) - 24) / 22.0), 6, 26);

    private void EnsureVisible()
    {
        int vr = VisibleRows;
        if (_channels.Count <= vr) { _scrollTop = 0; return; }
        if (_activeIndex < _scrollTop) _scrollTop = _activeIndex;
        else if (_activeIndex >= _scrollTop + vr) _scrollTop = _activeIndex - vr + 1;
        _scrollTop = Math.Clamp(_scrollTop, 0, Math.Max(0, _channels.Count - vr));
    }

    private Rect FavTabRect(double w) => new(6, 4, 54, HeaderH - 6);
    private Rect StarBtnRect(double w) => new(64, 4, 24, HeaderH - 6);
    private Rect GuideTabRect(double w) => new(Math.Max(94, w - 66), 4, 60, HeaderH - 6);

    private Rect MatrixArea(double w, double h)
    {
        double bottom = (!_guideMode && _epg.Count > 0) ? EpgBarH + 4 : 4;
        return new Rect(4, HeaderH + 2, Math.Max(20, w - 8), Math.Max(40, h - HeaderH - bottom - 2));
    }

    private void OnCanvasMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(Canvas);
        double w = Canvas.ActualWidth, h = Canvas.ActualHeight;
        string? btn = null;
        if (FavTabRect(w).Contains(p)) btn = "fav";
        else if (StarBtnRect(w).Contains(p)) btn = "star";
        else if (_epg.Count > 0 && GuideTabRect(w).Contains(p)) btn = "guide";

        int row = -1;
        if (btn == null && !_guideMode)
        {
            Rect area = MatrixArea(w, h);
            if (area.Contains(p))
            {
                int vr = VisibleRows;
                int shown = Math.Min(vr, Math.Max(0, _channels.Count - _scrollTop));
                row = DotMatrix.HitRow(area, p.Y, shown, vr);
            }
        }

        if (btn != _hoverBtn || row != _hoverRow)
        {
            _hoverBtn = btn;
            _hoverRow = row;
            Cursor = (btn != null || row >= 0) ? Cursors.Hand : Cursors.Arrow;
            Redraw();
        }
    }

    private void OnCanvasClick(object sender, MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(Canvas);
        double w = Canvas.ActualWidth, h = Canvas.ActualHeight;
        if (FavTabRect(w).Contains(p)) { FavModeRequested?.Invoke(); return; }
        if (StarBtnRect(w).Contains(p)) { FavToggleRequested?.Invoke(); return; }
        if (_epg.Count > 0 && GuideTabRect(w).Contains(p)) { ToggleGuideMode(); return; }
        if (!_guideMode)
        {
            Rect area = MatrixArea(w, h);
            if (area.Contains(p))
            {
                int vr = VisibleRows;
                int shown = Math.Min(vr, Math.Max(0, _channels.Count - _scrollTop));
                int row = DotMatrix.HitRow(area, p.Y, shown, vr);
                if (row >= 0) TuneRequested?.Invoke(_scrollTop + row);
            }
        }
    }

    private void OnCanvasWheel(object sender, MouseWheelEventArgs e)
    {
        int step = e.Delta > 0 ? -2 : 2;
        if (_guideMode)
        {
            _epgScroll = Math.Clamp(_epgScroll + (e.Delta > 0 ? -1 : 1), 0, Math.Max(0, _epg.Count - 1));
            Redraw();
            return;
        }
        int maxTop = Math.Max(0, _channels.Count - VisibleRows);
        int next = Math.Clamp(_scrollTop + step, 0, maxTop);
        if (next != _scrollTop) { _scrollTop = next; Redraw(); }
    }

    protected override void RenderSurface(DrawingContext dc, double w, double h)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        byte bgA = (byte)_glassAlpha;
        var panelRect = new Rect(0.5, 0.5, Math.Max(1, w - 1), Math.Max(1, h - 1));
        Brush bg = _glowing ? FlyoutChrome.B(bgA, 8, 12, 16) : FlyoutChrome.B((byte)Math.Clamp(_glassAlpha + 35, 0, 245), 220, 218, 212);
        Pen rim = _glowing ? FlyoutChrome.P(145, 92, 194, 224, 1.0) : FlyoutChrome.P(160, 88, 86, 80, 1.0);
        dc.DrawGeometry(bg, rim, RoundedRect(panelRect, 6));

        // Top utility strip: | FAV | ★ | ... | GUIDE |
        FlyoutChrome.DrawBarMenu(dc, FavTabRect(w), _favMode ? "ALL" : "FAV", _hoverBtn == "fav", _favMode, 9.5, dpi);
        var starFt = new FormattedText(_starred ? "★" : "☆", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiBold, 13.5,
            _starred ? FlyoutChrome.B(255, 255, 196, 72) : _hoverBtn == "star" ? Brushes.White : FlyoutChrome.B(180, 188, 196, 204), dpi);
        Rect sr = StarBtnRect(w);
        dc.DrawText(starFt, new Point(sr.Left + (sr.Width - starFt.Width) / 2.0, sr.Top + (sr.Height - starFt.Height) / 2.0));

        if (_epg.Count > 0)
            FlyoutChrome.DrawBarMenu(dc, GuideTabRect(w), _guideMode ? "LIST" : "GUIDE", _hoverBtn == "guide", _guideMode, 9.5, dpi);

        dc.DrawLine(FlyoutChrome.P(70, 120, 190, 215, 1.0), new Point(6, HeaderH), new Point(w - 6, HeaderH));

        if (_guideMode && _epg.Count > 0)
        {
            RenderGuide(dc, new Rect(8, HeaderH + 6, Math.Max(20, w - 16), Math.Max(20, h - HeaderH - 12)), dpi);
            return;
        }

        int vr = VisibleRows;
        EnsureVisible();
        DotMatrix.Draw(dc, MatrixArea(w, h), _channels, _activeIndex, _scrollTop, _hoverRow, true, _glowing, vr, drawBackdrop: false);

        if (_epg.Count > 0)
        {
            double barY = h - EpgBarH - 2;
            dc.DrawLine(FlyoutChrome.P(70, 120, 190, 215, 1.0), new Point(6, barY), new Point(w - 6, barY));
            EpgItem now = _epg[0];
            string nowText = $"NOW {now.Start} {now.Title}";
            var ftNow = new FormattedText(nowText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiSemi, 10.5,
                _glowing ? FlyoutChrome.B(245, 255, 204, 108) : FlyoutChrome.B(240, 160, 28, 22), dpi) { MaxTextWidth = Math.Max(20, w - 16), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(ftNow, new Point(8, barY + 4));

            if (_epg.Count > 1)
            {
                string nextText = $"NEXT {_epg[1].Start} {_epg[1].Title}";
                var ftNext = new FormattedText(nextText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiReg, 9.5,
                    _glowing ? FlyoutChrome.B(195, 160, 212, 228) : FlyoutChrome.B(210, 40, 44, 48), dpi) { MaxTextWidth = Math.Max(20, w - 16), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(ftNext, new Point(8, barY + 19));
            }
        }
    }

    private void RenderGuide(DrawingContext dc, Rect area, double dpi)
    {
        dc.PushClip(new RectangleGeometry(area));
        double y = area.Top;
        for (int i = _epgScroll; i < _epg.Count && y < area.Bottom; i++)
        {
            EpgItem item = _epg[i];
            bool isNow = i == 0;
            string hdr = $"{item.Start}–{item.End}  {item.Title}";
            var ftTitle = new FormattedText(hdr, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiBold, 11,
                isNow ? FlyoutChrome.B(255, 255, 206, 98) : FlyoutChrome.B(240, 168, 232, 248), dpi) { MaxTextWidth = area.Width, MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(ftTitle, new Point(area.Left, y));
            y += ftTitle.Height + 2;

            if (isNow && item.Pct > 0)
            {
                double pw = area.Width;
                dc.DrawRectangle(FlyoutChrome.B(70, 90, 140, 160), null, new Rect(area.Left, y, pw, 3));
                dc.DrawRectangle(FlyoutChrome.B(230, 255, 198, 86), null, new Rect(area.Left, y, pw * Math.Clamp(item.Pct, 0, 1), 3));
                y += 6;
            }
            if (!string.IsNullOrWhiteSpace(item.Desc))
            {
                var ftDesc = new FormattedText(item.Desc, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiReg, 10,
                    FlyoutChrome.B(195, 212, 224, 234), dpi) { MaxTextWidth = area.Width, MaxLineCount = 3, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(ftDesc, new Point(area.Left, y));
                y += ftDesc.Height + 6;
            }
            else y += 5;

            dc.DrawLine(FlyoutChrome.P(40, 130, 180, 205, 1.0), new Point(area.Left, y), new Point(area.Right, y));
            y += 6;
        }
        dc.Pop();
    }
}

internal sealed class ControlFlyout : CrtOverlayWindow
{
    private sealed class SliderSpec
    {
        public string Label { get; init; } = "";
        public float Min { get; init; }
        public float Max { get; init; }
        public float Default { get; init; }
        public float Value { get; set; }
    }

    private readonly SliderSpec[] _sliders =
    [
        new() { Label = "VOL", Min = 0f, Max = 100f, Default = 85f, Value = 85f },
        new() { Label = "BRIT", Min = 0.4f, Max = 1.8f, Default = 1.0f, Value = 1.0f },
        new() { Label = "CONT", Min = 0.4f, Max = 1.8f, Default = 1.0f, Value = 1.0f },
        new() { Label = "SAT", Min = 0.0f, Max = 2.0f, Default = 1.0f, Value = 1.0f },
        new() { Label = "GLASS", Min = 0.0f, Max = 1.0f, Default = 0.70f, Value = 0.70f },
    ];

    private int _glassAlpha = 178;
    private int _dragIndex = -1;
    private int _hoverIndex = -1;
    private bool _muted;

    public event Action<float, float, float>? PictureChanged;
    public event Action<int>? VolumeChanged;
    public event Action? MuteToggled;
    public event Action<int, int>? GlassChanged;

    public ControlFlyout(Window owner) : base(owner, clickThrough: false)
    {
        Width = 232;
        Height = 172;
        Canvas.MouseLeftButtonDown += OnDown;
        Canvas.MouseMove += OnMove;
        Canvas.MouseLeftButtonUp += OnUp;
        Canvas.MouseLeave += (_, _) => { if (_dragIndex < 0) { _hoverIndex = -1; Cursor = Cursors.Arrow; Redraw(); } };
        Canvas.MouseRightButtonDown += OnRightClick;
    }

    public int GlassPercent => (int)Math.Round(_sliders[4].Value * 100);

    public void SetGlassAlpha(int alpha)
    {
        _glassAlpha = Math.Clamp(alpha, 0, 255);
        if (IsVisible) Redraw();
    }

    public void SetGlassPercent(int percent)
    {
        _sliders[4].Value = Math.Clamp(percent, 0, 100) / 100f;
        _glassAlpha = (int)Math.Round(255 * (1.0 - _sliders[4].Value * 0.85));
        if (IsVisible) Redraw();
    }

    public void ResetPicture()
    {
        for (int i = 1; i <= 3; i++) _sliders[i].Value = _sliders[i].Default;
        PictureChanged?.Invoke(_sliders[1].Value, _sliders[2].Value, _sliders[3].Value);
        if (IsVisible) Redraw();
    }

    public void SetMuted(bool muted)
    {
        if (_muted == muted) return;
        _muted = muted;
        if (IsVisible) Redraw();
    }

    private (double TrackTop, double TrackBottom) TrackRange(double h) => (28, Math.Max(48, h - 26));

    private double ColCenter(int i, double w)
    {
        double pad = 16;
        double step = (w - pad * 2) / _sliders.Length;
        return pad + step * (i + 0.5);
    }

    private int HitColumn(Point p, double w)
    {
        double pad = 10;
        if (p.X < pad || p.X > w - pad) return -1;
        int idx = (int)((p.X - pad) / ((w - pad * 2) / _sliders.Length));
        return Math.Clamp(idx, 0, _sliders.Length - 1);
    }

    private void UpdateSliderFromY(int idx, double y, double h)
    {
        var (top, bot) = TrackRange(h);
        double frac = 1.0 - Math.Clamp((y - top) / Math.Max(1, bot - top), 0.0, 1.0);
        SliderSpec s = _sliders[idx];
        s.Value = (float)(s.Min + frac * (s.Max - s.Min));
        if (idx == 0) VolumeChanged?.Invoke((int)Math.Round(s.Value));
        else if (idx is >= 1 and <= 3) PictureChanged?.Invoke(_sliders[1].Value, _sliders[2].Value, _sliders[3].Value);
        else if (idx == 4)
        {
            int pct = (int)Math.Round(s.Value * 100);
            int alpha = (int)Math.Round(255 * (1.0 - s.Value * 0.85));
            _glassAlpha = alpha;
            GlassChanged?.Invoke(alpha, pct);
        }
        Redraw();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(Canvas);
        double w = Canvas.ActualWidth, h = Canvas.ActualHeight;
        int col = HitColumn(p, w);
        if (col < 0) return;
        if (col == 0 && p.Y > h - 24)
        {
            MuteToggled?.Invoke();
            return;
        }
        if (e.ClickCount == 2)
        {
            _sliders[col].Value = _sliders[col].Default;
            UpdateSliderFromY(col, TrackRange(h).TrackBottom - ((_sliders[col].Default - _sliders[col].Min) / (_sliders[col].Max - _sliders[col].Min)) * (TrackRange(h).TrackBottom - TrackRange(h).TrackTop), h);
            return;
        }
        _dragIndex = col;
        Canvas.CaptureMouse();
        UpdateSliderFromY(col, p.Y, h);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(Canvas);
        double w = Canvas.ActualWidth, h = Canvas.ActualHeight;
        if (_dragIndex >= 0) { UpdateSliderFromY(_dragIndex, p.Y, h); return; }
        int col = HitColumn(p, w);
        if (col != _hoverIndex)
        {
            _hoverIndex = col;
            Cursor = col >= 0 ? Cursors.Hand : Cursors.Arrow;
            Redraw();
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragIndex >= 0) { _dragIndex = -1; Canvas.ReleaseMouseCapture(); }
    }

    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        int col = HitColumn(e.GetPosition(Canvas), Canvas.ActualWidth);
        if (col == 0) MuteToggled?.Invoke();
        else if (col is >= 1 and <= 3) ResetPicture();
    }

    protected override void RenderSurface(DrawingContext dc, double w, double h)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawGeometry(FlyoutChrome.B((byte)_glassAlpha, 8, 12, 16), FlyoutChrome.P(145, 92, 194, 224, 1.0),
            RoundedRect(new Rect(0.5, 0.5, w - 1, h - 1), 6));

        var (top, bot) = TrackRange(h);
        for (int i = 0; i < _sliders.Length; i++)
        {
            SliderSpec s = _sliders[i];
            double cx = ColCenter(i, w);
            double frac = Math.Clamp((s.Value - s.Min) / Math.Max(0.0001f, s.Max - s.Min), 0, 1);
            double knobY = bot - frac * (bot - top);
            bool active = i == _dragIndex || i == _hoverIndex;
            bool isMutedVol = i == 0 && _muted;

            // Top readout
            string valTxt = i == 0 ? (isMutedVol ? "MUTE" : $"{(int)Math.Round(s.Value)}")
                : i == 4 ? $"{(int)Math.Round(s.Value * 100)}%"
                : $"{(int)Math.Round((s.Value - s.Default) * 100):+0;-0;0}";
            var ftVal = new FormattedText(valTxt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.MonoBold, 9.5,
                isMutedVol ? FlyoutChrome.B(255, 255, 118, 96) : active ? FlyoutChrome.B(255, 168, 242, 255) : FlyoutChrome.B(205, 192, 212, 222), dpi);
            dc.DrawText(ftVal, new Point(cx - ftVal.Width / 2.0, 8));

            // Track groove + neon fill
            dc.DrawLine(FlyoutChrome.P(115, 70, 90, 102, 4, roundCap: true), new Point(cx, top), new Point(cx, bot));
            Brush fillCol = isMutedVol ? FlyoutChrome.B(180, 180, 80, 72) : i == 0 ? FlyoutChrome.B(240, 255, 196, 84) : FlyoutChrome.B(240, 98, 224, 248);
            var fillPen = new Pen(fillCol, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            fillPen.Freeze();
            dc.DrawLine(fillPen, new Point(cx, bot), new Point(cx, knobY));

            // Horizontal metallic thumb cap
            var thumb = new Rect(cx - 10, knobY - 4, 20, 8);
            dc.DrawGeometry(active ? FlyoutChrome.B(255, 242, 248, 252) : FlyoutChrome.B(240, 204, 214, 222),
                FlyoutChrome.P(200, 30, 40, 48, 1.0), RoundedRect(thumb, 3));

            // Bottom label
            var ftLbl = new FormattedText(s.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiBold, 9.0,
                active ? Brushes.White : FlyoutChrome.B(200, 198, 206, 212), dpi);
            dc.DrawText(ftLbl, new Point(cx - ftLbl.Width / 2.0, h - 19));
        }
    }
}

internal sealed class PlayerFlyout : CrtOverlayWindow
{
    private int _glassAlpha = 178;
    private bool _playing;
    private bool _paused;
    private bool _seekable;
    private bool _fillActive = true;
    private string? _title;
    private double _position;
    private double _length;
    private string? _hover;
    private bool _scrubbing;

    public event Action? PlayPauseRequested;
    public event Action? StopRequested;
    public event Action? PreviousRequested;
    public event Action? NextRequested;
    public event Action<double>? SeekRequested;
    public event Action<double>? SeekDeltaRequested;
    public event Action? FillToggled;
    public event Action? FullscreenRequested;

    public PlayerFlyout(Window owner) : base(owner, clickThrough: false)
    {
        Height = 52;
        Canvas.MouseMove += OnMove;
        Canvas.MouseLeave += (_, _) => { if (!_scrubbing) { _hover = null; Cursor = Cursors.Arrow; Redraw(); } };
        Canvas.MouseLeftButtonDown += OnDown;
        Canvas.MouseLeftButtonUp += (_, _) => { if (_scrubbing) { _scrubbing = false; Canvas.ReleaseMouseCapture(); } };
        Canvas.MouseWheel += (_, e) => { if (_seekable) SeekDeltaRequested?.Invoke(e.Delta > 0 ? 10 : -10); };
    }

    public void SetGlassAlpha(int alpha)
    {
        _glassAlpha = Math.Clamp(alpha, 0, 255);
        if (IsVisible) Redraw();
    }

    public void UpdatePlayback(bool playing, bool paused, string? title, double position, double length, bool seekable)
    {
        _playing = playing;
        _paused = paused;
        _title = title;
        _position = position;
        _length = length;
        _seekable = seekable;
        if (IsVisible) Redraw();
    }

    public void SetFillActive(bool fill)
    {
        _fillActive = fill;
        if (IsVisible) Redraw();
    }

    private Rect PrevRect => new(10, 10, 28, 32);
    private Rect PlayRect => new(40, 10, 32, 32);
    private Rect StopRect => new(74, 10, 28, 32);
    private Rect NextRect => new(104, 10, 28, 32);
    private Rect FullRect(double w) => new(w - 38, 10, 28, 32);
    private Rect FillRect(double w) => new(w - 70, 10, 28, 32);
    private Rect SeekTrackRect(double w) => new(146, 28, Math.Max(40, w - 230), 14);

    private string? Hit(Point p, double w)
    {
        if (PrevRect.Contains(p)) return "prev";
        if (PlayRect.Contains(p)) return "play";
        if (StopRect.Contains(p)) return "stop";
        if (NextRect.Contains(p)) return "next";
        if (FillRect(w).Contains(p)) return "fill";
        if (FullRect(w).Contains(p)) return "full";
        if (_seekable && _length > 0 && SeekTrackRect(w).Contains(p)) return "seek";
        return null;
    }

    private void SeekFromX(double x, double w)
    {
        if (!_seekable || _length <= 0) return;
        Rect tr = SeekTrackRect(w);
        double frac = Math.Clamp((x - tr.Left) / Math.Max(1, tr.Width), 0, 1);
        _position = frac * _length;
        SeekRequested?.Invoke(_position);
        Redraw();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(Canvas);
        double w = Canvas.ActualWidth;
        switch (Hit(p, w))
        {
            case "prev": PreviousRequested?.Invoke(); break;
            case "play": PlayPauseRequested?.Invoke(); break;
            case "stop": StopRequested?.Invoke(); break;
            case "next": NextRequested?.Invoke(); break;
            case "fill": FillToggled?.Invoke(); break;
            case "full": FullscreenRequested?.Invoke(); break;
            case "seek":
                _scrubbing = true;
                Canvas.CaptureMouse();
                SeekFromX(p.X, w);
                break;
        }
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(Canvas);
        double w = Canvas.ActualWidth;
        if (_scrubbing) { SeekFromX(p.X, w); return; }
        string? h = Hit(p, w);
        if (h != _hover)
        {
            _hover = h;
            Cursor = h != null ? Cursors.Hand : Cursors.Arrow;
            Redraw();
        }
    }

    protected override void RenderSurface(DrawingContext dc, double w, double h)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawGeometry(FlyoutChrome.B((byte)_glassAlpha, 8, 12, 16), FlyoutChrome.P(145, 92, 194, 224, 1.0),
            RoundedRect(new Rect(0.5, 0.5, w - 1, h - 1), 6));

        DrawIconBtn(dc, PrevRect, _hover == "prev", false, (c, col) =>
        {
            var pen = new Pen(col, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, new Point(c.X - 5, c.Y - 5), new Point(c.X - 5, c.Y + 5));
            dc.DrawGeometry(col, null, Triangle(new Point(c.X + 5, c.Y - 5), new Point(c.X + 5, c.Y + 5), new Point(c.X - 3, c.Y)));
        });
        DrawIconBtn(dc, PlayRect, _hover == "play", _playing, (c, col) =>
        {
            if (_playing && !_paused)
            {
                dc.DrawRectangle(col, null, new Rect(c.X - 4.5, c.Y - 5.5, 3, 11));
                dc.DrawRectangle(col, null, new Rect(c.X + 1.5, c.Y - 5.5, 3, 11));
            }
            else
            {
                dc.DrawGeometry(col, null, Triangle(new Point(c.X - 4, c.Y - 6), new Point(c.X - 4, c.Y + 6), new Point(c.X + 6, c.Y)));
            }
        });
        DrawIconBtn(dc, StopRect, _hover == "stop", false, (c, col) => dc.DrawRectangle(col, null, new Rect(c.X - 4.5, c.Y - 4.5, 9, 9)));
        DrawIconBtn(dc, NextRect, _hover == "next", false, (c, col) =>
        {
            var pen = new Pen(col, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, new Point(c.X + 5, c.Y - 5), new Point(c.X + 5, c.Y + 5));
            dc.DrawGeometry(col, null, Triangle(new Point(c.X - 5, c.Y - 5), new Point(c.X - 5, c.Y + 5), new Point(c.X + 3, c.Y)));
        });

        // Subtle single | separators between transport controls
        Pen sep = FlyoutChrome.P(75, 160, 210, 228, 1.0);
        dc.DrawLine(sep, new Point(39, 16), new Point(39, 36));
        dc.DrawLine(sep, new Point(73, 16), new Point(73, 36));
        dc.DrawLine(sep, new Point(103, 16), new Point(103, 36));

        // Title + seekable neon line + time readout
        Rect tr = SeekTrackRect(w);
        string titleTxt = string.IsNullOrWhiteSpace(_title) ? (_playing ? "PLAYING" : "READY") : _title;
        string timeTxt = _seekable && _length > 0 ? $"{Fmt(_position)} / {Fmt(_length)}" : (_playing ? "LIVE" : "");
        var ftTime = new FormattedText(timeTxt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.MonoBold, 10,
            FlyoutChrome.B(220, 152, 232, 250), dpi);
        var ftTitle = new FormattedText(titleTxt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiSemi, 11,
            FlyoutChrome.B(245, 240, 236, 228), dpi) { MaxTextWidth = Math.Max(30, tr.Width - ftTime.Width - 10), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(ftTitle, new Point(tr.Left, 9));
        dc.DrawText(ftTime, new Point(tr.Right - ftTime.Width, 10));

        double cy = tr.Top + tr.Height / 2.0;
        dc.DrawLine(FlyoutChrome.P(110, 72, 92, 106, 3.5, roundCap: true), new Point(tr.Left, cy), new Point(tr.Right, cy));
        double frac = _seekable && _length > 0 ? Math.Clamp(_position / _length, 0, 1) : (_playing ? 1.0 : 0.0);
        if (frac > 0)
        {
            double fx = tr.Left + tr.Width * frac;
            dc.DrawLine(FlyoutChrome.P(245, 98, 224, 248, 3.5, roundCap: true), new Point(tr.Left, cy), new Point(fx, cy));
            if (_seekable && _length > 0)
                dc.DrawEllipse(Brushes.White, FlyoutChrome.P(220, 30, 110, 140, 1.5), new Point(fx, cy), 4.5, 4.5);
        }

        // Fill CRT icon + Fullscreen icon
        DrawIconBtn(dc, FillRect(w), _hover == "fill", _fillActive, (c, col) =>
        {
            var pen = new Pen(col, 1.4);
            dc.DrawRectangle(null, pen, new Rect(c.X - 6.5, c.Y - 4.5, 13, 9));
            if (_fillActive) dc.DrawRectangle(col, null, new Rect(c.X - 4.5, c.Y - 2.5, 9, 5));
        });
        DrawIconBtn(dc, FullRect(w), _hover == "full", false, (c, col) =>
        {
            var pen = new Pen(col, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, new Point(c.X - 6, c.Y - 2), new Point(c.X - 6, c.Y - 5.5));
            dc.DrawLine(pen, new Point(c.X - 6, c.Y - 5.5), new Point(c.X - 2.5, c.Y - 5.5));
            dc.DrawLine(pen, new Point(c.X + 2.5, c.Y - 5.5), new Point(c.X + 6, c.Y - 5.5));
            dc.DrawLine(pen, new Point(c.X + 6, c.Y - 5.5), new Point(c.X + 6, c.Y - 2));
            dc.DrawLine(pen, new Point(c.X - 6, c.Y + 2), new Point(c.X - 6, c.Y + 5.5));
            dc.DrawLine(pen, new Point(c.X - 6, c.Y + 5.5), new Point(c.X - 2.5, c.Y + 5.5));
            dc.DrawLine(pen, new Point(c.X + 2.5, c.Y + 5.5), new Point(c.X + 6, c.Y + 5.5));
            dc.DrawLine(pen, new Point(c.X + 6, c.Y + 5.5), new Point(c.X + 6, c.Y + 2));
        });
    }

    private static void DrawIconBtn(DrawingContext dc, Rect r, bool hover, bool active, Action<Point, Brush> draw)
    {
        if (hover || active)
            dc.DrawGeometry(active ? FlyoutChrome.B(85, 34, 118, 145) : FlyoutChrome.B(55, 255, 255, 255), null, RoundedRect(r, 4));
        Brush col = active ? FlyoutChrome.B(255, 168, 244, 255) : hover ? Brushes.White : FlyoutChrome.B(228, 232, 236, 240);
        draw(new Point(r.Left + r.Width / 2.0, r.Top + r.Height / 2.0), col);
    }

    private static StreamGeometry Triangle(Point a, Point b, Point c)
    {
        var g = new StreamGeometry();
        using StreamGeometryContext ctx = g.Open();
        ctx.BeginFigure(a, true, true);
        ctx.LineTo(b, true, false);
        ctx.LineTo(c, true, false);
        g.Freeze();
        return g;
    }

    private static string Fmt(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }
}
