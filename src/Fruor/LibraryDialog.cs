// Pure WPF + Roda-Look standalone Library, Xtream Sign-In, and Modland Search dialogs for Spoke-Fruor.
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Fruor;

internal sealed class LibraryDialog : Window
{
    private sealed record SourceOption(string Label, string Source, string? SavedId = null);

    private readonly StandaloneSession _session;
    private readonly Button _tabFavs;
    private readonly Button _tabLive;
    private readonly Button _tabMovies;
    private readonly ComboBox _sourceBox;
    private readonly Button _btnFilterCats;
    private readonly Button _removeSaved;
    private readonly TextBox _filter;
    private readonly ListBox _list;
    private readonly TextBlock _status;
    private readonly Button _btnStar;
    private readonly Button _btnUp;
    private readonly Button _btnDown;
    private readonly Button _btnDel;
    private readonly List<SourceOption> _sourceOptions = new();
    private readonly List<(int SourceIndex, MediaEntry Entry)> _shown = new();

    private int _activeTab = 1; // 0 = Favourites, 1 = Live TV, 2 = Movies
    private bool _suppressSourceChange;

    public LibraryDialog(StandaloneSession session)
    {
        _session = session;
        FruorTheme.StyleWindow(this, "Spoke-Fruor — Library", 840, 620);
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(12) };

        // Row 1: Primary tabs + external tools (Open file, M3U, Xtream, Servers, Web channel, Modland)
        var topStack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var tabRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _tabFavs = FruorTheme.Btn("★ Favourites", () => SwitchTab(0));
        _tabLive = FruorTheme.Btn("Live TV", () => SwitchTab(1), accent: true);
        _tabMovies = FruorTheme.Btn("Movies (VOD)", () => SwitchTab(2));
        tabRow.Children.Add(_tabFavs);
        tabRow.Children.Add(_tabLive);
        tabRow.Children.Add(_tabMovies);
        tabRow.Children.Add(FruorTheme.Btn("Open file...", OpenLocalFile));
        tabRow.Children.Add(FruorTheme.Btn("M3U...", OpenM3u));
        tabRow.Children.Add(FruorTheme.Btn("Xtream...", OpenXtream));
        tabRow.Children.Add(FruorTheme.Btn("Servers...", OpenServers));
        tabRow.Children.Add(FruorTheme.Btn("Web channel...", OpenWebChannel));
        tabRow.Children.Add(FruorTheme.Btn("Modland...", OpenModland));
        topStack.Children.Add(tabRow);

        // Row 2: Source selector + Category filter + remove saved
        var srcRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _removeSaved = FruorTheme.Btn("×", RemoveSelectedSaved);
        _removeSaved.Margin = new Thickness(6, 0, 0, 0);
        _removeSaved.ToolTip = "Remove saved playlist";
        _btnFilterCats = FruorTheme.Btn("Filter categories...", OpenCategoryFilter);
        _btnFilterCats.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(_removeSaved, Dock.Right);
        DockPanel.SetDock(_btnFilterCats, Dock.Right);
        srcRow.Children.Add(_removeSaved);
        srcRow.Children.Add(_btnFilterCats);

        _sourceBox = FruorTheme.Combo();
        _sourceBox.SelectionChanged += (_, _) => _ = OnSourceChangedAsync();
        srcRow.Children.Add(_sourceBox);
        topStack.Children.Add(srcRow);

        // Row 3: Quick text filter
        _filter = FruorTheme.Box();
        _filter.ToolTip = "Filter channels, movies, or stations...";
        _filter.TextChanged += (_, _) => RefreshList();
        topStack.Children.Add(_filter);

        DockPanel.SetDock(topStack, Dock.Top);
        root.Children.Add(topStack);

        // Bottom bar: status + star/reorder + Play + Close
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
        _btnStar = FruorTheme.Btn("★ Star", ToggleSelectedFav);
        _btnUp = FruorTheme.Btn("▲", () => MoveSelectedFav(-1));
        _btnDown = FruorTheme.Btn("▼", () => MoveSelectedFav(1));
        _btnDel = FruorTheme.Btn("Remove", RemoveSelectedFav);
        var playBtn = FruorTheme.Btn("Play", PlaySelected, accent: true);
        var closeBtn = FruorTheme.Btn("Close", Close);
        closeBtn.Margin = new Thickness(0);
        rightBtns.Children.Add(_btnStar);
        rightBtns.Children.Add(_btnUp);
        rightBtns.Children.Add(_btnDown);
        rightBtns.Children.Add(_btnDel);
        rightBtns.Children.Add(playBtn);
        rightBtns.Children.Add(closeBtn);
        DockPanel.SetDock(rightBtns, Dock.Right);
        bottom.Children.Add(rightBtns);

