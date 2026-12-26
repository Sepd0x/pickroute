using SRT.Core;

namespace SRT;

// While an update's files change names (Updater.Swap) and the new copy starts, there can be a moment with no exe at the usual name: the
// app never exits in it. A close waits for the end, whichever it is. Not when Windows signs out or shuts down (nothing may hold that up):
// Windows was asked, before the first rename, to put the app back when the PC restarts (Updater.RestoreAtReboot).
public partial class MainWindow
{
    /// <summary>Set from before the first rename until the new copy started or the old one is back. Only the window's thread touches it.</summary>
    TaskCompletionSource _swap;

    /// <summary>The last question before the first rename. False: the app is already on its way out, so nothing is renamed.</summary>
    bool BeginSwap()
    {
        if (_closingDone || _sessionEnding) return false;
        _swap = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return true;
    }

    void EndSwap()
    {
        var swap = _swap;
        _swap = null;
        swap?.TrySetResult();
    }

    /// <summary>What a close waits for: the swap under way, or null (none, or Windows is going).</summary>
    Task SwapToWaitFor() => _sessionEnding ? null : _swap?.Task;

    /// <summary>The close goes on from the start once the swap ended: with the new copy started it only leaves, otherwise it is a close like any other.</summary>
    async Task FinishSwapThenClose(Task swap)
    {
        _closeBusy = true;   // a second X waits for this (CloseWaits)
        Log.Info("Closing: the update is putting its files in place; letting it finish first.");
        Toast(Loc.T("Finishing the update before closing…"), Tone.Info);
        await swap;
        _closeBusy = false;
        Close();
    }
}
