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

    /// <summary>The 30 s tick: asks the server you are on and raises PlayerJoined and FewPlayers with what it answered.</summary>
    async Task AutoWatchServer()
    {
        if (_demo || _restored || _autoServerBusy) return;
        var on = AutoSetups.Where(s => s is { On: true, Paused: false }).Select(s => AutoCatalog.Of(s)?.Trigger).Where(t => t is { } x && AutoCatalog.FromServer(x)).ToList();
        var key = _consoleServer;
        var srv = key == null ? null : _servers.FirstOrDefault(x => x.Key == key);
        if (!AsksServer(on.Count > 0, Steam.Cs2Running, _kicks.OnValve, key, srv != null, ServersAsked(_s.Parts))) return;
        if (DateTime.Now - _autoServerAt < AskEvery - TimeSpan.FromSeconds(5)) return;
        _autoServerAt = DateTime.Now;
        _autoServerBusy = true;
        try
        {
            if (DateTime.Now - srv.AnsweredAt >= AskEvery && AskEgress() is Adapter eg) await QueryOne(srv, eg);
            // no answer is not "nobody there": nothing is raised
            if (srv.Answered != true || DateTime.Now - srv.AnsweredAt > AskEvery + TimeSpan.FromSeconds(15)) return;
            // the second source: flags with a SteamID whose public Steam profile says they are on this server
            if (on.Contains(AutoTrigger.PlayerJoined)) await RefreshAutoProfiles();
            var byId = ByProfileOn(key);
            var present = Flagged(srv);
            var players = Math.Max(0, srv.PlayerCount - srv.Bots);
            // a server that hides its player list says nothing about who came (only the profiles can)
            if (on.Contains(AutoTrigger.PlayerJoined) && (present != null || byId.Count > 0))
                AutoRaise(new AutoEvent(AutoTrigger.PlayerJoined, DateTime.Now) { Server = key, Present = (present ?? []).Concat(byId).ToList(), Players = players });
            if (on.Contains(AutoTrigger.FewPlayers))
                AutoRaise(new AutoEvent(AutoTrigger.FewPlayers, DateTime.Now) { Server = key, Present = present, Players = players });
        }
        catch (Exception ex) { Log.WarnOnce("auto-server|" + ex.GetType().Name, "Automations: asking the server you are on failed: " + ex.Message); }
        finally { _autoServerBusy = false; }
    }

    /// <summary>Where the servers are asked from, as the Servers page does: the phone, or home when that is on purpose.</summary>
    Adapter AskEgress() => OnHome && _last?.Unprotected == true ? HomeAdapter : _last?.Egress;

    ServerItem ListServer(string key) => key == null ? null : _servers.FirstOrDefault(x => x.Key == key);

    /// <summary>The chain's servers that are still in your list, in its order.</summary>
    List<ServerItem> ChainServers(AutoStep step) => (step.Chain ?? []).Select(ListServer).Where(x => x != null).ToList();

    /// <summary>A server of the chain as the app knows it now. A flagged player counts only for a run a flagged player started.</summary>
    ChainServer ChainOf(ServerItem x, AutoSetup s, AutoEvent e) => new(x.Key, x.Title, x.Answered == true, Math.Max(0, x.PlayerCount - x.Bots), x.Bots, x.MaxPlayers,
        Banned: ActiveAccount()?.BanFor(x.Key, x.ServerName, x.Network) != null,
        FlaggedThere: e.Trigger == AutoTrigger.PlayerJoined && x.Players?.Any(p => p.Flag != null && s.LabelCounts(p.Flag.Label)) == true);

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
                var pick = ServerPick.Next(chain.Select(x => ChainOf(x, s, e)).ToList(), e.Server ?? _consoleServer, RecentlyLeft(), step.MinPlayers, step.MinSlots, step.Fullest, out _);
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
                return ListServer(e.Server ?? _s.LastServer) is { } back ? new(true, Loc.F("join {0}", back.Title))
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
        switch (step.Action)
        {
            case AutoCatalog.NextServer:
            {
                var chain = ChainServers(step);
                // each server once, at most 12, 4 at a time, and the whole chain at most once a minute (answers under a minute old are used)
                if (DateTime.Now - _chainAskedAt >= ChainEvery && AskEgress() is Adapter eg)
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
                var pick = ServerPick.Next(chain.Select(x => ChainOf(x, s, e)).ToList(), current, RecentlyLeft(), step.MinPlayers, step.MinSlots, step.Fullest, out var why);
                if (pick == null) return new(true, Loc.F("No server of the chain fits ({0})", string.Join("; ", why))) { Else = true };
                if (e.Trigger == AutoTrigger.PlayerJoined && current != null) _autoLeft[current] = DateTime.Now;
                var to = ListServer(pick.Key);
                var ok = to != null && await RunCommand(Loc.T("Join"), Loc.F("joining {0}…", to.Title), () => Connect(to));
                return ok ? new(true, Loc.F("Joined {0} ({1}/{2})", pick.Title, pick.Players, pick.Max)) { Finish = true }
                    : new(false, Loc.F("Didn't join {0} (the Log says why)", pick.Title));
            }
            case AutoCatalog.CloseCs2:
            {
                if (e.Trigger == AutoTrigger.PlayerJoined && e.Server != null) _autoLeft[e.Server] = DateTime.Now;
                await _cs2.Close("an automation");
                return Steam.Cs2Running ? new(false, Loc.T("CS2 didn't close")) : new(true, Loc.T("Closed CS2"));
            }
            case AutoCatalog.WaitGone:
                return await WaitGone(step, s, e);
            case AutoCatalog.Rejoin:
            {
                if (ListServer(e.Server ?? _s.LastServer) is not { } back) return new(false, Loc.T("The server isn't in your Servers list"));
                _autoLeft.Remove(back.Key);
                var ok = await RunCommand(Loc.T("Join"), Loc.F("joining {0}…", back.Title), () => Connect(back));
                return ok ? new(true, Loc.F("Joined {0}", back.Title)) : new(false, Loc.F("Didn't join {0} (the Log says why)", back.Title));
            }
            case AutoCatalog.WaitSlot:
                return await WaitSlot(step, s, e);
        }
        return null;
    }

    public static readonly TimeSpan SlotEvery = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Asks the server every 15 s (the first time at once) and joins it as soon as it has a free slot, up to the step's minutes. Already
    /// there: done. No slot in time: the next steps run (the "or else").
    /// </summary>
    async Task<AutoDone> WaitSlot(AutoStep step, AutoSetup s, AutoEvent e)
    {
        var to = ListServer(e.Server ?? _s.LastServer);
        if (to == null) return new(false, Loc.T("The server isn't in your Servers list"));
        var minutes = step.Minutes ?? 10;
        var start = DateTime.Now;
        while (true)
        {
            if (_restored) return new(false, Loc.T("The app is closing")) { Stop = true };
            if (!s.On) return new(false, Loc.T("You turned it off meanwhile")) { Stop = true };
            if (Steam.Cs2Running && _consoleServer == to.Key) return new(true, Loc.F("Already on {0}", to.Title)) { Finish = true };
            if (AskEgress() is Adapter eg && await QueryOne(to, eg) && !IsFull(to.PlayerCount, to.Bots, to.MaxPlayers))
            {
                var ok = await RunCommand(Loc.T("Join"), Loc.F("joining {0}…", to.Title), () => Connect(to, fromSlotWait: true));
                return ok ? new(true, Loc.F("Joined {0} ({1})", to.Title, to.PlayersText)) { Finish = true } : new(false, Loc.F("Didn't join {0} (the Log says why)", to.Title));
            }
            if (DateTime.Now - start >= TimeSpan.FromMinutes(minutes)) break;
            await Task.Delay(SlotEvery);
        }
        return new(true, Loc.F("No slot opened on {0} in {1} min", to.Title, minutes)) { Else = true };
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
        if ((DateTime.Now - _autoProfilesAt).TotalSeconds < (key ? 25 : 120)) return;
        _autoProfilesAt = DateTime.Now;
        var autos = AutoSetups.Where(s => s is { On: true, Paused: false } && AutoCatalog.Of(s)?.Trigger == AutoTrigger.PlayerJoined).ToList();
        var flags = _flags.Where(f => f.SteamId != null && autos.Any(a => a.LabelCounts(f.Label))).Take(ProfilesCap(key)).ToList();
        if (flags.Count > 0) await RefreshProfiles(flags);
    }

    /// <summary>The flags whose Steam profile says they are on <paramref name="key"/> (by their SteamID).</summary>
    List<SeenPlayer> ByProfileOn(string key) => key == null ? [] : _flags.Where(f => f.SteamId != null && f.ProfileServer == key).Select(f => new SeenPlayer(f.Shown, f.Label, ById: true)).ToList();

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
            if (AskEgress() is not Adapter eg || !await QueryOne(srv, eg) || srv.Players == null) continue;
            var still = srv.Players.Any(p => p.Flag != null && names.Contains(p.Flag.Shown));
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
        return t.Trigger switch
        {
            AutoTrigger.PlayerJoined => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Present = [who], Who = [who] },
            // a player you follow on the first server of your list that isn't yours
            AutoTrigger.FollowedSeen => new AutoEvent(t.Trigger, DateTime.Now) { Server = _servers.FirstOrDefault(x => x.Key != _consoleServer)?.Key ?? server, Who = [who] },
            AutoTrigger.MapLoaded => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Map = _consoleMap ?? ListServer(server)?.Map },
            _ => new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Players = Math.Max(0, s.FewUnder - 1) },
        };
    }
}
