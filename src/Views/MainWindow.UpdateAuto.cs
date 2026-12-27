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
    int _fetchFailed;   // downloads that failed in a row

    /// <summary>The choice as it is now, read each time: taking it back stops whatever is on its way.</summary>
    bool AutoUpdatesOn => UpdateChoice.Automatic(_s.UpdateInstall, _s.CheckUpdates, CanInstallUpdates);

    async Task<bool> AskHomeNet() => _onHomeNet = await HomeNet.Ask(() => _last);

    void FetchAgainIn(TimeSpan wait) => _fetchNotBefore = Environment.TickCount64 + (long)wait.TotalMilliseconds;

    /// <summary>Nothing of this while a game is open, a click on Update runs, or what the download would disturb.</summary>
    bool FetchFits() => AutoUpdatesOn && _opensNext == null && !_updating && !_removing && !_closingDone && !_closeBusy && !_ntRunning && !_changingIp
        && !RegionGames.All.Any(g => g.IsRunning) && !FullScreen.InFront();

    async Task<bool> MayFetch() => FetchFits() && await AskHomeNet() && FetchFits();

    /// <summary>The app stops with this version: its file goes, a note stays so it is never tried by itself again, and it is said once.</summary>
    void StopAuto(string version, string why, bool say = true)
    {
        Log.Warn($"Update {version}: the app won't install it by itself ({why}). The Update button still works.");
        Updater.DropKept();
        if (!UpdateRetry.Write(UpdateAuto.Stop(version, DateTime.UtcNow))) { UpdateRetry.Forget(); FetchAgainIn(UpdateAuto.NothingFor); return; }   // not written down: said again and again otherwise
        if (say) Toast(UpdateRetry.GaveUpSays(version), Tone.Warn);   // a warning stays unread in the notice center
    }

    /// <summary>
    /// A downloaded version still waiting for its moment after days: said once, with Update a click away. Written down first, or it
    /// would come back every few minutes. Gives back the note as it is now.
    /// </summary>
    UpdateRetry.Kept SayItWaits(UpdateRetry.Kept kept, bool gameOpen)
    {
        if (!AutoUpdatesOn || !UpdateAuto.SaysItWaits(kept, DateTime.UtcNow, gameOpen) || !UpdateRetry.Write(kept with { Told = true })) return kept;
        _noticeUnread = true;   // it stays unread on the bell: the window is often hidden
        try { Toast(UpdateToast(kept.Version, false), Tone.Info, Loc.T("Update"), () => { Update_Click(UpdateBtn, null); return Task.CompletedTask; }); }
        finally { _noticeUnread = false; }
        return kept with { Told = true };
    }

    string _waitLogged;

    /// <summary>Why an automatic version isn't here yet, in the Log: once, and again only when the reason changes. Null: no reason now.</summary>
    void LogWait(string line)
    {
        if (line == _waitLogged) return;
        _waitLogged = line;
        if (line != null) Log.Info(line);
    }

    void LogTooNew(Updater.Release latest) => LogWait(UpdateAuto.OnlyTooNew(latest, AppInfo.Version)
        ? $"Update {latest.Version}: not downloaded by itself yet: it was last changed on GitHub less than 24 hours ago." : null);

    void LogWhyItWaits(UpdateRetry.Kept kept)
    {
        if (!kept.Auto) return;   // one you clicked says it with a message of its own
        LogWait(UpdateRetry.WhyWaits(DoingNow(), RegionGames.All.Any(g => g.IsRunning), FullScreen.InFront()) is string why
            ? $"Update {kept.Version}: downloaded, not installed yet: {why}." : null);
    }

    /// <summary>GitHub's answer put off a version already downloaded: asked again later, not at every look. With nothing wrong in the release,
    /// something started in the app meanwhile, and the next look says what.</summary>
    void PutOff(UpdateRetry.Kept kept, Updater.Release latest)
    {
        var wait = UpdateAuto.AskAgain(latest);
        if (wait == TimeSpan.Zero) return;
        _retryNotBefore = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        LogWait(UpdateAuto.OnlyTooNew(latest, AppInfo.Version)
            ? $"Update {kept.Version}: downloaded, not installed yet: it was last changed on GitHub less than 24 hours ago." : null);
    }

    async Task FetchUpdate(long opened)
    {
        if (Environment.TickCount64 < _fetchNotBefore || SinceTick(opened) < UpdateRetry.AfterStart || _checkingUpdate || !AutoUpdatesOn) return;
        var note = UpdateRetry.Read();
        if (note is { Stopped: false } || !UpdateAuto.WorthAsking(_s.UpdateLatest, _s.UpdateLatestTest, _s.TestVersions, AppInfo.Version)) return;
        if (!await MayFetch()) return;
        FetchAgainIn(UpdateAuto.FailedFor);
        Updater.Release latest = null;
        try
        {
            using var net = HomeNet.Way();
            using (var cts = new CancellationTokenSource(20000)) latest = await UpdateFailure.At(UpdateStep.Search, () => UpdateAuto.Find(net, cts.Token));
            if (note != null && !Updater.IsNewer(latest?.Version, note.Version)) { FetchAgainIn(UpdateAuto.NothingFor); return; }   // the one the app stopped with
            LogTooNew(latest);
            if (!UpdateAuto.MayDownload(latest, AppInfo.Version)) { FetchAgainIn(UpdateAuto.LookAgain(latest, AppInfo.Version)); return; }
            Log.Info($"Update {latest.Version}: downloading it to install by itself (Settings > Updates).");
            var sha = await HomeNet.While(MayFetch, TimeSpan.FromSeconds(2), ct => Updater.Download(latest, null, ct, net, byItself: true));
            // A click on Update came in meanwhile: the file is its own now
            if (_updating) return;
            var now = DateTime.UtcNow;
            if (!FetchFits() || !UpdateRetry.Write(new UpdateRetry.Kept(latest.Version, sha, now, now, 0, Auto: true) { Got = now })) { Updater.DropKept(); return; }
            _fetchFailed = 0;
            Log.Ok($"Update {latest.Version} downloaded, SHA-256 matches ({sha[..12]}…). It installs when nothing is going on.");
        }
        catch (OperationCanceledException) { Log.Info($"Update{(latest == null ? "" : " " + latest.Version)}: the automatic download stopped. It starts again later."); }
        catch (Exception ex)
        {
            if (latest != null && UpdateFailure.Of(ex) == UpdateFailKind.NotVerified) { Log.Warn(UpdateFailure.LogLine(ex, latest.Version)); StopAuto(latest.Version, "it didn't pass the check"); return; }
            Log.Info(UpdateFailure.LogLine(ex, latest?.Version) + " Trying again later.");
            FetchAgainIn(UpdateAuto.AfterFailure(++_fetchFailed));
        }
    }
}
