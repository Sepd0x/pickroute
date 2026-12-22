using System.Windows;
using SRT.Core;

namespace SRT;

// CS2's launch options: -condebug -conclearlog added in Steam, so kicks and bans are seen when Steam opens CS2 too
public partial class MainWindow
{
    static string SteamUserData => Steam.InstallDir() is string d ? Path.Combine(d, "userdata") : null;

    /// <summary>The Settings button is running: the hook that runs when the app closes Steam leaves it to the button.</summary>
    volatile bool _launchOptsManual;

    /// <summary>At start: a first pass if Steam is closed now.</summary>
    void InitLaunchOptions()
    {
        if (_demo) return;
        AddLaunchOptionsIfSteamClosed();
    }

    /// <summary>
    /// Passed to each Steam close the app makes (account switch, Steam restarted through the phone, adding an account): the launch
    /// options go in while Steam is closed. Null in the demo.
    /// </summary>
    Action WhileSteamClosed => _demo ? null : () =>
    {
        if (_s.Cs2LaunchOptions && !_launchOptsManual) LogLaunchOptions(ApplyLaunchOptions(), quiet: true);
    };

    /// <summary>With Steam closed, adds them now (in the background). With Steam open, the next time the app closes it.</summary>
    void AddLaunchOptionsIfSteamClosed()
    {
        if (_demo || !_s.Cs2LaunchOptions || !Steam.Closed) return;
        _ = Task.Run(() =>
        {
            var r = ApplyLaunchOptions();
            Dispatcher.BeginInvoke(() => { LogLaunchOptions(r, quiet: true); ShowLaunchOptions(); });
        });
    }

    static readonly object LaunchOptsLock = new();

    /// <summary>One pass at a time: the pass of an app-made close and the one of the watch below can meet on the same file.</summary>
    static List<Cs2LaunchOptions.AccountResult> ApplyLaunchOptions()
    {
        lock (LaunchOptsLock) return Cs2LaunchOptions.ApplyAll(SteamUserData, Paths.File("launch-options"), () => !Steam.Closed);
    }

    /// <summary>Steam was seen open since the last pass.</summary>
    bool _steamSeenOpen;

    /// <summary>
    /// Every tick: Steam closing by any way (you, its own update, Windows signing out), not only when the app closes it, gets the
    /// launch options in. An account added in Steam itself has no options until then: its localconfig.vdf is made at its first login.
    /// </summary>
    void WatchSteamForLaunchOptions()
    {
        if (_demo || !_s.Cs2LaunchOptions) return;   // off: not even a look at the processes
        if (SteamWentAway(ref _steamSeenOpen, Steam.Closed) && !_launchOptsManual) AddLaunchOptionsIfSteamClosed();
        WatchNewAccountLaunchOptions();
    }

    /// <summary>Accounts new on this PC in this run (SteamID64), and when they were first seen: they get the options before CS2 opens.</summary>
    readonly Dictionary<string, DateTime> _launchOptsNew = new();

    /// <summary>A new account showed up (Accounts' list, or Add account): it gets the options with a Steam restart, see below.</summary>
    void LaunchOptionsForNewAccounts(IEnumerable<string> ids)
    {
        if (_demo || !_s.Cs2LaunchOptions || !_s.Cs2LaunchOptionsNewAccount) return;
        foreach (var id in ids) _launchOptsNew.TryAdd(id, DateTime.UtcNow);
    }

