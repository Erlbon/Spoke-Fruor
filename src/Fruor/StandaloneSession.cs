// Standalone library, Xtream Codes sign-in, and Modland search dialogs in pure WPF + Roda-Look (DecoBorder).
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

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

