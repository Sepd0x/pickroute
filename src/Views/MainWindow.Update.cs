using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using SRT.Core;

namespace SRT;

// Update check (GitHub releases, once a day) and the update itself
public partial class MainWindow
{
    Updater.Release _update;
    bool _checkingUpdate, _updating, _justUpdated;
    bool _checkAgain;   // a forced check asked while another ran (a switch changed): it runs once that one ends
    readonly CheckWaits _waits = new();

    /// <summary>What a check found (Settings > Maintenance > Check now says it): skipped (demo, off, not due, one already running),
    /// the latest version, a newer one, or failed with its reason.</summary>
    public enum UpdateOutcome { Skipped, Latest, Found, Failed }
    public sealed record UpdateCheckResult(UpdateOutcome Outcome, string Error = null)
    {
        /// <summary>Nothing newer to install, but a newer version is on GitHub without its signature yet (Updater.Release.Pending).</summary>
        public string Pending { get; init; }
    }

    UpdateCheckResult _lastCheck;

    async Task<UpdateCheckResult> CheckForUpdates(bool force = false, bool atStart = false)
    {
        if (_demo || !_s.CheckUpdates) { ShowUpdateNotice(); return new(UpdateOutcome.Skipped); }
        // 1.2.4 (MainWindow.Replies.cs): with the update check, the developer's replies to what you sent (at most once a UTC day, and
        // only while a report you sent is open)
        _ = AskRepliesNow();
        // A switch changed while a check ran (Get test versions): that one's answer is for the old channel, so this runs after it
        if (_checkingUpdate) { _checkAgain |= force; ShowUpdateNotice(); return new(UpdateOutcome.Skipped); }
        var kind = _waits.Due(_s, force, atStart, DateTime.Now);
        if (kind == CheckKind.NotDue) { ShowUpdateNotice(); return new(UpdateOutcome.Skipped); }
        _checkingUpdate = true;
        ShowCheckNow();
        var outcome = new UpdateCheckResult(UpdateOutcome.Latest);
        try
        {
            Updater.CheckResult res;
            var test = _s.TestVersions;   // the channel this check asks
            try
            {
                using var cts = new CancellationTokenSource(50000);   // the Worker's 15 s, then GitHub's API and its redirect, 15 s each
                res = await RunCheck(_s, kind, DateTime.Now, Updater.WorkerInUse, ct: cts.Token);
            }
            catch (Exception ex)
            {
                Log.Info("Update check failed: " + ex.Message);   // offline or rate-limited: again in an hour, not every tick (_waits.Done)
                return outcome = new(UpdateOutcome.Failed, ex.Message);
            }
            if (res == null) return outcome = new(UpdateOutcome.Skipped);
            var r = res.Release;
            var wasKnown = _s.UpdateLatest;
            if (!TakeCheck(_s, test, res, DateTime.Now)) return outcome = new(UpdateOutcome.Skipped);
            // The check itself worked: a settings file that can't be written is its own Log line, and the new version is still said.
            // Written off the window's thread: its flush to a busy disk took 4 s there ("didn't respond ... CheckForUpdates")
            try
            {
                if (!_demo)
                    _ = Store.SaveInBackground(Paths.File(AppIds.Files.Settings), _s).ContinueWith(t => Log.Warn("Couldn't save the settings after the update check: " + t.Exception?.GetBaseException().Message),
                        TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (Exception ex) { Log.Warn("Couldn't save the settings after the update check: " + ex.Message); }
            if (r != null && Updater.IsNewer(r.Version, AppInfo.Version))
            {
                outcome = new(UpdateOutcome.Found);
                _update = r;
                if (wasKnown != r.Version) Log.Info($"{(r.Test ? "Test version" : "Version")} {r.Version} is available on GitHub.");
                SayNewVersion();   // where somebody can see it (MainWindow.UpdateNotice.cs)
            }
            else if (Updater.IsNewer(r?.Pending, AppInfo.Version)) outcome = new(UpdateOutcome.Latest) { Pending = r.Pending };
            return outcome;
        }
        finally
        {
            _checkingUpdate = false;
            _waits.Done(kind, outcome.Outcome == UpdateOutcome.Failed, DateTime.Now);
            if (ShowsOnCheckNow(kind, outcome)) _lastCheck = outcome;
            ShowUpdateNotice();
            if (_checkAgain) { _checkAgain = false; _ = CheckForUpdates(force: true); }
        }
    }

    /// <summary>
    /// Takes a check's answer into the settings: when it was checked and the version it found. False, and nothing
    /// changes, when the answer is for another channel than the one set now (<paramref name="askedTest"/>: Get test versions when the check
    /// started) or Check for updates was turned off meanwhile: a late answer of the test channel brought the beta back after turning it off.
    /// </summary>
    public static bool TakeCheck(Settings s, bool askedTest, Updater.CheckResult res, DateTime now)
    {
        if (!s.CheckUpdates || s.TestVersions != askedTest) return false;
        // A check by hand and an early one at start that asked GitHub leave the daily one where it was (before, they pushed the counted one,
        // and the day of a check by hand could end with no count). One counted on a new UTC day is that day's daily one, so the next is 24 h
        // later and the server never gets two the same UTC day. With no check before at all, the daily one stays due (MinValue: never)
        if (res.NotDaily) s.LastDailyCheck ??= s.LastUpdateCheck ?? DateTime.MinValue; else s.LastDailyCheck = now;
        s.LastUpdateCheck = now;
        var r = res.Release;
        // The server only names a version newer than this one: "nothing newer" from it leaves what GitHub said last as it is
        if (!res.Worker || r != null)
        {
            s.UpdateLatest = r?.Version;
            s.UpdateLatestTest = r?.Test == true;
        }
        return true;
    }

    // ------------------------------------------------------------ Settings > Maintenance > Check now
    // The only way to force an update was turning on Get test versions. Check for updates on asked once, by itself, and
    // said nothing when there was nothing newer. Check now asks GitHub on the channel set in Settings > General and says what it found.
    // In Maintenance, right under App, because App already has the 7 things a group may have (DESIGN.md).

    async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast(Loc.T("Demo: update."), true); return; }
        if (_checkingUpdate || !_s.CheckUpdates) { ShowCheckNow(); return; }
        var r = await CheckForUpdates(force: true);
        if (r.Outcome == UpdateOutcome.Latest) Log.Info($"Update check by hand: {AppInfo.Version} is the latest version.");
    }

