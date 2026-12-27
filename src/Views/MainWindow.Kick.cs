using System.Windows;
using SRT.Core;

namespace SRT;

// Kick or ban seen in CS2's console, "Change IP & rejoin" (button and its hotkey) and the switch (new IP, next account, rejoin)
public partial class MainWindow
{
    readonly ConsoleTail _cs2Console = new();
    readonly JoinWatch _joinWatch = new();
    DateTime _lastKickAt = DateTime.MinValue;
    KickKind _lastKickKind;
    DateTime? _cs2StartedAt, _cs2LogSeenAt;
    long _cs2LogLen = -1;
    bool _condebugHinted, _cs2LogOk, _rejoining;
    string _consoleServer;
    int _disconnectSamples;
    /// <summary>This CS2 got to its main menu (or a server) as its console says: a join sent before that gets lost while it loads.</summary>
    bool _cs2MenuSeen;

    /// <summary>Every tick while CS2 runs: new console lines, looking for a kick or ban.</summary>
    void WatchCs2Console()
    {
        if (_demo) return;
        if (!Steam.Cs2Running)
        {
            // Quit straight from a match: CS2 wrote its network summary as it closed, and no line comes after it
            if (_cs2StartedAt != null && Cs2ConsoleLog() is string last)
                foreach (var line in _cs2Console.ReadNew(last))
                    if (_netReport.Feed(line) is NetReport r) LogNetReport(r);
            if (_netReport.Flush() is NetReport pending) LogNetReport(pending);
            _cs2Console.Reset();
            _joinWatch.Reset();
            _consoleServer = null;   // a server from the last session is not where the next one goes
            _kicks.Forget();
            _cs2StartedAt = _cs2LogSeenAt = null;
            _cs2LogLen = -1;
            _cs2LogOk = _condebugHinted = false;
            _cs2MenuSeen = false;   // the next CS2 hasn't got to its menu yet
            _cs2Flags = null;
            _cs2FlagsAsked = false;
            // why the server automations don't run is said again for the next CS2 (said once for the app's run, it went quiet
            // in a later CS2 opened without its console)
            _watchSaid.Clear();
            _watchSaidFor = null;
            return;
        }
        _cs2StartedAt ??= Cs2Launch.StartedAt();
        // As soon as CS2 is seen, its command line says whether it writes console.log (each CS2 start is asked once)
        if (!_cs2FlagsAsked)
        {
            _cs2FlagsAsked = true;
            _cs2Flags = Cs2Launch.WritesConsole();
            if (_cs2Flags == false) OnCs2WithoutConsole();
        }
        var path = Cs2ConsoleLog();
        if (path == null) return;
        CheckCondebug(path);
        if (!_cs2Console.Reading(path)) CatchUpConsole(path);
        // One disconnect writes several lines, and the first one isn't always the clearest ("kicked", then the ban code):
        // the strongest of the batch counts, with the furthest the join got and what the server said just before.
        foreach (var line in _cs2Console.ReadNew(path))
        {
            if (_netReport.Feed(line) is NetReport report) LogNetReport(report);
            if (_joinWatch.Feed(line) is var (joined, map))
            {
                _cs2Map = DiscordText.MapAfterJoin(map);
                Cs2Console.RaiseJoined(joined, map);
            }
            // A try that a block may stop before "Connected to": the same check, told once per try (SameBlock)
            if (Cs2Console.TriedServer(line) is string tried) NoteBlocked(tried);
            NoteJoinLine(line);
            if (MatchRegion.Primary(line) is SdrPrimary route) CheckMatchRegion(route);
            if (Cs2Console.IsNoSteamLogon(line)) { NoteJoinRefused(KickKind.Steam, line, _consoleServer); OnNoSteamLogon(line); continue; }
            AutoConsoleSeen(line);   // a flagged player joining, as the server says it in the console: the automations fire at once
            var valveBefore = _kicks.OnValve;
            _kicks.Feed(line, DateTime.Now);
            _appJoin.ConsoleSaid(line);   // the menu or another server: the server the app opened is no longer where CS2 is (Discord)
            if (Cs2Console.IsConnectLine(line))
            {
                var serverBefore = _consoleServer;
                _consoleServer = _kicks.Server;
                // beta.13: CS2 joined a server (only how many times, never which one); the menu and local maps aren't one, nor the
                // same server again at its map change
                if (CountsAsJoin(line, serverBefore)) Telemetry.Count("join");
                // a kick or a crash before this join is no longer where you are (automations read it)
                if (Cs2Console.IsJoin(line)) _joinedAt = DateTime.Now;
                if (Cs2Console.IsJoin(line)) SteamRejoinOver();   // back in a game: a crash's or a kick's Restart Steam and rejoin isn't about now
                WarnBannedIpJoin(_consoleServer);
                if (_consoleServer != null) RejoinBack(_consoleServer);
                // You went to another server yourself: the retry on the full one stops, or it would pull you out of this one
                // A Valve match has no server key (null): it stops the retry too, or 15 s later the app pulled you out of it
                if (FullRetryStops(_fullServer, _consoleServer) || (_fullServer != null && _kicks.OnValve)) _fullServer = null;
                _cs2MenuSeen = true;   // the menu (loopback) or a server: a join sent now isn't lost
                // The same for a wait for a slot: a free slot later would join the server waited for and take you out of this game
                // (a Valve match: an abandon and its cooldown)
                if (_slotServer is { } waiting && SlotWaitStopsNow(waiting)) EndSlotWaitElsewhere(waiting.Key);
                // Game only kept CS2 away from a server not on the list: Connection says so (MainWindow.Blocked.cs), not "you joined"
                if (!NoteBlocked(_consoleServer))
                {
                    OfferAddJoined(_consoleServer);
                    OfferShareAfterJoin(_consoleServer);
                }
                if (_kicks.OnValve && !valveBefore) Log.Info("CS2 joined a Valve server: kicks and bans there are left alone.");
                continue;
            }
            if (!_kicks.OnValve && Cs2Console.Classify(line) == KickKind.None && Cs2Console.IsDisconnect(line) && _disconnectSamples++ < 40)
                Log.Info("CS2 console: " + Report.ConsoleSample(Cut(line), int.MaxValue));   // samples to learn the real format (never other players' names)
        }
        _consoleReadAt = DateTime.Now;
        if (_kicks.Take(DateTime.Now) is Disconnect d) { NoteJoinRefused(d.Kind, d.Line, d.Server); OnKicked(d); }
    }

    /// <summary>
    /// The tail's first read of this CS2 starts at the file's end. With CS2 already running (the app opened, or came back from an update,
    /// mid-match) where CS2 is comes from the last "Connected to" it wrote since it started: without it a Valve match's disconnect was
    /// taken as a community kick (its toast, the automations, a kick in the history). Only where it is: no kick, join or match from old lines.
    /// </summary>
    void CatchUpConsole(string path)
    {
        if (_cs2StartedAt is not DateTime since) return;
        if (Cs2Console.LastConnectSince(ConsoleTail.LastLines(path), since, DateTime.Now) is not string line) return;
        _cs2MenuSeen = true;
        _kicks.Feed(line, DateTime.Now);
        _joinWatch.Feed(line);
        _consoleServer = _kicks.Server;
        if (_kicks.OnValve) Log.Info("CS2 is on a Valve server: kicks and bans there are left alone.");
        else if (_consoleServer != null) Log.Info($"CS2 is on {_consoleServer} (from its console, before the app opened).");
    }

    readonly DisconnectTracker _kicks = new();
    readonly HashSet<string> _addOffered = new();

    /// <summary>
    /// A join for the stats: CS2 joined a server, and not the community server it was already on. At every map change of a community
    /// server (the same map loaded again after a match too) CS2 leaves it and connects to it again: that is no new join. Back from the
    /// menu to the same server is (the menu leaves no server).
    /// </summary>
    public static bool CountsAsJoin(string line, string serverBefore) =>
        Cs2Console.IsJoin(line) && (Cs2Console.ConnectedServer(line) is not string now || now != serverBefore);

    /// <summary>
    /// People know a server by its name, not its IP: CS2 joined a community server that isn't in your list, so the
    /// app offers to add it, once per server while the app is open. It never says the join was protected: a server outside the list
    /// goes through the home connection, or the phone only in Whole PC.
    /// </summary>
    public static bool OffersAdd(string server, IEnumerable<string> listed, ICollection<string> offered) =>
        server != null && !listed.Contains(server) && !offered.Contains(server);

    /// <summary><paramref name="home"/>: you play on the home connection on purpose (No phone, or protection off with the option), so no phone promise.</summary>
    public static string AddJoinedText(string server, bool home = false) => home ? Loc.F("You joined {0}, which isn't in your servers. Add it?", server)
        : Loc.F("You joined {0}, which isn't in your servers. Add it, to play it through the phone next time?", server);

    /// <summary>
    /// The notices about servers and the phone after something in CS2's console (add the server you joined, a kick's sound, toast and
    /// rejoin offer, No Steam logon, a banned IP): only with the phone features on. Off, the console is
    /// still read for the Log, the match line and the ban marks on Accounts, quietly.
    /// </summary>
    public static bool PhoneNotices(Parts parts, bool demo) => parts.Phone || demo;

    void OfferAddJoined(string server)
    {
        if (!PhoneNotices(_s.Parts, _demo)) return;   // Servers is off: nothing to add it to
        if (!OffersAdd(server, _servers.Select(x => x.Key), _addOffered)) return;
        _addOffered.Add(server);
        Toast(AddJoinedText(server, OnHome), Tone.Info, Loc.T("Add"), () => AddFromText(server));
    }

    readonly NetReportReader _netReport = new();
    bool _lagTipShown;

    /// <summary>
    /// CS2's network summary after each server, as one Log line with the IP the match went out on, so matches can be compared
    /// by the phone's place, its IP and the time.
    /// </summary>
    void LogNetReport(NetReport r)
    {
        // The home connection (No phone, or protection off, with or without the option): no phone IP and no phone tips
        var home = PingOnHome(_s.NoPhone, _protOn);
        var via = home ? "home connection" : "phone IP " + (_egressPublic ?? "not measured");
        var line = r.Line(via, _consoleServer);
        if (r.Laggy && !home) Log.Warn(line + " To lag less: " + NetReport.TipsEn(_last?.Egress?.IsWifi == true));
        else if (r.Laggy) Log.Warn(line); else Log.Info(line);
        // Once per start: after the match, not in it (the line above is in the Log every time).
        if (r.Laggy && !home && !_lagTipShown)
        {
            _lagTipShown = true;
            Toast(Loc.T("That match lagged on the phone's connection. ") + NetReport.Tips(_last?.Egress?.IsWifi == true), Tone.Info);
        }
        // The stats: Valve or community and the numbers in bands (never the server). A local map or the menu isn't a match.
        // A match on the home connection says so (m_home) and leaves the lag bands, which are about the phone
        if (_kicks.OnValve || _consoleServer != null) Telemetry.Match(r, _kicks.OnValve, home);
        Diag.Write("cs2-network", new { r.Seconds, r.PingP50, r.PingP95, r.JitterUp, r.JitterDown, r.UpLate, r.UpMissedLate, r.DownMissedLate, r.Dropped });
    }

    DateTime _noSteamLogonAt = DateTime.MinValue;

