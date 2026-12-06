using System.Windows;
using SRT.Core;

namespace SRT;

// Regions > Test the connection: 20 ICMP echoes to each allowed region, 8 regions at a time, from the same local IP
// as the page's ping. Each row gets a word (good, fair, weak, no answer) with its jitter and loss; nothing is saved or sent.
public partial class MainWindow
{
    async void RegionsTest_Click(object sender, RoutedEventArgs e)
    {
        var state = _regionGame;
        if (state == null) return;
        if (state.Testing) { state.TestStop?.Cancel(); return; }   // the same button stops it
        await TestRegions(state);
    }

    /// <summary>
    /// Tests every region of <paramref name="state"/> that is allowed. Only when asked (the button), never by itself; the window keeps
    /// working while it runs, and the button stops it. With protection on and no phone nothing is measured, as the ping.
    /// </summary>
    async Task TestRegions(RegionGameState state)
    {
        if (_demo || state.Pinging || state.Testing || _regionGames.Any(g => g.Testing) || NoRegionList(state)) return;
        var local = PingVia?.LocalIp;
        if (local == null) { Toast(NoPingPathText, false); ShowRegionsStatus(); return; }
        var allowed = state.Rows.Where(r => r.Allowed).Select(r => r.Info).ToList();
        if (allowed.Count == 0) return;
        using var stop = new CancellationTokenSource();
        state.Testing = true;
        state.TestStop = stop;
        state.TestDone = 0;
        state.TestTotal = allowed.Count;
        var pingedHome = PingedOnHome;
        var homeIsPhone = pingedHome && _last != null && HomeIsPhone(_last);
        var via = Guard.KeyOf(PingVia);
        ShowRegionsStatus();
        try
        {
            var done = new Progress<int>(n => { state.TestDone = n; if (state == _regionGame) ShowRegionsStatus(); });
            var results = await RegionTest.All(allowed, ip => Regions.PingFrom(ip, local), stop.Token, done);
            if (results.Count > 0)
            {
                ShowQuality(state.Rows, results);
                state.TestedIds = results.Keys.ToHashSet();
                state.TestedAt = state.PingedAt = DateTime.Now;
                state.PingedHome = pingedHome;
                state.HomeIsPhone = homeIsPhone;
                state.PingedVia = via;
                state.View?.Refresh();
            }
            var q = results.Values.ToList();
            Log.Info($"Regions: Test each region, {state.Game.Name}, {results.Count} of {allowed.Count} regions{(stop.IsCancellationRequested ? " (stopped)" : "")}: "
                + $"{q.Count(x => x.Level == QualityLevel.Good)} good, {q.Count(x => x.Level == QualityLevel.Fair)} fair, {q.Count(x => x.Level == QualityLevel.Bad)} weak, {q.Count(x => x.NoAnswer)} no answer (ICMP).");
            if (stop.IsCancellationRequested && Speaks(state)) Toast(Loc.F("Test stopped: {0} of {1} regions tested.", results.Count, allowed.Count), Tone.Info);
        }
        finally
        {
            state.Testing = false;
            state.TestStop = null;
            ShowRegionsStatus();
        }
    }

    /// <summary>
    /// The results on the rows: the word, jitter and loss, and the average as the region's ping (one number per region on the page and
    /// on the dial); no answer is "no answer" there too. Rows not in <paramref name="results"/> keep what they had.
    /// </summary>
    public static void ShowQuality(IEnumerable<RegionItem> rows, IReadOnlyDictionary<string, RegionQuality> results)
    {
        foreach (var r in rows)
        {
            if (!results.TryGetValue(r.Id, out var q)) continue;
            r.Quality = q;
            r.PingMs = q.NoAnswer ? -1 : q.AvgMs;
        }
    }

    /// <summary>The button's word: Test each region (not "the connection": that is the Network test), Stop the test while it runs.</summary>
    public static string TestButtonText(bool testing) => testing ? Loc.T("Stop the test") : Loc.T("Test each region");

    /// <summary>
    /// The part of the source line about the test: " · testing 3 of 8…" while it runs, " · tested 2 min ago through the phone (ICMP, not
    /// the game's ping)" when the pings on the page are the test's (with the connection it ran on, <paramref name="path"/>,
    /// MainWindow.PathText), else null (the ping's own words).
    /// </summary>
    public static string TestSourceText(bool testing, int done, int total, DateTime testedAt, DateTime pingedAt, string path = "") =>
        testing ? Loc.F(" · testing {0} of {1}…", done, total)
        : testedAt != default && testedAt >= pingedAt ? Loc.F(" · tested {0}{1} (estimated ping, not the game's own ping)", Fmt.Ago(testedAt), path ?? "")
        : null;
}
