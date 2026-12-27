using System.Windows;
using SRT.Core;

namespace SRT;

// A version you accepted with Update and that Windows blocked: the app asks Windows again later (Core/UpdateRetry.cs decides when).
// No window and no question. It installs only while nothing is going on; otherwise the Update button stays, as before.
public partial class MainWindow
{
    /// <summary>When this run last tried (or kept a version from a click), by a counter that doesn't follow the PC's clock.</summary>
    long? _retryTriedAt;
    long _retryNotBefore;

    static TimeSpan SinceTick(long tick) => TimeSpan.FromMilliseconds(Environment.TickCount64 - tick);

    /// <summary>
    /// After an Update that failed: keeps the version when it was Windows that blocked it and it can change its mind. True when the app
    /// is going to try again by itself, and only then does the message say so.
    /// </summary>
    /// <param name="version">The version <paramref name="sha"/> belongs to: the one that was being installed.</param>
    bool KeepForLater(Exception ex, string sha, string version)
    {
        if (sha == null || version == null || !_s.CheckUpdates || UpdateFailure.Of(ex) != UpdateFailKind.WindowsRefused || !UpdateRetry.MayChangeItsMind(ex)) return false;
        // No longer the version the app would install (a newer one was found, or Get test versions was turned off): the later try would
        // forget it without a word, so it isn't promised
        if (_update?.Version != version) return false;
        var now = DateTime.UtcNow;
        if (!UpdateRetry.Write(new(version, sha, now, now, 1))) return false;
        _retryTriedAt = Environment.TickCount64;
        return true;
    }

    /// <summary>Looks every few minutes whether it is time; almost always that is only reading a small file that isn't there.</summary>
    async Task RetryBlockedUpdates()
    {
        if (_demo || Rec.On || !Updater.CanSelfUpdate) return;
        var opened = Environment.TickCount64;
        while (!_closingDone)
        {
            await Task.Delay(UpdateRetry.AfterStart);
            try { await RetryBlockedUpdate(opened); }
            catch (Exception ex) { Log.Warn("Update: the later try failed: " + ErrorWords.Of(ex)); }
        }
    }

    UpdateRetry.Moment RetryMoment(long opened, bool accepted = false) => new(DateTime.UtcNow, AppInfo.Version, SinceTick(opened),
        _retryTriedAt is { } t ? SinceTick(t) : null, _s.CheckUpdates, RegionGames.All.Any(g => g.IsRunning) || FullScreen.InFront(), NothingGoingOn(), accepted);

    bool NothingGoingOn() => UpdateRetry.Quiet(DoingNow());

    /// <summary>What a restart would cut now, with nobody asked. In use: the window is in front.</summary>
    UpdateRetry.Doing DoingNow() => new(
        Protection: _protOn, Closing: _closingDone || _closeBusy || _removing, Command: CommandBusy, Check: _checkingUpdate, FirstStart: _doorsDue, WaitingForSlot: _fullServer != null,
        Question: LayerOpen(), Panel: PagePanel.Visibility == Visibility.Visible, OtherWindow: OwnedWindows.Count > 0, InUse: UpdateRetry.InFront(IsVisible, IsActive, WindowState == WindowState.Minimized),
        Backup: _backingUp || _autoBackupRunning, Automation: _autoServerBusy || _autoProfilesBusy || AutoSetups.Any(s => _auto?.RunningStep(s?.Id) != null),
        Idle: _idleStarting || _games?.Idling is { Count: > 0 }, Profiles: _profBusy, SteamStep: _steamSwitch is { IsCompleted: false }, Cleanup: _cleanBusy,
        Achievements: _achBusy, NetworkTest: _ntRunning, PlayIn: _playInBusy, SendingReport: _fbBusy, PhoneStep: TetherBusy || _iphoneReconnecting, Undoing: _undoing);

