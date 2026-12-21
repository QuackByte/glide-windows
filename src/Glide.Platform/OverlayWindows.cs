using Glide.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Glide.Platform;

/// <summary>Window styling for Glide's own overlays: tab bars, the on-screen display and the overview.</summary>
public static unsafe class OverlayWindows
{
    /// <summary>
    /// Keeps a window off the taskbar and Alt+Tab, optionally never activated by clicks (so a tab
    /// bar doesn't take focus from the app it belongs to), with Windows 11's rounded corners.
    /// </summary>
    public static void Configure(nint window, bool activates)
    {
        var hwnd = new HWND((void*)window);
        var style = (WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        if (!activates) style |= WINDOW_EX_STYLE.WS_EX_NOACTIVATE;
        PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)(uint)style);
        SetRounded(window, true);
    }

    /// <summary>Windows 11's rounded corners, or square ones.</summary>
    public static void SetRounded(nint window, bool rounded)
    {
        // DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_DONOTROUND = 1, DWMWCP_ROUND = 2.
        var corners = rounded ? 2 : 1;
        PInvoke.DwmSetWindowAttribute(new HWND((void*)window), (DWMWINDOWATTRIBUTE)33, &corners, sizeof(int));
    }

    /// <summary>
    /// Keeps a window right above another app's topmost one (the taskbar), whatever that one does in
    /// the z-order; 0 lets go. Windows destroys it with its owner: see <see cref="Exists"/>.
    /// </summary>
    public static void SetOwner(nint window, nint owner)
    {
        SetWindowLongPtr(window, -8 /* GWLP_HWNDPARENT */, owner);
        // HWND_TOPMOST = -1, HWND_NOTOPMOST = -2.
        PInvoke.SetWindowPos(new HWND((void*)window), new HWND((void*)(owner != 0 ? -1 : -2)), 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    public static bool Exists(nint window) => Native.Exists(new HWND((void*)window));

    /// <summary>
    /// Takes off the frame a borderless WinUI window still has (a dialog frame), which Windows draws
    /// as a light hairline around it, plainly visible on a dark or translucent bar.
    /// </summary>
    public static void HideBorder(nint window)
    {
        var hwnd = new HWND((void*)window);
        var style = (WINDOW_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        var frameless = style & ~(WINDOW_STYLE.WS_DLGFRAME | WINDOW_STYLE.WS_BORDER | WINDOW_STYLE.WS_THICKFRAME);
        if (frameless != style)
        {
            PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE, (int)(uint)frameless);
            PInvoke.SetWindowPos(hwnd, HWND.Null, 0, 0, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }
        // Windows 11's own border too. DWMWA_BORDER_COLOR = 34; DWMWA_COLOR_NONE = 0xFFFFFFFE.
        var none = 0xFFFFFFFEu;
        PInvoke.DwmSetWindowAttribute(hwnd, (DWMWINDOWATTRIBUTE)34, &none, sizeof(uint));
    }

    /// <summary>Moves a window to <paramref name="frame"/> (screen pixels) just above <paramref name="window"/> in z-order, without activating it.</summary>
    public static void PlaceAbove(nint overlay, Rect frame, WindowId window)
    {
        var hwnd = new HWND((void*)overlay);
        var above = PInvoke.GetWindow(Native.Hwnd(window), GET_WINDOW_CMD.GW_HWNDPREV);
        // Already right above it, or the window is at the top: either way, go to the top.
        var insertAfter = above == HWND.Null || above == hwnd ? HWND.Null /* HWND_TOP */ : above;
        PInvoke.SetWindowPos(hwnd, insertAfter, (int)frame.X, (int)frame.Y, (int)frame.Width, (int)frame.Height,
                             SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW);
    }

    /// <summary>The scale of the monitor showing most of <paramref name="area"/>.</summary>
    public static double ScaleAt(Rect area) =>
        Native.Monitors().OrderByDescending(m => m.WorkArea.Intersection(area) is { } overlap ? overlap.Width * overlap.Height : 0).FirstOrDefault()?.Scale ?? 1;

    /// <summary>The primary display's work area in pixels, and its scale.</summary>
    public static (Rect WorkArea, double Scale) PrimaryDisplay => Native.PrimaryDisplay();
}
