namespace SRT.Core;

// Automations, first part: what happens (a trigger), what must be true (conditions), what the app does (steps), and the record of
// why each one ran or didn't. The engine (AutoEngine.cs) is plain code with no window, so the tests run it with a fake world; the
// window (Views/MainWindow.Automation.cs) raises the events where they already happen and runs each step with the same method its
// button uses. Nothing here lowers protection without a yes on screen: see AutoLevel.

/// <summary>
/// What starts an automation. Each one is raised where the app already sees it happen (one line at each place). PlayerJoined and
/// FewPlayers come from the server you are on, asked every 30 s (its name list and its player count, A2S) while CS2 is on a community
/// server of your Servers list: never on Valve's servers.
/// </summary>
/// MapLoaded: CS2's console says the map of the community server you are on (when you join and at each change). FollowedSeen: a player
/// you follow shows up on another server of your list (the Follow the Servers page already has).
/// ConnectionLost: CS2's console says the community server you were on stopped answering (a timeout, the connection lost), never a
/// kick or a ban, nor while the app itself changes the IP or the phone reconnects. ServerLag: the server you are on, asked through the
/// phone every 5 s, answers slowly or not at all (its ping and the answers lost, not the phone's own ping). SlotOpened: a server you
/// watch goes from full to having a free slot (each one asked every 15 s, as Wait for a slot does).
public enum AutoTrigger { Cs2Opened, Cs2Closed, MatchStarted, MatchEnded, Kicked, LinkSample, PlayerJoined, FewPlayers, MapLoaded, FollowedSeen, ConnectionLost, ServerLag, SlotOpened }

/// <summary>
/// A player you flagged, seen on a server: the flag's name and its label ("Staff", "Friend", yours). <paramref name="ById"/>: their
/// public Steam profile says they are on it (their SteamID, not only a name anyone can pick).
/// </summary>
public sealed record SeenPlayer(string Name, string Label, bool ById = false);

/// <summary>"A server kicks me": only a kick for being AFK, or only a server that turns you away as full (null: bans, VPN blocks, and plain kicks with AnyKick).</summary>
public enum KickOnly { Afk, Full }

/// <summary>How CS2 closed: by itself with no error, with an error (a crash), closed by the app (an account switch), or Windows didn't say
/// (<see cref="Unknown"/>: not taken for a crash, so nothing opens CS2 again over a close that may have been yours).</summary>
public enum Cs2Exit { Normal, Crash, ByApp, Unknown }

/// <summary>
/// What a step can do to you. Notify: only tells. Undoable: changes something you can put back (a region preset, Idle).
/// MovesServer: takes you off the server you are on (another server of your chain, closing CS2, joining again): yes once, when you
/// turn the automation on; it runs in the middle of a game (that is what it is for), but never on Valve's servers.
/// CutsConnection: changes the IP or the account (yes once, when you turn the automation on; never in the middle of a match).
/// LowersProtection: lets traffic out that protection kept in (turning it off, allowing every region): asks on screen every time,
/// and never runs while the window is hidden.
/// </summary>
public enum AutoLevel { Notify, Undoable, MovesServer, CutsConnection, LowersProtection }

/// <summary>Something that happened. <see cref="CausedBy"/>: the automation whose run made it (null: you or the world).</summary>
public sealed record AutoEvent(AutoTrigger Trigger, DateTime At)
{
    public KickKind Kick { get; init; }
    public string Server { get; init; }
    public int PingMs { get; init; }
    public Cs2Exit Exit { get; init; }
    public string CausedBy { get; init; }
    /// <summary>Its place in the order of what happened: a step that joins a server later isn't run if you said otherwise after it (<see cref="JoinIntents"/>).</summary>
    public long Asked { get; init; } = JoinIntents.Next();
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

    // ---- The server you are on (PlayerJoined, FewPlayers): what it answered, never more

