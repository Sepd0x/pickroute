namespace SRT.Core;

/// <summary>
/// The download of an update you accepted, and what closing the app does to it. Closing lost the download without a word, and the update
/// was never heard of again. Now closing asks first. Finishing it at the next start instead would mean an install nobody clicked at that
/// moment, from a file left on the disk; asking leaves nothing behind.
/// </summary>
public sealed class UpdateDownload
{
    /// <summary>The usage count of a download that ended because the app was closed (or Windows shut down).</summary>
    public const string ClosedCount = "update_closed";

    CancellationTokenSource _stop;
    TaskCompletionSource _asking;

    /// <summary>Downloading, or downloaded and waiting for the question about closing.</summary>
    public bool Running => _stop is { IsCancellationRequested: false };

    /// <summary>
    /// Runs the download. Null when the app is closing instead: stopped, or finished under the question and closed anyway, so it isn't
    /// installed. While that question is open a finished download waits for its answer: the app never restarts under it.
    /// </summary>
    public async Task<string> Run(Func<CancellationToken, Task<string>> download)
    {
        var stop = _stop = new CancellationTokenSource();
        _counted = false;
        try
        {
            var sha = await download(stop.Token);
            while (_asking is { } asking) await asking.Task;
            return stop.IsCancellationRequested ? null : sha;
        }
        catch (Exception) when (stop.IsCancellationRequested) { return null; }   // stopped by the close: not a failure to show or count
        finally { _stop = null; }
    }

    /// <summary>Close anyway was the answer: the close goes on, and can still be cancelled at its next question (protection, a game open).</summary>
    public bool Leaving { get; private set; }

    /// <summary>
    /// Asks whether to close with the download running (<paramref name="closeAnyway"/>: true to close). A yes doesn't stop it yet: the close
    /// can still be cancelled, so it goes on until <see cref="Closing"/> or <see cref="Stays"/>, and is never installed in between. False:
    /// the app stays open, also when the question is already on screen or couldn't be shown.
    /// </summary>
    public async Task<bool> MayClose(Func<Task<bool>> closeAnyway)
    {
        if (_asking != null) return false;
        _asking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try { return Leaving = await closeAnyway(); }
        finally { if (!Leaving) Stays(); }
    }

    /// <summary>The close was cancelled after Close anyway: the download goes on as if it hadn't been asked.</summary>
    public void Stays()
    {
        Leaving = false;
        var asking = _asking;
        _asking = null;
        asking?.TrySetResult();
    }

    /// <summary>The app is closing for sure: the download stops.</summary>
    /// <param name="stopped">Called when there was one to stop (not one that had already failed under the question).</param>
    public void Closing(Action stopped)
    {
        if (Running) { CountClosed(stopped); _stop.Cancel(); }
        Stays();
    }

    bool _counted;

    /// <summary>
    /// The app is going with a download running: <paramref name="count"/> is called once per download. When Windows signs out, the stats'
    /// last report and the window's own close both come here, in either order.
    /// </summary>
    public void CountClosed(Action count)
    {
        if (!Running || _counted) return;
        _counted = true;
        count();
    }
}

public static partial class Updater
{
    /// <summary>
    /// The download was stopped to close the app: what it left goes now (at the next start, <see cref="CleanupOld"/>, when it can't be
    /// deleted yet). An exe Windows blocked before stays while it is still kept: it is checked again before it is ever installed
    /// (<see cref="CheckKept"/>).
    /// </summary>
    public static void DropDownload()
    {
        try { if (File.Exists(NewExe + ".part")) File.Delete(NewExe + ".part"); } catch { }
        if (UpdateRetry.Read() == null) DropKept();
    }
}
