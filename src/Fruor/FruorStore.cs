// Standalone storage, libVLC discovery, M3U parser, Xtream Codes (Live TV, Movies VOD, Short EPG),
// category filtering (auto-compact allowlist/blocklist), and resume position persistence for Spoke-Fruor.
// Reads and writes the same deck.json schema as Roda's Media room deck (preserving unknown fields via JsonExtensionData).
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fruor;

internal sealed record MediaEntry(
    string Name,
    string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Options = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Group = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StreamId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArtUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LyricsUrl = null);

internal sealed record XtreamCategory(string Id, string Name);

internal sealed record EpgItem(string Start, string End, double Pct, string Title, string Desc);

internal sealed class CategoryFilter
{
    /// <summary>"only" (allowlist — future-proof against newly added junk groups) or "hide" (blocklist).</summary>
    public string Mode { get; set; } = "hide";
    public List<string> Categories { get; set; } = new();

    public bool Allows(string? categoryName)
    {
        string name = (categoryName ?? "").Trim();
        if (name.Length == 0) return !string.Equals(Mode, "only", StringComparison.OrdinalIgnoreCase);
        bool listed = Categories.Any(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        return string.Equals(Mode, "only", StringComparison.OrdinalIgnoreCase) ? listed : !listed;
    }

    public HashSet<string> ComputeHidden(IEnumerable<string> allCategories)
    {
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string c in allCategories)
            if (!Allows(c)) hidden.Add(c);
        return hidden;
    }

    public static CategoryFilter? FromHidden(IReadOnlyList<string> allCategories, IReadOnlySet<string> hidden)
    {
        var kept = allCategories.Where(c => !hidden.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var hid = allCategories.Where(c => hidden.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (hid.Count == 0) return null;
        return kept.Count <= hid.Count
            ? new CategoryFilter { Mode = "only", Categories = kept }
            : new CategoryFilter { Mode = "hide", Categories = hid };
    }
}

internal sealed class ResumeEntry
{
    public double Position { get; set; }
    public double Length { get; set; }
    public long UpdatedUtc { get; set; }
}

internal sealed class XtreamAccount
{
    public string? Server { get; set; }
    public string? Username { get; set; }
    public string? ProtectedPassword { get; set; }
    public string? UserAgent { get; set; }

    [JsonIgnore]
    public bool HasCredentials =>
        !string.IsNullOrWhiteSpace(Server) && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(ProtectedPassword);

    [JsonIgnore]
    public string EffectiveUserAgent =>
        string.IsNullOrWhiteSpace(UserAgent) ? FruorStore.DefaultUserAgent : UserAgent.Trim();

    public void SetPassword(string plain)
    {
        if (string.IsNullOrEmpty(plain)) { ProtectedPassword = null; return; }
        byte[] cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
        ProtectedPassword = Convert.ToBase64String(cipher);
    }

    public string ReadPassword()
    {
        if (string.IsNullOrWhiteSpace(ProtectedPassword)) return "";
        try
        {
            byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }
}

internal sealed class SavedSource
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProtectedSource { get; set; }

    public string ReadSource()
    {
        if (!string.IsNullOrEmpty(Source)) return Source;
        if (string.IsNullOrWhiteSpace(ProtectedSource)) return "";
        try
        {
            byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedSource), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }

    public static bool HasEmbeddedSecret(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return true;
        string q = uri.Query ?? "";
        return q.Contains("password=", StringComparison.OrdinalIgnoreCase)
            || q.Contains("pass=", StringComparison.OrdinalIgnoreCase)
            || q.Contains("token=", StringComparison.OrdinalIgnoreCase)
            || q.Contains("key=", StringComparison.OrdinalIgnoreCase);
    }

    public static SavedSource Create(string rawSource)
    {
        string trimmed = (rawSource ?? "").Trim();
        string display;
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            string file = Path.GetFileNameWithoutExtension(uri.AbsolutePath.TrimEnd('/'));
            display = string.IsNullOrWhiteSpace(file) || file.Equals("get", StringComparison.OrdinalIgnoreCase)
                ? uri.Host : $"{uri.Host} — {file}";
        }
        else
        {
            string file = Path.GetFileNameWithoutExtension(trimmed.TrimEnd('\\', '/'));
            display = string.IsNullOrWhiteSpace(file) ? trimmed : file;
        }

        var saved = new SavedSource { Id = Guid.NewGuid().ToString("N")[..8], Name = display };
        if (HasEmbeddedSecret(trimmed))
        {
            byte[] cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(trimmed), null, DataProtectionScope.CurrentUser);
            saved.ProtectedSource = Convert.ToBase64String(cipher);
        }
        else
        {
            saved.Source = trimmed;
        }
        return saved;
    }
}

