using SRT.Core;

namespace SRT;

// Closing the app while an update you accepted downloads (Core/UpdateDownload.cs): X, Alt+F4 and Quit ask first. Never when Windows signs
// out or shuts down, nor when the update itself restarts the app (the download is over by then).
public partial class MainWindow
{
    readonly UpdateDownload _download = new();

    /// <summary>The question before the close goes on. Keep downloading, Esc and the X of the question leave the app open.</summary>
    async Task CloseDuringDownload()
    {
        if (_closeAsking) return;   // a question about closing is already on screen
        _closeAsking = true;
        bool close;
        try { close = await _download.MayClose(AskCloseAnyway, () => Telemetry.Count(UpdateDownload.ClosedCount)); }
        finally { _closeAsking = false; }
        if (close) Close();
        else _quitting = false;
    }

    async Task<bool> AskCloseAnyway()
    {
        await AfterCancelledClose();
        return !await Ask(Loc.T("The update is still downloading"),
            Loc.T("If you close Pickroute now, the download stops and nothing is installed. You keep the version you have and can click Update again later."),
            Loc.T("Keep downloading"), Loc.T("Close anyway")) && _dialogCancelClicked;
    }

    void DownloadClosed(string version)
    {
        Log.Info($"Update {version}: the app closed before it was installed. Nothing changed.");
        Updater.DropDownload();
    }

    /// <summary>The app is going with the download still running and nobody was asked: Windows signing out or shutting down.</summary>
    void CountDownloadClosed()
    {
        if (_download.Running) Telemetry.Count(UpdateDownload.ClosedCount);
    }
}
