using System.Runtime.InteropServices;

namespace SRT.Core;

/// <summary>The folders Steam Cleanup can empty, and nothing else. Each one Steam makes again by itself.</summary>
public enum CleanupKind { Appcache, Depotcache, Logs, Dumps, WebCache, ShaderCache }

/// <summary>
/// One folder of the closed list as found on this PC: its size and file count (links not followed), and why it can't go
/// (<see cref="Refused"/>, English, null = it can).
/// </summary>
public sealed record CleanupItem(CleanupKind Kind, string Path, long Bytes, int Files, string Refused)
{
    public bool CanGo => Refused == null;
}

/// <summary>What a run did: the folders moved to the Recycle Bin, their size, and the ones left with why (English).</summary>
public sealed record CleanupResult(bool SteamOpen, int Moved, long MovedBytes, IReadOnlyList<(CleanupItem Item, string Why)> Left);

/// <summary>
/// Steam Cleanup: Steam's own caches, logs and crash dumps to the Recycle Bin, never deleted for good. Only a closed list of
/// folders, each one Steam makes again when it needs it:
///   appcache (library and store data, with httpcache and librarycache), depotcache (download manifests), logs, dumps (crash
///   dumps) in Steam's folder; htmlcache in %LOCALAPPDATA%\Steam (Steam's web pages); steamapps\shadercache in each library.
/// Never userdata (saves and settings), config (sign-ins and settings), steamapps' games, workshop, downloading or temp, nor
/// htmlcache under config. A folder whose path goes through a link or junction, or that has one inside, is refused: the app
/// runs as admin and moves only real folders where they were named. Only on a fixed disk (other disks have no Recycle Bin),
/// and only with Steam closed: the check is made again right before each folder moves.
/// </summary>
public static class SteamCleanup
{
    /// <summary>The list in the order the page shows it: the ones ticked from the start first, then those with more to them.</summary>
    public static readonly CleanupKind[] Kinds = [CleanupKind.Appcache, CleanupKind.Logs, CleanupKind.Dumps, CleanupKind.Depotcache, CleanupKind.ShaderCache, CleanupKind.WebCache];

    /// <summary>Ticked from the start: what Steam gets back with nothing to notice (no sign-in, no shader stutter).</summary>
    public static bool OnByDefault(CleanupKind k) => k is CleanupKind.Appcache or CleanupKind.Logs or CleanupKind.Dumps;

    public const string LinkOnPath = "the folder's path goes through a link or junction; only a real folder is moved";
    public const string LinkInside = "there is a link or junction inside; nothing in it is moved";
    public const string NoRecycleBin = "it is not on a fixed disk, so there is no Recycle Bin to move it to";
    public const string NotThere = "the folder isn't there any more";
    public const string SteamIsOpen = "Steam is open";
    public const string NotMoved = "Windows didn't move it to the Recycle Bin (a file in use, or you said no)";