internal sealed class FruorMemory
{
    public string? Channels { get; set; }
    public string? LastChannelDirectory { get; set; }
    public List<MediaEntry> FavouriteChannels { get; set; } = new();
    public List<SavedSource> SavedChannelLists { get; set; } = new();
    public XtreamAccount? Xtream { get; set; }
    public List<MediaServerAccount> MediaServers { get; set; } = new();
    public Dictionary<string, CategoryFilter> CategoryFilters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ResumeEntry> ResumePositions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int Channel { get; set; }
    public bool Silent { get; set; }
    public int TvGlassPercent { get; set; } = 70;
    public bool TvFillScreen { get; set; } = true;
    public bool TvGlowRaster { get; set; } = true;
    public bool TvScanlines { get; set; }
    public bool ShowTvForMusic { get; set; }
    public bool OnlineLyrics { get; set; } = true;
    public bool LoudnessNorm { get; set; } = true;
    public string? EqPreset { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal static class FruorStore
{
    public const string DefaultUserAgent = "VLC/3.0.24 LibVLC/3.0.24";
    public const string FallbackUserAgent = "IPTVSmartersPro";
    public const string FavouritesSource = "roda:favourites";
    public const string SavedTvPrefix = "roda:saved:tv:";
    public const string LiveAll = "roda:xtream:live";
    public const string MoviesAll = "roda:xtream:vod";
    public const string FilterScopeLive = "xtream:live";
    public const string FilterScopeMovies = "xtream:movies";
    private const string LivePrefix = "roda:xtream:live:";
    private const string MoviesPrefix = "roda:xtream:vod:";

    public static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 150_000_000 };
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, List<EpgItem> Items)> EpgCache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<MediaEntry> OpenDirectories =
    [
        new("Open IPTV — Norway", "https://iptv-org.github.io/iptv/countries/no.m3u"),
        new("Open IPTV — All channels", "https://iptv-org.github.io/iptv/index.m3u"),
        new("Open IPTV — News", "https://iptv-org.github.io/iptv/categories/news.m3u"),
        new("Open IPTV — Music", "https://iptv-org.github.io/iptv/categories/music.m3u"),
        new("Open IPTV — Documentary", "https://iptv-org.github.io/iptv/categories/documentary.m3u"),
        new("Open IPTV — Classic", "https://iptv-org.github.io/iptv/categories/classic.m3u"),
        new("Open IPTV — Movies", "https://iptv-org.github.io/iptv/categories/movies.m3u"),
        new("Open IPTV — United Kingdom", "https://iptv-org.github.io/iptv/countries/uk.m3u"),
        new("Open IPTV — United States", "https://iptv-org.github.io/iptv/countries/us.m3u"),
        new("Open IPTV — Sweden", "https://iptv-org.github.io/iptv/countries/se.m3u"),
        new("Open IPTV — Denmark", "https://iptv-org.github.io/iptv/countries/dk.m3u"),
        new("Open IPTV — Germany", "https://iptv-org.github.io/iptv/countries/de.m3u"),
    ];

    public static string LiveCategory(string id) => LivePrefix + id;
    public static string MoviesCategory(string id) => MoviesPrefix + id;

