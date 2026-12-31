// Pure WPF 1968 walnut-and-chrome Roda TV cabinet hosting libVLC via VlcHwndHost (~75% pure video area, Per-Monitor V2 DPI).
// The round-dot raster channel list ('<' right tab), 5 vertical picture/volume/glass sliders, full-width player controls bar,
// CRT warm-up animation, scanlines, and Whisper live captions float cleanly as owned transparent WPF windows over libVLC.
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Fruor;

internal sealed class VideoWindow : Window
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

    private const double WoodPad = 14;
    private const double ChromePad = 5;
    private const double RimTop = 10, RimLeft = 14, RimRight = 22, RimBottom = 28;
    private const double ScreenCornerFrac = 0.036;

    private enum BezelHit { None, ChannelTab, ControlsTab, LibraryTab, PlayerTab, SubToggle }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    private static readonly BitmapImage? FrontPlate = LoadPlate();
    private static readonly CroppedBitmap[]? PlateSlices = SlicePlate(FrontPlate);

    private readonly bool _standalone;
    private readonly Grid _root = new();
    private readonly CabinetCanvas _cabinet;
    private readonly VlcHwndHost _picture = new();
    private readonly CrtStagePanel _stage = new() { Visibility = Visibility.Collapsed };
    private readonly ChannelFlyout _channelFlyout;
    private readonly ControlFlyout _controlFlyout;
    private readonly PlayerFlyout _playerFlyout;
    private readonly CrtWarmupOverlay _crtOverlay;
    private readonly ScanlinesOverlay _scanlinesOverlay;
    private readonly CaptionOverlay _captionOverlay;
    private readonly DispatcherTimer _osdTimer = new() { Interval = TimeSpan.FromMilliseconds(1800) };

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
    private bool _shuttingDown;
    private bool _shownOnce;
    private WindowStyle _savedStyle;
    private ResizeMode _savedResize;
    private WindowState _savedState;
    private Rect _savedBounds;
    private BezelHit _hover = BezelHit.None;
    private IReadOnlyList<string> _channels = Array.Empty<string>();
    private string? _osdText;
    private bool _osdRight;
    private nint _hwnd;

    private readonly MenuItem _fillItem = new() { Header = "Fill CRT (crop bars)", IsCheckable = true, IsChecked = true };
    private readonly MenuItem _fullItem = new() { Header = "Fullscreen (F / double-click)", IsCheckable = true };
    private readonly MenuItem _glowGrilleItem = new() { Header = "Glowing raster dots (G)", IsCheckable = true, IsChecked = true };
    private readonly MenuItem _scanlinesItem = new() { Header = "CRT scanlines (S)", IsCheckable = true };
    private readonly MenuItem _crtSoundsItem = new() { Header = "CRT power sounds", IsCheckable = true, IsChecked = true };
    private readonly ContextMenu _menu;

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

    public nint Picture => EnsurePictureHandle();
    public string? CropRatio => _cropRatio;

    public VideoWindow(bool standalone = false)
    {
        _standalone = standalone;
        Title = standalone ? "Spoke-Fruor" : "Roda deck";
        Width = 1076;
        Height = 688;
        MinWidth = 536;
        MinHeight = 368;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowActivated = standalone;
        Background = FlyoutChrome.B(255, 46, 30, 19);

        // Overlays start unowned and bind Owner = this lazily once the window is shown visibly
        _channelFlyout = new ChannelFlyout(null!);
        _channelFlyout.TuneRequested += idx => TuneChannelRequested?.Invoke(idx);
        _channelFlyout.FavModeRequested += () => FavModeRequested?.Invoke();
        _channelFlyout.FavToggleRequested += () => FavToggleRequested?.Invoke();
        _channelFlyout.GuideModeChanged += PositionFlyouts;

        _controlFlyout = new ControlFlyout(null!);
        _controlFlyout.PictureChanged += (b, c, s) => PictureChanged?.Invoke(b, c, s);
        _controlFlyout.VolumeChanged += v => VolumeChanged?.Invoke(v);
        _controlFlyout.MuteToggled += () => MuteRequested?.Invoke();
        _controlFlyout.GlassChanged += (alpha, pct) => { SetGlassAlpha(alpha); EmitTvPrefs(pct); };

        _playerFlyout = new PlayerFlyout(null!);
        _playerFlyout.PlayPauseRequested += () => PlayPauseRequested?.Invoke();
        _playerFlyout.StopRequested += () => StopRequested?.Invoke();
        _playerFlyout.PreviousRequested += () => StepChannelRequested?.Invoke(-1);
        _playerFlyout.NextRequested += () => StepChannelRequested?.Invoke(1);
        _playerFlyout.SeekRequested += sec => SeekRequested?.Invoke(sec);
        _playerFlyout.SeekDeltaRequested += delta => SeekDeltaRequested?.Invoke(delta);
        _playerFlyout.FillToggled += ToggleCrop;
        _playerFlyout.FullscreenRequested += ToggleFullscreen;

        _crtOverlay = new CrtWarmupOverlay(null!);
        _scanlinesOverlay = new ScanlinesOverlay(null!);
        _captionOverlay = new CaptionOverlay(null!);

        _menu = BuildContextMenu();
        _cabinet = new CabinetCanvas(RenderCabinetOverlay);
        _cabinet.ContextMenu = _menu;
        _stage.ContextMenu = _menu;

        _picture.HorizontalAlignment = HorizontalAlignment.Left;
        _picture.VerticalAlignment = VerticalAlignment.Top;
        _picture.DoubleClicked += ToggleFullscreen;
        _picture.RightClicked += OpenContextMenu;

        _stage.HorizontalAlignment = HorizontalAlignment.Left;
        _stage.VerticalAlignment = VerticalAlignment.Top;
        _stage.ChannelMuteClicked += ch => TrackerActionRequested?.Invoke("mute", ch);
        _stage.ChannelSoloClicked += ch => TrackerActionRequested?.Invoke("solo", ch);
        _stage.AmigaFilterClicked += () => TrackerActionRequested?.Invoke("amiga", 0);

        _root.Children.Add(_cabinet);
        _root.Children.Add(_picture);
        _root.Children.Add(_stage);
        Content = _root;

        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); _osdText = null; _cabinet.InvalidateVisual(); };

        SourceInitialized += OnSourceInitialized;
        LocationChanged += (_, _) => PositionFlyouts();
        SizeChanged += (_, _) => LayoutCrt();
        StateChanged += (_, _) => PositionFlyouts();
        ContentRendered += (_, _) =>
        {
            if (!_shownOnce)
            {
                _shownOnce = true;
                if (_standalone && IsVisible && Opacity > 0.5) TriggerPowerOn();
            }
        };
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        _fullItem.Click += (_, _) => ToggleFullscreen();
        _fillItem.Click += (_, _) => ToggleCrop();
        _glowGrilleItem.Click += (_, _) => ToggleGrilleStyle();
        _scanlinesItem.Click += (_, _) => ToggleScanlines();
        _crtSoundsItem.Click += (_, _) =>
        {
            _crtSoundsEnabled = _crtSoundsItem.IsChecked;
            CrtSoundsChanged?.Invoke(_crtSoundsEnabled);
            ShowOsd(_crtSoundsEnabled ? "CRT SOUNDS ON" : "CRT SOUNDS OFF");
        };

        var sleepMenu = new MenuItem { Header = "Sleep timer" };
        foreach (int mins in new[] { 0, 15, 30, 60, 90 })
        {
            var mi = new MenuItem { Header = mins == 0 ? "Off" : $"{mins} min" };
            mi.Click += (_, _) => SleepTimerRequested?.Invoke(mins);
            sleepMenu.Items.Add(mi);
        }

        if (_standalone)
        {
            var libItem = new MenuItem { Header = "Open library... (O)" };
            libItem.Click += (_, _) => LibraryRequested?.Invoke();
            menu.Items.Add(libItem);
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(_fullItem);
        menu.Items.Add(_fillItem);
        menu.Items.Add(_scanlinesItem);
        menu.Items.Add(_glowGrilleItem);
        menu.Items.Add(_crtSoundsItem);
        menu.Items.Add(sleepMenu);
        menu.Items.Add(new Separator());

        void AddItem(string header, Action click)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => click();
            menu.Items.Add(mi);
        }

        AddItem("Channels flyout", ToggleChannelFlyout);
        AddItem("TV Guide (E)", ToggleGuideMode);
        AddItem("Controls flyout", ToggleControlFlyout);
        AddItem("Player flyout", TogglePlayerFlyout);
        AddItem("Cycle subtitles", () => SubtitlesRequested?.Invoke());

        if (!_standalone)
        {
            var aiMenu = new MenuItem { Header = "AI Captions (Whisper)" };
            void AddAi(string header, Action click)
            {
                var mi = new MenuItem { Header = header };
                mi.Click += (_, _) => click();
                aiMenu.Items.Add(mi);
            }
            AddAi("Live captions — Norwegian (W)", () => AiCaptionsRequested?.Invoke("no"));
            AddAi("Live captions — English", () => AiCaptionsRequested?.Invoke("en"));
            AddAi("Live captions — Translate to English", () => AiCaptionsRequested?.Invoke("translate"));
            AddAi("Live captions — Off", () => AiCaptionsRequested?.Invoke("off"));
            aiMenu.Items.Add(new Separator());
            AddAi("Generate .srt file — Norwegian", () => GenerateSrtRequested?.Invoke("no"));
            AddAi("Generate .srt file — English", () => GenerateSrtRequested?.Invoke("en"));
            AddAi("Generate .srt file — Translate to English", () => GenerateSrtRequested?.Invoke("translate"));
            menu.Items.Add(aiMenu);
        }

        AddItem("Reset picture", () => { _controlFlyout.ResetPicture(); ShowOsd("PICTURE RESET"); });
        menu.Items.Add(new Separator());
        AddItem(_standalone ? "Exit" : "Close TV", Close);
        return menu;
    }

    private void OpenContextMenu()
    {
        _menu.PlacementTarget = this;
        _menu.IsOpen = true;
    }

    private nint EnsurePictureHandle()
    {
        if (_picture.VideoHandle != 0) return _picture.VideoHandle;
        bool prevTaskbar = ShowInTaskbar;
        double prevOpacity = Opacity;
        ShowInTaskbar = false;
        Opacity = 0;
        Show();
        UpdateLayout();
        Hide();
        Opacity = prevOpacity;
        ShowInTaskbar = prevTaskbar;
        _shownOnce = false;
        return _picture.VideoHandle;
    }

    private void EnsureOwned(Window child)
    {
        if (child.Owner == null && IsVisible)
            child.Owner = this;
    }

    private void ShowOverlay(Window child)
    {
        EnsureOwned(child);
        if (!child.IsVisible) child.Show();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        int dark = 1;
        int captionColor = 0x001B293C;   // warm dark walnut (#3C291B)
        int textColor = 0x00D4DCE6;      // warm soft cream (#E6DCD4)
        _ = DwmSetWindowAttribute(_hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(_hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));
        _ = DwmSetWindowAttribute(_hwnd, DwmwaTextColor, ref textColor, sizeof(int));

        var src = HwndSource.FromHwnd(_hwnd);
        src?.AddHook(WndProc);

        if (_standalone && !_hotkeysRegistered)
        {
            _hotkeysRegistered = true;
            _ = RegisterHotKey(_hwnd, HkPlayPause, 0, VkMediaPlayPause);
            _ = RegisterHotKey(_hwnd, HkNext, 0, VkMediaNext);
            _ = RegisterHotKey(_hwnd, HkPrev, 0, VkMediaPrev);
            _ = RegisterHotKey(_hwnd, HkStop, 0, VkMediaStop);
        }
        LayoutCrt();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            int id = (int)wParam;
            if (id == HkPlayPause) PlayPauseRequested?.Invoke();
            else if (id == HkNext) StepChannelRequested?.Invoke(1);
            else if (id == HkPrev) StepChannelRequested?.Invoke(-1);
            else if (id == HkStop) StopRequested?.Invoke();
            handled = true;
            return 1;
        }
        if (msg == WmAppCommand)
        {
            int cmd = ((int)lParam >> 16) & 0xFFF;
            if (cmd == 14) { PlayPauseRequested?.Invoke(); handled = true; return 1; }
            if (cmd == 11) { StepChannelRequested?.Invoke(1); handled = true; return 1; }
            if (cmd == 12) { StepChannelRequested?.Invoke(-1); handled = true; return 1; }
            if (cmd == 13) { StopRequested?.Invoke(); handled = true; return 1; }
        }
        return 0;
    }

    public void ShowPicture(bool wanted, bool raise) => Dispatcher.BeginInvoke(() =>
    {
        if (_shuttingDown) return;
        if (_standalone)
        {
            if (wanted && WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (wanted && raise && !IsVisible) Show();
            PositionFlyouts();
            return;
        }
        if (wanted)
        {
            bool wasHidden = !IsVisible || _crtOverlay.IsPoweringOff;
            _crtOverlay.Cancel();
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (wasHidden || raise) RaiseToFront();
            LayoutCrt();
            PositionFlyouts();
            if (wasHidden) TriggerPowerOn();
        }
        else if (IsVisible && !_crtOverlay.IsPoweringOff)
        {
            HideFlyouts();
            TriggerPowerOff(() => { if (!_shuttingDown && IsVisible) Hide(); });
        }
    });

    private (Rect DipRect, double Radius) CrtOverlayGeometry()
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Point originPx = _root.PointToScreen(new Point(0, 0));
        double ox = originPx.X / dpi.DpiScaleX;
        double oy = originPx.Y / dpi.DpiScaleY;
        if (_fullscreen)
            return (new Rect(ox, oy, _root.ActualWidth, _root.ActualHeight), 0);
        Rect screen = ScreenBounds;
        return (new Rect(ox + screen.Left, oy + screen.Top, screen.Width, screen.Height), Math.Max(8, screen.Height * ScreenCornerFrac));
    }

    private void TriggerPowerOn()
    {
        if (!IsVisible || WindowState == WindowState.Minimized || _root.ActualWidth <= 0) return;
        CrtSounds.PlayPowerOn(_crtSoundsEnabled);
        var (rect, radius) = CrtOverlayGeometry();
        EnsureOwned(_crtOverlay);
        _crtOverlay.PlayOn(rect, radius);
    }

    private void TriggerPowerOff(Action onFinished)
    {
        if (!IsVisible || WindowState == WindowState.Minimized || _root.ActualWidth <= 0) { onFinished(); return; }
        CrtSounds.PlayPowerOff(_crtSoundsEnabled);
        if (_scanlinesOverlay.IsVisible) _scanlinesOverlay.Hide();
        if (_captionOverlay.IsVisible) _captionOverlay.Hide();
        var (rect, radius) = CrtOverlayGeometry();
        EnsureOwned(_crtOverlay);
        _crtOverlay.PlayOff(rect, radius, onFinished);
    }

    public void SetChannelIndex(int index) => Dispatcher.BeginInvoke(() => _channelFlyout.SetActive(index));

    public void SetChannels(IReadOnlyList<string> names, int index) => Dispatcher.BeginInvoke(() =>
    {
        _channels = names;
        _channelFlyout.UpdateData(names, index);
        if (names.Count == 0 && _channelOpen)
        {
            _channelOpen = false;
            _channelFlyout.Hide();
        }
        _cabinet.InvalidateVisual();
    });

    public void SetMuted(bool muted) => Dispatcher.BeginInvoke(() => _controlFlyout.SetMuted(muted));

    public void SetPlaybackState(bool playing, bool paused, string? title, double position, double length, bool seekable) =>
        Dispatcher.BeginInvoke(() => _playerFlyout.UpdatePlayback(playing, paused, title, position, length, seekable));

    public void SetFavState(bool favMode, bool starred) =>
        Dispatcher.BeginInvoke(() => _channelFlyout.SetFavState(favMode, starred));

    public void SetEpg(IReadOnlyList<EpgItem> items) =>
        Dispatcher.BeginInvoke(() => _channelFlyout.SetEpg(items));

    public void SetMusicStage(MusicStageState? state) => Dispatcher.BeginInvoke(() =>
    {
        _stage.SetMusic(state);
        SyncStageVisibility();
    });

    public void SetTrackerStage(TrackerSnapshot? snap) => Dispatcher.BeginInvoke(() =>
    {
        _stage.SetTracker(snap);
        SyncStageVisibility();
    });

    private void SyncStageVisibility()
    {
        bool want = _stage.HasContent;
        Visibility target = want ? Visibility.Visible : Visibility.Collapsed;
        if (_stage.Visibility != target)
        {
            _stage.Visibility = target;
            _picture.Visibility = want ? Visibility.Collapsed : Visibility.Visible;
            PositionFlyouts();
        }
    }

    public void SetTvPrefs(int glassPercent, bool fill, bool glow, bool? scanlines = null, bool? silent = null) => Dispatcher.BeginInvoke(() =>
    {
        _controlFlyout.SetGlassPercent(glassPercent);
        int alpha = (int)Math.Round(255 * (1.0 - Math.Clamp(glassPercent, 0, 100) / 100.0 * 0.85));
        SetGlassAlpha(alpha);
        if (_fillScreen != fill)
        {
            _fillScreen = fill;
            _fillItem.IsChecked = fill;
            _playerFlyout.SetFillActive(fill);
            UpdateCrop();
        }
        if (_channelFlyout.IsGlowing != glow)
        {
            _channelFlyout.SetGlowing(glow);
            _glowGrilleItem.IsChecked = glow;
        }
        if (scanlines.HasValue && _scanlines != scanlines.Value)
        {
            _scanlines = scanlines.Value;
            _scanlinesItem.IsChecked = _scanlines;
            PositionFlyouts();
        }
        if (silent.HasValue)
        {
            _crtSoundsEnabled = !silent.Value;
            _crtSoundsItem.IsChecked = _crtSoundsEnabled;
        }
    });

    public void SetSubsActive(bool active) => Dispatcher.BeginInvoke(() =>
    {
        if (_subsActive == active) return;
        _subsActive = active;
        _cabinet.InvalidateVisual();
    });

    public void SetLiveCaption(string? text, string? badge) => Dispatcher.BeginInvoke(() =>
    {
        bool hasBadge = !string.IsNullOrWhiteSpace(badge);
        _liveCaptionActive = hasBadge || !string.IsNullOrWhiteSpace(text);
        _captionOverlay.SetCaption(text, badge);
        SyncCaptionOverlay();
        _cabinet.InvalidateVisual();
    });

    public void ShowOsd(string text) => Dispatcher.BeginInvoke(() =>
    {
        _osdText = text;
        _osdRight = text.StartsWith("SUB", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("NO SUB", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("WHISPER", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("SRT", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("RASTER", StringComparison.OrdinalIgnoreCase);
        _osdTimer.Stop();
        _osdTimer.Start();
        _cabinet.InvalidateVisual();
    });

    private void RaiseToFront()
    {
        if (_hwnd == 0) return;
        const uint flags = SwpNoMove | SwpNoSize | SwpNoActivate;
        SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, flags);
        SetWindowPos(_hwnd, HwndNoTopmost, 0, 0, 0, 0, flags);
    }

    private void HideFlyouts()
    {
        if (_channelFlyout.IsVisible) _channelFlyout.Hide();
        if (_controlFlyout.IsVisible) _controlFlyout.Hide();
        if (_playerFlyout.IsVisible) _playerFlyout.Hide();
        if (_scanlinesOverlay.IsVisible) _scanlinesOverlay.Hide();
        if (_captionOverlay.IsVisible && (!IsVisible || WindowState == WindowState.Minimized || _crtOverlay.IsPoweringOff))
            _captionOverlay.Hide();
    }

    private void SyncCaptionOverlay()
    {
        if (_root.ActualWidth <= 0) return;
        bool want = _captionOverlay.HasCaption && IsVisible && WindowState != WindowState.Minimized && !_crtOverlay.IsPoweringOff;
        if (want)
        {
            var (rect, radius) = CrtOverlayGeometry();
            _captionOverlay.SyncBounds(rect, radius);
            ShowOverlay(_captionOverlay);
        }
        else if (_captionOverlay.IsVisible)
        {
            _captionOverlay.Hide();
        }
    }

    private void ToggleChannelFlyout()
    {
        if (_fullscreen || _channels.Count == 0) return;
        _channelOpen = !_channelOpen;
        if (_channelOpen) { PositionFlyouts(); ShowOverlay(_channelFlyout); }
        else { _channelFlyout.Hide(); PositionFlyouts(); }
        _cabinet.InvalidateVisual();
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
            ShowOverlay(_channelFlyout);
            _cabinet.InvalidateVisual();
            return;
        }
        _channelFlyout.ToggleGuideMode();
        PositionFlyouts();
    }

    private void ToggleControlFlyout()
    {
        if (_fullscreen) return;
        _controlOpen = !_controlOpen;
        if (_controlOpen) { PositionFlyouts(); ShowOverlay(_controlFlyout); }
        else { _controlFlyout.Hide(); PositionFlyouts(); }
        _cabinet.InvalidateVisual();
    }

    private void TogglePlayerFlyout()
    {
        if (_fullscreen) return;
        _playerOpen = !_playerOpen;
        if (_playerOpen) { PositionFlyouts(); ShowOverlay(_playerFlyout); }
        else { _playerFlyout.Hide(); PositionFlyouts(); }
        _cabinet.InvalidateVisual();
    }

    private void ToggleGrilleStyle()
    {
        bool next = !_channelFlyout.IsGlowing;
        _channelFlyout.SetGlowing(next);
        _glowGrilleItem.IsChecked = next;
        EmitTvPrefs();
        ShowOsd(next ? "RASTER: GLOW" : "RASTER: BLACK");
    }

    private void ToggleScanlines()
    {
        _scanlines = !_scanlines;
        _scanlinesItem.IsChecked = _scanlines;
        PositionFlyouts();
        EmitTvPrefs();
        ShowOsd(_scanlines ? "CRT SCANLINES: ON" : "CRT SCANLINES: OFF");
    }

    private void ToggleCrop()
    {
        _fillScreen = !_fillScreen;
        _fillItem.IsChecked = _fillScreen;
        _playerFlyout.SetFillActive(_fillScreen);
        UpdateCrop();
        EmitTvPrefs();
        ShowOsd(_fillScreen ? "FILL CRT" : "ORIGINAL ASPECT");
    }

    private void UpdateCrop()
    {
        if (_fullscreen || !_fillScreen) { _cropRatio = null; return; }
        Rect screen = ScreenBounds;
        _cropRatio = $"{Math.Max(1, (int)Math.Round(screen.Width))}:{Math.Max(1, (int)Math.Round(screen.Height))}";
    }

    private void ToggleFullscreen()
    {
        if (_fullscreen)
        {
            _fullscreen = false;
            WindowStyle = _savedStyle;
            ResizeMode = _savedResize;
            WindowState = WindowState.Normal;
            Left = _savedBounds.Left;
            Top = _savedBounds.Top;
            Width = _savedBounds.Width;
            Height = _savedBounds.Height;
            WindowState = _savedState;
        }
        else
        {
            HideFlyouts();
            _savedStyle = WindowStyle;
            _savedResize = ResizeMode;
            _savedState = WindowState;
            _savedBounds = new Rect(Left, Top, Width, Height);
            _fullscreen = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        _fullItem.IsChecked = _fullscreen;
        LayoutCrt();
        PositionFlyouts();
        _cabinet.InvalidateVisual();
    }

    private void SetGlassAlpha(int alpha)
    {
        _channelFlyout.SetGlassAlpha(alpha);
        _controlFlyout.SetGlassAlpha(alpha);
        _playerFlyout.SetGlassAlpha(alpha);
    }

    private void EmitTvPrefs(int? glassOverride = null) =>
        TvPrefsChanged?.Invoke(glassOverride ?? _controlFlyout.GlassPercent, _fillScreen, _channelFlyout.IsGlowing, _scanlines);

    private void PositionFlyouts()
    {
        if (_root.ActualWidth <= 0 || _root.ActualHeight <= 0) return;
        SyncCaptionOverlay();
        if (!IsVisible || _fullscreen || WindowState == WindowState.Minimized) { HideFlyouts(); return; }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Point originPx = _root.PointToScreen(new Point(0, 0));
        double ox = originPx.X / dpi.DpiScaleX;
        double oy = originPx.Y / dpi.DpiScaleY;
        Rect screen = ScreenBounds;

        double plyW = Math.Max(340, screen.Width - 12);
        double plyH = _playerFlyout.Height;
        double plyY = oy + screen.Bottom - plyH - 6;
        _playerFlyout.SyncRect(new Rect(ox + screen.Left + 6, plyY, plyW, plyH));
        if (_playerOpen) ShowOverlay(_playerFlyout);

        double bottomReserve = _playerOpen ? plyH + 14 : 6;
        double chW = _channelFlyout.GuideMode
            ? Math.Clamp(_root.ActualWidth * 0.42, 320, 440)
            : Math.Clamp(_root.ActualWidth * 0.34, 260, 380);
        double chH = Math.Max(140, screen.Height - bottomReserve - 10);
        double chX = ox + screen.Right - chW - 4;
        _channelFlyout.SyncRect(new Rect(chX, oy + screen.Top + 8, chW, chH));
        if (_channelOpen && _channels.Count > 0) ShowOverlay(_channelFlyout);

        double ctlX = ox + screen.Left + 6;
        double ctlY = Math.Max(oy + screen.Top + 8, oy + screen.Bottom - bottomReserve - _controlFlyout.Height);
        _controlFlyout.SyncRect(new Rect(ctlX, ctlY, _controlFlyout.Width, _controlFlyout.Height));
        if (_controlOpen) ShowOverlay(_controlFlyout);

        if (_crtOverlay.IsVisible)
        {
            var (rect, radius) = CrtOverlayGeometry();
            _crtOverlay.SyncBounds(rect, radius);
        }

        bool wantScanlines = _scanlines && IsVisible && WindowState != WindowState.Minimized && _stage.Visibility != Visibility.Visible && !_crtOverlay.IsPoweringOff;
        if (wantScanlines)
        {
            var (rect, radius) = CrtOverlayGeometry();
            _scanlinesOverlay.SyncBounds(rect, radius);
            ShowOverlay(_scanlinesOverlay);
        }
        else if (_scanlinesOverlay.IsVisible)
        {
            _scanlinesOverlay.Hide();
        }
    }

    private void LayoutCrt()
    {
        double w = _root.ActualWidth, h = _root.ActualHeight;
        if (w <= 0 || h <= 0) return;

        if (_fullscreen)
        {
            _picture.Margin = new Thickness(0);
            _picture.Width = w;
            _picture.Height = h;
            _picture.SetCornerRadius(0);
            _stage.Margin = new Thickness(0);
            _stage.Width = w;
            _stage.Height = h;
            _stage.Clip = null;
            _cropRatio = null;
            return;
        }

        Rect s = ScreenBounds;
        double cornerR = Math.Max(8, s.Height * ScreenCornerFrac);
        _picture.Margin = new Thickness(s.Left, s.Top, 0, 0);
        _picture.Width = s.Width;
        _picture.Height = s.Height;
        _picture.SetCornerRadius(cornerR);

        _stage.Margin = new Thickness(s.Left, s.Top, 0, 0);
        _stage.Width = s.Width;
        _stage.Height = s.Height;
        _stage.Clip = new RectangleGeometry(new Rect(0, 0, s.Width, s.Height), cornerR, cornerR);

        UpdateCrop();
        PositionFlyouts();
        _cabinet.InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            if (_channelOpen || _controlOpen || _playerOpen) { _channelOpen = _controlOpen = _playerOpen = false; HideFlyouts(); _cabinet.InvalidateVisual(); e.Handled = true; }
            else if (_fullscreen) { ToggleFullscreen(); e.Handled = true; }
        }
        else if (e.Key == Key.F) { ToggleFullscreen(); e.Handled = true; }
        else if (e.Key == Key.C) { ToggleCrop(); e.Handled = true; }
        else if (e.Key == Key.G) { ToggleGrilleStyle(); e.Handled = true; }
        else if (e.Key == Key.S) { ToggleScanlines(); e.Handled = true; }
        else if (e.Key == Key.E) { ToggleGuideMode(); e.Handled = true; }
        else if (!_standalone && e.Key == Key.W) { AiCaptionsRequested?.Invoke(_liveCaptionActive ? "off" : "toggle"); e.Handled = true; }
        else if (e.Key == Key.L && _stage.HasContent) { _stage.ToggleSecondaryView(); e.Handled = true; }
        else if (e.Key == Key.A && _stage.HasContent) { TrackerActionRequested?.Invoke("amiga", 0); e.Handled = true; }
        else if (e.Key == Key.R) { SeekRequested?.Invoke(0); ShowOsd("RESTARTED 0:00"); e.Handled = true; }
        else if (_standalone && e.Key == Key.O) { LibraryRequested?.Invoke(); e.Handled = true; }
        else if (e.Key == Key.Space) { PlayPauseRequested?.Invoke(); e.Handled = true; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_shuttingDown) { CleanupAll(); base.OnClosing(e); return; }

        if (_standalone)
        {
            if (!_powerOffFinished && !_crtOverlay.IsPoweringOff && IsVisible && WindowState != WindowState.Minimized)
            {
                e.Cancel = true;
                HideFlyouts();
                TriggerPowerOff(() =>
                {
                    _powerOffFinished = true;
                    _shuttingDown = true;
                    Close();
                });
                return;
            }
            _crtOverlay.Cancel();
            HideFlyouts();
            Closed?.Invoke();
            CleanupAll();
        }
        else
        {
            e.Cancel = true;
            HideFlyouts();
            if (!_crtOverlay.IsPoweringOff && IsVisible && WindowState != WindowState.Minimized)
            {
                TriggerPowerOff(() =>
                {
                    if (!_shuttingDown && IsVisible) Hide();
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
        base.OnClosing(e);
    }

    public void ShutdownNow()
    {
        _shuttingDown = true;
        CleanupAll();
        Close();
    }

    private void CleanupAll()
    {
        if (_hotkeysRegistered && _hwnd != 0)
        {
            _hotkeysRegistered = false;
            _ = UnregisterHotKey(_hwnd, HkPlayPause);
            _ = UnregisterHotKey(_hwnd, HkNext);
            _ = UnregisterHotKey(_hwnd, HkPrev);
            _ = UnregisterHotKey(_hwnd, HkStop);
        }
        _osdTimer.Stop();
        _stage.StopTimer();
        _crtOverlay.Cancel();
        CloseChild(_captionOverlay);
        CloseChild(_scanlinesOverlay);
        CloseChild(_crtOverlay);
        CloseChild(_channelFlyout);
        CloseChild(_controlFlyout);
        CloseChild(_playerFlyout);
        _picture.Dispose();
    }

    private static void CloseChild(Window w)
    {
        try { w.Close(); } catch { }
    }

    // ---- Bezel geometry & interaction ----

    private Rect HousingBounds => new(
        WoodPad + ChromePad,
        WoodPad + ChromePad,
        Math.Max(60, _root.ActualWidth - (WoodPad + ChromePad) * 2),
        Math.Max(60, _root.ActualHeight - (WoodPad + ChromePad) * 2));

    private Rect ScreenBounds
    {
        get
        {
            Rect h = HousingBounds;
            return new Rect(h.Left + RimLeft, h.Top + RimTop, Math.Max(40, h.Width - RimLeft - RimRight), Math.Max(40, h.Height - RimTop - RimBottom));
        }
    }

    private Rect ChannelTabRect
    {
        get
        {
            Rect h = HousingBounds;
            const double tabH = 54;
            return new Rect(h.Right - RimRight + 2, h.Top + (h.Height - RimBottom - tabH) / 2.0, RimRight - 3, tabH);
        }
    }

    private Rect ControlsTabRect { get { Rect h = HousingBounds; return new Rect(h.Left + RimLeft, h.Bottom - RimBottom + 4, 42, RimBottom - 7); } }
    private Rect LibraryTabRect { get { Rect h = HousingBounds; return new Rect(h.Left + RimLeft + 46, h.Bottom - RimBottom + 4, 42, RimBottom - 7); } }
    private Rect PlayerTabRect { get { Rect h = HousingBounds; return new Rect(h.Left + (h.Width - 114) / 2.0, h.Bottom - RimBottom + 4, 114, RimBottom - 7); } }
    private Rect SubToggleRect { get { Rect h = HousingBounds; return new Rect(h.Right - RimRight - 42, h.Bottom - RimBottom + 4, 42, RimBottom - 7); } }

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
        BezelHit hit = HitBezel(e.GetPosition(_root));
        if (hit != _hover)
        {
            _hover = hit;
            Cursor = hit != BezelHit.None ? Cursors.Hand : Cursors.Arrow;
            _cabinet.ToolTip = hit switch
            {
                BezelHit.ChannelTab => "Channels flyout (click to show / hide)",
                BezelHit.ControlsTab => "Picture, volume & glass sliders (click to show / hide)",
                BezelHit.LibraryTab => "Open library (O) — Live TV, Movies, Favourites & files",
                BezelHit.PlayerTab => "Player controls (click to show / hide)",
                BezelHit.SubToggle => _standalone
                    ? "Subtitles (click to cycle tracks)"
                    : "Subtitles (left-click: tracks · right-click: Whisper AI captions & .srt)",
                _ => null,
            };
            _cabinet.InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != BezelHit.None) { _hover = BezelHit.None; Cursor = Cursors.Arrow; _cabinet.InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point p = e.GetPosition(_root);
        BezelHit hit = HitBezel(p);
        if (hit == BezelHit.None)
        {
            if (e.ClickCount == 2) ToggleFullscreen();
            return;
        }
        switch (hit)
        {
            case BezelHit.ChannelTab: ToggleChannelFlyout(); break;
            case BezelHit.ControlsTab: ToggleControlFlyout(); break;
            case BezelHit.LibraryTab: LibraryRequested?.Invoke(); break;
            case BezelHit.PlayerTab: TogglePlayerFlyout(); break;
            case BezelHit.SubToggle: SubtitlesRequested?.Invoke(); break;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (HitBezel(e.GetPosition(_root)) == BezelHit.ChannelTab && _channels.Count > 0)
            StepChannelRequested?.Invoke(e.Delta > 0 ? 1 : -1);
    }

    // ---- 1968 walnut-and-chrome cabinet rendering ----

    private void RenderCabinetOverlay(DrawingContext dc, double w, double h)
    {
        if (_fullscreen)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
            return;
        }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 1. Real 9-sliced walnut wood + chrome frame from Assets/tv-front.jpg
        if (PlateSlices is { Length: 8 } s)
        {
            double edge = WoodPad + ChromePad + 2;
            dc.DrawImage(s[0], new Rect(0, 0, edge, edge));
            dc.DrawImage(s[1], new Rect(w - edge, 0, edge, edge));
            dc.DrawImage(s[2], new Rect(0, h - edge, edge, edge));
            dc.DrawImage(s[3], new Rect(w - edge, h - edge, edge, edge));
            dc.DrawImage(s[4], new Rect(edge, 0, Math.Max(0, w - edge * 2), edge));
            dc.DrawImage(s[5], new Rect(edge, h - edge, Math.Max(0, w - edge * 2), edge));
            dc.DrawImage(s[6], new Rect(0, edge, edge, Math.Max(0, h - edge * 2)));
            dc.DrawImage(s[7], new Rect(w - edge, edge, edge, Math.Max(0, h - edge * 2)));
        }
        else
        {
            dc.DrawRectangle(FlyoutChrome.B(255, 72, 42, 22), null, new Rect(0, 0, w, h));
        }

        // 2. Outer brushed-chrome trim
        var chromeRect = new Rect(WoodPad, WoodPad, Math.Max(10, w - WoodPad * 2), Math.Max(10, h - WoodPad * 2));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(244, 243, 238), Color.FromRgb(146, 144, 138), 90),
            FlyoutChrome.P(255, 70, 68, 62, 1.0), chromeRect);

        // 3. Dark satin CRT housing + recessed CRT lip
        Rect hb = HousingBounds;
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(30, 32, 35), Color.FromRgb(14, 16, 18), 90), null, hb);

        Rect sb = ScreenBounds;
        double cornerR = Math.Max(8, sb.Height * ScreenCornerFrac);
        var lipRect = new Rect(sb.X - 3, sb.Y - 3, sb.Width + 6, sb.Height + 6);
        dc.DrawRoundedRectangle(Brushes.Black, FlyoutChrome.P(140, 88, 92, 98, 1.6), lipRect, cornerR + 2, cornerR + 2);

        // 4. Right bezel '<' / '>' vertical bracket tab
        if (_channels.Count > 0)
            DrawEdgeChevron(dc, ChannelTabRect, _channelOpen ? ">" : "<", _hover == BezelHit.ChannelTab, _channelOpen, dpi);

        // 5. Bottom-left | sliders | (+ | library | in standalone), centered | R O D A |, bottom-right | subs |
        DrawBezelIconTab(dc, ControlsTabRect, _hover == BezelHit.ControlsTab, _controlOpen, DrawSlidersIcon);
        if (_standalone)
            DrawBezelIconTab(dc, LibraryTabRect, _hover == BezelHit.LibraryTab, false, DrawLibraryIcon);
        FlyoutChrome.DrawBarMenu(dc, PlayerTabRect, "R O D A", _hover == BezelHit.PlayerTab, _playerOpen, 11.5, dpi);
        DrawBezelIconTab(dc, SubToggleRect, _hover == BezelHit.SubToggle, _subsActive || _liveCaptionActive, DrawSubsIcon);

        // 6. Transient OSD readout
        if (!string.IsNullOrEmpty(_osdText))
        {
            Rect pTab = PlayerTabRect;
            double leftStart = (_standalone ? LibraryTabRect.Right : ControlsTabRect.Right) + 10;
            Rect box = _osdRight
                ? new Rect(pTab.Right + 10, SubToggleRect.Top, Math.Max(20, SubToggleRect.Left - pTab.Right - 20), SubToggleRect.Height)
                : new Rect(leftStart, ControlsTabRect.Top, Math.Max(20, pTab.Left - leftStart - 10), ControlsTabRect.Height);
            var ft = new FormattedText(_osdText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.MonoBold, 10.5,
                FlyoutChrome.B(255, 156, 242, 255), dpi)
            {
                MaxTextWidth = box.Width,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = _osdRight ? TextAlignment.Right : TextAlignment.Left,
            };
            dc.DrawText(ft, new Point(box.Left, box.Top + (box.Height - ft.Height) / 2.0));
        }
    }

    private static void DrawBezelIconTab(DrawingContext dc, Rect r, bool hover, bool active, Action<DrawingContext, double, double, Brush> drawGlyph)
    {
        if (hover || active)
            dc.DrawRectangle(active ? FlyoutChrome.B(85, 34, 118, 145) : FlyoutChrome.B(65, 255, 255, 255), null,
                new Rect(r.X + 2, r.Y + 1, Math.Max(0, r.Width - 4), Math.Max(0, r.Height - 2)));
        Pen barPen = active ? FlyoutChrome.P(245, 112, 232, 252, 1.3) : hover ? FlyoutChrome.P(230, 235, 240, 244, 1.3) : FlyoutChrome.P(165, 198, 194, 184, 1.3);
        Brush ink = active ? FlyoutChrome.B(255, 214, 252, 255) : hover ? Brushes.White : FlyoutChrome.B(255, 238, 234, 224);
        dc.DrawLine(barPen, new Point(r.Left + 2, r.Top + 3), new Point(r.Left + 2, r.Bottom - 3));
        dc.DrawLine(barPen, new Point(r.Right - 2, r.Top + 3), new Point(r.Right - 2, r.Bottom - 3));
        double cx = r.Left + r.Width / 2.0, cy = r.Top + r.Height / 2.0;
        drawGlyph(dc, cx + 0.7, cy + 0.7, FlyoutChrome.B(180, 0, 0, 0));
        drawGlyph(dc, cx, cy, ink);
    }

    private static void DrawSlidersIcon(DrawingContext dc, double cx, double cy, Brush brush)
    {
        var track = new Pen(brush, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var thumb = new Pen(brush, 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        double[] xs = [cx - 5, cx, cx + 5];
        double[] ys = [cy - 1.5, cy + 2, cy - 2.2];
        for (int i = 0; i < 3; i++)
        {
            dc.DrawLine(track, new Point(xs[i], cy - 5), new Point(xs[i], cy + 5));
            dc.DrawLine(thumb, new Point(xs[i] - 1.8, ys[i]), new Point(xs[i] + 1.8, ys[i]));
        }
    }

    private static void DrawLibraryIcon(DrawingContext dc, double cx, double cy, Brush brush)
    {
        var pen = new Pen(brush, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var g = new StreamGeometry();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(new Point(cx - 7.5, cy - 4.5), false, true);
            ctx.LineTo(new Point(cx - 2.0, cy - 4.5), true, false);
            ctx.LineTo(new Point(cx - 0.5, cy - 2.5), true, false);
            ctx.LineTo(new Point(cx + 7.5, cy - 2.5), true, false);
            ctx.LineTo(new Point(cx + 7.5, cy + 4.8), true, false);
            ctx.LineTo(new Point(cx - 7.5, cy + 4.8), true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private static void DrawSubsIcon(DrawingContext dc, double cx, double cy, Brush brush)
    {
        var pen = new Pen(brush, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawRectangle(null, pen, new Rect(cx - 7.5, cy - 5, 15, 10));
        dc.DrawLine(pen, new Point(cx - 5, cy + 0.6), new Point(cx + 0.5, cy + 0.6));
        dc.DrawLine(pen, new Point(cx + 2.5, cy + 0.6), new Point(cx + 5, cy + 0.6));
        dc.DrawLine(pen, new Point(cx - 5, cy + 3), new Point(cx - 1.8, cy + 3));
        dc.DrawLine(pen, new Point(cx + 0.2, cy + 3), new Point(cx + 5, cy + 3));
    }

    private static void DrawEdgeChevron(DrawingContext dc, Rect r, string glyph, bool hover, bool active, double dpi)
    {
        Pen barPen = active ? FlyoutChrome.P(240, 112, 232, 252, 1.2) : hover ? FlyoutChrome.P(220, 235, 240, 244, 1.2) : FlyoutChrome.P(135, 178, 174, 164, 1.2);
        Brush txtBrush = active ? FlyoutChrome.B(255, 224, 252, 255) : hover ? Brushes.White : FlyoutChrome.B(255, 220, 218, 210);
        dc.DrawLine(barPen, new Point(r.Left + 4, r.Top + 4), new Point(r.Right - 4, r.Top + 4));
        dc.DrawLine(barPen, new Point(r.Left + 4, r.Bottom - 4), new Point(r.Right - 4, r.Bottom - 4));
        var ft = new FormattedText(glyph, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiBold, 13, txtBrush, dpi);
        dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2.0, r.Top + (r.Height - ft.Height) / 2.0));
    }

    private static BitmapImage? LoadPlate()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fruor.Assets.tv-front.jpg");
            if (stream == null) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static CroppedBitmap[]? SlicePlate(BitmapImage? plate)
    {
        if (plate == null) return null;
        int fw = plate.PixelWidth, fh = plate.PixelHeight, e = 58;
        if (fw <= e * 2 || fh <= e * 2) return null;
        CroppedBitmap Slice(int x, int y, int w, int h)
        {
            var cb = new CroppedBitmap(plate, new Int32Rect(x, y, w, h));
            cb.Freeze();
            return cb;
        }
        return
        [
            Slice(0, 0, e, e),
            Slice(fw - e, 0, e, e),
            Slice(0, fh - e, e, e),
            Slice(fw - e, fh - e, e, e),
            Slice(e, 0, fw - e * 2, e),
            Slice(e, fh - e, fw - e * 2, e),
            Slice(0, e, e, fh - e * 2),
            Slice(fw - e, e, e, fh - e * 2),
        ];
    }

    private sealed class CabinetCanvas : FrameworkElement
    {
        private readonly Action<DrawingContext, double, double> _render;
        public CabinetCanvas(Action<DrawingContext, double, double> render)
        {
            _render = render;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }
        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth > 0 && ActualHeight > 0)
                _render(dc, ActualWidth, ActualHeight);
        }
    }
}
