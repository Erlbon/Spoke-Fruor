// Retro 5x7 round-dot raster display rendered through the walnut TV cabinet's perforated speaker grille.
using System.Drawing.Drawing2D;

namespace Fruor;

internal static class DotMatrix
{
    private static readonly Dictionary<char, byte[]> Font = new()
    {
        [' '] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        ['0'] = [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        ['1'] = [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['2'] = [0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F],
        ['3'] = [0x1F, 0x02, 0x04, 0x06, 0x01, 0x11, 0x0E],
        ['4'] = [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        ['5'] = [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        ['6'] = [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        ['7'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        ['8'] = [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        ['9'] = [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        ['A'] = [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['B'] = [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
        ['C'] = [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
        ['D'] = [0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C],
        ['E'] = [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
        ['F'] = [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
        ['G'] = [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F],
        ['H'] = [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['I'] = [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['J'] = [0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C],
        ['K'] = [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
        ['L'] = [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
        ['M'] = [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
        ['N'] = [0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11],
        ['O'] = [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        ['P'] = [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
        ['Q'] = [0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D],
        ['R'] = [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
        ['S'] = [0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E],
        ['T'] = [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        ['U'] = [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        ['V'] = [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
        ['W'] = [0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11],
        ['X'] = [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        ['Y'] = [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
        ['Z'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        ['Æ'] = [0x0F, 0x14, 0x14, 0x1F, 0x14, 0x14, 0x17],
        ['Ø'] = [0x0F, 0x13, 0x15, 0x15, 0x15, 0x19, 0x1E],
        ['Å'] = [0x04, 0x0E, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['>'] = [0x10, 0x08, 0x04, 0x02, 0x04, 0x08, 0x10],
        ['-'] = [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
        ['.'] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C],
        ['/'] = [0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10],
        [':'] = [0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00],
        ['+'] = [0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00],
        ['&'] = [0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D],
        ['^'] = [0x04, 0x0A, 0x11, 0x00, 0x00, 0x00, 0x00],
        ['v'] = [0x00, 0x00, 0x00, 0x00, 0x11, 0x0A, 0x04],
    };

    public const int VisibleRows = 8;
    public const int CharsPerRow = 11;

    /// <summary>Draws a round-dot raster channel listing inside the perforated speaker grille: either glowing phosphor
    /// LED dots over smoked glass, or vintage 1968 black perforation dots directly on the brushed-silver grille.</summary>
    public static void Draw(Graphics g, RectangleF area, IReadOnlyList<string> channels, int activeIndex,
        int scrollTop, int hoveredRow, bool emphasized, bool glowing)
    {
        if (channels.Count == 0 || area.Width < 30 || area.Height < 50) return;

        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (glowing)
        {
            // Smoked recessed backing behind the speaker perforations so glowing phosphor dots pop crisply
            int backAlpha = emphasized ? 198 : 162;
            using var back = new SolidBrush(Color.FromArgb(backAlpha, 10, 14, 18));
            using var rim = new Pen(Color.FromArgb(emphasized ? 140 : 80, 92, 180, 210), 1f);
            g.FillRectangle(back, area);
            g.DrawRectangle(rim, area.X, area.Y, area.Width, area.Height);
        }
        else
        {
            // Subtle brushed-silver matte wash that preserves the bright metal grille while quieting busy holes under text
            int washAlpha = emphasized ? 148 : 126;
            using var wash = new SolidBrush(Color.FromArgb(washAlpha, 222, 221, 216));
            g.FillRectangle(wash, area);
        }

        // Virtual dot matrix: 66 cols (11 chars * 6) x 92 rows (header + divider + 8 channel rows * 9 + footer)
        const int cols = CharsPerRow * 6;
        const int totalRows = 92;
        float padX = area.Width * 0.045f;
        float padY = area.Height * 0.032f;
        float pitchX = (area.Width - padX * 2) / cols;
        float pitchY = (area.Height - padY * 2) / totalRows;
        float pitch = Math.Min(pitchX, pitchY);
        float originX = area.X + (area.Width - pitch * cols) / 2f;
        float originY = area.Y + (area.Height - pitch * totalRows) / 2f;
        float dotR = Math.Max(0.70f, pitch * (glowing ? 0.37f : 0.41f));
        float glowR = dotR * 1.95f;

        using var dimDot = new SolidBrush(Color.FromArgb(46, 36, 62, 74));
        using var headerCore = new SolidBrush(glowing
            ? Color.FromArgb(emphasized ? 225 : 185, 98, 224, 248)
            : Color.FromArgb(235, 26, 28, 30));
        using var headerGlow = new SolidBrush(Color.FromArgb(emphasized ? 55 : 34, 60, 200, 240));
        using var dividerCore = new SolidBrush(glowing
            ? Color.FromArgb(emphasized ? 200 : 165, 98, 224, 248)
            : Color.FromArgb(200, 58, 61, 64));
        using var activeCore = new SolidBrush(glowing
            ? Color.FromArgb(255, 255, 196, 84)
            : Color.FromArgb(245, 184, 29, 24));
        using var activeGlow = new SolidBrush(Color.FromArgb(88, 255, 140, 28));
        using var hoverCore = new SolidBrush(glowing
            ? Color.FromArgb(255, 226, 252, 255)
            : Color.FromArgb(255, 5, 6, 7));
        using var hoverGlow = new SolidBrush(Color.FromArgb(75, 110, 232, 255));
        using var normalCore = new SolidBrush(glowing
            ? Color.FromArgb(emphasized ? 215 : 175, 86, 214, 242)
            : Color.FromArgb(235, 24, 26, 28));
        using var normalGlow = new SolidBrush(Color.FromArgb(emphasized ? 48 : 30, 45, 185, 225));

        void PlotDot(int col, int row, Brush core, Brush? glow)
        {
            float cx = originX + (col + 0.5f) * pitch;
            float cy = originY + (row + 0.5f) * pitch;
            if (glowing && glow != null)
                g.FillEllipse(glow, cx - glowR, cy - glowR, glowR * 2, glowR * 2);
            g.FillEllipse(core, cx - dotR, cy - dotR, dotR * 2, dotR * 2);
        }

        void DrawText(string text, int startRow, Brush core, Brush? glow)
        {
            int len = Math.Min(CharsPerRow, text.Length);
            for (int i = 0; i < len; i++)
            {
                char ch = Normalize(text[i]);
                if (!Font.TryGetValue(ch, out byte[]? glyph)) glyph = Font[' '];
                int baseCol = i * 6;
                for (int r = 0; r < 7; r++)
                {
                    byte bits = glyph[r];
                    for (int c = 0; c < 5; c++)
                        if ((bits & (1 << (4 - c))) != 0)
                            PlotDot(baseCol + c, startRow + r, core, glow);
                }
            }
        }

        if (glowing)
        {
            // Subtle perforated grid dots across the dark smoked matrix
            for (int r = 0; r < totalRows; r += 2)
                for (int c = 0; c < cols; c += 2)
                    g.FillEllipse(dimDot, originX + (c + 0.5f) * pitch - dotR * 0.7f, originY + (r + 0.5f) * pitch - dotR * 0.7f, dotR * 1.4f, dotR * 1.4f);
        }

        // Header line: CH 01/88
        string hdr = $"CH {Math.Clamp(activeIndex + 1, 1, channels.Count):00}/{channels.Count:00}";
        if (hdr.Length > CharsPerRow) hdr = $"{activeIndex + 1}/{channels.Count}";
        DrawText(hdr, 1, headerCore, headerGlow);

        // Dotted separator line
        for (int c = 0; c < cols; c += 2)
            PlotDot(c, 10, dividerCore, headerGlow);

        // 8 scrollable channel rows
        int shown = Math.Min(VisibleRows, channels.Count - scrollTop);
        for (int row = 0; row < shown; row++)
        {
            int idx = scrollTop + row;
            int dotRow = 13 + row * 9;
            bool isActive = idx == activeIndex;
            bool isHover = row == hoveredRow;

            if (isHover)
            {
                float y0 = originY + (dotRow - 1) * pitch;
                using var hi = new SolidBrush(glowing ? Color.FromArgb(46, 110, 232, 255) : Color.FromArgb(30, 20, 24, 28));
                g.FillRectangle(hi, area.X + 2, y0, area.Width - 4, 9 * pitch);
            }

            string prefix = isActive ? ">" : " ";
            string num = (idx + 1).ToString("00");
            string line = $"{prefix}{num} {channels[idx]}";
            DrawText(line, dotRow, isActive ? activeCore : isHover ? hoverCore : normalCore,
                isActive ? activeGlow : isHover ? hoverGlow : normalGlow);
        }

        // Subtle scroll chevrons at bottom when list overflows
        if (scrollTop > 0) DrawText("    ^", 85, headerCore, headerGlow);
        if (scrollTop + VisibleRows < channels.Count) DrawText("      v", 85, headerCore, headerGlow);
    }

    /// <summary>Maps a client Y position inside the grille area to a visible channel row (0..VisibleRows-1), or -1.</summary>
    public static int HitRow(RectangleF area, float y, int shownCount)
    {
        if (shownCount <= 0 || area.Height <= 0) return -1;
        const int cols = CharsPerRow * 6, totalRows = 92;
        float padX = area.Width * 0.045f, padY = area.Height * 0.032f;
        float pitch = Math.Min((area.Width - padX * 2) / cols, (area.Height - padY * 2) / totalRows);
        float originY = area.Y + (area.Height - pitch * totalRows) / 2f;
        int dotRow = (int)Math.Floor((y - originY) / pitch);
        if (dotRow < 12 || dotRow >= 13 + shownCount * 9) return -1;
        int row = (dotRow - 13) / 9;
        return row >= 0 && row < shownCount ? row : -1;
    }

    private static char Normalize(char ch)
    {
        if (ch is '^' or 'v') return ch;
        char u = char.ToUpperInvariant(ch);
        if (Font.ContainsKey(u)) return u;
        return u switch
        {
            'Á' or 'À' or 'Ä' or 'Â' => 'A',
            'É' or 'È' or 'Ë' or 'Ê' => 'E',
            'Í' or 'Ì' or 'Ï' or 'Î' => 'I',
            'Ó' or 'Ò' or 'Ö' or 'Ô' => 'O',
            'Ú' or 'Ù' or 'Ü' or 'Û' => 'U',
            '_' => ' ',
            _ => ' ',
        };
    }
}