    /// <summary>
    /// Every tick while a new account waits: once Steam settled on it, the app closes Steam, adds the options and opens it again on that
    /// account (<see cref="Cs2LaunchOptions.ForNewAccount"/> says when). Before, the account only got them the next time Steam closed, so
    /// its first CS2 had no console log and no kick or ban was seen (the Log said "CS2 was started without -condebug").
    /// </summary>
    void WatchNewAccountLaunchOptions()
    {
        // Another question on screen or a command running: it waits (asked now, it closed Profiles' New account and answered no for it)
        if (_launchOptsNew.Count == 0 || OwnQuestionWaits()) return;
        var steamRunning = !Steam.Closed;
        var inUse = steamRunning ? Steam.InUseSteamId() : null;
        var busy = _switching || _steamSwitch is { IsCompleted: false } || _launchOptsManual || AppClosing;
        foreach (var (id, seen) in _launchOptsNew.ToList())
        {
            var name = _accounts.FirstOrDefault(a => a.SteamId == id)?.Name ?? id;
            var since = DateTime.UtcNow - seen;
            // Steam's files are read only once it may be time: not every tick of the 10 s Steam is left to settle
            var ready = steamRunning && inUse == id && !busy && since >= Cs2LaunchOptions.NewAccountSettle;
            var (step, why) = Cs2LaunchOptions.ForNewAccount(_s.Cs2LaunchOptions && _s.Cs2LaunchOptionsNewAccount, steamRunning, inUse, id, Steam.Cs2Running, busy,
                ready && Steam.Remembered(id), ready && NextLogin(id), ready ? NewAccountConfig(id) : null, since);
            if (step == Cs2LaunchOptions.NewAccountStep.Wait) continue;
            _launchOptsNew.Remove(id);
            if (why != null) Log.Info($"CS2 launch options: {name} is new on this PC; they go in the next time Steam closes ({why}).");
            if (step == Cs2LaunchOptions.NewAccountStep.Restart) { _ = RestartSteamForLaunchOptions(name); return; }   // one restart at a time
        }
    }

    /// <summary>Steam opened again logs in to this account (loginusers.vdf marks it for auto login).</summary>
    static bool NextLogin(string id64)
    {
        try { return Steam.ReadAccounts().Any(a => a.SteamId == id64 && a.MostRecent); }
        catch { return false; }   // Steam is writing it: not now
    }

    /// <summary>The new account's localconfig.vdf as it is now (null when Steam hasn't written it yet, or it can't be read).</summary>
    static string NewAccountConfig(string id64)
    {
        try
        {
            if (SteamUserData is not string ud || SteamIds.Id32(id64) is not string id32) return null;
            var file = Path.Combine(ud, id32, "config", "localconfig.vdf");
            if (!File.Exists(file)) return null;
            using var f = SafeFile.OpenRead(file);
            using var r = new StreamReader(f, new System.Text.UTF8Encoding(false));
            return r.ReadToEnd();
        }
        catch { return null; }
    }

    public const string RestartSteamTitle = "Restart Steam?";
    /// <summary>Without the launch options only a CS2 opened from Steam writes no console log: the app opens CS2 with them on its command line (<see cref="Cs2Launch.SteamArgs"/>).</summary>
    public const string RestartSteamText = "{0} is new on this PC. Steam closes and opens once, on the same account. Until then, if you open CS2 from Steam, the app can't see your server, kicks or bans.";

    /// <summary>Asked first, then Steam closed, the options added to every account, Steam opened again (it logs in to the same account by itself).</summary>
    async Task RestartSteamForLaunchOptions(string name)
    {
        // Asked first: Steam closing by itself on a new account surprised people (and the site said the app never did it unasked).
        // Not now: the options go in the next time Steam closes, as they did before this restart existed. Asked while no other
        // restart can start (_launchOptsManual).
        _launchOptsManual = true;
        bool yes;
        // Dota 2 or Deadlock close with Steam: asked too, while no other restart can start (no: as Not now)
        try { yes = await Ask(Loc.T(RestartSteamTitle), Loc.F(RestartSteamText, name), Loc.T("Restart Steam"), Loc.T("Not now")) && await OtherGamesMayClose("CS2 launch options for a new account"); }
        finally { _launchOptsManual = false; }
        if (!yes) { Log.Info($"CS2 launch options: {name} is new on this PC; Steam wasn't restarted (Not now). They go in the next time Steam closes."); return; }
        // Steam is closed from here until it opens again: closing the app waits for that (FinishSwitchThenClose)
        if (SteamStepBegins("the launch options of a new account") is not { } held) return;
        _launchOptsManual = true;
        try
        {
            Log.Info($"CS2 launch options: {name} is new on this PC. Steam restarts once to add -condebug -conclearlog, as it only takes them while it is closed.");
            Toast(Loc.T("Steam restarts once so the new account gets CS2's launch options."), true);
            if (!await Steam.Close()) { Log.Warn("CS2 launch options: Steam didn't close, so nothing was changed. They go in the next time Steam closes."); return; }
            LogLaunchOptions(await Task.Run(ApplyLaunchOptions), quiet: true);
        }
        catch (Exception ex) { Log.Warn("CS2 launch options: " + Loc.En(ex.Message)); }
        finally
        {
            _launchOptsManual = false;
            if (Steam.Closed)
                try { Steam.Launch(_s.SteamSilent ? "-silent" : ""); } catch (Exception ex) { Log.Warn("CS2 launch options: " + Loc.En(ex.Message)); }
            SteamStepEnds(held);
            ShowLaunchOptions();
        }
    }