    /// <summary>The players you flagged that its name list has now (by name: anyone can pick the same name).</summary>
    public IReadOnlyList<SeenPlayer> Present { get; init; }
    /// <summary>Its players without the bots.</summary>
    public int Players { get; init; }
    /// <summary>A kick for being AFK: the engine's own idle code, or the server's reason saying AFK or idle.</summary>
    public bool Afk { get; init; }
    /// <summary>MapLoaded: the map CS2 loaded.</summary>
    public string Map { get; init; }
    /// <summary>The flagged players whose arrival started this run (set by the engine, after two answers in a row saw them).</summary>
    public IReadOnlyList<SeenPlayer> Who { get; init; }
    /// <summary>The source says only who came (a line in CS2's console), not who is still there: nobody counts as gone from it.</summary>
    public bool Partial { get; init; }
    /// <summary>ServerLag: the answers of the server lost in its time, in % (the ping is <see cref="PingMs"/>, -1 for one that didn't answer).</summary>
    public int LossPct { get; init; }
    /// <summary>SlotOpened: the free slots the server has now.</summary>
    public int Free { get; init; }
    /// <summary>
    /// Test only: why the app wouldn't see this event now (the server you are on isn't asked: not in your list, Servers off, a Valve
    /// server, a console that doesn't say the server), in the app's language. Then the real one never fires, and Test says so.
    /// </summary>
    public string Unread { get; init; }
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
    /// <summary>"A player you flagged joins": the flags' labels that count (empty: any flag).</summary>
    public List<string> Labels { get; set; }
    /// <summary>"Your server has fewer than N players" (bots don't count).</summary>
    public int FewUnder { get; set; } = 4;
    /// <summary>"A server kicks me": only for being AFK, or only full (null: as <see cref="AnyKick"/> says).</summary>
    public KickOnly? Only { get; set; }
    /// <summary>"Your server lags": also when this % of its answers or more is lost in the time (null: only its ping counts).</summary>
    public int? LossPct { get; set; }
    /// <summary>"A server you watch has a free slot": the servers ("IP:port", from your Servers list) it watches.</summary>
    public List<string> Servers { get; set; }
    /// <summary>
    /// A server automation: how often the server you are on is asked, in seconds (null: as before, 5 s for a flagged player and a lag,
    /// 30 s for few players, or what a data update sets).
    /// </summary>
    public int? AskSeconds { get; set; }

    public const int MaxWatch = 6, MinLoss = 5, MaxLoss = 50, MinAsk = 1, MaxAsk = 60;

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
        FewUnder = Math.Clamp(FewUnder, 1, 63);
        Labels = CleanLabels(Labels);
        if (LossPct is { } loss) LossPct = Math.Clamp(loss, MinLoss, MaxLoss);
        if (AskSeconds is { } ask) AskSeconds = Math.Clamp(ask, MinAsk, MaxAsk);
        // only plain addresses, as a chain: the watch asks nothing but a server written as IP:port
        Servers = Servers?.Select(ServerAddress.Key).Where(k => k != null).Distinct().Take(MaxWatch).ToList();
        Name = string.IsNullOrWhiteSpace(Name) ? null : new string(PlainText.Strip(new string(Name.Where(c => !char.IsControl(c)).ToArray())).Trim().Take(MaxName).ToArray()).Trim();
        if (Id != null && (Id.Length > 40 || !Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) Id = null;
        if (Trigger is { } t && !Enum.IsDefined(t)) Trigger = null;
        if (Closes is { } k && !Enum.IsDefined(k)) Closes = null;
        if (Only is { } o && !Enum.IsDefined(o)) Only = null;
        // an action or a condition this version doesn't know is left out (never run as something else)
        Steps = Steps?.Where(s => s?.Action != null && AutoCatalog.Actions.ContainsKey(s.Action)).Take(MaxSteps).Select(s => s.Clamp()).ToList();
        Conditions = Conditions?.Where(AutoCatalog.KnownCondition).Distinct().Take(MaxConditions).ToList();
        if (PerHour is { } h) PerHour = Math.Clamp(h, 1, 20);
        return this;
    }

    public const int MaxLabels = 10, MaxLabel = 40;

