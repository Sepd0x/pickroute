using System.Windows;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Steam cleanup (Core/Steam/SteamCleanup.cs): Steam's caches, logs and crash dumps to the Recycle Bin. The page measures first and
// shows each folder of the closed list with its size; you tick what goes. Steam has to be closed: the page's button offers to close
// it (as Accounts and the launch options do) and opens it again after. Nothing is ever deleted for good. In the Steam group, with
// Accounts (AppPart.Accounts).
public partial class MainWindow
{
    /// <summary>The folders measured last (null = not measured yet), and the kinds ticked (by path: a shader cache per library).</summary>
    List<CleanupItem> _cleanItems;
    readonly HashSet<string> _cleanPicked = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _cleanSeen = new(StringComparer.OrdinalIgnoreCase);
    List<CleanRow> _cleanRows = new();
    bool _cleanBusy;
    int _cleanScan;
    DispatcherTimer _cleanWatch;
    bool _cleanSteamOpen;
    /// <summary>The demo's Steam (src/Privado); null = this PC's.</summary>
    CleanNow _cleanDemo = null;

    /// <summary>What the page draws from: Steam's folder (null = not found), Steam open, and the folders measured.</summary>
    public sealed record CleanNow(string SteamDir, bool SteamOpen, IReadOnlyList<CleanupItem> Items);

    // ------------------------------------------------------------ Texts and rules (static, so the tests read them without a window)

    /// <summary>A clean that threw: why, then what to do, and that what already moved is safe in the Recycle Bin.</summary>
    public static string CleanErrorText(string error) =>
        Loc.F("Couldn't clean: {0} Close Steam and press Clean again. What already moved is in the Recycle Bin.", EndSentence(error));

    /// <summary>The row's name.</summary>
    public static string CleanName(CleanupKind k) => k switch
    {
        CleanupKind.Appcache => Loc.T("Library and store cache"),
        CleanupKind.Depotcache => Loc.T("Download cache"),
        CleanupKind.ShaderCache => Loc.T("Shader cache"),
        CleanupKind.WebCache => Loc.T("Steam web cache"),
        CleanupKind.Logs => Loc.T("Logs"),
        CleanupKind.Dumps => Loc.T("Crash dumps"),
        _ => k.ToString(),
    };

    /// <summary>The row's name for a folder: a shader cache says its disk ("Shader cache (D:)"), as there is one per library.</summary>
    public static string CleanName(CleanupItem i)
    {
        if (i?.Kind != CleanupKind.ShaderCache) return CleanName(i?.Kind ?? default);
        string disk = null;
        try { disk = (Path.GetPathRoot(i.Path) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); } catch { }
        return string.IsNullOrEmpty(disk) ? CleanName(i.Kind) : Loc.F("Shader cache ({0})", disk);
    }

    /// <summary>The row's grey line: what Steam does without it.</summary>
    public static string CleanWhat(CleanupKind k) => k switch
    {
        CleanupKind.Appcache => Loc.T("Rebuilt by Steam. The next start may be slower."),
        CleanupKind.Depotcache => Loc.T("Steam's notes of past downloads. A paused download may start over."),
        CleanupKind.ShaderCache => Loc.T("Games rebuild their shaders and may stutter for a while."),
        CleanupKind.WebCache => Loc.T("The Store and Community pages may ask you to sign in again."),
        CleanupKind.Logs => Loc.T("Steam's own logs. Only diagnostic information is removed."),
        CleanupKind.Dumps => Loc.T("Written when Steam crashes. Only diagnostic information is removed."),
        _ => "",
    };

