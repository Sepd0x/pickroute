using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// 1.1.2: why the app closed by itself, as a report the person reads in full and sends (or not) at the next start.
/// <list type="bullet">
/// <item>A .NET error nothing caught (<see cref="Fatal"/>): its type, message, the whole stack and the errors inside it, written at once.</item>
/// <item>A crash .NET can't catch (a native DLL, the stack running out): at the next start, Windows' own record of it for this exe since
/// that session started (Application Error 1000, .NET Runtime 1026): the module that failed and the code.</item>
/// <item>A window that stopped answering (<see cref="HangWatch"/>): where it was; Windows' Application Hang 1002 if it was closed for it.</item>
/// <item>None of these: what Windows' System log says (power loss, a restart) or, with nothing there, that it was ended from outside.</item>
/// </list>
/// Every free text goes through <see cref="Clean"/> (no user folder, account, Steam name, IP, ID or e-mail) before it is saved, shown or
/// sent. Nothing is sent unless the person presses Send; the usage stats (when on) get only the summary, a type and a place.
/// </summary>
public static class CrashReport
{
    /// <summary>The longest report kept or sent (characters); the Worker takes no more.</summary>
    public const int MaxText = 16000;

    // ---------------------------------------------------------------- context

    /// <summary>What the window was doing: the screen open (null when hidden), CS2 open, protection on.</summary>
    public sealed record Context(string Screen, bool Cs2, bool Protected);

    static Func<Context> _from;
    static Context _last;

    /// <summary>The window says how to read its state; read on its own thread only (<see cref="Refresh"/>).</summary>
    public static void ContextFrom(Func<Context> from) { _from = from; Refresh(); }

    /// <summary>On the window's thread (the hang check does it every few seconds): a crash on another thread reads this copy.</summary>
    public static void Refresh()
    {
        try
        {
            if (_from == null) return;
            var c = _from();
            Volatile.Write(ref _last, c);
            Crash.Mark(c);   // into the marker when it changed: a crash that leaves nothing else still says where the app was
        }
        catch { }
    }

    /// <summary>The window's state as last read.</summary>
    public static Context Now => Volatile.Read(ref _last);

    static readonly Lazy<DateTime> Started = new(() => { try { using var p = Process.GetCurrentProcess(); return p.StartTime; } catch { return DateTime.Now; } });

    /// <summary>The time since the app started.</summary>
    public static TimeSpan OpenFor => DateTime.Now - Started.Value;

