using System.Net;
using System.Net.Http;

namespace SRT.Core;

/// <summary>The bufferbloat grade, from how much the ping grows while the connection is busy.</summary>
public enum BloatGrade { Unknown, APlus, A, B, C, D, F }

/// <summary>
/// How much one test may move: <see cref="DownBytes"/> and <see cref="UpBytes"/> at most, each load for <see cref="Phase"/> at most
/// (whichever ends first), over <see cref="Streams"/> connections at once. The bytes are the cap told before the test starts.
/// </summary>
public sealed record BloatBudget(long DownBytes, long UpBytes, TimeSpan Phase, int Streams)
{
    /// <summary>
    /// Small on purpose (mobile data): 12 MB down and 4 MB up, 6 s each, 4 connections. About 3 s of load on a 30 Mbit/s mobile link,
    /// longer than its buffers take to fill, which is what the test looks for. A much faster link moves it in under a second and may
    /// grade a little better than it is.
    /// </summary>
    public static readonly BloatBudget Default = new(12_000_000, 4_000_000, TimeSpan.FromSeconds(6), 4);

    /// <summary>
    /// At home, where data is rarely counted: 32 MB down and 16 MB up, 6 s each. A home line moves 16 MB in a fraction of a second, too
    /// short for an echo to see the load. 12 requests of at most 4 MB (<see cref="SpeedLoad.Shares"/>), under the server's 16 a minute.
    /// </summary>
    public static readonly BloatBudget Home = new(32_000_000, 16_000_000, TimeSpan.FromSeconds(6), 4);

    /// <summary>The budget of a connection: <see cref="Default"/> through the phone, <see cref="Home"/> at home.</summary>
    public static BloatBudget For(bool phone) => phone ? Default : Home;

    /// <summary>The most the test can use, in MB (rounded up), for the line before it starts.</summary>
    public int MaxMegabytes => (int)Math.Ceiling((DownBytes + UpBytes) / 1_000_000.0);
}

/// <summary>The load server refused the test for now (HTTP 429): try again after <see cref="RetryAfter"/>.</summary>
public sealed class BloatLimitedException : Exception
{
    public TimeSpan? RetryAfter { get; }
    public BloatLimitedException(TimeSpan? retryAfter) : base("The speed test server asked to wait.") { RetryAfter = retryAfter; }
}

/// <summary>Moves up to <paramref name="budgetBytes"/> until done or <paramref name="stop"/>; returns the bytes moved.</summary>
public delegate Task<long> BloatLoad(long budgetBytes, CancellationToken stop);

/// <summary>One busy phase (download or upload): the echoes sent while it ran and what it moved.</summary>
public sealed record BloatPhase(IReadOnlyList<int> Replies, long Bytes, TimeSpan Took)
{
    /// <summary>Under a megabyte moved: the load didn't run, so the phase says nothing.</summary>
    public bool Ran => Bytes >= Bufferbloat.MinBytes && Replies.Count > 0;
    public double Mbps => Took.TotalSeconds <= 0 ? 0 : Bytes * 8 / Took.TotalSeconds / 1_000_000;
    /// <summary>The load moved its data but was done before the first echo went: the line is faster than the test.</summary>
    public bool Fast => Bytes >= Bufferbloat.MinBytes && Replies.Count == 0;
    /// <summary>Measured, but the load lasted under <see cref="Bufferbloat.ShortPhase"/>: the line's buffers may not have filled.</summary>
    public bool Short => Ran && Took < Bufferbloat.ShortPhase;
}

