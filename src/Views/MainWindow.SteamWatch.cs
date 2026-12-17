using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using SRT.Core;

namespace SRT;

// Steam and CS2 seen from outside: Valve session (from the Steam log) and how CS2 exits
public partial class MainWindow
{
    readonly SteamLogWatcher _steamLog = new();
    /// <summary>Time (to the second) of the last IP change: until Steam logs on again after it, don't join.</summary>
    DateTime? _ipChangedAt;
    /// <summary>When the last Change IP started and ended (null: running, or none yet): a timeout CS2 writes just after it is the change's (LostToOwnChange).</summary>
    DateTime? _ipChangeStartAt, _ipChangeEndAt;
    readonly List<Process> _cs2Watched = new();
    /// <summary>Which CS2 exits get their one Log line (a STILL_ACTIVE "exit" isn't one).</summary>
    readonly Cs2Exits _cs2Exits = new();
    /// <summary>
    /// After a crash inside a server, that server keeps the old session. About 3 to 4 min later Steam
    /// tells it the session is over and it kicks the account with "No Steam logon", even if you already rejoined
    /// (measured: rejoining 2 min later got the kick; 3 min 25 s later did not). Until this time, don't return to the same server.
    /// </summary>
    static readonly TimeSpan AfterCrashWait = TimeSpan.FromMinutes(5);
    DateTime? _cs2CrashAt;
    string _cs2CrashServer;
    /// <summary>Opens and closes CS2, and remembers when the app closed it (that exit is not a crash).</summary>
    readonly Cs2Launch _cs2 = new();

    /// <summary>Steam has a Valve session and, if the IP changed, has already redone it on the new IP.</summary>
    /// <summary>
    /// Steam on the home network (Steam through the phone off) doesn't log on again when the phone's IP changes, and
    /// after 2 minutes without a new logon line the IP change no longer holds joins back (the log may just not show it).
    /// </summary>
    bool SteamReady => !Steam.IsRunning || (_steamLog.Online != false && (_ipChangedAt == null || !_s.SteamOnEgress
        || _steamLog.LastLogon >= _ipChangedAt || DateTime.Now - _ipChangedAt > TimeSpan.FromMinutes(2)));

    void WatchSteamLog()
    {
        foreach (var ev in _steamLog.Poll())
        {
            Diag.Write("steam-log", new { time = ev.Time.ToString("HH:mm:ss"), kind = ev.Kind, line = ev.Line });
            switch (ev.Kind)
            {
                case "dropped":
                    var why = Regex.Match(ev.Line, @"ConnectionDisconnected\('([^']*)'\)").Groups[1].Value;
                    Log.Warn($"Steam dropped from Valve at {ev.Time:HH:mm:ss} ({why})."
                        + (Steam.Cs2Running ? " If you were on a server, this is what causes the \"No Steam logon\" kick." : ""));
                    break;
                case "online":
                    Log.Ok($"Steam has a Valve session ({ev.Time:HH:mm:ss}).");
                    break;
                case "refused":
                    Log.Warn("Steam could not log on: " + ev.Line);
                    break;
            }
        }
    }

    /// <summary>
    /// Waits up to <paramref name="seconds"/> s for Steam to be ready. false = it was not.
    /// Steam's log doesn't always show the new login after an IP change; Steam holding its connections to Valve
    /// through the phone for 5 s in a row also counts (the old ones were cut when the IP changed).
    /// </summary>
    async Task<bool> WaitSteamReady(int seconds)
    {
        WatchSteamLog();
        if (SteamReady) return true;
        ShowProgress(Loc.T("Waiting for Steam to get a Valve session again…"));
        using var wait = CommandWait();
        var linked = 0;
        try
        {
            for (var i = seconds; i > 0; i--)
            {
                await Task.Delay(1000);
                if (CommandCancelled) return false;
                WatchSteamLog();
                if (SteamReady) { Log.Ok("Steam is ready: you can join without getting kicked."); return true; }
                var egress = _last?.Egress?.LocalIp;
                linked = egress != null && Net.ReadSteamLink().LocalIps.Contains(egress) ? linked + 1 : 0;
                if (linked >= 5)
                {
                    _ipChangedAt = null;
                    Log.Ok("Steam is connected to Valve through the phone (its log didn't show the new login, so the connection counts): you can join.");
                    return true;
                }
                ShowProgress(Loc.F("Waiting for Steam to get a Valve session again… {0} s", i));
            }
            return false;
        }
        finally { HideProgress(); }
    }

    /// <summary>
    /// After a Change IP that got an IP back: Steam's old connections are cut so it reconnects now, not in 30 s. With Steam through the
    /// phone only once Valve's blocks go through the phone again (<paramref name="steamRoutesOk"/>): they are off it until the new IP is
    /// checked, and cut before that, Steam reconnected through the home network in a second and stayed there.
    /// </summary>
    public static bool CutSteamAfterChange(bool gotIp, bool steamOnPhone, bool? steamRoutesOk) => gotIp && (!steamOnPhone || steamRoutesOk == true);

