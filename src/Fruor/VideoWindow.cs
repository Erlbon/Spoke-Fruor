// Where a film's picture is drawn: a late-1960s walnut-and-chrome colour television cabinet (photorealistic studio
// front plate with no maker's name or mark; live video renders inside the recessed curved CRT opening). The set is a
// frame: the program that started Fruor works the picture.
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Fruor;

/// <summary>Hidden while only sound plays; it never takes the keyboard when it shows.</summary>
internal sealed class VideoWindow : Form
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    // Measured CRT glass opening inside Assets/tv-front.jpg (1248x832).
    private const float ScreenX = 0.1265f;
    private const float ScreenY = 0.1755f;
    private const float ScreenW = 0.5450f;
    private const float ScreenH = 0.6070f;
    private const float ScreenCornerFrac = 0.048f;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private static readonly Bitmap? FrontPlate = LoadPlate();

    private readonly Panel _picture = new() { BackColor = Color.Black };
    private Bitmap? _scaledCache;
    private Size _cacheSize;

    public new event Action? Closed;

    /// <summary>The window libVLC draws into.</summary>
    public nint Picture => _picture.Handle;

    public VideoWindow()
    {
        Text = "Roda deck";
        ClientSize = new Size(1110, 740);   // matches the 3:2 studio front plate
        MinimumSize = new Size(510, 340);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(46, 30, 19);
        Controls.Add(_picture);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Match the Windows 11 title bar to the walnut wood cabinet (silently ignored on older Windows).
        int dark = 1;
        int captionColor = 0x001B293C;   // COLORREF 0x00BBGGRR for warm dark walnut (#3C291B)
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
        if (disposing) _scaledCache?.Dispose();
        base.Dispose(disposing);
    }

    private Rectangle ScreenBounds => new(
        (int)Math.Round(ClientSize.Width * ScreenX),
        (int)Math.Round(ClientSize.Height * ScreenY),
        Math.Max(16, (int)Math.Round(ClientSize.Width * ScreenW)),
        Math.Max(16, (int)Math.Round(ClientSize.Height * ScreenH)));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        Rectangle screen = ScreenBounds;
        _picture.Bounds = screen;
        using GraphicsPath round = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), Math.Max(6f, screen.Height * ScreenCornerFrac));
        _picture.Region?.Dispose();
        _picture.Region = new Region(round);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0 || FrontPlate == null) return;
        if (_scaledCache == null || _cacheSize != ClientSize)
        {
            _scaledCache?.Dispose();
            _cacheSize = ClientSize;
            _scaledCache = new Bitmap(ClientSize.Width, ClientSize.Height);
            using Graphics g = Graphics.FromImage(_scaledCache);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(FrontPlate, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
        }
        e.Graphics.DrawImageUnscaled(_scaledCache, 0, 0);
    }

    private static Bitmap? LoadPlate()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fruor.Assets.tv-front.jpg");
        if (stream == null) return null;
        using var loaded = new Bitmap(stream);
        return new Bitmap(loaded);   // detached copy so the resource stream can close cleanly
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