    /// <summary>The Check now row: the button (only with Check for updates on, and not while a check runs) and the line under it.</summary>
    void ShowCheckNow()
    {
        if (CheckNowBtn == null) return;
        CheckNowBtn.IsEnabled = _s.CheckUpdates && !_checkingUpdate;
        CheckNowBtn.ToolTip = _s.CheckUpdates ? Loc.T("Asks GitHub now for the newest version on the channel above.")
            : Loc.T("Turn on Check for updates first.");
        CheckNowText.Text = _checkingUpdate ? Loc.T("Checking…") : CheckNowSays(_lastCheck, _s.LastUpdateCheck, _s.CheckUpdates ? _s.UpdateLatest : null, _s.UpdateLatestTest, AppInfo.Version);
    }

    /// <summary>
    /// The line under Check now: the last check failed (and why), a newer version is known (the same words as its notification), or this
    /// is the latest version and when that was checked; "Not checked yet." before the first check.
    /// </summary>
    public static string CheckNowSays(UpdateCheckResult last, DateTime? lastAt, string known, bool knownTest, string current) =>
        last?.Outcome == UpdateOutcome.Failed ? Loc.F("Couldn't check: {0} Try again later.", Sentence(last.Error))
        : Updater.IsNewer(known, current) ? UpdateToast(Updater.Clean(known), knownTest)
        // A newer release still without its signature: this isn't the latest version, only the newest one that can be installed now
        : lastAt is DateTime p && Updater.IsNewer(last?.Pending, current)
            ? Loc.F("Version {0} is on GitHub but isn't signed yet, so it can't be installed. You have {1}. Checked {2}.", Updater.Clean(last.Pending), Updater.Clean(current), Fmt.When(p))
        : lastAt is DateTime t ? Loc.F("You have the latest version ({0}). Checked {1}.", Updater.Clean(current), Fmt.When(t))
        : Loc.T("Not checked yet.");

    /// <summary>An error message as a sentence: a full stop at the end, if it has none.</summary>
    static string Sentence(string s) => string.IsNullOrWhiteSpace(s) ? Loc.T("no answer.") : s.TrimEnd().EndsWith('.') ? s.TrimEnd() : s.TrimEnd() + ".";

    /// <summary>
    /// One update check with these settings. None with Check for updates off. By hand (<paramref name="manual"/>: the
    /// switches) it asks GitHub; the automatic one asks <paramref name="worker"/> when the count is on and GitHub was asked in the last
    /// week (Updater.ViaWorker), else GitHub. A check that asked GitHub is noted, for the weekly one. Static, with the network passed
    /// in, so the tests see every request.
    /// The asking runs off the window's thread: a request's setup (Windows' proxy lookup can take seconds on a new PC), the server's
    /// answer, the JSON of GitHub's releases and the Log lines on the way all held the window before ("didn't respond for 6 s ...
    /// CheckForUpdates"). Only the settings are read and written on the caller's thread, before and after.
    /// </summary>
    public static async Task<Updater.CheckResult> RunCheck(Settings s, bool manual, DateTime now, string worker, HttpMessageHandler handler = null,
        Func<bool, CancellationToken, Task<Updater.Release>> github = null, CancellationToken ct = default)
    {
        if (!s.CheckUpdates) return null;
        var (test, count, lastGithub) = (s.TestVersions, s.CountUpdateCheck == true, s.LastGithubCheck);
        var res = await Task.Run(() => Updater.Check(test, manual, count, lastGithub, now, AppInfo.Version, worker, handler, github, ct), ct);
        if (!res.Worker) s.LastGithubCheck = now;
        return res;
    }

    /// <summary>
    /// One check of this kind (<see cref="CheckDue"/>): by hand, and an early one at start on the same UTC day as the last daily check,
    /// ask GitHub (nothing counted); the daily one and an early one on a new UTC day go the automatic way. The two that asked GitHub come
    /// back marked <see cref="Updater.CheckResult.NotDaily"/>, so <see cref="TakeCheck"/> leaves the daily one where it was, unless the
    /// daily one would have asked GitHub too (the count off, no server in this build, the weekly one due): then it is the daily one, and
    /// turning Check for updates on doesn't ask GitHub twice in 5 s. None when not due.
    /// </summary>
    public static async Task<Updater.CheckResult> RunCheck(Settings s, CheckKind kind, DateTime now, string worker, HttpMessageHandler handler = null,
        Func<bool, CancellationToken, Task<Updater.Release>> github = null, CancellationToken ct = default)
    {
        if (kind == CheckKind.NotDue) return null;
        var byHand = kind is CheckKind.ByHand or CheckKind.EarlyUncounted;
        var dailyAsksServer = Updater.ViaWorker(false, s.CountUpdateCheck == true, worker, s.LastGithubCheck, now);   // before this check notes GitHub
        var res = await RunCheck(s, byHand, now, worker, handler, github, ct);
        return res != null && byHand && dailyAsksServer ? res with { NotDaily = true } : res;
    }