    /// <summary>True once each time Steam goes from open to closed (never at the start, when it was never seen open).</summary>
    public static bool SteamWentAway(ref bool seenOpen, bool closedNow)
    {
        if (!closedNow) { seenOpen = true; return false; }
        if (!seenOpen) return false;
        seenOpen = false;
        return true;
    }

    /// <summary>
    /// What Add to CS2's launch options now says. With no account in Steam's userdata it said "Every account already
    /// has them" while the Log said there was none.
    /// </summary>
    public static string LaunchOptsToast(int accounts, int added, int left) =>
        accounts == 0 ? Loc.T("No Steam account on this PC yet. Log in to Steam once, then try again.")
        : added > 0 ? Loc.F("Added on {0}. CS2 now writes its console log however it is opened.", Fmt.Count(added, "account")) + (left > 0 ? " " + Loc.F("{0} left as they were (see Log).", left) : "")
        : left > 0 ? Loc.T("Nothing was added: see the Log for why.") : Loc.T("Every account already has them.");

    /// <summary>One Log line for what changed; quiet = nothing when nothing changed (it runs every time Steam is closed).</summary>
    static void LogLaunchOptions(List<Cs2LaunchOptions.AccountResult> r, bool quiet)
    {
        var added = r.Count(x => x.Changed);
        var failed = r.Where(x => x.Left).ToList();
        if (added > 0) Log.Ok(AddedText(added));
        foreach (var f in failed) Log.Warn(LeftText(f.Why));
        if (!quiet && added == 0 && failed.Count == 0) Log.Info(r.Count == 0 ? "CS2 launch options: no Steam account on this PC has launch options yet." : "CS2 launch options: every account already has -condebug -conclearlog.");
    }

    /// <summary>
    /// The Log line for the accounts that got the options. They are Steam's userdata folders, one for every account that ever logged in
    /// on this PC, so the number can be more than the accounts Steam lists now ("33 Steam accounts on this PC", then "added ...
    /// on 35 accounts" and one left): the line says which accounts it means.
    /// </summary>
    public static string AddedText(int added) =>
        $"CS2 launch options: added -condebug -conclearlog for {Fmt.CountEn(added, "Steam account")} that logged in on this PC at some point, "
        + "including any no longer in Steam's list (backup in SRT_Dados\\launch-options). Kicks and bans are now seen when Steam opens CS2 too.";

    /// <summary>
    /// The Log line for an account left as it was. The reason's own ", so it was left as it is" goes, so the line doesn't say it twice.
    /// Patch keeps its words: other places and tests read them.
    /// </summary>
    public static string LeftText(string why) =>
        $"CS2 launch options: one account was left as it is ({(why ?? "").Replace(", so it was left as it is", "", StringComparison.Ordinal)}).";

    /// <summary>The last count asked for: an older one that ends later doesn't write over it.</summary>
    int _launchOptsAsk;

