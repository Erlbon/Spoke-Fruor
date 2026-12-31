// Retro 5x7 round-dot raster display rendered in WPF over the TV's dark glass or brushed silver channel flyout.
using System.Windows;
using System.Windows.Media;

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
    public const int CharsPerRow = 22;

    private static SolidColorBrush B(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    public static void Draw(DrawingContext dc, Rect area, IReadOnlyList<string> channels, int activeIndex,
        int scrollTop, int hoveredRow, bool emphasized, bool glowing, int visibleRows = VisibleRows, bool drawBackdrop = true)
    {
        if (channels.Count == 0 || area.Width < 30 || area.Height < 50) return;

        if (drawBackdrop)
        {
            if (glowing)
            {
                var rim = new Pen(B((byte)(emphasized ? 140 : 80), 92, 180, 210), 1.0);
                rim.Freeze();
                dc.DrawRectangle(B((byte)(emphasized ? 198 : 162), 10, 14, 18), rim, area);
            }
            else
            {
                dc.DrawRectangle(B((byte)(emphasized ? 225 : 190), 222, 221, 216), null, area);
            }
        }

        const int cols = CharsPerRow * 6;
        int totalRows = 20 + visibleRows * 9;
        double padX = area.Width * 0.032;
        double padY = area.Height * 0.025;
        double pitch = Math.Min((area.Width - padX * 2) / cols, (area.Height - padY * 2) / totalRows);
        double originX = area.X + (area.Width - pitch * cols) / 2.0;
        double originY = area.Y + (area.Height - pitch * totalRows) / 2.0;
        double dotR = Math.Max(0.70, pitch * (glowing ? 0.38 : 0.41));
        double glowR = dotR * 1.95;

        Brush dimDot = B(46, 36, 62, 74);
        Brush headerCore = glowing ? B((byte)(emphasized ? 230 : 185), 98, 224, 248) : B(235, 26, 28, 30);
        Brush headerGlow = B((byte)(emphasized ? 55 : 34), 60, 200, 240);
        Brush dividerCore = glowing ? B((byte)(emphasized ? 200 : 165), 98, 224, 248) : B(200, 58, 61, 64);
        Brush activeCore = glowing ? B(255, 255, 196, 84) : B(245, 184, 29, 24);
        Brush activeGlow = B(88, 255, 140, 28);
        Brush hoverCore = glowing ? B(255, 226, 252, 255) : B(255, 5, 6, 7);
        Brush hoverGlow = B(75, 110, 232, 255);
        Brush normalCore = glowing ? B((byte)(emphasized ? 218 : 175), 86, 214, 242) : B(235, 24, 26, 28);
        Brush normalGlow = B((byte)(emphasized ? 48 : 30), 45, 185, 225);

        void PlotDot(int col, int row, Brush core, Brush? glow)
        {
            var pt = new Point(originX + (col + 0.5) * pitch, originY + (row + 0.5) * pitch);
            if (glowing && glow != null) dc.DrawEllipse(glow, null, pt, glowR, glowR);
            dc.DrawEllipse(core, null, pt, dotR, dotR);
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
            double dimR = dotR * 0.7;
            for (int r = 0; r < totalRows; r += 2)
                for (int c = 0; c < cols; c += 2)
                    dc.DrawEllipse(dimDot, null, new Point(originX + (c + 0.5) * pitch, originY + (r + 0.5) * pitch), dimR, dimR);
        }

        string hdr = $"CH {Math.Clamp(activeIndex + 1, 1, channels.Count):00}/{channels.Count:00}";
        if (hdr.Length > CharsPerRow) hdr = $"{activeIndex + 1}/{channels.Count}";
        DrawText(hdr, 1, headerCore, headerGlow);

        for (int c = 0; c < cols; c += 2)
            PlotDot(c, 10, dividerCore, headerGlow);

        int shown = Math.Min(visibleRows, channels.Count - scrollTop);
        for (int row = 0; row < shown; row++)
        {
            int idx = scrollTop + row;
            int dotRow = 13 + row * 9;
            bool isActive = idx == activeIndex;
            bool isHover = row == hoveredRow;

            if (isHover)
            {
                double y0 = originY + (dotRow - 1) * pitch;
                dc.DrawRectangle(glowing ? B(46, 110, 232, 255) : B(30, 20, 24, 28), null,
                    new Rect(area.X + 2, y0, Math.Max(0, area.Width - 4), 9 * pitch));
            }

            string line = $"{(isActive ? ">" : " ")}{idx + 1:00} {channels[idx]}";
            DrawText(line, dotRow, isActive ? activeCore : isHover ? hoverCore : normalCore,
                isActive ? activeGlow : isHover ? hoverGlow : normalGlow);
        }

        int footerRow = 13 + visibleRows * 9;
        int midPad = Math.Max(2, CharsPerRow / 2 - 2);
        if (scrollTop > 0) DrawText(new string(' ', midPad) + "^", footerRow, headerCore, headerGlow);
        if (scrollTop + visibleRows < channels.Count) DrawText(new string(' ', midPad + 2) + "v", footerRow, headerCore, headerGlow);
    }

    public static int HitRow(Rect area, double y, int shownCount, int visibleRows = VisibleRows)
    {
        if (shownCount <= 0 || area.Height <= 0) return -1;
        const int cols = CharsPerRow * 6;
        int totalRows = 20 + visibleRows * 9;
        double padX = area.Width * 0.032, padY = area.Height * 0.025;
        double pitch = Math.Min((area.Width - padX * 2) / cols, (area.Height - padY * 2) / totalRows);
        double originY = area.Y + (area.Height - pitch * totalRows) / 2.0;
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