    /// <summary>
    /// The automatic check is due: never checked, or the last check is 24 h old or more, or in the future (a clock put back
    /// held it until 24 h after that future date, while the tick that calls it already saw it as due, Fmt.Stale). Not within the hour after
    /// a failed check, unless that hour is more than an hour away (the clock was put back after the failure). In UTC: across a change of
    /// the clocks two local times a day apart are 23 or 25 hours apart, and a daily check 23 hours after the last one could be counted
    /// twice on one UTC day.
    /// </summary>
    public static bool AutoCheckDue(DateTime? last, DateTime retryAt, DateTime now, TimeSpan? every = null)
    {
        var n = now.ToUniversalTime();
        var due = last is not DateTime l || n - l.ToUniversalTime() >= (every ?? TimeSpan.FromHours(24)) || n < l.ToUniversalTime();
        var r = retryAt.ToUniversalTime();
        return due && !(n < r && r - n <= TimeSpan.FromHours(1));
    }

    /// <summary>How old the last check may be at the app's start before it checks again (the timer keeps 24 h).</summary>
    public static readonly TimeSpan StartCheckEvery = TimeSpan.FromHours(12);

    /// <summary>
    /// 1.2.4: at the app's start (<paramref name="atStart"/>) the check is due 12 h after the last one, not 24: a version out a few
    /// hours after the last check was seen only a day after it, even when the app was opened again. Same rules otherwise (<see cref="AutoCheckDue"/>).
    /// </summary>
    public static bool StartCheckDue(bool atStart, DateTime? last, DateTime retryAt, DateTime now) =>
        atStart && AutoCheckDue(last, retryAt, now, StartCheckEvery);

    /// <summary>What a check is (<see cref="CheckDue"/>): not due, the daily one, by hand (Check now, the switches), or an early one at
    /// start, counted (a new UTC day) or not (the same UTC day as the last daily check: it asks GitHub).</summary>
    public enum CheckKind { NotDue, Daily, ByHand, Early, EarlyUncounted }

    /// <summary>
    /// The one decision for the check at start, the timer's and Check now's. The daily one is due 24 h after the last daily check
    /// (<see cref="Settings.LastDailyCheck"/>, or the last check in a settings file from before), so a check that asked GitHub (by hand,
    /// early) doesn't push it; at start a check is also due 12 h after the last check of any kind (<see cref="StartCheckDue"/>), counted
    /// when the last daily one was on another UTC day: a check by hand in the morning left that day with no count. On a new UTC day it is
    /// also due 12 h after the last daily one, even with a check by hand since: that check is never counted, so it can't take the day's
    /// count away. <paramref name="retryAt"/> holds the daily one after it failed, <paramref name="earlyRetryAt"/> the early one: a failed
    /// early check (no network yet at a start with Windows) never holds the daily one.
    /// </summary>
    public static CheckKind CheckDue(Settings s, bool force, bool atStart, DateTime retryAt, DateTime now, DateTime earlyRetryAt = default)
    {
        if (force) return CheckKind.ByHand;
        var daily = s.LastDailyCheck ?? s.LastUpdateCheck;
        if (AutoCheckDue(daily, default, now)) return AutoCheckDue(daily, retryAt, now) ? CheckKind.Daily : CheckKind.NotDue;
        var newDay = !EarlyUncounted(true, daily, now);
        if (!StartCheckDue(atStart, s.LastUpdateCheck, earlyRetryAt, now) && !(newDay && StartCheckDue(atStart, daily, earlyRetryAt, now))) return CheckKind.NotDue;
        return newDay ? CheckKind.Early : CheckKind.EarlyUncounted;
    }

    /// <summary>
    /// The waits after a failed check (offline or rate-limited: not again every tick). An hour for the daily one and a check by hand; an
    /// hour of its own for an early one at start, which the timer then does again: a start with Windows often has no network yet, and that
    /// early check was lost while its hour held the daily one. Any check that works ends the early one still to do.
    /// </summary>
    public sealed class CheckWaits
    {
        public DateTime RetryAt, EarlyRetryAt;
        /// <summary>An early check at start failed: the timer does it again once its hour is over.</summary>
        public bool EarlyPending;

        /// <summary><see cref="CheckDue"/> with these waits: an early check still to do counts as at start.</summary>
        public CheckKind Due(Settings s, bool force, bool atStart, DateTime now) => CheckDue(s, force, atStart || EarlyPending, RetryAt, now, EarlyRetryAt);

        /// <summary>A check of this kind ended (<paramref name="failed"/>: it got no answer).</summary>
        public void Done(CheckKind kind, bool failed, DateTime now)
        {
            if (!failed) { EarlyPending = false; return; }
            if (kind is CheckKind.Early or CheckKind.EarlyUncounted) { EarlyRetryAt = now.AddHours(1); EarlyPending = true; }
            else RetryAt = now.AddHours(1);
        }
    }

