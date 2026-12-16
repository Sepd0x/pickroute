using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// The form on the Log page (Report a problem): a problem or an idea in your own words and, when ticked, the same .zip as Save bug
/// report, sent to the project's server (worker/stats/src/feedback.js, POST /v1/feedback). Only the developer reads it. Nothing goes
/// out until you press Send on the form's second step, which shows every field and every file first. Works with the usage stats off:
/// it carries its own random ID (feedback.json), never the usage stats or the ideas one, and the server keeps only a hash of it with
/// the day, and a short hash of the sender's address with the day, both for the daily limit and gone the next day. No IP, name or
/// account in a report. Off in the demo and the recording build.
/// </summary>
public static partial class Feedback
{
    public const int Min = 10, MaxText = 4000;
    /// <summary>The most the .zip may be, the server's FEEDBACK_ZIP (what its free plan reads and decodes within one request's CPU).</summary>
    public const int MaxZip = 1_000_000;
    public static readonly string[] Kinds = { "problem", "idea" };

    /// <summary>How much of each log goes in the form's .zip, from its end: the first that fits <see cref="MaxZip"/>.</summary>
    public static readonly long[] Tails = { 2 << 20, 1 << 20, 512 << 10, 256 << 10, 96 << 10, 32 << 10 };

    public sealed class Local
    {
        public string Id { get; set; }
        /// <summary>1.2.4: the reports sent from this PC that can get an answer (FeedbackReplies.cs), newest first.</summary>
        public List<Sent> Sent { get; set; } = new();
        /// <summary>1.2.4: the UTC day the app last asked for answers (yyyy-MM-dd): once a day at most.</summary>
        public string Asked { get; set; }
    }

    static string Server =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_FEEDBACK_URL") is { Length: > 0 } local ? local.TrimEnd('/') : Updater.WorkerBase;
#else
        Updater.WorkerBase;
#endif
    public static string Url => Server + "/v1/feedback";

    /// <summary>Tests only: takes the place of the network (URL, body) and gives back the status and the answer.</summary>
    public static Func<string, string, Task<(int Status, string Body)>> TestHttp;

    static string _file;
    /// <summary>Tests only: where feedback.json is.</summary>
    public static string File_ { get => _file ?? Paths.File("feedback.json"); set => _file = value; }
    static readonly object Gate = new();
    public static Local Load() { lock (Gate) return Store.Load(File_, () => new Local()); }

    static readonly Regex IdShape = new("^[0-9a-f]{32}$", RegexOptions.Compiled);

    /// <summary>The form's ID, made and saved the first time something is sent, never before.</summary>
    static string IdFor()
    {
        lock (Gate)
        {
            var l = Store.Load(File_, () => new Local());
            if (IdShape.IsMatch(l.Id ?? "")) return l.Id;
            l.Id = Guid.NewGuid().ToString("N");
            Store.Save(File_, l);
            return l.Id;
        }
    }

    static string _unsavedId;
    /// <summary>
    /// <see cref="IdFor"/>, and when feedback.json can't be read or written (a full disk, a file another program holds) an ID kept
    /// only while the app is open: the report still goes, and the form is never left waiting on a file.
    /// </summary>
    static string IdOrUnsaved()
    {
        try { return IdFor(); }
        catch (Exception ex)
        {
            Log.Warn("Report a problem: couldn't save the form's ID (" + ex.Message + "); this report goes with one kept until the app closes.");
            lock (Gate) return _unsavedId ??= Guid.NewGuid().ToString("N");
        }
    }

    // Control and direction characters other than the line break and the tab (the server refuses them)
    static readonly Regex Hidden = new(@"[^\S\n\t ]|[\p{Cc}\p{Cf}\p{Zl}\p{Zp}-[\n\t]]", RegexOptions.Compiled);
    static readonly Regex NotLetter = new(@"[^\p{L}\p{N}]", RegexOptions.Compiled);
    static readonly Regex ManyLines = new(@"\n{3,}", RegexOptions.Compiled);

    /// <summary>
    /// What you typed as it goes: line breaks kept, other control characters out, the same masks as the .zip (the home IP as
    /// home-ip; logins, Steam names, IDs and e-mails as (hidden)), at most <see cref="MaxText"/> characters. Why: null or "short"
    /// (fewer than <see cref="Min"/> letters and digits).
    /// </summary>
    public static (string Text, string Why) Clean(string raw, IEnumerable<string> hide = null, IEnumerable<string> personal = null)
    {
        var t = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (t.Length > MaxText * 2) t = t[..(MaxText * 2)];
        try { t = t.Normalize(NormalizationForm.FormC); } catch (ArgumentException) { }
        t = Hidden.Replace(t, m => m.Value is "\n" or "\t" ? m.Value : " ");
        t = Report.Clean(t, hide, personal);
        t = ManyLines.Replace(t, "\n\n").Trim();
        if (t.Length > MaxText) t = PlainText.Cut(t, MaxText).TrimEnd();
        return (t, NotLetter.Replace(t, "").Length < Min ? "short" : null);
    }

