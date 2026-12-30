// Standalone library & Xtream Codes sign-in dialogs for Spoke-Fruor (dark walnut/charcoal Roda styling).
// Lets users open local files, browse Open IPTV / saved M3U lists / Xtream Live TV & Movies, and star/reorder Favourites
// even when Spoke-Fruor is launched directly as a standalone Spoke without Roda's docked receiver bar.
using System.Runtime.InteropServices;

namespace Fruor;

internal sealed class StandaloneSession
{
    private readonly string _memoryPath = FruorStore.MemoryPath();
    private readonly Player _player;
    private readonly VideoWindow _window;
    private List<MediaEntry> _rawList = new();
    private List<MediaEntry> _currentList = new();
    private List<XtreamCategory> _liveCats = new();
    private List<XtreamCategory> _movieCats = new();
    private bool _catsLoaded;
    private int _currentIndex;
    private string? _playingSource;
    private MediaServerAccount? _activeMediaServer;
    private string? _activeServerItemId;
    private double _lastPos;
    private double _lastLen;
    private bool _lastSeekable;
    private long _lastResumeSavedTick;
    private int _epgTicket;

    public FruorMemory Memory { get; }
    public IReadOnlyList<MediaEntry> CurrentList => _currentList;
    public IReadOnlyList<XtreamCategory> LiveCategories => _liveCats;
    public IReadOnlyList<XtreamCategory> MovieCategories => _movieCats;
    public IReadOnlyList<XtreamCategory> VisibleLiveCategories =>
        FilterCategories(_liveCats, FruorStore.FilterScopeLive);
    public IReadOnlyList<XtreamCategory> VisibleMovieCategories =>
        FilterCategories(_movieCats, FruorStore.FilterScopeMovies);
    public bool HasXtream => Memory.Xtream is { HasCredentials: true };
    public bool ViewingFavourites => string.Equals(Memory.Channels, FruorStore.FavouritesSource, StringComparison.OrdinalIgnoreCase);

    public event Action? Changed;

    public StandaloneSession(Player player, VideoWindow window)
    {
        _player = player;
        _window = window;
        Memory = FruorStore.LoadMemory(_memoryPath);
        if (string.IsNullOrWhiteSpace(Memory.Channels))
            Memory.Channels = FruorStore.DefaultDirectory();
        if (string.IsNullOrWhiteSpace(Memory.LastChannelDirectory))
            Memory.LastChannelDirectory = ViewingFavourites ? FruorStore.DefaultDirectory() : Memory.Channels;
    }

    public void Save() => FruorStore.SaveMemory(_memoryPath, Memory);

    public void ApplySavedTvPrefs() =>
        _window.SetTvPrefs(Memory.TvGlassPercent, Memory.TvFillScreen, Memory.TvGlowRaster, Memory.TvScanlines, Memory.Silent);

    public void SaveTvPrefs(int glass, bool fill, bool glow, bool scanlines)
    {
        Memory.TvGlassPercent = Math.Clamp(glass, 0, 100);
        Memory.TvFillScreen = fill;
        Memory.TvGlowRaster = glow;
        Memory.TvScanlines = scanlines;
        Save();
    }

    public void SaveSilent(bool silent)
    {
        Memory.Silent = silent;
        Save();
    }

    public void OnChannelIndex(int index)
    {
        FlushResume();
        _currentIndex = index;
        if (index >= 0 && index < _currentList.Count)
        {
            Memory.Channel = index;
            _playingSource = _currentList[index].Source;
            _lastPos = 0;
            _lastLen = 0;
            _lastSeekable = false;
            TriggerEpg(_currentList[index]);
        }
        SyncFavState();
    }

    public void OnPlaybackProgress(double position, double length, bool seekable)
    {
        _lastPos = position;
        _lastLen = length;
        _lastSeekable = seekable;
        if (!seekable || string.IsNullOrEmpty(_playingSource) || length < 90) return;
        long now = Environment.TickCount64;
        if (now - _lastResumeSavedTick >= 12_000)
        {
            _lastResumeSavedTick = now;
            if (FruorStore.RecordResume(Memory, _playingSource, position, length, seekable)) Save();
        }
    }

    public void FlushResume()
    {
        if (!string.IsNullOrEmpty(_playingSource) && _lastSeekable && _lastLen >= 90)
        {
            if (FruorStore.RecordResume(Memory, _playingSource, _lastPos, _lastLen, _lastSeekable)) Save();
        }
        if (_activeMediaServer != null && !string.IsNullOrEmpty(_activeServerItemId) && _lastPos >= 15)
        {
            bool finished = _lastLen > 0 && (_lastPos >= _lastLen - 20 || _lastPos / _lastLen >= 0.92);
            _ = MediaServerClient.ReportProgressAsync(_activeMediaServer, _activeServerItemId, _lastPos, _lastLen, finished);
        }
    }

    private void TriggerEpg(MediaEntry entry)
    {
        if (!HasXtream) return;
        string? streamId = entry.StreamId ?? FruorStore.TryExtractLiveStreamId(entry.Source);
        if (string.IsNullOrEmpty(streamId)) return;
        int ticket = Interlocked.Increment(ref _epgTicket);
        XtreamAccount acct = Memory.Xtream!;
        _ = Task.Run(async () =>
        {
            List<EpgItem> items = await FruorStore.LoadXtreamShortEpgAsync(acct, streamId).ConfigureAwait(false);
            if (ticket != Volatile.Read(ref _epgTicket)) return;
            if (items.Count > 0) _player.Send(new Command("epg", Epg: items.ToArray()));
        });
    }

