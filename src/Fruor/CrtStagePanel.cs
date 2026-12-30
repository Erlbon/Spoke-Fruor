// Double-buffered 60 fps 1968 CRT stage rendered inside VideoWindow's curved ScreenBounds whenever audio or a tracker
// module plays without video:
// 1. Music Mode: folder.jpg / embedded album sleeve + live synced scrolling lyrics (.lrc / .txt / LRCLIB) + phosphor EQ.
// 2. Demoscene Tracker Mode (libopenmpt): live ORD/PAT/ROW/BPM/SPD header, clickable per-channel oscilloscopes (Left-click
//    mute, Right-click solo), live scrolling pattern grid, Amiga 500 LPF badge, and Sample Greetz / Song Message toggle.
using System.Drawing.Drawing2D;

namespace Fruor;

internal sealed record MusicStageState(
    string Source,
    string Title,
    string? Artist,
    string? Album,
    string? ArtworkUrl,
    double Position,
    double Length,
    bool Playing,
    bool OnlineLyrics,
    string? LyricsUrl = null);

internal sealed class CrtStagePanel : Control
{
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 24 };
    private readonly List<(RectangleF Rect, int Channel)> _scopeHits = new();
    private RectangleF _viewToggleHit;
    private RectangleF _amigaToggleHit;

    private MusicStageState? _music;
    private TrackerSnapshot? _tracker;
    private Bitmap? _art;
    private string? _artKey;
    private LyricsDocument? _lyrics;
    private string? _lyricsKey;
    private CancellationTokenSource? _lyricsCts;

    private bool _showLyrics = true;
    private bool _showGreetz;
    private float _lyricScrollY;
    private long _tickCounter;

    public event Action<int>? ChannelMuteClicked;
    public event Action<int>? ChannelSoloClicked;
    public event Action? AmigaFilterClicked;

    public CrtStagePanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(8, 11, 15);
        _anim.Tick += (_, _) =>
        {
            _tickCounter++;
            if (Visible && (_music != null || _tracker != null)) Invalidate();
        };
        _anim.Start();
    }

    public bool HasContent => _music != null || _tracker != null;

    public bool ToggleSecondaryView()
    {
        if (_tracker != null) { _showGreetz = !_showGreetz; Invalidate(); return _showGreetz; }
        _showLyrics = !_showLyrics;
        Invalidate();
        return _showLyrics;
    }

    public void SetTracker(TrackerSnapshot? snap)
    {
        _tracker = snap;
        if (snap != null) _music = null;
        if (Visible) Invalidate();
    }

    public void SetMusic(MusicStageState? state)
    {
        _music = state;
        if (state != null) _tracker = null;
        if (state == null)
        {
            _lyricsCts?.Cancel();
            _lyrics = null;
            _lyricsKey = null;
            return;
        }

        string artKey = $"{state.Source}|{state.ArtworkUrl}";
        if (!string.Equals(artKey, _artKey, StringComparison.Ordinal))
        {
            _artKey = artKey;
            _art?.Dispose();
            _art = null;
            string src = state.Source;
            string? artUrl = state.ArtworkUrl;
            _ = Task.Run(() =>
            {
                Bitmap? loaded = MusicMetadata.LoadAlbumArt(src, artUrl);
                if (IsDisposed || !IsHandleCreated) { loaded?.Dispose(); return; }
                BeginInvoke(() =>
                {
                    if (string.Equals(_artKey, artKey, StringComparison.Ordinal))
                    {
                        _art?.Dispose();
                        _art = loaded;
                        Invalidate();
                    }
                    else
                    {
                        loaded?.Dispose();
                    }
                });
            });
        }

        string lyrKey = $"{state.Source}|{state.Artist}|{state.Title}|{state.OnlineLyrics}|{state.LyricsUrl}";
        if (!string.Equals(lyrKey, _lyricsKey, StringComparison.Ordinal))
        {
            _lyricsKey = lyrKey;
            _lyrics = null;
            _lyricScrollY = 0;
            _lyricsCts?.Cancel();
            _lyricsCts = new CancellationTokenSource();
            CancellationToken token = _lyricsCts.Token;
            _ = Task.Run(async () =>
            {
                LyricsDocument? doc = await MusicMetadata.LoadLyricsAsync(
                    state.Source, state.Artist, state.Title, state.Length, state.OnlineLyrics, token, state.LyricsUrl).ConfigureAwait(false);
                if (token.IsCancellationRequested || IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() =>
                {
                    if (string.Equals(_lyricsKey, lyrKey, StringComparison.Ordinal))
                    {
                        _lyrics = doc;
                        Invalidate();
                    }
                });
            }, token);
        }
        if (Visible) Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_tracker != null)
        {
            if (e.Button == MouseButtons.Left && _viewToggleHit.Contains(e.Location))
            {
                _showGreetz = !_showGreetz;
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Left && _amigaToggleHit.Contains(e.Location))
            {
                AmigaFilterClicked?.Invoke();
                return;
            }
            foreach (var (rect, ch) in _scopeHits)
            {
                if (!rect.Contains(e.Location)) continue;
                if (e.Button == MouseButtons.Left) ChannelMuteClicked?.Invoke(ch);
                else if (e.Button == MouseButtons.Right) ChannelSoloClicked?.Invoke(ch);
                return;
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool hit = _tracker != null && (_viewToggleHit.Contains(e.Location) || _amigaToggleHit.Contains(e.Location) || _scopeHits.Any(s => s.Rect.Contains(e.Location)));
        Cursor = hit ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w <= 20 || h <= 20) return;

        if (_tracker != null)
            PaintTracker(g, w, h, _tracker);
        else if (_music != null)
            PaintMusic(g, w, h, _music);
        else
            g.Clear(Color.FromArgb(8, 11, 15));

        // Subtle CRT scanlines + glass sheen
        using (var scan = new SolidBrush(Color.FromArgb(24, 0, 0, 0)))
            for (int y = 0; y < h; y += 3) g.FillRectangle(scan, 0, y, w, 1);
        using (var sheen = new LinearGradientBrush(new Rectangle(0, 0, w, Math.Max(10, h / 3)),
            Color.FromArgb(16, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            g.FillRectangle(sheen, 0, 0, w, h / 3);
    }

    private void PaintMusic(Graphics g, int w, int h, MusicStageState m)
    {
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(30, 26, 24), Color.FromArgb(8, 11, 16), 45f))
            g.FillRectangle(bg, 0, 0, w, h);

        bool withLyrics = _showLyrics && _lyrics is { Lines.Count: > 0 };
        int pad = Math.Clamp(w / 24, 18, 36);

        if (withLyrics && _lyrics != null)
        {
            int artSize = Math.Clamp(Math.Min((int)(w * 0.30), h - 145), 140, 280);
            int artX = pad;
            int artY = Math.Max(18, (h - artSize - 95) / 2);
            DrawAlbumSleeve(g, artX, artY, artSize);

            using var titleFont = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            using var artistFont = new Font("Segoe UI", 10.0f, FontStyle.Regular);
            using var albumFont = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            using var cream = new SolidBrush(Color.FromArgb(245, 241, 232));
            using var cyan = new SolidBrush(Color.FromArgb(138, 218, 238));
            using var dim = new SolidBrush(Color.FromArgb(150, 215, 218, 222));
            using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

            g.DrawString(m.Title, titleFont, cream, new RectangleF(artX, artY + artSize + 12, artSize + 12, 24), sf);
            if (!string.IsNullOrWhiteSpace(m.Artist))
                g.DrawString(m.Artist, artistFont, cyan, new RectangleF(artX, artY + artSize + 36, artSize + 12, 20), sf);
            if (!string.IsNullOrWhiteSpace(m.Album))
                g.DrawString(m.Album, albumFont, dim, new RectangleF(artX, artY + artSize + 56, artSize + 12, 18), sf);

            // Live phosphor EQ bars
            DrawMiniPhosphorEq(g, artX, h - 30, artSize, 18, m.Playing);

            // Vertical divider
            int divX = artX + artSize + 24;
            using (var sep = new Pen(Color.FromArgb(55, 130, 210, 235), 1f))
                g.DrawLine(sep, divX, 24, divX, h - 36);

            // Right column: synced or proportional scrolling lyrics
            int lyrX = divX + 22;
            int lyrW = Math.Max(100, w - lyrX - pad);
            int lyrTop = 22;
            int lyrH = Math.Max(80, h - 58);
            DrawLyricsColumn(g, new RectangleF(lyrX, lyrTop, lyrW, lyrH), _lyrics, m.Position, m.Length);
        }
        else
        {
            int artSize = Math.Clamp(Math.Min((int)(w * 0.42), h - 130), 160, 320);
            int artX = (w - artSize) / 2;
            int artY = Math.Max(18, (h - artSize - 88) / 2);
            DrawAlbumSleeve(g, artX, artY, artSize);

            using var titleFont = new Font("Segoe UI", 14.0f, FontStyle.Bold);
            using var subFont = new Font("Segoe UI", 10.5f, FontStyle.Regular);
            using var cream = new SolidBrush(Color.FromArgb(245, 241, 232));
            using var cyan = new SolidBrush(Color.FromArgb(142, 222, 242));
            using var sf = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

            g.DrawString(m.Title, titleFont, cream, new RectangleF(pad, artY + artSize + 14, w - pad * 2, 26), sf);
            string sub = string.Join("  —  ", new[] { m.Artist, m.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (sub.Length > 0)
                g.DrawString(sub, subFont, cyan, new RectangleF(pad, artY + artSize + 42, w - pad * 2, 22), sf);

            DrawMiniPhosphorEq(g, artX, h - 30, artSize, 16, m.Playing);
        }

        // Bottom neon progress rail
        if (m.Length > 1)
        {
            float frac = (float)Math.Clamp(m.Position / m.Length, 0, 1);
            using var track = new SolidBrush(Color.FromArgb(35, 255, 255, 255));
            using var fill = new SolidBrush(Color.FromArgb(225, 112, 232, 252));
            g.FillRectangle(track, pad, h - 12, w - pad * 2, 3);
            g.FillRectangle(fill, pad, h - 12, (w - pad * 2) * frac, 3);
        }
    }

    private void DrawAlbumSleeve(Graphics g, int x, int y, int size)
    {
        using GraphicsPath round = Rounded(new RectangleF(x, y, size, size), 7f);
        GraphicsState saved = g.Save();
        g.SetClip(round);
        if (_art != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_art, x, y, size, size);
        }
        else
        {
            // Retro 1968 brushed vinyl sleeve fallback when folder.jpg / embedded art isn't present
            using var grad = new LinearGradientBrush(new Rectangle(x, y, size, size), Color.FromArgb(30, 56, 72), Color.FromArgb(18, 22, 28), 45f);
            g.FillRectangle(grad, x, y, size, size);
            float cx = x + size / 2f, cy = y + size / 2f, r = size * 0.36f;
            using (var disc = new SolidBrush(Color.FromArgb(22, 24, 28)))
                g.FillEllipse(disc, cx - r, cy - r, r * 2, r * 2);
            using (var groove = new Pen(Color.FromArgb(45, 210, 235, 245), 1f))
                for (float f = 0.45f; f <= 0.92f; f += 0.14f)
                    g.DrawEllipse(groove, cx - r * f, cy - r * f, r * 2 * f, r * 2 * f);
            float lr = r * 0.32f;
            using (var lbl = new SolidBrush(Color.FromArgb(215, 134, 62)))
                g.FillEllipse(lbl, cx - lr, cy - lr, lr * 2, lr * 2);
            using (var hole = new SolidBrush(Color.FromArgb(12, 14, 18)))
                g.FillEllipse(hole, cx - 5, cy - 5, 10, 10);
        }
        g.Restore(saved);
        using var rim = new Pen(Color.FromArgb(65, 255, 246, 230), 1.2f);
        g.DrawPath(rim, round);
    }

    private void DrawMiniPhosphorEq(Graphics g, int x, int baseY, int width, int maxH, bool playing)
    {
        const int bars = 18;
        float gap = 3f;
        float bw = Math.Max(2f, (width - (bars - 1) * gap) / bars);
        double t = _tickCounter * 0.14;
        for (int i = 0; i < bars; i++)
        {
            double lv = playing ? 0.18 + 0.82 * Math.Abs(Math.Sin(t + i * 0.62) * Math.Cos(t * 0.63 - i * 0.38)) : 0.10;
            float bh = Math.Max(2f, (float)(lv * maxH));
            Color c = i > 14 ? Color.FromArgb(190, 250, 188, 108) : Color.FromArgb(190, 114, 230, 252);
            using var br = new SolidBrush(c);
            g.FillRectangle(br, x + i * (bw + gap), baseY - bh, bw, bh);
        }
    }

    private void DrawLyricsColumn(Graphics g, RectangleF area, LyricsDocument doc, double pos, double length)
    {
        int activeIdx = 0;
        if (doc.Synced)
        {
            for (int i = 0; i < doc.Lines.Count; i++)
                if (pos >= doc.Lines[i].TimeSeconds) activeIdx = i;
        }
        else if (length > 1)
        {
            activeIdx = Math.Clamp((int)Math.Floor((pos / length) * doc.Lines.Count), 0, doc.Lines.Count - 1);
        }

        const float lineH = 38f;
        float targetY = activeIdx * lineH;
        _lyricScrollY += (targetY - _lyricScrollY) * 0.16f;

        GraphicsState saved = g.Save();
        g.SetClip(area);
        float centerY = area.Top + area.Height * 0.44f;

        using var curFont = new Font("Segoe UI", 12.2f, FontStyle.Bold);
        using var dimFont = new Font("Segoe UI", 10.8f, FontStyle.Regular);
        using var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        for (int i = 0; i < doc.Lines.Count; i++)
        {
            float y = centerY + (i * lineH - _lyricScrollY);
            if (y < area.Top - lineH || y > area.Bottom + lineH) continue;
            float dist = Math.Abs(y - centerY) / Math.Max(40f, area.Height * 0.52f);
            float fade = Math.Clamp(1f - dist * 0.85f, 0.08f, 1f);
            bool isCur = i == activeIdx;

            var rowRect = new RectangleF(area.Left, y - 16, area.Width, 32);
            if (isCur)
            {
                using var pill = new SolidBrush(Color.FromArgb(30, 110, 226, 250));
                using GraphicsPath rp = Rounded(new RectangleF(area.Left - 4, y - 15, area.Width + 4, 30), 5f);
                g.FillPath(pill, rp);
                using var fg = new SolidBrush(Color.FromArgb(245, 232, 251, 255));
                g.DrawString(doc.Lines[i].Text, curFont, fg, rowRect, sf);
            }
            else
            {
                int a = Math.Clamp((int)Math.Round((i < activeIdx ? 115 : 175) * fade), 18, 220);
                using var fg = new SolidBrush(Color.FromArgb(a, 224, 224, 218));
                g.DrawString(doc.Lines[i].Text, dimFont, fg, rowRect, sf);
            }
        }
        g.Restore(saved);
    }

    private void PaintTracker(Graphics g, int w, int h, TrackerSnapshot s)
    {
        _scopeHits.Clear();
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(12, 24, 34), Color.FromArgb(6, 10, 15), 90f))
            g.FillRectangle(bg, 0, 0, w, h);

        int pad = Math.Clamp(w / 32, 14, 26);

        // Top Header Strip
        using (var hdrBg = new SolidBrush(Color.FromArgb(24, 120, 224, 250)))
            g.FillRectangle(hdrBg, 0, 0, w, 46);
        using (var hdrLine = new Pen(Color.FromArgb(65, 120, 224, 250), 1f))
            g.DrawLine(hdrLine, 0, 46, w, 46);

        using var titleFont = new Font("Consolas", 11.5f, FontStyle.Bold);
        using var metaFont = new Font("Consolas", 9.0f, FontStyle.Bold);
        using var smallFont = new Font("Consolas", 8.4f, FontStyle.Regular);
        using var white = new SolidBrush(Color.FromArgb(238, 250, 255));
        using var cyan = new SolidBrush(Color.FromArgb(142, 232, 252));
        using var amber = new SolidBrush(Color.FromArgb(245, 192, 102));
        using var dim = new SolidBrush(Color.FromArgb(175, 200, 215, 225));
        using var sfL = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var sfR = new StringFormat { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        g.DrawString(s.Title, titleFont, white, new RectangleF(pad, 6, w * 0.56f, 20), sfL);
        string fmtText = $"{s.TrackerType} {s.NumChannels}CH  ·  A500 {(s.AmigaFilter ? "LPF ON" : "RAW")}";
        _amigaToggleHit = new RectangleF(pad, 25, 260, 18);
        g.DrawString(fmtText, smallFont, amber, _amigaToggleHit, sfL);

        string posText = $"ORD {s.Order:X2}/{s.NumOrders:X2}  PAT {s.Pattern:X2}  ROW {s.Row:X2}/{Math.Max(0, s.NumRows - 1):X2}";
        g.DrawString(posText, metaFont, cyan, new RectangleF(w * 0.45f, 7, w * 0.55f - pad, 18), sfR);
        string viewPill = _showGreetz ? "| PATTERN (L) |" : "| GREETZ (L) |";
        _viewToggleHit = new RectangleF(w - pad - 122, 24, 122, 19);
        g.DrawString($"BPM {s.Bpm:0}  SPD {s.Speed:00}  ", smallFont, dim, new RectangleF(w * 0.45f, 26, w * 0.55f - pad - 124, 18), sfR);
        g.DrawString(viewPill, smallFont, cyan, _viewToggleHit, sfR);

        // Per-Channel Clickable Oscilloscopes & VU Strip (up to 8 visible scopes)
        int shownCh = Math.Min(s.ChannelVu.Length, 8);
        int scTop = 56;
        int scH = Math.Clamp((int)(h * 0.17), 56, 84);
        int gap = 7;
        float colW = shownCh > 0 ? (w - pad * 2 - gap * (shownCh - 1)) / (float)shownCh : 0;
        Color[] palette =
        [
            Color.FromArgb(114, 232, 252), Color.FromArgb(144, 242, 181),
            Color.FromArgb(245, 194, 107), Color.FromArgb(255, 138, 168),
            Color.FromArgb(166, 190, 255), Color.FromArgb(124, 242, 224),
            Color.FromArgb(255, 168, 118), Color.FromArgb(212, 156, 255),
        ];

        for (int c = 0; c < shownCh; c++)
        {
            float cx = pad + c * (colW + gap);
            var rect = new RectangleF(cx, scTop, colW, scH);
            _scopeHits.Add((rect, c));
            bool muted = c < s.ChannelMuted.Length && s.ChannelMuted[c];
            float vu = muted ? 0f : Math.Clamp(s.ChannelVu[c], 0f, 1f);
            Color accent = muted ? Color.FromArgb(95, 110, 120) : palette[c % palette.Length];

            using (var cellBg = new SolidBrush(Color.FromArgb(195, 5, 10, 15)))
                g.FillRectangle(cellBg, rect);
            using (var rim = new Pen(Color.FromArgb(muted ? 45 : 75, accent), 1f))
                g.DrawRectangle(rim, rect.X, rect.Y, rect.Width, rect.Height);

            g.DrawString(muted ? $"CH{c + 1} MUTE" : $"CH{c + 1}", smallFont, muted ? dim : white, new RectangleF(cx + 5, scTop + 3, colW - 10, 14), sfL);

            // Live VU bar
            float vuMax = Math.Max(8f, colW - 44f);
            if (!muted)
            {
                using var vub = new SolidBrush(accent);
                g.FillRectangle(vub, cx + 38, scTop + 6, Math.Max(2f, vuMax * vu), 4f);
            }

            // Oscilloscope trace driven by real per-channel libopenmpt VU
            float midY = scTop + scH * 0.62f;
            float amp = vu * (scH * 0.30f);
            using var wavePen = new Pen(accent, 1.4f);
            PointF? prev = null;
            double phaseBase = _tickCounter * 0.42 * (1 + (c % 3) * 0.35);
            for (float x = 3; x < colW - 3; x += 3)
            {
                double ph = x * (0.12 + (c % 4) * 0.04) + phaseBase;
                double sample = s.AmigaFilter
                    ? Math.Sin(ph) * 0.72 + Math.Sin(ph * 2.0) * 0.28
                    : Math.Sign(Math.Sin(ph)) * 0.62 + Math.Sin(ph * 3.0) * 0.28;
                var pt = new PointF(cx + x, midY + (float)(sample * amp));
                if (prev.HasValue) g.DrawLine(wavePen, prev.Value, pt);
                prev = pt;
            }
        }

        // Lower Pane: Live Scrolling Pattern Grid OR Sample Greetz
        int bodyTop = scTop + scH + 12;
        int bodyH = Math.Max(80, h - bodyTop - 16);

        if (!_showGreetz)
        {
            PaintPatternGrid(g, new RectangleF(pad, bodyTop, w - pad * 2, bodyH), s);
        }
        else
        {
            PaintSampleGreetz(g, new RectangleF(pad, bodyTop, w - pad * 2, bodyH), s.SampleLines);
        }

        // Progress rail at bottom
        if (s.Length > 1)
        {
            float frac = (float)Math.Clamp(s.Position / s.Length, 0, 1);
            using var track = new SolidBrush(Color.FromArgb(35, 255, 255, 255));
            using var fill = new SolidBrush(Color.FromArgb(225, 112, 232, 252));
            g.FillRectangle(track, pad, h - 8, w - pad * 2, 3);
            g.FillRectangle(fill, pad, h - 8, (w - pad * 2) * frac, 3);
        }
    }

    private static void PaintPatternGrid(Graphics g, RectangleF area, TrackerSnapshot s)
    {
        const int totalSlots = 9;
        const int midSlot = 4;
        float rowH = area.Height / totalSlots;
        float actY = area.Top + midSlot * rowH;

        using (var hlBg = new SolidBrush(Color.FromArgb(44, 98, 224, 250)))
            g.FillRectangle(hlBg, area.Left - 4, actY, area.Width + 8, rowH);
        using (var hlRim = new Pen(Color.FromArgb(140, 116, 232, 252), 1f))
            g.DrawRectangle(hlRim, area.Left - 4, actY, area.Width + 8, rowH);

        using var curFont = new Font("Consolas", Math.Clamp(rowH * 0.44f, 8.5f, 12.5f), FontStyle.Bold);
        using var rowFont = new Font("Consolas", Math.Clamp(rowH * 0.41f, 8.2f, 11.8f), FontStyle.Regular);
        using var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None, FormatFlags = StringFormatFlags.NoWrap };

        var byRow = s.VisibleRows.ToDictionary(r => r.RowIndex, r => r.Cells);
        int cols = s.VisibleRows.FirstOrDefault()?.Cells.Length ?? Math.Min(s.NumChannels, 8);
        float colW = cols > 0 ? (area.Width - 36f) / cols : 0;

        for (int slot = 0; slot < totalSlots; slot++)
        {
            int r = s.Row + (slot - midSlot);
            if (!byRow.TryGetValue(r, out string[]? cells)) continue;
            float y = area.Top + slot * rowH;
            bool isCur = slot == midSlot;
            float dist = Math.Abs(slot - midSlot) / (float)midSlot;
            int alpha = isCur ? 255 : Math.Clamp((int)Math.Round((0.86f - dist * 0.52f) * 255f), 55, 225);

            using var idxBrush = new SolidBrush(isCur ? Color.FromArgb(245, 192, 102) : Color.FromArgb(alpha, 140, 178, 198));
            g.DrawString($"{r:X2}", isCur ? curFont : rowFont, idxBrush, new RectangleF(area.Left, y, 32, rowH), sf);

            for (int c = 0; c < cells.Length; c++)
            {
                string cell = cells[c];
                bool hasNote = cell.Length >= 3 && cell[0] != '.' && cell[0] != '-';
                bool muted = c < s.ChannelMuted.Length && s.ChannelMuted[c];
                Color col = muted
                    ? Color.FromArgb(Math.Min(alpha, 90), 120, 130, 140)
                    : isCur
                        ? (hasNote ? Color.White : Color.FromArgb(185, 200, 236, 248))
                        : hasNote
                            ? Color.FromArgb(alpha, 140, 232, 252)
                            : Color.FromArgb(Math.Max(45, alpha / 2), 145, 165, 178);
                using var br = new SolidBrush(col);
                g.DrawString(cell, isCur ? curFont : rowFont, br, new RectangleF(area.Left + 36 + c * colW, y, colW - 4, rowH), sf);
            }
        }
    }

    private static void PaintSampleGreetz(Graphics g, RectangleF area, string[] lines)
    {
        using (var bg = new SolidBrush(Color.FromArgb(180, 5, 10, 15)))
            g.FillRectangle(bg, area);
        using (var rim = new Pen(Color.FromArgb(55, 130, 215, 240), 1f))
            g.DrawRectangle(rim, area.X, area.Y, area.Width, area.Height);

        using var font = new Font("Consolas", 9.0f, FontStyle.Regular);
        using var cyan = new SolidBrush(Color.FromArgb(235, 158, 240, 255));
        using var cream = new SolidBrush(Color.FromArgb(215, 224, 226, 224));
        using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        float lineH = 18f;
        int maxRowsPerCol = Math.Max(4, (int)((area.Height - 16) / lineH));
        int cols = lines.Length > maxRowsPerCol ? 2 : 1;
        float colW = (area.Width - 24) / cols;

        for (int i = 0; i < Math.Min(lines.Length, maxRowsPerCol * cols); i++)
        {
            int col = i / maxRowsPerCol;
            int row = i % maxRowsPerCol;
            float x = area.Left + 10 + col * (colW + 8);
            float y = area.Top + 8 + row * lineH;
            bool highlight = !lines[i].StartsWith("0") && !lines[i].StartsWith("1") && !lines[i].StartsWith("2") && !lines[i].StartsWith("3");
            g.DrawString(lines[i], font, highlight ? cyan : cream, new RectangleF(x, y, colW - 4, lineH), sf);
        }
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _anim.Dispose();
            _lyricsCts?.Cancel();
            _lyricsCts?.Dispose();
            _art?.Dispose();
        }
        base.Dispose(disposing);
    }
}
