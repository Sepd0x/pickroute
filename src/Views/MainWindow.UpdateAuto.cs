using System.Windows;
using SRT.Core;

namespace SRT;

// Settings > Updates > Install updates automatically: looks for a version old enough and downloads it (Core/UpdateAuto.cs says which).
// It installs nothing: what it keeps goes the way of a version Windows blocked (MainWindow.UpdateRetry.cs), which checks it all again.
public partial class MainWindow
{
    /// <summary>What Windows said last about the connection (<see cref="AskHomeNet"/>); no until it is asked.</summary>
    bool _onHomeNet;
    long _fetchNotBefore;

    /// <summary>The choice as it is now, read each time: taking it back stops whatever is on its way.</summary>
    bool AutoUpdatesOn => UpdateChoice.Automatic(_s.UpdateInstall, _s.CheckUpdates, CanInstallUpdates);

    async Task<bool> AskHomeNet() => _onHomeNet = await HomeNet.Now(() => _last);

    void FetchAgainIn(TimeSpan wait) => _fetchNotBefore = Environment.TickCount64 + (long)wait.TotalMilliseconds;

    /// <summary>Nothing of this while a game is open, a click on Update runs, or what the download would disturb.</summary>
    bool FetchFits() => AutoUpdatesOn && !_updating && !_removing && !_closingDone && !_closeBusy && !_ntRunning && !_changingIp
        && !RegionGames.All.Any(g => g.IsRunning) && !FullScreen.InFront();

    async Task<bool> MayFetch() => FetchFits() && await AskHomeNet() && FetchFits();

    async Task FetchUpdate(long opened)
    {
        if (Environment.TickCount64 < _fetchNotBefore || SinceTick(opened) < UpdateRetry.AfterStart || _checkingUpdate || !AutoUpdatesOn) return;
        if (UpdateRetry.Read() != null || !UpdateAuto.WorthAsking(_s.UpdateLatest, _s.UpdateLatestTest, _s.TestVersions, AppInfo.Version)) return;
        if (!await MayFetch()) return;
        FetchAgainIn(UpdateAuto.FailedFor);
        Updater.Release latest = null;
        try
        {
            using var net = HomeNet.Handler();
            using (var cts = new CancellationTokenSource(20000)) latest = await UpdateFailure.At(UpdateStep.Search, () => Updater.LatestFromApi(false, net, cts.Token));
            if (!UpdateAuto.MayDownload(latest, AppInfo.Version)) { FetchAgainIn(UpdateAuto.LookAgain(latest, AppInfo.Version)); return; }
            Log.Info($"Update {latest.Version}: downloading it to install by itself (Settings > Updates).");
            var sha = await HomeNet.While(MayFetch, TimeSpan.FromSeconds(2), ct => Updater.Download(latest, null, ct, net));
            // A click on Update came in meanwhile: the file is its own now
            if (_updating) return;
            var now = DateTime.UtcNow;
            if (!FetchFits() || !UpdateRetry.Write(new(latest.Version, sha, now, now, 0, Auto: true))) { Updater.DropKept(); return; }
            Log.Ok($"Update {latest.Version} downloaded, SHA-256 matches ({sha[..12]}…). It installs when nothing is going on.");
        }
        catch (OperationCanceledException) { Log.Info($"Update{(latest == null ? "" : " " + latest.Version)}: the automatic download stopped. It starts again later."); }
        catch (Exception ex)
        {
            Log.Info(UpdateFailure.LogLine(ex, latest?.Version) + " Trying again later.");
            if (UpdateFailure.Of(ex) == UpdateFailKind.NotVerified) FetchAgainIn(UpdateAuto.NothingFor);
        }
    }
}
