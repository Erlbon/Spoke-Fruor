// Per-pixel alpha (UpdateLayeredWindow) flyouts floating cleanly over libVLC's native HWND with zero flicker:
// dark smoked backdrop is 70% see-through (alpha 76/255) while glowing round-dot raster text and machined vertical
// faders stay 100% sharp. Styled with Roda's Art Deco | Menu | bars rather than heavy rectangular boxes.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Fruor;

internal abstract class LayeredFlyout : Form
{
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const uint UlwAlpha = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int Cx, Cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, ref POINT pptDst, ref SIZE psize,
        nint hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, uint dwFlags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint hObj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint hObj);

    protected LayeredFlyout(Form owner)
    {
        Owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExLayered | WsExNoActivate;
            return cp;
        }
    }

    protected abstract void RenderSurface(Graphics g);

    public void Redraw()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        using var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            RenderSurface(g);
        }

        nint screenDc = GetDC(0);
        nint memDc = CreateCompatibleDC(screenDc);
        nint hBmp = 0, oldBmp = 0;
        try
        {
            hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            oldBmp = SelectObject(memDc, hBmp);
            var size = new SIZE { Cx = Width, Cy = Height };
            var src = new POINT { X = 0, Y = 0 };
            var dst = new POINT { X = Left, Y = Top };
            var blend = new BLENDFUNCTION { BlendOp = AcSrcOver, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, UlwAlpha);
        }
        finally
        {
            if (oldBmp != 0) SelectObject(memDc, oldBmp);
            if (hBmp != 0) DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); Redraw(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Redraw(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (Visible) Redraw(); }
    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); if (Visible) Redraw(); }

    /// <summary>Draws a Roda Art Deco cut-corner smoked glass backdrop (70% see-through by default).</summary>
    protected static void DrawDecoGlass(Graphics g, int w, int h, int backAlpha = 76)
    {
        const float cut = 7f;
        using var path = new GraphicsPath();
        path.AddPolygon([
            new PointF(cut, 0.5f), new PointF(w - cut - 0.5f, 0.5f),
            new PointF(w - 0.5f, cut), new PointF(w - 0.5f, h - cut - 0.5f),
            new PointF(w - cut - 0.5f, h - 0.5f), new PointF(cut, h - 0.5f),
            new PointF(0.5f, h - cut - 0.5f), new PointF(0.5f, cut),
        ]);
        using (var bg = new SolidBrush(Color.FromArgb(backAlpha, 8, 12, 16)))
            g.FillPath(bg, path);
        using (var rim = new Pen(Color.FromArgb(120, 140, 205, 228), 1f))
            g.DrawPath(rim, path);
    }

    /// <summary>Draws Roda's signature | Label | vertical-bar menu item (no heavy rectangular box).</summary>
    public static void DrawBarMenu(Graphics g, RectangleF r, string text, bool hover, bool active, Font font)
    {
        if (hover || active)
        {
            using var wash = new SolidBrush(active ? Color.FromArgb(85, 34, 118, 145) : Color.FromArgb(65, 255, 255, 255));
            g.FillRectangle(wash, r.X + 2, r.Y + 1, r.Width - 4, r.Height - 2);
        }
        Color barCol = active ? Color.FromArgb(245, 112, 232, 252) : hover ? Color.FromArgb(230, 235, 240, 244) : Color.FromArgb(165, 198, 194, 184);
        Color txtCol = active ? Color.FromArgb(255, 224, 252, 255) : hover ? Color.White : Color.FromArgb(242, 238, 228);
        float y0 = r.Y + 3, y1 = r.Bottom - 3;
        using (var shPen = new Pen(Color.FromArgb(170, 0, 0, 0), 1.4f))
        {
            g.DrawLine(shPen, r.X + 2.8f, y0 + 0.8f, r.X + 2.8f, y1 + 0.8f);
            g.DrawLine(shPen, r.Right - 1.2f, y0 + 0.8f, r.Right - 1.2f, y1 + 0.8f);
        }
        using (var pen = new Pen(barCol, 1.3f))
        {
            g.DrawLine(pen, r.X + 2, y0, r.X + 2, y1);
            g.DrawLine(pen, r.Right - 2, y0, r.Right - 2, y1);
        }
        SizeF sz = g.MeasureString(text, font);
        float tx = r.X + (r.Width - sz.Width) / 2f;
        float ty = r.Y + (r.Height - sz.Height) / 2f;
        using (var sh = new SolidBrush(Color.FromArgb(190, 0, 0, 0)))
            g.DrawString(text, font, sh, tx + 0.8f, ty + 0.8f);
        using var tb = new SolidBrush(txtCol);
        g.DrawString(text, font, tb, tx, ty);
    }
}