    /// <summary>
    /// The Check now line takes this check's outcome: not a skipped one, and not an early check at start that failed (no network yet,
    /// a start with Windows): that one stays in the Log, so the line doesn't say "Couldn't check" while the daily check is fine.
    /// </summary>
    public static bool ShowsOnCheckNow(CheckKind kind, UpdateCheckResult outcome) =>
        outcome.Outcome != UpdateOutcome.Skipped && !(outcome.Outcome == UpdateOutcome.Failed && kind is CheckKind.Early or CheckKind.EarlyUncounted);

    /// <summary>
    /// An early check at start (<see cref="CheckDue"/>) on the same UTC day as the last daily check asks GitHub, as a check by hand
    /// does, so the project's server counts at most one check a UTC day per install (README > Telemetry > Update check). On a new
    /// UTC day it goes the usual way and is counted: someone who opens the app every day for a short while, a little earlier each day,
    /// had a check (and a count) only every other day.
    /// </summary>
    public static bool EarlyUncounted(bool early, DateTime? last, DateTime now) =>
        early && last is DateTime t && t.ToUniversalTime().Date == now.ToUniversalTime().Date;

    // ------------------------------------------------------------ 1.2.0: the open-app signal (Updater.SignalOpen)
    DateTime _nextOpenSignal;   // UTC; MinValue: the first goes at the first tick after the window opens
    bool _openSignalSaid;

    /// <summary>From each tick (every 5 s): an open-app signal when it is due and allowed. The real update check stays once a day.</summary>
    void OpenSignalTick()
    {
        var worker = Updater.WorkerInUse;
        if (!Updater.OpenSignalOn(_s.CheckUpdates, _s.CountUpdateCheck, _demo, worker)) return;
        var now = DateTime.UtcNow;
        if (!Updater.OpenSignalDue(_nextOpenSignal, now)) return;
        _nextOpenSignal = Updater.NextOpenSignal(now, Random.Shared.NextDouble());
        if (!_openSignalSaid) { _openSignalSaid = true; Log.Info("Update signal: anonymous, no ID. Off with Count daily update checks."); }
        var devPc = Telemetry.OnDevPc;
        _ = OpenSignal(_s, _demo, devPc, worker);
        if (_s.FirstOpenPending && !_firstOpenTried) { _firstOpenTried = true; _ = FirstOpenSignal(_s, _demo, devPc, worker, SaveSettings); }
    }

    /// <summary>
    /// One open-app signal (<see cref="Updater.SignalOpen"/>) on the channel of Get test versions, under the switches of
    /// <see cref="Updater.OpenSignalOn"/>. Never from the developer's PC (<paramref name="devPc"/>, Telemetry.OnDevPc), as the first-start
    /// count: its own copy and the test builds there aren't people with the app open, and they made the open apps and the dashboard's
    /// freshness count them. Off the window's thread, like the update check (RunCheck). True when the server took it.
    /// </summary>
    public static Task<bool> OpenSignal(Settings s, bool demo, bool devPc, string worker, HttpMessageHandler handler = null)
    {
        if (devPc || !Updater.OpenSignalOn(s.CheckUpdates, s.CountUpdateCheck, demo, worker)) return Task.FromResult(false);
        var test = s.TestVersions;
        return Task.Run(() => Updater.SignalOpen(worker, test, handler));
    }

    // ------------------------------------------------------------ 1.2.3: the first-start count (Updater.SignalFirst)
    bool _firstOpenTried;   // once per start: one that didn't arrive goes again at the next start

    /// <summary>
    /// At a new install's first start (<paramref name="firstStart"/>, whatever the answer to the usage stats), with the count on as for
    /// the open-app signal (<see cref="Updater.OpenSignalOn"/>), and not on the developer's PC (<paramref name="devPc"/>, Telemetry.OnDevPc): the
    /// first start is marked to be counted. True when it was marked (then save).
    /// </summary>
    public static bool MarkFirstOpen(Settings s, bool firstStart, bool demo, bool devPc, string worker)
    {
        if (!firstStart || devPc || !Updater.OpenSignalOn(s.CheckUpdates, s.CountUpdateCheck, demo, worker)) return false;
        s.FirstOpenPending = true;
        return true;
    }

    /// <summary>
    /// One start's first-start count, beside the open-app signal and under the same switches: sent when still to be counted, and no longer
    /// to be counted once the server took it (saved with <paramref name="save"/>). Anything else (no network, an older server) leaves it
    /// for the next start, with nothing shown. Never from the developer's PC. True when the server took it.
    /// </summary>
    public static async Task<bool> FirstOpenSignal(Settings s, bool demo, bool devPc, string worker, Action save, HttpMessageHandler handler = null)
    {
        if (!s.FirstOpenPending || devPc || !Updater.OpenSignalOn(s.CheckUpdates, s.CountUpdateCheck, demo, worker)) return false;
        var test = s.TestVersions;
        // Off the window's thread, like the open-app signal; what follows comes back to the thread that called it
        if (!await Task.Run(() => Updater.SignalFirst(worker, test, handler))) return false;
        s.FirstOpenPending = false;
        try { save(); }
        catch (Exception ex) { Log.Warn("Couldn't save the settings (" + ex.Message + ")."); }
        return true;
    }

