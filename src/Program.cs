using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SRT.Core;

namespace SRT;

/// <summary>
/// Entry point. The single-file exe unpacks WPF's native DLLs to %TEMP%\.net, which any program of yours can change, and the host
/// never checks them again on the next start. The app runs as admin, so before any WPF type is touched it makes sure they come from
/// %ProgramData%\Pickroute\net (admins only); if not, it starts itself again with the host pointed there. The same second start
/// drops the runtime variables (CORECLR_PROFILER...) that would load a DLL into it, and as admin it never starts from a folder
/// programs without admin rights can change: there it only offers to install itself in Program Files (Core/Installer.cs).
/// </summary>
public static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // The app's own P/Invokes (kernel32, iphlpapi, wintrust, winmm...) only load from System32, never a copy planted next to the exe.
        // First thing, so LockDllSearch's own call goes through it too. .NET's CoreLib doesn't use this resolver and looks in the exe's
        // folder first (by full path) before and after Main: that is why the folder check below exists.
        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (name, _, _) => SystemDll(name));
        // Windows looks for a DLL loaded by name (UMPDC, WindowsCodecs, DEVOBJ, ncrypt...) in the exe's folder and the current folder
        // first. From here on only System32 counts. What the host loaded before Main isn't covered: that is what the folder check is for.
        var locked = LockDllSearch();
        // The Steam helper (one game per process, started by the app without admin): no window, no WPF, no file written. It refuses to
        // run as admin and stops when the app's pipe closes (Core/Steam/Local/SteamHelper.cs).
        if (SteamHelper.IsHelper(args)) return SteamHelper.Run(args, Adb.Elevated);
        // Start with Windows, first step (the sign-in task, as the SYSTEM account): it only starts the app in your session, with your
        // admin rights and your environment without the variables that load code into .NET, and ends. No window, no WPF, no file
        // written; started by anyone but SYSTEM it does nothing (Core/LogonStart.cs).
        if (LogonStart.Is(args)) return LogonStart.Run(args);
        // Loads WPF types (a class handler on FrameworkElement): only after the DLL search is locked. Nothing makes a window before this.
        // It is before NativeDirSafe moves the unpacked native DLLs to an admin-only folder: no native DLL of that folder is known to
        // load here, but it isn't proven. A Windows service without WPF doing the admin part wouldn't have this at all.
        Loc.Hook();
        IconNames.Hook();
        // As admin, a search Windows wouldn't lock is the same hole as the folder below: the app doesn't start. --restore still works.
        // No Log line here: it would write as admin into SRT_Dados before the folder check below.
        if (DllSearchProblem(locked, Adb.Elevated, args) is string dllWhy)
        {
            MessageBoxW(IntPtr.Zero, dllWhy, "Pickroute", 0x10);
            return 1;
        }
        // "--cmd ...": only passes the command to the copy that is open (Core/Commands.cs) and ends. No window, nothing written, no
        // folder or network touched here; the open copy runs it as its button would. Said in a box only when it didn't go through.
        if (Commands.IsCommand(args))
        {
            Loc.Init(Store.Peek<Settings>(Paths.File(AppIds.Files.Settings))?.Language);
            var (code, text) = CommandClient.FromCommandLine(args);
            if (text != null) MessageBoxW(IntPtr.Zero, text, "Pickroute", 0x30 | 0x10000 | 0x40000);   // warning, to the front, on top
            return code;
        }
        // As admin from a folder any program can change (Downloads, Desktop): a DLL put next to the exe would run as admin on the next
        // start, before any check here. So the app doesn't run there, and writes nothing next to it (not even the log). It offers to
        // install itself in Program Files instead: this process only copies itself to an admin-only folder and starts that copy, which
        // shows the Install window (Core/Installer.cs). Nothing of the app's window ever loads from here. --restore still works: it's
        // the way out before deleting the folder.
        string folderWhy = null;
        var appDirUnsafe = false;
        var dataUnsafe = false;
#if !DEBUG
        if (Adb.Elevated && !AppIds.Args.IsRestore(args)) folderWhy = FolderProblem(Paths.AppDir, Paths.Data);
        appDirUnsafe = Adb.Elevated && Adb.UsersCanWrite(Paths.AppDir);   // --restore from Downloads too
        // P6 (1.1.2): --restore skips FolderProblem, so an SRT_Dados others can change (moved there instead of copied) would get its log
        // written by an admin
        dataUnsafe = RestoreDataUnsafe(Adb.Elevated, AppIds.Args.IsRestore(args), Directory.Exists(Paths.Data),
            () => Paths.IsLink(Paths.Data) || Adb.UsersCanWrite(Paths.Data));
#endif
        var staged = Installer.SameDir(Paths.AppDir, Installer.StageDir);
        if (folderWhy != null || staged || appDirUnsafe || dataUnsafe) Paths.ReadOnly = true;
        // Single file (no path for the assembly), as admin, and the DLLs came out somewhere else
#pragma warning disable IL3000
        var singleFile = string.IsNullOrEmpty(typeof(Program).Assembly.Location);