    /// <summary>After the IP changes: cuts Steam's old connections so it reconnects now, not in 30 s.</summary>
    void ResetSteamAfterIpChange()
    {
        if (!Steam.IsRunning) return;
        var link = Net.ReadSteamLink();
        var n = Net.ResetLink(link);
        Diag.Write("steam-reset", new { connections = n, total = link.Keys.Count });
        if (n > 0) Log.Info($"Closed {Fmt.CountEn(n, "old Steam connection")}. Steam reconnects on the new IP.");
    }

    // ------------------------------------------------------------ How CS2 exits

    static readonly Dictionary<uint, string> CrashCodes = new()
    {
        [0xC0000005] = "invalid memory access",
        [0xC0000409] = "stack corrupted",
        [0xC0000374] = "heap corrupted",
        [0xC000001D] = "illegal instruction",
        [0xC00000FD] = "stack exhausted",
        [0xC0000094] = "divide by zero",
        [0x80000003] = "forced stop (breakpoint)",
        [0xE06D7363] = "unhandled exception",
    };

    void WatchCs2Exit()
    {
        foreach (var p in Cs2Launch.Processes())
        {
            if (_cs2Watched.Any(w => w.Id == p.Id)) { p.Dispose(); continue; }
            try
            {
                var start = p.StartTime;
                // Its exit was written already, or its "exited" came while it still ran (it waits for CheckCs2Gone): not watched again,
                // or the Log got "closed with error 0x00000103" every 5 s
                if (!_cs2Exits.ShouldWatch(p.Id, start)) { p.Dispose(); continue; }
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) =>
                {
                    int? code = null;
                    try { code = p.ExitCode; } catch { }
                    Dispatcher.BeginInvoke(() => OnCs2Exit(p, code, start));
                };
                _cs2Watched.Add(p);
                if (_cs2Regions != null) RegionGameStarted(_cs2Regions, p.Id, start);
            }
            catch (Exception ex) { Log.Warn("Cannot watch CS2: " + ex.Message); p.Dispose(); }
        }
    }

    void OnCs2Exit(Process p, int? code, DateTime start)
    {
        var pid = p.Id;
        _cs2Watched.Remove(p);
        p.Dispose();
        // No real code while the same CS2 is still listed: no exit yet (Windows said STILL_ACTIVE), so no line; CheckCs2Gone waits for it
        var listed = (code is null or Cs2Exits.StillActive) && Cs2Listed(pid, start);
        // A second cs2.exe (opened by hand with CS2 already open) closes right away: CS2 is still open, so that isn't CS2 closing.
        // Only a cs2.exe with the game's window is CS2 open: one left on a "Source2 - Warning" box doesn't hold back the game's exit
        var others = !listed && Cs2OtherOpen(pid, start);
        var (report, real) = _cs2Exits.Exited(pid, start, code, listed, others);
        if (report) Cs2Closed(pid, real, start);
        else if (others) Diag.Write("cs2-exit-other", new { code, minutes = (int)(DateTime.Now - start).TotalMinutes });
    }

    /// <summary>The 5 s tick: a CS2 whose "exited" came while it still ran, gone from the list now, closed (one line, no code).</summary>
    void CheckCs2Gone()
    {
        if (!_cs2Exits.Waiting) return;
        foreach (var (pid, start) in _cs2Exits.Gone(Cs2Listed, Cs2OtherOpen)) Cs2Closed(pid, null, start);
    }

    /// <summary>Another cs2.exe than this id and start time still runs with the game's window (one Windows won't tell about counts
    /// as running). A cs2.exe with only a dialog box, or no window, isn't CS2 open.</summary>
    static bool Cs2OtherOpen(int pid, DateTime start)
    {
        var running = new List<(int Pid, DateTime? Start, bool Exited)>();
        foreach (var p in Cs2Launch.Processes())
            using (p)
            {
                DateTime? at = null;
                var exited = false;
                try { at = p.StartTime; } catch { }
                try { exited = p.HasExited; } catch { }
                running.Add((p.Id, at, exited));
            }
        HashSet<int> windows = null;
        return Cs2Exits.OthersOpen(pid, start, running, id => (windows ??= Cs2Launch.GameWindowPids()).Contains(id));
    }

    /// <summary>A cs2.exe with this id and start time is in the list now.</summary>
    static bool Cs2Listed(int pid, DateTime start)
    {
        var found = false;
        foreach (var p in Cs2Launch.Processes())
            using (p)
                try { found |= p.Id == pid && p.StartTime == start; } catch { }
        return found;
    }

    /// <summary>One CS2 closed: its one Log line (null code: Windows didn't give one, so no "error"), and what waited for it.</summary>
    void Cs2Closed(int pid, int? code, DateTime start)
    {
        if (_cs2Regions?.PendingPreset?.Pid == pid) _cs2Regions.PendingPreset = null;
        // Configs first: Latest change wins picks the account changed in game by its files, and a max ping written before it would
        // mark that account's machine file as the app's own (Written) and hide the change. The max ping then reads each file again.
        ConfigsCs2Closed();   // queued config copies, and Latest change wins (Configs page)
        FlushMaxPingQueue();   // the max ping the Regions page set while CS2 was open (Configs on or off)
        if (PageCrosshairs.IsVisible) ShowCrosshairs();   // "CS2 closed" on its title line, the crosshairs that waited are on
        var min = (int)(DateTime.Now - start).TotalMinutes;
        var hex = code == null ? "?" : $"0x{(uint)code.Value:X8}";
        var name = code is int c && CrashCodes.TryGetValue((uint)c, out var n) ? n : null;
        Diag.Write("cs2-exit", new { code, hex, reason = name, minutes = min });
        var on = CrashServer(_consoleServer, _kicks.OnValve, _s.LastServer, _s.LastServerAt, start);
        AutoRaise(new AutoEvent(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = Cs2ExitOf(_cs2.ClosedReason != null, code), Server = on });
        if (_cs2.ClosedReason is string why) Log.Info($"CS2 closed by {why} after {min} min.");
        else if (code == 0) Log.Info($"CS2 closed normally after {min} min.");
        else if (code == null) Log.Info($"CS2 closed after {min} min (Windows didn't give its exit code).");
        else
        {
            Log.Warn($"CS2 closed with error {hex}{(name != null ? $" ({name})" : "")} after {min} min. If it was a crash, use Copy all in Log and add it to your report.");
            if (min >= 1 && on != null)
            {
                _cs2CrashAt = DateTime.Now;
                _cs2CrashServer = on;
                var until = _cs2CrashAt.Value + AfterCrashWait;
                Log.Warn($"CS2 crashed. Do not rejoin {_cs2CrashServer} before {until:HH:mm}: the server still has the old session and kicks with \"No Steam logon\". Another server is fine right away.");
                Toast(Loc.F("CS2 crashed. Rejoin the same server only after {0} (another one is fine right away).", until.ToString("HH:mm")), false);
            }
            else Toast(Loc.F("CS2 closed with error {0}. Details are in the Log.", hex), false);
        }
    }

    /// <summary>
    /// The community server CS2 was on as it closed (the 5 min wait after a crash, and the crash automations' rejoin): the one its console
    /// said, else the last one joined through the app since this CS2 started. None on a Valve server (matchmaking has its own Reconnect),
    /// nor a server from an earlier session (the crash toast named yesterday's server, and the automation went back to it).
    /// </summary>
    public static string CrashServer(string consoleServer, bool onValve, string lastServer, DateTime? lastServerAt, DateTime cs2Start) =>
        onValve ? null : consoleServer ?? (lastServerAt is DateTime at && at >= cs2Start ? lastServer : null);

    /// <summary>If CS2 crashed on this server recently, asks and (if you want) waits. false = don't join.</summary>
    async Task<bool> WaitAfterCrash(ServerItem s)
    {
        if (_cs2CrashAt == null || s.Key != _cs2CrashServer) return true;
        var until = _cs2CrashAt.Value + AfterCrashWait;
        if (DateTime.Now >= until) return true;
        var wait = await Ask(Loc.T("CS2 crashed on this server recently"),
            Loc.F("CS2 crashed at {0} on {1}. The server still remembers your old session. If you rejoin now, it kicks you a few minutes later (\"No Steam logon\").", _cs2CrashAt.Value.ToString("HH:mm"), s.Title) + "\n\n" +
            Loc.F("Wait until {0} and join automatically? Another server is fine right away.", until.ToString("HH:mm:ss")), Loc.T("Wait and join"), Loc.T("Join now"));
        Diag.Write("wait-after-crash", new { server = s.Key, seconds = (int)(until - DateTime.Now).TotalSeconds, waited = wait });
        if (CommandCancelled) return false;
        if (!wait && !_dialogCancelClicked) return false;   // X or Escape: neither, so no join (joining now is what this question avoids)
        if (!wait) return true;
        ShowProgress(Loc.T("Waiting for the server to drop the old session…"));
        using var waiting = CommandWait();
        try
        {
            while (DateTime.Now < until)
            {
                if (CommandCancelled) return false;
                ShowProgress(Loc.F("Waiting for the server to drop the old session… {0}", Fmt.Left(until - DateTime.Now)));
                await Task.Delay(1000);
            }
        }
        finally { HideProgress(); }
        return true;
    }
}
