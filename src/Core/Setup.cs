using Microsoft.Win32;

namespace SRT.Core;

/// <summary>The three ready mixes of pages the install offers. Ticks changed by hand after that are your own mix.</summary>
public enum SetupProfile { Network, Player, Everything }

/// <summary>
/// The install's steps (Views/SetupWindow.cs): language, what goes in, options, where, then the copy. Only a new install walks
/// through them; an update, or a copy that brings its own SRT_Dados, only confirms (Program.InstallWindow). What the steps pick
/// reaches the installed copy as one line in its SRT_Dados (<see cref="AppIds.Files.Setup"/>, in the admin-only install folder),
/// read once, only while it has no settings file yet, then deleted; so it counts also when the app is opened later from the Start
/// menu. The desktop link and Start with Windows are made by the install itself (it already runs as admin).
/// </summary>
public static class Setup
{
    /// <summary>The pages of each mix. Regions, Network test, Automations, Log and Settings are always there.</summary>
    public static Parts PartsOf(SetupProfile p) => p switch
    {
        SetupProfile.Network => new(true, false, false, false, false, Cleanup: false, Achievements: false, Crosshairs: false, Discord: false),
        SetupProfile.Player => new(true, true, true, false, false, Cleanup: true, Achievements: false),
        _ => new(true, true, true, true, true, Cleanup: true, Achievements: true),
    };

    /// <summary>The mix picked at the start: the phone, Accounts and Configs, what most people use.</summary>
    public const SetupProfile Default = SetupProfile.Player;

    /// <summary>The mix these ticks are, or null when they were changed by hand (your own mix).</summary>
    public static SetupProfile? ProfileOf(Parts p)
    {
        foreach (var x in Enum.GetValues<SetupProfile>()) if (PartsOf(x) == p) return x;
        return null;
    }

    /// <summary>What the steps picked: the language ("auto" follows Windows), the parts, and the answer to the usage stats
    /// (null = not answered: the app asks at its first start, as before).</summary>
    /// <param name="Count">Settings > Updates > Count my daily update check (null: the app decides, as before).</param>
    /// <param name="Check">Settings > Updates > Check for updates (null: on, as the app sets it).</param>
    /// <param name="Auto">Settings > Updates: updates install by themselves, or ask first (null: not picked, so they ask).</param>
    public sealed record Choices(string Language, Parts Parts, bool? Stats, bool? Count = null, bool? Check = null, bool? Auto = null);

    /// <summary>The file's one line: "lang=pt-BR;parts=phone,accounts,configs;stats=off".</summary>
    public static string ToText(Choices c)
    {
        var lang = Loc.Codes.FirstOrDefault(x => string.Equals(x, c.Language, StringComparison.OrdinalIgnoreCase)) ?? "auto";
        var parts = string.Join(",", Enum.GetValues<AppPart>().Where(c.Parts.Has).Select(p => p.ToString().ToLowerInvariant()));
        return "lang=" + lang + ";parts=" + parts + (c.Stats is bool s ? ";stats=" + (s ? "on" : "off") : "")
            + (c.Count is bool k ? ";count=" + (k ? "on" : "off") : "")
            + (c.Check is bool u ? ";check=" + (u ? "on" : "off") : "")
            + (c.Auto is bool a ? ";install=" + (a ? "auto" : "ask") : "");
    }

    /// <summary>
    /// The install writes the line into the new install's SRT_Dados (made now, in the admin-only folder; never through a link). It runs
    /// in the Install copy, which writes nothing in its own folder (Paths.ReadOnly): the link checks are made against the target instead.
    /// </summary>
    public static void Write(string target, Choices c)
    {
        var data = Path.Combine(target, AppIds.DataFolder);
        if (Paths.IsLink(data)) throw new IOException(Loc.F("{0} can be changed by programs without admin rights, so nothing was copied there.", data));
        Directory.CreateDirectory(data);
        var file = Path.Combine(data, AppIds.Files.Setup);
        Paths.LinkFree(file, target);
        File.WriteAllText(file, ToText(c));
    }

    /// <summary>The choices in the file, only while there is no settings file yet (null otherwise, or when it has none). At most 1 KB is read.</summary>
    public static Choices ReadNew(string setupFile, string settingsFile)
    {
        try
        {
            if (File.Exists(settingsFile) || File.Exists(settingsFile + ".prev") || !File.Exists(setupFile) || Paths.IsLink(setupFile)) return null;
            if (new FileInfo(setupFile).Length > 1024) return null;
            return Parse(File.ReadAllText(setupFile));
        }
        catch { return null; }
    }