    /// <summary>Labels as saved: trimmed, no control characters, at most 40 characters and 10 of them, each once (case ignored). Null: none.</summary>
    public static List<string> CleanLabels(IEnumerable<string> labels)
    {
        var o = (labels ?? []).Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => new string(PlainText.Strip(new string(l.Where(c => !char.IsControl(c)).ToArray())).Trim().Take(MaxLabel).ToArray()).Trim()).Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxLabels).ToList();
        return o.Count == 0 ? null : o;
    }

    /// <summary>A flag with this label counts for the automation (no labels: every flag does).</summary>
    public bool LabelCounts(string label) => Labels is not { Count: > 0 } || Labels.Any(l => string.Equals(l, label?.Trim(), StringComparison.OrdinalIgnoreCase));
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
    /// <summary>Next server of the chain: the servers ("IP:port", from your Servers list) in the order they are tried.</summary>
    public List<string> Chain { get; set; }
    /// <summary>Next server of the chain: at least this many players (bots don't count) and this many free slots.</summary>
    public int? MinPlayers { get; set; }
    public int? MinSlots { get; set; }
    /// <summary>Next server of the chain: the one with the most players first (off: the chain's order).</summary>
    public bool Fullest { get; set; }
    /// <summary>Next server of the chain: only a server on one of these maps (as CS2 writes them; null: any map).</summary>
    public List<string> Maps { get; set; }

    public const int MaxChain = 12;

    public AutoStepSetup Clamp()
    {
        // Wait until they leave waits longer than a plain Wait (up to 2 h, asking the server once a minute)
        if (Minutes is { } m) Minutes = Action switch
        {
            AutoCatalog.WaitGone => Math.Clamp(m, 5, 120),
            AutoCatalog.WaitSlot => Math.Clamp(m, 5, 60),
            _ => Math.Clamp(m, 1, 30),
        };
        Games = Games?.Where(g => g != 0).Distinct().Take(32).ToList();
        // only plain addresses: a chain never sends the game anywhere but a server written as IP:port
        Chain = Chain?.Select(ServerAddress.Key).Where(k => k != null).Distinct().Take(MaxChain).ToList();
        if (MinPlayers is { } p) MinPlayers = Math.Clamp(p, 0, 63);
        if (MinSlots is { } f) MinSlots = Math.Clamp(f, 1, 10);
        Maps = AutoCatalog.CleanMaps(Maps);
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
    public IReadOnlyList<string> Chain { get; init; }
    public int MinPlayers { get; init; }
    public int MinSlots { get; init; } = 1;
    public bool Fullest { get; init; }
    /// <summary>Next server of the chain: only one on these maps (null: any).</summary>
    public IReadOnlyList<string> Maps { get; init; }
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
    /// <summary>Only a kick for being AFK, or only a full server (null: bans and VPN blocks, and plain kicks with <see cref="AnyKick"/>).</summary>
    public KickOnly? Only { get; init; }
}

/// <summary>The actions an automation can take and the templates of the first part. Nothing that can't be put right is in it.</summary>
public static class AutoCatalog
{
    public const string Notify = "notify", Preset = "preset", Idle = "idle", Wait = "wait", ChangeIpRejoin = "change-ip-rejoin",
        IdleStop = "idle-stop", ChangeIp = "change-ip", NextAccount = "next-account";

    /// <summary>
    /// The server steps. NextServer: the first server of your chain that fits (or else the next step). CloseCs2: leaves the server by
    /// closing CS2, the one way out the game gives an app. WaitGone: asks the server you left once a minute until the flagged players are
    /// gone. Rejoin: joins the server the event is about (the one you left, the one that kicked you, the one a player you follow is on;
    /// else the last one). WaitSlot: asks that server every 15 s and joins it as soon as it has a free slot (or else the next steps).
    /// </summary>
    public const string NextServer = "next-server", CloseCs2 = "close-cs2", WaitGone = "wait-gone", Rejoin = "rejoin", WaitSlot = "wait-slot";

    /// <summary>Each action and its level. Sign out, removing accounts or the app, keys and tokens are not actions at all.</summary>
    public static readonly IReadOnlyDictionary<string, AutoLevel> Actions = new Dictionary<string, AutoLevel>
    {
        [Notify] = AutoLevel.Notify,
        [Wait] = AutoLevel.Notify,
        [WaitGone] = AutoLevel.Notify,
        [Preset] = AutoLevel.Undoable,
        [Idle] = AutoLevel.Undoable,
        [IdleStop] = AutoLevel.Undoable,
        [NextServer] = AutoLevel.MovesServer,
        [CloseCs2] = AutoLevel.MovesServer,
        [Rejoin] = AutoLevel.MovesServer,
        [WaitSlot] = AutoLevel.MovesServer,
        [ChangeIp] = AutoLevel.CutsConnection,
        [ChangeIpRejoin] = AutoLevel.CutsConnection,
        [NextAccount] = AutoLevel.CutsConnection,
    };

    /// <summary>A step that takes you off the server you are on: it counts in the server budget all automations share.</summary>
    public static bool MovesServer(string action) => action is NextServer or CloseCs2 or Rejoin or WaitSlot;

    /// <summary>A step that only waits: the next automation of the same event can start meanwhile.</summary>
    public static bool Waits(string action) => action is Wait or WaitGone or WaitSlot;

    /// <summary>A step whose "nothing to do" lets the next steps run (the "or else"): no server of the chain fits, no slot opened.</summary>
    public static bool HasElse(string action) => action is NextServer or WaitSlot;