    private IReadOnlyList<XtreamCategory> FilterCategories(List<XtreamCategory> cats, string scope)
    {
        if (!Memory.CategoryFilters.TryGetValue(scope, out CategoryFilter? filter)) return cats;
        return cats.Where(c => filter.Allows(c.Name)).ToList();
    }

    public string? ActiveFilterScope(int activeTab)
    {
        if (activeTab == 0) return null;
        if (activeTab == 2) return HasXtream && _movieCats.Count > 0 ? FruorStore.FilterScopeMovies : null;
        if (FruorStore.TryParseXtreamSource(Memory.Channels, out bool vod, out _))
            return vod ? (HasXtream && _movieCats.Count > 0 ? FruorStore.FilterScopeMovies : null)
                       : (HasXtream && _liveCats.Count > 0 ? FruorStore.FilterScopeLive : null);
        if (!string.IsNullOrWhiteSpace(Memory.Channels) && _rawList.Any(e => !string.IsNullOrWhiteSpace(e.Group)))
            return Memory.Channels;
        return null;
    }

    public List<(string Name, int Count)> BuildFilterCategories(string scope)
    {
        if (string.Equals(scope, FruorStore.FilterScopeLive, StringComparison.OrdinalIgnoreCase))
        {
            var counts = _rawList.Where(e => !string.IsNullOrWhiteSpace(e.Group))
                .GroupBy(e => e.Group!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            return _liveCats.Select(c => (c.Name, counts.GetValueOrDefault(c.Name))).ToList();
        }
        if (string.Equals(scope, FruorStore.FilterScopeMovies, StringComparison.OrdinalIgnoreCase))
        {
            var counts = _rawList.Where(e => !string.IsNullOrWhiteSpace(e.Group))
                .GroupBy(e => e.Group!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            return _movieCats.Select(c => (c.Name, counts.GetValueOrDefault(c.Name))).ToList();
        }
        return _rawList
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Group) ? "Ungrouped" : e.Group!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count()))
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void SaveCategoryFilter(string scope, CategoryFilter? filter)
    {
        if (filter == null) Memory.CategoryFilters.Remove(scope);
        else Memory.CategoryFilters[scope] = filter;
        Save();
        ReapplyActiveFilter();
        Changed?.Invoke();
    }

    private void ReapplyActiveFilter()
    {
        string? scope = FruorStore.TryParseXtreamSource(Memory.Channels, out bool vod, out string? catId)
            ? (catId == null ? (vod ? FruorStore.FilterScopeMovies : FruorStore.FilterScopeLive) : null)
            : (ViewingFavourites ? null : Memory.Channels);
        CategoryFilter? filter = scope != null && Memory.CategoryFilters.TryGetValue(scope, out var f) ? f : null;
        _currentList = FruorStore.ApplyCategoryFilter(_rawList, filter);
        int startIdx = Math.Clamp(Memory.Channel, 0, Math.Max(0, _currentList.Count - 1));
        _window.SetChannels(_currentList.Select(c => c.Name).ToList(), startIdx);
        SyncFavState();
    }

    public bool IsFavourite(MediaEntry? entry) =>
        entry != null && Memory.FavouriteChannels.Any(f => string.Equals(f.Source, entry.Source, StringComparison.OrdinalIgnoreCase));

