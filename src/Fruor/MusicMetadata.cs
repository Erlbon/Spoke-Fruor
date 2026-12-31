// Local & optional LRCLIB album art + synced scrolling lyrics loader for Spoke-Fruor's 1968 CRT Music Mode.
// 1. Album art: checks folder.jpg / cover.jpg / front.jpg beside the playing audio file, then falls back to libVLC's
//    cached embedded ID3/FLAC artwork URL (file:///...).
// 2. Lyrics: local .lrc sidecar (exact timestamps) -> local .txt sidecar (smooth proportional scroll) -> optional
//    LRCLIB (https://lrclib.net/api/get) cached locally in %LOCALAPPDATA%\Roda\lyrics-cache\.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Fruor;

internal sealed record LyricLine(double TimeSeconds, string Text);

internal sealed record LyricsDocument(bool Synced, IReadOnlyList<LyricLine> Lines, string SourceLabel);

internal static partial class MusicMetadata
{
    private static readonly string[] CoverFileNames =
    [
        "folder.jpg", "folder.png", "cover.jpg", "cover.png", "front.jpg", "front.png", "album.jpg", "album.png", "folder.jpeg", "cover.jpeg",
    ];

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex LrcTimeRegex();

    public static BitmapImage? LoadAlbumArt(string? mediaSource, string? vlcArtworkUrl)
    {
        // 1. Folder artwork next to local audio file (folder.jpg, cover.jpg, front.jpg, etc.)
        if (!string.IsNullOrWhiteSpace(mediaSource) && !mediaSource.Contains("://"))
        {
            string? dir = Path.GetDirectoryName(mediaSource);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                foreach (string name in CoverFileNames)
                {
                    string candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate) && TryLoadBitmap(candidate) is { } bmp) return bmp;
                }
            }
        }

        // 2. Embedded ID3 / FLAC cover art extracted by libVLC to its cache (file:///...) or HTTP(S) server artwork (Subsonic/Jellyfin/Plex)
        if (!string.IsNullOrWhiteSpace(vlcArtworkUrl) && Uri.TryCreate(vlcArtworkUrl, UriKind.Absolute, out Uri? uri))
        {
            if (uri.IsFile && File.Exists(uri.LocalPath) && TryLoadBitmap(uri.LocalPath) is { } bmp) return bmp;
            if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                    req.Headers.TryAddWithoutValidation("User-Agent", FruorStore.DefaultUserAgent);
                    using HttpResponseMessage resp = FruorStore.Web.SendAsync(req).GetAwaiter().GetResult();
                    if (resp.IsSuccessStatusCode)
                    {
                        byte[] bytes = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        return DecodeBitmap(bytes);
                    }
                }
                catch { }
            }
        }
        return null;
    }

    private static BitmapImage? TryLoadBitmap(string filePath)
    {
        try { return DecodeBitmap(File.ReadAllBytes(filePath)); }
        catch { return null; }
    }

    private static BitmapImage? DecodeBitmap(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public static async Task<LyricsDocument?> LoadLyricsAsync(string? mediaSource, string? artist, string? title, double durationSeconds, bool allowOnline, CancellationToken cancel, string? serverLyricsUrl = null)
    {
        // Tier 0: Server-provided synced lyrics (Jellyfin /Audio/{id}/Lyrics or OpenSubsonic getLyricsBySongId)
        if (!string.IsNullOrWhiteSpace(serverLyricsUrl))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, serverLyricsUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", FruorStore.DefaultUserAgent);
                using HttpResponseMessage resp = await FruorStore.Web.SendAsync(req, cancel).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                    if (ParseServerLyricsJson(json) is { } srvDoc) return srvDoc;
                }
            }
            catch { }
        }

        // Tier 1 & 2: Local .lrc / .txt sidecar beside the audio file
        if (!string.IsNullOrWhiteSpace(mediaSource) && !mediaSource.Contains("://") && File.Exists(mediaSource))
        {
            string basePath = Path.Combine(Path.GetDirectoryName(mediaSource) ?? "", Path.GetFileNameWithoutExtension(mediaSource));
            string lrcPath = basePath + ".lrc";
            if (File.Exists(lrcPath))
            {
                try
                {
                    LyricsDocument? parsed = ParseLrc(await File.ReadAllTextAsync(lrcPath, cancel).ConfigureAwait(false), "Local .lrc");
                    if (parsed != null) return parsed;
                }
                catch { }
            }
            string txtPath = basePath + ".txt";
            if (File.Exists(txtPath))
            {
                try
                {
                    LyricsDocument? parsed = ParsePlain(await File.ReadAllTextAsync(txtPath, cancel).ConfigureAwait(false), "Local .txt");
                    if (parsed != null) return parsed;
                }
                catch { }
            }
        }

        if (!allowOnline || string.IsNullOrWhiteSpace(title)) return null;

        // Clean up common "Artist - Title" filenames when ID3 artist tag is missing
        string cleanArtist = (artist ?? "").Trim();
        string cleanTitle = (title ?? "").Trim();
        if (cleanArtist.Length == 0 && cleanTitle.Contains(" - "))
        {
            int dash = cleanTitle.IndexOf(" - ", StringComparison.Ordinal);
            cleanArtist = cleanTitle[..dash].Trim();
            cleanTitle = cleanTitle[(dash + 3)..].Trim();
        }
        // Strip leading track numbers like "01 - " or "01. "
        cleanTitle = Regex.Replace(cleanTitle, @"^\d{1,3}[\.\-\s]+", "").Trim();
        if (cleanTitle.Length < 2) return null;

        // Tier 3: Cached LRCLIB lookup (zero API key, open-source synced lyrics)
        string cacheFile = LyricsCacheFile(cleanArtist, cleanTitle);
        if (File.Exists(cacheFile))
        {
            try
            {
                string cached = await File.ReadAllTextAsync(cacheFile, cancel).ConfigureAwait(false);
                if (cached == "NONE") return null;
                return ParseLrcLibJson(cached);
            }
            catch { }
        }

        try
        {
            string url = cleanArtist.Length > 0
                ? $"https://lrclib.net/api/get?artist_name={Uri.EscapeDataString(cleanArtist)}&track_name={Uri.EscapeDataString(cleanTitle)}" + (durationSeconds >= 20 ? $"&duration={(int)Math.Round(durationSeconds)}" : "")
                : $"https://lrclib.net/api/search?q={Uri.EscapeDataString(cleanTitle)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Spoke-Fruor/0.3 (https://github.com/Erlbon/Spoke-Fruor)");
            using HttpResponseMessage resp = await FruorStore.Web.SendAsync(req, cancel).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                TryWriteCache(cacheFile, "NONE");
                return null;
            }
            string json = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            LyricsDocument? doc = ParseLrcLibJson(json);
            TryWriteCache(cacheFile, doc != null ? json : "NONE");
            return doc;
        }
        catch { return null; }
    }

    public static LyricsDocument? ParseLrc(string text, string label)
    {
        var lines = new List<LyricLine>();
        foreach (string raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            MatchCollection matches = LrcTimeRegex().Matches(raw);
            if (matches.Count == 0) continue;
            string lyric = LrcTimeRegex().Replace(raw, "").Trim();
            if (lyric.Length == 0) continue;
            foreach (Match m in matches)
            {
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                double frac = 0;
                if (m.Groups[3].Success)
                {
                    string f = m.Groups[3].Value;
                    frac = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length);
                }
                lines.Add(new LyricLine(min * 60 + sec + frac, lyric));
            }
        }
        if (lines.Count == 0) return ParsePlain(text ?? "", label);
        lines.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return new LyricsDocument(true, lines, label);
    }

    public static LyricsDocument? ParsePlain(string text, string label)
    {
        var lines = new List<LyricLine>();
        foreach (string raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            string t = raw.Trim();
            if (t.Length > 0) lines.Add(new LyricLine(-1, t));
        }
        return lines.Count > 0 ? new LyricsDocument(false, lines, label) : null;
    }

    private static LyricsDocument? ParseServerLyricsJson(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            // Jellyfin format: { "Lyrics": [ { "Text": "...", "Start": 12340000 } ] }
            if (root.TryGetProperty("Lyrics", out JsonElement jfLyrics) && jfLyrics.ValueKind == JsonValueKind.Array)
            {
                var lines = new List<LyricLine>();
                bool synced = false;
                foreach (JsonElement el in jfLyrics.EnumerateArray())
                {
                    string t = el.TryGetProperty("Text", out JsonElement tx) ? (tx.GetString() ?? "").Trim() : "";
                    if (t.Length == 0) continue;
                    double sec = -1;
                    if (el.TryGetProperty("Start", out JsonElement st) && st.ValueKind == JsonValueKind.Number)
                    {
                        sec = st.GetInt64() / 10_000_000.0;
                        synced = true;
                    }
                    lines.Add(new LyricLine(sec, t));
                }
                if (lines.Count > 0) return new LyricsDocument(synced, lines, "Jellyfin");
            }
            // OpenSubsonic format: { "subsonic-response": { "lyricsList": { "structuredLyrics": [ { "synced": true, "line": [ { "start": 1234, "value": "..." } ] } ] } } }
            if (root.TryGetProperty("subsonic-response", out JsonElement sr)
                && sr.TryGetProperty("lyricsList", out JsonElement ll)
                && ll.TryGetProperty("structuredLyrics", out JsonElement sl) && sl.ValueKind == JsonValueKind.Array && sl.GetArrayLength() > 0)
            {
                JsonElement first = sl[0];
                bool synced = first.TryGetProperty("synced", out JsonElement sy) && sy.ValueKind == JsonValueKind.True;
                if (first.TryGetProperty("line", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    var lines = new List<LyricLine>();
                    foreach (JsonElement el in arr.EnumerateArray())
                    {
                        string v = el.TryGetProperty("value", out JsonElement vx) ? (vx.GetString() ?? "").Trim() : "";
                        if (v.Length == 0) continue;
                        double sec = el.TryGetProperty("start", out JsonElement st) && st.ValueKind == JsonValueKind.Number ? st.GetInt64() / 1000.0 : -1;
                        lines.Add(new LyricLine(sec, v));
                    }
                    if (lines.Count > 0) return new LyricsDocument(synced, lines, "OpenSubsonic");
                }
            }
        }
        catch { }
        return null;
    }

    private static LyricsDocument? ParseLrcLibJson(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0) return null;
                root = root[0];
            }
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("syncedLyrics", out JsonElement synced) && synced.ValueKind == JsonValueKind.String)
            {
                string? s = synced.GetString();
                if (!string.IsNullOrWhiteSpace(s) && ParseLrc(s, "LRCLIB") is { } parsed) return parsed;
            }
            if (root.TryGetProperty("plainLyrics", out JsonElement plain) && plain.ValueKind == JsonValueKind.String)
            {
                string? p = plain.GetString();
                if (!string.IsNullOrWhiteSpace(p) && ParsePlain(p, "LRCLIB") is { } parsed) return parsed;
            }
        }
        catch { }
        return null;
    }

    private static string LyricsCacheFile(string artist, string title)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda", "lyrics-cache");
        string key = $"{artist.ToLowerInvariant()}|{title.ToLowerInvariant()}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24].ToLowerInvariant();
        return Path.Combine(dir, hash + ".json");
    }

    private static void TryWriteCache(string file, string content)
    {
        try
        {
            string? dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(file, content);
        }
        catch { }
    }
}