    /// <summary>Why a folder stays, as the row says it (the reasons of SteamCleanup, in English there).</summary>
    public static string CleanWhy(string refused) => refused switch
    {
        null => null,
        SteamCleanup.LinkOnPath => Loc.T("Left alone: its path goes through a link or junction."),
        SteamCleanup.LinkInside => Loc.T("Left alone: there is a link or junction inside."),
        SteamCleanup.NoRecycleBin => Loc.T("Left alone: this disk has no Recycle Bin."),
        SteamCleanup.NotThere => Loc.T("Already gone."),
        SteamCleanup.SteamIsOpen => Loc.T("Steam is open."),
        SteamCleanup.NotMoved => Loc.T("Windows didn't move it: a file in use, or you said no."),
        _ => Loc.T("Left alone."),
    };

    /// <summary>Where the folder is, short: "Steam\appcache", "AppData\Local\Steam\htmlcache", or the full path of another library's.</summary>
    public static string CleanWhere(CleanupItem i, string steamDir)
    {
        if (i?.Path == null) return "";
        if (!string.IsNullOrEmpty(steamDir))
        {
            var root = Path.TrimEndingDirectorySeparator(steamDir) + Path.DirectorySeparatorChar;
            if (i.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return "Steam" + Path.DirectorySeparatorChar + i.Path[root.Length..];
        }
        if (i.Kind == CleanupKind.WebCache) return @"AppData\Local\Steam\htmlcache";
        // another library's: its folder in full and the end short, so the column never cuts the part that says what it is
        var tail = Path.DirectorySeparatorChar + Path.Combine("steamapps", "shadercache");
        if (i.Kind == CleanupKind.ShaderCache && i.Path.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            return i.Path[..^tail.Length] + Path.DirectorySeparatorChar + "…" + Path.DirectorySeparatorChar + "shadercache";
        return i.Path;
    }

    /// <summary>The line under the title: "6 folders · 2.41 GB · Steam closed" (Steam open in its own words).</summary>
    public static string CleanSummary(IReadOnlyList<CleanupItem> items, bool steamOpen)
    {
        var parts = new List<string>
        {
            items.Count == 1 ? Loc.T("1 folder") : Loc.F("{0} folders", items.Count),
            SteamCleanup.SizeText(items.Where(i => i.CanGo).Sum(i => i.Bytes)),
            steamOpen ? Loc.T("Steam is open") : Loc.T("Steam closed"),
        };
        return string.Join(" · ", parts);
    }

    /// <summary>The page's button: "Send 3 to Recycle Bin (5.62 GB)", or "Close Steam and clean (5.62 GB)" first; the size in both.</summary>
    public static string CleanButton(int n, long bytes, bool steamOpen) =>
        steamOpen ? Loc.F("Close Steam and clean ({0})", SteamCleanup.SizeText(bytes))
        : n == 1 ? Loc.F("Send 1 to Recycle Bin ({0})", SteamCleanup.SizeText(bytes)) : Loc.F("Send {0} to Recycle Bin ({1})", n, SteamCleanup.SizeText(bytes));

    /// <summary>The line after a run: what moved, and how many stayed.</summary>
    public static string CleanResultText(CleanupResult r)
    {
        if (r == null) return "";
        if (r.SteamOpen) return Loc.T("Nothing moved: Steam is open.");
        var moved = r.Moved == 0 ? Loc.T("Nothing moved.")
            : r.Moved == 1 ? Loc.F("1 folder ({0}) moved to the Recycle Bin. You can restore it there.", SteamCleanup.SizeText(r.MovedBytes))
            : Loc.F("{0} folders ({1}) moved to the Recycle Bin. You can restore them there.", r.Moved, SteamCleanup.SizeText(r.MovedBytes));
        return r.Left.Count == 0 ? moved : moved + " " + (r.Left.Count == 1 ? Loc.T("1 stayed: see its row.") : Loc.F("{0} stayed: see their rows.", r.Left.Count));
    }

    /// <summary>A folder is ticked the first time it shows when its kind is on from the start; after that, as you left it.</summary>
    public static bool CleanTickFirst(CleanupItem i) => i.CanGo && SteamCleanup.OnByDefault(i.Kind);

    /// <summary>Why a folder picked by hand isn't Steam's, as the page says it (null = it is).</summary>
    public static string CleanPickedWhy(string problem) => problem switch
    {
        null => null,
        SteamCleanup.PickedNotLocal => Loc.T("Pick a folder on a disk of this PC."),
        SteamCleanup.PickedNotThere => Loc.T("That folder isn't there."),
        SteamCleanup.PickedLinked => Loc.T("That folder's path goes through a link or junction. Pick the real folder."),
        SteamCleanup.PickedNotSteam => Loc.T("That isn't a Steam install: it needs steam.exe and steamapps, and it can't be a Windows or system folder."),
        _ => Loc.T("That isn't Steam's folder: there is no steam.exe in it."),
    };

    /// <summary>The question before closing Steam: what moves, then what closing Steam stops (CS2, any game, a download).</summary>
    public static string CleanAskText(bool closeOnly, bool cs2Open) =>
        Loc.T("Steam writes to these folders while it runs, so they can only move while it is closed.") + "\n\n"
        + (closeOnly ? Loc.T("The app closes Steam the clean way. Nothing moves yet.")
            : Loc.T("The app closes Steam the clean way, moves the ticked folders to the Recycle Bin, then opens Steam again."))
        + "\n\n" + (cs2Open ? Loc.T("CS2 is open: it closes too. If you are in a match, you will drop.") + " " : "")
        + Loc.T("A game started from Steam may close with it, and a download in progress stops until Steam opens again.");

    /// <summary>The warning before a clean that doesn't fit in the Recycle Bin: a line per disk, then what Windows does about it.</summary>
    public static string CleanBinText(IEnumerable<(string Disk, long Bytes, long Free)> tight) =>
        string.Join("\n", (tight ?? []).Select(t => Loc.F("The ticked folders ({0}) don't fit in the Recycle Bin on {1}, which has {2} free.",
            SteamCleanup.SizeText(t.Bytes), t.Disk, SteamCleanup.SizeText(t.Free))))
        + "\n\n" + Loc.T("To make room, Windows may delete the oldest items in the Recycle Bin for good, without asking. Restore anything you want to keep first.");

    /// <summary>Steam's folder picked by hand when Windows doesn't know it (only for this run of the app, checked by SteamCleanup.PickedProblem).</summary>
    string _cleanPickedDir;

    // ------------------------------------------------------------ The page

    void ShowCleanupPage()
    {
        CleanDoneBox.Visibility = Visibility.Collapsed;
        _ = MeasureCleanup();
        CleanWatchFit();
        FocusIfLost(PageCleanup, CleanAllBtn, CleanRefreshBtn, CleanPickBtn);
    }

    /// <summary>Steam wasn't found: pick its folder. Only a real folder with steam.exe in it; the closed list is the same.</summary>
    void CleanPick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Pick the Steam folder (the one with steam.exe)") };
        if (dlg.ShowDialog(this) != true) return;
        if (CleanPickedWhy(SteamCleanup.PickedProblem(dlg.FolderName)) is string why) { Toast(why, false); return; }
        _cleanPickedDir = dlg.FolderName;
        Log.Info("Steam cleanup: Steam's folder picked by hand.");
        ShowCleanupPage();
    }

    /// <summary>Measures on a background thread (a big htmlcache takes a moment), then draws.</summary>
    async Task MeasureCleanup()
    {
        var mine = ++_cleanScan;
        CleanSummaryText.Text = Loc.T("Measuring…");
        CleanNow now;
        var picked = _cleanPickedDir;
        try
        {
            now = _cleanDemo ?? await Task.Run(() =>
            {
                var dir = SteamCleanup.SteamFolder(Steam.InstallDir(), picked);
                return new CleanNow(dir, !Steam.Closed, SteamCleanup.Scan(SteamCleanup.PlacesHere(picked)));
            });
        }
        catch (Exception ex) { Log.Warn("Steam cleanup: couldn't measure the folders (" + Loc.En(ex.Message) + ")."); now = new CleanNow(null, false, Array.Empty<CleanupItem>()); }
        if (mine != _cleanScan) return;
        DrawCleanup(now);
    }

    void DrawCleanup(CleanNow now)
    {
        // in the list's order: the ones ticked from the start first (OrderBy keeps the libraries' order within a kind)
        _cleanItems = now.Items.OrderBy(i => Array.IndexOf(SteamCleanup.Kinds, i.Kind)).ToList();
        _cleanSteamOpen = now.SteamOpen;
        foreach (var i in _cleanItems)
        {
            if (_cleanSeen.Add(i.Path) && CleanTickFirst(i)) _cleanPicked.Add(i.Path);
            if (!i.CanGo) _cleanPicked.Remove(i.Path);
        }
        _cleanRows = _cleanItems.Select(i => new CleanRow
        {
            Path = i.Path, Kind = i.Kind, Name = CleanName(i), What = CleanWhat(i.Kind), Where = CleanWhere(i, now.SteamDir),
            Size = i.CanGo || i.Bytes > 0 ? SteamCleanup.SizeText(i.Bytes) : "—", Why = CleanWhy(i.Refused), CanGo = i.CanGo, Picked = _cleanPicked.Contains(i.Path),
        }).ToList();
        foreach (var r in _cleanRows) r.Ticked += CleanRow_Ticked;
        CleanList.ItemsSource = _cleanRows;

        var noSteam = now.SteamDir == null;
        CleanEmpty.Visibility = noSteam || _cleanItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CleanEmptyTitle.Text = noSteam ? Loc.T("Steam wasn't found on this PC.") : Loc.T("Nothing to clean.");
        CleanEmptyText.Text = noSteam ? Loc.T("Steam cleanup looks in the Steam folder Windows knows about. Open Steam once and refresh, or pick its folder.")
            : Loc.T("Steam's caches, logs and crash dumps are empty. Steam makes them again as it runs.");
        CleanPickBtn.Visibility = noSteam ? Visibility.Visible : Visibility.Collapsed;
        CleanListZone.Visibility = CleanEmpty.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        CleanSummaryText.Text = noSteam ? Loc.T("Steam wasn't found") : CleanSummary(_cleanItems, now.SteamOpen);
        CleanSteamBox.Visibility = !noSteam && _cleanItems.Count > 0 && now.SteamOpen ? Visibility.Visible : Visibility.Collapsed;
        CleanFit();
    }

    void CleanRow_Ticked(CleanRow r)
    {
        if (r.Picked) _cleanPicked.Add(r.Path); else _cleanPicked.Remove(r.Path);
        CleanFit();
    }

    /// <summary>The step of a run, in the progress line and on the (greyed) Clean button.</summary>
    string _cleanDoing;

    void CleanSays(string text)
    {
        _cleanDoing = text;
        ShowProgress(text);
        CleanFit();
    }

    /// <summary>The button and the Select all and Deselect all words follow the ticks.</summary>
    void CleanFit()
    {
        var picked = _cleanRows.Where(r => r.Picked && r.CanGo).ToList();
        var bytes = (_cleanItems ?? []).Where(i => picked.Any(p => p.Path == i.Path)).Sum(i => i.Bytes);
        CleanGoBtn.Visibility = picked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CleanGoBtn.Content = _cleanBusy && _cleanDoing != null ? _cleanDoing : CleanButton(picked.Count, bytes, _cleanSteamOpen);
        CleanGoBtn.IsEnabled = !_cleanBusy;
        CleanAllBtn.IsEnabled = _cleanRows.Any(r => r.CanGo && !r.Picked) && !_cleanBusy;
        CleanNoneBtn.IsEnabled = picked.Count > 0 && !_cleanBusy;
    }

    void CleanAll_Click(object sender, RoutedEventArgs e) { foreach (var r in _cleanRows.Where(r => r.CanGo)) r.Picked = true; }

    void CleanNone_Click(object sender, RoutedEventArgs e) { foreach (var r in _cleanRows) r.Picked = false; }

    void CleanRefresh_Click(object sender, RoutedEventArgs e) => ShowCleanupPage();

    /// <summary>While the page is open, Steam opening or closing changes the yellow line and the button (every 3 s; nothing when the page is closed).</summary>
    void CleanWatchFit()
    {
        var want = PageCleanup.IsVisible && _cleanDemo == null;
        if (want && _cleanWatch == null)
        {
            _cleanWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _cleanWatch.Tick += async (_, _) =>
            {
                if (_cleanBusy || _cleanItems == null || !PageCleanup.IsVisible) return;
                var open = await Task.Run(() => !Steam.Closed);
                if (open == _cleanSteamOpen) return;
                _cleanSteamOpen = open;
                CleanSummaryText.Text = CleanSummary(_cleanItems, open);
                CleanSteamBox.Visibility = open && _cleanItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                CleanFit();
            };
        }
        if (_cleanWatch == null) return;
        if (want && !_cleanWatch.IsEnabled) _cleanWatch.Start();
        else if (!want && _cleanWatch.IsEnabled) _cleanWatch.Stop();
    }

    void PageCleanup_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => CleanWatchFit();

    async void CleanCloseSteam_Click(object sender, RoutedEventArgs e) => await CleanGo(closeOnly: true);

    async void CleanGo_Click(object sender, RoutedEventArgs e) => await CleanGo(closeOnly: false);

    /// <summary>
    /// Closes Steam when it is open (asked first, as Accounts does; CS2 goes with it), moves the ticked folders to the Recycle Bin,
    /// opens Steam again when the app closed it, and measures again.
    /// </summary>
    async Task CleanGo(bool closeOnly)
    {
        if (_cleanBusy) return;
        if (ProjectSays(ProjectSwitch.SteamCleanup)) return;   // turned off by the project: nothing is moved
        var picked = (_cleanItems ?? []).Where(i => i.CanGo && _cleanPicked.Contains(i.Path)).ToList();
        if (!closeOnly && picked.Count == 0) return;
        if (_demo) { Toast(Loc.T("Demo: nothing moved."), true); return; }
        // before Steam closes: what is already in the Recycle Bin could be lost to make room for these folders
        if (!closeOnly && await Task.Run(() => SteamCleanup.BinTooSmall(picked, SteamCleanup.BinRoomOf)) is { Count: > 0 } tight
            && !await Ask(Loc.T("Not enough room in the Recycle Bin"), CleanBinText(tight), Loc.T("Clean anyway"), Loc.T("Cancel"))) return;
        var closed = false;
        if (!Steam.Closed)
        {
            if (!await Ask(Loc.T("Close Steam?"), CleanAskText(closeOnly, Steam.Cs2Running), closeOnly ? Loc.T("Close Steam") : Loc.T("Close Steam and clean"), Loc.T("Not now"))) return;
            // Dota 2 or Deadlock close with Steam: said and asked too (the question above only names CS2)
            if (!await OtherGamesMayClose("Steam cleanup")) return;
            closed = true;
        }
        // The Steam the page measured, picked by hand when Windows doesn't name it: closed and opened again from there
        var pickedDir = _cleanPickedDir;
        var steamDir = await Task.Run(() => SteamCleanup.SteamFolder(Steam.InstallDir(), pickedDir));
        _cleanBusy = true;
        // The progress line is on Connection: the button pressed says the step (Close Steam alone, or the Clean button)
        using var busy = closeOnly ? Busy(CleanCloseBtn, "Closing Steam…") : null;
        CleanSays(closed ? Loc.T("Closing Steam…") : Loc.T("Moving to the Recycle Bin…"));
        CleanupResult r = null;
        TaskCompletionSource held = null;
        try
        {
            if (closed)
            {
                // Clean: Steam is closed from here until it opens again below, and closing the app waits for that (FinishSwitchThenClose).
                // Close Steam alone leaves it closed on purpose.
                if (!closeOnly && (held = SteamStepBegins("Steam cleanup")) == null) { closed = false; return; }
                _cs2.Closing("Steam cleanup");   // Steam takes CS2 along: not a crash
                if (!await Steam.Close(dir: steamDir)) { Toast(Loc.T("Steam didn't close, so nothing moved."), false); closed = false; return; }
            }
            if (closeOnly) return;
            CleanSays(Loc.T("Moving to the Recycle Bin…"));
            r = await Task.Run(() => SteamCleanup.Run(picked, () => Steam.Closed));
            LogCleanup(r);
            // what moved is unticked: Steam makes the folder again, and it shouldn't be offered again at once
            foreach (var i in picked.Where(i => !r.Left.Any(l => l.Item.Path == i.Path))) _cleanPicked.Remove(i.Path);
        }
        catch (Exception ex) { Log.Error("Steam cleanup: " + Loc.En(ex.Message)); Toast(CleanErrorText(ex.Message), Tone.Error); }
        finally
        {
            HideProgress();
            _cleanBusy = false;
            _cleanDoing = null;
            // only after a clean: Close Steam alone leaves it closed, which is what was asked
            if (closed && !closeOnly) try { Steam.Launch(_s.SteamSilent ? "-silent" : "", steamDir); } catch (Exception ex) { Toast(ex.Message, Tone.Error); }
            SteamStepEnds(held);
            await MeasureCleanup();
            if (r != null)
            {
                // the rows that stayed say why, on top of what the measure says
                foreach (var (item, why) in r.Left)
                    if (_cleanRows.FirstOrDefault(x => x.Path == item.Path) is { } row) row.Why = CleanWhy(why);
                CleanDoneText.Text = CleanResultText(r);
                CleanDoneBox.Visibility = Visibility.Visible;
                Toast(CleanResultText(r), r.Moved > 0 && r.Left.Count == 0);
            }
        }
    }

    /// <summary>The Log keeps each folder that moved and each that stayed, with why (paths of Steam's folders only).</summary>
    static void LogCleanup(CleanupResult r)
    {
        if (r.SteamOpen) { Log.Warn("Steam cleanup: nothing moved, Steam is open."); return; }
        Log.Info($"Steam cleanup: {r.Moved} folder(s), {SteamCleanup.SizeText(r.MovedBytes)}, moved to the Recycle Bin.");
        foreach (var (item, why) in r.Left) Log.Warn($"Steam cleanup: {item.Path} stayed ({why}).");
    }

    void CleanOpenBin_Click(object sender, RoutedEventArgs e)
    {
        // as you, through Explorer, like the app's other folders (an Explorer started by the app would run as admin)
        if (ShellLaunch.OpenAsUser("shell:RecycleBinFolder", null, null) is string err) Toast(Loc.T("Couldn't open the Recycle Bin: ") + err, Tone.Error);
    }
}

/// <summary>A folder of Steam cleanup's list, as its row shows it.</summary>
public sealed class CleanRow : Observable
{
    bool _picked;
    string _why;
    public string Path { get; init; }
    public CleanupKind Kind { get; init; }
    public string Name { get; init; }
    public string What { get; init; }
    public string Where { get; init; }
    public string Size { get; init; }
    public bool CanGo { get; init; }
    /// <summary>Why it stays (null = it can go): the grey line turns into this, in red.</summary>
    public string Why { get => _why; set { if (Set(ref _why, value)) { Raise(nameof(Line)); Raise(nameof(Stays)); } } }
    public string Line => _why ?? What;
    public bool Stays => _why != null;
    public bool Picked { get => _picked; set { if (Set(ref _picked, value)) Ticked?.Invoke(this); } }
    public event Action<CleanRow> Ticked;
}
