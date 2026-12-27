namespace SRT.Core;

/// <summary>
/// The names the app is known by: its exe, its folders and files, its command line, its Firewall rules and its User-Agent.
/// The update, the Install copy, Windows' Uninstall button and tools/restore.cmd all count on them (tests/Untangle12Tests.cs checks
/// the csproj and restore.cmd against these). Older copies used other names for the exe, the folders, the task and the
/// Installed apps entry: those are the Legacy* names below, read so such a copy moves to the new ones (<see cref="Relocate"/>),
/// and taken away by Remove and --restore. The Firewall rules keep the old prefixes they had (<see cref="LegacyRulePrefixes"/>).
/// </summary>
public static class AppIds
{
    /// <summary>The released exe without ".exe": the &lt;AssemblyName&gt; in ServerRouteTool.csproj. The Recording build is named
    /// Pickroute-Recording on purpose and never updates itself (<see cref="Updater.CanSelfUpdate"/>).</summary>
    public const string Name = "Pickroute";
    public const string ExeName = Name + ".exe";
    /// <summary>The download's name on GitHub (the same as the exe's).</summary>
    public const string DownloadName = Name;

    /// <summary>The exe name older copies had (CS2IPChanger.exe): an installed copy kept it through every update until it moved.</summary>
    public const string LegacyName = "CS2IPChanger";
    public const string LegacyExeName = LegacyName + ".exe";
    /// <summary>The app's name before 1.0.0, also its install folder, its sign-in task and its Firewall prefix in the 1.0.0 test builds.</summary>
    public const string LegacyDisplayName = "CS2 IP Changer";