    /// <summary>The triggers read from the server you are on (asked every 30 s, or 5 s for a flagged player or its lag).</summary>
    public static bool FromServer(AutoTrigger t) => t is AutoTrigger.PlayerJoined or AutoTrigger.FewPlayers or AutoTrigger.ServerLag;

    /// <summary>
    /// The server you were on when it happened. Null when it doesn't say: nothing about a server, or about one you aren't on (a slot that
    /// opened, a player you follow somewhere else).
    /// </summary>
    public static string YourServer(AutoEvent e) => e.Trigger is AutoTrigger.SlotOpened or AutoTrigger.FollowedSeen ? null : e.Server;

    public static bool ChangesIp(string action) => action is ChangeIpRejoin or ChangeIp or NextAccount;

    /// <summary>Changes the IP, the account or the firewall (a region preset writes the firewall rule): never on an unverified event alone.</summary>
    public static bool TouchesNetwork(string action) => ChangesIp(action) || action == Preset;

    /// <summary>
    /// Started by something any program on the PC can write (a kick read from CS2's console.log, a match end only CS2's match info
    /// said) with a step that touches the network: the engine asks on screen first, so with the window minimized or in the
    /// notification area that step doesn't run (AutoEngine.Execute). The row, the editor and "Turn on …?" say so with <see cref="HiddenNote"/>.
    /// </summary>
    public static bool NeedsWindow(AutoTemplate t) => t?.Trigger is AutoTrigger.Kicked or AutoTrigger.MatchEnded
        && t.Steps.Any(x => TouchesNetwork(x.Action) || x.Level >= AutoLevel.CutsConnection);

    public static string HiddenNote => Loc.T("If the app is minimized or in the notification area, it doesn't run: it needs your yes on screen.");

    // conditions
    public const string Cs2Open = "cs2-open", Cs2Closed = "cs2-closed", ServerInList = "server-in-list", IdleReady = "idle-ready";
    /// <summary>The conditions with a value after the colon: time of day ("time:2000-0200"), days ("days:0,6", Sunday 0), the account logged in.</summary>
    public const string TimeOf = "time:", DaysOf = "days:", AccountOf = "account:";

    public static bool KnownCondition(string c) => c is Cs2Open or Cs2Closed or ServerInList or IdleReady
        || c != null && (c.StartsWith(TimeOf, StringComparison.Ordinal) && TimeRange(c) != null
            || c.StartsWith(DaysOf, StringComparison.Ordinal) && Days(c) is { Count: > 0 }
            || c.StartsWith(AccountOf, StringComparison.Ordinal) && c.Length > AccountOf.Length && c.Length <= AccountOf.Length + 64
            || ServerCond(c) != null);

    // ---- The server's conditions: read from its last answer (A2S) and CS2's console, never by asking it again

    /// <summary>
    /// "players-min:4", "players-max:10", "slots-min:2", "map-is:de_mirage,de_inferno", "map-not:…", "flag-on:Staff|Admin",
    /// "flag-off:Staff" (no labels after the colon: any flag).
    /// </summary>
    public const string PlayersMin = "players-min:", PlayersMax = "players-max:", SlotsMin = "slots-min:", MapIs = "map-is:", MapNot = "map-not:",
        FlagOn = "flag-on:", FlagOff = "flag-off:";

    static readonly string[] ServerConds = [PlayersMin, PlayersMax, SlotsMin, MapIs, MapNot, FlagOn, FlagOff];

    /// <summary>A server condition read: its kind (one of the constants), its number, its maps or its labels. Null: not one, or it doesn't read.</summary>
    public sealed record ServerCondition(string Kind, int Number, IReadOnlyList<string> Maps, IReadOnlyList<string> Labels);

    public const int MaxMaps = 10;

    /// <summary>Maps as a step keeps them (Next server's Only on maps): as a condition holds them, each once, at most 10. Null: none (any map).</summary>
    public static List<string> CleanMaps(IEnumerable<string> maps)
    {
        var o = (maps ?? []).Select(m => m?.Trim().ToLowerInvariant()).Where(MapName).Distinct().Take(MaxMaps).ToList();
        return o.Count == 0 ? null : o;
    }

