using SRT.Core;

namespace SRT;

// CS2's Game State Integration (Core/Steam/Cs2GameState.cs, Core/Steam/GsiServer.cs): the cfg in CS2's cfg folder, the server on
// 127.0.0.1 and the match it tells. The map goes to Discord's {map}, the score to {score} (its own switch, off by default), a match
// that starts stops the Idle, and Cs2GameState.Match tells the rest of the app. console.log stays the source of the server and the
// kicks: this only adds what it can't say (the map on Valve's servers, the mode, the round, the score, the start and the end).
public partial class MainWindow
{
    GsiServer _gsi;
    readonly MatchTracker _match = new();
    Cs2GameState.Saved _gsiSaved;
    /// <summary>The cs2.exe the cfg was written for (null: not yet, or to write again).</summary>
    string _gsiCfgFor;
    bool _gsiCfgBusy, _gsiCs2Was, _gsiOffDone;
    /// <summary>The switch was turned off (the cfg taken away) while a write was still running: that write's file goes too.</summary>
    bool _gsiCfgTakenAway;
    DateTime _gsiRetryAt;

    /// <summary>The switch on, not the demo, and a data folder the app can write to (the project's switch is asked in WatchGameState).</summary>
    bool GameStateWanted => !_demo && !Paths.ReadOnly && _s?.GameStateOn == true;

    /// <summary>
    /// CS2 is on a map, as its Game State Integration says: a match, or a community server whose mode keeps no phase CS2 names
    /// (deathmatch, retakes, surf…), which <see cref="MatchTracker"/> doesn't count as a match but is still a game, not the menu.
    /// </summary>
    bool OnMap => _match.InMatch || _match.Last?.Map != null;

    /// <summary>The score for Discord's {score}, while on a map.</summary>
    string GameScore => OnMap ? Cs2GameState.ScoreText(_match.Last) : null;

    /// <summary>When the match on now started (Discord's time can count from it); null outside a match.</summary>
    DateTime? _matchSince;

    /// <summary>The round and CS2's word for the mode, for Discord's {round} and {gamemode}, while on a map.</summary>
    int? GameRound => OnMap ? _match.Last?.Round : null;
    string GameModeNow => OnMap ? _match.Last?.Mode : null;

    /// <summary>CS2 posted at least once since it opened: its Game State Integration works this run.</summary>
    bool _gsiHeard;

    /// <summary>
    /// The cfg was written while CS2 was already open: CS2 reads it only when it starts, so until it is restarted the map, the match and
    /// where you are come only from console.log. The Discord page says so (DcShowState).
    /// </summary>
    bool _gsiNeedsRestart;

    /// <summary>Every tick: the server up, the cfg written once per CS2 start, and a match that ends when CS2 closes or goes quiet.</summary>
    void WatchGameState()
    {
        if (!GameStateWanted)
        {
            // Turned off (by you or the project): the port closes and the cfg goes, once
            if (!_gsiOffDone) StopGameState(removeCfg: !_demo && !Paths.ReadOnly);
            return;
        }
        if (ProjectSwitches.Off(ProjectSwitch.GameState) != null) { if (!_gsiOffDone) StopGameState(removeCfg: true); return; }   // turned off by the project (Core/RemoteConfig.cs)
        _gsiOffDone = false;
        var now = DateTime.UtcNow;
        if (_gsi == null && now >= _gsiRetryAt) StartGameState(now);
        if (_gsi == null) return;
        var cs2 = Steam.Cs2Running;
        if (cs2 && !_gsiCs2Was) { _gsiCfgFor = null; _gsiNeedsRestart = false; }   // each CS2 start: the cfg checked again (an update or a verify can take it away), and read by this CS2
        _gsiCs2Was = cs2;
        if (_gsiCfgFor == null && !_gsiCfgBusy) WriteGameStateCfg();
        foreach (var e in _match.Tick(now, cs2)) OnMatch(e);
    }

