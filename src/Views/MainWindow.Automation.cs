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
        _ = AutoRaiseAsync(e);
    }

    async Task AutoRaiseAsync(AutoEvent e)
    {
        try { await Auto.Raise(e, AutoSetups.Where(s => s != null).ToList()); }
        catch (Exception ex) { Log.Warn("Automation: " + ex.Message); }
    }

    /// <summary>How CS2 closed, as the Log says it: the app closed it (an account switch), no error (0), or an error (a crash, or no code read).</summary>
    public static Cs2Exit Cs2ExitOf(bool byApp, int? code) => byApp ? Cs2Exit.ByApp : code == 0 ? Cs2Exit.Normal : Cs2Exit.Crash;

    /// <summary>A sample's ping for the laggy automation: no answer at all counts as over any limit.</summary>
    public static int AutoPing(LinkQuality q) => q.Sent > 0 && q.Lost >= q.Sent ? int.MaxValue : q.AvgMs;

    /// <summary>Whether one of your automations takes this ban now (then the app's own question isn't asked).</summary>
    bool AutoTakes(AutoEvent e) => !_demo && AutoSetups.Any(s => s is { On: true }) && Auto.WouldTake(e, AutoSetups.Where(s => s != null).ToList());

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
            else if (r.End == RunEnd.Failed)
                Toast(Loc.F("Automation {0}: {1}", Loc.T(r.Name), r.Result), Tone.Warn, Loc.T("Open"), () => { ShowPage("Automations"); return Task.CompletedTask; });
        }
        if (PageAutomations?.IsVisible == true) ShowAutomationsPage();
    }

    // ------------------------------------------------------------ The world as the engine sees it

    /// <summary>The window behind the engine: reads the app's state, and runs a step with the method its button uses.</summary>
    sealed class AutoWorld(MainWindow w) : IAutoWorld
    {
        public bool InMatch => w._match.InMatch || (Steam.Cs2Running && w._consoleServer != null);
        public bool WindowShown => w.IsVisible && w.WindowState != WindowState.Minimized;
        public string Busy => w._command ?? (w._changingIp ? Loc.T("Change IP") : w._switching || w._rejoining ? Loc.T("the account switch") : null);
        public Task Pause(TimeSpan t) => Task.Delay(t);
        public bool Confirms(AutoEvent e) => MatchConfirmed(e.Trigger, Steam.Cs2Running, w._consoleServer != null);
        public Task<bool> AskOnScreen(string title, string text) => w.Ask(title, text, Loc.T("Do it"), Loc.T("Not now"), danger: true);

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
            _ => (false, condition),
        };

        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e)
        {
            // a step after a wait: the window may have closed meanwhile
            if (w._restored) return new(false, Loc.T("The app is closing."));
            switch (step.Action)
            {
                case AutoCatalog.Notify:
                    return new(true, e.Trigger == AutoTrigger.LinkSample ? Loc.F("warn you: the phone's ping is {0} ms or more", s.PingMs) : Loc.T("warn you"));
                case AutoCatalog.Wait:
                    return new(true, Loc.F("wait {0} min", step.Minutes ?? s.WaitMinutes));
                case AutoCatalog.Preset:
                {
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
                    try { await w._games.StopAll("Stopped by an automation."); }
                    catch (Exception ex) { return new(false, Loc.T("Couldn't stop the game: ") + Loc.T(SteamGames.OneLine(ex.Message))); }
                    finally { w.ShowIdle(); }
                    return new(true, Loc.T("Stopped Idle"));
                }
                case AutoCatalog.ChangeIp:
                    return await w.ChangeIp(confirm: false) ? new(true, Loc.T("Changed the IP")) : new(false, Loc.T("The IP didn't change (the Log says why)"));
                case AutoCatalog.NextAccount:
                    await w.QuickSwitch("Automation");
                    return new(true, Loc.T("Ran Next account (the Log has each step)"));
                case AutoCatalog.Preset:
                {
                    var state = w._cs2Regions ?? w._regionGame;
                    var p = RegionPresets.OnStart(state?.Settings.RegionPresets ?? w._s.RegionPresets, step.Preset ?? s.Preset);
                    if (state == null || p == null) return new(false, Loc.T("The preset isn't there any more"));
                    var ok = await w.ApplyRegionPresetNow(state, p);
                    return ok ? new(true, Loc.F("Applied the region preset {0}", p.Name)) : new(false, Loc.F("The region preset {0} wasn't applied (the Log says why)", p.Name));
                }
                case AutoCatalog.Idle:
                {
                    var games = StepGames(step, s);
                    var before = w.Games?.Sessions?.Count ?? 0;
                    await w.IdleStart(games.ToList(), refundOk: false);
                    var now = w.Games?.Sessions?.Count ?? 0;
                    return now > before || games.All(g => w.Games?.Sessions?.Any(x => x.AppId == g) == true)
                        ? new(true, AutoCatalog.IdleRunning(now)) : new(false, Loc.T("Idle didn't start a game (the Idle page says why)"));
                }
                case AutoCatalog.ChangeIpRejoin:
                    // Its result counts: a rejoin that didn't get there is a failure, and 3 in a row stop the automation
                    return await w.ChangeIpAndRejoin("Automation") ? new(true, Loc.T("Ran Change IP & rejoin (the Log has each step)"))
                        : new(false, Loc.T("Change IP & rejoin didn't get there (the Log says why)"));
            }
            return new(false, step.Action);
        }
    }

    /// <summary>
    /// What CS2's match info (Game State Integration, which any program on the PC can imitate) said, as the app sees it by itself:
    /// a match that ended means CS2 closed or its console is no longer on a server; one that started, CS2 open and on a server.
    /// Anything else is never confirmed.
    /// </summary>
    public static bool MatchConfirmed(AutoTrigger t, bool cs2Running, bool consoleOnServer) => t switch
    {
        AutoTrigger.MatchEnded => !cs2Running || !consoleOnServer,
        AutoTrigger.MatchStarted => cs2Running && consoleOnServer,
        _ => false,
    };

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
        var banned = BannedOnLast();
        if (RejoinHotkeyRefused(IphoneByHand, _s.NoPhone, _protOn, _s.UseWithProtectionOff, banned)) return new(false, Loc.T("an iPhone changes its IP by hand in the app"));
        var next = banned ? NextQuick(_servers.FirstOrDefault(x => x.Key == _s.LastServer)) : null;
        if (banned && next == null) return new(false, Loc.T("no other account to rejoin with"));
        var asks = IpStep(_protOn, _s.UseWithProtectionOff, afterBan: banned) == IpWhenOff.AskTurnOn;
        if (asks && !(IsVisible && WindowState != WindowState.Minimized) && !e.Pretend) return new(false, Loc.T("protection is off, so it would ask you to turn it on, and the app is hidden"));
        var what = banned ? Loc.F("new IP, log in to {0}, rejoin {1}", next.Name, _s.LastServer) : Loc.F("new IP, rejoin {0}", _s.LastServer);
        return new(true, asks ? Loc.F("{0} (asks you to turn protection on first)", what) : what);
    }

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
        ? Loc.T("No programs in Settings > Open with CS2.")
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
        ? Loc.T("After a kick: asks to rejoin. Bans go to Banned: Change IP & rejoin, or to this question when it can't run.")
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

    /// <summary>"2 of your automations enabled · 5 total runs today" (the runs that did something, yours and the app's own).</summary>
    public static string AutoSummary(int on, int ranToday) =>
        (on == 0 ? Loc.T("None of your automations enabled") : on == 1 ? Loc.T("1 of your automations enabled") : Loc.F("{0} of your automations enabled", on))
        + " · " + (ranToday == 0 ? Loc.T("no runs today") : ranToday == 1 ? Loc.T("1 total run today") : Loc.F("{0} total runs today", ranToday));

    /// <summary>Under a row: when it last ran and how it ended ("14:02 · Completed.", "Skipped: CS2 isn't open"), or never.</summary>
    public static string AutoLastText(AutoRun r, DateTime now) => r == null ? Loc.T("Never run")
        : (r.At.Date == now.Date ? r.At.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : r.At.ToString("d MMM HH:mm", Loc.Culture)) + " · " + r.Result;

    static Brush AutoBrush(RunEnd? end) => end switch
    {
        RunEnd.Done => Ui.Good,
        RunEnd.Failed => Ui.Bad,
        RunEnd.Waiting => Ui.Warn,
        _ => Ui.Muted,
    };

    readonly List<AutoRunRow> _autoRows = new();

    void ShowAutomationsPage()
    {
        if (PageAutomations == null) return;
        // back from Choose games in Idle: the games ticked there become the automation's
        if (_autoChoosingIdle && _idlePicked.Count > 0)
        {
            var idle = AutoSetupOf("idle");
            TakeIdleGames(idle);
            SaveSettings();
            Toast(Loc.F("Idle's games taken: {0}.", idle.Games.Count), true);
        }
        _autoChoosingIdle = false;
        var now = DateTime.Now;
        var on = AutoSetups.Count(s => s is { On: true });
        AutoSummaryText.Text = AutoSummary(on, _autoTrace.Runs.Count(r => !r.Test && r.End != RunEnd.NotRun && r.At.Date == now.Date));

        // Quick actions: the same lines as the top bar's menu
        AutoKeyNext.Text = _s.HotkeySwitch;
        AutoKeyRejoin.Text = _s.HotkeyRejoin;
        AutoLine_QaNext.Text = (_nextLine ?? NextLine(false, null, true, null, _accounts.Count, false, false)).Plain;
        AutoLine_QaRejoin.Text = RejoinLineNow().Plain;
        AutoLine_QaChange.Text = ChangeLine(_s.NoPhone, ChangeIpReady).Plain;

        // Yours
        var presets = (_cs2Regions?.Settings.RegionPresets ?? _s.RegionPresets).Where(p => p != null).ToList();
        foreach (var t in AutoCatalog.Templates)
        {
            var s = AutoSetups.FirstOrDefault(x => x?.Template == t.Id);
            var tag = AutoTag(t.Id);
            if (FindName("AutoOn_" + tag) is CheckBox box) box.IsChecked = s?.On == true && !s.Paused;
            if (FindName("AutoLine_" + tag) is TextBlock line)
                line.Text = AutoCatalog.Sentence(t, s ?? new AutoSetup(), RegionPresets.OnStart(presets, s?.Preset)?.Name, s?.Games.Count ?? 0);
            ShowLast(tag, t.Id, now, s?.Paused == true);
            ShowChip(tag, s?.On == true, s?.Paused == true);
        }
        _autoFilling = true;
        AutoLaggyPreset.ItemsSource = presets;
        AutoLaggyPreset.SelectedItem = presets.FirstOrDefault(p => p.Id == AutoSetups.FirstOrDefault(x => x?.Template == "laggy")?.Preset);
        AutoLaggyPing.SelectedValue = (AutoSetups.FirstOrDefault(x => x?.Template == "laggy")?.PingMs ?? 80).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _autoFilling = false;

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
        AutoHistory.ItemsSource = _autoRows;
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

    /// <summary>A template's switch. A step that changes the IP asks first, with what it will do; turning it on again forgets the failures.</summary>
    async void AutoOn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || box.Tag is not string id || AutoCatalog.Find(id) is not { } t) return;
        var s = AutoSetupOf(id);
        if (box.IsChecked != true)
        {
            s.On = false;
            Log.Info($"Automation \"{t.Name}\" turned off.");
        }
        else
        {
            if (id == "idle" && s.Games.Count == 0) TakeIdleGames(s);
            if (id == "idle" && s.Games.Count == 0)
            {
                box.IsChecked = false;
                Toast(Loc.T("Tick the games on Idle first, then turn this on."), Tone.Warn, Loc.T("Open Idle"), () => { ShowPage("Idle"); return Task.CompletedTask; });
                return;
            }
            if (t.Level >= AutoLevel.CutsConnection && !await Ask(Loc.F("Turn on {0}?", Loc.T(t.Name)), AutoWhatItDoes(t, s), Loc.T("Turn on"), Loc.T("Keep off")))
            {
                box.IsChecked = false;
                return;
            }
            s.On = true;
            s.Agreed = t.Level >= AutoLevel.CutsConnection || s.Agreed;
            if (t.Level >= AutoLevel.CutsConnection) Auto.AgreedHere(id);
            s.Paused = false;
            Auto.Reset(id);
            Log.Info($"Automation \"{t.Name}\" turned on.");
        }
        SaveSettings();
        ShowAutomationsPage();
    }

    /// <summary>What a template that changes the IP will do, said before it is on.</summary>
    public static string AutoWhatItDoes(AutoTemplate t, AutoSetup s) =>
        AutoCatalog.Sentence(t, s, null, s.Games.Count) + "\n\n"
        + Loc.T("It can change your IP and log in to another account without asking you each time. It never does it in the middle of a match, never turns protection off, and runs at most 6 times an hour, 2 min apart.")
        + "\n\n" + Loc.T("Can't be undone: the new IP, the account switch.");

    void TakeIdleGames(AutoSetup s)
    {
        var running = Games?.Sessions?.Where(x => x.AppId != SteamGames.Cs2AppId).Select(x => x.AppId) ?? [];
        s.Games = running.Concat(_idlePicked).Distinct().Take(32).ToList();
    }

    /// <summary>Set by Choose games in Idle: the next time this page opens, Idle's ticked games are taken.</summary>
    bool _autoChoosingIdle;

    /// <summary>Choose games in Idle: Idle opens to tick them; back here, they are the automation's.</summary>
    void AutoIdleGames_Click(object sender, RoutedEventArgs e)
    {
        _autoChoosingIdle = true;
        ShowPage("Idle");
    }

    void AutoLaggy_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_autoFilling || PageAutomations == null) return;
        var s = AutoSetupOf("laggy");
        if (AutoLaggyPreset.SelectedItem is RegionPreset p) s.Preset = p.Id;
        if (AutoLaggyPing.SelectedValue is string ms && int.TryParse(ms, out var v)) s.PingMs = v;
        s.Clamp();
        SaveSettings();
        ShowAutomationsPage();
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

    /// <summary>Preview actions: what it would do now, under its row, and Hide preview to close it. Nothing is changed and nothing is counted.</summary>
    void AutoTest_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string id || FindName("AutoTest_" + AutoTag(id)) is not TextBlock box
            || box.Parent is not FrameworkElement frame) return;
        var btn = AutoPreviewButton(id);
        if (frame.Visibility == Visibility.Visible)
        {
            frame.Visibility = Visibility.Collapsed;
            if (btn != null) btn.Content = Loc.T("Preview actions");
            return;
        }
        // a box of its own that says first it was only simulated, so it never reads as a run that happened
        var (lines, would) = AutoTestLines(id);
        box.Inlines.Clear();
        box.Inlines.Add(new System.Windows.Documents.Run(Loc.T("Simulated · no changes made")) { FontWeight = FontWeights.SemiBold, Foreground = Ui.Info });
        for (var i = 0; i < lines.Count; i++)
        {
            box.Inlines.Add(new System.Windows.Documents.LineBreak());
            var run = new System.Windows.Documents.Run(lines[i]);
            // the result last, in SemiBold: green when it would run, grey when not
            if (would != null && i == lines.Count - 1) { run.FontWeight = FontWeights.SemiBold; run.Foreground = would == true ? Ui.Good : Ui.Muted; }
            box.Inlines.Add(run);
        }
        frame.Visibility = Visibility.Visible;
        if (btn != null) btn.Content = Loc.T("Hide preview");
        Log.Info($"Automations: Preview actions ({id}), nothing changed.");
    }

    /// <summary>The row's Preview actions button (the place it is changed carries the same Tag, so it is told by its click).</summary>
    Button AutoPreviewButton(string id) => FindName("PageAutomations") is DependencyObject page
        ? Descend(page).OfType<Button>().FirstOrDefault(b => Equals(b.Tag, id) && b.Content is string c && (c == Loc.T("Preview actions") || c == Loc.T("Hide preview")))
        : null;

    static IEnumerable<DependencyObject> Descend(DependencyObject d)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
        {
            yield return c;
            foreach (var g in Descend(c)) yield return g;
        }
    }

    /// <summary>The preview's lines; would: for your automations, whether the last line (the result) says it would run now.</summary>
    (List<string> Lines, bool? Would) AutoTestLines(string id)
    {
        static string Mark(bool? ok) => ok switch { true => "✓ ", false => "✗ ", _ => "· " };
        switch (id)
        {
            case "qanext": return ([QuickTest(_nextLine ?? NextLine(false, null, true, null, _accounts.Count, false, false))], null);
            case "qarejoin": return ([QuickTest(RejoinLineNow())], null);
            case "qachange": return ([QuickTest(ChangeLine(_s.NoPhone, ChangeIpReady))], null);
        }
        if (AutoCatalog.Find(id) is { } t)
        {
            var s = AutoSetups.FirstOrDefault(x => x?.Template == id)?.Clamp() ?? new AutoSetup { Template = id, Agreed = true };
            var run = Auto.Test(s, AutoPretend(t, s));
            return (new[] { run.When }.Concat(run.Lines.Select(l => Mark(l.Ok) + l.Text)).Append(PreviewResult(run)).ToList(), run.End == RunEnd.Done);
        }
        return ([BuiltinNow(id)], null);
    }

    /// <summary>The preview's last line: whether it would run now, and if not the first thing that stops it.</summary>
    public static string PreviewResult(AutoRun run) => run.End == RunEnd.Done ? Loc.T("Result: Would run now.")
        : Loc.F("Result: Would not run ({0}).", run.Lines.FirstOrDefault(l => l.Ok == false)?.Text ?? run.Result);

    /// <summary>"Would: new IP › log in to atlas › rejoin last server", or what it needs now.</summary>
    public static string QuickTest(QuickLine line) => line.Blocked ? Loc.F("Can't run now: {0}", line.Plain) : Loc.F("Would: {0}", line.Plain);

    /// <summary>The event Test without doing pretends: a ban on the last server, the ping at the limit for its time, CS2 closed on its own.</summary>
    AutoEvent AutoPretend(AutoTemplate t, AutoSetup s) => t.Trigger switch
    {
        AutoTrigger.Kicked => new(t.Trigger, DateTime.Now) { Kick = KickKind.Ban, Server = _s.LastServer },
        AutoTrigger.LinkSample => new(t.Trigger, DateTime.Now) { PingMs = s.PingMs },
        AutoTrigger.Cs2Closed => new(t.Trigger, DateTime.Now) { Exit = Cs2Exit.Normal },
        _ => new(t.Trigger, DateTime.Now),
    };

    void AutoCopy_Click(object sender, RoutedEventArgs e)
    {
        var text = string.Join("\n\n", _autoTrace.Runs.Where(r => !r.Test).Take(40).Select(r => r.Plain));
        if (Rec.On) text = Rec.Scrub(text, PersonalWords().ToList());
        try { Clipboard.SetText(text); Toast(Loc.T("History copied."), true); }
        catch { Toast(Loc.T("Couldn't copy: another program is using the clipboard."), false); }
    }
}

/// <summary>A run in the page's History: the head line (time, name, how it ended) and why (the trigger, then each condition and step).</summary>
public sealed class AutoRunRow
{
    public AutoRunRow(AutoRun r, DateTime now)
    {
        Head = MainWindow.AutoLastText(r, now) is var last ? $"{Loc.T(r.Name)} · {last}" : "";
        Why = string.Join("  ·  ", new[] { r.When }.Concat(r.Lines.Where(l => l.Text != r.When).Select(l => (l.Ok switch { true => "✓ ", false => "✗ ", _ => "" }) + l.Text)));
        Brush = r.End switch { RunEnd.Done => Ui.Good, RunEnd.Failed => Ui.Bad, RunEnd.Waiting => Ui.Warn, _ => Ui.Faint };
        Tag = r.Builtin ? Loc.T("Built-in") : null;
    }
    public string Head { get; }
    public string Why { get; }
    public Brush Brush { get; }
    public string Tag { get; }
    public bool HasTag => Tag != null;
}
