using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

/// <summary>
/// Install: run as admin from a folder other programs can change (Downloads, the Desktop), the app offers to copy itself to
/// C:\Program Files\Pickroute and start from there. In two steps, so nothing of the app's window ever loads next to that exe:
/// 1. The copy in Downloads only checks it is the file that is running, holds it, copies it to an admin-only folder in ProgramData
///    (<see cref="StageDir"/>) and starts that copy with <see cref="AppIds.Args.InstallFrom"/>. No window, no log, nothing written next to it.
/// 2. That copy shows the Install window. Install copies it to Program Files, copies SRT_Dados from the old folder without ever going
///    through a link, and starts the installed app. Nothing at the old place is moved or deleted; no Start menu shortcut.
/// </summary>
public static class Installer
{
    public static string Target => AppIds.InstallDir;

    /// <summary>%ProgramData%\Pickroute\install: admin-only, holds the copy that shows the Install window.</summary>
    public static string StageDir => Path.Combine(AppIds.ProgramDataDir, "install");

    /// <summary>The Install window replaces the error: the app's own folder is the problem, and it isn't the install folder already.</summary>
    public static bool Offer(string appDir, string target = null) =>
        !SameDir(appDir, target ?? Target) && Adb.UsersCanWrite(Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDir)));

    /// <summary>The install folder, or the one older copies were installed in (Remove and Windows' Uninstall button work from both).</summary>
    public static bool IsInstallDir(string dir, string target = null, string legacy = null) =>
        dir != null && ((target != null ? SameDir(dir, target) : IsHome(dir)) || SameDir(dir, legacy ?? AppIds.LegacyInstallDir));

    /// <summary>
    /// A place an install may be: <see cref="Target"/>, or Program Files\Pickroute on another local fixed disk (the install's Where
    /// step, Core/Setup.cs). Only the shape and the disk are read here; the app still checks at each start that only admins can
    /// change the folder (Program.FolderProblem), so a folder others can write never runs.
    /// </summary>
    public static bool IsHome(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        try
        {
            if (SameDir(dir, Target)) return true;
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            var root = Path.GetPathRoot(full);
            if (root == null || root.Length != 3 || root[1] != ':' || !char.IsLetter(root[0])) return false;   // a drive letter, never \\server\share
            if (!SameDir(full, Setup.HomeOn(root))) return false;
            return new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch { return false; }
    }

    /// <summary><paramref name="exe"/> is in <see cref="Target"/> or in the older install folder.</summary>
    public static bool IsInstalled(string exe) => exe != null && IsInstallDir(Path.GetDirectoryName(Path.GetFullPath(exe)));

    public static bool SameDir(string a, string b) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder to copy SRT_Dados from, only in the staged copy (it runs from <paramref name="stageDir"/>) and only a full path
    /// to a folder that exists. Null otherwise.</summary>
    public static string StagedSource(IReadOnlyList<string> args, string appDir, string stageDir = null)
    {
        if (!SameDir(appDir, stageDir ?? StageDir)) return null;
        var i = args.ToList().IndexOf(AppIds.Args.InstallFrom);
        var from = i >= 0 && i + 1 < args.Count ? args[i + 1] : null;
        return from != null && Path.IsPathFullyQualified(from) && Directory.Exists(from) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(from)) : null;
    }

    /// <summary>A copy whose SHA-256 isn't the app's: shown after "Couldn't install:", with the way on.</summary>
    public const string CopyMismatchText = "the copy doesn't match the app. Restart the PC and run the installer again.";

    /// <summary>
    /// Step 1: copies the held, checked exe to <see cref="StageDir"/> (made admin-only, and refused if it isn't) and returns the copy.
    /// </summary>
    public static string Stage(FileStream self, string stageDir = null)
    {
        var dir = stageDir ?? StageDir;
        Adb.SafeDir(Path.GetDirectoryName(dir)!);
        Adb.SafeDir(dir);
        if (!Adb.AdminOnly(dir)) throw new IOException(Loc.F("{0} can be changed by programs without admin rights", dir));
        var exe = Path.Combine(dir, AppIds.ExeName);
        CopyExe(self, exe);
        return exe;
    }

    /// <summary>After an install: the staged copy is no longer needed (best effort; it may still be closing, then it goes next time).</summary>
    public static void CleanStage()
    {
        try
        {
            if (Directory.Exists(StageDir) && !SameDir(AppContext.BaseDirectory, StageDir) && Adb.AdminOnly(StageDir) && SRT.Program.DeleteTree(StageDir))
                Log.Info("Removed the copy used by Install from " + StageDir + ".");
        }
        catch { }
    }

    /// <summary>Why the install folder can't be used (null = it can): it, or the folder it is or would be made in, can be changed by
    /// programs without admin rights, or it is a link. A folder that is already there is checked with the folder above it (which could
    /// rename it away and put another in its place) and with the app's exe in it, which may have permissions of its own.</summary>
    public static string TargetProblem(string target)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var parent = Path.GetDirectoryName(dir);
        if (Directory.Exists(dir))
        {
            if (Paths.IsLink(dir) || Adb.UsersCanWrite(dir)) return Loc.F("{0} can be changed by programs without admin rights, so nothing was copied there.", dir);
            if (parent == null || Paths.IsLink(parent) || Adb.UsersCanWrite(parent)) return Loc.F("{0} can be changed by programs without admin rights, so nothing was copied there.", parent);
            var exe = Path.Combine(dir, AppIds.ExeName);
            return File.Exists(exe) && Adb.UsersCanWriteFile(exe) ? Loc.F("{0} can be changed by programs without admin rights, so nothing was copied there.", exe) : null;
        }
        return parent == null || !Directory.Exists(parent) || Paths.IsLink(parent) || Adb.UsersCanWrite(parent)
            ? Loc.F("{0} can be changed by programs without admin rights, so nothing was copied there.", parent) : null;
    }

    /// <summary>The version of the app already installed there (null = none), from its file's product version.</summary>
    public static string InstalledVersion(string target)
    {
        try
        {
            var exe = Path.Combine(target, AppIds.ExeName);
            return File.Exists(exe) ? Updater.Clean(FileVersionInfo.GetVersionInfo(exe).ProductVersion) : null;
        }
        catch { return null; }
    }

    /// <summary>Exe: the installed app. ExeKept: the exe there was newer or this very file, so it stayed. DataKept: an SRT_Dados was
    /// there already, so the old folder's wasn't copied. DataError: why SRT_Dados wasn't copied (the exe is installed anyway).</summary>
    public sealed record Result(string Exe, string ExeKept, int Files, int Skipped, bool DataKept, string DataError = null);

    /// <summary>The staged copy is running (its Install window is open), so a second one can't be put there.</summary>
    public static bool StageBusy(string stageDir = null)
    {
        var exe = Path.Combine(stageDir ?? StageDir, AppIds.ExeName);
        if (!File.Exists(exe)) return false;
        try { using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.None)) return false; }
        catch (IOException) { return true; }
        catch { return false; }
    }

    /// <summary>
    /// Step 2: copies this running exe (unless a newer version or this very file is installed) and, when the install folder has none yet,
    /// SRT_Dados from <paramref name="fromDir"/>. SRT_Dados is copied to a ".partial" folder first, so a copy cut short is never taken
    /// for a finished one.
    /// </summary>
    public static Result Install(string fromDir, string target, string version, string legacyDir = null)
    {
        legacyDir ??= LegacyFor(target);
        if (TargetProblem(target) is string before) throw new IOException(before);
        Directory.CreateDirectory(target);
        // Made now, it takes Program Files' permissions; checked again in case something was there first
        if (TargetProblem(target) is string after) throw new IOException(after);
        var exe = Path.Combine(target, AppIds.ExeName);
        var installed = InstalledVersion(target);
        // The same version is compared with the held, checked exe: only the very same file stays
        FileStream self = null;
        bool keepExe;
        try
        {
            keepExe = KeepExe(installed, version, () => SameExe(self ??= OpenSelf(), exe));
            if (!keepExe) CopyExe(self ??= OpenSelf(), exe);
        }
        finally { self?.Dispose(); }
        // A copy installed in the older folder has the settings that count: they move here at the installed copy's first start
        // (Relocate.Adopt), so the ones next to this exe are not copied, as when the install folder has its own already
        if (LegacyDataWins(target, legacyDir)) return new Result(exe, keepExe ? installed : null, 0, 0, true);
        try
        {
            var (files, skipped, kept) = InstallData(fromDir, target);
            return new Result(exe, keepExe ? installed : null, files, skipped, kept);
        }
        catch (Exception ex) { return new Result(exe, keepExe ? installed : null, 0, 0, false, ex.Message); }
    }

    /// <summary>The older install folder whose settings Install may leave in place of the ones it was started next to: only for an
    /// install to <see cref="Target"/>. Null otherwise.</summary>
    public static string LegacyFor(string target) => SameDir(target, Target) ? AppIds.LegacyInstallDir : null;

    /// <summary>Install leaves SRT_Dados to the older install folder's: it has one and the install folder has none yet.</summary>
    public static bool LegacyDataWins(string target, string legacyDir) =>
        legacyDir != null && !SameDir(target, legacyDir) && Relocate.HasData(legacyDir) && !Relocate.HasData(target);

    /// <summary>
    /// The exe already installed stays: a newer version (Install never takes it back to an older one), or this same version and the
    /// very same file (<paramref name="sameFile"/>, asked only then). The same version from another build (a test copy of a version,
    /// then the final one) is replaced, or it would stay installed for good.
    /// </summary>
    public static bool KeepExe(string installed, string version, Func<bool> sameFile)
    {
        if (installed == null || version == null || !Updater.IsValid(installed)) return false;
        var c = Updater.Compare(installed, version);
        return c > 0 || (c == 0 && sameFile != null && sameFile());
    }

    /// <summary>The installed exe says it is this same version (build metadata after "+" doesn't count).</summary>
    public static bool SameVersion(string installed, string version) =>
        installed != null && version != null && Updater.IsValid(installed) && Updater.Compare(installed, version) == 0;

    /// <summary><paramref name="path"/> has the same size and SHA-256 as <paramref name="self"/>. False when either can't be read.</summary>
    public static bool SameExe(Stream self, string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != self.Length) return false;
            self.Position = 0;
            var want = SHA256.HashData(self);
            using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return SHA256.HashData(other).AsSpan().SequenceEqual(want);
        }
        catch { return false; }
    }

    /// <summary>The exe at <paramref name="path"/> is the same file as the one this process runs from (<see cref="SameExe(Stream, string)"/>).</summary>
    public static bool SameAsSelf(string path)
    {
        try
        {
            var me = Environment.ProcessPath;
            if (me == null) return false;
            using var self = new FileStream(me, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return SameExe(self, path);
        }
        catch { return false; }
    }

    /// <summary>
    /// SRT_Dados from <paramref name="fromDir"/> into <paramref name="target"/>, only when the target has none (Kept = it had one and the
    /// other wasn't copied). Copied to SRT_Dados.partial first and renamed at the end, so a copy cut short is never taken for a finished one.
    /// Throws, with what to do, when it can't be copied at all.
    /// </summary>
    public static (int Files, int Skipped, bool Kept) InstallData(string fromDir, string target)
    {
        var data = Path.Combine(fromDir, AppIds.DataFolder);
        var toData = Path.Combine(target, AppIds.DataFolder);
        if (Directory.Exists(toData))
        {
            // Moved there instead of copied, it keeps permissions that let other programs change it, and the app won't start with it
            if (Paths.IsLink(toData) || Adb.UsersCanWrite(toData))
                throw new IOException(Loc.F("{0} can be changed by programs without admin rights (it was moved there instead of copied). Copy it to another place, delete it there and copy it back.", toData));
            return (0, 0, Directory.Exists(data));
        }
        if (!Directory.Exists(data)) return (0, 0, false);
        var partial = toData + ".partial";
        if (Directory.Exists(partial) && !SRT.Program.DeleteTree(partial)) throw new IOException(Loc.F("{0} is left from an earlier try and can't be removed. Restart the PC and run the installer again.", partial));
        var locked = LockedFromStart(partial, target);
        var (files, skipped) = CopyData(data, partial);
        if (files < 0)
            throw new IOException(Loc.F("{0} goes through a link, or where it really is couldn't be confirmed (a folder synced by OneDrive does this), so it wasn't copied. Copy it to {1} yourself.", data, toData));
        // The old folder is one programs without admin rights can change: its settings come as a backup's do (protection never comes
        // down, programs to open with CS2 off and never as admin, the usage stats asked again)
        SettingsBackup.TameFile(Path.Combine(partial, SettingsBackup.SettingsFile));
        Directory.Move(partial, toData);
        LockAfterCopy(toData, target, locked, Adb.Elevated);
        return (files, skipped, false);
    }

    /// <summary>
    /// The copied data folder when <see cref="LockedFromStart"/> couldn't make it admins-only: locked now, under its final name, the way
    /// each start of the app does it (<see cref="DataLock.AtStart"/>). Null = nothing to do, or locked now; otherwise why not, written to
    /// the log, and the installed copy's first start tries again. Without admin nothing is locked here, as at the app's start.
    /// </summary>
    public static string LockAfterCopy(string dir, string appDir, bool lockedFromStart, bool elevated, Func<string, string, string> lockDir = null)
    {
        if (lockedFromStart || !elevated) return null;
        string why;
        try { why = (lockDir ?? ((d, a) => DataLock.Lock(d, a, true, DataLock.Me)))(dir, appDir); }
        catch (Exception ex) { why = ex.Message; }
        if (why != null) Log.Warn("The copied data folder: not admins-only yet (" + why + "); the next start locks it.");
        return why;
    }

    /// <summary>
    /// The copy's folder made with the data folder's own permissions (<see cref="DataLock.Acl"/>) before anything goes in, so the
    /// imported log, settings and IDs are never readable by every account on the PC, not even until the next start locks the folder.
    /// Only as admin and where programs without admin rights can't write (as <see cref="DataLock.Lock"/>); otherwise, or when Windows
    /// refuses, the folder is made as before and locked once the copy is done (<see cref="LockAfterCopy"/>), or else at the next start.
    /// </summary>
    public static bool LockedFromStart(string dir, string appDir)
    {
        if (!Adb.Elevated || Adb.UsersCanWrite(appDir)) return false;
        try { new DirectoryInfo(dir).Create(DataLock.Acl(DataLock.Me)); return true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or System.Security.Principal.IdentityNotMappedException)
        {
            Log.Warn("The copied data folder: couldn't make it admins-only from the start (" + ex.Message + "); the next start does it.");
            return false;
        }
    }

    // ------------------------------------------------------------ Windows Settings > Installed apps

    /// <summary>The app's entry in Installed apps (and the old Programs and Features), only for the copy in <see cref="Target"/>.</summary>
    public const string UninstallKey = UninstallRoot + AppIds.Name;

    /// <summary>The entry older copies wrote: the installed copy writes <see cref="UninstallKey"/> first, then takes this one away
    /// (<see cref="Relocate"/>), and Remove deletes both.</summary>
    public const string LegacyUninstallKey = UninstallRoot + AppIds.LegacyName;

    const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>What the entry says: name, version, publisher, icon, size, folder, and Uninstall opens the app's own question.</summary>
    public static List<(string Name, object Value, RegistryValueKind Kind)> UninstallEntry(string exe, string version, long bytes, DateTime installed) =>
    [
        ("DisplayName", "Pickroute", RegistryValueKind.String),
        ("DisplayVersion", version, RegistryValueKind.String),
        ("Publisher", "Sepd0x", RegistryValueKind.String),
        ("DisplayIcon", exe + ",0", RegistryValueKind.String),
        ("InstallLocation", Path.GetDirectoryName(exe)!, RegistryValueKind.String),
        ("UninstallString", $"\"{exe}\" {AppIds.Args.Uninstall}", RegistryValueKind.String),
        ("EstimatedSize", (int)Math.Min(int.MaxValue, (bytes + 1023) / 1024), RegistryValueKind.DWord),   // in KB
        ("NoModify", 1, RegistryValueKind.DWord),
        ("NoRepair", 1, RegistryValueKind.DWord),
        ("URLInfoAbout", "https://github.com/" + Updater.Repo, RegistryValueKind.String),
        ("InstallDate", installed.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.String),
    ];

    /// <summary>
    /// At each start of the installed copy: writes the entry when it is missing or says another version (after an Install or an
    /// update). Any other copy writes nothing. Null = fine (or nothing to do); otherwise why it couldn't be written.
    /// </summary>
    public static string KeepRegistered(string exe, string version, RegistryKey root = null, string key = UninstallKey, string target = null)
    {
        if (exe == null || version == null || !(target != null ? SameDir(Path.GetDirectoryName(exe)!, target) : IsHome(Path.GetDirectoryName(exe)))) return null;
        try
        {
            using var hk = root == null ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64) : null;
            using var k = (root ?? hk).CreateSubKey(key, true);
            if (k.GetValue("DisplayVersion") as string == version && k.GetValue("UninstallString") as string == $"\"{exe}\" {AppIds.Args.Uninstall}") return null;
            // The install date stays the first one (an update isn't a new install)
            var date = DateTime.TryParseExact(k.GetValue("InstallDate") as string, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.Today;
            foreach (var (name, value, kind) in UninstallEntry(exe, version, new FileInfo(exe).Length, date)) k.SetValue(name, value, kind);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Remove: the entry goes (nothing happens when there is none). Null = fine.</summary>
    public static string Unregister(RegistryKey root = null, string key = UninstallKey)
    {
        try
        {
            using var hk = root == null ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64) : null;
            (root ?? hk).DeleteSubKeyTree(key, false);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Starts the installed copy. It inherits this process's admin rights and its environment, already without the runtime
    /// variables. A new copy Windows refuses at first is tried again (<see cref="StartAgainIfBlocked"/>): it waits, so not on a window's thread.</summary>
    public static void Start(string exe) =>
        StartAgainIfBlocked(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! }, "Install");

    /// <summary>
    /// Starts <paramref name="psi"/>. Smart App Control asks Microsoft's cloud about a new unsigned file and can refuse it at first
    /// (4580/4581) and let the same file start seconds later: a refusal is tried again as Update does (<see cref="Updater.StartAgainIfBlocked"/>,
    /// <see cref="Updater.BlockedWaits"/>), each refusal and new try in the Log. Any other error, or the last refusal, is thrown.
    /// <paramref name="start"/> and <paramref name="sleep"/> replace Process.Start and the wait (tests).
    /// </summary>
    public static void StartAgainIfBlocked(ProcessStartInfo psi, string what, Func<ProcessStartInfo, Process> start = null, Action<TimeSpan> sleep = null)
    {
        start ??= Process.Start;
        var name = Path.GetFileName(psi.FileName);
        Exception last = null;
        try
        {
            Updater.StartAgainIfBlocked(() =>
            {
                try { return start(psi); }
                catch (Exception ex) { last = ex; throw; }
            }, Updater.BlockedWaits, sleep ?? Thread.Sleep,
                (n, wait) => Log.Warn($"{what}: Windows didn't let {name} start yet (Windows error {Updater.WindowsBlockCode(last)}). Trying again in {wait.TotalSeconds:0} s ({n} of {Updater.BlockedWaits.Length}).")
            )?.Dispose();
        }
        catch (Exception ex) when (Updater.BlockedByWindows(ex))
        {
            Log.Warn($"{what}: Windows didn't let {name} start (Windows error {Updater.WindowsBlockCode(ex)}), also after {Updater.BlockedWaits.Length} more tries.");
            throw;
        }
    }

    /// <summary>
    /// The exe this process runs from, opened so nobody can change, rename or delete it while it's held, and checked to be the very
    /// file Windows started: the image's current name must be the held file's. A file put at the same path after the start is refused.
    /// </summary>
    public static FileStream OpenSelf()
    {
        var path = Environment.ProcessPath ?? throw new IOException(Loc.T("the app's own path is unknown"));
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var held = FinalPath(fs.SafeFileHandle, NtVolume);
            var image = MappedName(GetModuleHandleW(null));
            if (held == null || image == null || !held.Equals(image, StringComparison.OrdinalIgnoreCase))
                throw new IOException(Loc.F("{0} is not the file that is running, so it wasn't copied", path));
            return fs;
        }
        catch { fs.Dispose(); throw; }
    }

    /// <summary>Copies the held exe to <paramref name="dest"/> through a .tmp, then reads the copy back: same SHA-256 or nothing.</summary>
    public static void CopyExe(FileStream self, string dest)
    {
        var tmp = dest + ".tmp";
        CopyChecked(self, tmp);
        try { File.Move(tmp, dest, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { File.Delete(tmp); throw new IOException(Loc.F("{0} is in use. If Pickroute is open from there, close it and try again.", dest)); }
    }

    /// <summary>Copies the held exe to <paramref name="tmp"/> and reads the copy back: same SHA-256, or the copy goes and this throws.</summary>
    public static void CopyChecked(FileStream self, string tmp)
    {
        if (File.Exists(tmp)) File.Delete(tmp);
        byte[] want;
        self.Position = 0;
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var buf = new byte[81920];
            int n;
            while ((n = self.Read(buf, 0, buf.Length)) > 0) { sha.AppendData(buf, 0, n); output.Write(buf, 0, n); }
            output.Flush(true);
            want = sha.GetHashAndReset();
        }
        using (var check = File.OpenRead(tmp))
            if (!SHA256.HashData(check).AsSpan().SequenceEqual(want)) { File.Delete(tmp); throw new IOException(Loc.T(CopyMismatchText)); }
    }

    /// <summary>Files never copied: owned.json (the routes the app added, read only from an admin-only folder: one planted in the old
    /// folder must not become trusted), and leftovers of saves and starts.</summary>
    public static bool Skip(string name) =>
        name.Equals(AppIds.Files.Owned, StringComparison.OrdinalIgnoreCase) || name.Equals(AppIds.Files.RunningFlag, StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(AppIds.Files.TmpSuffix, StringComparison.OrdinalIgnoreCase) || name.Contains(AppIds.Files.BrokenMark, StringComparison.OrdinalIgnoreCase)
        // The copies a save keeps (settings.json.prev, owned.json.prev): Store.Load falls back to them when the file is damaged or
        // missing, so one put in the old folder would come in untamed. Only the files themselves are copied, and settings.json tamed
        || name.EndsWith(".prev", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".old", StringComparison.OrdinalIgnoreCase)
        // A crash report waiting to be sent: one put in the old folder would go out with no question
        || name.Equals(AppIds.Files.CrashOutbox, StringComparison.OrdinalIgnoreCase) || name.Equals(AppIds.Files.CrashPending, StringComparison.OrdinalIgnoreCase)
        // The install's choices (setup.txt) are only the ones this install writes: one in the old folder would bring the usage stats'
        // answer and Check for updates in without asking, while there is no settings file yet
        || name.Equals(AppIds.Files.Setup, StringComparison.OrdinalIgnoreCase)
        // The version the app tries to install again later is only one this install was asked for
        || name.Equals(AppIds.Files.UpdateRetry, StringComparison.OrdinalIgnoreCase)
        // No program from the old folder goes into Program Files. The app downloads ADB again, checked
        || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);

    /// <summary>Folders never copied: platform-tools (an old copy of ADB, programs only; the app gets its own from Google, checked).</summary>
    public static bool SkipDir(string name) => name.Equals("platform-tools", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------ After Install: the old copy

    /// <summary>
    /// What Install leaves in the old folder that is worth sending to the Recycle Bin: SRT_Dados (saved Steam sign-ins, settings,
    /// from beta.5 to beta.7 the Steam Web API key in plain text) and the .old exe of an update. Only offered when every file of
    /// SRT_Dados was copied; links are never offered.
    /// </summary>
    public static List<string> OldCopy(string fromDir, Result r)
    {
        var list = new List<string>();
        if (r == null || r.DataError != null || r.DataKept || r.Files <= 0 || r.Skipped > 0) return list;
        var data = Path.Combine(fromDir, AppIds.DataFolder);
        if (Directory.Exists(data) && !Paths.IsLink(data)) list.Add(data);
        var old = Path.Combine(fromDir, AppIds.ExeName + AppIds.OldSuffix);
        if (File.Exists(old) && !Paths.IsLink(old)) list.Add(old);
        return list;
    }

    public static string OldCopyText(string fromDir) =>
        Loc.F("The app is installed and has your settings. The old copy in {0} still has its settings folder, with your saved Steam sign-ins.", fromDir)
        + "\n\n" + Loc.T("Send it to the Recycle Bin? You can get it back from there.");

    /// <summary>To the Recycle Bin, never deleted for good: moved (a rename on the same disk), so a link inside is moved as a link.</summary>
    /// <param name="recycle">The move itself (null = Windows' Recycle Bin); true = it went.</param>
    public static bool Recycle(string path, Func<string, bool> recycle = null)
    {
        if (!(Directory.Exists(path) || File.Exists(path))) return false;
        // The old copy's folder (Downloads) is one other programs can change, and Windows moves by path: the folders above are held
        // while it does, so what goes is what is there, never something a link leads to
        using var held = SteamCleanup.HoldAbove(path, keepFilled: true);
        if (held == null || SteamCleanup.LinkOnTheWay(path)) return false;
        return (recycle ?? ToBin)(path) && !(Directory.Exists(path) || File.Exists(path));
    }

    static bool ToBin(string path)
    {
        var op = new ShFileOp { Func = 3 /* FO_DELETE */, From = Path.GetFullPath(path) + "\0\0", Flags = 0x40 | 0x10 | 0x4 | 0x400 /* ALLOWUNDO, NOCONFIRMATION, SILENT, NOERRORUI */ };
        return SHFileOperationW(ref op) == 0 && !op.Aborted;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShFileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        public string Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperationW(ref ShFileOp op);

    /// <summary>
    /// Copies a data folder file by file. The folder itself is opened without following a link and must really be where it was named;
    /// inside, a junction, a symbolic link, a file with more than one name (hard link) or a file whose real place isn't where it was
    /// listed (a folder swapped for a link meanwhile) is skipped: as admin that would copy someone else's file into Program Files.
    /// Returns the files copied and skipped; Files is -1 when the folder itself was refused (nothing copied, <paramref name="to"/> not made).
    /// A file another program holds open (in use) is not skipped: it is tried again for a moment, then this throws with its name, so
    /// the copy isn't taken for a finished one (the server list or the accounts would be lost, and a new install wouldn't copy again).
    /// </summary>
    public static (int Files, int Skipped) CopyData(string from, string to, TimeSpan? inUseWait = null)
    {
        int files = 0, skipped = 0;
        var wait = inUseWait ?? TimeSpan.FromSeconds(2);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(from));
        using var hold = OpenDir(root);   // held without delete sharing: it can't be renamed or swapped while the copy runs
        if (hold == null || !GetFileInformationByHandle(hold, out var info) || (info.Attributes & 0x400) != 0
            || !string.Equals(FinalPath(hold, 0), root, StringComparison.OrdinalIgnoreCase))
            return (-1, 0);
        void Copy(string rel, int depth)
        {
            var src = rel.Length == 0 ? root : Path.Combine(root, rel);
            if (depth > 16 || (rel.Length > 0 && Paths.IsLink(src))) { skipped++; return; }
            // S1 (1.1.2): the saved Steam sign-ins keep their admins-only folder (Program Files lets every user read what it inherits)
            if (SessionStore.IsSessionsDir(rel)) SessionStore.CreateLocked(Path.Combine(to, rel));
            else Directory.CreateDirectory(rel.Length == 0 ? to : Path.Combine(to, rel));
            foreach (var f in Directory.GetFiles(src))
            {
                var r = Path.Combine(rel, Path.GetFileName(f));
                if (Skip(Path.GetFileName(f))) continue;
                var copied = CopyFile(f, Path.Combine(root, r), Path.Combine(to, r));
                for (var until = DateTime.UtcNow + wait; copied == null && DateTime.UtcNow < until;)
                {
                    Thread.Sleep(200);
                    copied = CopyFile(f, Path.Combine(root, r), Path.Combine(to, r));
                }
                if (copied == null) throw new IOException(Loc.F("{0} is in use by another program. Close that program and install again, or copy the settings folder (SRT_Dados) yourself", f));
                if (copied == true) files++; else skipped++;
            }
            foreach (var d in Directory.GetDirectories(src))
                if (!SkipDir(Path.GetFileName(d))) Copy(Path.Combine(rel, Path.GetFileName(d)), depth + 1);
        }
        Copy("", 0);
        return (files, skipped);
    }

    /// <summary>True = copied; false = refused (a link, a folder, a hard link, not where it was listed, or unreadable); null = another
    /// program holds it open (a sharing or lock violation), nothing left at <paramref name="dest"/>.</summary>
    static bool? CopyFile(string src, string expected, string dest)
    {
        const uint Read = 0x80000000, OpenReparsePoint = 0x00200000;
        try
        {
            using var h = CreateFileW(src, Read, FileShare.Read, IntPtr.Zero, FileMode.Open, OpenReparsePoint, IntPtr.Zero);
            if (h.IsInvalid) return InUse(Marshal.GetLastWin32Error()) ? null : false;
            if (!GetFileInformationByHandle(h, out var info) || (info.Attributes & 0x410) != 0 || info.Links != 1) return false;   // reparse point or folder
            if (!string.Equals(FinalPath(h, 0), expected, StringComparison.OrdinalIgnoreCase)) return false;
            using var input = new FileStream(h, FileAccess.Read);
            return CopyTo(input, dest);
        }
        catch { return false; }
    }

    /// <summary>True = <paramref name="input"/> copied whole to a new file at <paramref name="dest"/>; null = another program holds the
    /// source (a sharing or lock violation); false = it couldn't be read or written. Written under a temporary name and given its own only
    /// once whole, so a copy cut short (a read or disk error halfway) never ends up installed as the data file.</summary>
    public static bool? CopyTo(Stream input, string dest)
    {
        var part = dest + ".copying";
        var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output) input.CopyTo(output);
            File.Move(part, dest);
            return true;
        }
        catch (Exception ex)
        {
            output.Dispose();
            try { File.Delete(part); } catch { }
            return ex is IOException && InUse(ex.HResult & 0xFFFF) ? null : false;
        }
    }

    /// <summary>ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION: another program has the file open.</summary>
    static bool InUse(int win32) => win32 is 32 or 33;

    /// <summary>A folder opened without following a link (a junction is opened as itself) and without delete sharing; null if it can't be.</summary>
    static SafeFileHandle OpenDir(string path)
    {
        const uint ListDirectory = 0x1, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        var h = CreateFileW(path, ListDirectory, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (!h.IsInvalid) return h;
        h.Dispose();
        return null;
    }

    const uint NtVolume = 0x2;   // VOLUME_NAME_NT: \Device\HarddiskVolumeN\..., the form GetMappedFileName gives

    static string FinalPath(SafeFileHandle h, uint flags)
    {
        var sb = new StringBuilder(1024);
        var n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, flags);
        if (n == 0 || n >= sb.Capacity) return null;
        var p = sb.ToString();
        return flags == 0 && p.StartsWith(@"\\?\", StringComparison.Ordinal) && !p.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? p[4..] : p;
    }

    static string MappedName(IntPtr address)
    {
        var sb = new StringBuilder(1024);
        var n = K32GetMappedFileNameW((IntPtr)(-1), address, sb, (uint)sb.Capacity);   // this process (pseudo-handle, nothing to close)
        return n == 0 || n >= sb.Capacity ? null : sb.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInformation
    {
        // FILETIMEs as two DWORDs each, so no field is moved by alignment
        public uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint size, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint K32GetMappedFileNameW(IntPtr process, IntPtr address, StringBuilder name, uint size);
}
