using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Protection
public partial class MainWindow
{
    /// <summary>A cs2.exe found somewhere new goes into the settings, with one Log line. True when the settings changed (the caller saves).</summary>
    public static bool NoteCs2(Settings s, string found)
    {
        if (found == null || found == s.Cs2Path) return false;
        s.Cs2Path = found;
        Log.Info("CS2 found at " + found);
        return true;
    }

    /// <summary>What a sync found that belongs in the settings (the Guard only reads them). True when they changed (the caller saves).</summary>
    public static bool FromSync(Settings s, GuardReport rep)
    {
        var changed = NoteCs2(s, rep.Cs2Found);
        if (rep.LegacyCleaned && !s.LegacyCleaned) { s.LegacyCleaned = true; changed = true; }
        if (rep.RulesRenamed && !s.RulesRenamed) { s.RulesRenamed = true; changed = true; }
        return changed;
    }

    /// <summary>cs2.exe (Steam.FindCs2), on the window thread: a new place is saved at once.</summary>
    string Cs2Exe()
    {
        var found = Steam.FindCs2(_s.Cs2Path);
        if (NoteCs2(_s, found)) SaveSettings();
        return found;
    }

    /// <summary>CS2's console.log: next to the saved cs2.exe even if it is gone (CS2 may be updating), else next to the one found.</summary>
    string Cs2ConsoleLog() => Cs2Launch.ConsoleLog(_s.Cs2Path ?? Cs2Exe());

    /// <summary>
    /// The phone part of a sync. After Undo system changes nothing comes back by itself: protection off would write the IP check
    /// rule, its route and Save mobile data again on the next sync, 5 s after the app said everything was gone. Turn on protection
    /// clears <paramref name="systemUndone"/> and brings them back.
    /// </summary>
    public static bool PhonePartNow(bool partPhone, bool systemUndone) => partPhone && !systemUndone;

    /// <summary>Why the phone's connection isn't trusted now, from what the window knows (the Guard adds Unchecked itself).</summary>
    /// <paramref name="unconfirmed"/>: <see cref="MobileUnconfirmed"/>, blocked like the others until the phone's mobile
    /// data can be confirmed (USB debugging allowed, or a home IP measured once through a home connection).
    public static Distrust DistrustNow(bool sameAsHome, bool phoneWifiOn, bool noHome, bool unconfirmed = false) =>
        sameAsHome ? Distrust.SameIp : phoneWifiOn ? Distrust.PhoneWifi : noHome ? Distrust.NoHome : unconfirmed ? Distrust.Unconfirmed : Distrust.None;

    /// <summary>The phone's IP was measured, but there is a home network whose IP was never read: nothing to compare with yet.</summary>
    bool _noHome;

    /// <summary>The adapter Windows uses for the rest of the PC (the home connection in the no phone mode).</summary>
    Adapter HomeAdapter => _last?.Adapters.FirstOrDefault(a => a.Index == _last.PcDefaultIndex);

    /// <summary>The USB phone is on a Wi-Fi network, so it isn't trusted (the rule: PhoneLink.WifiOn).</summary>
    bool PhoneWifiOn => PhoneLink.WifiOn(_phone, PhoneLink.Exit(_last)?.IsWifi);

    /// <summary>What a sync asks the Guard for, from what the window knows now.</summary>
    SyncRequest SyncAsk(IReadOnlyCollection<string> ips, bool force, bool cs2Running) => new(ips)
    {
        Force = force, Distrust = DistrustNow(_distrust, PhoneWifiOn, _noHome, MobileUnconfirmedNow(_last)), Cs2Running = cs2Running, VerifiedKey = _verifiedKey, On = _protOn,
        Phone = PhonePartNow(_s.PartPhone, _s.SystemUndone),   // with the phone off, protection off adds nothing on the phone
        AfterUpdate = _justUpdated,   // what the copy before left on the phone stays there while its IP is measured
        HomeUnread = _homeUnread,   // ... except the rest of the PC, once the home IP couldn't be read that way
    };

    TaskCompletionSource _syncRerun;
    bool _syncAgainForce;

    /// <summary>
    /// Applies protection now. If a sync is already running, this one runs right after it and the caller waits for it:
    /// a join checks the result, so it must not read the state from before (that showed "protection is not confirmed").
    /// </summary>
    async Task SyncNow(bool force = false)
    {
        if (_demo || _restored) return;
        if (_syncing)
        {
            _syncAgain = true;
            _syncAgainForce |= force;
            _syncRerun ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await _syncRerun.Task;
            return;
        }
        _syncing = true;
        // A sync that throws still runs the one asked for meanwhile: the callers waiting on it (a join, Turn on) waited forever
        System.Runtime.ExceptionServices.ExceptionDispatchInfo failed = null;
        try
        {
            var ips = _servers.Select(x => x.Ip).Distinct().ToList();
            var cs2Running = Steam.Cs2Running;
            if (cs2Running) WatchCs2Exit();
            CheckCs2Gone();
            WatchOtherRegionGames();
            if (cs2Running != _cs2WasRunning)
            {
                _cs2WasRunning = cs2Running;
                if (_s.GameMode && !_s.NoPhone && _protOn) Log.Info(cs2Running ? "CS2 open: the whole PC goes through the phone." : "CS2 closed: the rest of the PC is back on the home network.");
                if (!cs2Running) QualityOnCs2Closed();
                else AutoRaise(new AutoEvent(AutoTrigger.Cs2Opened, DateTime.Now));
                force = true;
            }
            var rep = await _guard.Sync(_s, SyncAsk(ips, force, cs2Running));
            // Closing or Windows signing out: the Guard no longer writes, and its answer isn't shown
            if (!_restored && !_sessionEnding)
            {
                if (FromSync(_s, rep)) SaveSettings();
                ApplyReport(rep);
            }
        }
        catch (Exception ex) { failed = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        finally { _syncing = false; }
        if (_syncAgain)
        {
            _syncAgain = false;
            var again = _syncAgainForce;
            _syncAgainForce = false;
            var waiting = _syncRerun;
            _syncRerun = null;
            try { await SyncNow(again); }
            finally { waiting?.TrySetResult(); }
        }
        failed?.Throw();
    }

    // ------------------------------------------------------------ Turn on, turn off (Guard.OnAtStart has the rules)

    // A command: the top bar says what it is doing while it connects the phone, and Cancel stops the wait for tethering
    async void TurnOn_Click(object sender, RoutedEventArgs e)
    {
        // "Phone setup" (TurnOnLook): nothing is blocked before a phone was checked
        if (TurnOnPress(PhoneKnown) is (true, var count)) { Telemetry.Count(count); await RunPhoneSetup(); return; }
        await RunCommand(Loc.T("Turn on protection"), Loc.T("turning on…"), () => TurnProtectionOn(ask: true));
    }

    /// <summary>
    /// The usage count of "Phone setup" on Connection's top button. The click itself still counts as TurnOn_Click (the
    /// button's handler), so without this the stats couldn't tell it from Turn on protection.
    /// </summary>
    public const string SetUpPhoneCount = "phone_btn_setup";

    /// <summary>
    /// What a press of that button does: before any phone was checked on this PC it only opens Phone setup (nothing is turned on or
    /// blocked) and has its own usage count; after that it turns protection on.
    /// </summary>
    public static (bool OnlySetup, string Count) TurnOnPress(bool phoneKnown) => phoneKnown ? (false, null) : (true, SetUpPhoneCount);

    /// <summary>The XAML's tooltip of Turn on protection, kept for when a phone was checked.</summary>
    public const string TurnOnTip = "Sends your servers and CS2 through the phone, and blocks them if the phone drops. Servers see the phone's IP, not your home IP. It stays on until you turn it off.";

    /// <summary>
    /// Connection's top button with protection off: Turn on protection, the page's main button, once a phone was checked on
    /// this PC; before that "Phone setup", grey, which only opens Phone setup (Phone setup's own button is the main one then).
    /// </summary>
    public static (string Text, string Style, string Tip) TurnOnLook(bool phoneKnown) => phoneKnown
        ? ("Turn on protection", "Primary", TurnOnTip)
        : (Texts.SetUpPhone, "Btn", Texts.SetUpPhoneTip);

    /// <summary>
    /// Protection on: the kill switch, the routes and the CS2 lock (and Whole PC, by the mode). With no phone, your servers and CS2
    /// are blocked until it is connected; a phone already checked while protection was off is trusted at once.
    /// </summary>
    async Task<bool> TurnProtectionOn(bool ask)
    {
        if (_protOn) return true;
        if (_turningOff) { Toast(Loc.T("Protection is still being turned off. Try again in a moment."), false); return false; }
        if (_s.NoPhone) { Toast(Loc.T("No phone mode is on: pick Game only or Whole PC under What goes through the phone first."), false); return false; }
        // CS2 open on the home network: the CS2 lock (or Whole PC) moves it to the phone, or blocks it with no phone. A match drops.
        if (ask && !_demo && Steam.Cs2Running && !await Ask(Loc.T("CS2 is open"), TurnOnCs2Open(_s.LockCs2 && PhoneKnown), Loc.T("Turn on protection")))
            return false;
        // Every way to turn it on comes through here (the buttons, the tray, a hotkey, an automation, the command line, a join). An update
        // has already told the new copy that protection is off (LeaveForNew): rules written now would be taken off by it
        if (_closingDone)
        {
            Log.Info("Turn on protection not run, the app is closing.");
            Toast(Loc.T("The app is closing."), Tone.Warn);
            return false;
        }
        PartWanted(AppPart.Phone, "protection turned on");   // protection uses the phone (the tray's Turn on, too)
        _protOn = true;
        if (_s.SystemUndone) { _s.SystemUndone = false; SaveSettings(); }   // turned on by you: the app's rules come back
        if (_demo) { Log.Ok("Protection turned on."); DemoProtection(true); return true; }
        await SyncNow(force: true);
        // "On" only once Windows Firewall took the rules: never "Protection turned on" or "servers stay blocked" over nothing blocked
        if (await ProtectionRefused()) return false;
        // Turned off (the button, the tray) while the rules were written: Turn on stops here, or it said "on", turned on tethering and
        // opened Phone setup over protection that was off
        if (!_protOn) { Log.Info("Turn on protection stopped: protection was turned off meanwhile."); return false; }
        // Windows Firewall off for the network in use: the routes go through the phone, but nothing is blocked if it drops. Said now,
        // as at the start, not only in the hero after a plain "Protection turned on"
        if (_last?.FirewallProblem is string fwOff) FirewallOffWarn(fwOff, "Turning protection on");
        Log.Ok("Protection turned on.");
        _ = RefreshPublicIps();
        await ConnectPhoneAfterTurnOn(openSetup: ask);
        if (_protOn) WentWell();   // 1.2.0: the star request may follow (Core/StarAsk.cs)
        return true;
    }

    /// <summary>
    /// Windows Firewall refused the rules protection needs, right as it was turned on (or turned itself on at start): protection
    /// goes back off, in the app's state and on screen, with what to do. True when that happened. Not later on: rules written before
    /// are still there, and taking them off for one failed rewrite would let your home IP through.
    /// </summary>
    async Task<bool> ProtectionRefused()
    {
        if (!_protOn || _demo || _guard.FirewallWriteError is not string why) return false;
        _protOn = false;
        await SyncNow(force: true);
        Log.Error($"Protection stays off: Windows Firewall didn't take the app's rules ({why}).");
        Toast(ProtectionRefusedText(why), Tone.Error);
        return true;
    }

    /// <summary>At the start: Windows Firewall is off for the network in use (or couldn't be read), with what to do. Once per start.</summary>
    void FirewallOffAtStart(string problem) => FirewallOffWarn(problem, "At the start");

    /// <summary>
    /// Windows Firewall doesn't enforce the app's rules (off for the network in use, its service stopped, a group policy over them):
    /// the toast with what to do and a Log line saying when it was seen.
    /// </summary>
    void FirewallOffWarn(string problem, string when)
    {
        var issue = _last?.FirewallIssue ?? FirewallIssue.Off;
        var text = problem.TrimEnd('.') + ". " + FirewallHint(issue, Loc.T("nothing is blocked if the phone drops"));
        Log.Warn(when + ": " + problem.TrimEnd('.') + (issue is FirewallIssue.Off or FirewallIssue.None
            ? ". Nothing is blocked if the phone drops until Windows Firewall is on."
            : ". Nothing is blocked if the phone drops until Windows Firewall enforces the app's rules."));
        Toast(text, Tone.Warn);
    }

    /// <summary>What the toast says when Windows Firewall refused the rules: why, and what to check before turning protection on again.</summary>
    public static string ProtectionRefusedText(string why) =>
        Loc.F("Protection stays off: Windows Firewall didn't take the app's rules ({0}). Check that the Windows Defender Firewall service is running and isn't managed by your work or school, then turn protection on again.", why);

    public enum OffStep { Nothing, Ask, Go }

    /// <summary>
    /// What Turn off protection does first: nothing when it is off already or still being turned off, else the question (with
    /// <paramref name="ask"/>) or straight on.
    /// </summary>
    public static OffStep TurnOffStep(bool protOn, bool turningOff, bool ask) =>
        !protOn || turningOff ? OffStep.Nothing : ask ? OffStep.Ask : OffStep.Go;

    /// <summary>
    /// Protection off: the kill switch, the routes and the CS2 lock go and are read back (the Regions rule stays: regions don't
    /// depend on protection); then the sync goes on with protection off, so the phone and accounts keep being watched. With
    /// <paramref name="ask"/> the question comes first (Connection's button and the tray). True when protection is off now (a rule
    /// or route Windows didn't remove is said in a toast); false when nothing changed (it was off, being turned off, or "no").
    /// </summary>
    async Task<bool> TurnProtectionOff(bool ask)
    {
        var step = TurnOffStep(_protOn, _turningOff, ask);
        if (step == OffStep.Nothing) return false;
        // Not a command itself: its "Cancel" during a Change IP (from the tray or --cmd) is no "no" to that command, which would end quietly
        var declined = _commandDeclined;
        if (step == OffStep.Ask && !await Ask(Loc.T("Turn off protection?"), TurnOffAsk(!_demo && Steam.Cs2Running), Loc.T("Turn off protection"), danger: true))
        {
            _commandDeclined = declined;
            return false;
        }
        _protOn = false;
        if (_demo) { DemoProtection(false); return true; }
        // Turn on waits until this is done (_turningOff), so the toast below never says "off" over protection you just turned on again.
        _turningOff = true;
        using var busy = Busy(TurnOffBtn, "Turning off…");   // the 2 to 8 s of routes and rules show on the button you pressed
        string left;
        try
        {
            left = await _guard.RestoreAll(_servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: true);
            _bannedIpBlocked = 0;
            await SyncNow(force: true);
        }
        finally { _turningOff = false; }
        // RestoreAll took the banned-IP block off with the rest; with protection off the home IP decides it again
        _bannedIpSig = "?";
        ApplyBannedIpBlock();
        ShowRegionsStatus();
        if (left == null) Toast(Loc.T("Protection is off and checked. Turn on protection (Connection or the tray icon) brings it back."), true);
        else Toast(Loc.F("Couldn't remove: {0}. Restart the PC to clear the routes, or run the app with --restore.", left), Tone.Error);
        return true;
    }

    /// <summary>
    /// The question of Turn on protection with CS2 open. "Or blocks it" only when the CS2 lock is armed with no phone: that needs the
    /// option on and a phone checked once on this PC (Guard), or CS2 keeps going out from home.
    /// </summary>
    public static string TurnOnCs2Open(bool cs2Blocks) =>
        cs2Blocks ? Loc.T("Turning protection on moves CS2 to the phone, or blocks it until the phone is connected. If you are in a match, you will drop.")
            : Loc.T("Turning protection on moves CS2 to the phone. If you are in a match, you will drop.");

    public enum TurnOnStep { None, Tether, WifiThenTether, Setup }

    /// <summary>
    /// What Turn on protection does next when the phone isn't connected yet ("I clicked Turn on protection and nothing
    /// happened", tethering was off). A phone ADB sees gets USB tethering turned on by the app, like Phone setup does (Wi-Fi off
    /// first, or tethering would share the home Wi-Fi). Anything else opens Phone setup, which says what is missing.
    /// </summary>
    public static TurnOnStep NextAfterTurnOn(bool connected, bool hotspotSaved, bool phoneReady, bool phoneWifiOn) =>
        connected ? TurnOnStep.None
        : hotspotSaved ? TurnOnStep.Setup
        : phoneReady ? (phoneWifiOn ? TurnOnStep.WifiThenTether : TurnOnStep.Tether)
        : TurnOnStep.Setup;

    async Task ConnectPhoneAfterTurnOn(bool openSetup)
    {
        try
        {
            // USB tethering being turned on already (the button, after the cable or no answer, Phone setup), or Change IP: that one
            // connects the phone and says how it went; a second request would reset the phone's USB link under it
            if (_last?.Candidate != null || TetherBusy || IpChanging) return;
            await RefreshPhone();
            var next = NextAfterTurnOn(_last?.Candidate != null, PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi), _phone?.Ready == true, PhoneWifiOn);
            if (next == TurnOnStep.None) return;
            if (next is TurnOnStep.Tether or TurnOnStep.WifiThenTether)
            {
                if (TetherBusy || IpChanging) return;   // started while the phone was read
                Toast(Loc.T("Protection is on. Connecting the phone: turning on USB tethering…"), Tone.Info);
                ShowProgress(Loc.T("Connecting the phone: turning on USB tethering…"));
                Step(Loc.T("turning on USB tethering on the phone…"));
                using var wait = _command != null ? CommandWait() : null;
                try
                {
                    // Counted from the phone's Wi-Fi going off: Change IP from the tray waits for the whole of it
                    var (adapter, why) = await Tethering(async () =>
                    {
                        if (next == TurnOnStep.WifiThenTether) { await TurnPhoneWifiOff(); await Task.Delay(2000); }
                        return await TurnOnTethering(t => ProgressText.Text = t);
                    });
                    if (CommandCancelled || !_protOn) return;   // Cancel at the top (protection stays on), or protection turned off meanwhile
                    if (adapter != null) { Toast(Loc.F("Phone connected ({0}). The app checks its IP, then servers see it.", adapter.Name), true); return; }
                    Log.Warn("Turn on protection: the phone didn't connect by itself. " + why);
                }
                finally { HideProgress(); }
            }
            // Protection is on and blocks servers until the phone is there: say it, and show the steps instead of leaving it silent.
            if (!_protOn) return;
            ToastKind(NoticeKind.Protection, Loc.F("Protection is on, but the phone isn't connected yet: {0} stay blocked. Phone setup shows what's missing.", Blocked(_last, lower: true)), Tone.Warn);
            if (openSetup && SetupPane.Visibility != Visibility.Visible) await RunPhoneSetup();
        }
        catch (Exception ex) { Log.Warn("Connecting the phone after Turn on protection: " + ex.Message); }
    }

