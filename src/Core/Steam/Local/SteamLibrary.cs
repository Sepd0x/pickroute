using System.Buffers.Binary;
using System.Text;

namespace SRT.Core;

/// <summary>
/// The library of the account signed in to Steam, installed or not: the apps of every license Steam has seen on this PC
/// (appcache/packageinfo.vdf), named and typed by appcache/appinfo.vdf, then kept only when the signed-in account owns them
/// (<c>ISteamApps::BIsSubscribedApp</c>, asked by the library helper, <see cref="RealLibrary"/>). Package 0 is the one every
/// account gets (Spacewar, old demos, some free games): Steam says every account owns its apps, so they are marked
/// <see cref="LibraryApp.ForEveryone"/> and the app keeps them only when the account ran or installed them
/// (<see cref="OwnedGames.ForAccount"/>). Reading only, with limits: the files are Steam's, in a folder any user can write.
/// </summary>
public static class SteamLibrary
{
    /// <summary>The kinds of app the lists show: games, demos and software (Wallpaper Engine). Not DLC, tools, music, videos or configs.</summary>
    public static readonly string[] Kinds = { "game", "demo", "application" };

    /// <summary>The most apps a library keeps: more than Steam has games, demos and software (it was 50 000, one answer's worth).</summary>
    public const int MaxApps = 300_000;
    /// <summary>
    /// The apps one library answer carries (<see cref="HelperProtocol.OpLibrary"/> with From): 5 000 with 200-character names, written
    /// as JSON escapes, stay under <see cref="HelperProtocol.MaxLine"/>. The app asks page after page until the last.
    /// </summary>
    public const int PageApps = 5_000;
    /// <summary>The biggest cache file read (appinfo.vdf is tens of MB on a PC with large libraries).</summary>
    public const int MaxFile = 512 * 1024 * 1024;
    const int MaxDepth = 32, MaxString = 64 * 1024;

    public const uint PackageMagic27 = 0x06565527, PackageMagic28 = 0x06565528;
    public const uint AppMagic27 = 0x07564427, AppMagic28 = 0x07564428, AppMagic29 = 0x07564429;

    // ------------------------------------------------------------ Binary KeyValues, read without keeping what isn't asked for

