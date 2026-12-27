namespace SRT.Core;

/// <summary>
/// How a run ended: did every step, didn't run (a condition, a limit, busy), a step failed, waits (for the match to end), or did every
/// step with a join nothing can confirm (CS2 has no console log).
/// </summary>
public enum RunEnd { Done, NotRun, Failed, Waiting, Sent }

/// <summary>One line of a run's record: green (true), red (false) or plain (null), already in the app's language.</summary>
public sealed record TraceLine(bool? Ok, string Text);

/// <summary>
/// Why an automation ran or didn't: the trigger, each condition with what was read, each step with what happened, and the end.
/// The app's own automations (<see cref="Builtin"/>) write one too, so the page says why they ran.
/// </summary>
public sealed class AutoRun
{
    public string Id { get; init; }
    /// <summary>English, a key of src/Lang (translated where it is drawn).</summary>
    public string Name { get; init; }
    public bool Builtin { get; init; }
    /// <summary>Test without doing: nothing was done.</summary>
    public bool Test { get; init; }
    public DateTime At { get; init; }
    public string When { get; init; }
    public List<TraceLine> Lines { get; } = new();
    public RunEnd End { get; set; }
    /// <summary>With <see cref="RunEnd.NotRun"/>: a step had already started when it stopped, so "didn't run" isn't true of it.</summary>
    public bool Stopped { get; set; }
    public string Result { get; set; }

    /// <summary>The record as plain text, for Copy and the Log.</summary>
    public string Plain => string.Join("\n", new[] { $"{At:HH:mm:ss} {Loc.T(Name)}: {When}" }
        .Concat(Lines.Select(l => (l.Ok switch { true => "  ✓ ", false => "  ✗ ", _ => "  · " }) + l.Text))
        .Append("  = " + Result));
}

/// <summary>The runs, newest first: at most 20 per automation and 300 in all, none older than 14 days. In memory: the Log keeps each one too.</summary>
public sealed class AutoTrace
{
    public const int PerAutomation = 20, Total = 300;
    public static readonly TimeSpan Keep = TimeSpan.FromDays(14);
    readonly List<AutoRun> _runs = new();
    public IReadOnlyList<AutoRun> Runs => _runs;
    public event Action<AutoRun> Added;

    public void Add(AutoRun r)
    {
        // A Test without doing keeps one line per automation and never pushes real runs out of the limits below
        if (r.Test) _runs.RemoveAll(x => x.Test && x.Id == r.Id);
        _runs.Insert(0, r);
        var cut = r.At - Keep;
        _runs.RemoveAll(x => x.At < cut);
        foreach (var id in _runs.Select(x => x.Id).Distinct().ToList())
        {
            var mine = _runs.Where(x => x.Id == id && !x.Test).ToList();
            foreach (var old in mine.Skip(PerAutomation)) _runs.Remove(old);
        }
        foreach (var old in _runs.Where(x => !x.Test).Skip(Total).ToList()) _runs.Remove(old);
        Added?.Invoke(r);
    }

    /// <summary>The last real run of an automation (not a Test without doing), or null.</summary>
    public AutoRun Last(string id) => _runs.FirstOrDefault(r => r.Id == id && !r.Test);

    /// <summary>A run of one of the app's own automations: what started it and what it did. They run as they always did; this only records it.</summary>
    public AutoRun Builtin(string id, string name, DateTime at, string when, string did, bool ok = true)
    {
        var r = new AutoRun { Id = id, Name = name, Builtin = true, At = at, When = when, End = ok ? RunEnd.Done : RunEnd.Failed, Result = did };
        r.Lines.Add(new(null, when));
        r.Lines.Add(new(ok, did));
        Add(r);
        return r;
    }
}

/// <summary>What a step would do now, without doing it. <see cref="Level"/>: higher than the step's when it is so now (a preset that allows every region).</summary>
public sealed record AutoPlan(bool Can, string Text, AutoLevel? Level = null);

/// <summary>
/// What a step did. <see cref="Finish"/>: done, and the steps after it aren't needed (the chain found a server, so the "or else" steps
/// don't run). <see cref="Stop"/>: it stopped without failing (they didn't leave in time): the run ends as not done, and it doesn't count
/// towards the failures in a row. <see cref="Else"/>: it found nothing to do (no server of the chain fits), so the next steps (the "or
/// else") run; as the last step, the run ends as not done. <see cref="Moved"/>: whether a server step really moved you, for the limit
/// of moves all automations share; null: a step that went well and found something to do did. <see cref="Unconfirmed"/>: it was sent, and
/// nothing can say whether it worked, so the run never reads as completed.
/// </summary>
public sealed record AutoDone(bool Ok, string Text)
{
    public bool Unconfirmed { get; init; }
    public bool? Moved { get; init; }
    public bool Finish { get; init; }
    public bool Stop { get; init; }
    public bool Else { get; init; }
}

/// <summary>The app as the engine sees it: reading never changes anything; <see cref="Run"/> is the only call that does.</summary>
public interface IAutoWorld
{
    (bool Ok, string Text) Check(string condition, AutoSetup s, AutoEvent e);
    AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e);
    Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e);
    /// <summary>CS2 is in a match (Game State Integration) or on a server (its console).</summary>
    bool InMatch { get; }
    /// <summary>The window is on screen, so a question can be seen and answered.</summary>
    bool WindowShown { get; }
    Task<bool> AskOnScreen(string title, string text);
    /// <summary>The command running now (a button, a key, another automation), or null.</summary>
    string Busy { get; }
    Task Pause(TimeSpan t);
    /// <summary>
    /// An event only CS2's match info said (<see cref="AutoEvent.Unverified"/>), as CS2's process and its console see it: true when
    /// they prove it (a match that ended: CS2 closed), false when they say otherwise, null when nothing says either way (a match that
    /// ended with CS2 open and its console on no server: a Valve server, or no console.log). Null needs your yes on screen.
    /// </summary>
    bool? Confirms(AutoEvent e);
    /// <summary>CS2 joined a server or a match started after <paramref name="at"/> (a kick or a crash before it is no longer where you are).</summary>
    bool JoinedSince(DateTime at);
    /// <summary>CS2 is on one of Valve's servers (matchmaking): a step that moves you never runs there (leaving costs a cooldown).</summary>
    bool OnValve => false;
}

