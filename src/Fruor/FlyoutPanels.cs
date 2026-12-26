// Owned borderless translucent flyout overlays floating cleanly over libVLC's native HWND with zero flicker:
// 1. ChannelFlyout: tall black/translucent vertical round-dot raster channel list (toggled from the '<' right-edge tab).
// 2. ControlFlyout: black/translucent vertical-slider drawer for Brightness, Colour (to B&W), Contrast, and Volume.
using System.Drawing.Drawing2D;

namespace Fruor;

internal sealed class ChannelFlyout : Form
{
    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private int _activeIndex;
    private int _scrollTop;
    private int _hoverRow = -1;
    private bool _glowing = true;

    public event Action<int>? TuneRequested;

    public ChannelFlyout(Form owner)
    {
        Owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(14, 19, 24);
        Opacity = 0.88;
    }

    protected override bool ShowWithoutActivation => true;

    public bool Glowing
    {
        get => _glowing;
        set { _glowing = value; Invalidate(); }
    }

    public void UpdateData(IReadOnlyList<string> channels, int activeIndex)
    {
        _channels = channels;
        _activeIndex = activeIndex;
        KeepActiveInView();
        Invalidate();
    }

    public void SetActive(int activeIndex)
    {
        _activeIndex = activeIndex;
        KeepActiveInView();
        Invalidate();
    }

    private int VisibleRows => Math.Max(6, (ClientSize.Height - 36) / 24);

    private void KeepActiveInView()
    {
        int rows = VisibleRows;
        if (_channels.Count <= rows) { _scrollTop = 0; return; }
        int maxTop = _channels.Count - rows;
        if (_activeIndex < _scrollTop) _scrollTop = _activeIndex;
        else if (_activeIndex >= _scrollTop + rows) _scrollTop = _activeIndex - rows + 1;
        _scrollTop = Math.Clamp(_scrollTop, 0, maxTop);
    }

    private RectangleF MatrixArea => new(8, 8, Math.Max(20, ClientSize.Width - 16), Math.Max(40, ClientSize.Height - 16));

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        using (var border = new Pen(Color.FromArgb(115, 130, 195, 220), 1f))
            e.Graphics.DrawRectangle(border, 0.5f, 0.5f, ClientSize.Width - 1f, ClientSize.Height - 1f);

        DotMatrix.Draw(e.Graphics, MatrixArea, _channels, _activeIndex, _scrollTop, _hoverRow, emphasized: true, glowing: _glowing, visibleRows: VisibleRows);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int shown = Math.Min(VisibleRows, Math.Max(0, _channels.Count - _scrollTop));
        int next = DotMatrix.HitRow(MatrixArea, e.Y, shown, VisibleRows);
        if (next != _hoverRow)
        {
            _hoverRow = next;
            Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverRow >= 0) { _hoverRow = -1; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int shown = Math.Min(VisibleRows, Math.Max(0, _channels.Count - _scrollTop));
        int row = DotMatrix.HitRow(MatrixArea, e.Y, shown, VisibleRows);
        if (row >= 0) TuneRequested?.Invoke(_scrollTop + row);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int rows = VisibleRows;
        if (_channels.Count <= rows) return;
        int dir = e.Delta > 0 ? -1 : 1;
        _scrollTop = Math.Clamp(_scrollTop + dir * 2, 0, _channels.Count - rows);
        Invalidate();
    }
}

internal sealed class ControlFlyout : Form
{
    private sealed class SliderSpec
    {
        public string Label { get; init; } = "";
        public Color Accent { get; init; }
        public float Min { get; init; }
        public float Max { get; init; }
        public float Default { get; init; }
        public float Value { get; set; }
    }

    private readonly SliderSpec[] _sliders =
    [
        new() { Label = "BRIGHT", Accent = Color.FromArgb(228, 174, 54), Min = 0.4f, Max = 1.8f, Default = 1.0f, Value = 1.0f },
        new() { Label = "COLOUR", Accent = Color.FromArgb(216, 76, 62),  Min = 0.0f, Max = 2.0f, Default = 1.0f, Value = 1.0f },
        new() { Label = "CONTR",  Accent = Color.FromArgb(160, 214, 232), Min = 0.4f, Max = 1.8f, Default = 1.0f, Value = 1.0f },
        new() { Label = "VOL",    Accent = Color.FromArgb(106, 224, 152), Min = 0.0f, Max = 1.0f, Default = 0.8f, Value = 0.8f },
    ];

