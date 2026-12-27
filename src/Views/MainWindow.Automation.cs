using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Automations (Core/Automation): the events raised where the app already sees them (one line at each place: CS2 opens in SyncNow,
// CS2 closes in OnCs2Exit, a match in OnMatch, a ban in OnKicked, a ping sample in WatchQuality), each step run by the same method
// its button uses (Change IP & rejoin, Apply of a region preset, Idle's Start), and the page: the Quick actions, your automations
// (three templates, off until you turn one on) and the app's own, each with why it last ran and Test without doing.
public partial class MainWindow
{
    readonly AutoTrace _autoTrace = new();
    AutoEngine _auto;

    AutoEngine Auto
    {
        get
        {
            if (_auto != null) return _auto;
            _auto = new AutoEngine(new AutoWorld(this), () => DateTime.Now, _autoTrace, () => DataLock.Trusted);
            _auto.Changed += SaveSettings;
            // a step started or ended: the row says what it is doing now
            _auto.Stepped += _ => { if (PageAutomations?.IsVisible == true) ShowAutomationsPage(); };
            _autoTrace.Added += OnAutoRun;
            return _auto;
        }
    }

    List<AutoSetup> AutoSetups => _s.Automations ??= new();

    AutoSetup AutoSetupOf(string template)
    {
        var s = AutoSetups.FirstOrDefault(x => x?.Template == template);
        if (s == null) { s = new AutoSetup { Template = template }; AutoSetups.Add(s); }
        return s.Clamp();
    }

    /// <summary>An event: the automations that are on and match it run (never in the demo, nor once the app is closing).</summary>
    void AutoRaise(AutoEvent e)
    {
        if (_demo || _restored || !AutoSetups.Any(s => s is { On: true })) return;
        if (AutoProjectOff()) return;   // turned off by the project: none of yours runs
        _ = AutoRaiseAsync(e);
    }

    bool _autoOffSaid;

    /// <summary>
    /// Automations turned off by the project (Core/RemoteConfig.cs, Core/DataUpdates.cs): none of yours runs, and the app's own reply
    /// does what it always did. Said once in the Log.
    /// </summary>
    bool AutoProjectOff()
    {
        if (ProjectSwitches.Off(ProjectSwitch.Automations) is not { } o) { _autoOffSaid = false; return false; }
        if (!_autoOffSaid) Log.Info($"Automations: turned off by the project ({RemoteConfig.TextFor(o.Reason, "en")}). The app's own replies still run.");
        _autoOffSaid = true;
        return true;
    }

    async Task AutoRaiseAsync(AutoEvent e)
    {
        try { await Auto.Raise(e, AutoSetups.Where(s => s != null).ToList()); }
        catch (Exception ex) { Log.Warn("Automation: " + ex.Message); }
    }

    /// <summary>How CS2 closed, as the Log says it: the app closed it (an account switch), no error (0), an error (a crash), or not known (Windows gave no code).</summary>
    public static Cs2Exit Cs2ExitOf(bool byApp, int? code) => byApp ? Cs2Exit.ByApp : code switch { null => Cs2Exit.Unknown, 0 => Cs2Exit.Normal, _ => Cs2Exit.Crash };

    /// <summary>A sample's ping for the laggy automation: no answer at all counts as over any limit.</summary>
    public static int AutoPing(LinkQuality q) => q.Sent > 0 && q.Lost >= q.Sent ? int.MaxValue : q.AvgMs;

    /// <summary>Whether one of your automations takes this ban now (then the app's own question isn't asked).</summary>
    bool AutoTakes(AutoEvent e) => !_demo && !AutoProjectOff() && AutoSetups.Any(s => s is { On: true }) && Auto.WouldTake(e, AutoSetups.Where(s => s != null).ToList());

    /// <summary>One of the app's own automations ran: it does what it always did, and the page says why.</summary>
    void AutoBuiltin(string id, string when, string did, bool ok = true)
    {
        if (_demo) return;
        _autoTrace.Builtin(id, BuiltinName(id), DateTime.Now, when, did, ok);
    }

    /// <summary>Each run: one Log line (English), a toast when one of yours did something or stopped, and the page if it is open.</summary>
    void OnAutoRun(AutoRun r)
    {
        if (!r.Builtin && !r.Test)
        {
            var line = $"Automation \"{r.Name}\": {Loc.En(r.When)}. {Loc.En(r.Result)}";
            if (r.End == RunEnd.Failed) Log.Warn(line + " " + string.Join(" ", r.Lines.Where(l => l.Ok == false).Select(l => Loc.En(l.Text))));
            else Log.Info(line);
            if (r.End == RunEnd.Done) Toast(Loc.F("Automation {0}: completed.", Loc.T(r.Name)), true);
            else if (r.End == RunEnd.Sent) Toast(Loc.F("Automation {0}: {1}", Loc.T(r.Name), r.Result), Tone.Info);
            else if (r.End == RunEnd.Failed)
                // what went wrong, not only that a step failed ("CS2 didn't move to …")
                Toast(Loc.F("Automation {0}: {1}", Loc.T(r.Name), r.Lines.LastOrDefault(l => l.Ok == false)?.Text ?? r.Result), Tone.Warn, Loc.T("Open"), () => { ShowPage("Automations"); return Task.CompletedTask; });
        }
        if (PageAutomations?.IsVisible == true) ShowAutomationsPage();
    }

    // ------------------------------------------------------------ The world as the engine sees it

    /// <summary>The window behind the engine: reads the app's state, and runs a step with the method its button uses.</summary>
    sealed class AutoWorld(MainWindow w) : IAutoWorld
    {
        public bool InMatch => InMatchNow(w._match.InMatch, Steam.Cs2Running, w._consoleServer != null, w._kicks.OnValve);
        public bool WindowShown => w.IsVisible && w.WindowState != WindowState.Minimized;
        public string Busy => w._command ?? (w.IpChanging ? Loc.T("Change IP") : w._switching || w._rejoining ? Loc.T("the account switch") : null);
        public Task Pause(TimeSpan t) => Task.Delay(t);
        public bool? Confirms(AutoEvent e) => MatchConfirmed(e.Trigger, Steam.Cs2Running, w._consoleServer != null);
        public bool JoinedSince(DateTime at) => w._joinedAt > at;
        public bool OnValve => Steam.Cs2Running && w._kicks.OnValve;
        // as an automation's question: it says how long it waits, and no other question closes it
        public Task<bool> AskOnScreen(string title, string text) => w.AskForAutomation(title, text);

        public (bool Ok, string Text) Check(string condition, AutoSetup s, AutoEvent e) => condition switch
        {
            AutoCatalog.Cs2Open => Steam.Cs2Running ? (true, Loc.T("CS2 is open")) : (false, Loc.T("CS2 isn't open")),
            AutoCatalog.Cs2Closed => Steam.Cs2Running ? (false, Loc.T("CS2 is open again")) : (true, Loc.T("CS2 is still closed")),
            AutoCatalog.ServerInList => w._servers.Any(x => x.Key == (e.Server ?? w._s.LastServer))
                ? (true, Loc.T("The server is in your list")) : (false, Loc.T("The server isn't in your list")),
            AutoCatalog.IdleReady => !w._s.PartSteamGames ? (false, Loc.T("Idle and Achievements are off in Settings > Modules"))
                : s.Games.Count == 0 ? (false, Loc.T("No games picked: Choose games in Idle"))
                : (true, AutoCatalog.GamesPicked(s.Games.Count)),
            _ when condition?.StartsWith(AutoCatalog.AccountOf, StringComparison.Ordinal) == true => w.AutoAccountCheck(condition[AutoCatalog.AccountOf.Length..]),
            // the server the event is about (yours, the one that kicked you, the one a player you follow is on): its last answer
            _ when AutoCatalog.CheckServer(condition, w.ServerNowOf(e.Server ?? w._consoleServer)) is { } server => server,
            _ => (false, condition),
        };

        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e)
        {
            // a step after a wait: the window may have closed meanwhile
            if (w._restored) return new(false, Loc.T("The app is closing."));
            if (w.ServerPlan(step, s, e) is { } server) return server;
            switch (step.Action)
            {
                case AutoCatalog.Notify:
                    return new(true, e.Trigger == AutoTrigger.LinkSample ? Loc.F("warn you: the phone's ping is {0} ms or more", s.PingMs) : Loc.T("warn you"));
                case AutoCatalog.Wait:
                    return new(true, Loc.F("wait {0} min", step.Minutes ?? s.WaitMinutes));
                case AutoCatalog.Preset:
                {
                    // after Undo system changes nothing comes back by itself until Turn on protection, as the preset of Apply when CS2 starts
                    if (StartPresetHeld(w._restored, w._s.SystemUndone)) return new(false, PresetHeldText(w._s.NoPhone));
                    var p = RegionPresets.OnStart(w._cs2Regions?.Settings.RegionPresets ?? w._s.RegionPresets, step.Preset ?? s.Preset);
                    if (p == null) return new(false, Loc.T("no preset picked"));
                    return new(true, Loc.F("apply the region preset {0}", p.Name), PresetLowers(p, w._cs2Regions?.Infos) ? AutoLevel.LowersProtection : null);
                }
                case AutoCatalog.Idle:
                    if (!w._s.PartSteamGames || w.Games == null) return new(false, Loc.T("Idle is off"));
                    if (!Steam.IsRunning) return new(false, Loc.T("Steam isn't running"));
                    if (StepGames(step, s).Count == 0) return new(false, Loc.T("No games picked: Choose games in Idle"));
                    return new(true, AutoCatalog.IdleOn(StepGames(step, s).Count));
                case AutoCatalog.IdleStop:
                    if (!w._s.PartSteamGames || w.Games == null) return new(false, Loc.T("Idle is off"));
                    return (w.Games.Sessions?.Count ?? 0) == 0 ? new(false, Loc.T("Idle isn't running a game")) : new(true, Loc.T("stop Idle"));
                case AutoCatalog.ChangeIp:
                {
                    var line = ChangeLine(w._s.NoPhone, w.ChangeIpReady);
                    if (line.Blocked) return new(false, line.Plain);
                    if (w.IphoneByHand) return new(false, Loc.T("an iPhone changes its IP by hand in the app"));
                    return new(true, Loc.T("new IP only"));
                }
                case AutoCatalog.ChangeIpRejoin:
                    return w.AutoRejoinPlan(e);
                case AutoCatalog.NextAccount:
                {
                    if (w.IphoneByHand && w.QuickChoice.Ip) return new(false, Loc.T("an iPhone changes its IP by hand in the app"));
                    var line = w._nextLine ?? NextLine(false, null, true, null, w._accounts.Count, false, false);
                    return line.Blocked ? new(false, line.Plain) : new(true, line.Plain);
                }
            }
            return new(false, step.Action);
        }

        static List<uint> StepGames(AutoStep step, AutoSetup s) => step.Games?.ToList() ?? s.Games;

        public async Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            var done = await RunStep(step, s, e);
            // the new IP or account went ahead and its rejoin didn't, because you closed CS2 or went to another game: not a failure (three in a row turn it off)
            return !done.Ok && !done.Stop && step.Action is (AutoCatalog.NextAccount or AutoCatalog.ChangeIpRejoin) && (w.SwitchOver() ?? w.AutoOver(e, null)) is { } over ? over : done;
        }

        async Task<AutoDone> RunStep(AutoStep step, AutoSetup s, AutoEvent e)
        {
            // a command this step starts waits for your question on screen instead of closing it (RunCommand)
            w._autoStep.Value = true;
            (w._autoRun ??= new()).Value = new(s, e);
            if (await w.ServerRun(step, s, e) is { } server) return server;
            if (step.Action is (AutoCatalog.NextAccount or AutoCatalog.ChangeIpRejoin) && w.AutoOver(e, null, left: false) is { } over) return over;
            w._notWanted = JoinOver.None;
            switch (step.Action)
            {
                case AutoCatalog.Notify:
                    var text = e.Trigger == AutoTrigger.LinkSample
                        ? Loc.F("The phone's connection is laggy: {0} ms or more for {1}.", s.PingMs, Fmt.Left(TimeSpan.FromSeconds(s.ForSeconds)))
                        : Loc.F("{0}: {1}.", Loc.T(AutoCatalog.Of(s)?.Name ?? s.Name ?? ""), AutoEngine.When(e, s));
                    w.Toast(text, Tone.Warn);
                    return new(true, Loc.T("Warned you"));
                case AutoCatalog.Wait:
                {
                    var min = step.Minutes ?? s.WaitMinutes;
                    await Task.Delay(TimeSpan.FromMinutes(min));
                    return new(true, Loc.F("Waited {0} min", min));
                }
                case AutoCatalog.IdleStop:
                {
                    if (w._games == null) return new(false, Loc.T("Idle is off"));
                    try { await w._games.StopIdle("Stopped by an automation."); }
                    catch (Exception ex) { return new(false, Loc.T("Couldn't stop the game: ") + Loc.T(SteamGames.OneLine(ex.Message))); }
                    finally { w.ShowIdle(); }
                    return new(true, Loc.T("Stopped Idle"));
                }
                case AutoCatalog.ChangeIp:
                    // As a command, as Next account: Cancel and the pill in the top bar, and a hotkey meanwhile says "still busy"
                    return await w.RunCommand(Loc.T("Change IP"), Loc.T("starting…"), () => w.ChangeIp(confirm: false)) ? new(true, Loc.T("Changed the IP")) : new(false, Loc.T("The IP didn't change (the Log says why)"));
                case AutoCatalog.NextAccount:
                    // Its result counts, as Change IP & rejoin's: a switch that failed is a failure, and 3 in a row stop the automation
                    return await w.QuickSwitch("Automation") ? new(true, Loc.T("Ran Next account (the Log has each step)"))
                        : new(false, Loc.T("Next account didn't get there (the Log says why)"));
                case AutoCatalog.Preset:
                {
                    // read again: Undo system changes may have come during a wait before this step
                    if (StartPresetHeld(w._restored, w._s.SystemUndone)) return new(false, PresetHeldText(w._s.NoPhone)) { Stop = true };
                    var state = w._cs2Regions ?? w._regionGame;
                    var p = RegionPresets.OnStart(state?.Settings.RegionPresets ?? w._s.RegionPresets, step.Preset ?? s.Preset);
                    if (state == null || p == null) return new(false, Loc.T("The preset isn't there any more"));
                    var ok = await w.ApplyRegionPresetNow(state, p);
                    return ok ? new(true, Loc.F("Applied the region preset {0}", p.Name)) : new(false, Loc.F("The region preset {0} wasn't applied (the Log says why)", p.Name));
                }
                case AutoCatalog.Idle:
                {
                    var games = StepGames(step, s);
                    var before = SteamGames.Running(w.Games?.Sessions);
                    await w.IdleStart(games.ToList(), refundOk: false);
                    // a game Steam refused stays in the sessions with its reason: only the games that run count
                    var now = SteamGames.Running(w.Games?.Sessions);
                    return SteamGames.IdleStepRan(games, before, w.Games?.Sessions)
                        ? new(true, AutoCatalog.IdleRunning(now)) : new(false, Loc.T("Idle didn't start a game (the Idle page says why)"));
                }
                case AutoCatalog.ChangeIpRejoin:
                    // read again after a wait or a question: never the last server of another CS2 session (AutoRejoinPlan)
                    if (w.RejoinElsewhereNow == NoRejoin.None && !AutoRejoinsLast(e.Trigger, e.Server, w._s.LastServer, w.LastServerRecent))
                        return new(false, Loc.T("no server to rejoin")) { Stop = true };
                    // Its result counts: a rejoin that didn't get there is a failure, and 3 in a row stop the automation
                    return await w.ChangeIpAndRejoin("Automation") ? new(true, Loc.T("Ran Change IP & rejoin (the Log has each step)"))
                        : new(false, Loc.T("Change IP & rejoin didn't get there (the Log says why)"));
            }
            return new(false, step.Action);
        }
    }

    /// <summary>
    /// What CS2's match info (Game State Integration, which any program on the PC can imitate) said, as the app sees it by itself:
    /// a match that ended is proven by CS2 closing and contradicted by its console still on a server; with CS2 open and the console on
    /// no server (a Valve server, or no console.log) nothing says either way (null: your yes on screen first). One that started, CS2
    /// open and on a server. Anything else is never confirmed.
    /// </summary>
    public static bool? MatchConfirmed(AutoTrigger t, bool cs2Running, bool consoleOnServer) => t switch
    {
        AutoTrigger.MatchEnded => !cs2Running ? true : consoleOnServer ? false : null,
        AutoTrigger.MatchStarted => cs2Running && consoleOnServer,
        _ => false,
    };

    /// <summary>
    /// In a match, for the automations: CS2's match info says so, or CS2 is open and its console is on a server, a community one or
    /// one of Valve's (matchmaking). Valve's count too, so with the match info off a step that changes the IP still waits.
    /// </summary>
    public static bool InMatchNow(bool matchInfo, bool cs2Running, bool consoleOnServer, bool consoleOnValve) =>
        matchInfo || cs2Running && (consoleOnServer || consoleOnValve);

    /// <summary>When CS2 last joined a server (its console) or started a match (its match info): a kick before it is over.</summary>
    DateTime _joinedAt;

    /// <summary>A preset that leaves every region on lowers what Regions keeps out: it asks on screen every time.</summary>
    /// <para>Also one whose blocked regions all left Valve's list (<paramref name="regions"/>, today's): resolved, it blocks nothing.</para>
    public static bool PresetLowers(RegionPreset p, IReadOnlyList<RegionInfo> regions = null) => p != null && ((p.Blocked?.Count ?? 0) == 0 && p.Keep == null
        || regions != null && RegionPresets.Resolve(p, regions) is { } r && r.Blocked.Count == 0 && r.Keep == null);

    /// <summary>
    /// Change IP &amp; rejoin from an automation: the same rules as F10, and two more for a run nobody watches. An iPhone changes its
    /// IP by hand in the app; with protection off the switch would ask to turn it on, which can't be answered while the app is hidden.
    /// </summary>
    AutoPlan AutoRejoinPlan(AutoEvent e)
    {
        var line = RejoinLineNow();
        if (line.Blocked) return new(false, line.Plain);
        // CS2 on a Valve server or on another server: the run changes the IP only (RunSwitch leaves the rejoin out), never the last server
        var away = RejoinElsewhereNow;
        // In the menu or closed: only a server of this CS2 session (the event's own; after a crash the one it was on), never the last
        // server saved from another one (yesterday's). The button and the key still go to the last server.
        if (away == NoRejoin.None && !AutoRejoinsLast(e.Trigger, e.Server, _s.LastServer, LastServerRecent)) return new(false, Loc.T("no server to rejoin"));
        var banned = away == NoRejoin.None && BannedOnLast();
        if (RejoinHotkeyRefused(IphoneByHand, _s.NoPhone, _protOn, _s.UseWithProtectionOff, banned)) return new(false, Loc.T("an iPhone changes its IP by hand in the app"));
        var next = banned ? NextQuick(_servers.FirstOrDefault(x => x.Key == _s.LastServer)) : null;
        if (banned && next == null) return new(false, Loc.T("no other account to rejoin with"));
        var asks = IpStep(_protOn, _s.UseWithProtectionOff, afterBan: banned) == IpWhenOff.AskTurnOn;
        if (asks && !(IsVisible && WindowState != WindowState.Minimized) && !e.Pretend) return new(false, Loc.T("protection is off, so it would ask you to turn it on, and the app is hidden"));
        var what = away == NoRejoin.Valve ? Loc.T("new IP, no rejoin (CS2 is on a Valve server)")
            : away == NoRejoin.OtherServer ? Loc.T("new IP, no rejoin (CS2 is on another server)")
            : banned ? Loc.F("new IP, log in to {0}, rejoin {1}", next.Name, _s.LastServer) : Loc.F("new IP, rejoin {0}", _s.LastServer);
        return new(true, asks ? Loc.F("{0} (asks you to turn protection on first)", what) : what);
    }

    /// <summary>
    /// Change IP &amp; rejoin from an automation goes back to the last server only when that is the event's server: after CS2 closed, the
    /// server it was on (<see cref="CrashServer"/>, none from an earlier session); another trigger, its server, else the last one only
    /// while it is from this CS2 session (<see cref="RejoinRecent"/>).
    /// </summary>
    public static bool AutoRejoinsLast(AutoTrigger trigger, string eventServer, string last, bool lastRecent) =>
        last != null && RejoinTarget(trigger, eventServer, lastRecent ? last : null) == last;

    /// <summary>"Logged in to an account": the account Steam is on now, by its SteamID (a login never goes in settings.json for this).</summary>
    (bool Ok, string Text) AutoAccountCheck(string steamId)
    {
        var now = ActiveAccount();
        var want = _accounts.FirstOrDefault(a => a.SteamId == steamId)?.Name ?? Loc.T("an account that isn't saved any more");
        return AccountCheckText(now?.SteamId == steamId, now?.Name, want);
    }

    public static (bool Ok, string Text) AccountCheckText(bool same, string now, string want) =>
        same ? (true, Loc.F("Steam is on {0}", want))
        : now == null ? (false, Loc.F("Steam isn't on {0}", want)) : (false, Loc.F("Steam is on {0}, not {1}", now, want));

    // ------------------------------------------------------------ The app's own automations, as they were (only described here)

    public static readonly string[] Builtins = ["startpreset", "openwith", "weak", "configs", "askafter"];

    public static string BuiltinName(string id) => id switch
    {
        "startpreset" => Loc.Key("Region preset when CS2 opens"),
        "openwith" => Loc.Key("Open with CS2"),
        "weak" => Loc.Key("Weak connection: switch to Game only"),
        "configs" => Loc.Key("Config copy between accounts"),
        "askafter" => Loc.Key("Question after a kick or a ban"),
        _ => id,
    };

    /// <summary>The region preset of Regions > Apply when CS2 starts.</summary>
    public static string BuiltinStartPreset(string preset) => preset == null
        ? Loc.T("No preset picked in Regions > Apply when CS2 starts.")
        : Loc.F("CS2 opens: the preset {0} is applied.", preset);

    /// <summary>Open with CS2: the programs that are on.</summary>
    public static string BuiltinOpenWith(IReadOnlyList<string> programs) => programs.Count == 0
        ? Loc.T("No programs in Settings > Steam and CS2 > Open with CS2.")
        : Loc.F("When CS2 opens, the app also opens your selected apps: {0}.", string.Join(", ", programs));

    /// <summary>The weak connection drop (Connection > Page settings > Mobile data).</summary>
    public static string BuiltinWeak(bool on, bool wholePc, bool dropped) =>
        !on ? Loc.T("Whole PC stays on with a weak connection.")
        : dropped ? Loc.T("Game only now (weak connection). Whole PC comes back once it's fine and CS2 is closed.")
        : wholePc ? Loc.T("Weak phone connection: Whole PC switches to Game only, and back once it's fine and CS2 is closed.")
        : Loc.T("Whole PC is off now, so there is nothing to switch.");

    /// <summary>The config copies of the Configs page.</summary>
    public static string BuiltinConfigs(bool part, bool modeOff, bool onLogin, bool onNew) =>
        !part ? Loc.T("Configs is off in Settings > Modules.")
        : modeOff || (!onLogin && !onNew) ? Loc.T("Configs copies nothing by itself.")
        : onLogin && onNew ? Loc.T("Before a login, and to new accounts: the CS2 config is copied as set on Configs.")
        : onLogin ? Loc.T("Before a login: the CS2 config is copied as set on Configs.")
        : Loc.T("To new accounts: the CS2 config is copied as set on Configs.");

    /// <summary>The question after a kick (Rejoin?) or a ban (Next account?): always on; a ban goes to your automation when it is on and can run.</summary>
    public static string BuiltinAsk(bool banAutomationOn) => banAutomationOn
        ? Loc.T("After a kick: asks to rejoin. Bans go to your \"If I'm banned\" automation, or to this question when it can't run.")
        : Loc.T("After a kick: asks to rejoin. After a ban or a VPN block: asks to switch to the next account.");

    /// <summary>Whether each of the app's own is on now (the chip next to its name); the question after a kick is always on.</summary>
    public static bool BuiltinOn(string id, string preset, int programs, bool weak, bool configs) => id switch
    {
        "startpreset" => preset != null,
        "openwith" => programs > 0,
        "weak" => weak,
        "configs" => configs,
        _ => true,
    };

    bool BuiltinOnNow(string id) => BuiltinOn(id, RegionPresets.OnStart(_s.RegionPresets, _s.RegionPresetOnStart)?.Name, _openWith.Count(x => x.Enabled),
        _s.AutoModeByQuality, _s.PartConfigs && _s.ConfigMode != CfgMode.Off && (_s.ConfigOnLogin || _s.ConfigOnNewAccount));

    /// <summary>The chip next to a name: On, Off, Stopped (after failures), Always on (the question after a kick).</summary>
    public static (string Text, AutoChip Look) AutoStateChip(bool on, bool paused, bool always) =>
        always ? (Loc.T("Always on"), AutoChip.On) : paused ? (Loc.T("Stopped"), AutoChip.Warn) : on ? (Loc.T("On"), AutoChip.On) : (Loc.T("Off"), AutoChip.Off);

    public enum AutoChip { On, Off, Warn }

    void ShowChip(string tag, bool on, bool paused, bool always = false)
    {
        if (FindName("AutoState_" + tag) is not TextBlock chip) return;
        var (text, look) = AutoStateChip(on, paused, always);
        chip.Text = text;
        chip.Foreground = look switch { AutoChip.On => Ui.Good, AutoChip.Warn => Ui.Warn, _ => Ui.Muted };
    }

    string BuiltinNow(string id) => id switch
    {
        "startpreset" => BuiltinStartPreset(RegionPresets.OnStart(_s.RegionPresets, _s.RegionPresetOnStart)?.Name),
        "openwith" => BuiltinOpenWith(_openWith.Where(x => x.Enabled).Select(x => x.Name).ToList()),
        "weak" => BuiltinWeak(_s.AutoModeByQuality, _s.WholePc, _s.WholePcBeforeWeak != null),
        "configs" => BuiltinConfigs(_s.PartConfigs, _s.ConfigMode == CfgMode.Off, _s.ConfigOnLogin, _s.ConfigOnNewAccount),
        "askafter" => BuiltinAsk(AutoSetups.Any(s => s is { On: true, Template: "ban" })),
        _ => "",
    };

    // ------------------------------------------------------------ The page

    /// <summary>"3 of yours are on · 5 ran today" (the runs that did something, yours and the app's own).</summary>
    public static string AutoSummary(int on, int ranToday) =>
        (on == 0 ? Loc.T("None of yours is on") : on == 1 ? Loc.T("1 of yours is on") : Loc.F("{0} of yours are on", on))
        + " · " + (ranToday == 0 ? Loc.T("nothing ran today") : ranToday == 1 ? Loc.T("1 ran today") : Loc.F("{0} ran today", ranToday));

    /// <summary>When a run was: "today 14:02", "yesterday 21:04", "3 Dec 09:10".</summary>
    public static string AutoWhen(DateTime at, DateTime now) =>
        at.Date == now.Date ? Loc.F("today {0}", at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture))
        : at.Date == now.Date.AddDays(-1) ? Loc.F("yesterday {0}", at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture))
        : at.ToString("d MMM HH:mm", Loc.Culture);

    /// <summary>How a run ended, in a word or two: done, didn't run, failed, waiting for the match to end.</summary>
    public static string AutoEnd(RunEnd end) => end switch
    {
        RunEnd.Done => Loc.T("done"),
        RunEnd.Failed => Loc.T("failed"),
        RunEnd.Sent => Loc.T("sent, not confirmed"),
        RunEnd.Waiting => Loc.T("waiting for the match to end"),
        _ => Loc.T("didn't run"),
    };

    /// <summary>The same for a run: one that stopped after a step had started says "stopped", not "didn't run".</summary>
    public static string AutoEnd(AutoRun r) => r is { End: RunEnd.NotRun, Stopped: true } ? Loc.T("stopped") : AutoEnd(r.End);

    /// <summary>Under a row: when it last ran and how ("Last time: today 14:02, done", "…, didn't run: CS2 isn't open"), or never.</summary>
    public static string AutoLastText(AutoRun r, DateTime now) => r == null ? Loc.T("Never ran")
        : r.End == RunEnd.Done ? Loc.F("Last time: {0}, done", AutoWhen(r.At, now))
        : Loc.F("Last time: {0}, {1}: {2}", AutoWhen(r.At, now), AutoEnd(r), AutoWhy(r));

    /// <summary>Why a run didn't do everything: the line that stopped it ("CS2 isn't open"), without the record's "Skipped:" / "Stopped:".</summary>
    public static string AutoWhy(AutoRun r)
    {
        var why = r.Lines.LastOrDefault(l => l.Ok == false)?.Text ?? r.Result ?? "";
        foreach (var head in new[] { Loc.F("Not done: {0}", ""), Loc.F("Skipped: {0}", ""), Loc.F("Stopped: {0}", "") })
            if (head.Length > 0 && why.StartsWith(head, StringComparison.Ordinal)) why = why[head.Length..];
        return why.TrimEnd('.');
    }

    static Brush AutoBrush(RunEnd? end) => end switch
    {
        RunEnd.Done => Ui.Good,
        RunEnd.Failed => Ui.Bad,
        RunEnd.Waiting or RunEnd.Sent => Ui.Warn,
        _ => Ui.Muted,
    };

    readonly List<AutoRunRow> _autoRows = new();

    void ShowAutomationsPage()
    {
        if (PageAutomations == null) return;
        // back from a Start Idle step's "Pick the games in Idle": the games ticked there become the step's
        if (_autoChoosingStep >= 0) TakeStepGames();
        var now = DateTime.Now;
        var on = AutoSetups.Count(s => s is { On: true, Paused: false });
        AutoSummaryText.Text = Loc.T("Things the app does by itself when something happens in CS2.") + " "
            + AutoSummary(on, _autoTrace.Runs.Count(r => !r.Test && r.End != RunEnd.NotRun && r.At.Date == now.Date));

        // Quick actions: the same lines as the top bar's menu
        AutoKeyNext.Text = _s.HotkeySwitch;
        AutoKeyRejoin.Text = _s.HotkeyRejoin;
        AutoLine_QaNext.Text = (_nextLine ?? NextLine(false, null, true, null, _accounts.Count, false, false)).Plain;
        AutoLine_QaRejoin.Text = RejoinLineNow().Plain;
        AutoLine_QaChange.Text = ChangeLine(_s.NoPhone, ChangeIpReady).Plain;

        // Yours: the rows, and the editor under the one being edited
        ShowMineRows(now);

        // The app's own
        foreach (var id in Builtins)
        {
            var tag = AutoTag(id);
            if (FindName("AutoLine_" + tag) is TextBlock line) line.Text = BuiltinNow(id);
            ShowLast(tag, id, now, false);
            ShowChip(tag, BuiltinOnNow(id), false, always: id == "askafter");
        }
        AutoOn_Weak.IsChecked = _s.AutoModeByQuality;

        // Run history: every real run, newest first (a preview never goes there)
        _autoRows.Clear();
        foreach (var r in _autoTrace.Runs.Where(r => !r.Test).Take(40)) _autoRows.Add(new AutoRunRow(r, now));
        AutoHistory.ItemsSource = null;
        AutoHistory.ItemsSource = _autoHistoryAll ? _autoRows : _autoRows.Take(HistoryShown).ToList();
        AutoHistoryAllBtn.Visibility = _autoRows.Count > HistoryShown ? Visibility.Visible : Visibility.Collapsed;
        AutoHistoryAllBtn.Content = _autoHistoryAll ? Loc.T("Show fewer") : Loc.F("Show all ({0})", _autoRows.Count);
        AutoHistoryEmpty.Visibility = _autoRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AutoCopyBtn.Visibility = _autoRows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void ShowLast(string tag, string id, DateTime now, bool paused)
    {
        if (FindName("AutoLast_" + tag) is not TextBlock last) return;
        var r = _autoTrace.Last(id);
        last.Text = paused ? Loc.F("Stopped after {0} failures in a row. Turn it on again.", AutoEngine.BreakAfter) : AutoLastText(r, now);
        last.Foreground = paused ? Ui.Warn : AutoBrush(r?.End);
    }

    /// <summary>The x:Name part of a row ("ban" → Ban, "startpreset" → StartPreset).</summary>
    public static string AutoTag(string id) => id switch
    {
        "ban" => "Ban", "laggy" => "Laggy", "idle" => "Idle", "startpreset" => "StartPreset", "openwith" => "OpenWith", "weak" => "Weak",
        "configs" => "Configs", "askafter" => "AskAfter", "qanext" => "QaNext", "qarejoin" => "QaRejoin", "qachange" => "QaChange", _ => id,
    };

    bool _autoFilling;

    /// <summary>
    /// What one that changes the IP or the account will do, said before it is on: its sentence, its limits, what can't be undone.
    /// Only what its steps do: Change IP alone never logs in to another account (Change IP &amp; rejoin does after a ban, and Next
    /// account does, with a new IP too when Next account is set so). One that only moves you between servers (or closes CS2) says
    /// that, with no IP and no account, and a word on the communities' own rules. One that needs the window to run
    /// (<see cref="AutoCatalog.NeedsWindow"/>) says so last.
    /// </summary>
    public static string AutoWhatItDoes(AutoTemplate t, AutoSetup s, Func<Guid?, string> preset = null)
    {
        if (t.Level == AutoLevel.MovesServer)
            return string.Concat(AutoCatalog.Describe(t, s, preset ?? (_ => null)).Select(x => x.Text)) + "\n\n"
                + (s?.AskEachTime == true
                    ? Loc.F("It asks you on screen each time before it moves you ({0}). Never on Valve's servers, and at most {1} times an hour, {2} apart.", MovesSaid(t), t.MaxPerHour, Fmt.Left(t.MinGap))
                    : Loc.F("It can move you ({0}) without asking you each time. Never on Valve's servers, and at most {1} times an hour, {2} apart.", MovesSaid(t), t.MaxPerHour, Fmt.Left(t.MinGap)))
                + "\n\n" + Loc.T("Each community has its own rules.")
                + (AutoCatalog.NeedsWindow(t) ? "\n\n" + AutoCatalog.HiddenNote : "");
        var account = AutoSwitchesAccount(t);
        var limits = (s?.AskEachTime == true, account) switch
        {
            (true, true) => Loc.F("It asks you on screen each time before it changes your IP or logs in to another account. It never does it in the middle of a match, never turns protection off, and runs at most {0} times an hour, {1} apart.",
                t.MaxPerHour, Fmt.Left(t.MinGap)),
            (false, true) => Loc.F("It can change your IP and log in to another account without asking you each time. It never does it in the middle of a match, never turns protection off, and runs at most {0} times an hour, {1} apart.",
                t.MaxPerHour, Fmt.Left(t.MinGap)),
            (true, false) => Loc.F("It asks you on screen each time before it changes your IP. It never does it in the middle of a match, never turns protection off, and runs at most {0} times an hour, {1} apart.",
                t.MaxPerHour, Fmt.Left(t.MinGap)),
            _ => Loc.F("It can change your IP without asking you each time. It never does it in the middle of a match, never turns protection off, and runs at most {0} times an hour, {1} apart.",
                t.MaxPerHour, Fmt.Left(t.MinGap)),
        };
        return string.Concat(AutoCatalog.Describe(t, s, preset ?? (_ => null)).Select(x => x.Text)) + "\n\n" + limits
            + "\n\n" + (account ? Loc.T("Can't be undone: the new IP, the account switch.") : Loc.T("Can't be undone: the new IP."))
            + (AutoCatalog.NeedsWindow(t) ? "\n\n" + AutoCatalog.HiddenNote : "");
    }

    /// <summary>A step can log in to another account: Next account, or Change IP &amp; rejoin (after a ban it rejoins with the next account).</summary>
    public static bool AutoSwitchesAccount(AutoTemplate t) => t?.Steps.Any(x => x.Action is AutoCatalog.NextAccount or AutoCatalog.ChangeIpRejoin) == true;

    void TakeIdleGames(AutoSetup s)
    {
        var running = Games?.Sessions?.Where(x => x.AppId != SteamGames.Cs2AppId).Select(x => x.AppId) ?? [];
        s.Games = running.Concat(_idlePicked).Distinct().Take(32).ToList();
    }

    /// <summary>Weak connection's switch: the same setting as Connection > Page settings > Mobile data.</summary>
    void AutoOnWeak_Click(object sender, RoutedEventArgs e)
    {
        _s.AutoModeByQuality = AutoOn_Weak.IsChecked == true;
        SaveSettings();
        ApplySettingsToUi();
        ShowAutomationsPage();
    }

    /// <summary>Where each of the app's own automations is changed, as before.</summary>
    void AutoEdit_Click(object sender, RoutedEventArgs e)
    {
        switch ((sender as FrameworkElement)?.Tag as string)
        {
            case "startpreset": ShowPage("Regions"); break;
            case "openwith": OpenSettingsAt("Open with CS2"); break;
            case "weak": OpenSettingsAt("Mobile data"); break;
            case "configs": ShowPage("Configs"); break;
            case "qanext": OpenSettingsAt("Next account"); break;
        }
    }

    /// <summary>Test (the app's own and the Quick actions): what it would do now, under its row, and Hide test to close it. Nothing is changed and nothing is counted.</summary>
    void AutoTest_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string id || FindName("AutoTest_" + AutoTag(id)) is not TextBlock box
            || box.Parent is not FrameworkElement frame) return;
        var btn = AutoPreviewButton(id);
        if (frame.Visibility == Visibility.Visible)
        {
            frame.Visibility = Visibility.Collapsed;
            if (btn != null) btn.Content = Loc.T("Test");
            return;
        }
        // a box of its own that says first it was only a test, so it never reads as a run that happened
        var (lines, would) = AutoTestLines(id);
        FillTestBox(box, new[] { Loc.T("Only a test, nothing changed.") }.Concat(lines).ToList(), would);
        frame.Visibility = Visibility.Visible;
        if (btn != null) btn.Content = Loc.T("Hide test");
        Log.Info($"Automations: Test ({id}), nothing changed.");
    }

    /// <summary>The row's Test button (the place it is changed carries the same Tag, so it is told by its words).</summary>
    Button AutoPreviewButton(string id) => FindName("PageAutomations") is DependencyObject page
        ? Descend(page).OfType<Button>().FirstOrDefault(b => Equals(b.Tag, id) && b.Content is string c && (c == Loc.T("Test") || c == Loc.T("Hide test")))
        : null;

    static IEnumerable<DependencyObject> Descend(DependencyObject d)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
        {
            yield return c;
            foreach (var g in Descend(c)) yield return g;
        }
    }

    /// <summary>The test's lines of the app's own and of the Quick actions (yours: <see cref="AutoTestOf"/>).</summary>
    (List<string> Lines, bool? Would) AutoTestLines(string id) => id switch
    {
        "qanext" => ([QuickTest(_nextLine ?? NextLine(false, null, true, null, _accounts.Count, false, false))], null),
        "qarejoin" => ([QuickTest(RejoinLineNow())], null),
        "qachange" => ([QuickTest(ChangeLine(_s.NoPhone, ChangeIpReady))], null),
        _ => ([BuiltinNow(id)], null),
    };

    /// <summary>The test's last line: whether it would run now, and if not the first thing that stops it.</summary>
    public static string PreviewResult(AutoRun run) => run.End == RunEnd.Done ? Loc.T("Would run now.")
        : Loc.F("Wouldn't run now: {0}.", (run.Lines.FirstOrDefault(l => l.Ok == false)?.Text ?? run.Result).TrimEnd('.'));

    /// <summary>"Would: new IP › log in to atlas › rejoin last server", or what it needs now.</summary>
    public static string QuickTest(QuickLine line) => line.Blocked ? Loc.F("Can't run now: {0}", line.Plain) : Loc.F("Would: {0}", line.Plain);

    /// <summary>The event Test without doing pretends: a ban on the last server, the ping at the limit for its time, CS2 closed on its own.</summary>
    AutoEvent AutoPretend(AutoTemplate t, AutoSetup s) => t.Trigger switch
    {
        AutoTrigger.Kicked => new(t.Trigger, DateTime.Now)
        {
            Kick = t.Only switch { KickOnly.Afk => KickKind.Kick, KickOnly.Full => KickKind.Full, _ => KickKind.Ban },
            Afk = t.Only == KickOnly.Afk, Server = _s.LastServer,
        },
        AutoTrigger.LinkSample => new(t.Trigger, DateTime.Now) { PingMs = s.PingMs },
        AutoTrigger.Cs2Closed => new(t.Trigger, DateTime.Now) { Exit = t.Closes == CloseKind.Crash ? Cs2Exit.Crash : Cs2Exit.Normal, Server = _consoleServer ?? _s.LastServer },
        AutoTrigger.PlayerJoined or AutoTrigger.FewPlayers or AutoTrigger.MapLoaded or AutoTrigger.FollowedSeen or AutoTrigger.ServerLag or AutoTrigger.SlotOpened => ServerPretend(t, s),
        // the connection to the last server lost (CS2's console)
        AutoTrigger.ConnectionLost => new(t.Trigger, DateTime.Now) { Server = _consoleServer ?? _s.LastServer },
        _ => new(t.Trigger, DateTime.Now),
    };

    /// <summary>What happened shows the last 5 under yours (so the app's own stay in sight); Show all shows the 40 it keeps.</summary>
    public const int HistoryShown = 5;
    bool _autoHistoryAll;

    void AutoHistoryAll_Click(object sender, RoutedEventArgs e)
    {
        _autoHistoryAll = !_autoHistoryAll;
        ShowAutomationsPage();
    }

    void AutoCopy_Click(object sender, RoutedEventArgs e)
    {
        var text = string.Join("\n\n", _autoTrace.Runs.Where(r => !r.Test).Take(40).Select(r => r.Plain));
        if (Rec.On) text = Rec.Scrub(text, PersonalWords().ToList());
        Copy(sender, text, Loc.T("History copied."));
    }
}

