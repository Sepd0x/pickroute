using System.Windows;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// The notice of a newer version (Core/UpdateNotice.cs decides where and when): asked when a check ends, on every tick and when the window
// comes to the front, so a version found while the app was hidden is still said.
public partial class MainWindow
{
    void SayNewVersion()
    {
        if (_demo || _updating || _removing || _closingDone || _sessionEnding || !UpdateNotice.Due(_s, AppInfo.Version)) return;
        var minimized = WindowState == WindowState.Minimized;
        var said = UpdateNotice.Say(_s, AppInfo.Version, UpdateRetry.InFront(IsVisible, IsActive, minimized), !IsVisible || minimized,
            () => CommandBusy || RegionGames.All.Any(g => g.IsRunning) || FullScreen.InFront(),
            text => Toast(text, Tone.Info), NewVersionBalloon, () => Telemetry.Count("upd_seen"));
        if (!said) return;
        // Off the window's thread, as the check's own save
        try
        {
            _ = Store.SaveInBackground(Paths.File(AppIds.Files.Settings), _s).ContinueWith(t => Log.Warn("Couldn't save that the new version was said: " + t.Exception?.GetBaseException().Message),
                TaskContinuationOptions.OnlyOnFaulted);
        }
        catch (Exception ex) { Log.Warn("Couldn't save that the new version was said: " + ex.Message); }
    }

    /// <summary>The Windows notification; it counts towards the few an hour like the rest (BalloonGate).</summary>
    bool NewVersionBalloon(string text)
    {
        if (_tray is not { Shown: true } || !_balloons.Allow(text, DateTime.Now) || !_tray.Balloon("Pickroute", text)) return false;
        Log.Info(Loc.En(text));
        return true;
    }

    /// <summary>The window came to the front: once Windows finished restoring it, and only after the start (the tick runs then).</summary>
    void NewVersionInFront()
    {
        if (_tick?.IsEnabled == true) Dispatcher.BeginInvoke(SayNewVersion, DispatcherPriority.Background);
    }
}
