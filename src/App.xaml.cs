using System.Windows;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

public partial class App : Application
{
    static Mutex _single;
    const string InstanceName = AppIds.InstanceLock;

    /// <summary>
    /// The start's own tidying (the Installed apps entry, the Start menu shortcut, the move from the older folder), running in the
    /// background. Remove everything waits for it: started meanwhile, the entry and the shortcut were written again after Remove took
    /// them away.
    /// </summary>
    public static Task StartTidy { get; private set; } = Task.CompletedTask;

    protected override void OnStartup(StartupEventArgs e)
    {
        Loc.Init(Store.Peek<Settings>(Paths.File(AppIds.Files.Settings))?.Language);   // before any window
#if DEBUG
        UiSmoke.Start();   // tools/ui-smoke.ps1: cut text and failed bindings, only with SRT_UI_SMOKE set
#endif
        var args = e.Args.Where(a => a != AppIds.Args.NetMoved).ToArray();   // Program.Main's own marker, not an option
        // Before the single-instance lock: it's the way out when a stuck copy holds the lock and its window won't open.
        if (AppIds.Args.IsRestore(args)) { Paths.Ensure(); RestoreAndExit(); return; }
        // One instance only: two would fight over the same Firewall rules (the demo touches nothing).
        var first = true;
        // A lock nobody owns (a copy that lost keeps its handle while its message is open) is taken, not refused (Core/InstanceLock.cs)
        if (!AppIds.Args.IsDemo(args)) (_single, first) = InstanceLock.Take(InstanceName);
        // Started by an update: the old copy is still closing, give it a few seconds.
        if (!first && args.Contains(AppIds.Args.Updated))
        {
            try { first = _single.WaitOne(10000); }
            catch (AbandonedMutexException) { first = true; }
        }
        var uninstall = args.Contains(AppIds.Args.Uninstall);
        if (!first)
        {
            // The copy that runs (maybe only in the notification area) brings its window back; the message only if it can't.
            // Not for an update or the sign-in task (--tray): those start a copy while one already runs, nobody asked for the window.
            if (args.Contains(AppIds.Args.Tray)) { Shutdown(); return; }
            // Uninstall in Windows Settings while the app runs: the running copy opens the Remove question
            if (uninstall && Signal(UninstallEventName)) { Shutdown(); return; }
            if (!args.Contains(AppIds.Args.Updated) && ShowRunning()) { Shutdown(); return; }
            // Let go of the lock before the message waits: once the running copy closes, the next start must get it
            _single?.Dispose();
            _single = null;
            AlreadyRunningWindow(OpenInOtherSession()).ShowAndWait();
            Shutdown();
            return;
        }
        // Uninstall in Windows Settings, no copy running: only the Remove question, without the main window (nothing is set up first)
        if (uninstall) { UninstallAndExit(); return; }
        // The usage stats notice, before the app makes a folder, a rule or a route: Send stats or Don't send, and the app opens either way.
        // The notice would become the app's MainWindow and closing it would end the app, so the main window decides that again below.
        var updated = args.Contains(AppIds.Args.Updated);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var settingsFile = Paths.File(AppIds.Files.Settings);
        // What a new install's steps picked (Core/Setup.cs), only while there is no settings file yet
        var setupFile = Paths.File(AppIds.Files.Setup);
        var setup = AppIds.Args.IsDemo(args) ? null : Setup.ReadNew(setupFile, settingsFile);
        var stats = StatsGate(args, () => StatsNoticeWindow(StatsNoticeIn(settingsFile)).ShowAndWait(), settingsFile, setup?.Stats);
        if (!stats.Go) { Shutdown(); return; }
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        Paths.Ensure();
        ApplySetup(setup, setupFile, settingsFile);
        // This copy holds the lock, so no other copy runs from the older unpacked folders (the demo touches nothing).
        // The installed copy keeps its entry in Windows Settings > Installed apps (after an Install or an update: the version)
        if (!AppIds.Args.IsDemo(args)) StartTidy = Task.Run(async () =>
        {
            // 1.1.2: not right after an update, while the old copy may still be closing from its folder: the next start does it
            if (!updated) Program.CleanOldUnpacked();
            Installer.CleanStage();
            // Saved Steam sign-ins in a folder others can read (copied by Install) are locked now, not when Profiles opens
            try { SessionStore.SecureAtStart(); } catch (Exception ex) { Log.Warn("Saved Steam sign-ins: couldn't lock the folder for admins only: " + ex.Message); }
            // The data folder (log, settings, IDs) readable only by admins and you, not by every account on the PC (Core/DataLock.cs)
            try
            {
                var why = DataLock.AtStart();
                if (why != null && Adb.Elevated) Log.Warn("The data folder: left readable as it was (" + why + ").");
            }
            catch (Exception ex) { Log.Warn("The data folder: couldn't make it readable by admins and you only: " + ex.Message); }
            var entry = Installer.KeepRegistered(Environment.ProcessPath, Updater.Clean(AppInfo.Version));
            if (entry != null) Log.Warn("The entry in Windows Settings > Installed apps couldn't be written: " + entry);
            // In the Start menu (and Windows search), also for copies installed before Install made the link
            if (Shortcuts.KeepStartMenu(Environment.ProcessPath) is string link) Log.Warn("The Start menu shortcut couldn't be made: " + link);
            // A later version's network service left behind by going back to this one (Core/NewerLeftovers.cs)
            if (Adb.Elevated && NewerLeftovers.RemoveOrphanedService() is string service) Log.Warn("At start: " + service + " stayed.");
            // and its Firewall rules under the app's prefix that this version doesn't write (its own and other programs' stay)
            if (Adb.Elevated) NewerLeftovers.RemoveLaterRules(Firewall.Remaining(), NetworkBroker.Current);
            // A copy that moved from the older install folder: what still points there follows it (Core/Relocate.cs)
            if (Adb.Elevated)
                try { Relocate.Last = await Relocate.Finish(Relocate.Real, Environment.ProcessPath, entry == null); }
                catch (Exception ex) { Log.Warn("Moving to the new folder: " + ex.Message); }
        });
        DispatcherUnhandledException += OnUiError;
        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
        {
            Crash.Write(a.ExceptionObject as Exception, "fatal");
            // 1.1.2: the report the next start asks to send (type, message, the whole stack, the errors inside; cleaned)
            if (!AppIds.Args.IsDemo(args)) CrashReport.Fatal(a.ExceptionObject as Exception);
            // Whole PC's DNS and IPv6 rules would leave the PC without names once the phone is gone (2 s at most; kill switch and CS2 lock stay),
            // and Save mobile data gives the phone's adapter its default route back (4 s more at most)
            if (Adb.Elevated && !AppIds.Args.IsDemo(args)) Guard.RemoveOnCrash(TimeSpan.FromSeconds(2), metricIf: Guard.Live?.MetricIf ?? -1);
            // A crash in the seconds Change IP has the phone's data or airplane mode off: the phone gets it back, as on a normal exit (6 s at most)
            Adb.SendPendingOn();
            Telemetry.Fatal(a.ExceptionObject as Exception);
        };
        if (!AppIds.Args.IsDemo(args)) Crash.Started();
        // Windows signing out, restarting or shutting down is a normal end. WPF closes the app after this, but Windows can end the
        // process before Exit runs, and the marker left behind made the next start say the session didn't close normally. Set before
        // the window's own handler, which can take 2 s for the Firewall rules.
        SessionEnding += (_, _) => Crash.Ended();
        Exit += (_, _) => { Crash.Ended(); Adb.SendPendingOn(); Adb.KillOwnServer(); };
        // On the finalizer thread, where an error ends the app: observed first, and what writes it down can't throw out of here
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            a.SetObserved();
            try { Log.Error("Task: " + a.Exception?.GetBaseException().Message); Crash.Write(a.Exception, "task"); Telemetry.Error(a.Exception); } catch { }
        };
        base.OnStartup(e);
        // M4 (1.1.2): an error while the window is made used to be swallowed by OnUiError, leaving a process with no window that held the
        // single-instance lock (every later start said the app was already open). Now it is said, written for the next start's crash
        // report question, and the app closes.
        MainWindow w;
        try
        {
            w = new MainWindow(args, stats);
            MainWindow = w;
            w.Show();
        }
        catch (Exception ex)
        {
            StartFailed(ex, AppIds.Args.IsDemo(args));
            return;
        }
    }

    void StartFailed(Exception ex, bool demo)
    {
        Crash.Write(ex, "start");
        if (!demo) CrashReport.Fatal(ex);
        Telemetry.Error(ex);
        Log.Error("The window couldn't be made: " + ex.GetBaseException().Message);
        try
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            NoticeWindow.Ask(Loc.T("Pickroute couldn't open"), Loc.F("Its window couldn't be made: {0}", ex.GetBaseException().Message) + "\n\n"
                + Loc.T("The details are in crash.txt, in the settings folder (SRT_Dados) next to the app. The next start offers to send them."), Loc.T("Close"), problem: true);
        }
        catch { }
        Shutdown(1);
    }

    /// <summary>Set by a second start: the running copy shows its window (MainWindow.ListenForShow).</summary>
    public const string ShowEventName = AppIds.ShowEvent;

    /// <summary>Set by Uninstall in Windows Settings while a copy runs: that copy opens the Remove question (MainWindow.ListenForUninstall).</summary>
    public const string UninstallEventName = AppIds.UninstallEvent;

    static bool ShowRunning() => Signal(ShowEventName);

    static bool Signal(string name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var ev)) return false;
            using (ev)
            {
                // Only the running copy may come to the front (not any process).
                var me = System.Diagnostics.Process.GetCurrentProcess();
                foreach (var p in AppIds.ProcessNames(me.ProcessName).SelectMany(n => System.Diagnostics.Process.GetProcessesByName(n)))
                    using (p) if (p.Id != me.Id) AllowSetForegroundWindow(p.Id);
                return ev.Set();
            }
        }
        catch { return false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);

    static bool _released;

    /// <summary>Lets the updated copy start while this one closes.</summary>
    public static void ReleaseSingleInstance()
    {
        if (_single == null) return;
        try { _single.ReleaseMutex(); } catch { }
        _single.Dispose();
        _single = null;
        _released = true;
    }

    /// <summary>The update couldn't start the new copy and this one keeps running: it takes the single-instance lock back.</summary>
    public static void ReacquireSingleInstance()
    {
        if (!_released || _single != null) return;
        _released = false;
        try
        {
            // As at the start (InstanceLock.Take): a lock that only exists (the new copy that failed still has a handle) is taken, not
            // given up. "Created" alone left this copy running without it, and a second copy could then start beside it
            var (m, first) = InstanceLock.Take(InstanceName);
            if (first) _single = m; else m.Dispose();   // another copy got it meanwhile: nothing else changes
        }
        catch (Exception ex) { Log.Warn("Could not take the single-instance lock back: " + ex.Message); }
    }

    /// <summary>
    /// "Pickroute.exe --restore": undoes the rules and routes without opening the window
    /// (for when the window won't open, or before deleting the folder). The way out: the Regions rule goes too.
    /// </summary>
    void RestoreAndExit()
    {
        string left;
        try
        {
            var servers = Store.Load<List<ServerItem>>(Paths.File(AppIds.Files.Servers), () => new());
            left = new Guard().RestoreAll(servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: false).GetAwaiter().GetResult();
        }
        catch (Exception ex) { left = ex.Message; }
        // The Network test's runs go too: the way out leaves no record of which connection was used when
        NetworkHistory.Forget(Paths.File(NetworkHistory.FileName));
        // CS2's Game State Integration cfg goes too (it stops CS2 posting to a port the app no longer listens on); only the Log says it
        if (Uninstall.RemoveGameState(Store.Peek<Settings>(Paths.File(AppIds.Files.Settings))?.Cs2Path) is string gsi)
            Log.Warn("--restore: CS2's " + Cs2GameState.CfgName + " stayed: " + gsi);
        // A later version's pickroute:// links go too (only those that start the app)
        if (NewerLeftovers.RemoveLinks(Environment.ProcessPath) is string links) Log.Warn("--restore: pickroute:// links stayed: " + links);
        // Start with Windows goes too: --restore is the way out, the task would start the app (and its rules) again at sign-in.
        // Off the UI thread: Proc.Run's awaits would come back to this thread, which is blocked waiting here.
        // Said on its own: "restart the PC to clear routes" is no help for a task.
        string task;
        try { task = Task.Run(Autostart.TurnOff).GetAwaiter().GetResult(); }
        catch (Exception ex) { task = ex.Message; }
        var running = false;
        try { if (Mutex.TryOpenExisting(InstanceName, out var other)) { running = true; other.Dispose(); } } catch (UnauthorizedAccessException) { running = true; }
        RestoredWindow(left, running, task).ShowAndWait();
        Shutdown();
    }

    /// <summary>
    /// "Pickroute.exe --uninstall" (Uninstall in Windows Settings > Installed apps) with no copy running: the same question as
    /// Settings > Remove everything, then the same removal, without opening the main window or setting anything up first.
    /// </summary>
    void UninstallAndExit()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (Steam.Cs2Running)
        {
            new NoticeWindow(Loc.T("Close CS2 first"), Loc.T("Removing the app's block now would send CS2's traffic through your home connection. Close CS2, then click Uninstall again."), Loc.T("Close"), problem: true).ShowAndWait();
            Shutdown();
            return;
        }
        Uninstall.Outcome o = null;
        var ask = new NoticeWindow(Uninstall.Title, Uninstall.Text(), Loc.T("Remove"), Loc.T("Cancel"), choices: Uninstall.Choices(Paths.Data, Installer.IsInstalled(Environment.ProcessPath)), danger: true,
            action: async w =>
            {
                w.Working = true;
                w.Say(Loc.T("Removing the rules, routes, task and the app's files…"));
                try
                {
                    var servers = Store.Load<List<ServerItem>>(Paths.File(AppIds.Files.Servers), () => new());
                    SRT.MainWindow.ClearJumpList();   // its lines would start a copy that is gone
                    o = await Uninstall.Run(w.Choice == 1, () => new Guard().RestoreAll(servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: false),
                        Store.Peek<Settings>(Paths.File(AppIds.Files.Settings))?.Cs2Path);
                }
                catch (Exception ex)
                {
                    // As the Remove inside the app: never left in Working with no word (the UI error handler isn't set up on this path)
                    Log.Error("Remove stopped: " + ex.Message);
                    w.Working = false;
                    w.Finish();
                    w.Say(Loc.F("Remove stopped: {0}", ex.Message) + " " + Loc.F("Run {0} {1} to undo the network changes.", AppIds.ExeName, AppIds.Args.Restore), bad: true);
                    return;
                }
                Log.Info(Uninstall.LogLine(o));
                w.Working = false;
                w.Close();
            });
        ask.ShowAndWait();
        if (o != null)
        {
            var (title, text, problem) = Uninstall.Result(o, Paths.Data);
            new NoticeWindow(title, text, "Close", problem: problem).ShowAndWait();
        }
        Shutdown();
    }

    /// <summary>
    /// What the usage stats notice gave at this start, passed to the main window. Go: the app can go on (always, since 1.0.0: Turn off
    /// doesn't close it). JustAccepted: the notice was answered in this start (the main window saves it with the rest of the settings).
    /// Off: the answer was Turn off. AskedAgain: the notice showed again because an older one was accepted, so it isn't a first start.
    /// </summary>
    public readonly record struct StatsConsent(bool Go, bool JustAccepted = false, bool AskedAgain = false, bool Off = false)
    {
        /// <summary>The first start on this PC (the notice was never answered before): first_start and the Steam and CS2 check.</summary>
        public bool FirstStart => JustAccepted && !AskedAgain;
    }

    /// <summary>
    /// The notice is answered once, before the app opens (settings.json, read only, says if it was). <paramref name="ask"/> gives true
    /// for Send stats, false for Don't send (or Escape, or closing it): the app opens in both, and Don't send sends nothing. The demo and the recording build
    /// send nothing, so they don't ask. An older notice is shown again once (1.0.0, notice 5: to everyone who accepted in a beta,
    /// when the stats were required), but not to someone who already has the stats off: nothing is sent, so there is nothing to ask.
    /// </summary>
    /// <param name="setupStats">The answer a new install's Options step gave (null: none, the notice asks).</param>
    public static StatsConsent StatsGate(string[] args, Func<bool> ask, string settingsFile, bool? setupStats = null)
    {
        if (AppIds.Args.IsDemo(args) || Rec.On) return new(true);
        var had = StatsNoticeIn(settingsFile);
        if (had >= Telemetry.NoticeVersion || had > 0 && StatsOffIn(settingsFile)) return new(true);
        // A new install answered in its Options step (Core/Setup.cs): the same notice's text and list, the same two answers
        if (had == 0 && setupStats is bool picked) return new(true, JustAccepted: true, Off: !picked);
        var on = ask();
        // an older copy's settings brought by Install: asked again, not a first start (SettingsBackup.TameFile)
        return new(true, JustAccepted: true, AskedAgain: had > 0 || Store.Peek<Settings>(settingsFile)?.StatsAskAgain == true, Off: !on);
    }

    /// <summary>
    /// The installed copy's first start after the install's steps: the language and the pages picked go into a new settings file,
    /// before the window reads it. A settings file that is there already always wins (Setup.ReadNew). The line is deleted once saved.
    /// </summary>
    static void ApplySetup(Setup.Choices c, string setupFile, string settingsFile)
    {
        if (c == null) return;
        var s = Settings.NewInstall();
        if (!Setup.ApplyNew(s, c, File.Exists(settingsFile) || File.Exists(settingsFile + ".prev"), Updater.Clean(AppInfo.Version.Split('+')[0]))) return;
        try
        {
            Store.Save(settingsFile, s);
            try { File.Delete(setupFile); } catch { }
            Loc.Init(s.Language);
            Log.Info($"Install: {Fmt.CountEn(Enum.GetValues<AppPart>().Count(s.Parts.Has), "part")} on ({string.Join(", ", Enum.GetValues<AppPart>().Where(s.Parts.Has))}), language {s.Language ?? "as Windows"}.");
        }
        catch (Exception ex) { Log.Warn("Couldn't save what the install picked (" + ex.Message + "); the first start asks instead."); }
    }

    /// <summary>The current notice was accepted before (<see cref="StatsNoticeIn"/>).</summary>
    public static bool StatsAcceptedIn(string settingsFile) => StatsNoticeIn(settingsFile) >= Telemetry.NoticeVersion;

    /// <summary>
    /// Which notice settings.json says was accepted: 0 none, 1 one from before beta.9 ("StatsAccepted": true alone), else "StatsNotice".
    /// Read by Store.Peek, as Store.Load reads it (a file locked for a moment is tried again for about 2 s, a damaged one falls back to
    /// .prev, names in any case) but only read: nothing is written, not even the .broken copy. A missing or unreadable file is "not yet".
    /// </summary>
    public static int StatsNoticeIn(string settingsFile) =>
        Store.Peek<Settings>(settingsFile) is { StatsAccepted: true } s ? Math.Max(s.StatsNotice, 1) : 0;

    /// <summary>settings.json says the notice was answered and the stats are off (read like <see cref="StatsNoticeIn"/>, nothing written).</summary>
    public static bool StatsOffIn(string settingsFile) => Store.Peek<Settings>(settingsFile) is { StatsAccepted: true, StatsOff: true };

    /// <summary>
    /// Started by an update that left protection on: --updated with --on, or --updated alone (beta.9). With --off or --standby nothing
    /// was on, so the notice doesn't say it was. The rule of <see cref="Guard.OnAtStart"/> for an update.
    /// </summary>
    public static bool ProtectionLeftOn(string[] args) =>
        args.Contains(AppIds.Args.Updated) && Guard.OnAtStart(true, args, false, false, false, noPhone: false);

    /// <summary>
    /// The usage stats notice: the short text, the full list under See the full list, Send stats and Don't send. Since 1.1.0 the two
    /// buttons have the same weight (NoticeWindow even): both grey, none on Enter, so neither answer is picked for you.
    /// </summary>
    /// <param name="had">The notice accepted before (<see cref="StatsNoticeIn"/>): above 0, what changed since then is added.</param>
    internal static NoticeWindow StatsNoticeWindow(int had = 0) =>
        new(Loc.T(Telemetry.NoticeTitle), StatsNoticeBody(had), Loc.T("Send stats"), Loc.T("Don't send"), more: Telemetry.NoticeList, even: true);

    /// <summary>The notice's visible text (<see cref="StatsNoticeWindow"/>), without the full list.</summary>
    public static string StatsNoticeBody(int had)
    {
        var changed = Telemetry.NoticeChangedFor(had);
        return Telemetry.NoticeShort + (changed != "" ? "\n\n" + changed : "");
    }

    // The app's own windows for these two messages (NoticeWindow), not Windows' message box. The demo screenshots use them too.
    internal static NoticeWindow AlreadyRunningWindow(bool otherSession = false) =>
        new(Loc.T("Pickroute is already running"), RunningText(otherSession), Loc.T("Close"));

    /// <summary>
    /// Why this start stops. The lock is for the whole PC (the rules are), but the window can only be brought back in this Windows
    /// session: a copy open in another user's session has nothing in this taskbar.
    /// </summary>
    public static string RunningText(bool otherSession) => otherSession
        ? Loc.T("Pickroute is open in another Windows user's session. It changes the Firewall for the whole PC, so only one copy can run: close it in that session first.")
        : Loc.T("Close the copy that is open first (look in the taskbar), then start the app again.");

    /// <summary>Another copy of the app runs in another Windows session (fast user switching). Read as admin; false when it can't be told.</summary>
    static bool OpenInOtherSession()
    {
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var others = AppIds.ProcessNames(me.ProcessName).SelectMany(n => System.Diagnostics.Process.GetProcessesByName(n)).ToArray();
            try { return others.Any(p => p.Id != me.Id && p.SessionId != me.SessionId); }
            finally { foreach (var p in others) p.Dispose(); }
        }
        catch { return false; }
    }

    internal static NoticeWindow RestoredWindow(string left, bool running, string task = null)
    {
        var (title, text) = RestoredText(left, running, task);
        return new(title, text, Loc.T("Close"), problem: left != null || running || task != null);
    }

    /// <summary>--restore's result: what is left of the network (null = all clean), whether another copy still runs, and why the Start with Windows task stayed (null = gone).</summary>
    public static (string Title, string Text) RestoredText(string left, bool running, string task = null) =>
        (left == null && !running ? Loc.T("Network restored") : Loc.T("Network not fully restored"),
            (left == null
                ? Loc.T("The Firewall rules and routes from Pickroute are gone.")
                : Loc.F("Couldn't remove: {0}.", left) + "\n\n" + Loc.F("Restart the PC to clear routes. Rules can be removed in Windows Firewall > Outbound Rules (names start with {0}).", AppIds.RulePrefix))
            + (task != null ? "\n\n" + Loc.F("The Start with Windows task wasn't removed: {0}. Open the app and turn off Settings > General > Start with Windows, or delete the task \"Pickroute\" in Task Scheduler.", task.TrimEnd().TrimEnd('.')) : "")
            + (running ? "\n\n" + Loc.T("Another copy of the app is still running: close it, or it puts the rules back.") : ""));

    static void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // An error never closes the app: it goes to the log and the window carries on. Handled first: an error while writing it down
        // must not turn it into one that closes the app.
        e.Handled = true;
        SayUiError(e.Exception);
    }

    /// <summary>An error of the window, said: the Log, the crash file, the error count and the window's own error line. Never throws.</summary>
    internal static void SayUiError(Exception ex)
    {
        try
        {
            var says = ErrorWords.Of(ex);   // never empty: some errors come with no message at all
            Log.Error(says);
            Crash.Write(ex, "ui");
            Telemetry.Error(ex);
            (Current?.MainWindow as MainWindow)?.SayError(says);   // a click that failed says so
        }
        catch { }
    }

    /// <summary>
    /// A part of the start that can throw (the first sync, a settings file Windows won't let the app write): its error is said like any
    /// other error of the window (<paramref name="said"/>, by default the Log and the window), and the start goes on, so what comes after
    /// it (the 5 s check, the network changes, the wake from sleep) still starts. False when it threw.
    /// </summary>
    public static async Task<bool> StartPart(Func<Task> part, Action<Exception> said = null)
    {
        try { await part(); return true; }
        catch (Exception ex) { (said ?? SayUiError)(ex); return false; }
    }
}
