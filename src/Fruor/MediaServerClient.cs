// Unified self-hosted Media Server client for Spoke-Fruor:
// - Subsonic / OpenSubsonic (Navidrome, Subsonic, Airsonic, Gonic, Ampache) — salted MD5 auth (1.16.1)
// - Jellyfin / Emby — AuthenticateByName token or API key auth
// - Plex — X-Plex-Token or 1-click plex.tv/link 4-character PIN sign-in
// All secrets are DPAPI-encrypted in deck.json. Direct-plays audio & video straight into libVLC and feeds cover art
// and server-side synced lyrics directly into the 1968 CRT stage.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fruor;

internal sealed class MediaServerAccount
{
    public string Id { get; set; } = "";
    /// <summary>"subsonic", "jellyfin", or "plex".</summary>
    public string Kind { get; set; } = "subsonic";
    public string Name { get; set; } = "";
    public string Server { get; set; } = "";
    public string? Username { get; set; }
    public string? UserId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProtectedSecret { get; set; }

    public void SetSecret(string plain)
    {
        if (string.IsNullOrEmpty(plain)) { ProtectedSecret = null; return; }
        byte[] cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
        ProtectedSecret = Convert.ToBase64String(cipher);
    }

    public string ReadSecret()
    {
        if (string.IsNullOrWhiteSpace(ProtectedSecret)) return "";
        try
        {
            byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedSecret), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }
}

internal sealed record ServerSection(string Id, string Name, string Kind);

internal sealed record ServerEntry(
    string Id,
    string Name,
    string Subtitle,
    string Kind,
    string? StreamUrl,
    string? ArtUrl,
    string? LyricsUrl,
    bool IsContainer,
    bool IsVideo,
    double? ResumeSeconds = null);

internal static class MediaServerClient
{
    private const string ClientName = "Spoke-Fruor";
    private const string ClientVersion = "0.5.0";
    private const string ClientDeviceId = "spoke-fruor-win";

