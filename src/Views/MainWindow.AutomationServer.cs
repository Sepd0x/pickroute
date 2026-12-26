using SRT.Core;

namespace SRT;

// The server automations (Core/Automation/ServerPick.cs): the server you are on asked every 30 s for its players while one of them is
// on (only a community server of your Servers list, through the same connection the Servers page asks from, never Valve's), and their
// steps: the next server of a chain (the normal Join), closing CS2, waiting for the flagged players to leave, joining again.
public partial class MainWindow
{
    DateTime _autoServerAt, _chainAskedAt;
    bool _autoServerBusy;
    /// <summary>Servers an automation took you off because a flagged player came: out of the chain for <see cref="LeftFor"/>.</summary>
    readonly Dictionary<string, DateTime> _autoLeft = new();
    public static readonly TimeSpan LeftFor = TimeSpan.FromMinutes(10), AskEvery = TimeSpan.FromSeconds(30), ChainEvery = TimeSpan.FromSeconds(60),
        GoneEvery = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Whether the server you are on is asked for the automations now: one of them reads it, CS2 is on a community server (never one
    /// of Valve's, and the console says which), the server is in your list and Servers is on. Its last answer is used while under 30 s old.
    /// </summary>
    public static bool AsksServer(bool anyOn, bool cs2Running, bool onValve, string consoleServer, bool inList, bool serversOn) =>
        anyOn && cs2Running && !onValve && consoleServer != null && inList && serversOn;

    /// <summary>
    /// With "a player you flagged joins" on, the server you are on is asked every 5 s (one answer with a flagged name fires, so a staff
    /// is seen within about 5 s; the console line of their join, when the server writes one, at once). Only that one server: an answer
    /// is 3 small packets, 36 a minute, well under what a server browser sends. With only "few players", every 30 s.
    /// </summary>
    /// "Your server lags" asks as often too: its ping and the answers lost are counted from those asks.
    public static TimeSpan WatchEvery(bool playerJoinedOn, bool lagOn = false) =>
        DataNow.Seconds(playerJoinedOn || lagOn ? DataParam.FlaggedAskSeconds : DataParam.ServerAskSeconds);   // 5 s and AskEvery, unless a data update sets them

    /// <summary>The pace one server automation asks at: its own "Check the server every", or as before (<see cref="WatchEvery(bool, bool)"/>).</summary>
    public static TimeSpan AskEveryOf(AutoSetup s, AutoTrigger t) => s?.AskSeconds is int a
        ? TimeSpan.FromSeconds(Math.Clamp(a, AutoSetup.MinAsk, AutoSetup.MaxAsk))
        : WatchEvery(t == AutoTrigger.PlayerJoined, t == AutoTrigger.ServerLag);

    /// <summary>The watch's pace: the fastest of the server automations on (null: none is on).</summary>
    public static TimeSpan? WatchEvery(IEnumerable<AutoSetup> setups)
    {
        var paces = (setups ?? []).Where(s => s is { On: true, Paused: false }).Select(s => (s, t: AutoCatalog.Of(s)?.Trigger))
            .Where(x => x.t is { } t && AutoCatalog.FromServer(t)).Select(x => AskEveryOf(x.s, x.t.Value)).ToList();
        return paces.Count == 0 ? null : paces.Min();
    }

    /// <summary>
    /// The watch is called every second. How often it reads the rest (CS2's process, the list): every 5 s, or at the pace when it is
    /// faster; and how long after its last ask it asks again: the pace less 3 s, or less half a second under 5 s (a tick a moment early
    /// doesn't wait a whole second more).
    /// </summary>
    public static TimeSpan WatchLook(TimeSpan every) => every < TimeSpan.FromSeconds(5) ? every - TimeSpan.FromSeconds(0.5) : TimeSpan.FromSeconds(5);

    public static TimeSpan WatchGap(TimeSpan every) => every < TimeSpan.FromSeconds(5) ? every - TimeSpan.FromSeconds(0.5) : every - TimeSpan.FromSeconds(3);

    /// <summary>
    /// An answer older than the pace less this is asked again; a newer one (the Servers page's own) is used. Up to 1 s: an answer comes
    /// a moment after its ask, so at the pace itself every other tick used the last one and the server was asked half as often.
    /// </summary>
    public static TimeSpan WatchSlack(TimeSpan every) => TimeSpan.FromTicks(Math.Min(TimeSpan.TicksPerSecond, every.Ticks / 2));

    /// <summary>
    /// One ask of the watch, for "your server lags": the ping of a new answer, -1 for an ask that got none, null when there is nothing
    /// new to count (no ask was sent and the answer is one already counted, or none was sent at all).
    /// </summary>
    public static int? LagSample(bool asked, bool answered, int pingMs, DateTime answeredAt, DateTime countedAt) =>
        asked && !answered ? -1 : answered && answeredAt != countedAt && pingMs >= 0 ? pingMs : null;

    /// <summary>
    /// What "your server lags" counts of one ask at <paramref name="every"/>: a lost answer asked under 5 s isn't counted (a server's
    /// limit on queries per IP drops some of them with no lag at all); an answer is.
    /// </summary>
    public static int? LagCounted(int? sample, TimeSpan every) => sample < 0 && every < AskBackoff.Slow ? null : sample;

    DateTime _lagCountedAt;
    readonly AskBackoff _askBackoff = new();

    /// <summary>
    /// Why the server you are on isn't read for the automations, with CS2 open and one of them on (said once in the Log for each
    /// server): a Valve server, a console that can't say the server (<see cref="NoServerWhy"/>), a server not in your list, Servers off.
    /// Null: it is read, or there is no server to read (CS2 in the menu or loading).
    /// </summary>
    public static string WatchBlock(bool onValve, string consoleServer, bool inList, bool serversOn, ConsoleState console = ConsoleState.Off) =>
        onValve ? "CS2 is on a Valve server, where they never run"
        : consoleServer == null ? NoServerWhy(console)
        : !inList ? $"the server you are on ({consoleServer}) isn't in your Servers list, so it isn't asked"
        : !serversOn ? "Servers is off in Settings > Modules, so no server is asked"
        : null;

    /// <summary>
    /// <see cref="WatchBlock"/> for Test, in the app's language: why the server a test pretends on wouldn't be asked now, so the real
    /// event never comes. With CS2 closed only what is known without it (Servers off, a server not in your list). Null: it would be asked.
    /// </summary>
    public static string WatchBlockText(bool cs2Running, bool onValve, string consoleServer, bool inList, bool serversOn) =>
        cs2Running && onValve ? Loc.T("you're on a Valve server")
        : cs2Running && consoleServer == null ? Loc.T("CS2's console doesn't say which server you are on: join a community server, or close and reopen CS2 so it writes its console log")
        : !inList ? Loc.T("The server isn't in your Servers list")
        : !serversOn ? Loc.T("Servers is off in Settings > Modules")
        : null;

    /// <summary>What the watch said for the server you are on, so the Log says each reason once there (a new server or a new CS2: once again).</summary>
    readonly HashSet<string> _watchSaid = new();
    string _watchSaidFor;
    DateTime _autoWatchLookedAt;

    void WatchSay(string server, string text)
    {
        if (WatchNews(server, text)) Log.Info("Automations: " + text + ".");
    }

    /// <summary>False when it was said already there (also in another line's words: the warning of a CS2 without its console log).</summary>
    bool WatchNews(string server, string text)
    {
        if (_watchSaidFor != server) { _watchSaid.Clear(); _watchSaidFor = server; }
        return _watchSaid.Add(text);
    }

    /// <summary>The 15 s or 30 s watch: asks the server you are on and raises PlayerJoined and FewPlayers with what it answered.</summary>
    async Task AutoWatchServer()
    {
        if (_demo || _restored || _autoServerBusy) return;
        if (ProjectSwitches.Off(ProjectSwitch.ServerAutomations) != null || AutoProjectOff()) return;   // turned off by the project: the server isn't asked
        var on = AutoSetups.Where(s => s is { On: true, Paused: false }).Select(s => AutoCatalog.Of(s)?.Trigger).Where(t => t is { } x && AutoCatalog.FromServer(x)).ToList();
        if (on.Count == 0 || WatchEvery(AutoSetups) is not TimeSpan picked) return;
        // a server that drops answers asked under 5 s (a limit on queries per IP) is asked every 5 s for a while
        var every = _askBackoff.Pace(_consoleServer, picked, DateTime.Now);
        // called every second: the rest (CS2's process, the list) is read at most every 5 s, or at a faster pace you picked
        if (AppClock.Within(_autoWatchLookedAt, DateTime.Now, WatchLook(every))) return;
        _autoWatchLookedAt = DateTime.Now;
        if (!Steam.Cs2Running) return;
        var key = _consoleServer;
        var srv = key == null ? null : _servers.FirstOrDefault(x => x.Key == key);
        if (!AsksServer(on.Count > 0, Steam.Cs2Running, _kicks.OnValve, key, srv != null, ServersAsked(_s.Parts)))
        {
            // said once, so "the automation did nothing" has its reason in the Log
            if (WatchBlock(_kicks.OnValve, key, srv != null, ServersAsked(_s.Parts), ConsoleStateNow) is string why) WatchSay(key ?? "-", why);
            return;
        }
        var joinedOn = on.Contains(AutoTrigger.PlayerJoined);
        var lagOn = on.Contains(AutoTrigger.ServerLag);
        if (AppClock.Within(_autoServerAt, DateTime.Now, WatchGap(every))) return;
        _autoServerAt = DateTime.Now;
        _autoServerBusy = true;
        try
        {
            var asked = false;
            var answered = false;
            // a server not routed through the phone yet isn't asked at all (QueryOne): that is no lost answer
            if (DateTime.Now - srv.AnsweredAt >= every - WatchSlack(every) && AskEgress() is Adapter eg) { asked = OnHome || Routed(srv); answered = await QueryOne(srv, eg); }
            else answered = srv.Answered == true;
            if (asked && _askBackoff.Asked(key, every, answered, DateTime.Now))
                Log.Info($"Automations: {key} didn't answer {AskBackoff.Lost} of the last {AskBackoff.Window} asks under 5 s, so it is asked every 5 s for {AskBackoff.For.TotalMinutes:0} min.");
            // the server's own lag: each ask counts once (its ping, or no answer), through the phone as CS2's own traffic goes; an answer
            // lost under 5 s may be the server's own limit on queries, not lag
            if (lagOn && LagCounted(LagSample(asked, answered, srv.PingMs, srv.AnsweredAt, _lagCountedAt), every) is int ms)
            {
                if (ms >= 0) _lagCountedAt = srv.AnsweredAt;
                AutoRaise(new AutoEvent(AutoTrigger.ServerLag, DateTime.Now) { Server = key, PingMs = ms });
            }
            // the second source: flags with a SteamID whose public Steam profile says they are on this server. Read whether or not the
            // server answers (it is the source that needs no answer: a server not routed yet, protection off, a blocked query). In the
            // background: a slow steamcommunity.com held the watch up to 2 min, so two answers never came close enough to count a name
            if (joinedOn) _ = RefreshAutoProfiles();
            var byId = ByProfileOn(key);
            var fresh = srv.Answered == true && DateTime.Now - srv.AnsweredAt <= every + TimeSpan.FromSeconds(15);
            var present = FlaggedNow(srv, every, DateTime.Now);
            // no answer is not "nobody there": only the profiles say who is on it then
            if (!fresh) WatchSay(key, $"{key} didn't answer through the phone, so who is on it isn't known" + (joinedOn && byId.Count > 0 ? " by name (their Steam profiles still say it)" : ""));
            else if (joinedOn && srv.Players == null && byId.Count == 0) WatchSay(key, $"{key} doesn't share its player list, so a flagged player can't be seen by name there");
            if (joinedOn) foreach (var p in (present ?? []).Concat(byId).Where(p => AutoSetups.Any(s => s is { On: true } && AutoCatalog.Of(s)?.Trigger == AutoTrigger.PlayerJoined && s.LabelCounts(p.Label))))
                WatchSay(key, SeenText(p, key));
            foreach (var raised in WatchStep(key, DateTime.Now, fresh, present, byId, Math.Max(0, srv.PlayerCount - srv.Bots), joinedOn, on.Contains(AutoTrigger.FewPlayers)))
                AutoRaise(raised);
        }
        catch (Exception ex) { Log.WarnOnce("auto-server|" + ex.GetType().Name, "Automations: asking the server you are on failed: " + ex.Message); }
        finally { _autoServerBusy = false; }
    }

    /// <summary>
    /// What one ask of the watch raises, from what it read of the server you are on (<paramref name="key"/>): <paramref name="answered"/>,
    /// a fresh answer; <paramref name="present"/>, the flagged players its name list has (null: a hidden list, or no answer);
    /// <paramref name="byId"/>, the flags whose Steam profile says they are on it, which need no answer. A flagged player raises
    /// PlayerJoined with the answer or, without one, from the profiles alone (then nobody counts as gone from it: the names weren't
    /// read). Few players only from an answer.
    /// </summary>
    public static List<AutoEvent> WatchStep(string key, DateTime now, bool answered, IReadOnlyList<SeenPlayer> present, IReadOnlyList<SeenPlayer> byId,
        int players, bool joinedOn, bool fewOn)
    {
        var raised = new List<AutoEvent>();
        if (!answered) present = null;
        byId ??= [];
        // a server that hides its player list says nothing about who came (only the profiles can)
        if (joinedOn && (present != null || byId.Count > 0))
            raised.Add(new AutoEvent(AutoTrigger.PlayerJoined, now) { Server = key, Present = (present ?? []).Concat(byId).ToList(), Players = answered ? players : 0, Partial = !answered });
        if (fewOn && answered)
            raised.Add(new AutoEvent(AutoTrigger.FewPlayers, now) { Server = key, Present = present, Players = players });
        return raised;
    }

    /// <summary>
    /// The Log line when a flagged player an automation counts is seen on your server (once per server): by name it runs on the next
    /// answer that has them too; by profile, now. If it then doesn't run, its record in What happened (and the Log) says why.
    /// </summary>
    public static string SeenText(SeenPlayer p, string server) =>
        $"flagged player {p.Name} ({p.Label}) is on {server} {(p.ById ? "by their Steam profile" : "by name")}: the automation for them runs now (What happened says what it did)";

    // ---- CS2's console: the join of a flagged player, when the server (or its plugins) writes it, fires at once

    const System.Text.RegularExpressions.RegexOptions Rx = System.Text.RegularExpressions.RegexOptions.IgnoreCase
        | System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled;
    static readonly System.Text.RegularExpressions.Regex JoinWords = new(@"\b(connect(ed|ing|s)?|joined|joins|has joined|entrou|conectou|ligou-se|se ha unido|beigetreten|dołączył)\b", Rx);
    // CS2's own channels (the engine, its networking) and chat, which any player can type: never a join said by the server
    static readonly System.Text.RegularExpressions.Regex NotServerSays = new(
        @"^\s*(\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?((\*DEAD\*\s*)?(\[(ALL|CT|T|TEAM|SPEC|SPECTATOR)\]|\((Counter-)?Terrorist\)|\(Spectator\))|\[(Client|Networking|SteamNetSockets|NetSteamConn|Server|Steam|Developer|HostStateManager|Engine)\])", Rx);

    /// <summary>
    /// The flagged player a console line says joined, or null: a line the server or a plugin writes (never CS2's own channels, never
    /// chat), with a join word and the flag's name as a whole word (3 characters at least). Anyone can pick the same name, as with the list.
    /// </summary>
    public static SeenPlayer ConsoleJoin(string line, IEnumerable<SeenPlayer> flagged)
    {
        if (string.IsNullOrEmpty(line) || line.Length > 400 || !JoinWords.IsMatch(line) || NotServerSays.IsMatch(line)) return null;
        foreach (var f in flagged ?? [])
        {
            var n = f?.Name?.Trim();
            if (n is not { Length: >= 3 }) continue;
            var at = line.IndexOf(n, StringComparison.OrdinalIgnoreCase);
            while (at >= 0)
            {
                var before = at == 0 || !char.IsLetterOrDigit(line[at - 1]);
                var after = at + n.Length >= line.Length || !char.IsLetterOrDigit(line[at + n.Length]);
                // "Someone: text" before the name is chat in a plugin's format ("[VIP] Bob: is AdminBob connected?"), which any player can type
                var chat = line.LastIndexOf(": ", Math.Max(0, at - 1), StringComparison.Ordinal) >= 0;
                if (before && after && !chat) return f;
                at = line.IndexOf(n, at + 1, StringComparison.OrdinalIgnoreCase);
            }
        }
        return null;
    }

    /// <summary>A console line: a flagged player an automation counts joining the community server you are on fires PlayerJoined now.</summary>
    void AutoConsoleSeen(string line)
    {
        if (_demo || _kicks.OnValve || _consoleServer is not string key) return;
        var autos = AutoSetups.Where(s => s is { On: true, Paused: false } && AutoCatalog.Of(s)?.Trigger == AutoTrigger.PlayerJoined).ToList();
        if (autos.Count == 0 || !JoinWords.IsMatch(line ?? "")) return;
        var flagged = _flags.Where(f => autos.Any(a => a.LabelCounts(f.Label))).SelectMany(f => new[] { f.Name, f.Persona }.Where(n => n != null).Distinct().Select(n => new SeenPlayer(n, f.Label)));
        if (ConsoleJoin(line, flagged) is not { } p) return;
        WatchSay(key, $"flagged player {p.Name} ({p.Label}) joined {key}, as CS2's console says: the automation for them runs now");
        AutoRaise(new AutoEvent(AutoTrigger.PlayerJoined, DateTime.Now) { Server = key, Present = [p], Partial = true });
    }

    /// <summary>Where the servers are asked from, as the Servers page does: the phone, or home when that is on purpose.</summary>
    Adapter AskEgress() => OnHome && _last?.Unprotected == true ? HomeAdapter : _last?.Egress;

    ServerItem ListServer(string key) => key == null ? null : _servers.FirstOrDefault(x => x.Key == key);

    /// <summary>The chain's servers that are still in your list, in its order.</summary>
    List<ServerItem> ChainServers(AutoStep step) => (step.Chain ?? []).Select(ListServer).Where(x => x != null).ToList();

    /// <summary>A server of the chain as the app knows it now. A flagged player counts only for a run a flagged player started.</summary>
    ChainServer ChainOf(ServerItem x, AutoSetup s, AutoEvent e) => new(x.Key, x.Title, x.Answered == true, Math.Max(0, x.PlayerCount - x.Bots), x.Bots, x.MaxPlayers,
        Banned: ActiveAccount()?.BanFor(x.Key, x.ServerName, x.Network) != null,
        FlaggedThere: e.Trigger == AutoTrigger.PlayerJoined && x.Players?.Any(p => p.Flag != null && s.LabelCounts(p.Flag.Label)) == true,
        Map: x.Answered == true ? x.Map : null);

    List<string> RecentlyLeft()
    {
        foreach (var k in _autoLeft.Where(x => DateTime.Now - x.Value > LeftFor || x.Value > DateTime.Now).Select(x => x.Key).ToList()) _autoLeft.Remove(k);
        return _autoLeft.Keys.ToList();
    }

    /// <summary>What a server step would do now (Test and every run read it first). Null: not one of them.</summary>
    AutoPlan ServerPlan(AutoStep step, AutoSetup s, AutoEvent e)
    {
        switch (step.Action)
        {
            case AutoCatalog.NextServer:
            {
                if (!ServersAsked(_s.Parts)) return new(false, Loc.T("Servers is off in Settings > Modules"));
                var chain = ChainServers(step);
                if ((step.Chain?.Count ?? 0) == 0) return new(false, Loc.T("no servers picked for the chain"));
                if (chain.Count == 0) return new(false, Loc.T("the chain's servers aren't in your Servers list any more"));
                // by their last answers (the run asks them again)
                var pick = ServerPick.Next(chain.Select(x => ChainOf(x, s, e)).ToList(), e.Server ?? _consoleServer, RecentlyLeft(), step.MinPlayers, step.MinSlots, step.Fullest, out _, step.Maps);
                return new(true, pick == null ? Loc.F("{0}; by their last answers none fits now", AutoCatalog.ChainText(step))
                    : Loc.F("{0}; by their last answers: {1}", AutoCatalog.ChainText(step), pick.Title));
            }
            case AutoCatalog.CloseCs2:
                if (!Steam.Cs2Running && !e.Pretend) return new(false, Loc.T("CS2 isn't open"));
                return new(true, ListServer(e.Server) is { } left ? Loc.F("close CS2 (you leave {0})", left.Title) : Loc.T("close CS2"));
            case AutoCatalog.WaitGone:
            {
                if (e.Trigger != AutoTrigger.PlayerJoined) return new(false, Loc.T("it only waits after a player you flagged joins"));
                if (ListServer(e.Server) is not { } srv) return new(false, Loc.T("the server isn't in your Servers list"));
                return new(true, Loc.F("wait up to {0} min for {1} to leave {2}", step.Minutes ?? 30, AutoEngine.Who(e.Who), srv.Title));
            }
            case AutoCatalog.Rejoin:
                if (BackTo(e) == null) return new(false, Loc.T("no server to rejoin"));
                return ListServer(BackTo(e)) is { } back ? new(true, Loc.F("join {0}", back.Title))
                    : new(false, Loc.T("the server isn't in your Servers list"));
            case AutoCatalog.WaitSlot:
                if (!ServersAsked(_s.Parts)) return new(false, Loc.T("Servers is off in Settings > Modules"));
                return ListServer(e.Server ?? _s.LastServer) is { } to ? new(true, Loc.F("wait up to {0} min for a free slot on {1} and join", step.Minutes ?? 10, to.Title))
                    : new(false, Loc.T("the server isn't in your Servers list"));
        }
        return null;
    }

    /// <summary>A server step, run. Null: not one of them.</summary>
    async Task<AutoDone> ServerRun(AutoStep step, AutoSetup s, AutoEvent e)
    {
        if (AutoCatalog.MovesServer(step.Action) && AutoOver(e, step.Action is AutoCatalog.Rejoin or AutoCatalog.WaitSlot ? ListServer(e.Server ?? _s.LastServer)?.Title : null) is { } over) return over;
        switch (step.Action)
        {
            case AutoCatalog.NextServer:
            {
                var chain = ChainServers(step);
                var at = YourPlace(e);
                // each server once, at most 12, 4 at a time, and the whole chain at most once a minute (answers under a minute old are used)
                if (!AppClock.Within(_chainAskedAt, DateTime.Now, ChainEvery) && AskEgress() is Adapter eg)
                {
                    _chainAskedAt = DateTime.Now;
                    var gate = new SemaphoreSlim(4);
                    await Task.WhenAll(chain.Take(AutoStepSetup.MaxChain).Select(async x =>
                    {
                        await gate.WaitAsync();
                        try { await QueryOne(x, eg); }
                        finally { gate.Release(); }
                    }));
                }
                var current = e.Server ?? _consoleServer;
                var pick = ServerPick.Next(chain.Select(x => ChainOf(x, s, e)).ToList(), current, RecentlyLeft(), step.MinPlayers, step.MinSlots, step.Fullest, out var why, step.Maps);
                if (pick == null) return new(true, Loc.F("No server of the chain fits ({0})", string.Join("; ", why))) { Else = true };
                if (e.Trigger == AutoTrigger.PlayerJoined && current != null) _autoLeft[current] = DateTime.Now;
                var to = ListServer(pick.Key);
                if (to == null) return new(false, Loc.F("Didn't join {0} (the Log says why)", pick.Title));
                var joined = await AutoJoin(to, false, () => Loc.F("Joined {0} ({1}/{2})", pick.Title, pick.Players, pick.Max), s, at);
                return joined.Ok ? joined with { Finish = true } : joined;
            }
            case AutoCatalog.CloseCs2:
            {
                if (JoinArrival.PullsOut(null, YourPlace(e), Cs2PlaceNow()))
                {
                    Log.Info("Automation: CS2 is on another server now, so it isn't closed.");
                    return new(false, Loc.T("CS2 is on another server now")) { Stop = true };
                }
                if (e.Trigger == AutoTrigger.PlayerJoined && e.Server != null) _autoLeft[e.Server] = DateTime.Now;
                await _cs2.Close("an automation");
                return Steam.Cs2Running ? new(false, Loc.T("CS2 didn't close")) : new(true, Loc.T("Closed CS2"));
            }
            case AutoCatalog.WaitGone:
                return await WaitGone(step, s, e);
            case AutoCatalog.Rejoin:
            {
                if (BackTo(e) == null) return new(false, Loc.T("no server to rejoin"));
                if (ListServer(BackTo(e)) is not { } back) return new(false, Loc.T("The server isn't in your Servers list"));
                _autoLeft.Remove(back.Key);
                return await AutoJoin(back, false, () => Loc.F("Joined {0}", back.Title), s, YourPlace(e));
            }
            case AutoCatalog.WaitSlot:
                return await WaitSlot(step, s, e);
        }
        return null;
    }

    /// <summary>The server an automation runs for: the one you were on when it happened, else where CS2 is as the step starts.</summary>
    string YourPlace(AutoEvent e) => AutoCatalog.YourServer(e) ?? Cs2PlaceNow();

    /// <summary>The server a Rejoin goes back to (<see cref="RejoinTarget"/>).</summary>
    string BackTo(AutoEvent e) => RejoinTarget(e.Trigger, e.Server, _s.LastServer);

    /// <summary>
    /// After CS2 closed, only the server it was on (<see cref="CrashServer"/>): none on a Valve match, in the menu or after a server from
    /// an earlier session, where the last server of the app would be a server you weren't on. Any other trigger: its server, else the last.
    /// </summary>
    public static string RejoinTarget(AutoTrigger trigger, string server, string last) => trigger == AutoTrigger.Cs2Closed ? server : server ?? last;

    /// <summary>
    /// The code that runs an automation's join (Ask then never waits on a question nobody sees). Per join: a question asked
    /// meanwhile from elsewhere (Quit's own, a note) is asked as always; before, the flag was the whole app's and Quit in the
    /// notification area got a "no" and didn't close.
    /// </summary>
    readonly AsyncLocal<bool> _autoJoinFlow = new();
    bool _autoJoining => _autoJoinFlow.Value;

    /// <summary>Automation joins running now (Quit stops them first), and whether this close stopped them already.</summary>
    int _autoJoinsRunning;
    bool _joinStoppedForClose;

    /// <summary>The question it skipped, if one.</summary>
    string _autoAsked, _autoToast, _autoTimedOut;

    /// <summary>The server the automation's join runs for (<see cref="YourPlace"/>), and whether CS2 was somewhere else by the time it would be sent.</summary>
    string _autoJoinFrom;
    bool _autoJoinElsewhere;

    /// <summary>Right before a join is sent: an automation's never takes you out of a server or a Valve match you went to meanwhile.</summary>
    bool AutoJoinPullsOut(ServerItem s)
    {
        if (!_autoJoining || !JoinArrival.PullsOut(s.Key, _autoJoinFrom, Cs2PlaceNow())) return false;
        Log.Info($"Automation join: CS2 is on another server now, so it doesn't join {s.Key}.");
        _commandDeclined = true;   // the pill just goes: nothing failed
        return _autoJoinElsewhere = true;
    }

    /// <summary>The engine's own yes on screen (Ask me each time, a kick read from a file) is being asked.</summary>
    bool _askingForAuto;

    /// <summary>The automation's question on screen now: another question waits for its answer instead of closing it.</summary>
    TaskCompletionSource<bool> _autoQuestion;

    /// <summary>How long an automation's question waits for an answer on screen, said in it, before it counts as a no.</summary>
    public static readonly TimeSpan AutoQuestionWait = TimeSpan.FromMinutes(2);

    public static string AutoQuestionNote() => Loc.F("An automation asks this. It waits {0} for your answer, then counts it as a no.", Fmt.Left(AutoQuestionWait));

    /// <summary>The time is up and the automation's question is still open: it closes as a no, and the Log says so.</summary>
    async Task AutoQuestionTimeout(TaskCompletionSource<bool> q, string title)
    {
        await Task.Delay(AutoQuestionWait);
        if (q.Task.IsCompleted || !ReferenceEquals(_dialogTcs, q)) return;
        _autoTimedOut = title;
        Log.Info($"Automation question \"{Loc.En(title)}\" had no answer in {AutoQuestionWait.TotalMinutes:0} min: counted as a no.");
        CloseDialog();
        q.TrySetResult(false);
    }

    /// <summary>The engine's yes on screen, as an automation's question (it waits its time and isn't closed by another question).</summary>
    Task<bool> AskForAutomation(string title, string text)
    {
        _askingForAuto = true;
        try { return Ask(title, text, Loc.T("Do it"), Loc.T("Not now"), danger: true); }
        finally { _askingForAuto = false; }
    }

    /// <summary>A join from an automation skips a question only when nobody can see it (the app minimized or in the tray).</summary>
    public static bool AutoJoinSkipsAsk(bool autoJoining, bool windowShown) => autoJoining && !windowShown;

    /// <summary>What a join does when Steam isn't on the connection CS2 uses.</summary>
    public enum SteamNetwork { Fine, Ask, JoinAnyway, Restart }

    /// <summary>
    /// Steam on the home network while CS2 goes through the phone (<paramref name="steamOnEgress"/> false, with Steam on the phone
    /// asked for): a join by hand asks Restart and join or Join anyway. An automation's join goes on, as Join anyway: the player is
    /// already in game that way, and Restart Steam would close CS2 in the middle of the move (it stopped on the question before,
    /// waiting 2 min with the game in front, or at once with the app hidden). With nothing for the restart to cut
    /// (<paramref name="nothingToCut"/>, <see cref="SteamRestartCutsNothing"/>), it does what Restart and join does.
    /// </summary>
    public static SteamNetwork SteamNetworkStep(bool steamOnPhoneWanted, bool? steamOnEgress, bool autoJoining, bool nothingToCut = false) =>
        !steamOnPhoneWanted || steamOnEgress != false ? SteamNetwork.Fine : !autoJoining ? SteamNetwork.Ask : nothingToCut ? SteamNetwork.Restart : SteamNetwork.JoinAnyway;

    /// <summary>
    /// An automation may restart Steam with nobody in front of the PC: nothing runs in it (<paramref name="gameOpen"/>: CS2, another
    /// game, or the app's own Idle and Achievements, which closing Steam stops half-way), and it logs in again by itself. An account
    /// not saved with Remember me, or not the one Steam logs in to next, would leave it on its login screen.
    /// </summary>
    public static bool SteamRestartCutsNothing(bool gameOpen, bool remembered, bool nextLogin) => !gameOpen && remembered && nextLogin;

    bool SteamRestartCutsNothingNow() => !(_steamUseNow ?? ReadSteamUse)().GameOpen
        && Steam.InUseSteamId() is string id && SteamRestartCutsNothing(false, Steam.Remembered(id), NextLogin(id));

    /// <summary>
    /// The normal Join (its checks, the protection, the full server), from an automation: a question it would ask with the app hidden
    /// is a "no", so the run never hangs on it, and the record says which question it was. "Joined" only once CS2's console names the
    /// server (<see cref="FollowJoin"/>): opening the address in Steam said it with CS2 still where it was.
    /// </summary>
    /// <param name="at">The server it runs for: with CS2 on another one by then, nothing is sent (<see cref="AutoJoinPullsOut"/>).</param>
    async Task<AutoDone> AutoJoin(ServerItem to, bool fromSlotWait, Func<string> joined, AutoSetup s, string at)
    {
        // read again: the step may have asked servers since it began
        if (_autoRun?.Value is { } since && AutoOver(since.Event, to.Title) is { } gone) return gone;
        JoinEnd? end = null;
        SentJoin sent = null;
        _autoAsked = _autoToast = _autoTimedOut = null;
        _autoJoinFrom = at;
        _autoJoinElsewhere = false;
        _autoJoinFlow.Value = true;   // this join's own code only (this method's flow)
        _autoJoinsRunning++;
        _joinStoppedForClose = false;
        bool ok;
        try
        {
            ok = await RunCommand(Loc.T("Join"), Loc.F("joining {0}…", to.Title), async () =>
            {
                _sentJoin = null;
                if (!await Connect(to, fromSlotWait)) return false;
                sent = _sentJoin;
                if (sent?.Key != to.Key) return true;   // nothing was sent: you chose to wait for a slot (or the demo)
                end = await FollowJoin(sent, s);
                // neither "done" nor "didn't finish" when it isn't known, or the server or you ended it: the pill just goes
                if (end is not (JoinEnd.Arrived or JoinEnd.Stayed or JoinEnd.NotThere)) _commandDeclined = true;
                return end == JoinEnd.Arrived;
            });
        }
        finally { _autoJoinsRunning--; }
        if (end == null && !ok && _autoRun?.Value is { } run && AutoOver(run.Event, to.Title) is { } over) return over;   // Cancel, or your own join, while it was checking
        if (end == null && !ok && !s.On) return JoinStep(JoinEnd.TurnedOff, to.Title, null, false);
        if (_autoJoinElsewhere) return JoinStep(JoinEnd.Elsewhere, to.Title, null, false) with { Moved = false };
        if (end is { } e) return JoinStep(e, to.Title, joined(), Cs2PlaceNow() != sent.From, sent.Refused);
        if (ok && _slotServer?.Key == to.Key) return new(true, Loc.F("Waiting for a slot on {0} ({1}).", to.Title, to.PlayersText)) { Moved = false };
        if (ok) return new(true, joined());
        return new(false, JoinFailedText(to.Title, _autoAsked, _autoTimedOut, _autoToast));
    }

    /// <summary>
    /// Why an automation's join didn't happen, always said (the record and the Log carry it): the question it couldn't ask with the
    /// app hidden, the one that got no answer in time, what the app said, or that the join stopped with nothing said.
    /// </summary>
    public static string JoinFailedText(string title, string skipped, string timedOut, string said) =>
        skipped != null ? Loc.F("Didn't join {0}: it would ask \"{1}\", and the app was hidden", title, Loc.T(skipped))
        : timedOut != null ? Loc.F("Didn't join {0}: \"{1}\" had no answer in {2}", title, Loc.T(timedOut), Fmt.Left(AutoQuestionWait))
        : said != null ? Loc.F("Didn't join {0}: {1}", title, said.TrimEnd('.'))
        : Loc.F("Didn't join {0}: the join stopped (you said no, or it was cancelled)", title);

    /// <summary>
    /// An event an automation of yours took (a kick, a full server): runs them, and when none got you back (held by a limit, a question
    /// it couldn't ask with the app hidden, a step that failed) and you haven't joined a server since, the app's own reply runs after
    /// all (<paramref name="fallback"/>). Why is in What happened and the Log.
    /// </summary>
    async Task AutoTookThen(AutoEvent e, Action fallback)
    {
        List<AutoRun> runs;
        try { runs = _demo || _restored || AutoProjectOff() ? [] : await Auto.Raise(e, AutoSetups.Where(x => x != null).ToList()); }
        catch (Exception ex) { Log.Warn("Automation: " + ex.Message); runs = []; }
        if (_restored || TookYouBack(runs, AutoSetups) || _joinedAt > e.At || Joins.EndedSince(e.Asked) != JoinOver.None) return;   // or you said otherwise: nothing to offer
        var why = runs.Select(AutoWhy).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "it didn't run";
        Log.Info($"Your automation didn't get you back ({Loc.En(why)}), so the app answers as it always does.");
        fallback();
    }

    /// <summary>A run that got you somewhere: done, by an automation that moves you or changes the IP or the account (one that only warns doesn't count).</summary>
    public static bool TookYouBack(IEnumerable<AutoRun> runs, IEnumerable<AutoSetup> setups) => runs.Any(r => r.End is RunEnd.Done or RunEnd.Sent
        && setups.FirstOrDefault(s => s?.Key == r.Id) is { } s && AutoCatalog.Of(s) is { } t && t.Steps.Any(x => AutoCatalog.MovesServer(x.Action) || AutoCatalog.ChangesIp(x.Action)));

    /// <summary>A server in "+ Add a server": "Retakes #2 · 203.0.113.1:27002"; with no name yet, its address once.</summary>
    public static string ChainServerText(string label, string name, string key)
    {
        var title = !string.IsNullOrWhiteSpace(label) ? label : !string.IsNullOrWhiteSpace(name) ? name : null;
        return title == null ? Loc.F("{0} (no name yet)", key) : $"{title} · {key}";
    }

    /// <summary>The servers for "+ Add a server": named ones by community and number, then the rest by address. Returns the keys.</summary>
    public static List<string> ChainMenuOrder(IEnumerable<(string Key, string Name, string Label)> servers) => servers
        .OrderBy(x => string.IsNullOrWhiteSpace(x.Label ?? x.Name) ? 1 : 0)
        .ThenBy(x => ServerNetwork.Tag(x.Name) ?? "", StringComparer.OrdinalIgnoreCase)
        .ThenBy(x => ServerChains.Mode(x.Name, ServerNetwork.Tag(x.Name)) ?? "", StringComparer.OrdinalIgnoreCase)
        .ThenBy(x => ServerChains.Order(x.Name))
        .ThenBy(x => x.Label ?? x.Name ?? "", StringComparer.OrdinalIgnoreCase)
        .ThenBy(x => x.Key, StringComparer.Ordinal)
        .Select(x => x.Key).ToList();

    /// <summary>
    /// What its steps do to your server, only those it has, for the question before it is on: "joining that server again", "the next
    /// server of your chain or closing CS2".
    /// </summary>
    public static string MovesSaid(AutoTemplate t)
    {
        var said = (t?.Steps ?? []).Select(x => x.Action switch
        {
            AutoCatalog.NextServer => Loc.T("the next server of your chain"),
            AutoCatalog.CloseCs2 => Loc.T("closing CS2"),
            AutoCatalog.Rejoin => Loc.T("joining that server"),
            AutoCatalog.WaitSlot => Loc.T("joining when a slot opens"),
            _ => null,
        }).Where(x => x != null).Distinct().ToList();
        return said.Count <= 1 ? said.FirstOrDefault() ?? "" : string.Join(", ", said.Take(said.Count - 1)) + " " + Loc.T("or") + " " + said[^1];
    }

    DateTime _chainNamesAt;

    /// <summary>
    /// The chain editor with servers that have no name yet (the Servers page asks them only while it is open): the list is asked once,
    /// as its own refresh does, at most once a minute, and the editor shows the names that came.
    /// </summary>
    async Task AskNamesForChain()
    {
        if (_demo || DateTime.Now - _chainNamesAt < ChainEvery) return;
        _chainNamesAt = DateTime.Now;
        var before = _servers.Count(x => !string.IsNullOrWhiteSpace(x.ServerName));
        await QueryServers(true);
        if (_autoDraft != null && _servers.Count(x => !string.IsNullOrWhiteSpace(x.ServerName)) != before) FillAutoEditor();
    }

    /// <summary>A row's line while it runs: "Running now: wait 1 min".</summary>
    public static string RunningText(string step) => Loc.F("Running now: {0}", step);

    public static readonly TimeSpan SlotEvery = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Asks the server every 15 s (the first time at once) and joins it as soon as it has a free slot, up to the step's minutes. Already
    /// there: done. No slot in time: the next steps run (the "or else").
    /// </summary>
    /// <summary>
    /// Wait for a slot sees a free one: the server says how many it takes and has fewer people. One that answers with no maximum (0)
    /// isn't "not full": the join went at once to the server that had just turned you away as full.
    /// </summary>
    public static bool SlotFree(int players, int bots, int max) => max > 0 && !IsFull(players, bots, max);

    async Task<AutoDone> WaitSlot(AutoStep step, AutoSetup s, AutoEvent e)
    {
        var to = ListServer(e.Server ?? _s.LastServer);
        if (to == null) return new(false, Loc.T("The server isn't in your Servers list"));
        var minutes = step.Minutes ?? 10;
        var start = DateTime.Now;
        // where CS2 was as the wait started: a Valve match or another server it goes to meanwhile ends the wait (SlotWaitStops)
        var startedOn = Steam.Cs2Running ? _consoleServer : null;
        AutoDone Elsewhere() => !Steam.Cs2Running || !SlotWaitStops(to.Key, startedOn, _consoleServer, _kicks.OnValve) ? null
            : _consoleServer == to.Key ? new AutoDone(true, Loc.F("Already on {0}", to.Title)) { Finish = true, Moved = false }
            : new AutoDone(false, Loc.F("Stopped waiting for a slot on {0}: CS2 is in another game now.", to.Title)) { Stop = true };
        while (true)
        {
            if (_restored) return new(false, Loc.T("The app is closing")) { Stop = true };
            if (!s.On) return new(false, Loc.T("You turned it off meanwhile")) { Stop = true };
            if (Steam.Cs2Running && _consoleServer == to.Key) return new(true, Loc.F("Already on {0}", to.Title)) { Finish = true, Moved = false };
            if (AutoOver(e, to.Title) is { } over) return over;
            if (Elsewhere() is { } gone) return gone;
            // a command of yours runs: the slot is looked at again the next time, instead of being refused as busy and the wait lost
            if (!CommandBusy && AskEgress() is Adapter eg && await QueryOne(to, eg) && !CommandBusy && SlotFree(to.PlayerCount, to.Bots, to.MaxPlayers))
            {
                // read again after the server's answer, right before the join
                if (Elsewhere() is { } left) return left;
                var joined = await AutoJoin(to, true, () => Loc.F("Joined {0} ({1})", to.Title, to.PlayersText), s, startedOn);
                return joined.Ok ? joined with { Finish = true } : joined;
            }
            if (DateTime.Now - start >= TimeSpan.FromMinutes(minutes)) break;
            if (_pause is { } test) await test(SlotEvery);
            else await Task.Delay(SlotEvery);
        }
        return new(true, Loc.F("No slot opened on {0} in {1} min", to.Title, minutes)) { Else = true };
    }

    // ------------------------------------------------------------ A full server you watch has a free slot

    readonly SlotGate _slotGate = new();
    DateTime _slotsAt;
    bool _slotsBusy;

    /// <summary>The servers the slot watch asks: those of the automations that are on, each once, at most 12 in all.</summary>
    public static List<string> WatchedServers(IEnumerable<AutoSetup> setups) => (setups ?? [])
        .Where(s => s is { On: true, Paused: false } && AutoCatalog.Of(s)?.Trigger == AutoTrigger.SlotOpened)
        .SelectMany(s => s.Servers ?? []).Distinct().Take(AutoStepSetup.MaxChain).ToList();

    /// <summary>
    /// "A full server you watch has a free slot": the servers it watches asked every 15 s (as Wait for a slot asks one), 4 at a time,
    /// through the phone as the Servers page asks them, never the one CS2 is on. A server that answered full and now has a slot raises
    /// SlotOpened for it; a join it leads to counts in the server budget all automations share.
    /// </summary>
    async Task AutoWatchSlots()
    {
        if (_demo || _restored || _slotsBusy) return;
        var watched = WatchedServers(AutoSetups);
        _slotGate.Keep(watched);
        if (watched.Count == 0 || !ServersAsked(_s.Parts) || AppClock.Within(_slotsAt, DateTime.Now, SlotEvery - TimeSpan.FromSeconds(1))) return;
        if (AskEgress() is not Adapter eg) return;
        _slotsAt = DateTime.Now;
        _slotsBusy = true;
        try
        {
            var servers = watched.Select(ListServer).Where(x => x != null && !(Steam.Cs2Running && x.Key == _consoleServer)).ToList();
            var gate = new SemaphoreSlim(4);
            await Task.WhenAll(servers.Select(async x =>
            {
                await gate.WaitAsync();
                try { await QueryOne(x, eg); }
                finally { gate.Release(); }
            }));
            foreach (var x in servers)
            {
                bool? full = x.Answered == true && x.MaxPlayers > 0 ? !SlotFree(x.PlayerCount, x.Bots, x.MaxPlayers) : null;
                if (!_slotGate.Feed(x.Key, full, DateTime.Now)) continue;
                var humans = Math.Max(0, x.PlayerCount - x.Bots);
                AutoRaise(new AutoEvent(AutoTrigger.SlotOpened, DateTime.Now) { Server = x.Key, Players = humans, Free = Math.Max(0, x.MaxPlayers - humans) });
            }
        }
        catch (Exception ex) { Log.WarnOnce("auto-slots|" + ex.GetType().Name, "Automations: asking the servers you watch failed: " + ex.Message); }
        finally { _slotsBusy = false; }
    }

    // ------------------------------------------------------------ Phase 2: who is there by their Steam profile, the map, the server's conditions

    DateTime _autoProfilesAt;

    /// <summary>At most this many flags' profiles are read for the automations: 100 with a Steam Web API key (one call), 10 without (one page each).</summary>
    public static int ProfilesCap(bool key) => key ? 100 : 10;

    /// <summary>
    /// The profiles of the flags with a SteamID whose label an automation that is on counts, on the same clock as Follow (every 25 s with
    /// a key, 120 s without): their public game details say which server they are on.
    /// </summary>
    async Task RefreshAutoProfiles()
    {
        var key = !string.IsNullOrWhiteSpace(_s.SteamApiKey);
        if (_autoProfilesBusy || (DateTime.Now - _autoProfilesAt).TotalSeconds < (key ? 25 : 120)) return;
        _autoProfilesAt = DateTime.Now;
        var autos = AutoSetups.Where(s => s is { On: true, Paused: false } && AutoCatalog.Of(s)?.Trigger == AutoTrigger.PlayerJoined).ToList();
        var flags = _flags.Where(f => f.SteamId != null && autos.Any(a => a.LabelCounts(f.Label))).Take(ProfilesCap(key)).ToList();
        if (flags.Count == 0) return;
        _autoProfilesBusy = true;
        try { await RefreshProfiles(flags); }
        finally { _autoProfilesBusy = false; }
    }

    /// <summary>The profiles are being read (in the background of the watch, which never waits for them).</summary>
    bool _autoProfilesBusy;

    /// <summary>The flags whose Steam profile says they are on <paramref name="key"/> (by their SteamID).</summary>
    List<SeenPlayer> ByProfileOn(string key) => key == null ? [] : _flags.Where(f => f.SteamId != null && f.ProfileServer == key).Select(f => new SeenPlayer(f.Shown, f.Label, ById: true)).ToList();

    /// <summary>
    /// The flagged players on it by a name list as new as its answer. The last list is kept on the page for 2 min when a server answers
    /// without one: a staff who had left counted as on the server you just joined, and the automation took you out of it.
    /// </summary>
    static List<SeenPlayer> FlaggedNow(ServerItem srv, TimeSpan every, DateTime now) =>
        srv.Answered == true && now - srv.AnsweredAt <= every + TimeSpan.FromSeconds(15) && now - srv.PlayersAt <= every + TimeSpan.FromSeconds(15) ? Flagged(srv) : null;

    /// <summary>The flagged players a server's name list has now; null when it doesn't share its list.</summary>
    static List<SeenPlayer> Flagged(ServerItem srv) => srv?.Players?.Where(p => p.Flag != null).Select(p => new SeenPlayer(p.Flag.Shown, p.Flag.Label)).ToList();

    /// <summary>The map CS2's console said for the community server it is on (never the match info, which another program could send).</summary>
    string _consoleMap, _consoleMapServer;

    /// <summary>CS2's console said a map (on joining a community server, and at each change): MapLoaded for the automations that read it.</summary>
    void OnAutoMap(string key, string map)
    {
        _consoleMap = map;
        _consoleMapServer = key;
        if (_demo || _kicks.OnValve || !AutoSetups.Any(s => s is { On: true, Paused: false } && AutoCatalog.Of(s)?.Trigger == AutoTrigger.MapLoaded)) return;
        AutoRaise(new AutoEvent(AutoTrigger.MapLoaded, DateTime.Now) { Server = key, Map = map });
    }

    /// <summary>
    /// A server as the conditions read it: its last answer if under 90 s old, the map (CS2's console on the server you are on, else the
    /// server's own answer), and the flagged players its list and the profiles have.
    /// </summary>
    AutoCatalog.ServerNow ServerNowOf(string key)
    {
        var srv = ListServer(key);
        var fresh = srv is { Answered: true } && DateTime.Now - srv.AnsweredAt < TimeSpan.FromSeconds(90);
        var humans = fresh ? Math.Max(0, srv.PlayerCount - srv.Bots) : (int?)null;
        var map = key != null && key == _consoleMapServer && key == _consoleServer ? _consoleMap : srv?.Map;
        var flagged = fresh && Flagged(srv) is { } names ? names.Concat(ByProfileOn(key)).ToList() : ByProfileOn(key) is { Count: > 0 } ids ? ids : null;
        return new(srv?.Title ?? key, humans, fresh ? Math.Max(0, srv.MaxPlayers - humans.Value) : null, map, flagged);
    }

    /// <summary>
    /// A player you follow showed up on another server of your list: FollowedSeen. True when an automation of yours takes it (it joins
    /// them), so the app's own join question isn't asked as well.
    /// </summary>
    bool AutoFollowed(PlayerFlag f, ServerItem at, bool byProfile)
    {
        if (_demo || _kicks.OnValve && Steam.Cs2Running) return false;
        var e = new AutoEvent(AutoTrigger.FollowedSeen, DateTime.Now) { Server = at.Key, Who = [new SeenPlayer(f.Shown, f.Label, byProfile)] };
        var taken = AutoTakes(e);
        AutoRaise(e);
        return taken;
    }

    /// <summary>
    /// Asks the server you left once a minute until two answers in a row don't have the flagged players that came (a hidden list or no
    /// answer counts as neither), up to the step's minutes. Then the next step (join again) runs; past the time it stops, not as a failure.
    /// </summary>
    /// <summary>
    /// A flagged player that came is still on the server. CS2's console names them by the name on the server or by the profile name
    /// (AutoConsoleSeen): compared with both, not only the one shown, or someone still there "left" after two reads.
    /// </summary>
    public static bool StillOn(IEnumerable<PlayerFlag> flagsOnServer, IReadOnlySet<string> names) =>
        flagsOnServer.Any(f => f != null && new[] { f.Shown, f.Name, f.Persona }.Any(n => n != null && names.Contains(n)));

    async Task<AutoDone> WaitGone(AutoStep step, AutoSetup s, AutoEvent e)
    {
        var srv = ListServer(e.Server);
        if (srv == null) return new(false, Loc.T("The server isn't in your Servers list"));
        var names = (e.Who ?? []).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var minutes = step.Minutes ?? 30;
        var start = DateTime.Now;
        var gone = 0;
        while (DateTime.Now - start < TimeSpan.FromMinutes(minutes))
        {
            await Task.Delay(GoneEvery);
            if (_restored) return new(false, Loc.T("The app is closing")) { Stop = true };
            if (!s.On) return new(false, Loc.T("You turned it off meanwhile")) { Stop = true };
            if (AutoOver(e, null) is { } over) return over;
            var asked = DateTime.Now;
            if (AskEgress() is not Adapter eg || !await QueryOne(srv, eg) || srv.Players == null || srv.PlayersAt < asked) continue;   // an old list says nothing new
            var still = StillOn(srv.Players.Select(p => p.Flag), names);
            gone = GoneCount(gone, still);
            if (gone >= PresenceGate.Reads)
                return new(true, Loc.F("{0} left {1} after {2}", AutoEngine.Who(e.Who), srv.Title, Fmt.Left(DateTime.Now - start)));
        }
        return new(false, Loc.F("{0} still on {1} after {2} min", AutoEngine.Who(e.Who), srv.Title, minutes)) { Stop = true };
    }

    /// <summary>Answers in a row without them: one with them starts the count again.</summary>
    public static int GoneCount(int before, bool stillThere) => stillThere ? 0 : before + 1;

    /// <summary>The event Test pretends for a server trigger: a flagged player (of its first label) on the server you are on, or one player fewer than its number.</summary>
    AutoEvent ServerPretend(AutoTemplate t, AutoSetup s)
    {
        var server = _consoleServer ?? _s.LastServer;
        var who = new SeenPlayer(Loc.T("a player you flagged"), s.Labels?.FirstOrDefault() ?? _flags.FirstOrDefault()?.Label);
        // what the watch reads (a flagged player, few players, the lag): Test says when it wouldn't ask this server now, as the watch does
        var unread = AutoCatalog.FromServer(t.Trigger)
            ? WatchBlockText(Steam.Cs2Running, _kicks.OnValve, _consoleServer, ListServer(server) != null, ServersAsked(_s.Parts)) : null;
        return PretendOn(t, s, server, who) with { Unread = unread };
    }

    AutoEvent PretendOn(AutoTemplate t, AutoSetup s, string server, SeenPlayer who)
    {
        return t.Trigger switch
        {
            AutoTrigger.PlayerJoined => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Present = [who], Who = [who] },
            // a player you follow on the first server of your list that isn't yours
            AutoTrigger.FollowedSeen => new AutoEvent(t.Trigger, DateTime.Now) { Server = _servers.FirstOrDefault(x => x.Key != _consoleServer)?.Key ?? server, Who = [who] },
            AutoTrigger.MapLoaded => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Map = _consoleMap ?? ListServer(server)?.Map },
            // the ping at its limit; a full server it watches with one slot now (its first one, else your last server)
            AutoTrigger.ServerLag => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, PingMs = s.PingMs, LossPct = s.LossPct ?? 0 },
            AutoTrigger.SlotOpened => new AutoEvent(t.Trigger, DateTime.Now) { Server = s.Servers?.FirstOrDefault() ?? server, Free = 1 },
            _ => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Players = Math.Max(0, s.FewUnder - 1) },
        };
    }
}