#pragma warning restore IL3000
        if (folderWhy != null && (staged || appDirUnsafe))
        {
            if (staged || !Installer.Offer(Paths.AppDir)) { MessageBoxW(IntPtr.Zero, folderWhy, "Pickroute", 0x10); return 1; }
            return StageInstall(singleFile, folderWhy);
        }
        var moveNet = singleFile && Adb.Elevated && !NativeDirSafe(SafeBase);
        // CORECLR_PROFILER and the like come from your user environment even into an elevated app and load a DLL into it. In this
        // process that already happened before Main: the restart without them keeps the window and what follows clean, not this
        // first start. Only a process that starts without the user's environment (a Windows service) closes that.
        var runtimeVars = Adb.Elevated ? RuntimeVars(Environment.GetEnvironmentVariables().Keys.Cast<string>()) : new List<string>();
        if (moveNet || runtimeVars.Count > 0)
        {
            // The second start still isn't safe: don't loop and don't load the DLLs.
            if (args.Contains(AppIds.Args.NetMoved))
            {
                var what = moveNet ? "unpack its files to a folder only admins can change" : "start without the runtime variables " + string.Join(", ", runtimeVars);
                if (folderWhy == null) Log.Error($"The app couldn't {what}. It didn't start.");
                MessageBoxW(IntPtr.Zero, Loc.F("Pickroute couldn't {0}, so it didn't start. Restart the PC and try again.", moveNet ? Loc.T("unpack its files to a folder only admins can change") : Loc.F("start without the runtime variables {0}", string.Join(", ", runtimeVars))), "Pickroute", 0x10);
                return 1;
            }
            try
            {
                var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
                foreach (var a in args) psi.ArgumentList.Add(a);
                psi.ArgumentList.Add(AppIds.Args.NetMoved);
                foreach (var k in RuntimeVars(psi.Environment.Keys)) psi.Environment.Remove(k);
                if (singleFile)
                {
                    Adb.SafeDir(Path.GetDirectoryName(SafeBase)!);
                    Adb.SafeDir(SafeBase);
                    psi.Environment[ExtractBaseVar] = SafeBase;
                }
                if (runtimeVars.Count > 0 && folderWhy == null)
                    Log.Warn($"Your environment sets {string.Join(", ", runtimeVars)}, which can load code into .NET apps. The app started again without them; if you didn't set them, remove them in Windows' environment variables.");
                // Started again by its path: from a folder others can change (--restore there), held and checked to be the running
                // file first, so nothing swapped in is what starts
                using (appDirUnsafe ? Installer.OpenSelf() : null) Process.Start(psi)?.Dispose();
                return 0;
            }
            catch (Exception ex)
            {
                if (folderWhy == null) Log.Error("The app couldn't restart from a safe folder: " + ex.Message);
                MessageBoxW(IntPtr.Zero, Loc.F("Pickroute couldn't restart from a folder only admins can change: {0}", ex.Message), "Pickroute", 0x10);
                return 1;
            }
        }
        if (staged) return Installer.StagedSource(args, Paths.AppDir) is string from ? RunInstall(from) : 1;
        // A copy in the older install folder moves to the new one, and one in the new folder takes the older SRT_Dados (Core/Relocate.cs)
        if (folderWhy == null && Relocate.Runs(args, Adb.Elevated, singleFile) && RelocateStep(args, singleFile) is int done) return done;
        return folderWhy != null ? RunFolderProblem(folderWhy) : RunApp();
    }

    /// <summary>
    /// Steps 1 and 2 of <see cref="Relocate"/>, before anything reads SRT_Dados and without a window, holding the single-instance lock
    /// (nothing moves under a copy that runs). Null = go on with the usual start here; a number = this process ends with it.
    /// </summary>
    static int? RelocateStep(string[] args, bool singleFile)
    {
        var p = Relocate.Real;
        var inOld = Relocate.InOldDir(Paths.AppDir, p);
        if (!inOld && !Relocate.ShouldAdopt(Paths.AppDir, p)) return null;
        var gate = new Mutex(false, AppIds.InstanceLock);
        var held = false;
        try
        {
            // Started by an update: the copy before it is still closing
            try { held = gate.WaitOne(args.Contains(AppIds.Args.Updated) ? 10000 : 0); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) return null;   // another copy runs: the usual start shows it
            void Free() { if (held) { held = false; gate.ReleaseMutex(); } }
            if (!inOld)
            {
                try { Relocate.Adopt(p); return null; }
                catch (Exception ex)
                {
                    // Never a start here without its settings: the older copy runs with them instead, or nothing does
                    Paths.ReadOnly = true;
                    var old = Relocate.LegacyExe(p);
                    if (File.Exists(old) && !Relocate.Unsafe(p.OldDir))
                    {
                        Free();
                        StartCopy(old, args, singleFile);
                        return 0;
                    }
                    MessageBoxW(IntPtr.Zero, Loc.F("Pickroute couldn't move its settings from {0} to {1}: {2}", p.OldDir, p.NewDir, ex.Message), "Pickroute", 0x10);
                    return 1;
                }
            }
            // Windows blocked this very exe's new copy before: no new try, so no new block notice, until an update brings another exe
            string mine = null;
            if (Relocate.ReadBlocked(p.NewProgramData) is string blocked && !Relocate.ShouldTry(blocked, mine = SelfSha())) return null;
            // Started by an update: the copy it replaced may still save its settings and Log as it closes, so nothing moves under it
            if (args.Contains(AppIds.Args.Updated) && !Relocate.WaitOlderClosed(p.OldDir, Environment.ProcessId, Relocate.AppProcesses, TimeSpan.FromSeconds(15)))
            {
                Log.Warn($"The copy before the update was still closing, so the app stays in {p.OldDir} this time and moves to {p.NewDir} at the next start.");
                return null;
            }
            Relocate.Moved m = null;
            try
            {
                FileStream hold = null;
                try
                {
                    using (var self = Installer.OpenSelf())
                    {
                        m = Relocate.Move(self, Updater.Clean(AppInfo.Version), p);
                        // The new exe, held so nothing can swap it until it has started, is the very file this one is (when it was copied now)
                        hold = new FileStream(m.Exe, FileMode.Open, FileAccess.Read, FileShare.Read);
                        if (m.CopiedExe)
                        {
                            self.Position = 0;
                            if (!System.Security.Cryptography.SHA256.HashData(self).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(hold)))
                                throw new IOException(Loc.T("the copy doesn't match the app"));
                        }
                    }
                    Relocate.Note(p, m.Lines);
                    Free();
                    StartCopy(m.Exe, args, singleFile);
                    return 0;
                }
                finally { hold?.Dispose(); }
            }
            catch (Exception ex)
            {
                try { Relocate.Undo(m, p); }
                catch (Exception undo)
                {
                    // SRT_Dados is in the new folder and couldn't come back: nothing writes a new one here
                    Paths.ReadOnly = true;
                    MessageBoxW(IntPtr.Zero, Loc.F("Pickroute couldn't move to {0}: {1}", p.NewDir, ex.Message + " / " + undo.Message), "Pickroute", 0x10);
                    return 1;
                }
                // Windows refused to start the new copy by policy: said once, and not tried again with this exe (each try showed
                // Windows' block notice again, at every start and sign-in)
                if (Updater.BlockedByWindows(ex) && Relocate.ShaToKeep(ex, mine ?? SelfSha()) is string sha && Relocate.WriteBlocked(p.NewProgramData, sha))
                {
                    Log.Warn($"Windows didn't let the app start from {p.NewDir} (Windows error {Updater.WindowsBlockCode(ex)}), so it stays in {p.OldDir}. It doesn't try again with this version, so Windows doesn't show its notice at each start; it tries again after the next update.");
                    return null;
                }
                Log.Warn($"The app couldn't move to {p.NewDir} ({ex.Message}). It runs from {p.OldDir} and tries again at the next start.");
                return null;
            }
        }
        finally
        {
            if (held) try { gate.ReleaseMutex(); } catch { }
            gate.Dispose();
        }
    }

    /// <summary>The running exe's SHA-256 (lowercase hex), read held as itself; null when it can't be read.</summary>
    static string SelfSha()
    {
        try
        {
            using var self = Installer.OpenSelf();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(self)).ToLowerInvariant();
        }
        catch { return null; }
    }

    /// <summary>Starts another copy of the app with the same arguments, without the runtime variables, its files unpacked to the
    /// admin-only folder (as <see cref="StageInstall"/> does).</summary>
    static void StartCopy(string exe, string[] args, bool singleFile)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in args.Where(a => a != AppIds.Args.NetMoved)) psi.ArgumentList.Add(a);
        foreach (var k in RuntimeVars(psi.Environment.Keys)) psi.Environment.Remove(k);
        if (singleFile)
        {
            Adb.SafeDir(Path.GetDirectoryName(SafeBase)!);
            Adb.SafeDir(SafeBase);
            psi.Environment[ExtractBaseVar] = SafeBase;
        }
        Process.Start(psi)?.Dispose();
    }

    /// <summary>
    /// Install, step 1, in the copy started from Downloads: no window here (WPF must not load next to this exe). It copies the running
    /// exe, held and checked, to the admin-only <see cref="Installer.StageDir"/> and starts that copy, which shows the Install window.
    /// </summary>
    static int StageInstall(bool singleFile, string why)
    {
        try
        {
            string exe;
            using (var self = Installer.OpenSelf()) exe = Installer.Stage(self);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            psi.ArgumentList.Add(AppIds.Args.InstallFrom);
            psi.ArgumentList.Add(Paths.AppDir);
            foreach (var k in RuntimeVars(psi.Environment.Keys)) psi.Environment.Remove(k);
            if (singleFile)
            {
                Adb.SafeDir(Path.GetDirectoryName(SafeBase)!);
                Adb.SafeDir(SafeBase);
                psi.Environment[ExtractBaseVar] = SafeBase;
            }
            // The copy is a new file: Smart App Control can refuse it at first and let it start seconds later, so it is tried again
            Installer.StartAgainIfBlocked(psi, "Install");
            return 0;
        }
        catch (Exception ex)
        {
            // Still refused by Windows: copying by hand (the folder message) wouldn't help, starting again later does
            MessageBoxW(IntPtr.Zero, Installer.StageBusy() ? Loc.T("The Install window of Pickroute is already open. Look for it in the taskbar.")
                : Updater.BlockedByWindows(ex) ? StageBlockedText(Updater.WindowsBlockCode(ex))
                : why + "\n\n" + Loc.F("(The Install window couldn't open: {0})", ex.Message), "Pickroute", 0x10);
            return 1;
        }
    }

    /// <summary>The box when Windows still refused the Install copy after the tries: it is checking the new file, so start again later.</summary>
    public static string StageBlockedText(int code) =>
        Loc.F("Windows didn't let the Install window open yet (Windows error {0}). It is still checking this new file: wait a minute and start {1} again.", code, AppIds.ExeName);

    // Separate method: WPF's assemblies only load when this runs, after the check.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>The app's styles for a window without the App (the Install window and the data folder message).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Styles()
    {
        Loc.Init(null);   // the Install and folder windows: the language of Windows (no settings read from this folder)
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            { Source = new Uri($"pack://application:,,,/{typeof(Program).Assembly.GetName().Name};component/Theme.xaml") });
    }

    /// <summary>The exe's folder is fine but SRT_Dados next to it isn't (moved instead of copied): the reason in the app's own window.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunFolderProblem(string why)
    {
        Styles();
        NoticeWindow.Ask(Loc.T("Pickroute can't start here"), why, Loc.T("Close"), problem: true);
        return 1;
    }

    /// <summary>Install, step 2, in the staged copy (admin-only folder): the Install window. Only this runs; the app itself doesn't start.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunInstall(string from)
    {
        Styles();
        // CS2 in full screen stays on top of the Install window and of Windows' own messages: asked first to close it
        if (!Cs2OpenGoOn(Cs2Launch.Running, (title, text, ok, other) => NoticeWindow.Ask(title, text, ok, other))) return 1;
        // A copy of the app still open (often only in the notification area, an older version started with Windows): the installed
        // copy would only bring that one's window back, so it is closed first
        if (!AppOpenGoOn(() => InstanceLock.Held(AppIds.InstanceLock), (title, text, ok, other) => NoticeWindow.Ask(title, text, ok, other))) return 1;
        // An install that lives on another disk is updated where it is (its Installed apps entry says where)
        var existing = Setup.Existing();
        var target = existing ?? Installer.Target;
        var blockLeft = Firewall.BlockLeft(Firewall.Remaining(), unreadableCounts: false);
        // A new install walks through the steps; an update, or a copy that brings its own SRT_Dados, only confirms
        if (!blockLeft && Setup.Needed(from, target, AppIds.LegacyInstallDir, existing))
        {
            var w = SetupSteps(from, Setup.Places(Installer.Target, Setup.FixedRoots(), Installer.TargetProblem));
            w.ShowDialog();
            return w.Exe != null ? 0 : 1;
        }
        return InstallWindow(from, target).ShowAndWait() ? 0 : 1;
    }

    /// <summary>The question before the Install window while CS2 is open: close the game, or go on with it open.</summary>
    public static string Cs2OpenInstallText() =>
        Loc.T("CS2 is open. In full screen it can hide the Install window and Windows' own messages. Close the game, then click Continue. Continue also works with CS2 open.");

    /// <summary>
    /// The install goes on: CS2 isn't open, or <paramref name="ask"/> (title, text, OK, other) got Continue. Cancel ends the install
    /// with nothing copied.
    /// </summary>
    public static bool Cs2OpenGoOn(bool cs2Open, Func<string, string, string, string, bool> ask) =>
        !cs2Open || ask(Loc.T("Close CS2 first"), Cs2OpenInstallText(), Loc.T("Continue"), Loc.T("Cancel"));

    /// <summary>The question before the Install window while a copy of the app is open.</summary>
    public static string AppOpenInstallText() =>
        Loc.T("Pickroute is already open, maybe only as an icon in the notification area. Right-click that icon, pick Quit, then click Continue.");

    /// <summary>
    /// The install goes on once no copy of the app is open (<paramref name="open"/>, asked again after each Continue): one still open
    /// keeps the lock, and the installed copy would only show that one's window (an older version, from its own folder, for good while
    /// it starts with Windows). Cancel ends the install with nothing copied.
    /// </summary>
    public static bool AppOpenGoOn(Func<bool> open, Func<string, string, string, string, bool> ask)
    {
        while (open())
            if (!ask(Loc.T("Close Pickroute first"), AppOpenInstallText(), Loc.T("Continue"), Loc.T("Cancel"))) return false;
        return true;
    }

    /// <summary>The install's steps (Views/SetupWindow.cs), with what Install does once the Where step is done.</summary>
    internal static SetupWindow SetupSteps(string from, IReadOnlyList<string> places) => new(from, places, SetupInstall);

    /// <summary>
    /// Install, from the steps: the exe to the picked place (checked again: only admins can change it), what was picked for the first
    /// start, the Start menu link, and the desktop link and the sign-in task when picked. Null = done; else why not.
    /// </summary>
    static Task<string> SetupInstall(SetupWindow w) => SetupInstall(w, (from, target, version) => Installer.Install(from, target, version), null);

    /// <summary>
    /// <see cref="SetupInstall(SetupWindow)"/> with the copy step and the Start menu folder given: the tests run the rest as the Install
    /// copy runs it (Paths.ReadOnly on), with a folder only admins can change standing in for the copy and a Start menu of their own.
    /// </summary>
    public static async Task<string> SetupInstall(SetupWindow w, Func<string, string, string, Installer.Result> install, string programs)
    {
        var target = w.Target;
        // Only a place the steps offered, and it is checked again now: a folder that became writable meanwhile is refused
        if (!w.Places.Any(p => Installer.SameDir(p, target))) return Loc.T("that folder isn't one of the places offered");
        w.Say(Loc.F("Copying to {0}…", target));
        Installer.Result r;
        try { r = await Task.Run(() => install(w.From, target, AppInfo.Version)); }
        catch (Exception ex) { return ex.Message; }
        if (r.DataError != null) return DataNotCopiedText(r.DataError, r.Exe);
        try { Setup.Write(target, w.Choices); }
        catch (Exception ex) { return Loc.F("the choices couldn't be saved ({0})", ex.Message); }
        var note = "";
        if (Shortcuts.KeepStartMenu(r.Exe, programs, target) is string sm) note += Loc.F("Couldn't add it to the Start menu ({0}).", sm) + " ";
        if (w.Desktop && Shortcuts.AddDesktop(r.Exe) is string dk) note += Loc.F("Couldn't put a shortcut on the desktop ({0}).", dk) + " ";
        if (w.StartWithWindows && await Autostart.TurnOn(r.Exe) is string task) note += Loc.F("Couldn't set it to start with Windows ({0}). Settings > General can try again.", task) + " ";
        w.Exe = r.Exe;
        w.Done(note.Trim());
        return null;
    }

    /// <summary>Install: the exe is in place but SRT_Dados isn't. The reason is an exception's message, with or without its full stop.</summary>
    public static string DataNotCopiedText(string dataError, string exe) =>
        Loc.F("{0} is installed, but the settings folder (SRT_Dados) wasn't copied: {1}. Then start {2}.", AppIds.ExeName, (dataError ?? "").TrimEnd().TrimEnd('.'), exe);

    internal static NoticeWindow InstallWindow(string from, string target)
    {
        var keep = Directory.Exists(Path.Combine(target, AppIds.DataFolder)) && Directory.Exists(Path.Combine(from, AppIds.DataFolder));
        // A copy installed in the older folder has settings: Install leaves the ones next to this exe (Installer.LegacyDataWins)
        var legacyData = LegacyDataFor(from, target, Installer.LegacyFor(target));
        // An older copy updated itself and left its protection on, which stays until the installed app starts
        // A Firewall that couldn't be read says nothing here: the note is only shown for a block that was seen
        var blockLeft = Firewall.BlockLeft(Firewall.Remaining(), unreadableCounts: false);
        return new NoticeWindow(Loc.T("Install Pickroute"), InstallText(from, target, keep, Installer.InstalledVersion(target), AppInfo.Version, blockLeft, legacyData,
            () => Installer.SameAsSelf(Path.Combine(target, AppIds.ExeName))), Loc.T("Install"), Loc.T("Close"), action: async w =>
        {
            w.Working = true;
            w.Say(Loc.F("Copying to {0}…", target));
            Installer.Result r;
            try { r = await Task.Run(() => Installer.Install(from, target, AppInfo.Version)); }
            catch (Exception ex)
            {
                w.Working = false;
                w.Accepted = false;
                w.Say(Loc.F("Couldn't install: {0}", ex.Message), bad: true);
                return;
            }
            if (r.DataError != null)
            {
                // The exe is in place, but the app would start without your settings: it isn't started, the message says what to do
                w.Working = false;
                w.Finish();
                w.Say(DataNotCopiedText(r.DataError, r.Exe), bad: true);
                return;
            }
            var note = (r.ExeKept != null ? Loc.F("Version {0} was already there and stays.", r.ExeKept) + " " : "")
                + (r.DataKept ? Loc.T("The settings folder already there was kept.") + " " : "")
                + (r.Skipped > 0 ? Loc.F("Left out {0} from the settings folder (links, or files kept online by OneDrive).", Fmt.Count(r.Skipped, "file")) + " " : "");
            // The old SRT_Dados keeps the Steam sign-ins. Only to the Recycle Bin, and only if you say so
            var old = Installer.OldCopy(from, r);
            if (old.Count > 0 && NoticeWindow.Ask(Loc.T("The old copy"), Installer.OldCopyText(from), Loc.T("Send to Recycle Bin"), Loc.T("Keep it")))
            {
                var left = old.Where(p => !Installer.Recycle(p)).ToList();
                note += (left.Count == 0 ? Loc.T("The old settings folder is in the Recycle Bin.") : Loc.F("Couldn't move {0} to the Recycle Bin: delete it yourself.", string.Join(", ", left))) + " ";
            }
            // The Start menu and the desktop, so the app is easy to open again after you close it
            if (Shortcuts.KeepStartMenu(r.Exe, target: target) is string sm) note += Loc.F("Couldn't add it to the Start menu ({0}).", sm) + " ";
            if (Shortcuts.AddDesktop(r.Exe) is string dk) note += Loc.F("Couldn't put a shortcut on the desktop ({0}).", dk) + " ";
            try { await Task.Run(() => Installer.Start(r.Exe)); }   // a refusal by Windows waits and tries again: off the window's thread
            catch (Exception ex)
            {
                w.Working = false;
                w.Finish();
                w.Say(note + Loc.F("Installed, but couldn't start it ({0}). Start {1} yourself.", ex.Message, r.Exe), bad: true);
                return;
            }
            w.Say(note + Loc.T("Starting the app from there…"));
            await Task.Delay(note.Length > 0 ? 3000 : 800);
            w.Working = false;
            w.Close();
        });
    }

    /// <summary>
    /// The older install folder when Install will take its settings and not the SRT_Dados next to <paramref name="from"/>'s exe: both
    /// have one and the install folder has none yet (Installer.LegacyDataWins). Null otherwise, and the Install window says so.
    /// </summary>
    public static string LegacyDataFor(string from, string target, string legacyDir) =>
        Directory.Exists(Path.Combine(from, AppIds.DataFolder)) && Installer.LegacyDataWins(target, legacyDir) ? legacyDir : null;

    /// <summary>What the Install window says: why the app doesn't run from <paramref name="from"/> and exactly what Install does.
    /// <paramref name="sameExe"/>: the exe already in <paramref name="target"/> is this very file (asked only when it is this same version).</summary>
    public static string InstallText(string from, string target, bool keepData, string installed = null, string version = null, bool blockLeft = false, string legacyData = null, Func<bool> sameExe = null)
    {
        if (blockLeft) return InstallText(from, target, keepData, installed, version, legacyData: legacyData, sameExe: sameExe) + "\n\n" + BlockLeftText(from);
        var keepExe = Installer.KeepExe(installed, version, sameExe);
        var otherBuild = !keepExe && Installer.SameVersion(installed, version);
        return Loc.F("Pickroute runs as admin, and programs without admin rights can change the folder it was started from:\n{0}", from) + "\n\n"
            + Loc.T("A file put next to the app there could run with admin rights, so the app doesn't run from it.") + "\n\n"
            + (installed == null ? Loc.F("Install copies {0} to {1}, where only admins can change files,", AppIds.ExeName, target)
                : keepExe ? Loc.F("Version {0} is already in {1}, the same or newer than this one, so Install keeps it,", installed, target)
                : otherBuild ? Loc.F("Version {0} in {1} is another build of this same version, so Install replaces it with this one (only admins can change files there),", installed, target)
                : Loc.F("Install replaces version {0} in {1} (only admins can change files there) with this one,", installed, target))
            + " " + (keepData ? Loc.T("keeps the settings folder that is already there (the one in that folder isn't copied),")
                : legacyData != null ? Loc.F("uses the settings of the copy already installed in {0}, not the settings folder next to this one,", legacyData)
                : Loc.T("copies your settings folder (SRT_Dados) too if there is one there,"))
            + " " + Loc.T("and starts the app from there. Nothing in that folder is moved or deleted, so you can delete that copy afterwards.")
            + " " + Loc.T("Pickroute goes in the Start menu and on your desktop, so you can open it again after closing it.");
    }

    /// <summary>The old copy's protection is still in the Firewall: what that means, and how to lift it without installing.</summary>
    public static string BlockLeftText(string from) =>
        Loc.T("Protection from the old copy is still on: CS2 and your servers stay blocked outside the phone. Install, and the app takes it over.")
        + " " + Loc.T("To turn it off without installing, run as admin:") + "\n" + AppChanges.RestoreCommand(Path.Combine(from, AppIds.ExeName));

    /// <summary>The DLL from System32, or nothing (then .NET's own search runs, for a name System32 doesn't have).</summary>
    public static IntPtr SystemDll(string name)
    {
        if (string.IsNullOrEmpty(name) || Path.IsPathRooted(name) || name.IndexOfAny(new[] { '\\', '/' }) >= 0) return IntPtr.Zero;
        var file = Path.Combine(Environment.SystemDirectory, name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll");
        return NativeLibrary.TryLoad(file, out var h) ? h : IntPtr.Zero;
    }

    /// <summary>The admin-only folder .NET unpacks the app's native files to.</summary>
    public static string SafeBase => Path.Combine(AppIds.ProgramDataDir, "net");

    /// <summary>.NET's variable for the folder a single-file app unpacks to.</summary>
    public const string ExtractBaseVar = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";

    /// <summary>
    /// DLLs loaded by name come only from System32 (and folders added on purpose, none today); never the exe's folder, the current
    /// folder or PATH. DLLs loaded by full path (WPF's, from the admin-only unpack folder) still find their neighbours.
    /// </summary>
    public static bool LockDllSearch()
    {
        const uint System32 = 0x800, UserDirs = 0x400;   // LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_SEARCH_USER_DIRS
        var ok = SetDefaultDllDirectories(System32 | UserDirs);
        return SetDllDirectoryW("") && ok;
    }

    /// <summary>
    /// Why the app won't start after <see cref="LockDllSearch"/> (null = it can): as admin, a DLL search Windows wouldn't lock lets a
    /// DLL next to the exe or in the current folder run with admin rights. Without admin, or for --restore, it carries on.
    /// </summary>
    public static string DllSearchProblem(bool locked, bool elevated, IEnumerable<string> args) =>
        locked || !elevated || AppIds.Args.IsRestore(args) ? null
            : Loc.T("Windows wouldn't limit where Pickroute loads its DLLs from, so a file next to the app could run with admin rights.")
              + " " + Loc.T("The app didn't start.") + "\n\n" + Loc.F("Restart the PC and try again. To undo the app's network changes, run {0} {1}.", AppIds.ExeName, AppIds.Args.Restore);

    /// <summary>
    /// The variables of the .NET runtime (CORECLR_, COR_, COMPlus_, DOTNET_): a profiler DLL, a diagnostics port, another GC or JIT.
    /// The app needs none of them; only the unpack folder it sets itself is left.
    /// </summary>
    public static List<string> RuntimeVars(IEnumerable<string> names) => names
        .Where(n => n != null && !n.Equals(ExtractBaseVar, StringComparison.OrdinalIgnoreCase)
            && new[] { "CORECLR_", "COR_", "COMPlus_", "DOTNET_" }.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        .ToList();

    /// <summary>
    /// Why the app can't run as admin from here (null = it can): the exe's folder, or the SRT_Dados next to it, can be changed by
    /// programs without admin rights.
    /// </summary>
    /// <summary>
    /// P6 (1.1.2): --restore as admin with an SRT_Dados that programs without admin rights can change (or a link): nothing is written in
    /// it (Paths.ReadOnly), the restore itself still runs. <paramref name="unsafeData"/> is only asked when the rest holds.
    /// </summary>
    public static bool RestoreDataUnsafe(bool elevated, bool restore, bool dataExists, Func<bool> unsafeData) =>
        elevated && restore && dataExists && unsafeData();

    public static string FolderProblem(string appDir, string dataDir)
    {
        appDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDir));
        var fix = Loc.F("Close this, create the folder {0}, copy {1} into it (and your settings folder, SRT_Dados, if you have one: copy it, don't move it) and start the app from there.", AppIds.InstallDir, AppIds.ExeName);
        if (Adb.UsersCanWrite(appDir))
            return Loc.F("Pickroute runs as admin, and this folder can be changed by programs without admin rights:\n{0}", appDir) + "\n\n" + Loc.T("A file put next to the app there would run with admin rights, so the app doesn't start from it.") + "\n\n" + fix;
        if ((Directory.Exists(dataDir) || File.Exists(dataDir)) && Adb.UsersCanWrite(dataDir))
            return Loc.F("Pickroute runs as admin, and its settings folder can be changed by programs without admin rights:\n{0}", dataDir) + "\n\n" + Loc.T("This happens when the settings folder (SRT_Dados) is moved instead of copied. Close this, copy it to another place, delete the one here and copy it back, then start the app again.");
        return null;
    }

    /// <summary>
    /// The folders the host unpacked to (NATIVE_DLL_SEARCH_DIRECTORIES, apart from the exe's own folder) sit under <paramref name="safeBase"/>
    /// and nobody but admins can change them or any folder in between. Only asked of the single-file exe, which always unpacks WPF's
    /// native DLLs: a list without such a folder doesn't say where they came from, so it doesn't count as safe.
    /// </summary>
    public static bool NativeDirSafe(string safeBase, string searchDirs = null, string appDir = null)
    {
        searchDirs ??= AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "";
        appDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDir ?? AppContext.BaseDirectory));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(safeBase));
        var unpacked = false;
        foreach (var entry in searchDirs.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string dir;
            try { dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry)); } catch { return false; }
            if (dir.Equals(appDir, StringComparison.OrdinalIgnoreCase)) continue;
            if (!dir.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
            // Up to %ProgramData%\Pickroute: a folder above that others can change would let them rename the one below
            for (var d = dir; d != null && d.Length >= Path.GetDirectoryName(root)!.Length; d = Path.GetDirectoryName(d))
                if (!Adb.AdminOnly(d)) return false;
            unpacked = true;
        }
        return unpacked;
    }

    /// <summary>
    /// The unpacked folders of other versions under the base (net\&lt;app&gt;\&lt;id&gt;): every one except the one this copy runs from and the
    /// folders above it. Links and junctions are never picked, at either level. Nothing when this copy doesn't run from the base.
    /// </summary>
    public static List<string> StaleUnpacked(string safeBase, string current)
    {
        var list = new List<string>();
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(safeBase));
            var cur = current == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(current));
            if (cur == null || !cur.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(root) || IsLink(root)) return list;
            foreach (var app in Directory.GetDirectories(root))
            {
                if (IsLink(app)) continue;
                foreach (var v in Directory.GetDirectories(app))
                {
                    var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(v));
                    if (IsLink(v) || full.Equals(cur, StringComparison.OrdinalIgnoreCase) || cur.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(full);
                }
            }
        }
        catch { }
        return list;
    }

    static bool IsLink(string path)
    {
        try { return new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint); }
        catch { return true; }
    }

    /// <summary>The folder this copy's WPF files were unpacked to, when it is under the base (single-file build run as admin).</summary>
    static string CurrentUnpacked()
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(SafeBase));
        foreach (var entry in (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry));
                if (dir.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return dir;
            }
            catch { }
        }
        return null;
    }

    /// <summary>
    /// After the single-instance lock (no other copy is running from those folders): removes the unpacked folders of older versions
    /// from %ProgramData%\Pickroute\net. Only inside that admin-only base, never through a link, best effort; the Log says what went.
    /// </summary>
    public static void CleanOldUnpacked()
    {
        try
        {
            if (!Adb.Elevated || !Directory.Exists(SafeBase) || !Adb.AdminOnly(SafeBase)) return;
            var stale = StaleUnpacked(SafeBase, CurrentUnpacked());
            // 1.1.2: all or nothing per folder, so a copy of that version still open never loses a DLL it loads late (PenImc, D3DCompiler)
            var removed = stale.Count(DeleteTreeIfFree);
            if (removed > 0) Log.Info($"Removed {Fmt.CountEn(removed, "unpacked folder")} of older versions from {SafeBase}.");
            if (removed < stale.Count) Log.Info($"{stale.Count - removed} older unpacked folder(s) in {SafeBase} are still in use; they go on a later start.");
        }
        catch (Exception ex) { Log.Warn("Cleaning up older unpacked versions: " + ex.Message); }
    }

    /// <summary>
    /// 1.1.2: a folder deleted whole or not at all. Every file in it (and below, never through a link) is opened first so that nobody else
    /// can read it; if any is in use (a DLL loaded by a copy of that version still open: one closing after an update, an Install or
    /// --restore window), nothing is deleted. DeleteTree went file by file in name order, so D3DCompiler_47_cor3.dll and PenImc_cor3.dll
    /// went before it stopped at the first DLL in use, and that copy failed with DllNotFoundException when it loaded them later.
    /// </summary>
    public static bool DeleteTreeIfFree(string dir)
    {
        var held = new List<FileStream>();
        var madeWritable = new List<string>();
        try
        {
            if (IsLink(dir)) { Directory.Delete(dir); return true; }
            var files = new List<string>();
            void Walk(string d)
            {
                files.AddRange(Directory.GetFiles(d));
                foreach (var sub in Directory.GetDirectories(d)) if (!IsLink(sub)) Walk(sub);
            }
            Walk(dir);
            // Read and write access, only delete shared: fails if anyone has it open, and also for a DLL a process has loaded, which
            // Windows holds by its mapped image and not by an open handle (reading it still works then, writing never does). Nobody
            // can open it while it is held. A read-only file is made writable first, and read-only again if the folder stays.
            foreach (var f in files)
            {
                var a = File.GetAttributes(f);
                if (a.HasFlag(FileAttributes.ReadOnly)) { File.SetAttributes(f, a & ~FileAttributes.ReadOnly); madeWritable.Add(f); }
                held.Add(new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete));
            }
            foreach (var f in files) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
        }
        catch
        {
            foreach (var f in madeWritable) try { if (File.Exists(f)) File.SetAttributes(f, File.GetAttributes(f) | FileAttributes.ReadOnly); } catch { }
            return false;
        }
        finally { foreach (var h in held) h.Dispose(); }
        return DeleteTree(dir);   // only empty folders (and links) are left
    }

    /// <summary>Deletes a folder's files and folders without ever going through a link (a link inside is removed, not what it points to).</summary>
    public static bool DeleteTree(string dir)
    {
        try
        {
            if (IsLink(dir)) { Directory.Delete(dir); return true; }
            foreach (var f in Directory.GetFiles(dir)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            foreach (var d in Directory.GetDirectories(dir))
            {
                if (IsLink(d)) Directory.Delete(d);
                else if (!DeleteTree(d)) return false;
            }
            Directory.Delete(dir);
            return true;
        }
        catch { return false; }
    }

    // Every MessageBoxW here stays Windows' own box on purpose. Each runs where the app's window must not load:
    // DLL search not locked, a folder others can change (Downloads), files not unpacked to the admin-only folder, or runtime variables
    // that load code into .NET. WPF loads dozens of DLLs; user32 is already in. The app's own window starts at RunFolderProblem/RunInstall.
    // The --cmd start's box too: it only passes a command on and ends, so it never loads the window.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetDefaultDllDirectories(uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetDllDirectoryW(string path);
}