    /// <summary>
    /// The toast when the check finds a newer version; a test version (pre-release) says so. 1.2.0: it also says that what you
    /// set stays and how long it takes (9 saw it in a week, 1 updated: it only said where to click).
    /// </summary>
    public static string UpdateToast(string v, bool test) => test
        ? Loc.F("Test version {0} is out. Click Update above the version number.", v)
        : Loc.F("Pickroute {0} is available. Click Update above the version number: it takes a few seconds and keeps your settings.", v);

    /// <summary>The Update button's tooltip.</summary>
    public static string UpdateTip(string v, bool test) =>
        test ? Loc.F("Test version {0} is available. Downloads it from GitHub, checks its SHA-256 and restarts the app.", v)
        : Loc.F("Version {0} is available. Downloads it from GitHub, checks its SHA-256 and restarts the app.", v)
          + " " + Loc.T("Your settings, servers and accounts stay as they are.");

    /// <summary>The version in the Update question: "test version 0.1.0-beta.12" or "version 0.1.0-beta.12".</summary>
    public static string UpdateWhat(string v, bool test) => test ? Loc.F("test version {0}", v) : Loc.F("version {0}", v);

    /// <summary>
    /// The Update question's text: what it downloads, that the file is checked before it replaces the app, that what you set
    /// stays; then what happens to protection. <paramref name="note"/> is MobileDataNote.
    /// </summary>
    public static string UpdateQuestion(string v, bool test, string size, string note, bool protOn) =>
        Loc.F("Download {0}{1} from GitHub, check its SHA-256 and restart the app?{2}", UpdateWhat(v, test), size, note)
        + "\n\n" + Loc.T("Your settings, servers and accounts stay as they are.")
        + "\n\n" + (!protOn ? Loc.T("Protection stays off, as now.") : Loc.T("Protection stays on while it restarts. If you are on a server, you will be disconnected for a few seconds while the new version checks the phone's IP."));

