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
    public int PingMs { get; set; } = 80;
    public int ForSeconds { get; set; } = 60;
    public Guid? Preset { get; set; }
    public List<uint> Games { get; set; } = new();
    public int WaitMinutes { get; set; } = 2;

    /// <summary>The fields within their limits (a settings.json written by hand can say anything).</summary>
    public AutoSetup Clamp()
    {
        PingMs = Math.Clamp(PingMs, 40, 400);
        ForSeconds = Math.Clamp(ForSeconds, 60, 600);
        WaitMinutes = Math.Clamp(WaitMinutes, 1, 30);
        Games = (Games ?? new()).Where(g => g != 0).Distinct().Take(32).ToList();
        return this;
    }
}

/// <summary>A step: an action of the catalog, its level, and the condition read again right before it runs (null: none).</summary>
public sealed record AutoStep(string Action, AutoLevel Level, string Recheck = null, bool AfterMatch = false);

/// <summary>A ready-made automation: its trigger, the conditions it reads, its steps and its limits.</summary>
public sealed record AutoTemplate(string Id, string Name, AutoTrigger Trigger, string[] Conditions, AutoStep[] Steps, TimeSpan MinGap, int MaxPerHour)
{
    /// <summary>The highest level of its steps: what the screen asks before it is on.</summary>
    public AutoLevel Level => Steps.Max(s => s.Level);
    /// <summary>A step changes the IP: it counts in the budget all automations share.</summary>
    public bool ChangesIp => Steps.Any(s => AutoCatalog.ChangesIp(s.Action));
}

/// <summary>The actions an automation can take and the templates of the first part. Nothing that can't be put right is in it.</summary>
public static class AutoCatalog
{
    public const string Notify = "notify", Preset = "preset", Idle = "idle", Wait = "wait", ChangeIpRejoin = "change-ip-rejoin";

    /// <summary>Each action and its level. Sign out, removing accounts or the app, keys and tokens are not actions at all.</summary>
    public static readonly IReadOnlyDictionary<string, AutoLevel> Actions = new Dictionary<string, AutoLevel>
    {
        [Notify] = AutoLevel.Notify,
        [Wait] = AutoLevel.Notify,
        [Preset] = AutoLevel.Undoable,
        [Idle] = AutoLevel.Undoable,
        [ChangeIpRejoin] = AutoLevel.CutsConnection,
    };

    public static bool ChangesIp(string action) => action == ChangeIpRejoin;

    /// <summary>Changes the IP, the account or the firewall (a region preset writes the firewall rule): never on an unverified event alone.</summary>
    public static bool TouchesNetwork(string action) => action is ChangeIpRejoin or Preset;

    // conditions
    public const string Cs2Open = "cs2-open", Cs2Closed = "cs2-closed", ServerInList = "server-in-list", IdleReady = "idle-ready";

    /// <summary>
    /// The three of the first part. None of them lowers protection: the ban one changes the IP and rejoins (protection stays as it
    /// is), the ping one warns and picks regions (a preset that would allow every region asks every time), the Idle one starts games.
    /// </summary>
    public static readonly AutoTemplate[] Templates =
    [
        new("ban", Loc.Key("Banned: Change IP & rejoin"), AutoTrigger.Kicked, [ServerInList],
            [new(ChangeIpRejoin, AutoLevel.CutsConnection)], TimeSpan.FromMinutes(2), 6),
        new("laggy", Loc.Key("High phone ping: warn and apply preset"), AutoTrigger.LinkSample, [Cs2Open],
            [new(Notify, AutoLevel.Notify), new(Preset, AutoLevel.Undoable, AfterMatch: true)], TimeSpan.FromMinutes(1), 3),
        new("idle", Loc.Key("Start Idle when CS2 closes"), AutoTrigger.Cs2Closed, [IdleReady],
            [new(Wait, AutoLevel.Notify), new(Idle, AutoLevel.Undoable, Recheck: Cs2Closed)], TimeSpan.FromMinutes(1), 10),
    ];

    public static AutoTemplate Find(string id) => Templates.FirstOrDefault(t => t.Id == id);

    /// <summary>Whether this event is the template's: a ban or a VPN block, not a kick; CS2 closed on its own with no error.</summary>
    public static bool Matches(AutoTemplate t, AutoEvent e) => t.Trigger == e.Trigger && t.Id switch
    {
        "ban" => e.Kick is KickKind.Ban or KickKind.Vpn,
        "idle" => e.Exit == Cs2Exit.Normal,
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

    /// <summary>The Idle condition's line: "1 game picked", "3 games picked".</summary>
    public static string GamesPicked(int n) => n == 1 ? Loc.T("1 game picked") : Loc.F("{0} games picked", n);

    /// <summary>The Idle step's line before it runs: "start Idle on 1 game".</summary>
    public static string IdleOn(int n) => n == 1 ? Loc.T("start Idle on 1 game") : Loc.F("start Idle on {0} games", n);

    /// <summary>The Idle step's line after it ran: how many games Idle runs now.</summary>
    public static string IdleRunning(int n) => n == 1 ? Loc.T("Started Idle (1 game running)") : Loc.F("Started Idle ({0} games running)", n);
}
