namespace SRT.Core;

/// <summary>
/// One region's connection test (Regions > Test the connection, 28 Nov): ICMP echoes to one of its relays, from the same local IP
/// as the page's ping. Average and jitter come from the answers only, jitter as games show it (the average change between two
/// answers in a row, as <see cref="Quality.Measure"/>). Not the game's own ping: Valve's relays ping each other over their own UDP
/// protocol, which isn't public.
/// </summary>
public sealed record RegionQuality(int Sent, int Lost, int AvgMs, int JitterMs)
{
    /// <summary>Nothing answered: the relays may just not answer ICMP, so this is never "weak".</summary>
    public bool NoAnswer => Sent > 0 && Lost >= Sent;

    public int LossPct => Sent == 0 ? 0 : Lost * 100 / Sent;

    /// <summary>The phone connection's limits (<see cref="Quality.Rate"/>); Unknown with no answer.</summary>
    public QualityLevel Level => Sent == 0 || NoAnswer ? QualityLevel.Unknown : Quality.Rate(new LinkQuality(Sent, Lost, AvgMs, JitterMs, null));

    /// <summary>The word on the region's row: good, fair, weak, or no answer (the same words as Connection > Checks > Connection quality).</summary>
    public string Word => NoAnswer ? Loc.T("no answer") : Level switch
    {
        QualityLevel.Good => Loc.T("good"),
        QualityLevel.Fair => Loc.T("fair"),
        QualityLevel.Bad => Loc.T("weak"),
        _ => "",
    };

    /// <summary>The jitter and the loss after the word: " ±3 · 0%". Nothing with no answer.</summary>
    public string Detail => NoAnswer || Sent == 0 ? "" : Loc.F(" ±{0} · {1}%", JitterMs, LossPct);

    /// <summary>The whole result, for the row's tooltip.</summary>
    public string Tip => NoAnswer
        ? Loc.T("No answer to the ICMP echoes. Some relays don't answer them, so this doesn't mean the region is bad.")
        : Loc.F("Average {0} ms · jitter {1} ms · {2}% loss, over {3} ICMP echoes. Not the game's own ping.", AvgMs, JitterMs, LossPct, Sent);

    /// <summary>From the round trips in ms, in the order sent (-1 = no answer).</summary>
    public static RegionQuality From(IReadOnlyList<int> replies)
    {
        var times = replies.Where(t => t >= 0).ToList();
        var avg = times.Count == 0 ? 0 : (int)Math.Round(times.Average());
        var jitter = times.Count < 2 ? 0 : (int)Math.Round(times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average());
        return new RegionQuality(replies.Count, replies.Count - times.Count, avg, jitter);
    }
}

public static class RegionTest
{
    /// <summary>Echoes per region, regions at a time, and the gap between two echoes to the same relay (as the phone's quality).</summary>
    public const int Echoes = 20, AtOnce = 8, GapMs = 200;
    /// <summary>Relays tried, one echo each, to find one that answers before the 20.</summary>
    public const int Probes = 3;

    /// <summary>
    /// Tests one region: the first of its first <see cref="Probes"/> relays that answers an echo, then <paramref name="count"/> echoes
    /// to it (one relay down doesn't count as loss). None answering is "no answer". <paramref name="echo"/>: round trip in ms to an IP,
    /// -1 without an answer. Throws OperationCanceledException when cancelled.
    /// </summary>
    public static async Task<RegionQuality> One(RegionInfo region, Func<string, int> echo, CancellationToken stop, int count = Echoes, int gapMs = GapMs)
    {
        string relay = null;
        var probes = 0;
        foreach (var ip in region.RelayIps.Take(Probes))
        {
            stop.ThrowIfCancellationRequested();
            probes++;
            if (await Task.Run(() => echo(ip), stop) >= 0) { relay = ip; break; }
        }
        if (relay == null) return new RegionQuality(probes, probes, 0, 0);
        var replies = new List<int>(count);
        for (var i = 0; i < count; i++)
        {
            stop.ThrowIfCancellationRequested();
            replies.Add(await Task.Run(() => echo(relay), stop));
            if (i < count - 1 && gapMs > 0) await Task.Delay(gapMs, stop);
        }
        return RegionQuality.From(replies);
    }

    /// <summary>
    /// Tests every region of <paramref name="regions"/>, <paramref name="atOnce"/> at a time. Cancelled, it stops at once (no echo is
    /// sent after that, an echo under way ends within its timeout) and returns the regions that were done. <paramref name="done"/>
    /// counts the regions finished.
    /// </summary>
    public static async Task<Dictionary<string, RegionQuality>> All(IReadOnlyList<RegionInfo> regions, Func<string, int> echo, CancellationToken stop,
        IProgress<int> done = null, int atOnce = AtOnce, int count = Echoes, int gapMs = GapMs)
    {
        var result = new System.Collections.Concurrent.ConcurrentDictionary<string, RegionQuality>();
        using var gate = new SemaphoreSlim(Math.Max(1, atOnce));
        var finished = 0;
        await Task.WhenAll(regions.Select(async r =>
        {
            try
            {
                await gate.WaitAsync(stop);
                try { result[r.Id] = await One(r, echo, stop, count, gapMs); }
                finally { gate.Release(); }
                done?.Report(Interlocked.Increment(ref finished));
            }
            catch (OperationCanceledException) { }
        }));
        return new Dictionary<string, RegionQuality>(result);
    }
}
