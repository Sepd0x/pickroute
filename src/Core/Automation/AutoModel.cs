namespace SRT.Core;

// Automations, first part: what happens (a trigger), what must be true (conditions), what the app does (steps), and the record of
// why each one ran or didn't. The engine (AutoEngine.cs) is plain code with no window, so the tests run it with a fake world; the
// window (Views/MainWindow.Automation.cs) raises the events where they already happen and runs each step with the same method its
// button uses. Nothing here lowers protection without a yes on screen: see AutoLevel.

/// <summary>What starts an automation. Each one is raised where the app already sees it happen (one line at each place).</summary>
public enum AutoTrigger { Cs2Opened, Cs2Closed, MatchStarted, MatchEnded, Kicked, LinkSample }

/// <summary>How CS2 closed: by itself with no error, with an error (a crash), or closed by the app (an account switch).</summary>
public enum Cs2Exit { Normal, Crash, ByApp }

/// <summary>
/// What a step can do to you. Notify: only tells. Undoable: changes something you can put back (a region preset, Idle).
/// CutsConnection: changes the IP or the account (yes once, when you turn the automation on; never in the middle of a match).
/// LowersProtection: lets traffic out that protection kept in (turning it off, allowing every region): asks on screen every time,
/// and never runs while the window is hidden.
/// </summary>
public enum AutoLevel { Notify, Undoable, CutsConnection, LowersProtection }

/// <summary>Something that happened. <see cref="CausedBy"/>: the automation whose run made it (null: you or the world).</summary>
public sealed record AutoEvent(AutoTrigger Trigger, DateTime At)
{
    public KickKind Kick { get; init; }
    public string Server { get; init; }
    public int PingMs { get; init; }
    public Cs2Exit Exit { get; init; }
    public string CausedBy { get; init; }
    /// <summary>How many automations led to this one (0: not caused by an automation).</summary>
    public int Depth { get; init; }
    /// <summary>Made up by Test without doing: the same decisions, nothing done.</summary>
    public bool Pretend { get; init; }
    /// <summary>
    /// Said only by CS2's match info (Game State Integration): any program on the PC can read its token and send a made-up match.
    /// A step that changes the IP, the account or the firewall never runs on it alone: CS2's console or its process has to agree
    /// (<see cref="IAutoWorld.Confirms"/>).
    /// </summary>
    public bool Unverified { get; init; }
    /// <summary>
    /// Said by something any program on the PC can write: a kick or a ban read from CS2's console.log, or a match end that only CS2's
    /// match info said. A step that touches the network or cuts the connection runs only after your yes on screen.
    /// </summary>
    public bool NeedsYes { get; init; }
}

/// <summary>
/// One of your automations as saved in settings.json: which template, on or off, and its fields. A settings.json without the list
/// (an update) has none: nothing new runs until you turn one on.
/// </summary>
public sealed class AutoSetup
{
    public string Template { get; set; }
    public bool On { get; set; }
    /// <summary>You said yes to "What it will do" when you turned it on (needed for a step that changes the IP or the account).</summary>
    public bool Agreed { get; set; }
    /// <summary>Stopped after <see cref="AutoEngine.BreakAfter"/> failures in a row: it waits for you to turn it on again.</summary>
    public bool Paused { get; set; }
    /// <summary>
    /// Ask me each time: a step that changes the IP or the account asks on screen at every run, and runs only after your click (off: the
    /// yes given when you turned it on is enough). With the app hidden it doesn't run, and What happened says why.
    /// </summary>
    public bool AskEachTime { get; set; }
    public int PingMs { get; set; } = 80;
    public int ForSeconds { get; set; } = 60;
    public Guid? Preset { get; set; }
    public List<uint> Games { get; set; } = new();
    public int WaitMinutes { get; set; } = 2;

    // ---- Your own version of it (null: as the template has it). A template is only where it starts: each of these can change.