    /// <summary>The kick the app is there to prevent: said out loud once, never a ban mark or a new-IP offer.</summary>
    void OnNoSteamLogon(string line)
    {
        if (AppClock.Within(_noSteamLogonAt, DateTime.Now, TimeSpan.FromSeconds(20))) return;
        _noSteamLogonAt = DateTime.Now;
        var notices = PhoneNotices(_s.Parts, _demo);
        if (notices) NeedsYou(Tones.Kind.Alert);
        // Only the code that is "No Steam logon" is called that; Steam dropping or a VAC check that timed out is the same family
        var said = Cs2Console.SaysNoSteamLogon(line);
        Log.Warn((said ? "Kicked with \"No Steam logon\": Steam" : "The server dropped you because Steam")
            + " lost its session with Valve (it reconnected on another network, or after a crash). A new IP won't help. Console: " + Cut(line));
        Diag.Write("kick", new { kind = "no-steam-logon", line, server = _consoleServer });
        if (notices) SayNoSteamLogon(said);
    }
    /// <summary><paramref name="said"/> false: another code of the family (Steam dropped, the VAC check timed out), not "No Steam logon" itself.</summary>
    /// <param name="rejoin">It has the Restart Steam and rejoin button: what the click does, instead of telling you to wait.</param>
    public static string NoSteamLogonToast(bool home, bool said = true, bool rejoin = false) =>
        (!said ? Loc.T("Steam lost its session, so the server dropped you.")
            : rejoin ? Loc.T("Kicked with \"No Steam logon\".") : Loc.T("Kicked with \"No Steam logon\": Steam lost its session."))
        + (rejoin ? Loc.T(" Restarting Steam may help. Pickroute also closes and reopens CS2.")
            : home ? Loc.T(" Wait for Steam to reconnect (Checks), then join again.") : Loc.T(" Wait for Steam to reconnect through the phone (Checks), then join again."));

    /// <summary>Steam or VAC said no to the account; another PC logging in to it has its own words.</summary>
    public static string SteamRefusedToast(bool elsewhere) => elsewhere
        ? Loc.T("This account was logged in somewhere else, so Steam ended its session here. Log out there, then join again.")
        : Loc.T("Steam or VAC refused the connection. A new IP won't help: check the account.");

    /// <summary>The competitive cooldown: CS2 doesn't say how long, so Set time asks it (the rotation then skips the account).</summary>
    public static string CooldownToast(string name) => name == null
        ? Loc.T("CS2 says this account has a competitive cooldown. A new IP won't help.")
        : Loc.F("CS2 says {0} has a competitive cooldown. CS2 doesn't say for how long: Set time, and the rotation skips {0} until then.", name);

    /// <summary>A join refused before getting in, with no reason: not marked as a ban (a whitelist or Prime only server does it too).</summary>
    public static string RefusedJoinToast => Loc.T("The server refused the join without saying why. Not marked as a ban: it may let in only some players, or this account may be banned there.");

    /// <summary>
    /// One disconnect can come over two reads: within 20 s only something stronger still counts (a ban after a kick or a timeout).
    /// A full server after a new Join (<paramref name="joinedAt"/>) is a new refusal, so the wait for a slot goes on.
    /// </summary>
    public static bool SameDisconnect(KickKind lastKind, DateTime lastAt, KickKind kind, DateTime now, DateTime? joinedAt) =>
        AppClock.Within(lastAt, now, TimeSpan.FromSeconds(20)) && Cs2Console.Stronger(lastKind, kind) == lastKind && !(kind == KickKind.Full && joinedAt > lastAt);

    /// <summary>A timeout: the connection, not the admin. On the home connection there is no phone to check.</summary>
    public static string TimeoutToast(bool never, bool home) => never ? Loc.T("The server never answered. If other servers work, it may be offline or blocking this IP.")
        : Loc.T("Lost the connection to the server (timeout). That was the connection, not a kick: ") + (home ? Loc.T("check your internet.") : Loc.T("check the phone's signal and data."));

    /// <summary>A VPN or proxy block. On the home connection it was the home IP, and a new phone IP only counts with the phone.</summary>
    public static string VpnToast(bool home, bool noPhone) => !home
        ? Loc.T("The server blocked the phone's IP as a VPN or proxy. Next account gets you back (if every IP is blocked, it blocks your carrier).")
        : Loc.T("The server blocked your home IP as a VPN or proxy. ") + (noPhone ? Loc.T("Pick Game only or Whole PC on Connection to play through the phone.") : Loc.T("Turn on protection to play through the phone."));

    /// <summary>A console line for the Log: one line, no characters that turn it around or hide text, at most 220 characters.</summary>
    static string Cut(string line) => Cs2Console.CleanText(line, 220);

    /// <summary>
    /// The IP kept with a ban mark read in CS2's console, which puts the server behind the firewall for that IP: only when the engine's own
    /// code was a ban. A ban said only in a message (a plugin's words before a plain kick, which chat or a player's name can copy) is
    /// marked on the account without it, so nobody can cut you off a server by writing something.
    /// </summary>
    public static string BanMarkIp(Disconnect d, string seen) => d?.BanCode == true ? seen : null;

    /// <summary>The running CS2's command line had -condebug (null: not asked yet, or Windows wouldn't say).</summary>
    bool? _cs2Flags;
    bool _cs2FlagsAsked;

    /// <summary>
    /// The Log line when CS2 started without -condebug. Seen on a real PC: each time it was an account that had logged in to Steam
    /// for the first time a few minutes before (Steam makes its launch options then, empty), and the app only adds them when Steam
    /// closes. <paramref name="optionOn"/>: the app adds them by itself (the setting); off, it says where to turn it on.
    /// </summary>
    public static string NoConsoleLogLine(bool optionOn, bool serverAutos = false) =>
        "CS2 was started without -condebug, so kicks and bans can't be seen until it is opened again with it. "
        + (optionOn ? "Usually an account new to Steam on this PC: the app adds -condebug -conclearlog to its launch options as soon as Steam closes. Close and reopen CS2 from Checks to have it now."
            : "The setting See kicks and bans when Steam opens CS2 adds it to every account. Close and reopen CS2 from Checks to have it now.")
        + (serverAutos ? " " + NoConsoleAutosText : "");

    /// <summary>
    /// Said with a CS2 without its console log when a server automation is on: the server you are on only comes from the console, so
    /// they don't run (before, only the Log said why, once, and the automation seemed to stop for no reason).
    /// </summary>
    public const string NoConsoleAutosText = "Server automations are paused too: without the console log they can't see which server you are on.";

    /// <summary>One of your automations reads the server you are on (a flagged player joins, few players, your server lags).</summary>
    public static bool ServerAutosOn(IEnumerable<AutoSetup> setups) =>
        setups?.Any(s => s is { On: true, Paused: false } && AutoCatalog.Of(s)?.Trigger is AutoTrigger t && AutoCatalog.FromServer(t)) == true;

    /// <summary>The toast that comes with it, with Close and reopen CS2 (CS2 restarts, Steam stays open). It never closes CS2 by itself.</summary>
    public static string NoConsoleToast => Loc.T("CS2 opened without its console log, so kicks and bans aren't seen. Close and reopen CS2 to turn it on: Steam stays open.");

    /// <summary>The same toast for someone who only blocks regions: without the console the app can't see where a match is, nor CS2's ping table.</summary>
    public static string NoConsoleRegionsToast => Loc.T("CS2 opened without its console log, so the app can't see where your matches are or which max ping keeps blocked regions out. Close and reopen CS2 to turn it on: Steam stays open.");

    /// <summary>
    /// The toast of a CS2 without its console log is due: kicks and bans are for Servers (the rejoin) and Accounts (the ban marks), and
    /// with regions blocked the console says where a match is and gives CS2's ping table, the max ping that keeps those regions out.
    /// With none of them, the Log line is enough. Null: no toast; else its text. With a server automation on
    /// (<paramref name="serverAutos"/>) it is due too, and says they are paused.
    /// </summary>
    public static string NoConsoleToastFor(Parts parts, bool demo, bool partAccounts, bool regionsBlocked, bool serverAutos = false)
    {
        var toast = PhoneNotices(parts, demo) || partAccounts ? NoConsoleToast : regionsBlocked ? NoConsoleRegionsToast : serverAutos ? NoConsoleToast : null;
        return toast != null && serverAutos ? toast + " " + Loc.T(NoConsoleAutosText) : toast;
    }

    /// <summary>CS2 started without -condebug: said once for this CS2, with the button that reopens it with it (Checks keeps it).</summary>
    void OnCs2WithoutConsole()
    {
        _condebugHinted = true;   // the console.log watch below has nothing to add
        var autos = ServerAutosOn(AutoSetups);
        Log.Warn(NoConsoleLogLine(_s.Cs2LaunchOptions, autos));
        if (autos) WatchNews("-", NoServerWhy(ConsoleState.Off));   // that line says the automations are paused: the watch doesn't say it again
        if (NoConsoleToastFor(_s.Parts, _demo, _s.PartAccounts, _cs2Regions?.Settings.BlockedRegions.Count > 0, autos) is string say)
            Toast(say, Tone.Warn, "Close and reopen CS2", ReopenCs2WithConsole);
    }

    /// <summary>
    /// What Close and reopen CS2 asks first. On a server by the console (a community one or Valve's): you leave that match.
    /// Without a console log there is no knowing, so it says what happens if you are in one.
    /// </summary>
    public static string ReopenWarning(string server, bool onValve) =>
        server != null ? Loc.F("You are on {0}: CS2 closes and you leave that match.", server)
        : onValve ? Loc.T("You are in a Valve match: CS2 closes and you leave it.")
        : Loc.T("If you are in a match, you will drop.");

    /// <summary>
    /// Closes CS2 and opens it again through Steam with -condebug -conclearlog (-applaunch reaches the Steam that is already
    /// open, so Steam stays). Only from a click (the toast or Checks), and asked first: CS2 closes, and in a match you drop.
    /// </summary>
    async Task ReopenCs2WithConsole()
    {
        if (_demo) { Toast(Loc.T("Demo: CS2 reopened with its console log."), true); return; }
        if (Steam.Cs2Running && !await Ask(Loc.T("Close and reopen CS2?"),
                Loc.T("CS2 closes and opens again with its console log on, so the app sees kicks and bans. Steam stays open.") + "\n\n" + ReopenWarning(_consoleServer, _kicks.OnValve),
                Loc.T("Close and reopen CS2"), Loc.T("Not now")))
            return;
        if (Steam.Cs2Running) Toast(Loc.T("Closing CS2…"), Tone.Info);   // it can take a few seconds, then CS2 takes its own time to open
        await _cs2.Close("reopening it with its console log");
        if (Steam.Cs2Running) { Toast(Loc.T("CS2 didn't close. Close it yourself, then open it again."), Tone.Error); return; }
        await StopCs2IdleBeforeLaunch();
        try
        {
            Steam.Launch(Cs2Launch.SteamArgs);
            Log.Ok("CS2 reopened with -condebug -conclearlog: kicks and bans are seen in this session.");
            Toast(Loc.T("CS2 is opening again with its console log."), true);
        }
        catch (Exception ex) { Log.Warn("Reopen CS2: " + Loc.En(ex.Message)); Toast(ex.Message, Tone.Error); }
    }

