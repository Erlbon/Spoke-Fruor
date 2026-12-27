// Where a film's picture is drawn: a sleek full-frame 1968 walnut-and-chrome Roda TV cabinet where the curved CRT
// expands to the limits of the outer chrome frame (~75% pure video area, zero wasted desktop space). The round-dot
// raster channel list ('<' right tab) and 4 vertical picture/volume sliders ('CONTROLS' bottom-left tab) float cleanly
// over libVLC as owned black/translucent flyouts, with a direct 'SUB' toggle in the bottom-right corner.
// Assets/tv-front.jpg is preserved intact (and 9-sliced for the authentic walnut & outer chrome border).
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Fruor;

/// <summary>Hidden while only sound plays; it never takes the keyboard when it shows.</summary>
internal sealed class VideoWindow : Form
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private static readonly nint HwndTopmost = new(-1);
    private static readonly nint HwndNoTopmost = new(-2);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    // Frame margins: real walnut wood + outer chrome border + slim dark CRT rim (CRT fills ~88% W x ~84% H).
    private const int WoodPad = 14;
    private const int ChromePad = 5;
    private const int RimTop = 10, RimLeft = 14, RimRight = 22, RimBottom = 28;
    private const float ScreenCornerFrac = 0.036f;

    private enum BezelHit { None, ChannelTab, ControlsTab, PlayerTab, SubToggle }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly Bitmap? FrontPlate = LoadPlate();

    private readonly Panel _picture = new() { BackColor = Color.Black };
    private readonly ChannelFlyout _channelFlyout;
    private readonly ControlFlyout _controlFlyout;
    private readonly PlayerFlyout _playerFlyout;
    private readonly ToolTip _tip = new() { InitialDelay = 250, ReshowDelay = 120 };
    private readonly System.Windows.Forms.Timer _osdTimer = new() { Interval = 1800 };

    private Bitmap? _frameCache;
    private Size _cacheSize;
    private volatile string? _cropRatio = "16:10";
    private bool _fillScreen = true;
    private bool _fullscreen;
    private bool _channelOpen;
    private bool _controlOpen;
    private bool _playerOpen;
    private bool _subsActive;
    private FormBorderStyle _savedBorder;
    private Rectangle _savedBounds;
    private FormWindowState _savedState;
    private BezelHit _hover = BezelHit.None;
    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private string? _osdText;

    private readonly ToolStripMenuItem _fillItem = new("Fill CRT (crop bars)") { Checked = true };
    private readonly ToolStripMenuItem _fullItem = new("Fullscreen (F / double-click)");
    private readonly ToolStripMenuItem _glowGrilleItem = new("Glowing raster dots (G)") { Checked = true };

    public new event Action? Closed;
    public event Action? PlayPauseRequested;
    public event Action? StopRequested;
    public event Action<double>? SeekRequested;
    public event Action<double>? SeekDeltaRequested;
    public event Action<int>? StepChannelRequested;
    public event Action<int>? TuneChannelRequested;
    public event Action<float, float, float>? PictureChanged;
    public event Action<int>? VolumeChanged;
    public event Action? MuteRequested;
    public event Action? SubtitlesRequested;

    /// <summary>The window libVLC draws into.</summary>
    public nint Picture => _picture.Handle;

    /// <summary>Current W:H aspect ratio of the curved CRT opening (or null when letterbox fit is chosen).</summary>
    public string? CropRatio => _cropRatio;

    public VideoWindow()
    {
        Text = "Roda deck";
        ClientSize = new Size(1060, 650);   // compact widescreen walnut TV (~75% pure video area)
        MinimumSize = new Size(520, 330);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(46, 30, 19);

        _channelFlyout = new ChannelFlyout(this);
        _channelFlyout.TuneRequested += idx => TuneChannelRequested?.Invoke(idx);

        _controlFlyout = new ControlFlyout(this);
        _controlFlyout.PictureChanged += (b, c, s) => PictureChanged?.Invoke(b, c, s);
        _controlFlyout.VolumeChanged += v => VolumeChanged?.Invoke(v);
        _controlFlyout.MuteToggled += () => MuteRequested?.Invoke();
        _controlFlyout.GlassAlphaChanged += SetGlassAlpha;

        _playerFlyout = new PlayerFlyout(this);
        _playerFlyout.PlayPauseRequested += () => PlayPauseRequested?.Invoke();
        _playerFlyout.StopRequested += () => StopRequested?.Invoke();
        _playerFlyout.PreviousRequested += () => StepChannelRequested?.Invoke(-1);
        _playerFlyout.NextRequested += () => StepChannelRequested?.Invoke(1);
        _playerFlyout.SeekRequested += sec => SeekRequested?.Invoke(sec);
        _playerFlyout.SeekDeltaRequested += delta => SeekDeltaRequested?.Invoke(delta);
        _playerFlyout.FillToggled += ToggleCrop;
        _playerFlyout.FullscreenRequested += ToggleFullscreen;

        var menu = new ContextMenuStrip();
        _fullItem.Click += (_, _) => ToggleFullscreen();
        _fillItem.Click += (_, _) => ToggleCrop();
        _glowGrilleItem.Click += (_, _) => ToggleGrilleStyle();
        var chItem = new ToolStripMenuItem("Channels flyout");
        chItem.Click += (_, _) => ToggleChannelFlyout();
        var ctlItem = new ToolStripMenuItem("Controls flyout");
        ctlItem.Click += (_, _) => ToggleControlFlyout();
        var plyItem = new ToolStripMenuItem("Player flyout");
        plyItem.Click += (_, _) => TogglePlayerFlyout();
        var subItem = new ToolStripMenuItem("Cycle subtitles");
        subItem.Click += (_, _) => SubtitlesRequested?.Invoke();
        var resetPic = new ToolStripMenuItem("Reset picture");
        resetPic.Click += (_, _) => { _controlFlyout.ResetPicture(); ShowOsd("PICTURE RESET"); };
        var closeItem = new ToolStripMenuItem("Close TV");
        closeItem.Click += (_, _) => Close();
        menu.Items.AddRange([_fullItem, _fillItem, _glowGrilleItem, chItem, ctlItem, plyItem, subItem, resetPic, new ToolStripSeparator(), closeItem]);

        ContextMenuStrip = menu;
        _picture.ContextMenuStrip = menu;
        DoubleClick += (_, _) => { if (HitBezel(PointToClient(Cursor.Position)) == BezelHit.None) ToggleFullscreen(); };
        _picture.DoubleClick += (_, _) => ToggleFullscreen();
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); _osdText = null; Invalidate(); };
        Controls.Add(_picture);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        int captionColor = 0x001B293C;   // warm dark walnut (#3C291B)
        int textColor = 0x00D4DCE6;      // warm soft cream (#E6DCD4)
        _ = DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmwaCaptionColor, ref captionColor, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmwaTextColor, ref textColor, sizeof(int));
    }

    public void ShowPicture(bool wanted, bool raise) => BeginInvoke(() =>
    {
        if (wanted)
        {
            bool wasHidden = !Visible;
            if (wasHidden) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (wasHidden || raise) RaiseToFront();
            PositionFlyouts();
        }
        else if (Visible)
        {
            HideFlyouts();
            Hide();
        }
    });

    public void SetChannelIndex(int index) => BeginInvoke(() => _channelFlyout.SetActive(index));

    public void SetChannels(IReadOnlyList<string> names, int index) => BeginInvoke(() =>
    {
        _channels = names;
        _channelFlyout.UpdateData(names, index);
        if (names.Count == 0 && _channelOpen) { _channelOpen = false; _channelFlyout.Hide(); }
        Invalidate();
    });

    public void SetMuted(bool muted) => BeginInvoke(() => _controlFlyout.SetMuted(muted));

    public void SetPlaybackState(bool playing, bool paused, string? title, double position, double length, bool seekable) =>
        BeginInvoke(() => _playerFlyout.UpdatePlayback(playing, paused, title, position, length, seekable));

    private void SetGlassAlpha(int alpha)
    {
        _channelFlyout.SetGlassAlpha(alpha);
        _controlFlyout.SetGlassAlpha(alpha);
        _playerFlyout.SetGlassAlpha(alpha);
    }

    public void SetSubsActive(bool active) => BeginInvoke(() =>
    {
        if (_subsActive == active) return;
        _subsActive = active;
        Invalidate();
    });

    public void ShowOsd(string text) => BeginInvoke(() =>
    {
        _osdText = text;
        _osdTimer.Stop();
        _osdTimer.Start();
        Invalidate();
    });

    private void RaiseToFront()
    {
        const uint flags = SwpNoMove | SwpNoSize | SwpNoActivate;
        SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, flags);
        SetWindowPos(Handle, HwndNoTopmost, 0, 0, 0, 0, flags);
    }

    private void HideFlyouts()
    {
        if (_channelFlyout?.Visible == true) _channelFlyout.Hide();
        if (_controlFlyout?.Visible == true) _controlFlyout.Hide();
        if (_playerFlyout?.Visible == true) _playerFlyout.Hide();
    }

    private void ToggleChannelFlyout()
    {
        if (_fullscreen || _channels.Count == 0) return;
        _channelOpen = !_channelOpen;
        if (_channelOpen) { PositionFlyouts(); _channelFlyout.Show(); }
        else { _channelFlyout.Hide(); PositionFlyouts(); }
        Invalidate();
    }

    private void ToggleControlFlyout()
    {
        if (_fullscreen) return;
        _controlOpen = !_controlOpen;
        if (_controlOpen) { PositionFlyouts(); _controlFlyout.Show(); }
        else { _controlFlyout.Hide(); PositionFlyouts(); }
        Invalidate();
    }

    private void TogglePlayerFlyout()
    {
        if (_fullscreen) return;
        _playerOpen = !_playerOpen;
        if (_playerOpen) { PositionFlyouts(); _playerFlyout.Show(); }
        else _playerFlyout.Hide();
        Invalidate();
    }

    private void ToggleGrilleStyle()
    {
        bool next = !_channelFlyout.IsGlowing;
        _channelFlyout.SetGlowing(next);
        _glowGrilleItem.Checked = next;
        ShowOsd(next ? "RASTER: GLOW" : "RASTER: BLACK");
    }

    private void ToggleCrop()
    {
        _fillScreen = !_fillScreen;
        _fillItem.Checked = _fillScreen;
        _playerFlyout.SetFillActive(_fillScreen);
        UpdateCrop();
        ShowOsd(_fillScreen ? "FILL CRT" : "ORIGINAL ASPECT");
    }

    private void UpdateCrop()
    {
        if (_fullscreen || !_fillScreen) { _cropRatio = null; return; }
        Rectangle screen = ScreenBounds;
        _cropRatio = $"{screen.Width}:{screen.Height}";
    }

    private void ToggleFullscreen()
    {
        if (_fullscreen)
        {
            _fullscreen = false;
            FormBorderStyle = _savedBorder;
            WindowState = _savedState;
            Bounds = _savedBounds;
        }
        else
        {
            HideFlyouts();
            _savedBorder = FormBorderStyle;
            _savedState = WindowState;
            _savedBounds = Bounds;
            _fullscreen = true;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
        }
        _fullItem.Checked = _fullscreen;
        PerformLayout();
        PositionFlyouts();
        Invalidate();
    }

    private void PositionFlyouts()
    {
        if (_channelFlyout == null || _controlFlyout == null || _playerFlyout == null) return;
        if (!Visible || _fullscreen || WindowState == FormWindowState.Minimized) { HideFlyouts(); return; }
        Rectangle screen = ScreenBounds;
        Point origin = PointToScreen(Point.Empty);

        // Tall vertical channel raster flyout floating cleanly inside the right edge of the CRT
        int chW = Math.Clamp(ClientSize.Width / 5, 168, 224);
        int chH = Math.Max(180, screen.Height - 16);
        int chX = origin.X + screen.Right - chW - 4;
        _channelFlyout.Bounds = new Rectangle(chX, origin.Y + screen.Top + 8, chW, chH);
        if (_channelOpen && _channels.Count > 0 && !_channelFlyout.Visible) _channelFlyout.Show();

        // Compact 5-slider vertical control flyout floating cleanly above the bottom-left | CONTROLS | tab
        int ctlX = origin.X + screen.Left + 6;
        _controlFlyout.Location = new Point(ctlX, origin.Y + screen.Bottom - _controlFlyout.Height - 6);
        if (_controlOpen && !_controlFlyout.Visible) _controlFlyout.Show();

        // Centered black/translucent player controls flyout floating cleanly above | R O D A |
        // Shifts neatly clear of | CONTROLS | if both are open simultaneously on a wide enough TV.
        int plyX = origin.X + screen.Left + (screen.Width - _playerFlyout.Width) / 2;
        if (_controlOpen)
        {
            int minX = ctlX + _controlFlyout.Width + 8;
            int maxX = _channelOpen ? chX - _playerFlyout.Width - 8 : origin.X + screen.Right - _playerFlyout.Width - 6;
            if (plyX < minX && minX <= maxX) plyX = minX;
        }
        _playerFlyout.Location = new Point(plyX, origin.Y + screen.Bottom - _playerFlyout.Height - 6);
        if (_playerOpen && !_playerFlyout.Visible) _playerFlyout.Show();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        PositionFlyouts();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            if (_channelOpen || _controlOpen || _playerOpen) { _channelOpen = _controlOpen = _playerOpen = false; HideFlyouts(); Invalidate(); e.Handled = true; }
            else if (_fullscreen) { ToggleFullscreen(); e.Handled = true; }
        }
        else if (e.KeyCode == Keys.F) { ToggleFullscreen(); e.Handled = true; }
        else if (e.KeyCode == Keys.C) { ToggleCrop(); e.Handled = true; }
        else if (e.KeyCode == Keys.G) { ToggleGrilleStyle(); e.Handled = true; }
        else if (e.KeyCode == Keys.Space) { PlayPauseRequested?.Invoke(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideFlyouts();
            Hide();
            Closed?.Invoke();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _frameCache?.Dispose();
            _channelFlyout.Dispose();
            _controlFlyout.Dispose();
            _playerFlyout.Dispose();
            _tip.Dispose();
            _osdTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private Rectangle HousingBounds => new(
        WoodPad + ChromePad,
        WoodPad + ChromePad,
        Math.Max(60, ClientSize.Width - (WoodPad + ChromePad) * 2),
        Math.Max(60, ClientSize.Height - (WoodPad + ChromePad) * 2));

    private Rectangle ScreenBounds
    {
        get
        {
            Rectangle h = HousingBounds;
            return new Rectangle(
                h.Left + RimLeft,
                h.Top + RimTop,
                Math.Max(40, h.Width - RimLeft - RimRight),
                Math.Max(40, h.Height - RimTop - RimBottom));
        }
    }

    private RectangleF ChannelTabRect
    {
        get
        {
            Rectangle h = HousingBounds;
            float tabH = 54f;
            return new RectangleF(h.Right - RimRight + 2, h.Top + (h.Height - RimBottom - tabH) / 2f, RimRight - 3, tabH);
        }
    }

    private RectangleF ControlsTabRect
    {
        get
        {
            Rectangle h = HousingBounds;
            return new RectangleF(h.Left + RimLeft, h.Bottom - RimBottom + 4, 108, RimBottom - 7);
        }
    }

    private RectangleF PlayerTabRect
    {
        get
        {
            Rectangle h = HousingBounds;
            float w = 114f;
            return new RectangleF(h.Left + (h.Width - w) / 2f, h.Bottom - RimBottom + 4, w, RimBottom - 7);
        }
    }

    private RectangleF SubToggleRect
    {
        get
        {
            Rectangle h = HousingBounds;
            return new RectangleF(h.Right - RimRight - 64, h.Bottom - RimBottom + 4, 64, RimBottom - 7);
        }
    }

    private BezelHit HitBezel(Point p)
    {
        if (_fullscreen) return BezelHit.None;
        if (_channels.Count > 0 && ChannelTabRect.Contains(p)) return BezelHit.ChannelTab;
        if (ControlsTabRect.Contains(p)) return BezelHit.ControlsTab;
        if (PlayerTabRect.Contains(p)) return BezelHit.PlayerTab;
        if (SubToggleRect.Contains(p)) return BezelHit.SubToggle;
        return BezelHit.None;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        BezelHit hit = HitBezel(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Cursor = hit != BezelHit.None ? Cursors.Hand : Cursors.Default;
            string tip = hit switch
            {
                BezelHit.ChannelTab => "Channels flyout (click to show / hide)",
                BezelHit.ControlsTab => "Picture, volume & glass sliders (click to show / hide)",
                BezelHit.PlayerTab => "Player controls (click to show / hide)",
                BezelHit.SubToggle => "Subtitles (click to cycle tracks)",
                _ => "",
            };
            _tip.SetToolTip(this, tip);
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != BezelHit.None) { _hover = BezelHit.None; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        switch (HitBezel(e.Location))
        {
            case BezelHit.ChannelTab: ToggleChannelFlyout(); break;
            case BezelHit.ControlsTab: ToggleControlFlyout(); break;
            case BezelHit.PlayerTab: TogglePlayerFlyout(); break;
            case BezelHit.SubToggle: SubtitlesRequested?.Invoke(); break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (HitBezel(e.Location) == BezelHit.ChannelTab && _channels.Count > 0)
            StepChannelRequested?.Invoke(e.Delta > 0 ? 1 : -1);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        if (_fullscreen)
        {
            _picture.Bounds = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
            _picture.Region?.Dispose();
            _picture.Region = null;
            _cropRatio = null;
            return;
        }
        Rectangle screen = ScreenBounds;
        _picture.Bounds = screen;
        UpdateCrop();
        using GraphicsPath round = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), Math.Max(8f, screen.Height * ScreenCornerFrac));
        _picture.Region?.Dispose();
        _picture.Region = new Region(round);
        PositionFlyouts();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_fullscreen) { e.Graphics.Clear(Color.Black); return; }
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;

        if (_frameCache == null || _cacheSize != ClientSize)
        {
            _frameCache?.Dispose();
            _cacheSize = ClientSize;
            _frameCache = RenderCabinetFrame(ClientSize);
        }
        e.Graphics.DrawImageUnscaled(_frameCache, 0, 0);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Right bezel '<' / '>' vertical bracket tab (no heavy box)
        if (_channels.Count > 0)
        {
            RectangleF tr = ChannelTabRect;
            DrawEdgeChevron(g, tr, _channelOpen ? ">" : "<", _hover == BezelHit.ChannelTab, _channelOpen);
        }

        // Bottom-left | CONTROLS |, centered | R O D A | (player menu), and bottom-right | SUB |
        using (var menuFont = new Font("Segoe UI", 8.0f, FontStyle.Bold))
        using (var badgeFont = new Font("Segoe UI", 9.0f, FontStyle.Bold))
        {
            LayeredFlyout.DrawBarMenu(g, ControlsTabRect, "CONTROLS", _hover == BezelHit.ControlsTab, _controlOpen, menuFont);
            LayeredFlyout.DrawBarMenu(g, PlayerTabRect, "R O D A", _hover == BezelHit.PlayerTab, _playerOpen, badgeFont);
            LayeredFlyout.DrawBarMenu(g, SubToggleRect, "SUB", _hover == BezelHit.SubToggle, _subsActive, menuFont);
        }

        // Transient OSD readout on bottom rim (to the right of | CONTROLS |, never fighting libVLC's HWND)
        if (!string.IsNullOrEmpty(_osdText))
        {
            using var font = new Font("Consolas", 8.5f, FontStyle.Bold);
            SizeF sz = g.MeasureString(_osdText, font);
            RectangleF cTab = ControlsTabRect;
            float x = cTab.Right + 10;
            float y = cTab.Top + (cTab.Height - sz.Height) / 2f;
            using var fg = new SolidBrush(Color.FromArgb(255, 156, 242, 255));
            g.DrawString(_osdText, font, fg, x, y);
        }
    }

    private static void DrawEdgeChevron(Graphics g, RectangleF r, string glyph, bool hover, bool active)
    {
        Color barCol = active ? Color.FromArgb(240, 112, 232, 252) : hover ? Color.FromArgb(220, 235, 240, 244) : Color.FromArgb(135, 178, 174, 164);
        Color txtCol = active ? Color.FromArgb(255, 224, 252, 255) : hover ? Color.White : Color.FromArgb(220, 218, 210);
        using (var pen = new Pen(barCol, 1.2f))
        {
            g.DrawLine(pen, r.X + 4, r.Y + 4, r.Right - 4, r.Y + 4);
            g.DrawLine(pen, r.X + 4, r.Bottom - 4, r.Right - 4, r.Bottom - 4);
        }
        using var font = new Font("Segoe UI", 10f, FontStyle.Bold);
        SizeF sz = g.MeasureString(glyph, font);
        using var tb = new SolidBrush(txtCol);
        g.DrawString(glyph, font, tb, r.X + (r.Width - sz.Width) / 2f, r.Y + (r.Height - sz.Height) / 2f);
    }

    /// <summary>Builds the photorealistic walnut-and-chrome cabinet frame by 9-slicing the authentic outer walnut wood
    /// and chrome trim from Assets/tv-front.jpg, framing the expanded dark CRT housing + centered | R O D A | badge.</summary>
    private Bitmap RenderCabinetFrame(Size sz)
    {
        var bmp = new Bitmap(sz.Width, sz.Height);
        using Graphics g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // 1. Real oiled American walnut wood perimeter + outer chrome frame 9-sliced from Assets/tv-front.jpg
        if (FrontPlate != null)
        {
            int fw = FrontPlate.Width, fh = FrontPlate.Height;
            int srcEdge = 58; // captures full walnut wood + outer chrome bezel of tv-front.jpg
            int dstEdge = WoodPad + ChromePad + 2;
            // Four mitered corners
            g.DrawImage(FrontPlate, new Rectangle(0, 0, dstEdge, dstEdge), new Rectangle(0, 0, srcEdge, srcEdge), GraphicsUnit.Pixel);
            g.DrawImage(FrontPlate, new Rectangle(sz.Width - dstEdge, 0, dstEdge, dstEdge), new Rectangle(fw - srcEdge, 0, srcEdge, srcEdge), GraphicsUnit.Pixel);
            g.DrawImage(FrontPlate, new Rectangle(0, sz.Height - dstEdge, dstEdge, dstEdge), new Rectangle(0, fh - srcEdge, srcEdge, srcEdge), GraphicsUnit.Pixel);
            g.DrawImage(FrontPlate, new Rectangle(sz.Width - dstEdge, sz.Height - dstEdge, dstEdge, dstEdge), new Rectangle(fw - srcEdge, fh - srcEdge, srcEdge, srcEdge), GraphicsUnit.Pixel);
            // Four stretched straight wood+chrome strips
            g.DrawImage(FrontPlate, new Rectangle(dstEdge, 0, sz.Width - dstEdge * 2, dstEdge), new Rectangle(srcEdge, 0, fw - srcEdge * 2, srcEdge), GraphicsUnit.Pixel);
            g.DrawImage(FrontPlate, new Rectangle(dstEdge, sz.Height - dstEdge, sz.Width - dstEdge * 2, dstEdge), new Rectangle(srcEdge, fh - srcEdge, fw - srcEdge * 2, srcEdge), GraphicsUnit.Pixel);
            g.DrawImage(FrontPlate, new Rectangle(0, dstEdge, dstEdge, sz.Height - dstEdge * 2), new Rectangle(0, srcEdge, srcEdge, fh - srcEdge * 2), GraphicsUnit.Pixel);
            g.DrawImage(FrontPlate, new Rectangle(sz.Width - dstEdge, dstEdge, dstEdge, sz.Height - dstEdge * 2), new Rectangle(fw - srcEdge, srcEdge, srcEdge, fh - srcEdge * 2), GraphicsUnit.Pixel);
        }
        else
        {
            g.Clear(Color.FromArgb(72, 42, 22));
        }

        // 2. Crisp brushed-chrome outer rectangular trim framing the expanded CRT housing
        var outerChrome = new Rectangle(WoodPad, WoodPad, sz.Width - WoodPad * 2, sz.Height - WoodPad * 2);
        using (var chromeBrush = new LinearGradientBrush(outerChrome, Color.FromArgb(244, 243, 238), Color.FromArgb(146, 144, 138), 90f))
            g.FillRectangle(chromeBrush, outerChrome);
        using (var chromeRim = new Pen(Color.FromArgb(70, 68, 62), 1f))
            g.DrawRectangle(chromeRim, outerChrome);

        // 3. Dark satin CRT housing filling the entire outer chrome frame
        Rectangle h = HousingBounds;
        using (var housingBrush = new LinearGradientBrush(h, Color.FromArgb(30, 32, 35), Color.FromArgb(14, 16, 18), 90f))
            g.FillRectangle(housingBrush, h);
        using (var innerBevel = new Pen(Color.FromArgb(75, 255, 255, 255), 1f))
            g.DrawRectangle(innerBevel, h.X + 0.5f, h.Y + 0.5f, h.Width - 1f, h.Height - 1f);

        // 4. Subtle sculpted CRT recessed lip around the curved video opening
        Rectangle screen = ScreenBounds;
        var recess = new RectangleF(screen.X - 3, screen.Y - 3, screen.Width + 6, screen.Height + 6);
        using (GraphicsPath recPath = Rounded(recess, Math.Max(9f, screen.Height * ScreenCornerFrac + 2f)))
        {
            using var recFill = new SolidBrush(Color.FromArgb(8, 10, 12));
            using var recEdge = new Pen(Color.FromArgb(55, 220, 224, 228), 1.1f);
            g.FillPath(recFill, recPath);
            g.DrawPath(recEdge, recPath);
        }

        return bmp;
    }

    private static Bitmap? LoadPlate()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fruor.Assets.tv-front.jpg");
        if (stream == null) return null;
        using var loaded = new Bitmap(stream);
        return new Bitmap(loaded);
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
