using System.Runtime.InteropServices;
using System.Text;

namespace SRT.Core;

/// <summary>
/// Whether the window in front fills its whole screen: a game (any game, not only the ones the app knows), a film, a presentation.
/// Nothing the app does by itself comes up over that.
/// </summary>
public static class FullScreen
{
    public readonly record struct Box(int Left, int Top, int Right, int Bottom);

    /// <summary>
    /// A window that covers its whole screen, exclusive or borderless. The desktop does too and isn't one. A maximized window leaves the
    /// taskbar out; with a taskbar that hides itself it counts, which only makes the app wait.
    /// </summary>
    public static bool Covers(Box window, Box screen, string windowClass) =>
        windowClass is not ("Progman" or "WorkerW" or "Shell_TrayWnd")
        && screen.Right > screen.Left && screen.Bottom > screen.Top
        && window.Left <= screen.Left && window.Top <= screen.Top && window.Right >= screen.Right && window.Bottom >= screen.Bottom;

    /// <summary>The window in front now covers its screen. False when Windows doesn't say.</summary>
    public static bool InFront()
    {
        try { return Front() is var h && h != IntPtr.Zero && Is(h); }
        catch { return false; }
    }

    /// <summary>The window in front now (the tests put their own, which is never on screen).</summary>
    public static Func<IntPtr> Front { get; set; } = GetForegroundWindow;

    public static bool Is(IntPtr window)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (IsIconic(window) || !GetWindowRect(window, out var r) || !GetMonitorInfoW(MonitorFromWindow(window, 2), ref info)) return false;   // 2: the nearest screen
        var name = new StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        return Covers(r, info.rcMonitor, name.ToString());
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public Box rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassNameW(IntPtr h, StringBuilder name, int size);
}