    /// <summary>The Turn on / Turn off / leak test buttons follow the state; the main button is picked in UpdateRejoinBtn (StatusPrimary).</summary>
    void UpdateProtectionButtons()
    {
        var canOn = !_protOn && !_s.NoPhone;
        TurnOnBtn.Visibility = canOn ? Visibility.Visible : Visibility.Collapsed;
        // With no phone ever checked here the button only opens Phone setup (11 of the 46 without a phone pressed Turn on
        // protection, which blocked their servers and opened Phone setup)
        var (text, style, tip) = TurnOnLook(PhoneKnown);
        if (!Equals(TurnOnBtn.Tag, text))
        {
            TurnOnBtn.Tag = text;
            TurnOnBtn.Content = Loc.T(text);
            TurnOnBtn.Style = (Style)FindResource(style);
            TurnOnBtn.ToolTip = Loc.T(tip);
        }
        TurnOffBtn.Visibility = _protOn && !_s.NoPhone ? Visibility.Visible : Visibility.Collapsed;
        LeakBtn.Visibility = _protOn && !_s.NoPhone ? Visibility.Visible : Visibility.Collapsed;
        UpdateRejoinBtn();
        UpdateQuickInfo();     // Next account says whether the IP changes with protection as it is now
        RefreshChecksView();   // the Checks summary says when protection is off
    }

    /// <summary>
    /// An IP change runs (Android or the iPhone's guided one) until its new IP was checked and synced: the connection drops on
    /// purpose meanwhile, so it is no drop for the alarm or the cable hint. Unlike _changingIp, trust is given during it.
    /// </summary>
    bool _ipChangeQuiet;

    /// <summary>The drops of the last 10 minutes: from the third, one notification with a counter instead of an alarm each (DropSeries).</summary>
    readonly DropSeries _dropSeries = new();
    string _dropCounterShown;

    /// <summary>The one notification of a series of drops, with how many there were.</summary>
    public static string DropCounterText(int drops, bool cs2Locked) =>
        Loc.F("The phone connection keeps dropping: {0} times in 10 minutes.", drops) + " " + Loc.F("{0} stay blocked while it's away.", BlockedText(cs2Locked));

    /// <summary>The phone's protection went away: the alarm (toast, and the sound with CS2 open). Never for an IP change.</summary>
    public static bool DropAlarm(bool wasProtected, bool protectedNow, bool changingIp) => wasProtected && !protectedNow && !changingIp;

    /// <summary>The trusted connection stays trusted only while the report still sees that same connection.</summary>
    public static string TrustAfter(string verifiedKey, string candidateKey) => candidateKey != null && candidateKey == verifiedKey ? verifiedKey : null;

    /// <summary>A server row's Route with the game on the home network. "Off", not "Protection off": the Route column
    /// is 112 px and "Proteção desligada" ran under the Join pill on every row.</summary>
    public static string HomeRouteText(string effectiveMode) => Loc.T(effectiveMode == "off" ? "Off" : "Home IP");

    /// <summary>
    /// The top card when protection couldn't be put in place: what Windows said, then what to do (it was Windows' or .NET's words
    /// alone, on the first card of Connection, with no way on).
    /// </summary>
    public static string ProtectionErrorText(string error) =>
        Loc.F("{0} Turn protection off and on to try again. If it keeps failing, restart the app. The Log has the details.", EndSentence(error));

    /// <summary>A Checks row whose firewall rule didn't read back: what it is, then what puts it back.</summary>
    public const string RuleUnconfirmedText = "Rule not confirmed. Turn protection off and on again.";

    /// <summary>The protection error a toast already said (null once it cleared).</summary>
    string _protErrorSaid;

    /// <summary>True the first time a card shows this error, so its toast comes once and not on every check.</summary>
    public static bool SayOnce(ref string said, string now)
    {
        if (now == null || now == said) return false;
        said = now;
        return true;
    }

    /// <summary>A message as one sentence that ends with a full stop, so a next step can follow it.</summary>
    public static string EndSentence(string text)
    {
        var t = (text ?? "").Trim();
        return t.Length == 0 || t.EndsWith('.') || t.EndsWith('!') || t.EndsWith('?') ? t : t + ".";
    }

    void ApplyReport(GuardReport rep)
    {
        if (rep.Error != null && rep.Adapters.Count == 0)
        {
            SetHero("bad", Loc.T("Protection couldn't be applied"), ProtectionErrorText(rep.Error));
            // once for each new error, a toast too: its Report a problem button is the card's way on when trying again didn't help
            if (SayOnce(ref _protErrorSaid, rep.Error)) Toast(Loc.T("Protection couldn't be applied") + ": " + ProtectionErrorText(rep.Error), Tone.Error);
            return;
        }
        _protErrorSaid = null;
        var egressKey = Guard.KeyOf(rep.Egress);
        var egressChanged = egressKey != _lastEgressKey;
        var home = rep.Unprotected;   // No phone, or protection off: nothing is blocked, so a drop is no drop
        // Change IP (Android or the iPhone's guided one) drops the connection on purpose: no "dropped", no alarm, no "Protection is back"
        var quiet = _changingIp || _ipChangeQuiet;
        if (egressChanged && _lastEgressKey != null && !home && !quiet)
        {
            if (rep.Egress == null) Log.Warn("The phone connection dropped. " + (rep.KillSwitchOk ? $"Kill switch on: {Blocked(rep, lower: true)} blocked." : "The block isn't confirmed."));
            else Log.Ok($"Phone connection: {rep.Egress.Name} ({rep.Egress.LocalIp}).");
        }
        _lastEgressKey = egressKey;
        // The phone's connection went away (the cable, most often): until its IP answers again, it may be back with nothing through it
        if (rep.Candidate == null && _last?.Candidate != null) _droppedSinceAnswer = true;
        _last = rep;
        UpdateVpnCheck(rep);
        QualityOnReport(rep);
        // A connection that went away (or changed) loses its trust: back with the same adapter and DHCP lease, it is measured again
        // before CS2 traffic is let through it.
        _verifiedKey = TrustAfter(_verifiedKey, rep.CandidateKey);
        IphoneWatch(rep, home);   // an iPhone gone while protected: the app reconnects it over USB

        // Alert when protection drops (with a sound if CS2 is open).
        var protectedNow = ProtectionCheck.Holds(rep);
        var cs2WaitsNow = _s.LockCs2 && rep.Cs2LockOk == false;
        // No phone mode is your choice, not a drop: no alarm, and none when you go back to the phone either.
        if (home) { _wasProtected = false; _everProtected = false; }
        // Mid-change _wasProtected keeps what it was before: back with the new IP is no news, and not back after it, the alarm comes then
        else if (quiet) { }
        else if (DropAlarm(_wasProtected, protectedNow, quiet))
        {
            var safe = rep.KillSwitchOk && rep.FirewallProblem == null;
            var n = _dropSeries.Drop(DateTime.Now);
            switch (DropSeries.NoticeFor(n, safe))
            {
                case DropNotice.Full:
                    if (Steam.Cs2Running) NeedsYou(Tones.Kind.Alert);
                    ToastKind(NoticeKind.Protection, DropToast(DropReason(rep), safe, Cs2Locked(rep)), safe ? Tone.Warn : Tone.Error);
                    break;
                case DropNotice.Counter:
                    ToastKind(NoticeKind.Protection, DropCounterText(n, Cs2Locked(rep)), Tone.Warn);
                    _dropCounterShown = ToastText.Text;
                    break;
                default:
                    // the counter still on screen (at the bottom or above a newer toast) takes the new count; nothing new pops up
                    var counter = DropCounterText(n, Cs2Locked(rep));
                    if (RetextToast(_dropCounterShown, counter)) _dropCounterShown = counter;
                    break;
            }
        }
        // Back means the CS2 rule too when the CS2 lock is on: the bell and the toast wait for it, as the hero does
        else if (ResolvesProtection(_wasProtected, protectedNow, quiet, home, cs2WaitsNow, _backWaitsCs2) && _lastEgressKey != null && _everProtected && DropSeries.TellBack(_dropSeries.InSeries(DateTime.Now)))
            Toast(Loc.T("Protection is back."), true);
        if (protectedNow) _everProtected = true;
        // Protection is back (with or without its toast): the notice center marks the drops before it resolved; they stay, read
        // and its warnings on screen go: an error stays only until what it is about is solved
        if (ResolvesProtection(_wasProtected, protectedNow, quiet, home, cs2WaitsNow, _backWaitsCs2))
            try { ResolveToasts(NoticeKind.Protection); Notices.Resolve(NoticeKind.Protection); } catch (Exception ex) { Log.WarnOnce("notices-resolve", "The notice center missed a resolve (" + ex.Message + ")."); }
        _backWaitsCs2 = BackWaitsCs2(_wasProtected, _backWaitsCs2, protectedNow, quiet, home, cs2WaitsNow);
        if (!quiet) _wasProtected = protectedNow;

        FillEgressCombo(rep.Adapters);

        foreach (var srv in _servers)
        {
            if (home) { srv.Protected = null; srv.RouteText = HomeRouteText(rep.EffectiveMode); continue; }
            var ok = rep.RouteOk.TryGetValue(srv.Ip, out var r) && r && rep.KillSwitchOk;
            srv.Protected = rep.Egress == null ? (rep.KillSwitchOk ? null : false) : ok;
            srv.RouteText = Loc.T(rep.Egress == null ? (rep.KillSwitchOk ? "Blocked" : "Protection off") : ok ? "Protected" : !rep.KillSwitchOk ? "Block missing" : "Route failed");
        }

        TrackSteam(rep);
        DiagReport(rep);
        UpdateStatusUi();
        if (egressChanged || rep.CandidateKey != _measuredKey) _ = RefreshPublicIps();
    }

    /// <summary>
    /// Logs how Steam reaches Valve and when it reconnects. A "No Steam logon" mid-game
    /// lines up with one of these lines in the Log (that's the proof of the cause).
    /// </summary>
    void TrackSteam(GuardReport rep)
    {
        var link = rep.Steam;
        var path = !link.Connected ? "off" : rep.SteamOnEgress == true ? "egress" : rep.SteamOnEgress == false ? "home" : "?";
        // Only Steam through the phone (or Steam restarted, below) starts the count again: right after a cut Steam has no connection
        // for a moment ("off"), and counting from zero then cut it every minute without end, and without the warning
        if (path == "egress") (_steamCuts, _steamHomeSaid) = (0, false);
        // Steam on the home network with Valve's blocks already through the phone: its connections are cut, and it reconnects through
        // the phone. Turning protection on with Steam already connected, or Steam reconnecting during a Change IP, left it at home
        // Any game Steam runs (another Steam game, Remote Play's, the app's Idle and Achievements) counts as open, as CS2 and the locked
        // games do; Steam logging in (just started, or the PC just woke) waits without a warning, and is sent back once it is done
        var use = path == "home" && _s.SteamOnEgress && rep.SteamRoutesOk == true ? (_steamUseNow ?? ReadSteamUse)() : default;
        // Steam restarted (its steam.exe started at another time) starts the count again too: after a series that failed and its
        // warning, restarting Steam as asked left it on the other network with no cut and no warning until it was through the phone
        if (use.StartedAt is DateTime started)
        {
            if (_steamStartSeen is DateTime seen && seen != started) (_steamCuts, _steamHomeSaid) = (0, false);
            _steamStartSeen = started;
        }
        var gameOpen = use.GameOpen;
        var cut = SteamBackToPhone(_s.SteamOnEgress, path, rep.SteamRoutesOk, IpChanging || _command != null || use.LoggingIn, gameOpen, _steamCuts, _steamCutAt, DateTime.Now);
        // Not said while the app is about to send it back: Change IP does once its routes are back, and this does after a command
        // or a minute after the last try. Said once each time Steam is left on the other network
        var later = !cut && (IpChanging || SteamBackToPhone(_s.SteamOnEgress, path, rep.SteamRoutesOk, false, gameOpen, _steamCuts, null, DateTime.Now));
        if (path == "egress" && path != _steamPath) Log.Ok($"Steam is connected to Valve through the phone ({rep.Egress?.LocalIp}).");
        else if (path == "home" && !cut && !later && !_steamHomeSaid)
        {
            _steamHomeSaid = true;
            Log.Warn($"Steam is connected to Valve through another network ({string.Join(", ", link.LocalIps)}), not the phone connection. Restart Steam before playing.");
            if (_s.SteamOnEgress) Toast(Loc.T("Steam is on another network: restart it (or switch account) before playing, or you'll get kicked with \"No Steam logon\"."), false);
        }
        if (cut)
        {
            (_steamCuts, _steamCutAt) = (_steamCuts + 1, DateTime.Now);
            var n = Net.ResetLink(link);
            Diag.Write("steam-back-to-phone", new { connections = n, total = link.Keys.Count, cuts = _steamCuts });
            Log.Info($"Steam is connected to Valve through another network ({string.Join(", ", link.LocalIps)}), not the phone connection: closed {Fmt.CountEn(n, "Steam connection")} so it reconnects through the phone.");
        }
        _steamPath = path;
        // Said on screen too, once a series: Steam drops for a few seconds (friends, a download), and the Log alone hid why
        if (cut && _steamCuts == 1) Toast(Loc.T("Steam was connected through your home network: it reconnects through the phone now."), Tone.Info);
    }

    /// <summary>What Steam is doing now that keeps its connections: a game open, or logging in (<see cref="ReadSteamUse"/>), and when its steam.exe started (null when not read).</summary>
    public readonly record struct SteamUse(bool GameOpen, bool LoggingIn, DateTime? StartedAt = null);

    /// <summary>Tests only: what Steam is doing, instead of this PC's (<see cref="ReadSteamUse"/>).</summary>
    Func<SteamUse> _steamUseNow = null;
    /// <summary>When the PC last woke from sleep: Steam logs in again then.</summary>
    DateTime? _resumedAt;

    SteamUse ReadSteamUse()
    {
        var appGames = _games?.Sessions.Any(g => g.State is GameRunState.Running or GameRunState.Starting) == true;
        var started = SteamStartedAt();
        return new(SteamGameOpen(Steam.Cs2Running, Guard.OtherGamesOpen().Count, SteamRunningAppId(), appGames),
            SteamLoggingIn(started, _resumedAt, DateTime.Now), started);
    }

