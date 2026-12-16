using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// 1.2.4: the developer's answers to what you sent from Report a problem (the server: worker/stats/src/replies.js). Each report goes
/// with a token of its own (128 random bits, made for that report, never the form's ID nor the usage stats one), kept here in
/// feedback.json with a line of the report; the server keeps only a hash of it. At most once a day, and only while a report sent in the
/// last <see cref="KeepDays"/> days is open, the app asks for the answers with those tokens (when the Log opens and with the update
/// check). You can answer back a few times, only after a message of the developer. A contact (an e-mail or a Discord name) goes only
/// when you give one. Whatever comes back is a stranger's text: checked, cut to size, shown as plain text and never as a link.
/// </summary>
public static partial class Feedback
{
    public const int KeepDays = 90, MaxAnswerText = 1000, MaxAsk = 20, MaxSent = 30, MaxDevText = 2000, MaxMessages = 20, MaxAnswers = 3, ContactMax = 100;
    /// <summary>
    /// The most the answer to the ask may be: <see cref="MaxAsk"/> talks of <see cref="MaxMessages"/> messages of up to
    /// <see cref="MaxDevText"/> characters, 3 bytes each in UTF-8, is about 2.4 MB. Past this it is a server error, the day's ask.
    /// </summary>
    const int MaxRepliesAnswer = 4 * 1024 * 1024;
    public static string RepliesUrl => Server + "/v1/feedback/replies";
    public static string AnswerUrl => Server + "/v1/feedback/answer";

    /// <summary>One message of a talk: the developer's ("dev") or yours ("you"), its time (UTC ms) and text.</summary>
    public sealed class Msg
    {
        public string Who { get; set; }
        public long Ts { get; set; }
        public string Text { get; set; }
    }

    /// <summary>A report sent with a token: its kind, when, its first line, and what came back for it.</summary>
    public sealed class Sent
    {
        public string Token { get; set; }
        public string Kind { get; set; }
        public DateTime At { get; set; }
        public string Excerpt { get; set; }
        public List<Msg> Messages { get; set; } = new();
        public string Fixed { get; set; }
        public bool Closed { get; set; }
        public int Answers { get; set; }
        /// <summary>The news already shown (a toast): the developer's messages and the fix, as <see cref="NewsMark"/>.</summary>
        public string Seen { get; set; }
        /// <summary>Hidden from the Log at this <see cref="NewsMark"/>: back when something new comes.</summary>
        public string Hidden { get; set; }
        /// <summary>Read at this <see cref="NewsMark"/> (the Log was open with its card): until then the card, the Log's dot and the bell say it's new.</summary>
        public string Read { get; set; }

        /// <summary>Something from the developer not read yet.</summary>
        public bool Unread => HasNews && Read != NewsMark;
        /// <summary>The answers you have left on this report.</summary>
        public int AnswersLeft => Math.Max(0, MaxAnswers - Answers);

        /// <summary>What the developer did so far, as one mark: how many messages, and the fixed version.</summary>
        public string NewsMark => $"{Messages.Count(m => m.Who == "dev")}|{Fixed}";
        /// <summary>Something from the developer: a message or a fix.</summary>
        public bool HasNews => Messages.Any(m => m.Who == "dev") || Fixed != null;
        /// <summary>You may answer now: open, the last message is the developer's and fewer than <see cref="MaxAnswers"/> answers.</summary>
        public bool CanAnswer => !Closed && Answers < MaxAnswers && Messages.Count > 0 && Messages[^1].Who == "dev";
    }