internal sealed class ChannelFlyout : LayeredFlyout
{
    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private int _activeIndex;
    private int _scrollTop;
    private int _hoverRow = -1;
    private bool _glowing = true;

    public event Action<int>? TuneRequested;

    public ChannelFlyout(Form owner) : base(owner) { }

    public bool IsGlowing => _glowing;

    public void SetGlowing(bool glowing)
    {
        _glowing = glowing;
        if (Visible) Redraw();
    }

    public void UpdateData(IReadOnlyList<string> channels, int activeIndex)
    {
        _channels = channels;
        _activeIndex = activeIndex;
        KeepActiveInView();
        if (Visible) Redraw();
    }

    public void SetActive(int activeIndex)
    {
        _activeIndex = activeIndex;
        KeepActiveInView();
        if (Visible) Redraw();
    }

    private int VisibleRows => Math.Max(6, (Height - 34) / 24);

    private void KeepActiveInView()
    {
        int rows = VisibleRows;
        if (_channels.Count <= rows) { _scrollTop = 0; return; }
        int maxTop = _channels.Count - rows;
        if (_activeIndex < _scrollTop) _scrollTop = _activeIndex;
        else if (_activeIndex >= _scrollTop + rows) _scrollTop = _activeIndex - rows + 1;
        _scrollTop = Math.Clamp(_scrollTop, 0, maxTop);
    }

    private RectangleF MatrixArea => new(8, 8, Math.Max(20, Width - 16), Math.Max(40, Height - 16));

    protected override void RenderSurface(Graphics g)
    {
        // 70% see-through dark smoked glass backdrop (or subtle light silver wash when switched to black dots)
        DrawDecoGlass(g, Width, Height, backAlpha: _glowing ? 76 : 165);
        DotMatrix.Draw(g, MatrixArea, _channels, _activeIndex, _scrollTop, _hoverRow,
            emphasized: true, glowing: _glowing, visibleRows: VisibleRows, drawBackdrop: !_glowing);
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
            Redraw();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverRow >= 0) { _hoverRow = -1; Cursor = Cursors.Default; Redraw(); }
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
        Redraw();
    }
}

