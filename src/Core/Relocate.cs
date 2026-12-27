using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SRT.Core;

/// <summary>
/// Moves a copy installed in the older folder (<see cref="AppIds.LegacyInstallDir"/>, exe <see cref="AppIds.LegacyExeName"/>) to
/// <see cref="AppIds.InstallDir"/>. Each step is decided by what is on disk, so a start cut short at any point (a power cut, a file
/// in use) is finished by the next one, and nothing is deleted before its new place is in use:
/// 1. <see cref="Move"/>, in Program.Main of the copy in the older folder (no window): copies its exe to the new folder, checked,
///    moves SRT_Dados there (one rename on the same disk) and Program starts the new exe with the same arguments. When anything
///    fails, <see cref="Undo"/> puts back what was done and the copy runs from the older folder as before.
/// 2. <see cref="Adopt"/>, in Program.Main of the copy in the new folder: an SRT_Dados still in the older folder (the new exe
///    started first, or Install from Downloads) moves in before anything reads it.
/// 3. <see cref="Finish"/>, at each start of the copy in the new folder: an older exe that has no step 1 (a version before this
///    one, after an Install from Downloads) is swapped for this one right away (<see cref="SwapOldExe"/>), the Installed apps entry,
///    the sign-in task and the links go to the new exe, the older ProgramData folder goes, and once this copy has run for a while,
///    the older install folder.
/// Until then the older exe stays and does step 1 again, which only starts the new copy, so a link or a task that still points to
/// it keeps working. Each step writes a line in the Log (never a path under the Windows user's folder).
/// </summary>
public static class Relocate
{
    /// <summary>Where each copy lives: <see cref="Real"/>, or folders of their own in the tests.</summary>
    public sealed record Places(string OldDir, string NewDir, string OldProgramData, string NewProgramData);

    public static Places Real => new(AppIds.LegacyInstallDir, AppIds.InstallDir, AppIds.LegacyProgramDataDir, AppIds.ProgramDataDir);

    public static string LegacyExe(Places p) => Path.Combine(p.OldDir, AppIds.LegacyExeName);
    public static string NewExe(Places p) => Path.Combine(p.NewDir, AppIds.ExeName);

    /// <summary>
    /// The one other exe the app's rules can still name when <paramref name="exe"/> runs: the older folder's, whose update moved the app to
    /// the new folder (step 1) before this copy wrote a rule. Null for a copy anywhere else, and never any other path.
    /// </summary>
    public static string MovedFrom(string exe, Places p) =>
        exe != null && Installer.SameDir(Path.GetDirectoryName(exe), p.NewDir) ? LegacyExe(p) : null;

    /// <summary>The note step 1 and 2 leave in the new SRT_Dados for step 3 to put in the Log (the Log of the copy that moved is in
    /// the folder that just moved).</summary>
    public const string NoteFile = "relocate.log";

    /// <summary>
    /// The files an older copy leaves in its install folder: its exe and an update's leftovers, also those of an update made while this
    /// version still ran from there (Pickroute.new.exe). Nothing else there is deleted. The .old goes before the exe: an update asked
    /// Windows to rename .old to the exe's name at the next start of the PC when that name is free, so with the exe gone and the .old
    /// still held, a restart would bring the older version back. The older version <see cref="SwapOldExe"/> set aside goes before the
    /// exe too: while it still runs, the exe that only opens the new copy stays.
    /// </summary>
    public static readonly string[] OldFiles =
        [AppIds.LegacyExeName + AppIds.OldSuffix, AppIds.LegacyExeName + AsideSuffix, AppIds.LegacyExeName, AppIds.LegacyName + ".new.exe",
         AppIds.LegacyName + ".new.exe.part", AppIds.NewExeName, AppIds.NewExeName + ".part", AppIds.LegacyExeName + ".tmp"];

    /// <summary>The older exe <see cref="SwapOldExe"/> replaced keeps this name next to it until the older folder goes.</summary>
    public const string AsideSuffix = ".older";

    /// <summary>How long the new copy runs before the older install folder goes: a copy that doesn't start well leaves it.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);

    /// <summary>A link, or a folder programs without admin rights can change (the tests check only for a link).</summary>
    public static bool Unsafe(string dir) => Paths.IsLink(dir) || Adb.UsersCanWrite(dir);

    public static bool HasData(string dir) => dir != null && Directory.Exists(Path.Combine(dir, AppIds.DataFolder));

    /// <summary>Step 1 runs here: the copy is in the older install folder.</summary>
    public static bool InOldDir(string appDir, Places p) => Installer.SameDir(appDir, p.OldDir);

    /// <summary>Step 2 runs here: the copy is in the new folder, which has no SRT_Dados, and the older one has.</summary>
    public static bool ShouldAdopt(string appDir, Places p) => Installer.SameDir(appDir, p.NewDir) && !HasData(p.NewDir) && HasData(p.OldDir);