/// <summary>"For 1 min": the ping has to stay at or over the limit that long, and after firing it fires again only once it went under (no repeats while it stays bad).</summary>
public sealed class SampleGate
{
    /// <summary>Samples come every 30 s: a longer gap (the PC asleep, the phone away, an IP change) means nobody saw the ping in between.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(90);
    DateTime? _since, _last;
    bool _armed = true;

    public bool Feed(int ms, int limit, TimeSpan forTime, DateTime at) => FeedBad(ms >= limit, forTime, at);

    /// <summary>The same for any reading: <paramref name="bad"/> (a server under its number of players) has to last <paramref name="forTime"/>.</summary>
    public bool FeedBad(bool bad, TimeSpan forTime, DateTime at)
    {
        // a gap with no samples, or the clock gone back: the time over the limit counts again from this sample
        if (_last is { } last && (at - last > MaxGap || at < last)) _since = null;
        _last = at;
        if (!bad) { _since = null; _armed = true; return false; }
        _since ??= at;
        if (!_armed || at - _since.Value < forTime) return false;
        _armed = false;
        return true;
    }
}

/// <summary>
/// "Your server lags": the answers of the server you are on (its ping through the phone, or none) over the automation's time. It fires
/// once the server was watched that long and every answer in the time had the ping at or over the limit, or (with a loss limit) at
/// least that share of the asks got no answer; after firing it fires again only once it was fine (as <see cref="SampleGate"/>).
/// </summary>
public sealed class LagGate
{
    /// <summary>Asked every 5 s: a longer gap (the PC asleep, CS2 on another server meanwhile) means nobody saw it in between.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(90);
    /// <summary>The fewest asks a loss is counted from (one lost answer of two is not 50 % of anything).</summary>
    public const int MinAsks = 6;
    readonly List<(DateTime At, int Ms)> _asks = new();
    DateTime? _since;
    bool _armed = true;

    /// <summary>The lowest ping answered in the time, and the share lost, when it last fired (for the record).</summary>
    public int Ping { get; private set; }
    public int Loss { get; private set; }

    /// <param name="ms">The ping of this answer; below 0: no answer.</param>
    public bool Feed(int ms, DateTime at, int limitMs, int? lossPct, TimeSpan forTime)
    {
        if (_asks.Count > 0 && (at - _asks[^1].At > MaxGap || at < _asks[^1].At)) { _asks.Clear(); _since = null; }
        _since ??= at;
        _asks.Add((at, ms));
        _asks.RemoveAll(x => at - x.At > forTime);
        var answered = _asks.Where(x => x.Ms >= 0).Select(x => x.Ms).ToList();
        var lost = _asks.Count - answered.Count;
        var loss = _asks.Count == 0 ? 0 : lost * 100 / _asks.Count;
        var slow = answered.Count > 0 && answered.All(x => x >= limitMs);
        var losing = lossPct is { } p && _asks.Count >= MinAsks && loss >= p;
        if (!slow && !losing) { _armed = true; return false; }
        if (!_armed || at - _since.Value < forTime) return false;
        _armed = false;
        Ping = answered.Count > 0 ? answered.Min() : -1;
        Loss = loss;
        return true;
    }
}

/// <summary>
/// "A full server you watch has a free slot": each server's last answer, full or not. It fires for a server that answered full and
/// now has a slot; its first answer only says how it is (a server that already had room isn't news), and no answer changes nothing.
/// </summary>
public sealed class SlotGate
{
    /// <summary>Asked every 15 s: after a longer gap (the PC asleep, the watch off) the next answer only says how it is again.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(90);
    readonly Dictionary<string, (bool Full, DateTime At)> _last = new(StringComparer.Ordinal);

    /// <param name="full">The answer: full (true), a free slot (false), or no answer (null).</param>
    public bool Feed(string server, bool? full, DateTime at)
    {
        if (server == null || full is not bool now) return false;
        var opened = _last.TryGetValue(server, out var before) && before.Full && !now && at - before.At <= MaxGap && at >= before.At;
        _last[server] = (now, at);
        return opened;
    }

    /// <summary>Forgets the servers no automation watches any more.</summary>
    public void Keep(IEnumerable<string> servers)
    {
        var keep = (servers ?? []).ToHashSet(StringComparer.Ordinal);
        foreach (var k in _last.Keys.Where(k => !keep.Contains(k)).ToList()) _last.Remove(k);
    }
}

/// <summary>
/// Runs your automations when their trigger happens, in the order of the list, one step after the other, and records why each
/// ran or didn't. The limits against loops: a gap between runs and a number per hour for each one, a budget of IP changes shared
/// by all, never one triggered by its own run, at most <see cref="MaxDepth"/> automations leading to each other, and a stop
/// after <see cref="BreakAfter"/> failures in a row. A step that lowers protection asks on screen every time and doesn't run while
/// the window is hidden; a step that changes the IP or the account never runs in the middle of a match.
/// </summary>
public sealed class AutoEngine
{
    /// <summary><see cref="ServerBudget"/>: server moves that happened (another server, closing CS2, joining again) by all automations in <see cref="BudgetWindow"/>.</summary>
    public const int MaxDepth = 3, IpBudget = 3, BreakAfter = 3, ServerBudget = 4;
    public static readonly TimeSpan BudgetWindow = TimeSpan.FromMinutes(10), AfterMatchFor = TimeSpan.FromHours(2),
        CauseFor = TimeSpan.FromSeconds(30), BusyWait = TimeSpan.FromSeconds(30);

    readonly IAutoWorld _w;
    readonly Func<DateTime> _now;
    public AutoTrace Trace { get; }
    /// <summary>A setup changed by the engine (stopped after failures): save the settings.</summary>
    public event Action Changed;

