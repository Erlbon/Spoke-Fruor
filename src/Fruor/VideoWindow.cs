// Where a film's picture is drawn: the screen of a late-1960s walnut-and-chrome colour television (mitered walnut
// cabinet, chamfered chrome bezel, deeply sculpted black tube mask, perforated brushed-aluminum speaker grille, RGB
// colour bars, brushed-silver tuner panel with bar-handle rotary channel dial, and 3D chrome-barrel control knobs).
// Drawn here in code, with no maker's name or mark. The set is a frame: the program that started Fruor works the picture.
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Fruor;

/// <summary>Hidden while only sound plays; it never takes the keyboard when it shows.</summary>
internal sealed class VideoWindow : Form
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private readonly Panel _picture = new() { BackColor = Color.Black };
    private Bitmap? _cabinetCache;
    private Size _cacheSize;

    public new event Action? Closed;

    /// <summary>The window libVLC draws into.</summary>
    public nint Picture => _picture.Handle;

    public VideoWindow()
    {
        Text = "Roda deck";
        ClientSize = new Size(1120, 740);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Controls.Add(_picture);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Match the Windows 11 title bar to the walnut wood cabinet (silently ignored on older Windows).
        int dark = 1;
        int captionColor = 0x0018283E;   // COLORREF 0x00BBGGRR for warm dark walnut (#3E2818)
        int textColor = 0x00D4DCE6;      // warm soft cream (#E6DCD4)
        _ = DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmwaCaptionColor, ref captionColor, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmwaTextColor, ref textColor, sizeof(int));
    }

    public void ShowPicture(bool wanted) => BeginInvoke(() =>
    {
        if (wanted && !Visible) Show();
        else if (!wanted && Visible) Hide();
    });

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            Closed?.Invoke();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cabinetCache?.Dispose();
        base.Dispose(disposing);
    }

    // Proportional unit so the television keeps its authentic silhouette at any window size.
    private float Unit => Math.Max(1f, Math.Min(ClientSize.Width * 0.68f, ClientSize.Height) / 100f);

    private RectangleF OuterChromeRect
    {
        get
        {
            float u = Unit;
            float side = 3.6f * u, top = 4.6f * u, bot = 3.2f * u;
            return new RectangleF(side, top, Math.Max(10, ClientSize.Width - 2 * side), Math.Max(10, ClientSize.Height - top - bot));
        }
    }

    private RectangleF FasciaRect
    {
        get
        {
            float trim = Math.Max(2f, 1.45f * Unit);
            return RectangleF.Inflate(OuterChromeRect, -trim, -trim);
        }
    }

    private RectangleF TubeBoxRect
    {
        get
        {
            float u = Unit;
            RectangleF f = FasciaRect;
            float rightW = Math.Clamp(f.Width * 0.215f, 18f * u, 28f * u);
            float bottomH = 12.2f * u;
            return new RectangleF(f.X + 1.2f * u, f.Y + 1.4f * u, f.Width - rightW - 3.6f * u, f.Height - bottomH - 2.6f * u);
        }
    }

    private RectangleF RightModuleRect
    {
        get
        {
            float u = Unit;
            RectangleF f = FasciaRect;
            RectangleF tb = TubeBoxRect;
            float x = tb.Right + 1.3f * u;
            return new RectangleF(x, tb.Y, f.Right - x - 1.2f * u, tb.Height);
        }
    }

    private Rectangle ScreenBounds
    {
        get
        {
            float u = Unit;
            RectangleF tb = TubeBoxRect;
            float insetX = 4.8f * u;
            float insetTop = 4.2f * u;
            float insetBot = 7.4f * u;   // wider lower bezel lip holds the "| R O D A |" badge
            return Rectangle.Round(new RectangleF(
                tb.X + insetX,
                tb.Y + insetTop,
                Math.Max(16, tb.Width - 2 * insetX),
                Math.Max(16, tb.Height - insetTop - insetBot)));
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        Rectangle screen = ScreenBounds;
        _picture.Bounds = screen;
        using GraphicsPath round = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), Math.Max(6f, 4.4f * Unit));
        _picture.Region?.Dispose();
        _picture.Region = new Region(round);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        if (_cabinetCache == null || _cacheSize != ClientSize)
        {
            _cabinetCache?.Dispose();
            _cacheSize = ClientSize;
            _cabinetCache = new Bitmap(ClientSize.Width, ClientSize.Height);
            using Graphics g = Graphics.FromImage(_cabinetCache);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            DrawTelevision(g);
        }
        e.Graphics.DrawImageUnscaled(_cabinetCache, 0, 0);
    }

    private void DrawTelevision(Graphics g)
    {
        float u = Unit;
        RectangleF outer = OuterChromeRect;
        RectangleF fascia = FasciaRect;
        RectangleF tubeBox = TubeBoxRect;
        RectangleF rightMod = RightModuleRect;

        // 1. Mitered walnut wood cabinet
        DrawWalnutCabinet(g, outer);

        // 2. Gleaming chamfered outer chrome bezel frame
        DrawChromeFrame(g, outer, fascia);

        // 3. Deep satin-black front fascia
        using (var fasciaBrush = new LinearGradientBrush(fascia, Color.FromArgb(24, 25, 28), Color.FromArgb(14, 15, 17), 90f))
            g.FillRectangle(fasciaBrush, fascia);
        // subtle inner recess shadow from the chrome rim
        using (var topShadow = new LinearGradientBrush(new RectangleF(fascia.X, fascia.Y, fascia.Width, Math.Max(2, 2.2f * u)),
            Color.FromArgb(130, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            g.FillRectangle(topShadow, fascia.X, fascia.Y, fascia.Width, Math.Max(2, 2.2f * u));

        // 4. Sculpted recessed CRT bezel housing + "| R O D A |" emblem on the lower slanted lip
        DrawTubeHousing(g, tubeBox, u);

        // 5. Horizontal gleaming chrome bar separating the upper screen/tuner bay from the lower knob strip
        float barY = tubeBox.Bottom + 0.55f * u;
        float barH = Math.Max(1.8f, 0.72f * u);
        var barRect = new RectangleF(fascia.X + 0.4f * u, barY, fascia.Width - 0.8f * u, barH);
        using (var barBrush = new LinearGradientBrush(barRect, Color.FromArgb(246, 245, 240), Color.FromArgb(132, 130, 124), 90f))
            g.FillRectangle(barBrush, barRect);
        using (var barShadow = new Pen(Color.FromArgb(160, 0, 0, 0), Math.Max(1f, 0.25f * u)))
            g.DrawLine(barShadow, barRect.Left, barRect.Bottom + 0.3f, barRect.Right, barRect.Bottom + 0.3f);

        // 6. Right-hand chrome-framed speaker grille + colour bars + brushed-silver tuner panel
        DrawRightModule(g, rightMod, u);

        // 7. Lower satin-black control strip: 4 sculpted chrome-barrel knobs, SOLID STATE | COLOUR, PULL ON/VOL + jacks
        var bottomStrip = new RectangleF(fascia.X, barRect.Bottom + 0.5f * u, fascia.Width, fascia.Bottom - barRect.Bottom - 0.5f * u);
        DrawBottomControls(g, bottomStrip, tubeBox, rightMod, u);
    }

    private void DrawWalnutCabinet(Graphics g, RectangleF outer)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        // Fill base dark walnut
        using (var baseWood = new LinearGradientBrush(new RectangleF(0, 0, w, h), Color.FromArgb(88, 57, 34), Color.FromArgb(48, 30, 17), 90f))
            g.FillRectangle(baseWood, 0, 0, w, h);

        // Mitered 4-piece cabinet frame: top, bottom, left, right
        PointF tl = new(0, 0), tr = new(w, 0), br = new(w, h), bl = new(0, h);
        PointF itl = new(outer.Left, outer.Top), itr = new(outer.Right, outer.Top), ibr = new(outer.Right, outer.Bottom), ibl = new(outer.Left, outer.Bottom);

        DrawWoodStrip(g, [tl, tr, itr, itl], horizontal: true, Color.FromArgb(104, 69, 42), Color.FromArgb(66, 41, 23), seed: 11);
        DrawWoodStrip(g, [ibl, ibr, br, bl], horizontal: true, Color.FromArgb(62, 39, 22), Color.FromArgb(38, 22, 12), seed: 23);
        DrawWoodStrip(g, [tl, itl, ibl, bl], horizontal: false, Color.FromArgb(90, 58, 34), Color.FromArgb(52, 32, 18), seed: 37);
        DrawWoodStrip(g, [itr, tr, br, ibr], horizontal: false, Color.FromArgb(56, 35, 20), Color.FromArgb(82, 52, 30), seed: 53);

        // Subtle miter corner seams
        using var seam = new Pen(Color.FromArgb(90, 18, 9, 4), 1.2f);
        g.DrawLine(seam, tl, itl);
        g.DrawLine(seam, tr, itr);
        g.DrawLine(seam, bl, ibl);
        g.DrawLine(seam, br, ibr);

        // Outer cabinet chamfer highlight & dark recess groove around the chrome frame
        using var edgeHi = new Pen(Color.FromArgb(46, 222, 174, 128), 1.2f);
        g.DrawLine(edgeHi, 0.5f, 0.5f, w - 0.5f, 0.5f);
        using var groove = new Pen(Color.FromArgb(190, 12, 7, 4), Math.Max(1.5f, 0.45f * Unit));
        g.DrawRectangle(groove, outer.X - 0.7f, outer.Y - 0.7f, outer.Width + 1.4f, outer.Height + 1.4f);
    }

    private static void DrawWoodStrip(Graphics g, PointF[] poly, bool horizontal, Color light, Color dark, int seed)
    {
        using var path = new GraphicsPath();
        path.AddPolygon(poly);
        RectangleF b = path.GetBounds();
        if (b.Width < 1 || b.Height < 1) return;

        GraphicsState state = g.Save();
        g.SetClip(path);
        using (var grad = new LinearGradientBrush(b, light, dark, horizontal ? 90f : 0f))
            g.FillRectangle(grad, b);

        var rng = new Random(seed);
        using var darkGrain = new Pen(Color.FromArgb(48, 18, 8, 2), 1.1f);
        using var deepGrain = new Pen(Color.FromArgb(30, 12, 5, 1), 2.0f);
        using var warmGrain = new Pen(Color.FromArgb(26, 170, 118, 72), 1.0f);

        if (horizontal)
        {
            for (float y = b.Top + 1.5f; y < b.Bottom; y += 2.6f + (float)rng.NextDouble() * 2.4f)
            {
                float d1 = (float)(rng.NextDouble() * 3.0 - 1.5);
                float d2 = (float)(rng.NextDouble() * 3.0 - 1.5);
                Pen p = rng.Next(4) == 0 ? warmGrain : rng.Next(3) == 0 ? deepGrain : darkGrain;
                g.DrawBezier(p, b.Left, y, b.Left + b.Width * 0.33f, y + d1, b.Left + b.Width * 0.67f, y + d2, b.Right, y);
            }
        }
        else
        {
            for (float x = b.Left + 1.5f; x < b.Right; x += 2.6f + (float)rng.NextDouble() * 2.4f)
            {
                float d1 = (float)(rng.NextDouble() * 3.0 - 1.5);
                float d2 = (float)(rng.NextDouble() * 3.0 - 1.5);
                Pen p = rng.Next(4) == 0 ? warmGrain : rng.Next(3) == 0 ? deepGrain : darkGrain;
                g.DrawBezier(p, x, b.Top, x + d1, b.Top + b.Height * 0.33f, x + d2, b.Top + b.Height * 0.67f, x, b.Bottom);
            }
        }
        g.Restore(state);
    }

    private static void DrawChromeFrame(Graphics g, RectangleF outer, RectangleF inner)
    {
        // Four chamfered chrome bevel bars catching top-left studio light
        PointF otl = new(outer.Left, outer.Top), otr = new(outer.Right, outer.Top), obr = new(outer.Right, outer.Bottom), obl = new(outer.Left, outer.Bottom);
        PointF itl = new(inner.Left, inner.Top), itr = new(inner.Right, inner.Top), ibr = new(inner.Right, inner.Bottom), ibl = new(inner.Left, inner.Bottom);

        FillQuad(g, [otl, otr, itr, itl], Color.FromArgb(250, 249, 245), Color.FromArgb(202, 200, 194), 90f);
        FillQuad(g, [otl, itl, ibl, obl], Color.FromArgb(242, 241, 236), Color.FromArgb(180, 178, 171), 0f);
        FillQuad(g, [itr, otr, obr, ibr], Color.FromArgb(172, 170, 163), Color.FromArgb(118, 116, 110), 0f);
        FillQuad(g, [ibl, ibr, obr, obl], Color.FromArgb(188, 186, 179), Color.FromArgb(112, 110, 104), 90f);

        using var bright = new Pen(Color.FromArgb(180, 255, 255, 255), 1f);
        g.DrawLine(bright, outer.Left + 0.8f, outer.Top + 0.8f, outer.Right - 0.8f, outer.Top + 0.8f);
        g.DrawLine(bright, outer.Left + 0.8f, outer.Top + 0.8f, outer.Left + 0.8f, outer.Bottom - 0.8f);
        using var innerRim = new Pen(Color.FromArgb(200, 32, 34, 37), 1f);
        g.DrawRectangle(innerRim, inner.X, inner.Y, inner.Width, inner.Height);
    }

    private void DrawTubeHousing(Graphics g, RectangleF box, float u)
    {
        // Outer gleaming chrome surround around the CRT bezel mask
        float rim = Math.Max(1.4f, 0.65f * u);
        RectangleF maskOuter = RectangleF.Inflate(box, -rim, -rim);
        DrawChromeFrame(g, box, maskOuter);

        // Sculpted recessed 3D concave molded charcoal-black CRT bezel sloping inward toward the glass tube
        RectangleF screen = ScreenBounds;
        RectangleF gasket = RectangleF.Inflate(screen, 0.7f * u, 0.7f * u);

        PointF mtl = new(maskOuter.Left, maskOuter.Top), mtr = new(maskOuter.Right, maskOuter.Top), mbr = new(maskOuter.Right, maskOuter.Bottom), mbl = new(maskOuter.Left, maskOuter.Bottom);
        PointF gtl = new(gasket.Left, gasket.Top), gtr = new(gasket.Right, gasket.Top), gbr = new(gasket.Right, gasket.Bottom), gbl = new(gasket.Left, gasket.Bottom);

        // Base satin black
        using (var baseMask = new SolidBrush(Color.FromArgb(20, 22, 25)))
            g.FillRectangle(baseMask, maskOuter);

        // Top sloped hood (deepest shadow)
        FillQuad(g, [mtl, mtr, gtr, gtl], Color.FromArgb(14, 15, 18), Color.FromArgb(26, 28, 32), 90f);
        // Left sloped cheek
        FillQuad(g, [mtl, gtl, gbl, mbl], Color.FromArgb(28, 30, 34), Color.FromArgb(15, 16, 19), 0f);
        // Right sloped cheek
        FillQuad(g, [gtr, mtr, mbr, gbr], Color.FromArgb(16, 18, 21), Color.FromArgb(30, 32, 36), 0f);
        // Bottom sloped bezel shelf (catches light — holds the "| R O D A |" emblem just like the photo!)
        FillQuad(g, [gbl, gbr, mbr, mbl], Color.FromArgb(18, 20, 23), Color.FromArgb(40, 42, 46), 90f);

        // Subtle soft bevel highlight along the bottom shelf lip
        using (var shelfHi = new Pen(Color.FromArgb(38, 255, 255, 255), Math.Max(1f, 0.25f * u)))
            g.DrawLine(shelfHi, maskOuter.Left + 2 * u, maskOuter.Bottom - 0.6f * u, maskOuter.Right - 2 * u, maskOuter.Bottom - 0.6f * u);

        // Molded dark rubber/recess gasket hugging the curved CRT glass tube
        float cornerR = Math.Max(6f, 4.8f * u);
        using (GraphicsPath outerGasket = Rounded(RectangleF.Inflate(gasket, 0.5f * u, 0.5f * u), cornerR + 0.5f * u))
        using (var gasketPen = new Pen(Color.FromArgb(40, 255, 255, 255), Math.Max(1f, 0.22f * u)))
        using (var darkGasket = new SolidBrush(Color.FromArgb(7, 8, 10)))
        {
            g.FillPath(darkGasket, outerGasket);
            g.DrawPath(gasketPen, outerGasket);
        }
        using (GraphicsPath innerOpening = Rounded(gasket, cornerR))
        using (var deep = new Pen(Color.FromArgb(220, 0, 0, 0), Math.Max(1.6f, 0.6f * u)))
            g.DrawPath(deep, innerOpening);

        // Brushed-silver "|  R O D A  |" badge centered on the lower slanted CRT bezel lip (above the chrome bar)
        float lipCenterY = gasket.Bottom + (maskOuter.Bottom - gasket.Bottom) * 0.50f;
        using var plateFont = new Font("Segoe UI", Math.Max(7f, 2.5f * u), FontStyle.Bold, GraphicsUnit.Pixel);
        using var centerFmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        float badgeCx = maskOuter.X + maskOuter.Width / 2f;
        using (var shadow = new SolidBrush(Color.FromArgb(195, 0, 0, 0)))
            g.DrawString("|  R O D A  |", plateFont, shadow, badgeCx + 0.8f, lipCenterY + 1.0f, centerFmt);
        using (var silver = new SolidBrush(Color.FromArgb(232, 230, 224)))
            g.DrawString("|  R O D A  |", plateFont, silver, badgeCx, lipCenterY, centerFmt);
    }

    private void DrawRightModule(Graphics g, RectangleF mod, float u)
    {
        // Subtle cast drop shadow behind the protruding chrome-framed right module
        using (var drop = new SolidBrush(Color.FromArgb(125, 0, 0, 0)))
            g.FillRectangle(drop, mod.X + 0.7f * u, mod.Y + 0.8f * u, mod.Width, mod.Height);

        // Chrome surround box
        float rim = Math.Max(1.6f, 0.85f * u);
        RectangleF inner = RectangleF.Inflate(mod, -rim, -rim);
        DrawChromeFrame(g, mod, inner);

        // Split right module vertically: perforated speaker (top 48%), nameplate + RGB bars (9%), silver tuner panel (bottom 43%)
        float speakerH = inner.Height * 0.485f;
        float bandH = inner.Height * 0.088f;
        var speakerRect = new RectangleF(inner.X, inner.Y, inner.Width, speakerH);
        var bandRect = new RectangleF(inner.X, speakerRect.Bottom, inner.Width, bandH);
        var tunerRect = new RectangleF(inner.X, bandRect.Bottom, inner.Width, inner.Bottom - bandRect.Bottom);

        DrawSpeakerGrille(g, speakerRect, u);
        DrawColourBarStrip(g, bandRect, u);
        DrawTunerPanel(g, tunerRect, u);
    }

    private static void DrawSpeakerGrille(Graphics g, RectangleF r, float u)
    {
        // Brushed-aluminum perforated speaker plate
        using (var plate = new LinearGradientBrush(r, Color.FromArgb(238, 236, 230), Color.FromArgb(196, 194, 187), 78f))
            g.FillRectangle(plate, r);

        // Subtle dark circular speaker cone shadow visible behind the perforations (iconic detail from the photo!)
        GraphicsState state = g.Save();
        g.SetClip(r);
        float coneD = Math.Min(r.Width * 0.78f, r.Height * 0.56f);
        var coneRect = new RectangleF(r.X + (r.Width - coneD) / 2f, r.Y + (r.Height - coneD) * 0.50f, coneD, coneD);
        using (var conePath = new GraphicsPath())
        {
            conePath.AddEllipse(coneRect);
            using var coneGrad = new PathGradientBrush(conePath)
            {
                CenterColor = Color.FromArgb(62, 18, 20, 22),
                SurroundColors = [Color.FromArgb(0, 18, 20, 22)],
            };
            g.FillEllipse(coneGrad, coneRect);
        }

        // Dense micro-perforated acoustic hole matrix (tiny crisp dark recesses, NOT large polka dots)
        float pitch = Math.Max(3.2f, 0.92f * u);
        float hole = Math.Max(1.3f, pitch * 0.44f);
        float pad = Math.Max(2.5f, 0.85f * u);
        using var holeBrush = new SolidBrush(Color.FromArgb(215, 22, 24, 26));
        using var holeHi = new SolidBrush(Color.FromArgb(55, 255, 255, 255));
        for (float y = r.Top + pad; y < r.Bottom - pad; y += pitch)
        {
            for (float x = r.Left + pad; x < r.Right - pad; x += pitch)
            {
                g.FillRectangle(holeHi, x + 0.4f, y + 0.4f, hole, hole);
                g.FillRectangle(holeBrush, x, y, hole, hole);
            }
        }

        // Subtle recessed inner edge shadow
        using (var topSh = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width, Math.Max(2, 1.8f * u)),
            Color.FromArgb(72, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            g.FillRectangle(topSh, r.X, r.Y, r.Width, Math.Max(2, 1.8f * u));
        g.Restore(state);
    }

    private static void DrawColourBarStrip(Graphics g, RectangleF r, float u)
    {
        // Satin-black recessed divider holding the wide-tracked legend and the three RGB colour enamel bars
        using (var bg = new SolidBrush(Color.FromArgb(18, 20, 22)))
            g.FillRectangle(bg, r);

        using (var topLine = new Pen(Color.FromArgb(180, 232, 230, 224), Math.Max(1f, 0.25f * u)))
            g.DrawLine(topLine, r.Left, r.Top + 0.4f, r.Right, r.Top + 0.4f);

        float textH = r.Height * 0.60f;
        var textRect = new RectangleF(r.X, r.Y + 0.2f * u, r.Width, textH);
        using var font = new Font("Segoe UI", Math.Max(6.5f, 1.85f * u), FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var silver = new SolidBrush(Color.FromArgb(228, 226, 220));
        g.DrawString("C O L O U R   T U B E", font, silver, textRect, fmt);

        // Iconic metallic-enamel RGB bars (cobalt blue, vermilion red, emerald green)
        float barPadX = 0.6f * u;
        float barY = r.Y + textH + 0.2f * u;
        float barH = Math.Max(2.2f, r.Bottom - barY - 0.65f * u);
        float totalW = r.Width - 2 * barPadX;
        float gap = Math.Max(1f, 0.35f * u);
        float segW = (totalW - 2 * gap) / 3f;
        (Color Top, Color Bot)[] cols =
        [
            (Color.FromArgb(62, 138, 198), Color.FromArgb(30, 82, 134)),
            (Color.FromArgb(206, 74, 56), Color.FromArgb(146, 38, 26)),
            (Color.FromArgb(72, 162, 92), Color.FromArgb(36, 108, 52)),
        ];
        for (int i = 0; i < 3; i++)
        {
            var seg = new RectangleF(r.X + barPadX + i * (segW + gap), barY, segW, barH);
            using var b = new LinearGradientBrush(seg, cols[i].Top, cols[i].Bot, 90f);
            g.FillRectangle(b, seg);
            using var sheen = new Pen(Color.FromArgb(70, 255, 255, 255), 0.7f);
            g.DrawLine(sheen, seg.Left, seg.Top + 0.4f, seg.Right, seg.Top + 0.4f);
        }
    }

    private static void DrawTunerPanel(Graphics g, RectangleF r, float u)
    {
        // Brushed-silver aluminum tuner faceplate
        using (var plate = new LinearGradientBrush(r, Color.FromArgb(236, 234, 228), Color.FromArgb(184, 182, 175), 82f))
            g.FillRectangle(plate, r);

        // Subtle horizontal brushed-aluminum micro-grain
        GraphicsState state = g.Save();
        g.SetClip(r);
        using (var hi = new Pen(Color.FromArgb(22, 255, 255, 255), 0.7f))
        using (var lo = new Pen(Color.FromArgb(16, 0, 0, 0), 0.7f))
        {
            for (float y = r.Top + 1f; y < r.Bottom; y += 3.2f)
            {
                g.DrawLine(hi, r.Left, y, r.Right, y);
                g.DrawLine(lo, r.Left, y + 1.4f, r.Right, y + 1.4f);
            }
        }
        // Subtle inner bevel shadow along top & left
        using (var sh = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width, Math.Max(2, 1.8f * u)),
            Color.FromArgb(65, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            g.FillRectangle(sh, r.X, r.Y, r.Width, Math.Max(2, 1.8f * u));

        // Iconic vertical black recessed "COLOR" emblem box in upper center of the silver plate (tall condensed lettering)
        float badgeW = Math.Max(16f, 4.6f * u);
        float badgeH = Math.Max(20f, 6.0f * u);
        var badge = new RectangleF(r.X + (r.Width - badgeW) / 2f, r.Y + r.Height * 0.06f, badgeW, badgeH);
        using (var bShadow = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
            g.FillRectangle(bShadow, badge.X + 0.8f, badge.Y + 1.0f, badge.Width, badge.Height);
        using (var bFill = new LinearGradientBrush(badge, Color.FromArgb(30, 32, 36), Color.FromArgb(14, 15, 17), 90f))
            g.FillRectangle(bFill, badge);
        using (var bBorder = new Pen(Color.FromArgb(220, 218, 211), 1.0f))
            g.DrawRectangle(bBorder, badge.X + 1.3f, badge.Y + 1.3f, badge.Width - 2.6f, badge.Height - 2.6f);
        GraphicsState badgeState = g.Save();
        g.TranslateTransform(badge.X + badge.Width / 2f, badge.Y + badge.Height / 2f);
        g.ScaleTransform(0.66f, 1.48f);
        using (var bFont = new Font("Segoe UI", Math.Max(6f, 1.55f * u), FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var bText = new SolidBrush(Color.FromArgb(238, 236, 230)))
            g.DrawString("COLOR", bFont, bText, 0, 0, fmt);
        g.Restore(badgeState);

        // Channel dial geometry
        float dialR = Math.Min(r.Width * 0.39f, r.Height * 0.30f);
        var dialCenter = new PointF(r.X + r.Width / 2f, r.Bottom - dialR - r.Height * 0.08f);

        // Crisp dark-recessed 12-o'clock channel index notch directly above the dial
        var notch = new RectangleF(dialCenter.X - 0.45f * u, dialCenter.Y - dialR - 2.2f * u, 0.9f * u, 1.5f * u);
        using (var notchBrush = new SolidBrush(Color.FromArgb(36, 30, 24)))
            g.FillRectangle(notchBrush, notch);
        using (var notchHi = new Pen(Color.FromArgb(150, 255, 255, 255), 0.7f))
            g.DrawLine(notchHi, notch.Right, notch.Top, notch.Right, notch.Bottom);

        DrawRotaryChannelDial(g, dialCenter, dialR, u);
        g.Restore(state);
    }

    private static void DrawRotaryChannelDial(Graphics g, PointF c, float r, float u)
    {
        if (r < 6) return;

        // Cast drop shadow onto brushed aluminum plate
        using (var shadow = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
            g.FillEllipse(shadow, c.X - r + 0.6f * u, c.Y - r + 0.85f * u, 2 * r, 2 * r);
        using (var tight = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            g.FillEllipse(tight, c.X - r + 0.25f * u, c.Y - r + 0.35f * u, 2 * r, 2 * r);

        // Outer gleaming beveled chrome collar ring
        var outerRing = new RectangleF(c.X - r, c.Y - r, 2 * r, 2 * r);
        using (var chrome = new LinearGradientBrush(outerRing, Color.FromArgb(252, 251, 248), Color.FromArgb(92, 90, 84), 48f))
            g.FillEllipse(chrome, outerRing);
        using (var edge = new Pen(Color.FromArgb(165, 58, 56, 52), 1f))
            g.DrawEllipse(edge, outerRing);

        // Glossy jet-black numbered channel skirt
        float skirtR = r * 0.86f;
        var skirtRect = new RectangleF(c.X - skirtR, c.Y - skirtR, 2 * skirtR, 2 * skirtR);
        using (var skirtFill = new LinearGradientBrush(skirtRect, Color.FromArgb(42, 44, 48), Color.FromArgb(14, 15, 18), 55f))
            g.FillEllipse(skirtFill, skirtRect);
        using (var innerHighlight = new Pen(Color.FromArgb(55, 255, 255, 255), 0.9f))
            g.DrawEllipse(innerHighlight, skirtRect);

        // Crisp white radial channel numerals (1–12, with 6 at top just like the photo!)
        using var numFont = new Font("Segoe UI", Math.Max(5.5f, r * 0.22f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var numBrush = new SolidBrush(Color.FromArgb(236, 236, 232));
        for (int ch = 1; ch <= 12; ch++)
        {
            // Place 6 at top (0 deg), descending clockwise 5, 4, 3, 2, 1, 12, 11, 10, 9, 8, 7 (authentic rotary tuner)
            double deg = (6 - ch) * 30.0;
            double rad = deg * Math.PI / 180.0;
            float nx = c.X + (float)(Math.Sin(rad) * skirtR * 0.77);
            float ny = c.Y - (float)(Math.Cos(rad) * skirtR * 0.77);
            g.DrawString(ch.ToString(), numFont, numBrush, nx, ny, fmt);
        }

        // Inner circular recess hub behind the bar handle
        float hubR = skirtR * 0.56f;
        var hubRect = new RectangleF(c.X - hubR, c.Y - hubR, 2 * hubR, 2 * hubR);
        using (var hubFill = new LinearGradientBrush(hubRect, Color.FromArgb(230, 228, 222), Color.FromArgb(132, 130, 124), 50f))
            g.FillEllipse(hubFill, hubRect);
        using (var hubRim = new Pen(Color.FromArgb(180, 62, 60, 56), 0.9f))
            g.DrawEllipse(hubRim, hubRect);

        // Iconic 3D tapered brushed-chrome bar-handle grip (angled like the reference photo)
        GraphicsState state = g.Save();
        g.TranslateTransform(c.X, c.Y);
        g.RotateTransform(-28f);

        float bladeLen = r * 0.96f;
        float tipW = r * 0.13f;
        float midW = r * 0.24f;

        // Cast shadow of the sculpted handle across the numbered black dial
        PointF[] shadowPoly =
        [
            new(-tipW + 0.35f * u, -bladeLen + 0.45f * u),
            new(tipW + 0.35f * u, -bladeLen + 0.45f * u),
            new(midW + 0.35f * u, bladeLen * 0.85f + 0.45f * u),
            new(-midW + 0.35f * u, bladeLen * 0.85f + 0.45f * u),
        ];
        using (var shBrush = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            g.FillPolygon(shBrush, shadowPoly);

        // Left sunlit chamfered facet of the bar handle
        PointF[] leftFacet =
        [
            new(-tipW, -bladeLen),
            new(0, -bladeLen),
            new(0, bladeLen * 0.86f),
            new(-midW * 0.82f, bladeLen * 0.86f),
        ];
        FillQuad(g, leftFacet, Color.FromArgb(255, 255, 252), Color.FromArgb(212, 210, 204), 0f);

        // Right shaded metallic facet of the bar handle
        PointF[] rightFacet =
        [
            new(0, -bladeLen),
            new(tipW, -bladeLen),
            new(midW * 0.82f, bladeLen * 0.86f),
            new(0, bladeLen * 0.86f),
        ];
        FillQuad(g, rightFacet, Color.FromArgb(196, 194, 188), Color.FromArgb(108, 106, 100), 0f);

        // Crisp center ridge highlight + outer chrome edge
        using (var ridge = new Pen(Color.FromArgb(220, 255, 255, 255), 1.1f))
            g.DrawLine(ridge, 0, -bladeLen + 1f, 0, bladeLen * 0.84f);
        PointF[] outline =
        [
            new(-tipW, -bladeLen), new(tipW, -bladeLen),
            new(midW * 0.82f, bladeLen * 0.86f), new(-midW * 0.82f, bladeLen * 0.86f),
        ];
        using (var outPen = new Pen(Color.FromArgb(170, 68, 66, 62), 0.9f))
            g.DrawPolygon(outPen, outline);

        g.Restore(state);
    }

    private static void DrawBottomControls(Graphics g, RectangleF strip, RectangleF tubeBox, RectangleF rightMod, float u)
    {
        float cy = strip.Y + strip.Height * 0.54f;
        float knobR = Math.Clamp(strip.Height * 0.29f, 5f, 3.1f * u);

        // Left 4 sculpted cylindrical picture knobs matching the reference photo's colour rings
        (Color Center, Color Ring)[] pictureKnobs =
        [
            (Color.FromArgb(62, 60, 52), Color.FromArgb(204, 166, 48)),   // warm amber ring
            (Color.FromArgb(212, 210, 204), Color.FromArgb(186, 56, 42)), // vermilion red ring
            (Color.FromArgb(30, 32, 35), Color.FromArgb(52, 54, 58)),     // satin black
            (Color.FromArgb(30, 32, 35), Color.FromArgb(52, 54, 58)),     // satin black
        ];
        float startX = tubeBox.X + 4.8f * u;
        float spacing = 7.4f * u;
        for (int i = 0; i < pictureKnobs.Length; i++)
            DrawCylindricalKnob(g, new PointF(startX + i * spacing, cy), knobR, pictureKnobs[i].Center, pictureKnobs[i].Ring, u);

        // Crisp silver silkscreen "SOLID STATE  |  COLOUR" along the right half under the CRT
        using var legendFont = new Font("Segoe UI", Math.Max(6.5f, 2.0f * u), FontStyle.Bold, GraphicsUnit.Pixel);
        using var rightFmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        using var silver = new SolidBrush(Color.FromArgb(216, 214, 208));
        g.DrawString("SOLID STATE   |   COLOUR", legendFont, silver, tubeBox.Right - 1.2f * u, cy, rightFmt);

        // Far right (under the tuner module): PULL ON/VOL red-ringed chrome knob + twin tiny chrome 3.5mm jacks
        float volX = rightMod.X + rightMod.Width * 0.42f;
        float volCy = strip.Y + strip.Height * 0.62f;
        using (var tinyFont = new Font("Segoe UI", Math.Max(5.5f, 1.35f * u), FontStyle.Bold, GraphicsUnit.Pixel))
        using (var midFmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("PULL ON/VOL", tinyFont, silver, volX, strip.Y + strip.Height * 0.18f, midFmt);

        DrawCylindricalKnob(g, new PointF(volX, volCy), knobR * 1.04f, Color.FromArgb(234, 232, 226), Color.FromArgb(196, 52, 38), u);

        // Twin stacked 3.5mm earphone/aux chrome jacks to the right of the volume knob
        float jackX = rightMod.Right - rightMod.Width * 0.21f;
        float jackR = Math.Max(2.5f, 1.05f * u);
        float jackGap = Math.Max(6.5f, 2.8f * u);
        DrawMiniJack(g, new PointF(jackX, volCy - jackGap * 0.5f), jackR);
        DrawMiniJack(g, new PointF(jackX, volCy + jackGap * 0.5f), jackR);
        using (var dot = new SolidBrush(Color.FromArgb(195, 193, 187)))
            g.FillEllipse(dot, jackX + jackR + 1.0f * u, volCy - 0.35f * u, 0.7f * u, 0.7f * u);
    }

    private static void DrawCylindricalKnob(Graphics g, PointF c, float r, Color centerColor, Color ringColor, float u)
    {
        if (r < 3) return;
        // Cast drop shadow onto satin-black strip
        using (var shadow = new SolidBrush(Color.FromArgb(165, 0, 0, 0)))
            g.FillEllipse(shadow, c.X - r + 0.55f * u, c.Y - r + 0.75f * u, 2 * r, 2 * r);

        // Projecting brushed-chrome cylindrical barrel peeking slightly behind/upper-right (3D perspective depth)
        float bx = c.X + 0.35f * u, by = c.Y - 0.25f * u;
        var barrel = new RectangleF(bx - r, by - r, 2 * r, 2 * r);
        using (var bGrad = new LinearGradientBrush(barrel, Color.FromArgb(238, 236, 230), Color.FromArgb(88, 86, 80), 55f))
            g.FillEllipse(bGrad, barrel);

        // Front gleaming chrome chamfered rim
        var front = new RectangleF(c.X - r, c.Y - r, 2 * r, 2 * r);
        using (var rim = new LinearGradientBrush(front, Color.FromArgb(252, 251, 248), Color.FromArgb(104, 102, 96), 48f))
            g.FillEllipse(rim, front);
        using (var edge = new Pen(Color.FromArgb(180, 40, 40, 38), 0.8f))
            g.DrawEllipse(edge, front);

        // Coloured anodized ring inside the chrome rim
        float rr = r * 0.80f;
        var ringRect = new RectangleF(c.X - rr, c.Y - rr, 2 * rr, 2 * rr);
        using (var ringBrush = new SolidBrush(ringColor))
            g.FillEllipse(ringBrush, ringRect);

        // Recessed center face cap
        float cr = r * 0.62f;
        var capRect = new RectangleF(c.X - cr, c.Y - cr, 2 * cr, 2 * cr);
        using (var capBrush = new LinearGradientBrush(capRect,
            ControlPaint.Light(centerColor, 0.18f), ControlPaint.Dark(centerColor, 0.16f), 50f))
            g.FillEllipse(capBrush, capRect);
        using (var capHi = new Pen(Color.FromArgb(70, 255, 255, 255), 0.7f))
            g.DrawEllipse(capHi, capRect);
    }

    private static void DrawMiniJack(Graphics g, PointF c, float r)
    {
        var outer = new RectangleF(c.X - r, c.Y - r, 2 * r, 2 * r);
        using (var ferrule = new LinearGradientBrush(outer, Color.FromArgb(240, 238, 232), Color.FromArgb(95, 93, 88), 45f))
            g.FillEllipse(ferrule, outer);
        float holeR = r * 0.56f;
        using (var hole = new SolidBrush(Color.FromArgb(8, 9, 11)))
            g.FillEllipse(hole, c.X - holeR, c.Y - holeR, 2 * holeR, 2 * holeR);
    }

    private static void FillQuad(Graphics g, PointF[] pts, Color c0, Color c1, float angle)
    {
        using var path = new GraphicsPath();
        path.AddPolygon(pts);
        RectangleF b = path.GetBounds();
        if (b.Width < 0.5f || b.Height < 0.5f) return;
        using var brush = new LinearGradientBrush(b, c0, c1, angle);
        g.FillPath(brush, path);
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
