using System.Windows;
using SRT.Core;

namespace SRT;

// Data updates (Core/DataUpdates.cs): the kept revision, checked again at start; a check once a day (and Check now) with Check for updates
// and Data updates on; a revision applied only out of a match (one that comes in a match waits for its end); one Log line for each
// revision applied; Settings > Updates > Data updates says which data is in use and lets you go back to the built-in data.
public partial class MainWindow
{
    DataStore _dataStore;
    bool _dataChecking;
    DateTime _dataRetryAt;
    readonly DateTime _dataStartedAt = DateTime.UtcNow;
    readonly HashSet<string> _dataRefused = [];

    /// <summary>Where the kept revision lives: an admin-only folder in %ProgramData%. Null (memory only) when it can't be made so.</summary>
    static string DataDir()
    {
#if DEBUG || PRIVADO
        // A test key or a local site (SRT_DATA_KEY, SRT_DATA_URL) never touches the folder the release build keeps its newest number in
        if (DataUpdate.KeysInUse.Count != DataUpdate.PublicKeys.Length || DataUpdate.BaseInUse != DataUpdate.BaseUrl) return null;
#endif
        try
        {
            Adb.SafeDir(AppIds.ProgramDataDir);
            Adb.SafeDir(DataStore.DefaultDir);
            return DataStore.DefaultDir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Info("Data updates are kept in memory only: " + ex.Message + ".");
            return null;
        }
    }

    /// <summary>At start, with the project config: the kept revision when it still checks out, else the built-in data. Nothing in the demo.</summary>
    void StartDataUpdates()
    {
        if (_demo || Rec.On) return;
        var now = DateTime.UtcNow;
        _dataStore = new DataStore(DataDir(), DataUpdate.KeysInUse, AppInfo.Version, now);
        if (_dataStore.LoadNote != null) Log.Warn("The kept data update was left aside: " + _dataStore.LoadNote + ". The app uses its built-in data.");
        if (_dataStore.Active(now) is { } rev)
        {
            DataNow.Use(rev);
            Log.Info(rev.Summary(AppInfo.Version) + " In force until " + rev.Manifest.ExpiresAt.ToString("yyyy-MM-dd") + ".");
        }
    }

    bool InMatchForData => InMatchNow(_match.InMatch, Steam.Cs2Running, _consoleServer != null, _kicks.OnValve);

    /// <summary>
    /// Every tick: a revision that waited for the match applies when it ends; an expired one goes back to the built-in data (also only
    /// out of a match); and the daily check, a minute after start.
    /// </summary>
    void WatchData()
    {
        if (_dataStore == null) return;
        var now = DateTime.UtcNow;
        var inMatch = InMatchForData;
        if (!inMatch && _dataStore.ApplyPending(now, inMatch) is { } r) TookData(r);
        if (!inMatch && DataNow.Revision is { } cur && cur.Expired(now))
        {
            DataNow.Use(null);
            Log.Info($"Data revision {cur.Revision} has expired: the app uses its built-in data again.");
            ShowDataUpdates();
        }
        if (_s.CheckUpdates && _s.DataUpdates && !_dataChecking && now - _dataStartedAt >= TimeSpan.FromMinutes(1) && DateTime.Now >= _dataRetryAt
            && DataStore.Due(_dataStore.LastCheck, now))
            _ = CheckData(byHand: false);
    }

    /// <summary>Reads the site's revision and offers it. Each outcome said once in the Log; a failure tries again in an hour.</summary>
    async Task CheckData(bool byHand)
    {
        if (_dataStore == null || _dataChecking) return;
        _dataChecking = true;
        ShowDataUpdates();
        string result;
        try
        {
            using var cts = new CancellationTokenSource(60000);
            var f = await DataUpdate.Fetch(DataUpdate.BaseInUse, DataUpdate.KeysInUse, AppInfo.Version, DateTime.UtcNow, ct: cts.Token);
            if (f == null) result = "none";
            else
            {
                var r = _dataStore.Offer(f, DateTime.UtcNow, InMatchForData, byHand);
                result = r.Outcome switch { DataStore.Outcome.Same => "same", DataStore.Outcome.Refused => "refused", _ => "new" };
                if (r.Outcome == DataStore.Outcome.Refused) DataRefused(r.Why);
                else TookData(r);
            }
        }
        catch (DataUpdate.Refused ex) { result = "refused"; DataRefused(ex.Message); }
        catch (Exception ex)
        {
            result = "failed";
            _dataRetryAt = DateTime.Now.AddHours(1);
            if (byHand) Toast(Loc.T("The site didn't answer. Try again later."), Tone.Warn);
            Log.Info("Data updates: the site didn't answer (" + ex.Message + "). Trying again later.");
        }
        finally { _dataChecking = false; }
        if (result != "failed") _dataStore.Checked(DateTime.UtcNow, result);   // a failure tries again in an hour, not in a day
        if (byHand && result is "same" or "none") Toast(Loc.T("The data is up to date."), true);
        ShowDataUpdates();
    }