    readonly Dictionary<string, List<DateTime>> _ran = new();
    readonly List<DateTime> _ipRuns = new();
    readonly Dictionary<string, int> _fails = new();
    readonly HashSet<string> _running = new();
    /// <summary>The step each automation is on now (a wait of minutes, a join), so its row says it runs instead of "Never ran".</summary>
    readonly Dictionary<string, string> _onStep = new();
    /// <summary>An automation started or ended a step: the page shows it.</summary>
    public event Action<string> Stepped;

    /// <summary>What an automation is doing now ("wait 1 min", "join Retakes #2"), or null when it isn't running.</summary>
    public string RunningStep(string id) => id != null && _onStep.TryGetValue(id, out var x) ? x : null;
    readonly Dictionary<string, SampleGate> _gates = new();
    /// <summary>The server each FewPlayers gate counts on: another server starts its time again.</summary>
    readonly Dictionary<string, string> _gateServer = new();
    readonly Dictionary<string, PresenceGate> _presence = new();
    readonly Dictionary<string, LagGate> _lag = new();
    readonly List<DateTime> _serverMoves = new();
    readonly List<Pending> _afterMatch = new();
    /// <summary>Each automation's version: <see cref="Reset"/> moves it on, so a run started before stops at its next step.</summary>
    readonly Dictionary<string, int> _gen = new();
    (string Id, int Depth, DateTime Until)? _cause;

    sealed record Pending(AutoSetup Setup, AutoTemplate T, AutoEvent E, int Step, DateTime Until, AutoRun Run);

    /// <summary>
    /// <paramref name="fileTrusted"/>: settings.json is in a folder only admins can change (<see cref="DataLock.Trusted"/>), so a saved
    /// <see cref="AutoSetup.Agreed"/> is your own yes. Otherwise a step that changes the IP needs the yes given in this run
    /// (<see cref="AgreedHere"/>). Null: trusted (the tests).
    /// </summary>
    public AutoEngine(IAutoWorld world, Func<DateTime> now = null, AutoTrace trace = null, Func<bool> fileTrusted = null)
    {
        _w = world;
        _now = now ?? (() => DateTime.Now);
        Trace = trace ?? new AutoTrace();
        _fileTrusted = fileTrusted ?? (() => true);
    }

    readonly Func<bool> _fileTrusted;
    readonly HashSet<string> _agreedHere = new();

    /// <summary>You said yes on screen to <paramref name="template"/> in this run.</summary>
    public void AgreedHere(string template) { if (template != null) _agreedHere.Add(template); }

    /// <summary>The saved yes counts: given in this run, or saved where only admins can write.</summary>
    bool YesCounts(AutoSetup s) => s.Agreed && (s.Key != null && _agreedHere.Contains(s.Key) || _fileTrusted());

    /// <summary>A condition read now: the clock's ones here (time of day, days), the rest by the app.</summary>
    (bool Ok, string Text) Cond(string c, AutoSetup s, AutoEvent e, AutoTemplate t) => AutoCatalog.CheckClock(c, e.At, t.Conditions) ?? _w.Check(c, s, e);

    /// <summary>Runs waiting for the match to end.</summary>
    public int Waiting => _afterMatch.Count;

    /// <summary>An event that happens while a run is on (or just after it): it carries who caused it, so the same one isn't started by it again.</summary>
    public AutoEvent Stamp(AutoEvent e)
    {
        if (e.CausedBy != null || _cause is not { } c || (c.Until != DateTime.MaxValue && e.At > c.Until)) return e;
        // before the run ended: the clock went back (summer time ending, a clock set by hand), so it isn't the run's
        if (c.Until != DateTime.MaxValue && e.At < c.Until - CauseFor) return e;
        return e with { CausedBy = c.Id, Depth = c.Depth + 1 };
    }

    /// <summary>Whether an automation that is on would take this event now (checked before the app's own question after a ban).</summary>
    /// <para>Only when it can really do it: every step can be planned now (a ban with no other account to rejoin with can't), and a
    /// step that needs your yes on screen has the window to ask in. Otherwise the app's own question stays.</para>
    public bool WouldTake(AutoEvent e, IReadOnlyList<AutoSetup> setups)
    {
        e = Stamp(e);
        // Only one that changes the IP or the account, or joins a server (after a kick, a full server), does what the question offers
        // (rejoin, the next account): one that only warns, waits or picks regions leaves the question as it was, and a switch never
        // runs twice for one ban
        return Decide(e, setups, commit: false, null).Any(x => x.Item2.Steps.Any(step => AutoCatalog.ChangesIp(step.Action) || AutoCatalog.MovesServer(step.Action)) && x.Item2.Steps.All(step =>
        {
            var plan = _w.Plan(step, x.Item1, e);
            var level = Max(step.Level, plan.Level);
            var needsWindow = level == AutoLevel.LowersProtection
                || e.NeedsYes && (AutoCatalog.TouchesNetwork(step.Action) || level >= AutoLevel.CutsConnection)
                || x.Item1.AskEachTime && level >= AutoLevel.MovesServer;
            return plan.Can && (!needsWindow || _w.WindowShown);
        }));
    }

    /// <summary>The event happened: each automation that is on and matches it runs, in the list's order. Returns the records.</summary>
    public async Task<List<AutoRun>> Raise(AutoEvent e, IReadOnlyList<AutoSetup> setups)
    {
        e = Stamp(e);
        var runs = new List<AutoRun>();
        // A new game starts the ping triggers again: a minute of high ping with CS2 closed (skipped, CS2 isn't open) disarmed the
        // trigger, and it stayed so for the next game until the ping went under the limit
        if (e.Trigger == AutoTrigger.Cs2Opened) _gates.Clear();
        if (e.Trigger is AutoTrigger.MatchEnded or AutoTrigger.Cs2Closed) await ResumeAfterMatch(e, runs);
        // In the list's order, each one after the one before it is done, or once that one only waits (a Wait step): the 2 min before
        // Idle never holds back the others on the same event, nor reads their conditions minutes before their steps
        var started = new List<Task<AutoRun>>();
        foreach (var (s, t, run, mine) in Decide(e, setups, commit: true, runs))
        {
            var waits = new TaskCompletionSource();
            var task = Execute(s, t, mine, run, 0, () => waits.TrySetResult());
            await Task.WhenAny(task, waits.Task);
            started.Add(task);
        }
        foreach (var task in started) runs.Add(await task);
        return runs;
    }

