using SRT.Core;

namespace SRT;

// Idle and Achievements: the engine (Core/Steam/Local) runs only with their part on (Settings.PartSteamGames, Settings > Pages,
// off from the start), and the app's own events stop it. The pages are MainWindow.Idle.cs and MainWindow.Achievements.cs.
public partial class MainWindow
{
    HelperLauncher _gamesLauncher;
    SteamGames _games;
    AchievementHistory _achievementHistory;

    /// <summary>The games engine, made the first time it's needed; null while Idle and Achievements are off.</summary>
    SteamGames Games
    {
        get
        {
            if (_games != null || _s?.PartSteamGames != true || _demo || Environment.ProcessPath is not string exe) return _games;
            _gamesLauncher = new HelperLauncher(exe);
            _games = new SteamGames(_gamesLauncher);
            _games.Changed += g =>
            {
                if (g.State is GameRunState.Stopped or GameRunState.Failed) Log.Info($"Steam game {g.AppId}: {g.Why}");
                else if (g.State == GameRunState.Running) Log.Info($"Steam game {g.AppId}: running{(g.Idle ? " (idle)" : "")}.");
                // a helper's thread may say it: Idle's rows change on the UI's
                Dispatcher.BeginInvoke(IdleGamesChanged);
            };
            Steam.BeforeClose = () => _games?.StopAll("Steam was closed by the app.") ?? Task.CompletedTask;
            return _games;
        }
    }

    AchievementHistory AchievementHistoryFile => _achievementHistory ??= AchievementHistory.Load(Paths.File(AchievementHistory.FileName));

    /// <summary>Idle and Achievements were turned off: the games the engine runs stop now (the helpers too).</summary>
    void SteamGamesOff() => _ = _games?.StopAll("Idle and Achievements were turned off.");

    /// <summary>Every tick: CS2 opening stops CS2's idle, another account or Steam closed stops them all. Nothing when nothing runs.</summary>
    void WatchSteamGames()
    {
        if (_games == null || _games.Idling.Count == 0 && _games.Sessions.All(g => g.State is GameRunState.Stopped or GameRunState.Failed)) return;
        _ = _games.Tick(Steam.Cs2Running, Steam.ActiveSteamId(), Steam.IsRunning);
    }

    /// <summary>The app is closing: every helper ends now (the job would end them anyway when the process goes).</summary>
    void StopSteamGames()
    {
        Steam.BeforeClose = null;
        try { _games?.Dispose(); } catch { }
        try { _gamesLauncher?.Dispose(); } catch { }
        _games = null;
        _gamesLauncher = null;
    }
}