    private int _dragIndex = -1;
    private int _hoverIndex = -1;
    private bool _hoverReset;
    private bool _hoverMute;
    private bool _muted;

    public event Action<float, float, float>? PictureChanged;
    public event Action<int>? VolumeChanged;
    public event Action? MuteToggled;

    public ControlFlyout(Form owner)
    {
        Owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(14, 19, 24);
        Opacity = 0.88;
        Size = new Size(256, 174);
    }

    protected override bool ShowWithoutActivation => true;

    public void ResetPicture()
    {
        _sliders[0].Value = _sliders[0].Default;
        _sliders[1].Value = _sliders[1].Default;
        _sliders[2].Value = _sliders[2].Default;
        PictureChanged?.Invoke(_sliders[0].Value, _sliders[2].Value, _sliders[1].Value);
        Invalidate();
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        Invalidate();
    }

    private RectangleF TrackRect(int i)
    {
        float left = 18 + i * 58;
        return new RectangleF(left, 24, 46, 102);
    }

    private RectangleF ResetRect => new(14, ClientSize.Height - 28, 72, 20);
    private RectangleF MuteRect => new(ClientSize.Width - 86, ClientSize.Height - 28, 72, 20);

    private void ApplySlider(int i)
    {
        if (i is 0 or 1 or 2)
            PictureChanged?.Invoke(_sliders[0].Value, _sliders[2].Value, _sliders[1].Value);
        else if (i == 3)
        {
            _muted = _sliders[3].Value <= 0.005f;
            VolumeChanged?.Invoke((int)Math.Round(_sliders[3].Value * 100));
        }
        Invalidate();
    }