    /// <summary>Test without doing: the same decisions with what is true now, every step planned, nothing done and nothing counted.</summary>
    public AutoRun Test(AutoSetup s, AutoEvent e)
    {
        var t = AutoCatalog.Of(s);
        e = e with { Pretend = true };
        if (t == null)
            return new AutoRun { Id = s.Key, Name = s.Name ?? Loc.Key("My automation"), Test = true, At = _now(), When = "", End = RunEnd.NotRun, Result = Loc.T("It has no steps yet.") };
        var run = new AutoRun { Id = t.Id, Name = t.Name, Test = true, At = _now(), When = Loc.F("Simulated trigger: {0}", When(e, s)) };
        // the event itself wouldn't be seen now (the server you are on isn't asked): the real one never comes, whatever the rest says
        if (e.Unread != null) run.Lines.Add(new(false, e.Unread));
        var held = Held(s, t, e, test: true);
        if (held != null) run.Lines.Add(new(false, Loc.F("Right now it would be held: {0}", held.Text)));
        var ok = held == null && e.Unread == null;
        foreach (var c in t.Conditions)
        {
            var (good, text) = Cond(c, s, e, t);
            run.Lines.Add(new(good, text));
            ok &= good;
        }
        foreach (var step in t.Steps)
        {
            if (step.Recheck != null)
            {
                var (good, text) = Cond(step.Recheck, s, e, t);
                run.Lines.Add(new(good, Loc.F("Read again before the next step: {0}", text)));
                ok &= good;
            }
            var plan = _w.Plan(step, s, e);
            var level = Max(step.Level, plan.Level);
            if (!plan.Can) { run.Lines.Add(new(false, Loc.F("Wouldn't: {0}", plan.Text))); ok = false; continue; }
            if (level >= AutoLevel.CutsConnection && _w.InMatch && !AfterKickOrCrash(e)) { run.Lines.Add(new(false, Loc.F("Wouldn't now: {0} (you're in a match)", plan.Text))); ok = false; continue; }
            if (level == AutoLevel.MovesServer && _w.OnValve) { run.Lines.Add(new(false, Loc.F("Wouldn't now: {0} (you're on a Valve server)", plan.Text))); ok = false; continue; }
            if (step.AfterMatch && _w.InMatch) run.Lines.Add(new(null, Loc.T("Would wait for the match to end first.")));
            if (s.AskEachTime && level >= AutoLevel.MovesServer) run.Lines.Add(new(null, Loc.T("Would ask you on screen first (Ask me before every run).")));
            if (level == AutoLevel.LowersProtection) run.Lines.Add(new(null, Loc.T("Would ask you on screen first: this preset lets every region through, so nothing would be blocked.")));
            // a ✓ is only for what was checked; a step is what it would do, so a dot, never a tick that reads as done
            run.Lines.Add(new(null, Loc.F("Would: {0}", plan.Text)));
        }
        run.End = ok ? RunEnd.Done : RunEnd.NotRun;
        run.Result = Loc.T("No changes made.");
        Trace.Add(run);
        return run;
    }

    /// <summary>
    /// Turned on again, changed, put back or deleted by you: the failures are forgotten, and a run of the old one that is still on
    /// (in a wait) does no more steps.
    /// </summary>
    public void Reset(string template)
    {
        if (template != null) _gen[template] = _gen.GetValueOrDefault(template) + 1;
        _fails.Remove(template);
        _gates.Remove(template);
        _gateServer.Remove(template);
        _presence.Remove(template);
        _lag.Remove(template);
        _afterMatch.RemoveAll(p => p.T.Id == template);
    }