    async Task RetryBlockedUpdate(long opened)
    {
        if (_updating || _removing || _closingDone || _checkingUpdate || Environment.TickCount64 < _retryNotBefore) return;
        if (UpdateRetry.Read() is not { } kept) return;
        switch (UpdateRetry.Decide(kept, RetryMoment(opened), _s.UpdateLatest))
        {
            case UpdateRetry.Step.Forget: ForgetBlocked(kept, "it is no longer due"); return;
            case UpdateRetry.Step.GiveUp:
                ForgetBlocked(kept, "7 days went by");
                // Said once only: a warning stays unread in the notice center
                if (UpdateRetry.Read() == null) Toast(UpdateRetry.GaveUpSays(kept.Version), Tone.Warn);   // still there (a file that can't be deleted): it would be said again and again
                return;
            case not UpdateRetry.Step.Ask: return;
        }
        _updating = true;   // Update and this never at the same time
        UpdateBtn.IsEnabled = false;
        var installing = false;
        try
        {
            string sha;
            try
            {
                Updater.Release latest;
                using (var cts = new CancellationTokenSource(20000)) latest = await UpdateFailure.At(UpdateStep.Search, () => Updater.Latest(_s.TestVersions, cts.Token));
                // Taken back, replaced by a newer one, or without its files: not the version you accepted any more
                if (latest == null || UpdateRetry.Decide(kept, RetryMoment(opened), _s.UpdateLatest, latest) == UpdateRetry.Step.Forget) { ForgetBlocked(kept, "GitHub has another latest version"); return; }
                sha = await Updater.CheckKept(latest);
                if (sha == null) { ForgetBlocked(kept, "the downloaded file is gone or changed"); return; }
                _update = latest;
            }
            catch (Exception ex) when (UpdateFailure.Of(ex) == UpdateFailKind.NotVerified) { Log.Warn(UpdateFailure.LogLine(ex, kept.Version)); ForgetBlocked(kept, "it didn't pass the check"); return; }
            catch (Exception ex)
            {
                // GitHub wasn't asked about anything Windows knows of: this doesn't count as a try, and an hour is enough
                Log.Info(UpdateFailure.LogLine(ex, kept.Version) + " Trying again later.");
                _retryNotBefore = Environment.TickCount64 + (long)TimeSpan.FromHours(1).TotalMilliseconds;
                return;
            }
            if (_removing || _closingDone) return;
            // Written before asking: if the app closes in the middle, the next start still knows it did
            _retryTriedAt = Environment.TickCount64;
            kept = kept with { Last = DateTime.UtcNow, Tries = kept.Tries + 1 };
            if (!UpdateRetry.Write(kept)) return;
            var state = AppIds.Args.UpdateState(_protOn);
            var (visible, minimized) = (IsVisible, WindowState == WindowState.Minimized);
            bool MayInstall() => UpdateRetry.Decide(kept, RetryMoment(opened, accepted: true), _s.UpdateLatest) == UpdateRetry.Step.Install;
            async Task<bool> GoOn()
            {
                if (!MayInstall()) return false;
                await Telemetry.BeforeRestartAsync();
                // The report can take a few seconds and the window isn't held meanwhile: something may have started
                if (!MayInstall() || !BeginSwap()) { Telemetry.AfterFailedRestart(); return false; }
                installing = true;
                Log.Ok($"Update {kept.Version}: Windows accepts it now, and nothing is going on. Restarting.");
                return true;
            }
            // GoOn runs on the window's thread, and only this worker waits for it
            await Task.Run(() => Updater.Install(sha, () => Dispatcher.Invoke(PrepareExitForUpdate), state, null, () => Dispatcher.Invoke(GoOn).GetAwaiter().GetResult(), visible, minimized, leaving: () => _sessionEnding));
            if (installing && !_closingDone) Telemetry.AfterFailedRestart();   // Windows is going: nothing was renamed, and it stays kept
            else if (installing) { EndSwap(); Application.Current.Shutdown(); }
            else
            {
                Log.Info($"Update {kept.Version}: Windows accepts it now, but something is going on. The Update button installs it.");
                UpdateRetry.TellAccepted(kept, RetryMoment(opened).GameOpen, SayAccepted);
            }
        }
        catch (Exception ex)
        {
            Log.Warn(UpdateFailure.LogLine(ex, kept.Version, AppInfo.Version));
            if (!installing) return;   // refused again: only the Log says so
            Telemetry.AfterFailedRestart();
            StayAfterFailedUpdate();
            // The usual exe isn't back at its name: this one has to be said
            if (UpdateFailure.Of(ex) == UpdateFailKind.RollbackFailed) ToastWithReleasePage(UpdateFailureSays(ex, AppInfo.Version), Tone.Error, _update?.Version == kept.Version ? _update : null);
        }
        finally { _updating = false; UpdateBtn.IsEnabled = true; EndSwap(); }
    }

    /// <summary>Windows accepts the version now: good news, so a note and not a warning, but said once only, so it stays unread on the bell.</summary>
    void SayAccepted(string text) => ToastUnread(text, Tone.Info);

    static void ForgetBlocked(UpdateRetry.Kept kept, string why)
    {
        Log.Info($"Update {kept.Version}: the app won't try it again by itself ({why}). The Update button still works.");
        UpdateRetry.Forget();
        Updater.DropKept();
    }
}
