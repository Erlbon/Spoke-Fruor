// Click-through per-pixel-alpha CRT live captions overlay floating cleanly over libVLC video (windowed & fullscreen).
// Renders the trailing 1-2 wrapped lines in classic high-contrast TV subtitle typography inside a dark translucent glass pill.
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Fruor;

internal sealed class CaptionOverlay : LayeredFlyout
{
    private const int WsExTransparent = 0x00000020;

    private string _text = "";
    private string? _badge;
    private float _cornerRadius = 12f;

    public CaptionOverlay(Form owner) : base(owner) { }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExTransparent;
            return cp;
        }
    }

    public bool HasCaption => !string.IsNullOrWhiteSpace(_text);

    public void SetCaption(string? text, string? badge)
    {
        string clean = (text ?? "").Trim();
        if (clean == _text && badge == _badge) return;
        _text = clean;
        _badge = string.IsNullOrWhiteSpace(badge) ? null : badge.Trim();
        if (Visible) Redraw();
    }

    public void SyncBounds(Rectangle crtRectOnDesktop, float cornerRadius)
    {
        bool changed = Math.Abs(_cornerRadius - cornerRadius) > 0.5f || Bounds != crtRectOnDesktop;
        _cornerRadius = cornerRadius;
        if (crtRectOnDesktop.Width <= 0 || crtRectOnDesktop.Height <= 0) return;
        if (Bounds != crtRectOnDesktop) Bounds = crtRectOnDesktop;
        else if (changed && Visible) Redraw();
    }

    protected override void RenderSurface(Graphics g)
    {
        if (Width <= 0 || Height <= 0 || string.IsNullOrWhiteSpace(_text)) return;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using GraphicsPath? clip = _cornerRadius > 0.5f
            ? Rounded(new RectangleF(0, 0, Width, Height), _cornerRadius)
            : null;
        if (clip != null) g.SetClip(clip);

        // Scale typography smoothly with CRT height (readable on both compact desktop TV and 1440p/4K fullscreen)
        float fontSize = Math.Clamp(Height * 0.036f, 13.5f, 34f);
        float maxTextW = Math.Max(180f, Width * 0.80f);
        float padX = Math.Clamp(fontSize * 0.72f, 10f, 24f);
        float padY = Math.Clamp(fontSize * 0.38f, 6f, 14f);
        float bottomMargin = Math.Clamp(Height * 0.065f, 18f, 68f);

        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        List<string> lines = TailWrappedLines(g, font, _text, maxTextW, maxLines: 2);
        if (lines.Count == 0) return;

        string display = string.Join("\n", lines);
        using var sf = new StringFormat(StringFormatFlags.NoClip)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        SizeF measured = g.MeasureString(display, font, new SizeF(maxTextW + 8f, Height * 0.4f), sf);
        float badgeW = 0f;
        float badgeH = 0f;
        using var badgeFont = new Font("Segoe UI", Math.Max(9.5f, fontSize * 0.46f), FontStyle.Bold, GraphicsUnit.Pixel);
        if (_badge != null)
        {
            SizeF bs = g.MeasureString(_badge, badgeFont);
            badgeW = bs.Width + 10f;
            badgeH = bs.Height + 2f;
        }

        float boxW = Math.Min(Width - 24f, measured.Width + padX * 2f + (badgeW > 0 ? badgeW + 8f : 0f));
        float boxH = measured.Height + padY * 2f;
        float boxX = (Width - boxW) / 2f;
        float boxY = Math.Max(12f, Height - bottomMargin - boxH);
        var pill = new RectangleF(boxX, boxY, boxW, boxH);

        // Dark translucent CRT subtitle glass pill with subtle warm rim
        using (GraphicsPath pillPath = Rounded(pill, Math.Min(10f, boxH * 0.28f)))
        {
            using var bg = new SolidBrush(Color.FromArgb(196, 10, 12, 16));
            g.FillPath(bg, pillPath);
            using var border = new Pen(Color.FromArgb(60, 210, 224, 238), 1f);
            g.DrawPath(border, pillPath);
        }

        float textLeft = boxX + padX;
        if (_badge != null)
        {
            float bx = boxX + padX * 0.7f;
            float by = boxY + (boxH - badgeH) / 2f;
            var bRect = new RectangleF(bx, by, badgeW, badgeH);
            using GraphicsPath bp = Rounded(bRect, 4f);
            using var bFill = new SolidBrush(Color.FromArgb(52, 82, 214, 240));
            using var bBorder = new Pen(Color.FromArgb(130, 118, 224, 245), 1f);
            using var bText = new SolidBrush(Color.FromArgb(240, 166, 238, 255));
            using var bSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.FillPath(bFill, bp);
            g.DrawPath(bBorder, bp);
            g.DrawString(_badge, badgeFont, bText, bRect, bSf);
            textLeft = bRect.Right + 8f;
        }

        var textRect = new RectangleF(textLeft, boxY + padY * 0.85f, Math.Max(40f, pill.Right - padX - textLeft), boxH - padY * 1.7f);
        var shadowRect = new RectangleF(textRect.X + 1.5f, textRect.Y + 1.5f, textRect.Width, textRect.Height);

        using var shadow = new SolidBrush(Color.FromArgb(215, 0, 0, 0));
        using var fg = new SolidBrush(Color.FromArgb(250, 250, 248, 242));
        g.DrawString(display, font, shadow, shadowRect, sf);
        g.DrawString(display, font, fg, textRect, sf);
    }

    private static List<string> TailWrappedLines(Graphics g, Font font, string text, float maxWidth, int maxLines)
    {
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        string current = "";
        foreach (string w in words)
        {
            string candidate = current.Length == 0 ? w : $"{current} {w}";
            if (current.Length > 0 && g.MeasureString(candidate, font).Width > maxWidth)
            {
                lines.Add(current);
                current = w;
            }
            else
            {
                current = candidate;
            }
        }
        if (current.Length > 0) lines.Add(current);
        if (lines.Count > maxLines)
            lines = lines.GetRange(lines.Count - maxLines, maxLines);
        return lines;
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
}