    /// <summary>Program.Main moves a copy only as admin, in the single-file build, and never for --restore, --uninstall or the demo:
    /// those must work from wherever the copy is.</summary>
    public static bool Runs(IReadOnlyCollection<string> args, bool elevated, bool singleFile) =>
        elevated && singleFile && !Rec.On && !AppIds.Args.IsRestore(args) && !args.Contains(AppIds.Args.Uninstall) && !args.Contains(AppIds.Args.Demo);

    // ------------------------------------------------------------ Step 1: the copy in the older folder

    /// <summary>What step 1 did, so <see cref="Undo"/> can put it back, and the lines for the Log. Kept: the older version that was in
    /// the new folder, set aside next to it (Pickroute.exe.old) until the new copy has started; null when there was none.</summary>
    public sealed record Moved(string Exe, bool CopiedExe, bool MovedData, List<string> Lines, string Kept = null);

    /// <summary>
    /// Copies the held exe <paramref name="self"/> to the new folder (unless a newer version or this very file is there) and moves SRT_Dados
    /// there when only the older folder has one. Throws, with nothing left done, when either folder can be changed by programs without
    /// admin rights or the copy or the move fails.
    /// </summary>
    public static Moved Move(FileStream self, string version, Places p, Func<string, bool> unsafeDir = null, TimeSpan? wait = null)
    {
        unsafeDir ??= Unsafe;
        var lines = new List<string>();
        if (unsafeDir(p.OldDir)) throw new IOException(Loc.F("{0} can be changed by programs without admin rights", p.OldDir));
        if (Problem(p.NewDir, unsafeDir) is string before) throw new IOException(before);
        Directory.CreateDirectory(p.NewDir);
        // Made now, it takes Program Files' permissions; checked again in case something was there first
        if (Problem(p.NewDir, unsafeDir) is string after) throw new IOException(after);
        var exe = NewExe(p);
        var installed = Installer.InstalledVersion(p.NewDir);
        var copy = !Installer.KeepExe(installed, version, () => Installer.SameExe(self, exe));
        string kept = null;
        if (copy)
        {
            // An older version there is set aside, not replaced: a move that fails after this puts it back, so the new folder never
            // ends up without an exe. The new copy deletes it once it has started (Updater.CleanupOld, the .old of an update).
            if (File.Exists(exe))
            {
                kept = exe + AppIds.OldSuffix;
                File.Move(exe, kept, true);
            }
            try { Installer.CopyExe(self, exe); }
            catch { PutBack(exe, kept); throw; }
            lines.Add($"Copied the app from {p.OldDir} to {exe}.");
        }
        else lines.Add($"{exe} is there already, version {installed}.");
        bool moved;
        try { moved = MoveData(p, unsafeDir, wait ?? TimeSpan.FromSeconds(10), lines); }
        catch { if (copy) PutBack(exe, kept); throw; }
        return new Moved(exe, copy, moved, lines, kept);
    }

    /// <summary>The exe step 1 copied goes, and the version that was there before (<paramref name="kept"/>, null = none) comes back
    /// to its name. A copy that can't be deleted stays: it is the checked app, so the folder still has an exe that works.</summary>
    static void PutBack(string exe, string kept)
    {
        TryDelete(exe);
        if (kept != null && File.Exists(kept) && !File.Exists(exe)) File.Move(kept, exe);
    }