    /// <summary>Windows' version as the server takes it: 10.0.26100.</summary>
    public static string Windows => $"{Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor}.{Environment.OSVersion.Version.Build}";
    static string App => Updater.Clean(AppInfo.Version.Split('+')[0]);

    /// <summary>
    /// The request's body: the form's ID, the app's and Windows' versions, the kind, the text and the .zip in base64 (when ticked). The
    /// .zip goes as bytes, which the serializer writes as plain base64: as a string its every plus sign became six characters (u002B
    /// escaped), and a .zip near <see cref="MaxZip"/> made a body over the server's FEEDBACK_BODY.
    /// </summary>
    public static string Body(string id, string app, string kind, string text, string win, byte[] zip, string token = null, string contact = null)
    {
        var b = new Dictionary<string, object> { ["v"] = 1, ["id"] = id, ["app"] = app, ["kind"] = kind, ["text"] = text, ["win"] = win };
        if (zip != null) b["zip"] = zip;
        // 1.2.4 (FeedbackReplies.cs): this report's own token, for the developer's answer, and the contact only when you gave one
        if (token != null) b["t"] = token;
        if (token != null && contact != null) b["contact"] = contact;
        return JsonSerializer.Serialize(b);
    }

    /// <summary>The .zip that goes with the form: its bytes, its files and how much of each log went in.</summary>
    public sealed record Attachment(byte[] Bytes, IReadOnlyList<(string Name, long Size)> Files, long Tail);

    /// <summary>
    /// The .zip built with the most of each log that fits <see cref="MaxZip"/> (<see cref="Tails"/>, the largest first). Null when
    /// even the smallest doesn't fit. Each try builds the whole .zip, so a .zip too big says which tails can't fit either and those
    /// are not built: with less of each log the .zip shrinks at most in step (what isn't a log stays), so at tail t it is still about
    /// its size × t / the tail tried. The smallest is always tried.
    /// </summary>
    public static Attachment Fit(Func<long, byte[]> build)
    {
        var fits = long.MaxValue;
        for (var k = 0; k < Tails.Length; k++)
        {
            var tail = Tails[k];
            if (tail > fits && k < Tails.Length - 1) continue;
            var bytes = build(tail);
            if (bytes == null) continue;
            if (bytes.Length <= MaxZip) return new Attachment(bytes, Entries(bytes), tail);
            fits = (long)((double)MaxZip * tail / bytes.Length);
        }
        return null;
    }