    /// <summary>
    /// The folders of the closed list for this Steam, in <see cref="Kinds"/> order (a shader cache per library). Only paths:
    /// whether each is there is <see cref="Scan"/>'s. <paramref name="localSteamDir"/>: %LOCALAPPDATA%\Steam (null = none);
    /// <paramref name="libraries"/>: the library folders from libraryfolders.vdf (Steam's own folder is always the first).
    /// A library that isn't a full local path ("D:\Games", never "\\server\share" or a relative one) is left out.
    /// </summary>
    public static List<(CleanupKind Kind, string Root, string Path)> Places(string steamDir, string localSteamDir, IEnumerable<string> libraries)
    {
        var list = new List<(CleanupKind, string, string)>();
        if (!LocalFull(steamDir)) return list;
        steamDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(steamDir));
        var libs = new List<string> { steamDir };
        foreach (var l in libraries ?? [])
            if (LocalFull(l) && Path.TrimEndingDirectorySeparator(Path.GetFullPath(l)) is var full && !libs.Contains(full, StringComparer.OrdinalIgnoreCase)) libs.Add(full);
        foreach (var k in Kinds)
            switch (k)
            {
                case CleanupKind.Appcache: list.Add((k, steamDir, Path.Combine(steamDir, "appcache"))); break;
                case CleanupKind.Depotcache: list.Add((k, steamDir, Path.Combine(steamDir, "depotcache"))); break;
                case CleanupKind.Logs: list.Add((k, steamDir, Path.Combine(steamDir, "logs"))); break;
                case CleanupKind.Dumps: list.Add((k, steamDir, Path.Combine(steamDir, "dumps"))); break;
                case CleanupKind.WebCache:
                    if (LocalFull(localSteamDir))
                    {
                        var local = Path.TrimEndingDirectorySeparator(Path.GetFullPath(localSteamDir));
                        list.Add((k, local, Path.Combine(local, "htmlcache")));
                    }
                    break;
                case CleanupKind.ShaderCache:
                    foreach (var lib in libs) list.Add((k, lib, Path.Combine(lib, "steamapps", "shadercache")));
                    break;
            }
        return list;
    }

    /// <summary>A full path on a lettered disk ("C:\..."): never a share, a device path or a relative one.</summary>
    static bool LocalFull(string p) =>
        !string.IsNullOrWhiteSpace(p) && p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/')
        && p.IndexOfAny(Path.GetInvalidPathChars()) < 0 && !p.Contains("..", StringComparison.Ordinal);

    /// <summary>
    /// What is there now: each folder of <see cref="Places"/> that exists, with its size and files (links never followed), and why
    /// it can't go. <paramref name="fixedDisk"/>: whether a path is on a fixed disk (null = Windows' answer).
    /// </summary>
    public static List<CleanupItem> Scan(IEnumerable<(CleanupKind Kind, string Root, string Path)> places, Func<string, bool> fixedDisk = null)
    {
        fixedDisk ??= OnFixedDisk;
        var list = new List<CleanupItem>();
        foreach (var (kind, root, path) in places ?? [])
        {
            if (!Directory.Exists(path) && !Paths.IsLink(path)) continue;
            if (LinkOnTheWay(path)) { list.Add(new(kind, path, 0, 0, LinkOnPath)); continue; }
            if (!Under(root, path)) { list.Add(new(kind, path, 0, 0, LinkOnPath)); continue; }
            var (bytes, files, links) = Measure(path);
            var why = links > 0 ? LinkInside : !fixedDisk(path) ? NoRecycleBin : null;
            list.Add(new(kind, path, bytes, files, why));
        }
        return list;
    }

    /// <summary>The path is inside the root (one of the closed list's places, as named), compared in full.</summary>
    static bool Under(string root, string path)
    {
        try
        {
            var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Any folder from the disk's root down to the path itself is a link, a junction or a mounted disk (a reparse point), or
    /// can't be read. Steam's folder too: a Steam moved with a junction is refused, not followed.
    /// </summary>
    public static bool LinkOnTheWay(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return true;
            var at = root;
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                at = Path.Combine(at, part);
                if (Paths.IsLink(at)) return true;
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>
    /// The folder's size, files and the links and junctions inside it, walked by hand so no link is ever followed. A folder that
    /// can't be read counts as a link: what can't be seen isn't moved.
    /// </summary>
    public static (long Bytes, int Files, int Links) Measure(string dir)
    {
        long bytes = 0;
        int files = 0, links = 0;
        var todo = new Stack<DirectoryInfo>();
        todo.Push(new DirectoryInfo(dir));
        while (todo.Count > 0)
        {
            var d = todo.Pop();
            IEnumerable<FileSystemInfo> entries;
            try { entries = d.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false }).ToList(); }
            catch { links++; continue; }
            foreach (var e in entries)
            {
                if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) { links++; continue; }
                if (e is DirectoryInfo sub) todo.Push(sub);
                else if (e is FileInfo f) { files++; try { bytes += f.Length; } catch { } }
            }
        }
        return (bytes, files, links);
    }

    /// <summary>
    /// Moves the picked folders to the Recycle Bin. Nothing moves while Steam is open (asked once before and again before each
    /// folder). Right before each one the path and its inside are checked again for links, so a folder swapped for a link after
    /// the preview stays where it is. <paramref name="recycle"/>: the move (null = Windows' Recycle Bin); true = it's gone.
    /// </summary>
    public static CleanupResult Run(IEnumerable<CleanupItem> picked, Func<bool> steamClosed, Func<string, bool> recycle = null, Func<string, bool> fixedDisk = null)
    {
        recycle ??= Recycle;
        fixedDisk ??= OnFixedDisk;
        var items = (picked ?? []).Where(i => i != null).ToList();
        var left = new List<(CleanupItem, string)>();
        if (steamClosed == null || !steamClosed()) return new(true, 0, 0, items.Select(i => (i, SteamIsOpen)).ToList());
        int moved = 0;
        long movedBytes = 0;
        foreach (var item in items)
        {
            if (!item.CanGo) { left.Add((item, item.Refused)); continue; }
            if (!Kinds.Contains(item.Kind) || !InClosedList(item)) { left.Add((item, LinkOnPath)); continue; }
            if (!steamClosed()) { left.Add((item, SteamIsOpen)); continue; }
            if (LinkOnTheWay(item.Path)) { left.Add((item, LinkOnPath)); continue; }
            if (!Directory.Exists(item.Path)) { left.Add((item, NotThere)); continue; }
            var (bytes, _, links) = Measure(item.Path);
            if (links > 0) { left.Add((item, LinkInside)); continue; }
            if (!fixedDisk(item.Path)) { left.Add((item, NoRecycleBin)); continue; }
            bool gone;
            try
            {
                // The folders above it held while it moves: between the check and the move, none of them (a library, %LOCALAPPDATA%\Steam)
                // can be renamed away and put back as a junction to somewhere else, nor emptied and made one where it is
                using var held = HoldAbove(item.Path, keepFilled: true);
                if (held == null) { left.Add((item, LinkOnPath)); continue; }
                if (LinkOnTheWay(item.Path)) { left.Add((item, LinkOnPath)); continue; }
                // Measuring a big folder takes a moment: Steam opened meanwhile keeps it where it is
                if (!steamClosed()) { left.Add((item, SteamIsOpen)); continue; }
                gone = recycle(item.Path);
            }
            catch { gone = false; }
            if (gone) { moved++; movedBytes += bytes; }
            else left.Add((item, NotMoved));
        }
        return new(false, moved, movedBytes, left);
    }

    /// <summary>
    /// Every folder above <paramref name="path"/> (not the disk's root), held open without delete sharing: while they are held nobody can
    /// rename or remove them, so the path can't be sent through a junction. Null when one is a link, isn't where it was named, or can't
    /// be held. Dispose to let go.
    /// </summary>
    /// <param name="keepFilled">For an operation Windows does by path: the folder right above, which would be empty once
    /// <paramref name="path"/> is taken out of it, also keeps a file of the app's (<see cref="SafeFile.KeepFilled"/>), so it can't be
    /// turned into a junction while held. Not for a disk's root, which can't be one.</param>
    public static IDisposable HoldAbove(string path, bool keepFilled = false)
    {
        var held = new List<IDisposable>();
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return null;
            var at = root;
            var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts.Take(parts.Length - 1))
            {
                at = Path.Combine(at, part);
                held.Add(SafeFile.Hold(at));
            }
            if (keepFilled && at != root) held.Add(SafeFile.KeepFilled(at) ?? throw new IOException("can't keep a file in " + Path.GetFileName(at)));
            return new Holds(held);
        }
        catch
        {
            foreach (var h in held) h.Dispose();
            return null;
        }
    }

    sealed class Holds(List<IDisposable> held) : IDisposable
    {
        public void Dispose() { foreach (var h in held) h.Dispose(); }
    }

    /// <summary>The item's folder is the one its kind names (its last parts), so a changed list can't send anything else.</summary>
    public static bool InClosedList(CleanupItem item)
    {
        if (item?.Path == null) return false;
        var p = Path.TrimEndingDirectorySeparator(item.Path);
        bool Ends(params string[] tail) => p.EndsWith(Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, tail), StringComparison.OrdinalIgnoreCase);
        return item.Kind switch
        {
            CleanupKind.Appcache => Ends("appcache") && !Ends("config", "appcache"),
            CleanupKind.Depotcache => Ends("depotcache"),
            CleanupKind.Logs => Ends("logs"),
            CleanupKind.Dumps => Ends("dumps"),
            CleanupKind.WebCache => Ends("Steam", "htmlcache") && !Ends("config", "htmlcache"),
            CleanupKind.ShaderCache => Ends("steamapps", "shadercache"),
            _ => false,
        };
    }

    /// <summary>The Recycle Bin of one disk: the most it holds and what is in it now, in bytes.</summary>
    public readonly record struct BinRoom(long Max, long Used)
    {
        public long Free => Math.Max(0, Max - Used);
    }

    /// <summary>
    /// The disks where the ticked folders don't fit in the room left in the Recycle Bin: to make room, Windows deletes the oldest
    /// items in the bin for good, without asking. Each disk once, in the order its first folder comes, with the bytes that go there
    /// and the room left. Folders that can't go count for nothing. <paramref name="room"/>: the bin of a disk ("C:\"), null = not
    /// known, and then nothing is said for that disk.
    /// </summary>
    public static List<(string Disk, long Bytes, long Free)> BinTooSmall(IEnumerable<CleanupItem> picked, Func<string, BinRoom?> room)
    {
        var list = new List<(string, long, long)>();
        var disks = new List<(string Root, long Bytes)>();
        foreach (var i in picked ?? [])
        {
            if (i == null || !i.CanGo || i.Bytes <= 0) continue;
            string root;
            try { root = Path.GetPathRoot(Path.GetFullPath(i.Path))?.ToUpperInvariant(); } catch { continue; }
            if (string.IsNullOrEmpty(root)) continue;
            var at = disks.FindIndex(d => d.Root == root);
            if (at < 0) disks.Add((root, i.Bytes)); else disks[at] = (root, disks[at].Bytes + i.Bytes);
        }
        foreach (var (root, bytes) in disks)
        {
            BinRoom? r;
            try { r = room?.Invoke(root); } catch { r = null; }
            if (r is { } bin && bytes > bin.Free) list.Add((root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), bytes, bin.Free));
        }
        return list;
    }

    /// <summary>
    /// This disk's Recycle Bin for you, read only: its size from the bin's settings (Explorer keeps them per disk under
    /// BitBucket\Volume in HKCU, in MB) and what is in it from SHQueryRecycleBin. Null when either is not known, or when the bin is
    /// off for the disk (Windows then asks before deleting anything, as <see cref="Recycle"/> asks it to).
    /// </summary>
    public static BinRoom? BinRoomOf(string root)
    {
        try
        {
            if (string.IsNullOrEmpty(root) || !LocalFull(root)) return null;
            root = Path.GetPathRoot(Path.GetFullPath(root));
            var name = new char[64];
            if (!GetVolumeNameForVolumeMountPointW(root, name, name.Length)) return null;
            var volume = new string(name).TrimEnd('\0');
            int a = volume.IndexOf('{'), b = volume.IndexOf('}');
            if (a < 0 || b <= a) return null;
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume[a..(b + 1)]);
            if (key?.GetValue("MaxCapacity") is not int mb || mb <= 0) return null;
            if (key.GetValue("NukeOnDelete") is int nuke && nuke != 0) return null;
            var info = new ShQueryRbInfo { Size = (uint)Marshal.SizeOf<ShQueryRbInfo>() };
            if (SHQueryRecycleBinW(root, ref info) != 0) return null;
            return new BinRoom(mb * 1024L * 1024L, Math.Max(0, info.Bytes));
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ShQueryRbInfo
    {
        public uint Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBinW(string rootPath, ref ShQueryRbInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, [Out] char[] volumeName, int length);

    /// <summary>On a fixed disk (an internal drive): only those have a Recycle Bin.</summary>
    public static bool OnFixedDisk(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).DriveType == DriveType.Fixed; }
        catch { return false; }
    }

    /// <summary>"512 KB", "84.2 MB", "2.41 GB": as Explorer counts (1024), in the app's language.</summary>
    public static string SizeText(long bytes)
    {
        const double K = 1024, M = K * 1024, G = M * 1024;
        if (bytes < M) return Loc.F("{0} KB", Math.Ceiling(Math.Max(0, bytes) / K).ToString("0", Loc.Culture));
        if (bytes < G) return Loc.F("{0} MB", (bytes / M).ToString(bytes < 10 * M ? "0.0" : "0", Loc.Culture));
        return Loc.F("{0} GB", (bytes / G).ToString("0.00", Loc.Culture));
    }

    public const string PickedNotLocal = "pick a folder on a disk of this PC";
    public const string PickedNotThere = "the folder isn't there";
    public const string PickedLinked = "the folder's path goes through a link or junction";
    public const string PickedNoSteam = "there is no steam.exe in it";
    public const string PickedNotSteam = "it isn't a Steam install (no steamapps), or it is a Windows or system folder";

    /// <summary>
    /// Why a folder picked by hand (Steam not found) can't be Steam's folder, or null: a full local path, a real folder all the
    /// way (no link or junction), with steam.exe in it as a real file. Only then does the closed list look there.
    /// </summary>
    public static string PickedProblem(string dir)
    {
        if (!LocalFull(dir)) return PickedNotLocal;
        if (!Directory.Exists(dir)) return PickedNotThere;
        if (LinkOnTheWay(dir)) return PickedLinked;
        var exe = Path.Combine(dir, "steam.exe");
        if (!File.Exists(exe) || Paths.IsLink(exe)) return PickedNoSteam;
        // The same rule as Steam's folder from Windows: steamapps too, and never Windows, a disk's root, Program Files or a profile
        if (!RealSteam(dir)) return PickedNotSteam;
        return null;
    }

    /// <summary>
    /// Steam's folder for the cleanup: the one Windows names (<paramref name="found"/>) when it is a real Steam install, else the one
    /// picked by hand when it passes <see cref="PickedProblem"/>, else null (Steam not found: the page offers the picker). An old
    /// SteamPath left behind without steam.exe doesn't hide the folder picked by hand.
    /// </summary>
    public static string SteamFolder(string found, string picked)
    {
        if (found != null && RealSteam(found)) return Path.GetFullPath(found);
        return picked != null && PickedProblem(picked) == null ? Path.GetFullPath(picked) : null;
    }

    /// <summary>
    /// The folders for this PC's Steam: its folder (from Windows, or <paramref name="picked"/> when Steam wasn't found and a folder
    /// was picked by hand), %LOCALAPPDATA%\Steam and the libraries in libraryfolders.vdf.
    /// </summary>
    public static List<(CleanupKind Kind, string Root, string Path)> PlacesHere(string picked = null)
    {
        var steam = SteamFolder(Steam.InstallDir(), picked);
        // Where Steam is comes from HKCU, which any program of yours can change: a root that isn't a Steam install (C:\Windows, a
        // profile, Program Files itself) lists nothing, so its logs or dumps are never offered, let alone moved as admin
        if (steam == null || !RealSteam(steam)) return new();
        string vdf = null;
        try
        {
            var lf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(lf) && !Paths.IsLink(lf)) vdf = File.ReadAllText(lf);
        }
        catch { }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Places(steam, string.IsNullOrEmpty(local) ? null : Path.Combine(local, "Steam"), OwnedGames.Libraries(steam, vdf).Where(l => RealLibrary(l)));
    }

    /// <summary>
    /// Folders that are never a Steam folder nor a library: Windows and what is under it, and the roots of the disk, Program Files,
    /// ProgramData, Users and your profile (a library is a folder of its own inside them, never one of them).
    /// </summary>
    static bool Forbidden(string full, string windowsDir)
    {
        string N(string p) => string.IsNullOrEmpty(p) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        var f = N(full);
        var win = N(windowsDir);
        if (f == null || win != null && (f.Equals(win, StringComparison.OrdinalIgnoreCase) || f.StartsWith(win + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) return true;
        var profile = N(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var roots = new[]
        {
            N(Path.GetPathRoot(f)), N(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), N(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
            N(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)), profile, profile == null ? null : N(Path.GetDirectoryName(profile)),
        };
        return roots.Any(r => r != null && f.Equals(r, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A real Steam install: a full local path, not one of the <see cref="Forbidden"/> folders, with steam.exe and steamapps in it (both
    /// real, not links). <paramref name="windowsDir"/>: Windows' folder (null = this PC's).
    /// </summary>
    public static bool RealSteam(string dir, string windowsDir = null)
    {
        try
        {
            if (!LocalFull(dir) || Forbidden(dir, windowsDir ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return false;
            var exe = Path.Combine(dir, "steam.exe");
            var apps = Path.Combine(dir, "steamapps");
            return File.Exists(exe) && Directory.Exists(apps) && !Paths.IsLink(exe) && !Paths.IsLink(apps);
        }
        catch { return false; }
    }

    /// <summary>A Steam library: a full local path, not a <see cref="Forbidden"/> folder, with a real steamapps folder in it.</summary>
    public static bool RealLibrary(string dir, string windowsDir = null)
    {
        try
        {
            if (!LocalFull(dir) || Forbidden(dir, windowsDir ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return false;
            var apps = Path.Combine(dir, "steamapps");
            return Directory.Exists(apps) && !Paths.IsLink(apps);
        }
        catch { return false; }
    }

    /// <summary>
    /// To the Recycle Bin, never deleted for good: Windows moves the folder (a rename on the same disk, so a link inside would go as a
    /// link). Where it can't recycle (a bin that is full or turned off for the disk) Windows asks first instead of deleting.
    /// </summary>
    public static bool Recycle(string path)
    {
        if (Paths.IsLink(path) || !Directory.Exists(path)) return false;
        var op = new ShFileOp
        {
            Func = 3 /* FO_DELETE */,
            From = Path.GetFullPath(path) + "\0\0",
            Flags = 0x40 | 0x10 | 0x4 | 0x4000 /* ALLOWUNDO, NOCONFIRMATION, SILENT, WANTNUKEWARNING */,
        };
        return SHFileOperationW(ref op) == 0 && !op.Aborted && !Directory.Exists(path);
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
}