    private void SetFromY(int i, float y)
    {
        RectangleF tr = TrackRect(i);
        float top = tr.Top + 8, bot = tr.Bottom - 8;
        float norm = Math.Clamp((bot - y) / Math.Max(1f, bot - top), 0f, 1f);
        var s = _sliders[i];
        s.Value = s.Min + norm * (s.Max - s.Min);
        ApplySlider(i);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        using (var border = new Pen(Color.FromArgb(115, 130, 195, 220), 1f))
            g.DrawRectangle(border, 0.5f, 0.5f, ClientSize.Width - 1f, ClientSize.Height - 1f);

        using var labelFont = new Font("Consolas", 8f, FontStyle.Bold);
        using var valFont = new Font("Consolas", 7.8f, FontStyle.Regular);
        using var btnFont = new Font("Segoe UI", 8.2f, FontStyle.Bold);

        for (int i = 0; i < _sliders.Length; i++)
        {
            var s = _sliders[i];
            RectangleF tr = TrackRect(i);
            float cx = tr.Left + tr.Width / 2f;
            float top = tr.Top + 8, bot = tr.Bottom - 8;
            float norm = Math.Clamp((s.Value - s.Min) / (s.Max - s.Min), 0f, 1f);
            float thumbY = bot - norm * (bot - top);

            // Live % value at top
            string valText = i == 1 && s.Value <= 0.02f ? "B&W"
                : i == 3 && _muted ? "MUTE"
                : $"{(int)Math.Round(s.Value * 100)}%";
            SizeF vs = g.MeasureString(valText, valFont);
            using (var vb = new SolidBrush(_hoverIndex == i || _dragIndex == i ? Color.FromArgb(230, 250, 255) : Color.FromArgb(175, 200, 212)))
                g.DrawString(valText, valFont, vb, cx - vs.Width / 2f, 7);

            // Recessed vertical groove
            using (var groove = new Pen(Color.FromArgb(220, 6, 8, 10), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(groove, cx, top, cx, bot);
            using (var grooveRim = new Pen(Color.FromArgb(75, 140, 165, 180), 1f))
                g.DrawLine(grooveRim, cx - 3, top, cx - 3, bot);

            // Tick mark at default position
            float defNorm = (s.Default - s.Min) / (s.Max - s.Min);
            float defY = bot - defNorm * (bot - top);
            using (var defPen = new Pen(Color.FromArgb(110, 170, 195, 205), 1f))
            {
                g.DrawLine(defPen, cx - 10, defY, cx - 5, defY);
                g.DrawLine(defPen, cx + 5, defY, cx + 10, defY);
            }

            // Active fill along groove
            Color fillCol = i == 3 && _muted ? Color.FromArgb(140, 255, 148, 48) : s.Accent;
            using (var fillPen = new Pen(fillCol, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(fillPen, cx, bot, cx, thumbY);

            // Machined horizontal vintage fader cap
            var cap = new RectangleF(cx - 12, thumbY - 5.5f, 24, 11);
            using (var capBrush = new LinearGradientBrush(cap, Color.FromArgb(230, 228, 222), Color.FromArgb(135, 134, 128), 90f))
                g.FillRectangle(capBrush, cap);
            using (var capBorder = new Pen(_hoverIndex == i || _dragIndex == i ? Color.White : Color.FromArgb(190, 40, 42, 46), 1f))
                g.DrawRectangle(capBorder, cap.X, cap.Y, cap.Width, cap.Height);
            using (var centerLine = new Pen(s.Accent, 1.8f))
                g.DrawLine(centerLine, cap.Left + 3, thumbY, cap.Right - 3, thumbY);

            // Caption below track
            SizeF ls = g.MeasureString(s.Label, labelFont);
            using (var lb = new SolidBrush(Color.FromArgb(215, 222, 228)))
                g.DrawString(s.Label, labelFont, lb, cx - ls.Width / 2f, tr.Bottom + 2);
        }

        DrawPill(g, ResetRect, "RESET", _hoverReset, active: false, btnFont);
        DrawPill(g, MuteRect, _muted ? "UNMUTE" : "MUTE", _hoverMute, active: _muted, btnFont);
    }

    private static void DrawPill(Graphics g, RectangleF r, string text, bool hover, bool active, Font font)
    {
        Color bg = active ? Color.FromArgb(165, 195, 92, 24) : hover ? Color.FromArgb(140, 56, 76, 90) : Color.FromArgb(110, 30, 38, 46);
        Color bd = active ? Color.FromArgb(230, 255, 178, 84) : Color.FromArgb(120, 140, 175, 195);
        using (var b = new SolidBrush(bg)) g.FillRectangle(b, r);
        using (var p = new Pen(bd, 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
        SizeF sz = g.MeasureString(text, font);
        using var tb = new SolidBrush(Color.FromArgb(235, 244, 248));
        g.DrawString(text, font, tb, r.X + (r.Width - sz.Width) / 2f, r.Y + (r.Height - sz.Height) / 2f);
    }

    private int HitSlider(Point p)
    {
        for (int i = 0; i < _sliders.Length; i++)
            if (TrackRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragIndex >= 0) { SetFromY(_dragIndex, e.Y); return; }
        int hs = HitSlider(e.Location);
        bool hr = ResetRect.Contains(e.Location);
        bool hm = MuteRect.Contains(e.Location);
        if (hs != _hoverIndex || hr != _hoverReset || hm != _hoverMute)
        {
            _hoverIndex = hs; _hoverReset = hr; _hoverMute = hm;
            Cursor = hs >= 0 ? Cursors.SizeNS : (hr || hm) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragIndex < 0 && (_hoverIndex >= 0 || _hoverReset || _hoverMute))
        {
            _hoverIndex = -1; _hoverReset = _hoverMute = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (ResetRect.Contains(e.Location)) { ResetPicture(); return; }
        if (MuteRect.Contains(e.Location)) { MuteToggled?.Invoke(); return; }
        int hs = HitSlider(e.Location);
        if (hs < 0) return;
        if (e.Clicks == 2)
        {
            _sliders[hs].Value = _sliders[hs].Default;
            ApplySlider(hs);
            return;
        }
        _dragIndex = hs;
        Capture = true;
        SetFromY(hs, e.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragIndex >= 0) { _dragIndex = -1; Capture = false; }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int hs = HitSlider(e.Location);
        if (hs < 0) return;
        var s = _sliders[hs];
        float step = (s.Max - s.Min) * 0.06f * (e.Delta > 0 ? 1 : -1);
        s.Value = Math.Clamp(s.Value + step, s.Min, s.Max);
        ApplySlider(hs);
    }
}