/// <summary>
/// A test's result on one connection (<see cref="Via"/>: "phone" or "home"). The increases are the busy phase's average ping minus
/// the idle one's (an echo lost under load counts as <see cref="Bufferbloat.EchoTimeoutMs"/>: it waited at least that long or was
/// dropped). <see cref="Grade"/> is the worse of the two. <see cref="Error"/>: "no-answer" (the relay didn't answer at rest),
/// "limited" (the server asked to wait), "fast" (the loads moved their data before an echo could go: the line is faster than the
/// test), "no-load" (neither load ran long enough to measure: under <see cref="Bufferbloat.MinBytes"/>), or null.
/// </summary>
public sealed record BloatResult(string Via, RegionQuality Idle, BloatPhase Down, BloatPhase Up, string Error)
{
    public int? DownIncreaseMs => Down?.Ran == true && Idle?.NoAnswer == false ? Bufferbloat.Increase(Idle, Down.Replies) : null;
    public int? UpIncreaseMs => Up?.Ran == true && Idle?.NoAnswer == false ? Bufferbloat.Increase(Idle, Up.Replies) : null;
    public BloatGrade Grade => Error != null ? BloatGrade.Unknown : Bufferbloat.Worse(Bufferbloat.Rate(DownIncreaseMs), Bufferbloat.Rate(UpIncreaseMs));
    public long BytesUsed => (Down?.Bytes ?? 0) + (Up?.Bytes ?? 0);
    /// <summary>A grade from a load that lasted under <see cref="Bufferbloat.ShortPhase"/> (the line may be better or worse than it says).</summary>
    public bool Short => Error == null && (Down?.Short == true || Up?.Short == true);
    /// <summary>The speed each load reached, whole Mbit/s (null when it moved under <see cref="Bufferbloat.MinBytes"/>).</summary>
    public int? DownMbps => Down is { Bytes: >= Bufferbloat.MinBytes } d ? (int)Math.Round(d.Mbps) : null;
    public int? UpMbps => Up is { Bytes: >= Bufferbloat.MinBytes } u ? (int)Math.Round(u.Mbps) : null;

    /// <summary>The error after the loads: none when one was measured, "fast" when they moved their data before any echo, else "no-load".</summary>
    public static string LoadError(BloatPhase down, BloatPhase up) =>
        down.Ran || up.Ran ? null : down.Fast || up.Fast ? "fast" : "no-load";
}

/// <summary>
/// Bufferbloat test: the ping to one Valve relay at rest, then while the connection downloads as fast as it can, then while it uploads.
/// The grade is how much the ping grows, not the speed (a game lags when a download fills the line's buffers). Scale: under 5 ms more
/// is A+, under 30 A, under 60 B, under 200 C, under 400 D, F from 400. The load comes from the project's own server
/// (<see cref="SpeedLoad"/>); the echoes are the Regions page's ICMP echoes, from the same local IP, so the test runs through the phone
/// or through the home network as asked. Only when asked: it uses data, and says how much before it starts.
/// </summary>
public static class Bufferbloat
{
    public const int IdleEchoes = 10, GapMs = 250, EchoTimeoutMs = 1000;
    /// <summary>
    /// Under load the echoes go faster than at rest (every 100 ms at most), and the first goes 50 ms after the load starts: a home line
    /// moved 12 MB before the old first echo at 250 ms, and its test ended with no grade after using 16 MB.
    /// </summary>
    public const int LoadGapMs = 100, LeadMs = 50;
    /// <summary>A load shorter than this may not have filled the line's buffers: the grade says so.</summary>
    public static readonly TimeSpan ShortPhase = TimeSpan.FromSeconds(2);
    /// <summary>Less than this moved and the load phase doesn't count.</summary>
    public const long MinBytes = 1_000_000;

    /// <summary>The grade for a ping increase in ms (null = not measured).</summary>
    public static BloatGrade Rate(int? increaseMs) => increaseMs switch
    {
        null => BloatGrade.Unknown,
        < 5 => BloatGrade.APlus,
        < 30 => BloatGrade.A,
        < 60 => BloatGrade.B,
        < 200 => BloatGrade.C,
        < 400 => BloatGrade.D,
        _ => BloatGrade.F,
    };

    /// <summary>The worse of two grades; a phase not measured doesn't make the other worse.</summary>
    public static BloatGrade Worse(BloatGrade a, BloatGrade b) => a == BloatGrade.Unknown ? b : b == BloatGrade.Unknown ? a : (BloatGrade)Math.Max((int)a, (int)b);

    public static string GradeText(BloatGrade g) => g switch
    {
        BloatGrade.APlus => "A+", BloatGrade.A => "A", BloatGrade.B => "B", BloatGrade.C => "C", BloatGrade.D => "D", BloatGrade.F => "F", _ => "?",
    };

    /// <summary>The busy phase's average (lost echoes as <see cref="EchoTimeoutMs"/>) minus the idle average, never below 0.</summary>
    public static int Increase(RegionQuality idle, IReadOnlyList<int> loaded)
    {
        if (loaded.Count == 0) return 0;
        var avg = loaded.Average(t => t >= 0 ? t : EchoTimeoutMs);
        return Math.Max(0, (int)Math.Round(avg - idle.AvgMs));
    }

