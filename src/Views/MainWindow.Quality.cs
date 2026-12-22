using SRT.Core;

namespace SRT;

// How good the phone connection is right now, and what the app does about it (warns, and drops Whole PC while it's bad)
public partial class MainWindow
{
    readonly List<LinkQuality> _quality = new();
    QualityLevel _qualityLevel;
    DateTime _qualityAt = DateTime.MinValue;
    bool _measuring;
    // Whole PC was dropped for a weak link in this run of the app, and a sample since then wasn't weak with protection on
    bool _droppedHere, _fineSinceDrop;

    /// <summary>Every 30 s with a trusted phone connection (the pings take about 2 s and use almost no data).</summary>
    async Task WatchQuality()
    {
        if (_demo || !_s.PartPhone || _measuring || _changingIp || _last?.Egress == null || (DateTime.Now - _qualityAt).TotalSeconds < 30) return;
        _measuring = true;
        _qualityAt = DateTime.Now;
        try
        {
            var q = await Quality.Measure(Net.EchoIp, _phone?.Ready == true ? _phone.NetType : null);
            if (_changingIp || _last?.Egress == null) return;   // the IP changed meanwhile: that sample is about the old cell
            _quality.Add(q);
            if (_quality.Count > 3) _quality.RemoveAt(0);
            Diag.Write("quality", new { q.AvgMs, q.JitterMs, q.LossPct, q.NetType, level = q.Level.ToString() });
            var before = _qualityLevel;
            _qualityLevel = Quality.Settled(_quality, _qualityLevel);
            _fineSinceDrop = FineSinceDrop(_fineSinceDrop, _droppedHere, _qualityLevel, _protOn);
            ShowQuality(q);
            if (_qualityLevel != before) OnQualityChanged(before, q);
            AutoRaise(new AutoEvent(AutoTrigger.LinkSample, DateTime.Now) { PingMs = AutoPing(q) });
        }
        finally { _measuring = false; }
    }

    /// <summary>After Change IP the phone may be on another cell: start over.</summary>
    void ResetQuality()
    {
        _quality.Clear();
        _qualityLevel = QualityLevel.Unknown;
        _qualityAt = DateTime.Now.AddSeconds(-20);   // first sample 10 s after the change, once the connection has settled
        ShowQuality(null);
    }

    /// <summary>
    /// With the phone's connection gone or its IP not checked yet (a Change IP, the cable out), the last measure says nothing: it is
    /// forgotten, and the row says what it waits for. It stayed "Good" for minutes with nothing going through.
    /// </summary>
    void QualityOnReport(GuardReport rep)
    {
        if (rep.Unprotected) return;   // the row says Off (HomeStatusUi)
        if (rep.Egress == null)
        {
            if (_quality.Count > 0 || _qualityLevel != QualityLevel.Unknown) ResetQuality();
            _cQuality.Ok = null;
            _cQuality.Waiting = false;
            _cQuality.Detail = Loc.T(rep.Candidate == null ? "Waiting for the phone" : "Waiting for the phone's IP");
        }
        else if (_quality.Count == 0) ShowQuality(null);
    }

    void ShowQuality(LinkQuality q)
    {
        _cQuality.Waiting = _qualityLevel == QualityLevel.Fair;
        _cQuality.Ok = _qualityLevel switch { QualityLevel.Good => true, QualityLevel.Bad => false, _ => null };
        _cQuality.Detail = q == null ? Loc.T("Measuring…") : _qualityLevel switch
        {
            QualityLevel.Good => Loc.F("Good · {0}", q.Text),
            QualityLevel.Fair => Loc.F("Fair · {0}", q.Text),
            QualityLevel.Bad => Loc.F("Weak · {0}", q.Text),
            _ => q.Text,
        };
    }

    bool WholePcOn => _s.WholePc;