    static readonly Regex TokenShape = new("^[0-9a-f]{32}$", RegexOptions.Compiled);
    static readonly Regex FixedShape = new(@"^\d{1,3}\.\d{1,3}\.\d{1,3}$", RegexOptions.Compiled);
    static readonly Regex Email = new(@"^[^\s@<>""'`()\[\]\\,;:]{1,64}@[A-Za-z0-9.-]{1,190}\.[A-Za-z]{2,24}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex Discord = new(@"^@?[a-z0-9_.]{2,32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>After an ask that got no answer at all, the next one waits this long (the Log opened again, the next update check).</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    static DateTime _lastTry = DateTime.MinValue;
    /// <summary>Tests only: forget the last try.</summary>
    public static void ForgetLastTry() => _lastTry = DateTime.MinValue;

    /// <summary>The reports with a reply or a fix not read yet (the Log's dot and the card's).</summary>
    public static List<Sent> Unread(Local l) => (l?.Sent ?? new()).Where(s => s != null && s.Unread).ToList();

    /// <summary>The Log was open with these reports' cards: read now, until something new comes.</summary>
    public static void MarkRead(IEnumerable<string> tokens)
    {
        var set = tokens.ToHashSet();
        if (set.Count == 0) return;
        lock (Gate)
        {
            try
            {
                var l = Store.Load(File_, () => new Local());
                var changed = false;
                foreach (var s in l.Sent ?? new())
                    if (s != null && set.Contains(s.Token) && s.Unread) { s.Read = s.NewsMark; changed = true; }
                if (changed) Store.Save(File_, l);
            }
            catch (Exception ex) { Log.Warn("Replies from the developer: couldn't mark them read (" + ex.Message + ")."); }
        }
    }

    /// <summary>A report's token: 128 random bits as 32 lowercase hex.</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>
    /// The contact as it goes: an e-mail, or a Discord name (2 to 32 of a-z, 0-9, _ and ., an @ in front or not), trimmed; null when it
    /// is neither (the server takes nothing else). Upper case in a Discord name is lowered, as Discord shows it.
    /// </summary>
    public static string CleanContact(string raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0 || s.Length > ContactMax || Hidden.IsMatch(s)) return null;
        if (Email.IsMatch(s)) return s;
        var lower = s.ToLowerInvariant();
        return Discord.IsMatch(lower) ? lower : null;
    }

    /// <summary>A text that came from the server, safe to show: hidden and control characters out, at most <paramref name="max"/>.</summary>
    public static string Incoming(string raw, int max)
    {
        var t = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (t.Length > max) t = t[..max];
        t = Hidden.Replace(t, m => m.Value is "\n" or "\t" ? m.Value : " ");
        return ManyLines.Replace(t, "\n\n").Trim();
    }

    /// <summary>The report's first words for the Log's card: one line, at most 140 characters.</summary>
    public static string ExcerptOf(string text)
    {
        var one = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return one.Length > 140 ? PlainText.Cut(one, 139).TrimEnd() + "…" : one;
    }

    /// <summary>A report just sent: kept with its token, newest first, at most <see cref="MaxSent"/>.</summary>
    static void Remember(string token, string kind, string text, DateTime now)
    {
        try
        {
            lock (Gate)
            {
                var l = Store.Load(File_, () => new Local());
                l.Sent ??= new();
                l.Sent.Insert(0, new Sent { Token = token, Kind = kind, At = now, Excerpt = ExcerptOf(text) });
                if (l.Sent.Count > MaxSent) l.Sent.RemoveRange(MaxSent, l.Sent.Count - MaxSent);
                Store.Save(File_, l);
            }
        }
        catch (Exception ex) { Log.Warn("Report a problem: the report went, but couldn't keep its token for the developer's reply (" + ex.Message + ")."); }
    }

    /// <summary>The reports the app still asks about: a good token, not closed, sent in the last <see cref="KeepDays"/> days.</summary>
    public static List<Sent> Open(Local l, DateTime now) => (l?.Sent ?? new()).Where(s => s != null && TokenShape.IsMatch(s.Token ?? "") && !s.Closed
        && s.At > now.AddDays(-KeepDays) && s.At <= now.AddDays(1)).Take(MaxAsk).ToList();

    /// <summary>Time to ask: something open, and not asked yet this UTC day.</summary>
    public static bool AskDue(Local l, DateTime now) => Open(l, now).Count > 0 && l.Asked != now.ToString("yyyy-MM-dd");

    /// <summary>
    /// The server's answer read as a stranger's: for each token asked, and only those, the talk with every field checked (fixed a version
    /// or nothing, the messages at most <see cref="MaxMessages"/>, each "dev" or "you" with its text cleaned and cut). Null when it isn't
    /// an answer at all.
    /// </summary>
    public static Dictionary<string, Sent> ReadReplies(string json, IEnumerable<string> asked)
    {
        var want = new HashSet<string>(asked);
        try
        {
            using var d = JsonDocument.Parse(json ?? "", new JsonDocumentOptions { MaxDepth = 8 });
            if (d.RootElement.ValueKind != JsonValueKind.Object || !d.RootElement.TryGetProperty("r", out var r) || r.ValueKind != JsonValueKind.Object) return null;
            var out_ = new Dictionary<string, Sent>();
            foreach (var p in r.EnumerateObject())
            {
                if (!want.Contains(p.Name) || p.Value.ValueKind != JsonValueKind.Object || out_.ContainsKey(p.Name)) continue;
                var v = p.Value;
                var t = new Sent { Token = p.Name };
                if (v.TryGetProperty("fixed", out var f) && f.ValueKind == JsonValueKind.String && FixedShape.IsMatch(f.GetString())) t.Fixed = f.GetString();
                t.Closed = v.TryGetProperty("closed", out var c) && c.ValueKind == JsonValueKind.True;
                if (v.TryGetProperty("answers", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out var n)) t.Answers = Math.Clamp(n, 0, MaxAnswers);
                if (v.TryGetProperty("m", out var m) && m.ValueKind == JsonValueKind.Array)
                    foreach (var e in m.EnumerateArray().Take(MaxMessages))
                    {
                        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("who", out var w) || w.ValueKind != JsonValueKind.String || w.GetString() is not ("dev" or "you")) continue;
                        if (!e.TryGetProperty("text", out var x) || x.ValueKind != JsonValueKind.String) continue;
                        var text = Incoming(x.GetString(), w.GetString() == "dev" ? MaxDevText : MaxAnswerText);
                        if (text.Length == 0) continue;
                        var ts = e.TryGetProperty("ts", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var tl) && tl > 0 && tl < 32503680000000 ? tl : 0;
                        t.Messages.Add(new Msg { Who = w.GetString(), Ts = ts, Text = text });
                    }
                out_[p.Name] = t;
            }
            return out_;
        }
        // InvalidOperationException: a string with a broken character (a lone surrogate) can't be read; the whole answer is the
        // server's error then, the day's ask, so a server gone bad can't make the app fetch it again at every chance
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>
    /// Asks the server for the answers to the open reports, at most once a UTC day (<paramref name="force"/> skips that, for the tests),
    /// and keeps them. The reports whose news (a message or a fix) wasn't shown before, or null when nothing was asked or it failed.
    /// A report the server no longer knows keeps what it had. Any answer of the server counts as the day's ask, an error or a 404 too
    /// (a server from before 1.2.4 has no such route: it is asked again the next day, quietly); no answer at all (no network yet when the
    /// app starts with Windows) is tried again at the next chance, at most every <see cref="RetryAfter"/>. A failure writes nothing in
    /// the Log and shows nothing.
    /// </summary>
    public static async Task<List<Sent>> AskReplies(DateTime now, bool force = false)
    {
        List<string> tokens;
        lock (Gate)
        {
            Local l;
            try { l = Store.Load(File_, () => new Local()); } catch (Exception) { return null; }
            if (!force && (!AskDue(l, now) || now - _lastTry < RetryAfter && now >= _lastTry)) return null;
            tokens = Open(l, now).Select(s => s.Token).ToList();
            if (tokens.Count == 0) return null;
            _lastTry = now;
        }
        int status;
        string answer;
        try { (status, answer) = await Http(RepliesUrl, JsonSerializer.Serialize(new Dictionary<string, object> { ["v"] = 1, ["t"] = tokens }), MaxRepliesAnswer).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { return null; }
        var got = status == 200 ? ReadReplies(answer, tokens) : null;
        lock (Gate)
        {
            Local l;
            try { l = Store.Load(File_, () => new Local()); } catch (Exception) { return null; }
            l.Asked = now.ToString("yyyy-MM-dd");
            if (got == null) { try { Store.Save(File_, l); } catch (Exception) { } return null; }
            var news = new List<Sent>();
            foreach (var s in l.Sent ?? new())
            {
                if (s == null || !got.TryGetValue(s.Token ?? "", out var t)) continue;
                // what the server says now (your answers sent from here are on it too)
                s.Messages = t.Messages;
                s.Fixed = t.Fixed;
                s.Closed = t.Closed;
                s.Answers = Math.Max(s.Answers, t.Answers);
                if (s.HasNews && s.Seen != s.NewsMark) { news.Add(s); s.Seen = s.NewsMark; }
            }
            try { Store.Save(File_, l); } catch (Exception ex) { Log.Warn("Replies from the developer: couldn't save them (" + ex.Message + ")."); }
            return news;
        }
    }

    /// <summary>
    /// Your answer to the developer, on report <paramref name="token"/>. Null when the server has it (kept here too); otherwise an error
    /// word: short, wait (nothing to answer now), limit (<see cref="MaxAnswers"/> answers), none (the talk is gone), full, busy, offline or server.
    /// </summary>
    public static async Task<string> Answer(string token, string raw, DateTime now)
    {
        if (!TokenShape.IsMatch(token ?? "")) return "server";
        var (text, why) = CleanAnswer(raw);
        if (why != null) return why;
        try
        {
            var (status, answer) = await Http(AnswerUrl, JsonSerializer.Serialize(new Dictionary<string, object> { ["v"] = 1, ["t"] = token, ["text"] = text })).ConfigureAwait(false);
            if (status is 200 or 204)
            {
                lock (Gate)
                {
                    try
                    {
                        var l = Store.Load(File_, () => new Local());
                        if (l.Sent?.FirstOrDefault(s => s?.Token == token) is Sent s)
                        {
                            s.Messages.Add(new Msg { Who = "you", Ts = new DateTimeOffset(DateTime.SpecifyKind(now, DateTimeKind.Utc)).ToUnixTimeMilliseconds(), Text = text });
                            s.Answers++;
                            Store.Save(File_, l);
                        }
                    }
                    catch (Exception ex) { Log.Warn("Replies from the developer: your answer went, but couldn't keep it here (" + ex.Message + ")."); }
                }
                return null;
            }
            string err = null;
            try { using var d = JsonDocument.Parse(answer ?? ""); if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) err = e.GetString(); }
            catch (JsonException) { }
            // The server knows better than this PC: "limit" (answers sent from another PC) spends the 3 here, "none" (the talk is gone,
            // 90 days after its last message) ends it, so the card stops offering Reply
            if (err is "limit" or "none")
                lock (Gate)
                {
                    try
                    {
                        var l = Store.Load(File_, () => new Local());
                        if (l.Sent?.FirstOrDefault(s => s?.Token == token) is Sent s)
                        {
                            if (err == "limit") s.Answers = MaxAnswers; else s.Closed = true;
                            Store.Save(File_, l);
                        }
                    }
                    catch (Exception ex) { Log.Warn("Replies from the developer: couldn't keep the server's answer here (" + ex.Message + ")."); }
                }
            return err is "short" or "wait" or "limit" or "none" or "full" or "busy" ? err : status == 429 ? "busy" : "server";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { return "offline"; }
    }

    /// <summary>Your answer as it goes: the same cleaning as the report (home IP and names masked), at most <see cref="MaxAnswerText"/>; "short" under 2 letters.</summary>
    public static (string Text, string Why) CleanAnswer(string raw, IEnumerable<string> hide = null, IEnumerable<string> personal = null)
    {
        var t = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (t.Length > MaxAnswerText * 2) t = t[..(MaxAnswerText * 2)];
        try { t = t.Normalize(NormalizationForm.FormC); } catch (ArgumentException) { }
        t = Hidden.Replace(t, m => m.Value is "\n" or "\t" ? m.Value : " ");
        t = Report.Clean(t, hide, personal);
        t = ManyLines.Replace(t, "\n\n").Trim();
        if (t.Length > MaxAnswerText) t = PlainText.Cut(t, MaxAnswerText).TrimEnd();
        return (t, NotLetter.Replace(t, "").Length < 2 ? "short" : null);
    }

    /// <summary>Hide this report's card in the Log until something new comes from the developer.</summary>
    public static void HideCard(string token)
    {
        lock (Gate)
        {
            try
            {
                var l = Store.Load(File_, () => new Local());
                if (l.Sent?.FirstOrDefault(s => s?.Token == token) is not Sent s) return;
                s.Hidden = s.NewsMark;
                s.Read = s.NewsMark;
                Store.Save(File_, l);
            }
            catch (Exception ex) { Log.Warn("Replies from the developer: couldn't hide it (" + ex.Message + ")."); }
        }
    }

    /// <summary>The cards the Log shows: reports with news, not hidden at this news, newest news first, at most 3.</summary>
    /// <remarks>Not read first: the bell's notice and the Log's dot open the Log on the reply that caused them, at the top.</remarks>
    public static List<Sent> Cards(Local l) => (l?.Sent ?? new()).Where(s => s != null && s.HasNews && s.Hidden != s.NewsMark)
        .OrderByDescending(s => s.Unread).ThenByDescending(s => s.Messages.Count > 0 ? s.Messages.Max(m => m.Ts) : 0).ThenByDescending(s => s.At).Take(3).ToList();
}