    void DataRefused(string why)
    {
        if (_dataRefused.Add(why)) Log.Warn("Data update refused: " + why + ". Nothing changed.");
    }

    /// <summary>A revision taken: in force now (one Log line), or waiting for the match to end.</summary>
    void TookData(DataStore.Result r)
    {
        if (r.Line != null) Log.Info(r.Line);
        if (r.Outcome != DataStore.Outcome.Applied) { ShowDataUpdates(); return; }
        DataNow.Use(_dataStore.Active(DateTime.UtcNow));
        try { Notices?.Add(NoticeArea.App, NoticeLevel.Info, r.Line); } catch { }
        ShowDataUpdates();
    }

    void DataUpdates_Click(object sender, RoutedEventArgs e)
    {
        _s.DataUpdates = DataUpdatesBox.IsChecked == true;
        SaveSettings();
        Log.Info(_s.DataUpdates ? "Data updates on: the signed lists and settings for this version, once a day." : "Data updates off: no more checks. The data in use stays until you reset it.");
        ShowContacts();
        ShowDataUpdates();
    }

    async void DataCheckNow_Click(object sender, RoutedEventArgs e) => await CheckData(byHand: true);

    void DataReset_Click(object sender, RoutedEventArgs e)
    {
        if (_dataStore == null) return;
        if (InMatchForData) { Toast(Loc.T("Not during a match: the data changes when the match ends."), Tone.Warn); return; }
        var was = DataNow.Revision?.Revision;
        _dataStore.Reset();
        DataNow.Use(null);
        Log.Info(was is long n ? $"Reset to built-in data: revision {n} no longer in use. An older revision can't come back." : "Reset to built-in data: it was already in use.");
        Toast(Loc.T("Back to the built-in data."), true);
        ShowDataUpdates();
    }

    void DataHistory_Click(object sender, RoutedEventArgs e)
    {
        if (OpenUrl(DataUpdate.HistoryUrl) is string why) Toast(why, Tone.Warn);
    }

    /// <summary>Settings > Updates > Data updates: the switch, which data is in use, when it was last checked, and the buttons that apply.</summary>
    void ShowDataUpdates()
    {
        if (DataUpdatesBox == null) return;
        DataUpdatesBox.IsChecked = _s.DataUpdates;
        DataUpdatesBox.IsEnabled = _s.CheckUpdates;
        var rev = DataNow.Revision;
        var lines = new List<string>
        {
            rev == null ? Loc.T("Built-in data: what this version came with.")
                : Loc.F("Revision {0}, published {1}. Signature verified.", rev.Revision, rev.Manifest.PublishedAt.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture)),
        };
        if (_dataStore?.Pending is { } p) lines.Add(Loc.F("Revision {0} applies after this match.", p.Revision));
        if (!_s.CheckUpdates) lines.Add(Loc.T("Off while Check for updates is off."));
        else if (!_s.DataUpdates) lines.Add(Loc.T("Off: the app doesn't look for new data."));
        else if (_dataChecking) lines.Add(Loc.T("Checking…"));
        else if (_dataStore?.LastCheck is DateTime at)
            lines.Add(Loc.F("Last checked {0}: {1}", at.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), _dataStore.LastResult switch
            {
                "new" => Loc.T("new data taken."),
                "same" => Loc.T("up to date."),
                "none" => Loc.T("nothing published yet."),
                "refused" => Loc.T("refused, nothing changed (the Log says why)."),
                _ => Loc.T("the site didn't answer."),
            }));
        else lines.Add(Loc.T("Not checked yet."));
        DataUpdatesText.Text = string.Join(" ", lines);
        DataCheckNowBtn.IsEnabled = _dataStore != null && _s.CheckUpdates && _s.DataUpdates && !_dataChecking;
        DataResetBtn.IsEnabled = _dataStore != null && rev != null;
    }
}