    void OnQualityChanged(QualityLevel before, LinkQuality q)
    {
        if (_qualityLevel == QualityLevel.Bad)
        {
            Log.Warn($"The phone connection is weak ({Loc.En(q.Text)}). Expect lag in game. Change IP can land on another cell; moving the phone (near a window, off the PC case) also helps.");
            if (_s.AutoModeByQuality && WholePcOn && TryDropWholePc(q)) return;
            Toast(WholePcOn ? Loc.F("Weak mobile connection: {0}. Expect lag. Game only would leave more of it for CS2.", q.Text)
                : Loc.F("Weak mobile connection: {0}. Expect lag.", q.Text), Tone.Error);
        }
        else if (before == QualityLevel.Bad)
        {
            Log.Ok($"The phone connection is fine again ({Loc.En(q.Text)}).");
            if (MayRestoreWholePc) RestoreWholePc();
            else Toast(Loc.F("Mobile connection is fine again: {0}.", q.Text), true);
        }
        // After Change IP the level starts again from Unknown, so "back from Bad" never came and
        // Whole PC, dropped for a weak link, stayed off until CS2 closed. A first sample that isn't weak brings it back too.
        else if (WholePcBack(before, _qualityLevel, MayRestoreWholePc))
        {
            Log.Ok($"The phone connection is fine ({Loc.En(q.Text)}).");
            RestoreWholePc();
        }
    }

    /// <summary>Whole PC comes back: it was dropped for a weak link, and a sample after a fresh start (Unknown) isn't weak.</summary>
    public static bool WholePcBack(QualityLevel before, QualityLevel now, bool droppedForWeak) =>
        droppedForWeak && before == QualityLevel.Unknown && now is QualityLevel.Good or QualityLevel.Fair;

    /// <summary>A sample that isn't weak, with protection on, after Whole PC was dropped in this run: the connection was fine for real.</summary>
    public static bool FineSinceDrop(bool fineBefore, bool droppedHere, QualityLevel now, bool protOn) =>
        droppedHere && (fineBefore || (protOn && now is QualityLevel.Good or QualityLevel.Fair));

    /// <summary>
    /// The app may put back the Whole PC mode it dropped only when it dropped it in this run of the app (a value saved by another run, or
    /// one older than a mode you picked, never changes the mode), the connection was fine since with protection on, protection is still
    /// on and the phone is connected.
    /// </summary>
    public static bool MayRestore(string back, bool droppedHere, bool fineSinceDrop, bool protOn, bool phoneOn) =>
        back != null && droppedHere && fineSinceDrop && protOn && phoneOn;

    bool MayRestoreWholePc => MayRestore(_s.WholePcBeforeWeak, _droppedHere, _fineSinceDrop, _protOn, _last?.Egress != null);

    /// <summary>
    /// At start: a Whole PC mode dropped for a weak link in an earlier run isn't put back by itself, the mode you see stays. Clears it
    /// and says whether there was one.
    /// </summary>
    public static bool ForgetOldWeakDrop(Settings s)
    {
        if (s.WholePcBeforeWeak == null) return false;
        s.WholePcBeforeWeak = null;
        return true;
    }

    public enum WeakKeep { Drop, Outside, Unknown }

    /// <summary>
    /// Whether a weak link may drop Whole PC to Game only now. Game only keeps only your servers (and Valve's, with Steam on the phone)
    /// on the phone, so with CS2 open it stays on Whole PC when CS2 is on a server outside your list (<see cref="WeakKeep.Outside"/>), or
    /// when the app can't tell where CS2 is (<see cref="WeakKeep.Unknown"/>): no server in its console and its match info doesn't say
    /// it is in the menu (<paramref name="gsiMenu"/>), or a Valve server with Steam not on the phone.
    /// </summary>
    public static WeakKeep KeepWholePcWhenWeak(bool cs2Running, string consoleServer, bool serverInList, bool onValve, bool steamOnPhone, bool gsiMenu)
    {
        if (!cs2Running) return WeakKeep.Drop;
        if (consoleServer != null) return serverInList ? WeakKeep.Drop : WeakKeep.Outside;
        if (onValve) return steamOnPhone ? WeakKeep.Drop : WeakKeep.Outside;
        return gsiMenu ? WeakKeep.Drop : WeakKeep.Unknown;
    }