    /// <summary>One you made (or a copy): its own id. Null: the ready-made one named by <see cref="Template"/>.</summary>
    public string Id { get; set; }
    /// <summary>The name you gave it (null: the template's).</summary>
    public string Name { get; set; }
    public AutoTrigger? Trigger { get; set; }
    /// <summary>"I'm banned": a plain kick counts too, not only a ban or a VPN block.</summary>
    public bool AnyKick { get; set; }
    /// <summary>"CS2 closes": which closes count (null: the template's). An account switch by the app never does.</summary>
    public CloseKind? Closes { get; set; }
    /// <summary>What must be true (null: the template's): <see cref="AutoCatalog.Cs2Open"/>, "time:2000-0200", "days:0,5,6", "account:name".</summary>
    public List<string> Conditions { get; set; }
    /// <summary>What it does, in order (null: the template's).</summary>
    public List<AutoStepSetup> Steps { get; set; }
    /// <summary>At most this many runs an hour (null: the template's).</summary>
    public int? PerHour { get; set; }

    /// <summary>Who it is in the engine, the record and the page: its own id, or the template's.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => Id ?? Template;

    public const int MaxSteps = 5, MaxConditions = 6, MaxName = 60;

    /// <summary>The fields within their limits (a settings.json written by hand can say anything).</summary>
    public AutoSetup Clamp()
    {
        PingMs = Math.Clamp(PingMs, 40, 400);
        ForSeconds = Math.Clamp(ForSeconds, 60, 600);
        WaitMinutes = Math.Clamp(WaitMinutes, 1, 30);
        Games = (Games ?? new()).Where(g => g != 0).Distinct().Take(32).ToList();
        Name = string.IsNullOrWhiteSpace(Name) ? null : new string(Name.Trim().Where(c => !char.IsControl(c)).Take(MaxName).ToArray());
        if (Id != null && (Id.Length > 40 || !Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) Id = null;
        if (Trigger is { } t && !Enum.IsDefined(t)) Trigger = null;
        if (Closes is { } k && !Enum.IsDefined(k)) Closes = null;
        // an action or a condition this version doesn't know is left out (never run as something else)
        Steps = Steps?.Where(s => s?.Action != null && AutoCatalog.Actions.ContainsKey(s.Action)).Take(MaxSteps).Select(s => s.Clamp()).ToList();
        Conditions = Conditions?.Where(AutoCatalog.KnownCondition).Distinct().Take(MaxConditions).ToList();
        if (PerHour is { } h) PerHour = Math.Clamp(h, 1, 20);
        return this;
    }
}

/// <summary>Which closes of CS2 count: on its own with no error, with an error (a crash), or both.</summary>
public enum CloseKind { Any, Normal, Crash }

/// <summary>One step of yours as saved: the action and its own values (null: the automation's, as before).</summary>
public sealed class AutoStepSetup
{
    public string Action { get; set; }
    /// <summary>Waits for the match to end before it runs.</summary>
    public bool AfterMatch { get; set; }
    public Guid? Preset { get; set; }
    /// <summary>Wait: how long.</summary>
    public int? Minutes { get; set; }
    /// <summary>Start Idle: the games.</summary>
    public List<uint> Games { get; set; }

