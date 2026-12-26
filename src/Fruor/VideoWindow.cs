// Where a film's picture is drawn: a late-1960s walnut-and-chrome colour television cabinet (photorealistic studio
// front plate with no maker's name or mark; live video renders inside the recessed curved CRT opening). The set is a
// frame: the program that started Fruor works the picture.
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

    // Exact pure-black CRT glass opening inside Assets/tv-front.jpg (1248x832: L=156..840, T=140..653).
    private const float ScreenX = 0.1245f;
    private const float ScreenY = 0.1680f;
    private const float ScreenW = 0.5495f;
    private const float ScreenH = 0.6175f;
    private const float ScreenCornerFrac = 0.048f;

    // Exact perforated speaker grille interior inside Assets/tv-front.jpg (1248x832: inside chrome trim above COLOUR TUBE).
    private const float GrilleX = 0.761f;
    private const float GrilleY = 0.122f;
    private const float GrilleW = 0.138f;
    private const float GrilleH = 0.332f;

    // Normalized cabinet control centers & radii measured on Assets/tv-front.jpg (1248x832).
    private enum ControlId { None, Brightness, Colour, Contrast, Subtitles, ColorBadge, ChannelDial, PullOnVol, Headphones, SpeakerGrille, ColourTubeBar }
    private static readonly (ControlId Id, float Cx, float Cy, float Rx, float Ry, string Tip)[] Hotspots =
    [
        (ControlId.Brightness,    0.128f, 0.900f, 0.025f, 0.038f, "Brightness (drag or scroll · double-click to reset)"),
        (ControlId.Colour,        0.200f, 0.900f, 0.025f, 0.038f, "Colour / B&W (drag or scroll · double-click to reset)"),
        (ControlId.Contrast,      0.273f, 0.900f, 0.025f, 0.038f, "Contrast (drag or scroll · double-click to reset)"),
        (ControlId.Subtitles,     0.345f, 0.900f, 0.025f, 0.038f, "Subtitles (click to cycle tracks)"),
        (ControlId.ColourTubeBar, 0.829f, 0.487f, 0.072f, 0.022f, "Grille display style: Black dots / Glowing dots (click or press G)"),
        (ControlId.ColorBadge,    0.829f, 0.564f, 0.024f, 0.040f, "Fill CRT / Original aspect (click or press C)"),
        (ControlId.ChannelDial,   0.829f, 0.728f, 0.056f, 0.084f, "Channel selector (click or scroll to step)"),
        (ControlId.PullOnVol,     0.838f, 0.902f, 0.025f, 0.038f, "Volume (drag or scroll) · Click to power off TV"),
        (ControlId.Headphones,    0.907f, 0.896f, 0.020f, 0.038f, "Mute / Unmute"),
    ];

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly Bitmap? FrontPlate = LoadPlate();

    private readonly Panel _picture = new() { BackColor = Color.Black };
    private Bitmap? _scaledCache;
    private Size _cacheSize;
    private volatile string? _cropRatio = "4:3";
    private bool _fillScreen = true;
    private bool _fullscreen;
    private FormBorderStyle _savedBorder;
    private Rectangle _savedBounds;
    private FormWindowState _savedState;
    private readonly ToolStripMenuItem _fillItem = new("Fill CRT (crop bars)") { Checked = true };
    private readonly ToolStripMenuItem _fullItem = new("Fullscreen (F / double-click)");
    private readonly ToolStripMenuItem _glowGrilleItem = new("Glowing grille dots (G)");
    private bool _grilleGlowing;
    private readonly ToolTip _tip = new() { InitialDelay = 250, ReshowDelay = 120 };
    private readonly System.Windows.Forms.Timer _osdTimer = new() { Interval = 1800 };
    private ControlId _hover = ControlId.None;
    private ControlId _drag = ControlId.None;
    private Point _dragStart;
    private bool _dragMoved;
    private float _dragStartVal;
    private float _brightness = 1f, _colour = 1f, _contrast = 1f;
    private int _volume = 80;
    private int _channelIndex;
    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private int _grilleScroll;
    private int _grilleHoverRow = -1;
    private string? _osdText;

    public new event Action? Closed;
    public event Action? PlayPauseRequested;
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
        ClientSize = new Size(1110, 740);   // matches the 3:2 studio front plate
        MinimumSize = new Size(510, 340);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(46, 30, 19);

        var menu = new ContextMenuStrip();
        _fullItem.Click += (_, _) => ToggleFullscreen();
        _fillItem.Click += (_, _) => ToggleCrop();
        _glowGrilleItem.Click += (_, _) => ToggleGrilleStyle();
        var subItem = new ToolStripMenuItem("Cycle subtitles");
        subItem.Click += (_, _) => SubtitlesRequested?.Invoke();
        var resetPic = new ToolStripMenuItem("Reset picture (brightness / colour / contrast)");
        resetPic.Click += (_, _) => ResetPicture();
        var closeItem = new ToolStripMenuItem("Close TV");
        closeItem.Click += (_, _) => Close();
        menu.Items.AddRange([_fullItem, _fillItem, _glowGrilleItem, subItem, resetPic, new ToolStripSeparator(), closeItem]);

        ContextMenuStrip = menu;
        _picture.ContextMenuStrip = menu;
        DoubleClick += (_, _) => { if (HitControl(PointToClient(Cursor.Position)) == ControlId.None) ToggleFullscreen(); };
        _picture.DoubleClick += (_, _) => ToggleFullscreen();
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); _osdText = null; Invalidate(); };
        Controls.Add(_picture);
    }

    public void SetChannelIndex(int index) => BeginInvoke(() =>
    {
        if (_channelIndex == index) return;
        _channelIndex = index;
        KeepActiveInGrilleView();
        Invalidate();
    });

    public void SetChannels(IReadOnlyList<string> names, int index) => BeginInvoke(() =>
    {
        _channels = names;
        _channelIndex = index;
        KeepActiveInGrilleView();
        Invalidate();
    });

    private void KeepActiveInGrilleView()
    {
        if (_channels.Count <= DotMatrix.VisibleRows) { _grilleScroll = 0; return; }
        int maxTop = _channels.Count - DotMatrix.VisibleRows;
        if (_channelIndex < _grilleScroll) _grilleScroll = _channelIndex;
        else if (_channelIndex >= _grilleScroll + DotMatrix.VisibleRows) _grilleScroll = _channelIndex - DotMatrix.VisibleRows + 1;
        _grilleScroll = Math.Clamp(_grilleScroll, 0, maxTop);
    }

    private RectangleF GrilleRect => new(
        ClientSize.Width * GrilleX,
        ClientSize.Height * GrilleY,
        ClientSize.Width * GrilleW,
        ClientSize.Height * GrilleH);

    public void ShowOsd(string text) => BeginInvoke(() =>
    {
        _osdText = text;
        _osdTimer.Stop();
        _osdTimer.Start();
        Invalidate();
    });

    private void ResetPicture()
    {
        _brightness = _colour = _contrast = 1f;
        PictureChanged?.Invoke(_brightness, _contrast, _colour);
        ShowOsd("PICTURE RESET");
    }

    private ControlId HitControl(Point p)
    {
        if (_fullscreen || ClientSize.Width <= 0 || ClientSize.Height <= 0) return ControlId.None;
        if (_channels.Count > 0 && GrilleRect.Contains(p)) return ControlId.SpeakerGrille;
        float nx = p.X / (float)ClientSize.Width;
        float ny = p.Y / (float)ClientSize.Height;
        foreach (var h in Hotspots)
        {
            float dx = (nx - h.Cx) / h.Rx;
            float dy = (ny - h.Cy) / h.Ry;
            if (dx * dx + dy * dy <= 1.15f) return h.Id;
        }
        return ControlId.None;
    }

    private RectangleF ControlRect(ControlId id)
    {
        foreach (var h in Hotspots)
            if (h.Id == id)
                return new RectangleF(
                    (h.Cx - h.Rx) * ClientSize.Width,
                    (h.Cy - h.Ry) * ClientSize.Height,
                    h.Rx * 2 * ClientSize.Width,
                    h.Ry * 2 * ClientSize.Height);
        return RectangleF.Empty;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag != ControlId.None)
        {
            int deltaY = _dragStart.Y - e.Y;
            if (Math.Abs(deltaY) > 3) _dragMoved = true;
            if (_dragMoved) AdjustDragged(deltaY / 120f);
            return;
        }
        ControlId hit = HitControl(e.Location);
        int nextRow = hit == ControlId.SpeakerGrille
            ? DotMatrix.HitRow(GrilleRect, e.Y, Math.Min(DotMatrix.VisibleRows, Math.Max(0, _channels.Count - _grilleScroll)))
            : -1;
        if (hit != _hover || nextRow != _grilleHoverRow)
        {
            _hover = hit;
            _grilleHoverRow = nextRow;
            Cursor = hit is ControlId.Brightness or ControlId.Colour or ControlId.Contrast or ControlId.PullOnVol
                ? Cursors.SizeNS
                : hit != ControlId.None ? Cursors.Hand : Cursors.Default;
            string tip = hit == ControlId.SpeakerGrille ? "Channel list (click to tune · scroll to browse)" : "";
            foreach (var h in Hotspots) if (h.Id == hit) { tip = h.Tip; break; }
            _tip.SetToolTip(this, tip);
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != ControlId.None || _grilleHoverRow >= 0)
        {
            _hover = ControlId.None;
            _grilleHoverRow = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        ControlId hit = HitControl(e.Location);
        if (hit == ControlId.None) return;

        if (e.Clicks == 2 && hit is ControlId.Brightness or ControlId.Colour or ControlId.Contrast)
        {
            if (hit == ControlId.Brightness) _brightness = 1f;
            else if (hit == ControlId.Colour) _colour = 1f;
            else _contrast = 1f;
            PictureChanged?.Invoke(_brightness, _contrast, _colour);
            ShowOsd($"{hit.ToString().ToUpperInvariant()} 100%");
            return;
        }

        if (hit is ControlId.Brightness or ControlId.Colour or ControlId.Contrast or ControlId.PullOnVol)
        {
            _drag = hit;
            _dragStart = e.Location;
            _dragMoved = false;
            _dragStartVal = hit switch
            {
                ControlId.Brightness => _brightness,
                ControlId.Colour => _colour,
                ControlId.Contrast => _contrast,
                _ => _volume / 100f,
            };
            Capture = true;
            return;
        }

        if (hit == ControlId.SpeakerGrille)
        {
            int shown = Math.Min(DotMatrix.VisibleRows, Math.Max(0, _channels.Count - _grilleScroll));
            int row = DotMatrix.HitRow(GrilleRect, e.Y, shown);
            if (row >= 0) TuneChannelRequested?.Invoke(_grilleScroll + row);
            return;
        }
        if (hit == ControlId.ColourTubeBar) { ToggleGrilleStyle(); return; }
        if (hit == ControlId.ColorBadge) ToggleCrop();
        else if (hit == ControlId.Subtitles) SubtitlesRequested?.Invoke();
        else if (hit == ControlId.Headphones) MuteRequested?.Invoke();
        else if (hit == ControlId.ChannelDial)
        {
            // Click left half of rotary dial = previous channel, right half = next channel
            float cx = ControlRect(ControlId.ChannelDial).Left + ControlRect(ControlId.ChannelDial).Width / 2f;
            StepChannelRequested?.Invoke(e.X < cx ? -1 : 1);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == ControlId.None) return;
        ControlId was = _drag;
        bool moved = _dragMoved;
        _drag = ControlId.None;
        Capture = false;
        // Clicking PULL ON/VOL without dragging powers off the TV
        if (was == ControlId.PullOnVol && !moved) Close();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int dir = e.Delta > 0 ? 1 : -1;
        ControlId hit = HitControl(e.Location);
        switch (hit)
        {
            case ControlId.SpeakerGrille:
                if (_channels.Count > DotMatrix.VisibleRows)
                {
                    _grilleScroll = Math.Clamp(_grilleScroll - dir * 2, 0, _channels.Count - DotMatrix.VisibleRows);
                    Invalidate();
                }
                break;
            case ControlId.ChannelDial:
                StepChannelRequested?.Invoke(dir);
                break;
            case ControlId.Brightness:
                _brightness = Math.Clamp(_brightness + dir * 0.08f, 0.4f, 1.8f);
                PictureChanged?.Invoke(_brightness, _contrast, _colour);
                ShowOsd($"BRIGHT {(int)Math.Round(_brightness * 100)}%");
                break;
            case ControlId.Colour:
                _colour = Math.Clamp(_colour + dir * 0.12f, 0f, 2f);
                PictureChanged?.Invoke(_brightness, _contrast, _colour);
                ShowOsd(_colour <= 0.02f ? "B&W MODE" : $"COLOUR {(int)Math.Round(_colour * 100)}%");
                break;
            case ControlId.Contrast:
                _contrast = Math.Clamp(_contrast + dir * 0.08f, 0.4f, 1.8f);
                PictureChanged?.Invoke(_brightness, _contrast, _colour);
                ShowOsd($"CONTRAST {(int)Math.Round(_contrast * 100)}%");
                break;
            case ControlId.PullOnVol:
                _volume = Math.Clamp(_volume + dir * 5, 0, 100);
                VolumeChanged?.Invoke(_volume);
                break;
        }
    }

    private void AdjustDragged(float delta)
    {
        switch (_drag)
        {
            case ControlId.Brightness:
                _brightness = Math.Clamp(_dragStartVal + delta, 0.4f, 1.8f);
                PictureChanged?.Invoke(_brightness, _contrast, _colour);
                ShowOsd($"BRIGHT {(int)Math.Round(_brightness * 100)}%");
                break;
            case ControlId.Colour:
                _colour = Math.Clamp(_dragStartVal + delta * 1.4f, 0f, 2f);
                PictureChanged?.Invoke(_brightness, _contrast, _colour);
                ShowOsd(_colour <= 0.02f ? "B&W MODE" : $"COLOUR {(int)Math.Round(_colour * 100)}%");
                break;
            case ControlId.Contrast:
                _contrast = Math.Clamp(_dragStartVal + delta, 0.4f, 1.8f);
                PictureChanged?.Invoke(_brightness, _contrast, _colour);
                ShowOsd($"CONTRAST {(int)Math.Round(_contrast * 100)}%");
                break;
            case ControlId.PullOnVol:
                _volume = Math.Clamp((int)Math.Round((_dragStartVal + delta) * 100), 0, 100);
                VolumeChanged?.Invoke(_volume);
                break;
        }
    }

    private void ToggleGrilleStyle()
    {
        _grilleGlowing = !_grilleGlowing;
        _glowGrilleItem.Checked = _grilleGlowing;
        ShowOsd(_grilleGlowing ? "GRILLE: GLOW DOTS" : "GRILLE: BLACK DOTS");
    }

    private void ToggleCrop()
    {
        _fillScreen = !_fillScreen;
        _fillItem.Checked = _fillScreen;
        UpdateCrop();
        ShowOsd(_fillScreen ? "FILL CRT" : "ORIGINAL ASPECT");
    }

    private void UpdateCrop()
    {
        if (_fullscreen || !_fillScreen)
        {
            _cropRatio = null;
            return;
        }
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
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && _fullscreen) { ToggleFullscreen(); e.Handled = true; }
        else if (e.KeyCode == Keys.F) { ToggleFullscreen(); e.Handled = true; }
        else if (e.KeyCode == Keys.C) { ToggleCrop(); e.Handled = true; }
        else if (e.KeyCode == Keys.G) { ToggleGrilleStyle(); e.Handled = true; }
        else if (e.KeyCode == Keys.Space) { PlayPauseRequested?.Invoke(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Match the Windows 11 title bar to the walnut wood cabinet (silently ignored on older Windows).
        int dark = 1;
        int captionColor = 0x001B293C;   // COLORREF 0x00BBGGRR for warm dark walnut (#3C291B)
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
        }
        else if (Visible)
        {
            Hide();
        }
    });

    /// <summary>Surfaces the TV cabinet above background/maximized windows without stealing keyboard focus or staying pinned on top.</summary>
    private void RaiseToFront()
    {
        const uint flags = SwpNoMove | SwpNoSize | SwpNoActivate;
        SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, flags);
        SetWindowPos(Handle, HwndNoTopmost, 0, 0, 0, 0, flags);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            Closed?.Invoke();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _scaledCache?.Dispose();
            _tip.Dispose();
            _osdTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private Rectangle ScreenBounds => new(
        (int)Math.Round(ClientSize.Width * ScreenX),
        (int)Math.Round(ClientSize.Height * ScreenY),
        Math.Max(16, (int)Math.Round(ClientSize.Width * ScreenW)),
        Math.Max(16, (int)Math.Round(ClientSize.Height * ScreenH)));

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
        using GraphicsPath round = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), Math.Max(6f, screen.Height * ScreenCornerFrac));
        _picture.Region?.Dispose();
        _picture.Region = new Region(round);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_fullscreen)
        {
            e.Graphics.Clear(Color.Black);
            return;
        }
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0 || FrontPlate == null) return;
        if (_scaledCache == null || _cacheSize != ClientSize)
        {
            _scaledCache?.Dispose();
            _cacheSize = ClientSize;
            _scaledCache = new Bitmap(ClientSize.Width, ClientSize.Height);
            using Graphics g = Graphics.FromImage(_scaledCache);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(FrontPlate, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
        }
        e.Graphics.DrawImageUnscaled(_scaledCache, 0, 0);

        // Round-dot raster channel listing shining through the perforated speaker grille
        if (_channels.Count > 0)
            DotMatrix.Draw(e.Graphics, GrilleRect, _channels, _channelIndex, _grilleScroll, _grilleHoverRow, _hover == ControlId.SpeakerGrille, _grilleGlowing);

        // Rotate the physical rotary channel dial graphic cleanly to match the active channel (30 deg per click)
        if (_channelIndex % 12 != 0)
        {
            RectangleF dialRect = ControlRect(ControlId.ChannelDial);
            float cx = dialRect.Left + dialRect.Width / 2f;
            float cy = dialRect.Top + dialRect.Height / 2f;
            float rad = Math.Min(dialRect.Width, dialRect.Height) * 0.47f;
            var state = e.Graphics.Save();
            using var clip = new GraphicsPath();
            clip.AddEllipse(cx - rad, cy - rad, rad * 2, rad * 2);
            e.Graphics.SetClip(clip);
            e.Graphics.SmoothingMode = SmoothingMode.HighQuality;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.TranslateTransform(cx, cy);
            e.Graphics.RotateTransform((_channelIndex % 12) * 30f);
            e.Graphics.TranslateTransform(-cx, -cy);
            e.Graphics.DrawImageUnscaled(_scaledCache, 0, 0);
            e.Graphics.Restore(state);
        }

        // Subtle chrome hover highlight ring on the hovered cabinet control
        if (_hover != ControlId.None && _hover != ControlId.SpeakerGrille)
        {
            RectangleF hr = ControlRect(_hover);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(140, 240, 232, 210), 1.6f);
            if (_hover == ControlId.ColorBadge || _hover == ControlId.Headphones || _hover == ControlId.ColourTubeBar)
                e.Graphics.DrawRectangle(pen, hr.X, hr.Y, hr.Width, hr.Height);
            else
                e.Graphics.DrawEllipse(pen, hr);
        }

        // Flicker-free vintage status readout in the dark bottom bezel strip (never fights libVLC's HWND)
        if (!string.IsNullOrEmpty(_osdText))
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float fontSize = Math.Clamp(ClientSize.Height * 0.018f, 9f, 14f);
            using var font = new Font("Consolas", fontSize, FontStyle.Bold);
            SizeF sz = e.Graphics.MeasureString(_osdText, font);
            float x = ClientSize.Width * 0.44f - sz.Width / 2f;
            float y = ClientSize.Height * 0.898f - sz.Height / 2f;
            using var bg = new SolidBrush(Color.FromArgb(215, 16, 20, 24));
            using var border = new Pen(Color.FromArgb(140, 108, 224, 248), 1f);
            using var fg = new SolidBrush(Color.FromArgb(255, 168, 244, 255));
            var pill = new RectangleF(x - 8, y - 3, sz.Width + 16, sz.Height + 6);
            using GraphicsPath pillPath = Rounded(pill, 4f);
            e.Graphics.FillPath(bg, pillPath);
            e.Graphics.DrawPath(border, pillPath);
            e.Graphics.DrawString(_osdText, font, fg, x, y);
        }
    }

    private static Bitmap? LoadPlate()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fruor.Assets.tv-front.jpg");
        if (stream == null) return null;
        using var loaded = new Bitmap(stream);
        return new Bitmap(loaded);   // detached copy so the resource stream can close cleanly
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