    /// <summary>
    /// Bad connection with Whole PC on: the browser, Discord and downloads were sharing the weak link with CS2.
    /// Switches to Game only and remembers the mode to come back to. Not while CS2 is on a server outside your list, or on one the
    /// app can't see (<see cref="KeepWholePcWhenWeak"/>): Game only would block that server, or send it from home.
    /// </summary>
    bool TryDropWholePc(LinkQuality q)
    {
        switch (KeepWholePcWhenWeak(Steam.Cs2Running, _consoleServer, _servers.Any(x => x.Key == _consoleServer), _kicks.OnValve, _s.SteamOnEgress,
                    _match.Last is { InMenu: true }))
        {
            case WeakKeep.Outside:
                Toast(Loc.F("Weak mobile connection: {0}. CS2 is on a server outside your list, so Whole PC stays on.", q.Text), Tone.Error);
                AutoBuiltin("weak", Loc.F("The phone's connection turned weak: {0}", q.Text), Loc.T("Whole PC stayed on: CS2 is on a server outside your list"), false);
                return true;
            case WeakKeep.Unknown:
                Toast(Loc.F("Weak mobile connection: {0}. The app can't see which server CS2 is on, so Whole PC stays on.", q.Text), Tone.Error);
                AutoBuiltin("weak", Loc.F("The phone's connection turned weak: {0}", q.Text), Loc.T("Whole PC stayed on: the app can't see which server CS2 is on"), false);
                return true;
        }
        _s.WholePcBeforeWeak = _s.Mode == "all" ? "all" : "game";
        _droppedHere = true;
        _fineSinceDrop = false;
        _s.Mode = "servers";
        _s.GameMode = false;
        SaveSettings();
        ApplySettingsToUi();
        Log.Warn("Weak connection: switched to Game only, so CS2 doesn't share the phone with the rest of the PC. The app goes back to Whole PC when it's fine again (with CS2 closed). Turn this off in Connection > Page settings > Mobile data.");
        Toast(Loc.F("Weak mobile connection ({0}): switched to Game only for now. The rest of the PC is back on your home network.", q.Text), false);
        AutoBuiltin("weak", Loc.F("The phone's connection turned weak: {0}", q.Text), Loc.T("Switched Whole PC to Game only until it's fine again"));
        _ = SyncNow(force: true);
        return true;
    }

    /// <summary>Back to the Whole PC mode you had, only with CS2 closed: moving the PC's routes mid-match cuts connections.</summary>
    void RestoreWholePc()
    {
        if (Steam.Cs2Running) { Toast(Loc.T("Mobile connection is fine again. Whole PC comes back when you close CS2."), true); return; }
        var back = _s.WholePcBeforeWeak;
        _s.WholePcBeforeWeak = null;
        if (back == "all") _s.Mode = "all"; else _s.GameMode = true;
        SaveSettings();
        ApplySettingsToUi();
        Log.Info(back == "all" ? "Connection fine again: back to Whole PC, always." : "Connection fine again: back to Whole PC while CS2 is open.");
        Toast(WholePcBackText(back), true);
        AutoBuiltin("weak", Loc.T("The phone's connection is fine again, and CS2 is closed"), back == "all" ? Loc.T("Back to Whole PC, always") : Loc.T("Back to Whole PC while CS2 is open"));
        _ = SyncNow(force: true);
    }

    /// <summary>
    /// What the toast says when the mode comes back (it said "Whole PC is back on" for Whole PC while CS2 is open,
    /// which with CS2 closed still sends only the game's servers through the phone until CS2 opens).
    /// </summary>
    public static string WholePcBackText(string back) => back == "all"
        ? Loc.T("Mobile connection is fine again: Whole PC is back on.")
        : Loc.T("Mobile connection is fine again: Whole PC while CS2 is open is back on. The whole PC uses the phone when CS2 opens.");

    /// <summary>
    /// CS2 just closed: if Whole PC was waiting for that, it comes back now. Only with the connection measured fine (not weak, and not
    /// unknown: no phone, or no sample yet after Change IP), so a Whole PC mode is never put back with nothing measured.
    /// </summary>
    void QualityOnCs2Closed()
    {
        if (BackOnCs2Closed(MayRestoreWholePc, _qualityLevel)) RestoreWholePc();
    }

    public static bool BackOnCs2Closed(bool mayRestore, QualityLevel now) => mayRestore && now is QualityLevel.Good or QualityLevel.Fair;
}