    public AutoStepSetup Clamp()
    {
        if (Minutes is { } m) Minutes = Math.Clamp(m, 1, 30);
        Games = Games?.Where(g => g != 0).Distinct().Take(32).ToList();
        return this;
    }
}

/// <summary>A step: an action of the catalog, its level, and the condition read again right before it runs (null: none).</summary>
public sealed record AutoStep(string Action, AutoLevel Level, string Recheck = null, bool AfterMatch = false)
{
    /// <summary>The step's own values (null: the automation's fields, <see cref="AutoSetup.Preset"/>, <see cref="AutoSetup.WaitMinutes"/>, <see cref="AutoSetup.Games"/>).</summary>
    public Guid? Preset { get; init; }
    public int? Minutes { get; init; }
    public IReadOnlyList<uint> Games { get; init; }
}

/// <summary>A ready-made automation: its trigger, the conditions it reads, its steps and its limits.</summary>
public sealed record AutoTemplate(string Id, string Name, AutoTrigger Trigger, string[] Conditions, AutoStep[] Steps, TimeSpan MinGap, int MaxPerHour)
{
    /// <summary>The highest level of its steps: what the screen asks before it is on.</summary>
    public AutoLevel Level => Steps.Length == 0 ? AutoLevel.Notify : Steps.Max(s => s.Level);
    /// <summary>A step changes the IP: it counts in the budget all automations share.</summary>
    public bool ChangesIp => Steps.Any(s => AutoCatalog.ChangesIp(s.Action));
    /// <summary>A plain kick counts, not only a ban or a VPN block.</summary>
    public bool AnyKick { get; init; }
    public CloseKind Closes { get; init; }
}

/// <summary>The actions an automation can take and the templates of the first part. Nothing that can't be put right is in it.</summary>
public static class AutoCatalog
{
    public const string Notify = "notify", Preset = "preset", Idle = "idle", Wait = "wait", ChangeIpRejoin = "change-ip-rejoin",
        IdleStop = "idle-stop", ChangeIp = "change-ip", NextAccount = "next-account";

    /// <summary>Each action and its level. Sign out, removing accounts or the app, keys and tokens are not actions at all.</summary>
    public static readonly IReadOnlyDictionary<string, AutoLevel> Actions = new Dictionary<string, AutoLevel>
    {
        [Notify] = AutoLevel.Notify,
        [Wait] = AutoLevel.Notify,
        [Preset] = AutoLevel.Undoable,
        [Idle] = AutoLevel.Undoable,
        [IdleStop] = AutoLevel.Undoable,
        [ChangeIp] = AutoLevel.CutsConnection,
        [ChangeIpRejoin] = AutoLevel.CutsConnection,
        [NextAccount] = AutoLevel.CutsConnection,
    };

    public static bool ChangesIp(string action) => action is ChangeIpRejoin or ChangeIp or NextAccount;

    /// <summary>Changes the IP, the account or the firewall (a region preset writes the firewall rule): never on an unverified event alone.</summary>
    public static bool TouchesNetwork(string action) => ChangesIp(action) || action == Preset;

    // conditions
    public const string Cs2Open = "cs2-open", Cs2Closed = "cs2-closed", ServerInList = "server-in-list", IdleReady = "idle-ready";
    /// <summary>The conditions with a value after the colon: time of day ("time:2000-0200"), days ("days:0,6", Sunday 0), the account logged in.</summary>
    public const string TimeOf = "time:", DaysOf = "days:", AccountOf = "account:";

    public static bool KnownCondition(string c) => c is Cs2Open or Cs2Closed or ServerInList or IdleReady
        || c != null && (c.StartsWith(TimeOf, StringComparison.Ordinal) && TimeRange(c) != null
            || c.StartsWith(DaysOf, StringComparison.Ordinal) && Days(c) is { Count: > 0 }
            || c.StartsWith(AccountOf, StringComparison.Ordinal) && c.Length > AccountOf.Length && c.Length <= AccountOf.Length + 64);

    /// <summary>"time:2000-0200": from 20:00 to 02:00, in minutes of the day; null when it doesn't read.</summary>
    public static (int From, int To)? TimeRange(string c)
    {
        var v = c?.StartsWith(TimeOf, StringComparison.Ordinal) == true ? c[TimeOf.Length..] : null;
        if (v is not { Length: 9 } || v[4] != '-' || !int.TryParse(v[..4], out var a) || !int.TryParse(v[5..], out var b)) return null;
        int Min(int hhmm) => hhmm / 100 < 24 && hhmm % 100 < 60 ? hhmm / 100 * 60 + hhmm % 100 : -1;
        var (f, t) = (Min(a), Min(b));
        return f < 0 || t < 0 ? null : (f, t);
    }