    /// <summary>CS2 open for a while and console.log not written: it was started without -condebug.</summary>
    void CheckCondebug(string path)
    {
        if (_condebugHinted || _cs2LogOk || _cs2StartedAt == null) return;
        DateTime? written = null;
        long len = -1;
        try { var fi = new FileInfo(path); if (fi.Exists) { written = fi.LastWriteTime; len = fi.Length; } } catch { }
        // The write time of a file kept open can lag, so a size change while watching also counts.
        if (_cs2LogSeenAt == null) { _cs2LogSeenAt = DateTime.Now; _cs2LogLen = len; return; }
        if (len != _cs2LogLen) { _cs2LogOk = true; return; }
        if (written >= _cs2StartedAt) return;
        if (DateTime.Now - _cs2StartedAt < TimeSpan.FromSeconds(90) || DateTime.Now - _cs2LogSeenAt < TimeSpan.FromSeconds(60)) return;
        _condebugHinted = true;
        // The command line said -condebug was there: then CS2 writes its console.log somewhere the app doesn't look
        if (_cs2Flags == true)
        {
            Log.Warn("CS2 was started with -condebug, but the console.log the app reads isn't growing: CS2 may run from another library folder. Copy all in Log and add it to your report.");
            return;
        }
        OnCs2WithoutConsole();
    }

    /// <summary>The demo's kicks (it has no console): the same path as a real one.</summary>
    void OnKicked(KickKind kind, string line) => OnKicked(new Disconnect(kind, line, null, BanCode: kind == KickKind.Ban, Why: kind == KickKind.Ban ? KickReason.Banned : KickReason.Other));

