using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SRT.Core;

/// <summary>
/// Settings > Remove everything and quit, and Windows Settings > Installed apps > Uninstall (<see cref="Arg"/>): what the app put in
/// Windows goes, then the app's files. Keep = SRT_Dados stays (install again and it is all back); everything = SRT_Dados too.
/// What this copy still uses (its exe, its unpacked files) goes a few seconds after it closes: a small PowerShell step waits for the
/// app to end and deletes exactly those paths, never a folder with what's in it. A restart is only the last resort.
/// </summary>
public static class Uninstall
{
    /// <summary>%ProgramData%\Pickroute: the ADB copy, the unpacked files of each version, the Install copy, the task's XML.</summary>
    public static string Root => AppIds.ProgramDataDir;

    /// <summary>What couldn't go yet because this copy still uses it: files, then folders (the deepest first).</summary>
    public sealed class Leftovers
    {
        public List<string> Files { get; } = new();
        public List<string> Dirs { get; } = new();
        public int Count => Files.Count + Dirs.Count;
    }

    /// <summary>
    /// Deletes a folder of the app and everything in it without ever going through a link: a junction or link inside is removed, not
    /// what it points to. What is in use is added to <paramref name="left"/> and the rest still goes. As admin, a folder other programs
    /// can change is left alone (false): it isn't the app's to delete. A folder that isn't there is fine (true).
    /// </summary>
    /// <param name="programData">%ProgramData%\Pickroute, which the app makes admin-only itself (<see cref="Adb.AdminOnly"/>). The app's
    /// folder and SRT_Dados take Program Files' permissions instead, checked as at the start (<see cref="Adb.UsersCanWrite"/>).</param>
    public static bool RemoveTree(string root, Leftovers left, bool programData = true)
    {
        if (!Directory.Exists(root)) return true;
        if (Paths.IsLink(root) || (Adb.Elevated && (programData ? !Adb.AdminOnly(root) : Adb.UsersCanWrite(root)))) return false;
        Empty(root, left, 0, programData ? UnpackedInUse(root, left) : null);
        return true;
    }