    static readonly Regex CopyName = new("^" + Regex.Escape(AppIds.Name) + @"-report-\d{8}-\d{6}\.zip$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// View diagnostic files: the .zip's bytes as a file in <paramref name="dir"/> (the app's data folder), to look inside before
    /// sending. The copies made before go first, so one is left at most; only files with the name this method gives, never a link or
    /// a folder. One that is open elsewhere stays and the new one is written all the same.
    /// </summary>
    public static string SaveCopy(string dir, byte[] zip, DateTime now)
    {
        try
        {
            foreach (var old in Directory.GetFiles(dir, AppIds.Name + "-report-*.zip"))
                if (CopyName.IsMatch(Path.GetFileName(old)))
                    try { SafeFile.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var path = Path.Combine(dir, $"{AppIds.Name}-report-{now:yyyyMMdd-HHmmss}.zip");
        SafeFile.WriteExport(path, zip);
        return path;
    }

    /// <summary>The files in a .zip and their size once opened, in its order.</summary>
    public static List<(string Name, long Size)> Entries(byte[] zip)
    {
        using var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        return z.Entries.Select(e => (e.FullName, e.Length)).ToList();
    }

    /// <summary>A size as the form says it: 980 bytes, 412 KB, 1.4 MB.</summary>
    public static string Size(long n) => n < 1000 ? $"{n} bytes" : n < 1_000_000 ? $"{Math.Max(1, (int)Math.Round(n / 1000.0))} KB"
        : (n / 1_000_000.0).ToString("0.0 MB", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The second step's list, in English as it goes: every field of the request, then every file in the .zip with its size.</summary>
    public static string Preview(string kind, string text, string win, Attachment zip, string contact = null)
    {
        var sb = new StringBuilder();
        sb.Append("Kind: ").AppendLine(kind == "idea" ? "Idea" : "Problem");
        sb.Append("App: ").AppendLine(App);
        sb.Append("Windows: ").AppendLine(win);
        sb.AppendLine("A random ID made for this form (not the usage stats one), kept only as a hash for the daily limit");
        sb.AppendLine("A random token made for this report only, so the app can ask for the developer's reply (the server keeps a hash of it)");
        sb.Append("Contact: ").AppendLine(contact ?? "none");
        sb.AppendLine();
        sb.AppendLine("Your text:");
        sb.AppendLine(text);
        sb.AppendLine();
        if (zip == null) { sb.Append("No .zip."); return sb.ToString(); }
        sb.AppendLine($"The .zip ({Size(zip.Bytes.Length)}, {zip.Files.Count} files):");
        foreach (var (name, size) in zip.Files) sb.AppendLine($"  {name}  ({Size(size)})");
        return sb.ToString().TrimEnd();
    }

    /// <summary>The most the server's answer may be: a word or two of JSON.</summary>
    const int MaxAnswer = 16 * 1024;

    /// <summary>The server's error word in its answer ({ "error": "limit" }), or null.</summary>
    static string ErrorOf(string answer)
    {
        try { using var d = JsonDocument.Parse(answer ?? ""); if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) return e.GetString(); }
        catch (JsonException) { }
        return null;
    }

    /// <summary>
    /// Sends it. Null when the server has it; otherwise an error word: short, big, limit (3 today from this PC), full (the server
    /// takes no more today), busy, offline, server, or contact (<paramref name="contact"/> isn't an e-mail or a Discord name). 1.2.4: it
    /// goes with a token made for this report only, kept in feedback.json when the server has it, so the app can ask for the reply.
    /// </summary>
    public static async Task<string> Send(string kind, string text, string win, byte[] zip, string contact = null, DateTime? now = null)
    {
        if (!Kinds.Contains(kind)) return "server";
        if (zip != null && zip.Length > MaxZip) return "big";
        // 1.2.4: a contact goes only as one (CleanContact), never what was typed when it isn't one
        if (contact != null && (contact = CleanContact(contact)) == null) return "contact";
        try
        {
            var token = NewToken();
            var body = Body(IdOrUnsaved(), App, kind, text, win, zip, token, contact);
            var (status, answer) = await Http(Url, body).ConfigureAwait(false);
            if (status is 200 or 201 or 204) { Remember(token, kind, text, now ?? DateTime.UtcNow); return null; }
            var err = ErrorOf(answer);
            // A server from before 1.2.4 refuses the token and the contact it doesn't know (400, not "short"): the report goes again once
            // without them, so it is never lost, only it can't get a reply in the app
            if (status == 400 && err != "short")
            {
                (status, answer) = await Http(Url, Body(IdOrUnsaved(), App, kind, text, win, zip)).ConfigureAwait(false);
                if (status is 200 or 201 or 204)
                {
                    Log.Info("Report a problem: Pickroute's server is older than this app, so the report went without its token" + (contact != null ? " and your contact" : "")
                        + ": the developer can't reply to it in the app.");
                    return null;
                }
                err = ErrorOf(answer);
            }
            return err is "short" or "big" or "limit" or "full" or "busy" ? err : status == 413 ? "big" : status == 429 ? "busy" : "server";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { return "offline"; }
    }

    /// <summary>
    /// POSTs the JSON and reads the answer up to <paramref name="max"/> bytes (MaxAnswer unless said). An answer past that is read no
    /// further and comes back as a 502 with no body: the server's fault, not the connection's.
    /// </summary>
    internal static async Task<(int Status, string Body)> Http(string url, string body, int max = MaxAnswer)
    {
        if (TestHttp != null) return await TestHttp(url, body).ConfigureAwait(false);
        // No redirects (a 307 or 308 would send the text and the .zip again to wherever it points); a slow phone line gets a minute
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true)
            { Timeout = System.Threading.Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = max };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.Name);
        // One clock for all of it, the body too (HttpClient.Timeout stops at the headers when the body is read as a stream), and a line
        // that drops halfway is the same as no line: the callers know HttpRequestException and TaskCanceledException
        using var wait = new CancellationTokenSource(HttpWait);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, wait.Token).ConfigureAwait(false);
            if (resp.Content.Headers.ContentLength > max) return (502, "");
            using var stream = await resp.Content.ReadAsStreamAsync(wait.Token).ConfigureAwait(false);
            using var kept = new MemoryStream();
            var buf = new byte[16 * 1024];
            int n;
            while ((n = await stream.ReadAsync(buf, wait.Token).ConfigureAwait(false)) > 0)
            {
                if (kept.Length + n > max) return (502, "");
                kept.Write(buf, 0, n);
            }
            return ((int)resp.StatusCode, Encoding.UTF8.GetString(kept.GetBuffer(), 0, (int)kept.Length));
        }
        catch (IOException ex) { throw new HttpRequestException("The answer was cut: " + ex.Message, ex); }
        catch (OperationCanceledException ex) when (ex is not TaskCanceledException) { throw new TaskCanceledException("No answer in time.", ex); }
    }

    /// <summary>How long a request to Pickroute's server may take, its answer included: a slow phone line gets a minute. Tests shorten it.</summary>
    public static TimeSpan HttpWait { get; set; } = TimeSpan.FromSeconds(60);
}
