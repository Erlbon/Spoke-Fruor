// Where a film's picture is drawn: the screen of a wooden colour television of the late 1960s (wood cabinet, black
// front with silver lines, rounded tube, loudspeaker and channel dial on the right, knobs below). Drawn here, with no
// maker's name or mark. The set is a frame: the program that started Fruor works the picture.
using System.Drawing.Drawing2D;

namespace Fruor;

/// <summary>Hidden while only sound plays; it never takes the keyboard when it shows.</summary>
internal sealed class VideoWindow : Form
{
    private static readonly Color Black = Color.FromArgb(22, 20, 19), Silver = Color.FromArgb(205, 202, 194);
    private readonly Panel _picture = new() { BackColor = Color.Black };

    public new event Action? Closed;

    /// <summary>The window libVLC draws into.</summary>
    public nint Picture => _picture.Handle;

    public VideoWindow()
    {
        Text = "Roda deck";
        ClientSize = new Size(1120, 720);
        MinimumSize = new Size(480, 360);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Controls.Add(_picture);
    }

    protected override bool ShowWithoutActivation => true;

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

    // every measure is a number of these, so the set keeps its looks at any size
    private int Unit => Math.Max(1, Math.Min(ClientSize.Width * 3 / 4, ClientSize.Height) / 100);

    private Rectangle Front => Rectangle.Inflate(ClientRectangle, -4 * Unit, -4 * Unit);

    private Rectangle Tube
    {
        get
        {
            int u = Unit;
            Rectangle f = Front;
            return new Rectangle(f.X + 2 * u, f.Y + 2 * u, f.Width - 26 * u, f.Height - 13 * u);
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (ClientSize.Width == 0 || ClientSize.Height == 0) return;   // minimised
        Rectangle screen = Rectangle.Inflate(Tube, -3 * Unit, -3 * Unit);
        _picture.Bounds = screen;
        using GraphicsPath round = Rounded(new Rectangle(Point.Empty, screen.Size), 5 * Unit);
        _picture.Region?.Dispose();
        _picture.Region = new Region(round);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width == 0 || ClientSize.Height == 0) return;
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int u = Unit;
        Cabinet(g);

        Rectangle front = Front, tube = Tube;
        using var black = new SolidBrush(Black);
        using var silver = new SolidBrush(Silver);
        using var line = new Pen(Silver, Math.Max(1f, u / 2f));
        g.FillRectangle(black, front);
        g.DrawRectangle(line, front);
        using (GraphicsPath bezel = Rounded(tube, 4 * u))
        {
            g.FillPath(Brushes.Black, bezel);
            g.DrawPath(line, bezel);
        }

        var column = new Rectangle(tube.Right + 2 * u, tube.Top, front.Right - tube.Right - 4 * u, front.Height - 4 * u);
        var speaker = new Rectangle(column.X, column.Y, column.Width, column.Height * 42 / 100);
        g.FillRectangle(silver, speaker);
        int step = Math.Max(3, u);
        for (int y = speaker.Y + step / 2; y < speaker.Bottom - step / 2; y += step)
            for (int x = speaker.X + step / 2; x < speaker.Right - step / 2; x += step)
                g.FillEllipse(black, x, y, step / 2, step / 2);

        // the three colours of the tube
        Color[] colours = [Color.FromArgb(60, 140, 200), Color.FromArgb(200, 70, 50), Color.FromArgb(70, 160, 80)];
        for (int i = 0; i < colours.Length; i++)
        {
            using var colour = new SolidBrush(colours[i]);
            g.FillRectangle(colour, column.X + column.Width * i / 3, speaker.Bottom + u, column.Width / 3, 2 * u);
        }

        var panel = Rectangle.FromLTRB(column.X, speaker.Bottom + 4 * u, column.Right, column.Bottom - 11 * u);
        g.FillRectangle(silver, panel);
        ChannelDial(g, new Point(panel.X + panel.Width / 2, panel.Y + panel.Height * 6 / 10), Math.Min(panel.Width, panel.Height) * 2 / 5);
        Knob(g, new Point(column.X + column.Width / 2, column.Bottom - 5 * u), 4 * u, Color.FromArgb(170, 50, 40));

        int below = tube.Bottom + (front.Bottom - tube.Bottom) / 2;
        Color[] caps = [Color.FromArgb(170, 50, 40), Color.FromArgb(170, 50, 40), Color.FromArgb(40, 40, 40), Color.FromArgb(40, 40, 40)];
        for (int i = 0; i < caps.Length; i++) Knob(g, new Point(tube.X + 5 * u + 9 * u * i, below), 3 * u, caps[i]);
        using var font = new Font("Segoe UI", 2.6f * u, GraphicsUnit.Pixel);
        using var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        g.DrawString("SOLID STATE  |  COLOUR", font, silver, tube.Right, below, right);

        // the maker's plate under the tube, and the colour badge on the panel
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var plate = new Font("Segoe UI", 4f * u, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString("|  R O D A  |", plate, silver, tube.X + tube.Width / 2, below, middle);
        var badge = new Rectangle(panel.X + panel.Width / 2 - 6 * u, panel.Y + 3 * u, 12 * u, 6 * u);
        g.FillRectangle(black, badge);
        g.DrawString("COLOUR", font, silver, badge, middle);
    }

    private void Cabinet(Graphics g)
    {
        using (var wood = new LinearGradientBrush(ClientRectangle, Color.FromArgb(82, 55, 35), Color.FromArgb(46, 30, 19), 90f))
            g.FillRectangle(wood, ClientRectangle);
        using var grain = new Pen(Color.FromArgb(55, 0, 0, 0));
        var random = new Random(7);   // the same grain every time it is drawn
        int w = ClientSize.Width;
        for (int y = 0; y < ClientSize.Height; y += 3 + random.Next(4))
            g.DrawBezier(grain, 0, y, w / 3, y + random.Next(-4, 5), w * 2 / 3, y + random.Next(-4, 5), w, y);
    }

    private void ChannelDial(Graphics g, Point centre, int radius)
    {
        Knob(g, centre, radius, Black);
        using var font = new Font("Segoe UI", Math.Max(1f, radius / 4.5f), GraphicsUnit.Pixel);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int channel = 1; channel <= 12; channel++)
        {
            double a = channel * Math.PI / 6;
            g.DrawString(channel.ToString(), font, Brushes.White,
                centre.X + (float)(Math.Sin(a) * radius * 0.62), centre.Y - (float)(Math.Cos(a) * radius * 0.62), middle);
        }
        using var grip = new Pen(Silver, Math.Max(2f, radius / 6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(grip, centre.X - radius / 5, centre.Y - radius * 3 / 10, centre.X + radius / 5, centre.Y + radius * 3 / 10);
    }

    private static void Knob(Graphics g, Point centre, int radius, Color cap)
    {
        var ring = new Rectangle(centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius);
        if (ring.Width < 2) return;
        using (var metal = new LinearGradientBrush(ring, Color.WhiteSmoke, Color.FromArgb(110, 108, 102), 60f))
            g.FillEllipse(metal, ring);
        using var face = new SolidBrush(cap);
        g.FillEllipse(face, Rectangle.Inflate(ring, -radius / 4, -radius / 4));
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = Math.Clamp(2 * radius, 1, Math.Max(1, Math.Min(r.Width, r.Height)));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