    /// <summary>
    /// The unpacked folders of each version (net\app\version) go whole or not at all, as at the start (<see cref="Program.DeleteTreeIfFree"/>):
    /// file by file, the DLLs this copy (or a copy closing after an update) hadn't loaded yet were deleted while it was open, and on closing
    /// WPF looked for one and the app crashed with DllNotFoundException. A folder in use goes to Left whole, for the step after the app closes.
    /// </summary>
    public static HashSet<string> UnpackedInUse(string root, Leftovers left)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var net = Path.Combine(root, "net");
        try
        {
            if (!Directory.Exists(net) || Paths.IsLink(net)) return keep;
            foreach (var app in Directory.GetDirectories(net))
            {
                if (Paths.IsLink(app)) continue;
                foreach (var v in Directory.GetDirectories(app))
                {
                    if (Paths.IsLink(v) || Program.DeleteTreeIfFree(v)) continue;
                    keep.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(v)));
                    LeaveWhole(v, left, 0);
                }
            }
        }
        catch { }
        return keep;
    }

    static void LeaveWhole(string dir, Leftovers left, int depth)
    {
        if (depth >= 32) return;
        try
        {
            left.Files.AddRange(Directory.GetFiles(dir));
            foreach (var d in Directory.GetDirectories(dir)) if (!Paths.IsLink(d)) LeaveWhole(d, left, depth + 1);
        }
        catch { }
        left.Dirs.Add(dir);   // after what is inside it (the deepest first)
    }

    static void Empty(string dir, Leftovers left, int depth, HashSet<string> keep = null)
    {
        if (depth > 0 && Paths.IsLink(dir)) { Gone(() => Directory.Delete(dir), dir, left.Dirs); return; }   // only the link itself
        if (keep != null && keep.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)))) return;   // left whole (UnpackedInUse)
        if (depth < 32)
        {
            string[] files = [], dirs = [];
            try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); } catch { }
            foreach (var f in files)
                Gone(() => { if (!Paths.IsLink(f)) File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }, f, left.Files);
            foreach (var d in dirs) Empty(d, left, depth + 1, keep);
        }
        Gone(() => Directory.Delete(dir), dir, left.Dirs);   // after what is inside it
    }

    static void Gone(Action delete, string path, List<string> left)
    {
        try { delete(); } catch { left.Add(path); }
    }

    /// <summary>ProgramDataRefused / DataRefused: left alone, programs without admin rights can change it.</summary>
    public sealed record Files(bool ProgramDataRefused, bool DataRefused, bool AppRefused, Leftovers Left);

    /// <summary>
    /// The app's files: %ProgramData%\Pickroute, SRT_Dados when <paramref name="everything"/>, the app's exe with what an update leaves
    /// next to it (<see cref="UpdateLeftovers"/>), and the install folder when it is empty then (with Keep, SRT_Dados is still in it).
    /// <paramref name="oldDir"/>: the older install folder (C:\Program Files\CS2 IP Changer) of an installed copy whose move hadn't
    /// finished; its files go the same way (<see cref="RemoveOldInstall"/>). What is in use goes to Left.
    /// </summary>
    public static Files RemoveFiles(bool everything, string exe, string dataDir, string root = null, string installDir = null, string oldDir = null)
    {
        var left = new Leftovers();
        var pdOk = RemoveTree(root ?? Root, left);
        // The same folder of an older copy, left when it hadn't moved yet (nothing in it is kept; refused like the other if others can change it)
        if (root == null) pdOk &= RemoveTree(AppIds.LegacyProgramDataDir, left);
        var dataOk = !everything || RemoveTree(dataDir, left, programData: false);
        var appOk = true;
        if (exe != null && File.Exists(exe))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(exe))!;
            // The app only runs from a folder others can't change (Program.Main); checked again, as for the other folders
            if (Paths.IsLink(exe) || Paths.IsLink(dir) || (Adb.Elevated && Adb.UsersCanWrite(dir))) appOk = false;
            else
            {
                // An update's leftovers first: the .old before the exe, as Windows was asked to put it back at the exe's name at the
                // next start of the PC when that name is free (Updater.Swap)
                foreach (var f in UpdateLeftovers(exe)) DeleteFile(f, left);
                Gone(() => File.Delete(exe), exe, left.Files);
                // The install folder goes once it is empty: with Keep, SRT_Dados stays in it, so it stays too
                if ((installDir != null ? Installer.SameDir(dir, installDir) : Installer.IsInstallDir(dir)) && !(Directory.Exists(dataDir) && Installer.SameDir(Path.GetDirectoryName(Path.GetFullPath(dataDir))!, dir)))
                    Gone(() => Directory.Delete(dir), dir, left.Dirs);
            }
            if (oldDir != null && !Installer.SameDir(oldDir, dir) && !RemoveOldInstall(oldDir, everything, left)) appOk = false;
        }
        return new Files(!pdOk, !dataOk, !appOk, left);
    }

    /// <summary>What an update leaves next to <paramref name="exe"/> until the next start cleans it (Updater.CleanupOld): the exe it
    /// replaced (.old), the download (cut short: .part) and a copy cut short (.tmp). The .old comes first.</summary>
    public static string[] UpdateLeftovers(string exe)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(exe))!;
        var newExe = Path.Combine(dir, AppIds.NewExeName);
        return [exe + AppIds.OldSuffix, newExe, newExe + ".part", exe + ".tmp"];
    }

    /// <summary>
    /// The older install folder an installed copy moved from, when the move left it (the app closed within Relocate.Settle, admin
    /// rights from another account, a shortcut that couldn't be changed): its exe would otherwise copy itself back into the install
    /// folder the next time something opens it. Only the files an older copy leaves there (<see cref="Relocate.OldFiles"/>) and, with
    /// <paramref name="everything"/>, its SRT_Dados; then the folder when it is empty. A link, or a folder programs without admin
    /// rights can change, is left alone (false). A folder that isn't there is fine (true).
    /// </summary>
    public static bool RemoveOldInstall(string oldDir, bool everything, Leftovers left)
    {
        if (!Directory.Exists(oldDir)) return true;
        if (Paths.IsLink(oldDir) || (Adb.Elevated && Adb.UsersCanWrite(oldDir))) return false;
        foreach (var name in Relocate.OldFiles) DeleteFile(Path.Combine(oldDir, name), left);
        var data = Path.Combine(oldDir, AppIds.DataFolder);
        if (everything && !RemoveTree(data, left, programData: false)) return false;
        // Only when nothing else is in it (or only what goes once the app closes): a file someone put there keeps the folder
        string[] inside = [];
        try { inside = Directory.GetFileSystemEntries(oldDir); } catch { }
        if (inside.All(e => left.Files.Contains(e, StringComparer.OrdinalIgnoreCase)))
            Gone(() => Directory.Delete(oldDir), oldDir, left.Dirs);
        return true;
    }

    /// <summary>A file of the app's, never through a link (a link there is left as it is); in use goes to Left.</summary>
    static void DeleteFile(string f, Leftovers left)
    {
        if (!File.Exists(f) || Paths.IsLink(f)) return;
        Gone(() => { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }, f, left.Files);
    }

    /// <summary>
    /// What Remove did. Network, Task, Registry: what couldn't be undone (null = done). Helper: the step after the app closes started.
    /// GameState: the CS2 Game State Integration cfg that couldn't be deleted (null = gone, or never there).
    /// </summary>
    public sealed record Outcome(string Network, string Task, string Registry, Files Files, bool Helper, bool Everything, string GameState = null, string LaunchOptions = null);

    /// <summary>
    /// The -condebug -conclearlog the app added to CS2's launch options go too, from each account it wrote, and only the ones it added
    /// (Core/Steam/LaunchOptions.cs RemoveAll). Null when that is done or there was nothing; else what stayed and why. With Steam open
    /// nothing is touched: Steam would write its own copy back when it exits.
    /// </summary>
    public static string RemoveLaunchOptions(string userData, string backupDir, Func<bool> steamOpen)
    {
        try
        {
            if (userData == null || backupDir == null || !Directory.Exists(backupDir)) return null;
            if (steamOpen()) return LaunchOptionsSteamOpen;
            var left = Cs2LaunchOptions.RemoveAll(userData, backupDir, steamOpen).Where(r => !r.Changed && !r.Already).ToList();
            return left.Count == 0 ? null : string.Join("; ", left.Select(r => r.Id32 + ": " + r.Why));
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>What Remove says when Steam was open, so the launch options it added stayed (in English: the Log and the result line).</summary>
    public const string LaunchOptionsSteamOpen = "Steam was open, so -condebug -conclearlog stayed in CS2's launch options (Steam > CS2 > Properties > Launch options)";

    /// <summary>
    /// The cfg the app put in CS2's cfg folder (Core/Steam/Cs2GameState.cs) goes with either choice, and with --restore: it isn't the
    /// app's own file. From every folder game-state.json names and from the CS2 found now (<paramref name="cs2Saved"/>: Settings.Cs2Path).
    /// </summary>
    public static string RemoveGameState(string cs2Saved)
    {
        try { return Cs2GameState.RemoveAll(Paths.File(Cs2GameState.FileName), Steam.FindCs2(cs2Saved)); }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>
    /// Everything Remove does, in order: the rules and routes (<paramref name="restoreNetwork"/>, the caller's Guard), the Start with
    /// Windows task, the phone tool, the Installed apps entry, the files (the older install folder's too), and the step that deletes
    /// what is in use once the app closes.
    /// </summary>
    public static async Task<Outcome> Run(bool everything, Func<Task<string>> restoreNetwork, string cs2Saved = null)
    {
        string network;
        try { network = await restoreNetwork(); } catch (Exception ex) { network = ex.Message; }
        var task = await Autostart.TurnOff();
        var exe = Environment.ProcessPath;
        var installed = Installer.IsInstalled(exe);
        return await System.Threading.Tasks.Task.Run(() =>
        {
            // The launch options it added to CS2 go in both choices, before SRT_Dados (its backups say which accounts it wrote, and
            // what they had before)
            var launch = RemoveLaunchOptions(Steam.InstallDir() is string sd ? Path.Combine(sd, "userdata") : null, Paths.File("launch-options"), () => !Steam.Closed);
            Adb.StopServer();
            // The Network test's runs go in both choices (and when the network stays): they say which connection was used when
            NetworkHistory.Forget(Paths.File(NetworkHistory.FileName));
            // CS2's Game State Integration cfg goes in both choices, before SRT_Dados (game-state.json says where it was written)
            var gameState = RemoveGameState(cs2Saved);
            // The network wasn't fully restored: the app, its Installed apps entry and SRT_Dados stay, so it can be opened (which takes
            // its rules off at the start) or --restore run, and --restore still finds the servers and owned.json
            if (KeepsApp(network)) return new Outcome(network, task, null, new Files(false, false, false, new Leftovers()), true, everything, gameState, launch);
            // A copy elsewhere leaves the installed copy's entry alone; the installed one takes its entry and the older copies' one
            var registry = installed ? new[] { Installer.Unregister(), Installer.Unregister(key: Installer.LegacyUninstallKey) }.FirstOrDefault(r => r != null) : null;
            // The Start menu and desktop links that open it, and the ones that opened the older installed exe
            if (installed) { Shortcuts.RemoveAll(exe); Shortcuts.RemoveAll(Relocate.LegacyExe(Relocate.Real)); }
            // A later version's pickroute:// links (Core/NewerLeftovers.cs): gone with the app, when they open it
            if (NewerLeftovers.RemoveLinks(exe) is string links) Log.Warn("pickroute:// links: couldn't remove them: " + links);
            if (everything) Paths.ReadOnly = true;   // nothing writes to SRT_Dados again on the way out (log, settings, crash marker)
            // The installed copy also takes the older install folder a move left behind (its exe would install the app again)
            var files = RemoveFiles(everything, exe, Paths.Data, oldDir: installed ? Relocate.Real.OldDir : null);
            return new Outcome(network, task, registry, files, AfterExit(files.Left), everything, gameState, launch);
        });
    }

    /// <summary>With the network not fully restored (<paramref name="network"/> says what stayed), Remove leaves the app and its files.</summary>
    public static bool KeepsApp(string network) => network != null;

    /// <summary>The line in the log (it only reaches the file with Keep: with everything, SRT_Dados is gone).</summary>
    public static string LogLine(Outcome o) =>
        "Remove (" + (o.Everything ? "everything" : "kept SRT_Dados") + "): " + (o.Network == null ? "rules and routes gone" : "couldn't remove " + o.Network)
        + "; task " + (o.Task ?? "gone") + (o.Registry == null ? "" : "; Installed apps entry stayed: " + o.Registry)
        + (o.GameState == null ? "" : "; CS2's " + Cs2GameState.CfgName + " stayed: " + o.GameState)
        + (o.LaunchOptions == null ? "" : "; CS2's launch options: " + o.LaunchOptions)
        + (o.Files.ProgramDataRefused ? $"; {Root} left alone (others can change it)" : "")
        + (KeepsApp(o.Network) ? "; the app and its files stayed to try again"
            : o.Files.Left.Count == 0 ? "; files gone" : $"; in use: {Fmt.CountEn(o.Files.Left.Count, "path")}, deleted " + (o.Helper ? "after the app closes" : "at the next restart")) + ".";

    // ------------------------------------------------------------ After the app closes

    /// <summary>
    /// Starts the step that deletes <paramref name="left"/> once this process has ended. False when it couldn't start (or a path can't be
    /// given to it): then Windows deletes them at the next restart instead.
    /// </summary>
    public static bool AfterExit(Leftovers left)
    {
        if (left.Count == 0) return true;
        var script = Script(Environment.ProcessId, left);
        if (script != null)
        {
            try
            {
                var sys = Environment.SystemDirectory;
                var psi = new ProcessStartInfo(Path.Combine(sys, "WindowsPowerShell", "v1.0", "powershell.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = sys,   // not one of the folders it deletes (a process holds its working folder)
                };
                foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) psi.ArgumentList.Add(a);
                Proc.SafePowerShell(psi);
                using var p = Process.Start(psi);
                if (p != null) return true;
            }
            catch { }
        }
        AtRestart(left);
        return false;
    }

    /// <summary>
    /// The PowerShell step: waits for the app (its process id) to end, deletes each file (tried for about 20 s: an antivirus can hold a
    /// file for a moment), then each folder only if it is empty. Never Remove-Item, never a folder with what's in it. What is still
    /// there goes at the next restart, written the way MoveFileEx writes it. Null when a path isn't a plain full path.
    /// </summary>
    public static string Script(int pid, Leftovers left)
    {
        // PowerShell also ends a '...' string at the curly quotes, so a path with one isn't given to it (it goes at the restart)
        if (left.Files.Concat(left.Dirs).Any(p => !Path.IsPathFullyQualified(p) || p.Any(char.IsControl) || p.StartsWith(@"\\", StringComparison.Ordinal)
            || p.IndexOfAny(['‘', '’', '‚', '‛']) >= 0)) return null;
        static string List(IEnumerable<string> paths) => "@(" + string.Join(",", paths.Select(p => "'" + p.Replace("'", "''") + "'")) + ")";
        // Only .NET and the language itself, never a command PowerShell would load a module for: it runs as admin, and a module of the
        // same name in your Documents would be found first (Proc.SafePowerShell also leaves only Windows' own modules to it)
        return "$ErrorActionPreference='SilentlyContinue'; " +
            $"try {{ [void][Diagnostics.Process]::GetProcessById({pid}).WaitForExit(600000) }} catch {{ }}; " +
            $"$f={List(left.Files)}; $d={List(left.Dirs)}; " +
            "for($i=0; $i -lt 40; $i++){ foreach($p in $f){ if([IO.File]::Exists($p)){ [IO.File]::Delete($p) } }; " +
            "if(-not @($f).Where({ [IO.File]::Exists($_) })){ break }; [Threading.Thread]::Sleep(500) }; " +
            "foreach($p in $d){ [IO.Directory]::Delete($p, $false) }; " +
            "$left=@(@($f).Where({ [IO.File]::Exists($_) })) + @(@($d).Where({ [IO.Directory]::Exists($_) })); " +
            "if($left.Count -gt 0){ $k=[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\\CurrentControlSet\\Control\\Session Manager', $true); " +
            "$v=@(@($k.GetValue('PendingFileRenameOperations')).Where({ $_ -ne $null })); " +
            "foreach($p in $left){ $v += ('\\??\\' + $p); $v += '' }; " +
            "$k.SetValue('PendingFileRenameOperations', [string[]]$v, [Microsoft.Win32.RegistryValueKind]::MultiString); $k.Close() }";
    }

    /// <summary>The last resort: Windows deletes them at the next restart (files first, then the folders, deepest first).</summary>
    public static int AtRestart(Leftovers left, Func<string, bool> atReboot = null)
    {
        atReboot ??= path => MoveFileExW(path, null, DelayUntilReboot);
        return left.Files.Concat(left.Dirs).Count(atReboot);
    }

    // ------------------------------------------------------------ What the question and the result say

    public static string Title => Loc.T("Remove Pickroute?");

    /// <summary>What goes either way, above the two choices.</summary>
    public static string Text() =>
        Loc.F("Removes the Firewall rules and routes the app made (region blocks too), the Start with Windows task, the app's files in {0} and the app itself, and stops the phone tool. Steam and CS2 keep their own files.", Root);

    /// <summary>The two choices: Keep (first, picked at the start) and Everything.</summary>
    public static string[] Choices(string dataDir, bool installed) =>
    [
        Loc.T("Keep my settings and accounts") + "\n" + (installed
            ? Loc.F("{0} stays, so installing the app again brings everything back.", dataDir)
            : Loc.F("{0} stays, next to where the app was.", dataDir)),
        Loc.T("Delete everything") + "\n" + Loc.T("Your settings folder goes too: settings, servers, accounts list, saved Steam sign-ins, config backups and logs."),
    ];

    /// <summary>The window after Remove. Problem = something was left that needs you.</summary>
    public static (string Title, string Text, bool Problem) Result(Outcome o, string dataDir)
    {
        var (network, task, files, everything, helper) = (o.Network, o.Task, o.Files, o.Everything, o.Helper);
        var problem = network != null || task != null || o.Registry != null || files.ProgramDataRefused || files.DataRefused || files.AppRefused;
        var lines = new List<string>
        {
            network == null ? (task == null ? Loc.T("The Firewall rules, the routes and the Start with Windows task are gone.") : Loc.T("The Firewall rules and routes are gone.")) : Loc.F("Couldn't remove: {0}.", network) + " " + Loc.F("Restart the PC to clear routes. Rules can be removed in Windows Firewall > Outbound Rules (names start with {0}).", AppIds.RulePrefix),
        };
        if (task != null) lines.Add(task);
        if (o.Registry != null) lines.Add(Loc.F("The entry in Windows Settings > Installed apps couldn't be removed: {0}", o.Registry));
        // not a problem for the rest of the removal: what stayed in CS2, and where to take it out by hand
        if (o.LaunchOptions != null) lines.Add(Loc.T(o.LaunchOptions == LaunchOptionsSteamOpen
            ? "Steam was open, so the -condebug -conclearlog the app added stayed in CS2's launch options. Remove them in Steam > CS2 > Properties > Launch options."
            : "The -condebug -conclearlog the app added stayed in CS2's launch options for some accounts. Remove them in Steam > CS2 > Properties > Launch options."));
        if (files.ProgramDataRefused) lines.Add(Loc.F("{0} was left alone: programs without admin rights can change it.", Root));
        if (files.DataRefused || files.AppRefused) lines.Add(Loc.T("The app's folder was left alone: programs without admin rights can change it."));
        if (files.Left.Count > 0)
            lines.Add(helper ? Loc.T("The last files go a few seconds after the app closes. If Windows still holds one, it goes at the next restart.")
                : Loc.T("Some files are in use by this copy: Windows deletes them at the next restart."));
        if (KeepsApp(network)) lines.Add(Loc.F("The app and its files stayed, so you can try again: open the app and Remove again, or run {0} {1}.", AppIds.ExeName, AppIds.Args.Restore));
        else if (!everything) lines.Add(Loc.F("Kept: {0}. Delete that folder if you won't install the app again.", dataDir));
        return (problem ? Loc.T("Not everything was removed") : Loc.T("Pickroute was removed"), string.Join("\n\n", lines), problem);
    }

    const uint DelayUntilReboot = 4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileExW(string from, string to, uint flags);
}