/// <summary>
/// The watch asking a server under 5 s: when <see cref="Lost"/> of its last <see cref="Window"/> asks under 5 s got no answer (a limit
/// on queries per IP drops 1 in 3 or 4, not always in a row), that server is asked every 5 s for <see cref="For"/>, then at your pace again.
/// </summary>
public sealed class AskBackoff
{
    public static readonly TimeSpan Slow = TimeSpan.FromSeconds(5), For = TimeSpan.FromMinutes(10);
    public const int Window = 5, Lost = 2;
    readonly Dictionary<string, Queue<bool>> _last = new();
    readonly Dictionary<string, DateTime> _until = new();

    /// <summary>The pace <paramref name="server"/> is asked at: <paramref name="picked"/>, or 5 s while it is backed off.</summary>
    public TimeSpan Pace(string server, TimeSpan picked, DateTime now) =>
        picked < Slow && server != null && _until.TryGetValue(server, out var until) && AppClock.Within(until - For, now, For) ? Slow : picked;

    /// <summary>One ask sent at <paramref name="pace"/>, answered or not. True when it backs off now (said once in the Log).</summary>
    public bool Asked(string server, TimeSpan pace, bool answered, DateTime now)
    {
        if (server == null || pace >= Slow) return false;
        if (!_last.TryGetValue(server, out var last)) _last[server] = last = new();
        last.Enqueue(!answered);
        while (last.Count > Window) last.Dequeue();
        if (last.Count(x => x) < Lost) return false;
        last.Clear();
        _until[server] = now + For;
        return true;
    }
}
