// Shared Roda-Look WPF dialog styling for Spoke-Fruor's standalone windows (45-degree DecoBorder frames, dark walnut
// titlebars, high-contrast typography, and crisp accent buttons matching Roda's Media room dialogs).
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Roda.Common;

namespace Fruor;

internal static class FruorTheme
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public static readonly Brush Bg = Freeze(255, 22, 24, 28);
    public static readonly Brush Surface = Freeze(255, 29, 32, 38);
    public static readonly Brush InputBg = Freeze(255, 17, 19, 23);
    public static readonly Brush BorderLine = Freeze(255, 62, 68, 78);
    public static readonly Brush Accent = Freeze(255, 82, 206, 238);
    public static readonly Brush AccentBg = Freeze(255, 24, 88, 112);
    public static readonly Brush Gold = Freeze(255, 255, 198, 86);
    public static readonly Brush Text = Freeze(255, 238, 240, 244);
    public static readonly Brush Muted = Freeze(255, 154, 162, 174);

    public static SolidColorBrush Freeze(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    public static void StyleWindow(Window w, string title, double width, double height)
    {
        w.Title = title;
        w.Width = width;
        w.Height = height;
        w.Background = Bg;
        w.Foreground = Text;
        w.FontFamily = new FontFamily("Segoe UI");
        w.FontSize = 13;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.SourceInitialized += (_, _) =>
        {
            nint hwnd = new WindowInteropHelper(w).Handle;
            int dark = 1, cap = 0x001B293C, txt = 0x00D4DCE6;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref cap, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref txt, sizeof(int));
        };
    }

    public static DecoBorder Card(UIElement child, Thickness? padding = null) => new()
    {
        Background = Surface,
        BorderBrush = BorderLine,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5),
        Padding = padding ?? new Thickness(12),
        Child = child,
    };

    // Roda-Look's buttons in this program's colours.
    private static readonly ResourceDictionary Buttons = new()
    {
        MergedDictionaries = { new ResourceDictionary { Source = new Uri("/fruor;component/Roda-Look/Buttons.xaml", UriKind.Relative) } },
        ["RodaBarText"] = Text, ["RodaBarLine"] = BorderLine, ["RodaBarAmber"] = Accent, ["RodaAccent"] = Accent,
        ["RodaBarRise"] = Surface, ["MenuHeaderButtonRaised"] = Freeze(255, 44, 49, 58), ["MenuHeaderButtonSunken"] = AccentBg,
    };

    public static Button Btn(string text, Action onClick, bool accent = false) => Btn(text, onClick, accent ? "RodaButtonHot" : "RodaButton");

    /// <summary>One of a set of views; <see cref="Choose"/> marks the one shown.</summary>
    public static Button Tab(string text, Action onClick) => Btn(text, onClick, "RodaSegment");

    public static void Choose(Button tab, bool chosen) => tab.Tag = chosen ? "sel" : null;

    private static Button Btn(string text, Action onClick, string style)
    {
        var b = new Button { Resources = Buttons, Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
        b.SetResourceReference(FrameworkElement.StyleProperty, style);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static TextBox Box(string initial = "", double width = double.NaN) => new()
    {
        Text = initial,
        Width = width,
        Background = InputBg,
        Foreground = Text,
        CaretBrush = Accent,
        BorderBrush = BorderLine,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(7, 4, 7, 4),
    };

    public static PasswordBox PassBox(string initial = "")
    {
        var pb = new PasswordBox
        {
            Background = InputBg,
            Foreground = Text,
            CaretBrush = Accent,
            BorderBrush = BorderLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 4, 7, 4),
        };
        if (!string.IsNullOrEmpty(initial)) pb.Password = initial;
        return pb;
    }

    public static ListBox List() => new()
    {
        Background = InputBg,
        Foreground = Text,
        BorderBrush = BorderLine,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(2),
    };

    public static ComboBox Combo() => new()
    {
        Background = Surface,
        Foreground = Brushes.Black,
        Padding = new Thickness(6, 4, 6, 4),
    };

    public static TextBlock Label(string text, bool muted = false, bool bold = false, double size = 12.5) => new()
    {
        Text = text,
        Foreground = muted ? Muted : Text,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static string? AskText(Window? owner, string title, string prompt, string initial = "")
    {
        var dlg = new Window
        {
            Owner = owner,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
        };
        StyleWindow(dlg, title, 460, 175);
        var box = Box(initial);
        var stack = new StackPanel { Margin = new Thickness(14) };
        stack.Children.Add(Label(prompt, muted: true));
        box.Margin = new Thickness(0, 6, 0, 14);
        stack.Children.Add(box);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button ok = Btn("OK", () => dlg.DialogResult = true, accent: true);
        ok.IsDefault = true;
        Button cancel = Btn("Cancel", () => dlg.DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0);
        row.Children.Add(ok);
        row.Children.Add(cancel);
        stack.Children.Add(row);
        dlg.Content = Card(stack, new Thickness(2));
        dlg.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dlg.ShowDialog() == true ? box.Text.Trim() : null;
    }
}