    /// <summary>
    /// The relay to measure: the first relay of the closest region that answered the page's ping (<paramref name="pings"/>: region id to
    /// ms, -1 no answer). Null when none answered.
    /// </summary>
    public static string PickRelay(IEnumerable<RegionInfo> regions, IReadOnlyDictionary<string, int> pings) =>
        regions?.Where(r => r.RelayIps.Count > 0 && pings != null && pings.TryGetValue(r.Id, out var ms) && ms >= 0)
            .OrderBy(r => pings[r.Id]).Select(r => r.RelayIps[0]).FirstOrDefault();

    /// <summary>The line before the test starts: how much data it may use at most.</summary>
    public static string CostText(BloatBudget b, bool phone) => phone
        ? Loc.F("Uses up to {0} MB of the phone's mobile data.", b.MaxMegabytes)
        : Loc.F("Uses up to {0} MB.", b.MaxMegabytes);

    /// <summary>The result in one line: the grade, the ping at rest and how much it grew in each phase.</summary>
    public static string Text(BloatResult r) => r.Error switch
    {
        "no-answer" => Loc.T("The Valve relay didn't answer the ping, so there's nothing to compare. Try again after the Regions page's Refresh."),
        "limited" => Loc.T("The speed test server asked to wait. Try again later."),
        "fast" => Loc.F("This connection moved the test's {0} MB before the first ping could go ({1} Mbit/s), too fast for the test to fill it, so there's no grade.",
            Math.Max(1, (int)Math.Round(r.BytesUsed / 1_000_000.0)), Math.Max(r.DownMbps ?? 0, r.UpMbps ?? 0)),
        // "Didn't start" only when nothing moved: under a megabyte, or a load done before the first echo, still used data
        "no-load" when r.BytesUsed > 0 => Loc.F("The download and upload moved too little to measure the ping under load ({0} MB used). Try again.",
            Math.Max(0.01, r.BytesUsed / 1_000_000.0).ToString("0.##", Loc.Culture)),
        "no-load" => Loc.T("The download and upload didn't start. Check the connection and try again."),
        _ => Loc.F("Grade {0}: ping {1} ms at rest, +{2} ms while downloading, +{3} ms while uploading.", GradeText(r.Grade), r.Idle.AvgMs,
            r.DownIncreaseMs?.ToString() ?? "?", r.UpIncreaseMs?.ToString() ?? "?"),
    };

    /// <summary>What a grade means for CS2 on that connection, and what to do about it ("" when not measured).</summary>
    public static string Advice(BloatGrade g, bool phone) => g switch
    {
        BloatGrade.APlus or BloatGrade.A => Loc.T("Fine for CS2: a download on it barely moves the ping."),
        BloatGrade.B => Loc.T("Playable: a big download on it adds a little ping."),
        BloatGrade.Unknown => "",
        _ => phone ? Loc.T("A download on the phone lags CS2: stop its app updates and other devices on its hotspot while you play.")
            : Loc.T("A download at home lags CS2: pause downloads and streams while you play, or turn on SQM in the router."),
    };

    /// <summary>The note on a grade from a short load (<see cref="BloatResult.Short"/>).</summary>
    public static string ShortNote => Loc.T("The grade is approximate: the test lasted under 2 s.");

    /// <summary>
    /// The end of a test, for the message after it: "Home: grade A. Fine for CS2: …", with the short note when it applies; an error says
    /// what happened (<see cref="Text"/>).
    /// </summary>
    public static string Summary(BloatResult r)
    {
        var who = r.Via == "phone" ? Loc.T("Phone") : Loc.T("Home");
        if (r.Error != null) return who + ": " + Text(r);
        var s = Loc.F("{0}: grade {1}.", who, GradeText(r.Grade)) + " " + Advice(r.Grade, r.Via == "phone");
        return r.Short ? s + " " + ShortNote : s;
    }

    /// <summary>
    /// Phone against home: which keeps the ping lower under load ("phone", "home", or null when either wasn't measured or they are
    /// within 10 ms of each other).
    /// </summary>
    public static string Better(BloatResult phone, BloatResult home)
    {
        int? Worst(BloatResult r) => r == null || r.Grade == BloatGrade.Unknown ? null : Math.Max(r.DownIncreaseMs ?? 0, r.UpIncreaseMs ?? 0);
        if (Worst(phone) is not int p || Worst(home) is not int h || Math.Abs(p - h) < 10) return null;
        return p < h ? "phone" : "home";
    }

