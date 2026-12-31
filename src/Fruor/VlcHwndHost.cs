// Native Win32 child HWND hosted inside WPF for libVLC video output, with optional rounded CRT corner clipping
// (SetWindowRgn) and mouse double-click / right-click forwarding back to the WPF VideoWindow.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Fruor;

internal sealed class VlcHwndHost : HwndHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;
    private const uint CsDblClks = 0x0008;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmEraseBkgnd = 0x0014;
    private const int BlackBrush = 4;

    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProc(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hWnd, nint hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRoundRectRgn(int x1, int y1, int x2, int y2, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int fnObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? moduleName);

    private static readonly object ClassLock = new();
    private static string? _registeredClass;
    private static WndProcDelegate? _sharedProc;
    private static readonly Dictionary<nint, VlcHwndHost> Instances = new();

    private nint _hwnd;
    private double _cornerRadiusDip;

    public nint VideoHandle => _hwnd;

    public event Action? DoubleClicked;
    public event Action? RightClicked;

    public void SetCornerRadius(double radiusDip)
    {
        if (Math.Abs(_cornerRadiusDip - radiusDip) < 0.25) return;
        _cornerRadiusDip = radiusDip;
        ApplyRegion();
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        string cls = EnsureClass();
        nint hInst = GetModuleHandle(null);
        _hwnd = CreateWindowEx(0, cls, "", WsChild | WsVisible | WsClipChildren | WsClipSiblings,
            0, 0, Math.Max(1, (int)ActualWidth), Math.Max(1, (int)ActualHeight),
            hwndParent.Handle, 0, hInst, 0);
        lock (ClassLock) Instances[_hwnd] = this;
        ApplyRegion();
        return new HandleRef(this, _hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        lock (ClassLock) Instances.Remove(hwnd.Handle);
        if (hwnd.Handle != 0) DestroyWindow(hwnd.Handle);
        _hwnd = 0;
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        ApplyRegion();
    }

    private void ApplyRegion()
    {
        if (_hwnd == 0) return;
        if (_cornerRadiusDip <= 0.5)
        {
            SetWindowRgn(_hwnd, 0, true);
            return;
        }
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int w = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        int h = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        int rx = Math.Max(2, (int)Math.Round(_cornerRadiusDip * 2 * dpi.DpiScaleX));
        int ry = Math.Max(2, (int)Math.Round(_cornerRadiusDip * 2 * dpi.DpiScaleY));
        nint rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, rx, ry);
        if (rgn != 0) SetWindowRgn(_hwnd, rgn, true);
    }

    private static string EnsureClass()
    {
        lock (ClassLock)
        {
            if (_registeredClass != null) return _registeredClass;
            _sharedProc = StaticWndProc;
            string name = "FruorVlcSurfaceHost";
            var wc = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                style = CsDblClks,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_sharedProc),
                hInstance = GetModuleHandle(null),
                hbrBackground = GetStockObject(BlackBrush),
                lpszClassName = name,
            };
            RegisterClassEx(ref wc);
            _registeredClass = name;
            return name;
        }
    }

    private static nint StaticWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmLButtonDblClk || msg == WmRButtonUp)
        {
            VlcHwndHost? host;
            lock (ClassLock) Instances.TryGetValue(hWnd, out host);
            if (host != null)
            {
                if (msg == WmLButtonDblClk) host.Dispatcher.BeginInvoke(() => host.DoubleClicked?.Invoke());
                else host.Dispatcher.BeginInvoke(() => host.RightClicked?.Invoke());
                return 0;
            }
        }
        if (msg == WmEraseBkgnd) return 1;
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }
}