    /// <summary>
    /// "3 of 4 accounts have it" under the button. Each visit to Settings read every account's
    /// localconfig.vdf on the UI thread (150 accounts, before the page answered); now off it, and the line comes when it is counted.
    /// </summary>
    void ShowLaunchOptions()
    {
        if (_demo) { LaunchOptsText.Text = Loc.F("{0} of {1} accounts have it.", 4, 4); return; }
        var ask = ++_launchOptsAsk;
        _ = Task.Run(() => Cs2LaunchOptions.CountAll(SteamUserData)).ContinueWith(t =>
        {
            var c = t.IsCompletedSuccessfully ? t.Result : null;
            Dispatcher.BeginInvoke(() => { if (ask == _launchOptsAsk) LaunchOptsText.Text = LaunchOptsLine(c); });
        }, TaskScheduler.Default);
    }

    /// <summary>The line under the button from the count (empty when Steam's userdata can't be read).</summary>
    public static string LaunchOptsLine((int With, int Total, int Unreadable)? c) =>
        c is not (int with, int total, int unreadable) ? "" : total == 0 ? Loc.T("No account has opened Steam on this PC yet.")
        : unreadable > 0 ? Loc.F("{0} of {1} accounts have it ({2} couldn't be read now).", with, total, unreadable)
        : with == total ? Loc.F("All {0} have it.", Fmt.Count(total, "account")) : Loc.F("{0} of {1} accounts have it.", with, total);

    async void LaunchOpts_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast(Loc.T("Demo: launch options added."), true); return; }
        if (SteamUserData == null) { Toast(Loc.T("Steam wasn't found on this PC."), false); return; }
        var reopen = false;
        if (!Steam.Closed)
        {
            if (!await Ask(Loc.T("Close Steam to add them?"),
                    Loc.T("Steam keeps CS2's launch options in memory and writes them back when it closes, so they can only be added while Steam is closed.") + "\n\n"
                    + Loc.T("The app closes Steam, adds -condebug -conclearlog to CS2 on every account on this PC (what you have there stays, and a backup is kept), then opens Steam again.")
                    + (Steam.Cs2Running ? "\n\n" + Loc.T("CS2 is open: it closes too. If you are in a match, you will drop.") : ""),
                    Loc.T("Close Steam and add"), Loc.T("Not now")))
                return;
            // Dota 2 or Deadlock close with Steam: asked too (the question above only names CS2)
            if (!await OtherGamesMayClose("CS2 launch options")) return;
            reopen = true;
        }
        // Settings has no progress line (it is on Connection): the button says what is happening until Steam is back
        using var busy = Busy(LaunchOptsBtn, reopen ? "Closing Steam…" : "Adding…");   // takes no click until the end
        _launchOptsManual = true;
        ShowProgress(Loc.T("Adding -condebug -conclearlog to CS2's launch options…"));
        TaskCompletionSource held = null;
        try
        {
            if (reopen)
            {
                // Steam is closed from here until it opens again below: closing the app waits for that (FinishSwitchThenClose)
                if ((held = SteamStepBegins("the launch options change")) == null) { reopen = false; return; }
                _cs2.Closing("the launch options change");   // Steam takes CS2 along: not a crash
                if (!await Steam.Close()) { Toast(Loc.T("Steam didn't close, so nothing was changed."), false); return; }
            }
            var r = await Task.Run(ApplyLaunchOptions);
            LogLaunchOptions(r, quiet: false);
            var added = r.Count(x => x.Changed);
            var left = r.Count(x => x.Left);
            Toast(LaunchOptsToast(r.Count, added, left), left == 0 && r.Count > 0);
        }
        catch (Exception ex) { Log.Error("CS2 launch options: " + Loc.En(ex.Message)); Toast(Loc.F("Couldn't add the launch options: {0} Close Steam and try again.", EndSentence(ex.Message)), Tone.Error); }
        finally
        {
            _launchOptsManual = false;
            HideProgress();
            LaunchOptsBtn.IsEnabled = true;
            if (reopen) try { Steam.Launch(_s.SteamSilent ? "-silent" : ""); } catch (Exception ex) { Toast(ex.Message, Tone.Error); }
            SteamStepEnds(held);
            ShowLaunchOptions();
        }
    }
}
