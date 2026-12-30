// Modland tracker archive search (https://ftp.modland.com/allmods.zip): downloads and caches the public module index
// on first search (~5.7 MB zipped, refreshed every 14 days) so searching 400,000+ Amiga/PC demoscene modules by composer
// or title takes ~20 ms locally, and streams directly over HTTPS straight into libopenmpt.
using System.IO.Compression;

namespace Fruor;

internal sealed record ModlandHit(string DisplayName, string Format, string Composer, string Url);

internal static class ModlandClient
{
    private const string IndexUrl = "https://ftp.modland.com/allmods.zip";
    private const string ModulesBase = "https://ftp.modland.com/pub/modules/";

    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roda", "modland-allmods.txt");

    private static string[]? _lines;

    public static async Task<List<ModlandHit>> SearchAsync(string query, int maxResults = 80, CancellationToken cancel = default)
    {
        string q = (query ?? "").Trim();
        if (q.Length < 2) return new List<ModlandHit>();

        string[] lines = await EnsureIndexAsync(cancel).ConfigureAwait(false);
        string[] terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = new List<ModlandHit>(Math.Min(maxResults, 64));

        foreach (string line in lines)
        {
            cancel.ThrowIfCancellationRequested();
            int tab = line.IndexOf('\t');
            if (tab < 0 || tab + 1 >= line.Length) continue;
            string relPath = line[(tab + 1)..];

            bool allMatch = true;
            foreach (string t in terms)
            {
                if (!relPath.Contains(t, StringComparison.OrdinalIgnoreCase)) { allMatch = false; break; }
            }
            if (!allMatch) continue;
            if (!OpenMptEngine.IsTrackerSource(relPath)) continue;

            string[] parts = relPath.Split('/');
            string format = parts.Length >= 1 ? parts[0] : "";
            string composer = parts.Length >= 3 ? parts[1] : "";
            string file = parts[^1];
            string display = string.IsNullOrEmpty(composer) ? file : $"{composer} — {file}";
            string encodedPath = string.Join("/", parts.Select(Uri.EscapeDataString));
            hits.Add(new ModlandHit(display, format, composer, ModulesBase + encodedPath));
            if (hits.Count >= maxResults) break;
        }
        return hits;
    }

    private static async Task<string[]> EnsureIndexAsync(CancellationToken cancel)
    {
        if (_lines != null) return _lines;
        bool fresh = File.Exists(CachePath) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(CachePath)) < TimeSpan.FromDays(14);
        if (!fresh)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, IndexUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", FruorStore.DefaultUserAgent);
            using HttpResponseMessage resp = await FruorStore.Web.SendAsync(req, cancel).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            byte[] zipBytes = await resp.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            using var ms = new MemoryStream(zipBytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            ZipArchiveEntry? entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) ?? zip.Entries.FirstOrDefault();
            if (entry != null)
            {
                string? dir = Path.GetDirectoryName(CachePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = CachePath + ".tmp";
                using (Stream src = entry.Open())
                using (FileStream dst = File.Create(tmp))
                    await src.CopyToAsync(dst, cancel).ConfigureAwait(false);
                File.Move(tmp, CachePath, overwrite: true);
            }
        }
        _lines = File.Exists(CachePath) ? await File.ReadAllLinesAsync(CachePath, cancel).ConfigureAwait(false) : Array.Empty<string>();
        return _lines;
    }
}
