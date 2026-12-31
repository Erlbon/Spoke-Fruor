// Pure WPF 1968 CRT stage rendered inside VideoWindow's curved screen whenever audio or a tracker module plays:
// 1. Music Mode: folder.jpg / embedded / HTTP server album art + live synced scrolling lyrics + phosphor EQ bars.
// 2. Demoscene Tracker Mode (libopenmpt): live ORD/PAT/ROW/BPM/SPD header, clickable per-channel scopes (Left-click
//    mute, Right-click solo), live scrolling pattern grid, Amiga 500 LPF badge, and Sample Greetz / Song Message toggle.
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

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

internal sealed class CrtStagePanel : FrameworkElement
{
    private readonly DispatcherTimer _anim = new() { Interval = TimeSpan.FromMilliseconds(24) };
    private readonly List<(Rect Rect, int Channel)> _scopeHits = new();
    private Rect _viewToggleHit;
    private Rect _amigaToggleHit;

    private MusicStageState? _music;
    private TrackerSnapshot? _tracker;
    private BitmapImage? _art;
    private string? _artKey;
    private LyricsDocument? _lyrics;
    private string? _lyricsKey;
    private CancellationTokenSource? _lyricsCts;

    private bool _showLyrics = true;
    private bool _showGreetz;
    private double _lyricScrollY;
    private long _tickCounter;

    public event Action<int>? ChannelMuteClicked;
    public event Action<int>? ChannelSoloClicked;
    public event Action? AmigaFilterClicked;

    public CrtStagePanel()
    {
        _anim.Tick += (_, _) =>
        {
            _tickCounter++;
            if (Visibility == Visibility.Visible && (_music != null || _tracker != null))
                InvalidateVisual();
        };
        _anim.Start();
    }

    public bool HasContent => _music != null || _tracker != null;

    public bool ToggleSecondaryView()
    {
        if (_tracker != null) { _showGreetz = !_showGreetz; InvalidateVisual(); return _showGreetz; }
        _showLyrics = !_showLyrics;
        InvalidateVisual();
        return _showLyrics;
    }

    public void SetTracker(TrackerSnapshot? snap)
    {
        _tracker = snap;
        if (snap != null) _music = null;
        if (Visibility == Visibility.Visible) InvalidateVisual();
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
            _art = null;
            string src = state.Source;
            string? artUrl = state.ArtworkUrl;
            _ = Task.Run(() =>
            {
                BitmapImage? loaded = MusicMetadata.LoadAlbumArt(src, artUrl);
                Dispatcher.BeginInvoke(() =>
                {
                    if (string.Equals(_artKey, artKey, StringComparison.Ordinal))
                    {
                        _art = loaded;
                        InvalidateVisual();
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
                if (token.IsCancellationRequested) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (string.Equals(_lyricsKey, lyrKey, StringComparison.Ordinal))
                    {
                        _lyrics = doc;
                        InvalidateVisual();
                    }
                });
            }, token);
        }
        if (Visibility == Visibility.Visible) InvalidateVisual();
    }

