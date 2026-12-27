using System.IO;
using System.Windows;
using SRT.Core;

namespace SRT;

// A version you accepted with Update and that Windows blocked: the app asks Windows again later (Core/UpdateRetry.cs decides when).
// No window and no question. It installs only while nothing is going on; otherwise the Update button stays, as before.
// With Install updates automatically, the version MainWindow.UpdateAuto.cs downloaded comes this same way.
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

    bool _handedOver;

    /// <summary>
    /// The version nobody is waiting for starts now. What this copy only has in memory goes to disk first, where the new one reads it, and
    /// from here this copy writes nothing in the settings folder: as it closed it used to save its own settings over the new one's.
    /// </summary>
    void HandOver()
    {
        try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save the settings before the new version starts: " + ex.Message); }
        try { SaveSeenOnClose(); } catch (Exception ex) { Log.Warn("Couldn't save the player flags before the new version starts: " + ex.Message); }
        PrepareExitForUpdate();   // the crash marker goes while this copy can still delete it
        Paths.ReadOnly = _handedOver = true;
    }

    /// <summary>The new version didn't start and this copy goes on: it writes again. First of all, or what went wrong wouldn't be written down.</summary>
    void TakeBack()
    {
        if (_handedOver) Paths.ReadOnly = _handedOver = false;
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
            try { await FetchUpdate(opened); }
            catch (Exception ex) { Log.Warn("Update: the automatic one failed: " + ErrorWords.Of(ex)); }
        }
    }

    UpdateRetry.Moment RetryMoment(long opened, bool accepted = false) => new(DateTime.UtcNow, AppInfo.Version, SinceTick(opened),
        _retryTriedAt is { } t ? SinceTick(t) : null, _s.CheckUpdates, RegionGames.All.Any(g => g.IsRunning) || FullScreen.InFront(), NothingGoingOn(), accepted, AutoUpdatesOn, _onHomeNet);

    /// <summary>With Windows' yes: everything still holds for the kept version, right now.</summary>
    bool MayInstall(UpdateRetry.Kept kept, long opened, Updater.Release latest) =>
        UpdateRetry.Decide(kept, RetryMoment(opened, accepted: true), KnownFor(kept), latest) == UpdateRetry.Step.Install;

    /// <summary>The newest version the app knows of, for this kept one: a test version says nothing about an automatic one, always stable.</summary>
    string KnownFor(UpdateRetry.Kept kept) => kept.Auto ? UpdateAuto.KnownStable(_s.UpdateLatest, _s.UpdateLatestTest) : _s.UpdateLatest;

    bool NothingGoingOn() => UpdateRetry.Quiet(DoingNow());

    /// <summary>When the window last stopped being in front, by the same counter. Null: it never was in this run.</summary>
    long? _leftAt;
    TimeSpan? SinceLeft => _leftAt is { } left ? SinceTick(left) : null;
    bool WindowInFront => UpdateRetry.InFront(IsVisible, IsActive, WindowState == WindowState.Minimized);

    protected override void OnDeactivated(EventArgs e)
    {
        _leftAt = Environment.TickCount64;
        base.OnDeactivated(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        LeftByMinimizing(WindowState == WindowState.Minimized, IsActive);
        base.OnStateChanged(e);
    }

    /// <summary>With no other window to take its place, a minimized one stays active and nothing says that they left (<see cref="UpdateRetry.InFront"/>).</summary>
    void LeftByMinimizing(bool minimized, bool active)
    {
        if (minimized && active) _leftAt = Environment.TickCount64;
    }

    /// <summary>What a restart would cut now, with nobody asked. In use: the window is in front, or was a moment ago.</summary>
    UpdateRetry.Doing DoingNow() => new(
        Protection: _protOn, Closing: _closingDone || _closeBusy || _removing, Command: CommandBusy, Check: _checkingUpdate, FirstStart: _doorsDue,
        WaitingForSlot: _fullServer != null || _slotServer != null && _slotTimer.IsEnabled,   // a slot that opened and was only told isn't waited for any more
        Question: LayerOpen(), Panel: PagePanel.Visibility == Visibility.Visible, OtherWindow: OwnedWindows.Count > 0, InUse: UpdateRetry.InUse(WindowInFront, SinceLeft),
        Backup: _backingUp || _autoBackupRunning, Automation: _autoServerBusy || _autoProfilesBusy || AutoSetups.Any(s => _auto?.RunningStep(s?.Id) != null),
        Idle: _idleStarting || _games?.Idling is { Count: > 0 }, Profiles: _profBusy, SteamStep: _steamSwitch is { IsCompleted: false }, Cleanup: _cleanBusy,
        Achievements: _achBusy, NetworkTest: _ntRunning, PlayIn: _playInBusy, SendingReport: _fbBusy, PhoneStep: TetherBusy || _iphoneReconnecting, Undoing: _undoing);

    async Task RetryBlockedUpdate(long opened)
    {
        if (_updating || _removing || _closingDone || _checkingUpdate || _opensNext != null || Environment.TickCount64 < _retryNotBefore) return;
        if (UpdateRetry.Read() is not { } kept) return;
        if (kept.Stopped)   // only a note: it goes once it is installed or a newer version is out
        {
            if (UpdateRetry.Decide(kept, RetryMoment(opened), KnownFor(kept)) == UpdateRetry.Step.Forget) ForgetBlocked(kept, "it is no longer due");
            return;
        }
        kept = SayItWaits(kept, RetryMoment(opened).GameOpen);
        if (kept.Auto && AutoUpdatesOn && !await AskHomeNet()) return;   // not even GitHub is asked over the phone or a limited connection
        if (_updating || _removing || _closingDone || UpdateRetry.Read() != kept) return;
        switch (UpdateRetry.Decide(kept, RetryMoment(opened), KnownFor(kept)))
        {
            case UpdateRetry.Step.Forget: ForgetBlocked(kept, "it is no longer due"); return;
            case UpdateRetry.Step.GiveUp when kept.Auto: StopAuto(kept.Version, "Windows blocked it for 7 days"); return;
            case UpdateRetry.Step.GiveUp:
                ForgetBlocked(kept, "7 days went by");
                // Said once only: a warning stays unread in the notice center
                if (UpdateRetry.Read() == null) Toast(UpdateRetry.GaveUpSays(kept.Version), Tone.Warn);   // still there (a file that can't be deleted): it would be said again and again
                return;
            case not UpdateRetry.Step.Ask: LogWhyItWaits(kept); return;
        }
        // Asking now would spend this try on a message: it can't install yet, and the next one is 12 hours away. The next look asks
        if (UpdateRetry.JustLeft(WindowInFront, SinceLeft)) return;
        _updating = true;   // Update and this never at the same time
        UpdateBtn.IsEnabled = false;
        var installing = false;
        var (before, triedBefore) = (kept, _retryTriedAt);
        // Nothing was refused and nothing failed: an automatic one doesn't count this time
        void NotATry() { UpdateRetry.Write(before); _retryTriedAt = triedBefore; }
        try
        {
            string sha;
            Updater.Release latest;
            try
            {
                using var net = kept.Auto ? HomeNet.Way() : null;
                using (var cts = new CancellationTokenSource(20000))
                    latest = await UpdateFailure.At(UpdateStep.Search, () => kept.Auto ? UpdateAuto.Find(net, cts.Token) : Updater.Latest(_s.TestVersions, cts.Token));
                // Taken back, replaced by a newer one, or without its files: not the version you accepted any more
                var now = UpdateRetry.Decide(kept, RetryMoment(opened), KnownFor(kept), latest);
                if (latest == null || now == UpdateRetry.Step.Forget) { ForgetBlocked(kept, "GitHub has another latest version"); return; }
                if (kept.Auto && now != UpdateRetry.Step.Ask) { PutOff(kept, latest); return; }   // changed on GitHub in the last 24 hours, or something started meanwhile
                sha = await Updater.CheckKept(latest, handler: net);
                if (sha == null && kept.Auto) { StopAuto(kept.Version, "the downloaded file is gone or changed"); return; }
                if (sha == null) { ForgetBlocked(kept, "the downloaded file is gone or changed"); return; }
                _update = latest;
            }
            catch (Exception ex) when (UpdateFailure.Of(ex) == UpdateFailKind.NotVerified)
            {
                Log.Warn(UpdateFailure.LogLine(ex, kept.Version));
                if (kept.Auto) StopAuto(kept.Version, "it didn't pass the check"); else ForgetBlocked(kept, "it didn't pass the check");
                return;
            }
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
            // The 7 days of an automatic one count from its first try: until then it only waited for a good moment
            kept = kept with { First = kept.Auto && kept.Tries == 0 ? DateTime.UtcNow : kept.First, Last = DateTime.UtcNow, Tries = kept.Tries + 1 };
            if (!UpdateRetry.Write(kept)) return;
            var (visible, minimized) = (IsVisible, WindowState == WindowState.Minimized);
            async Task<bool> GoOn()
            {
                if (!MayInstall(kept, opened, latest)) return false;
                await Telemetry.BeforeRestartAsync();
                if (kept.Auto) await AskHomeNet();
                // The report can take a few seconds and the window isn't held meanwhile: something may have started
                if (!MayInstall(kept, opened, latest) || !BeginSwap()) { Telemetry.AfterFailedRestart(); return false; }
                installing = true;
                Log.Ok($"Update {kept.Version}: Windows accepts it now, and nothing is going on. Restarting.");
                return true;
            }
            // Right before the new one starts: a game opened, or protection turned on, while its file was checked in place stops it. The
            // goodbye is in the same turn of the window: nothing can be turned on between the two
            string state = null;
            bool Still()
            {
                if (MayInstall(kept, opened, latest)) { state = LeaveForNew(HandOver); return true; }
                installing = false;
                Telemetry.AfterFailedRestart();
                return false;
            }
            // GoOn and Still run on the window's thread, and only this worker waits for them
            await Task.Run(() => Updater.Install(sha, () => state, null, () => Dispatcher.Invoke(GoOn).GetAwaiter().GetResult(), visible, minimized, () => Dispatcher.Invoke(Still), byItself: true, leaving: () => _sessionEnding));
            if (installing && !_closingDone)   // Windows is going: nothing was renamed, and it stays kept
            {
                Telemetry.AfterFailedRestart();
                if (kept.Auto) NotATry();
            }
            else if (installing) { EndSwap(); Application.Current.Shutdown(); }
            else if (kept.Auto)
            {
                // The next quiet moment does it, a few minutes from now
                Log.Info($"Update {kept.Version}: something started meanwhile. It installs by itself later.");
                NotATry();
            }
            else
            {
                Log.Info($"Update {kept.Version}: Windows accepts it now, but something is going on. The Update button installs it.");
                UpdateRetry.TellAccepted(kept, RetryMoment(opened).GameOpen, SayAccepted);
            }
        }
        catch (Exception ex)
        {
            TakeBack();
            if (ex is Updater.RollbackFailedException { OpensNextTime: true }) { KeepInPlace(ex, kept.Version); return; }
            Log.Warn(UpdateFailure.LogLine(ex, kept.Version, AppInfo.Version));
            // Another program holds a file: not a try, only later (an hour, not 12)
            if (kept.Auto && UpdateAuto.FileInUse(ex))
            {
                NotATry();
                _retryNotBefore = Environment.TickCount64 + (long)UpdateAuto.FailedFor.TotalMilliseconds;
            }
            // A version that went back badly is said below, with what to do
            if (kept.Auto && UpdateAuto.GivesUp(ex, kept.Tries)) StopAuto(kept.Version, "it failed " + (kept.Tries == 1 ? "once" : kept.Tries + " times"), say: UpdateFailure.Of(ex) != UpdateFailKind.RollbackFailed);
            if (!installing && UpdateFailure.Of(ex) != UpdateFailKind.RollbackFailed) return;   // refused again: only the Log says so
            Telemetry.AfterFailedRestart();
            StayAfterFailedUpdate();
            // The usual exe isn't back at its name: this one has to be said
            if (UpdateFailure.Of(ex) == UpdateFailKind.RollbackFailed) ToastWithReleasePage(UpdateFailureSays(ex, AppInfo.Version), Tone.Error, _update?.Version == kept.Version ? _update : null);
        }
        finally { _updating = false; UpdateBtn.IsEnabled = true; EndSwap(); }
    }

    /// <summary>What the app says about a new version already at the usual name while this copy, renamed, is still open. Null: there is none.</summary>
    string _opensNext;

    /// <summary>
    /// Something started right before the new version did, and another program held its file, so this copy couldn't go back to its name. The
    /// new one stays, checked: it opens next time, and until then nothing is downloaded, installed or given up on.
    /// </summary>
    void KeepInPlace(Exception ex, string version)
    {
        _opensNext = UpdateFailureSays(ex, AppInfo.Version, next: version);
        Log.Info($"Update {version}: something started right before it did, and another program held its file. It is in place and opens the next time the app does."
            + (ex is Updater.RollbackFailedException at ? $" The version before it is at {at.OldExe}: if the new one doesn't open, rename it to {Path.GetFileName(at.Exe)}." : ""));
        UpdateRetry.Forget();
        KeepUpdatedToSay(version);   // it opens without --updated: the next start says it
        ToastUnread(_opensNext, Tone.Info);
    }

    /// <summary>Windows accepts the version now: good news, so a note and not a warning, but said once only, so it stays unread on the bell.</summary>
    void SayAccepted(string text) => ToastUnread(text, Tone.Info);

    void ForgetBlocked(UpdateRetry.Kept kept, string why)
    {
        if (kept.Auto && !Updater.IsNewer(KnownFor(kept), kept.Version)) FetchAgainIn(UpdateAuto.NothingFor);   // never downloaded again and again; a newer one doesn't wait
        Log.Info(kept.Auto ? $"Update {kept.Version}: the downloaded file isn't kept ({why}). The Update button still works."
            : $"Update {kept.Version}: the app won't try it again by itself ({why}). The Update button still works.");
        UpdateRetry.Forget();
        Updater.DropKept();
    }
}