    /// <summary>
    /// After an update, before step 1: the copy it replaced frees the single-instance lock before it starts this one, then closes its
    /// window, which saves the settings and writes the Log, and would make a new SRT_Dados in the older folder after the move. So step
    /// 1 waits until no other copy runs from the older folder (<paramref name="running"/>: process id and exe path of each copy of
    /// the app; the replaced one runs from its .old). False = one still runs after <paramref name="wait"/>: nothing moves this time.
    /// </summary>
    public static bool WaitOlderClosed(string oldDir, int self, Func<IEnumerable<(int Pid, string Exe)>> running, TimeSpan wait, Action<TimeSpan> sleep = null)
    {
        sleep ??= Thread.Sleep;
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            // A copy whose path can't be read may be the one closing: it counts too
            var left = running().Any(r => r.Pid != self && (r.Exe == null || Installer.SameDir(Path.GetDirectoryName(Path.GetFullPath(r.Exe))!, oldDir)));
            if (!left) return true;
            if (DateTime.UtcNow >= until) return false;
            sleep(TimeSpan.FromMilliseconds(250));
        }
    }

    /// <summary>Every running copy of the app (any of its process names), with its exe path when it can be read.</summary>
    public static IEnumerable<(int Pid, string Exe)> AppProcesses()
    {
        var list = new List<(int, string)>();
        foreach (var name in AppIds.ProcessNames(null))
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                using (p)
                {
                    string exe = null;
                    try { exe = p.MainModule?.FileName; } catch { }
                    list.Add((p.Id, exe));
                }
        return list;
    }

    /// <summary>Puts back what <see cref="Move"/> did when the new copy couldn't be started: SRT_Dados to the older folder, and the
    /// exe it copied goes, and the version that was there before comes back.</summary>
    public static void Undo(Moved m, Places p)
    {
        if (m == null) return;
        if (m.MovedData)
        {
            var from = Path.Combine(p.OldDir, AppIds.DataFolder);
            var to = Path.Combine(p.NewDir, AppIds.DataFolder);
            if (Directory.Exists(to) && !Directory.Exists(from)) Directory.Move(to, from);
        }
        if (m.CopiedExe) PutBack(m.Exe, m.Kept);
    }

    /// <summary>Why the new folder can't be used (null = it can): it, or the folder it would be made in, is a link or can be changed
    /// by programs without admin rights.</summary>
    static string Problem(string target, Func<string, bool> unsafeDir)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var check = Directory.Exists(dir) ? dir : Path.GetDirectoryName(dir);
        return check == null || !Directory.Exists(check) || unsafeDir(check)
            ? Loc.F("{0} can be changed by programs without admin rights, so nothing was copied there.", check ?? dir) : null;
    }

    // ------------------------------------------------------------ Step 2: SRT_Dados

    /// <summary>
    /// SRT_Dados from the older folder to the new one, only when the new one has none (true = moved). One rename on the same disk, so
    /// it is never half there; owned.json goes with it (both folders are admin-only, unlike Install's copy from Downloads). A file in
    /// use (the older copy still closing) is waited for up to <paramref name="wait"/>. Moved back and refused when the new place can
    /// be changed by programs without admin rights.
    /// </summary>
    public static bool MoveData(Places p, Func<string, bool> unsafeDir, TimeSpan wait, List<string> lines)
    {
        var from = Path.Combine(p.OldDir, AppIds.DataFolder);
        var to = Path.Combine(p.NewDir, AppIds.DataFolder);
        if (!Directory.Exists(from)) return false;
        if (Directory.Exists(to))
        {
            lines.Add($"{to} has settings already, so the ones in {from} stay where they are.");
            return false;
        }
        if (Paths.IsLink(from) || unsafeDir(from)) throw new IOException(Loc.F("{0} can be changed by programs without admin rights", from));
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            try { Directory.Move(from, to); break; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && DateTime.UtcNow < until && Directory.Exists(from) && !Directory.Exists(to))
            {
                Thread.Sleep(250);
            }
        }
        if (unsafeDir(to))
        {
            Directory.Move(to, from);
            throw new IOException(Loc.F("{0} can be changed by programs without admin rights", to));
        }
        lines.Add($"Moved {from} to {to}.");
        return true;
    }

    /// <summary>Step 2, in the copy in the new folder (true = moved; throws when it couldn't be).</summary>
    public static bool Adopt(Places p, Func<string, bool> unsafeDir = null, TimeSpan? wait = null)
    {
        var lines = new List<string>();
        var moved = MoveData(p, unsafeDir ?? Unsafe, wait ?? TimeSpan.FromSeconds(10), lines);
        if (moved) Note(p, lines);
        return moved;
    }

    /// <summary>Adds the lines to the note in the new SRT_Dados (best effort: a note that can't be written only loses Log lines).</summary>
    public static void Note(Places p, IEnumerable<string> lines)
    {
        try
        {
            var dir = Path.Combine(p.NewDir, AppIds.DataFolder);
            Directory.CreateDirectory(dir);
            File.AppendAllLines(Path.Combine(dir, NoteFile), lines);
        }
        catch { }
    }

    /// <summary>The note's lines, and the note goes.</summary>
    public static List<string> TakeNote(Places p)
    {
        var file = Path.Combine(p.NewDir, AppIds.DataFolder, NoteFile);
        try
        {
            if (!File.Exists(file) || Paths.IsLink(file)) return new();
            var lines = File.ReadAllLines(file).Where(l => l.Length > 0).Take(50).ToList();
            File.Delete(file);
            return lines;
        }
        catch { return new(); }
    }

    /// <summary>
    /// In the new ProgramData folder (admin-only): the SHA-256 of the exe whose new copy Windows wouldn't start (<see cref="Updater.BlockedByWindows"/>).
    /// Step 1 then doesn't try again with that same exe: each try made Windows show its block notice again, at every start and
    /// sign-in. An update brings another exe, and with it another try.
    /// </summary>
    public const string BlockedFile = "relocate-blocked.txt";

    static readonly Regex Sha = new("^[0-9a-f]{64}$", RegexOptions.Compiled);

    /// <summary>Step 1 tries the move: nothing was blocked, or what was blocked was another exe (<paramref name="mine"/> is this one's SHA-256).</summary>
    public static bool ShouldTry(string blocked, string mine) =>
        string.IsNullOrWhiteSpace(blocked) || string.IsNullOrWhiteSpace(mine) || !string.Equals(blocked.Trim(), mine.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>What step 1 keeps after a failed move: this exe's SHA-256 when Windows refused the new copy by policy, null for any other
    /// failure (a file in use, a folder others can change), which is tried again at the next start as before.</summary>
    public static string ShaToKeep(Exception ex, string mine) => Updater.BlockedByWindows(ex) && !string.IsNullOrWhiteSpace(mine) ? mine.Trim().ToLowerInvariant() : null;

    /// <summary>The SHA-256 kept in <see cref="BlockedFile"/>, or null: none, not a SHA-256, a link, or (as admin) a folder others can
    /// change, where anyone could have written it.</summary>
    public static string ReadBlocked(string programData)
    {
        try
        {
            var f = Path.Combine(programData, BlockedFile);
            if (!File.Exists(f) || Paths.IsLink(programData) || Paths.IsLink(f) || (Adb.Elevated && !Adb.AdminOnly(programData))) return null;
            var text = File.ReadAllText(f).Trim().ToLowerInvariant();
            return Sha.IsMatch(text) ? text : null;
        }
        catch { return null; }
    }

    /// <summary>Keeps <paramref name="sha"/> in <see cref="BlockedFile"/>, in the admin-only folder (made so when it isn't) and written
    /// whole or not at all (<see cref="SafeFile"/>). False when it couldn't be written: the next start tries again, as before.</summary>
    public static bool WriteBlocked(string programData, string sha)
    {
        try
        {
            if (sha == null || !Sha.IsMatch(sha)) return false;
            if (Adb.Elevated) Adb.SafeDir(programData); else Directory.CreateDirectory(programData);
            SafeFile.Write(Path.Combine(programData, BlockedFile), System.Text.Encoding.ASCII.GetBytes(sha));
            return true;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ Step 3: what points to the older copy

    /// <summary>What step 3 uses; null fields take the real ones (HKLM, schtasks, this Windows user, the usual link folders).</summary>
    public sealed class Hooks
    {
        public RegistryKey Root { get; init; }
        public Func<string, int, Task<ProcResult>> Schtasks { get; init; }
        public Func<string, string, Task<string>> MakeTask { get; init; }
        public string CurrentSid { get; init; }
        public IReadOnlyList<string> LinkFolders { get; init; }
        public Func<string, bool> Unsafe { get; init; }
        public Action<string> StopAdb { get; init; }
        /// <summary>The older ProgramData folder can be changed by programs without admin rights (<see cref="OldProgramDataUnsafe"/>).</summary>
        public Func<string, bool> UnsafeProgramData { get; init; }
        public TimeSpan? Settle { get; init; }
        public TimeSpan? FileWait { get; init; }
        public Action<string> Log { get; init; }
        /// <summary>The Windows user signed in to this session is the one this process runs as (<see cref="SignedInUserIsMe"/>).</summary>
        public Func<bool> SameUser { get; init; }
        /// <summary>An exe's version (<see cref="ExeVersion"/>).</summary>
        public Func<string, string> VersionOf { get; init; }
        /// <summary>This copy's exe, held, to copy over an older exe (<see cref="Installer.OpenSelf"/>).</summary>
        public Func<FileStream> Self { get; init; }
    }

    /// <summary>The version an exe says it is, without "+..." (null when it can't be read).</summary>
    public static string ExeVersion(string exe)
    {
        try { return File.Exists(exe) ? Updater.Clean(System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion) : null; }
        catch { return null; }
    }

    /// <summary>
    /// The older exe is a version before this one (<paramref name="exe"/>): 1.1.1 and earlier have no step 1, so opened by anything
    /// that still points to it they ran as themselves, with a new empty SRT_Dados in the older folder and their Installed apps
    /// entry back. Once the settings are in the new folder (and the older one has none), this copy goes in its place right away
    /// (copied through a .tmp and checked; the older exe is renamed, which works even while it runs, and put back when the swap
    /// fails), so it only opens the new copy. Only exe files are touched, never SRT_Dados. True = swapped.
    /// </summary>
    public static bool SwapOldExe(Places p, string exe, Func<string, string> versionOf, Func<FileStream> self, Func<string, bool> unsafeDir, Action<string> log)
    {
        var old = LegacyExe(p);
        if (!File.Exists(old) || Paths.IsLink(old) || !HasData(p.NewDir) || HasData(p.OldDir)) return false;
        string have = versionOf(old), mine = versionOf(exe);
        if (!Updater.IsValid(have) || !Updater.IsValid(mine) || Updater.Compare(have, mine) >= 0) return false;
        if (unsafeDir(p.OldDir)) { log($"{p.OldDir} can be changed by programs without admin rights, so its app (version {have}) wasn't replaced."); return false; }
        string tmp = old + ".tmp", aside = old + AsideSuffix;
        try
        {
            using (var s = self()) Installer.CopyChecked(s, tmp);
            File.Move(old, aside, true);
            try { File.Move(tmp, old); }
            catch
            {
                if (!File.Exists(old)) File.Move(aside, old);
                throw;
            }
            log($"{old} was version {have}; it is this version now, which only opens {exe}.");
            return true;
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            log($"{old} (version {have}) couldn't be replaced: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The user signed in to this Windows session is the one this process runs as. Not so when someone without admin rights typed
    /// an admin's password in the UAC prompt: the app then runs as that admin and sees the admin's desktop and Start menu, not the
    /// signed-in user's shortcuts. False also when it can't be told.
    /// </summary>
    public static bool SignedInUserIsMe()
    {
        try
        {
            var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
            string user = SessionInfo(session, 5), domain = SessionInfo(session, 7);   // WTSUserName, WTSDomainName
            if (string.IsNullOrEmpty(user)) return false;
            var signedIn = new NTAccount(string.IsNullOrEmpty(domain) ? user : domain + "\\" + user).Translate(typeof(SecurityIdentifier)).Value;
            return signedIn == CurrentSid();
        }
        catch { return false; }
    }

    static string SessionInfo(int session, int what)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, session, what, out var buf, out _)) return null;
        try { return System.Runtime.InteropServices.Marshal.PtrToStringUni(buf); }
        finally { WTSFreeMemory(buf); }
    }

    [System.Runtime.InteropServices.DllImport("wtsapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int infoClass, out IntPtr buffer, out int bytes);

    [System.Runtime.InteropServices.DllImport("wtsapi32.dll")]
    static extern void WTSFreeMemory(IntPtr memory);

    /// <summary>What <see cref="Finish"/> did: each part true when nothing of the older copy is left there.</summary>
    /// <summary>What <see cref="Finish"/> did. OnlyData: the older install folder stayed only because it still has an SRT_Dados (the entry,
    /// the task and the links already point to the new exe), what <see cref="AskOldData"/> asks about.</summary>
    public sealed record Finished(bool Ran, bool Key, bool Task, bool Links, bool ProgramData, bool OldDir, bool OnlyData = false);

    /// <summary>The last <see cref="Finish"/> of this start (null until it ends, or when it didn't run).</summary>
    public static Finished Last { get; set; }

    /// <summary>
    /// The window asks once to send the older install folder to the Recycle Bin: it stayed only for its SRT_Dados (<paramref name="onlyData"/>),
    /// it still has one, the new folder has its own settings that read as settings and are not older than the older folder's
    /// (<paramref name="newSettings"/>, <paramref name="newNotOlder"/>), and it wasn't asked before (yes or no, never again).
    /// </summary>
    public static bool AskOldData(bool onlyData, bool oldHasData, bool newSettings, bool newNotOlder, bool askedBefore) =>
        onlyData && oldHasData && newSettings && newNotOlder && !askedBefore;

    /// <summary>The new folder's settings file: there, not a link, and a JSON object (Settings), and not older than the older folder's
    /// (none there counts as not older).</summary>
    public static (bool Settings, bool NotOlder) NewSettings(Places p)
    {
        var mine = Path.Combine(p.NewDir, AppIds.DataFolder, AppIds.Files.Settings);
        var theirs = Path.Combine(p.OldDir, AppIds.DataFolder, AppIds.Files.Settings);
        try
        {
            if (!File.Exists(mine) || Paths.IsLink(mine)) return (false, false);
            using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(mine)))
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return (false, false);
            var notOlder = !File.Exists(theirs) || File.GetLastWriteTimeUtc(mine) >= File.GetLastWriteTimeUtc(theirs);
            return (true, notOlder);
        }
        catch { return (false, false); }
    }

    /// <summary>
    /// After a yes: the older install folder, SRT_Dados and all, to the Recycle Bin (<paramref name="recycle"/>), never deleted for good.
    /// Left alone when it is gone, a link or can be changed by programs without admin rights. Each outcome is one line in the Log.
    /// </summary>
    public static bool RecycleOldDir(Places p, Func<string, bool> unsafeDir, Func<string, bool> recycle, Action<string> log)
    {
        if (!Directory.Exists(p.OldDir)) return true;
        if (Paths.IsLink(p.OldDir) || unsafeDir(p.OldDir)) { log($"{p.OldDir} can be changed by programs without admin rights, so it stays."); return false; }
        bool ok;
        try { ok = recycle(p.OldDir); }
        catch (Exception ex) { log($"{p.OldDir} couldn't go to the Recycle Bin ({ex.Message}); it stays."); return false; }
        log(ok ? $"Sent {p.OldDir} to the Recycle Bin." : $"{p.OldDir} couldn't go to the Recycle Bin; it stays.");
        return ok;
    }

    /// <summary>
    /// Step 3, at each start of the copy in the new folder (<paramref name="exe"/>), after it wrote its own Installed apps entry: the
    /// note's lines go to the Log; then, when anything of the older copy is still there, its entry goes, its task is made again for
    /// the new exe, the links that open the older exe open the new one, the older ProgramData folder goes, and after
    /// <see cref="Settle"/>, when the entry, the task and every link point to the new exe and the older folder has no SRT_Dados, the older
    /// install folder goes too (only the files an older copy leaves, then the folder if it is empty). <paramref name="entryWritten"/>: this
    /// copy's own Installed apps entry is in place (<see cref="Installer.KeepRegistered"/> returned no problem).
    /// </summary>
    public static async Task<Finished> Finish(Places p, string exe, bool entryWritten, Hooks h = null)
    {
        h ??= new Hooks();
        var log = h.Log ?? (s => SRT.Core.Log.Info(s));
        foreach (var line in TakeNote(p)) log("Moving to the new folder: " + line);
        if (exe == null || !Installer.SameDir(Path.GetDirectoryName(Path.GetFullPath(exe))!, p.NewDir)) return new(false, true, true, true, true, true);
        var legacyKey = HasLegacyKey(h.Root);
        // Any program can make a folder with the older name in ProgramData: one that isn't the app's is no older copy to move from
        bool OldProgramData() => Directory.Exists(p.OldProgramData) && !(h.UnsafeProgramData ?? OldProgramDataUnsafe)(p.OldProgramData);
        if (!legacyKey && !Directory.Exists(p.OldDir) && !OldProgramData()) return new(false, true, true, true, true, true);
        // First, not after Settle: an older exe without step 1 opened meanwhile would start without the settings
        if (Directory.Exists(p.OldDir))
            SwapOldExe(p, exe, h.VersionOf ?? ExeVersion, h.Self ?? Installer.OpenSelf, h.Unsafe ?? Unsafe, log);
        // The older entry goes only once this copy's own is written: never none at all
        var key = !legacyKey || (entryWritten && DropLegacyKey(p, h.Root, log));
        var task = await MoveTask(p, h, log);
        var links = MoveLinks(LegacyExe(p), exe, h.LinkFolders ?? LinkFolders(), log);
        // Elevated with another account: the signed-in user's shortcuts weren't seen, so the older exe stays to open this copy
        var sameUser = (h.SameUser ?? SignedInUserIsMe)();
        if (!sameUser && Directory.Exists(p.OldDir))
            log("Admin rights came from another Windows account than the one signed in, so that user's shortcuts couldn't be changed. The older folder stays, and its app opens this one.");
        var pd = RemoveOldProgramData(p, h, log);
        await System.Threading.Tasks.Task.Delay(h.Settle ?? Settle);
        var old = key && task && links && sameUser && await RemoveOldDir(p, h.Unsafe ?? Unsafe, h.FileWait ?? TimeSpan.FromSeconds(15), log);
        // Everything else points to the new exe and only the older SRT_Dados keeps the folder: the window may ask about it (AskOldData)
        var onlyData = key && task && links && sameUser && !old && HasData(p.OldDir) && !Paths.IsLink(p.OldDir) && !(h.Unsafe ?? Unsafe)(p.OldDir);
        return new(true, key, task, links, pd, old, onlyData);
    }

    static bool HasLegacyKey(RegistryKey root)
    {
        try
        {
            using var hk = root == null ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64) : null;
            using var k = (root ?? hk).OpenSubKey(Installer.LegacyUninstallKey);
            return k != null;
        }
        catch { return false; }
    }

    /// <summary>The Installed apps entry older copies wrote goes, only when it is the app's (its folder is the older or the new one).
    /// True = no such entry is left.</summary>
    public static bool DropLegacyKey(Places p, RegistryKey root, Action<string> log)
    {
        try
        {
            using var hk = root == null ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64) : null;
            var r = root ?? hk;
            string where;
            using (var k = r.OpenSubKey(Installer.LegacyUninstallKey))
            {
                if (k == null) return true;
                where = k.GetValue("InstallLocation") as string;
            }
            if (where == null || !(Installer.SameDir(where, p.OldDir) || Installer.SameDir(where, p.NewDir)))
            {
                log("The older Installed apps entry is for another folder, so it stays.");
                return true;
            }
            r.DeleteSubKeyTree(Installer.LegacyUninstallKey, false);
            log("Removed the older entry in Windows Settings > Installed apps.");
            return true;
        }
        catch (Exception ex) { log("The older entry in Windows Settings > Installed apps couldn't be removed: " + ex.Message); return false; }
    }

    /// <summary>
    /// The sign-in task older copies made (<see cref="Autostart.LegacyTaskName"/>), when it starts the older or the new exe: made
    /// again as <see cref="Autostart.TaskName"/> for the same Windows user and the new exe, checked, and only then deleted. A task
    /// turned off in Task Scheduler is only deleted (it never started the app). A task of that name that starts another program
    /// isn't the app's and stays. True = nothing is left to move.
    /// </summary>
    public static async Task<bool> MoveTask(Places p, Hooks h, Action<string> log)
    {
        var run = h.Schtasks ?? Autostart.Schtasks;
        var q = await run($"/Query /TN \"{Autostart.LegacyTaskName}\" /XML", 10000);
        if (q.Code == 1) return true;   // there is none
        if (q.Code != 0) { log("Windows couldn't be asked about the older Start with Windows task."); return false; }
        var cmd = Autostart.CommandIn(q.Output);
        var newExe = NewExe(p);
        if (!(Shortcuts.SameFile(cmd, LegacyExe(p)) || Shortcuts.SameFile(cmd, newExe)))
        {
            log("The task \"" + Autostart.LegacyTaskName + "\" starts another program, so it stays.");
            return true;
        }
        if (!Autostart.MadeByAdmin(q.Output))
        {
            log("The task \"" + Autostart.LegacyTaskName + "\" wasn't made with admin rights, so it isn't the app's and stays.");
            return true;
        }
        if (!Regex.IsMatch(q.Output ?? "", @"<Enabled>\s*false\s*</Enabled>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var sid = SidIn(q.Output) ?? h.CurrentSid ?? CurrentSid();
            if (sid == null) { log("The older Start with Windows task names no Windows user that could be read, so it stays."); return false; }
            if (await (h.MakeTask ?? Autostart.Make)(newExe, sid) is string why) { log("The Start with Windows task couldn't be made for the new folder: " + why); return false; }
            var check = await run($"/Query /TN \"{Autostart.TaskName}\" /XML", 10000);
            if (check.Code != 0 || !Shortcuts.SameFile(Autostart.CommandIn(check.Output), newExe))
            {
                log("The Start with Windows task was made but Windows doesn't show it starting the new folder's app, so the older one stays.");
                return false;
            }
            log("Start with Windows now starts " + newExe + ".");
        }
        var del = await run($"/Delete /TN \"{Autostart.LegacyTaskName}\" /F", 10000);
        if (del.Code != 0) { log("The older Start with Windows task couldn't be deleted."); return false; }
        log("Removed the older Start with Windows task.");
        return true;
    }

    /// <summary>The Windows user a task XML names, as a SID: the SID itself, or a PC\name Windows can turn into one. Null otherwise.</summary>
    public static string SidIn(string xml)
    {
        foreach (Match m in Regex.Matches(xml ?? "", @"<UserId>\s*([^<]*?)\s*</UserId>"))
        {
            var u = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            // The same SIDs Start with Windows takes (work or school accounts too)
            if (LogonStart.AcceptedSid(u)) return u;
            try { return new NTAccount(u).Translate(typeof(SecurityIdentifier)).Value; } catch { }
        }
        return null;
    }

    static string CurrentSid()
    {
        try { using var me = WindowsIdentity.GetCurrent(); return me.User?.Value; } catch { return null; }
    }

    /// <summary>Where the app's links may be: the Start menu (everyone's and yours), the desktops and the taskbar's pinned items.</summary>
    public static IReadOnlyList<string> LinkFolders() =>
    [
        .. StartMenuFolders(),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar"),
    ];

    /// <summary>The Start menu's Programs folders (everyone's and yours): their subfolders hold links too (Startup, a folder made by hand).</summary>
    public static IReadOnlyList<string> StartMenuFolders() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
    ];

    /// <summary>Every link in those folders that opens the older exe opens the new one (same name, same place), with the same
    /// arguments (--tray) and window state. In <paramref name="withSubfolders"/> (the Start menu by default) the subfolders are
    /// searched too: a link left there would open nothing once the older folder goes. A link to anything else isn't touched.
    /// True = none is left pointing to the older exe.</summary>
    public static bool MoveLinks(string oldExe, string newExe, IEnumerable<string> folders, Action<string> log, IEnumerable<string> withSubfolders = null)
    {
        int moved = 0, failed = 0;
        var deep = (withSubfolders ?? StartMenuFolders()).Where(d => !string.IsNullOrEmpty(d)).ToList();
        foreach (var dir in folders.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)))
        {
            List<string> links;
            try { links = LinksIn(dir, deep.Any(d => Installer.SameDir(d, dir)) ? 8 : 0); } catch { continue; }
            foreach (var link in links)
            {
                try
                {
                    if (Paths.IsLink(link) || !Shortcuts.SameFile(Shortcuts.Target(link), oldExe)) continue;
                    var (args, show) = Shortcuts.Extras(link);
                    Shortcuts.Make(link, newExe, args, show);
                    moved++;
                }
                catch { failed++; }
            }
        }
        if (moved > 0) log($"{Fmt.CountEn(moved, "shortcut")} now open {newExe}.");
        if (failed > 0) log($"{Fmt.CountEn(failed, "shortcut")} to the older folder couldn't be changed; the older folder stays until they are.");
        return failed == 0;
    }

    /// <summary>The .lnk files in <paramref name="dir"/> and, <paramref name="depth"/> levels down, in its subfolders. A subfolder that
    /// is a link (junction) isn't followed; one that can't be listed is passed over.</summary>
    static List<string> LinksIn(string dir, int depth)
    {
        var list = new List<string>(Directory.GetFiles(dir, "*.lnk"));
        if (depth <= 0) return list;
        foreach (var sub in Directory.GetDirectories(dir))
        {
            if (Paths.IsLink(sub)) continue;
            try { list.AddRange(LinksIn(sub, depth - 1)); } catch { }
        }
        return list;
    }

    /// <summary>The older ProgramData folder goes (its ADB copy is made again from the same source, the rest is unpacked again).
    /// Only when it is admin-only; what is in use goes on a later start. True = it is gone.</summary>
    static bool RemoveOldProgramData(Places p, Hooks h, Action<string> log)
    {
        if (!Directory.Exists(p.OldProgramData)) return true;
        // The folder is checked before anything in it is touched: anyone can make this name in ProgramData
        if ((h.UnsafeProgramData ?? OldProgramDataUnsafe)(p.OldProgramData))
        {
            log($"{p.OldProgramData} can be changed by programs without admin rights, so it stays.");
            return false;
        }
        var adb = Path.Combine(p.OldProgramData, "adb", "adb.exe");
        if (File.Exists(adb))
        {
            try { (h.StopAdb ?? StopAdb)(adb); } catch { }
        }
        // 1.1.2: right after an update the older copy may still be closing from its unpacked folder and load a DLL late (PenImc,
        // D3DCompiler): each unpacked folder goes whole or not at all, and with one in use the rest waits for a later start
        if (OldUnpackedInUse(p.OldProgramData))
        {
            log($"{p.OldProgramData} is still in use by an older copy; it goes on a later start.");
            return false;
        }
        var left = new Uninstall.Leftovers();
        if (!Uninstall.RemoveTree(p.OldProgramData, left))
        {
            log($"{p.OldProgramData} can be changed by programs without admin rights, so it stays.");
            return false;
        }
        if (Directory.Exists(p.OldProgramData))
        {
            log($"{p.OldProgramData} is still in use ({Fmt.CountEn(left.Count, "item")}); it goes on a later start.");
            return false;
        }
        log($"Removed {p.OldProgramData}.");
        return true;
    }

    /// <summary>
    /// The older ProgramData's unpacked folders (net\&lt;app&gt;\&lt;id&gt;), each deleted whole or not at all with
    /// <see cref="SRT.Program.DeleteTreeIfFree"/>. True when any is still in use: nothing of that one was deleted. Links are left to
    /// <see cref="Uninstall.RemoveTree"/>, which removes only the link.
    /// </summary>
    public static bool OldUnpackedInUse(string oldProgramData)
    {
        var net = Path.Combine(oldProgramData, "net");
        if (!Directory.Exists(net) || Paths.IsLink(net)) return false;
        var busy = false;
        foreach (var app in Directory.GetDirectories(net))
        {
            if (Paths.IsLink(app)) continue;
            foreach (var v in Directory.GetDirectories(app)) if (!Paths.IsLink(v) && !SRT.Program.DeleteTreeIfFree(v)) busy = true;
        }
        return busy;
    }

    /// <summary>The older ProgramData can't be trusted: a link, or (as admin) not admin-only. Then nothing in it is stopped or removed.</summary>
    public static bool OldProgramDataUnsafe(string dir) => Paths.IsLink(dir) || (Adb.Elevated && !Adb.AdminOnly(dir));

    /// <summary>
    /// The adb server started from the older folder holds it: each adb process that runs from that very file is ended by its process
    /// id. Nothing in the older folder is ever run (asking it to stop would start that adb.exe as admin, with the DLLs next to it),
    /// and an adb from any other folder, the one this copy started included, is left alone.
    /// </summary>
    static void StopAdb(string adb)
    {
        var adminOnly = Adb.AdminOnly(Path.GetDirectoryName(adb)!);
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("adb"))
            using (p)
                try
                {
                    if (!StopsOldAdb(Adb.Elevated, adminOnly, p.MainModule?.FileName, adb)) continue;
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch { }
    }

    /// <summary>An adb process running from <paramref name="runsFrom"/> is ended: only as admin, only when the older adb folder is
    /// admin-only, and only when it is the older <paramref name="adb"/> itself.</summary>
    public static bool StopsOldAdb(bool elevated, bool adminOnlyDir, string runsFrom, string adb) =>
        elevated && adminOnlyDir && Shortcuts.SameFile(runsFrom, adb);

    /// <summary>One of the running adb processes (<paramref name="running"/>, their exe paths) is <paramref name="adb"/>.</summary>
    public static bool AdbRunsFrom(string adb, IEnumerable<string> running) => running.Any(r => Shortcuts.SameFile(r, adb));

    /// <summary>
    /// The older install folder: only the files an older copy leaves there (<see cref="OldFiles"/>, the exe waited for while the
    /// older process still closes), then the folder when it is empty. Left alone when it is a link, can be changed by programs
    /// without admin rights, or still has an SRT_Dados. True = it is gone.
    /// </summary>
    public static async Task<bool> RemoveOldDir(Places p, Func<string, bool> unsafeDir, TimeSpan wait, Action<string> log)
    {
        if (!Directory.Exists(p.OldDir)) return true;
        if (unsafeDir(p.OldDir)) { log($"{p.OldDir} can be changed by programs without admin rights, so it stays."); return false; }
        if (HasData(p.OldDir)) { log($"{p.OldDir} still has an SRT_Dados folder, so it stays."); return false; }
        var until = DateTime.UtcNow + wait;
        foreach (var name in OldFiles)
        {
            var f = Path.Combine(p.OldDir, name);
            while (File.Exists(f) && !Paths.IsLink(f))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
                catch when (DateTime.UtcNow < until) { await System.Threading.Tasks.Task.Delay(500); }
                catch { log($"{f} is still in use; the older folder goes on a later start."); return false; }
            }
        }
        try { Directory.Delete(p.OldDir); }
        catch { log($"{p.OldDir} has other files in it, so it stays."); return false; }
        log($"Removed {p.OldDir}.");
        return true;
    }

    static void TryDelete(string f)
    {
        try { if (File.Exists(f)) File.Delete(f); } catch { }
    }
}
