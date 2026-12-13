using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SRT.Core;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    public void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class AppInfo
{
    /// <summary>The csproj version (e.g. 0.1.0-alpha.1); the development build adds "+dev".</summary>
    public static readonly string Version =
        typeof(AppInfo).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";
}

public static class Paths
{
    // Portable: everything sits next to the .exe, in its own folder.
    public static readonly string AppDir = AppContext.BaseDirectory;
    public static readonly string Data = Path.Combine(AppDir, AppIds.DataFolder);
    public static readonly string Avatars = Path.Combine(Data, "avatars");
    public static string File(string name) => Path.Combine(Data, name);

    /// <summary>
    /// Nothing is written to SRT_Dados (Program.Main: as admin next to an exe that others can change, like --restore from Downloads,
    /// and in the Install copy). The log stays in memory and every write through <see cref="NoLink"/> fails.
    /// </summary>
    public static bool ReadOnly { get; set; }

    public static void Ensure()
    {
        if (ReadOnly) return;
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Avatars);
    }

    /// <summary>
    /// The app writes, moves and deletes here as admin: a junction or link on the way (SRT_Dados, platform-tools, the file itself)
    /// would send that somewhere else, and a hard link would change another file. Throws instead. Folders are checked from
    /// <paramref name="top"/> (the exe's folder, checked at start) down.
    /// </summary>
    public static string NoLink(string path, string top = null)
    {
        if (ReadOnly) throw new IOException("This copy of the app writes nothing in its folder.");
        return LinkFree(path, top);
    }

    /// <summary>
    /// The checks of <see cref="NoLink"/> without <see cref="ReadOnly"/>: for a write outside this copy's own folder, like the Install
    /// copy (always read-only) writing the first start's choices into the folder it just installed to.
    /// </summary>
    public static string LinkFree(string path, string top = null)
    {
        var full = Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(top ?? AppDir));
        for (var d = Path.GetDirectoryName(full); d != null && d.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); d = Path.GetDirectoryName(d))
            if (IsLink(d)) throw new IOException($"{d} is a link, so nothing is written through it.");
        if (IsLink(full) || HardLinks(full) > 1) throw new IOException($"{full} is a link, so nothing is written through it.");
        return full;
    }

    /// <summary>
    /// <paramref name="text"/> added at the end of <paramref name="path"/>, with the checks of <see cref="NoLink"/>: the folders and the
    /// file itself are no link, and the hard links are counted on the handle that writes. NoLink opens the file to read it first, and an
    /// antivirus reads the whole file again at each such open after a write: about 10 ms for each line of a 1 MB log, held by every
    /// thread that logs. Nothing is written through a hard link (the handle is closed first).
    /// </summary>
    public static void AppendNoLink(string path, string text, string top = null)
    {
        if (ReadOnly) throw new IOException("This copy of the app writes nothing in its folder.");
        var full = Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(top ?? AppDir));
        for (var d = Path.GetDirectoryName(full); d != null && d.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); d = Path.GetDirectoryName(d))
            if (IsLink(d)) throw new IOException($"{d} is a link, so nothing is written through it.");
        if (IsLink(full)) throw new IOException($"{full} is a link, so nothing is written through it.");
        using var fs = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        if (GetFileInformationByHandle(fs.SafeFileHandle, out var info) && info.Links > 1) throw new IOException($"{full} is a link, so nothing is written through it.");
        var bytes = new UTF8Encoding(false).GetBytes(text);
        fs.Write(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Dated copies (files or folders) newest first, by when each was made, then by name. Not by name alone: a name's date follows
    /// Windows' regional format (2569 in Thai, 1448 in Arabic) and its clock, so after a change the clean-ups kept the old copies and
    /// deleted the new ones. One made in the future (more than a day after <paramref name="nowUtc"/>: the clock was set ahead then, and
    /// put right since) counts as older than every other, or after the clock was put right it stayed "newest" and the new ones went.
    /// <paramref name="justMade"/>, the copy written right before a clean-up, is always first: a clock put back a little (2 hours, under
    /// that day) dates it before the others, and the clean-up deleted the copy it had just made.
    /// </summary>
    public static List<string> NewestFirst(IEnumerable<string> paths, DateTime? nowUtc = null, string justMade = null)
    {
        var limit = (nowUtc ?? DateTime.UtcNow).AddDays(1);
        var made = justMade == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(justMade));
        bool Just(string p) => made != null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)), made, StringComparison.OrdinalIgnoreCase);
        return paths.Select(p => (Path: p, At: Made(p))).OrderBy(x => !Just(x.Path)).ThenBy(x => x.At > limit).ThenByDescending(x => x.At)
            .ThenByDescending(x => Path.GetFileName(x.Path), StringComparer.Ordinal).Select(x => x.Path).ToList();
    }

    static DateTime Made(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetCreationTimeUtc(path) : System.IO.File.GetCreationTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    /// <summary>A date for a file name, the same in every regional format (yyyy is the year of the Gregorian calendar).</summary>
    public static string Stamp(DateTime at, string format) => at.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A junction or symbolic link (also one whose target is gone); a path that doesn't exist isn't one.</summary>
    public static bool IsLink(string path)
    {
        try { return System.IO.File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch { return true; }
    }

    static int HardLinks(string file)
    {
        try
        {
            if (!System.IO.File.Exists(file)) return 0;
            using var h = System.IO.File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(h, out var info) ? (int)info.Links : 0;
        }
        catch (IOException) { return 0; }   // held by an antivirus for a moment: the folder checks above still hold
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct FileInformation
    {
        // FILETIMEs as two DWORDs each: a long here would be aligned to 8 and move every field after it
        public uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileInformation info);
}

public static class Store
{
    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // Files that couldn't be read at start (locked by an antivirus or OneDrive, say): saving over them would replace the
    // real data with defaults, so they aren't saved until the app restarts.
    static readonly HashSet<string> Unreadable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file's text; a sharing violation is not corruption, so it is tried again for about 2 s before giving up.</summary>
    static string ReadText(string path, out Exception error)
    {
        error = null;
        for (var i = 0; ; i++)
        {
            try { return System.IO.File.ReadAllText(path, Encoding.UTF8); }
            catch (IOException) when (i < 20) { Thread.Sleep(100); }
            catch (Exception ex) { error = ex; return null; }
        }
    }

    /// <summary>
    /// Reads <paramref name="path"/> the way <see cref="Load"/> does (tried again while locked, the .prev copy when damaged), but only
    /// reads: no Log line, no .broken copy, no mark against saving. Default when it is missing, can't be read or has no good copy
    /// (a file that can't be read isn't damaged: its .prev is not used then, as Load doesn't). For a look before the app opens (App.StatsNoticeIn).
    /// </summary>
    public static T Peek<T>(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path)) return Spare<T>(path, out var spare, out _) ? spare : default;
            if (ReadText(path, out _) is not string raw) return default;
            if (TryParse(raw, out T value)) return value;
            return System.IO.File.Exists(path + ".prev") && TryParse(System.IO.File.ReadAllText(path + ".prev", Encoding.UTF8), out value) ? value : default;
        }
        catch { return default; }
    }

    /// <summary>
    /// <see cref="Peek"/>, but a file that is there and can't be read (locked for more than about 2 s, no access) throws an
    /// IOException instead of reading as the default. For a backup: one made then would leave that part out and still look whole.
    /// </summary>
    public static T PeekOrFail<T>(string path)
    {
        if (!System.IO.File.Exists(path)) return Peek<T>(path);
        if (ReadText(path, out var error) is not string raw)
            throw new IOException(Loc.F("Couldn't read {0}. Close any program that has it open and try again.", Path.GetFileName(path)), error);
        if (TryParse(raw, out T value)) return value;
        try { return System.IO.File.Exists(path + ".prev") && TryParse(System.IO.File.ReadAllText(path + ".prev", Encoding.UTF8), out value) ? value : default; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>
    /// Which copy to read when the file itself is missing: a power loss or a crash in the middle of <see cref="Save"/> can leave only
    /// the .tmp (the newest: written and flushed before the swap, and a cut one never parses) and the .prev. "main" when the file is there.
    /// </summary>
    public static string LoadFrom(bool main, bool tmpGood, bool prevGood) => main ? "main" : tmpGood ? "tmp" : prevGood ? "prev" : "default";

    /// <summary>The file is missing: its .tmp, else its .prev, when one of them reads (<see cref="LoadFrom"/>). Which one in <paramref name="from"/>.</summary>
    static bool Spare<T>(string path, out T value, out string from)
    {
        value = default;
        T tmpValue = default, prevValue = default;
        bool Good(string file, out T v)
        {
            v = default;
            try { return System.IO.File.Exists(file) && TryParse(System.IO.File.ReadAllText(file, Encoding.UTF8), out v); } catch { return false; }
        }
        var tmpGood = Good(path + AppIds.Files.TmpSuffix, out tmpValue);
        var prevGood = !tmpGood && Good(path + ".prev", out prevValue);
        from = LoadFrom(false, tmpGood, prevGood);
        if (from == "default") return false;
        value = from == "tmp" ? tmpValue : prevValue;
        return true;
    }

    /// <summary>
    /// 1.1.2 (M4): a file written by hand or by a future version can say "IpHistory": null, or [null] in a list. The window counted on
    /// every list being there and its start failed. Each list, set or map of <paramref name="value"/> that is null becomes the one a new
    /// <typeparamref name="T"/> has (only those a new one has), and null items in a list go. The same object, for chaining.
    /// </summary>
    /// <remarks>
    /// The same for what a file from elsewhere (a backup restored, a file edited by hand) can also carry: a choice written as a number
    /// that isn't one of its values ("SideMode": -5) becomes the one a new <typeparamref name="T"/> has, and a group of settings inside
    /// (the regions of another game) gets its own lists back too, or the whole group when it is null.
    /// </remarks>
    public static T FillLists<T>(T value) where T : class, new()
    {
        if (value == null) return null;
        Fill(value, new T(), 0);
        return value;
    }

    /// <summary>How deep <see cref="FillLists"/> goes into the groups of settings inside one another.</summary>
    const int FillDepth = 3;

    static void Fill(object value, object factory, int depth)
    {
        foreach (var p in value.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0 || p.PropertyType == typeof(string)) continue;
            var type = p.PropertyType;
            if (type.IsEnum)
            {
                // A number that is none of the choices (flags are sums, so they are left alone)
                if (!type.IsDefined(typeof(FlagsAttribute), false) && !Enum.IsDefined(type, p.GetValue(value)!)) p.SetValue(value, p.GetValue(factory));
                continue;
            }
            if (typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
            {
                var now = p.GetValue(value);
                if (now == null) { if (p.GetValue(factory) is { } fresh) p.SetValue(value, fresh); continue; }
                if (now is System.Collections.IList list && !list.IsReadOnly && !list.IsFixedSize)
                    for (var i = list.Count - 1; i >= 0; i--) if (list[i] == null) list.RemoveAt(i);
                continue;
            }
            // A group of the app's own settings inside this one: only those a new one has
            if (depth >= FillDepth || !type.IsClass || type.Assembly != typeof(Store).Assembly || p.GetValue(factory) is not { } inner) continue;
            if (p.GetValue(value) is { } group) Fill(group, inner, depth + 1);
            else p.SetValue(value, inner);
        }
    }

    public static T Load<T>(string path, Func<T> fallback)
    {
        if (!System.IO.File.Exists(path))
        {
            // Cut off in the middle of a save: the copy that is left, said in the Log, rather than everything from the defaults
            if (Spare<T>(path, out var spare, out var from))
            {
                Log.Warn($"{Path.GetFileName(path)} was missing; the {(from == "tmp" ? "copy being saved" : "previous copy")} was loaded.");
                return spare;
            }
            return fallback();
        }
        var raw = ReadText(path, out var error);
        if (error != null)
        {
            lock (Unreadable) Unreadable.Add(path);
            Log.Warn($"Could not open {Path.GetFileName(path)} ({error.Message}). Your changes won't be saved over it until the app restarts.");
            return fallback();
        }
        lock (Unreadable) Unreadable.Remove(path);
        if (TryParse(raw, out T value)) return value;
        // Empty, cut short by a power loss or not JSON: keep the broken file and use the last good copy
        var name = Path.GetFileName(path);
        // A copy that writes nothing (--restore from a folder other programs can change, a data folder others can change): no copy and
        // no clean-up there, as admin. Else the copy is never written through a link put in its place.
        if (!Paths.ReadOnly)
        {
            var copy = $"{path}{AppIds.Files.BrokenMark}{Paths.Stamp(DateTime.UtcNow, "yyyyMMdd-HHmmss")}";
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
                System.IO.File.Copy(path, Paths.NoLink(copy, dir), true);
            }
            catch { }
            PruneBroken(path, copy);
        }
        try
        {
            if (System.IO.File.Exists(path + ".prev") && TryParse(System.IO.File.ReadAllText(path + ".prev", Encoding.UTF8), out value))
            {
                Log.Warn($"{name} was damaged (kept as {name}.broken-…); the previous copy was loaded instead.");
                return value;
            }
        }
        catch { }
        Log.Warn($"{name} was damaged and there is no good copy (kept as {name}.broken-…); starting from the defaults.");
        return fallback();
    }

    /// <summary>The damaged copies a file keeps (name.broken-…): the newest ones. A file that is damaged at every start (another program
    /// writing it) left one more copy each time.</summary>
    public const int MaxBroken = 5;

    /// <summary>The damaged copies of <paramref name="path"/> past the newest <see cref="MaxBroken"/> go (never through a link), never
    /// <paramref name="justMade"/>, the copy written right before.</summary>
    public static void PruneBroken(string path, string justMade = null)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            var old = Paths.NewestFirst(Directory.GetFiles(dir, Path.GetFileName(path) + AppIds.Files.BrokenMark + "*"), justMade: justMade).Skip(MaxBroken);
            foreach (var f in old)
                try { System.IO.File.Delete(Paths.NoLink(f, dir)); } catch { }
        }
        catch { }
    }

    public static bool TryParse<T>(string raw, out T value)
    {
        value = default;
        raw = raw?.TrimStart('﻿');
        if (string.IsNullOrWhiteSpace(raw?.Replace('\0', ' '))) return false;
        try { value = JsonSerializer.Deserialize<T>(raw, Opt); return value != null; }
        catch { return false; }
    }

    static readonly object SaveLock = new();

    // Saves skipped on this thread because the file couldn't be read at start, so a caller that must know
    // (the usage stats switch) can tell a skipped save from a written one without every other caller getting an exception.
    [ThreadStatic] static int _held;

    /// <summary>How many saves on this thread were skipped for a file that couldn't be read at start. Compare before and after a save.</summary>
    public static int HeldSaves => _held;

    /// <summary>The file couldn't be read at start, so nothing is saved over it until the app restarts: the window says so.</summary>
    public static bool IsHeld(string path)
    {
        lock (Unreadable) return path != null && Unreadable.Contains(path);
    }

    /// <summary>What the window says about a file <see cref="IsHeld"/>: the changes made now are lost, and how to get saving back.</summary>
    public static string HeldText(string path) =>
        Loc.F("{0} couldn't be opened when Pickroute started (another program had it open). Changes you make now won't be saved: close Pickroute and open it again.", Path.GetFileName(path));

    /// <summary>Writes to a .tmp file flushed to the disk, then swaps it in and keeps the file before as .prev, so a power
    /// loss leaves either the old or the new file, never an empty one.</summary>
    public static void Save<T>(string path, T value)
    {
        lock (SaveLock)
        {
            var n = ++_saveSeq;
            Write(path, new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(value, Opt)), n);
        }
    }

    /// <summary>
    /// The same save, with the writing (the flush to the disk, which took 4 s on a busy disk and held the window: "didn't respond ...
    /// CheckForUpdates") off the caller's thread. What is saved is read now, on the caller's thread, so nothing changes under it; a
    /// later save of the same file that reaches the disk first wins, so an older copy never overwrites a newer one. For saves that
    /// can wait (when the update check last ran); the window's own settings switches keep Save.
    /// </summary>
    public static Task SaveInBackground<T>(string path, T value)
    {
        byte[] bytes;
        long n;
        lock (SaveLock)
        {
            n = ++_saveSeq;
            bytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(value, Opt));
        }
        return Task.Run(() => { lock (SaveLock) Write(path, bytes, n); });
    }

    static long _saveSeq;
    static readonly Dictionary<string, long> Written = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Under SaveLock: the bytes of save number <paramref name="n"/>, unless a later save of the same file was written already.</summary>
    static void Write(string path, byte[] bytes, long n)
    {
        {
            if (Written.TryGetValue(path, out var done) && done > n) return;
            Written[path] = n;
            lock (Unreadable) if (Unreadable.Contains(path)) { _held++; return; }
            var tmp = path + AppIds.Files.TmpSuffix;
            foreach (var f in new[] { path, tmp, path + ".prev" }) Paths.NoLink(f);
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                if (System.IO.File.Exists(path))
                {
                    // Only a file that still reads as JSON becomes .prev, so a damaged one never replaces the last good copy
                    var good = false;
                    try { good = TryParse<System.Text.Json.Nodes.JsonNode>(System.IO.File.ReadAllText(path, Encoding.UTF8), out _); } catch { }
                    try
                    {
                        if (good) { System.IO.File.Replace(tmp, path, path + ".prev", true); return; }
                    }
                    catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException) { }
                }
                System.IO.File.Move(tmp, path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DropTmp(path, tmp);
                throw;
            }
        }
    }

    /// <summary>
    /// A save that failed (a full disk, a read-only file) left its .tmp next to the file, read as "the copy being saved" if the file
    /// went missing later. It goes, as long as the file itself is there; when it isn't, the .tmp may be the newest copy and stays.
    /// </summary>
    public static void DropTmp(string path, string tmp)
    {
        try { if (System.IO.File.Exists(path) && System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Crash details for bug reports (crash.txt, newest last, about 64 KB), and a marker that tells the next start
/// whether this one ended normally.</summary>
public static class Crash
{
    static readonly object Lock = new();
    static readonly HashSet<string> Seen = new();
    static string Marker => Paths.File(AppIds.Files.RunningFlag);

    public static void Write(Exception ex, string where)
    {
        if (ex == null) return;
        try
        {
            lock (Lock)
            {
                // The same error on every tick is written once per start
                var key = ex.GetType().FullName + "|" + ex.TargetSite + "|" + ex.GetBaseException().Message;
                if (!Seen.Add(key)) return;
                var path = Paths.NoLink(Paths.File("crash.txt"));
                var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {AppInfo.Version}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
                var old = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "";
                var all = old + text;
                if (all.Length > 64_000) all = all[^64_000..];
                System.IO.File.WriteAllText(path, all);
            }
        }
        catch { }
    }

    /// <summary>The session before this one didn't close normally (a crash, a forced close or a power loss). For the stats (unclean_exit).</summary>
    public static bool LastUnclean { get; private set; }

    /// <summary>1.1.2: what the marker says about a session: its start (local time), process ID, version and the window's state as last seen.</summary>
    public sealed record Session(DateTime? Start, int? Pid, string Version, CrashReport.Context Context);

    /// <summary>1.1.2: the session that didn't close, as its marker says (null when the last one closed normally).</summary>
    public static Session Last { get; private set; }

    static DateTime _start;
    static CrashReport.Context _written;

    /// <summary>crash.txt keeps the newest 64 000 characters when a line is added (<see cref="Write"/>, <see cref="Note"/>).</summary>
    public const int MaxText = 64_000;

    /// <summary>
    /// A crash.txt much bigger than <see cref="MaxText"/> (written by another program, or an older copy) is cut to its newest part
    /// once at start, from its end only: it stayed at its size until the next error, and a bug report took all of it. True if cut.
    /// </summary>
    public static bool TrimAtStart(string path, long maxBytes = 4 * MaxText)
    {
        try
        {
            var full = Paths.NoLink(path);
            var info = new FileInfo(full);
            if (!info.Exists || info.Length <= maxBytes) return false;
            var tail = new byte[3 * MaxText];   // UTF-8: at most 3 bytes for each of the characters kept
            using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Seek(-tail.Length, SeekOrigin.End);
                fs.ReadExactly(tail);
            }
            var text = Encoding.UTF8.GetString(tail);
            if (text.Length > MaxText) text = text[^MaxText..];
            var line = text.IndexOf('\n');
            if (line >= 0 && line < text.Length - 1) text = text[(line + 1)..];   // never half a line (or half a character) first
            System.IO.File.WriteAllText(full, text);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static void Started()
    {
        TrimAtStart(Paths.File("crash.txt"));
        try
        {
            LastUnclean = System.IO.File.Exists(Marker);
            if (LastUnclean)
            {
                try { Last = ReadMarker(System.IO.File.ReadAllText(Paths.NoLink(Marker))); } catch { Last = new Session(null, null, null, null); }
                // The copy that wrote it is still closing (an update or a restore handed over and its delete was held up): it didn't end
                if (StillOpen(Last)) { LastUnclean = false; Last = null; }
                else Log.Warn("The last session didn't close normally (a crash, a forced close or a power loss). If something looks wrong, Save bug report on the Log page has the details.");
            }
            _start = DateTime.Now;
            WriteMarker(Marker, MarkerText(_start, Environment.ProcessId, AppInfo.Version, null));
            _marked = true;
        }
        catch { }
    }

    static bool _marked;

    /// <summary>
    /// The marker is written whole or not at all: to a .tmp first, on the disk, then put in its place. One cut in the middle (a power loss
    /// while the screen changed) read as a marker with no start and no process, and the next start looked for a crash of any copy of the
    /// app in the last two days.
    /// </summary>
    public static void WriteMarker(string marker, string text)
    {
        var path = Paths.NoLink(marker);
        var tmp = Paths.NoLink(path + AppIds.Files.TmpSuffix);
        var bytes = Encoding.UTF8.GetBytes(text);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true);
        }
        System.IO.File.Move(tmp, path, true);
    }

    /// <summary>
    /// The marker's copy of the app is still running: one that handed over for an update or a restore and is still closing, whose
    /// delete of the marker was held up (an antivirus reading it). That session hasn't ended, so it isn't one that closed by itself.
    /// Only this app's exe, and only a process that started before the marker was written: a process ID used again by another program,
    /// or by a copy started later (after a restart), doesn't count. <paramref name="look"/> gives a process's name and start time (tests).
    /// </summary>
    public static bool StillOpen(Session last, Func<int, (string Name, DateTime Start)?> look = null)
    {
        if (last?.Pid is not int pid || last.Start is not DateTime written || pid == Environment.ProcessId) return false;
        look ??= Running;
        if (look(pid) is not var (name, started)) return false;
        string me;
        try { using var self = System.Diagnostics.Process.GetCurrentProcess(); me = self.ProcessName; } catch { me = null; }
        return AppIds.ProcessNames(me).Contains(name, StringComparer.OrdinalIgnoreCase) && started <= written.AddSeconds(2);
    }

    static (string Name, DateTime Start)? Running(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return p.HasExited ? null : (p.ProcessName, p.StartTime);
        }
        catch { return null; }
    }

    /// <summary>
    /// 1.1.2: the window's state changed (screen, CS2, protection): written into the marker, so a crash that leaves nothing else still
    /// says where the app was. Only on a change, from the window's thread (<see cref="CrashReport.Refresh"/>).
    /// </summary>
    public static void Mark(CrashReport.Context c)
    {
        if (!_marked || c == null || c == _written) return;
        _written = c;
        try { WriteMarker(Marker, MarkerText(_start, Environment.ProcessId, AppInfo.Version, c)); } catch { }
    }

    /// <summary>The marker: the start time (round-trip format, as before 1.1.2), then the process ID, the version and the window's state.</summary>
    public static string MarkerText(DateTime start, int pid, string version, CrashReport.Context c) =>
        start.ToString("O") + "\n" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + (version ?? "") + "\n"
        + (c == null ? "" : $"{c.Screen}|{(c.Cs2 ? 1 : 0)}|{(c.Protected ? 1 : 0)}");

    /// <summary>What a marker says; one from before 1.1.2 has only the time.</summary>
    public static Session ReadMarker(string text)
    {
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        string Line(int i) => i < lines.Length ? lines[i].Trim() : "";
        DateTime? start = DateTime.TryParse(Line(0), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : null;
        if (start is DateTime s && s.Kind == DateTimeKind.Utc) start = s.ToLocalTime();
        int? pid = int.TryParse(Line(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p) && p > 0 ? p : null;
        var version = System.Text.RegularExpressions.Regex.IsMatch(Line(2), @"^[0-9A-Za-z.+-]{1,40}$") ? Line(2) : null;
        CrashReport.Context ctx = null;
        if (Line(3).Split('|') is [var screen, var cs2, var prot] && (cs2 is "0" or "1") && (prot is "0" or "1"))
            ctx = new CrashReport.Context(System.Text.RegularExpressions.Regex.IsMatch(screen, "^[a-z]{1,12}$") ? screen : null, cs2 == "1", prot == "1");
        return new Session(start, pid, version, ctx);
    }

    /// <summary>1.1.2: a crash report's text, kept in crash.txt too (the Log page's Save bug report takes that file).</summary>
    public static void Note(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            lock (Lock)
            {
                var path = Paths.NoLink(Paths.File("crash.txt"));
                var old = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "";
                var all = old + $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [report] {AppInfo.Version}{Environment.NewLine}{text.Replace("\n", Environment.NewLine)}{Environment.NewLine}{Environment.NewLine}";
                if (all.Length > 64_000) all = all[^64_000..];
                System.IO.File.WriteAllText(path, all);
            }
        }
        catch { }
    }

    /// <summary>
    /// The session closes normally: the marker goes. Only this process's own marker (by its pid): after an update the new copy may already
    /// have written its own, and a crash of that one must still be seen. Called before the single-instance lock is let go for an update
    /// (MainWindow.PrepareExitForUpdate), so the new copy doesn't find this one's marker and ask about a crash that never happened.
    /// </summary>
    public static void Ended() => Ended(Marker, Environment.ProcessId);

    public static void Ended(string marker, int pid)
    {
        try
        {
            var path = Paths.NoLink(marker);
            if (System.IO.File.Exists(path) && ReadMarker(System.IO.File.ReadAllText(path)).Pid is int other && other != pid) return;
            _marked = false;   // no state change writes it back while the app closes
            // An antivirus or a backup reading it for a moment: tried again for about half a second, or the next start says this one
            // didn't close normally
            for (var i = 0; ; i++)
            {
                try { System.IO.File.Delete(path); return; }
                catch (IOException) when (i < 5) { Thread.Sleep(100); }
            }
        }
        catch { }
    }

    /// <summary>The update couldn't start the new copy and this one keeps running: its marker goes back.</summary>
    public static void Resume()
    {
        if (_start == default) return;
        try { WriteMarker(Marker, MarkerText(_start, Environment.ProcessId, AppInfo.Version, _written)); _marked = true; } catch { }
    }
}

public enum LogLevel { Info, Ok, Warn, Error }

public sealed class LogEntry : Observable
{
    string _shown;
    public DateTime Time { get; init; }
    public LogLevel Level { get; init; }
    public string Text { get; init; }
    /// <summary>What the Log page shows: the text, or the text with the home IP and logins covered (Hide logins).</summary>
    public string Shown { get => _shown ?? Text; set => Set(ref _shown, value); }
    public string TimeText => Time.ToString("HH:mm:ss");
}

public static class Log
{
    public static event Action<LogEntry> Added;
    static readonly object Lock = new();

    public static void Info(string t) => Write(LogLevel.Info, t);
    public static void Ok(string t) => Write(LogLevel.Ok, t);
    public static void Warn(string t) => Write(LogLevel.Warn, t);
    public static void Error(string t) => Write(LogLevel.Error, t);

    static readonly HashSet<string> Once = new();

    /// <summary>
    /// A warning for a failure that can come back every few seconds (a background send, a server asked over and over): written once per
    /// <paramref name="key"/> until <see cref="Again"/> (it worked again), so a new kind of failure is still seen. False if it was already.
    /// </summary>
    public static bool WarnOnce(string key, string text)
    {
        lock (Once) if (!Once.Add(key)) return false;
        Warn(text);
        return true;
    }

    /// <summary>The failures under <paramref name="keyPrefix"/> are written again the next time (it worked meanwhile).</summary>
    public static void Again(string keyPrefix)
    {
        lock (Once) Once.RemoveWhere(k => k.StartsWith(keyPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// A notification in the app goes to the log too, unless the code that showed it has just written its own line (on the same thread,
    /// in the last second, usually with more detail) or the same text went in the last few seconds. A line from another thread
    /// (the sync, the Steam watcher) doesn't count.
    /// </summary>
    public static void Notice(LogLevel level, string t)
    {
        var now = DateTime.Now;
        if (now - _wroteHere is var mine && mine >= TimeSpan.Zero && mine < TimeSpan.FromSeconds(1)) return;
        lock (Lock)
        {
            var since = now - _lastAt;
            if (t == _lastText && since >= TimeSpan.Zero && since < TimeSpan.FromSeconds(5)) return;
        }
        Write(level, t);
    }

    /// <summary>When this thread last wrote a line (a repeat counted instead of written counts too: the line is in the log).</summary>
    [ThreadStatic] static DateTime _wroteHere;

    // The same line again within a minute (an error on every 5 s tick) is counted, not written again: one line says how many.
    static string _lastText;
    static LogLevel _lastLevel;
    static DateTime _lastAt;
    static int _repeats;
    static bool _aged;
    /// <summary>The log file keeps about this long: older lines go to .old and then away.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(14);
    /// <summary>Past this size the log file becomes .old (the one before goes): the two together stay under twice this.</summary>
    public const long MaxBytes = 2_000_000;

    static void Write(LogLevel level, string text)
    {
        // The line shows the app's clock (stopped in the demo); the repeat and notice rules measure real time
        var now = DateTime.Now;
        var e = new LogEntry { Time = AppClock.Now, Level = level, Text = text };
        LogEntry repeated = null;
        _wroteHere = now;
        if (Paths.ReadOnly) { Added?.Invoke(e); return; }   // nothing goes to the log file then
        lock (Lock)
        {
            if (text == _lastText && level == _lastLevel && now - _lastAt < TimeSpan.FromMinutes(1) && now >= _lastAt)
            {
                _repeats++;
                _lastAt = now;
                return;
            }
            if (_repeats > 0) repeated = new LogEntry { Time = e.Time, Level = _lastLevel, Text = RepeatedText(_lastText, _repeats) };
            _lastText = text; _lastLevel = level; _lastAt = now; _repeats = 0;
            try
            {
                var path = Paths.File("registo.log");
                if (!_aged) { _aged = true; Paths.NoLink(path); Paths.NoLink(path + ".old"); AgeOut(path); }
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    Paths.NoLink(path);
                    Paths.NoLink(path + ".old");
                    System.IO.File.Move(path, path + ".old", true);
                }
                var lines = repeated != null ? Line(repeated) : "";
                Paths.AppendNoLink(path, lines + Line(e));
            }
            catch { }
        }
        if (repeated != null) Added?.Invoke(repeated);
        Added?.Invoke(e);
    }

    /// <summary>
    /// The line that counts a repeat. "The line above" pointed the wrong way on the Log page, which shows the newest
    /// first (the file has it right): the line names the start of the text it counts instead, so it reads the same in both. English,
    /// like every Log line.
    /// </summary>
    public static string RepeatedText(string text, int repeats)
    {
        var t = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (t.Length > 60) t = t[..60].TrimEnd() + "…";
        return $"(\"{t}\" repeated {Fmt.CountEn(repeats, "more time")})";
    }

    // Invariant: FirstLineAt reads this date back, and a Windows in Finnish writes "14.30.05", one in Thai the year 2569
    static string Line(LogEntry e) => $"{e.Time.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)} [{e.Level}] {e.Text}{Environment.NewLine}";

    /// <summary>Once per start: the file goes to .old when it began more than <see cref="Keep"/> ago, and an .old that old goes away.</summary>
    public static void AgeOut(string path)
    {
        try
        {
            var old = path + ".old";
            if (System.IO.File.Exists(old) && Fmt.Stale(System.IO.File.GetLastWriteTime(old), Keep)) System.IO.File.Delete(old);
            if (FirstLineAt(path) is DateTime first && Fmt.Stale(first, Keep)) System.IO.File.Move(path, old, true);
        }
        catch { }
    }

    static DateTime? FirstLineAt(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        using var r = new StreamReader(path);
        var line = r.ReadLine();
        return line != null && line.Length >= 19 && DateTime.TryParseExact(line[..19], "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : null;
    }

    /// <summary>
    /// Settings > Delete log files: the file and its .old, and the crash file. Also the names of the ones still
    /// there afterwards (open in another program, no access), so the app never says they were deleted while one is left.
    /// <paramref name="dir"/>: SRT_Dados (null), or a folder of the tests.
    /// </summary>
    public static (int Deleted, List<string> Left) DeleteFiles(string dir = null)
    {
        var n = 0;
        var left = new List<string>();
        lock (Lock)
            foreach (var f in new[] { "registo.log", "registo.log.old", "crash.txt" })
            {
                var p = dir == null ? Paths.File(f) : Path.Combine(dir, f);
                try { p = Paths.NoLink(p); if (System.IO.File.Exists(p)) { System.IO.File.Delete(p); n++; } } catch { }
                try { if (System.IO.File.Exists(p)) left.Add(f); } catch { left.Add(f); }
            }
        return (n, left);
    }
}

public sealed record ProcResult(int Code, string Output)
{
    public bool Ok => Code == 0;
}

public static class Proc
{
    /// <summary>
    /// "netsh" and "powershell" always come from System32. The app runs as admin, and a bare name would make
    /// Windows look in the app's own folder first (often Downloads), where anything could be planted.
    /// PowerShell modules are loaded by full path too (Guard.AutoMetricArgs).
    /// </summary>
    static string Resolve(string file)
    {
        if (Path.IsPathRooted(file)) return file;
        var sys = Environment.SystemDirectory;
        if (file.Equals("powershell", StringComparison.OrdinalIgnoreCase)) return Path.Combine(sys, "WindowsPowerShell", "v1.0", "powershell.exe");
        return Path.Combine(sys, file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file : file + ".exe");
    }

    /// <summary>Windows PowerShell's own modules (System32): the only place a PowerShell started by the app loads a module from.</summary>
    public static string WindowsModules => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "Modules");

    public static bool IsPowerShell(string path) =>
        string.Equals(Path.GetFileName(path), "powershell.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every PowerShell the app starts runs as admin. PSModulePath comes from your user environment and starts with your Documents, so a
    /// command PowerShell loads on its own would come from a module there: only Windows' own modules are left, and no execution policy
    /// set in your environment.
    /// </summary>
    public static void SafePowerShell(ProcessStartInfo psi)
    {
        psi.Environment["PSModulePath"] = WindowsModules;
        psi.Environment.Remove("PSExecutionPolicyPreference");
    }

    /// <summary>
    /// The OEM code page Windows' console programs write their messages in when the output goes to the app (850 on a Portuguese
    /// Windows): read as UTF-8, netsh's "Elemento não encontrado" lost its accent. Null if Windows doesn't say which (then UTF-8).
    /// </summary>
    public static Encoding Oem => _oem.Value;

    static readonly Lazy<Encoding> _oem = new(() =>
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding((int)GetOEMCP());
        }
        catch { return null; }
    });

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint GetOEMCP();

    /// <summary>The most characters <see cref="Run"/> keeps of a program's output (stdout and stderr together).</summary>
    public const int MaxOutput = 4 * 1024 * 1024;

    /// <summary>Runs a program with no window and without blocking the UI. Code -2: timed out; -3: more output than <see cref="MaxOutput"/>.</summary>
    /// <param name="setup">1.1.2: changes to the start before it runs (adb: its folder and PATH, Adb.StartIn).</param>
    /// <param name="output">How the program writes its output (<see cref="Oem"/> for netsh's messages); by default UTF-8.</param>
    public static async Task<ProcResult> Run(string file, string args, int timeoutMs = 15000, CancellationToken ct = default, Action<ProcessStartInfo> setup = null,
        Encoding output = null)
    {
        var psi = new ProcessStartInfo(Resolve(file), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = output,
            StandardErrorEncoding = output,
        };
        if (IsPowerShell(psi.FileName)) SafePowerShell(psi);
        setup?.Invoke(psi);
        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var sb = new StringBuilder();
        var outDone = new TaskCompletionSource();
        var errDone = new TaskCompletionSource();
        var full = false;
        // At most MaxOutput characters are kept: past them the program is stopped (a fake adb server, or a device that says it is
        // a phone, sending without end filled the admin process's memory)
        void Add(string line)
        {
            lock (sb)
            {
                if (full) return;
                if (sb.Length + line.Length > MaxOutput) { full = true; try { p.Kill(); } catch { } return; }
                sb.AppendLine(line);
            }
        }
        p.OutputDataReceived += (_, e) => { if (e.Data == null) outDone.TrySetResult(); else Add(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data == null) errDone.TrySetResult(); else Add(e.Data); };
        var exited = new TaskCompletionSource();
        p.Exited += (_, _) => exited.TrySetResult();
        try { p.Start(); }
        catch (Exception ex) { return new ProcResult(-1, ex.Message); }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        // Waits for the process to EXIT, not for the streams to end: adb leaves a background server
        // that inherits the output and never closes it. WaitForExitAsync would wait for it forever.
        var timeout = Task.Delay(timeoutMs, ct);
        if (await Task.WhenAny(exited.Task, timeout) != exited.Task)
        {
            try { p.Kill(); } catch { }
            return new ProcResult(-2, "Timed out: " + Path.GetFileName(file) + " " + args);
        }
        await Task.WhenAny(Task.WhenAll(outDone.Task, errDone.Task), Task.Delay(400));
        lock (sb) return full ? new ProcResult(-3, "Too much output: " + Path.GetFileName(file) + " " + args) : new ProcResult(p.ExitCode, sb.ToString().Trim());
    }
}

/// <summary>A streaming program is open: Hide usernames turns on by itself (Settings > Privacy), so a login never reaches a stream.</summary>
/// <summary>
/// Processes by name in this Windows session only. GetProcessesByName sees every signed-in user's (fast user switching), and an app
/// running as admin can close them: the account switch closed the Steam and CS2 of another user of this PC. A process whose session
/// can't be read is left out.
/// </summary>
public static class SessionProcesses
{
    static readonly Lazy<int> Mine = new(() => { using var me = Process.GetCurrentProcess(); return me.SessionId; });

    /// <summary>This process's Windows session.</summary>
    public static int Current => Mine.Value;

    /// <summary>The items in session <paramref name="mine"/>; one whose session throws is left out.</summary>
    public static List<T> InSession<T>(IEnumerable<T> items, Func<T, int> session, int mine) =>
        (items ?? Enumerable.Empty<T>()).Where(i => { try { return session(i) == mine; } catch { return false; } }).ToList();

    /// <summary>The processes called <paramref name="name"/> in this session. The caller disposes them; the others are disposed here.</summary>
    public static Process[] Named(string name)
    {
        var all = Process.GetProcessesByName(name);
        var mine = InSession(all, p => p.SessionId, Current);
        foreach (var p in all.Except(mine)) p.Dispose();
        return mine.ToArray();
    }

    // One look shared by the questions of one moment. Each look lists every process on the PC (10 to 15 ms with 500 of them,
    // on the window's thread), and the 5 s tick asks whether CS2, Steam and the rest run several times in a row. Inside Reuse()
    // the yes/no questions (Any, AppOpenNow) on this thread share one look for at most ReuseMs; outside, every question looks again.
    [ThreadStatic] static List<(string Name, int Session)> _seen;
    [ThreadStatic] static long _seenAt;
    [ThreadStatic] static int _reuse;

    /// <summary>How long a shared look counts: a question asked later (a nested wait, a slow step) looks again.</summary>
    public const int ReuseMs = 250;

    /// <summary>How many times the processes were listed (the tests count them).</summary>
    public static int Looks { get; private set; }

    /// <summary>The yes/no questions on this thread share one look until the block ends (and for at most <see cref="ReuseMs"/>).</summary>
    public static IDisposable Reuse()
    {
        _reuse++;
        return new ReuseEnd();
    }

    sealed class ReuseEnd : IDisposable
    {
        bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--_reuse <= 0) { _reuse = 0; _seen = null; }
        }
    }

    /// <summary>Every process's name and session: the shared look inside Reuse(), a new one otherwise.</summary>
    static List<(string Name, int Session)> Seen()
    {
        if (_reuse > 0 && _seen != null && Environment.TickCount64 - _seenAt <= ReuseMs) return _seen;
        var all = Process.GetProcesses();
        Looks++;
        var list = new List<(string, int)>(all.Length);
        foreach (var p in all)
        {
            try { list.Add((p.ProcessName, p.SessionId)); } catch { }
            p.Dispose();
        }
        if (_reuse > 0) { _seen = list; _seenAt = Environment.TickCount64; }
        return list;
    }

    /// <summary>The names of every process on the PC (every session), shared inside Reuse().</summary>
    public static IEnumerable<string> AllNames() => Seen().Select(s => s.Name);

    /// <summary>A process called <paramref name="name"/> runs in this session.</summary>
    public static bool Any(string name)
    {
        if (_reuse > 0)
        {
            var mine = Current;
            return Seen().Any(s => s.Session == mine && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        Looks++;
        var ps = Named(name);
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }
}

/// <summary>
/// "Does a process called X run in this session?" asked over and over by one owner (each Steam helper asks it about Steam every
/// 2 s). The processes it found are held by handle: while one of them still runs the answer is yes without listing anything; only
/// when all of them have exited does it list the processes again (<see cref="SessionProcesses.Any"/>'s answer, 7 to 35 ms each on
/// a PC with 500 processes). Not shared between threads.
/// </summary>
public sealed class ProcessAlive : IDisposable
{
    readonly Func<(bool Found, List<Microsoft.Win32.SafeHandles.SafeProcessHandle> Held)> _find;
    List<Microsoft.Win32.SafeHandles.SafeProcessHandle> _held = new();

    /// <summary>How many times it listed the processes (the tests count them).</summary>
    public int Looks { get; private set; }

    public ProcessAlive(string name) : this(() => OpenNamed(name)) { }

    /// <param name="find">Lists: whether one runs, and the handles it could open to them (one it couldn't open is looked for again next time).</param>
    public ProcessAlive(Func<(bool Found, List<Microsoft.Win32.SafeHandles.SafeProcessHandle> Held)> find) { _find = find; }

    public bool Now()
    {
        foreach (var h in _held)
            if (!h.IsClosed && !h.IsInvalid && WaitForSingleObject(h, 0) == WaitTimeout) return true;
        Release();
        Looks++;
        var (found, held) = _find();
        _held = held ?? new();
        return found;
    }

    void Release()
    {
        foreach (var h in _held) h.Dispose();
        _held = new();
    }

    public void Dispose() => Release();

    /// <summary>The processes called <paramref name="name"/> in this session, each opened only to wait on (SYNCHRONIZE).</summary>
    public static (bool Found, List<Microsoft.Win32.SafeHandles.SafeProcessHandle> Held) OpenNamed(string name)
    {
        var held = new List<Microsoft.Win32.SafeHandles.SafeProcessHandle>();
        var ps = SessionProcesses.Named(name);
        foreach (var p in ps)
            using (p)
            {
                var h = OpenProcess(Synchronize, false, (uint)p.Id);
                if (h.IsInvalid) h.Dispose(); else held.Add(h);
            }
        return (ps.Length > 0, held);
    }

    const uint Synchronize = 0x00100000, WaitTimeout = 0x102;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeProcessHandle h, uint ms);
}

public static class Streaming
{
    // OBS Studio (64 and 32 bit) and Streamlabs Desktop. XSplit's process names aren't confirmed yet, so it isn't listed.
    static readonly string[] Names = { "obs64", "obs32", "obs", "Streamlabs OBS", "Streamlabs Desktop" };

    public static bool AppOpen(IEnumerable<string> processNames) =>
        processNames?.Any(p => Names.Contains(p?.Trim(), StringComparer.OrdinalIgnoreCase)) == true;

    /// <summary>Checks the running processes by name only (no handle to any of them).</summary>
    public static bool AppOpenNow()
    {
        try { return AppOpen(SessionProcesses.AllNames()); }
        catch { return false; }
    }
}

public static class Fmt
{
    /// <summary>"27 Oct 21:05": the same on every Windows language, never month/day mix-ups.</summary>
    // The month in the app's language (it was "6 Nov" in every language)
    public static string When(DateTime? t) => t?.ToString("d MMM HH:mm", Loc.Culture) ?? "";

    /// <summary>Older than <paramref name="age"/>, or in the future (the clock was ahead when it was saved): due again.</summary>
    public static bool Stale(DateTime at, TimeSpan age) { var d = AppClock.Now - at; return d >= age || d < TimeSpan.Zero; }

    /// <summary>"1 account", "3 accounts": the right word for the number, never "account(s)".</summary>
    public static string Count(int n, string one, string many = null) => Loc.Lang != "en" && Loc.Plural(n, one) is string p ? p : n == 1 ? "1 " + one : $"{n} {many ?? one + "s"}";
    /// <summary>
    /// <see cref="Count"/> always in English, for the Log (which stays in English). In pt-BR and ru the Log said
    /// "4 Conta Steam on this PC.", only the counted word translated.
    /// </summary>
    public static string CountEn(int n, string one, string many = null) => n == 1 ? "1 " + one : $"{n} {many ?? one + "s"}";

    public static string Ago(DateTime? t)
    {
        if (t == null) return Loc.T("never");
        var d = AppClock.Now - t.Value;
        if (d.TotalSeconds < 60) return Loc.T("just now");
        if (d.TotalMinutes < 60) return Loc.F("{0} min ago", (int)d.TotalMinutes);
        if (d.TotalHours < 24) return Loc.F("{0} h ago", (int)d.TotalHours);
        return Loc.F("{0} d ago", (int)d.TotalDays);
    }

    public static string Left(TimeSpan d)
    {
        if (d.TotalSeconds <= 0) return Loc.T("ended");
        // Two units at most and no zero one ("2 d 0 h" read badly next to "1 h 35 min"): "2 d", "1 d 4 h", "1 h", "1 h 35 min"
        if (d.TotalDays >= 1) return d.Hours == 0 ? Loc.F("{0} d", (int)d.TotalDays) : Loc.F("{0} d {1} h", (int)d.TotalDays, d.Hours);
        if (d.TotalHours >= 1) return d.Minutes == 0 ? Loc.F("{0} h", (int)d.TotalHours) : Loc.F("{0} h {1} min", (int)d.TotalHours, d.Minutes);
        return d.Seconds == 0 && d.Minutes > 0 ? Loc.F("{0} min", d.Minutes) : Loc.F("{0} min {1} s", d.Minutes, d.Seconds.ToString("00"));
    }

    /// <summary>
    /// A name's letter for its avatar: the whole first character as it shows, upper case ("?" for none). The first
    /// UTF-16 unit of "🎮Teste" was half of the emoji, which draws as a broken character.
    /// </summary>
    public static string Initial(string name) =>
        string.IsNullOrEmpty(name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(name).ToUpperInvariant();

    /// <param name="all">1.1.2: every part hidden (Hide usernames, or OBS or Streamlabs open: half an IP is a region on a stream).</param>
    public static string MaskIp(string ip, bool all = false)
    {
        if (string.IsNullOrEmpty(ip)) return "—";
        var p = ip.Split('.');
        return p.Length != 4 ? "•••" : all ? "•••.•••.•••.•••" : $"{p[0]}.{p[1]}.•••.•••";
    }

    // An IPv4 address in a text, not part of a longer dotted number; and a range as the app writes it ("203.0.x.x")
    static readonly System.Text.RegularExpressions.Regex Ipv4InText = new(@"(?<![\w.])\d{1,3}(?:\.\d{1,3}){3}(?!\w|\.\d)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static readonly System.Text.RegularExpressions.Regex RangeInText = new(@"(?<![\w.])\d{1,3}\.\d{1,3}(?=\.x\.x(?!\w))", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Every IPv4 address in <paramref name="text"/> as •••.•••.•••.••• and every range ("203.0.x.x") as •••.•••.x.x: what Hide usernames
    /// leaves of a toast, a notice or a Log line. The phone's IP is where you are on a stream as much as the home one.
    /// </summary>
    public static string MaskIps(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        text = Ipv4InText.Replace(text, m => MaskIp(m.Value, all: true));
        return RangeInText.Replace(text, "•••.•••");
    }

    /// <summary>"3d 4h", "21h", "90m" or just hours ("36").</summary>
    public static TimeSpan? ParseDuration(string text)
    {
        // Counted in minutes as a double and checked before it becomes a TimeSpan ("100000000d" threw OverflowException)
        var minutes = 0.0;
        var any = false;
        // With units, the whole text has to be units ("-2h" was two hours, "1h 30" one hour); anything left over is
        // input it doesn't understand
        const System.Text.RegularExpressions.RegexOptions Opts = System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;
        var trimmed = (text ?? "").Trim();
        if (System.Text.RegularExpressions.Regex.IsMatch(trimmed, "[dhm]", Opts)
            && !System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^(?:[0-9]+(?:[.,][0-9]+)?\s*[dhm]\s*)+$", Opts)) return null;
        // ASCII digits only: \d also takes Arabic-Indic digits ("٢h"), which double.Parse then refused with an
        // exception that closed the Cooldown dialog. Now "٢h" is just input it doesn't understand, like "abc".
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? "", @"([0-9]+(?:[.,][0-9]+)?)\s*(d|h|m)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
        {
            var n = double.Parse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            minutes += n * char.ToLowerInvariant(m.Groups[2].Value[0]) switch { 'd' => 1440, 'h' => 60, _ => 1 };
            any = true;
        }
        if (any && !(minutes <= 3650.0 * 1440)) return null;
        var total = any ? TimeSpan.FromMinutes(minutes) : TimeSpan.Zero;
        // Like the units above: "1.5" and "1,5" are both an hour and a half, whatever the PC's language (no thousands separator)
        if (!any && double.TryParse((text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hours)
            && hours > 0 && hours <= 3650 * 24) { total = TimeSpan.FromHours(hours); any = true; }
        return any && total.TotalMinutes >= 1 && total.TotalDays <= 3650 ? total : null;
    }
}

/// <summary>
/// Small secrets in the JSON files (the Steam Web API key): encrypted with DPAPI for this Windows user, as base64. Another Windows
/// user or another PC can't read them back; then <see cref="Open"/> gives null.
/// </summary>
public static class Secret
{
    static byte[] Entropy(string purpose) => System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(AppIds.SecretPrefix + "/Secret/v1/" + purpose));

    public static string Seal(string plain, string purpose)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        var bytes = Encoding.UTF8.GetBytes(plain);
        try { return Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(bytes, Entropy(purpose), System.Security.Cryptography.DataProtectionScope.CurrentUser)); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    public static string Open(string sealedText, string purpose)
    {
        if (string.IsNullOrEmpty(sealedText)) return null;
        try { return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(sealedText), Entropy(purpose), System.Security.Cryptography.DataProtectionScope.CurrentUser)); }
        catch { return null; }   // another Windows user's, another PC's, damaged or not base64
    }
}