internal sealed class ControlFlyout : LayeredFlyout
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

    public ControlFlyout(Form owner) : base(owner)
    {
        Size = new Size(288, 186);
    }

    public void ResetPicture()
    {
        _sliders[0].Value = _sliders[0].Default;
        _sliders[1].Value = _sliders[1].Default;
        _sliders[2].Value = _sliders[2].Default;
        PictureChanged?.Invoke(_sliders[0].Value, _sliders[2].Value, _sliders[1].Value);
        if (Visible) Redraw();
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        if (Visible) Redraw();
    }

    private RectangleF TrackRect(int i) => new(14 + i * 68, 24, 56, 102);
    private RectangleF ResetRect => new(16, Height - 30, 82, 21);
    private RectangleF MuteRect => new(Width - 98, Height - 30, 82, 21);

    private void ApplySlider(int i)
    {
        if (i is 0 or 1 or 2)
            PictureChanged?.Invoke(_sliders[0].Value, _sliders[2].Value, _sliders[1].Value);
        else if (i == 3)
        {
            _muted = _sliders[3].Value <= 0.005f;
            VolumeChanged?.Invoke((int)Math.Round(_sliders[3].Value * 100));
        }
        Redraw();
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

    protected override void RenderSurface(Graphics g)
    {
        // 70% see-through dark smoked Art Deco backdrop; sliders and text remain 100% crisp
        DrawDecoGlass(g, Width, Height, backAlpha: 76);

        using var labelFont = new Font("Consolas", 8f, FontStyle.Bold);
        using var valFont = new Font("Consolas", 7.8f, FontStyle.Bold);
        using var btnFont = new Font("Segoe UI", 8.0f, FontStyle.Bold);

        for (int i = 0; i < _sliders.Length; i++)
        {
            var s = _sliders[i];
            RectangleF tr = TrackRect(i);
            float cx = tr.Left + tr.Width / 2f;
            float top = tr.Top + 8, bot = tr.Bottom - 8;
            float norm = Math.Clamp((s.Value - s.Min) / (s.Max - s.Min), 0f, 1f);
            float thumbY = bot - norm * (bot - top);

            string valText = i == 1 && s.Value <= 0.02f ? "B&W"
                : i == 3 && _muted ? "MUTE"
                : $"{(int)Math.Round(s.Value * 100)}%";
            SizeF vs = g.MeasureString(valText, valFont);
            using (var vsh = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
                g.DrawString(valText, valFont, vsh, cx - vs.Width / 2f + 0.8f, 7.8f);
            using (var vb = new SolidBrush(_hoverIndex == i || _dragIndex == i ? Color.White : Color.FromArgb(240, 218, 240, 248)))
                g.DrawString(valText, valFont, vb, cx - vs.Width / 2f, 7);

            using (var groove = new Pen(Color.FromArgb(225, 6, 8, 10), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(groove, cx, top, cx, bot);
            using (var grooveRim = new Pen(Color.FromArgb(95, 160, 195, 210), 1f))
                g.DrawLine(grooveRim, cx - 3, top, cx - 3, bot);

            float defNorm = (s.Default - s.Min) / (s.Max - s.Min);
            float defY = bot - defNorm * (bot - top);
            using (var defPen = new Pen(Color.FromArgb(150, 190, 215, 225), 1f))
            {
                g.DrawLine(defPen, cx - 10, defY, cx - 5, defY);
                g.DrawLine(defPen, cx + 5, defY, cx + 10, defY);
            }

            Color fillCol = i == 3 && _muted ? Color.FromArgb(255, 255, 148, 48) : s.Accent;
            using (var fillPen = new Pen(fillCol, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(fillPen, cx, bot, cx, thumbY);

            var cap = new RectangleF(cx - 12, thumbY - 5.5f, 24, 11);
            using (var capBrush = new LinearGradientBrush(cap, Color.FromArgb(245, 244, 238), Color.FromArgb(148, 146, 140), 90f))
                g.FillRectangle(capBrush, cap);
            using (var capBorder = new Pen(_hoverIndex == i || _dragIndex == i ? Color.White : Color.FromArgb(220, 32, 34, 38), 1f))
                g.DrawRectangle(capBorder, cap.X, cap.Y, cap.Width, cap.Height);
            using (var centerLine = new Pen(s.Accent, 2f))
                g.DrawLine(centerLine, cap.Left + 3, thumbY, cap.Right - 3, thumbY);

            SizeF ls = g.MeasureString(s.Label, labelFont);
            using (var lsh = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
                g.DrawString(s.Label, labelFont, lsh, cx - ls.Width / 2f + 0.8f, tr.Bottom + 2.8f);
            using (var lb = new SolidBrush(Color.FromArgb(245, 232, 236, 240)))
                g.DrawString(s.Label, labelFont, lb, cx - ls.Width / 2f, tr.Bottom + 2);
        }

        // Roda | Menu | vertical-bar items instead of boxed buttons
        DrawBarMenu(g, ResetRect, "RESET", _hoverReset, active: false, btnFont);
        DrawBarMenu(g, MuteRect, _muted ? "UNMUTE" : "MUTE", _hoverMute, active: _muted, btnFont);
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
            Redraw();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragIndex < 0 && (_hoverIndex >= 0 || _hoverReset || _hoverMute))
        {
            _hoverIndex = -1; _hoverReset = _hoverMute = false;
            Cursor = Cursors.Default;
            Redraw();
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