    /// <summary>
    /// A game keeps Steam's connections: CS2, Dota 2 or Deadlock (<paramref name="lockedGames"/>), any game Steam says runs
    /// (<paramref name="steamRunningAppId"/>: another Steam game, one streamed by Remote Play), or the app's own Idle and Achievements.
    /// </summary>
    public static bool SteamGameOpen(bool cs2, int lockedGames, uint steamRunningAppId, bool appGames) =>
        cs2 || lockedGames > 0 || steamRunningAppId != 0 || appGames;

    /// <summary>Steam is still logging in: started, or the PC woke, less than <see cref="SteamLogonTime"/> ago.</summary>
    public static bool SteamLoggingIn(DateTime? steamStarted, DateTime? resumedAt, DateTime now) =>
        steamStarted is DateTime s && now >= s && now - s < SteamLogonTime || resumedAt is DateTime r && now >= r && now - r < SteamLogonTime;

    public static readonly TimeSpan SteamLogonTime = TimeSpan.FromMinutes(2);

    /// <summary>The game Steam says runs now (RunningAppID in the user's Steam key; 0 = none, or not read).</summary>
    static uint SteamRunningAppId()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return k?.GetValue("RunningAppID") is int id ? unchecked((uint)id) : 0;
        }
        catch { return 0; }
    }

    /// <summary>When this session's steam.exe started (the oldest; null with none, or when Windows doesn't say).</summary>
    static DateTime? SteamStartedAt()
    {
        DateTime? first = null;
        foreach (var p in SessionProcesses.Named(Steam.ProcessName))
            using (p)
                try { var t = p.StartTime; if (first is not DateTime f || t < f) first = t; } catch { }
        return first;
    }

    /// <summary>Times in a row Steam was sent back to the phone while it stayed on another network (0 once it is through the phone), and the last time.</summary>
    int _steamCuts;
    DateTime? _steamCutAt;
    /// <summary>Steam on another network was said (Log and toast) since it was last through the phone, or restarted.</summary>
    bool _steamHomeSaid;
    /// <summary>When the steam.exe last read started: another time means Steam restarted, and the count starts again.</summary>
    DateTime? _steamStartSeen;

    /// <summary>
    /// Steam is on another network than the phone with Steam through the phone on, and Valve's blocks already go through the phone
    /// (<paramref name="steamRoutesOk"/>): cutting its connections makes it reconnect through the phone. Not while Change IP or another
    /// command runs (<paramref name="busy"/>: Change IP cuts them itself once the routes are back), not with a game open (Steam
    /// reconnecting in a match is the "No Steam logon" kick: Join asks then), and at most once a minute, 3 times in a row.
    /// </summary>
    public static bool SteamBackToPhone(bool steamOnEgress, string path, bool? steamRoutesOk, bool busy, bool gameOpen, int cutsInRow, DateTime? lastCut, DateTime now) =>
        steamOnEgress && path == "home" && steamRoutesOk == true && !busy && !gameOpen && cutsInRow < SteamCutsInRow
        && (lastCut is not DateTime at || now - at >= SteamCutEvery || now < at);

    public const int SteamCutsInRow = 3;
    public static readonly TimeSpan SteamCutEvery = TimeSpan.FromMinutes(1);

    void UpdateStatusUi()
    {
        UpdateLeakCard();
        RefreshBlocked();   // the blocked server's "how long ago"
        var rep = _last;
        if (rep == null) return;
        TrackPhoneDrop(rep);
        var n = _servers.Select(s => s.Ip).Distinct().Count();
        var routesOk = rep.RouteOk.Values.Count(v => v);
        if (rep.Unprotected) { HomeStatusUi(rep, n); return; }

        _cFirewall.Ok = rep.FirewallProblem == null;
        _cFirewall.Detail = rep.FirewallProblem ?? Loc.T("On");
        _cKill.Ok = n == 0 ? null : rep.KillSwitchOk;
        _cKill.Detail = n == 0 ? Loc.T("No servers added yet") : rep.KillSwitchOk ? (n == 1 ? Loc.T("1 IP blocked on the home network") : Loc.F("{0} IPs blocked on the home network", n)) : Loc.T(RuleUnconfirmedText);
        var waiting = rep.Egress == null && rep.KillSwitchOk && rep.FirewallProblem == null;
        _cEgress.Ok = rep.Egress != null ? true : waiting || n == 0 ? null : false;
        _cEgress.Waiting = waiting;
        _cEgress.Detail = rep.Egress != null
            ? $"{(rep.Egress.IsPhone || rep.Egress.IsUsbNet || rep.Egress.IsWifi ? rep.Egress.Kind : rep.Egress.Name)} · {rep.Egress.LocalIp}" + (rep.Egress.IsWifi && rep.Egress.Ssid != null ? $" · {rep.Egress.Ssid}" : "")
            : rep.Distrust == Distrust.Unchecked ? Loc.F("{0}: checking its public IP…", rep.Candidate?.Name ?? Loc.T("Phone"))
            : rep.Distrust == Distrust.PhoneWifi ? Loc.T("Blocked while the phone's Wi-Fi is on")
            : rep.Distrust == Distrust.SameIp ? Loc.T("Blocked: same IP as your home IP")
            : rep.Distrust == Distrust.NoHome ? Loc.T("Blocked: your home IP hasn't been measured yet")
            : rep.Distrust == Distrust.Unconfirmed ? Loc.T("Blocked: mobile data not confirmed")
            : rep.EgressProblem ?? Loc.T("Waiting for the phone");
        // The square comes from the same branch as the text: never green next to "Not locked yet". Amber, not red: on a first run
        // that is the normal state, and red would fail the leak test before the phone was ever connected.
        var notLockedYet = _s.LockCs2 && !PhoneKnown && rep.Egress == null;
        _cCs2.Ok = !_s.LockCs2 || notLockedYet ? null : rep.Cs2LockOk;
        _cCs2.Waiting = notLockedYet;
        _cCs2.Detail = !_s.LockCs2 ? Loc.T("Turned off in Settings")
            : notLockedYet ? Loc.T(Cs2NotLockedYet)
            : rep.Cs2LockOk == null ? Loc.T("Couldn't find cs2.exe (open CS2 once)")
            // The lock went on a CS2 without Valve's signature (none was signed): it holds, and Checks says which one
            : rep.Cs2LockOk == true && Steam.Cs2Unsigned != null ? Loc.T("CS2 isn't signed by Valve: the lock uses the CS2 in your Steam library")
            : rep.Cs2LockOk == true ? (rep.Egress != null ? Loc.T("CS2 only goes out through the phone") : Loc.T("CS2 blocked until you connect the phone")) : Loc.T(RuleUnconfirmedText);
        _cRoutes.Ok = n == 0 || waiting ? null : rep.Egress != null && routesOk == n;
        _cRoutes.Waiting = n > 0 && waiting;
        _cRoutes.Detail = n == 0 ? Loc.T("No servers added yet") : waiting ? Loc.T("Waiting for the phone (safe)") : Loc.F("{0} of {1}", routesOk, n);
        var same = _egressPublic != null && _homePublic != null && _egressPublic == _homePublic;
        _cDiff.Ok = _egressPublic == null || _homePublic == null ? null : !same;
        _cDiff.Detail = _egressPublic == null ? Loc.T("Waiting for the phone's IP") : _homePublic == null ? Loc.T("No home network to compare") : same ? Loc.T("Same IP: the phone is sharing your Wi-Fi") : Loc.T("Yes");
        _cSteam.Ok = Steam.IsRunning && _steamLog.Online == false ? false
            : !SteamReady ? null
            : !_s.SteamOnEgress || rep.Egress == null ? null
            // Over UDP the TCP table doesn't show the connection: the Steam log plus the Valve routes count instead.
            : !rep.Steam.Connected && Steam.IsRunning && _steamLog.Online == true ? rep.SteamRoutesOk
            : rep.SteamOnEgress;
        _cSteam.Detail = Steam.IsRunning && _steamLog.Online == false ? Loc.F("No Valve session since {0}: joining now gets you kicked", $"{_steamLog.LastDrop:HH:mm:ss}")
            : !SteamReady ? Loc.T("Reconnecting after the IP change")
            : !_s.SteamOnEgress ? Loc.T("Turned off in Settings")
            : rep.Egress == null ? Loc.T("Waiting for the phone")
            : !rep.Steam.Connected && Steam.IsRunning && _steamLog.Online == true ? Loc.T("Connected over UDP (the Valve route goes through the phone)")
            : !rep.Steam.Connected ? (Steam.IsRunning ? Loc.T("Steam not connected to Valve") : Loc.T("Steam closed"))
            : rep.SteamOnEgress == true ? (rep.SteamRoutesOk == false ? Loc.T("Connected through the phone (Valve routes not confirmed yet)") : Loc.T("Connected through the phone, like CS2"))
            : Loc.T("Connected through the home network: restart Steam (or switch account) before playing");

        if (rep.EffectiveMode == "all")
        {
            _cPc.Ok = rep.Egress == null ? null : rep.FullModeOk;
            _cPc.Detail = rep.FullModeOk ? (_s.Mode == "all" ? Loc.T("Whole PC, DNS and IPv6 through the phone (IPv6 blocked)") : Loc.T("CS2 open: whole PC, DNS and IPv6 through the phone (IPv6 blocked)"))
                : rep.Egress == null ? Loc.T("Waiting for the phone") : FullModeProblem(rep);
        }
        else (_cPc.Ok, _cPc.Detail) = RestOfPc(rep);

        // Under the dropdown: only what the Status text, the Phone box and Checks don't already say.
        // A specific adapter problem, and the note that explains why a hotspot lock blocks other networks.
        var egressNote = rep.Egress == null && rep.Candidate == null ? rep.EgressProblem : null;
        var wifiLock = !string.IsNullOrEmpty(_s.EgressSsid)
            ? (egressNote == null ? Loc.F("Only valid on the hotspot \"{0}\"", NetShown(_s.EgressSsid)) : Loc.F("only valid on the hotspot \"{0}\"", NetShown(_s.EgressSsid)))
            : null;
        // Hide usernames: the network names (and an IP) in the adapter's problem too, as in Checks
        var egressLine = ChecksView.Hidden(string.Join(" · ", new[] { egressNote, wifiLock }.Where(s => !string.IsNullOrEmpty(s))), HideLogins, NetworkNames());
        EgressDetail.Text = egressLine;
        EgressDetail.Visibility = egressLine.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        PcRouteText.Text = PcRouteLine(rep, _s.Mode == "all");

        // Hero
        var held = n == 0 || rep.KillSwitchOk ? "warn" : "bad";
        var cs2Off = _s.LockCs2 && rep.Cs2LockOk == false;
        // Where it would say "Protected", it says that mobile data can't be confirmed (nothing is blocked for it)
        var unconfirmed = MobileUnconfirmedNow(rep);
        if (unconfirmed != _unconfirmedSaid) { _unconfirmedSaid = unconfirmed; if (unconfirmed) Log.Warn(UnconfirmedLog); }
        // ... nor when the home IP standing in for a home network is old (MobileUnprovenNow): no "Protected", nothing blocked for it
        var unproven = unconfirmed || MobileUnprovenNow(rep);
        void Good(string title, string sub)
        {
            if (!unproven) { SetHero("good", title, sub); return; }
            var (warnTitle, warnSub) = UnconfirmedHero();
            SetHero("warn", warnTitle, warnSub);
        }
        if (rep.FirewallProblem != null)
            SetHero("bad", Firewall.IssueTitle(rep.FirewallIssue), rep.FirewallProblem + ". " + FirewallHint(rep.FirewallIssue, Loc.T("nothing is blocked if the phone drops")));
        else if (rep.Distrust == Distrust.Unchecked)
        {
            var (title, sub) = UncheckedStatus(rep, NoAnswerTooLong(_noAnswerSince, DateTime.Now), n, Cs2Locked(rep));
            SetHero(held, title, sub);
        }
        else if (rep.Distrust == Distrust.NoHome)
            SetHero(held, Loc.T("Home IP not known yet"), NoHomeSub(Blocked(rep), VpnIsDefault(rep)));
        else if (rep.Distrust == Distrust.Unconfirmed)
            SetHero(held, UnconfirmedHero().Title, UnconfirmedBlockedSub(Blocked(rep)));
        else if (rep.Distrust == Distrust.PhoneWifi && !same)
            SetHero(held, Loc.T("Phone Wi-Fi is on"),
                Loc.F("{0} are blocked. With Wi-Fi on, the phone may share your home network instead of mobile data: turn it off under Phone.", Blocked(rep)));
        else if (rep.Distrusted || same)
            SetHero(held, Loc.T("Your IP is the same as your home IP"),
                Loc.F("{0} are blocked until the IP is different. The phone is sharing your home Wi-Fi, or the PC went back to the router. Turn off the phone's Wi-Fi under Phone.", Blocked(rep)));
        else if (rep.Egress == null && !PhoneKnown)
            // With protection on, the title says what it waits for (beside Turn off protection, "Protection off" would read as a contradiction)
            SetHero("warn", _protOn ? Loc.T("Waiting for the phone") : Loc.T("Protection off"), WaitingSub(_protOn, _s.LockCs2));
        else if (rep.Egress == null && rep.EgressProblem != null)
            SetHero(held, Loc.T("You left the phone's network"), rep.EgressProblem + " " + Loc.F("{0} are blocked until you are back on the hotspot.", Blocked(rep)));
        else if (rep.Egress == null)
            SetHero(n == 0 ? "idle" : held, Loc.T("Phone disconnected"),
                n == 0 ? (string.IsNullOrEmpty(_s.EgressSsid)
                    ? Loc.T("Plug in your phone with USB and turn on USB tethering. First time? Press Phone setup.")
                    : Loc.T("Connect the phone to its Wi-Fi hotspot."))
                : rep.KillSwitchOk ? DisconnectedSafe(Cs2Locked(rep))
                    + (rep.EffectiveMode == "servers" ? " " + Loc.T("The rest of the PC works as usual.") : "")
                : Loc.T("The block on your servers isn't confirmed, so they could see your home IP. Don't join until Checks are green."));
        else if (rep.EffectiveMode == "all" && rep.FullModeOk && (n == 0 || rep.KillSwitchOk) && !cs2Off)
            Good(_s.Mode == "all" ? Loc.T("Protected · whole PC") : Loc.T("Protected · whole PC (CS2 open)"), Loc.T("The PC's traffic and DNS go out through the phone, and IPv6 is blocked. CS2 and your servers only see the phone's IP."));
        else if (rep.EffectiveMode == "all" && !rep.FullModeOk)
            SetHero(held, Loc.T("Whole PC hasn't switched over"), FullModeProblem(rep) + "." + (n > 0 && rep.KillSwitchOk ? " " + Loc.T("Servers on your Servers page are still protected.") : "") + " " + Loc.T("Check the Log."));
        else if (n == 0)
            SetHero("idle", Loc.T("Ready"), _s.GameMode
                ? Loc.T("The phone is connected. While CS2 is open, the whole PC goes through the phone and every server sees its IP.")
                : Loc.T("The phone is connected. Add servers on the Servers page, or pick \"Whole PC\" under What goes through the phone."));
        else if (rep.KillSwitchOk && routesOk == n && !cs2Off)
            Good(Loc.T("Protected"), ProtectedText(rep));
        else if (!rep.KillSwitchOk)
            SetHero("bad", Loc.T("Protection incomplete"), Loc.T("The firewall block was not confirmed, so servers on your Servers page could see your home IP. Check the Log."));
        else
            SetHero("warn", Loc.T("Protection incomplete"), cs2Off ? Loc.T("Your servers are protected, but the CS2 rule was not confirmed. Check the Log.") : Loc.F("Only {0} of {1} routes confirmed. Another VPN may be interfering.", routesOk, n));

        ShowIps();
        UpdatePhoneCheck();
        PhoneNotInUse();
        UpdateProtectionButtons();
        ServerCount.Text = ServerCountText(_servers.Count, n, _servers.All(s => s.Protected == true));
        ServersEmpty.Visibility = _servers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueryBtn.IsEnabled = CopyBtn.IsEnabled = ServerSearch.IsEnabled = _servers.Count > 0;
        ServerHeader.Visibility = _servers.Count == 0 ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>
    /// Something the app put in place would stay after it closes: the block on your servers or the CS2 lock. With protection off
    /// and in No phone mode there is nothing to turn off.
    /// </summary>
    bool ProtectionArmed => !_restored && _protOn && _last != null && !_last.Unprotected
        && ((_servers.Count > 0 && _last.KillSwitchOk) || (_s.LockCs2 && _last.Cs2LockOk == true));

    /// <summary>No phone mode with the phone plugged in: the Phone box says it isn't used instead of "Ready to change IP".</summary>
    void PhoneNotInUse()
    {
        if (_s.NoPhone && _phone?.Ready == true) SetPhone(Ui.Faint, Loc.T("Phone not in use"), _phone.Summary + " · " + Loc.T("No phone mode is on"));
    }

    /// <summary>
    /// Where the rest of the PC goes (game only and no phone), named for what the adapter is: the phone's adapter (protected, still
    /// being checked, or any phone adapter Windows has) is never called the home network.
    /// </summary>
    public static (bool? Ok, string Detail) RestOfPc(GuardReport rep)
    {
        var pc = rep.Adapters.FirstOrDefault(a => a.Index == rep.PcDefaultIndex);
        if (pc == null && rep.PcDefaultName is null or "—") return (null, Loc.T("No internet connection right now"));
        var name = pc?.Name ?? rep.PcDefaultName;
        if (PcOnPhone(rep)) return (rep.Unprotected ? null : false, Loc.F("The whole PC is using the phone ({0}): mobile data", name));
        return (rep.Unprotected || rep.Egress == null ? null : true, Loc.F("Home network: {0}", name));
    }

    /// <summary>
    /// The line under What goes through the phone. Whole PC says everything goes out through it only while that is so: a trusted phone, or
    /// its routes held after an update. Until then the rest of the PC is wherever Windows sends it, and the line says that.
    /// </summary>
    public static string PcRouteLine(GuardReport rep, bool always) =>
        rep.EffectiveMode != "all" || rep.Egress == null && !rep.WholePcHeld ? RestOfPc(rep).Detail
        : always ? Loc.T("Everything, including Steam, goes out through the phone.") : Loc.T("While CS2 is open, the whole PC goes out through the phone.");

    /// <summary>
    /// The adapter Windows uses for the rest of the PC is the phone's (HomeIsPhone), and there is an internet connection at all:
    /// RestOfPc, Status with protection off, the IP box and Change IP read it.
    /// </summary>
    public static bool PcOnPhone(GuardReport rep) =>
        !(rep.PcDefaultName is null or "—" && !rep.Adapters.Any(a => a.Index == rep.PcDefaultIndex)) && HomeIsPhone(rep);

    /// <summary>Protection off or No phone: whether anything is blocked. The Regions block stays in every state.</summary>
    /// <summary>
    /// The regions the Firewall blocks now: the ones turned off, only while the Regions rule is in place. With CS2 not
    /// found (no rule written) Connection said "only the regions you turned off are blocked" while Regions said "block not on".
    /// </summary>
    public static int BlockingNow(int turnedOff, bool ruleOn, string error) => ruleOn && error == null ? turnedOff : 0;

    /// <summary>
    /// What stays blocked with protection off: the regions turned off and the servers that banned the IP they see now
    /// (<paramref name="bannedServers"/>, only while their rule is in place).
    /// </summary>
    public static string NothingBlocked(int blockedRegions, int bannedServers) => (blockedRegions > 0, bannedServers > 0) switch
    {
        (true, true) => Loc.T("only the regions you turned off and the servers that banned your IP are blocked"),
        (true, false) => Loc.T("only the regions you turned off are blocked"),
        (false, true) => Loc.T("only the servers that banned your IP are blocked"),
        _ => Loc.T("nothing is blocked"),
    };

    /// <summary>
    /// Protection off or No phone: what servers see. Usually the home IP; with the whole PC on the phone (no other connection, or
    /// Windows picked it) they see the phone's, but nothing holds the home IP back if it drops.
    /// </summary>
    public static string OffSeen(bool pcOnPhone, int blockedRegions, int bannedServers) => pcOnPhone
        ? Loc.F("The whole PC is using the phone, so CS2 and every server see its IP, but if the phone drops they see your home IP: {0}.", NothingBlocked(blockedRegions, bannedServers))
        : Loc.F("CS2 and every server see your home IP, and {0}.", NothingBlocked(blockedRegions, bannedServers));

    /// <summary>
    /// The Phone connection row with protection off (always grey): not in use, and whether the phone is ready for when it is on.
    /// <paramref name="kind"/> null = no phone connection.
    /// </summary>
    public static string OffPhoneRow(string kind, string localIp, bool ready, Distrust distrust) =>
        kind == null ? Loc.T("Not in use: protection is off")
        : ready ? Loc.F("Ready ({0} · {1}): not in use while protection is off", kind, localIp)
        : distrust == Distrust.Unchecked ? Loc.F("{0} · {1} · checking its IP…", kind, localIp)
        : distrust != Distrust.None ? Loc.F("Not in use: protection is off. {0}", DistrustText.Of(distrust))
        : Loc.F("{0} · {1} · not in use: protection is off", kind, localIp);

    /// <summary>The Routes row with protection off: servers, not IPs (two servers can share one IP).</summary>
    public static string RoutesOffText(int servers) => servers == 1 ? Loc.T("Off: 1 server sees your home IP") : Loc.F("Off: {0} servers see your home IP", servers);

    /// <summary>
    /// Protection off, or No phone mode: nothing is protected, and the page says so plainly. With protection off the phone is still
    /// checked, so Status says whether it is ready for when you turn protection on.
    /// </summary>
    void HomeStatusUi(GuardReport rep, int n)
    {
        var off = rep.EffectiveMode == "off";
        var Off = off ? Loc.T("Off: protection is off") : Loc.T("Off: no phone mode");
        _cFirewall.Ok = rep.FirewallProblem == null;
        _cFirewall.Detail = rep.FirewallProblem ?? Loc.T("On (it enforces the Regions block)");
        foreach (var c in new[] { _cKill, _cEgress, _cRoutes, _cDiff, _cQuality, _cCs2, _cSteam })
        {
            c.Ok = null;
            c.Waiting = false;
            c.Detail = Off;
        }
        _cRoutes.Detail = n == 0 ? Off : RoutesOffText(_servers.Count);
        var phoneReady = PhoneReadyOff(rep);
        if (off)
        {
            // The phone, as it would be used: checked here so Turn on protection trusts it at once. Grey with protection off
            // (red there didn't make sense): red is only for a problem while protection is on. The text says how it stands.
            _cEgress.Ok = null;
            _cEgress.Waiting = false;
            _cEgress.Detail = OffPhoneRow(rep.Candidate?.Kind, rep.Candidate?.LocalIp, phoneReady, rep.Distrust);
            var same = _egressPublic != null && _homePublic != null && _egressPublic == _homePublic;
            _cDiff.Ok = _egressPublic == null || _homePublic == null || same ? null : true;
            _cDiff.Detail = _egressPublic == null ? Loc.T("Waiting for the phone's IP") : _homePublic == null ? Loc.T("No home network to compare") : same ? Loc.T("Same IP: the phone is sharing your Wi-Fi") : Loc.T("Yes");
        }
        _cPc.Ok = null;
        _cPc.Detail = RestOfPc(rep).Detail;
        EgressDetail.Text = "";
        EgressDetail.Visibility = Visibility.Collapsed;
        var onPhone = PcOnPhone(rep);
        PcRouteText.Text = onPhone ? RestOfPc(rep).Detail : Loc.F("Everything stays on: {0}", rep.PcDefaultName);
        var regions = BlockingNow(_s.BlockedRegions?.Count ?? 0, _cs2Regions?.RuleOn == true, _cs2Regions?.Error);
        if (rep.FirewallProblem != null)
            SetHero("bad", Firewall.IssueTitle(rep.FirewallIssue), rep.FirewallProblem + ". " + FirewallHint(rep.FirewallIssue, Loc.T("the Regions block does nothing")));
        else if (off)
            SetHero(OffHeroKind(_s.UseWithProtectionOff), OffHeroTitle(_s.UseWithProtectionOff),
                (_s.UseWithProtectionOff ? Loc.T("Use the app with protection off is on: Servers, Join and Log in use your home connection.") + " " : "")
                + OffSeen(onPhone, regions, _bannedIpBlocked) + " " + Loc.T("Accounts, Configs, Profiles and Regions work as usual.") + " "
                + (phoneReady ? Loc.F("The phone is ready ({0}): turn protection on to play through it.", _egressPublic)
                    : rep.Candidate != null ? Loc.T("The phone is connected: its IP is being checked.")
                    : Loc.T("To play through the phone, connect it, then turn protection on.")));
        else
            SetHero("warn", Loc.T("Not protected · no phone"),
                Loc.T("You picked No phone.") + " " + OffSeen(onPhone, regions, _bannedIpBlocked) + " " + Loc.T("Accounts, Configs, Profiles and Regions work as usual.") + " " + Loc.T("To protect again, pick another option under What goes through the phone, then turn protection on."));
        ShowIps();
        UpdatePhoneCheck();
        PhoneNotInUse();
        UpdateProtectionButtons();
        ServerCount.Text = ServerCountText(_servers.Count, n, false, notAsked: !OnHome);
        ServersEmpty.Visibility = _servers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueryBtn.IsEnabled = CopyBtn.IsEnabled = ServerSearch.IsEnabled = _servers.Count > 0;
        ServerHeader.Visibility = _servers.Count == 0 ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>
    /// Protection off. With "Use the app with protection off" on, the app joins servers on the home connection, so the top bar and
    /// the Status box say it in red and keep saying it: every server sees the home IP. Without it, a quiet grey "Protection off".
    /// </summary>
    public static string OffHeroKind(bool useWithOff) => useWithOff ? "bad" : "idle";

    /// <summary>
    /// The line under Servers' title: "12 servers on 2 IPs", and " · all protected" when every server's route is
    /// confirmed through the phone. Empty with no servers.
    /// </summary>
    public static string ServerCountText(int servers, int ips, bool allProtected, bool notAsked = false) => servers == 0 ? ""
        : Loc.F("{0} on {1}", Fmt.Count(servers, "server"), Fmt.Count(ips, "IP")) + (allProtected ? " · " + Loc.T("all protected")
        // With protection off the servers aren't asked over the home network, so 22 rows of "No name yet" read as broken
        : notAsked ? " · " + Loc.T("names, players and ping show once protection is on") : "");
    public static string OffHeroTitle(bool useWithOff) => useWithOff ? Loc.T("Home IP: servers see it") : Loc.T("Protection off");

    /// <summary>Whole PC mode: what isn't confirmed yet (routes, DNS or IPv6).</summary>
    static string FullModeProblem(GuardReport rep)
    {
        var left = new List<string>();
        if (!rep.FullRoutesOk) left.Add(Loc.F("the rest of the PC is still on {0}", rep.PcDefaultName));
        if (rep.DnsOk != true) left.Add(Loc.T("DNS isn't confirmed through the phone"));
        if (rep.Ipv6Ok != true) left.Add(Loc.T("the IPv6 block isn't confirmed"));
        var text = left.Count == 0 ? Loc.T("Not confirmed yet") : string.Join(", ", left);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>
    /// A phone connection was checked on this PC. Until then the CS2 lock isn't armed (Guard), so nothing is protected yet.
    /// A phone connected now counts as seen too: the same rule as the Guard. An IP history from before beta.6 already set PhoneSeen
    /// at start (the settings migration); an IP measured this session without trust (home IP not known yet) doesn't arm the lock, so
    /// it doesn't count here either. The demo's made-up history still counts, as before.
    /// </summary>
    bool PhoneKnown => _s.PhoneSeen || _last?.Egress != null || (_demo && _history.Count > 0);

    /// <summary>The "Protected" line, for the mode you picked: Whole PC while CS2 is open covers every server, Game only your list.</summary>
    string ProtectedText(GuardReport rep)
    {
        var cs2Later = _s.LockCs2 && rep.Cs2LockOk == null;
        if (_s.GameMode)
            return Loc.T("While CS2 is open, every server sees the phone's IP, not only your list.") + " "
                + (cs2Later ? Loc.T("CS2 itself gets locked once you open it.") : Loc.F("If the phone drops, {0} are blocked.", Blocked(rep, lower: true)));
        return cs2Later
            ? Loc.T("Servers on your Servers page only see the phone's IP. CS2 itself gets locked once you open it.")
            : Loc.T("Servers on your Servers page only see the phone's IP. If the phone disconnects, they are blocked.");
    }

    /// <summary>What the kill switch holds back right now: CS2 is only named when its own rule is on.</summary>
    string Blocked(GuardReport rep, bool lower = false) => BlockedText(Cs2Locked(rep), lower);

    /// <summary>The CS2 lock is on and confirmed: CS2 can't go out from home.</summary>
    bool Cs2Locked(GuardReport rep) => _s.LockCs2 && rep?.Cs2LockOk == true;

    public static string BlockedText(bool cs2Locked, bool lower = false) => cs2Locked ? (lower ? Loc.T("servers and CS2") : Loc.T("Servers and CS2")) : lower ? Loc.T("your servers") : Loc.T("Your servers");

    /// <summary>
    /// The Status line while no phone was ever checked on this PC. Until then the CS2 lock isn't armed (Guard), so with protection on
    /// only your servers wait for the phone: CS2 itself still reaches any other server from home.
    /// </summary>
    public static string WaitingSub(bool protOn, bool lockCs2) => protOn
        ? Loc.T("Your servers wait for the phone, so your home IP can't reach them.") + (lockCs2 ? " " + Loc.T("CS2 isn't locked until the app has checked a phone once: don't open it yet.") : "") + " " + Loc.T("Press Phone setup to walk through it.")
        : Loc.T("If you open CS2 now, servers see your home IP. Set up the phone first: press Phone setup to walk through it.");

    /// <summary>The CS2 lock row of Checks before a phone was ever checked (amber: nothing is wrong, it just isn't armed yet).</summary>
    public const string Cs2NotLockedYet = "Not locked until a phone is checked once";

    /// <summary>
    /// 1.2.0. The protection notices (the phone dropped, protection on without a phone) are over: protected now and not before, not in
    /// the middle of an IP change (it drops on purpose), and not in No phone mode (no protection to come back).
    /// </summary>
    /// <para><paramref name="cs2Waits"/>: the CS2 lock is on and its rule isn't confirmed, so it isn't back yet; <paramref name="waitedCs2"/>:
    /// the connection came back earlier with that rule unconfirmed, so it is back when the rule is.</para>
    public static bool ResolvesProtection(bool wasProtected, bool protectedNow, bool quiet, bool home, bool cs2Waits = false, bool waitedCs2 = false) =>
        protectedNow && (!wasProtected || waitedCs2) && !quiet && !home && !cs2Waits;

    /// <summary>The connection is back but the CS2 rule isn't confirmed yet: protection is back only when it is (kept through an IP change).</summary>
    public static bool BackWaitsCs2(bool wasProtected, bool waitedCs2, bool protectedNow, bool quiet, bool home, bool cs2Waits) =>
        !home && (quiet ? waitedCs2 : protectedNow && cs2Waits && (!wasProtected || waitedCs2));

    bool _backWaitsCs2;

    /// <summary>
    /// The phone dropped with the block confirmed. CS2's traffic is said blocked only when CS2 is locked too: without it CS2 goes out
    /// from home. No absolute promise ("your IP can't leak"): what was blocked, and why.
    /// </summary>
    /// <summary>
    /// Why protection went away, for the alarm: Windows Firewall that stopped enforcing the rules (its service, a profile, a group
    /// policy) while the phone is still there is no "phone connection dropped".
    /// </summary>
    public static string DropReason(GuardReport rep) => rep.FirewallProblem != null ? rep.FirewallProblem.TrimEnd('.') + "." : rep.EgressProblem;

    public static string DropToast(string problem, bool safe, bool cs2Locked) =>
        (problem ?? Loc.T("The phone connection dropped.")) + " "
        + (!safe ? Loc.T("The block isn't confirmed: don't join a server, check the Log.")
            : cs2Locked ? Loc.F("{0} are now blocked.", BlockedText(false)) + " " + Loc.T("CS2 traffic was blocked to protect your home IP.")
            : Loc.F("{0} are now blocked.", BlockedText(cs2Locked)));

    /// <summary>Status with the phone gone and the block confirmed: "You're safe" only when CS2 is locked too.</summary>
    public static string DisconnectedSafe(bool cs2Locked) =>
        cs2Locked ? Loc.F("You're safe: {0} wait for the phone (USB cable or Wi-Fi hotspot).", BlockedText(true, lower: true)) : Loc.F("{0} wait for the phone (USB cable or Wi-Fi hotspot).", BlockedText(false));

    /// <summary>The leak test passed. With no phone it names only what is really blocked, and says when CS2 isn't locked yet.</summary>
    public static string LeakOkText(string phoneIp, string blockedLower, bool cs2NotLockedYet) =>
        phoneIp != null ? Loc.F("No leaks. Servers see {0}.", phoneIp)
        : Loc.F("No leaks: {0} are blocked until you connect the phone.", blockedLower) + (cs2NotLockedYet ? " " + Loc.T("CS2 isn't locked until the app has checked a phone once.") : "");

    /// <summary>The Status box as the protection state wants it; an IP change in progress is drawn over it (ShowProgress).</summary>
    (string Kind, string Title, string Sub) _heroWanted = ("idle", Loc.T("Checking the connection…"), Loc.T("One moment."));
    string _changingTitle;

    /// <summary>
    /// A new phone IP drops you from the server only when CS2 goes out through the phone now: protection on, or the whole PC on the
    /// phone with protection off (no home network, or Save mobile data off). Otherwise CS2 stays on the home connection.
    /// </summary>
    public static bool ChangeDrops(bool protectedNow, bool pcOnPhone) => protectedNow || pcOnPhone;

    bool IpChangeDrops => ChangeDrops(_protOn && _last?.Unprotected != true, _last != null && PcOnPhone(_last));

    /// <summary>The Status line while the IP changes.</summary>
    public static string ChangingSub(bool drops) => Loc.T("Mobile data goes off and on to get a new IP from your carrier.") + " "
        + (drops ? Loc.T("If you are on a server, you will drop.") : Loc.T("Servers see it once protection is on."));

    /// <summary>The Status line after the change, while the new IP is checked through the phone (it turns green after).</summary>
    public static string CheckingSub => Loc.T("The new IP is checked through the phone before your servers use it.");

    void SetHero(string kind, string title, string sub)
    {
        // The one gate in front of green (the Status box, the top bar, the tray's tip and the route all come from here): "Protected"
        // only over a report that read everything back, whichever path asked for it
        if (kind == "good") (kind, title, sub) = GreenOrWhy(kind, title, sub);
        _heroWanted = (kind, title, sub);
        if (kind == "good") { Telemetry.ProtectedNow(); if (!_demo) Telemetry.First("firstprot"); }   // 1.2.0: the first Protected ever, once
        if (_changingTitle != null)
            (kind, title, sub) = ("warn", _changingTitle, _changingTitle == Loc.T("Checking new IP…") ? CheckingSub : ChangingSub(IpChangeDrops));
        var (fg, bg, glyph, side) = kind switch
        {
            "good" => (Ui.Good, Ui.GoodSoft, "", Loc.T("Protected")),
            "bad" => (Ui.Bad, Ui.BadSoft, "", Loc.T("Attention")),
            "warn" => (Ui.Warn, Ui.WarnSoft, "", Loc.T("Phone disconnected")),
            _ => (Ui.Muted, (Brush)FindResource("Surface3"), "", Loc.T("Ready")),
        };
        HeroBadge.Background = bg;
        HeroIcon.Foreground = fg;
        HeroIcon.Text = glyph;
        _heroShown = (title, sub);
        HeroTitle.Text = Screen(title);
        HeroSub.Text = Screen(sub);
        ShowRoute(kind);
        SideDot.Fill = fg;
        // The top bar repeats the page state (only "Protected · …" gets shortened).
        SideState.Text = kind == "good" ? side : Screen(title);
        if (_tray != null) _tray.Tip = TrayTip(SideState.Text);
    }

    /// <summary>What green would cover isn't all read back: the Status box says what failed instead, and the Log says so once.</summary>
    ProtectionGap _greenHeld;

    (string Kind, string Title, string Sub) GreenOrWhy(string kind, string title, string sub)
    {
        var gap = ProtectionCheck.Gap(_last, _servers.Select(s => s.Ip).Distinct().Count(), _s.LockCs2);
        if (gap != _greenHeld && gap != ProtectionGap.None) Log.Warn($"Status stays off green: {gap} isn't confirmed in the last check.");
        _greenHeld = gap;
        if (gap == ProtectionGap.None) return (kind, title, sub);
        var (t, s) = ProtectionCheck.Text(gap, _last);
        return (GapKind(gap), t, gap == ProtectionGap.Firewall ? s + " " + FirewallHint(_last.FirewallIssue, Loc.T("nothing is blocked if the phone drops")) : s);
    }

    /// <summary>Red where your home IP could show (the Firewall, the block, an error); amber for the rest.</summary>
    public static string GapKind(ProtectionGap gap) => gap is ProtectionGap.Firewall or ProtectionGap.Block or ProtectionGap.Error ? "bad" : "warn";

    /// <summary>The Status box's title and text as SetHero last drew them, whole: drawn again when Hide usernames or the eye changes.</summary>
    (string Title, string Sub) _heroShown;

    void RemaskHero()
    {
        if (_heroShown.Title == null) return;
        HeroTitle.Text = Screen(_heroShown.Title);
        HeroSub.Text = Screen(_heroShown.Sub);
    }

    /// <summary>
    /// Connection's route This PC > phone > servers: in the route colours only while protected, grey and dashed
    /// otherwise; the servers' column says what they see in each state, never more than the state above it says.
    /// </summary>
    void ShowRoute(string kind)
    {
        var on = kind == "good";
        RouteOn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        RouteOff.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        var (see, never) = RouteServers(kind, _protOn && _s?.NoPhone != true);
        RouteServersSee.Text = see;
        RouteServersSee.Foreground = kind == "bad" ? Ui.Bad : (Brush)FindResource("Muted");
        RouteServersNever.Text = never;
        RouteServersNever.Visibility = never.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The servers' column of the route: the carrier IP only when protected; "could see your home IP" in every red state
    /// (no kill switch, the block not confirmed, protection off with the home option); otherwise not confirmed yet, or not protected.</summary>
    public static (string See, string Never) RouteServers(string kind, bool protOn) => kind switch
    {
        "good" => (Loc.T("see the carrier IP"), Loc.T("not your home IP")),
        "bad" => (Loc.T("could see your home IP"), ""),
        _ => protOn ? (Loc.T("not confirmed yet"), "") : (Loc.T("not protected"), ""),
    };

    /// <summary>The line under the home IP on the route: "Home IP, hidden · " and its network (Deutsche Telekom AG · Hamburg).</summary>
    public static string HomeLineText(bool known, bool reveal, string isp) =>
        !known ? isp : (reveal ? Loc.T("Home IP") : Loc.T("Home IP, hidden")) + (string.IsNullOrEmpty(isp) ? "" : " · " + isp);

    void FillEgressCombo(List<Adapter> adapters)
    {
        var usable = adapters.Where(a => a.Up && a.LocalIp != null).ToList();
        var sig = string.Join(";", usable.Select(a => a.Id + a.LocalIp + a.Ssid)) + "|" + _s.EgressAdapterId + _s.EgressSsid + "|" + HideLogins;
        if ((string)EgressCombo.Tag == sig) return;
        _uiLock = true;
        try
        {
            EgressCombo.Tag = sig;
            EgressCombo.Items.Clear();
            EgressCombo.Items.Add(new ComboBoxItem { Content = Loc.T("USB cable (automatic)"), Tag = null });
            foreach (var a in usable.OrderByDescending(a => a.IsPhone).ThenByDescending(a => a.IsWifi))
            {
                var label = a.IsWifi
                    ? Loc.F("Wi-Fi hotspot · {0}", a.Id == _s.EgressAdapterId && _s.EgressSsid != null ? NetShown(_s.EgressSsid) : a.Ssid != null ? NetShown(a.Ssid) : a.Name)
                    : $"{a.Kind} · {a.Name}";
                EgressCombo.Items.Add(new ComboBoxItem
                {
                    Content = label, Tag = a.Id,
                    ToolTip = a.IsWifi
                        ? Loc.F("{0}\nConnected now to: {1}.\nWhen you pick it, the app remembers this network: if the PC jumps to another one (e.g. the home router), your servers and CS2 are blocked while protection is on.", a.Description, a.Ssid != null ? NetShown(a.Ssid) : Loc.T("no network"))
                        : a.Description,
                });
            }
            if (_s.EgressAdapterId != null && !usable.Any(a => a.Id == _s.EgressAdapterId))
                EgressCombo.Items.Add(new ComboBoxItem { Content = _s.EgressSsid != null ? Loc.F("Hotspot · {0} (disconnected)", NetShown(_s.EgressSsid)) : Loc.T("Chosen adapter (disconnected)"), Tag = _s.EgressAdapterId });
            EgressCombo.SelectedItem = EgressCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _s.EgressAdapterId) ?? EgressCombo.Items[0];
        }
        finally { _uiLock = false; }
    }

    /// <summary>
    /// A pick that was refused (Cancel on the hotspot question, a Wi-Fi with no network): the list shows the saved one again.
    /// The list itself hadn't changed, so FillEgressCombo returned at once and left the refused one selected.
    /// </summary>
    void UndoEgressPick(List<Adapter> adapters)
    {
        FillEgressCombo(adapters);
        if (EgressCombo.Items.Count == 0) return;
        _uiLock = true;
        try { EgressCombo.SelectedItem = EgressCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _s.EgressAdapterId) ?? EgressCombo.Items[0]; }
        finally { _uiLock = false; }
    }

    /// <summary>The question before a Wi-Fi network is taken as the phone's hotspot (the list under Phone, and Phone setup).</summary>
    public static string HotspotAskText(string ssid) =>
        Loc.F("The PC's Wi-Fi is connected to \"{0}\". Confirm this is the phone's network (hotspot).", ssid) + "\n\n" +
        Loc.T("The app remembers this name: if the PC's Wi-Fi changes to another network, like the home router, servers and CS2 get blocked while protection is on.");

    async void EgressCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_uiLock || EgressCombo.SelectedItem is not ComboBoxItem it) return;
        var id = (string)it.Tag;
        if (id == _s.EgressAdapterId) return;
        var a = _last?.Adapters.FirstOrDefault(x => x.Id == id);
        if (a?.IsWifi == true)
        {
            if (a.Ssid == null)
            {
                Toast(a.SsidUnknown ? Loc.T(Net.SsidLocationText) : Loc.T("First connect the PC's Wi-Fi to the phone's hotspot, then pick it again."), false);
                UndoEgressPick(_last.Adapters);
                return;
            }
            if (!await Ask(Loc.T("Phone hotspot"), HotspotAskText(NetShown(a.Ssid)), Loc.T("It's the phone")))
            {
                UndoEgressPick(_last.Adapters);
                return;
            }
            _s.EgressSsid = a.Ssid;
        }
        else _s.EgressSsid = null;
        _s.EgressAdapterId = id;
        _distrust = false;
        SaveSettings();
        EgressCombo.Tag = null;
        Log.Info(id == null ? "Phone connection: phone over USB (automatic)." : a?.IsWifi == true ? $"Phone connection: hotspot \"{_s.EgressSsid}\" on {a.Name}." : $"Phone connection pinned: {Loc.En(it.Content?.ToString())}.");
        await SyncNow(force: true);
        _ = RefreshPublicIps();
    }

    async void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_uiLock) return;
        var mode = ModeAll.IsChecked == true ? "all" : ModeHome.IsChecked == true ? "home" : "servers";
        var game = ModeGame.IsChecked == true;
        if (ModeChangeStep(mode, game, _s.Mode, _s.GameMode, ask: true, _demo) == ModeStep.Same) return;
        // "No" to the No phone question: the buttons go back to the mode you had
        if (!await SetMode(mode, game, ask: true)) ApplySettingsToUi();
    }

    public enum ModeStep { Same, AskNoPhone, Refuse, Go }

    /// <summary>
    /// What picking <paramref name="mode"/> does first: nothing when it is the mode already (Whole PC while CS2 is open counts only in
    /// Game only), the No phone question (not in the demo), or straight on. Without <paramref name="ask"/> No phone is refused: it
    /// turns protection off, so only you pick it, with its question.
    /// </summary>
    public static ModeStep ModeChangeStep(string mode, bool game, string current, bool currentGame, bool ask, bool demo) =>
        mode == current && (mode != "servers" || game == currentGame) ? ModeStep.Same
        : mode != "home" ? ModeStep.Go
        : !ask ? ModeStep.Refuse
        : demo ? ModeStep.Go : ModeStep.AskNoPhone;

    /// <summary>
    /// The settings after a mode is picked, and protection: No phone protects nothing (Guard), so protection is off there for real,
    /// never hidden; leaving it doesn't turn it on by itself. The no phone mode keeps the Whole PC choice for when you come back, and
    /// your choice wins over a mode the app dropped because of a weak connection. Returns protection now and whether it was No phone.
    /// </summary>
    public static (bool ProtOn, bool WasHome) ApplyMode(Settings s, bool protOn, string mode, bool game)
    {
        var wasHome = s.NoPhone;
        protOn = ProtOnAfterMode(protOn, mode);
        s.Mode = mode;
        if (mode == "servers") s.GameMode = game;
        s.WholePcBeforeWeak = null;
        return (protOn, wasHome);
    }

    /// <summary>Back from No phone with protection off, the question offers to turn it on; only when you picked the mode (<paramref name="ask"/>), never in the demo.</summary>
    public static bool AskTurnOnAfterMode(bool wasHome, bool noPhoneNow, bool protOn, bool demo, bool ask) => ask && wasHome && !noPhoneNow && !protOn && !demo;

    /// <summary>
    /// What goes through the phone: "all" (Whole PC, always), "servers" (Game only; <paramref name="game"/>: Whole PC while CS2 is
    /// open) or "home" (No phone). The mode buttons, and later what needs no click, go through here. With <paramref name="ask"/> No
    /// phone asks first, and leaving it asks whether to turn protection on. True when the mode changed.
    /// </summary>
    async Task<bool> SetMode(string mode, bool game, bool ask)
    {
        switch (ModeChangeStep(mode, game, _s.Mode, _s.GameMode, ask, _demo))
        {
            case ModeStep.Same: return false;
            case ModeStep.Refuse:
                Log.Warn("No phone wasn't picked: it turns protection off, so it is only picked by you, with its question.");
                return false;
            case ModeStep.AskNoPhone:
                if (!await Ask(Loc.T("No phone"), NoPhoneAsk(Steam.Cs2Running && _protOn), Loc.T("Use my home connection"))) return false;
                break;
        }
        var protWas = _protOn;
        (_protOn, var wasHome) = ApplyMode(_s, _protOn, mode, game);
        if (protWas && !_protOn) Log.Info("Protection is off: No phone mode.");
        SaveSettings();
        if (wasHome) { _verifiedKey = null; _distrust = false; }   // back on the phone: its IP is checked again before anything goes through
        Log.Info(mode == "all" ? "Whole PC, always: the whole PC goes out through the phone."
            : mode == "home" ? "No phone: CS2 and servers use your home connection. Not protected."
            : game ? "Whole PC while CS2 is open: the whole PC goes out through the phone while CS2 is open."
            : "Game only: the rest of the PC stays on the home network.");
        UpdatePhoneCheck();
        await SyncNow(force: true);
        _ = RefreshPublicIps();
        _ = RefreshPhone();   // the Phone box says again whether the phone is in use
        ShowRegionsStatus();
        // Back from No phone: protection is off and shown as off, and one question offers to turn it on (with CS2 open, the one
        // Turn on protection asks, since a match drops)
        if (AskTurnOnAfterMode(wasHome, _s.NoPhone, _protOn, _demo, ask))
        {
            if (await AskTurnOnAfterNoPhone())
                await RunCommand(Loc.T("Turn on protection"), Loc.T("turning on…"), () => TurnProtectionOn(ask: false));
            else Log.Info("Protection is off. Turn it on in Connection when you want to play through the phone.");
        }
        return true;
    }

    /// <summary>
    /// Leaving No phone, once the rules changed (a few seconds after the pick): a question that opened meanwhile (a new account's
    /// Restart Steam?, an offer) is answered first, instead of being closed with a no.
    /// </summary>
    async Task<bool> AskTurnOnAfterNoPhone()
    {
        await OpenQuestionFirst();
        return await Ask(Loc.T("Turn on protection now?"), LeaveNoPhoneAsk(Steam.Cs2Running, _s.LockCs2 && PhoneKnown), Loc.T("Turn on"), Loc.T("Not now"));
    }

    /// <summary>The question before No phone. Protection goes off with it, and coming back doesn't turn it on by itself.</summary>
    public static string NoPhoneAsk(bool cs2OnPhoneNow) =>
        Loc.T("CS2 and every server will see your home IP: nothing goes through the phone, nothing is blocked if it drops, and no Change IP. Accounts, Configs, Profiles and Regions keep working.") + "\n\n"
        + (cs2OnPhoneNow ? Cs2OpenHomeNow + "\n\n" : "")
        + Loc.T("Protection turns off. To protect again, pick another option here, then turn protection on.");

    /// <summary>Leaving No phone: protection is off. With CS2 open the question is the one of Turn on protection (a match drops).</summary>
    public static string LeaveNoPhoneAsk(bool cs2Open, bool cs2Blocks) => cs2Open
        ? TurnOnCs2Open(cs2Blocks)
        : Loc.T("Protection is off, so servers still see your home IP. Turn it on to play through the phone.");

    /// <summary>Protection after a mode is picked: No phone turns it off; any other mode leaves it as it is.</summary>
    public static bool ProtOnAfterMode(bool protOn, string mode) => mode != "home" && protOn;

    /// <summary>Checks running now. The 15 s tick waits for the last one: a slow check (weak phone, home endpoints timing out)
    /// was always overtaken by the next and never landed, so the IP stayed on "Checking".</summary>
    int _ipRunning;
    /// <summary>The last check through the phone failed since then (null = the IP shown was confirmed by the last check).</summary>
    DateTime? _egressFailSince;
    int _egressFails;
    string _egressKey;
    bool _egressFailLogged;

    /// <summary>Since when the phone's connection hasn't answered the IP check (null: it answered, or there is no phone connection).</summary>
    DateTime? _noAnswerSince;
    bool _noAnswerHandled;

    public static DateTime? NoAnswerSince(string measured, string key, DateTime? since, DateTime now) =>
        measured != null || key == null ? null : since ?? now;

    public static bool NoAnswerTooLong(DateTime? since, DateTime now) => since != null && now - since.Value >= TimeSpan.FromSeconds(30);

    /// <summary>How long the phone's connection stays trusted while its IP doesn't answer, with CS2 closed (2 checks of 90 s).</summary>
    public static readonly TimeSpan TrustLapse = TimeSpan.FromMinutes(2);

    /// <summary>With CS2 open: failed checks in a row that end the trust (checks every 15 s, so about 30 s: a match can't start on it).</summary>
    public const int TrustLapseChecks = 2;

    /// <summary>
    /// The trusted connection's IP stopped answering: with CS2 open after <see cref="TrustLapseChecks"/> failed checks in a row, with it
    /// closed after <see cref="TrustLapse"/>. Its trust goes until it answers again.
    /// </summary>
    public static bool TrustLapsed(string verifiedKey, string key, DateTime? noAnswerSince, int failsInRow, bool cs2Running, DateTime now) =>
        verifiedKey != null && verifiedKey == key && noAnswerSince is DateTime since
        && (cs2Running ? failsInRow >= TrustLapseChecks : now - since >= TrustLapse);

    /// <summary>Failed checks in a row on the phone's connection (0 when it answered, or with no phone connection).</summary>
    int _noAnswerChecks;

    public static string TrustLapsedText(bool unprotected) => "The phone's IP stopped answering, so the app can't tell it isn't your home IP"
        + (unprotected ? "." : ". Servers and CS2 blocked until it answers.");

    /// <summary>The Status while the phone's IP isn't checked yet: after 30 s with no answer it says why it may be.</summary>
    public static (string Title, string Sub) UncheckedHero(bool noAnswer, string blocked) => noAnswer
        ? (Loc.T("The phone has no internet"), Loc.F("{0} stay blocked. The phone's IP doesn't answer: check that mobile data is on on the phone. The app keeps checking.", blocked))
        : (Loc.T("Checking the phone's IP…"), Loc.F("{0} stay blocked until the app confirms the phone's public IP is not your home IP.", blocked));

    /// <summary>
    /// The Status while the phone's IP isn't checked yet. In Whole PC its line says where the rest of the PC is meanwhile, and what is really blocked.
    /// Held on the phone after an update and the phone doesn't answer: the PC is offline, for <see cref="Guard.HoldAfterUpdate"/> at most, and
    /// only then are the 2 minutes said. With a VPN up, where the PC goes after them isn't known (Windows sends everything to the phone until
    /// then), so nothing is said about it. Otherwise the PC is at home: the servers (if there are any) are blocked, and CS2, Dota 2 and
    /// Deadlock only with their lock in place. Null = <see cref="UncheckedHero"/>'s own line: another mode, the first seconds of the check
    /// after an update, or a PC that isn't on a home network (only the phone, a VPN, no connection).
    /// </summary>
    public static (string Title, string Sub) UncheckedStatus(GuardReport rep, bool noAnswer, int servers, bool cs2Locked)
    {
        var (title, sub) = UncheckedHero(noAnswer, BlockedText(cs2Locked));
        return (title, WholePcUncheckedSub(rep, noAnswer, servers, cs2Locked) ?? sub);
    }

    static string WholePcUncheckedSub(GuardReport rep, bool noAnswer, int servers, bool cs2Locked)
    {
        if (rep.EffectiveMode != "all") return null;
        if (rep.WholePcHeld)
            return !noAnswer ? null
                : rep.HasHome && !rep.Adapters.Any(a => a.IsVpn && a.Up) ? Loc.T("The whole PC is offline until the phone has internet. Turn on its mobile data. After 2 minutes, the rest of the PC goes back to your home network.")
                : Loc.T("The whole PC is offline until the phone has internet. Turn on its mobile data.");
        if (!rep.HasHome || PcOnPhone(rep) || VpnIsDefault(rep) || !rep.Adapters.Any(a => a.Index == rep.PcDefaultIndex)) return null;
        if (servers > 0 && !rep.KillSwitchOk) return Loc.T("The block on your servers isn't confirmed, so they could see your home IP. Don't join until Checks are green.");
        var locked = OpenGameNames(cs2Locked, rep.GamesLocked);
        // The phone didn't answer for 30 s: the same, ending with what to do about it
        if (noAnswer)
            return locked.Count == 0
                ? servers > 0 ? Loc.T("Your servers stay blocked. CS2 and the rest of the PC are on your home network until the phone has internet. Turn on its mobile data.")
                    : Loc.T("CS2 and the rest of the PC are on your home network until the phone has internet. Turn on its mobile data.")
                : ForGames(servers > 0 ? Loc.T("CS2 and your servers stay blocked. The rest of the PC is on your home network until the phone has internet. Turn on its mobile data.")
                    : Loc.T("CS2 can't go online yet. The rest of the PC is on your home network until the phone has internet. Turn on its mobile data."), locked);
        return locked.Count == 0
            ? servers > 0 ? Loc.T("Your servers stay blocked. CS2 and the rest of the PC are on your home network until the phone's IP is checked.")
                : Loc.T("CS2 and the rest of the PC are on your home network until the phone's IP is checked.")
            : ForGames(servers > 0 ? Loc.T("CS2 and your servers stay blocked. The rest of the PC is on your home network until the phone's IP is checked.")
                : Loc.T("CS2 can't go online yet. The rest of the PC is on your home network until the phone's IP is checked."), locked);
    }

    /// <summary>The phone's connection went away since its IP last answered (set by the report, cleared by an answer).</summary>
    bool _droppedSinceAnswer;

    /// <summary>
    /// No answer through the phone: mobile data may be off (the app turns it on), then the IP is checked again. With data on, after
    /// the cable dropped and came back, the phone can stay in USB tethering mode with nothing going through (Windows sees it, the app
    /// said "already on" and waited): tethering is turned off and on, as Phone setup's request did by hand.
    /// </summary>
    async Task PhoneDataOnWhenNoAnswer()
    {
        try
        {
            if (_adb == null || _phone?.Ready != true || _iphone) return;
            var serial = _phone.Serial;
            var dataOn = await Adb.MobileDataOn(_adb, serial);
            if (dataOn == false)
            {
                await TurnPhoneDataOn(serial, dataOn);
                await Task.Delay(5000);
                await RefreshPublicIps();
                return;
            }
            // Not after a Change IP either (its new IP is still being checked), nor while USB tethering is being turned on already
            if (!TetherAgainWhenNoAnswer(_droppedSinceAnswer, PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi), IpChanging || _command != null || TetherBusy)) return;
            // Two phones: the one on USB debugging isn't the one sharing, its USB mode is left alone. Read again first: after a drop the
            // last report's gateway can be the old subnet's, and the reset was skipped in the very case it is for
            if (await AdbPhoneNotTheConnection(hotspot: false)) return;
            if (IpChanging || _command != null || TetherBusy) return;   // started while the phone was read
            _droppedSinceAnswer = false;   // once per drop: a phone that has no signal isn't reset again and again
            // Change IP (the tray, an automation) waits for it, as for Turn on USB tethering: started in the middle, it asked for
            // tethering again, reset the phone's USB link under the first request and said the cable dropped
            var (adapter, _) = await Tethering(() => TurnOnTethering(null, nothingThrough: true));
            if (adapter == null) return;
            await Task.Delay(3000);
            await RefreshPublicIps();
        }
        catch (Exception ex) { Log.Warn("Checking the phone's mobile data: " + ex.Message); }
    }

    /// <summary>
    /// The phone's IP hasn't answered for 30 s with mobile data on: USB tethering is turned off and on only after a drop (the cable
    /// out and in), never on the hotspot, and not while a command runs (Change IP does its own, a join or a login isn't cut).
    /// </summary>
    public static bool TetherAgainWhenNoAnswer(bool droppedSinceAnswer, bool hotspot, bool busy) => droppedSinceAnswer && !hotspot && !busy;

    async Task RefreshPublicIps()
    {
        if (!_s.PartPhone) return;   // phone part off, the home IP and the phone's IP aren't asked to anyone
        _ipRunning++;
        try { await RefreshPublicIpsCore(); }
        finally { _ipRunning--; }
    }

    /// <summary>
    /// What the box shows after a check. A failed check keeps the last IP of the same phone connection (faint, with since when
    /// it couldn't be confirmed) instead of going back to "—": a weak connection is worth saying, and the IP didn't change because
    /// one request failed. Another connection, or none, clears it. Trust never comes from this: only from a check that answered.
    /// </summary>
    public static (string Ip, bool Failed) EgressAfterCheck(string measured, string shown, string shownKey, string key) =>
        measured != null ? (measured, false)
        : key == null || shown == null || shownKey != key ? (null, false)
        : (shown, true);

    /// <summary>
    /// The adapter the home IP is measured through: the one Windows uses for the rest of the PC, unless that is the phone's, or a VPN
    /// (its IP isn't your home IP, so a phone sharing your home Wi-Fi would pass the check). -1 = not measured now: the last home IP counts.
    /// </summary>
    public static int HomeIf(GuardReport rep, Adapter candidate) =>
        rep == null || rep.PcDefaultIsEgress || candidate?.Index == rep.PcDefaultIndex || VpnIsDefault(rep) || PhoneIsDefault(rep) ? -1 : rep.PcDefaultIndex;

    /// <summary>
    /// The rest of the PC goes out through a phone's adapter (the PC's Wi-Fi off, only the iPhone, and the app just started
    /// with no candidate yet): its IP is the phone's, never a home IP.
    /// </summary>
    public static bool PhoneIsDefault(GuardReport rep) => rep?.Adapters.Any(a => a.Index == rep.PcDefaultIndex && a.IsPhone) == true;

    /// <summary>The rest of the PC goes out through a VPN app's adapter.</summary>
    public static bool VpnIsDefault(GuardReport rep) => rep?.Adapters.Any(a => a.Index == rep.PcDefaultIndex && a.IsVpn) == true;

    /// <summary>Status while the home IP isn't known. Through a VPN it can't be read until the VPN is off for a moment.</summary>
    public static string NoHomeSub(string blocked, bool vpnDefault) => vpnDefault
        ? Loc.F("{0} stay blocked. Your PC goes out through a VPN app, so the app can't read your home IP: turn the VPN off for a moment so it can compare it with the phone's.", blocked)
        : Loc.F("{0} stay blocked. Close CS2 (or pick Game only) for a moment so the app can read your home IP and compare it with the phone's.", blocked);

    /// <summary>
    /// Whole PC held on the phone after an update (<see cref="GuardReport.WholePcHeld"/>): the home connections to read the home IPs through
    /// (<see cref="Net.HomePublicIpsPast"/>), since Windows sends everything to the phone. Empty in every other case.
    /// </summary>
    public static List<Adapter> HomesPastHold(GuardReport rep) => rep?.WholePcHeld != true ? new()
        : rep.Adapters.Where(a => a.Up && a.Gateway != null && a.LocalIp != null && a.Index != rep.Candidate?.Index && !a.IsPhone && !a.IsVpn).ToList();

    /// <summary>
    /// What the home IPs read past the hold say (<paramref name="read"/>, one per home connection). Compare: the one to hold the phone's
    /// against, its equal when there is one, even if another didn't answer: a phone on the Wi-Fi of any of them never passes for mobile data.
    /// Without an equal, null when one of them didn't answer (it could be that one's). Shown: the home IP to show and save, only when they
    /// all have the same one: with two, which of them Windows uses isn't known while the PC is on the phone.
    /// </summary>
    public static (string Compare, string Shown) HomeFromPast(IReadOnlyList<string> read, string phoneIp) =>
        (phoneIp != null && read.Contains(phoneIp) ? phoneIp : read.Contains(null) ? null : read.FirstOrDefault(),
            read.Distinct().Count() == 1 ? read[0] : null);

    /// <summary>
    /// The home IPs read past the hold, by home connection, until the app closes: the checks after it read only the connection Windows uses,
    /// and a phone on the Wi-Fi of another one would pass for mobile data. Empty unless there was a hold.
    /// </summary>
    readonly Dictionary<int, string> _pastHomes = new();

    /// <summary>
    /// A home IP read the usual way takes the place of the one that connection had past the hold, there and in the ones that had the same (the
    /// same router): the one before it is no longer a home IP, or never was.
    /// </summary>
    public static void HomeReadAgain(Dictionary<int, string> past, int homeIf, string ip)
    {
        if (ip == null || !past.TryGetValue(homeIf, out var before) || before == ip) return;
        foreach (var home in past.Where(p => p.Value == before).Select(p => p.Key).ToList()) past[home] = ip;
    }

    /// <summary>
    /// The home IP the phone's is held against. <paramref name="past"/> (<see cref="_pastHomes"/>) counts only when one is equal to it: with a
    /// new IP on the phone, it is as if there were none.
    /// </summary>
    public static string HomeToCompare(Dictionary<int, string> past, string phoneIp, string pastRef, string h, string saved) =>
        phoneIp != null && past.ContainsValue(phoneIp) ? phoneIp : pastRef ?? h ?? saved;

    /// <summary>
    /// The phone's IP answered with Whole PC held, and a home IP didn't: the one saved may be old (the router got a new one), and the
    /// phone on the home Wi-Fi would then pass for mobile data. The rest of the PC goes home and the home IP is read the usual way before
    /// any trust; Steam stays held (<see cref="SyncRequest.HomeUnread"/>).
    /// </summary>
    public static bool HoldNeedsHome(GuardReport rep, string phoneIp, string homeIp) => rep is { WholePcHeld: true, HasHome: true } && phoneIp != null && homeIp == null;

    /// <summary><see cref="HoldNeedsHome"/> sent the rest of the PC home in this run.</summary>
    bool _homeUnread;

    /// <summary>
    /// The rest of the PC goes off the phone so the home IP can be read the usual way. The phone has just answered, so the Status of the sync
    /// that follows doesn't say it has no internet. <paramref name="tried"/>: a home connection was asked and didn't answer. Otherwise there
    /// was none to ask (with a VPN as the PC's only other way out), and the Log doesn't call that a failed read.
    /// </summary>
    void SendRestHome(bool tried)
    {
        _homeUnread = true;
        _noAnswerSince = null;
        _noAnswerChecks = 0;
        Log.Info(RestHomeText(tried, _s.SteamOnEgress));
    }

    public static string RestHomeText(bool tried, bool steamOnPhone) =>
        (tried ? "The home IP couldn't be read with the PC on the phone, so the rest of the PC goes home while both IPs are checked."
            : "With the PC on the phone, the app has no home connection to read the home IP through, so the rest of the PC leaves the phone while both IPs are checked.")
        + (steamOnPhone ? " Steam stays on the phone, for 2 minutes after the update at most." : "") + " Servers stay blocked until then.";

    /// <summary>An IP check whose answer came after a newer check started, or after the connection it measured changed.</summary>
    public static bool IpCheckStale(int seq, int seqNow, string key, string keyNow) => seq != seqNow || key != keyNow;

    async Task RefreshPublicIpsCore()
    {
        if (_demo) return;
        _lastIpCheck = DateTime.Now;
        var seq = ++_ipSeq;
        var rep = _last;
        // Measured through the candidate (even when it's no longer trusted) to know when it becomes safe again.
        var candidate = rep?.Candidate;
        // Home = the adapter Windows uses for the rest of the PC. If that adapter is the phone's (whole PC,
        // game mode, or only the hotspot exists), it can't be measured: the last confirmed home IP is shown.
        var homeIf = HomeIf(rep, candidate);

        var key = Guard.KeyOf(candidate);
        _measuredKey = key;
        // Off the window's thread: each lookup's setup (the adapter's route, the request, Windows' proxy lookup) ran on it before the
        // first await and held the window ("didn't respond for 6 s ... RefreshPublicIpsCore"); what comes back is read here, as before
        var tE = Task.Run(() => Net.EgressPublicIp(candidate));
        var tH = Task.Run(() => Net.HomePublicIp(homeIf));
        var past = HomesPastHold(rep);
        var tP = past.Count == 0 ? null : Task.Run(() => Net.HomePublicIpsPast(past));
        string e = null, h = null, pastRef = null;
        try { e = await tE; } catch { }
        try { h = await tH; } catch { }
        HomeReadAgain(_pastHomes, homeIf, h);
        if (tP != null)
        {
            string[] read = Array.Empty<string>();
            try { read = await tP; } catch { }
            for (var i = 0; i < read.Length; i++)
                if (read[i] != null)
                {
                    _pastHomes[past[i].Index] = read[i];
                    (_homeIpsSeen ??= new(StringComparer.Ordinal)).Add(read[i]);   // hidden in the Log, saved or not
                }
            (pastRef, var shown) = HomeFromPast(read, e);
            h ??= shown;
        }

        // A newer check started meanwhile (or the connection changed): this result is stale.
        if (IpCheckStale(seq, _ipSeq, key, Guard.KeyOf(_last?.Candidate))) return;

        // A home IP didn't answer past the routes held after an update: Whole PC's go, as they always did there, and it is read the usual
        // way. Steam's stay: they don't stand in the way of that
        if (HoldNeedsHome(rep, e, pastRef ?? h))
        {
            if (_homeUnread) return;
            SendRestHome(tried: past.Count > 0);
            await SyncNow(force: true);
            await RefreshPublicIpsCore();
            return;
        }

        // The check can't wait forever with no word (with mobile data off it stayed on "Checking the phone's IP…"): after 30 s with no
        // answer the Status says so, and the phone's mobile data is turned on if it is off.
        _noAnswerSince = NoAnswerSince(e, key, _noAnswerSince, DateTime.Now);
        _noAnswerChecks = _noAnswerSince == null ? 0 : _noAnswerChecks + 1;
        if (e != null) _droppedSinceAnswer = false;
        if (_noAnswerSince == null) _noAnswerHandled = false;
        else if (!_noAnswerHandled && !_changingIp && NoAnswerTooLong(_noAnswerSince, DateTime.Now))
        {
            _noAnswerHandled = true;
            Log.Warn("The phone's IP hasn't answered for 30 s: the phone may have no internet.");
            _ = PhoneDataOnWhenNoAnswer();
        }

        // 3rd barrier: phone connection IP equal to the home IP = it isn't using mobile data. Block everything.
        // A failed measurement (e == null) changes nothing: it never lifts a block and never grants trust.
        var homeRef = HomeToCompare(_pastHomes, e, pastRef, h, _s.LastHomeIp);
        // Without a home network at all (only the phone), there is no home IP to compare with: a home IP kept from before, or one
        // read through the phone, says nothing (it said "the phone is sharing your Wi-Fi" with the PC's Wi-Fi off)
        // ... except one measured through a home connection: Android shares its Wi-Fi over USB tethering, so equal is a leak
        var same = SameAsHome(e, homeRef, rep?.HasHome, h != null || _s.LastHomeIpFromHome);
        // Protection off (or No phone): the phone is still checked for when protection is on, but nothing is blocked now
        var unprotected = rep?.Unprotected == true;
        // The trust in the phone's connection lapses when its IP stops answering (TrustLapsed): the connection's key (adapter and
        // local IP) stays the same when an Android phone moves from mobile data to the home Wi-Fi over USB, so a trust kept with no
        // answer would let CS2 out with the home IP. Blocked as a connection not checked yet; trusted again at the next answer.
        // (The phone's Wi-Fi seen on adb ends the trust at once: MainWindow.Phone.cs.)
        if (TrustLapsed(_verifiedKey, key, _noAnswerSince, _noAnswerChecks, Steam.Cs2Running, DateTime.Now))
        {
            _verifiedKey = null;
            Log.Warn(TrustLapsedText(unprotected));
            _ = SyncNow(force: true);
        }
        if (e != null)
        {
            var changed = false;
            if (same != _distrust)
            {
                _distrust = same;
                changed = true;
                if (same && unprotected) Log.Warn(SameIpText(e, unprotected: true));
                else if (same)
                {
                    Log.Error(SameIpText(e, unprotected: false));
                    if (Steam.Cs2Running) NeedsYou(Tones.Kind.Alert);
                    _guard.Problems.SameIpWritten();   // the Guard's own "Servers blocked." line would say it again
                    Toast(Loc.T("The phone's IP is the same as your home IP. Servers and CS2 are now blocked."), false);
                }
                else Log.Ok("The phone connection IP is different from your home IP again.");
            }
            // With a home network whose IP was never read (CS2 already open, whole PC mode), there is nothing to compare
            // with: no trust until it is measured. Without a home network at all (only the hotspot), there is no home IP to leak.
            var noHome = !same && homeRef == null && rep?.HasHome == true;
            if (noHome != _noHome)
            {
                _noHome = noHome;
                changed = true;
                if (noHome) Log.Warn(NoHomeText(unprotected));
            }
            // Mid-change the phone may still show the old IP: trust only comes from the check after the change.
            var verified = same || noHome || _changingIp ? null : key;
            if (verified != _verifiedKey)
            {
                if (verified != null && !changed) Log.Ok(CheckedText(e, unprotected));
                _verifiedKey = verified;
                changed = true;
                if (verified != null && !_s.PhoneSeen) { _s.PhoneSeen = true; SaveSettings(); }
            }
            if (changed) _ = SyncNow(force: true);
        }
        // A Change IP the cable cut: the first answer through the phone afterwards ends it in the Log (the IP it came back with)
        if (ChangeCutBack(_changeCut, _changeCutFrom, e, same, _changingIp) is var (cutLine, cutOk))
        {
            (_changeCut, _changeCutFrom) = (false, null);
            if (cutOk) Log.Ok(cutLine); else Log.Warn(cutLine);
        }

        // The lookups below wait on the network: a newer check (after a Change IP) can finish meanwhile, and this one then wrote the
        // old IP over it. Read again after each wait, as above
        if (e != _egressPublic && e != null && !same)
        {
            var info = await Net.Lookup(e, candidate?.Index ?? -1, candidate?.LocalIp);
            if (IpCheckStale(seq, _ipSeq, key, Guard.KeyOf(_last?.Candidate))) return;
            _egressInfo = info;
            AddHistory(e, _egressInfo, "detetado");
        }
        if (h != null)
        {
            if (LookUpHome(h, _homePublic, cached: false))
            {
                var info = await Net.Lookup(h, homeIf);
                if (IpCheckStale(seq, _ipSeq, key, Guard.KeyOf(_last?.Candidate))) return;
                _homeInfo = info;
            }
            _homeCached = false;
            // h is only ever measured through a home connection (HomeIf), never a phone's
            // with when (HomeIpFresh), saved again at most every 10 minutes while the IP stays the same
            if (_s.LastHomeIp != h || !_s.LastHomeIpFromHome || HomeIpStampDue(_s.LastHomeIpAt, DateTime.UtcNow))
            { NoteHomeIps(); _s.LastHomeIp = h; _s.LastHomeIpFromHome = true; _s.LastHomeIpAt = DateTime.UtcNow; SaveSettings(); }
        }
        // Two home connections, and the phone is on the Wi-Fi of the one Windows doesn't use: that IP is shown and hidden as the home IP it
        // is, so the Checks say the same as the Status, and not saved as the PC's
        if (same && h != e && e != _s.LastHomeIp)
        {
            h = e;
            _homeCached = false;
            if (h != _homePublic) _homeInfo = null;
        }
        else if (h == null && _s.LastHomeIp != null)
        {
            h = _s.LastHomeIp;
            _homeCached = true;
            if (!LookUpHome(h, _homePublic, cached: true) && h != _homePublic) _homeInfo = null;
        }
        var (shownIp, failed) = EgressAfterCheck(e, _egressPublic, _egressKey, key);
        _egressPublic = shownIp;
        _egressKey = shownIp == null ? null : key;
        if (!failed)
        {
            if (_egressFailLogged && e != null) Log.Ok($"The phone's IP answered again: {e}.");
            _egressFailSince = null; _egressFails = 0; _egressFailLogged = false;
        }
        else
        {
            _egressFails++;
            _egressFailSince ??= DateTime.Now;
            if (!_egressFailLogged && DateTime.Now - _egressFailSince.Value > TimeSpan.FromSeconds(45))
            {
                _egressFailLogged = true;
                Log.Warn($"The phone's IP couldn't be checked since {_egressFailSince:HH:mm:ss} ({Fmt.CountEn(_egressFails, "try", "tries")}: {Net.LastEgressError ?? "no answer"}). "
                    + "The phone connection may be weak. Showing the last IP that answered.");
            }
        }
        NoteHomeIps();   // the home IP before this one stays hidden in the Log's older lines
        if (h != _homePublic && HideLogins) { _homePublic = h; RemaskLog(); }
        _homePublic = h;
        DiagIps(e, h, same);
        ShowIps();
        UpdateStatusUi();
        ApplyBannedIpBlock();   // the IP the servers see may have changed
    }

    /// <summary>
    /// The phone's IP is the home IP: when there is a home network (no report yet: as before, it counts), or, without one, when the home
    /// IP was measured through a home connection (<paramref name="homeIpFromHome"/>; one saved before 1.0.0 may be the phone's own).
    /// </summary>
    public static bool SameAsHome(string phoneIp, string homeIp, bool? hasHome, bool homeIpFromHome = false) =>
        phoneIp != null && homeIp != null && phoneIp == homeIp && (hasHome != false || homeIpFromHome);

    /// <summary>
    /// Nothing can tell whether the phone shares mobile data or its own Wi-Fi. An Android by cable shares its
    /// Wi-Fi over USB tethering when it is on one, and here the app can't see the phone's Wi-Fi (USB debugging not allowed yet), the PC
    /// has no home network to compare IPs with, and no home IP was ever measured through a home connection. Status says so instead of
    /// "Protected". Not an iPhone (it shares only mobile data), not the hotspot (the PC is on the phone's own network). An adapter only
    /// taken for a phone by its driver name ("UsbNcm Host Device" is also some USB Ethernet adapters) lands here too.
    /// <paramref name="iphone"/> (an iPhone on the cable now) vouches only for its own adapter (Apple's driver name): an iPhone only
    /// charging next to an Android that makes the connection says nothing about the Android's Wi-Fi.
    /// <paramref name="homeIpFromHome"/>: a home IP measured through a home connection, recently (<see cref="HomeIpFresh"/>).
    /// </summary>
    public static bool MobileUnconfirmed(bool? hasHome, Adapter exit, bool iphone, bool adbReady, bool homeIpFromHome) =>
        hasHome == false && exit is { IsPhone: true, IsWifi: false } && !PhoneUsb.IsIphone(exit) && !adbReady && !homeIpFromHome;

    /// <summary>How long a home IP measured through a home connection stands in for one when the PC has none: a router that restarts gets a new one.</summary>
    public static readonly TimeSpan HomeIpMaxAge = TimeSpan.FromHours(12);

    /// <summary>The saved home IP was measured recently enough to compare the phone's with (<paramref name="at"/> UTC; null = no date, too old).</summary>
    public static bool HomeIpFresh(DateTime? at, DateTime nowUtc) => at is DateTime t && nowUtc - t < HomeIpMaxAge && t <= nowUtc + TimeSpan.FromMinutes(5);

    /// <summary>The home IP's date is saved again: none yet, or 10 minutes since.</summary>
    public static bool HomeIpStampDue(DateTime? at, DateTime nowUtc) => at is not DateTime t || nowUtc - t > TimeSpan.FromMinutes(10) || t > nowUtc;

    // The phone's adapter whether trusted or not (Exit): once blocked for this, the report has no Egress, only the Candidate.
    // Only an iPhone on the cable now counts (_appleOnUsb), never the kind saved from an earlier session.
    // ADB vouches only with a Wi-Fi read as a value, from a trusted adb, for the phone the PC really goes out through (PhoneLink).
    // This one blocks (Distrust.Unconfirmed); a home IP measured at home once still counts here, however old.
    bool MobileUnconfirmedNow(GuardReport rep) =>
        MobileUnconfirmed(rep?.HasHome, PhoneLink.Exit(rep), _appleOnUsb, AdbVouches(rep), _s.LastHomeIp != null && _s.LastHomeIpFromHome);

    // Not "Protected": also when that home IP is older than HomeIpMaxAge (the home IP may have changed). The age alone blocks nothing:
    // a PC with only the phone and no USB debugging never measures it again, and would stay blocked for good, mid-match too.
    bool MobileUnprovenNow(GuardReport rep) =>
        MobileUnconfirmed(rep?.HasHome, PhoneLink.Exit(rep), _appleOnUsb, AdbVouches(rep),
            _s.LastHomeIp != null && _s.LastHomeIpFromHome && HomeIpFresh(_s.LastHomeIpAt, DateTime.UtcNow));

    bool AdbVouches(GuardReport rep) =>
        PhoneLink.AdbConfirms(_phone, _adbTrusted)
        && PhoneLink.AdbPhoneIsExit(PhoneLink.Exit(rep), Net.PhoneUsbIps, _phoneTetherOn, rep?.Adapters?.Count(a => a.IsPhone && !a.IsWifi && a.Up) ?? 0);

    /// <summary>The Status for <see cref="MobileUnconfirmed"/>.</summary>
    public static (string Title, string Sub) UnconfirmedHero() => (Loc.T("Mobile data not confirmed"),
        Loc.T("The app can't tell if the phone uses mobile data. Turn off the phone's Wi-Fi, or allow USB debugging in Phone setup."));

    /// <summary>The Status line while blocked for it: what to do, in one sentence. Phone setup is the blue button then.</summary>
    public static string UnconfirmedBlockedSub(string blocked) =>
        Loc.F("{0} are blocked: the app can't tell if the phone uses mobile data. Turn off the phone's Wi-Fi, allow USB debugging in Phone setup, or connect the PC to your home network once.", blocked);

    /// <summary>The Log line for <see cref="MobileUnconfirmed"/> (said once each time it starts).</summary>
    public const string UnconfirmedLog = "The phone's mobile data can't be confirmed: USB debugging isn't allowed and the PC has no home network to compare IPs with. Servers and CS2 blocked until it is (allow USB debugging in Phone setup, or connect the PC to the home network once).";

    bool _unconfirmedSaid;

    /// <summary>The phone's IP is the home IP. With protection off nothing is blocked: the Log says what to do before turning it on.
    /// The IP is the home IP, so the Log gets it masked (203.0.•••.•••). A bug report only hides the home IPs
    /// known when it is made, so a line from before the provider changed it would carry the old one whole.</summary>
    public static string SameIpText(string ip, bool unprotected) => unprotected
        ? $"The phone's IP ({Fmt.MaskIp(ip)}) is the same as your home IP: it is sharing your Wi-Fi. Turn off the phone's Wi-Fi before you turn on protection."
        : $"The phone connection IP ({Fmt.MaskIp(ip)}) is the same as your home IP. Servers and CS2 blocked.";

    public static string NoHomeText(bool unprotected) => "The home IP hasn't been measured yet, so the phone's IP can't be compared with it."
        + (unprotected ? "" : " Servers and CS2 blocked until it is.");

    /// <summary>The phone's IP checked: servers see it only with protection on.</summary>
    public static string CheckedText(string ip, bool unprotected) => unprotected
        ? $"Phone connection checked: {ip}. Servers see it once protection is on."
        : $"Phone connection checked: servers see {ip}.";

    /// <summary>
    /// ipwho.is is only asked about a home IP measured just now, through the home connection. The last one saved (shown when the
    /// home IP can't be measured) may be from another network, a laptop elsewhere: asking about it from here would tell ipwho.is both.
    /// </summary>
    public static bool LookUpHome(string ip, string shown, bool cached) => !cached && ip != shown;

    List<string> _otherFirewalls;

    /// <summary>
    /// What to do when Windows Firewall doesn't enforce the app's rules (<paramref name="issue"/>: off, its service stopped, a group
    /// policy). With it off, the other firewalls are asked once (WMI, off the UI thread); until then the plain text.
    /// </summary>
    string FirewallHint(FirewallIssue issue, string without)
    {
        if (issue is not (FirewallIssue.Off or FirewallIssue.None)) return Firewall.IssueHint(issue, null, without);
        if (_otherFirewalls == null)
        {
            _otherFirewalls = new();
            _ = Task.Run(Firewall.OtherFirewalls).ContinueWith(t =>
            {
                if (t.Result.Count == 0) return;
                Log.Info("Firewall programs Windows Security knows about: " + string.Join(", ", t.Result) + ".");
                Dispatcher.BeginInvoke(() => { _otherFirewalls = t.Result; _ = SyncNow(); });
            }, TaskContinuationOptions.OnlyOnRanToCompletion);
        }
        return Firewall.OffHint(_otherFirewalls, without);
    }

    /// <summary>
    /// 1.1.2: the line under the home IP. With Hide usernames on (or OBS or Streamlabs open), and the eye not pressed, the carrier and
    /// the town of the home connection are left out: next to "Home IP, hidden" they were enough to say where a streamer lives.
    /// </summary>
    public static string HomeIspShown(string info, bool cached, bool streamer, bool reveal) =>
        string.Join("  ·  ", new[] { streamer && !reveal ? null : info, cached ? Loc.T("last confirmed") : null }.Where(x => !string.IsNullOrEmpty(x)));

    /// <summary>The home IP as shown: whole after the eye; otherwise half hidden, all hidden with Hide usernames on (1.1.2).</summary>
    public static string HomeIpShown(string ip, bool streamer, bool reveal) => ip == null ? "—" : reveal ? ip : Fmt.MaskIp(ip, all: streamer);

    /// <summary>
    /// The sidebar's IP, always on screen: the phone's IP, or nothing. When the phone's IP is the home one (a phone on the home Wi-Fi
    /// shares it) it is hidden like the home box, so the sidebar never shows the home IP whole.
    /// </summary>
    public static string SideIpShown(string egress, bool isHome, bool show, bool streamer, bool reveal) =>
        !show || egress == null ? "" : isHome ? HomeIpShown(egress, streamer, reveal) : PhoneIpShown(egress, streamer, reveal);

    /// <summary>
    /// The phone's IP as shown: whole, but all hidden with Hide usernames on (or OBS or Streamlabs open) until the eye is pressed. It is the
    /// IP servers see and where you are, so on a stream it goes like the home one.
    /// </summary>
    public static string PhoneIpShown(string ip, bool streamer, bool reveal) => ip == null ? "—" : streamer && !reveal ? Fmt.MaskIp(ip, all: true) : ip;

    /// <summary>Copy IP is there with a phone IP in use, and not while Hide usernames hides it (the clipboard would carry it on stream).</summary>
    public static bool CopyIpShown(bool hasIp, bool inUse, bool streamer, bool reveal) => hasIp && inUse && (!streamer || reveal);

    /// <summary>The line under the phone's IP: carrier, town and country; only the carrier while its IP is hidden.</summary>
    public static string PhoneIspShown(Net.IpInfo info, bool streamer, bool reveal) =>
        info == null ? "" : streamer && !reveal ? Net.CarrierName(info.Isp) ?? "" : info.Short;

    /// <summary>
    /// A text the window shows (toast, notice, the Status box): with Hide usernames on and the eye not pressed, every IP in it as
    /// •••.•••.•••.••• (Fmt.MaskIps). The recording build blurs them on screen instead.
    /// </summary>
    string Screen(string text) => HideLogins && !Rec.On && !_reveal ? Fmt.MaskIps(text) : text;

    void ShowIps()
    {
        var inUse = _last?.Egress != null;
        var isHome = _egressPublic != null && _egressPublic == _homePublic;
        var streamer = HideLogins;
        EgressIp.Text = _egressPublic == null ? "—" : isHome ? HomeIpShown(_egressPublic, streamer, _reveal) : PhoneIpShown(_egressPublic, streamer, _reveal);
        // Mid-change the IP shown is the old one (faint); a new one is green for two seconds, next to the toast that announces it.
        EgressIp.Foreground = !inUse || _changingTitle != null || _egressFailSince != null ? Ui.Faint : DateTime.Now < _ipFlashUntil ? _ipFlashBrush ?? Ui.Good : Ui.Text;
        EgressIsp.Text = _egressPublic == null ? (_last?.Candidate != null ? Loc.T("Checking the IP through the phone…") : Loc.T("No phone connection"))
            : !inUse ? Loc.T("Not in use: servers are blocked")
            : _egressFailSince != null ? (_egressFails < 2 ? Loc.T("Checking again through the phone…") : Loc.F("Not confirmed since {0}: weak connection?", $"{_egressFailSince:HH:mm}"))
            : PhoneIspShown(_egressInfo, streamer, _reveal);
        HomeIp.Text = HomeIpShown(_homePublic, streamer, _reveal);
        HomeIsp.Text = _homePublic == null ? Loc.T("No home network detected") : HomeIspShown(_homeInfo?.Short, _homeCached, streamer, _reveal);
        HomeLine.Text = HomeLineText(_homePublic != null, _reveal, HomeIsp.Text);
        SideIp.Text = SideIpShown(_egressPublic, isHome, inUse && _changingTitle == null, streamer, _reveal);
        if (_s.NoPhone && _last?.EffectiveMode == "home")
        {
            // No phone: servers see the home IP, so that is what the first box shows (hidden like the home box).
            EgressIp.Text = HomeIpShown(_homePublic, streamer, _reveal);
            EgressIp.Foreground = Ui.Warn;
            EgressIsp.Text = Loc.T("No phone: your home connection");
        }
        else if (_last?.EffectiveMode == "off")
        {
            // Protection off: servers see the home IP. The phone's, when it is checked, goes underneath (it is what they see once on);
            // a measured IP that isn't trusted may be the home one, so it isn't written there. With the whole PC on the phone (no other
            // connection, or Windows picked it) servers see the phone's IP, so the box shows that.
            var onPhone = _last != null && PcOnPhone(_last) && _egressPublic != null && _egressPublic != _homePublic;
            EgressIp.Text = onPhone ? PhoneIpShown(_egressPublic, streamer, _reveal) : HomeIpShown(_homePublic, streamer, _reveal);
            EgressIp.Foreground = Ui.Warn;
            EgressIsp.Text = onPhone ? Loc.T("Protection off · the whole PC is using the phone") : Screen(OffEgressLine(_egressPublic, PhoneReadyOff(_last)));
        }
        // While the IP is hidden there is nothing to copy (a paste on stream would show it): the eye shows it, then Copy is back
        CopyIpBtn.Visibility = CopyIpShown(_egressPublic != null, inUse, streamer, _reveal) ? Visibility.Visible : Visibility.Collapsed;
        EgressIp.Cursor = IpClickCopies(CopyIpBtn.Visibility) ? Cursors.Hand : null;
        // The eye shows the phone's IP too when Hide usernames hides it, also with no home IP known
        RevealBtn.Visibility = _homePublic == null && !(streamer && _egressPublic != null) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The line under the IP box with protection off: "phone ready" and its IP only once that IP is checked (never the home IP).</summary>
    public static string OffEgressLine(string phoneIp, bool ready) =>
        ready && phoneIp != null ? Loc.F("Protection off · phone ready: {0}", phoneIp) : Loc.T("Protection off: your home connection");

    /// <summary>Protection off and the phone checked: Turn on protection trusts it at once.</summary>
    bool PhoneReadyOff(GuardReport rep) => rep?.EffectiveMode == "off" && rep.Candidate != null && rep.CandidateKey == _verifiedKey && _egressPublic != null;

    DateTime _ipFlashUntil;
    DispatcherTimer _ipFlashTimer;

    /// <summary>The green the new IP has now: it holds, then eases back to the text colour (Motion.Settle).</summary>
    System.Windows.Media.SolidColorBrush _ipFlashBrush;

    /// <summary>How long the new IP is green, and the end of it that eases back to white.</summary>
    public const int IpFlashMs = 2000, IpSettleMs = 600;

    /// <summary>
    /// The new IP in Status comes up as it fades in and is green for two seconds after a change, then eases back to white over the
    /// last 0.6 s instead of jumping (green for the two seconds and no motion with fewer animations in Windows).
    /// </summary>
    void FlashNewIp()
    {
        _ipFlashUntil = DateTime.Now.AddMilliseconds(IpFlashMs);
        _ipFlashBrush = Motion.Settle(((System.Windows.Media.SolidColorBrush)Ui.Good).Color, ((System.Windows.Media.SolidColorBrush)Ui.Text).Color, IpFlashMs - IpSettleMs, IpSettleMs);
        Motion.FadeIn(EgressIp, Motion.Enter, 0, Motion.Rise / 2);
        if (_ipFlashTimer == null)
        {
            _ipFlashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(IpFlashMs + 100) };
            _ipFlashTimer.Tick += (_, _) => { _ipFlashTimer.Stop(); ShowIps(); };
        }
        _ipFlashTimer.Stop();
        _ipFlashTimer.Start();
        ShowIps();
    }

    /// <summary>
    /// The check through the phone saw the new IP before the change itself added it (the iPhone always, Android when a check lands
    /// mid-change): that line, added since the change started, becomes the change, so it counts once and turns green.
    /// </summary>
    public static bool SeenSinceChange(IList<IpHistoryEntry> history, string ip, string reason, DateTime? since) =>
        reason == "trocado" && since != null && history.Count > 0 && history[0].Ip == ip && history[0].Reason == "detetado" && history[0].Time >= since;

    void AddHistory(string ip, Net.IpInfo info, string reason, DateTime? changeSince = null)
    {
        if (SeenSinceChange(_history, ip, reason, changeSince))
        {
            var seen = _history[0];
            _history[0] = new IpHistoryEntry { Time = seen.Time, Ip = ip, Isp = info?.Short ?? seen.Isp, Reason = reason };
            Telemetry.Count("ip_changed");
            if (!_changingIp) FlashNewIp();   // mid-change it turns green once checked through the phone (ChangeIp's finally)
            WentWell("firstip");
            _s.IpHistory = _history.ToList();
            SaveSettings();
            return;
        }
        if (_history.Count > 0 && _history[0].Ip == ip) return;
        if (reason == "trocado") { Telemetry.Count("ip_changed"); if (!_changingIp) FlashNewIp(); WentWell("firstip"); }
        var h = new IpHistoryEntry { Time = DateTime.Now, Ip = ip, Isp = info?.Short, Reason = reason };
        _history.Insert(0, h);
        while (_history.Count > IpHistoryEntry.Max) _history.RemoveAt(_history.Count - 1);
        _s.IpHistory = _history.ToList();
        SaveSettings();
        UpdateHistoryEmpty();
    }

    /// <summary>
    /// Previous IPs as the page shows them: the entries themselves, or with Hide usernames on (the eye not pressed) their copies with the
    /// IP hidden and only the carrier (<see cref="IpHistoryEntry.Shown"/>), as the home IP and the IP box above. Called when the list,
    /// Hide usernames or the eye changes.
    /// </summary>
    void ShowHistory()
    {
        var hide = HideLogins && !_reveal;
        History.ItemsSource = hide ? _history.Select(h => h.Shown(true)).ToList() : _history;
        History.Cursor = TextClickShowsIp(HideLogins) ? Cursors.Hand : null;
        HomeIp.Cursor = TextClickShowsIp(HideLogins) ? Cursors.Hand : null;
    }

    /// <summary>
    /// A click on the home IP's dots shows it (as the eye), and a click on a line of Previous IPs copies its IP (as a click on the big
    /// IP): people clicked both and nothing happened. Never with Hide usernames on, even with the eye pressed: a stray click while
    /// streaming must not put an IP on screen or in the clipboard; the eye stays the one deliberate way.
    /// </summary>
    public static bool TextClickShowsIp(bool streamer) => !streamer;

    void HistoryRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (!TextClickShowsIp(HideLogins) || (e.OriginalSource as FrameworkElement)?.DataContext is not IpHistoryEntry h
            || string.IsNullOrEmpty(h.Ip)) return;
        Copy(h.Ip, Loc.T("IP copied."));
    }

    void HomeIp_Click(object sender, MouseButtonEventArgs e)
    {
        if (TextClickShowsIp(HideLogins)) Reveal_Click(sender, e);
    }

    void UpdateHistoryEmpty()
    {
        HistoryEmpty.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearHistoryBtn.Visibility = _history.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ask(Loc.T("Clear previous IPs"), Loc.T("The app uses them to tell you when a new IP is in the same range as an earlier one. Clear them?"), Loc.T("Clear"))) return;
        _history.Clear();
        _s.IpHistory = new();
        SaveSettings();
        UpdateHistoryEmpty();
    }

    void Reveal_Click(object sender, RoutedEventArgs e)
    {
        _reveal = !_reveal;
        RemaskHero();
        ShowHistory();
        RevealBtn.Content = _reveal ?"" : "";
        ShowIps();
    }

    void CopyEgressIp_Click(object sender, RoutedEventArgs e)
    {
        if (_egressPublic == null || !CopyIpShown(true, true, HideLogins, _reveal)) return;
        Copy(sender, _egressPublic, Loc.T("IP copied."));   // the button, or a click on the big IP (EgressIp_Click)
    }

    /// <summary>
    /// A click on the big IP copies it, as the Copy button beside it, only when that button is there (1.2.0: the IP was the most
    /// clicked thing on Connection that did nothing).
    /// </summary>
    public static bool IpClickCopies(Visibility copyBtn) => copyBtn == Visibility.Visible;

    void EgressIp_Click(object sender, MouseButtonEventArgs e)
    {
        if (IpClickCopies(CopyIpBtn.Visibility)) CopyEgressIp_Click(CopyIpBtn, e);   // "✓ Copied" on the Copy button beside it
    }

    async void LeakTest_Click(object sender, RoutedEventArgs e) => await RunCommand(Loc.T("Leak test"), Loc.T("testing…"), LeakTest);

    async Task<bool> LeakTest()
    {
        if (_demo) { Toast(Loc.T("Test finished: everything protected."), true); return true; }
        if (!_protOn) { Toast(Loc.T("Protection is off: turn it on first, then test it."), false); return false; }
        LeakBtn.IsEnabled = false;
        ShowProgress(Loc.T("Testing: Firewall, protection, routes and public IP…"));
        try
        {
            await SyncNow(force: true);
            if (_cs2Regions != null) _ = KeepRegionRule(_cs2Regions);   // check the CS2 rule now, not at the next 30 s tick
            await RefreshPublicIps();
            if (_s.NoPhone)
            {
                Toast(Loc.T("No phone mode: there is no protection to test. CS2 and servers see your home IP."), false);
                return false;
            }
            var bad = LeakFailures(_checks, _last?.EffectiveMode == "all");
            var (ok, text) = LeakResult(bad, _s.LockCs2, _cQuality.Ok == false, LeakOkText(_egressPublic, Blocked(_last, lower: true), _s.LockCs2 && !PhoneKnown));
            Telemetry.LeakTest(ok);
            if (ok) Log.Ok("Leak test: everything confirmed.");
            else Log.Warn(bad.Count > 0 ? "Leak test failed on: " + string.Join(", ", bad.Select(Loc.En)) : "Leak test: CS2 only through the phone is off, so servers not in the list can see the home IP.");
            Toast(text, ok);
            return ok;
        }
        finally { HideProgress(); LeakBtn.IsEnabled = true; }
    }

    /// <summary>
    /// The Checks rows that fail the leak test: only leaks. A weak connection and the regions you turned off aren't, and Other apps
    /// only is in Whole PC (in Game only red there means the whole PC is on mobile data, which costs data but leaks nothing).
    /// </summary>
    public static List<string> LeakFailures(IEnumerable<CheckItem> checks, bool wholePc) =>
        checks.Where(c => c.Ok == false && Loc.En(c.Title) is not ("Connection quality" or "Matchmaking regions") && (wholePc || Loc.En(c.Title) != "Other apps"))
            .Select(c => c.Title).ToList();

    /// <summary>The leak test's toast: what failed, or with CS2 not locked a warning instead of "No leaks", or the OK text (a weak link said apart).</summary>
    public static (bool Ok, string Text) LeakResult(IReadOnlyList<string> bad, bool lockCs2, bool weak, string okText) =>
        bad.Count > 0 ? (false, Loc.F("Warning: {0}. See Checks.", string.Join(", ", bad)))
        : !lockCs2 ? (false, Loc.T("Your servers are protected, but CS2 only through the phone is off: servers not in your list can see your home IP."))
        : (true, okText + (weak ? " " + Loc.T("The connection is weak: see Checks.") : ""));
}