    /// <summary>
    /// A disconnect from a community server (Valve's never get here). A ban or a VPN block offers Next account; a kick
    /// only a rejoin; a timeout says it was the connection; a full server just says so. A map change or you leaving: nothing.
    /// </summary>
    void OnKicked(Disconnect d)
    {
        if (!Cs2Console.Acts(d.Kind)) return;
        var kind = d.Kind;
        var line = d.Line;
        var what = kind switch { KickKind.Ban => "banned", KickKind.Vpn => "blocked", KickKind.Full => "turned away", _ => "kicked" };   // English: the Log, the Diag; the toast says it in words of its own
        var why = d.ReasonInBrackets;
        var whyEn = d.ReasonInBracketsEn;
        // The server CS2 was really on (also when joined from the console or the game's browser). The last server
        // joined through the app only stands in if that happened in this CS2 session, never one from days ago.
        var server = d.Server ?? _consoleServer
            ?? (_s.LastServerAt != null && _cs2StartedAt != null && _s.LastServerAt >= _cs2StartedAt ? _s.LastServer : null);
        var inList = _servers.FirstOrDefault(x => x.Key == server);
        // A Join or Rejoin from the app a moment ago, read before a join from CS2's own browser becomes the last server below
        var byApp = JoinedByApp(server, _s.LastServer, _s.LastServerAt, DateTime.Now);
        if (inList != null && server != _s.LastServer)
        {
            _s.LastServer = server;
            _s.LastServerAt = DateTime.Now;
            SaveSettings();
            ShowLastServer();   // the "last" mark on Servers and the names that use the last server
        }
        // One disconnect can come over two reads: within 20 s only something stronger still counts (a ban after a kick or a timeout).
        if (SameDisconnect(_lastKickKind, _lastKickAt, kind, DateTime.Now, _s.LastServerAt)) { Log.Info($"CS2 console ({what}): " + Cut(line)); return; }
        // The app's own IP change or the phone dropping also time the game out: that's not the server, and it doesn't count.
        // CS2 says it about 30 s after the server stops answering, so a change that just ended still counts (no join since it started)
        if (kind == KickKind.NoAnswer && (_changingIp || _rejoining || (_last?.Egress == null && _last?.Unprotected != true)
            || LostToOwnChange(_ipChangeStartAt, _ipChangeEndAt, _joinedAt, DateTime.Now))) { Log.Info("CS2 lost the server while the connection was changing. Console: " + Cut(line)); return; }
        _lastKickAt = DateTime.Now;
        _lastKickKind = kind;
        // With the phone features off, the Log and the ban mark on Accounts only
        if (!PhoneNotices(_s.Parts, _demo)) { KickedQuietly(d, server, inList, what); return; }
        if (kind != KickKind.Full) NeedsYou(Tones.Kind.Alert);
        var acc = KickAccount();
        var on = acc != null ? $" on {acc.Name}" : "";
        if (kind == KickKind.NoAnswer && server != null && _bannedIpTargets.Contains(server))
        {
            // The app's own block (the IP was banned there): not the connection
            Log.Info($"{server} didn't answer because the app blocks it: the IP you have now was banned there. Console: " + Cut(line));
            UpdateRejoinBtn();
            return;
        }
        if (kind == KickKind.NoAnswer)
        {
            // The connection, not the admin. A server that never answers may also be down or blocking the IP: said, not assumed.
            var never = d.Why == KickReason.NeverAnswered;
            Log.Warn($"{server ?? "The server"} {(never ? "never answered" : "stopped answering")}: that's the connection, not a kick. Console: " + Cut(line));
            Diag.Write("kick", new { kind = "no-answer", line, server });
            Toast(TimeoutToast(never, OnHome), false);
            UpdateRejoinBtn();
            if (LostConnection(d)) AutoRaise(new AutoEvent(AutoTrigger.ConnectionLost, DateTime.Now) { Server = server, NeedsYes = true });
            return;
        }
        if (kind == KickKind.Steam)
        {
            // VAC or Steam refused the account: no rejoin offer and no server ban mark, a new IP changes nothing.
            var elsewhere = Cs2Console.LoggedInElsewhere(line);
            if (Cs2Console.IsCooldown(line))
            {
                // beta.13 (a user: "detect the cooldown and the hours"): CS2 says there is one, never how long, so one click asks the time
                Log.Warn($"CS2 says {(acc != null ? acc.Name : "this account")} has a competitive cooldown. A new IP won't help. Console: " + Cut(line));
                Diag.Write("kick", new { kind = "cooldown", line, server });
                if (acc != null && !acc.InCooldown) Toast(CooldownToast(acc.Name), Tone.Warn, Loc.T("Set time"), () => AskCooldown(acc));
                else Toast(CooldownToast(acc?.Name), Tone.Warn);
                return;
            }
            Log.Warn((elsewhere ? $"The account{on} was logged in somewhere else, so Steam ended its session on {server ?? "the server"}."
                : $"Steam or VAC refused the connection to {server ?? "the server"}{on}.") + " A new IP won't help. Console: " + Cut(line));
            Diag.Write("kick", new { kind = "steam", line, server });
            Toast(SteamRefusedToast(elsewhere), Tone.Error);
            return;
        }
        if (kind == KickKind.Kick && d.Why == KickReason.RefusedJoin)
        {
            // Refused before getting in, with no reason: no ban mark and no rejoin question (the same join would be refused again)
            Telemetry.Count("kick_seen");
            Log.Warn($"{server ?? "The server"} refused the join{on} without saying why (sign-on state {d.SignOn}). Not marked as a ban: it may let in only some players"
                + " (a whitelist, Prime only, a Steam level), or this account may be banned there. Console: " + Cut(line));
            Diag.Write("kick", new { kind = "refused", line, server });
            Toast(RefusedJoinToast, Tone.Warn);
            UpdateRejoinBtn();
            return;
        }
        if (kind == KickKind.Full)
        {
            Log.Info($"{server ?? "The server"}: {Loc.En(d.Reason)}. Console: " + Cut(line));
            Diag.Write("kick", new { kind = "full", line, server });
            // An automation of yours for a full server (wait for a slot, the next server of a chain) takes it: the app doesn't also retry
            var full = new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Kick = KickKind.Full, Server = server, NeedsYes = true };
            var fullTaken = inList != null && AutoTakes(full);
            if (fullTaken)
            {
                Log.Info("An automation of yours takes this full server, so the app doesn't retry it.");
                // and if it doesn't get you in after all, the app says the server is full as it always did
                _ = AutoTookThen(full, () => Toast(Loc.T("The server is full. Not a ban: try again in a moment or pick another server."), Tone.Info));
                return;
            }
            AutoRaise(full);
            // Turned away right after a Join or Rejoin from the app: the list's count can be old or count spectators (kicked
            // as a spectator for AFK, two left, Rejoin said full). So the app tries again every 15 s, 8 times (2 minutes).
            if (inList != null && byApp && d.Why != KickReason.ReservedSlot)
            {
                if (_fullServer != server || DateTime.Now - _fullSince > TimeSpan.FromMinutes(5)) { _fullServer = server; _fullSince = DateTime.Now; _fullTries = 0; }
                if (_fullTries < FullTries)
                {
                    _fullTries++;
                    if (_fullTries == 1)
                    {
                        Telemetry.Rejoin("wait");
                        Toast(Loc.T("The server said it's full. The app tries again every 15 s for 2 minutes."), Tone.Info);
                    }
                    Log.Info($"Trying {server} again in 15 s ({_fullTries}/{FullTries}).");
                    _ = RetryFull(inList);
                    return;
                }
                Toast(Loc.T("The server stayed full for 2 minutes. Try another server, or press Join on Servers: when it's full, Wait for a slot joins you as soon as one opens."), Tone.Info);
                return;
            }
            Toast(d.Why == KickReason.ReservedSlot ? Loc.T("The server kicked you to make room for a reserved slot. Not a ban: join again when there's space.")
                : Loc.T("The server is full. Not a ban: try again in a moment or pick another server."), Tone.Info);
            return;
        }
        Telemetry.Count(kind switch { KickKind.Ban => "ban_seen", KickKind.Vpn => "vpn_seen", _ => "kick_seen" });
        Log.Warn($"You were {what} from {server ?? "the server"}{on}{(kind == KickKind.Ban ? d.ForEn : "")}{whyEn}. Console: " + Cut(line));
        // A ban is on the account there (also a VPN block made with a ban): marked, so Next account skips it
        if ((kind == KickKind.Ban || (kind == KickKind.Vpn && d.BanCode)) && server != null)
        {
            if (acc == null) Log.Warn($"The ban on {server} wasn't marked: the account Steam is logged in to isn't in Accounts. Log in once with \"Remember me\" so it shows up.");
            else if (inList != null) MarkServerBan(acc, inList, d.Minutes, BanMarkIp(d, ServersSeeIp()));
            else
            {
                // Not in your list: marked by address, so it counts as soon as you add the server.
                MarkServerBan(acc, server, null, null, d.Minutes, BanMarkIp(d, ServersSeeIp()));
                Log.Info($"{server} isn't in your server list. Add it on Servers to rejoin it with the app and see the ban mark there.");
            }
        }
        Diag.Write("kick", new { kind = what, line, server, reason = Loc.En(d.Reason), minutes = d.Minutes });
        // A ban or a VPN block is about the IP (and a ban about the account too): coming back needs both new, so the offer is
        // the switch. A kick is only a rejoin. The app only goes back to a server in your list: no promise for one that isn't.
        // A ban in red (docs/DESIGN.md: red is for a ban), the rest in amber as before
        var tone = Enum.Parse<Tone>(KickToastTone(kind));
        if (inList == null && server != null)
        {
            // beta.11: the button adds it here, instead of sending you to the Servers page
            _addOffered.Add(server);
            KickNotice(Loc.F("You were {0} from the server{1}. It isn't in your list, so the app can't take you back. Add it for next time?", Loc.T(what), why), tone, Loc.T("Add"), () => AddFromText(server));
        }
        else
        {
            // The server by its name on Servers (never its IP); one with no name yet is "the server", as before
            var name = ToastServerName(inList);
            var text = inList == null ? Loc.F("You were {0} from the server{1}.", Loc.T(what), why)
                : kind == KickKind.Vpn ? VpnToast(OnHome, _s.NoPhone)
                : kind == KickKind.Ban ? BanToast(d.For, _s.HotkeyRejoin, NextQuick(inList)?.Name, marked: acc != null, ipChanges: SwitchChangesIp,
                    asksProtection: SwitchChangesIp && IpStep(_protOn, _s.UseWithProtectionOff, afterBan: true) != IpWhenOff.Change, server: name)
                : KickToast(why, name);
            // Change IP & rejoin on the toast: the same command and checks as the button on Connection, only when it would take you back
            var lastInList = _s.LastServer != null && _servers.Any(x => x.Key == _s.LastServer);
            var canRejoin = RejoinEnabled(_changingIp || _rejoining, lastInList, _s.NoPhone, ChangeIpReady, OnHome && !BannedOnLast());
            if (ToastRejoins(kind, inList != null, canRejoin, acc != null, kind == KickKind.Ban && inList != null && NextQuick(inList) != null))
                KickNotice(text, tone, Loc.T("Change IP & rejoin"), () => ChangeIpAndRejoin("Toast"));
            else KickNotice(text, tone, null, null);
        }
        UpdateRejoinBtn();
        // An automation of yours that takes this ban asks nothing (it says why it ran on the Automations page); one that can't run
        // now (a limit, the server not in your list) leaves the question as it always was
        // Read from CS2's console.log, a file any program can write: a step that changes the IP asks on screen first
        var auto = new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Kick = kind, Server = server, NeedsYes = true, Afk = kind == KickKind.Kick && Cs2Console.IsAfk(line, d.Reason) };
        var taken = AutoTakes(auto);
        if (taken) Log.Info("An automation of yours takes this one, so the app doesn't ask.");
        if (!taken && inList != null && Dialog.Visibility != Visibility.Visible && !_changingIp && !_rejoining && _command == null) _ = OfferRejoin(d);
        // Taken: if it doesn't get you back after all (a limit, a question it can't ask with the app hidden, a step that failed), the
        // app's own question comes as it always did: never swallowed
        if (taken) _ = AutoTookThen(auto, () => { if (inList != null && Dialog.Visibility != Visibility.Visible && !_changingIp && !_rejoining && _command == null) _ = OfferRejoin(d); });
        else AutoRaise(auto);
    }

    /// <summary>
    /// "The connection to your server is lost", for the automations: CS2's own code says the server stopped answering (a timeout, the
    /// connection lost), never a kick, a ban or a full server, and never a join that didn't get in (it never answered, the retries
    /// failed, the sign-on stopped before the game). The app's own IP change, the phone dropping and a server the app blocks return before this.
    /// </summary>
    public static bool LostConnection(Disconnect d) => d is { Kind: KickKind.NoAnswer } && d.Why != KickReason.NeverAnswered
        && Cs2Console.EngineCode(d.Line) != null && d.SignOn is null or >= 6;

    /// <summary>How long after the app's own Change IP a timeout of the server CS2 was on is still that change's.</summary>
    public static readonly TimeSpan LostToChangeFor = TimeSpan.FromMinutes(2);

    /// <summary>
    /// A timeout of the server CS2 was on when the app's own Change IP started: CS2 writes it some 30 s after the server stops
    /// answering, so after the change has ended. Only with no join since the change started (a server joined after it is a new
    /// connection) and within <see cref="LostToChangeFor"/> of its end; a clock set back is not.
    /// </summary>
    public static bool LostToOwnChange(DateTime? changeStart, DateTime? changeEnd, DateTime joinedAt, DateTime now) =>
        changeStart is { } s && changeEnd is { } e && e >= s && joinedAt < s && now >= e && now - e <= LostToChangeFor;

    /// <summary>The account Steam is on, also one it logged in to a moment ago (the list is read again for it).</summary>
    AccountItem KickAccount()
    {
        var acc = ActiveAccount();
        if (acc == null && !_demo && Steam.InUseSteamId() != null) { LoadAccounts(); acc = ActiveAccount(); }
        return acc;
    }

    /// <summary>
    /// A disconnect with the phone features off: no sound, no toast about the server, no rejoin, no Add.
    /// The Log says it, a ban is still marked on the account (Accounts skips it there), and a cooldown still offers its time when
    /// Accounts is on, as those are the accounts' and not the phone's.
    /// </summary>
    void KickedQuietly(Disconnect d, string server, ServerItem inList, string what)
    {
        var ban = (d.Kind == KickKind.Ban || (d.Kind == KickKind.Vpn && d.BanCode)) && server != null;
        var cooldown = d.Kind == KickKind.Steam && Cs2Console.IsCooldown(d.Line);
        var acc = ban || cooldown ? KickAccount() : null;
        Log.Info($"CS2 console ({what}{(server != null ? " from " + server : "")}): " + Cut(d.Line));
        Diag.Write("kick", new { kind = cooldown ? "cooldown" : what, line = d.Line, server, quiet = true });
        if (ban && acc != null)
        {
            if (inList != null) MarkServerBan(acc, inList, d.Minutes, BanMarkIp(d, ServersSeeIp()));
            else MarkServerBan(acc, server, null, null, d.Minutes, BanMarkIp(d, ServersSeeIp()));
            Log.Info($"The ban on {server} is marked on {acc.Name}.");
        }
        if (cooldown && acc != null && _s.PartAccounts && !acc.InCooldown) Toast(CooldownToast(acc.Name), Tone.Warn, Loc.T("Set time"), () => AskCooldown(acc));
    }

    /// <summary>
    /// The ban toast: says which account comes next before you press anything ("F9 or F10, and as who?").
    /// With no account left it says so, instead of a key that can't help. It promises only what the key does now: <paramref name="marked"/>
    /// false (the account isn't in Accounts) rejoins as the same account; <paramref name="ipChanges"/> false (no phone mode, a phone not
    /// ready) keeps the IP; <paramref name="asksProtection"/> (protection off) asks in the app first, which can't be seen in game.
    /// <paramref name="server"/> is the server's name on Servers (<see cref="ToastServerName"/>); without one the words are as before.
    /// </summary>
    public static string BanToast(string forText, string hotkey, string next, bool marked = true, bool ipChanges = true, bool asksProtection = false, string server = null) =>
        server != null ? (next == null ? Loc.F("Banned from {0}{1}. No other account to rejoin with: the rest are out of rotation, on cooldown or banned there.", server, forText)
            : !marked ? Loc.F("Banned from {0}{1}. This account isn't in Accounts, so {2} would rejoin with it: log in to another account first.", server, forText, hotkey)
            : !ipChanges ? Loc.F("Banned from {0}{1}. Press {2} to rejoin as {3} (the IP stays the same).", server, forText, hotkey, next)
            : asksProtection ? Loc.F("Banned from {0}{1}. Turn on protection in the app, then press {2} to rejoin with a new IP as {3}.", server, forText, hotkey, next)
            : Loc.F("Banned from {0}{1}. Press {2} to rejoin with a new IP as {3}.", server, forText, hotkey, next))
        : next == null ? Loc.F("Banned{0}. No other account to rejoin with: the rest are out of rotation, on cooldown or banned there.", forText)
        : !marked ? Loc.F("Banned{0}. This account isn't in Accounts, so {1} would rejoin with it: log in to another account first.", forText, hotkey)
        : !ipChanges ? Loc.F("Banned{0}. Press {1} to rejoin as {2} (the IP stays the same).", forText, hotkey, next)
        : asksProtection ? Loc.F("Banned{0}. Turn on protection in the app, then press {1} to rejoin with a new IP as {2}.", forText, hotkey, next)
        : Loc.F("Banned{0}. Press {1} to rejoin with a new IP as {2}.", forText, hotkey, next);

    /// <summary>The kick's toast for a server in your list: by its name when it has one, else "the server" as before.</summary>
    public static string KickToast(string why, string server) => server != null
        ? Loc.F("You were kicked from {0}{1}. Not a ban: you can rejoin.", server, why)
        : Loc.F("You were kicked from the server{0}. Not a ban: you can rejoin.", why);

    /// <summary>
    /// The server's name in a kick's or a ban's toast, as the list on Servers shows it: your label, else its name. Never its IP:port
    /// (<see cref="ServerItem.Title"/> falls back to it): with no name, or not in your list, null and the toast says "the server".
    /// </summary>
    public static string ToastServerName(ServerItem s) =>
        s == null ? null : !string.IsNullOrWhiteSpace(s.Label) ? s.Label.Trim() : !string.IsNullOrWhiteSpace(s.ServerName) ? s.ServerName.Trim() : null;

    /// <summary>The toast's tone after a disconnect: a ban in red ("Error", the app's red; docs/DESIGN.md keeps red for a ban), the rest in amber ("Warn").</summary>
    public static string KickToastTone(KickKind kind) => kind == KickKind.Ban ? "Error" : "Warn";

    /// <summary>
    /// The kick's or the ban's toast has Change IP &amp; rejoin when the click would take you back, the same rule as the app's own offer
    /// after it (OfferRejoin): only for a server in your list, only when Change IP &amp; rejoin can run now (<paramref name="canRejoin"/>, the
    /// button's rule on Connection), and after a ban only when the account is in Accounts (<paramref name="marked"/>: else it would rejoin as
    /// the banned account) and another account is left (<paramref name="nextAccount"/>). A full server, a refused join, a VPN block, a
    /// timeout or a Steam refusal have none.
    /// </summary>
    public static bool ToastRejoins(KickKind kind, bool inList, bool canRejoin, bool marked, bool nextAccount) =>
        inList && canRejoin && (kind == KickKind.Kick || (kind == KickKind.Ban && marked && nextAccount));

    /// <summary>
    /// A kick's or a ban's toast. The app's red tone is the error's, which stays until it is closed; a ban is red but goes in the time
    /// of a warning (the same time: <see cref="ToastStack.Life"/> treats both alike), so its toast is not left on screen.
    /// </summary>
    void KickNotice(string text, Tone tone, string action, Func<Task> run)
    {
        if (action == null) Toast(text, tone); else Toast(text, tone, action, run);
        if (tone != Tone.Error) return;
        var shown = Screen(Loc.T(text));
        if (_toasts.Shown.FirstOrDefault(t => t.Text == shown && t.Tone == "Error" && t.Kind == null) is not { } item) return;
        item.Sticky = false;
        ShowToasts();   // its X goes and the timer counts it
    }

    /// <summary>
    /// Whether the IP changes in a switch that also logs in to the next account: only with the phone ready on ADB (an iPhone changes its IP
    /// by hand, and no phone mode has none). Without it the switch keeps the IP and the other steps run.
    /// </summary>
    bool SwitchChangesIp => _demo || !_s.NoPhone && _adb != null && _phone?.Ready == true;

    /// <summary>An iPhone: no ADB, so its IP changes by hand (Change IP tells you when to toggle Airplane Mode).</summary>
    bool IphoneByHand => _iphone && _phone?.Ready != true;

    async Task OfferRejoin(Disconnect d)
    {
        var why = d.ReasonInBrackets;
        if (!d.WantsSwitch)
        {
            // A kick is not about the IP or the account: the same account joins again, no new IP
            var rejoin = await Ask(Loc.T("You were kicked"), Loc.F("CS2 says you were kicked from {0}{1}. Rejoin?", _s.LastServer, why), Loc.T("Rejoin"), Loc.T("Not now"), offer: true);
            AutoBuiltin("askafter", Loc.F("Kicked from {0}", _s.LastServer), rejoin ? Loc.T("Asked whether to rejoin: you said yes") : Loc.T("Asked whether to rejoin: you said not now"));
            if (rejoin) await RunCommand(Loc.T("Rejoin"), Loc.T("starting…"), () => RunSwitch(new SwitchSteps(false, false, true, true), "After the kick"));
            return;
        }
        var next = NextQuick(_servers.FirstOrDefault(x => x.Key == _s.LastServer));
        var title = d.Kind == KickKind.Vpn ? Loc.T("VPN or proxy blocked") : Loc.T("You were banned");
        if (next == null)
        {
            KickNotice(d.Kind == KickKind.Vpn ? Loc.F("Blocked on {0}. No other account to rejoin with: the rest are out of rotation, on cooldown or banned there.", _s.LastServer)
                : Loc.F("Banned from {0}. No other account to rejoin with: the rest are out of rotation, on cooldown or banned there.", _s.LastServer), Enum.Parse<Tone>(KickToastTone(d.Kind)), null, null);
            return;
        }
        var text = BanQuestion(d.Kind == KickKind.Vpn, _s.LastServer, d.BanCode, d.For, next.Name, OnHome, SwitchChangesIp);
        var yes = await Ask(title, text, Loc.T("Next account"), Loc.T("Not now"), offer: true);
        AutoBuiltin("askafter", d.Kind == KickKind.Vpn ? Loc.F("VPN-blocked on {0}", _s.LastServer) : Loc.F("Banned from {0}", _s.LastServer),
            yes ? Loc.T("Asked whether to go to the next account: you said yes") : Loc.T("Asked whether to go to the next account: you said not now"));
        if (yes) await RejoinAfterBan(d.Kind == KickKind.Vpn ? "After the VPN block" : "After the ban");
    }

    /// <summary>The last line of Join's "banned here" question: on the home connection the switch can't change the IP.</summary>
    public static string BanJoinTip(string hotkey, bool home) => home
        ? Loc.F("On your home connection the IP stays: Next account ({0}) only logs in to another account.", hotkey)
        : Loc.F("Next account ({0}) changes the IP and the account together.", hotkey);

    /// <summary>The question after a ban or a VPN block: the IP it names is the one the server saw, and "a new IP" only when the switch changes it.</summary>
    public static string BanQuestion(bool vpn, string server, bool banCode, string forText, string next, bool home, bool ipChanges)
    {
        var go = ipChanges ? Loc.F("Get a new IP, log in to {0} and rejoin?", next) : Loc.F("Log in to {0} and rejoin?", next);
        return vpn
            ? Loc.F("{0} took {1} for a VPN or proxy{2}.", server, home ? Loc.T("your home IP") : Loc.T("the phone's IP"), banCode ? Loc.T(" and banned the account") : "") + "\n\n" + go
            : Loc.F("CS2 says you were banned from {0}{1}. The ban is on your IP and on the account, so a new IP alone is not enough.", server, forText) + "\n\n" + go;
    }

    /// <summary>New IP, the next account the server hasn't banned (nor its community), back to the last server.</summary>
    Task<bool> RejoinAfterBan(string from) => RunCommand(Loc.T("Next account"), Loc.T("starting…"), () => OtherGamesFirst(from, true, () => RunSwitch(new SwitchSteps(true, true, true, true, Ban: true), from)));

    /// <summary>The account in use has a ban mark on the last server (or its community).</summary>
    bool BannedOnLast() =>
        ActiveAccount() is AccountItem a && _servers.FirstOrDefault(x => x.Key == _s.LastServer) is ServerItem s && a.BanFor(s.Key, s.ServerName, s.Network) != null;

    // ------------------------------------------------------------ Bans by a server (on the account, not Steam)

    /// <summary>The account in use, hidden ones too: a ban on a hidden account still counts (it stays out of the rotation all the same).</summary>
    AccountItem ActiveAccount() => ActiveIn(_demo ? null : Steam.InUseSteamId(), _accounts, _accHiddenItems);

    /// <summary>
    /// The account Steam is on (<paramref name="id"/>) in the list or among the hidden ones. Steam on an account neither has yet: none,
    /// not the old one (the next tick reloads the list). No id (Steam closed): the one marked in use.
    /// </summary>
    public static AccountItem ActiveIn(string id, IEnumerable<AccountItem> shown, IEnumerable<AccountItem> hidden)
    {
        var all = shown.Concat(hidden);
        return id != null ? all.FirstOrDefault(a => a.SteamId == id) : all.FirstOrDefault(a => a.Active);
    }

    /// <summary>
    /// CS2 was turned away from <paramref name="server"/> right after a Join or Rejoin from the app: it is the last server the app
    /// joined, within 3 minutes. Read before a join from CS2's own browser makes that server the last one.
    /// </summary>
    public static bool JoinedByApp(string server, string lastServer, DateTime? lastAt, DateTime now) =>
        server != null && server == lastServer && lastAt is DateTime at && now - at < TimeSpan.FromMinutes(3);

    void MarkServerBan(AccountItem a, ServerItem s, int? minutes = null, string ip = null) => MarkServerBan(a, s.Key, s.ServerName, s.Network, minutes, ip);

    /// <summary>
    /// <paramref name="minutes"/>: a timed ban the server said (the mark ends with it); null or 0 stays until cleared.
    /// <paramref name="ip"/>: the IP the server saw, only for a ban read in CS2's console (a mark by hand may be from another IP).
    /// </summary>
    void MarkServerBan(AccountItem a, string key, string name, string network, int? minutes = null, string ip = null)
    {
        a.Meta.ServerBans ??= new();
        a.Meta.ServerBans[key] = new ServerBan { At = DateTime.Now, Name = name, Network = ServerNetwork.Clean(network), Until = minutes > 0 ? DateTime.Now.AddMinutes(minutes.Value) : null, Ip = ip };
        a.RefreshAll();
        SaveAccounts();
        ApplyServerBans();
        UpdateQuickInfo();
        var same = _servers.Count(x => x.Key != key && ServerNetwork.Same(key, name, network, x.Key, x.ServerName, x.Network));
        Log.Warn($"{a.Name} marked as banned on {key}" + (same > 0 ? $" and {Fmt.CountEn(same, "other server")} of the same community" : "")
            + (minutes > 0 ? $" until {DateTime.Now.AddMinutes(minutes.Value):g}" : "") + ". Next account skips it there.");
        Diag.Write("server-ban", new { steamId = a.SteamId, server = key, name, minutes });
    }

    /// <summary>On each server row: whether the account you're logged in with is banned there (or on that server's network). Ended timed bans go.</summary>
    /// <summary>
    /// Gives a ban mark with no server name the name its server answered with. Without it, <see cref="ServerNetwork.Same"/> took any
    /// server on the same IP (another community on that host too) as the banned one: "Banned on this network", skipped by Next account
    /// and blocked with the banned IP. How many marks got a name.
    /// </summary>
    public static int FillBanNames(Dictionary<string, ServerBan> bans, IEnumerable<(string Key, string Name)> answered)
    {
        if (bans == null || answered == null) return 0;
        var n = 0;
        foreach (var (key, name) in answered)
            if (key != null && !string.IsNullOrWhiteSpace(name) && bans.TryGetValue(key, out var b) && b != null && string.IsNullOrWhiteSpace(b.Name)) { b.Name = name; n++; }
        return n;
    }

    void ApplyServerBans()
    {
        var dropped = false;
        foreach (var a in _accounts) dropped |= a.DropEndedBans();
        // A ban marked before its server answered (or before you added it) has no name: it counted on every server of that IP for good
        var answered = _servers.Where(s => !string.IsNullOrWhiteSpace(s.ServerName)).Select(s => (s.Key, s.ServerName)).ToList();
        foreach (var a in _accounts) dropped |= FillBanNames(a.Meta.ServerBans, answered) > 0;
        if (dropped) SaveAccounts();
        var acc = ActiveAccount();
        foreach (var s in _servers)
        {
            var b = acc?.BanFor(s.Key, s.ServerName, s.Network);
            s.BannedText = b == null ? null : b.Value.Key == s.Key ? Loc.F("Banned here ({0})", acc.Name) : Loc.F("Banned on this network ({0})", acc.Name);
        }
        ApplyBannedIpBlock();
    }

    // ------------------------------------------------------------ A server that banned the IP you have now (beta.13)

    /// <summary>
    /// The public IP game servers see: the phone's while protected (null until it is measured), the home one with protection off or
    /// No phone, unless the whole PC goes through the phone then.
    /// </summary>
    public static string ServersSee(bool onHome, bool pcOnPhone, string egressIp, string homeIp) =>
        onHome ? (pcOnPhone && egressIp != null ? egressIp : homeIp) : egressIp;

    /// <summary>The home IP stays masked on screen and in the Log (as in the IP box); the phone's is shown.</summary>
    string ShownIp(string ip) => ip != null && ip == (_homePublic ?? _s.LastHomeIp) ? Fmt.MaskIp(ip) : ip;

    string ServersSeeIp() =>ServersSee(PingedOnHome, _last != null && !_s.NoPhone && PcOnPhone(_last), _egressPublic, _homePublic ?? _s.LastHomeIp);

    IEnumerable<AccountItem> AllAccounts => _accounts.Concat(_accHiddenItems);

    /// <summary>A ban (any account) taken with the IP the servers see now, on this server or its community.</summary>
    (string Account, string Key, ServerBan Ban)? IpBanOn(ServerItem s) =>
        ServerBan.IpBanFor(AllAccounts.Select(a => (a.Name, (IEnumerable<KeyValuePair<string, ServerBan>>)a.Meta.ServerBans ?? Array.Empty<KeyValuePair<string, ServerBan>>())),
            ServersSeeIp(), s.Key, s.ServerName, s.Network);

    /// <summary>What Join says when the IP the server would see was banned there, and what fixes it.</summary>
    public static string IpBanText(string server, string ip, string account, DateTime at, bool onHome, bool noPhone) =>
        Loc.F("Your current IP ({0}) was banned on {1} on {2} (account {3}). Going back in with the same IP can get this account banned too, so the app blocks this server until the IP changes.", ip, server, Fmt.When(at), account)
        + (noPhone ? "\n\n" + Loc.T("No phone mode uses your home IP: switch to the phone to play there.")
            : onHome ? "\n\n" + Loc.T("The server sees your home IP: turn on protection to play through the phone.")
            : "\n\n" + Loc.T("Change IP gives you a new one."));

    HashSet<string> _bannedIpTargets = new();
    string _bannedIpSig = "?";   // "?" = not applied yet in this run: the first look (with the IP known) removes a rule a crash left behind
    /// <summary>The banned-IP rule is written one change at a time, the latest one last.</summary>
    readonly LatestOnly<List<Firewall.FwRule>> _bannedIpWrite = new();

    /// <summary>
    /// The first look waits for the IP the servers see: a rule a crash left behind for that IP stays until it is known (removing it first
    /// left the banned server open until the first IP check).
    /// </summary>
    public static bool BannedIpWaits(bool first, string ip) => first && ip == null;

    /// <summary>
    /// Keeps the Firewall rule that blocks UDP to the servers that banned the IP the servers see now (with protection on or off).
    /// Read again when a ban mark, the server list or the IP changes; the rule goes with the IP, the mark, and when the app closes.
    /// </summary>
    void ApplyBannedIpBlock()
    {
        if (_demo || _restored || _s.SystemUndone) return;   // after Undo system changes nothing comes back by itself (About)
        var ip = ServersSeeIp();
        var targets = ServerBan.IpTargets(AllAccounts.Where(a => a.Meta.ServerBans != null).SelectMany(a => a.Meta.ServerBans),
            _servers.Select(s => (s.Key, s.ServerName, s.Network)), ip);
        var sig = string.Join(",", targets.OrderBy(t => t, StringComparer.Ordinal));
        if (sig == _bannedIpSig) return;
        var first = _bannedIpSig == "?";
        if (BannedIpWaits(first, ip)) return;
        _bannedIpSig = sig;
        _bannedIpTargets = targets.ToHashSet();
        var rules = Firewall.BannedIpRules(targets);
        _ = _bannedIpWrite.Run(rules, list =>
        {
            try
            {
                var net = NetworkBroker.Current;
                if (list.Count == 0) { net.RemoveRule(Firewall.BannedIpRuleName); return; }
                foreach (var r in list) net.ApplyRule(r);
                net.RemoveBannedIpExcept(list.Select(r => r.Name));
            }
            catch (Exception ex) { Log.Warn("Could not update the block on servers that banned this IP: " + (ex.InnerException ?? ex).Message); }
        });
        if (rules.Count > 0) Log.Warn($"Your IP ({ShownIp(ip)}) was banned on {string.Join(", ", targets)}: the app blocks {(targets.Count == 1 ? "that server" : "those servers")} until the IP changes.");
        else if (!first) Log.Info("The IP changed (or the ban mark went): the block on the servers that banned the old IP is off.");
    }

    /// <summary>CS2 went to a server the app blocks for the IP (from its own browser or the console): said at once, not as a timeout.</summary>
    void WarnBannedIpJoin(string server)
    {
        if (server == null || !_bannedIpTargets.Contains(server)) return;
        var ib = _servers.FirstOrDefault(x => x.Key == server) is ServerItem si ? IpBanOn(si) : null;
        var text = Loc.F("{0} banned the IP you have now{1}. The app blocks it until the IP changes", server, ib is { } b ? Loc.F(" on {0} ({1})", Fmt.When(b.Ban.At), b.Account) : "")
            + (PingedOnHome ? Loc.T(": turn on protection to play through the phone.") : Loc.T(": press Change IP."));
        Log.Warn($"{server} banned the IP you have now{(ib is { } b2 ? $" on {b2.Ban.At:g} ({b2.Account})" : "")}. The app blocks it until the IP changes"
            + (PingedOnHome ? ": turn on protection to play through the phone." : ": press Change IP."));
        if (PhoneNotices(_s.Parts, _demo)) Toast(text, Tone.Warn);
    }

    void SrvMarkBan_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ServerItem s) return;
        if (ActiveAccount() is not AccountItem a) { Toast(Loc.T("No Steam account in use right now."), false); return; }
        MarkServerBan(a, s);
        Toast(Loc.F("{0} marked as banned on {1}.", a.Name, s.Title), true);
    }

    void SrvClearBans_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ServerItem s) return;
        foreach (var a in _accounts)
        {
            if (a.BanFor(s.Key, s.ServerName, s.Network) is not { } b) continue;
            a.Meta.ServerBans.Remove(b.Key);
            if (a.Meta.ServerBans.Count == 0) a.Meta.ServerBans = null;
            a.RefreshAll();
        }
        SaveAccounts();
        ApplyServerBans();
        UpdateQuickInfo();
        Toast(Loc.F("Ban marks cleared on {0}.", s.Title), true);
    }

    /// <summary>Puts a server in a community by hand: servers with the same name share ban marks. Empty goes back to the name tag.</summary>
    async void SrvNetwork_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ServerItem s) return;
        var known = _servers.Select(x => x.Network).Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
        DialogInput.Text = s.Network ?? "";
        DialogInput.Tag = known.Count > 0 ? Loc.F("E.g. {0}", string.Join(", ", known.Take(3))) : Loc.T("E.g. EXAMPLE.GG, MY COMMUNITY");
        var guess = ServerNetwork.Tag(s.ServerName);
        if (!await Ask(Loc.F("Community of {0}", s.Title), Loc.T("Servers with the same community name share ban marks: a ban on one counts on all of them, and Next account skips that account there.") + "\n\n"
                + (guess != null ? Loc.F("Empty: the app uses the tag from the server name ({0}).", guess) : Loc.T("Empty: the app guesses from the server name (none found for this one).")),
                Loc.T("Save"), Loc.T("Cancel"), inputs: 1, label1: Loc.T("Community name"))) return;
        s.Network = ServerNetwork.Clean(DialogInput.Text);
        // Ban marks already on this server take the new name too.
        foreach (var a in _accounts)
            if (a.Meta.ServerBans?.TryGetValue(s.Key, out var b) == true && b != null) { b.Network = s.Network; a.RefreshAll(); }
        SaveServers();
        SaveAccounts();
        ApplyServerBans();
        UpdateQuickInfo();
        Log.Info(s.Network == null ? $"{s.Key}: community from the server name again." : $"{s.Key}: community set to {s.Network}.");
        Toast(s.Network == null ? Loc.F("{0} uses the tag from its name again.", s.Title) : Loc.F("{0} is now in the community {1}.", s.Title, s.Network), true);
    }

    /// <summary>One primary in Status: Turn on protection while it is off, else Change IP & rejoin with a last server, else Change IP.</summary>
    /// <paramref name="fixFirst"/> (not three blue buttons): something blocks the game (the phone's Wi-Fi is
    /// on, or the phone is gone), so its fix (Turn off phone Wi-Fi, Phone setup) is the one blue button, not Change IP.
    public static (string Rejoin, string ChangeIp) StatusPrimary(bool protOn, bool noPhone, bool lastServer, bool fixFirst = false) =>
        (!protOn && !noPhone) || (fixFirst && !noPhone) ? ("Btn", "Btn") : lastServer && !noPhone ? ("Primary", "Btn") : ("Btn", "Primary");

    void UpdateRejoinBtn()
    {
        var lastInList = _s.LastServer != null && _servers.Any(x => x.Key == _s.LastServer);
        // The click works with the phone ready on ADB, an iPhone connected (guided in the app; ChangeIpReady, the same rule as the
        // Change IP button, also with protection off), or on the home connection with no ban there
        RejoinBtn.IsEnabled = RejoinEnabled(_changingIp || _rejoining, lastInList, _s.NoPhone, ChangeIpReady, OnHome && !BannedOnLast());
        RejoinBtn.ToolTip = RejoinTip(_s.NoPhone, _s.LastServer, lastInList, _protOn, _s.UseWithProtectionOff, _s.HotkeyRejoin);
        // Named for what a click does: just "Rejoin" on the home connection on purpose (after a ban the click switches and asks first)
        RejoinBtn.Content = RejoinBtnText(_s.NoPhone, _protOn, _s.UseWithProtectionOff, OnHome && BannedOnLast());
        // After a kick the way back is the rejoin: with a last server it is the primary, and its hotkey shows under it. With protection
        // off, Turn on protection is the one primary (beta.10).
        var (rejoinStyle, changeStyle) = StatusPrimary(_protOn, _s.NoPhone, _s.LastServer != null, PhoneWifiOn || (_last != null && _last.Egress == null));
        var want = rejoinStyle + "|" + changeStyle;
        if (!Equals(RejoinBtn.Tag, want))
        {
            RejoinBtn.Tag = want;
            RejoinBtn.Style = (Style)FindResource(rejoinStyle);
            ChangeIpBtn.Style = (Style)FindResource(changeStyle);
        }
        RejoinHotkeyKeys.Text = _s.HotkeyRejoin;
        RejoinHotkeyHint.Visibility = _s.NoPhone ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Change IP & rejoin can run: a last server still in your list, and the IP can change (<paramref name="canChangeIp"/>) or it
    /// joins on the home connection (<paramref name="homeNoBan"/>: protection off with the option, and no ban there). Off in No phone mode.
    /// </summary>
    public static bool RejoinEnabled(bool busy, bool lastInList, bool noPhone, bool canChangeIp, bool homeNoBan) =>
        !busy && lastInList && !noPhone && (canChangeIp || homeNoBan);

    public static string RejoinTip(bool noPhone, string last, bool lastInList, bool protOn, bool useWithOff, string hotkey)
    {
        if (noPhone) return Loc.T("Off in the no phone mode: there is no IP to change.");
        if (last != null && lastInList && IpStep(protOn, useWithOff) == IpWhenOff.Skip)
            return Loc.F("Joins {0} again on your home connection: protection is off, so the IP isn't changed. After a ban it asks to turn protection on first. In game: {1}.", last, hotkey);
        return (last == null ? Loc.T("Join a server from Servers first. ") : !lastInList ? Loc.F("{0} is no longer in your list: join a server from Servers first. ", last)
                : Loc.F("Changes the IP, then joins {0} again (with another account if this one is banned there). ", last))
            + (protOn ? Loc.T("Only joins with protection confirmed.") : useWithOff ? Loc.T("Protection is off: it joins on your home connection without changing the IP (after a ban it asks to turn protection on first).") : Loc.T("Protection is off: it asks to turn it on first."))
            + Loc.F(" In game: {0}.", hotkey);
    }

    /// <summary>Why there is no rejoin: no last server yet, or it left your list.</summary>
    public static string NoRejoinWhy(string last) => last == null ? Loc.T("No last server yet. Join one from Servers first.") : Loc.F("The last server ({0}) is no longer in your list.", last);

    /// <summary>
    /// How long after its join the last server still counts for Next account when CS2 isn't on it now: CS2 closed or crashed a
    /// moment ago. One hour covers a community match; a server from an earlier day never counts.
    /// </summary>
    public static readonly TimeSpan RejoinRecentFor = TimeSpan.FromHours(1);

    /// <summary>
    /// Next account's rejoin step goes back only to a server you were just on: the one CS2's console says it is on now, one joined
    /// through the app since this CS2 started, or one joined in the last <see cref="RejoinRecentFor"/> (CS2 closed since). Never when
    /// the console shows CS2 on another server, nor a server from weeks ago (no time saved, or a clock that went back, is not recent).
    /// </summary>
    public static bool RejoinRecent(string last, DateTime? lastAt, string consoleServer, DateTime? cs2StartedAt, DateTime now)
    {
        if (last == null) return false;
        if (consoleServer != null) return consoleServer == last;
        if (lastAt is not DateTime at) return false;
        if (cs2StartedAt != null && at >= cs2StartedAt) return true;
        var age = now - at;
        return age >= TimeSpan.Zero && age <= RejoinRecentFor;
    }

    /// <summary>The last server is one Next account goes back to now (<see cref="RejoinRecent"/>); the demo always.</summary>
    bool LastServerRecent => _demo || RejoinRecent(_s.LastServer, _s.LastServerAt, _consoleServer, _cs2StartedAt, DateTime.Now);

    /// <summary>Why Next account doesn't rejoin the last server: it is from an earlier game.</summary>
    public static string OldServerWhy(string last, DateTime? lastAt) =>
        Loc.F("No recent server to rejoin: {0} is from {1}. Next account only rejoins a server from the game open now or the last hour.",
            last, lastAt == null ? Loc.T("an earlier game") : Fmt.When(lastAt));

    /// <summary>Why a rejoin doesn't go to the last server, by where CS2 is now (<see cref="RejoinElsewhere"/>).</summary>
    public enum NoRejoin { None, Valve, OtherServer }

    /// <summary>
    /// A rejoin never takes you to a server other than the one you are on. With CS2 on a Valve server (matchmaking, through Valve's
    /// relays) there is no address to go back to: the last server is an older community game (CS2 offers Reconnect by itself only in
    /// some modes, <see cref="ValveReconnects"/>). With CS2's console on another server than the last one, the last one is an older game too. In the menu, or with CS2 closed,
    /// the last server is where you were.
    /// </summary>
    public static NoRejoin RejoinElsewhere(string last, string consoleServer, bool onValve, bool cs2Running) =>
        !cs2Running ? NoRejoin.None
        : onValve ? NoRejoin.Valve
        : consoleServer != null && consoleServer != last ? NoRejoin.OtherServer
        : NoRejoin.None;

    /// <summary><see cref="RejoinElsewhere"/> now (the demo has no CS2 to read).</summary>
    NoRejoin RejoinElsewhereNow => _demo ? NoRejoin.None : RejoinElsewhere(_s.LastServer, _consoleServer, _kicks.OnValve, Steam.Cs2Running);

    /// <summary>
    /// The toast when a rejoin is left out because CS2 is somewhere else. On a Valve server, <paramref name="mode"/> (CS2's word from its
    /// match info, "deathmatch") says whether CS2 offers Reconnect there; unknown (match info off or not heard yet), a line true for all.
    /// </summary>
    public static string NoRejoinText(NoRejoin why, string now, string mode = null) => why != NoRejoin.Valve
        ? Loc.F("No rejoin: CS2 is on {0} now, not on the last server.", now)
        : mode == null || Cs2GameState.ModeName(mode) is not { } name
            ? Loc.T("No rejoin: CS2 is on a Valve server, and Valve matches can't be rejoined by address. Competitive, Premier and Wingman offer Reconnect; Deathmatch and Casual don't.")
        : ValveReconnects(mode)
            ? Loc.F("No rejoin: CS2 is on a Valve server, and Valve matches can't be rejoined by address. In {0}, CS2 offers Reconnect by itself.", name)
            : Loc.F("No rejoin: CS2 is on a Valve server, and Valve matches can't be rejoined by address. {0} has no Reconnect: find a new match from the menu.", name);

    /// <summary>The Valve modes where CS2 offers Reconnect after a drop (the ones that punish leaving): Competitive, Premier, Wingman.</summary>
    public static bool ValveReconnects(string mode) => mode is "competitive" or "premier" or "scrimcomp2v2";


    /// <summary>What a switch does. Switch (button and hotkey) takes the steps from Settings; the rejoin hotkey is new IP, same account, rejoin.</summary>
    /// <summary><paramref name="Ban"/>: the rejoin after a ban or a VPN block, where the home IP is the one the server refused.</summary>
    public readonly record struct SwitchSteps(bool Ip, bool Account, bool Rejoin, bool OpenWith, bool Ban = false);

    SwitchSteps SwitchChoice => new(_s.SwitchIp, _s.SwitchAccount, _s.SwitchRejoin, _s.SwitchOpenWith);

    /// <summary>
    /// The switch's steps from Settings as the button names them and a click runs them: no IP step in No phone mode (there is none to
    /// change, with or without the account step), nor on an iPhone with the account step (its IP changes by hand, with Change IP), nor
    /// with an Android phone that isn't ready on ADB (<paramref name="adbReady"/> false): the other steps still run, as Settings says.
    /// An iPhone without the account step keeps it: a click runs the guided Change IP in the app.
    /// </summary>
    public static SwitchSteps QuickSteps(SwitchSteps choice, bool noPhone, bool iphoneByHand, bool adbReady = true) =>
        choice with { Ip = choice.Ip && !noPhone && !(iphoneByHand && choice.Account) && (adbReady || iphoneByHand) };

    // An iPhone that isn't connected now can't run its guided change either (ChangeIpReady, the Change IP button's rule): no IP step then
    // With the phone part off only the account step is left (PartSteps), with Accounts off no account step
    SwitchSteps QuickChoice => PartSteps(QuickSteps(SwitchChoice, _s.NoPhone, IphoneByHand && (_demo || ChangeIpReady), _demo || _adb != null && _phone?.Ready == true), _s.Parts);

    /// <summary>Why <see cref="QuickSteps"/> left the IP step out now, for the Log and the "nothing to do" toast.</summary>
    string IpLeftOutWhy => !_s.PartPhone ? "the phone features are off (Settings > Modules)" : _s.NoPhone ? "no phone mode" : IphoneByHand ? "the iPhone changes its IP by hand" : "the phone isn't ready on ADB";

    /// <summary>
    /// The normal Change IP, the next account by the quick switch rules, then the normal join to the last server: each step only if asked.
    /// <paramref name="ipLeftOut"/>: why Settings has the IP step but <see cref="QuickSteps"/> took it out (No phone mode, an iPhone, a
    /// phone not ready on ADB), or null. <paramref name="recentOnly"/>: Next account, whose rejoin step goes back only to a server
    /// you were just on (<see cref="LastServerRecent"/>); the rejoins after a kick or a ban, and Change IP &amp; rejoin, name theirs.
    /// </summary>
    async Task<bool> RunSwitch(SwitchSteps steps, string from, string ipLeftOut = null, bool recentOnly = false)
    {
        _notWanted = JoinOver.None;   // of a command before this one
        if (ipLeftOut != null) Log.Info($"{from}: {ipLeftOut}, so the IP stays the same.");
        ServerItem s = null;
        var serverOld = false;
        // CS2 on a Valve server or on another server: the rejoin is left out, never a jump to the last server (the other steps still run)
        if (steps.Rejoin && RejoinElsewhereNow is var away && away != NoRejoin.None)
        {
            var why = NoRejoinText(away, _consoleServer, GameModeNow);
            Log.Info($"{from}: not rejoining {_s.LastServer ?? "the last server"}. {Loc.En(why)}");
            Toast(why, Tone.Info);
            if (!steps.Ip && !steps.Account) return false;
            steps = steps with { Rejoin = false };
        }
        if (steps.Rejoin && (s = _servers.FirstOrDefault(x => x.Key == _s.LastServer)) == null)
        {
            var why = NoRejoinWhy(_s.LastServer);
            if (!steps.Ip && !steps.Account) { Toast(why, false); return false; }
            Log.Info($"{from}: not rejoining. {Loc.En(why)}");
        }
        else if (s != null && recentOnly && !LastServerRecent)
        {
            s = null;
            serverOld = true;
            var why = OldServerWhy(_s.LastServer, _s.LastServerAt);
            if (!steps.Ip && !steps.Account) { Toast(why, false); return false; }
            Log.Info($"{from}: not rejoining {_s.LastServer}: last joined {(_s.LastServerAt is DateTime at ? at.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "at an unknown time")}, "
                + "and Next account only rejoins the server of the CS2 open now or one from the last hour.");
        }
        var ip = steps.Ip;
        if (ip && steps.Account && !SwitchChangesIp)
        {
            ip = false;
            Log.Info(_s.NoPhone ? $"{from}: no phone mode, so the IP stays the same." : IphoneByHand ? $"{from}: the iPhone changes its IP by hand, so the IP stays the same."
                : $"{from}: the phone isn't ready to change the IP, so the IP stays the same.");
            Toast(_s.NoPhone ? Loc.T("The IP stays the same: no phone mode has no IP to change.") : IphoneByHand ? Loc.T("The IP stays the same. The iPhone changes its IP by hand: use Change IP.")
                : Loc.T("The IP stays the same: the phone isn't ready to change it."), false);
        }
        // The account first: protection isn't turned on for a switch that then has no account to go to
        AccountItem next = null;
        if (steps.Account && (next = PickQuick(s)) == null) return false;
        // Steam has to let the switch happen before the IP changes or CS2 closes for it (a link, a loginusers.vdf it can't write back)
        if (next != null && !_demo && _logIn == null && SwitchProblem(next) is string cant) { Log.Warn($"{from}: {cant}"); Toast(cant, Tone.Error); return false; }
        // Protection off: a new phone IP isn't what servers see (they see your home IP). With "Use the app with protection off" the IP
        // step is left out and said so; without it, or after a ban (the home IP is the banned one), one question turns protection on
        // first, as Join does, or nothing starts.
        if (ip && !_demo && !_s.NoPhone && IpStep(_protOn, _s.UseWithProtectionOff, steps.Ban) is var step && step != IpWhenOff.Change)
        {
            if (step == IpWhenOff.Skip)
            {
                ip = false;
                Log.Info($"{from}: protection is off, so servers see your home IP and the IP stays the same.");
                Toast(Loc.T("Protection is off: servers see your home IP, so the IP isn't changed."), false);
            }
            else
            {
                var why = steps.Ban ? Loc.T("After a ban the server knows your home IP, so going back from it bans the next account too. ") : "";
                if (!await Ask(Loc.T("Protection is off"), why + Loc.T("A new IP only counts with protection on: with it off, servers see your home IP. Turn protection on first, then go on?"), Loc.T("Turn on and go on"))) return false;
                using var cancel = CancelOnly();
                if (!await TurnProtectionOn(ask: false) || CommandCancelled) return false;
            }
        }
        if (!ip && next == null && s == null) { Toast(NothingText(steps.Ip || ipLeftOut != null, steps.Rejoin, ipLeftOut, serverOld), false); return false; }
        Log.Info($"{from}: " + string.Join(", ", new[] { ip ? "new IP" : null, next != null ? $"log in to {next.Name}" : null, s != null ? $"rejoin {s.Key}" : null }.Where(x => x != null)) + ".");
        if (s != null) _wanted = AskedNow(s);   // here, not after the IP change and the login: a server you go to meanwhile is your newer choice
        if (s != null && next != null && !_wanted.ByItself) _wanted.OpensCs2 = true;   // the login closes CS2 anyway; for an automation, you closing it before that ends the rejoin
        var placeThen = Cs2PlaceNow();
        _rejoining = true;
        UpdateRejoinBtn();
        ShowCancel();
        try
        {
            if (ip && _demo) { ShowProgress($"Attempt 1/{_s.MaxAttempts}: phone data off for {_s.OffSeconds} s…"); await Task.Delay(1500); HideProgress(); }
            else if (ip && !await ChangeIp(confirm: false)) return false;
            // Cancel during a step stops here, after it: an IP change or a login is never left half done.
            if (StopAfterStep(ip ? "the new IP" : null)) return false;
            // A new account restarts Steam through the new IP; Connect waits for its session before joining.
            // The login closes CS2: not on a game you went to while the IP was changing
            if (next != null && SwitchPullsOut(s, placeThen)) return false;
            if (next != null && s != null) _wanted.OpensCs2 = true;
            if (next != null && !await (_logIn?.Invoke(next) ?? SwitchTo(next, cs2: s == null, ask: false, openWith: steps.OpenWith))) return false;
            if (StopAfterStep(next != null ? "the login to {0}" : null, next?.Name)) return false;
            if (s == null) return true;
            // Same account on a new IP: Steam has to log in again. If it hasn't within 20 s, restart it (a dialog can't be seen in game).
            if (ip && next == null && !_demo && Steam.IsRunning && !await WaitSteamReady(20))
                return !CommandCancelled && await RestartSteamAndConnect(s, steps.OpenWith);
            return await Connect(s, openWith: steps.OpenWith);
        }
        finally { _rejoining = false; UpdateRejoinBtn(); ShowCancel(); }
    }

    /// <summary>
    /// A switch left with nothing to run. <paramref name="ipSkipped"/>: the IP step was on but the IP can't change now (said just before);
    /// <paramref name="serverMissing"/>: the rejoin step was on but there is no last server in your list. Only with every step off, Settings.
    /// <paramref name="ipWhy"/>: why the IP stays, when nothing said it before (no phone mode, the phone not ready on ADB).
    /// <paramref name="serverOld"/>: the last server is in your list but from an earlier game (<see cref="RejoinRecent"/>).
    /// </summary>
    public static string NothingText(bool ipSkipped, bool serverMissing, string ipWhy = null, bool serverOld = false) => !ipSkipped && !serverMissing
        ? Loc.T("Next account has nothing to do: turn on at least one step in Settings > Quick actions and keys > Next account.")
        : Loc.F("Nothing to do now: {0}.", string.Join(Loc.T(" and "), new[] { ipSkipped ? Loc.T("the IP stays the same") + (ipWhy != null ? Loc.F(" ({0})", Loc.T(ipWhy)) : "") : null,
            serverMissing ? (serverOld ? Loc.T("there is no recent server to rejoin") : Loc.T("the last server isn't in your list")) : null }.Where(x => x != null)));

    public enum IpWhenOff { Change, Skip, AskTurnOn }

    /// <summary>
    /// The IP step of Next account (and the rejoins) by protection: on, the IP changes; off, servers see the home IP, so it is
    /// left out with "Use the app with protection off", else protection is turned on first (one question). After a ban the home IP is
    /// the refused one, so the option never skips the new IP there. No phone mode is handled before.
    /// </summary>
    public static IpWhenOff IpStep(bool protOn, bool useWithOff, bool afterBan = false) =>
        protOn ? IpWhenOff.Change : useWithOff && !afterBan ? IpWhenOff.Skip : IpWhenOff.AskTurnOn;

    /// <summary>True when Cancel was pressed during a step of a switch: says what was done and that nothing else starts.</summary>
    bool StopAfterStep(string done, string arg = null)
    {
        if (!_stopAfterStep && !CommandCancelled) return false;
        if (_stopAfterStep)
        {
            // done is an English template ("the login to {0}", arg its value): the Log keeps it in English, the toast translates it
            var doneEn = done == null ? null : arg == null ? done : string.Format(done, arg);
            var doneNow = done == null ? null : arg == null ? Loc.T(done) : Loc.F(done, arg);
            Log.Info($"{Loc.En(_command)} stopped after " + (doneEn ?? "the last step") + ", as asked.");
            Toast((doneNow == null ? Loc.T("Stopped.") : Loc.F("Stopped after {0}.", doneNow)) + Loc.T(" Nothing else was started."), Tone.Info);
        }
        return true;
    }

    const int FullTries = 8;
    string _fullServer, _rejoinTarget;
    DateTime _fullSince, _rejoinAt;
    int _fullTries;
    static readonly TimeSpan FullEvery = TimeSpan.FromSeconds(15);
    /// <summary>The tests' own wait (null in the app: Task.Delay).</summary>
    Func<TimeSpan, Task> _pause = null;
    /// <summary>The tests' own login of a switch, which never touches Steam (null in the app: SwitchTo).</summary>
    Func<AccountItem, Task<bool>> _logIn = null;

    /// <summary>
    /// 15 s after the server said full: joins it again, unless you said otherwise meanwhile (Cancel, any join or command of yours, CS2
    /// closed, the app closing, the PC asleep), CS2 is on that server by now or went to another. It used to look only at the last one:
    /// a wait for a slot you cancelled still joined 15 s later.
    /// </summary>
    async Task RetryFull(ServerItem s)
    {
        var wanted = _fullRetry = new(s.Key, Cs2PlaceNow(), OnHome) { ByItself = true, Auto = _sentJoin?.Key == s.Key ? _sentJoin.Auto : null };   // one at a time: a newer refusal takes its place
        bool Over()
        {
            if (!ReferenceEquals(_fullRetry, wanted)) return true;
            // the app's closing question on screen, and nothing closing yet: another round, in case you stay
            if (Joins.WhyNot(wanted, new(Closing: JoinsStop && (AppClosing || _restored || _quitting))) is var why && why == JoinOver.None) return false;
            Log.Info($"Not trying {s.Key} again: {JoinOverForLog(why)}.");
            return true;
        }
        var pause = _pause ?? Task.Delay;
        await pause(FullEvery);
        // Another command or a question open: wait another round instead of being refused or closing the question
        for (var i = 0; i < FullTries && !SlotAutoJoins(true, CommandBusy, Dialog.Visibility == Visibility.Visible); i++)
        {
            if (Over()) return;
            await pause(FullEvery);
        }
        if (Over()) return;
        if (_fullServer == s.Key && !_kicks.OnValve && Steam.Cs2Running && PlaceNow != s.Key && _servers.Contains(s) && SlotAutoJoins(true, CommandBusy, Dialog.Visibility == Visibility.Visible))
        {
            _wantedNext = wanted;
            await Join(s, fromSlotWait: true, full: true);
            _wantedNext = null;   // refused before it began: never handed to another command
        }
    }

    /// <summary>CS2 connected to a server: the retry on the full one goes on only if it is that same server (or CS2 says no server).</summary>
    public static bool FullRetryStops(string fullServer, string connectedTo) => fullServer != null && connectedTo != null && connectedTo != fullServer;

    /// <summary>For the stats: a Rejoin counts as back when CS2 connects to that server within 3 minutes.</summary>
    void RejoinBack(string server)
    {
        if (_rejoinTarget == null || server != _rejoinTarget || DateTime.Now - _rejoinAt > TimeSpan.FromMinutes(3)) return;
        _rejoinTarget = null;
        Telemetry.Rejoin("back");
    }

    async void Rejoin_Click(object sender, RoutedEventArgs e) => await ChangeIpAndRejoin("Button");

    /// <summary>
    /// The rejoin hotkey and the button: new IP, same account, back to the last server (with all the usual checks).
    /// If that account is banned there, the same account would be refused again, so it also switches account.
    /// </summary>
    Task<bool> ChangeIpAndRejoin(string from)
    {
        // No server to go back to: nothing starts, so the IP doesn't change and drop you from the game for nothing
        if (!_servers.Any(x => x.Key == _s.LastServer))
        {
            var why = NoRejoinWhy(_s.LastServer);
            Log.Info($"{from}: not rejoining. {Loc.En(why)}");
            Toast(why, false);
            if (RefusalHeard(from)) Sound(Tones.Kind.Failed);   // pressed in game: the toast isn't seen there
            return Task.FromResult(false);
        }
        Telemetry.Rejoin("try");
        (_rejoinTarget, _rejoinAt) = (_s.LastServer, DateTime.Now);
        // CS2 on a Valve server or on another server: only the new IP, with no ban check on the last server (RunSwitch leaves the rejoin out and says why)
        if (RejoinElsewhereNow != NoRejoin.None || !BannedOnLast()) return RunCommand(Loc.T(RejoinName(_s.NoPhone, _protOn, _s.UseWithProtectionOff)), Loc.T("starting…"), () => RunSwitch(new SwitchSteps(true, false, true, true), from));
        Log.Info($"{from}: {ActiveAccount()?.Name} is banned on {_s.LastServer}, so the rejoin also switches account.");
        return RejoinAfterBan(from);
    }

    /// <summary>
    /// The rejoin's name in the top bar and the Log: always "Change IP &amp; rejoin" (one name, docs/DESIGN.md). With protection off
    /// and the option the IP step is left out; the button's tooltip and the Quick actions line say so, the name stays.
    /// </summary>
    public static string RejoinName(bool noPhone, bool protOn, bool useWithOff) => "Change IP & rejoin";

    /// <summary>The button on Connection: the same name in every state (after a ban too).</summary>
    public static string RejoinBtnText(bool noPhone, bool protOn, bool useWithOff, bool bannedOnLast) => Loc.T(RejoinName(noPhone, protOn, useWithOff));

    /// <summary>
    /// The rejoin hotkey on an iPhone, where the click would change the IP: refused, because the iPhone's Change IP is guided in the app
    /// (Airplane Mode on and off) and that can't be seen in game. Not when the IP step is left out, nor after a ban (the IP stays then).
    /// </summary>
    public static bool RejoinHotkeyRefused(bool iphoneByHand, bool noPhone, bool protOn, bool useWithOff, bool bannedOnLast) =>
        iphoneByHand && !noPhone && !bannedOnLast && IpStep(protOn, useWithOff) != IpWhenOff.Skip;

    /// <summary>
    /// The switch hotkey on an iPhone, the same rule: refused when the click would change the IP (<paramref name="steps"/> from
    /// <see cref="QuickSteps"/> still has it, and protection off with the option doesn't leave it out).
    /// </summary>
    public static bool SwitchHotkeyRefused(bool iphoneByHand, SwitchSteps steps, bool protOn, bool useWithOff) =>
        iphoneByHand && steps.Ip && IpStep(protOn, useWithOff) != IpWhenOff.Skip;

    /// <summary>The switch hotkey: as the button, except on an iPhone when it would change the IP, where nothing starts and a toast says why.</summary>
    Task SwitchFromHotkey(string from)
    {
        if (!SwitchHotkeyRefused(IphoneByHand, QuickChoice, _protOn, _s.UseWithProtectionOff)) return QuickSwitch(from);
        Log.Info($"{from}: not switching. {Loc.En(IphoneHotkeyText)}");
        Toast(IphoneHotkeyText, false);
        Sound(Tones.Kind.Failed);   // a hotkey is pressed in game, where the toast isn't seen
        return Task.CompletedTask;
    }

    /// <summary>A refusal from a hotkey or the tray is heard (Failed): the window, and its toast, may be behind the game.</summary>
    public static bool RefusalHeard(string from) => from != null && (from.StartsWith("Hotkey", StringComparison.Ordinal) || from == "Tray");

    public static string IphoneHotkeyText => Loc.T("On an iPhone, Change IP is done in the app: its Airplane Mode steps can't be seen in game.");

    /// <summary>The rejoin hotkey: as the button, except on an iPhone, where nothing starts and a toast says why.</summary>
    Task RejoinFromHotkey(string from)
    {
        if (!RejoinHotkeyRefused(IphoneByHand, _s.NoPhone, _protOn, _s.UseWithProtectionOff, BannedOnLast())) return ChangeIpAndRejoin(from);
        Log.Info($"{from}: not rejoining. {Loc.En(IphoneHotkeyText)}");
        Toast(IphoneHotkeyText, false);
        Sound(Tones.Kind.Failed);
        return Task.CompletedTask;
    }
}
