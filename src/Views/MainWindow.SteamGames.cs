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
            if (_games != null || _s?.Parts.GamesEngine != true || _demo || Environment.ProcessPath is not string exe) return _games;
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
    void SteamGamesOff() => _ = _games?.StopAll("Idle was turned off.");

    /// <summary>Every tick: CS2 opening stops CS2's idle, another account or Steam closed stops them all. Nothing when nothing runs.</summary>
    void WatchSteamGames()
    {
        if (_games == null || _games.Idling.Count == 0 && _games.Sessions.All(g => g.State is GameRunState.Stopped or GameRunState.Failed)) return;
        // InUseSteamId, not ActiveSteamId: today's Steam leaves ActiveUser at 0, and then only loginusers.vdf says who is signed in
        _ = _games.Tick(Steam.Cs2Running, Steam.InUseSteamId(), Steam.IsRunning);
    }

    /// <summary>
    /// Before the app opens CS2 (Join, Reopen): CS2's idle stops first, or Steam refuses to open the game next to its helper
    /// (<see cref="SteamGames.StopsBeforeCs2Opens"/>). Then a moment for Steam to see the helper gone.
    /// </summary>
    async Task StopCs2IdleBeforeLaunch()
    {
        if (_games == null) return;
        try { if (!await _games.StopBeforeCs2Opens()) return; }
        catch (Exception ex) { Log.Warn("Stopping CS2's idle before opening CS2: " + ex.Message); }
        Log.Info("CS2's idle stopped: CS2 is opening.");
        await Task.Delay(2000);
    }

    // ------------------------------------------------------------ The library (Idle and Achievements list the same games)

    /// <summary>The games of the account signed in to Steam, installed or not (null = not read yet); the account; when; why the last read failed.</summary>
    List<OwnedGame> _library;
    string _libraryFor, _libraryWhy;
    DateTime _libraryAt;
    Task _libraryRead;

    /// <summary>The list the pages show: the library read for the account Steam is on now; null while it is read the first time or
    /// for another account (the old account's games never show for the new one).</summary>
    List<OwnedGame> LibraryNow() => SteamLibrary.StillFor(_libraryFor, Steam.InUseSteamId()) ? _library : null;

    /// <summary>Reads the library when it's due (or <paramref name="force"/>: Refresh), one read at a time; the pages are drawn when it comes.</summary>
    void RefreshLibrary(bool force = false)
    {
        if (_demo || _libraryRead != null || Games is not SteamGames games) return;
        var inUse = Steam.InUseSteamId();
        if (!SteamLibrary.ReadAgain(force, _libraryWhy != null, _libraryFor, inUse, _libraryAt, DateTime.UtcNow)) return;
        var read = ReadLibrary(games, inUse);
        // a read that ended before its first wait (Steam closed) already cleared _libraryRead: it is never left set
        _libraryRead = read.IsCompleted ? null : read;
    }

    async Task ReadLibrary(SteamGames games, string inUse)
    {
        var dir = Steam.InstallDir();
        try
        {
            if (!Steam.IsRunning) throw new InvalidOperationException("Steam isn't running.");
            var (id, apps) = await games.ReadLibrary();
            // read again every 30 s with a page open: the same games keep the same list, so a big library isn't sorted and drawn again
            var old = _library;
            var list = await Task.Run(() => OwnedGames.ForAccount(apps, dir, id) is var l && OwnedGames.Same(old, l) ? old : l);
            if (id != _libraryFor) Log.Info($"Idle and Achievements: {Fmt.CountEn(list.Count, "game")} of the Steam account signed in.");
            (_library, _libraryFor, _libraryWhy) = (list, id, null);
        }
        catch (Exception ex)
        {
            _libraryWhy = SteamGames.OneLine(ex.Message) ?? "Steam didn't give the account's games.";
            // Without Steam's word: this PC's files of that account alone (never a game another account installed)
            if (inUse != null && !SteamLibrary.StillFor(_libraryFor, inUse))
                (_library, _libraryFor) = (await Task.Run(() => OwnedGames.FromLocal(dir, inUse)), inUse);
            Log.Warn("Idle and Achievements: couldn't read the Steam account's games (" + _libraryWhy + ").");
        }
        finally
        {
            _libraryAt = DateTime.UtcNow;
            _libraryRead = null;
            LibraryChanged();
        }
    }

    /// <summary>The library came: the open page shows it. Ticks of games the account doesn't have go (another account came in).</summary>
    void LibraryChanged()
    {
        if (PageIdle?.IsVisible == true)
        {
            var games = LibraryNow();
            // read again with nothing changed (the same list): Library's rows stay, so 50 000 games aren't filtered again every 30 s
            var same = _libraryWhy == null && LibraryStill(_idleGames, games);
            _idleGames = games;
            IdleKeepOwned(_idlePicked, _idleGames);
            ShowIdle(library: !same);
        }
        if (PageAchievements?.IsVisible == true && _achApp == 0) AchFillRecent();
    }

    /// <summary>The library read again is the one the page shows (ReadLibrary keeps the old list when nothing changed). An empty or
    /// missing one is never "still": its line (reading, Steam closed, no games) can change with the read.</summary>
    public static bool LibraryStill(List<OwnedGame> shown, List<OwnedGame> read) => read is { Count: > 0 } && ReferenceEquals(shown, read);

    /// <summary>Every tick with Idle or Achievements open: Steam on another account reads that account's library; a read that failed
    /// (Steam still signing in after a switch) is made again every <see cref="LibraryAgain"/> while Steam runs.</summary>
    void WatchLibrary()
    {
        if (_demo || _libraryRead != null || !(PageIdle?.IsVisible == true || PageAchievements?.IsVisible == true)) return;
        if (_libraryFor != null && !SteamLibrary.StillFor(_libraryFor, Steam.InUseSteamId())) RefreshLibrary();
        else if (_libraryWhy != null && Steam.IsRunning && DateTime.UtcNow - _libraryAt > LibraryAgain) RefreshLibrary();
    }

    static readonly TimeSpan LibraryAgain = TimeSpan.FromSeconds(20);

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