    /// <summary>A map as a condition holds it: lowercase letters, digits, _ and -, and * for any letters ("surf_*").</summary>
    public static bool MapName(string m) => m is { Length: >= 2 and <= 40 } && m.All(ch => char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch is '_' or '-' or '*')
        && m.Any(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// The map's own name, as a condition compares it: a Workshop map ("workshop/3070244931/surf_mesa", with or without ".vpk") is
    /// its last part, "surf_mesa"; lowercase. Null for nothing.
    /// </summary>
    public static string MapBase(string map)
    {
        if (string.IsNullOrWhiteSpace(map)) return null;
        var m = map.Trim().Replace('\\', '/').ToLowerInvariant();
        m = m[(m.LastIndexOf('/') + 1)..];
        return m.EndsWith(".vpk", StringComparison.Ordinal) ? m[..^4] : m;
    }

    /// <summary>Whether a map CS2 said is one a condition names: the same name, or with * standing for any letters ("de_*" takes de_mirage).</summary>
    public static bool MapMatches(string pattern, string map)
    {
        var b = MapBase(map);
        if (string.IsNullOrEmpty(pattern) || b == null) return false;
        if (!pattern.Contains('*')) return pattern == b;
        return System.Text.RegularExpressions.Regex.IsMatch(b, "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }

    public static ServerCondition ServerCond(string c)
    {
        var kind = ServerConds.FirstOrDefault(k => c?.StartsWith(k, StringComparison.Ordinal) == true);
        if (kind == null) return null;
        var v = c[kind.Length..];
        if (kind is PlayersMin or PlayersMax or SlotsMin)
            return int.TryParse(v, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 63
                && (kind != SlotsMin || n >= 1) ? new(kind, n, null, null) : null;
        if (kind is MapIs or MapNot)
        {
            var maps = v.Split(',').Select(m => m.Trim().ToLowerInvariant()).ToList();
            return maps.Count is >= 1 and <= MaxMaps && maps.All(MapName) ? new(kind, 0, maps.Distinct().ToList(), null) : null;
        }
        var labels = v.Length == 0 ? [] : v.Split('|').ToList();
        var clean = AutoSetup.CleanLabels(labels) ?? [];
        return clean.Count == labels.Count ? new(kind, 0, null, clean) : null;
    }

    public static string PlayersCond(string kind, int n) => kind + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string MapsCond(string kind, IEnumerable<string> maps) => kind + string.Join(",", maps.Select(MapBase).Where(MapName).Distinct().Take(MaxMaps));
    public static string FlagCond(string kind, IEnumerable<string> labels) => kind + string.Join("|", AutoSetup.CleanLabels(labels) ?? []);

    /// <summary>
    /// A server as the conditions read it: its last answer (null players and slots: it hasn't answered, or not lately), its map
    /// (CS2's console), and the flagged players its name list (or their Steam profiles) has.
    /// </summary>
    public sealed record ServerNow(string Title, int? Players, int? Free, string Map, IReadOnlyList<SeenPlayer> Flagged);

    /// <summary>A server condition, true or false with what was read; null for the others.</summary>
    public static (bool Ok, string Text)? CheckServer(string c, ServerNow s)
    {
        if (ServerCond(c) is not { } k) return null;
        var title = s?.Title ?? Loc.T("the server");
        switch (k.Kind)
        {
            case PlayersMin or PlayersMax:
                if (s?.Players is not int p) return (false, Loc.F("{0} hasn't answered lately", title));
                var ok = k.Kind == PlayersMin ? p >= k.Number : p <= k.Number;
                return (ok, Loc.F("{0} has {1} players", title, p));
            case SlotsMin:
                if (s?.Free is not int f) return (false, Loc.F("{0} hasn't answered lately", title));
                return (f >= k.Number, f == 1 ? Loc.F("{0} has 1 free slot", title) : Loc.F("{0} has {1} free slots", title, f));
            case MapIs or MapNot:
                if (string.IsNullOrEmpty(s?.Map)) return (false, Loc.F("the map on {0} isn't known yet", title));
                var on = k.Maps.Any(m => MapMatches(m, s.Map));
                return (k.Kind == MapIs ? on : !on, Loc.F("{0} is on {1}", title, s.Map));
            default:
            {
                var here = (s?.Flagged ?? []).Where(x => k.Labels.Count == 0 || k.Labels.Any(l => string.Equals(l, x.Label?.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
                if (s?.Flagged == null) return (false, Loc.F("{0} doesn't share its players now", title));
                return (k.Kind == FlagOn ? here.Count > 0 : here.Count == 0,
                    here.Count == 0 ? Loc.F("no player you flagged is on {0}", title) : Loc.F("{0} is on {1}", AutoEngine.Who(here), title));
            }
        }
    }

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
            {
                Preset = x.Preset, Minutes = x.Minutes, Games = x.Games,
                Chain = x.Chain, MinPlayers = x.MinPlayers ?? 0, MinSlots = x.MinSlots ?? 1, Fullest = x.Fullest, Maps = x.Maps,
            }).ToArray();
        if (steps.Length == 0) return null;
        var sameTrigger = t != null && t.Trigger == trigger;
        return new AutoTemplate(s.Key, s.Name ?? t?.Name ?? Loc.Key("My automation"), trigger,
            s.Conditions?.Where(KnownCondition).ToArray() ?? (sameTrigger ? t.Conditions : []), steps,
            t?.MinGap ?? TimeSpan.FromMinutes(1), s.PerHour ?? t?.MaxPerHour ?? 6)
        {
            AnyKick = s.AnyKick,
            Only = trigger == AutoTrigger.Kicked ? s.Only : null,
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
        new("idle", Loc.Key("CS2 closes: start Idle"), AutoTrigger.Cs2Closed, [IdleReady],
            [new(Wait, AutoLevel.Notify), new(Idle, AutoLevel.Undoable, Recheck: Cs2Closed)], TimeSpan.FromMinutes(1), 10) { Closes = CloseKind.Normal },
    ];

    /// <summary>
    /// More to start from in New automation (not in the list until you save one): pieces of the catalog put together as you would.
    /// None changes the IP; the preset one asks which preset.
    /// </summary>
    public static readonly AutoSetup[] Ideas =
    [
        new() { Name = Loc.Key("Evenings: regions near me"), Trigger = AutoTrigger.Cs2Opened, Conditions = [TimeCondition(20 * 60, 2 * 60)], Steps = [new() { Action = Preset }] },
        new() { Name = Loc.Key("CS2 crashes: warn me"), Trigger = AutoTrigger.Cs2Closed, Closes = CloseKind.Crash, Conditions = [], Steps = [new() { Action = Notify }] },
        // The way out is yours to pick: the chain alone, or closing CS2 alone (take the other steps out). Off until you save it.
        new()
        {
            Name = Loc.Key("Staff joins: next in my chain"), Trigger = AutoTrigger.PlayerJoined, Labels = ["Staff"], Conditions = [],
            Steps = [new() { Action = NextServer, Chain = [], MinPlayers = 2, MinSlots = 1 }, new() { Action = CloseCs2 }, new() { Action = WaitGone, Minutes = 30 }, new() { Action = Rejoin }],
        },
        new()
        {
            Name = Loc.Key("My server empties: go to a fuller one"), Trigger = AutoTrigger.FewPlayers, FewUnder = 4, ForSeconds = 120, Conditions = [],
            Steps = [new() { Action = NextServer, Chain = [], MinPlayers = 6, MinSlots = 1, Fullest = true }],
        },
        new()
        {
            Name = Loc.Key("Kicked for being AFK: join again"), Trigger = AutoTrigger.Kicked, Only = KickOnly.Afk, Conditions = [], PerHour = 3,
            Steps = [new() { Action = Wait, Minutes = 1 }, new() { Action = Rejoin }],
        },
        new()
        {
            Name = Loc.Key("Player I follow on my servers: go there"), Trigger = AutoTrigger.FollowedSeen, Conditions = [],
            Steps = [new() { Action = WaitSlot, Minutes = 5 }],
        },
        new()
        {
            Name = Loc.Key("Server full: wait, or next in my chain"), Trigger = AutoTrigger.Kicked, Only = KickOnly.Full, Conditions = [],
            Steps = [new() { Action = WaitSlot, Minutes = 5 }, new() { Action = NextServer, Chain = [], MinPlayers = 2, MinSlots = 1 }],
        },
        new()
        {
            Name = Loc.Key("Map I don't play: next in my chain"), Trigger = AutoTrigger.MapLoaded, Conditions = [MapsCond(MapNot, ["de_mirage"])],
            Steps = [new() { Action = NextServer, Chain = [], MinPlayers = 2, MinSlots = 1 }],
        },
        // What players asked for most that the steps already do: back in after a crash, straight to a full server, a friend online
        new()
        {
            Name = Loc.Key("CS2 crashes: join my last server again"), Trigger = AutoTrigger.Cs2Closed, Closes = CloseKind.Crash, Conditions = [], PerHour = 3,
            Steps = [new() { Action = Wait, Minutes = 1 }, new() { Action = Rejoin }],
        },
        new()
        {
            Name = Loc.Key("CS2 opens: join the fullest in my chain"), Trigger = AutoTrigger.Cs2Opened, Conditions = [], PerHour = 3,
            Steps = [new() { Action = NextServer, Chain = [], MinPlayers = 4, MinSlots = 1, Fullest = true }],
        },
        new()
        {
            Name = Loc.Key("Player I follow on my servers: warn me"), Trigger = AutoTrigger.FollowedSeen, Conditions = [],
            Steps = [new() { Action = Notify }],
        },
        // 1.2.1: the connection to the server, its lag and a full server that opens a slot
        new()
        {
            Name = Loc.Key("Lost the connection: join my server again"), Trigger = AutoTrigger.ConnectionLost, Conditions = [], PerHour = 3,
            Steps = [new() { Action = Wait, Minutes = 1 }, new() { Action = Rejoin }],
        },
        new()
        {
            Name = Loc.Key("My server lags: warn me"), Trigger = AutoTrigger.ServerLag, PingMs = 100, LossPct = 10, ForSeconds = 60, Conditions = [],
            Steps = [new() { Action = Notify }],
        },
        new()
        {
            Name = Loc.Key("A full server I watch has a slot: join it"), Trigger = AutoTrigger.SlotOpened, Servers = [], Conditions = [], PerHour = 3,
            Steps = [new() { Action = Rejoin }],
        },
    ];

    public static AutoTemplate Find(string id) => Templates.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// Whether this event is the automation's: a ban or a VPN block (a plain kick too with <see cref="AutoTemplate.AnyKick"/>, never a
    /// full server); CS2 closed the way it says, never by the app's own account switch.
    /// </summary>
    public static bool Matches(AutoTemplate t, AutoEvent e) => t.Trigger == e.Trigger && e.Trigger switch
    {
        AutoTrigger.Kicked => t.Only switch
        {
            KickOnly.Afk => e.Kick == KickKind.Kick && e.Afk,
            KickOnly.Full => e.Kick == KickKind.Full,
            _ => e.Kick is KickKind.Ban or KickKind.Vpn || t.AnyKick && e.Kick == KickKind.Kick,
        },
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
            // after the next server of the chain, the rest runs only when no server fits: "or else"
            if (i > 0) o.Add((", " + (HasElse(t.Steps[i - 1].Action) ? Loc.T("or else") : Loc.T("then")) + " ", false));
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
        AutoTrigger.Kicked => t.Only switch
        {
            KickOnly.Afk => Loc.T("a server kicks you for being AFK"),
            KickOnly.Full => Loc.T("a server turns you away as full"),
            _ => t.AnyKick ? Loc.T("you're kicked, banned or blocked as a VPN") : Loc.T("you're banned or blocked as a VPN"),
        },
        AutoTrigger.MapLoaded => Loc.T("a map loads on your server"),
        AutoTrigger.FollowedSeen => s?.Labels is { Count: > 0 } fl ? Loc.F("a player you follow, flagged {0}, shows up on another server of your list", string.Join(" / ", fl))
            : Loc.T("a player you follow shows up on another server of your list"),
        // "or more", as the engine counts it (a sample at the limit counts), and as the warning says it
        AutoTrigger.LinkSample => Loc.F("the phone's ping stays at {0} ms or more for {1}", s?.PingMs ?? 80, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        AutoTrigger.PlayerJoined => s?.Labels is { Count: > 0 } l ? Loc.F("a player you flagged {0} joins your server", string.Join(" / ", l))
            : Loc.T("a player you flagged joins your server"),
        AutoTrigger.FewPlayers => Loc.F("your server has fewer than {0} players for {1}", s?.FewUnder ?? 4, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        AutoTrigger.ConnectionLost => Loc.T("the connection to your server is lost"),
        AutoTrigger.ServerLag => s?.LossPct is { } loss
            ? Loc.F("your server's ping stays at {0} ms or more, or it loses {1}% of its answers, for {2}", s.PingMs, loss, Fmt.Left(TimeSpan.FromSeconds(s.ForSeconds)))
            : Loc.F("your server's ping stays at {0} ms or more for {1}", s?.PingMs ?? 80, Fmt.Left(TimeSpan.FromSeconds(s?.ForSeconds ?? 60))),
        AutoTrigger.SlotOpened => (s?.Servers?.Count ?? 0) switch
        {
            0 => Loc.T("a full server you watch has a free slot (no servers picked)"),
            1 => Loc.T("a full server you watch has a free slot (1 server)"),
            var n => Loc.F("a full server you watch has a free slot ({0} servers)", n),
        },
        _ => t.Trigger.ToString(),
    };

    /// <summary>A condition in words ("CS2 is open", "from 20:00 to 02:00", "on Fri, Sat, Sun"); null: one this version doesn't know.</summary>
    /// <summary>A server condition in words ("the server has at least 4 players", "the map is de_mirage or de_inferno"); null for the others.</summary>
    public static string ServerCondText(string c)
    {
        if (ServerCond(c) is not { } k) return null;
        string Labels(IReadOnlyList<string> l) => l.Count == 0 ? Loc.T("a player you flagged") : Loc.F("a player you flagged {0}", string.Join(" / ", l));
        return k.Kind switch
        {
            PlayersMin => Loc.F("the server has at least {0} players", k.Number),
            PlayersMax => Loc.F("the server has at most {0} players", k.Number),
            SlotsMin => k.Number == 1 ? Loc.T("the server has a free slot") : Loc.F("the server has at least {0} free slots", k.Number),
            MapIs => Loc.F("the map is {0}", string.Join(" / ", k.Maps)),
            MapNot => Loc.F("the map isn't {0}", string.Join(" / ", k.Maps)),
            FlagOn => Loc.F("{0} is on the server", Labels(k.Labels)),
            _ => Loc.F("no {0} is on the server", k.Labels.Count == 0 ? Loc.T("player you flagged") : Loc.F("player you flagged {0}", string.Join(" / ", k.Labels))),
        };
    }

    public static string CondText(string c, Func<string, string> account = null)
    {
        if (TimeRange(c) is { } r) return r.From == r.To ? Loc.T("at any time") : Loc.F("from {0} to {1}", Hm(r.From), Hm(r.To));
        if (Days(c) is { } d) return d.Count == 7 ? Loc.T("every day") : Loc.F("on {0}", string.Join(", ", d.OrderBy(x => ((int)x + 6) % 7).Select(x => Loc.Culture.DateTimeFormat.GetAbbreviatedDayName(x))));
        if (c?.StartsWith(AccountOf, StringComparison.Ordinal) == true) return Loc.F("Steam is on {0}", account?.Invoke(c[AccountOf.Length..]) ?? Loc.T("an account that isn't saved any more"));
        if (ServerCondText(c) is { } server) return server;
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
        if (ServerCondText(c) is { } server) return Loc.F("if {0}", server);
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
        NextServer => ChainText(step),
        CloseCs2 => Loc.T("close CS2"),
        WaitGone => Loc.F("wait up to {0} min for them to leave", step.Minutes ?? 30),
        Rejoin => Loc.T("join that server"),
        WaitSlot => Loc.F("wait up to {0} min for a free slot there and join", step.Minutes ?? 10),
        _ => step.Action,
    };

    /// <summary>"go to the next server of your chain (4 servers, at least 6 players, 1 free slot)".</summary>
    public static string ChainText(AutoStep step)
    {
        var n = step.Chain?.Count ?? 0;
        if (n == 0) return Loc.T("go to the next server of your chain (no servers picked)");
        var servers = n == 1 ? Loc.T("1 server") : Loc.F("{0} servers", n);
        var players = step.MinPlayers <= 0 ? null : step.MinPlayers == 1 ? Loc.T("at least 1 player") : Loc.F("at least {0} players", step.MinPlayers);
        var slots = step.MinSlots <= 1 ? Loc.T("1 free slot") : Loc.F("{0} free slots", step.MinSlots);
        var maps = step.Maps is { Count: > 0 } m ? Loc.F("map {0}", string.Join(" / ", m)) : null;
        var parts = string.Join(", ", new[] { servers, players, slots, maps, step.Fullest ? Loc.T("fullest first") : null }.Where(x => x != null));
        return Loc.F("go to the next server of your chain ({0})", parts);
    }

    /// <summary>The Idle condition's line: "1 game picked", "3 games picked".</summary>
    public static string GamesPicked(int n) => n == 1 ? Loc.T("1 game picked") : Loc.F("{0} games picked", n);

    /// <summary>The Idle step's line before it runs: "start Idle on 1 game".</summary>
    public static string IdleOn(int n) => n == 1 ? Loc.T("start Idle on 1 game") : Loc.F("start Idle on {0} games", n);

    /// <summary>The Idle step's line after it ran: how many games Idle runs now.</summary>
    public static string IdleRunning(int n) => n == 1 ? Loc.T("Started Idle (1 game running)") : Loc.F("Started Idle ({0} games running)", n);
}