    public static string DefaultDirectory()
    {
        string cc = RegionInfo.CurrentRegion.TwoLetterISORegionName.Trim().ToLowerInvariant();
        if (cc == "gb") cc = "uk";
        string url = $"https://iptv-org.github.io/iptv/countries/{cc}.m3u";
        return OpenDirectories.Any(d => string.Equals(d.Source, url, StringComparison.OrdinalIgnoreCase))
            ? url : OpenDirectories[1].Source;
    }

    public static bool TryParseXtreamSource(string? source, out bool movies, out string? categoryId)
    {
        movies = false;
        categoryId = null;
        if (string.IsNullOrWhiteSpace(source)) return false;
        if (string.Equals(source, LiveAll, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(source, MoviesAll, StringComparison.OrdinalIgnoreCase)) { movies = true; return true; }
        if (source.StartsWith(LivePrefix, StringComparison.OrdinalIgnoreCase))
        {
            categoryId = source[LivePrefix.Length..];
            return categoryId.Length > 0;
        }
        if (source.StartsWith(MoviesPrefix, StringComparison.OrdinalIgnoreCase))
        {
            movies = true;
            categoryId = source[MoviesPrefix.Length..];
            return categoryId.Length > 0;
        }
        return false;
    }

    /// <summary>Extracts an Xtream Live stream_id from a stream URL when StreamId was not stored (e.g. older Favourites).</summary>
    public static string? TryExtractLiveStreamId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return null;
        string[] segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segs.Length - 3; i++)
        {
            if (string.Equals(segs[i], "live", StringComparison.OrdinalIgnoreCase))
            {
                string last = Path.GetFileNameWithoutExtension(segs[i + 3]);
                if (last.Length > 0 && last.All(char.IsDigit)) return last;
            }
        }
        return null;
    }

    public static string ResumeKey(string source)
    {
        string s = (source ?? "").Trim();
        if (Uri.TryCreate(s, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            // Strip username/password credentials from Xtream movie URLs so deck.json never leaks secrets in resume keys
            string[] segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length >= 4 && (string.Equals(segs[0], "movie", StringComparison.OrdinalIgnoreCase) || string.Equals(segs[0], "series", StringComparison.OrdinalIgnoreCase)))
                return $"xtream:{segs[0].ToLowerInvariant()}:{uri.Host.ToLowerInvariant()}:{segs[^1]}";
            return $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath}";
        }
        return s.ToLowerInvariant();
    }

    public static double? GetResumeSeconds(FruorMemory memory, string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        string key = ResumeKey(source);
        if (!memory.ResumePositions.TryGetValue(key, out ResumeEntry? entry)) return null;
        if (entry.Position < 15 || entry.Length < 90 || entry.Position >= entry.Length - 20) return null;
        return entry.Position;
    }

    public static bool RecordResume(FruorMemory memory, string source, double position, double length, bool seekable)
    {
        if (!seekable || string.IsNullOrWhiteSpace(source) || length < 90) return false;
        string key = ResumeKey(source);
        if (position < 15 || position >= length - 20 || position / length >= 0.94)
            return memory.ResumePositions.Remove(key);

        memory.ResumePositions[key] = new ResumeEntry
        {
            Position = Math.Round(position, 1),
            Length = Math.Round(length, 1),
            UpdatedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        if (memory.ResumePositions.Count > 100)
        {
            foreach (string old in memory.ResumePositions.OrderBy(kv => kv.Value.UpdatedUtc).Take(memory.ResumePositions.Count - 100).Select(kv => kv.Key).ToList())
                memory.ResumePositions.Remove(old);
        }
        return true;
    }

    /// <summary>Finds libvlc.dll on this PC when Fruor is opened standalone (checks beside Roda, Roda's VLC part folder, and standard VLC installs).</summary>
    public static string? FindVlcFolder()
    {
        static string? CheckDir(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;
            if (File.Exists(Path.Combine(dir, "libvlc.dll"))) return dir;
            try
            {
                foreach (string sub in Directory.EnumerateDirectories(dir, "vlc*", SearchOption.TopDirectoryOnly))
                    if (File.Exists(Path.Combine(sub, "libvlc.dll"))) return sub;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        string appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        string? parent = Directory.GetParent(appDir)?.FullName;
        string? grandParent = parent != null ? Directory.GetParent(parent)?.FullName : null;
        string localRoda = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda");
        string sysDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "";

        string?[] candidates =
        [
            appDir,
            parent != null ? Path.Combine(parent, "VLC") : null,
            grandParent != null ? Path.Combine(grandParent, "VLC") : null,
            Path.Combine(localRoda, "VLC"),
            string.IsNullOrEmpty(sysDrive) ? null : Path.Combine(sysDrive, "Roda", "VLC"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VideoLAN", "VLC"),
        ];
        foreach (string? c in candidates)
            if (CheckDir(c) is { } found) return found;
        return null;
    }

    /// <summary>Finds GeneralUser-GS.sf2 installed by Roda (for MIDI playback via libVLC FluidSynth).</summary>
    public static string? FindSoundFont()
    {
        string appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        string? parent = Directory.GetParent(appDir)?.FullName;
        string? grandParent = parent != null ? Directory.GetParent(parent)?.FullName : null;
        string localRoda = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda");
        string sysDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "";

        string?[] candidates =
        [
            Path.Combine(appDir, "GeneralUser-GS.sf2"),
            parent != null ? Path.Combine(parent, "GeneralUser GS", "GeneralUser-GS.sf2") : null,
            grandParent != null ? Path.Combine(grandParent, "GeneralUser GS", "GeneralUser-GS.sf2") : null,
            Path.Combine(localRoda, "GeneralUser GS", "GeneralUser-GS.sf2"),
            string.IsNullOrEmpty(sysDrive) ? null : Path.Combine(sysDrive, "Roda", "GeneralUser GS", "GeneralUser-GS.sf2"),
        ];
        foreach (string? c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
        return null;
    }

    /// <summary>Locates the shared deck.json so standalone Spoke-Fruor and Roda's Media room deck share Favourites, Xtream, and saved M3Us.</summary>
    public static string MemoryPath()
    {
        string user = Environment.UserName;
        string appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        string? parent = Directory.GetParent(appDir)?.FullName;
        string? grandParent = parent != null ? Directory.GetParent(parent)?.FullName : null;
        string sysDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "";

        string?[] roots =
        [
            parent != null ? Path.Combine(parent, "Home", user) : null,
            grandParent != null ? Path.Combine(grandParent, "Home", user) : null,
            string.IsNullOrEmpty(sysDrive) ? null : Path.Combine(sysDrive, "Roda", "Home", user),
        ];
        foreach (string? r in roots)
            if (!string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
                return Path.Combine(r, "Deck", "deck.json");

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda", "Deck", "deck.json");
    }

    public static FruorMemory LoadMemory(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var mem = JsonSerializer.Deserialize<FruorMemory>(File.ReadAllText(path)) ?? new FruorMemory();
                mem.FavouriteChannels ??= new();
                mem.SavedChannelLists ??= new();
                mem.MediaServers ??= new();
                mem.CategoryFilters = new Dictionary<string, CategoryFilter>(mem.CategoryFilters ?? new(), StringComparer.OrdinalIgnoreCase);
                mem.ResumePositions = new Dictionary<string, ResumeEntry>(mem.ResumePositions ?? new(), StringComparer.OrdinalIgnoreCase);
                return mem;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new FruorMemory();
    }

    public static void SaveMemory(string path, FruorMemory memory)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(memory, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static string NormalizeServer(string raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length == 0) return "";
        if (!s.Contains("://")) s = "http://" + s;
        if (Uri.TryCreate(s, UriKind.Absolute, out Uri? uri))
        {
            string port = uri.IsDefaultPort ? "" : ":" + uri.Port;
            string path = uri.AbsolutePath.TrimEnd('/');
            if (path.EndsWith("/player_api.php", StringComparison.OrdinalIgnoreCase)) path = path[..^"/player_api.php".Length];
            else if (path.EndsWith("/get.php", StringComparison.OrdinalIgnoreCase)) path = path[..^"/get.php".Length];
            return $"{uri.Scheme}://{uri.Host}{port}{path}".TrimEnd('/');
        }
        return s.TrimEnd('/');
    }

    public static bool TrySplitM3uUrl(string input, out string server, out string username, out string password)
    {
        server = username = password = "";
        if (string.IsNullOrWhiteSpace(input) || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out Uri? uri) || string.IsNullOrEmpty(uri.Query))
            return false;
        string? user = null, pass = null;
        foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string key = Uri.UnescapeDataString(part[..eq]);
            string val = Uri.UnescapeDataString(part[(eq + 1)..]);
            if (string.Equals(key, "username", StringComparison.OrdinalIgnoreCase)) user = val;
            else if (string.Equals(key, "password", StringComparison.OrdinalIgnoreCase)) pass = val;
        }
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)) return false;
        server = NormalizeServer(uri.GetLeftPart(UriPartial.Path));
        username = user;
        password = pass;
        return true;
    }

    public static async Task<string> FetchAsync(string url, string? userAgent = null)
    {
        static async Task<(int Code, string? Body)> Send(string targetUrl, string ua)
        {
            Uri uri = new(targetUrl);
            AuthenticationHeaderValue? auth = null;
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                var builder = new UriBuilder(uri) { UserName = "", Password = "" };
                string decoded = Uri.UnescapeDataString(uri.UserInfo);
                auth = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(decoded)));
                uri = builder.Uri;
            }
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.TryAddWithoutValidation("User-Agent", ua);
            if (auth != null) req.Headers.Authorization = auth;
            using HttpResponseMessage resp = await Web.SendAsync(req).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code is < 200 or >= 300) return (code, null);
            return (code, await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
        }

        string primary = string.IsNullOrWhiteSpace(userAgent) ? DefaultUserAgent : userAgent.Trim();
        (int code, string? body) = await Send(url, primary).ConfigureAwait(false);
        if (code is 403 or 883 or 884 && string.IsNullOrWhiteSpace(userAgent))
            (code, body) = await Send(url, FallbackUserAgent).ConfigureAwait(false);
        if (code is < 200 or >= 300 || body == null)
            throw new HttpRequestException($"HTTP {code}");
        return body;
    }

    private static string ApiUrl(XtreamAccount account, string? action = null, string? categoryId = null, string? streamId = null, int? limit = null)
    {
        string server = NormalizeServer(account.Server ?? "");
        string u = Uri.EscapeDataString(account.Username ?? "");
        string p = Uri.EscapeDataString(account.ReadPassword());
        var sb = new StringBuilder($"{server}/player_api.php?username={u}&password={p}");
        if (!string.IsNullOrEmpty(action)) sb.Append("&action=").Append(action);
        if (!string.IsNullOrEmpty(categoryId)) sb.Append("&category_id=").Append(Uri.EscapeDataString(categoryId));
        if (!string.IsNullOrEmpty(streamId)) sb.Append("&stream_id=").Append(Uri.EscapeDataString(streamId));
        if (limit.HasValue) sb.Append("&limit=").Append(limit.Value);
        return sb.ToString();
    }

    public static async Task<(bool Ok, string Status)> AuthenticateXtreamAsync(XtreamAccount account)
    {
        string json = await FetchAsync(ApiUrl(account), account.UserAgent).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("user_info", out JsonElement info) || info.ValueKind != JsonValueKind.Object)
            return (false, "invalid response");
        bool auth = info.TryGetProperty("auth", out JsonElement a) && ((a.ValueKind == JsonValueKind.Number && a.GetInt32() == 1)
            || (a.ValueKind == JsonValueKind.String && a.GetString() == "1"));
        string status = info.TryGetProperty("status", out JsonElement s) ? (s.GetString() ?? "") : "";
        if (!auth) return (false, string.IsNullOrEmpty(status) ? "auth failed" : status);
        if (!string.IsNullOrEmpty(status) && !string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            return (false, status);
        return (true, string.IsNullOrEmpty(status) ? "Active" : status);
    }

    public static async Task<List<XtreamCategory>> LoadXtreamCategoriesAsync(XtreamAccount account, bool movies)
    {
        string json = await FetchAsync(ApiUrl(account, movies ? "get_vod_categories" : "get_live_categories"), account.UserAgent).ConfigureAwait(false);
        var list = new List<XtreamCategory>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            string? id = ReadStr(el, "category_id");
            string? name = ReadStr(el, "category_name");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrWhiteSpace(name))
                list.Add(new XtreamCategory(id, name.Trim()));
        }
        return list;
    }

    public static async Task<List<MediaEntry>> LoadXtreamStreamsAsync(
        XtreamAccount account, bool movies, string? categoryId, IReadOnlyDictionary<string, string>? categoryNames = null)
    {
        string json = await FetchAsync(ApiUrl(account, movies ? "get_vod_streams" : "get_live_streams", categoryId), account.UserAgent).ConfigureAwait(false);
        var list = new List<MediaEntry>();
        string server = NormalizeServer(account.Server ?? "");
        string u = Uri.EscapeDataString(account.Username ?? "");
        string p = Uri.EscapeDataString(account.ReadPassword());
        string[] opts = ["http-user-agent=" + account.EffectiveUserAgent];
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            string? id = ReadStr(el, "stream_id");
            string? name = ReadStr(el, "name");
            if (string.IsNullOrEmpty(id) || string.IsNullOrWhiteSpace(name)) continue;
            string? catId = ReadStr(el, "category_id");
            string? group = !string.IsNullOrEmpty(catId) && categoryNames != null && categoryNames.TryGetValue(catId, out string? gName)
                ? gName : catId;
            string url = movies
                ? $"{server}/movie/{u}/{p}/{id}.{SanitizeExt(ReadStr(el, "container_extension"))}"
                : $"{server}/live/{u}/{p}/{id}.ts";
            list.Add(new MediaEntry(name.Trim(), url, opts, group, movies ? null : id));
        }
        return list;
    }

    public static async Task<List<EpgItem>> LoadXtreamShortEpgAsync(XtreamAccount account, string streamId, int limit = 6)
    {
        if (string.IsNullOrWhiteSpace(streamId)) return new();
        string cacheKey = $"{account.Server}|{streamId}";
        if (EpgCache.TryGetValue(cacheKey, out var hit) && (DateTimeOffset.UtcNow - hit.At) < TimeSpan.FromMinutes(5))
            return hit.Items;

        var items = new List<EpgItem>();
        try
        {
            string json = await FetchAsync(ApiUrl(account, "get_short_epg", streamId: streamId, limit: limit), account.UserAgent).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("epg_listings", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                return items;

            DateTimeOffset now = DateTimeOffset.Now;
            foreach (JsonElement el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                string title = DecodeEpgText(ReadStr(el, "title"));
                if (string.IsNullOrWhiteSpace(title)) continue;
                string desc = DecodeEpgText(ReadStr(el, "description"));

                DateTimeOffset? start = ParseEpgTime(el, "start_timestamp", "start");
                DateTimeOffset? end = ParseEpgTime(el, "stop_timestamp", "end");
                if (end.HasValue && end.Value < now.AddMinutes(-2)) continue;

                double pct = 0;
                if (start.HasValue && end.HasValue && end.Value > start.Value && now >= start.Value)
                    pct = Math.Clamp((now - start.Value).TotalSeconds / (end.Value - start.Value).TotalSeconds, 0.0, 1.0);

                string sStr = start?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
                string eStr = end?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
                items.Add(new EpgItem(sStr, eStr, pct, title.Trim(), desc.Trim()));
            }
            EpgCache[cacheKey] = (DateTimeOffset.UtcNow, items);
        }
        catch { }
        return items;
    }

    public static List<MediaEntry> ParseM3u(string text, string? folder)
    {
        var items = new List<MediaEntry>();
        string? name = null;
        string? group = null;
        List<string>? options = null;
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                name = ExtName(line);
                group = Attr(line, "group-title");
                ExtractOpt(line, "http-user-agent", "user-agent", "http-user-agent", ref options);
                ExtractOpt(line, "http-referrer", "http-referer", "http-referrer", ref options);
                continue;
            }
            if (line.StartsWith("#EXTVLCOPT:", StringComparison.OrdinalIgnoreCase))
            {
                string opt = line["#EXTVLCOPT:".Length..].Trim();
                if (opt.Length > 0) (options ??= new()).Add(opt);
                continue;
            }
            if (line[0] == '#') continue;
            string source = line.Contains("://") || Path.IsPathRooted(line) || folder == null ? line : Path.GetFullPath(Path.Combine(folder, line));
            string display = name ?? (source.Contains("://") ? SafeDisplayUrl(source) : Path.GetFileNameWithoutExtension(source));
            items.Add(new MediaEntry(display, source, options, string.IsNullOrWhiteSpace(group) ? null : group));
            name = null;
            group = null;
            options = null;
        }
        return items;
    }

    public static List<MediaEntry> ApplyCategoryFilter(List<MediaEntry> entries, CategoryFilter? filter) =>
        filter == null ? entries : entries.Where(e => filter.Allows(e.Group)).ToList();

    public static string DecodeEpgText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string trimmed = raw.Trim();
        if (trimmed.Length >= 4 && trimmed.Length % 4 == 0 && !trimmed.Contains(' '))
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(trimmed);
                string decoded = Encoding.UTF8.GetString(bytes);
                if (!decoded.Contains('\uFFFD') && !decoded.Any(c => char.IsControl(c) && c != '\r' && c != '\n' && c != '\t'))
                    return decoded;
            }
            catch (FormatException) { }
        }
        return trimmed;
    }

    private static DateTimeOffset? ParseEpgTime(JsonElement el, string tsProp, string strProp)
    {
        string? ts = ReadStr(el, tsProp);
        if (!string.IsNullOrWhiteSpace(ts) && long.TryParse(ts, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unix) && unix > 1_000_000_000)
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        string? str = ReadStr(el, strProp);
        if (!string.IsNullOrWhiteSpace(str) && DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset dt))
            return dt;
        return null;
    }

    private static string? ExtName(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ',' && !quoted)
            {
                string n = line[(i + 1)..].Trim();
                return n.Length > 0 ? n : null;
            }
        }
        return null;
    }

    private static void ExtractOpt(string line, string a1, string a2, string vlcKey, ref List<string>? options)
    {
        string? val = Attr(line, a1) ?? Attr(line, a2);
        if (!string.IsNullOrEmpty(val)) (options ??= new()).Add($"{vlcKey}={val}");
    }

    private static string? Attr(string line, string attr)
    {
        string needle = attr + "=\"";
        int idx = line.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        int start = idx + needle.Length;
        int end = line.IndexOf('"', start);
        return end > start ? line[start..end].Trim() : null;
    }

    private static string SafeDisplayUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return url;
        string host = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        string path = string.IsNullOrEmpty(uri.AbsolutePath) || uri.AbsolutePath == "/" ? "" : uri.AbsolutePath;
        return $"{uri.Scheme}://{host}{path}";
    }

    private static string? ReadStr(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static string SanitizeExt(string? raw)
    {
        string s = (raw ?? "").Trim().TrimStart('.');
        if (s.Length is < 2 or > 5) return "mp4";
        foreach (char c in s) if (!char.IsLetterOrDigit(c)) return "mp4";
        return s.ToLowerInvariant();
    }
}
