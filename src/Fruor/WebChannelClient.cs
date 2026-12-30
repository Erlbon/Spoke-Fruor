// yt-dlp Web Channels client for Spoke-Fruor: turns YouTube Live streams, YouTube Channels/Playlists, NRK TV, SVT Play,
// Twitch, Vimeo, PeerTube, SoundCloud, Bandcamp, and Internet Archive URLs into live 1968 CRT TV channels.
// Resolves fresh direct stream URLs on tune (so signed URLs never expire). Uses Roda's optional yt-dlp.exe part.
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Fruor;

internal static class WebChannelClient
{
    public const string Prefix = "ytdlp:";

    private static readonly string[] WebChannelHosts =
    [
        "youtube.com", "youtu.be", "twitch.tv", "tv.nrk.no", "radio.nrk.no",
        "svtplay.se", "dr.dk", "vimeo.com", "soundcloud.com", "bandcamp.com", "archive.org",
    ];

    public static bool IsWebChannelUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (url.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
        string host = uri.Host.ToLowerInvariant();
        foreach (string h in WebChannelHosts)
            if (host == h || host.EndsWith("." + h, StringComparison.Ordinal)) return true;
        return false;
    }

    public static string StripPrefix(string url) =>
        url.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? url[Prefix.Length..] : url;

    public static string? FindYtDlp()
    {
        string appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        string? parent = Directory.GetParent(appDir)?.FullName;
        string? grandParent = parent != null ? Directory.GetParent(parent)?.FullName : null;
        string localRoda = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda");
        string sysDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "";

        string?[] candidates =
        [
            Path.Combine(appDir, "yt-dlp.exe"),
            parent != null ? Path.Combine(parent, "yt-dlp", "yt-dlp.exe") : null,
            grandParent != null ? Path.Combine(grandParent, "yt-dlp", "yt-dlp.exe") : null,
            Path.Combine(localRoda, "yt-dlp", "yt-dlp.exe"),
            string.IsNullOrEmpty(sysDrive) ? null : Path.Combine(sysDrive, "Roda", "yt-dlp", "yt-dlp.exe"),
        ];
        foreach (string? c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
        return null;
    }

    /// <summary>Resolves a web URL into a direct playable stream URL (plus optional separate audio URL / title) via yt-dlp.</summary>
    public static (string? VideoUrl, string? AudioUrl, string? Title) ResolveDirectStream(string? ytDlpExe, string rawUrl)
    {
        string? exe = !string.IsNullOrWhiteSpace(ytDlpExe) && File.Exists(ytDlpExe) ? ytDlpExe : FindYtDlp();
        if (exe == null) return (null, null, null);
        string url = StripPrefix(rawUrl);

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--no-playlist");
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("best[height<=1080][protocol!=m3u8_native]/best[height<=1080]/bestvideo[height<=1080]+bestaudio/best");
            psi.ArgumentList.Add("--get-title");
            psi.ArgumentList.Add("-g");
            psi.ArgumentList.Add(url);

            using var proc = Process.Start(psi);
            if (proc == null) return (null, null, null);
            string stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(15_000)) { try { proc.Kill(); } catch { } return (null, null, null); }

            string[] lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string? title = null;
            var urls = new List<string>();
            foreach (string line in lines)
            {
                if (line.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || line.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    urls.Add(line);
                else if (title == null)
                    title = line;
            }
            if (urls.Count == 0) return (null, null, title);
            return (urls[0], urls.Count > 1 ? urls[1] : null, title);
        }
        catch { return (null, null, null); }
    }

    /// <summary>Expands a YouTube channel, playlist, or single web stream URL into playable MediaEntry items.</summary>
    public static async Task<List<MediaEntry>> ExpandWebChannelAsync(string? ytDlpExe, string rawUrl, int limit = 40)
    {
        string? exe = !string.IsNullOrWhiteSpace(ytDlpExe) && File.Exists(ytDlpExe) ? ytDlpExe : FindYtDlp();
        var list = new List<MediaEntry>();
        if (exe == null) return list;
        string url = StripPrefix(rawUrl);

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--flat-playlist");
            psi.ArgumentList.Add("--playlist-end");
            psi.ArgumentList.Add(limit.ToString());
            psi.ArgumentList.Add("-J");
            psi.ArgumentList.Add(url);

            using var proc = Process.Start(psi);
            if (proc == null) return list;
            string json = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await proc.WaitForExitAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json)) return list;

            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("entries", out JsonElement entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in entries.EnumerateArray())
                {
                    string? title = el.TryGetProperty("title", out JsonElement t) ? t.GetString() : null;
                    string? entryUrl = el.TryGetProperty("url", out JsonElement u) ? u.GetString() : null;
                    string? id = el.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : null;
                    if (string.IsNullOrEmpty(entryUrl) && !string.IsNullOrEmpty(id))
                        entryUrl = $"https://www.youtube.com/watch?v={id}";
                    if (!string.IsNullOrEmpty(entryUrl))
                        list.Add(new MediaEntry(string.IsNullOrWhiteSpace(title) ? entryUrl : title.Trim(), Prefix + entryUrl));
                }
            }
            else
            {
                string? title = doc.RootElement.TryGetProperty("title", out JsonElement t) ? t.GetString() : null;
                list.Add(new MediaEntry(string.IsNullOrWhiteSpace(title) ? url : title.Trim(), Prefix + url));
            }
        }
        catch { }
        return list;
    }
}