    /// <summary>
    /// Runs the test. <paramref name="echo"/>: one ICMP echo to the relay, round trip in ms or -1 (from the local IP of the connection
    /// tested). <paramref name="download"/> and <paramref name="upload"/>: the loads, through the same connection. Cancelled, it stops
    /// at once and throws OperationCanceledException.
    /// </summary>
    public static async Task<BloatResult> Run(string via, Func<int> echo, BloatLoad download, BloatLoad upload, BloatBudget budget,
        CancellationToken stop, IProgress<string> step = null, int gapMs = GapMs, int idleEchoes = IdleEchoes)
    {
        step?.Report("idle");
        var idleReplies = new List<int>();
        for (var i = 0; i < idleEchoes; i++)
        {
            stop.ThrowIfCancellationRequested();
            idleReplies.Add(await Task.Run(echo, stop));
            if (i < idleEchoes - 1 && gapMs > 0) await Task.Delay(gapMs, stop);
        }
        var idle = RegionQuality.From(idleReplies);
        if (idle.NoAnswer) return new BloatResult(via, idle, null, null, "no-answer");
        try
        {
            step?.Report("down");
            var down = await Phase(echo, download, budget.DownBytes, budget.Phase, stop, gapMs);
            step?.Report("up");
            var up = await Phase(echo, upload, budget.UpBytes, budget.Phase, stop, gapMs);
            return new BloatResult(via, idle, down, up, BloatResult.LoadError(down, up));
        }
        catch (BloatLimitedException) { return new BloatResult(via, idle, null, null, "limited"); }
    }

    /// <summary>
    /// One busy phase: the load runs for <paramref name="max"/> at most while echoes go every <see cref="LoadGapMs"/> (or
    /// <paramref name="gapMs"/> when shorter). An echo sent while the load ran counts even when the load ends before it answers.
    /// </summary>
    static async Task<BloatPhase> Phase(Func<int> echo, BloatLoad load, long budget, TimeSpan max, CancellationToken stop, int gapMs)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(max);
        var t0 = Environment.TickCount64;
        var task = load(budget, limit.Token);
        // The speed is bytes over the time the transfer took: the clock stops when the transfer ends, not when the last ping
        // comes back (a ping still out on a weak line can take seconds more, and made a fast transfer look slow)
        long doneAt = 0;
        _ = task.ContinueWith(_ => Volatile.Write(ref doneAt, Environment.TickCount64), TaskContinuationOptions.ExecuteSynchronously);
        var replies = new List<int>();
        var gap = Math.Min(gapMs, LoadGapMs);
        // the first echo goes a moment after the load starts (past the request going out), not a whole gap later: a fast line is done by then
        if (gapMs > 0) await Task.WhenAny(task, Task.Delay(Math.Min(gapMs, LeadMs), stop));
        while (!task.IsCompleted)
        {
            stop.ThrowIfCancellationRequested();
            replies.Add(await Task.Run(echo, stop));
            if (gap > 0 && !task.IsCompleted) await Task.WhenAny(task, Task.Delay(gap, stop));
        }
        stop.ThrowIfCancellationRequested();
        long bytes;
        try { bytes = await task; }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { bytes = 0; }
        var end = Volatile.Read(ref doneAt);
        return new BloatPhase(replies, bytes, TimeSpan.FromMilliseconds((end > 0 ? end : Environment.TickCount64) - t0));
    }
}

/// <summary>
/// The load for <see cref="Bufferbloat"/>: the project's own server (worker/stats/src/load.js), which keeps nothing: GET
/// /v1/load/down?bytes=N sends N bytes, POST /v1/load/up takes a body, at most <see cref="MaxPerRequest"/> each, and a per-IP limit
/// answers 429. Each connection asks for its share of the budget once; the bytes are counted as they move, so stopping early returns
/// what really moved. An HTTP 429 throws <see cref="BloatLimitedException"/>.
/// </summary>
public static class SpeedLoad
{
    public static readonly string Base = Updater.WorkerBase + "/v1/load";
    public static readonly string Host = new Uri(Updater.WorkerBase).Host;
    /// <summary>The most the server sends or takes in one request (LOAD_MAX in worker/stats/src/load.js).</summary>
    public const long MaxPerRequest = 4_000_000;
    public static string DownUrl(long bytes) => $"{Base}/down?bytes={bytes}";
    public static readonly string UpUrl = Base + "/up";
    /// <summary>
    /// Sent with every load request; the server refuses the load without it (LOAD_HEADER in worker/stats/src/load.js). A web page can't
    /// send a header of its own to another site without asking first, so other sites can't use the load through their visitors.
    /// </summary>
    public const string Header = "x-pickroute-load";