    /// <summary>The process names a running copy of the app may have: this one's, the exe's and the older one, so a copy
    /// started from Downloads still finds an older installed one that is open (and the other way round).</summary>
    public static string[] ProcessNames(string me) => [.. new[] { me, Name, LegacyName }.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase)];
    /// <summary>The update's download, next to the app until it is swapped in.</summary>
    public const string NewExeName = Name + ".new.exe";
    /// <summary>The exe an update replaced, until the next start removes it.</summary>
    public const string OldSuffix = ".old";
    /// <summary>A dev build has it next to the exe; the single-file exe doesn't.</summary>
    public const string DllName = Name + ".dll";

    /// <summary>The install folder's name in Program Files.</summary>
    public const string InstallFolder = Name;
    /// <summary>C:\Program Files\Pickroute, wherever Windows keeps Program Files.</summary>
    public static string InstallDir => Path.Combine(ProgramFiles, InstallFolder);
    /// <summary>The install folder of older copies (C:\Program Files\CS2 IP Changer): a copy there moves itself to <see cref="InstallDir"/>.</summary>
    public static string LegacyInstallDir => Path.Combine(ProgramFiles, LegacyDisplayName);
    /// <summary>%ProgramData%\Pickroute: admin-only, holds the ADB copy, the unpacked files, the Install copy and the task's XML.</summary>
    public static string ProgramDataDir => Path.Combine(ProgramData, Name);
    /// <summary>The same folder in older copies (%ProgramData%\CS2IPChanger): nothing in it is kept, it is removed once the copy moved.</summary>
    public static string LegacyProgramDataDir => Path.Combine(ProgramData, LegacyName);
    static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    /// <summary>The data folder next to the exe.</summary>
    public const string DataFolder = "SRT_Dados";

    // Names that stay as they were, on purpose. None is shown anywhere; each is what an older copy, a saved file or a release
    // already uses, and a new name would break it.

    /// <summary>The single-instance lock. Older copies use this name: with the same one, either sees the other running.</summary>
    public const string InstanceLock = @"Global\" + LegacyName + ".Instance";
    /// <summary>Set by a second start so the running copy shows its window (the same name as in older copies, as for the lock).</summary>
    public const string ShowEvent = @"Local\" + LegacyName + ".Show";
    /// <summary>Set by Windows' Uninstall button while a copy runs (the same name as in older copies, as for the lock).</summary>
    public const string UninstallEvent = @"Local\" + LegacyName + ".Uninstall";
    /// <summary>What a release's signature starts with (<see cref="Updater.SignedMessage"/>, tools/release-key.mjs): installed
    /// copies check new releases against it, so it never changes.</summary>
    public const string SignedName = LegacyName;
    /// <summary>The DPAPI entropy's prefix of saved secrets and Steam sign-ins: another prefix could no longer read them.</summary>
    public const string SecretPrefix = LegacyName;

    /// <summary>Files in SRT_Dados, and the leftovers of a save (<see cref="Store"/>).</summary>
    public static class Files
    {
        public const string Settings = "settings.json";
        public const string Servers = "servers.json";
        /// <summary>The routes and metric the app changed in Windows (only read from an admin-only folder).</summary>
        public const string Owned = "owned.json";
        /// <summary>Says whether the last start ended normally (<see cref="Crash"/>).</summary>
        public const string RunningFlag = "running.flag";
        /// <summary>1.1.2: a crash report waiting for the next start's Send or Don't send (<see cref="CrashReport"/>).</summary>
        public const string CrashPending = "crash-report.json";
        /// <summary>1.1.2: a crash report the person chose to Send, kept until it gets there (<see cref="CrashReport.SendQueued"/>).</summary>
        public const string CrashOutbox = "crash-send.json";
        /// <summary>1.1.2: the window is stuck right now; gone when it answers again (<see cref="HangWatch"/>).</summary>
        public const string HangPending = "hang.json";
        /// <summary>A version you accepted and Windows blocked, to ask it again later (<see cref="Core.UpdateRetry"/>).</summary>
        public const string UpdateRetry = "update-retry.json";
        /// <summary>What a new install's steps picked (language, pages, usage stats), read once by the installed copy's first start
        /// and then deleted (Core/Setup.cs).</summary>
        public const string Setup = "setup.txt";
        /// <summary>A save is written here first, then swapped in.</summary>
        public const string TmpSuffix = ".tmp";
        /// <summary>A file that didn't read as JSON is kept as name.broken-date.</summary>
        public const string BrokenMark = ".broken-";
    }

    /// <summary>The command line. Each is matched as it is written here, except --restore (any case: it's typed by hand).</summary>
    public static class Args
    {
        /// <summary>Undoes the rules and routes without opening the window.</summary>
        public const string Restore = "--restore";
        /// <summary>The demo (screenshots): touches nothing.</summary>
        public const string Demo = "--demo";
        /// <summary>Started by an update; followed by <see cref="On"/> or <see cref="Off"/>.</summary>
        public const string Updated = "--updated";
        /// <summary>After <see cref="Updated"/>: protection was on in the old copy (beta.9 passed nothing when it was protected).</summary>
        public const string On = "--on";
        /// <summary>After <see cref="Updated"/>: protection was off.</summary>
        public const string Off = "--off";
        /// <summary>What beta.9 passed while it waited for the phone; still read, as off.</summary>
        public const string Standby = "--standby";
        /// <summary>The sign-in task: start in the notification area.</summary>
        public const string Tray = "--tray";
        /// <summary>After an update the app installed by itself: the window was minimized, so the new one starts minimized too.</summary>
        public const string Minimized = "--minimized";
        /// <summary>After <see cref="Updated"/>: the copy before installed this version with nobody clicking, so the notice says what changed.</summary>
        public const string ByItself = "--by-itself";
        /// <summary>Windows' Uninstall button (the registry's UninstallString).</summary>
        public const string Uninstall = "--uninstall";
        /// <summary>The Install copy: the folder the app was started from comes next.</summary>
        public const string InstallFrom = "--install-from";
        /// <summary>Program.Main's own second start from the admin-only unpack folder; never shown to App or MainWindow.</summary>
        public const string NetMoved = "--net-moved";

        /// <summary>
        /// M3 (1.1.2): the demo only in the development build (PRIVADO), the only one whose window has a demo. In the public build
        /// "--demo" skipped the single-instance lock, the crash marker and the crash cleanup while the real window still changed the
        /// Firewall and routes, so two copies could fight over the rules.
        /// </summary>
#if PRIVADO
        public static bool IsDemo(IEnumerable<string> args) => args.Contains(Demo);
#else
        public static bool IsDemo(IEnumerable<string> args) => false;
#endif

        public static bool IsRestore(IEnumerable<string> args) => args.Any(a => a.Equals(Restore, StringComparison.OrdinalIgnoreCase));

        /// <summary>The state an update passes on: the same as now.</summary>
        public static string UpdateState(bool on) => on ? On : Off;

        /// <summary>A state the new copy understands after <see cref="Updated"/>.</summary>
        public static bool IsUpdateState(string state) => state is On or Off or Standby;

        /// <summary>What the new copy is started with after an update.</summary>
        public static string ForUpdate(string state) => IsUpdateState(state) ? Updated + " " + state : Updated;

        /// <summary>The same for an update nobody is watching: the new window stays out of sight as this one is (<paramref name="visible"/>:
        /// not in the notification area). <paramref name="byItself"/>: nobody clicked, so the new one says what changed (<see cref="ByItself"/>).</summary>
        public static string ForUpdate(string state, bool visible, bool minimized, bool byItself = false) =>
            ForUpdate(state) + (!visible ? " " + Tray : minimized ? " " + Minimized : "") + (byItself ? " " + ByItself : "");

        /// <summary>
        /// After <see cref="Updated"/>: the copy before restored a backup (Settings > Maintenance > Backup) and started this one to
        /// read it. It waits for the lock and keeps protection as an update does; it says "Backup restored", not "Updated".
        /// </summary>
        public const string Restored = "--restored";

        /// <summary>What the new copy is started with after a restore: as after an update, with <see cref="Restored"/>.</summary>
        public static string ForRestore(string state) => ForUpdate(state) + " " + Restored;
    }

    /// <summary>Every Firewall rule of the app starts with this and " - " (1.0.0; tools/restore.cmd removes them by it too).</summary>
    public const string RulePrefix = Name;

    /// <summary>The rules' prefix in the 1.0.0 test builds before the name Pickroute.</summary>
    public const string FormerRulePrefix = LegacyDisplayName;

    /// <summary>
    /// What the rules started with before: "ServerRouteTool v9" (alpha.1 to beta.13) and "CS2 IP Changer - " (the 1.0.0 builds before
    /// the name Pickroute). Never written again; read and removed everywhere the app reads or removes its rules, and each rule the app
    /// writes takes its old copies out once the new one is in place (Firewall.Apply).
    /// </summary>
    public static readonly string[] LegacyRulePrefixes = { "ServerRouteTool v9", FormerRulePrefix + " - " };

    /// <summary>The app's own requests (GitHub releases, the public IP check): the same for every version.</summary>
    public const string UserAgent = Name + "/0.1";
}
