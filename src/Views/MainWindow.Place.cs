using System.Runtime.InteropServices;
using System.Windows;

namespace SRT;

// The window opens where it was last time (Settings.LastWindow): its size, its place and maximized, also on a second screen. A place on
// a screen that is gone (unplugged, or the screens changed) is left out and the window opens in the middle of the main screen, as before.
// Windows' own pixels (GetWindowPlacement and SetWindowPlacement): they hold across screens with different scales.
public partial class MainWindow
{
    /// <summary>A rectangle in Windows' pixels (a screen's work area, or the window's title bar).</summary>
    public readonly record struct PxRect(int L, int T, int R, int B);

    /// <summary>Set from the saved place in the constructor; applied once the window has its handle (OnSourceInitialized).</summary>
    WindowPlace _placeAtStart;

    /// <summary>A place to open at in the demo (the development build only); null everywhere else.</summary>
    WindowPlace _placeWanted = null;

    /// <summary>The window moved, changed size or was maximized since it opened: saved when it closes.</summary>
    bool _placeMoved;

    /// <summary>The place as it is now (also in the demo, which never saves it).</summary>
    WindowPlace _placeNow;

    /// <summary>The smallest saved window that still opens there: anything smaller is a broken file.</summary>
    const int PlaceMinW = 300, PlaceMinH = 200;

    /// <summary>
    /// The saved place opens again: a size that makes sense, and its title bar (the top 40 px) on the work area of a screen there is
    /// now, wide enough to grab it (160 px, or the whole window if it is narrower) and at least 20 px of its height.
    /// <paramref name="work"/> are the screens' work areas in screen pixels; <paramref name="dx"/>, <paramref name="dy"/> turn the saved
    /// place (workspace pixels, as GetWindowPlacement gives them: from the main screen's work area) into screen pixels.
    /// </summary>
    public static bool PlaceFits(WindowPlace p, IReadOnlyList<PxRect> work, int dx = 0, int dy = 0)
    {
        if (p == null || work == null) return false;
        var w = p.Right - p.Left;
        var h = p.Bottom - p.Top;
        if (w < PlaceMinW || h < PlaceMinH || w > 30000 || h > 30000) return false;
        var bar = new PxRect(p.Left + dx, p.Top + dy, p.Right + dx, p.Top + dy + 40);
        foreach (var a in work)
        {
            var ix = Math.Min(bar.R, a.R) - Math.Max(bar.L, a.L);
            var iy = Math.Min(bar.B, a.B) - Math.Max(bar.T, a.T);
            if (ix >= Math.Min(160, w) && iy >= 20) return true;
        }
        return false;
    }

    /// <summary>The place GetWindowPlacement gives (normal rectangle, show state and flags): maximized also while minimized from maximized.</summary>
    public static WindowPlace PlaceOf(int left, int top, int right, int bottom, int showCmd, int flags) =>
        new() { Left = left, Top = top, Right = right, Bottom = bottom, Maximized = showCmd == SW_SHOWMAXIMIZED || (showCmd == SW_SHOWMINIMIZED && (flags & WPF_RESTORETOMAXIMIZED) != 0) };

    public static bool SamePlace(WindowPlace a, WindowPlace b) =>
        a != null && b != null && a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom && a.Maximized == b.Maximized;

    /// <summary>
    /// In the constructor, with the settings read: a saved place that fits on a screen now opens there (no centring); maximized opens
    /// maximized, except when the app starts hidden in the notification area (it opens normal, at its place, when shown).
    /// </summary>
    void PlaceAtStart()
    {
        var p = _demo ? _placeWanted : _s?.LastWindow;
        if (p == null) return;
        try
        {
            var (work, dx, dy) = Screens();
            if (!PlaceFits(p, work, dx, dy)) return;
        }
        catch { return; }   // the screens couldn't be read: the window opens as it always did
        _placeAtStart = p;
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (p.Maximized && !_startHidden) WindowState = WindowState.Maximized;
    }

    /// <summary>With the handle: the window gets its saved normal rectangle before it is shown, then follows every move and resize.</summary>
    void PlaceWithHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (_placeAtStart is WindowPlace p)
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>(), showCmd = SW_HIDE, rcNormalPosition = new RECT { L = p.Left, T = p.Top, R = p.Right, B = p.Bottom } };
            SetWindowPlacement(hwnd, ref wp);
        }
        LocationChanged += (_, _) => RememberPlace(hwnd);
        SizeChanged += (_, _) => RememberPlace(hwnd);
        StateChanged += (_, _) => RememberPlace(hwnd);
    }

    void RememberPlace(IntPtr hwnd)
    {
        if (!IsLoaded || _removing) return;
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return;
        var now = PlaceOf(wp.rcNormalPosition.L, wp.rcNormalPosition.T, wp.rcNormalPosition.R, wp.rcNormalPosition.B, wp.showCmd, wp.flags);
        if (SamePlace(now, _placeNow)) return;
        _placeNow = now;
        if (_demo || _s == null || SamePlace(now, _s.LastWindow)) return;
        _s.LastWindow = now;
        _placeMoved = true;
    }

    /// <summary>The screens' work areas (screen pixels), and how far the main screen's work area is from 0,0 (workspace to screen).</summary>
    static (List<PxRect> Work, int Dx, int Dy) Screens()
    {
        var work = new List<PxRect>();
        int dx = 0, dy = 0;
        MonitorEnumProc each = (IntPtr m, IntPtr dc, IntPtr r, IntPtr data) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(m, ref mi))
            {
                work.Add(new PxRect(mi.rcWork.L, mi.rcWork.T, mi.rcWork.R, mi.rcWork.B));
                if ((mi.dwFlags & MONITORINFOF_PRIMARY) != 0) { dx = mi.rcWork.L - mi.rcMonitor.L; dy = mi.rcWork.T - mi.rcMonitor.T; }
            }
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, each, IntPtr.Zero);
        GC.KeepAlive(each);
        return (work, dx, dy);
    }

    const int SW_HIDE = 0, SW_SHOWMINIMIZED = 2, SW_SHOWMAXIMIZED = 3, WPF_RESTORETOMAXIMIZED = 2, MONITORINFOF_PRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO mi);
}