    /// <summary>Windows' version as the report says it ("10.0.26100, 64-bit").</summary>
    public static string WindowsText()
    {
        var v = Environment.OSVersion.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}, {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}";
    }

    /// <summary>The context lines of a report (English: it is read by whoever fixes the bug).</summary>
    public static string ContextText(Context c, TimeSpan open, string version, string windows) =>
        "App: " + version + "\n"
        + "Windows: " + windows + "\n"
        + "Screen: " + (c?.Screen ?? "none (window hidden or not open yet)") + "\n"
        + "Open for: " + Duration(open) + "\n"
        + "CS2 open: " + (c == null ? "unknown" : c.Cs2 ? "yes" : "no") + "\n"
        + "Protection on: " + (c == null ? "unknown" : c.Protected ? "yes" : "no") + "\n";

    /// <summary>"45 s", "3 min 20 s", "2 h 5 min", "3 days 4 h".</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds} s";
        if (t.TotalHours < 1) return $"{t.Minutes} min {t.Seconds} s";
        if (t.TotalDays < 1) return $"{(int)t.TotalHours} h {t.Minutes} min";
        return $"{(int)t.TotalDays} day{((int)t.TotalDays == 1 ? "" : "s")} {t.Hours} h";
    }

    // ---------------------------------------------------------------- privacy

    /// <summary>
    /// A text for the report without what points to the person: the user folder becomes %USERPROFILE% and the app's folder
    /// &lt;app folder&gt;; then the same masks as the recording build (Rec.Scrub): every IP (v4 and v6), MAC, SteamID, e-mail, API key,
    /// sign-in token, Windows user in a path, and the words given (logins, Steam names, players, the Windows user and the PC's name).
    /// </summary>
    public static string Clean(string text, IEnumerable<string> personal = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        foreach (var (dir, name) in new[] { (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%"), (SafeAppDir(), "<app folder>") })
        {
            var d = dir?.TrimEnd('\\', '/');
            if (!string.IsNullOrEmpty(d) && d.Length > 3) text = text.Replace(d, name, StringComparison.OrdinalIgnoreCase);
        }
        text = Extra.Replace(text, Rec.Mask);
        // K1 (1.1.2): the profile folder's own name (it isn't always the user name: joao.silva, joao_000, a profile outside \Users) and the
        // network domain the PC is in
        var words = (personal ?? Enumerable.Empty<string>()).Concat(new[] { Environment.UserName, Environment.MachineName, Environment.UserDomainName,
            ProfileFolderName(), DnsDomain() });
        return Rec.Scrub(text, words.ToList());
    }

    /// <summary>
    /// K1 (1.1.2): what else in a real error points to the person or the place: a company's OneDrive folder name, the Windows user in a
    /// file:/// path, a network share's server, a Windows account SID, a user name and password in a URL, and a PC's or server's name on a
    /// home or company network (.local, .lan, .home, .internal, .localdomain, .corp).
    /// </summary>
    static readonly Regex Extra = new(
        @"(?<=OneDrive - )[^\\/\r\n""']+" +
        @"|(?<=[/]Users/)[^/""'\r\n]+" +
        @"|(?<=(?<![\w\\])\\\\)(?![?.]\\)[^\\/\s""']+" +
        @"|S-1-5-21(?:-\d+){3,4}" +
        @"|(?<=://)[^/\s:@]+:[^/\s@]+(?=@)" +
        @"|(?<![\w.-])[\w-]+(?:\.[\w-]+)*\.(?:local|lan|home|internal|localdomain|corp)(?![\w.-])",
        RegexOptions.CultureInvariant);

    internal static string ProfileFolderName()
    {
        try { return Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\', '/')); } catch { return null; }
    }

    internal static string DnsDomain()
    {
        try { return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName; } catch { return null; }
    }

    static string SafeAppDir() { try { return Paths.AppDir; } catch { return null; } }

    static string Cap(string s, int max) => s == null ? "" : s.Length <= max ? s : s[..max] + "\n(cut at " + max + " characters)";

    // ---------------------------------------------------------------- .NET errors

    static readonly Regex DllQuoted = new(@"'([^'\r\n]{1,260})'", RegexOptions.CultureInvariant);

    /// <summary>The file name of a DLL that couldn't be loaded (DllNotFoundException, also inside other errors), without its folder, or null.</summary>
    public static string DllName(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is DllNotFoundException d && DllQuoted.Match(d.Message ?? "") is { Success: true } m)
            {
                var name = Regex.Replace(m.Groups[1].Value.Split('\\', '/')[^1], @"[^A-Za-z0-9_.-]", "");
                return name.Length is > 0 and <= 64 ? name : null;
            }
            if (e is AggregateException a)
                foreach (var inner in a.InnerExceptions)
                    if (!ReferenceEquals(inner, e.InnerException) && DllName(inner) is string n) return n;
        }
        return null;
    }

    /// <summary>A report waiting for the person's answer (crash-report.json in SRT_Dados).</summary>
    public sealed class Pending
    {
        /// <summary>dotnet, native, hang or unclean.</summary>
        public string Kind { get; set; }
        /// <summary>One line, English: what happened.</summary>
        public string Title { get; set; }
        /// <summary>"type@place", what the usage stats get (see <see cref="Telemetry.Summary"/>).</summary>
        public string Summary { get; set; }
        /// <summary>The whole report, already cleaned.</summary>
        public string Text { get; set; }
        public string App { get; set; }
        public DateTime Time { get; set; }
        /// <summary>Made at a start from what the last session left (the next start doesn't make it again).</summary>
        public bool Composed { get; set; }
    }

    /// <summary>The report of a .NET error that closes the app.</summary>
    public static Pending ForException(Exception ex, Context c, TimeSpan open, string version, string windows, DateTime now)
    {
        var (type, at) = Telemetry.ErrorKey(ex, "Fatal_");
        var inner = ex.GetBaseException().GetType().FullName;
        var dll = DllName(ex);
        var title = $"Pickroute closed because of an error in its code that nothing caught ({inner})." + (dll != null ? $" The DLL it couldn't load: {dll}." : "");
        var text = Head(now, title) + ContextText(c, open, version, windows) + "\nThe error (type, message, where in the code, and the errors inside it):\n"
            + Clean(Cap(ex.ToString(), MaxText - 2000));
        return new Pending { Kind = "dotnet", Title = title, Summary = type + "@" + at, Text = Cap(text, MaxText), App = version, Time = now };
    }

    static string Head(DateTime when, string title) => $"Pickroute crash report\nWhen: {when:yyyy-MM-dd HH:mm} (local time)\nWhat happened: {title}\n\n";

    /// <summary>
    /// AppDomain.UnhandledException: the report written at once, before the process ends. Its text is cleaned again with the
    /// accounts' names before it is shown at the next start.
    /// </summary>
    public static void Fatal(Exception ex)
    {
        if (ex == null) return;
        try { Save(ForException(ex, Now, OpenFor, AppInfo.Version, WindowsText(), DateTime.Now)); } catch { }
    }

    static string PendingFile => Paths.File(AppIds.Files.CrashPending);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Writes the report waiting for an answer (one at a time: a newer one replaces it).</summary>
    public static void Save(Pending p, string file = null)
    {
        file ??= PendingFile;
        System.IO.File.WriteAllText(Paths.NoLink(file), JsonSerializer.Serialize(p, Json), new UTF8Encoding(false));
    }

    /// <summary>The report waiting for an answer, or null.</summary>
    public static Pending Load(string file = null)
    {
        file ??= PendingFile;
        try { return System.IO.File.Exists(file) ? JsonSerializer.Deserialize<Pending>(System.IO.File.ReadAllText(file)) : null; } catch { return null; }
    }

    /// <summary>The person answered (Send or Don't send): the report is gone from SRT_Dados (crash.txt keeps its line).</summary>
    public static void Forget(string file = null)
    {
        try { System.IO.File.Delete(Paths.NoLink(file ?? PendingFile)); } catch { }
    }

    // ---------------------------------------------------------------- Sent only once it gets there (A7, 1.1.2)

    /// <summary>A report the person chose to Send: exactly what they saw, kept until the server has it.</summary>
    public sealed class Outgoing
    {
        public string Body { get; set; }
        public int Tries { get; set; }
        public DateTime Time { get; set; }
    }

    /// <summary>How many times a report is tried (the Send itself and the next starts), and for how long after the Send.</summary>
    public const int MaxTries = 3;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    static string OutboxFile => Paths.File(AppIds.Files.CrashOutbox);

    /// <summary>
    /// Send: the report is kept in SRT_Dados before it goes (one at a time: a newer Send replaces it). False when it couldn't be kept
    /// (a folder the app writes nothing in): then it is sent once, as before.
    /// </summary>
    public static bool Queue(string body, DateTime now, string file = null)
    {
        if (file == null && Paths.ReadOnly) return false;
        try { lock (OutboxGate) WriteOutgoing(new Outgoing { Body = body, Time = now }, file ?? OutboxFile); return true; }
        catch { return false; }
    }

    // The kept report is read, counted and removed under this lock: a Send (Queue) while an earlier report is on its way can't be
    // overwritten by that one's try count, nor removed when that one gets there
    static readonly object OutboxGate = new();

    /// <summary>The same kept report: its text and the time of its Send (a newer Send has another).</summary>
    static bool Same(Outgoing a, Outgoing b) => a != null && b != null && a.Body == b.Body && a.Time == b.Time;

    static void WriteOutgoing(Outgoing o, string file) =>
        System.IO.File.WriteAllText(Paths.NoLink(file), JsonSerializer.Serialize(o, Json), new UTF8Encoding(false));

    public static Outgoing LoadOutgoing(string file = null)
    {
        file ??= OutboxFile;
        try { return System.IO.File.Exists(file) ? JsonSerializer.Deserialize<Outgoing>(System.IO.File.ReadAllText(file)) : null; } catch { return null; }
    }

    /// <summary>Still worth a try: fewer than <see cref="MaxTries"/> tries and less than <see cref="MaxAge"/> since the Send.</summary>
    public static bool RetryDue(Outgoing o, DateTime now) =>
        o != null && !string.IsNullOrEmpty(o.Body) && o.Tries < MaxTries && now - o.Time < MaxAge && now >= o.Time.AddMinutes(-5);

    /// <summary>
    /// Sends the kept report (right after Send, and once at each start): gone from SRT_Dados when the server has it, or when it ran out
    /// of tries or time. True: sent now. False: not sent (kept for the next start while it is still due). Null: nothing was kept.
    /// Only the report it sent leaves the disk: one Sent while it was on its way stays for its own send.
    /// </summary>
    public static async Task<bool?> SendQueued(Func<string, Task<bool>> send, DateTime now, string file = null)
    {
        file ??= OutboxFile;
        Outgoing o;
        lock (OutboxGate)
        {
            o = LoadOutgoing(file);
            if (o == null) { if (System.IO.File.Exists(file)) ForgetOutgoing(file); return null; }
            if (!RetryDue(o, now)) { ForgetOutgoing(file); return false; }
            o.Tries++;
            try { WriteOutgoing(o, file); } catch { }   // counted before it goes: a crash while sending still uses up a try
        }
        bool ok;
        try { ok = await send(o.Body).ConfigureAwait(false); } catch { ok = false; }
        if (ok || !RetryDue(o, now))
            lock (OutboxGate)
                if (Same(o, LoadOutgoing(file))) ForgetOutgoing(file);
        return ok;
    }

    static void ForgetOutgoing(string file)
    {
        try { System.IO.File.Delete(Paths.NoLink(file)); } catch { }
    }

    // ---------------------------------------------------------------- Windows' records

    /// <summary>One record from Windows' Event Log: its log, source, ID, time (local) and data fields.</summary>
    public sealed record WinEvent(string Log, string Provider, int Id, DateTime Time, IReadOnlyList<object> Data);

    const string AppQuery = "*[System[Provider[@Name='Application Error' or @Name='.NET Runtime' or @Name='Application Hang'] and (EventID=1000 or EventID=1026 or EventID=1002) and TimeCreated[@SystemTime>='{0}']]]";
    const string SysQuery = "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power' or @Name='EventLog' or @Name='User32' or @Name='Microsoft-Windows-WER-SystemErrorReporting'] and (EventID=41 or EventID=6008 or EventID=1074 or EventID=6006 or EventID=6005 or EventID=1001) and TimeCreated[@SystemTime>='{0}']]]";

    /// <summary>
    /// The records that can say why a session ended, from <paramref name="since"/> on: in Application, crashes and hangs of any program
    /// (filtered to this app by <see cref="Explain"/>); in System, power loss, restarts, shutdowns and blue screens. Never throws.
    /// </summary>
    public static List<WinEvent> ReadEvents(DateTime since)
    {
        var list = new List<WinEvent>();
        var at = since.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        foreach (var (log, query) in new[] { ("Application", AppQuery), ("System", SysQuery) })
        {
            try
            {
                using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, string.Format(CultureInfo.InvariantCulture, query, at)));
                for (var i = 0; i < 200; i++)
                {
                    using var e = reader.ReadEvent();
                    if (e == null) break;
                    list.Add(new WinEvent(log, e.ProviderName, e.Id, e.TimeCreated ?? DateTime.MinValue, e.Properties.Select(p => p.Value).ToList()));
                }
            }
            catch (Exception ex) { Log.Warn($"Couldn't read Windows' {log} log for the crash report: {ex.Message}"); }
        }
        return list;
    }

    static string Field(WinEvent e, int i) => i < e.Data.Count ? Convert.ToString(e.Data[i], CultureInfo.InvariantCulture) ?? "" : "";

    static int? FieldInt(WinEvent e, int i)
    {
        if (i >= e.Data.Count || e.Data[i] == null) return null;
        var o = e.Data[i];
        if (o is int n) return n;
        if (o is uint u) return (int)u;
        var s = Convert.ToString(o, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h)) return h;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    static readonly Dictionary<string, string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["c0000005"] = "access violation: code read or wrote memory it shouldn't",
        ["c00000fd"] = "stack overflow",
        ["c0000409"] = "fast fail or a broken stack (the program or .NET stopped itself)",
        ["c0000374"] = "heap corruption",
        ["c0000602"] = "fast fail (stopped itself)",
        ["e0434352"] = ".NET exception",
        ["c000041d"] = "error inside a Windows callback",
        ["c0000135"] = "a DLL wasn't found",
        ["c0000142"] = "a DLL couldn't start",
        ["80000003"] = "breakpoint",
    };

    /// <summary>The exception code as 8 hex digits, lower case ("0xC0000005" and "c0000005" are the same), or null.</summary>
    public static string Code(string raw)
    {
        var s = (raw ?? "").Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return Regex.IsMatch(s, "^[0-9A-Fa-f]{1,8}$") ? s.PadLeft(8, '0').ToLowerInvariant() : null;
    }

    static string FileName(string s) => Regex.Replace((s ?? "").Split('\\', '/')[^1], @"[^A-Za-z0-9_.-]", "");

    /// <summary>The type of what ended the process in a .NET Runtime 1026 text: StackOverflow, FailFast, or the exception's type name.</summary>
    public static string RuntimeType(string text)
    {
        text ??= "";
        if (Regex.IsMatch(text, @"terminated due to (a )?stack overflow", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "StackOverflow";
        if (Regex.IsMatch(text, @"requested process termination|FailFast", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "FailFast";
        var m = Regex.Match(text, @"Exception Info:\s*(?:[\w.]+\.)?(\w+)(?=:|\s|$)");
        return m.Success ? m.Groups[1].Value : "Runtime";
    }

    /// <summary>
    /// The report of the session that didn't close, from what it left (a .NET error's report, the stuck window's note) and Windows'
    /// records since it started. Null when there is nothing to say. <see cref="Pending.Kind"/> "unclean" is said in the Log and the
    /// stats only: there is no error to send.
    /// </summary>
    /// <param name="exeNames">This app's exe names ("CS2IPChanger.exe", "Pickroute.exe").</param>
    public static Pending Explain(Pending dotnet, HangWatch.Note hang, IReadOnlyList<WinEvent> events, Crash.Session last,
        IEnumerable<string> exeNames, DateTime now, string version, string windows)
    {
        if (dotnet != null) return dotnet;
        var lastStart = last?.Start;
        var lastPid = last?.Pid;
        var since = (lastStart ?? now.AddDays(-2)).AddMinutes(-1);
        var names = new HashSet<string>(exeNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var ours = (events ?? Array.Empty<WinEvent>()).Where(e => e.Time >= since).OrderBy(e => e.Time).ToList();
        bool Mine(WinEvent e, int pidField) => names.Contains(FileName(Field(e, 0))) && (lastPid == null || FieldInt(e, pidField) is not int p || p == lastPid);
        // A marker that couldn't be read says neither when that session started nor which process it was: a crash record of the last
        // two days could be another copy's, or one already asked about. Then only what that session left itself and the System log count.
        var known = lastStart != null || lastPid != null;
        var native = known ? ours.LastOrDefault(e => e.Log == "Application" && e.Provider == "Application Error" && e.Id == 1000 && Mine(e, 8)) : null;
        var runtime = known ? ours.LastOrDefault(e => e.Log == "Application" && e.Provider == ".NET Runtime" && e.Id == 1026
            && Regex.Match(Field(e, 0), @"^Application:\s*(\S+)") is { Success: true } m && names.Contains(FileName(m.Groups[1].Value))) : null;
        var hung = known ? ours.LastOrDefault(e => e.Log == "Application" && e.Provider == "Application Hang" && e.Id == 1002 && Mine(e, 2)) : null;
        var when = native?.Time ?? runtime?.Time ?? hung?.Time ?? hang?.Since ?? lastStart ?? now;
        // The state the window was last seen in: the stuck window's note, or the marker (written at each change of screen, CS2 or protection)
        var context = hang != null ? ContextText(new Context(hang.Screen, hang.Cs2, hang.Protected), hang.Open, hang.App ?? last?.Version ?? version, windows)
            : last?.Context != null && lastStart is DateTime s0 ? ContextText(last.Context, when - s0, last.Version ?? version, windows)
            : $"App: {last?.Version ?? version}\nWindows: {windows}\n" + (lastStart is DateTime s1 && when > s1 ? $"Open for: {Duration(when - s1)}\n" : "");
        var runtimeText = runtime == null ? "" : "\nWindows' .NET Runtime record (event 1026):\n" + Clean(Cap(Field(runtime, 0), MaxText - 3000)) + "\n";

        if (native != null)
        {
            var code = Code(Field(native, 6)) ?? "unknown";
            var module = FileName(Field(native, 3));
            if (module.Length == 0) module = "unknown";
            var title = $"Pickroute stopped in native code: module {module}, code 0x{code}" + (Codes.TryGetValue(code, out var what) ? $" ({what})." : ".");
            var details = $"Windows' Application Error record (event 1000):\nModule: {module}\nModule version: {Regex.Replace(Field(native, 4), @"[^0-9.]", "")}\n"
                + $"Code: 0x{code}\nOffset: 0x{Regex.Replace(Field(native, 7), "[^0-9A-Fa-f]", "").TrimStart('0').PadLeft(1, '0')}\nApp version in the record: {Regex.Replace(Field(native, 1), @"[^0-9.]", "")}\n";
            return Made("native", title, $"Fatal_Native_{code}@{module}", Head(when, title) + context + "\n" + details + runtimeText + HangText(hang), version, when);
        }
        if (runtime != null)
        {
            var type = RuntimeType(Field(runtime, 0));
            var title = type == "StackOverflow" ? "Pickroute closed: the stack ran out (stack overflow), so .NET ended it before the app could write anything."
                : $"Pickroute closed: .NET ended it ({type}) before the app could write anything.";
            return Made("native", title, $"Fatal_{type}@unknown", Head(when, title) + context + runtimeText + HangText(hang), version, when);
        }
        if (hung != null || hang != null)
        {
            var closedBy = hung != null ? "Windows closed it for not responding (Close the program)" : "then it was closed from outside (Task Manager, another program or Windows)";
            var secs = hang?.Seconds ?? 0;
            var title = $"The window stopped responding{(secs > 0 ? $" for at least {secs} s" : "")}, and {closedBy}.";
            var place = HangWatch.Place(hang);
            return Made("hang", title, $"Hang_{(hung != null ? "closed" : "ended")}@{place}", Head(when, title) + context + HangText(hang)
                + (hung != null ? $"\nWindows' Application Hang record (event 1002) at {hung.Time:HH:mm:ss}.\n" : ""), version, when);
        }
        // Nothing from the app: what Windows says happened to the PC since that session started
        // Only after that session started: a session that opens with Windows starts seconds after the boot's own records
        var sys = ours.Where(e => e.Log == "System" && (lastStart == null || e.Time > lastStart)).ToList();
        string reason, said;
        if (sys.Any(e => e.Id == 1001 && e.Provider == "Microsoft-Windows-WER-SystemErrorReporting")) { reason = "Bugcheck"; said = "Windows stopped with an error (a blue screen) and restarted."; }
        else if (sys.Any(e => (e.Id == 41 && e.Provider == "Microsoft-Windows-Kernel-Power") || (e.Id == 6008 && e.Provider == "EventLog")))
        { reason = "Power"; said = "Windows didn't shut down cleanly: a power loss, the power button held, or the PC stopped responding."; }
        else if (sys.Any(e => (e.Id == 1074 && e.Provider == "User32") || (e.Id == 6006 && e.Provider == "EventLog")))
        { reason = "Shutdown"; said = "Windows was shut down or restarted while Pickroute was open, and it didn't get to close by itself."; }
        else if (sys.Any(e => e.Id == 6005 && e.Provider == "EventLog")) { reason = "Restart"; said = "The PC started again since then, with no record of how it went off."; }
        else { reason = "Ended"; said = "Windows recorded nothing: Pickroute was most likely ended from outside (Task Manager or another program)."; }
        var started = lastStart is DateTime st ? $"Session started: {st:yyyy-MM-dd HH:mm} (local time)\n" : "";
        var state = last?.Context is Context lc ? $"Screen: {lc.Screen ?? "none"}\nCS2 open: {(lc.Cs2 ? "yes" : "no")}\nProtection on: {(lc.Protected ? "yes" : "no")}\n" : "";
        return Made("unclean", "The last session didn't close normally. " + said, $"Unclean_{reason}@windows",
            $"Pickroute report\n{started}What happened: {said}\n\nApp: {last?.Version ?? version}\nWindows: {windows}\n{state}", version, when);
    }

    static Pending Made(string kind, string title, string summary, string text, string version, DateTime when) =>
        new() { Kind = kind, Title = title, Summary = summary, Text = Cap(text, MaxText), App = version, Time = when, Composed = true };

    static string HangText(HangWatch.Note hang) => hang == null ? "" :
        $"\nThe window stopped responding at {hang.Since:HH:mm:ss} and was still stuck {hang.Seconds} s later.\n"
        + $"Where: {hang.Where ?? "unknown"}\n" + (hang.LastClick != null ? $"Last button pressed: {hang.LastClick}\n" : "");

    /// <summary>The report needs the person's answer (a crash or a stuck window; a power loss or a forced end has nothing to send).</summary>
    public static bool Ask(Pending p) => p != null && p.Kind is "dotnet" or "native" or "hang";

    /// <summary>
    /// At the start, after the usage stats are set up: what the last session left, put together once. Its summary goes to the stats
    /// (a .NET crash was already counted when it happened), a line goes to the Log, and the report stays in SRT_Dados until answered.
    /// Off the window's thread (it reads the Event Log). Returns the report to ask about, or null.
    /// </summary>
    public static Pending Collect(bool lastUnclean, Crash.Session last, string file = null, string hangFile = null, Func<DateTime, List<WinEvent>> read = null)
    {
        var pending = Load(file);
        var hang = HangWatch.LoadNote(hangFile);
        HangWatch.ForgetNote(hangFile);
        // The last session closed normally: a report asked about before and not answered yet is asked again (a stuck window's note
        // from a session that then closed normally says nothing more)
        // A .NET error's report written by the session that just ended: its own crash, or a window that couldn't be made at the start
        // (App.OnStartup closes then, normally, so that session isn't an unclean one)
        var fresh = pending?.Composed == true ? null : pending;
        if (!lastUnclean && fresh == null) return pending?.Composed == true && Ask(pending) ? pending : null;
        var now = DateTime.Now;
        var events = fresh == null ? (read ?? ReadEvents)((last?.Start ?? now.AddDays(-2)).AddMinutes(-1)) : new List<WinEvent>();
        var exe = new[] { Path.GetFileName(Environment.ProcessPath ?? "") }.Concat(AppIds.ProcessNames(null).Select(n => n + ".exe"));
        var report = Explain(fresh, hang, events, last, exe, now, AppInfo.Version, WindowsText());
        if (report == null) return null;
        if (!report.Composed)
        {
            // The .NET crash's own report: counted by the stats when it happened, said here once
            report.Composed = true;
            Log.Warn("The last session closed because of an error: " + report.Title + " The report is in the question at the start and in crash.txt.");
        }
        else
        {
            Log.Warn(report.Title + (Ask(report) ? " The report is in the question at the start and in crash.txt." : ""));
            if (report.Summary?.Split('@', 2) is [var type, var at]) Telemetry.Summary(type, at);
            if (report.Summary?.StartsWith("Fatal_", StringComparison.Ordinal) == true) Telemetry.Count("crash");
        }
        Crash.Note(report.Text);
        if (Ask(report))
        {
            // Kept until answered; a folder that can't be written still gets the question now
            try { Save(report, file); } catch (Exception ex) { Log.Warn("The crash report couldn't be kept in SRT_Dados: " + ex.Message); }
            return report;
        }
        return pending?.Composed == true && Ask(pending) ? pending : null;   // nothing to send this time: an older question not answered stays
    }

    /// <summary>What goes to POST /v1/crash when the person presses Send: the version, the kind, the summary and the text, no install ID.</summary>
    public static string Body(Pending p, string text) => JsonSerializer.Serialize(new
    {
        v = 1,
        app = Updater.Clean(p.App ?? AppInfo.Version),
        kind = p.Kind,
        summary = p.Summary ?? "",
        text = Cap(text ?? "", MaxText),
    });
}