    public static string TimeCondition(int fromMin, int toMin) => $"{TimeOf}{fromMin / 60:00}{fromMin % 60:00}-{toMin / 60:00}{toMin % 60:00}";

    /// <summary>"days:0,5,6": the days (Sunday 0 to Saturday 6); null when it doesn't read.</summary>
    public static List<DayOfWeek> Days(string c)
    {
        if (c?.StartsWith(DaysOf, StringComparison.Ordinal) != true) return null;
        var days = new List<DayOfWeek>();
        foreach (var p in c[DaysOf.Length..].Split(','))
            if (int.TryParse(p, out var d) && d is >= 0 and <= 6) days.Add((DayOfWeek)d); else return null;
        return days.Distinct().OrderBy(d => d).ToList();
    }

    public static string DaysCondition(IEnumerable<DayOfWeek> days) => DaysOf + string.Join(",", days.Distinct().OrderBy(d => d).Select(d => (int)d));

    /// <summary>
    /// The conditions read from the clock alone (time of day, days), true or false with what was read; null for the others (the
    /// app reads them). From 20:00 to 02:00 goes past midnight; from and to the same is the whole day.
    /// </summary>
    public static (bool Ok, string Text)? CheckClock(string c, DateTime at, IEnumerable<string> all = null)
    {
        // Days with hours past midnight: the night belongs to the day it started (Friday 20:00 to 02:00 takes Saturday 01:00 too)
        if (Days(c) is { } nightDays && (all ?? []).Select(TimeRange).FirstOrDefault(x => x is { } t && t.From > t.To) is { } night
            && at.Hour * 60 + at.Minute < night.To)
        {
            var started = at.AddDays(-1).DayOfWeek;
            var name = Loc.Culture.DateTimeFormat.GetDayName(started);
            return nightDays.Contains(started) ? (true, Loc.F("It's {0} night", name)) : (false, Loc.F("It's {0} night, not one of its days", name));
        }
        if (TimeRange(c) is { } r)
        {
            var m = at.Hour * 60 + at.Minute;
            var ok = r.From == r.To || (r.From < r.To ? m >= r.From && m < r.To : m >= r.From || m < r.To);
            var span = $"{r.From / 60:00}:{r.From % 60:00}–{r.To / 60:00}:{r.To % 60:00}";
            return (ok, ok ? Loc.F("It's {0}, between {1}", at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), span)
                : Loc.F("It's {0}, not between {1}", at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), span));
        }
        if (Days(c) is { } days)
        {
            var name = Loc.Culture.DateTimeFormat.GetDayName(at.DayOfWeek);
            return days.Contains(at.DayOfWeek) ? (true, Loc.F("It's {0}", name)) : (false, Loc.F("It's {0}, not one of its days", name));
        }
        return null;
    }

    /// <summary>
    /// The automation as it runs: the template it started from with your changes on top (trigger, conditions, steps, limits). Null:
    /// nothing to run (a template this version doesn't know and no trigger of its own, or no steps).
    /// </summary>
    public static AutoTemplate Of(AutoSetup s)
    {
        if (s == null) return null;
        var t = Find(s.Template);
        if (t == null && s.Trigger == null) return null;
        var trigger = s.Trigger ?? t.Trigger;
        // a step after a wait reads the trigger again ("if CS2 is still closed"), as the Idle template does
        var recheck = trigger switch { AutoTrigger.Cs2Closed => Cs2Closed, AutoTrigger.Cs2Opened or AutoTrigger.LinkSample => Cs2Open, _ => null };
        var steps = s.Steps == null ? t?.Steps ?? [] : s.Steps.Where(x => x?.Action != null && Actions.ContainsKey(x.Action)).Take(AutoSetup.MaxSteps)
            .Select((x, i) => new AutoStep(x.Action, Actions[x.Action], i > 0 && s.Steps[i - 1]?.Action == Wait ? recheck : null, x.AfterMatch)
            { Preset = x.Preset, Minutes = x.Minutes, Games = x.Games }).ToArray();
        if (steps.Length == 0) return null;
        var sameTrigger = t != null && t.Trigger == trigger;
        return new AutoTemplate(s.Key, s.Name ?? t?.Name ?? Loc.Key("My automation"), trigger,
            s.Conditions?.Where(KnownCondition).ToArray() ?? (sameTrigger ? t.Conditions : []), steps,
            t?.MinGap ?? TimeSpan.FromMinutes(1), s.PerHour ?? t?.MaxPerHour ?? 6)
        {
            AnyKick = s.AnyKick,
            Closes = s.Closes ?? (sameTrigger ? t.Closes : CloseKind.Any),
        };
    }

    /// <summary>
    /// The three of the first part. None of them lowers protection: the ban one changes the IP and rejoins (protection stays as it
    /// is), the ping one warns and picks regions (a preset that would allow every region asks every time), the Idle one starts games.
    /// </summary>
    public static readonly AutoTemplate[] Templates =
    [
        new("ban", Loc.Key("If I'm banned: new IP and rejoin"), AutoTrigger.Kicked, [ServerInList],
            [new(ChangeIpRejoin, AutoLevel.CutsConnection)], TimeSpan.FromMinutes(2), 6),
        new("laggy", Loc.Key("High ping: warn me and use closer regions"), AutoTrigger.LinkSample, [Cs2Open],
            [new(Notify, AutoLevel.Notify), new(Preset, AutoLevel.Undoable, AfterMatch: true)], TimeSpan.FromMinutes(1), 3),
        new("idle", Loc.Key("Idle when I close CS2"), AutoTrigger.Cs2Closed, [IdleReady],
            [new(Wait, AutoLevel.Notify), new(Idle, AutoLevel.Undoable, Recheck: Cs2Closed)], TimeSpan.FromMinutes(1), 10) { Closes = CloseKind.Normal },
    ];

    /// <summary>
    /// More to start from in New automation (not in the list until you save one): pieces of the catalog put together as you would.
    /// None changes the IP; the preset one asks which preset.
    /// </summary>
    public static readonly AutoSetup[] Ideas =
    [
        new() { Name = Loc.Key("Evenings: regions near me"), Trigger = AutoTrigger.Cs2Opened, Conditions = [TimeCondition(20 * 60, 2 * 60)], Steps = [new() { Action = Preset }] },
        new() { Name = Loc.Key("Warn me when CS2 crashes"), Trigger = AutoTrigger.Cs2Closed, Closes = CloseKind.Crash, Conditions = [], Steps = [new() { Action = Notify }] },
    ];

    public static AutoTemplate Find(string id) => Templates.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// Whether this event is the automation's: a ban or a VPN block (a plain kick too with <see cref="AutoTemplate.AnyKick"/>, never a
    /// full server); CS2 closed the way it says, never by the app's own account switch.
    /// </summary>
    public static bool Matches(AutoTemplate t, AutoEvent e) => t.Trigger == e.Trigger && e.Trigger switch
    {
        AutoTrigger.Kicked => e.Kick is KickKind.Ban or KickKind.Vpn || t.AnyKick && e.Kick == KickKind.Kick,
        AutoTrigger.Cs2Closed => e.Exit != Cs2Exit.ByApp && t.Closes switch
        {
            CloseKind.Normal => e.Exit == Cs2Exit.Normal,
            CloseKind.Crash => e.Exit == Cs2Exit.Crash,
            _ => true,
        },
        _ => true,
    };

    /// <summary>The sentence under the name, with the fields filled in.</summary>
    public static string Sentence(AutoTemplate t, AutoSetup s, string presetName, int games) => t.Id switch
    {
        "ban" => Loc.T("A server in your list bans or VPN-blocks you: Change IP & rejoin, the same as the Quick action (with the next account if this one is banned)."),
        "laggy" => Loc.F("Ping {0} ms or more for {1} with CS2 open: a warning, then the preset {2} after the match.",
            s.PingMs, Fmt.Left(TimeSpan.FromSeconds(s.ForSeconds)), presetName ?? Loc.T("(none picked)")),
        "idle" => games == 0 ? Loc.F("CS2 closes on its own: after {0} min, if it's still closed, Idle starts. Choose games in Idle first.", s.WaitMinutes)
            : games == 1 ? Loc.F("CS2 closes on its own: after {0} min, if it's still closed, Idle starts your game.", s.WaitMinutes)
            : Loc.F("CS2 closes on its own: after {0} min, if it's still closed, Idle starts your {1} games.", s.WaitMinutes, games),
        _ => "",
    };

    /// <summary>
    /// The row's sentence, made of its pieces, as a person would say it: "When CS2 opens between 20:00 and 02:00 on Fri, Sat, Sun: use
    /// the preset Near me." Strong: the parts you can change (a little brighter on the page, never bold). <paramref name="preset"/>
    /// and <paramref name="account"/> give the names.
    /// </summary>
    public static List<(string Text, bool Strong)> Describe(AutoTemplate t, AutoSetup s, Func<Guid?, string> preset, Func<string, string> account = null)
    {
        var o = new List<(string, bool)>();
        if (t == null) { o.Add((Loc.T("Pick what starts it and what it does."), false)); return o; }
        o.Add((Loc.T("When") + " ", false));
        o.Add((TriggerText(t, s), true));
        // "games are picked for Idle" is said by the Start Idle step itself ("start Idle on 3 games", "no games picked")
        foreach (var c in t.Conditions.Where(c => c != IdleReady).Select(c => CondPhrase(c, account)).Where(x => x != null))
        {
            o.Add((" ", false));
            o.Add((c, true));
        }
        o.Add((": ", false));
        for (var i = 0; i < t.Steps.Length; i++)
        {
            var step = t.Steps[i];
            if (i > 0) o.Add((", " + Loc.T("then") + " ", false));
            if (step.AfterMatch) o.Add((Loc.T("after the match") + " ", false));
            o.Add((StepText(step, s, preset), true));
        }
        o.Add((".", false));
        return o;
    }

    /// <summary>What starts it, in words ("CS2 opens", "the phone's ping stays over 80 ms for 1 min").</summary>
    public static string TriggerText(AutoTemplate t, AutoSetup s) => t.Trigger switch
    {
        AutoTrigger.Cs2Opened => Loc.T("CS2 opens"),
        AutoTrigger.Cs2Closed => t.Closes switch { CloseKind.Normal => Loc.T("CS2 closes with no error"), CloseKind.Crash => Loc.T("CS2 crashes"), _ => Loc.T("CS2 closes") },
        AutoTrigger.MatchStarted => Loc.T("a match starts"),
        AutoTrigger.MatchEnded => Loc.T("a match ends"),
        AutoTrigger.Kicked => t.AnyKick ? Loc.T("you're kicked, banned or blocked as a VPN") : Loc.T("you're banned or blocked as a VPN"),
        // "or more", as the engine counts it (a sample at the limit counts), and as the warning says it
        AutoTrigger.LinkSample => Loc.F("the phone's ping stays at {0} ms or more for {1}", s?.PingMs ?? 80, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        _ => t.Trigger.ToString(),
    };

    /// <summary>A condition in words ("CS2 is open", "from 20:00 to 02:00", "on Fri, Sat, Sun"); null: one this version doesn't know.</summary>
    public static string CondText(string c, Func<string, string> account = null)
    {
        if (TimeRange(c) is { } r) return r.From == r.To ? Loc.T("at any time") : Loc.F("from {0} to {1}", Hm(r.From), Hm(r.To));
        if (Days(c) is { } d) return d.Count == 7 ? Loc.T("every day") : Loc.F("on {0}", string.Join(", ", d.OrderBy(x => ((int)x + 6) % 7).Select(x => Loc.Culture.DateTimeFormat.GetAbbreviatedDayName(x))));
        if (c?.StartsWith(AccountOf, StringComparison.Ordinal) == true) return Loc.F("Steam is on {0}", account?.Invoke(c[AccountOf.Length..]) ?? Loc.T("an account that isn't saved any more"));
        return c switch
        {
            Cs2Open => Loc.T("CS2 is open"),
            Cs2Closed => Loc.T("CS2 is closed"),
            ServerInList => Loc.T("the server is in your list"),
            IdleReady => Loc.T("games are picked for Idle"),
            _ => null,
        };
    }

    /// <summary>
    /// A condition as part of the sentence ("while CS2 is open", "between 20:00 and 02:00", "on Fri, Sat, Sun", "on a server in your
    /// list"); null: one that says nothing (the whole day, every day) or that this version doesn't know.
    /// </summary>
    public static string CondPhrase(string c, Func<string, string> account = null)
    {
        if (TimeRange(c) is { } r) return r.From == r.To ? null : Loc.F("between {0} and {1}", Hm(r.From), Hm(r.To));
        if (Days(c) is { } d) return d.Count == 7 ? null : Loc.F("on {0}", string.Join(", ", d.OrderBy(x => ((int)x + 6) % 7).Select(x => Loc.Culture.DateTimeFormat.GetAbbreviatedDayName(x))));
        if (c?.StartsWith(AccountOf, StringComparison.Ordinal) == true) return Loc.F("while Steam is on {0}", account?.Invoke(c[AccountOf.Length..]) ?? Loc.T("an account that isn't saved any more"));
        return c switch
        {
            Cs2Open => Loc.T("while CS2 is open"),
            Cs2Closed => Loc.T("while CS2 is closed"),
            ServerInList => Loc.T("on a server in your list"),
            _ => null,
        };
    }

    static string Hm(int min) => $"{min / 60:00}:{min % 60:00}";

    /// <summary>A step in words ("warn me", "wait 2 min", "use the preset Europe West", "Idle 3 games").</summary>
    public static string StepText(AutoStep step, AutoSetup s, Func<Guid?, string> preset) => step.Action switch
    {
        Notify => Loc.T("warn me"),
        Wait => Loc.F("wait {0} min", step.Minutes ?? s?.WaitMinutes ?? 2),
        Preset => Loc.F("use the preset {0}", preset?.Invoke(step.Preset ?? s?.Preset) ?? Loc.T("(none picked)")),
        Idle => (step.Games?.Count ?? s?.Games.Count ?? 0) is var n && n == 0 ? Loc.T("start Idle (no games picked)")
            : n == 1 ? Loc.T("start idling 1 game") : Loc.F("start idling {0} games", n),
        IdleStop => Loc.T("stop Idle"),
        ChangeIp => Loc.T("change IP"),
        ChangeIpRejoin => Loc.T("change IP & rejoin"),
        NextAccount => Loc.T("switch to the next account"),
        _ => step.Action,
    };

    /// <summary>The Idle condition's line: "1 game picked", "3 games picked".</summary>
    public static string GamesPicked(int n) => n == 1 ? Loc.T("1 game picked") : Loc.F("{0} games picked", n);

    /// <summary>The Idle step's line before it runs: "start Idle on 1 game".</summary>
    public static string IdleOn(int n) => n == 1 ? Loc.T("start Idle on 1 game") : Loc.F("start Idle on {0} games", n);

    /// <summary>The Idle step's line after it ran: how many games Idle runs now.</summary>
    public static string IdleRunning(int n) => n == 1 ? Loc.T("Started Idle (1 game running)") : Loc.F("Started Idle ({0} games running)", n);
}
