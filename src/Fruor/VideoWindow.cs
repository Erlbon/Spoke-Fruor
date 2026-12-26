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
    private static readonly nint HwndTopmost = new(-1);
    private static readonly nint HwndNoTopmost = new(-2);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    // Measured CRT glass opening inside Assets/tv-front.jpg (1248x832).
    private const float ScreenX = 0.1265f;
    private const float ScreenY = 0.1755f;
    private const float ScreenW = 0.5450f;
    private const float ScreenH = 0.6070f;
    private const float ScreenCornerFrac = 0.048f;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly Bitmap? FrontPlate = LoadPlate();

    private readonly Panel _picture = new() { BackColor = Color.Black };
    private Bitmap? _scaledCache;
    private Size _cacheSize;
    private volatile string? _cropRatio = "4:3";
    private bool _fillScreen = true;
    private bool _fullscreen;
    private FormBorderStyle _savedBorder;
    private Rectangle _savedBounds;
    private FormWindowState _savedState;
    private readonly ToolStripMenuItem _fillItem = new("Fill CRT (crop bars)") { Checked = true };
    private readonly ToolStripMenuItem _fullItem = new("Fullscreen (F / double-click)");

    public new event Action? Closed;
    public event Action? PlayPauseRequested;

    /// <summary>The window libVLC draws into.</summary>
    public nint Picture => _picture.Handle;

    /// <summary>Current W:H aspect ratio of the curved CRT opening (or null when letterbox fit is chosen).</summary>
    public string? CropRatio => _cropRatio;

    public VideoWindow()
    {
        Text = "Roda deck";
        ClientSize = new Size(1110, 740);   // matches the 3:2 studio front plate
        MinimumSize = new Size(510, 340);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(46, 30, 19);

        var menu = new ContextMenuStrip();
        _fullItem.Click += (_, _) => ToggleFullscreen();
        _fillItem.Click += (_, _) => ToggleCrop();
        var closeItem = new ToolStripMenuItem("Close TV");
        closeItem.Click += (_, _) => Close();
        menu.Items.AddRange([_fullItem, _fillItem, new ToolStripSeparator(), closeItem]);

        ContextMenuStrip = menu;
        _picture.ContextMenuStrip = menu;
        DoubleClick += (_, _) => ToggleFullscreen();
        _picture.DoubleClick += (_, _) => ToggleFullscreen();
        Controls.Add(_picture);
    }

    private void ToggleCrop()
    {
        _fillScreen = !_fillScreen;
        _fillItem.Checked = _fillScreen;
        UpdateCrop();
    }

    private void UpdateCrop()
    {
        if (_fullscreen || !_fillScreen)
        {
            _cropRatio = null;
            return;
        }
        Rectangle screen = ScreenBounds;
        _cropRatio = $"{screen.Width}:{screen.Height}";
    }

    private void ToggleFullscreen()
    {
        if (_fullscreen)
        {
            _fullscreen = false;
            FormBorderStyle = _savedBorder;
            WindowState = _savedState;
            Bounds = _savedBounds;
        }
        else
        {
            _savedBorder = FormBorderStyle;
            _savedState = WindowState;
            _savedBounds = Bounds;
            _fullscreen = true;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
        }
        _fullItem.Checked = _fullscreen;
        PerformLayout();
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && _fullscreen) { ToggleFullscreen(); e.Handled = true; }
        else if (e.KeyCode == Keys.F) { ToggleFullscreen(); e.Handled = true; }
        else if (e.KeyCode == Keys.C) { ToggleCrop(); e.Handled = true; }
        else if (e.KeyCode == Keys.Space) { PlayPauseRequested?.Invoke(); e.Handled = true; }
        base.OnKeyDown(e);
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

    public void ShowPicture(bool wanted, bool raise) => BeginInvoke(() =>
    {
        if (wanted)
        {
            bool wasHidden = !Visible;
            if (wasHidden) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (wasHidden || raise) RaiseToFront();
        }
        else if (Visible)
        {
            Hide();
        }
    });

    /// <summary>Surfaces the TV cabinet above background/maximized windows without stealing keyboard focus or staying pinned on top.</summary>
    private void RaiseToFront()
    {
        const uint flags = SwpNoMove | SwpNoSize | SwpNoActivate;
        SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, flags);
        SetWindowPos(Handle, HwndNoTopmost, 0, 0, 0, 0, flags);
    }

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
        if (_fullscreen)
        {
            _picture.Bounds = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
            _picture.Region?.Dispose();
            _picture.Region = null;
            _cropRatio = null;
            return;
        }
        Rectangle screen = ScreenBounds;
        _picture.Bounds = screen;
        UpdateCrop();
        using GraphicsPath round = Rounded(new RectangleF(0, 0, screen.Width, screen.Height), Math.Max(6f, screen.Height * ScreenCornerFrac));
        _picture.Region?.Dispose();
        _picture.Region = new Region(round);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_fullscreen)
        {
            e.Graphics.Clear(Color.Black);
            return;
        }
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