    public static string NormalizeBase(string raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length == 0) return "";
        if (!s.Contains("://")) s = "http://" + s;
        return s.TrimEnd('/');
    }

    // -------------------------------------------------------------------------
    // Authentication & Connection Test
    // -------------------------------------------------------------------------
    public static async Task<(bool Ok, string? Error)> AuthenticateAsync(MediaServerAccount account, string secretInput)
    {
        account.Server = NormalizeBase(account.Server);
        if (string.IsNullOrWhiteSpace(account.Id)) account.Id = Guid.NewGuid().ToString("N")[..8];
        string kind = (account.Kind ?? "subsonic").Trim().ToLowerInvariant();
        account.Kind = kind;

        try
        {
            if (kind == "subsonic")
            {
                account.SetSecret(secretInput);
                string json = await GetStringAsync(SubsonicUrl(account, "ping.view"), null).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("subsonic-response", out JsonElement r)
                    && string.Equals(ReadStr(r, "status"), "ok", StringComparison.OrdinalIgnoreCase))
                    return (true, null);
                string msg = doc.RootElement.TryGetProperty("subsonic-response", out JsonElement r2)
                    && r2.TryGetProperty("error", out JsonElement err)
                    ? (ReadStr(err, "message") ?? "Auth failed") : "Invalid Subsonic response";
                return (false, msg);
            }
            if (kind == "jellyfin")
            {
                if (!string.IsNullOrWhiteSpace(account.Username))
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"{account.Server}/Users/AuthenticateByName");
                    AddJellyfinAuthHeader(req, null);
                    req.Content = new StringContent(
                        JsonSerializer.Serialize(new { Username = account.Username, Pw = secretInput }),
                        Encoding.UTF8, "application/json");
                    using HttpResponseMessage resp = await FruorStore.Web.SendAsync(req).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}");
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using JsonDocument doc = JsonDocument.Parse(body);
                    string? token = ReadStr(doc.RootElement, "AccessToken");
                    string? uid = doc.RootElement.TryGetProperty("User", out JsonElement u) ? ReadStr(u, "Id") : null;
                    if (string.IsNullOrEmpty(token)) return (false, "No AccessToken returned");
                    account.SetSecret(token);
                    account.UserId = uid;
                    return (true, null);
                }
                else
                {
                    account.SetSecret(secretInput);
                    string body = await GetStringAsync($"{account.Server}/Users?api_key={Uri.EscapeDataString(secretInput)}", req => AddJellyfinAuthHeader(req, secretInput)).ConfigureAwait(false);
                    using JsonDocument doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                        account.UserId = ReadStr(doc.RootElement[0], "Id");
                    return (true, null);
                }
            }
            if (kind == "plex")
            {
                account.SetSecret(secretInput);
                string body = await GetStringAsync($"{account.Server}/library/sections?X-Plex-Token={Uri.EscapeDataString(secretInput)}", AddPlexHeaders).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(body);
                return doc.RootElement.TryGetProperty("MediaContainer", out _) ? (true, null) : (false, "Invalid Plex response");
            }
            return (false, "Unknown server type");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or UriFormatException)
        {
            return (false, ex.Message);
        }
    }

    public static async Task<(long PinId, string Code)?> StartPlexPinAsync()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://plex.tv/api/v2/pins?strong=false");
            AddPlexHeaders(req);
            using HttpResponseMessage resp = await FruorStore.Web.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            long id = doc.RootElement.GetProperty("id").GetInt64();
            string code = doc.RootElement.GetProperty("code").GetString() ?? "";
            return code.Length > 0 ? (id, code) : null;
        }
        catch { return null; }
    }

    public static async Task<string?> PollPlexPinAsync(long pinId)
    {
        try
        {
            string body = await GetStringAsync($"https://plex.tv/api/v2/pins/{pinId}", AddPlexHeaders).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(body);
            string? token = ReadStr(doc.RootElement, "authToken");
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch { return null; }
    }

    // -------------------------------------------------------------------------
    // Sections / Browse / Drill-down / Search
    // -------------------------------------------------------------------------
    public static async Task<List<ServerSection>> GetSectionsAsync(MediaServerAccount account)
    {
        string kind = account.Kind.ToLowerInvariant();
        if (kind == "subsonic")
        {
            return
            [
                new("albums", "Albums", "albums"),
                new("artists", "Artists", "artists"),
                new("playlists", "Playlists", "playlists"),
                new("starred", "Starred", "starred"),
            ];
        }
        if (kind == "jellyfin")
        {
            var list = new List<ServerSection> { new("continue", "Continue Watching", "continue") };
            string token = account.ReadSecret();
            string uid = account.UserId ?? "";
            string body = await GetStringAsync($"{account.Server}/Users/{uid}/Views?api_key={Uri.EscapeDataString(token)}", req => AddJellyfinAuthHeader(req, token)).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("Items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in items.EnumerateArray())
                {
                    string? id = ReadStr(el, "Id");
                    string? name = ReadStr(el, "Name");
                    string colType = ReadStr(el, "CollectionType") ?? "folder";
                    if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                        list.Add(new ServerSection(id, name, colType));
                }
            }
            return list;
        }
        if (kind == "plex")
        {
            var list = new List<ServerSection> { new("ondeck", "On Deck", "ondeck") };
            string token = account.ReadSecret();
            string body = await GetStringAsync($"{account.Server}/library/sections?X-Plex-Token={Uri.EscapeDataString(token)}", AddPlexHeaders).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("MediaContainer", out JsonElement mc) && mc.TryGetProperty("Directory", out JsonElement dirs) && dirs.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in dirs.EnumerateArray())
                {
                    string? key = ReadStr(el, "key");
                    string? title = ReadStr(el, "title");
                    string type = ReadStr(el, "type") ?? "folder";
                    if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(title))
                        list.Add(new ServerSection(key, title, type));
                }
            }
            return list;
        }
        return new();
    }

    public static async Task<List<ServerEntry>> BrowseSectionAsync(MediaServerAccount account, ServerSection section)
    {
        return account.Kind.ToLowerInvariant() switch
        {
            "subsonic" => await BrowseSubsonicSectionAsync(account, section.Id).ConfigureAwait(false),
            "jellyfin" => await BrowseJellyfinSectionAsync(account, section).ConfigureAwait(false),
            "plex" => await BrowsePlexSectionAsync(account, section).ConfigureAwait(false),
            _ => new(),
        };
    }

    public static async Task<List<ServerEntry>> DrillDownAsync(MediaServerAccount account, ServerEntry container)
    {
        return account.Kind.ToLowerInvariant() switch
        {
            "subsonic" => await DrillSubsonicAsync(account, container).ConfigureAwait(false),
            "jellyfin" => await DrillJellyfinAsync(account, container).ConfigureAwait(false),
            "plex" => await DrillPlexAsync(account, container).ConfigureAwait(false),
            _ => new(),
        };
    }

    public static async Task<List<ServerEntry>> SearchAsync(MediaServerAccount account, string query)
    {
        string q = (query ?? "").Trim();
        if (q.Length < 2) return new();
        return account.Kind.ToLowerInvariant() switch
        {
            "subsonic" => await SearchSubsonicAsync(account, q).ConfigureAwait(false),
            "jellyfin" => await SearchJellyfinAsync(account, q).ConfigureAwait(false),
            "plex" => await SearchPlexAsync(account, q).ConfigureAwait(false),
            _ => new(),
        };
    }

    public static async Task ReportProgressAsync(MediaServerAccount account, string itemId, double positionSeconds, double lengthSeconds, bool finished)
    {
        try
        {
            string kind = account.Kind.ToLowerInvariant();
            if (kind == "subsonic" && finished)
            {
                _ = await GetStringAsync(SubsonicUrl(account, "scrobble.view", ("id", itemId), ("submission", "true")), null).ConfigureAwait(false);
            }
            else if (kind == "jellyfin")
            {
                string token = account.ReadSecret();
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{account.Server}/Sessions/Playing/Progress?api_key={Uri.EscapeDataString(token)}");
                AddJellyfinAuthHeader(req, token);
                req.Content = new StringContent(JsonSerializer.Serialize(new
                {
                    ItemId = itemId,
                    PositionTicks = (long)(Math.Max(0, positionSeconds) * 10_000_000),
                    IsPaused = true,
                }), Encoding.UTF8, "application/json");
                using HttpResponseMessage _ = await FruorStore.Web.SendAsync(req).ConfigureAwait(false);
            }
            else if (kind == "plex")
            {
                string token = account.ReadSecret();
                long timeMs = (long)(Math.Max(0, positionSeconds) * 1000);
                long durMs = (long)(Math.Max(1, lengthSeconds) * 1000);
                string state = finished ? "stopped" : "paused";
                string url = $"{account.Server}/:/timeline?ratingKey={Uri.EscapeDataString(itemId)}&key={Uri.EscapeDataString("/library/metadata/" + itemId)}&state={state}&time={timeMs}&duration={durMs}&X-Plex-Token={Uri.EscapeDataString(token)}";
                _ = await GetStringAsync(url, AddPlexHeaders).ConfigureAwait(false);
            }
        }
        catch { }
    }

    // -------------------------------------------------------------------------
    // Subsonic Implementation
    // -------------------------------------------------------------------------
    private static string SubsonicUrl(MediaServerAccount a, string endpoint, params (string K, string V)[] extra)
    {
        string salt = Guid.NewGuid().ToString("N")[..8];
        string token = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(a.ReadSecret() + salt))).ToLowerInvariant();
        var sb = new StringBuilder($"{a.Server}/rest/{endpoint}?u={Uri.EscapeDataString(a.Username ?? "")}&t={token}&s={salt}&v=1.16.1&c={ClientName}&f=json");
        foreach (var (k, v) in extra)
            sb.Append('&').Append(k).Append('=').Append(Uri.EscapeDataString(v));
        return sb.ToString();
    }

    private static async Task<List<ServerEntry>> BrowseSubsonicSectionAsync(MediaServerAccount a, string sectionId)
    {
        var list = new List<ServerEntry>();
        if (sectionId == "albums")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getAlbumList2.view", ("type", "newest"), ("size", "80")), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("albumList2", out var al) && al.TryGetProperty("album", out var arr))
                foreach (JsonElement el in arr.EnumerateArray()) list.Add(SubsonicAlbum(a, el));
        }
        else if (sectionId == "artists")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getArtists.view"), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("artists", out var ar) && ar.TryGetProperty("index", out var idxs))
                foreach (JsonElement idx in idxs.EnumerateArray())
                    if (idx.TryGetProperty("artist", out var arr))
                        foreach (JsonElement el in arr.EnumerateArray())
                            list.Add(new ServerEntry(ReadStr(el, "id") ?? "", ReadStr(el, "name") ?? "", $"{ReadStr(el, "albumCount") ?? "0"} albums", "artist", null, SubsonicArt(a, ReadStr(el, "coverArt")), null, true, false));
        }
        else if (sectionId == "playlists")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getPlaylists.view"), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("playlists", out var ps) && ps.TryGetProperty("playlist", out var arr))
                foreach (JsonElement el in arr.EnumerateArray())
                    list.Add(new ServerEntry(ReadStr(el, "id") ?? "", ReadStr(el, "name") ?? "", $"{ReadStr(el, "songCount") ?? "0"} tracks", "playlist", null, SubsonicArt(a, ReadStr(el, "coverArt")), null, true, false));
        }
        else if (sectionId == "starred")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getStarred2.view"), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("starred2", out var st) && st.TryGetProperty("song", out var arr))
                foreach (JsonElement el in arr.EnumerateArray()) list.Add(SubsonicSong(a, el));
        }
        return list;
    }

    private static async Task<List<ServerEntry>> DrillSubsonicAsync(MediaServerAccount a, ServerEntry c)
    {
        var list = new List<ServerEntry>();
        if (c.Kind == "artist")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getArtist.view", ("id", c.Id)), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("artist", out var ar) && ar.TryGetProperty("album", out var arr))
                foreach (JsonElement el in arr.EnumerateArray()) list.Add(SubsonicAlbum(a, el));
        }
        else if (c.Kind == "album")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getAlbum.view", ("id", c.Id)), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("album", out var al) && al.TryGetProperty("song", out var arr))
                foreach (JsonElement el in arr.EnumerateArray()) list.Add(SubsonicSong(a, el));
        }
        else if (c.Kind == "playlist")
        {
            using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "getPlaylist.view", ("id", c.Id)), null).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("subsonic-response", out var r) && r.TryGetProperty("playlist", out var pl) && pl.TryGetProperty("entry", out var arr))
                foreach (JsonElement el in arr.EnumerateArray()) list.Add(SubsonicSong(a, el));
        }
        return list;
    }

    private static async Task<List<ServerEntry>> SearchSubsonicAsync(MediaServerAccount a, string q)
    {
        var list = new List<ServerEntry>();
        using JsonDocument doc = JsonDocument.Parse(await GetStringAsync(SubsonicUrl(a, "search3.view", ("query", q), ("artistCount", "10"), ("albumCount", "20"), ("songCount", "40")), null).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("subsonic-response", out var r) || !r.TryGetProperty("searchResult3", out var sr)) return list;
        if (sr.TryGetProperty("album", out var albums)) foreach (JsonElement el in albums.EnumerateArray()) list.Add(SubsonicAlbum(a, el));
        if (sr.TryGetProperty("song", out var songs)) foreach (JsonElement el in songs.EnumerateArray()) list.Add(SubsonicSong(a, el));
        return list;
    }

    private static ServerEntry SubsonicAlbum(MediaServerAccount a, JsonElement el) =>
        new(ReadStr(el, "id") ?? "", ReadStr(el, "name") ?? ReadStr(el, "title") ?? "",
            $"{ReadStr(el, "artist") ?? ""} · {ReadStr(el, "year") ?? ""}".Trim(' ', '·'),
            "album", null, SubsonicArt(a, ReadStr(el, "coverArt")), null, true, false);

    private static ServerEntry SubsonicSong(MediaServerAccount a, JsonElement el)
    {
        string id = ReadStr(el, "id") ?? "";
        string title = ReadStr(el, "title") ?? "";
        string artist = ReadStr(el, "artist") ?? "";
        string album = ReadStr(el, "album") ?? "";
        return new(id, string.IsNullOrEmpty(artist) ? title : $"{artist} — {title}", album, "song",
            SubsonicUrl(a, "stream.view", ("id", id)),
            SubsonicArt(a, ReadStr(el, "coverArt")),
            SubsonicUrl(a, "getLyricsBySongId.view", ("id", id)),
            false, false);
    }

    private static string? SubsonicArt(MediaServerAccount a, string? coverArtId) =>
        string.IsNullOrWhiteSpace(coverArtId) ? null : SubsonicUrl(a, "getCoverArt.view", ("id", coverArtId), ("size", "500"));

    // -------------------------------------------------------------------------
    // Jellyfin / Emby Implementation
    // -------------------------------------------------------------------------
    private static void AddJellyfinAuthHeader(HttpRequestMessage req, string? token)
    {
        string h = $"MediaBrowser Client=\"{ClientName}\", Device=\"Windows\", DeviceId=\"{ClientDeviceId}\", Version=\"{ClientVersion}\"";
        if (!string.IsNullOrEmpty(token)) h += $", Token=\"{token}\"";
        req.Headers.TryAddWithoutValidation("Authorization", h);
    }

    private static async Task<List<ServerEntry>> BrowseJellyfinSectionAsync(MediaServerAccount a, ServerSection section)
    {
        string token = a.ReadSecret();
        string uid = a.UserId ?? "";
        string url = section.Id == "continue"
            ? $"{a.Server}/Users/{uid}/Items/Resume?Limit=40&Fields=Overview&api_key={Uri.EscapeDataString(token)}"
            : $"{a.Server}/Users/{uid}/Items?ParentId={Uri.EscapeDataString(section.Id)}&SortBy=SortName&Limit=100&api_key={Uri.EscapeDataString(token)}";
        return ParseJellyfinItems(a, await GetStringAsync(url, req => AddJellyfinAuthHeader(req, token)).ConfigureAwait(false));
    }

    private static async Task<List<ServerEntry>> DrillJellyfinAsync(MediaServerAccount a, ServerEntry c)
    {
        string token = a.ReadSecret();
        string uid = a.UserId ?? "";
        string url = c.Kind.Equals("Series", StringComparison.OrdinalIgnoreCase)
            ? $"{a.Server}/Shows/{Uri.EscapeDataString(c.Id)}/Episodes?UserId={uid}&Limit=150&api_key={Uri.EscapeDataString(token)}"
            : $"{a.Server}/Users/{uid}/Items?ParentId={Uri.EscapeDataString(c.Id)}&SortBy=IndexNumber,SortName&Limit=150&api_key={Uri.EscapeDataString(token)}";
        return ParseJellyfinItems(a, await GetStringAsync(url, req => AddJellyfinAuthHeader(req, token)).ConfigureAwait(false));
    }

    private static async Task<List<ServerEntry>> SearchJellyfinAsync(MediaServerAccount a, string q)
    {
        string token = a.ReadSecret();
        string uid = a.UserId ?? "";
        string url = $"{a.Server}/Users/{uid}/Items?Recursive=true&SearchTerm={Uri.EscapeDataString(q)}&IncludeItemTypes=Movie,Series,Episode,MusicAlbum,Audio&Limit=60&api_key={Uri.EscapeDataString(token)}";
        return ParseJellyfinItems(a, await GetStringAsync(url, req => AddJellyfinAuthHeader(req, token)).ConfigureAwait(false));
    }

    private static List<ServerEntry> ParseJellyfinItems(MediaServerAccount a, string json)
    {
        var list = new List<ServerEntry>();
        string token = Uri.EscapeDataString(a.ReadSecret());
        string uid = Uri.EscapeDataString(a.UserId ?? "");
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Items", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) return list;

        foreach (JsonElement el in arr.EnumerateArray())
        {
            string id = ReadStr(el, "Id") ?? "";
            string name = ReadStr(el, "Name") ?? "";
            string type = ReadStr(el, "Type") ?? "";
            if (id.Length == 0 || name.Length == 0) continue;

            bool isContainer = type is "Series" or "Season" or "MusicAlbum" or "MusicArtist" or "Playlist" or "Folder" or "BoxSet";
            bool isVideo = type is "Movie" or "Episode" or "MusicVideo" or "Video";
            string sub = ReadStr(el, "SeriesName") ?? ReadStr(el, "AlbumArtist") ?? ReadStr(el, "Album") ?? ReadStr(el, "ProductionYear") ?? type;
            if (type == "Episode" && ReadStr(el, "ParentIndexNumber") is { } sn && ReadStr(el, "IndexNumber") is { } ep)
                name = $"S{sn.PadLeft(2, '0')}E{ep.PadLeft(2, '0')} · {name}";

            double? resumeSec = null;
            if (el.TryGetProperty("UserData", out JsonElement ud) && ud.TryGetProperty("PlaybackPositionTicks", out JsonElement ticks) && ticks.ValueKind == JsonValueKind.Number)
            {
                double sec = ticks.GetInt64() / 10_000_000.0;
                if (sec >= 15) resumeSec = sec;
            }

            string? streamUrl = isContainer ? null
                : isVideo ? $"{a.Server}/Videos/{id}/stream?Static=true&api_key={token}"
                : $"{a.Server}/Audio/{id}/universal?UserId={uid}&api_key={token}&Container=flac,mp3,ogg,opus,m4a,wav";
            string artUrl = $"{a.Server}/Items/{id}/Images/Primary?maxWidth=500&api_key={token}";
            string? lyricsUrl = !isContainer && !isVideo ? $"{a.Server}/Audio/{id}/Lyrics?api_key={token}" : null;

            list.Add(new ServerEntry(id, name, sub, type, streamUrl, artUrl, lyricsUrl, isContainer, isVideo, resumeSec));
        }
        return list;
    }

    // -------------------------------------------------------------------------
    // Plex Implementation
    // -------------------------------------------------------------------------
    private static void AddPlexHeaders(HttpRequestMessage req)
    {
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        req.Headers.TryAddWithoutValidation("X-Plex-Product", ClientName);
        req.Headers.TryAddWithoutValidation("X-Plex-Version", ClientVersion);
        req.Headers.TryAddWithoutValidation("X-Plex-Client-Identifier", ClientDeviceId);
    }

    private static async Task<List<ServerEntry>> BrowsePlexSectionAsync(MediaServerAccount a, ServerSection section)
    {
        string token = Uri.EscapeDataString(a.ReadSecret());
        string url = section.Id == "ondeck"
            ? $"{a.Server}/library/onDeck?X-Plex-Token={token}"
            : $"{a.Server}/library/sections/{Uri.EscapeDataString(section.Id)}/all?X-Plex-Container-Start=0&X-Plex-Container-Size=100&X-Plex-Token={token}";
        return ParsePlexContainer(a, await GetStringAsync(url, AddPlexHeaders).ConfigureAwait(false));
    }

    private static async Task<List<ServerEntry>> DrillPlexAsync(MediaServerAccount a, ServerEntry c)
    {
        string token = Uri.EscapeDataString(a.ReadSecret());
        string url = $"{a.Server}/library/metadata/{Uri.EscapeDataString(c.Id)}/children?X-Plex-Token={token}";
        return ParsePlexContainer(a, await GetStringAsync(url, AddPlexHeaders).ConfigureAwait(false));
    }

    private static async Task<List<ServerEntry>> SearchPlexAsync(MediaServerAccount a, string q)
    {
        string token = Uri.EscapeDataString(a.ReadSecret());
        string body = await GetStringAsync($"{a.Server}/hubs/search?query={Uri.EscapeDataString(q)}&limit=40&X-Plex-Token={token}", AddPlexHeaders).ConfigureAwait(false);
        var list = new List<ServerEntry>();
        using JsonDocument doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("MediaContainer", out JsonElement mc) || !mc.TryGetProperty("Hub", out JsonElement hubs)) return list;
        foreach (JsonElement hub in hubs.EnumerateArray())
        {
            if (hub.TryGetProperty("Metadata", out JsonElement metas) && metas.ValueKind == JsonValueKind.Array)
                foreach (JsonElement m in metas.EnumerateArray())
                    if (ParsePlexMeta(a, m) is { } entry) list.Add(entry);
        }
        return list;
    }

    private static List<ServerEntry> ParsePlexContainer(MediaServerAccount a, string json)
    {
        var list = new List<ServerEntry>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("MediaContainer", out JsonElement mc) || !mc.TryGetProperty("Metadata", out JsonElement metas) || metas.ValueKind != JsonValueKind.Array)
            return list;
        foreach (JsonElement m in metas.EnumerateArray())
            if (ParsePlexMeta(a, m) is { } entry) list.Add(entry);
        return list;
    }

    private static ServerEntry? ParsePlexMeta(MediaServerAccount a, JsonElement m)
    {
        string id = ReadStr(m, "ratingKey") ?? "";
        string title = ReadStr(m, "title") ?? "";
        string type = ReadStr(m, "type") ?? "";
        if (id.Length == 0 || title.Length == 0) return null;

        string token = Uri.EscapeDataString(a.ReadSecret());
        bool isContainer = type is "show" or "season" or "artist" or "album";
        bool isVideo = type is "movie" or "episode";
        string sub = ReadStr(m, "grandparentTitle") ?? ReadStr(m, "parentTitle") ?? ReadStr(m, "year") ?? type;

        string? streamUrl = null;
        if (!isContainer && m.TryGetProperty("Media", out JsonElement media) && media.ValueKind == JsonValueKind.Array && media.GetArrayLength() > 0)
        {
            JsonElement first = media[0];
            if (first.TryGetProperty("Part", out JsonElement parts) && parts.ValueKind == JsonValueKind.Array && parts.GetArrayLength() > 0)
            {
                string? partKey = ReadStr(parts[0], "key");
                if (!string.IsNullOrEmpty(partKey)) streamUrl = $"{a.Server}{partKey}?X-Plex-Token={token}";
            }
        }

        string? thumb = ReadStr(m, "thumb") ?? ReadStr(m, "parentThumb");
        string? artUrl = !string.IsNullOrEmpty(thumb) ? $"{a.Server}{thumb}?X-Plex-Token={token}" : null;

        double? resumeSec = null;
        if (m.TryGetProperty("viewOffset", out JsonElement vo) && vo.ValueKind == JsonValueKind.Number)
        {
            double sec = vo.GetInt64() / 1000.0;
            if (sec >= 15) resumeSec = sec;
        }

        return new ServerEntry(id, title, sub, type, streamUrl, artUrl, null, isContainer, isVideo, resumeSec);
    }

    private static async Task<string> GetStringAsync(string url, Action<HttpRequestMessage>? customize)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", FruorStore.DefaultUserAgent);
        customize?.Invoke(req);
        using HttpResponseMessage resp = await FruorStore.Web.SendAsync(req).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    private static string? ReadStr(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;
}