        _status = FruorTheme.Label("", muted: true, size: 12);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        _list = FruorTheme.List();
        _list.MouseDoubleClick += (_, _) => PlaySelected();
        _list.SelectionChanged += (_, _) => UpdateActionButtons();
        root.Children.Add(_list);

        Content = FruorTheme.Card(root, new Thickness(2));

        _session.Changed += OnSessionChanged;
        Closed += (_, _) => _session.Changed -= OnSessionChanged;

        if (_session.ViewingFavourites) _activeTab = 0;
        else if (FruorStore.TryParseXtreamSource(_session.Memory.Channels, out bool isVod, out _) && isVod) _activeTab = 2;

        RebuildSources();
        RefreshList();
    }

    private void OnSessionChanged() => Dispatcher.BeginInvoke(() =>
    {
        RebuildSources();
        RefreshList();
    });

    private void SwitchTab(int tab)
    {
        _activeTab = tab;
        _tabFavs.Background = tab == 0 ? FruorTheme.AccentBg : FruorTheme.Surface;
        _tabLive.Background = tab == 1 ? FruorTheme.AccentBg : FruorTheme.Surface;
        _tabMovies.Background = tab == 2 ? FruorTheme.AccentBg : FruorTheme.Surface;
        RebuildSources();
        if (tab == 0)
            _ = LoadAndShowAsync(FruorStore.FavouritesSource);
        else if (tab == 2 && _session.HasXtream && (!FruorStore.TryParseXtreamSource(_session.Memory.Channels, out bool vod, out _) || !vod))
            _ = LoadAndShowAsync(FruorStore.MoviesAll);
        else if (tab == 1 && _session.ViewingFavourites)
            _ = LoadAndShowAsync(_session.Memory.LastChannelDirectory ?? FruorStore.DefaultDirectory());
        RefreshList();
    }

    private void RebuildSources()
    {
        _suppressSourceChange = true;
        _sourceOptions.Clear();
        _sourceBox.Items.Clear();

        if (_activeTab == 0)
        {
            _sourceOptions.Add(new SourceOption($"Favourites ({_session.Memory.FavouriteChannels.Count})", FruorStore.FavouritesSource));
        }
        else if (_activeTab == 2)
        {
            if (_session.HasXtream)
            {
                _sourceOptions.Add(new SourceOption("Xtream — All Movies", FruorStore.MoviesAll));
                foreach (XtreamCategory c in _session.VisibleMovieCategories)
                    _sourceOptions.Add(new SourceOption($"Xtream — {c.Name}", FruorStore.MoviesCategory(c.Id)));
            }
            else
            {
                _sourceOptions.Add(new SourceOption("Sign in to Xtream Codes to browse Movies", ""));
            }
        }
        else
        {
            if (_session.HasXtream)
            {
                _sourceOptions.Add(new SourceOption("Xtream — All Live TV", FruorStore.LiveAll));
                foreach (XtreamCategory c in _session.VisibleLiveCategories)
                    _sourceOptions.Add(new SourceOption($"Xtream — {c.Name}", FruorStore.LiveCategory(c.Id)));
            }
            foreach (SavedSource saved in _session.Memory.SavedChannelLists)
                _sourceOptions.Add(new SourceOption($"Saved: {saved.Name}", FruorStore.SavedTvPrefix + saved.Id, saved.Id));
            foreach (var dir in FruorStore.OpenDirectories)
                _sourceOptions.Add(new SourceOption($"Open IPTV: {dir.Name}", dir.Source));
        }

        foreach (SourceOption opt in _sourceOptions) _sourceBox.Items.Add(opt.Label);
        int match = _sourceOptions.FindIndex(o => string.Equals(o.Source, _session.Memory.Channels, StringComparison.OrdinalIgnoreCase));
        _sourceBox.SelectedIndex = match >= 0 ? match : (_sourceOptions.Count > 0 ? 0 : -1);
        _suppressSourceChange = false;

        string? scope = _session.ActiveFilterScope(_activeTab);
        _btnFilterCats.Visibility = scope != null ? Visibility.Visible : Visibility.Collapsed;
        _removeSaved.Visibility = _sourceBox.SelectedIndex >= 0 && _sourceBox.SelectedIndex < _sourceOptions.Count && _sourceOptions[_sourceBox.SelectedIndex].SavedId != null
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task OnSourceChangedAsync()
    {
        if (_suppressSourceChange) return;
        int idx = _sourceBox.SelectedIndex;
        if (idx < 0 || idx >= _sourceOptions.Count) return;
        SourceOption opt = _sourceOptions[idx];
        _removeSaved.Visibility = opt.SavedId != null ? Visibility.Visible : Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(opt.Source)) return;
        await LoadAndShowAsync(opt.Source);
    }

    private async Task LoadAndShowAsync(string source)
    {
        _status.Text = "Loading...";
        string? err = await _session.LoadSourceAsync(source, autoPlay: false);
        _status.Text = err ?? $"{_session.CurrentList.Count} items";
        RebuildSources();
        RefreshList();
    }

    private void RefreshList()
    {
        string q = _filter.Text.Trim();
        _shown.Clear();
        _list.Items.Clear();
        IReadOnlyList<MediaEntry> src = _activeTab == 0 ? _session.Memory.FavouriteChannels : _session.CurrentList;
        for (int i = 0; i < src.Count; i++)
        {
            MediaEntry e = src[i];
            if (q.Length > 0 && !e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                && (e.Group == null || !e.Group.Contains(q, StringComparison.OrdinalIgnoreCase)))
                continue;
            _shown.Add((i, e));
            string star = _session.IsFavourite(e) ? "★ " : "  ";
            string grp = string.IsNullOrWhiteSpace(e.Group) ? "" : $"  [{e.Group}]";
            _list.Items.Add($"{star}{i + 1:000}  {e.Name}{grp}");
        }
        _status.Text = $"{_shown.Count} of {src.Count} items";
        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        bool favTab = _activeTab == 0;
        _btnUp.Visibility = favTab ? Visibility.Visible : Visibility.Collapsed;
        _btnDown.Visibility = favTab ? Visibility.Visible : Visibility.Collapsed;
        _btnDel.Visibility = favTab ? Visibility.Visible : Visibility.Collapsed;
        _btnStar.Visibility = favTab ? Visibility.Collapsed : Visibility.Visible;
        if (!favTab && _list.SelectedIndex >= 0 && _list.SelectedIndex < _shown.Count)
            _btnStar.Content = _session.IsFavourite(_shown[_list.SelectedIndex].Entry) ? "★ Unstar" : "☆ Star";
    }

    private void PlaySelected()
    {
        int idx = _list.SelectedIndex;
        if (idx < 0 || idx >= _shown.Count) return;
        if (_activeTab == 0 && !_session.ViewingFavourites)
        {
            int target = _shown[idx].SourceIndex;
            _ = _session.LoadSourceAsync(FruorStore.FavouritesSource, autoPlay: false).ContinueWith(_ =>
                Dispatcher.BeginInvoke(() => _session.PlayIndex(target)));
            return;
        }
        _session.PlayIndex(_shown[idx].SourceIndex);
    }

    private void ToggleSelectedFav()
    {
        int idx = _list.SelectedIndex;
        if (idx < 0 || idx >= _shown.Count) return;
        _session.ToggleFavourite(_shown[idx].Entry);
        RefreshList();
    }

    private void MoveSelectedFav(int delta)
    {
        if (_activeTab != 0) return;
        int idx = _list.SelectedIndex;
        if (idx < 0 || idx >= _shown.Count) return;
        int from = _shown[idx].SourceIndex;
        int to = Math.Clamp(from + delta, 0, _session.Memory.FavouriteChannels.Count - 1);
        if (from == to) return;
        _session.MoveFavourite(from, to);
        RefreshList();
        int newPos = _shown.FindIndex(x => x.SourceIndex == to);
        if (newPos >= 0) _list.SelectedIndex = newPos;
    }

    private void RemoveSelectedFav()
    {
        if (_activeTab != 0) return;
        int idx = _list.SelectedIndex;
        if (idx < 0 || idx >= _shown.Count) return;
        _session.RemoveFavourite(_shown[idx].SourceIndex);
        RefreshList();
    }

    private void RemoveSelectedSaved()
    {
        int idx = _sourceBox.SelectedIndex;
        if (idx < 0 || idx >= _sourceOptions.Count) return;
        string? id = _sourceOptions[idx].SavedId;
        if (string.IsNullOrEmpty(id)) return;
        _session.RemoveSavedList(id);
        _ = LoadAndShowAsync(_session.Memory.Channels ?? FruorStore.DefaultDirectory());
    }

    private void OpenCategoryFilter()
    {
        string? scope = _session.ActiveFilterScope(_activeTab);
        if (scope == null) return;
        var cats = _session.BuildFilterCategories(scope);
        if (cats.Count == 0) return;
        _session.Memory.CategoryFilters.TryGetValue(scope, out CategoryFilter? existing);
        var dlg = new CategoryFilterDialog(_activeTab == 2 ? "Movies" : "Live TV", cats, existing) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _session.SaveCategoryFilter(scope, dlg.ResultFilter);
            RebuildSources();
            RefreshList();
        }
    }

    private void OpenLocalFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open media or tracker files",
            Multiselect = true,
            Filter = "Media & Trackers|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.wmv;*.ts;*.mp3;*.flac;*.ogg;*.opus;*.m4a;*.wav;*.mod;*.s3m;*.xm;*.it;*.mptm;*.sid;*.mid;*.midi|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
            _session.PlayLocalFiles(dlg.FileNames);
    }

    private void OpenM3u()
    {
        string? src = FruorTheme.AskText(this, "Open M3U / IPTV playlist", "Enter an M3U URL (http/https) or local .m3u/.m3u8 file path:");
        if (!string.IsNullOrWhiteSpace(src))
            _ = LoadAndShowAsync(src);
    }

    private void OpenXtream()
    {
        var dlg = new XtreamSignInDialog(_session) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            RebuildSources();
            RefreshList();
        }
    }

    private void OpenServers()
    {
        var dlg = new ServerBrowserDialog(_session) { Owner = this };
        dlg.ShowDialog();
    }

    private async void OpenWebChannel()
    {
        string? url = FruorTheme.AskText(this, "Web channel (YouTube, NRK TV, SVT Play, Twitch...)", "Paste a stream, channel, or playlist URL:");
        if (string.IsNullOrWhiteSpace(url)) return;
        string? yt = WebChannelClient.FindYtDlp();
        if (yt == null)
        {
            MessageBox.Show(this, "yt-dlp.exe was not found. Install yt-dlp from Roda's Spokes page or place yt-dlp.exe beside fruor.exe.", "Spoke-Fruor", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _status.Text = "Resolving web channel...";
        List<MediaEntry> entries = await WebChannelClient.ExpandWebChannelAsync(yt, url);
        if (entries.Count > 0)
        {
            _session.PlayCustomItems(entries, 0);
            _status.Text = $"Loaded {entries.Count} web channel items";
        }
        else
        {
            _status.Text = "No playable streams found at that address.";
        }
    }

    private void OpenModland()
    {
        var dlg = new ModlandSearchDialog { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedHit is { } hit)
            _session.PlayCustomItems([new MediaEntry(hit.DisplayName, hit.Url)], 0);
    }
}

internal sealed class XtreamSignInDialog : Window
{
    private readonly StandaloneSession _session;
    private readonly TextBox _server;
    private readonly TextBox _user;
    private readonly PasswordBox _pass;
    private readonly TextBox _agent;
    private readonly TextBlock _status;

    public XtreamSignInDialog(StandaloneSession session)
    {
        _session = session;
        FruorTheme.StyleWindow(this, "Xtream Codes Sign-In", 460, 390);
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;

        var stack = new StackPanel { Margin = new Thickness(14) };
        void Row(string lbl, UIElement ctrl)
        {
            var tb = FruorTheme.Label(lbl, muted: true, size: 12);
            tb.Margin = new Thickness(0, 6, 0, 3);
            stack.Children.Add(tb);
            stack.Children.Add(ctrl);
        }

        _server = FruorTheme.Box(session.Memory.Xtream?.Server ?? "");
        _user = FruorTheme.Box(session.Memory.Xtream?.Username ?? "");
        _pass = FruorTheme.PassBox(session.Memory.Xtream?.ReadPassword() ?? "");
        _agent = FruorTheme.Box(session.Memory.Xtream?.EffectiveUserAgent ?? FruorStore.DefaultUserAgent);

        _server.TextChanged += (_, _) =>
        {
            if (FruorStore.TrySplitM3uUrl(_server.Text, out string s, out string u, out string p))
            {
                _server.Text = s;
                _user.Text = u;
                _pass.Password = p;
            }
        };

        Row("Server URL (or paste full get.php M3U link)", _server);
        Row("Username", _user);
        Row("Password", _pass);
        Row("User-Agent", _agent);

        _status = FruorTheme.Label("", muted: true, size: 12);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 8, 0, 10);
        stack.Children.Add(_status);

        var btns = new DockPanel();
        if (session.HasXtream)
        {
            var disc = FruorTheme.Btn("Disconnect", () => { session.DisconnectXtream(); DialogResult = true; });
            DockPanel.SetDock(disc, Dock.Left);
            btns.Children.Add(disc);
        }
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button connect = FruorTheme.Btn("Connect", () => _ = ConnectAsync(), accent: true);
        connect.IsDefault = true;
        Button cancel = FruorTheme.Btn("Cancel", () => DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0);
        right.Children.Add(connect);
        right.Children.Add(cancel);
        btns.Children.Add(right);
        stack.Children.Add(btns);

        Content = FruorTheme.Card(stack, new Thickness(2));
    }

    private async Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(_server.Text) || string.IsNullOrWhiteSpace(_user.Text) || string.IsNullOrWhiteSpace(_pass.Password))
            return;
        _status.Text = "Connecting...";
        string? ua = string.Equals(_agent.Text.Trim(), FruorStore.DefaultUserAgent, StringComparison.Ordinal) ? null : _agent.Text.Trim();
        var (ok, err) = await _session.ConnectXtreamAsync(_server.Text, _user.Text, _pass.Password, ua);
        if (ok) DialogResult = true;
        else _status.Text = err ?? "Connection failed.";
    }
}