    public void StopTimer()
    {
        _anim.Stop();
        _lyricsCts?.Cancel();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Point p = e.GetPosition(this);
        if (_viewToggleHit.Contains(p) && e.ChangedButton == MouseButton.Left)
        {
            ToggleSecondaryView();
            e.Handled = true;
            return;
        }
        if (_tracker != null && _amigaToggleHit.Contains(p) && e.ChangedButton == MouseButton.Left)
        {
            AmigaFilterClicked?.Invoke();
            e.Handled = true;
            return;
        }
        if (_tracker != null)
        {
            foreach (var (rect, ch) in _scopeHits)
            {
                if (!rect.Contains(p)) continue;
                if (e.ChangedButton == MouseButton.Left) ChannelMuteClicked?.Invoke(ch);
                else if (e.ChangedButton == MouseButton.Right) ChannelSoloClicked?.Invoke(ch);
                e.Handled = true;
                return;
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        bool hit = _viewToggleHit.Contains(p) || (_tracker != null && (_amigaToggleHit.Contains(p) || _scopeHits.Any(s => s.Rect.Contains(p))));
        Cursor = hit ? Cursors.Hand : Cursors.Arrow;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 8 || h <= 8) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        _scopeHits.Clear();
        _viewToggleHit = Rect.Empty;
        _amigaToggleHit = Rect.Empty;

        var bgGrad = new LinearGradientBrush(Color.FromRgb(11, 15, 20), Color.FromRgb(6, 9, 13), 90);
        dc.DrawRectangle(bgGrad, null, new Rect(0, 0, w, h));

        if (_tracker != null) RenderTracker(dc, w, h, _tracker, dpi);
        else if (_music != null) RenderMusic(dc, w, h, _music, dpi);

        // Subtle CRT phosphor scanlines
        Brush scan = FlyoutChrome.B(22, 0, 0, 0);
        for (double y = 0; y < h; y += 3) dc.DrawRectangle(scan, null, new Rect(0, y, w, 1));
    }

    private void RenderMusic(DrawingContext dc, double w, double h, MusicStageState m, double dpi)
    {
        double pad = Math.Clamp(w * 0.04, 16, 40);
        bool split = _showLyrics && _lyrics is { Lines.Count: > 0 } && w >= 540;

        // Top-right toggle pill
        string toggleLabel = _showLyrics ? "LYRICS (L)" : "ART ONLY (L)";
        _viewToggleHit = DrawBadge(dc, w - pad - 92, pad * 0.6, 92, 22, toggleLabel, _showLyrics, dpi);

        double artAreaW = split ? Math.Min(w * 0.42, 340) : w - pad * 2;
        double artSize = Math.Clamp(Math.Min(artAreaW - 20, h - pad * 2 - 96), 110, 310);
        double artX = split ? pad + (artAreaW - artSize) / 2.0 : (w - artSize) / 2.0;
        double artY = pad + 26;
        var artRect = new Rect(artX, artY, artSize, artSize);

        // Album sleeve or vinyl fallback
        dc.DrawRectangle(FlyoutChrome.B(255, 16, 22, 28), FlyoutChrome.P(140, 88, 175, 205, 1.5), artRect);
        if (_art != null)
        {
            dc.DrawImage(_art, artRect);
        }
        else
        {
            var c = new Point(artX + artSize / 2.0, artY + artSize / 2.0);
            double r = artSize * 0.38;
            dc.DrawEllipse(FlyoutChrome.B(255, 14, 16, 20), FlyoutChrome.P(130, 88, 175, 205, 1.5), c, r, r);
            dc.DrawEllipse(FlyoutChrome.B(255, 214, 142, 54), null, c, r * 0.34, r * 0.34);
            dc.DrawEllipse(FlyoutChrome.B(255, 10, 12, 16), null, c, r * 0.08, r * 0.08);
        }

        double infoX = split ? pad : pad;
        double infoW = split ? artAreaW : w - pad * 2;
        var ftTitle = new FormattedText(m.Title ?? "Music", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiBold, 17,
            FlyoutChrome.B(250, 245, 241, 232), dpi) { MaxTextWidth = infoW, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        dc.DrawText(ftTitle, new Point(infoX, artY + artSize + 14));

        string sub = string.Join("  —  ", new[] { m.Artist, m.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (sub.Length > 0)
        {
            var ftSub = new FormattedText(sub, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiReg, 12.5,
                FlyoutChrome.B(235, 142, 222, 242), dpi) { MaxTextWidth = infoW, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
            dc.DrawText(ftSub, new Point(infoX, artY + artSize + 38));
        }

        // Animated phosphor mini-EQ
        DrawMiniEq(dc, artX, Math.Min(h - 30, artY + artSize + 66), artSize, 16, m.Playing);

        if (split && _lyrics != null)
        {
            double lx = pad + artAreaW + 24;
            double lw = Math.Max(140, w - lx - pad);
            var lyrBox = new Rect(lx, pad + 32, lw, Math.Max(80, h - pad * 2 - 42));
            RenderLyrics(dc, lyrBox, _lyrics, m.Position, m.Length, dpi);
        }
    }

    private void RenderLyrics(DrawingContext dc, Rect box, LyricsDocument doc, double posSec, double lenSec, double dpi)
    {
        int activeIdx = 0;
        if (doc.Synced)
        {
            for (int i = 0; i < doc.Lines.Count; i++)
                if (doc.Lines[i].TimeSeconds <= posSec + 0.15) activeIdx = i;
        }
        else if (lenSec > 1)
        {
            activeIdx = Math.Clamp((int)(posSec / lenSec * doc.Lines.Count), 0, doc.Lines.Count - 1);
        }

        const double lineH = 30;
        double targetY = activeIdx * lineH;
        _lyricScrollY += (targetY - _lyricScrollY) * 0.18;

        dc.PushClip(new RectangleGeometry(box));
        double centerY = box.Top + box.Height * 0.44;
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            double y = centerY + i * lineH - _lyricScrollY;
            if (y < box.Top - lineH || y > box.Bottom + lineH) continue;
            bool isActive = i == activeIdx;
            double dist = Math.Abs(i - activeIdx);
            byte alpha = isActive ? (byte)255 : (byte)Math.Clamp(185 - dist * 28, 45, 175);
            Brush br = isActive ? FlyoutChrome.B(255, 255, 214, 118) : FlyoutChrome.B(alpha, 198, 224, 236);
            var ft = new FormattedText(doc.Lines[i].Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                isActive ? FlyoutChrome.UiBold : FlyoutChrome.UiReg, isActive ? 15.5 : 13, br, dpi)
            {
                MaxTextWidth = box.Width,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(ft, new Point(box.Left, y));
        }
        dc.Pop();

        var srcFt = new FormattedText(doc.SourceLabel, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.MonoReg, 9.5,
            FlyoutChrome.B(130, 140, 185, 200), dpi);
        dc.DrawText(srcFt, new Point(box.Right - srcFt.Width, box.Bottom - 12));
    }

    private void RenderTracker(DrawingContext dc, double w, double h, TrackerSnapshot t, double dpi)
    {
        double pad = Math.Clamp(w * 0.024, 12, 24);
        double y = pad;

        // Header line: title + format + ORD/PAT/ROW/BPM/SPD + buttons
        string title = $"{t.Title}  [{t.TrackerType}]  ORD {t.Order:00}/{t.NumOrders:00}  PAT {t.Pattern:00}  ROW {t.Row:00}  BPM {t.Bpm:0}  SPD {t.Speed}";
        var ftHdr = new FormattedText(title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.MonoBold, 11.5,
            FlyoutChrome.B(250, 142, 232, 250), dpi) { MaxTextWidth = Math.Max(80, w - pad * 2 - 220), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(ftHdr, new Point(pad, y + 3));

        _amigaToggleHit = DrawBadge(dc, w - pad - 208, y, 102, 22, t.AmigaFilter ? "AMIGA LPF: ON" : "AMIGA LPF", t.AmigaFilter, dpi);
        _viewToggleHit = DrawBadge(dc, w - pad - 98, y, 98, 22, _showGreetz ? "PATTERN (L)" : "GREETZ (L)", _showGreetz, dpi);
        y += 30;

        // Clickable per-channel oscilloscopes (up to 16 shown cleanly in 1 or 2 rows)
        int chCount = Math.Min(t.NumChannels, 16);
        if (chCount > 0)
        {
            int cols = chCount <= 8 ? chCount : (chCount + 1) / 2;
            int rows = chCount <= 8 ? 1 : 2;
            double scopeH = rows == 1 ? 46 : 34;
            double gap = 4;
            double cellW = Math.Max(28, (w - pad * 2 - gap * (cols - 1)) / cols);

            for (int ch = 0; ch < chCount; ch++)
            {
                int r = ch / cols, c = ch % cols;
                var rect = new Rect(pad + c * (cellW + gap), y + r * (scopeH + gap), cellW, scopeH);
                _scopeHits.Add((rect, ch));
                bool muted = ch < t.ChannelMuted.Length && t.ChannelMuted[ch];
                float vu = ch < t.ChannelVu.Length ? t.ChannelVu[ch] : 0f;

                dc.DrawRectangle(muted ? FlyoutChrome.B(180, 26, 16, 18) : FlyoutChrome.B(220, 12, 20, 26),
                    muted ? FlyoutChrome.P(140, 220, 82, 72, 1.0) : FlyoutChrome.P(120, 68, 178, 204, 1.0), rect);

                var chFt = new FormattedText($"CH{ch + 1:00}{(muted ? " M" : "")}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    FlyoutChrome.MonoBold, 8.5, muted ? FlyoutChrome.B(220, 240, 110, 96) : FlyoutChrome.B(210, 140, 222, 240), dpi);
                dc.DrawText(chFt, new Point(rect.Left + 4, rect.Top + 2));

                if (!muted)
                {
                    double midY = rect.Top + rect.Height * 0.62;
                    double amp = Math.Clamp(vu, 0.05, 1.0) * (rect.Height * 0.30);
                    var geo = new StreamGeometry();
                    using (StreamGeometryContext ctx = geo.Open())
                    {
                        int pts = 18;
                        for (int k = 0; k <= pts; k++)
                        {
                            double px = rect.Left + 3 + (rect.Width - 6) * k / pts;
                            double phase = (_tickCounter * 0.35 + ch * 1.3 + k * 0.72);
                            double py = midY + Math.Sin(phase) * amp * Math.Sin(Math.PI * k / pts);
                            if (k == 0) ctx.BeginFigure(new Point(px, py), false, false);
                            else ctx.LineTo(new Point(px, py), true, false);
                        }
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, FlyoutChrome.P(240, 112, 238, 255, 1.3), geo);
                }
            }
            y += rows * (scopeH + gap) + 6;
        }

        // Bottom body: either Sample Greetz / Song Message OR live scrolling Pattern Grid
        var body = new Rect(pad, y, Math.Max(40, w - pad * 2), Math.Max(40, h - y - pad));
        dc.DrawRectangle(FlyoutChrome.B(220, 8, 12, 16), FlyoutChrome.P(100, 72, 155, 180, 1.0), body);
        dc.PushClip(new RectangleGeometry(body));

        if (_showGreetz)
        {
            double gy = body.Top + 8;
            int colW = 240;
            int numCols = Math.Max(1, (int)((body.Width - 16) / colW));
            for (int i = 0; i < t.SampleLines.Length; i++)
            {
                string s = t.SampleLines[i];
                if (string.IsNullOrWhiteSpace(s)) continue;
                int col = i % numCols;
                int row = i / numCols;
                double sy = gy + row * 15;
                if (sy > body.Bottom) break;
                var sFt = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.MonoReg, 10.5,
                    FlyoutChrome.B(215, 162, 224, 240), dpi) { MaxTextWidth = colW - 8, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(sFt, new Point(body.Left + 8 + col * colW, sy));
            }
        }
        else if (t.VisibleRows.Length > 0)
        {
            double rowH = 16;
            int centerRow = t.VisibleRows.Length / 2;
            double startY = body.Top + (body.Height - t.VisibleRows.Length * rowH) / 2.0;
            for (int r = 0; r < t.VisibleRows.Length; r++)
            {
                double ry = startY + r * rowH;
                if (ry < body.Top - rowH || ry > body.Bottom) continue;
                TrackerRowView rv = t.VisibleRows[r];
                bool isCurrent = rv.RowIndex == t.Row || r == centerRow;
                if (isCurrent)
                    dc.DrawRectangle(FlyoutChrome.B(65, 92, 214, 244), null, new Rect(body.Left + 1, ry, body.Width - 2, rowH));
                string rowLine = $"{rv.RowIndex:00} | {string.Join(" | ", rv.Cells)}";
                var rowFt = new FormattedText(rowLine, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    isCurrent ? FlyoutChrome.MonoBold : FlyoutChrome.MonoReg, 11,
                    isCurrent ? FlyoutChrome.B(255, 255, 224, 126) : FlyoutChrome.B(185, 138, 210, 228), dpi)
                {
                    MaxTextWidth = body.Width - 12,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.None,
                };
                dc.DrawText(rowFt, new Point(body.Left + 6, ry + 1));
            }
        }
        dc.Pop();
    }

    private void DrawMiniEq(DrawingContext dc, double x, double y, double w, double h, bool playing)
    {
        const int bars = 18;
        double gap = 3;
        double bw = Math.Max(3, (w - gap * (bars - 1)) / bars);
        for (int i = 0; i < bars; i++)
        {
            double lvl = playing ? 0.18 + 0.78 * Math.Abs(Math.Sin(_tickCounter * 0.17 + i * 0.62) * Math.Cos(_tickCounter * 0.09 + i * 0.27)) : 0.08;
            double bh = Math.Max(2, h * lvl);
            Brush col = lvl > 0.72 ? FlyoutChrome.B(230, 255, 196, 86) : FlyoutChrome.B(215, 92, 220, 245);
            dc.DrawRectangle(col, null, new Rect(x + i * (bw + gap), y + h - bh, bw, bh));
        }
    }

    private static Rect DrawBadge(DrawingContext dc, double x, double y, double w, double h, string text, bool active, double dpi)
    {
        var r = new Rect(x, y, w, h);
        dc.DrawRectangle(active ? FlyoutChrome.B(75, 42, 138, 168) : FlyoutChrome.B(130, 18, 26, 34),
            active ? FlyoutChrome.P(210, 112, 232, 252, 1.0) : FlyoutChrome.P(110, 120, 148, 164, 1.0), r);
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FlyoutChrome.UiBold, 9.5,
            active ? FlyoutChrome.B(255, 220, 252, 255) : FlyoutChrome.B(210, 198, 212, 220), dpi);
        dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2.0, r.Top + (r.Height - ft.Height) / 2.0));
        return r;
    }
}
