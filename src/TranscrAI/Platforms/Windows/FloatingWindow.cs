using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Xaml = Microsoft.UI.Xaml;

namespace TranscrAI.WinUI;

// A second MAUI workspace would share the main window's navigation and focus.
// These are independent WinUI tool windows, also while the workspace is minimized.
internal sealed partial class FloatingWindow
{
    private const int Style = -16;
    private const int ExtendedStyle = -20;
    private const int DialogFrame = 0x00400000;
    private const int WindowEdge = 0x00000100;
    private const int NoActivate = 0x08000000;
    private const int ToolWindow = 0x00000080;
    private const int TaskbarWindow = 0x00040000;
    private readonly nint _handle;
    private readonly Xaml.Window _window = new();
    private bool _closing;
    private AppWindow App => _window.AppWindow;
    internal Rectangle Bounds { get; private set; }
    internal bool Visible => App.IsVisible;

    internal unsafe FloatingWindow(string title, Xaml.FrameworkElement content, Xaml.Media.Brush surface,
        Action dismiss, Action? deactivated = null)
    {
        _window.Title = title;
        // The native region and XAML's antialiased corners don't cover exactly
        // the same pixels. Paint the entire client area behind the control.
        _window.Content = new Xaml.Controls.Grid { Background = surface, Children = { content } };
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        var presenter = (OverlappedPresenter)App.Presenter;
        presenter.IsMaximizable = presenter.IsMinimizable = presenter.IsResizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        // The non-resizable presenter can leave a three-pixel dialog frame
        // even with HasBorder=false. The whole surface must be client area.
        SetWindowLong(_handle, Style, GetWindowLong(_handle, Style) & ~DialogFrame);
        // Show(false) and WS_EX_NOACTIVATE cover normal show/click behaviour.
        // Windows can still request activation (e.g. focus follows mouse).
        // WS_EX_TOOLWINDOW excludes both the taskbar and Alt+Tab, including
        // desktops where AppWindow.IsShownInSwitchers isn't implemented.
        var style = GetWindowLong(_handle, ExtendedStyle) & ~(WindowEdge | TaskbarWindow);
        SetWindowLong(_handle, ExtendedStyle, style | NoActivate | ToolWindow);
        SetWindowSubclass(_handle, &KeepFocus, 1, 0);
        _window.Activated += (_, e) =>
        {
            if (!_closing && e.WindowActivationState == Xaml.WindowActivationState.Deactivated)
                deactivated?.Invoke();
        };
        App.Closing += (_, e) =>
        {
            if (_closing)
                return;
            e.Cancel = true;
            dismiss();
        };
    }

    [UnmanagedCallersOnly]
    private static unsafe nint KeepFocus(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        const uint mouseActivate = 0x0021, pointerActivate = 0x024B, nonClientDestroy = 0x0082;
        if (message is mouseActivate or pointerActivate)
            return 3; // MA_NOACTIVATE / PA_NOACTIVATE: deliver the click and keep the original caret.
        if (message == nonClientDestroy)
            RemoveWindowSubclass(window, &KeepFocus, id);
        return DefSubclassProc(window, message, wParam, lParam);
    }

    internal static FloatingPlacement Placement(Xaml.Window owner, Point? position)
    {
        var display = position is { } p
            ? DisplayArea.GetFromPoint(new PointInt32(p.X, p.Y), DisplayAreaFallback.Nearest)
            : DisplayArea.GetFromWindowId(owner.AppWindow.Id, DisplayAreaFallback.Nearest);
        var screen = display.OuterBounds;
        var work = display.WorkArea;
        var monitor = Microsoft.UI.Win32Interop.GetMonitorFromDisplayId(display.DisplayId);
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
        return FloatingPlacement.ForDisplay(new Rectangle(screen.X, screen.Y, screen.Width, screen.Height),
            new Rectangle(work.X, work.Y, work.Width, work.Height), scale);
    }

    // WinUI can queue several local pointer samples before MoveAndResize.
    // Combining those with the *new* window origin counts movement twice.
    internal static Point? ScreenPointer(Microsoft.UI.Input.PointerPoint point)
    {
        if (point.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            return GetCursorPos(out var cursor) != 0 ? cursor.Position : null;
        return GetPointerInfo(point.PointerId, out var info) != 0 ? info.PixelLocation.Position : null;
    }

    internal void Show(Rectangle bounds, int radius)
    {
        if (Bounds != bounds)
        {
            var resize = Bounds.Size != bounds.Size;
            Bounds = bounds;
            var target = new RectInt32(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            if (resize)
                App.MoveAndResize(target);
            else
                App.Move(new PointInt32(bounds.Left, bounds.Top));
            // Moving across monitors can apply an extra WM_DPICHANGED resize.
            var actual = App.Size;
            if (actual.Width != bounds.Width || actual.Height != bounds.Height)
            {
                App.MoveAndResize(target);
                resize = true;
            }
            if (resize)
            {
                // Clip both rendering and hit testing, including the corners
                // of the launcher. Windows owns the region after success.
                var region = CreateRoundRectRgn(0, 0, bounds.Width + 1, bounds.Height + 1, 2 * radius, 2 * radius);
                if (region != 0 && SetWindowRgn(_handle, region, 1) == 0)
                    DeleteObject(region);
            }
        }
        if (!Visible)
            App.Show(false);
    }

    internal void Activate() => _window.Activate();

    internal void Hide()
    {
        if (Visible)
            App.Hide();
    }

    internal void Close()
    {
        _closing = true;
        _window.Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        internal int X, Y;
        internal readonly Point Position => new(X, Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        internal uint Type, Id, Frame, Flags;
        internal nint Device, Target;
        internal NativePoint PixelLocation, HimetricLocation, RawPixelLocation, RawHimetricLocation;
        internal uint Time, HistoryCount;
        internal int InputData;
        internal uint KeyStates;
        internal ulong PerformanceCount;
        internal uint ButtonChangeType;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out NativePoint point);
    [LibraryImport("user32.dll")]
    private static partial int GetPointerInfo(uint id, out PointerInfo info);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong(nint window, int index, int value);
    [LibraryImport("comctl32.dll")]
    private static unsafe partial int SetWindowSubclass(nint window,
        delegate* unmanaged<nint, uint, nuint, nint, nuint, nuint, nint> callback, nuint id, nuint data);
    [LibraryImport("comctl32.dll")]
    private static unsafe partial int RemoveWindowSubclass(nint window,
        delegate* unmanaged<nint, uint, nuint, nint, nuint, nuint, nint> callback, nuint id);
    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(nint window, nint region, int redraw);
    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint handle);
}
