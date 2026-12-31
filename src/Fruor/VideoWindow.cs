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
    private const int WmHotkey = 0x0312;
    private const int WmAppCommand = 0x0319;
    private const int HkPlayPause = 1, HkNext = 2, HkPrev = 3, HkStop = 4;
    private const uint VkMediaNext = 0xB0, VkMediaPrev = 0xB1, VkMediaStop = 0xB2, VkMediaPlayPause = 0xB3;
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

    private enum BezelHit { None, ChannelTab, ControlsTab, LibraryTab, PlayerTab, SubToggle }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    private static readonly Bitmap? FrontPlate = LoadPlate();

    private readonly bool _standalone;
    private readonly Panel _picture = new() { BackColor = Color.Black };
    private readonly CrtStagePanel _stage = new() { Visible = false };
    private readonly ChannelFlyout _channelFlyout;
    private readonly ControlFlyout _controlFlyout;
    private readonly PlayerFlyout _playerFlyout;
    private readonly CrtWarmupOverlay _crtOverlay;
    private readonly ScanlinesOverlay _scanlinesOverlay;
    private readonly CaptionOverlay _captionOverlay;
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
    private bool _liveCaptionActive;
    private bool _scanlines;
    private bool _crtSoundsEnabled = true;
    private bool _hotkeysRegistered;
    private bool _powerOffFinished;
    private FormBorderStyle _savedBorder;
    private Rectangle _savedBounds;
    private FormWindowState _savedState;
    private BezelHit _hover = BezelHit.None;
    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private string? _osdText;
    private bool _osdRight;

    private readonly ToolStripMenuItem _fillItem = new("Fill CRT (crop bars)") { Checked = true };
    private readonly ToolStripMenuItem _fullItem = new("Fullscreen (F / double-click)");
    private readonly ToolStripMenuItem _glowGrilleItem = new("Glowing raster dots (G)") { Checked = true };
    private readonly ToolStripMenuItem _scanlinesItem = new("CRT scanlines (S)");
    private readonly ToolStripMenuItem _crtSoundsItem = new("CRT power sounds") { Checked = true };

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
    public event Action<string>? AiCaptionsRequested;
    public event Action<string>? GenerateSrtRequested;
    public event Action? FavToggleRequested;
    public event Action? FavModeRequested;
    public event Action? LibraryRequested;
    public event Action<string, int>? TrackerActionRequested;
    public event Action<int>? SleepTimerRequested;
    public event Action<bool>? CrtSoundsChanged;
    public event Action<int, bool, bool, bool>? TvPrefsChanged;

    /// <summary>The window libVLC draws into.</summary>
    public nint Picture => _picture.Handle;

    /// <summary>Current W:H aspect ratio of the curved CRT opening (or null when letterbox fit is chosen).</summary>
    public string? CropRatio => _cropRatio;

    public VideoWindow(bool standalone = false)
    {
        _standalone = standalone;
        Text = standalone ? "Spoke-Fruor" : "Roda deck";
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
        _channelFlyout.FavModeRequested += () => FavModeRequested?.Invoke();
        _channelFlyout.FavToggleRequested += () => FavToggleRequested?.Invoke();
        _channelFlyout.GuideModeChanged += PositionFlyouts;

        _controlFlyout = new ControlFlyout(this);
        _controlFlyout.PictureChanged += (b, c, s) => PictureChanged?.Invoke(b, c, s);
        _controlFlyout.VolumeChanged += v => VolumeChanged?.Invoke(v);
        _controlFlyout.MuteToggled += () => MuteRequested?.Invoke();
        _controlFlyout.GlassChanged += (alpha, pct) => { SetGlassAlpha(alpha); EmitTvPrefs(pct); };

        _playerFlyout = new PlayerFlyout(this);
        _playerFlyout.PlayPauseRequested += () => PlayPauseRequested?.Invoke();
        _playerFlyout.StopRequested += () => StopRequested?.Invoke();
        _playerFlyout.PreviousRequested += () => StepChannelRequested?.Invoke(-1);
        _playerFlyout.NextRequested += () => StepChannelRequested?.Invoke(1);
        _playerFlyout.SeekRequested += sec => SeekRequested?.Invoke(sec);
        _playerFlyout.SeekDeltaRequested += delta => SeekDeltaRequested?.Invoke(delta);
        _playerFlyout.FillToggled += ToggleCrop;
        _playerFlyout.FullscreenRequested += ToggleFullscreen;

        _crtOverlay = new CrtWarmupOverlay(this);
        _scanlinesOverlay = new ScanlinesOverlay(this);
        _captionOverlay = new CaptionOverlay(this);

        var menu = new ContextMenuStrip();
        _fullItem.Click += (_, _) => ToggleFullscreen();
        _fillItem.Click += (_, _) => ToggleCrop();
        _glowGrilleItem.Click += (_, _) => ToggleGrilleStyle();
        _scanlinesItem.Click += (_, _) => ToggleScanlines();
        _crtSoundsItem.Click += (_, _) =>
        {
            _crtSoundsEnabled = !_crtSoundsEnabled;
            _crtSoundsItem.Checked = _crtSoundsEnabled;
            CrtSoundsChanged?.Invoke(_crtSoundsEnabled);
            ShowOsd(_crtSoundsEnabled ? "CRT SOUNDS ON" : "CRT SOUNDS OFF");
        };
        var sleepMenu = new ToolStripMenuItem("Sleep timer");
        foreach (int mins in new[] { 0, 15, 30, 60, 90 })
        {
            var mi = new ToolStripMenuItem(mins == 0 ? "Off" : $"{mins} min");
            mi.Click += (_, _) => SleepTimerRequested?.Invoke(mins);
            sleepMenu.DropDownItems.Add(mi);
        }
        var chItem = new ToolStripMenuItem("Channels flyout");
        chItem.Click += (_, _) => ToggleChannelFlyout();
        var guideItem = new ToolStripMenuItem("TV Guide (E)");
        guideItem.Click += (_, _) => ToggleGuideMode();
        var ctlItem = new ToolStripMenuItem("Controls flyout");
        ctlItem.Click += (_, _) => ToggleControlFlyout();
        var plyItem = new ToolStripMenuItem("Player flyout");
        plyItem.Click += (_, _) => TogglePlayerFlyout();
        var subItem = new ToolStripMenuItem("Cycle subtitles");
        subItem.Click += (_, _) => SubtitlesRequested?.Invoke();
        ToolStripMenuItem? aiMenu = null;
        if (!_standalone)
        {
            aiMenu = new ToolStripMenuItem("AI Captions (Whisper)");
            var aiNo = new ToolStripMenuItem("Live captions — Norwegian (W)");
            aiNo.Click += (_, _) => AiCaptionsRequested?.Invoke("no");
            var aiEn = new ToolStripMenuItem("Live captions — English");
            aiEn.Click += (_, _) => AiCaptionsRequested?.Invoke("en");
            var aiTr = new ToolStripMenuItem("Live captions — Translate to English");
            aiTr.Click += (_, _) => AiCaptionsRequested?.Invoke("translate");
            var aiOff = new ToolStripMenuItem("Live captions — Off");
            aiOff.Click += (_, _) => AiCaptionsRequested?.Invoke("off");
            var srtNo = new ToolStripMenuItem("Generate .srt file — Norwegian");
            srtNo.Click += (_, _) => GenerateSrtRequested?.Invoke("no");
            var srtEn = new ToolStripMenuItem("Generate .srt file — English");
            srtEn.Click += (_, _) => GenerateSrtRequested?.Invoke("en");
            var srtTr = new ToolStripMenuItem("Generate .srt file — Translate to English");
            srtTr.Click += (_, _) => GenerateSrtRequested?.Invoke("translate");
            aiMenu.DropDownItems.AddRange([aiNo, aiEn, aiTr, aiOff, new ToolStripSeparator(), srtNo, srtEn, srtTr]);
        }
        var resetPic = new ToolStripMenuItem("Reset picture");
        resetPic.Click += (_, _) => { _controlFlyout.ResetPicture(); ShowOsd("PICTURE RESET"); };
        var closeItem = new ToolStripMenuItem(_standalone ? "Exit" : "Close TV");
        closeItem.Click += (_, _) => Close();
        if (_standalone)
        {
            var libItem = new ToolStripMenuItem("Open library... (O)");
            libItem.Click += (_, _) => LibraryRequested?.Invoke();
            menu.Items.Add(libItem);
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.AddRange([_fullItem, _fillItem, _scanlinesItem, _glowGrilleItem, _crtSoundsItem, sleepMenu, new ToolStripSeparator(), chItem, guideItem, ctlItem, plyItem, subItem]);
        if (aiMenu != null) menu.Items.Add(aiMenu);
        menu.Items.AddRange([resetPic, new ToolStripSeparator(), closeItem]);

        ContextMenuStrip = menu;
        _picture.ContextMenuStrip = menu;
        _stage.ContextMenuStrip = menu;
        _stage.ChannelMuteClicked += ch => TrackerActionRequested?.Invoke("mute", ch);
        _stage.ChannelSoloClicked += ch => TrackerActionRequested?.Invoke("solo", ch);
        _stage.AmigaFilterClicked += () => TrackerActionRequested?.Invoke("amiga", 0);
        DoubleClick += (_, _) => { if (HitBezel(PointToClient(Cursor.Position)) == BezelHit.None) ToggleFullscreen(); };
        _picture.DoubleClick += (_, _) => ToggleFullscreen();
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); _osdText = null; Invalidate(); };
        Controls.Add(_picture);
        Controls.Add(_stage);
    }

    protected override bool ShowWithoutActivation => !_standalone;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        int captionColor = 0x001B293C;   // warm dark walnut (#3C291B)
        int textColor = 0x00D4DCE6;      // warm soft cream (#E6DCD4)
        _ = DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmwaCaptionColor, ref captionColor, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmwaTextColor, ref textColor, sizeof(int));
        if (_standalone && !_hotkeysRegistered)
        {
            _hotkeysRegistered = true;
            _ = RegisterHotKey(Handle, HkPlayPause, 0, VkMediaPlayPause);
            _ = RegisterHotKey(Handle, HkNext, 0, VkMediaNext);
            _ = RegisterHotKey(Handle, HkPrev, 0, VkMediaPrev);
            _ = RegisterHotKey(Handle, HkStop, 0, VkMediaStop);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            int id = (int)m.WParam;
            if (id == HkPlayPause) PlayPauseRequested?.Invoke();
            else if (id == HkNext) StepChannelRequested?.Invoke(1);
            else if (id == HkPrev) StepChannelRequested?.Invoke(-1);
            else if (id == HkStop) StopRequested?.Invoke();
            return;
        }
        if (m.Msg == WmAppCommand)
        {
            int cmd = ((int)m.LParam >> 16) & 0xFFF;
            if (cmd == 14) { PlayPauseRequested?.Invoke(); m.Result = 1; return; }      // APPCOMMAND_MEDIA_PLAY_PAUSE
            if (cmd == 11) { StepChannelRequested?.Invoke(1); m.Result = 1; return; }   // APPCOMMAND_MEDIA_NEXTTRACK
            if (cmd == 12) { StepChannelRequested?.Invoke(-1); m.Result = 1; return; }  // APPCOMMAND_MEDIA_PREVIOUSTRACK
            if (cmd == 13) { StopRequested?.Invoke(); m.Result = 1; return; }           // APPCOMMAND_MEDIA_STOP
        }
        base.WndProc(ref m);
    }

    public void ShowPicture(bool wanted, bool raise) => BeginInvoke(() =>
    {
        if (_standalone)
        {
            if (wanted && WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (wanted && raise && !Visible) Show();
            PositionFlyouts();
            return;
        }
        if (wanted)
        {
            bool wasHidden = !Visible || _crtOverlay.IsPoweringOff;
            _crtOverlay.Cancel();
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (wasHidden || raise) RaiseToFront();
            PositionFlyouts();
            if (wasHidden) TriggerPowerOn();
        }
        else if (Visible && !_crtOverlay.IsPoweringOff)
        {
            HideFlyouts();
            TriggerPowerOff(() => { if (!IsDisposed && Visible) Hide(); });
        }
    });

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_standalone) TriggerPowerOn();
    }

    private (Rectangle Rect, float Radius) CrtOverlayGeometry()
    {
        Point origin = PointToScreen(Point.Empty);
        if (_fullscreen)
            return (new Rectangle(origin.X, origin.Y, ClientSize.Width, ClientSize.Height), 0f);
        Rectangle screen = ScreenBounds;
        return (new Rectangle(origin.X + screen.Left, origin.Y + screen.Top, screen.Width, screen.Height), Math.Max(8f, screen.Height * ScreenCornerFrac));
    }

    private void TriggerPowerOn()
    {
        if (!Visible || WindowState == FormWindowState.Minimized) return;
        CrtSounds.PlayPowerOn(_crtSoundsEnabled);
        var (rect, radius) = CrtOverlayGeometry();
        _crtOverlay.PlayOn(rect, radius);
    }

    private void TriggerPowerOff(Action onFinished)
    {
        if (!Visible || WindowState == FormWindowState.Minimized) { onFinished(); return; }
        CrtSounds.PlayPowerOff(_crtSoundsEnabled);
        if (_scanlinesOverlay.Visible) _scanlinesOverlay.Hide();
        if (_captionOverlay.Visible) _captionOverlay.Hide();
        var (rect, radius) = CrtOverlayGeometry();
        _crtOverlay.PlayOff(rect, radius, onFinished);
    }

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

    public void SetFavState(bool favMode, bool starred) =>
        BeginInvoke(() => _channelFlyout.SetFavState(favMode, starred));

    public void SetEpg(IReadOnlyList<EpgItem> items) =>
        BeginInvoke(() => _channelFlyout.SetEpg(items));

    public void SetMusicStage(MusicStageState? state) => BeginInvoke(() =>
    {
        _stage.SetMusic(state);
        SyncStageVisibility();
    });

    public void SetTrackerStage(TrackerSnapshot? snap) => BeginInvoke(() =>
    {
        _stage.SetTracker(snap);
        SyncStageVisibility();
    });

    private void SyncStageVisibility()
    {
        bool showStage = _stage.HasContent;
        if (_stage.Visible != showStage)
        {
            _stage.Visible = showStage;
            _picture.Visible = !showStage;
            if (showStage) _stage.BringToFront();
        }
    }

    public void SetTvPrefs(int glassPercent, bool fillScreen, bool glowRaster, bool? scanlines = null, bool? silent = null) => BeginInvoke(() =>
    {
        int clamped = Math.Clamp(glassPercent, 0, 100);
        int alpha = Math.Clamp((int)Math.Round((100 - clamped) * 2.55f), 2, 248);
        _controlFlyout.SetGlassPercent(clamped);
        SetGlassAlpha(alpha);
        _fillScreen = fillScreen;
        _fillItem.Checked = _fillScreen;
        _playerFlyout.SetFillActive(_fillScreen);
        UpdateCrop();
        _channelFlyout.SetGlowing(glowRaster);
        _glowGrilleItem.Checked = glowRaster;
        if (scanlines.HasValue)
        {
            _scanlines = scanlines.Value;
            _scanlinesItem.Checked = _scanlines;
            PositionFlyouts();
        }
        if (silent.HasValue)
        {
            _crtSoundsEnabled = !silent.Value;
            _crtSoundsItem.Checked = _crtSoundsEnabled;
        }
    });

    private void EmitTvPrefs(int? glassPercent = null) =>
        TvPrefsChanged?.Invoke(glassPercent ?? _controlFlyout.GlassPercent, _fillScreen, _channelFlyout.IsGlowing, _scanlines);

    private void ToggleScanlines()
    {
        _scanlines = !_scanlines;
        _scanlinesItem.Checked = _scanlines;
        PositionFlyouts();
        EmitTvPrefs();
        ShowOsd(_scanlines ? "SCANLINES ON" : "SCANLINES OFF");
    }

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

    public void SetLiveCaption(string? text, string? badge) => BeginInvoke(() =>
    {
        bool hasBadge = !string.IsNullOrWhiteSpace(badge);
        _liveCaptionActive = hasBadge || !string.IsNullOrWhiteSpace(text);
        _captionOverlay.SetCaption(text, badge);
        SyncCaptionOverlay();
        Invalidate();
    });

    public void ShowOsd(string text) => BeginInvoke(() =>
    {
        _osdText = text;
        _osdRight = text.StartsWith("SUB", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("NO SUB", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("RASTER", StringComparison.OrdinalIgnoreCase);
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
        if (_scanlinesOverlay?.Visible == true) _scanlinesOverlay.Hide();
        if (_captionOverlay?.Visible == true && (!Visible || WindowState == FormWindowState.Minimized || _crtOverlay?.IsPoweringOff == true))
            _captionOverlay.Hide();
    }

    private void SyncCaptionOverlay()
    {
        if (_captionOverlay == null) return;
        bool want = _captionOverlay.HasCaption && Visible && WindowState != FormWindowState.Minimized && _crtOverlay?.IsPoweringOff != true;
        if (want)
        {
            var (rect, radius) = CrtOverlayGeometry();
            _captionOverlay.SyncBounds(rect, radius);
            if (!_captionOverlay.Visible) _captionOverlay.Show();
        }
        else if (_captionOverlay.Visible)
        {
            _captionOverlay.Hide();
        }
    }

    private void ToggleChannelFlyout()
    {
        if (_fullscreen || _channels.Count == 0) return;
        _channelOpen = !_channelOpen;
        if (_channelOpen) { PositionFlyouts(); _channelFlyout.Show(); }
        else { _channelFlyout.Hide(); PositionFlyouts(); }
        Invalidate();
    }

    private void ToggleGuideMode()
    {
        if (_fullscreen) return;
        if (!_channelFlyout.HasEpg) { ShowOsd("NO TV GUIDE FOR THIS CHANNEL"); return; }
        if (!_channelOpen)
        {
            _channelOpen = true;
            if (!_channelFlyout.GuideMode) _channelFlyout.ToggleGuideMode();
            PositionFlyouts();
            _channelFlyout.Show();
            Invalidate();
            return;
        }
        _channelFlyout.ToggleGuideMode();
        PositionFlyouts();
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
        else { _playerFlyout.Hide(); PositionFlyouts(); }
        Invalidate();
    }

    private void ToggleGrilleStyle()
    {
        bool next = !_channelFlyout.IsGlowing;
        _channelFlyout.SetGlowing(next);
        _glowGrilleItem.Checked = next;
        EmitTvPrefs();
        ShowOsd(next ? "RASTER: GLOW" : "RASTER: BLACK");
    }

    private void ToggleCrop()
    {
        _fillScreen = !_fillScreen;
        _fillItem.Checked = _fillScreen;
        _playerFlyout.SetFillActive(_fillScreen);
        UpdateCrop();
        EmitTvPrefs();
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
        SyncCaptionOverlay();
        if (_channelFlyout == null || _controlFlyout == null || _playerFlyout == null) return;
        if (!Visible || _fullscreen || WindowState == FormWindowState.Minimized) { HideFlyouts(); return; }
        Rectangle screen = ScreenBounds;
        Point origin = PointToScreen(Point.Empty);

        // Full-width black/translucent player controls bar spanning the entire width of the video above | R O D A |
        int plyW = Math.Max(340, screen.Width - 12);
        int plyH = _playerFlyout.Height;
        int plyY = origin.Y + screen.Bottom - plyH - 6;
        _playerFlyout.Bounds = new Rectangle(origin.X + screen.Left + 6, plyY, plyW, plyH);
        if (_playerOpen && !_playerFlyout.Visible) _playerFlyout.Show();

        // Reserve bottom clearance above PlayerFlyout when open so neither Channels nor Controls ever overlap it
        int bottomReserve = _playerOpen ? plyH + 14 : 6;

        // Wide vertical channel raster flyout (expands slightly when showing Full TV Guide synopses)
        int chW = _channelFlyout.GuideMode
            ? Math.Clamp((int)(ClientSize.Width * 0.42), 320, 440)
            : Math.Clamp((int)(ClientSize.Width * 0.34), 260, 380);
        int chH = Math.Max(140, screen.Height - bottomReserve - 10);
        int chX = origin.X + screen.Right - chW - 4;
        _channelFlyout.Bounds = new Rectangle(chX, origin.Y + screen.Top + 8, chW, chH);
        if (_channelOpen && _channels.Count > 0 && !_channelFlyout.Visible) _channelFlyout.Show();

        // Compact 5-slider vertical control flyout floating cleanly on the bottom-left (stacked above PlayerFlyout if open)
        int ctlX = origin.X + screen.Left + 6;
        int ctlY = Math.Max(origin.Y + screen.Top + 8, origin.Y + screen.Bottom - bottomReserve - _controlFlyout.Height);
        _controlFlyout.Location = new Point(ctlX, ctlY);
        if (_controlOpen && !_controlFlyout.Visible) _controlFlyout.Show();

        if (_crtOverlay?.Visible == true)
        {
            var (rect, radius) = CrtOverlayGeometry();
            _crtOverlay.SyncBounds(rect, radius);
        }
        if (_scanlinesOverlay != null)
        {
            bool wantScanlines = _scanlines && Visible && WindowState != FormWindowState.Minimized && !_stage.Visible && _crtOverlay?.IsPoweringOff != true;
            if (wantScanlines)
            {
                var (rect, radius) = CrtOverlayGeometry();
                _scanlinesOverlay.SyncBounds(rect, radius);
                if (!_scanlinesOverlay.Visible) _scanlinesOverlay.Show();
            }
            else if (_scanlinesOverlay.Visible)
            {
                _scanlinesOverlay.Hide();
            }
        }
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
        else if (e.KeyCode == Keys.S) { ToggleScanlines(); e.Handled = true; }
        else if (e.KeyCode == Keys.E) { ToggleGuideMode(); e.Handled = true; }
        else if (!_standalone && e.KeyCode == Keys.W) { AiCaptionsRequested?.Invoke(_liveCaptionActive ? "off" : "toggle"); e.Handled = true; }
        else if (e.KeyCode == Keys.L && _stage.HasContent) { _stage.ToggleSecondaryView(); e.Handled = true; }
        else if (e.KeyCode == Keys.A && _stage.HasContent) { TrackerActionRequested?.Invoke("amiga", 0); e.Handled = true; }
        else if (e.KeyCode == Keys.R) { SeekRequested?.Invoke(0); ShowOsd("RESTARTED 0:00"); e.Handled = true; }
        else if (_standalone && e.KeyCode == Keys.O) { LibraryRequested?.Invoke(); e.Handled = true; }
        else if (e.KeyCode == Keys.Space) { PlayPauseRequested?.Invoke(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_standalone)
        {
            if (e.CloseReason == CloseReason.UserClosing && !_powerOffFinished && !_crtOverlay.IsPoweringOff && Visible && WindowState != FormWindowState.Minimized)
            {
                e.Cancel = true;
                HideFlyouts();
                TriggerPowerOff(() =>
                {
                    _powerOffFinished = true;
                    if (!IsDisposed) Close();
                });
                return;
            }
            _crtOverlay.Cancel();
            HideFlyouts();
            Closed?.Invoke();
        }
        else if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideFlyouts();
            if (!_crtOverlay.IsPoweringOff && Visible && WindowState != FormWindowState.Minimized)
            {
                TriggerPowerOff(() =>
                {
                    if (!IsDisposed && Visible) Hide();
                    Closed?.Invoke();
                });
            }
            else
            {
                _crtOverlay.Cancel();
                Hide();
                Closed?.Invoke();
            }
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_hotkeysRegistered && IsHandleCreated)
            {
                _hotkeysRegistered = false;
                _ = UnregisterHotKey(Handle, HkPlayPause);
                _ = UnregisterHotKey(Handle, HkNext);
                _ = UnregisterHotKey(Handle, HkPrev);
                _ = UnregisterHotKey(Handle, HkStop);
            }
            _frameCache?.Dispose();
            _captionOverlay.Dispose();
            _scanlinesOverlay.Dispose();
            _crtOverlay.Dispose();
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
            return new RectangleF(h.Left + RimLeft, h.Bottom - RimBottom + 4, 42, RimBottom - 7);
        }
    }

    private RectangleF LibraryTabRect
    {
        get
        {
            Rectangle h = HousingBounds;
            return new RectangleF(h.Left + RimLeft + 46, h.Bottom - RimBottom + 4, 42, RimBottom - 7);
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
            return new RectangleF(h.Right - RimRight - 42, h.Bottom - RimBottom + 4, 42, RimBottom - 7);
        }
    }

    private BezelHit HitBezel(Point p)
    {
        if (_fullscreen) return BezelHit.None;
        if (_channels.Count > 0 && ChannelTabRect.Contains(p)) return BezelHit.ChannelTab;
        if (ControlsTabRect.Contains(p)) return BezelHit.ControlsTab;
        if (_standalone && LibraryTabRect.Contains(p)) return BezelHit.LibraryTab;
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
                BezelHit.LibraryTab => "Open library (O) — Live TV, Movies, Favourites & files",
                BezelHit.PlayerTab => "Player controls (click to show / hide)",
                BezelHit.SubToggle => _standalone
                    ? "Subtitles (click to cycle tracks)"
                    : "Subtitles (left-click: tracks · right-click: Whisper AI captions & .srt)",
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
            case BezelHit.LibraryTab: LibraryRequested?.Invoke(); break;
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
            _stage.Bounds = _picture.Bounds;
            _stage.Region?.Dispose();
            _stage.Region = null;
            _cropRatio = null;
            return;
        }
        Rectangle screen = ScreenBounds;
        _picture.Bounds = screen;
        _stage.Bounds = screen;
        UpdateCrop();
        float cornerR = Math.Max(8f, screen.Height * ScreenCornerFrac);
        using GraphicsPath round1 = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), cornerR);
        _picture.Region?.Dispose();
        _picture.Region = new Region(round1);
        using GraphicsPath round2 = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), cornerR);
        _stage.Region?.Dispose();
        _stage.Region = new Region(round2);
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

        // Bottom-left | sliders icon | (plus | library icon | in standalone mode), centered | R O D A |, bottom-right | subs icon |
        DrawBezelIconTab(g, ControlsTabRect, _hover == BezelHit.ControlsTab, _controlOpen, DrawSlidersIcon);
        if (_standalone)
            DrawBezelIconTab(g, LibraryTabRect, _hover == BezelHit.LibraryTab, false, DrawLibraryIcon);
        using (var badgeFont = new Font("Segoe UI", 9.0f, FontStyle.Bold))
            LayeredFlyout.DrawBarMenu(g, PlayerTabRect, "R O D A", _hover == BezelHit.PlayerTab, _playerOpen, badgeFont);
        DrawBezelIconTab(g, SubToggleRect, _hover == BezelHit.SubToggle, _subsActive || _liveCaptionActive, DrawSubsIcon);

        // Transient OSD readout on the bottom rim beside the control that triggered it
        // (subtitle/raster messages sit right beside | SUB | on the right; volume/picture messages sit beside | CONTROLS | on the left)
        if (!string.IsNullOrEmpty(_osdText))
        {
            using var font = new Font("Consolas", 8.2f, FontStyle.Bold);
            using var fg = new SolidBrush(Color.FromArgb(255, 156, 242, 255));
            using var sf = new StringFormat
            {
                LineAlignment = StringAlignment.Center,
                Alignment = _osdRight ? StringAlignment.Far : StringAlignment.Near,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap,
            };
            RectangleF pTab = PlayerTabRect;
            float leftStart = (_standalone ? LibraryTabRect.Right : ControlsTabRect.Right) + 10;
            RectangleF box = _osdRight
                ? new RectangleF(pTab.Right + 10, SubToggleRect.Top, Math.Max(20, SubToggleRect.Left - pTab.Right - 20), SubToggleRect.Height)
                : new RectangleF(leftStart, ControlsTabRect.Top, Math.Max(20, pTab.Left - leftStart - 10), ControlsTabRect.Height);
            g.DrawString(_osdText, font, fg, box, sf);
        }
    }

    private static void DrawBezelIconTab(Graphics g, RectangleF r, bool hover, bool active, Action<Graphics, float, float, Color> drawGlyph)
    {
        if (hover || active)
        {
            using var wash = new SolidBrush(active ? Color.FromArgb(85, 34, 118, 145) : Color.FromArgb(65, 255, 255, 255));
            g.FillRectangle(wash, r.X + 2, r.Y + 1, r.Width - 4, r.Height - 2);
        }
        Color barCol = active ? Color.FromArgb(245, 112, 232, 252) : hover ? Color.FromArgb(230, 235, 240, 244) : Color.FromArgb(165, 198, 194, 184);
        Color inkCol = active ? Color.FromArgb(255, 214, 252, 255) : hover ? Color.White : Color.FromArgb(238, 234, 224);
        float y0 = r.Y + 3, y1 = r.Bottom - 3;
        using (var pen = new Pen(barCol, 1.3f))
        {
            g.DrawLine(pen, r.X + 2, y0, r.X + 2, y1);
            g.DrawLine(pen, r.Right - 2, y0, r.Right - 2, y1);
        }
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        drawGlyph(g, cx + 0.7f, cy + 0.7f, Color.FromArgb(180, 0, 0, 0));
        drawGlyph(g, cx, cy, inkCol);
    }

    private static void DrawSlidersIcon(Graphics g, float cx, float cy, Color color)
    {
        using var track = new Pen(color, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var thumb = new Pen(color, 2.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float[] xs = [cx - 5f, cx, cx + 5f];
        float[] ys = [cy - 1.5f, cy + 2f, cy - 2.2f];
        for (int i = 0; i < 3; i++)
        {
            g.DrawLine(track, xs[i], cy - 5f, xs[i], cy + 5f);
            g.DrawLine(thumb, xs[i] - 1.8f, ys[i], xs[i] + 1.8f, ys[i]);
        }
    }

    private static void DrawLibraryIcon(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [
            new PointF(cx - 7.5f, cy - 4.5f),
            new PointF(cx - 2.0f, cy - 4.5f),
            new PointF(cx - 0.5f, cy - 2.5f),
            new PointF(cx + 7.5f, cy - 2.5f),
            new PointF(cx + 7.5f, cy + 4.8f),
            new PointF(cx - 7.5f, cy + 4.8f),
            new PointF(cx - 7.5f, cy - 4.5f),
        ]);
    }

    private static void DrawSubsIcon(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawRectangle(pen, cx - 7.5f, cy - 5f, 15f, 10f);
        g.DrawLine(pen, cx - 5f, cy + 0.6f, cx + 0.5f, cy + 0.6f);
        g.DrawLine(pen, cx + 2.5f, cy + 0.6f, cx + 5f, cy + 0.6f);
        g.DrawLine(pen, cx - 5f, cy + 3f, cx - 1.8f, cy + 3f);
        g.DrawLine(pen, cx + 0.2f, cy + 3f, cx + 5f, cy + 3f);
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