    /// <summary>
    /// The automations that run on <paramref name="e"/>, each with its own copy of it (a player who joined is "who" for the one whose
    /// labels take them, not for one that counts other labels).
    /// </summary>
    List<(AutoSetup, AutoTemplate, AutoRun, AutoEvent)> Decide(AutoEvent e, IReadOnlyList<AutoSetup> setups, bool commit, List<AutoRun> notRun)
    {
        var go = new List<(AutoSetup, AutoTemplate, AutoRun, AutoEvent)>();
        var original = e;
        foreach (var s in setups ?? [])
        {
            e = original;
            if (s is not { On: true } || AutoCatalog.Of(s) is not { } t || !AutoCatalog.Matches(t, e)) continue;
            // a sample under the limit, or not long enough yet, is not news: no record
            if (t.Trigger == AutoTrigger.LinkSample && commit)
            {
                if (!_gates.TryGetValue(t.Id, out var gate)) _gates[t.Id] = gate = new SampleGate();
                if (!gate.Feed(e.PingMs, s.PingMs, TimeSpan.FromSeconds(s.ForSeconds), e.At)) continue;
            }
            // Valve's servers are never read (the window doesn't raise these there); a server under its number for long enough, on the
            // same server (another one starts the time again)
            if (t.Trigger == AutoTrigger.FewPlayers && commit)
            {
                if (!_gates.TryGetValue(t.Id, out var gate) || _gateServer.GetValueOrDefault(t.Id) != e.Server) { _gates[t.Id] = gate = new SampleGate(); _gateServer[t.Id] = e.Server; }
                if (!gate.FeedBad(e.Players < s.FewUnder, TimeSpan.FromSeconds(s.ForSeconds), e.At)) continue;
            }
            // a flagged player with one of its labels, seen in two answers in a row; once per arrival
            PresenceGate presence = null;
            if (t.Trigger == AutoTrigger.PlayerJoined && commit)
            {
                if (!_presence.TryGetValue(t.Id, out var gate)) _presence[t.Id] = gate = new PresenceGate();
                presence = gate;
                var arrived = gate.Feed(e.Server, (e.Present ?? []).Where(p => s.LabelCounts(p.Label)), e.At, e.Partial);
                if (arrived.Count == 0) continue;
                e = e with { Who = arrived };
            }
            // a player you follow, with one of its labels (none: any)
            if (t.Trigger == AutoTrigger.FollowedSeen && !(e.Who ?? []).Any(p => s.LabelCounts(p.Label))) continue;
            // the server you are on slow or losing answers for long enough, on the same server (another one starts the time again)
            if (t.Trigger == AutoTrigger.ServerLag && commit)
            {
                if (!_lag.TryGetValue(t.Id, out var gate) || _gateServer.GetValueOrDefault(t.Id) != e.Server) { _lag[t.Id] = gate = new LagGate(); _gateServer[t.Id] = e.Server; }
                if (!gate.Feed(e.PingMs, e.At, s.PingMs, s.LossPct, TimeSpan.FromSeconds(s.ForSeconds))) continue;
                e = e with { PingMs = gate.Ping, LossPct = gate.Loss };
            }
            // only the servers it watches
            if (t.Trigger == AutoTrigger.SlotOpened && !(s.Servers ?? []).Contains(e.Server)) continue;
            var run = new AutoRun { Id = t.Id, Name = t.Name, At = e.At, When = When(e, s) };
            var held = Held(s, t, e, test: false);
            if (held != null)
            {
                if (!commit) continue;
                // an arrival held by a limit isn't spent: the next answer that still has them counts again, and the record says each limit once
                if (presence != null && !presence.Hold(e.Who, held.Limit)) continue;
                run.End = RunEnd.NotRun;
                run.Result = Loc.F("Skipped: {0}", held.Text);
                Done(run, notRun);
                continue;
            }
            presence?.Ran(e.Who);
            var ok = true;
            foreach (var c in t.Conditions)
            {
                var (good, text) = Cond(c, s, e, t);
                run.Lines.Add(new(good, text));
                if (!good) { ok = false; run.Result = Loc.F("Skipped: {0}", text); break; }
            }
            if (!ok)
            {
                if (!commit) continue;
                run.End = RunEnd.NotRun;
                Done(run, notRun);
                continue;
            }
            if (commit)
            {
                if (!_ran.TryGetValue(t.Id, out var times)) _ran[t.Id] = times = new();
                times.Add(e.At);
                // the IP budget counts each step that changes the IP, when it starts (Execute), not the run
                _running.Add(t.Id);
            }
            go.Add((s, t, run, e));
        }
        return go;
    }

    /// <summary>A limit that holds a run: which one (the same limit reads differently each time: "it ran 41 s ago"), and its words.</summary>
    sealed record Hold(string Limit, string Text);

    /// <summary>Why it doesn't run now (a limit), or null.</summary>
    Hold Held(AutoSetup s, AutoTemplate t, AutoEvent e, bool test)
    {
        var now = e.At;
        if (s.Paused) return new("paused", Loc.F("it stopped after {0} failures in a row. Turn it on again.", BreakAfter));
        // A yes that came in a file someone else could write (a settings.json any program can change) isn't yours
        // Test reads the same yes as a real run, so "Would run now" is never said of one that would be held for it
        if (t.Level >= AutoLevel.CutsConnection && !YesCounts(s)) return new("yes", Loc.T("it changes your IP and needs your yes on screen first. Turn it on again."));
        if (t.Level >= AutoLevel.MovesServer && !YesCounts(s)) return new("yes", Loc.T("it takes you off your server and needs your yes on screen first. Turn it on again."));
        if (t.Level >= AutoLevel.LowersProtection) return new("lowers", Loc.T("a template never lowers protection by itself."));
        if (!test && e.CausedBy == t.Id) return new("own", Loc.T("its own run made this happen."));
        if (!test && e.Depth >= MaxDepth) return new("depth", Loc.F("{0} automations in a row already led here.", MaxDepth));
        if (_running.Contains(t.Id)) return new("running", Loc.T("it is still running."));
        if (_ran.TryGetValue(t.Id, out var times))
        {
            NotAfter(times, now);
            times.RemoveAll(x => now - x > TimeSpan.FromHours(1));
            if (times.Count > 0 && now - times[^1] < t.MinGap)
                // at least 1 s: the same event twice, or one that came late, reads "0 min 01 s", never "ended"
                return new("gap", Loc.F("it ran {0} ago and waits at least {1} between runs.", Fmt.Left(Max(now - times[^1], TimeSpan.FromSeconds(1))), Fmt.Left(t.MinGap)));
            if (times.Count >= t.MaxPerHour) return new("hour", Loc.F("it already ran {0} times in the last hour.", times.Count));
        }
        NotAfter(_ipRuns, now);
        _ipRuns.RemoveAll(x => now - x > BudgetWindow);
        if (t.ChangesIp && _ipRuns.Count >= IpBudget) return new("ip", Loc.F("automations already changed the IP {0} times in 10 min.", IpBudget));
        NotAfter(_serverMoves, now);
        _serverMoves.RemoveAll(x => now - x > BudgetWindow);
        if (t.Steps.Any(x => AutoCatalog.MovesServer(x.Action)) && _serverMoves.Count >= ServerBudget)
            return new("moves", Loc.F("automations already moved you {0} times in 10 min.", ServerBudget));
        return null;
    }

    /// <summary>
    /// A time after now: the clock went back (summer time ending, a clock set by hand) or the event came late. It counts as now, so a
    /// limit holds for its own length from here (never an hour more, nor "ran ended ago").
    /// </summary>
    static void NotAfter(List<DateTime> times, DateTime now)
    {
        for (var i = 0; i < times.Count; i++) if (times[i] > now) times[i] = now;
    }

    /// <summary>Takes back the time Decide counted for a run that did nothing.</summary>
    void Unstamp(AutoTemplate t, DateTime at)
    {
        if (_ran.TryGetValue(t.Id, out var times)) times.Remove(at);
    }

    /// <summary>
    /// A kick, a ban or a crash already took you out of the server: a step that cuts the connection doesn't wait for the match. Only
    /// while CS2 hasn't joined a server or started a match since (after a wait you may be playing again).
    /// </summary>
    bool AfterKickOrCrash(AutoEvent e) => (e.Trigger == AutoTrigger.Kicked || (e.Trigger == AutoTrigger.Cs2Closed && e.Exit == Cs2Exit.Crash)) && !_w.JoinedSince(e.At);

