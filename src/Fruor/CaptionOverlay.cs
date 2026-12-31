// Click-through WPF CRT live captions overlay floating cleanly over libVLC video (windowed & fullscreen).
// Renders the trailing 1-2 wrapped lines in crisp TV subtitle typography inside a dark translucent glass pill.
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Fruor;

internal sealed class CaptionOverlay(Window owner) : CrtOverlayWindow(owner, clickThrough: true)
{
    private static readonly Typeface CaptionType = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface BadgeType = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush PillBg = BrushOf(196, 10, 12, 16);
    private static readonly Pen PillBorder = PenOf(64, 210, 224, 238, 1.0);
    private static readonly Brush BadgeFill = BrushOf(52, 82, 214, 240);
    private static readonly Pen BadgeBorder = PenOf(130, 118, 224, 245, 1.0);
    private static readonly Brush BadgeFg = BrushOf(240, 166, 238, 255);
    private static readonly Brush TextShadow = BrushOf(215, 0, 0, 0);
    private static readonly Brush TextFg = BrushOf(250, 250, 248, 242);

    private string _text = "";
    private string? _badge;
    private double _cornerRadius = 12;

    public bool HasCaption => !string.IsNullOrWhiteSpace(_text);

    public void SetCaption(string? text, string? badge)
    {
        string clean = (text ?? "").Trim();
        string? b = string.IsNullOrWhiteSpace(badge) ? null : badge.Trim();
        if (clean == _text && b == _badge) return;
        _text = clean;
        _badge = b;
        if (IsVisible) Redraw();
    }

    public void SyncBounds(Rect crtDipRect, double cornerRadius)
    {
        bool changed = Math.Abs(_cornerRadius - cornerRadius) > 0.25;
        _cornerRadius = cornerRadius;
        SyncRect(crtDipRect);
        if (changed && IsVisible) Redraw();
    }

    protected override void RenderSurface(DrawingContext dc, double width, double height)
    {
        if (string.IsNullOrWhiteSpace(_text)) return;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_cornerRadius > 0.5)
            dc.PushClip(RoundedRect(new Rect(0, 0, width, height), _cornerRadius));

        double fontSize = Math.Clamp(height * 0.036, 13.5, 34.0);
        double maxTextW = Math.Max(180, width * 0.80);
        double padX = Math.Clamp(fontSize * 0.72, 10, 24);
        double padY = Math.Clamp(fontSize * 0.38, 6, 14);
        double bottomMargin = Math.Clamp(height * 0.065, 18, 68);

        List<string> lines = TailWrappedLines(_text, fontSize, maxTextW, dpi, maxLines: 2);
        if (lines.Count > 0)
        {
            string display = string.Join("\n", lines);
            var ftFg = new FormattedText(display, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, CaptionType, fontSize, TextFg, dpi)
            {
                TextAlignment = TextAlignment.Center,
                MaxTextWidth = maxTextW,
            };
            var ftShadow = new FormattedText(display, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, CaptionType, fontSize, TextShadow, dpi)
            {
                TextAlignment = TextAlignment.Center,
                MaxTextWidth = maxTextW,
            };

            FormattedText? badgeFt = null;
            double badgeW = 0, badgeH = 0;
            if (_badge != null)
            {
                badgeFt = new FormattedText(_badge, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, BadgeType, Math.Max(9.5, fontSize * 0.46), BadgeFg, dpi);
                badgeW = badgeFt.Width + 10;
                badgeH = badgeFt.Height + 4;
            }

            double contentW = Math.Min(maxTextW, ftFg.WidthIncludingTrailingWhitespace);
            double boxW = Math.Min(width - 24, contentW + padX * 2 + (badgeW > 0 ? badgeW + 10 : 0));
            double boxH = ftFg.Height + padY * 2;
            double boxX = (width - boxW) / 2.0;
            double boxY = Math.Max(12, height - bottomMargin - boxH);
            var pill = new Rect(boxX, boxY, boxW, boxH);

            dc.DrawGeometry(PillBg, PillBorder, RoundedRect(pill, Math.Min(10, boxH * 0.28)));

            double textAreaLeft = boxX + padX;
            if (badgeFt != null)
            {
                var bRect = new Rect(boxX + padX * 0.7, boxY + (boxH - badgeH) / 2.0, badgeW, badgeH);
                dc.DrawGeometry(BadgeFill, BadgeBorder, RoundedRect(bRect, 4));
                dc.DrawText(badgeFt, new Point(bRect.Left + (badgeW - badgeFt.Width) / 2.0, bRect.Top + (badgeH - badgeFt.Height) / 2.0));
                textAreaLeft = bRect.Right + 10;
            }

            double textAreaW = Math.Max(40, pill.Right - padX - textAreaLeft);
            ftFg.MaxTextWidth = textAreaW;
            ftShadow.MaxTextWidth = textAreaW;
            double ty = boxY + (boxH - ftFg.Height) / 2.0;
            dc.DrawText(ftShadow, new Point(textAreaLeft + 1.5, ty + 1.5));
            dc.DrawText(ftFg, new Point(textAreaLeft, ty));
        }

        if (_cornerRadius > 0.5) dc.Pop();
    }

    private static List<string> TailWrappedLines(string text, double fontSize, double maxWidth, double dpi, int maxLines)
    {
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        string current = "";
        foreach (string w in words)
        {
            string candidate = current.Length == 0 ? w : $"{current} {w}";
            var probe = new FormattedText(candidate, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, CaptionType, fontSize, Brushes.White, dpi);
            if (current.Length > 0 && probe.Width > maxWidth)
            {
                lines.Add(current);
                current = w;
            }
            else current = candidate;
        }
        if (current.Length > 0) lines.Add(current);
        if (lines.Count > maxLines) lines = lines.GetRange(lines.Count - maxLines, maxLines);
        return lines;
    }
}