    public void ToggleFavourite(MediaEntry entry)
    {
        int idx = Memory.FavouriteChannels.FindIndex(f => string.Equals(f.Source, entry.Source, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) Memory.FavouriteChannels.RemoveAt(idx);
        else Memory.FavouriteChannels.Add(entry);
        if (ViewingFavourites)
        {
            _currentList = new List<MediaEntry>(Memory.FavouriteChannels);
            _window.SetChannels(_currentList.Select(c => c.Name).ToList(), Math.Clamp(_currentIndex, 0, Math.Max(0, _currentList.Count - 1)));
        }
        Save();
        SyncFavState();
        Changed?.Invoke();
    }

    public void ToggleCurrentFavourite()
    {
        if (_currentIndex >= 0 && _currentIndex < _currentList.Count)
            ToggleFavourite(_currentList[_currentIndex]);
    }

    public void MoveFavourite(int from, int to)
    {
        var favs = Memory.FavouriteChannels;
        if (from < 0 || from >= favs.Count || to < 0 || to >= favs.Count || from == to) return;
        var item = favs[from];
        favs.RemoveAt(from);
        favs.Insert(to, item);
        if (ViewingFavourites) _currentList = new List<MediaEntry>(favs);
        Save();
        Changed?.Invoke();
    }

    public void RemoveFavourite(int index)
    {
        var favs = Memory.FavouriteChannels;
        if (index < 0 || index >= favs.Count) return;
        favs.RemoveAt(index);
        if (ViewingFavourites) _currentList = new List<MediaEntry>(favs);
        Save();
        SyncFavState();
        Changed?.Invoke();
    }

    public async Task ToggleFavModeAsync()
    {
        string next = ViewingFavourites
            ? (!string.IsNullOrWhiteSpace(Memory.LastChannelDirectory) ? Memory.LastChannelDirectory! : FruorStore.DefaultDirectory())
            : (Memory.FavouriteChannels.Count > 0 ? FruorStore.FavouritesSource : Memory.Channels ?? FruorStore.DefaultDirectory());
        await LoadSourceAsync(next, autoPlay: true);
    }

    public void SyncFavState()
    {
        MediaEntry? cur = _currentIndex >= 0 && _currentIndex < _currentList.Count ? _currentList[_currentIndex] : null;
        _window.SetFavState(ViewingFavourites, IsFavourite(cur));
    }

    public string RegisterSavedList(string rawSource)
    {
        if (string.IsNullOrWhiteSpace(rawSource) || rawSource.StartsWith("roda:", StringComparison.OrdinalIgnoreCase)) return rawSource;
        if (FruorStore.OpenDirectories.Any(d => string.Equals(d.Source, rawSource, StringComparison.OrdinalIgnoreCase))) return rawSource;
        SavedSource? existing = Memory.SavedChannelLists.FirstOrDefault(s => string.Equals(s.ReadSource(), rawSource.Trim(), StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = SavedSource.Create(rawSource);
            Memory.SavedChannelLists.Add(existing);
            Save();
        }
        return FruorStore.SavedTvPrefix + existing.Id;
    }

    public void RemoveSavedList(string id)
    {
        Memory.SavedChannelLists.RemoveAll(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        string token = FruorStore.SavedTvPrefix + id;
        if (string.Equals(Memory.Channels, token, StringComparison.OrdinalIgnoreCase))
            Memory.Channels = FruorStore.DefaultDirectory();
        Save();
        Changed?.Invoke();
    }

    public async Task<(bool Ok, string? Error)> ConnectXtreamAsync(string server, string user, string password, string? userAgent)
    {
        var acct = new XtreamAccount
        {
            Server = FruorStore.NormalizeServer(server),
            Username = user.Trim(),
            UserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent.Trim(),
        };
        acct.SetPassword(password);
        try
        {
            (bool ok, string status) = await FruorStore.AuthenticateXtreamAsync(acct);
            if (!ok) return (false, $"Xtream sign-in rejected ({status}).");
            Memory.Xtream = acct;
            _catsLoaded = false;
            _liveCats = new();
            _movieCats = new();
            Save();
            await LoadSourceAsync(FruorStore.LiveAll, autoPlay: false);
            return (true, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or UriFormatException)
        {
            return (false, $"Could not connect: {ex.Message}");
        }
    }

    public void DisconnectXtream()
    {
        Memory.Xtream = null;
        _catsLoaded = false;
        _liveCats = new();
        _movieCats = new();
        if (FruorStore.TryParseXtreamSource(Memory.Channels, out _, out _))
            Memory.Channels = FruorStore.DefaultDirectory();
        Save();
        Changed?.Invoke();
    }

    private async Task EnsureCategoriesAsync()
    {
        if (_catsLoaded || !HasXtream) return;
        try
        {
            Task<List<XtreamCategory>> live = FruorStore.LoadXtreamCategoriesAsync(Memory.Xtream!, movies: false);
            Task<List<XtreamCategory>> vod = FruorStore.LoadXtreamCategoriesAsync(Memory.Xtream!, movies: true);
            await Task.WhenAll(live, vod);
            _liveCats = live.Result;
            _movieCats = vod.Result;
            _catsLoaded = true;
        }
        catch { }
    }

    public async Task<string?> LoadSourceAsync(string source, bool autoPlay)
    {
        string stored = RegisterSavedList(source);
        if (!string.Equals(stored, FruorStore.FavouritesSource, StringComparison.OrdinalIgnoreCase))
            Memory.LastChannelDirectory = stored;
        Memory.Channels = stored;
        Save();

        try
        {
            if (string.Equals(stored, FruorStore.FavouritesSource, StringComparison.OrdinalIgnoreCase))
            {
                _rawList = new List<MediaEntry>(Memory.FavouriteChannels);
                _currentList = new List<MediaEntry>(_rawList);
            }
            else if (FruorStore.TryParseXtreamSource(stored, out bool movies, out string? catId))
            {
                if (!HasXtream) { _rawList = new(); _currentList = new(); return "Sign in to Xtream Codes first."; }
                await EnsureCategoriesAsync();
                var catMap = (movies ? _movieCats : _liveCats).ToDictionary(c => c.Id, c => c.Name, StringComparer.OrdinalIgnoreCase);
                _rawList = await FruorStore.LoadXtreamStreamsAsync(Memory.Xtream!, movies, catId, catMap);
                string scope = movies ? FruorStore.FilterScopeMovies : FruorStore.FilterScopeLive;
                CategoryFilter? filter = catId == null && Memory.CategoryFilters.TryGetValue(scope, out var f) ? f : null;
                _currentList = FruorStore.ApplyCategoryFilter(_rawList, filter);
            }
            else
            {
                if (HasXtream && !_catsLoaded) _ = EnsureCategoriesAsync();
                string resolved = stored;
                if (stored.StartsWith(FruorStore.SavedTvPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string id = stored[FruorStore.SavedTvPrefix.Length..];
                    resolved = Memory.SavedChannelLists.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))?.ReadSource() ?? "";
                }
                if (string.IsNullOrWhiteSpace(resolved)) { _rawList = new(); _currentList = new(); return "Saved playlist not found."; }
                bool remote = resolved.StartsWith("http", StringComparison.OrdinalIgnoreCase);
                string text = remote ? await FruorStore.FetchAsync(resolved, Memory.Xtream?.UserAgent) : await File.ReadAllTextAsync(resolved);
                _rawList = FruorStore.ParseM3u(text, remote ? null : Path.GetDirectoryName(resolved));
                CategoryFilter? filter = Memory.CategoryFilters.TryGetValue(stored, out var f) ? f : null;
                _currentList = FruorStore.ApplyCategoryFilter(_rawList, filter);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or System.Text.Json.JsonException or UriFormatException)
        {
            _currentList = new();
            Changed?.Invoke();
            return ex.Message;
        }

        int startIdx = Math.Clamp(Memory.Channel, 0, Math.Max(0, _currentList.Count - 1));
        _window.SetChannels(_currentList.Select(c => c.Name).ToList(), startIdx);
        SyncFavState();
        Changed?.Invoke();
        if (autoPlay && _currentList.Count > 0) PlayIndex(startIdx);
        return null;
    }

    public void PlayIndex(int index)
    {
        if (index < 0 || index >= _currentList.Count) return;
        FlushResume();
        _currentIndex = index;
        Memory.Channel = index;
        _playingSource = _currentList[index].Source;
        Save();
        double? startAt = FruorStore.GetResumeSeconds(Memory, _currentList[index].Source);
        _player.Send(new Command(
            "open",
            Items: _currentList.Select(c => c.Source).ToArray(),
            Names: _currentList.Select(c => c.Name).ToArray(),
            Options: _currentList.Select(c => c.Options?.ToArray()).ToArray(),
            Index: index,
            StartAt: startAt));
        TriggerEpg(_currentList[index]);
        SyncFavState();
    }

    public void PlayLocalFiles(string[] files)
    {
        if (files.Length == 0) return;
        PlayCustomItems(files.Select(f => new MediaEntry(Path.GetFileNameWithoutExtension(f), f)).ToList());
    }

    public void PlayCustomItems(List<MediaEntry> items, int startIndex = 0, double? overrideStartAt = null, MediaServerAccount? server = null, string? serverItemId = null)
    {
        if (items.Count == 0) return;
        FlushResume();
        _rawList = new List<MediaEntry>(items);
        _currentList = new List<MediaEntry>(_rawList);
        _currentIndex = Math.Clamp(startIndex, 0, _currentList.Count - 1);
        _playingSource = _currentList[_currentIndex].Source;
        _activeMediaServer = server;
        _activeServerItemId = serverItemId;
        _window.SetChannels(_currentList.Select(c => c.Name).ToList(), _currentIndex);
        double? startAt = overrideStartAt ?? FruorStore.GetResumeSeconds(Memory, _currentList[_currentIndex].Source);
        _player.Send(new Command(
            "open",
            Items: _currentList.Select(c => c.Source).ToArray(),
            Names: _currentList.Select(c => c.Name).ToArray(),
            ArtUrls: _currentList.Select(c => c.ArtUrl).ToArray(),
            LyricsUrls: _currentList.Select(c => c.LyricsUrl).ToArray(),
            Index: _currentIndex,
            StartAt: startAt));
        SyncFavState();
    }
}

internal sealed class LibraryDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private readonly StandaloneSession _session;
    private readonly Button _tabFavs = new();
    private readonly Button _tabLive = new();
    private readonly Button _tabMovies = new();
    private readonly ComboBox _sourceBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _btnFilterCats = new();
    private readonly Button _removeSaved = new() { Text = "×", Width = 30 };
    private readonly TextBox _filter = new() { PlaceholderText = "Filter channels or movies..." };
    private readonly ListBox _list = new() { IntegralHeight = false };
    private readonly Label _status = new() { AutoSize = true };
    private readonly Button _btnStar = new();
    private readonly Button _btnUp = new() { Text = "▲", Width = 32 };
    private readonly Button _btnDown = new() { Text = "▼", Width = 32 };
    private readonly Button _btnPlay = new() { Text = "Play" };

    private List<MediaEntry> _shown = new();
    private List<(string Name, string Source)> _pickerItems = new();
    private int _activeTab = 1; // 0=Favs, 1=Live, 2=Movies
    private bool _suppressPicker;

    public LibraryDialog(StandaloneSession session)
    {
        _session = session;
        Text = "Spoke-Fruor — Library";
        ClientSize = new Size(490, 520);
        MinimumSize = new Size(420, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        BackColor = Color.FromArgb(20, 24, 29);
        ForeColor = Color.FromArgb(236, 232, 224);
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;

        if (_session.ViewingFavourites) _activeTab = 0;
        else if (FruorStore.TryParseXtreamSource(_session.Memory.Channels, out bool vod, out _) && vod) _activeTab = 2;
        else _activeTab = 1;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 6 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Row 0: Tabs
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        StyleBtn(_tabFavs, "★ Favourites");
        StyleBtn(_tabLive, "Live TV");
        StyleBtn(_tabMovies, "Movies");
        _tabFavs.Click += async (_, _) => { _activeTab = 0; await SwitchSourceAsync(FruorStore.FavouritesSource); };
        _tabLive.Click += async (_, _) =>
        {
            _activeTab = 1;
            string target = _session.HasXtream ? FruorStore.LiveAll : FruorStore.DefaultDirectory();
            await SwitchSourceAsync(target);
        };
        _tabMovies.Click += async (_, _) =>
        {
            _activeTab = 2;
            if (_session.HasXtream) await SwitchSourceAsync(FruorStore.MoviesAll);
            else { RebuildPicker(); RefreshList("Sign in to Xtream Codes to browse movies."); }
        };
        tabs.Controls.AddRange([_tabFavs, _tabLive, _tabMovies]);
        root.Controls.Add(tabs, 0, 0);

        // Row 1: Category / source picker + Filter categories + remove saved
        var srcRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, 8) };
        srcRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        srcRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        srcRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _sourceBox.Dock = DockStyle.Fill;
        _sourceBox.BackColor = Color.FromArgb(14, 17, 21);
        _sourceBox.ForeColor = Color.FromArgb(236, 232, 224);
        _sourceBox.FlatStyle = FlatStyle.Flat;
        _sourceBox.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressPicker || _sourceBox.SelectedIndex < 0 || _sourceBox.SelectedIndex >= _pickerItems.Count) return;
            await SwitchSourceAsync(_pickerItems[_sourceBox.SelectedIndex].Source);
        };
        StyleBtn(_btnFilterCats, "Filter...");
        _btnFilterCats.Margin = new Padding(6, 0, 0, 0);
        _btnFilterCats.Click += (_, _) => OpenCategoryFilter();
        StyleBtn(_removeSaved, "×");
        _removeSaved.Margin = new Padding(6, 0, 0, 0);
        _removeSaved.Click += async (_, _) =>
        {
            if (_sourceBox.SelectedIndex < 0 || _sourceBox.SelectedIndex >= _pickerItems.Count) return;
            string src = _pickerItems[_sourceBox.SelectedIndex].Source;
            if (src.StartsWith(FruorStore.SavedTvPrefix, StringComparison.OrdinalIgnoreCase))
            {
                _session.RemoveSavedList(src[FruorStore.SavedTvPrefix.Length..]);
                await SwitchSourceAsync(_session.Memory.Channels ?? FruorStore.DefaultDirectory());
            }
        };
        srcRow.Controls.Add(_sourceBox, 0, 0);
        srcRow.Controls.Add(_btnFilterCats, 1, 0);
        srcRow.Controls.Add(_removeSaved, 2, 0);
        root.Controls.Add(srcRow, 0, 1);

        // Row 2: Search filter
        _filter.Dock = DockStyle.Fill;
        _filter.BackColor = Color.FromArgb(14, 17, 21);
        _filter.ForeColor = Color.White;
        _filter.BorderStyle = BorderStyle.FixedSingle;
        _filter.Margin = new Padding(0, 0, 0, 8);
        _filter.TextChanged += (_, _) => RefreshList();
        root.Controls.Add(_filter, 0, 2);

        // Row 3: Channel / Movie list
        _list.Dock = DockStyle.Fill;
        _list.BackColor = Color.FromArgb(12, 15, 19);
        _list.ForeColor = Color.FromArgb(232, 238, 244);
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.DoubleClick += (_, _) => PlaySelected();
        _list.SelectedIndexChanged += (_, _) => UpdateSelectionButtons();
        root.Controls.Add(_list, 0, 3);

        // Row 4: Selected item actions (Star / Up / Down / Play)
        var itemBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 8, 0, 6) };
        StyleBtn(_btnPlay, "Play", hot: true);
        StyleBtn(_btnStar, "☆ Favourite");
        StyleBtn(_btnUp, "▲");
        StyleBtn(_btnDown, "▼");
        _btnPlay.Click += (_, _) => PlaySelected();
        _btnStar.Click += (_, _) =>
        {
            if (SelectedEntry() is { } entry) { _session.ToggleFavourite(entry); RefreshList(); }
        };
        _btnUp.Click += (_, _) => MoveSelected(-1);
        _btnDown.Click += (_, _) => MoveSelected(1);
        _status.ForeColor = Color.FromArgb(136, 214, 236);
        _status.Margin = new Padding(8, 6, 0, 0);
        itemBar.Controls.AddRange([_btnPlay, _btnStar, _btnUp, _btnDown, _status]);
        root.Controls.Add(itemBar, 0, 4);

        // Row 5: Slim setup footer (Xtream | Servers | Web Channel | M3U URL | M3U File | Open File | Modland)
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        var btnXtream = new Button(); StyleBtn(btnXtream, "Xtream...");
        var btnServers = new Button(); StyleBtn(btnServers, "Servers...");
        var btnWebCh = new Button(); StyleBtn(btnWebCh, "Web Channel...");
        var btnM3uUrl = new Button(); StyleBtn(btnM3uUrl, "M3U URL...");
        var btnM3uFile = new Button(); StyleBtn(btnM3uFile, "M3U File...");
        var btnLocal = new Button(); StyleBtn(btnLocal, "Open File...");
        var btnModland = new Button(); StyleBtn(btnModland, "Modland...");
        btnServers.Click += (_, _) =>
        {
            using var dlg = new ServerBrowserDialog(_session);
            dlg.ShowDialog(this);
        };
        btnWebCh.Click += async (_, _) =>
        {
            string? url = PromptUrl(this, "Web Channel (YouTube, NRK TV, SVT Play, Twitch...)", "Paste a live stream, channel, or playlist URL:");
            if (string.IsNullOrWhiteSpace(url)) return;
            _status.Text = "Loading web channel via yt-dlp...";
            List<MediaEntry> items = await WebChannelClient.ExpandWebChannelAsync(null, url);
            if (items.Count == 0)
            {
                items.Add(new MediaEntry(url, WebChannelClient.Prefix + WebChannelClient.StripPrefix(url)));
            }
            _session.PlayCustomItems(items);
            Close();
        };
        btnXtream.Click += async (_, _) =>
        {
            using var dlg = new XtreamSignInDialog(_session);
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _activeTab = 1;
                RebuildPicker();
                RefreshList();
            }
            else if (!_session.HasXtream)
            {
                RebuildPicker();
                RefreshList();
            }
        };
        btnM3uUrl.Click += async (_, _) =>
        {
            string? url = PromptUrl(this, "M3U Playlist URL", "Paste an http(s):// M3U playlist link:");
            if (!string.IsNullOrWhiteSpace(url)) { _activeTab = 1; await SwitchSourceAsync(url); }
        };
        btnM3uFile.Click += async (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = "Open M3U playlist", Filter = "Playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|All files (*.*)|*.*" };
            if (ofd.ShowDialog(this) == DialogResult.OK) { _activeTab = 1; await SwitchSourceAsync(ofd.FileName); }
        };
        btnLocal.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Open video, audio, tracker or MIDI file",
                Multiselect = true,
                Filter = "Media & Trackers (*.mp4;*.mkv;*.avi;*.mov;*.webm;*.ts;*.mp3;*.flac;*.ogg;*.wav;*.m4a;*.mod;*.s3m;*.xm;*.it;*.mptm;*.mo3;*.med;*.mtm;*.669;*.okt;*.stm;*.sid;*.spc;*.nsf;*.gbs;*.vgm;*.vgz;*.mid;*.midi;*.kar)|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.ts;*.mp3;*.flac;*.ogg;*.wav;*.m4a;*.mod;*.s3m;*.xm;*.it;*.mptm;*.mo3;*.med;*.mtm;*.669;*.okt;*.stm;*.sid;*.spc;*.nsf;*.gbs;*.vgm;*.vgz;*.mid;*.midi;*.kar|All files (*.*)|*.*",
            };
            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                _session.PlayLocalFiles(ofd.FileNames);
                Close();
            }
        };
        btnModland.Click += (_, _) =>
        {
            using var dlg = new ModlandSearchDialog();
            if (dlg.ShowDialog(this) == DialogResult.OK && dlg.SelectedHit is { } hit)
            {
                _session.PlayCustomItems([new MediaEntry(hit.DisplayName, hit.Url)]);
                Close();
            }
        };
        footer.Controls.AddRange([btnXtream, btnServers, btnWebCh, btnM3uUrl, btnM3uFile, btnLocal, btnModland]);
        root.Controls.Add(footer, 0, 5);

        Controls.Add(root);
        RebuildPicker();
        RefreshList();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        else if (e.KeyCode == Keys.Enter && _list.Focused) { PlaySelected(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    private static void StyleBtn(Button b, string text, bool hot = false)
    {
        b.Text = text;
        b.AutoSize = true;
        b.FlatStyle = FlatStyle.Flat;
        b.Padding = new Padding(8, 2, 8, 2);
        b.Margin = new Padding(0, 0, 6, 0);
        b.BackColor = hot ? Color.FromArgb(26, 92, 118) : Color.FromArgb(30, 36, 44);
        b.ForeColor = hot ? Color.FromArgb(228, 252, 255) : Color.FromArgb(228, 232, 236);
        b.FlatAppearance.BorderColor = hot ? Color.FromArgb(108, 224, 248) : Color.FromArgb(74, 92, 106);
        b.Cursor = Cursors.Hand;
    }

    private void StyleTabs()
    {
        StyleBtn(_tabFavs, $"★ Favourites ({_session.Memory.FavouriteChannels.Count})", hot: _activeTab == 0);
        StyleBtn(_tabLive, "Live TV", hot: _activeTab == 1);
        StyleBtn(_tabMovies, "Movies", hot: _activeTab == 2);
    }

    private void RebuildPicker()
    {
        StyleTabs();
        _suppressPicker = true;
        try
        {
            _pickerItems = new();
            if (_activeTab == 1)
            {
                if (_session.HasXtream)
                {
                    _pickerItems.Add(("Xtream — Live TV", FruorStore.LiveAll));
                    foreach (var c in _session.VisibleLiveCategories) _pickerItems.Add(($"Xtream Live — {c.Name}", FruorStore.LiveCategory(c.Id)));
                }
                foreach (var s in _session.Memory.SavedChannelLists) _pickerItems.Add((s.Name, FruorStore.SavedTvPrefix + s.Id));
                foreach (var d in FruorStore.OpenDirectories) _pickerItems.Add((d.Name, d.Source));
            }
            else if (_activeTab == 2 && _session.HasXtream)
            {
                _pickerItems.Add(("Xtream — Movies", FruorStore.MoviesAll));
                foreach (var c in _session.VisibleMovieCategories) _pickerItems.Add(($"Xtream Movies — {c.Name}", FruorStore.MoviesCategory(c.Id)));
            }

            _sourceBox.Visible = _pickerItems.Count > 0;
            _sourceBox.Items.Clear();
            foreach (var p in _pickerItems) _sourceBox.Items.Add(p.Name);
            int sel = _pickerItems.FindIndex(p => string.Equals(p.Source, _session.Memory.Channels, StringComparison.OrdinalIgnoreCase));
            if (sel < 0 && _pickerItems.Count > 0) sel = 0;
            if (sel >= 0) _sourceBox.SelectedIndex = sel;
            _removeSaved.Visible = sel >= 0 && _pickerItems[sel].Source.StartsWith(FruorStore.SavedTvPrefix, StringComparison.OrdinalIgnoreCase);

            string? scope = _session.ActiveFilterScope(_activeTab);
            _btnFilterCats.Visible = scope != null;
            if (scope != null)
            {
                bool active = _session.Memory.CategoryFilters.ContainsKey(scope);
                StyleBtn(_btnFilterCats, active ? "Filter (active)" : "Filter...", hot: active);
                _btnFilterCats.Margin = new Padding(6, 0, 0, 0);
            }
        }
        finally { _suppressPicker = false; }
    }

    private void OpenCategoryFilter()
    {
        string? scope = _session.ActiveFilterScope(_activeTab);
        if (scope == null) return;
        var cats = _session.BuildFilterCategories(scope);
        if (cats.Count == 0) return;
        _session.Memory.CategoryFilters.TryGetValue(scope, out CategoryFilter? existing);
        string title = scope == FruorStore.FilterScopeLive ? "Filter Live TV Categories"
            : scope == FruorStore.FilterScopeMovies ? "Filter Movie Categories"
            : "Filter Playlist Groups";
        using var dlg = new CategoryFilterDialog(title, cats, existing);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _session.SaveCategoryFilter(scope, dlg.ResultFilter);
            RebuildPicker();
            RefreshList();
        }
    }

    private async Task SwitchSourceAsync(string source)
    {
        _status.Text = "Loading...";
        string? err = await _session.LoadSourceAsync(source, autoPlay: false);
        RebuildPicker();
        RefreshList(err);
    }

    private void RefreshList(string? note = null)
    {
        StyleTabs();
        string q = _filter.Text.Trim();
        _shown = _session.CurrentList.Where(c => q.Length == 0 || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _list.BeginUpdate();
        _list.Items.Clear();
        bool favMode = _activeTab == 0;
        for (int i = 0; i < _shown.Count; i++)
        {
            var e = _shown[i];
            string prefix = favMode ? $"{i + 1:00}  " : (_session.IsFavourite(e) ? "★ " : "   ");
            _list.Items.Add(prefix + e.Name);
        }
        _list.EndUpdate();
        _status.Text = note ?? $"{_shown.Count} items";
        UpdateSelectionButtons();
    }

    private MediaEntry? SelectedEntry() =>
        _list.SelectedIndex >= 0 && _list.SelectedIndex < _shown.Count ? _shown[_list.SelectedIndex] : null;

    private void UpdateSelectionButtons()
    {
        var entry = SelectedEntry();
        bool favMode = _activeTab == 0 && _filter.Text.Length == 0;
        _btnPlay.Enabled = entry != null;
        _btnStar.Enabled = entry != null;
        _btnStar.Text = entry != null && _session.IsFavourite(entry) ? "★ Remove fav" : "☆ Add fav";
        _btnUp.Visible = _btnDown.Visible = favMode;
        _btnUp.Enabled = favMode && _list.SelectedIndex > 0;
        _btnDown.Enabled = favMode && _list.SelectedIndex >= 0 && _list.SelectedIndex < _shown.Count - 1;
    }

    private void MoveSelected(int delta)
    {
        int idx = _list.SelectedIndex;
        if (idx < 0) return;
        int next = idx + delta;
        if (next < 0 || next >= _session.Memory.FavouriteChannels.Count) return;
        _session.MoveFavourite(idx, next);
        RefreshList();
        if (next < _list.Items.Count) _list.SelectedIndex = next;
    }

    private void PlaySelected()
    {
        if (SelectedEntry() is not { } entry) return;
        int realIdx = -1;
        for (int i = 0; i < _session.CurrentList.Count; i++)
            if (_session.CurrentList[i].Source == entry.Source && _session.CurrentList[i].Name == entry.Name) { realIdx = i; break; }
        if (realIdx >= 0) { _session.PlayIndex(realIdx); Close(); }
    }

    private static string? PromptUrl(IWin32Window owner, string title, string prompt)
    {
        using var f = new Form
        {
            Text = title, ClientSize = new Size(440, 122), FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent,
            BackColor = Color.FromArgb(20, 24, 29), ForeColor = Color.FromArgb(236, 232, 224), Font = new Font("Segoe UI", 9.5f),
        };
        var lbl = new Label { Text = prompt, Left = 14, Top = 12, AutoSize = true };
        var box = new TextBox { Left = 14, Top = 38, Width = 410, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var ok = new Button { Text = "Load", Left = 270, Top = 78, DialogResult = DialogResult.OK }; StyleBtn(ok, "Load", hot: true);
        var cancel = new Button { Text = "Cancel", Left = 350, Top = 78, DialogResult = DialogResult.Cancel }; StyleBtn(cancel, "Cancel");
        f.AcceptButton = ok; f.CancelButton = cancel;
        f.Controls.AddRange([lbl, box, ok, cancel]);
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}

internal sealed class XtreamSignInDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public XtreamSignInDialog(StandaloneSession session)
    {
        Text = "Xtream Codes";
        ClientSize = new Size(430, 305);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(20, 24, 29);
        ForeColor = Color.FromArgb(236, 232, 224);
        Font = new Font("Segoe UI", 9.5f);

        var server = new TextBox { Left = 16, Top = 34, Width = 396, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var user = new TextBox { Left = 16, Top = 88, Width = 396, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var pass = new TextBox { Left = 16, Top = 142, Width = 396, UseSystemPasswordChar = true, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var agent = new TextBox { Left = 16, Top = 196, Width = 396, BackColor = Color.FromArgb(14, 17, 21), ForeColor = Color.White };
        var status = new Label { Left = 16, Top = 228, Width = 396, Height = 24, ForeColor = Color.FromArgb(136, 214, 236) };

        if (session.Memory.Xtream is { } ex)
        {
            server.Text = ex.Server ?? "";
            user.Text = ex.Username ?? "";
            pass.Text = ex.ReadPassword();
            agent.Text = ex.EffectiveUserAgent;
        }
        else agent.Text = FruorStore.DefaultUserAgent;

        server.TextChanged += (_, _) =>
        {
            if (FruorStore.TrySplitM3uUrl(server.Text, out string s, out string u, out string p))
            {
                server.Text = s; user.Text = u; pass.Text = p;
            }
        };

        var btnConnect = new Button { Text = "Connect", Left = 244, Top = 260, Width = 80, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(26, 92, 118), ForeColor = Color.White };
        var btnCancel = new Button { Text = "Cancel", Left = 332, Top = 260, Width = 80, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(30, 36, 44), ForeColor = Color.White, DialogResult = DialogResult.Cancel };
        btnConnect.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(server.Text) || string.IsNullOrWhiteSpace(user.Text) || string.IsNullOrWhiteSpace(pass.Text)) return;
            btnConnect.Enabled = false;
            status.Text = "Connecting...";
            string? ua = string.Equals(agent.Text.Trim(), FruorStore.DefaultUserAgent, StringComparison.Ordinal) ? null : agent.Text.Trim();
            var (ok, err) = await session.ConnectXtreamAsync(server.Text, user.Text, pass.Text, ua);
            if (ok) { DialogResult = DialogResult.OK; Close(); return; }
            status.Text = err ?? "Sign-in failed.";
            btnConnect.Enabled = true;
        };

        Controls.AddRange([
            new Label { Text = "Server address (or paste full M3U link)", Left = 16, Top = 14, AutoSize = true }, server,
            new Label { Text = "Username", Left = 16, Top = 68, AutoSize = true }, user,
            new Label { Text = "Password", Left = 16, Top = 122, AutoSize = true }, pass,
            new Label { Text = "User-Agent", Left = 16, Top = 176, AutoSize = true }, agent,
            status, btnConnect, btnCancel
        ]);

        if (session.HasXtream)
        {
            var btnDisc = new Button { Text = "Disconnect", Left = 16, Top = 260, Width = 92, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(46, 30, 30), ForeColor = Color.White };
            btnDisc.Click += (_, _) => { session.DisconnectXtream(); DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnDisc);
        }
        AcceptButton = btnConnect;
        CancelButton = btnCancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int));
    }
}

internal sealed class ModlandSearchDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private readonly TextBox _query = new() { PlaceholderText = "Search 400,000+ modules (e.g. lizardking, skaven, spaceballs, stardust)..." };
    private readonly ListBox _results = new() { IntegralHeight = false };
    private readonly Label _status = new() { AutoSize = true };
    private List<ModlandHit> _hits = new();
    private CancellationTokenSource? _cts;

    public ModlandHit? SelectedHit { get; private set; }

    public ModlandSearchDialog()
    {
        Text = "Modland Demoscene Archive";
        ClientSize = new Size(540, 440);
        MinimumSize = new Size(440, 340);
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = false;
        BackColor = Color.FromArgb(20, 24, 29);
        ForeColor = Color.FromArgb(236, 232, 224);
        Font = new Font("Segoe UI", 9.5f);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var searchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _query.Dock = DockStyle.Fill;
        _query.BackColor = Color.FromArgb(14, 17, 21);
        _query.ForeColor = Color.White;
        var btnSearch = new Button { Text = "Search", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(26, 92, 118), ForeColor = Color.White, Margin = new Padding(6, 0, 0, 0) };
        btnSearch.Click += async (_, _) => await RunSearchAsync();
        searchRow.Controls.Add(_query, 0, 0);
        searchRow.Controls.Add(btnSearch, 1, 0);
        root.Controls.Add(searchRow, 0, 0);

        _results.Dock = DockStyle.Fill;
        _results.BackColor = Color.FromArgb(12, 15, 19);
        _results.ForeColor = Color.FromArgb(232, 238, 244);
        _results.DoubleClick += (_, _) => PickSelected();
        root.Controls.Add(_results, 0, 1);

        var foot = new Panel { Dock = DockStyle.Bottom, Height = 34, Margin = new Padding(0, 8, 0, 0) };
        _status.Location = new Point(0, 8);
        _status.ForeColor = Color.FromArgb(136, 214, 236);
        _status.Text = "First search caches Modland's 5.7 MB index locally";
        var btnPlay = new Button { Text = "Play", Width = 76, Height = 27, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(26, 92, 118), ForeColor = Color.White, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var btnCancel = new Button { Text = "Close", Width = 76, Height = 27, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(30, 36, 44), ForeColor = Color.White, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        btnCancel.Location = new Point(foot.Width - btnCancel.Width, 3);
        btnPlay.Location = new Point(btnCancel.Left - btnPlay.Width - 6, 3);
        btnPlay.Click += (_, _) => PickSelected();
        foot.Controls.AddRange([_status, btnPlay, btnCancel]);
        root.Controls.Add(foot, 0, 2);

        Controls.Add(root);
        AcceptButton = btnSearch;
        CancelButton = btnCancel;
    }

    private async Task RunSearchAsync()
    {
        string q = _query.Text.Trim();
        if (q.Length < 2) return;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _status.Text = "Searching Modland...";
        try
        {
            _hits = await ModlandClient.SearchAsync(q, 100, _cts.Token);
            _results.BeginUpdate();
            _results.Items.Clear();
            foreach (ModlandHit h in _hits) _results.Items.Add($"[{h.Format}]  {h.DisplayName}");
            _results.EndUpdate();
            _status.Text = _hits.Count == 0 ? "No matching modules found." : $"{_hits.Count} modules (double-click to stream)";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status.Text = "Search failed: " + ex.Message;
        }
    }

    private void PickSelected()
    {
        if (_results.SelectedIndex < 0 || _results.SelectedIndex >= _hits.Count) return;
        SelectedHit = _hits[_results.SelectedIndex];
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _cts?.Cancel(); _cts?.Dispose(); }
        base.Dispose(disposing);
    }
}
