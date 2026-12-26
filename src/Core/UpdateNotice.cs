namespace SRT.Core;

/// <summary>
/// The notice of a newer version, said where somebody can see it. It was a toast at the moment the check found the version, also with the
/// window in the notification area: nobody saw it, it counted as seen, and it never came again. Now a hidden window gets a Windows
/// notification, never over a game, and the toast waits for the window to be in front. Each of the two comes once per version, across
/// starts (<see cref="Settings.UpdateTold"/>, <see cref="Settings.UpdateToldByWindows"/>).
/// </summary>
public static class UpdateNotice
{
    public enum Step
    {
        /// <summary>No newer version, or its toast was already shown.</summary>
        Nothing,
        /// <summary>Not now: a game is on, the window is behind another one, or only the toast is left and the window is hidden.</summary>
        Wait,
        /// <summary>The toast, in the window.</summary>
        Toast,
        /// <summary>A Windows notification: the window is hidden or minimized.</summary>
        Windows,
    }

    /// <summary>There is a newer version whose toast hasn't been shown. Cheap: asked on every tick, before anything looks at the processes.</summary>
    public static bool Due(Settings s, string current) => s.CheckUpdates && Updater.IsNewer(s.UpdateLatest, current) && s.UpdateTold != s.UpdateLatest;

    /// <param name="inFront">Somebody is using the window (<see cref="UpdateRetry.InFront"/>).</param>
    /// <param name="away">The window is in the notification area or minimized.</param>
    /// <param name="busy">A game is open, something is in full screen, or a command runs (CS2 closes and opens again in the middle of one).
    /// Asked only when a Windows notification would come.</param>
    public static Step Next(Settings s, string current, bool inFront, bool away, Func<bool> busy) =>
        !Due(s, current) ? Step.Nothing
        : inFront ? Step.Toast
        : away && s.WindowsNotices && s.UpdateToldByWindows != s.UpdateLatest && !busy() ? Step.Windows
        : Step.Wait;

    /// <summary>
    /// Says it where <see cref="Next"/> picks, and only then notes it as said. True when the settings changed (then save).
    /// </summary>
    /// <param name="windows">Shows a Windows notification. False: it wasn't shown (no icon in the notification area, or too many this hour), so it is tried again.</param>
    /// <param name="seen">Called once per version, the first time it is shown in either place.</param>
    public static bool Say(Settings s, string current, bool inFront, bool away, Func<bool> busy, Action<string> toast, Func<string, bool> windows, Action seen)
    {
        var (v, first) = (s.UpdateLatest, s.UpdateToldByWindows != s.UpdateLatest);
        switch (Next(s, current, inFront, away, busy))
        {
            case Step.Toast:
                s.UpdateTold = v;   // first: a toast that fails isn't tried again on every tick
                toast(MainWindow.UpdateToast(v, s.UpdateLatestTest));
                break;
            case Step.Windows when windows(WindowsText(v, s.UpdateLatestTest)): s.UpdateToldByWindows = v; break;
            default: return false;
        }
        if (first) seen();
        return true;
    }

    /// <summary>What the Windows notification says: a click on it opens the window, where the toast says the rest.</summary>
    public static string WindowsText(string v, bool test) => test
        ? Loc.F("Test version {0} is out. Click here to open Pickroute and update.", v)
        : Loc.F("Pickroute {0} is available. Click here to open the app and update.", v);
}