    /// <summary>The choices in the line, or null (no parts in it). Anything it doesn't know is left out: a language not in the app
    /// follows Windows, an unknown part stays off, a stats value other than on or off is not an answer.</summary>
    public static Choices Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string lang = null;
        Parts? parts = null;
        bool? stats = null, count = null, check = null, auto = null;
        foreach (var pair in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length != 2) continue;
            switch (kv[0].ToLowerInvariant())
            {
                case "lang":
                    lang = Loc.Codes.FirstOrDefault(x => string.Equals(x, kv[1], StringComparison.OrdinalIgnoreCase)) ?? "auto";
                    break;
                case "parts":
                    var p = new Parts(false, false, false, false, false, Cleanup: false, Achievements: false, Crosshairs: false, Discord: false);
                    foreach (var name in kv[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (Enum.TryParse<AppPart>(name, true, out var part) && Enum.IsDefined(part)) p = p.With(part, true);
                    parts = p;
                    break;
                case "count":
                    count = kv[1] == "on" ? true : kv[1] == "off" ? false : null;
                    break;
                case "check":
                    check = kv[1] == "on" ? true : kv[1] == "off" ? false : null;
                    break;
                case "install":
                    auto = kv[1] == "auto" ? true : kv[1] == "ask" ? false : null;
                    break;
                case "stats":
                    stats = kv[1] == "on" ? true : kv[1] == "off" ? false : null;
                    break;
            }
        }
        return parts is Parts got ? new(lang ?? "auto", got, stats, count, check, auto) : null;
    }

    /// <summary>
    /// The installed copy's first start: the choices go into the new settings. Only when there is no settings file yet (a file that
    /// is there, even from another copy, always wins: <see cref="ReadNew"/>). The doors of the first start then don't ask again what shows
    /// (<see cref="Settings.PartsChosen"/>), and What's new waits for the next update.
    /// </summary>
    public static bool ApplyNew(Settings s, Choices c, bool settingsExist, string version)
    {
        if (c == null || settingsExist || s == null) return false;
        s.Language = c.Language == "auto" ? null : c.Language;
        foreach (var part in Enum.GetValues<AppPart>()) s.SetPart(part, c.Parts.Has(part));
        s.PartsChosen = true;
        if (c.Count is bool k) s.CountUpdateCheck = k;
        if (c.Check is bool u) s.CheckUpdates = u;
        if (c.Auto is bool a) s.UpdateInstall = a ? UpdateInstall.Automatic : UpdateInstall.AskFirst;
        s.WhatsNewSeen = version;
        return true;
    }

    // ------------------------------------------------------------ Which install walks through the steps

    /// <summary>
    /// A new install: no copy installed there or in the older folder, and no SRT_Dados to bring (in the install folder, the older one
    /// or next to the exe that was started). Anything else is an update or a move, which only confirms. A copy in the install folder
    /// whose SRT_Dados is empty is what an install that failed half way left (the exe, an empty SRT_Dados, no entry in Installed apps):
    /// nothing was picked or saved there, so the steps are shown as for a new install.
    /// </summary>
    public static bool Needed(string from, string target, string legacy, string existing = null) =>
        existing == null
        && (!File.Exists(Path.Combine(target, AppIds.ExeName)) || EmptyData(target)) && !Keeps(target) && !Relocate.HasData(from)
        && (legacy == null || (!File.Exists(Path.Combine(legacy, AppIds.LegacyExeName)) && !File.Exists(Path.Combine(legacy, AppIds.ExeName)) && !Relocate.HasData(legacy)));

    /// <summary>The folder's SRT_Dados is there with something in it. One that can't be listed counts as kept: nothing is set up over it.</summary>
    public static bool Keeps(string dir)
    {
        if (!Relocate.HasData(dir)) return false;
        try { return Directory.EnumerateFileSystemEntries(Path.Combine(dir, AppIds.DataFolder)).Any(); }
        catch { return true; }
    }

    /// <summary>The folder's SRT_Dados is there and empty.</summary>
    public static bool EmptyData(string dir) => Relocate.HasData(dir) && !Keeps(dir);

    /// <summary>
    /// Remove with Keep takes the exe and the Installed apps entry away and leaves SRT_Dados in its folder, on whichever disk it was:
    /// the first of <paramref name="homes"/> (Program Files folders) that kept one, when it is a place an install may be
    /// (<paramref name="isHome"/>, Installer.IsHome by default) and <paramref name="problem"/> (Installer.TargetProblem by default) has
    /// nothing against it, as in <see cref="Places"/>: a folder others can change is skipped, so the install goes to Program Files
    /// instead of failing there. Null when none did.
    /// </summary>
    public static string Kept(IEnumerable<string> homes, Func<string, bool> isHome = null, Func<string, string> problem = null)
    {
        isHome ??= Installer.IsHome;
        problem ??= Installer.TargetProblem;
        foreach (var dir in homes ?? [])
        {
            try
            {
                if (dir != null && Path.IsPathFullyQualified(dir) && Keeps(dir) && isHome(dir) && problem(dir) == null) return Path.TrimEndingDirectorySeparator(dir);
            }
            catch { }
        }
        return null;
    }

