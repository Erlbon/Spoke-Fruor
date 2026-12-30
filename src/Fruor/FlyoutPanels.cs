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

    protected int BackAlpha { get; private set; } = 76;

    protected LayeredFlyout(Form owner)
    {
        Owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    public void SetGlassAlpha(int alpha)
    {
        int clamped = Math.Clamp(alpha, 2, 248);
        if (BackAlpha == clamped) return;
        BackAlpha = clamped;
        if (Visible) Redraw();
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
    private IReadOnlyList<EpgItem> _epg = Array.Empty<EpgItem>();
    private int _activeIndex;
    private int _scrollTop;
    private int _hoverRow = -1;
    private bool _glowing = true;
    private bool _favMode;
    private bool _starred;
    private bool _guideMode;
    private bool _hoverFavMode;
    private bool _hoverGuide;
    private bool _hoverStar;

    public event Action<int>? TuneRequested;
    public event Action? FavModeRequested;
    public event Action? FavToggleRequested;
    public event Action? GuideModeChanged;

    public ChannelFlyout(Form owner) : base(owner) { }

    public bool IsGlowing => _glowing;
    public bool GuideMode => _guideMode;
    public bool HasEpg => _epg.Count > 0;

    public void SetGlowing(bool glowing)
    {
        _glowing = glowing;
        if (Visible) Redraw();
    }

    public void SetFavState(bool favMode, bool starred)
    {
        if (_favMode == favMode && _starred == starred) return;
        _favMode = favMode;
        _starred = starred;
        if (Visible) Redraw();
    }

    public void SetEpg(IReadOnlyList<EpgItem> items)
    {
        _epg = items;
        if (_epg.Count == 0 && _guideMode)
        {
            _guideMode = false;
            GuideModeChanged?.Invoke();
        }
        KeepActiveInView();
        if (Visible) Redraw();
    }

    public bool ToggleGuideMode()
    {
        if (_epg.Count == 0) return false;
        _guideMode = !_guideMode;
        GuideModeChanged?.Invoke();
        if (Visible) Redraw();
        return true;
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

    private int EpgCardHeight => (!_guideMode && _epg.Count > 0) ? 72 : 0;
    private int VisibleRows => Math.Max(4, (Height - 74 - EpgCardHeight) / 22);

    private void KeepActiveInView()
    {
        int rows = VisibleRows;
        if (_channels.Count <= rows) { _scrollTop = 0; return; }
        int maxTop = _channels.Count - rows;
        if (_activeIndex < _scrollTop) _scrollTop = _activeIndex;
        else if (_activeIndex >= _scrollTop + rows) _scrollTop = _activeIndex - rows + 1;
        _scrollTop = Math.Clamp(_scrollTop, 0, maxTop);
    }

    private RectangleF MatrixArea => new(8, 8, Math.Max(20, Width - 16), Math.Max(40, Height - 42 - EpgCardHeight));
    private RectangleF FavModeRect => new(10, Height - 28, 66, 20);
    private RectangleF GuideRect => new((Width - 82) / 2f, Height - 28, 82, 20);
    private RectangleF StarRect => new(Width - 94, Height - 28, 84, 20);

    protected override void RenderSurface(Graphics g)
    {
        // Live see-through smoked glass backdrop driven by the GLASS slider (default 70% see-through)
        int alpha = _glowing ? BackAlpha : Math.Clamp(BackAlpha + 90, 28, 248);
        DrawDecoGlass(g, Width, Height, backAlpha: alpha);

        if (_guideMode && _epg.Count > 0)
        {
            RenderFullGuide(g);
        }
        else
        {
            DotMatrix.Draw(g, MatrixArea, _channels, _activeIndex, _scrollTop, _hoverRow,
                emphasized: true, glowing: _glowing, visibleRows: VisibleRows, drawBackdrop: !_glowing);

            if (_epg.Count > 0)
                RenderNowNextCard(g, Height - 33 - EpgCardHeight, EpgCardHeight);
        }

        using var sep = new Pen(Color.FromArgb(80, 140, 205, 228), 1f);
        g.DrawLine(sep, 10, Height - 33, Width - 10, Height - 33);
        using var btnFont = new Font("Segoe UI", 7.6f, FontStyle.Bold);
        DrawBarMenu(g, FavModeRect, _favMode ? "FAVS" : "ALL", _hoverFavMode, _favMode, btnFont);
        if (_epg.Count > 0)
            DrawBarMenu(g, GuideRect, _guideMode ? "CHANNELS" : "GUIDE", _hoverGuide, _guideMode, btnFont);
        DrawBarMenu(g, StarRect, _starred ? "★ SAVED" : "☆ SAVE", _hoverStar, _starred, btnFont);
    }

    private void RenderNowNextCard(Graphics g, float top, float height)
    {
        using var sep = new Pen(Color.FromArgb(85, 140, 205, 228), 1f);
        g.DrawLine(sep, 10, top, Width - 10, top);

        EpgItem now = _epg[0];
        using var tagFont = new Font("Consolas", 7.8f, FontStyle.Bold);
        using var titleFont = new Font("Segoe UI", 8.8f, FontStyle.Bold);
        using var nextFont = new Font("Segoe UI", 8.0f, FontStyle.Regular);
        using var cyan = new SolidBrush(Color.FromArgb(245, 118, 232, 252));
        using var white = new SolidBrush(Color.FromArgb(250, 245, 248, 250));
        using var dim = new SolidBrush(Color.FromArgb(205, 210, 220, 228));
        using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        float x = 12, w = Width - 24;
        string span = !string.IsNullOrEmpty(now.Start) && !string.IsNullOrEmpty(now.End) ? $"{now.Start}-{now.End}" : "";
        g.DrawString($"NOW  {span}", tagFont, cyan, new RectangleF(x, top + 5, w, 14), sf);
        g.DrawString(now.Title, titleFont, white, new RectangleF(x, top + 19, w, 18), sf);

        // Live programme progress bar
        float barY = top + 40;
        using (var track = new SolidBrush(Color.FromArgb(55, 255, 255, 255)))
            g.FillRectangle(track, x, barY, w, 3f);
        if (now.Pct > 0.005)
            g.FillRectangle(cyan, x, barY, (float)(w * Math.Clamp(now.Pct, 0, 1)), 3f);

        if (_epg.Count > 1)
        {
            EpgItem next = _epg[1];
            string nextPrefix = !string.IsNullOrEmpty(next.Start) ? $"NEXT {next.Start}  " : "NEXT  ";
            g.DrawString(nextPrefix + next.Title, nextFont, dim, new RectangleF(x, top + 48, w, 18), sf);
        }
    }

    private void RenderFullGuide(Graphics g)
    {
        string chName = _activeIndex >= 0 && _activeIndex < _channels.Count ? _channels[_activeIndex] : "TV GUIDE";
        using var hdrFont = new Font("Consolas", 8.8f, FontStyle.Bold);
        using var timeFont = new Font("Consolas", 8.0f, FontStyle.Bold);
        using var titleFont = new Font("Segoe UI", 9.0f, FontStyle.Bold);
        using var descFont = new Font("Segoe UI", 8.0f, FontStyle.Regular);
        using var cyan = new SolidBrush(Color.FromArgb(245, 118, 232, 252));
        using var amber = new SolidBrush(Color.FromArgb(240, 244, 192, 102));
        using var white = new SolidBrush(Color.FromArgb(250, 246, 248, 250));
        using var dim = new SolidBrush(Color.FromArgb(205, 214, 222, 230));
        using var sfOne = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var sfWrap = new StringFormat { Trimming = StringTrimming.EllipsisWord };

        float x = 12, w = Width - 24;
        g.DrawString($"TV GUIDE  ·  {chName}", hdrFont, cyan, new RectangleF(x, 10, w, 18), sfOne);
        using (var sep = new Pen(Color.FromArgb(80, 140, 205, 228), 1f))
            g.DrawLine(sep, 10, 31, Width - 10, 31);

        float y = 38;
        float maxY = Height - 40;
        for (int i = 0; i < _epg.Count && y < maxY - 38; i++)
        {
            EpgItem item = _epg[i];
            bool isNow = i == 0;
            bool hasDesc = !string.IsNullOrWhiteSpace(item.Desc);
            float cardH = (isNow ? 48f : 38f) + (hasDesc ? 30f : 0f);
            if (y + cardH > maxY && i > 0) break;

            if (isNow)
            {
                using var hl = new SolidBrush(Color.FromArgb(55, 36, 132, 162));
                g.FillRectangle(hl, 8, y - 3, Width - 16, cardH);
            }

            string span = !string.IsNullOrEmpty(item.Start) && !string.IsNullOrEmpty(item.End) ? $"{item.Start}–{item.End}" : "";
            g.DrawString(isNow ? $"● NOW  {span}" : $"  {span}", timeFont, isNow ? cyan : amber, new RectangleF(x, y, w, 15), sfOne);
            g.DrawString(item.Title, titleFont, white, new RectangleF(x, y + 15, w, 18), sfOne);

            float nextY = y + 34;
            if (hasDesc)
            {
                g.DrawString(item.Desc, descFont, dim, new RectangleF(x, nextY, w, 28), sfWrap);
                nextY += 30;
            }
            if (isNow)
            {
                using var track = new SolidBrush(Color.FromArgb(55, 255, 255, 255));
                g.FillRectangle(track, x, nextY + 2, w, 3f);
                if (item.Pct > 0.005) g.FillRectangle(cyan, x, nextY + 2, (float)(w * Math.Clamp(item.Pct, 0, 1)), 3f);
            }
            y += cardH + 6;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool hf = FavModeRect.Contains(e.Location);
        bool hg = _epg.Count > 0 && GuideRect.Contains(e.Location);
        bool hs = StarRect.Contains(e.Location);
        int shown = Math.Min(VisibleRows, Math.Max(0, _channels.Count - _scrollTop));
        int next = (_guideMode || hf || hg || hs) ? -1 : DotMatrix.HitRow(MatrixArea, e.Y, shown, VisibleRows);
        if (next != _hoverRow || hf != _hoverFavMode || hg != _hoverGuide || hs != _hoverStar)
        {
            _hoverRow = next;
            _hoverFavMode = hf;
            _hoverGuide = hg;
            _hoverStar = hs;
            Cursor = (next >= 0 || hf || hg || hs) ? Cursors.Hand : Cursors.Default;
            Redraw();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverRow >= 0 || _hoverFavMode || _hoverGuide || _hoverStar)
        {
            _hoverRow = -1;
            _hoverFavMode = _hoverGuide = _hoverStar = false;
            Cursor = Cursors.Default;
            Redraw();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (FavModeRect.Contains(e.Location)) { FavModeRequested?.Invoke(); return; }
        if (_epg.Count > 0 && GuideRect.Contains(e.Location)) { ToggleGuideMode(); return; }
        if (StarRect.Contains(e.Location)) { FavToggleRequested?.Invoke(); return; }
        if (_guideMode) return;
        int shown = Math.Min(VisibleRows, Math.Max(0, _channels.Count - _scrollTop));
        int row = DotMatrix.HitRow(MatrixArea, e.Y, shown, VisibleRows);
        if (row >= 0) TuneRequested?.Invoke(_scrollTop + row);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_guideMode) return;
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
        new() { Label = "GLASS",  Accent = Color.FromArgb(116, 218, 250), Min = 0.0f, Max = 1.0f, Default = 0.7f, Value = 0.7f },
    ];

    private int _dragIndex = -1;
    private int _hoverIndex = -1;
    private bool _hoverReset;
    private bool _hoverMute;
    private bool _muted;

    public event Action<float, float, float>? PictureChanged;
    public event Action<int>? VolumeChanged;
    public event Action? MuteToggled;
    public event Action<int, int>? GlassChanged;

    public ControlFlyout(Form owner) : base(owner)
    {
        Size = new Size(348, 188);
    }

    public int GlassPercent => (int)Math.Round(_sliders[4].Value * 100);

    public void SetGlassPercent(int percent)
    {
        float val = Math.Clamp(percent, 0, 100) / 100f;
        _sliders[4].Value = val;
        if (Visible) Redraw();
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

    private RectangleF TrackRect(int i) => new(14 + i * 65, 26, 60, 100);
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
        else if (i == 4)
        {
            int pct = (int)Math.Round(_sliders[4].Value * 100);
            int alpha = Math.Clamp((int)Math.Round((1f - _sliders[4].Value) * 255f), 2, 248);
            GlassChanged?.Invoke(alpha, pct);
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
        // Live see-through dark smoked Art Deco backdrop; sliders and text remain 100% crisp
        DrawDecoGlass(g, Width, Height, backAlpha: BackAlpha);

        using var labelFont = new Font("Consolas", 7.2f, FontStyle.Bold);
        using var valFont = new Font("Consolas", 7.4f, FontStyle.Bold);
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

/// <summary>Black/translucent on-screen player controls flyout opened by clicking | R O D A | on the TV bezel.</summary>
internal sealed class PlayerFlyout : LayeredFlyout
{
    private enum HitKind { None, Prev, Rew, Stop, PlayPause, Fwd, Next, Scrub, Fill, Full }

    private bool _playing;
    private bool _paused;
    private bool _seekable;
    private bool _fillActive = true;
    private double _position;
    private double _length;
    private double? _dragSeconds;
    private double? _hoverScrubSeconds;
    private string _title = "";
    private HitKind _hover = HitKind.None;

    public event Action? PlayPauseRequested;
    public event Action? StopRequested;
    public event Action? PreviousRequested;
    public event Action? NextRequested;
    public event Action<double>? SeekRequested;
    public event Action<double>? SeekDeltaRequested;
    public event Action? FillToggled;
    public event Action? FullscreenRequested;

    public PlayerFlyout(Form owner) : base(owner)
    {
        Size = new Size(720, 102);
    }

    public void UpdatePlayback(bool playing, bool paused, string? title, double position, double length, bool seekable)
    {
        _playing = playing;
        _paused = paused;
        _title = title ?? "";
        _position = position;
        _length = length;
        _seekable = seekable;
        if (Visible) Redraw();
    }

    public void SetFillActive(bool fill)
    {
        if (_fillActive == fill) return;
        _fillActive = fill;
        if (Visible) Redraw();
    }

    private RectangleF ScrubRect => new(18, 34, Math.Max(60, Width - 36), 18);

    private RectangleF TransportRect(int i)
    {
        // Center the 6 contiguous transport cells (single | divider between adjacent buttons)
        const float btnW = 42f;
        float totalW = 6 * btnW;
        float startX = Math.Max(16f, (Width - totalW) / 2f);
        if (startX + totalW > Width - 102f) startX = Math.Max(14f, Width - 102f - totalW);
        return new RectangleF(startX + i * btnW, 59, btnW, 30);
    }

    private RectangleF FillRect => new(Width - 94, 60, 38, 28);
    private RectangleF FullRect => new(Width - 56, 60, 38, 28);

    private HitKind HitTest(Point p)
    {
        if (ScrubRect.Contains(p)) return HitKind.Scrub;
        if (FillRect.Contains(p)) return HitKind.Fill;
        if (FullRect.Contains(p)) return HitKind.Full;
        for (int i = 0; i < 6; i++)
        {
            if (TransportRect(i).Contains(p))
                return (HitKind)(i + 1);
        }
        return HitKind.None;
    }

    private double SecondsAtX(float x)
    {
        RectangleF r = ScrubRect;
        float norm = Math.Clamp((x - r.Left) / Math.Max(1f, r.Width), 0f, 1f);
        return norm * _length;
    }

    private static string FormatTime(double sec)
    {
        int total = Math.Max(0, (int)Math.Floor(sec));
        int h = total / 3600;
        int m = (total % 3600) / 60;
        int s = total % 60;
        return h > 0 ? $"{h}:{m:D2}:{s:D2}" : $"{m:D2}:{s:D2}";
    }

    protected override void RenderSurface(Graphics g)
    {
        DrawDecoGlass(g, Width, Height, backAlpha: BackAlpha);

        // 1. Top row: status jewel dot + now-playing title + live/timecode readout
        Color dotCol = _playing ? Color.FromArgb(255, 84, 240, 148)
            : _paused ? Color.FromArgb(255, 245, 190, 72)
            : Color.FromArgb(180, 150, 160, 168);
        using (var dotGlow = new SolidBrush(Color.FromArgb(80, dotCol)))
            g.FillEllipse(dotGlow, 14, 10, 11, 11);
        using (var dotBrush = new SolidBrush(dotCol))
            g.FillEllipse(dotBrush, 16.5f, 12.5f, 6, 6);

        bool canSeek = _seekable && _length > 0.5;
        double shownPos = _dragSeconds ?? _hoverScrubSeconds ?? _position;
        string timeText = canSeek ? $"{FormatTime(shownPos)} / {FormatTime(_length)}" : (_playing ? "LIVE" : "STOPPED");

        using var titleFont = new Font("Segoe UI", 8.4f, FontStyle.Bold);
        using var timeFont = new Font("Consolas", 8.0f, FontStyle.Bold);

        SizeF ts = g.MeasureString(timeText, timeFont);
        float timeX = Width - 16 - ts.Width;
        using (var tsh = new SolidBrush(Color.FromArgb(190, 0, 0, 0)))
            g.DrawString(timeText, timeFont, tsh, timeX + 0.8f, 10.8f);
        Color timeCol = !canSeek && _playing ? Color.FromArgb(255, 124, 236, 255) : Color.FromArgb(245, 214, 238, 246);
        using (var tb = new SolidBrush(timeCol))
            g.DrawString(timeText, timeFont, tb, timeX, 10f);

        string label = string.IsNullOrWhiteSpace(_title) ? "RODA PLAYER" : _title;
        var titleRect = new RectangleF(28, 8, Math.Max(40, timeX - 36), 24);
        using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using (var lsh = new SolidBrush(Color.FromArgb(190, 0, 0, 0)))
            g.DrawString(label, titleFont, lsh, new RectangleF(titleRect.X + 0.8f, titleRect.Y + 0.8f, titleRect.Width, titleRect.Height), sf);
        using (var lb = new SolidBrush(Color.FromArgb(248, 236, 240, 244)))
            g.DrawString(label, titleFont, lb, titleRect, sf);

        // 2. Middle row: sleek cyan scrub / live bar
        RectangleF sr = ScrubRect;
        float barY = sr.Top + sr.Height / 2f;
        using (var groove = new Pen(Color.FromArgb(225, 6, 9, 12), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(groove, sr.Left + 2, barY, sr.Right - 2, barY);
        using (var rim = new Pen(Color.FromArgb(95, 148, 200, 222), 1f))
            g.DrawLine(rim, sr.Left + 2, barY - 2.5f, sr.Right - 2, barY - 2.5f);

        if (canSeek)
        {
            double activePos = _dragSeconds ?? _position;
            float frac = Math.Clamp((float)(activePos / _length), 0f, 1f);
            float fillX = sr.Left + 2 + frac * (sr.Width - 4);
            using (var glow = new Pen(Color.FromArgb(95, 78, 224, 255), 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(glow, sr.Left + 2, barY, fillX, barY);
            using (var fill = new Pen(Color.FromArgb(255, 114, 236, 255), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(fill, sr.Left + 2, barY, fillX, barY);

            // Machined metallic thumb
            var thumb = new RectangleF(fillX - 4.5f, barY - 5.5f, 9, 11);
            using (var tBrush = new LinearGradientBrush(thumb, Color.FromArgb(250, 248, 242), Color.FromArgb(148, 152, 158), 90f))
                g.FillRectangle(tBrush, thumb);
            using (var tPen = new Pen(_hover == HitKind.Scrub || _dragSeconds.HasValue ? Color.White : Color.FromArgb(220, 22, 26, 30), 1f))
                g.DrawRectangle(tPen, thumb.X, thumb.Y, thumb.Width, thumb.Height);
        }
        else if (_playing)
        {
            using var livePen = new Pen(Color.FromArgb(180, 92, 218, 248), 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(livePen, sr.Left + 4, barY, sr.Right - 4, barY);
        }

        // 3. Bottom row: contiguous stereo transport strip (single | dividers) + Fill / Fullscreen icon pair
        for (int i = 0; i < 6; i++)
        {
            HitKind kind = (HitKind)(i + 1);
            bool disabled = !canSeek && kind is HitKind.Rew or HitKind.Fwd;
            bool isPlay = kind == HitKind.PlayPause;
            bool hover = !disabled && _hover == kind;
            bool active = isPlay && _playing;
            DrawTransportButton(g, TransportRect(i), kind, hover, active, disabled, drawRightBar: i == 5);
        }

        DrawIconCell(g, FillRect, _hover == HitKind.Fill, _fillActive, drawRightBar: false, DrawFillGlyph);
        DrawIconCell(g, FullRect, _hover == HitKind.Full, active: false, drawRightBar: true, DrawFullGlyph);
    }

    private void DrawTransportButton(Graphics g, RectangleF r, HitKind kind, bool hover, bool active, bool disabled, bool drawRightBar)
    {
        if (hover || active)
        {
            using var bg = new SolidBrush(active ? Color.FromArgb(95, 36, 134, 162) : Color.FromArgb(70, 255, 255, 255));
            g.FillRectangle(bg, r.X + 1, r.Y + 2, r.Width - 2, r.Height - 4);
        }
        using (var div = new Pen(Color.FromArgb(145, 186, 190, 194), 1.2f))
        {
            g.DrawLine(div, r.X, r.Y + 4, r.X, r.Bottom - 4);
            if (drawRightBar) g.DrawLine(div, r.Right, r.Y + 4, r.Right, r.Bottom - 4);
        }

        Color ink = disabled ? Color.FromArgb(100, 160, 166, 172)
            : active ? Color.FromArgb(255, 210, 252, 255)
            : hover ? Color.White
            : Color.FromArgb(242, 238, 232);
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        using var sh = new SolidBrush(Color.FromArgb(180, 0, 0, 0));
        using var br = new SolidBrush(ink);

        void DrawTri(float x0, float y0, float x1, float y1, float x2, float y2)
        {
            g.FillPolygon(sh, [new PointF(x0 + 0.8f, y0 + 0.8f), new PointF(x1 + 0.8f, y1 + 0.8f), new PointF(x2 + 0.8f, y2 + 0.8f)]);
            g.FillPolygon(br, [new PointF(x0, y0), new PointF(x1, y1), new PointF(x2, y2)]);
        }
        void DrawRect(float x, float y, float w, float h)
        {
            g.FillRectangle(sh, x + 0.8f, y + 0.8f, w, h);
            g.FillRectangle(br, x, y, w, h);
        }

        switch (kind)
        {
            case HitKind.Prev:
                DrawRect(cx - 7.5f, cy - 4.5f, 2f, 9f);
                DrawTri(cx - 5f, cy, cx + 1.5f, cy - 4.5f, cx + 1.5f, cy + 4.5f);
                DrawTri(cx + 1f, cy, cx + 7.5f, cy - 4.5f, cx + 7.5f, cy + 4.5f);
                break;
            case HitKind.Rew:
                DrawTri(cx - 6.5f, cy, cx, cy - 4.5f, cx, cy + 4.5f);
                DrawTri(cx - 0.5f, cy, cx + 6f, cy - 4.5f, cx + 6f, cy + 4.5f);
                break;
            case HitKind.Stop:
                DrawRect(cx - 4.5f, cy - 4.5f, 9f, 9f);
                break;
            case HitKind.PlayPause:
                if (_playing)
                {
                    DrawRect(cx - 4.8f, cy - 5f, 3.2f, 10f);
                    DrawRect(cx + 1.6f, cy - 5f, 3.2f, 10f);
                }
                else
                {
                    DrawTri(cx - 4.5f, cy - 5.5f, cx + 6f, cy, cx - 4.5f, cy + 5.5f);
                }
                break;
            case HitKind.Fwd:
                DrawTri(cx - 6f, cy - 4.5f, cx + 0.5f, cy, cx - 6f, cy + 4.5f);
                DrawTri(cx, cy - 4.5f, cx + 6.5f, cy, cx, cy + 4.5f);
                break;
            case HitKind.Next:
                DrawTri(cx - 7.5f, cy - 4.5f, cx - 1f, cy, cx - 7.5f, cy + 4.5f);
                DrawTri(cx - 1.5f, cy - 4.5f, cx + 5f, cy, cx - 1.5f, cy + 4.5f);
                DrawRect(cx + 5.5f, cy - 4.5f, 2f, 9f);
                break;
        }
    }

    private static void DrawIconCell(Graphics g, RectangleF r, bool hover, bool active, bool drawRightBar, Action<Graphics, float, float, Color> drawGlyph)
    {
        if (hover || active)
        {
            using var bg = new SolidBrush(active ? Color.FromArgb(95, 36, 134, 162) : Color.FromArgb(70, 255, 255, 255));
            g.FillRectangle(bg, r.X + 1, r.Y + 2, r.Width - 2, r.Height - 4);
        }
        using (var div = new Pen(Color.FromArgb(145, 186, 190, 194), 1.2f))
        {
            g.DrawLine(div, r.X, r.Y + 4, r.X, r.Bottom - 4);
            if (drawRightBar) g.DrawLine(div, r.Right, r.Y + 4, r.Right, r.Bottom - 4);
        }
        Color ink = active ? Color.FromArgb(255, 186, 248, 255) : hover ? Color.White : Color.FromArgb(238, 234, 226);
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        drawGlyph(g, cx + 0.8f, cy + 0.8f, Color.FromArgb(180, 0, 0, 0));
        drawGlyph(g, cx, cy, ink);
    }

    private static void DrawFillGlyph(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.4f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawRectangle(pen, cx - 7.5f, cy - 5f, 15f, 10f);
        // Left & right outward expand arrows inside the screen frame
        g.DrawLine(pen, cx - 2.2f, cy, cx - 5.2f, cy);
        g.DrawLine(pen, cx - 5.2f, cy, cx - 3.6f, cy - 1.7f);
        g.DrawLine(pen, cx - 5.2f, cy, cx - 3.6f, cy + 1.7f);
        g.DrawLine(pen, cx + 2.2f, cy, cx + 5.2f, cy);
        g.DrawLine(pen, cx + 5.2f, cy, cx + 3.6f, cy - 1.7f);
        g.DrawLine(pen, cx + 5.2f, cy, cx + 3.6f, cy + 1.7f);
    }

    private static void DrawFullGlyph(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Square, EndCap = LineCap.Square };
        const float dx = 6.5f, dy = 5.2f, arm = 3.2f;
        g.DrawLines(pen, [new PointF(cx - dx, cy - dy + arm), new PointF(cx - dx, cy - dy), new PointF(cx - dx + arm, cy - dy)]);
        g.DrawLines(pen, [new PointF(cx + dx - arm, cy - dy), new PointF(cx + dx, cy - dy), new PointF(cx + dx, cy - dy + arm)]);
        g.DrawLines(pen, [new PointF(cx + dx, cy + dy - arm), new PointF(cx + dx, cy + dy), new PointF(cx + dx - arm, cy + dy)]);
        g.DrawLines(pen, [new PointF(cx - dx + arm, cy + dy), new PointF(cx - dx, cy + dy), new PointF(cx - dx, cy + dy - arm)]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool canSeek = _seekable && _length > 0.5;
        if (_dragSeconds.HasValue && canSeek)
        {
            _dragSeconds = SecondsAtX(e.X);
            Redraw();
            return;
        }
        HitKind hit = HitTest(e.Location);
        double? hoverSec = hit == HitKind.Scrub && canSeek ? SecondsAtX(e.X) : null;
        if (hit != _hover || hoverSec != _hoverScrubSeconds)
        {
            _hover = hit;
            _hoverScrubSeconds = hoverSec;
            bool disabled = !canSeek && hit is HitKind.Rew or HitKind.Fwd or HitKind.Scrub;
            Cursor = hit != HitKind.None && !disabled ? Cursors.Hand : Cursors.Default;
            Redraw();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragSeconds.HasValue && (_hover != HitKind.None || _hoverScrubSeconds.HasValue))
        {
            _hover = HitKind.None;
            _hoverScrubSeconds = null;
            Cursor = Cursors.Default;
            Redraw();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        bool canSeek = _seekable && _length > 0.5;
        switch (HitTest(e.Location))
        {
            case HitKind.Prev: PreviousRequested?.Invoke(); break;
            case HitKind.Rew when canSeek: SeekDeltaRequested?.Invoke(-10); break;
            case HitKind.Stop: StopRequested?.Invoke(); break;
            case HitKind.PlayPause: PlayPauseRequested?.Invoke(); break;
            case HitKind.Fwd when canSeek: SeekDeltaRequested?.Invoke(10); break;
            case HitKind.Next: NextRequested?.Invoke(); break;
            case HitKind.Fill: FillToggled?.Invoke(); break;
            case HitKind.Full: FullscreenRequested?.Invoke(); break;
            case HitKind.Scrub when canSeek:
                _dragSeconds = SecondsAtX(e.X);
                Capture = true;
                Redraw();
                break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragSeconds.HasValue)
        {
            double target = SecondsAtX(e.X);
            _dragSeconds = null;
            Capture = false;
            SeekRequested?.Invoke(target);
            Redraw();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_seekable && _length > 0.5 && ScrubRect.Contains(e.Location))
            SeekDeltaRequested?.Invoke(e.Delta > 0 ? 5 : -5);
    }
}