internal sealed class ModlandSearchDialog : Window
{
    private readonly TextBox _query;
    private readonly ListBox _results;
    private readonly TextBlock _status;
    private List<ModlandHit> _hits = new();
    private CancellationTokenSource? _cts;

    public ModlandHit? SelectedHit { get; private set; }

    public ModlandSearchDialog()
    {
        FruorTheme.StyleWindow(this, "Modland Tracker Archive Search", 640, 480);
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(12) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var searchBtn = FruorTheme.Btn("Search", () => _ = SearchAsync(), accent: true);
        searchBtn.Margin = new Thickness(6, 0, 0, 0);
        searchBtn.IsDefault = true;
        DockPanel.SetDock(searchBtn, Dock.Right);
        top.Children.Add(searchBtn);
        _query = FruorTheme.Box();
        top.Children.Add(_query);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(FruorTheme.Btn("Play", PickSelected, accent: true));
        var close = FruorTheme.Btn("Cancel", () => DialogResult = false);
        close.IsCancel = true;
        close.Margin = new Thickness(0);
        right.Children.Add(close);
        DockPanel.SetDock(right, Dock.Right);
        bottom.Children.Add(right);
        _status = FruorTheme.Label("Search 400,000+ MOD / S3M / XM / IT tracks on Modland (e.g. Purple Motion, Skaven, Lizardking...)", muted: true, size: 12);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        _results = FruorTheme.List();
        _results.MouseDoubleClick += (_, _) => PickSelected();
        root.Children.Add(_results);

        Content = FruorTheme.Card(root, new Thickness(2));
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); };
        Loaded += (_, _) => _query.Focus();
    }

    private async Task SearchAsync()
    {
        string q = _query.Text.Trim();
        if (q.Length < 2) return;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _status.Text = "Searching Modland archive...";
        try
        {
            _hits = await ModlandClient.SearchAsync(q, 100, _cts.Token);
            _results.Items.Clear();
            foreach (ModlandHit h in _hits) _results.Items.Add($"{h.DisplayName}  [{h.Format}]");
            _status.Text = $"{_hits.Count} tracks found";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private void PickSelected()
    {
        if (_results.SelectedIndex < 0 || _results.SelectedIndex >= _hits.Count) return;
        SelectedHit = _hits[_results.SelectedIndex];
        DialogResult = true;
    }
}