    // ------------------------------------------------------------ Where: Program Files, of this disk or another one

    /// <summary>The folder on a disk: its own Program Files, never another folder (X:\Program Files\Pickroute).</summary>
    public static string HomeOn(string root) => Path.Combine(root, "Program Files", AppIds.InstallFolder);

    /// <summary>
    /// The places the install offers, the system's Program Files first. Another disk only through its own Program Files, and only
    /// when <paramref name="problem"/> (Installer.TargetProblem: the folder or the one it goes in can be changed by programs without
    /// admin rights, or is a link) has nothing against it. There is no field to type a folder: nothing else can be picked.
    /// </summary>
    public static List<string> Places(string system, IEnumerable<string> roots, Func<string, string> problem)
    {
        var list = new List<string> { system };
        foreach (var root in roots ?? [])
        {
            var dir = HomeOn(root);
            if (list.Any(d => Installer.SameDir(d, dir))) continue;
            if (!Directory.Exists(Path.GetDirectoryName(dir))) continue;
            string why;
            try { why = problem(dir); } catch (Exception ex) { why = ex.Message; }
            if (why == null) list.Add(dir);
        }
        return list;
    }

    /// <summary>The local fixed NTFS disks (only NTFS has the permissions that keep a folder admin-only).</summary>
    public static IEnumerable<string> FixedRoots()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            string root = null;
            try { if (d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat == "NTFS") root = d.RootDirectory.FullName; }
            catch { }
            if (root != null) yield return root;
        }
    }

    /// <summary>
    /// The folder an install of the app lives in (Installed apps' entry, which only admins can write), when it is one of the places an
    /// install may be and its exe is there. Without one, the folder that Remove with Keep left SRT_Dados in (<see cref="Kept"/>): the
    /// system's Program Files, then each fixed disk's own (<paramref name="homes"/> in the tests; none with a <paramref name="root"/>
    /// of their own). Null otherwise: then the install goes to Program Files.
    /// </summary>
    public static string Existing(RegistryKey root = null, string key = Installer.UninstallKey, IEnumerable<string> homes = null)
    {
        try
        {
            using var hk = root == null ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64) : null;
            using var k = (root ?? hk).OpenSubKey(key);
            var dir = k?.GetValue("InstallLocation") as string;
            if (dir != null && Path.IsPathFullyQualified(dir) && Installer.IsHome(dir) && File.Exists(Path.Combine(dir, AppIds.ExeName))) return Path.TrimEndingDirectorySeparator(dir);
        }
        catch { }
        try { return Kept(homes ?? (root == null ? FixedRoots().Select(HomeOn).Prepend(Installer.Target) : [])); }
        catch { return null; }
    }

    // ------------------------------------------------------------ What the install puts on the PC, and what takes it away

    /// <summary>Everything an install can put on the PC.</summary>
    public enum Footprint { Exe, Data, StartMenu, Desktop, Task, Registry, ProgramData }

    /// <summary>What this install puts: the exe, the Start menu link, the entry in Installed apps and %ProgramData%\Pickroute always;
    /// SRT_Dados once the app saves; the desktop link and the sign-in task only when picked.</summary>
    public static List<Footprint> Puts(bool desktop, bool startWithWindows)
    {
        var list = new List<Footprint> { Footprint.Exe, Footprint.Data, Footprint.StartMenu, Footprint.Registry, Footprint.ProgramData };
        if (desktop) list.Add(Footprint.Desktop);
        if (startWithWindows) list.Add(Footprint.Task);
        return list;
    }

    /// <summary>What Remove everything takes away (Core/Uninstall.cs): every <see cref="Footprint"/>, so an install leaves nothing.</summary>
    public static readonly Footprint[] Removed =
    [
        Footprint.Exe,          // Uninstall.RemoveFiles, the exe and the install folder once empty
        Footprint.Data,         // SRT_Dados with Remove everything (Keep leaves it on purpose)
        Footprint.StartMenu,    // Shortcuts.RemoveAll
        Footprint.Desktop,      // Shortcuts.RemoveAll
        Footprint.Task,         // Autostart.TurnOff
        Footprint.Registry,     // Installer.Unregister
        Footprint.ProgramData,  // Uninstall.RemoveTree(Root)
    ];
}