/// <summary>
/// A run in What happened: the head line (when, its name, how it ended) and what happened in sentences (what started it, then each
/// condition and step as the record says it, and why it stopped).
/// </summary>
public sealed class AutoRunRow
{
    public AutoRunRow(AutoRun r, DateTime now)
    {
        Head = $"{MainWindow.AutoWhen(r.At, now)} · {Loc.T(r.Name)} · {MainWindow.AutoEnd(r)}";
        Why = Prose(r);
        _end = r.End;
        Tag = r.Builtin ? Loc.T("Built-in") : null;
    }

    readonly RunEnd _end;

    /// <summary>The record as sentences: "Banned on 192.0.2.44:27015. The server is in your list. Ran Change IP &amp; rejoin."</summary>
    public static string Prose(AutoRun r)
    {
        var parts = new[] { r.When }.Concat(r.Lines.Where(l => l.Text != r.When).Select(l => l.Text)).ToList();
        // a run that didn't get to its steps says why in its result only ("Skipped: it ran 1 min ago…")
        if (r.End == RunEnd.NotRun && !r.Lines.Any(l => l.Ok == false)) parts.Add(MainWindow.AutoWhy(r));
        return string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Sentence));
    }

    static string Sentence(string s)
    {
        s = s.Trim();
        s = s[..1].ToUpper(Loc.Culture) + s[1..];   // text for the screen, in the app's language
        return s.EndsWith('.') || s.EndsWith('!') || s.EndsWith('?') ? s : s + ".";
    }
    public string Head { get; }
    public string Why { get; }
    /// <summary>The dot: green done, red failed, amber waiting or not confirmed, grey didn't run (read when drawn, so the row is made without a window).</summary>
    public Brush Brush => _end switch { RunEnd.Done => Ui.Good, RunEnd.Failed => Ui.Bad, RunEnd.Waiting or RunEnd.Sent => Ui.Warn, _ => Ui.Faint };
    public string Tag { get; }
    public bool HasTag => Tag != null;
}
