using System.Diagnostics;
using System.IO;
using System.Windows;
using SRT.Core;

namespace SRT;

// Settings > Maintenance > Backup (Core/SettingsBackup.cs does the work): Back up settings… saves one .zip where you choose; Restore from
// backup… reads and checks it all first, asks with what comes, puts what you have now aside in SRT_Dados\before-restore-…, and restarts
// the app, which still holds the old settings in memory and would save them over the backup.
public partial class MainWindow
{
    bool _backingUp;

    void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast("Demo: backup saved.", true); return; }
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to export."), false); return; }
        if (_backingUp) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = Loc.T("Pickroute backup") + " (*.zip)|*.zip",
            FileName = SettingsBackup.SuggestedName(DateTime.Now),
            Title = Loc.T("Back up settings"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;
        _backingUp = true;
        try
        {
            SaveSettings();   // what the window holds goes to the disk first: the backup reads the files
            var parts = SettingsBackup.Export(Paths.Data, dlg.FileName, DateTime.Now, out var leftOut);
            Log.Ok("Backup saved: " + string.Join(", ", parts.Select(p => $"{p.Id} {p.Count}")) + ".");
            if (leftOut.Count > 0) Log.Warn("Backup: " + SettingsBackup.LeftOutLog(leftOut));
            _s.LastBackupAt = DateTime.Now;
            _s.LastBackupFile = dlg.FileName;
            SaveSettings();
            ShowBackupLast();
            var file = dlg.FileName;
            Toast(BackupSavedText(Path.GetFileName(file), leftOut.Count), leftOut.Count > 0 ? Tone.Warn : Tone.Ok, "Show in folder", () => { ShowInFolder(file); return Task.CompletedTask; });
        }
        catch (Exception ex)
        {
            Log.Error("Backup: " + ex.Message);
            Toast(Loc.F("Couldn't save the backup: {0}", ex.Message), Tone.Error);
        }
        finally { _backingUp = false; }
    }

    /// <summary>Settings > Maintenance > Backup and restore > Back up automatically. Turned on, the first one is made at the next tick.</summary>
    void AutoBackup_Click(object sender, RoutedEventArgs e)
    {
        _s.AutoBackup = AutoBackupBox.IsChecked == true;
        _autoBackupRetry = null;
        SaveSettings();
        ShowAutoBackupText();
    }

    /// <summary>The switch's line: what it does, and when the last automatic backup was made.</summary>
    void ShowAutoBackupText()
    {
        if (AutoBackupText == null) return;
        AutoBackupText.Text = AutoBackupLine(_s.AutoBackup, _s.LastAutoBackupAt, DateTime.Now);
    }

    /// <summary>
    /// "Saves a backup every week. Keeps the latest 5 automatic backups." and, once one was made, "Last backup: today 14:32". The
    /// folder (SRT_Dados\backups) is in the tip: its name means little to most people.
    /// </summary>
    public static string AutoBackupLine(bool on, DateTime? last, DateTime now) =>
        Loc.F("Saves a backup every week. Keeps the latest {0} automatic backups.", SettingsBackup.AutoKeep)
        + (on && last is DateTime l ? " " + LastBackupText(l, now) : "");

    DateTime? _autoBackupRetry;
    bool _autoBackupRunning;

    /// <summary>
    /// Every tick: an automatic backup when one is due (SettingsBackup.AutoDue), off the window's thread. Never in the demo, in a copy
    /// that writes nothing or while a backup or a restore runs. A failure waits an hour before the next try, and says so once in the Log.
    /// </summary>
    void WatchAutoBackup(DateTime now)
    {
        if (_demo || Paths.ReadOnly || _backingUp || _autoBackupRunning || !SettingsBackup.AutoDue(_s.AutoBackup, _s.LastAutoBackupAt, now)) return;
        if (_autoBackupRetry is DateTime r && now < r) return;
        // The backup reads the files. Saved before the backup counts as running: a full disk or a read-only settings.json here left it
        // running for good, and Restore and Undo last restore waited on it until the app restarted
        try { SaveSettings(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _autoBackupRetry = now.AddHours(1);
            Log.WarnOnce("auto-backup", "Automatic backup failed (" + ex.Message + "). Trying again in an hour.");
            return;
        }
        _autoBackupRunning = true;
        var data = Paths.Data;
        Task.Run(() => SettingsBackup.AutoBackup(data, now)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _autoBackupRunning = false;
            if (t.IsFaulted)
            {
                _autoBackupRetry = now.AddHours(1);
                Log.WarnOnce("auto-backup", "Automatic backup failed (" + t.Exception?.GetBaseException().Message + "). Trying again in an hour.");
                return;
            }
            _s.LastAutoBackupAt = now;
            SaveSettings();
            ShowAutoBackupText();
            Log.Ok("Automatic backup saved: " + Path.GetFileName(t.Result) + ".");
        }));
    }

    /// <summary>What a saved backup says: the file, and that the key isn't in it; and the config snapshots it couldn't hold, when some.</summary>
    public static string BackupSavedText(string file, int snapshotsLeftOut = 0) =>
        Loc.F("Backup saved: {0}. Your Steam Web API key isn't in it.", file)
        + (snapshotsLeftOut > 0 ? " " + SettingsBackup.SnapshotsLeftOutText(snapshotsLeftOut) : "");

    async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast("Demo: nothing restored.", true); return; }
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to import."), false); return; }
        if (_backingUp) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Loc.T("Pickroute backup") + " (*.zip)|*.zip",
            Title = Loc.T("Restore from backup"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;
        _backingUp = true;
        try
        {
            var plan = SettingsBackup.Inspect(dlg.FileName);
            if (!plan.Ok)
            {
                var why = plan.Problems.FirstOrDefault() ?? Loc.T("The backup is empty.");
                Log.Warn("Restore: refused, " + Loc.En(why) + (plan.Problems.Count > 1 ? $" (and {plan.Problems.Count - 1} more)" : ""));
                Toast(Loc.F("Nothing restored: {0}", why), Tone.Warn);
                return;
            }
            var ask = RestoreQuestion(plan, Path.GetFileName(dlg.FileName)) + RestartCs2Note(Steam.Cs2Running, _protOn);
            if (!await Ask(Loc.T("Restore settings"), ask, Loc.T("Restore and restart"))) return;
            if (!await AutoBackupDone()) return;
            RestoreAndRestart(plan, "Backup restored");
        }
        finally { _backingUp = false; }
    }

    /// <summary>
    /// A restore never moves files while the automatic backup reads them: it waits for that backup (up to 30 s; with _backingUp set no
    /// new one starts meanwhile), and if it still runs nothing is restored and the toast says why.
    /// </summary>
    async Task<bool> AutoBackupDone()
    {
        if (await WaitWhile(() => _autoBackupRunning, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(250)))
        {
            // Restoring restarts the app, never in the middle of an update's swap; with the new version started this copy is leaving
            if (SwapToWaitFor() is not Task swap) return true;
            await swap;
            return !_closingDone;
        }
        Log.Warn("Restore: refused, an automatic backup was still being saved.");
        Toast(Loc.T("Nothing restored: an automatic backup is still being saved. Try again in a minute."), Tone.Warn);
        return false;
    }

    /// <summary>Waits while <paramref name="busy"/> says so, at most <paramref name="most"/>, looking every <paramref name="step"/>. True: it stopped.</summary>
    public static async Task<bool> WaitWhile(Func<bool> busy, TimeSpan most, TimeSpan step)
    {
        var end = DateTime.UtcNow + most;
        while (busy())
        {
            if (DateTime.UtcNow >= end) return false;
            await Task.Delay(step);
        }
        return true;
    }

    /// <summary>Writes a checked plan (a backup, or the recovery copy for Undo last restore) and restarts. Nothing changes if a write fails.</summary>
    void RestoreAndRestart(BackupPlan plan, string what)
    {
        SaveSettings();
        string aside;
        try { aside = SettingsBackup.Restore(plan, Paths.Data, DateTime.Now); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            // Part of what was here stayed in the recovery folder: said as it is, and Undo last restore offers that folder
            Toast(ex is RestoreNotUndoneException ? ex.Message : Loc.F("Nothing restored: {0}", ex.Message), Tone.Error);
            if (ex is RestoreNotUndoneException) ShowBackupLast();
            return;
        }
        Log.Ok(what + (aside == null ? "." : $"; what was here before is in {Path.GetFileName(aside)}.") + " Restarting.");
        RestartAfterRestore();
    }

    /// <summary>With CS2 open and protection on, a restart is a few seconds without the app watching: said in the question first.</summary>
    public static string RestartCs2Note(bool cs2Open, bool protOn) => cs2Open && protOn
        ? "\n\n" + Loc.T("CS2 is open: protection stays on while the app restarts, and the app is back in a few seconds.")
        : "";

    /// <summary>
    /// Settings > Maintenance > Backup and restore > Undo last restore: the recovery copy of the last restore (the newest before-restore
    /// folder) is read and checked as a backup, asked about, and put back the same way, so it gets a recovery copy of its own.
    /// </summary>
    async void UndoRestore_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast("Demo: nothing restored.", true); return; }
        if (_backingUp || LatestAside(Paths.Data) is not string name) return;
        _backingUp = true;
        try
        {
            BackupPlan plan;
            // The recovery copy as a backup, and what the restore added where there was nothing goes again
            // Dota 2 or Deadlock in a match through the phone counts as CS2 open: their match isn't moved to the home connection either
            try { plan = SettingsBackup.UndoPlan(Paths.Data, name, DateTime.Now, Guard.GameHeldOpen(Steam.Cs2Running, Guard.OtherGamesOpen().Count, _last?.EffectiveMode ?? _s.Mode, _s.SteamOnEgress)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Toast(Loc.F("Nothing restored: {0}", ex.Message), Tone.Error);
                return;
            }
            if (!plan.Ok) { Toast(Loc.F("Nothing restored: {0}", plan.Problems.FirstOrDefault() ?? Loc.T("The backup is empty.")), Tone.Warn); return; }
            var ask = Loc.F("Put back what you had before the last restore ({0}, in the settings folder)?", name) + "\n\n" + RestoreQuestion(plan, null) + RestartCs2Note(Steam.Cs2Running, _protOn);
            if (!await Ask(Loc.T("Undo last restore"), ask, Loc.T("Undo and restart"))) return;
            if (!await AutoBackupDone()) return;
            if (plan.SnapshotsLeftOut.Count > 0) Log.Warn("Undo last restore: " + SettingsBackup.LeftOutLog(plan.SnapshotsLeftOut) + $" They stay in {name}.");
            RestoreAndRestart(plan, "Last restore undone");
        }
        finally { _backingUp = false; }
    }

    /// <summary>Under Back up settings: when the last backup was made on this PC (with Show in folder), and Undo last restore while it can.</summary>
    void ShowBackupLast()
    {
        if (BackupLast == null) return;
        var at = _demo ? AppClock.Now.AddDays(-2) : _s.LastBackupAt;
        BackupLast.Visibility = at != null ? Visibility.Visible : Visibility.Collapsed;
        if (at is DateTime t) BackupLastText.Text = LastBackupText(t, AppClock.Now);
        var aside = _demo ? null : LatestAside(Paths.Data);
        UndoRestoreRow.Visibility = aside != null ? Visibility.Visible : Visibility.Collapsed;
        if (aside != null) UndoRestoreText.Text = Loc.F("What you had before the last restore is in {0}, in the settings folder.", aside);
        ShowAutoBackupText();
    }

    /// <summary>"Last backup: today 14:32", "yesterday 09:10", or the date.</summary>
    public static string LastBackupText(DateTime at, DateTime now) =>
        Loc.F("Last backup: {0}", at.Date == now.Date ? Loc.F("today {0}", at.ToString("HH:mm")) : at.Date == now.Date.AddDays(-1) ? Loc.F("yesterday {0}", at.ToString("HH:mm")) : Fmt.When(at));

    void BackupShowFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_s.LastBackupFile is string f && File.Exists(f)) ShowInFolder(f);
        else Toast(Loc.T("The last backup isn't where it was saved any more."), false);
    }

    /// <summary>Explorer with the file picked, as you (never as admin).</summary>
    void ShowInFolder(string file)
    {
        if (ShellLaunch.OpenAsUser(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{file}\"", null) is string why)
            Toast(Loc.F("Couldn't open the folder: {0}", why), Tone.Error);
        else Starting();   // Explorer takes a moment to show
    }

    /// <summary>
    /// The restore's question: when the backup was made, what comes (each part with how many), what comes back off for you to turn on
    /// again, and that what you have now moves aside and the app restarts.
    /// </summary>
    public static string RestoreQuestion(BackupPlan plan, string file)
    {
        var lines = new List<string>();
        if (file != null) lines.Add(file);
        var made = new[] { plan.Created is DateTime at ? Fmt.When(at.ToLocalTime()) : null, plan.App }.Where(s => s != null).ToList();
        if (made.Count > 0) lines.Add(string.Join(" · ", made));
        if (lines.Count > 0) lines.Add("");
        lines.AddRange(plan.Parts.Select(p => p.Count > 1 ? $"• {p.Title}: {p.Count}" : $"• {p.Title}"));
        lines.Add("• " + Loc.T("Steam credentials and API keys: not included"));
        if (plan.TakenAway.Count > 0)
        {
            lines.Add("");
            lines.Add(Loc.T("Taken away, as you had none before:"));
            lines.AddRange(plan.TakenAway.Select(t => "• " + t));
        }
        if (plan.ComesBackOff.Count > 0)
        {
            lines.Add("");
            lines.Add(Loc.T("Comes back off, for you to turn on again:"));
            lines.AddRange(plan.ComesBackOff.Select(c => "• " + c));
        }
        if (plan.SnapshotsLeftOut.Count > 0)
        {
            lines.Add("");
            lines.Add(SettingsBackup.SnapshotsLeftOutText(plan.SnapshotsLeftOut.Count) + " " + Loc.F("They stay in {0}, in the settings folder.", plan.SnapshotsLeftIn));
        }
        lines.Add("");
        lines.Add(Loc.T("Your current settings are replaced. A recovery copy is saved in the settings folder first, then Pickroute restarts. Your Steam Web API key and this PC's own settings stay as they are."));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The new copy reads the restored files: this one hands over as an update does (the hotkeys, the lock, the crash marker, the
    /// stats), writes nothing more (its settings in memory are the old ones) and closes. Protection stays as it is.
    /// </summary>
    void RestartAfterRestore()
    {
        Telemetry.BeforeRestart();
        _tick.Stop();
        // The crash marker goes while this copy can still delete it: with Paths.ReadOnly every delete in SRT_Dados fails, the marker
        // stayed, and the new copy said the last session didn't close normally
        Crash.Ended();
        Paths.ReadOnly = true;   // from here nothing this copy holds is saved over the backup
        try
        {
            PrepareExitForUpdate();
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, AppIds.Args.ForRestore(AppIds.Args.UpdateState(_protOn))) { UseShellExecute = false, WorkingDirectory = Paths.AppDir });
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            // The files are restored but this copy can't start the next: it stays open, writing nothing, until you close it. Its tick
            // runs again meanwhile, so protection keeps following the phone and the connection (a copy that writes nothing still does)
            Telemetry.AfterFailedRestart();
            _closingDone = false;
            RegisterHotkeys();
            App.ReacquireSingleInstance();
            Crash.Resume();
            _tick.Start();
            Log.Error("Restore: the app couldn't restart (" + ex.Message + ").");
            Toast(Loc.T("Backup restored. Close Pickroute and open it again to finish."), Tone.Warn);
        }
    }

    /// <summary>The copy started after a restore: says so, with the folder that has what was there before.</summary>
    void AfterRestoreStart()
    {
        var aside = LatestAside(Paths.Data);
        Log.Ok("Started again after restoring a backup.");
        Toast(aside == null ? Loc.T("Backup restored.") : Loc.F("Backup restored. What you had before is in {0}, in the settings folder. To put it back: Settings > Maintenance > Backup and restore > Undo last restore.", aside), true);
    }

    /// <summary>The newest before-restore folder in the data folder (its name), or null.</summary>
    public static string LatestAside(string dataDir)
    {
        try
        {
            return Path.GetFileName(Paths.NewestFirst(Directory.EnumerateDirectories(dataDir, SettingsBackup.AsideFolder + "*")).FirstOrDefault());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