    static AutoLevel Max(AutoLevel a, AutoLevel? b) => b is { } x && x > a ? x : a;
    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <param name="waits">Called when the run only waits (a Wait step), so the next one of the same event can start.</param>
    async Task<AutoRun> Execute(AutoSetup s, AutoTemplate t, AutoEvent e, AutoRun run, int from, Action waits = null)
    {
        _running.Add(t.Id);
        var failed = false;
        // a step ran: what happens for the next 30 s was made by it (a run that stopped before its steps made nothing)
        var did = false;
        var stopped = (string)null;
        var sent = (string)null;
        var askedYes = false;
        var gen = _gen.GetValueOrDefault(t.Id);
        try
        {
            for (var i = from; i < t.Steps.Length && stopped == null && !failed; i++)
            {
                var step = t.Steps[i];
                // Turned off while an earlier step ran (the 2 min wait before Idle): the rest doesn't run
                if (i > from && !s.On)
                {
                    run.Lines.Add(new(false, Loc.T("Not done: you turned it off meanwhile.")));
                    stopped = Loc.T("you turned it off");
                    break;
                }
                // Deleted, changed or put back while an earlier step ran: the old one's steps don't run
                if (i > from && _gen.GetValueOrDefault(t.Id) != gen)
                {
                    run.Lines.Add(new(false, Loc.T("Not done: you changed or deleted it meanwhile.")));
                    stopped = Loc.T("you changed or deleted it");
                    break;
                }
                if (step.Recheck != null)
                {
                    var (good, text) = Cond(step.Recheck, s, e, t);
                    run.Lines.Add(new(good, Loc.F("Read again before the next step: {0}", text)));
                    if (!good) { stopped = text; break; }
                }
                var plan = _w.Plan(step, s, e);
                var level = Max(step.Level, plan.Level);
                if (!plan.Can) { run.Lines.Add(new(false, Loc.F("Not done: {0}", plan.Text))); stopped = plan.Text; break; }
                var network = AutoCatalog.TouchesNetwork(step.Action) || level >= AutoLevel.CutsConnection;
                // only CS2's match info said it and nothing else says either way: it needs your yes on screen, as a kick read from a file
                var confirmed = e.Unverified && network ? await ConfirmsSoon(e) : true;
                if (confirmed == false)
                {
                    run.Lines.Add(new(false, Loc.F("Not done: {0} (only CS2's match info said so; CS2's console didn't confirm it)", plan.Text)));
                    stopped = Loc.T("CS2's console didn't confirm it");
                    // a false match spends nothing: the gap, the hourly count and the IP budget stay for the real one
                    if (i == 0) Unstamp(t, e.At);
                    break;
                }
                if (level >= AutoLevel.CutsConnection && _w.InMatch && !AfterKickOrCrash(e))
                {
                    run.Lines.Add(new(false, Loc.F("Not done: {0} (you're in a match)", plan.Text)));
                    stopped = Loc.T("you're in a match");
                    break;
                }
                // leaving one of Valve's matches costs a cooldown: a server step only moves you between community servers
                if (level == AutoLevel.MovesServer && _w.OnValve)
                {
                    run.Lines.Add(new(false, Loc.F("Not done: {0} (you're on a Valve server)", plan.Text)));
                    stopped = Loc.T("you're on a Valve server");
                    break;
                }
                if (step.AfterMatch && _w.InMatch)
                {
                    _afterMatch.RemoveAll(p => p.T.Id == t.Id);
                    _afterMatch.Add(new(s, t, e, i, _now() + AfterMatchFor, run));
                    run.Lines.Add(new(null, Loc.T("Waits for the match to end (up to 2 h).")));
                    run.End = RunEnd.Waiting;
                    run.Result = Loc.T("Waiting for the match to end.");
                    Trace.Add(run);
                    return run;
                }
                // A kick read from console.log, or a match end only CS2's match info said: any program could have written it
                // Ask me each time: a step that changes the IP or the account runs only after your click, at every run (one question per run)
                if (s.AskEachTime && level >= AutoLevel.MovesServer && !e.Pretend && !askedYes)
                {
                    if (!_w.WindowShown)
                    {
                        run.Lines.Add(new(false, Loc.T("Not done: it asks you each time, and the app was hidden.")));
                        stopped = Loc.T("needs your yes on screen");
                        if (i == 0) Unstamp(t, e.At);
                        break;
                    }
                    if (!await _w.AskOnScreen(Loc.T(t.Name), Loc.F("{0}. Do this now: {1}?", When(e, s), plan.Text)))
                    {
                        run.Lines.Add(new(false, Loc.T("Not done: you said no on screen.")));
                        stopped = Loc.T("you said no");
                        if (i == 0) Unstamp(t, e.At);
                        break;
                    }
                    askedYes = true;
                    e = e with { Asked = JoinIntents.Next() };   // your yes is now: what you did before it doesn't stop the step
                }
                if ((e.NeedsYes || confirmed == null) && !e.Pretend && !askedYes && network)
                {
                    if (!_w.WindowShown)
                    {
                        run.Lines.Add(new(false, Loc.T("Not done: only a file any program can write said so, it needs your yes on screen, and the app was hidden.")));
                        stopped = Loc.T("needs your yes on screen");
                        if (i == 0) Unstamp(t, e.At);
                        break;
                    }
                    if (!await _w.AskOnScreen(Loc.T(t.Name), Loc.F("Only a file any program can write says this happened. Do this now: {0}?", plan.Text)))
                    {
                        run.Lines.Add(new(false, Loc.T("Not done: you said no on screen.")));
                        stopped = Loc.T("you said no");
                        if (i == 0) Unstamp(t, e.At);
                        break;
                    }
                    askedYes = true;
                    e = e with { Asked = JoinIntents.Next() };   // your yes is now: what you did before it doesn't stop the step
                }
                if (level == AutoLevel.LowersProtection)
                {
                    if (!_w.WindowShown) { run.Lines.Add(new(false, Loc.T("Not done: it lowers protection and needs your yes on screen, and the app was hidden."))); stopped = Loc.T("needs your yes on screen"); break; }
                    if (!await _w.AskOnScreen(Loc.T(t.Name), Loc.F("This step lowers protection: {0}. Do it now?", plan.Text)))
                    { run.Lines.Add(new(false, Loc.T("Not done: you said no on screen."))); stopped = Loc.T("you said no"); break; }
                }
                if (level >= AutoLevel.MovesServer)
                {
                    // a command of yours runs first: the automation waits its turn, and never stops yours
                    var waited = TimeSpan.Zero;
                    while (_w.Busy != null && waited < BusyWait) { await _w.Pause(TimeSpan.FromSeconds(1)); waited += TimeSpan.FromSeconds(1); }
                    if (_w.Busy is string busy) { run.Lines.Add(new(false, Loc.F("Not done: {0} was running.", busy))); stopped = Loc.F("{0} was running", busy); break; }
                    // read again after the questions and the wait for your command: a match may have started meanwhile
                    if (level >= AutoLevel.CutsConnection && _w.InMatch && !AfterKickOrCrash(e))
                    {
                        run.Lines.Add(new(false, Loc.F("Not done: {0} (you're in a match)", plan.Text)));
                        stopped = Loc.T("you're in a match");
                        break;
                    }
                    // or a Valve match
                    if (level == AutoLevel.MovesServer && _w.OnValve)
                    {
                        run.Lines.Add(new(false, Loc.F("Not done: {0} (you're on a Valve server)", plan.Text)));
                        stopped = Loc.T("you're on a Valve server");
                        break;
                    }
                }
                DateTime? moving = null;
                if (AutoCatalog.MovesServer(step.Action))
                {
                    // the server budget counts each step that moves you: its place is taken as it starts, and given back below when it didn't
                    var at = _now();
                    NotAfter(_serverMoves, at);
                    _serverMoves.RemoveAll(x => at - x > BudgetWindow);
                    if (_serverMoves.Count >= ServerBudget)
                    {
                        var full = Loc.F("automations already moved you {0} times in 10 min.", ServerBudget);
                        run.Lines.Add(new(false, Loc.F("Not done: {0}", full)));
                        stopped = full;
                        break;
                    }
                    _serverMoves.Add(at);
                    moving = at;
                }
                if (AutoCatalog.ChangesIp(step.Action))
                {
                    // the budget counts each step that starts an IP change, read when it starts
                    var at = _now();
                    NotAfter(_ipRuns, at);
                    _ipRuns.RemoveAll(x => at - x > BudgetWindow);
                    if (_ipRuns.Count >= IpBudget)
                    {
                        var full = Loc.F("automations already changed the IP {0} times in 10 min.", IpBudget);
                        run.Lines.Add(new(false, Loc.F("Not done: {0}", full)));
                        stopped = full;
                        break;
                    }
                    _ipRuns.Add(at);
                }
                // what happens from here was made by this run (another one may have run while this one waited)
                _cause = (t.Id, e.Depth, DateTime.MaxValue);
                if (!e.Pretend) { _onStep[t.Id] = plan.Text; Stepped?.Invoke(t.Id); }
                did = true;
                if (AutoCatalog.Waits(step.Action)) waits?.Invoke();
                AutoDone done;
                try { done = await _w.Run(step, s, e); }
                catch (Exception ex) { done = new(false, ex.Message); }
                if (moving is { } took)
                {
                    // only a move that happened stays counted, from when it did (a wait for a slot takes minutes)
                    _serverMoves.Remove(took);
                    if (done.Moved ?? (done.Ok && !done.Else)) _serverMoves.Add(_now());
                }
                run.Lines.Add(new(done.Unconfirmed ? null : done.Ok, done.Text));
                if (done.Unconfirmed) sent = done.Text;
                // stopped without failing (they didn't leave in time): not a failure in a row
                if (done.Stop) { stopped = done.Text; break; }
                // no server of the chain fits: the steps after it are the "or else"; with none, the run did nothing
                if (done.Else && i == t.Steps.Length - 1) { stopped = done.Text; break; }
                if (!done.Ok) failed = true;
                // the chain found a server: the "or else" steps aren't needed
                else if (done.Finish) break;
            }
        }
        finally
        {
            _running.Remove(t.Id);
            if (_onStep.Remove(t.Id)) Stepped?.Invoke(t.Id);
            if (did) _cause = (t.Id, e.Depth, _now() + CauseFor);
        }
        if (failed)
        {
            run.End = RunEnd.Failed;
            run.Result = Loc.T("A step failed.");
            _fails[t.Id] = _fails.GetValueOrDefault(t.Id) + 1;
            if (_fails[t.Id] >= BreakAfter)
            {
                s.Paused = true;
                run.Lines.Add(new(false, Loc.F("Stopped after {0} failures in a row. Turn it on again.", BreakAfter)));
                Changed?.Invoke();
            }
        }
        else if (stopped != null) { run.End = RunEnd.NotRun; run.Stopped = did || from > 0; run.Result = Loc.F("Stopped: {0}", stopped); }
        else if (sent != null) { run.End = RunEnd.Sent; run.Result = sent; _fails.Remove(t.Id); }
        else { run.End = RunEnd.Done; run.Result = Loc.T("Completed."); _fails.Remove(t.Id); }
        Trace.Add(run);
        return run;
    }