    static HttpRequestMessage Request(HttpMethod method, string url, HttpContent body = null)
    {
        var m = new HttpRequestMessage(method, url) { Content = body };
        m.Headers.TryAddWithoutValidation(Header, "1");
        return m;
    }

    /// <summary>
    /// Each connection's share of <paramref name="budget"/> (the last one may get a little less), with more connections when a share
    /// would pass <see cref="MaxPerRequest"/>.
    /// </summary>
    public static List<long> Shares(long budget, int streams)
    {
        streams = (int)Math.Max(Math.Max(1, streams), (budget + MaxPerRequest - 1) / MaxPerRequest);
        var each = (budget + streams - 1) / streams;
        var list = new List<long>();
        for (var left = budget; left > 0; left -= each) list.Add(Math.Min(each, left));
        return list;
    }

    static void ThrowIfLimited(HttpResponseMessage r)
    {
        if (r.StatusCode != HttpStatusCode.TooManyRequests) return;
        var after = r.Headers.RetryAfter?.Delta ?? (r.Headers.RetryAfter?.Date is DateTimeOffset d ? d - DateTimeOffset.UtcNow : null);
        throw new BloatLimitedException(after);
    }

    /// <summary>
    /// Download load through <paramref name="http"/> (a client bound to the connection tested). <paramref name="counted"/>: each block as
    /// it arrives, for the page to show what moved while the test runs.
    /// </summary>
    public static BloatLoad Download(HttpClient http, int streams, Action<int> counted = null) => async (budget, stop) =>
    {
        long moved = 0;
        await Task.WhenAll(Shares(budget, streams).Select(async share =>
        {
            try
            {
                using var ask = Request(HttpMethod.Get, DownUrl(share));
                using var r = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
                ThrowIfLimited(r);
                if (!r.IsSuccessStatusCode) return;
                await using var s = await r.Content.ReadAsStreamAsync(stop);
                var buf = new byte[64 * 1024];
                int n;
                while ((n = await s.ReadAsync(buf, stop)) > 0) { Interlocked.Add(ref moved, n); counted?.Invoke(n); }
            }
            catch (BloatLimitedException) { throw; }
            catch { }   // stopped, timed out or cut: what moved counts
        }));
        return Interlocked.Read(ref moved);
    };

    /// <summary>Upload load: zeros sent in 64 KB blocks, counted as they are written (and given to <paramref name="counted"/>).</summary>
    public static BloatLoad Upload(HttpClient http, int streams, Action<int> counted = null) => async (budget, stop) =>
    {
        long moved = 0;
        await Task.WhenAll(Shares(budget, streams).Select(async share =>
        {
            try
            {
                using var ask = Request(HttpMethod.Post, UpUrl, new ZerosContent(share, n => { Interlocked.Add(ref moved, n); counted?.Invoke(n); }));
                using var r = await http.SendAsync(ask, stop);
                ThrowIfLimited(r);
            }
            catch (BloatLimitedException) { throw; }
            catch { }
        }));
        return Interlocked.Read(ref moved);
    };

    /// <summary>A body of <c>length</c> zero bytes that reports each block written.</summary>
    sealed class ZerosContent : HttpContent
    {
        readonly long _length;
        readonly Action<int> _wrote;
        public ZerosContent(long length, Action<int> wrote)
        {
            _length = length;
            _wrote = wrote;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken ct)
        {
            var block = new byte[64 * 1024];
            for (var left = _length; left > 0;)
            {
                var n = (int)Math.Min(block.Length, left);
                await stream.WriteAsync(block.AsMemory(0, n), ct);
                _wrote(n);
                left -= n;
            }
        }

        protected override bool TryComputeLength(out long length) { length = _length; return true; }
    }
}