    void StartGameState(DateTime now)
    {
        try
        {
            _gsiSaved ??= Cs2GameState.Load(Paths.File(Cs2GameState.FileName));
            try { _gsi = GsiServer.Start(_gsiSaved.Port, _gsiSaved.Token, OnGameStatePost, OnGameStateRefused); }
            catch (System.Net.Sockets.SocketException)
            {
                // The port is taken (another program, or Windows keeps it): one the system picks, and the cfg says the new one
                _gsi = GsiServer.Start(0, _gsiSaved.Token, OnGameStatePost, OnGameStateRefused);
                Log.Info($"Game State Integration: port {_gsiSaved.Port} is taken, so it listens on {_gsi.Port}. CS2 uses it from its next start.");
                _gsiSaved.Port = _gsi.Port;
            }
            Store.Save(Paths.File(Cs2GameState.FileName), _gsiSaved);
            _gsiCfgFor = null;
        }
        catch (Exception ex)
        {
            _gsi?.Dispose();
            _gsi = null;
            _gsiRetryAt = now.AddMinutes(5);
            Log.WarnOnce("gsi-start", "Game State Integration couldn't start (" + ex.Message + "). The app tries again in 5 minutes.");
        }
    }

    /// <summary>Writes the cfg off the window's thread (Steam's folders, maybe a slow disk), then notes where.</summary>
    void WriteGameStateCfg()
    {
        _gsiCfgBusy = true;
        _gsiCfgTakenAway = false;
        var saved = _s.Cs2Path;
        var text = Cs2GameState.CfgText(_gsi.Port, _gsiSaved.Token);
        Task.Run(() =>
        {
            var exe = Steam.FindCs2(saved);
            var dir = Cs2GameState.CfgDir(exe);
            var wrote = Cs2GameState.WriteCfg(dir, text, out var error);
            return (exe, dir, wrote, error);
        }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _gsiCfgBusy = false;
            if (_gsi == null)
            {
                // Turned off while this write ran: the removal may have gone first, so the file just written goes now
                if (_gsiCfgTakenAway && t.IsCompletedSuccessfully && t.Result.wrote is Cs2GameState.Wrote.Written or Cs2GameState.Wrote.Same && t.Result.dir is string written)
                    _ = Task.Run(() => Cs2GameState.RemoveCfg(written, out _));
                return;
            }
            // Tried once per CS2 start, whatever happened: CS2 not found yet or a write that failed waits for the next start, not the next tick
            _gsiCfgFor = t.IsCompletedSuccessfully ? t.Result.exe ?? "" : "";
            if (!t.IsCompletedSuccessfully) { Log.WarnOnce("gsi-cfg", "Game State Integration: couldn't write " + Cs2GameState.CfgName + " (" + t.Exception?.GetBaseException().Message + ")."); return; }
            var (_, dir, wrote, error) = t.Result;
            if (wrote == Cs2GameState.Wrote.NoFolder) return;
            if (wrote is Cs2GameState.Wrote.Written or Cs2GameState.Wrote.Same && !_gsiSaved.Cfgs.Contains(dir, StringComparer.OrdinalIgnoreCase))
            {
                _gsiSaved.Cfgs.Add(dir);
                try { Store.Save(Paths.File(Cs2GameState.FileName), _gsiSaved); } catch (Exception ex) { Log.WarnOnce("gsi-save", "Couldn't save game-state.json (" + ex.Message + ")."); }
            }
            if (wrote == Cs2GameState.Wrote.Written)
            {
                _gsiNeedsRestart = Steam.Cs2Running && !_gsiHeard;   // an older cfg of ours CS2 already read keeps working (same port and token)
                Log.Info("Game State Integration: " + Cs2GameState.CfgName + " written in CS2's cfg folder"
                    + (_gsiNeedsRestart ? "; CS2 reads it at its next start: restart CS2 to have the map and the match on Discord now." : "."));
            }
            else if (wrote is Cs2GameState.Wrote.Linked or Cs2GameState.Wrote.Failed)
                Log.WarnOnce("gsi-cfg", "Game State Integration: couldn't write " + Cs2GameState.CfgName + " (" + error + "). The map and score come only from console.log.");
        }));
    }

    /// <summary>The port closes and the match is forgotten; <paramref name="removeCfg"/>: the cfg goes too (the switch turned off).</summary>
    void StopGameState(bool removeCfg)
    {
        _gsiOffDone = true;
        _gsi?.Dispose();
        var was = _gsi != null;
        _gsi = null;
        _gsiCfgFor = null;
        _gsiNeedsRestart = false;   // nothing is read from CS2 any more: "Restart CS2" would ask for a restart that changes nothing
        foreach (var e in _match.Reset("Game State Integration turned off")) OnMatch(e);
        if (!removeCfg) return;
        _gsiCfgTakenAway = true;
        var saved = _s?.Cs2Path;
        var file = Paths.File(Cs2GameState.FileName);
        if (!was && !File.Exists(file)) return;   // never ran here: nothing of it to take away
        Task.Run(() => Cs2GameState.RemoveAll(file, Steam.FindCs2(saved))).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is string left) Log.Warn("Game State Integration: " + Cs2GameState.CfgName + " stayed: " + left);
            else if (t.IsCompletedSuccessfully) Log.Info("Game State Integration off: " + Cs2GameState.CfgName + " taken out of CS2's cfg folder.");
        });
    }

    /// <summary>A POST CS2 sent with the token (a worker thread): to the window's thread, where the match is followed.</summary>
    void OnGameStatePost(GameSnapshot s) => Dispatcher.BeginInvoke(() =>
    {
        if (_gsi == null) return;
        _gsiHeard = true;
        _gsiNeedsRestart = false;   // CS2 talks: it has read the cfg
        foreach (var e in _match.Feed(s, DateTime.UtcNow)) OnMatch(e);
    });

    /// <summary>A request refused (no token, too big, not POST…): the Log says it once per reason, never what was in it.</summary>
    static void OnGameStateRefused(string why)
    {
        if (why == "wrong token") _gsiWrongToken = true;
        if (GsiServer.RefusedLine(why, _gsiWrongToken) is string line) Log.WarnOnce("gsi-refused-" + why, line);
    }

    /// <summary>CS2 sent an older cfg's token this run: the retries that follow aren't said again.</summary>
    static volatile bool _gsiWrongToken;

    void OnMatch(MatchEvent e)
    {
        switch (e.Kind)
        {
            case MatchEventKind.Started:
                _matchSince = DateTime.UtcNow;
                _joinedAt = DateTime.Now;
                if (e.State.Map != null) _cs2Map = DiscordText.MapAfterJoin(e.State.Map);
                Log.Info(Cs2GameState.LogLine(e));
                StopIdleForMatch();
                break;
            case MatchEventKind.Changed:
                if (e.State.Map != null) _cs2Map = DiscordText.MapAfterJoin(e.State.Map);
                break;
            case MatchEventKind.Ended:
                _matchSince = null;
                Log.Info(Cs2GameState.LogLine(e));
                if (e.Why is "back in the menu" or "CS2 closed") _cs2Map = null;
                break;
        }
        Cs2GameState.Raise(e);
        if (e.Kind is MatchEventKind.Started or MatchEventKind.Ended)
            // any program on the PC can imitate CS2 here: marked, so nothing that touches the IP, the account or the firewall runs on it alone
            AutoRaise(new AutoEvent(e.Kind == MatchEventKind.Started ? AutoTrigger.MatchStarted : AutoTrigger.MatchEnded, DateTime.Now) { Unverified = true });
    }

    /// <summary>A match started: the games idling stop (Steam would count them while you play, and they take the PC's time).</summary>
    void StopIdleForMatch()
    {
        if (_games == null) return;
        var stop = Cs2GameState.IdleToStop(_games.Sessions);
        if (stop.Count == 0) return;
        Log.Info($"Idle: {Fmt.CountEn(stop.Count, "game")} stopped because a CS2 match started.");
        foreach (var app in stop) _ = _games.Stop(app, Cs2GameState.IdleStopWhy);
    }

    /// <summary>
    /// Settings > Steam and CS2 > CS2 > Read live match data from CS2 (GameStateOn). Applied at once, not at the next tick: off closes
    /// the port and takes the cfg out of CS2's cfg folder, on starts listening and writes it again. Turned off by the project, the
    /// switch keeps your choice and says so.
    /// </summary>
    void GameStateBox_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        _s.GameStateOn = GameStateBox.IsChecked == true;
        SaveSettings();
        Log.Info(_s.GameStateOn ? "Read live match data from CS2 on: the app writes its file in CS2's cfg folder and listens on 127.0.0.1."
            : "Read live match data from CS2 off: the app stops listening and takes its file out of CS2's cfg folder.");
        if (_s.GameStateOn && ProjectSays(ProjectSwitch.GameState)) return;
        WatchGameState();
    }
}