    /// <summary>The match ended (or CS2 closed): the steps that waited for it run now, within 2 hours.</summary>
    async Task ResumeAfterMatch(AutoEvent end, List<AutoRun> runs)
    {
        // "the match ended" from CS2's match info alone could be made up by another program: the steps wait on until CS2's
        // console or its process agrees (or CS2 closes, which the app sees by itself)
        if (_afterMatch.Count == 0) return;
        var confirmed = end.Unverified ? await ConfirmsSoon(end) : true;
        if (confirmed == false) return;
        var due = _afterMatch.ToList();
        _afterMatch.Clear();
        foreach (var p in due)
        {
            // stopped after failures meanwhile: it waits for you to turn it on again, as a new run would
            if (_now() > p.Until || !p.Setup.On || p.Setup.Paused) continue;
            // nothing says either way and the app is hidden, so the yes on screen can't be asked: a step that touches the network
            // waits on for CS2 to close (which the app sees by itself) or the next end, instead of being dropped
            if (confirmed == null && !_w.WindowShown && p.T.Steps.Skip(p.Step).Any(x => AutoCatalog.TouchesNetwork(x.Action) || x.Level >= AutoLevel.CutsConnection))
            {
                _afterMatch.Add(p);
                continue;
            }
            var run = new AutoRun { Id = p.T.Id, Name = p.T.Name, At = _now(), When = Loc.F("The match ended ({0})", p.Run.When) };
            // An end only CS2's match info said (the console may just not be on a server) frees the steps only with your yes on screen
            runs.Add(await Execute(p.Setup, p.T, p.E with { Pretend = false, NeedsYes = p.E.NeedsYes || end.Unverified }, run, p.Step));
        }
    }