    /// <summary>A position in one file, with the key names of appinfo.vdf's string table (null: names are written inline).</summary>
    ref struct Reader
    {
        public ReadOnlySpan<byte> D;
        public int Pos;
        public string[] Keys;

        public byte Byte() => Pos < D.Length ? D[Pos++] : throw new FormatException("The file ends in the middle.");

        public ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || Pos + n > D.Length) throw new FormatException("The file ends in the middle.");
            var s = D.Slice(Pos, n);
            Pos += n;
            return s;
        }

        public uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

        public string CString()
        {
            var rest = D[Pos..];
            var end = rest.IndexOf((byte)0);
            if (end < 0) throw new FormatException("A text in the file doesn't end.");
            if (end > MaxString) throw new FormatException("A text in the file is too long.");
            var s = Encoding.UTF8.GetString(rest[..end]);
            Pos += end + 1;
            return s;
        }

        public void SkipWide()
        {
            for (var n = 0; ; n++)
            {
                if (n > MaxString) throw new FormatException("A text in the file is too long.");
                var c = Take(2);
                if (c[0] == 0 && c[1] == 0) return;
            }
        }

        public string Key()
        {
            if (Keys == null) return CString();
            var i = (int)UInt();
            return i >= 0 && i < Keys.Length ? Keys[i] : throw new FormatException("A key isn't in the file's string table.");
        }
    }

    /// <summary>
    /// Reads one object's entries up to its end mark. <paramref name="visit"/> gets each entry's path depth, key and value (text, number,
    /// or null for an object) and says whether to go into an object (false skips it).
    /// </summary>
    delegate bool Visit(int depth, string key, object value);

    static void Entries(ref Reader r, int depth, Visit visit)
    {
        if (depth > MaxDepth) throw new FormatException("The file is nested too deep.");
        while (true)
        {
            var type = r.Byte();
            if (type is 0x08 or 0x0B) return;
            var key = r.Key();
            switch (type)
            {
                case 0x00:
                    if (visit(depth, key, null)) Entries(ref r, depth + 1, visit);
                    else Entries(ref r, depth + 1, static (_, _, _) => false);
                    break;
                case 0x01: visit(depth, key, r.CString()); break;
                case 0x02: visit(depth, key, BinaryPrimitives.ReadInt32LittleEndian(r.Take(4))); break;
                case 0x03 or 0x04 or 0x06: r.Take(4); break;
                case 0x05: r.SkipWide(); break;
                case 0x07 or 0x0A: r.Take(8); break;
                default: throw new FormatException($"Unknown entry type {type}.");
            }
        }
    }

    // ------------------------------------------------------------ packageinfo.vdf

    /// <summary>
    /// The apps of every package in packageinfo.vdf: <c>Licensed</c> holds the ones in some package other than package 0, <c>Everyone</c>
    /// the ones in package 0. What reads before a broken entry is kept (the file has no sizes to skip one).
    /// </summary>
    public static (HashSet<uint> Licensed, HashSet<uint> Everyone) PackageApps(byte[] data)
    {
        var licensed = new HashSet<uint>();
        var everyone = new HashSet<uint>();
        EachPackage(data, (id, _, apps) => (id == 0 ? everyone : licensed).UnionWith(apps));
        return (licensed, everyone);
    }

    /// <summary>
    /// Each package of packageinfo.vdf with its billing type (null when the file doesn't say) and its apps, at most
    /// <see cref="MaxApps"/> × 4 apps in all. What reads before a broken entry is given (the file has no sizes to skip one).
    /// </summary>
    static void EachPackage(byte[] data, Action<uint, int?, List<uint>> each)
    {
        if (data == null || data.Length < 8 || data.Length > MaxFile) return;
        var r = new Reader { D = data };
        var magic = r.UInt();
        if (magic is not (PackageMagic27 or PackageMagic28)) return;
        r.UInt();   // universe
        var total = 0;
        try
        {
            while (true)
            {
                var id = r.UInt();
                if (id == 0xFFFFFFFF) break;
                r.Take(20 + 4 + (magic == PackageMagic28 ? 8 : 0));   // SHA-1, change number, PICS token
                int? billing = null;
                var apps = new List<uint>();
                // "<id>" { "billingtype" 12 "appids" { "0" 440 ... } ... }: only the billing type and the numbers under appids are kept
                Entries(ref r, 0, (depth, key, value) =>
                {
                    if (depth == 0) return true;
                    if (depth == 1)
                    {
                        if (value is int b && key.Equals("billingtype", StringComparison.OrdinalIgnoreCase)) billing = b;
                        return value == null && key.Equals("appids", StringComparison.OrdinalIgnoreCase);
                    }
                    if (depth == 2 && value is int app && app > 0 && total < MaxApps * 4) { apps.Add((uint)app); total++; }
                    return false;
                });
                each(id, billing, apps);
            }
        }
        catch (FormatException) { }
    }

    /// <summary>Billing types of a license that costs nothing: NoCost (0) and FreeOnDemand (12, what a free game's Play or Add to
    /// Library gives).</summary>
    public static readonly int[] FreeBilling = { 0, 12 };

    /// <summary>
    /// The apps only free packages hold in packageinfo.vdf: each package that lists them is package 0 or of a billing type in
    /// <see cref="FreeBilling"/>. An app also in a paid package, or in one whose billing type the file doesn't say, isn't one: the
    /// account may have bought it there. Steam doesn't refund a free game, so its refund window doesn't count.
    /// </summary>
    public static HashSet<uint> FreeApps(byte[] data)
    {
        var free = new HashSet<uint>();
        var paid = new HashSet<uint>();
        EachPackage(data, (id, billing, apps) => (id == 0 || billing is int b && FreeBilling.Contains(b) ? free : paid).UnionWith(apps));
        free.ExceptWith(paid);
        return free;
    }

    /// <summary>The game is free by Steam's package cache on this PC (<see cref="FreeApps"/>); false when the cache can't be read.</summary>
    public static bool FreeGame(string steamDir, uint appId) =>
        appId != 0 && !string.IsNullOrEmpty(steamDir) && FreeApps(ReadCache(steamDir, "packageinfo.vdf")).Contains(appId);

    // ------------------------------------------------------------ appinfo.vdf

    /// <summary>
    /// Every app's name and kind from appinfo.vdf (appinfo > common > name and type, the kind in lower case). Versions 27 to 29 (29
    /// keeps the key names in a table at the end). An entry that doesn't read is skipped by its size; a file that isn't one is empty.
    /// </summary>
    public static Dictionary<uint, (string Name, string Kind)> AppInfo(byte[] data)
    {
        var apps = new Dictionary<uint, (string, string)>();
        if (data == null || data.Length < 8 || data.Length > MaxFile) return apps;
        var r = new Reader { D = data };
        var magic = r.UInt();
        if (magic is not (AppMagic27 or AppMagic28 or AppMagic29)) return apps;
        r.UInt();   // universe
        try
        {
            if (magic == AppMagic29)
            {
                var at = BinaryPrimitives.ReadInt64LittleEndian(r.Take(8));
                if (at < 16 || at > data.Length - 4) return apps;
                var t = new Reader { D = data, Pos = (int)at };
                var n = t.UInt();
                if (n > 1_000_000) return apps;
                var keys = new string[n];
                for (var i = 0; i < n; i++) keys[i] = t.CString();
                r.Keys = keys;
                r.D = data.AsSpan(0, (int)at);
            }
            var head = magic == AppMagic27 ? 40 : 60;   // state, updated, PICS token, SHA-1 of the text, change number (+ SHA-1 of the binary)
            while (apps.Count < MaxApps * 4)
            {
                var id = r.UInt();
                if (id == 0) break;
                var size = (int)r.UInt();
                if (size < head || r.Pos + size > r.D.Length) break;
                var next = r.Pos + size;
                var e = new Reader { D = r.D[..next], Pos = r.Pos + head, Keys = r.Keys };
                string name = null, kind = null;
                try
                {
                    Entries(ref e, 0, (depth, key, value) =>
                    {
                        if (depth == 0) return value == null && key.Equals("appinfo", StringComparison.OrdinalIgnoreCase);
                        if (depth == 1) return value == null && key.Equals("common", StringComparison.OrdinalIgnoreCase);
                        if (depth == 2 && value is string s)
                        {
                            if (key.Equals("name", StringComparison.OrdinalIgnoreCase)) name = s;
                            else if (key.Equals("type", StringComparison.OrdinalIgnoreCase)) kind = s.ToLowerInvariant();
                        }
                        return false;
                    });
                }
                catch (FormatException) { }
                if (kind != null) apps[id] = (Steam.Visible(name), kind);
                r.Pos = next;
            }
        }
        catch (FormatException) { }
        return apps;
    }

    // ------------------------------------------------------------ The list

    /// <summary>
    /// The apps worth asking Steam about: in some package, of a kind the lists show (<see cref="Kinds"/>), named by appinfo. An app in
    /// package 0 is marked <see cref="LibraryApp.ForEveryone"/>. By number, so the answer is the same each time.
    /// </summary>
    public static List<LibraryApp> Candidates((HashSet<uint> Licensed, HashSet<uint> Everyone) packages, IReadOnlyDictionary<uint, (string Name, string Kind)> info)
    {
        var list = new List<LibraryApp>();
        foreach (var id in packages.Licensed.Concat(packages.Everyone).Distinct().OrderBy(x => x))
            if (info.TryGetValue(id, out var i) && Kinds.Contains(i.Kind))
                list.Add(new LibraryApp { AppId = id, Name = i.Name, Kind = i.Kind, ForEveryone = packages.Everyone.Contains(id) });
        return list;
    }

    /// <summary>The candidates the account owns, as <paramref name="owns"/> says (Steam's BIsSubscribedApp), at most <see cref="MaxApps"/>.</summary>
    public static List<LibraryApp> Owned(IEnumerable<LibraryApp> candidates, Func<uint, bool> owns) =>
        candidates.Where(c => owns(c.AppId)).Take(MaxApps).ToList();

    /// <summary>
    /// The helper's answer as the app keeps it (the helper runs without admin: read like any file): one entry per app above 0, of a kind
    /// the lists show, names without invisible characters and at most 200 characters, at most <see cref="MaxApps"/>.
    /// </summary>
    public static List<LibraryApp> Clean(IEnumerable<LibraryApp> games)
    {
        var seen = new HashSet<uint>();
        var list = new List<LibraryApp>();
        foreach (var g in games ?? [])
        {
            if (g == null || g.AppId == 0 || !Kinds.Contains(g.Kind) || !seen.Add(g.AppId)) continue;
            var name = SteamGames.OneLine(Steam.Visible(g.Name));
            if (name?.Length > 200) name = name[..199].TrimEnd() + "…";
            list.Add(new LibraryApp { AppId = g.AppId, Name = name, Kind = g.Kind, ForEveryone = g.ForEveryone });
            if (list.Count >= MaxApps) break;
        }
        return list;
    }

    /// <summary>One of Steam's cache files (appcache/<paramref name="name"/>), or null when it isn't there, is too big or can't be read.</summary>
    static byte[] ReadCache(string steamDir, string name)
    {
        var p = Path.Combine(steamDir, "appcache", name);
        try { return File.Exists(p) && new FileInfo(p).Length <= MaxFile ? File.ReadAllBytes(p) : null; } catch { return null; }
    }

    /// <summary>Reads the two cache files from Steam's folder: the candidates, or the reason they can't be read.</summary>
    public static List<LibraryApp> ReadCandidates(string steamDir, out string why)
    {
        why = null;
        var packages = ReadCache(steamDir, "packageinfo.vdf");
        var appinfo = ReadCache(steamDir, "appinfo.vdf");
        if (packages == null || appinfo == null) { why = "Steam's list of games on this PC couldn't be read. Open Steam's Library once, then Refresh."; return null; }
        var list = Candidates(PackageApps(packages), AppInfo(appinfo));
        if (list.Count == 0) why = "Steam's list of games on this PC couldn't be read. Open Steam's Library once, then Refresh.";
        return list;
    }

    /// <summary>
    /// Whether the list read for <paramref name="readFor"/> still fits the account Steam is on now (<paramref name="inUse"/>; null when the
    /// app can't tell, then the list stays until the next read says otherwise).
    /// </summary>
    public static bool StillFor(string readFor, string inUse) => readFor != null && (inUse == null || string.Equals(readFor, inUse, StringComparison.Ordinal));

    /// <summary>The page reads the library again: Refresh, the last read failed, another account, or the last read older than <see cref="ReadAgainAfter"/>.</summary>
    public static bool ReadAgain(bool force, bool lastFailed, string readFor, string inUse, DateTime readUtc, DateTime nowUtc) =>
        force || lastFailed || !StillFor(readFor, inUse) || nowUtc - readUtc > ReadAgainAfter;

    public static readonly TimeSpan ReadAgainAfter = TimeSpan.FromSeconds(30);
}

/// <summary>One app of the account's library as the library helper sends it.</summary>
public sealed class LibraryApp
{
    public uint AppId { get; set; }
    public string Name { get; set; }
    /// <summary>"game", "demo" or "application".</summary>
    public string Kind { get; set; }
    /// <summary>In package 0, which every account gets: Steam says every account owns it.</summary>
    public bool ForEveryone { get; set; }
}
