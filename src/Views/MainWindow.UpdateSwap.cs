using SRT.Core;

namespace SRT;

// While an update's files change names (Updater.Swap) and the new copy starts, there can be a moment with no exe at the usual name: the
// app never exits in it. A close waits for the end, whichever it is. When Windows signs out or shuts down nothing may hold it up for long: a
// swap that hasn't renamed anything stops, and one in the middle gets up to a second to have an exe in place again. If even that isn't
// enough, Windows was asked before the first rename to put the app back (Updater.RestoreAtReboot), which it does only on a real restart of
// the PC: not after a sign-out, nor after a shutdown with fast startup.
public partial class MainWindow
{
    /// <summary>The usual name of the app, which a swap under way leaves empty for a moment.</summary>
    string _swapExe;

    /// <summary>Windows is going, on the window's thread. Looks at the file and not at <see cref="_swap"/>: the swap's end needs this thread.</summary>
    void LetSwapFillTheName()
    {
        if (_swap != null && !Updater.WaitForExe(_swapExe, TimeSpan.FromSeconds(1)))
            Log.Warn("Windows is signing out in the middle of an update, with no app at its usual name yet.");
    }

    /// <summary>Set from before the first rename until the new copy started or the old one is back. Only the window's thread touches it.</summary>
    TaskCompletionSource _swap;

    /// <summary>The last question before the first rename. False: the app is already on its way out, so nothing is renamed.</summary>
    bool BeginSwap()
    {
        if (_closingDone || _sessionEnding) return false;
        _swapExe = Environment.ProcessPath;
        _swap = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return true;
    }

    /// <summary>
    /// Right before the new copy starts: this one lets go of what it needs (<paramref name="letGo"/>), and says how protection is now. Both in
    /// one turn of the window's thread: from there on this copy takes no command, so what the new one is told stays true.
    /// </summary>
    string LeaveForNew(Action letGo)
    {
        letGo();
        return AppIds.Args.UpdateState(_protOn);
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