    /// <summary>
    /// CS2's console is read at the app's tick (every 5 s), and CS2 writes its disconnect and the menu a moment after its match info
    /// says the match ended (4 s in a real game): for this long, a match end the console still says no to waits for it.
    /// </summary>
    public static readonly TimeSpan ConsoleCatchUp = TimeSpan.FromSeconds(15);

    /// <summary>
    /// A match end the console still says no to (still on the server) is read again a second later while the console may only be
    /// behind; once <see cref="ConsoleCatchUp"/> has passed, the no counts. Anything else (a yes, nothing either way, another event) counts at once.
    /// </summary>
    public static bool ConsoleMayCatchUp(AutoTrigger t, bool? said, TimeSpan waited) => t == AutoTrigger.MatchEnded && said == false && waited < ConsoleCatchUp;

    /// <summary><see cref="IAutoWorld.Confirms"/>, given the console its time to catch up with a match end.</summary>
    async Task<bool?> ConfirmsSoon(AutoEvent e)
    {
        var said = _w.Confirms(e);
        for (var waited = TimeSpan.Zero; ConsoleMayCatchUp(e.Trigger, said, waited); waited += TimeSpan.FromSeconds(1))
        {
            await _w.Pause(TimeSpan.FromSeconds(1));
            said = _w.Confirms(e);
        }
        return said;
    }

    void Done(AutoRun run, List<AutoRun> runs)
    {
        Trace.Add(run);
        runs?.Add(run);
    }

    /// <summary>The trigger in words, for the record.</summary>
    public static string When(AutoEvent e, AutoSetup s) => e.Trigger switch
    {
        AutoTrigger.Cs2Opened => Loc.T("CS2 opened"),
        AutoTrigger.Cs2Closed => e.Exit switch { Cs2Exit.Crash => Loc.T("CS2 closed with an error"), Cs2Exit.ByApp => Loc.T("The app closed CS2"), _ => Loc.T("CS2 closed") },
        AutoTrigger.MatchStarted => Loc.T("A CS2 match started"),
        AutoTrigger.MatchEnded => Loc.T("The CS2 match ended"),
        AutoTrigger.Kicked => e.Kick switch
        {
            KickKind.Ban => Loc.F("Banned from {0}", e.Server ?? Loc.T("a server")),
            KickKind.Vpn => Loc.F("VPN-blocked on {0}", e.Server ?? Loc.T("a server")),
            KickKind.Full => Loc.F("{0} turned you away as full", e.Server ?? Loc.T("a server")),
            _ when e.Afk => Loc.F("Kicked from {0} for being AFK", e.Server ?? Loc.T("a server")),
            _ => Loc.F("Kicked from {0}", e.Server ?? Loc.T("a server")),
        },
        // "The map …" first: a sentence starts with a capital, a map name doesn't (never "De_mirage")
        AutoTrigger.MapLoaded => Loc.F("The map {0} loaded on {1}", e.Map ?? "?", e.Server ?? Loc.T("your server")),
        AutoTrigger.FollowedSeen => Loc.F("{0} is on {1}", Who(e.Who), e.Server ?? Loc.T("a server")),
        AutoTrigger.LinkSample => Loc.F("The phone's ping was {0} ms or more for {1}", s?.PingMs ?? e.PingMs, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        AutoTrigger.PlayerJoined => Loc.F("{0} joined {1}", Who(e.Who), e.Server ?? Loc.T("your server")),
        AutoTrigger.FewPlayers => Loc.F("{0} had fewer than {1} players for {2}", e.Server ?? Loc.T("your server"), s?.FewUnder ?? 4, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        AutoTrigger.ConnectionLost => Loc.F("The connection to {0} was lost", e.Server ?? Loc.T("your server")),
        // what was measured: the ping when every answer was slow, the answers lost when they were what counted
        AutoTrigger.ServerLag => e.PingMs >= (s?.PingMs ?? 80)
            ? Loc.F("{0} answered in {1} ms or more for {2}", e.Server ?? Loc.T("your server"), e.PingMs, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60)))
            : Loc.F("{0} lost {1}% of its answers in {2}", e.Server ?? Loc.T("your server"), e.LossPct, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        AutoTrigger.SlotOpened => e.Free == 1 ? Loc.F("{0} has a free slot again", e.Server ?? Loc.T("a server"))
            : Loc.F("{0} has {1} free slots again", e.Server ?? Loc.T("a server"), e.Free),
        _ => e.Trigger.ToString(),
    };

    /// <summary>"Bob (Staff), Ann (Friend)": who joined, at most 3 names and "+2".</summary>
    public static string Who(IReadOnlyList<SeenPlayer> who)
    {
        if (who is not { Count: > 0 }) return Loc.T("A player you flagged");
        var names = string.Join(", ", who.Take(3).Select(p => string.IsNullOrWhiteSpace(p.Label) ? p.Name : $"{p.Name} ({p.Label})"));
        return who.Count > 3 ? $"{names} +{who.Count - 3}" : names;
    }
}