    void ShowUpdateNotice()
    {
        var v = _s.UpdateLatest;
        var show = _s.CheckUpdates && Updater.IsNewer(v, AppInfo.Version);
        UpdateBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) UpdateBtn.ToolTip = UpdateTip(v, _s.UpdateLatestTest);
        FitSideNav();   // the sidebar's rows make room for the button (or take it back)
        ShowCheckNow();
    }

    /// <summary>
    /// Update's question, once GitHub answered (up to 20 s after the click): a question that opened meanwhile (a new account's Restart
    /// Steam?, an offer) is answered first, instead of being closed with a no.
    /// </summary>
    async Task<bool> AskUpdate(Updater.Release r, string size)
    {
        await OpenQuestionFirst();
        return await Ask(Loc.T("Update Pickroute"), UpdateQuestion(r.Version, r.Test, size, MobileDataNote(), _protOn) + UpdateCs2Note(Steam.Cs2Running), Loc.T("Update"));
    }

    /// <summary>The version a click installs: the newest, or the one known when it was clicked if the search fails (_update can change while it runs).</summary>
    async Task<Updater.Release> LatestForClick(Func<CancellationToken, Task<Updater.Release>> search)
    {
        var known = _update;
        return _update = await Updater.LatestOrKnown(search, known, AppInfo.Version, TimeSpan.FromSeconds(20),
            ex => Log.Warn(UpdateFailure.LogLine(ex, known.Version) + " Going on with the version the last check found."));
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        // Remove everything running: an update installed under it put back the Installed apps entry and the Start menu link
        if (_updating || _removing) return;
        if (_demo) { Toast(Loc.T("Demo: update."), true); return; }
        if (_opensNext != null) { Toast(_opensNext, Tone.Info); return; }   // already in place: this copy, renamed, can't install again
        _updating = true;
        // the sidebar's button or the band's: the one pressed says so (the steps are on Connection's progress line)
        using var busy = Busy(sender, "Updating…");
        HoldUpdateButton(pressed: sender == UpdateBtn);
        string sha = null;
        Updater.Release r = null;   // the one this click installs: _update can change meanwhile (a check that ends, Get test versions turned off)
        try
        {
            ShowProgress(Loc.T("Checking GitHub for the latest version…"));
            r = await LatestForClick(ct => Updater.Latest(_s.TestVersions, ct));
            if (r == null || !Updater.IsNewer(r.Version, AppInfo.Version))
            {
                _s.UpdateLatest = r?.Version;
                _s.UpdateLatestTest = r?.Test == true;
                SaveSettings();
                ShowUpdateNotice();
                Toast(NothingToInstallSays(r, AppInfo.Version), true);
                return;
            }
            // Never installs without the release's own hash; the dev build (DLLs next to the exe) can't replace itself either.
            if (NoInstallReason(r, Updater.CanSelfUpdate) is string why)
            {
                Log.Warn($"Update {r.Version}: {Loc.En(why)}");
                ToastWithReleasePage(why, Tone.Warn, r);
                _ = OpenReleasePage(r.PageUrl);
                return;
            }
            HideProgress();
            var size = r.Size > 0 ? Loc.F(" (about {0} MB)", Math.Max(1, (r.Size + 500_000) / 1_000_000)) : "";
            if (!await AskUpdate(r, size)) { Telemetry.Count("upd_declined"); return; }
            Telemetry.Count("upd_accepted");
            ShowProgress(Loc.T("Downloading the update…"));
            // This click takes over from an earlier version Windows blocked; blocked again, it is kept again
            var progress = new Progress<string>(t => ProgressText.Text = t);
            var percent = new Progress<int>(ShowDownloadPercent);
            try { sha = await _download.Run(ct => UpdateRetry.TakeOver(() => Updater.Download(r, progress, ct, percent: percent))); }
            finally { HideDownloadPercent(); }
            if (sha == null || _sessionEnding) { DownloadClosed(r.Version); return; }   // closing the app instead (MainWindow.UpdateClose.cs)
            if (_removing) { Log.Info($"Update {r.Version} not installed: Remove everything started while it downloaded."); return; }
            Log.Ok($"Update {r.Version} downloaded, SHA-256 matches ({sha[..12]}…). Restarting.");
            ProgressText.Text = Loc.T("Restarting…");
            await Telemetry.BeforeRestartAsync();   // beta.13: the stats go and are saved before the new copy reads them (they arrived twice)
            // Off the window's thread: Install reads the 60 MB exe twice for its SHA-256, which held the window. What frees the
            // hotkeys and the single-instance lock still runs on the window's thread (the lock is released by the thread that holds it)
            // Windows' Smart App Control may refuse the new exe at first: Install tries again by itself and says so on the progress line
            await Task.Run(() => Updater.Install(sha, () => Dispatcher.Invoke(() => LeaveForNew(PrepareExitForUpdate)), t => Dispatcher.Invoke(() => ProgressText.Text = t), maySwap: () => Dispatcher.Invoke(BeginSwap), leaving: () => _sessionEnding));
            // The app was closed while Windows was asked, or Windows itself is going: nothing was renamed (PrepareExitForUpdate, right
            // before the new copy starts, sets _closingDone), and that close goes on by itself
            if (_swap == null || !_closingDone) { Telemetry.AfterFailedRestart(); DownloadClosed(r.Version); return; }
            EndSwap();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Telemetry.AfterFailedRestart();   // beta.13: the install failed after BeforeRestart, so this copy counts again
            Log.Error(UpdateFailure.LogLine(ex, r?.Version, AppInfo.Version));
            Telemetry.Count("upd_failed");
            if (UpdateFailure.Of(ex) == UpdateFailKind.WindowsRefused) Telemetry.Count("upd_blocked");
            var later = KeepForLater(ex, sha, r?.Version);
            SayUpdateFailed(ex, later, r);
            StayAfterFailedUpdate();
        }
        finally { HideProgress(); _updating = false; FreeUpdateButton(); EndSwap(); }
    }

    /// <summary>The new version didn't start, so this copy goes on: it takes back what <see cref="PrepareExitForUpdate"/> let go of.</summary>
    void StayAfterFailedUpdate()
    {
        // Without a swap nothing was let go of: _closingDone is then a close under way, which stays
        if (_closingDone && _swap != null) { _closingDone = false; RegisterHotkeys(); App.ReacquireSingleInstance(); Crash.Resume(); }
    }

    /// <summary>
    /// An Update that failed, on screen. An error stays until it is closed, with the way to the release page. A version Windows blocked has
    /// no button: the release page has the same file, blocked too. When the app is going to try it again by itself
    /// (<paramref name="later"/>) nothing is left to do, so it is a warning that goes away and stays unread in the notice center.
    /// </summary>
    /// <param name="release">The one it was installing; null: it failed before knowing one.</param>
    void SayUpdateFailed(Exception ex, bool later, Updater.Release release)
    {
        var says = UpdateFailureSays(ex, AppInfo.Version, later, release?.Version);
        if (UpdateFailure.Of(ex) != UpdateFailKind.WindowsRefused) ToastWithReleasePage(says, Tone.Error, release);
        else ToastNoButton(says, later ? Tone.Warn : Tone.Error);
    }

    /// <param name="release">Whose page the button opens; null: the latest one's.</param>
    void ToastWithReleasePage(string text, Tone tone, Updater.Release release)
    {
        var page = release?.PageUrl;   // not _update: it can be another version when the button is clicked
        Toast(text, tone, "Open GitHub", () => OpenReleasePage(page));
    }

    /// <summary>A release's page (null: the latest one's), in the signed-in user's browser; a browser that didn't open is said.</summary>
    Task OpenReleasePage(string page)
    {
        if (OpenUrl(page ?? Updater.LatestPage) is string why) Toast(why, Tone.Warn);
        return Task.CompletedTask;
    }

    /// <summary>
    /// What Update says when it failed, one text per <see cref="UpdateFailKind"/>. Each is a whole sentence in the language files, so the
    /// Log keeps it in English. A download that didn't pass the check isn't sent to the release page: the same file would be there.
    /// <paramref name="later"/>: Windows blocked it (<paramref name="next"/>) and the app is going to try again by itself (<see cref="UpdateRetry"/>).
    /// </summary>
    public static string UpdateFailureSays(Exception ex, string current, bool later = false, string next = null) => UpdateFailure.Of(ex) switch
    {
        // The new version didn't start and the one before couldn't go back to its name: "nothing changed" would be false
        UpdateFailKind.RollbackFailed when ex is Updater.RollbackFailedException { Tried: false } stopped => StoppedInstallSays(stopped, next),
        UpdateFailKind.RollbackFailed when ex is Updater.RollbackFailedException lost => RollbackFailedSays(lost.OldExe, lost.Exe, lost.NewInPlace),
        UpdateFailKind.WindowsRefused => Updater.BlockedSays(current, next, later),
        UpdateFailKind.Unreachable => Loc.T("Update failed: the app couldn't reach GitHub, or GitHub didn't answer in time. This version keeps working. Check the internet and try again, or download it from the release page."),
        UpdateFailKind.GithubAnswer => Loc.T("Update failed: GitHub answered with an error, or with something the app couldn't use. This version keeps working. Try again later, or download it from the release page."),
        UpdateFailKind.DownloadStopped => Loc.T("Update failed: the download stopped before the end. This version keeps working. Check the internet and try again, or download it from the release page."),
        UpdateFailKind.DiskFull => Loc.T("Update failed: there isn't enough free space on the drive Pickroute is on. This version keeps working. Free some space and try again."),
        UpdateFailKind.FileBlocked => Loc.T("Update failed: a file the update needs is in use, or Windows denied access to it. This version keeps working. Try again later, or download it from the release page."),
        UpdateFailKind.NotVerified => Loc.T("Update failed: the new version didn't pass the signature and SHA-256 check, so nothing was installed. This version keeps working. Try again later."),
        _ => UpdateFailedText(string.IsNullOrWhiteSpace(ex.Message) ? ErrorWords.Of(ex) : ex.Message),
    };

    /// <summary>
    /// The update didn't start and the version before it couldn't go back to its name (<see cref="Updater.RollbackFailedException"/>):
    /// the app still runs, but the shortcuts and Start with Windows point to nothing, or to the new version that didn't start
    /// (<see cref="Updater.RollbackFailedException.NewInPlace"/>). Says how to fix it, never that nothing changed.
    /// </summary>
    public static string RollbackFailedSays(string oldExe, string exe, bool newInPlace = false) => newInPlace
        ? Loc.F("The new version didn't start, and it is still in the app's place. To fix it, delete {1} and rename {0} to {1}, or download Pickroute from the release page and install it again: your settings, servers and accounts stay.", oldExe, Path.GetFileName(exe))
        : Loc.F("The new version didn't start, and the app couldn't put itself back in place. To fix it, rename {0} to {1}, or download Pickroute from the release page and install it again: your settings, servers and accounts stay.", oldExe, Path.GetFileName(exe));

    /// <summary>
    /// The install stopped before anybody started the new version, and the app couldn't go back to its name. It never says that the version
    /// didn't start: with it in place there is nothing to fix, and deleting it would leave the shortcuts with nothing to open.
    /// </summary>
    static string StoppedInstallSays(Updater.RollbackFailedException stopped, string version) => stopped.OpensNextTime
        ? Loc.F("Pickroute {0} is installed. Quit Pickroute and open it again to use it.", version)
        : Loc.F("The update stopped halfway, and the app couldn't put itself back in place. To fix it, rename {0} to {1}, or download Pickroute from the release page and install it again: your settings, servers and accounts stay.", stopped.OldExe, Path.GetFileName(stopped.Exe));

    /// <summary>An update that didn't install: why, that this version still works, and the other way to get the new one.</summary>
    public static string UpdateFailedText(string error) =>
        Loc.F("Update failed: {0} This version keeps working. Try again later, or download it from the release page.", EndSentence(error));

    /// <summary>Update found nothing newer to install: the latest version, or a newer one on GitHub that isn't signed yet (it can't be installed).</summary>
    public static string NothingToInstallSays(Updater.Release r, string current) =>
        Updater.IsNewer(r?.Pending, current) ? Loc.F("Version {0} is on GitHub but isn't signed yet, so it can't be installed. Try again later.", Updater.Clean(r.Pending))
        : Loc.T("You already have the latest version.");

    /// <summary>
    /// Under the Update question while CS2 is open: close the game first, because in full screen it hides the app while it restarts.
    /// Update still goes on with CS2 open.
    /// </summary>
    public static string UpdateCs2Note(bool cs2Open) => cs2Open
        ? "\n\n" + Loc.T("CS2 is open. Close the game before you update: in full screen it can hide the app while it restarts. Update also works with CS2 open.")
        : "";

    /// <summary>Why Update opens the release page instead of installing (null: it installs). Each case its own reason.</summary>
    public static string NoInstallReason(Updater.Release r, bool canSelfUpdate) =>
        r.ExeUrl == null ? Loc.F("This release has no {0}. Opened the release page.", Updater.ReleaseExe)   // the name releases carry since 1.1.0
        : r.ShaUrl == null ? Loc.T("This release has no .sha256 file, so the app won't install it. Opened the release page.")
        : r.SigUrl == null ? Loc.T("This release isn't signed with the project's key, so the app won't install it. Opened the release page.")
        : !canSelfUpdate ? Loc.T("This copy of the app can't replace itself (a development or recording build). Opened the release page.")
        : null;

    /// <summary>For a download question: a warning when the rest of the PC goes out through the phone right now.</summary>
    string MobileDataNote() => _last?.PcDefaultIsEgress == true ? "\n\n" + Loc.T("This download goes through the phone's mobile data.") : "";

    /// <summary>Frees the hotkeys and the single-instance lock for the new copy. The rules stay: protection doesn't drop.</summary>
    void PrepareExitForUpdate()
    {
        _closingDone = true;
        UnregisterHotkeys();
        // 1.1.2: the marker goes before the lock: the new copy takes the lock at once, and must not find this one's marker (it would
        // say the last session didn't close normally, and ask about a crash)
        Crash.Ended();
        App.ReleaseSingleInstance();
    }

    void AfterUpdateStart()
    {
        _ = Updater.CleanupOld();
        _ = RetryBlockedUpdates();   // MainWindow.UpdateRetry.cs: a version you accepted and Windows blocked
        if (!_justUpdated) return;
        if (_startArgs.Contains(AppIds.Args.Restored)) { AfterRestoreStart(); return; }   // a restart for a backup, not an update
        Telemetry.Count("upd_done");
        Log.Ok($"Updated to {AppInfo.Version}.");
        if (_startArgs.Contains(AppIds.Args.ByItself)) _ = SayUpdatedByItself(AppInfo.Version);   // nobody clicked: what changed too (MainWindow.UpdateChoice.cs)
        else Toast(Loc.F("Updated to {0}.", AppInfo.Version), true);
    }

    /// <summary>
    /// Opens a web page in the browser as the signed-in user (a browser started by the app would have admin rights). Null when it opened;
    /// otherwise what happened, for a click to say it (Get key did nothing on screen when Explorer couldn't open it).
    /// </summary>
    static string OpenUrl(string url)
    {
        if (ShellLaunch.OpenAsUser(url, "", null) is not string why) { Starting(); return null; }   // the browser takes a few seconds to show
        // No fallback that starts the browser from here: it would run as admin. The link goes to the clipboard instead.
        bool copied;
        try { Clipboard.SetText(url); copied = true; } catch { copied = false; }
        return OpenUrlSays(url, why, copied);
    }

    /// <summary>A link that didn't open in the browser (<paramref name="why"/>; null: it opened): copied to paste, or to open by hand.</summary>
    public static string OpenUrlSays(string url, string why, bool copied) =>
        why == null ? null
        : copied ? Loc.F("Couldn't open the browser ({0}). The link is copied: paste it into your browser.", why)
        : Loc.F("Couldn't open the browser ({0}) or copy the link. Open {1} by hand.", why, url);

    void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        _s.CheckUpdates = CheckUpdatesBox.IsChecked == true;
        CountUpdatesBox.IsEnabled = _s.CheckUpdates;
        SaveSettings();
        ShowContacts();
        ShowDataUpdates();   // Data updates go with the update check
        ShowUpdateChoice();   // and with no check there is nothing to install
        if (_s.CheckUpdates) _ = CheckForUpdates(force: true);
        else ShowUpdateNotice();
    }

    /// <summary>Settings > Updates > Count daily update checks. Takes effect at the next automatic check; nothing is sent now.</summary>
    void CountUpdates_Click(object sender, RoutedEventArgs e)
    {
        _s.CountUpdateCheck = CountUpdatesBox.IsChecked == true;
        SaveSettings();
        ShowContacts();
        Log.Info(_s.CountUpdateCheck == true ? "Update check count on: the daily check asks the project's server, which counts it (no ID, no IP kept)."
            : "Update check count off: the daily check asks GitHub.");
    }

    /// <summary>Settings > Updates > Get test versions. Turned off, a test version already seen is no longer offered.</summary>
    void TestVersions_Click(object sender, RoutedEventArgs e)
    {
        _s.TestVersions = TestVersionsBox.IsChecked == true;
        if (!_s.TestVersions && _s.UpdateLatestTest) { _s.UpdateLatest = null; _s.UpdateLatestTest = false; _update = null; }
        SaveSettings();
        if (_s.CheckUpdates) _ = CheckForUpdates(force: true);
        else ShowUpdateNotice();
    }

    /// <summary>
    /// The older install folder stayed only for its SRT_Dados after the move (Relocate.Finish): asked once, when the window is free,
    /// whether it goes to the Recycle Bin (never deleted for good). Yes or no, it isn't asked again; a failure is a Log line.
    /// </summary>
    async Task AskOldFolderAtStart()
    {
        if (_demo || Rec.On || _s.OldFolderAsked) return;
        try
        {
            await App.StartTidy;   // Finish waits for the new copy to settle first
            var p = Relocate.Real;
            var (settings, notOlder) = Relocate.NewSettings(p);
            if (!Relocate.AskOldData(Relocate.Last?.OnlyData == true, Relocate.HasData(p.OldDir), settings, notOlder, _s.OldFolderAsked)) return;
            // Never over another question, a layer, a command or the game: it waits for a free moment (a later start asks otherwise)
            var until = DateTime.UtcNow + TimeSpan.FromMinutes(30);
            while (!IsVisible || WindowState == WindowState.Minimized || LayerOpen() || PagePanel.Visibility == Visibility.Visible || OwnedWindows.Count > 0
                   || CommandBusy || _doorsDue || _updating || _removing || Cs2Launch.InFront())
            {
                if (_closingDone || DateTime.UtcNow > until) return;
                await Task.Delay(2000);
            }
            _s.OldFolderAsked = true;
            SaveSettings();
            var yes = await Ask(Loc.T("The old copy"),
                Loc.F("Pickroute runs from {0} with your settings now. The old folder {1} still has an older copy of your settings folder.", p.NewDir, p.OldDir)
                + "\n\n" + Loc.T("Send it to the Recycle Bin? You can get it back from there."),
                Loc.T("Send to Recycle Bin"), Loc.T("Keep it"));
            if (!yes) { Log.Info($"{p.OldDir} stays (Keep it). The app won't ask again."); return; }
            Relocate.RecycleOldDir(p, Relocate.Unsafe, SteamCleanup.Recycle, s => Log.Info(s));
        }
        catch (Exception ex) { Log.Warn("The old folder: " + ex.Message); }
    }
}
