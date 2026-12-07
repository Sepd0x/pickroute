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
            var present = srv.Players?.Where(p => p.Flag != null).Select(p => new SeenPlayer(p.Flag.Shown, p.Flag.Label)).ToList();
            var players = Math.Max(0, srv.PlayerCount - srv.Bots);
            // a server that hides its player list says nothing about who came
            if (on.Contains(AutoTrigger.PlayerJoined) && present != null)
                AutoRaise(new AutoEvent(AutoTrigger.PlayerJoined, DateTime.Now) { Server = key, Present = present, Players = players });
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
                return ListServer(e.Server ?? _s.LastServer) is { } back ? new(true, Loc.F("join {0} again", back.Title))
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
                return ok ? new(true, Loc.F("Joined {0} again", back.Title)) : new(false, Loc.F("Didn't join {0} (the Log says why)", back.Title));
            }
        }
        return null;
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
        return t.Trigger == AutoTrigger.PlayerJoined
            ? new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Present = [who], Who = [who] }
            : new AutoEvent(t.Trigger, DateTime.Now) { Server = server, Players = Math.Max(0, s.FewUnder - 1) };
    }
}
