using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Achievements: one game's achievements with the date each was unlocked, through the games engine (MainWindow.SteamGames.cs,
// Core/Steam/Local/SteamGames.cs). A tick only marks a change; Apply sends them all and writes what really changed to the history
// (achievements-history.json), where Undo takes it back on the Steam account it was made on. Lock all asks on the page first.
// Shown only with Idle and Achievements on (Settings > Pages, AppPart.SteamGames).
public partial class MainWindow
{
    /// <summary>The game on the page (0 = none picked yet) and its name.</summary>
    uint _achApp;
    string _achGame;
    /// <summary>What Steam gave for the game (null = not read); why it couldn't (null = it could); the Steam name it was read on.</summary>
    List<AchievementState> _achItems;
    string _achError, _achAccount;
    /// <summary>The Steam account the list was read on: Apply, Lock all and Unlock all change only that one.</summary>
    string _achSteamId;
    bool _achLoading, _achBusy, _achAskLock, _achDrawQueued;
    /// <summary>The control History was opened from: the keyboard goes back to it when History closes.</summary>
    IInputElement _achOpener;
    /// <summary>The ticks changed and not applied yet: id -> unlocked after Apply.</summary>
    readonly Dictionary<string, bool> _achPending = new(StringComparer.Ordinal);
    readonly List<AchRow> _achRows = new();
    /// <summary>The account's games (its Steam library, installed or not), taken when the picker opens.</summary>
    List<OwnedGame> _achGames;
    /// <summary>Pictures already asked this session, by address (null: it didn't come, it isn't asked again).</summary>
    readonly Dictionary<string, ImageSource> _achIcons = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _achIconGate = new(4);

    // ------------------------------------------------------------ Texts (static, so the tests read them without a window)

    /// <summary>The game's button for a screen reader: "Game: Portal 2. Pick another" (it said "Pick a game" with a game open).</summary>
    public static string AchGameButtonName(string game) => string.IsNullOrWhiteSpace(game) ? Loc.T("Pick a game") : Loc.F("Game: {0}. Pick another", game);

    /// <summary>"Steam: atlas", "31 of 51 unlocked", "1 set by the game's servers", then the changes waiting, if any.</summary>
    public static List<string> AchSummaryParts(string account, int total, int unlocked, int byServers, int toUnlock, int toLock)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(account)) parts.Add(Loc.F("Steam: {0}", account));
        parts.Add(Loc.F("{0} of {1} unlocked", unlocked, total));
        if (byServers > 0) parts.Add(byServers == 1 ? Loc.T("1 set by the game's servers") : Loc.F("{0} set by the game's servers", byServers));
        if (AchChangesText(toUnlock, toLock) is string ch) parts.Add(ch);
        return parts;
    }

    /// <summary>"3 changes: 2 to unlock, 1 to lock"; null with none. One template, so a language that writes "Changes: 3" has no second colon.</summary>
    public static string AchChangesText(int toUnlock, int toLock)
    {
        var n = toUnlock + toLock;
        if (n == 0) return null;
        var what = new List<string>();
        if (toUnlock > 0) what.Add(Loc.F("{0} to unlock", toUnlock));
        if (toLock > 0) what.Add(Loc.F("{0} to lock", toLock));
        var list = string.Join(", ", what);
        return n == 1 ? Loc.F("1 change: {0}", list) : Loc.F("{0} changes: {1}", n, list);
    }

    /// <summary>
    /// Apply, Lock all and Unlock all change the Steam account the list was read on. Null when Steam is still on it, when the app
    /// couldn't tell then, or when Steam is closed now (the engine says that one); else why nothing is sent.
    /// </summary>
    public static string AchAccountProblem(string readOn, string now) =>
        readOn == null || now == null || string.Equals(readOn, now, StringComparison.Ordinal) ? null
        : Loc.T("Steam is on another account now. Refresh the list first.");

    public static string AchApplyButton(int n) => n == 1 ? Loc.T("Apply 1 change") : Loc.F("Apply {0} changes", n);

    /// <summary>Apply's button while a large Apply goes in parts: "Applying 10,000 of 25,000…" (null when it isn't sending).</summary>
    string _achProgress;

    public static string AchApplyingText(int done, int total) => Loc.F("Applying {0} of {1}…", done.ToString("N0", Loc.Culture), total.ToString("N0", Loc.Culture));

    /// <summary>Lock all, asked on the page: what it does, how Undo takes it back (with today's date, the old ones don't come back), its button.</summary>
    public static (string Lead, string Tail, string Button) AchLockAllText(int n, string game) =>
        (n == 1 ? Loc.F("Locks 1 achievement in {0} now.", game) : Loc.F("Locks {0} achievements in {1} now.", n, game),
         Loc.T("⋯ > History unlocks them again, with today's date."), Loc.F("Lock {0}", n));

    /// <summary>The error block: the title says what went wrong, the line what it means. Nothing was changed when the list can't be read.</summary>
    public static (string Title, string Text) AchError(string why)
    {
        why = SteamGames.OneLine(why) ?? "Steam didn't give the achievements.";
        if (why == "Steam isn't open.")
            return (Loc.T("Steam isn't open"), Loc.T("The achievements are read from Steam. Open it, then Try again. Nothing was changed."));
        var title = Loc.T(why).TrimEnd('.');
        return why.Contains("in time", StringComparison.Ordinal) || why.Contains("didn't answer", StringComparison.Ordinal)
            ? (title, Loc.T("The achievements can't be shown or changed until Steam answers. Nothing was changed."))
            : (title, Loc.T("The achievements can't be shown or changed now. Nothing was changed."));
    }

    /// <summary>The toast after Apply, Lock all or Undo.</summary>
    public static string AchAppliedText(int changed, int refused) =>
        refused > 0 ? Loc.F("{0} changed, {1} refused by Steam. Details are in the Log.", changed, refused)
        : changed == 0 ? Loc.T("Nothing changed: Steam already had them that way.")
        : Loc.F("{0} changed. ⋯ > History takes it back.", Fmt.Count(changed, "achievement"));

    /// <summary>"12 Mar 2025 21:04", in this PC's time; empty when Steam has no date.</summary>
    public static string AchDate(uint unix) => unix == 0 ? "" : DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime.ToString("d MMM yyyy HH:mm", Loc.Culture);

    /// <summary>A row passes the filter (all, unlocked, locked: as Steam has it now) and the search (its name or line).</summary>
    public static bool AchMatches(AchRow r, string filter, string q) =>
        (filter switch { "unlocked" => r.Achieved, "locked" => !r.Achieved, _ => true })
        && (string.IsNullOrWhiteSpace(q) || new[] { r.Name, r.Desc }.Any(s => (s ?? "").Contains(q.Trim(), StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>The changes the ticks ask for: the rows whose tick differs from Steam, never one the game's servers set.</summary>
    public static List<AchievementChange> AchChanges(IEnumerable<AchRow> rows) =>
        rows.Where(r => r.Changed).Select(r => new AchievementChange { Id = r.Id, On = r.Target }).ToList();

    /// <summary>The games the picker offers: named, and not CS2 (the app never changes its achievements).</summary>
    public static List<OwnedGame> AchPickable(IEnumerable<OwnedGame> games) =>
        (games ?? []).Where(g => !string.IsNullOrWhiteSpace(g.Name) && !SteamGames.AchievementsBlocked(g.AppId)).ToList();

    /// <summary>The games played last (Steam's own LastPlayed), newest first.</summary>
    public static List<OwnedGame> AchRecent(IEnumerable<OwnedGame> games, int n = 3) =>
        AchPickable(games).Where(g => g.LastPlayed > 0).OrderByDescending(g => g.LastPlayed).Take(n).ToList();

    /// <summary>A line of History: "Apply: 2 unlocked, 1 locked", "Lock all: 31 locked", "Undo: 1 unlocked". An entry undone (all or
    /// part) still says what the change was; an entry with nothing to say is only its action.</summary>
    public static string AchHistoryTitle(HistoryEntry e)
    {
        var act = e.Action switch { "lock-all" => Loc.T("Lock all"), "unlock-all" => Loc.T("Unlock all"), "undo" => Loc.T("Undo"), _ => Loc.T("Apply") };
        var changes = (e.Changes ?? new()).Concat(e.Back ?? new()).ToList();
        int on = changes.Count(c => c?.On == true), off = changes.Count(c => c?.On == false);
        var what = new List<string>();
        if (on > 0) what.Add(on == 1 ? Loc.T("1 unlocked") : Loc.F("{0} unlocked", on));
        if (off > 0) what.Add(off == 1 ? Loc.T("1 locked") : Loc.F("{0} locked", off));
        return what.Count == 0 ? act : act + ": " + string.Join(", ", what);
    }

    // ------------------------------------------------------------ The page

    /// <summary>The page opens: the list as it was (no achievements are asked to Steam until a game is picked, Refresh or Try again;
    /// the games to pick are the account's library, read again when it's due).</summary>
    void ShowAchievementsPage()
    {
        AchLabels();
        RefreshLibrary();
        if (_achApp == 0) AchFillRecent();
        // Steam went to another account while the page was away: the list is read again (marks made for the other one go)
        else if (!_demo && _achItems != null && !_achLoading && !_achBusy && AchAccountProblem(_achSteamId, Steam.InUseSteamId()) != null) { _ = LoadAchievements(); return; }
        ShowAchievements();
    }

    /// <summary>The words with a use of their own in es and pt-BR (the filter's All is of achievements). The column is Status: a date, Locked or a change.</summary>
    void AchLabels()
    {
        AchFAllText.Text = Loc.In("All::achievements");
        System.Windows.Automation.AutomationProperties.SetName(AchFAll, AchFAllText.Text);
    }

    void AchFillRecent()
    {
        if (!_demo) _achGames = AchReadGames();
        var recent = AchRecent(_achGames);
        AchRecentList.ItemsSource = recent;
        AchRecentRow.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The games to pick: the library of the account signed in to Steam (MainWindow.SteamGames.cs), installed or not.</summary>
    List<OwnedGame> AchReadGames() => LibraryNow();

    /// <summary>The Steam name of the account Steam is on now (null when Steam has none).</summary>
    string AchAccountNow() => Steam.InUseSteamId() is string id ? _accounts.FirstOrDefault(a => a.SteamId == id)?.Name : null;

    /// <summary>The name of the account the list was read on, as it shows now (Hide usernames hides a login at once).</summary>
    string AchAccountShown() => _achSteamId != null ? _accounts.FirstOrDefault(a => a.SteamId == _achSteamId)?.Name : _achAccount;

    void BuildAchRows()
    {
        _achRows.Clear();
        foreach (var a in _achItems ?? [])
        {
            if (a?.Id == null) continue;
            var r = new AchRow
            {
                Id = a.Id, Name = string.IsNullOrWhiteSpace(a.Name) ? a.Id : a.Name, Desc = a.Desc, Achieved = a.Achieved, Protected = a.Protected,
                Date = AchDate(a.Unlocked), IconFile = a.Icon, IconGrayFile = a.IconGray,
            };
            r.Target = !a.Protected && _achPending.TryGetValue(a.Id, out var t) ? t : a.Achieved;
            r.Ticked = AchTicked;
            _achRows.Add(r);
        }
        // the pictures come as the rows come into sight (AchRowsFit): a game with 10,000 achievements asked Steam for 20,000 at once
        if (_achIcons.Count > 2000) _achIcons.Clear();
    }

    string AchFilter => AchFUnlocked.IsChecked == true ? "unlocked" : AchFLocked.IsChecked == true ? "locked" : "all";

    /// <summary>The page from what it knows. <paramref name="list"/> false keeps the rows as they are (a tick: the keyboard stays on it).</summary>
    void ShowAchievements(bool list = true)
    {
        var game = _achApp != 0;
        var loaded = game && _achItems != null && !_achLoading;
        var failed = game && !_achLoading && _achError != null;
        // The line under the title: the game (its picker), then what Steam has and the changes waiting
        AchGameBtn.Visibility = game ? Visibility.Visible : Visibility.Collapsed;
        AchGameName.Text = _achGame ?? "";
        System.Windows.Automation.AutomationProperties.SetName(AchGameBtn, AchGameButtonName(_achGame));
        int total = _achRows.Count, unlocked = _achRows.Count(r => r.Achieved), servers = _achRows.Count(r => r.Protected);
        int toUnlock = _achRows.Count(r => r.Changed && r.Target), toLock = _achRows.Count(r => r.Changed && !r.Target);
        var parts = !game ? new List<string> { Loc.T("No game picked") }
            : _achLoading ? new List<string> { Loc.T("reading from Steam…") }
            : !loaded ? new List<string> { Loc.T("not loaded") }
            : AchSummaryParts(AchAccountShown(), total, unlocked, servers, toUnlock, toLock);
        AchSummary.Inlines.Clear();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0 || game) AchSummary.Inlines.Add(new Run("  ·  ") { Foreground = Ui.Faint });
            var changes = loaded && i == parts.Count - 1 && toUnlock + toLock > 0;
            AchSummary.Inlines.Add(new Run(parts[i]) { Foreground = changes ? Ui.Text : Ui.Muted });
        }
        // Discard and Apply N changes: only with changes waiting
        var n = toUnlock + toLock;
        AchChangesBox.Visibility = loaded && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        AchApplyBtn.Content = _achProgress ?? AchApplyButton(n);
        AchApplyBtn.IsEnabled = !_achBusy;
        // The first time: you use these at your own risk
        AchNotice.Visibility = loaded && _s?.SteamGamesNoticeSeen != true ? Visibility.Visible : Visibility.Collapsed;
        // The error, with nothing changed
        AchErrorBox.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        if (failed)
        {
            var (title, text) = AchError(_achError);
            AchErrorTitle.Text = title;
            AchErrorText.Text = text;
        }
        // The bar and the list, with the counts as Steam has them ("—" while there is no list)
        foreach (var el in new FrameworkElement[] { AchBar, AchHead }) el.Visibility = game ? Visibility.Visible : Visibility.Collapsed;
        AchCountAll.Text = loaded ? total.ToString(CultureInfo.InvariantCulture) : "—";
        AchCountUnlocked.Text = loaded ? unlocked.ToString(CultureInfo.InvariantCulture) : "—";
        AchCountLocked.Text = loaded ? (total - unlocked).ToString(CultureInfo.InvariantCulture) : "—";
        AchLoadingText.Visibility = game && _achLoading ? Visibility.Visible : Visibility.Collapsed;
        AchEmpty.Visibility = game ? Visibility.Collapsed : Visibility.Visible;
        // Lock all, asked on the page
        var canLock = _achRows.Count(r => r.Achieved && !r.Protected);
        AchAsk.Visibility = loaded && _achAskLock && canLock > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (AchAsk.Visibility == Visibility.Visible)
        {
            var (lead, tail, button) = AchLockAllText(canLock, _achGame);
            AchAskLead.Text = lead;
            AchAskTail.Text = tail;
            AchAskBtn.Content = button;
            AchAskBtn.IsEnabled = !_achBusy;
        }
        if (list) ShowAchList(loaded);
    }

    void ShowAchList(bool loaded)
    {
        var shown = loaded ? _achRows.Where(r => AchMatches(r, AchFilter, AchSearch.Text)).ToList() : new List<AchRow>();
        _achShown = shown;
        AchRowsFit(reset: true);
        AchNoMatch.Visibility = loaded && _achRows.Count > 0 && shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // The list scrolls with the page, as Library does in Idle (MainWindow.Idle.cs): the page keeps every row in _achShown, the list
    // holds the ones around the view, and the rows above and below are empty room of the same height (the list's padding). A game
    // with 10,000 achievements made all 10,000 rows (about 20 s and over 1 GB on opening the page); now about 40.

    /// <summary>A row's height (the AchRowBox style's Height).</summary>
    public const double AchRowHeight = 52;
    /// <summary>Every row the list shows now (search and filter applied); the list holds rows [_achFirst, _achLast) of it.</summary>
    List<AchRow> _achShown = new();
    readonly System.Collections.ObjectModel.ObservableCollection<AchRow> _achListShown = new();
    int _achFirst, _achLast;
    bool _achRowsHooked;

    /// <summary>The list holds the rows around the view now (<see cref="IdleRowWindow"/>). <paramref name="reset"/>: _achShown is new.</summary>
    void AchRowsFit(bool reset = false)
    {
        if (!_achRowsHooked)
        {
            _achRowsHooked = true;
            AchList.ItemsSource = _achListShown;
            // the page's own scroll only: the search box scrolls inside itself too, and its event comes up here
            AchScroll.ScrollChanged += (_, e) => { if (e.OriginalSource == AchScroll) AchRowsFit(); };
        }
        double top = 0, bottom = SystemParameters.VirtualScreenHeight;
        if (AchList.IsVisible && AchScroll.ViewportHeight > 0)
        {
            try
            {
                if (AchScroll.TransformToDescendant(AchList) is GeneralTransform to)
                {
                    var view = to.TransformBounds(new Rect(0, 0, AchScroll.ViewportWidth, AchScroll.ViewportHeight));
                    (top, bottom) = (view.Top, view.Bottom);
                }
            }
            catch (InvalidOperationException) { }   // not laid out together yet
        }
        var n = _achShown.Count;
        var (first, last) = IdleRowWindow(top, bottom, n, AchRowHeight);
        if (!reset && first == _achFirst && last == _achLast) return;
        if (reset || last <= _achFirst || first >= _achLast || _achListShown.Count != _achLast - _achFirst)
        {
            _achListShown.Clear();
            for (var i = first; i < last; i++) _achListShown.Add(_achShown[i]);
        }
        else
        {
            // the rows that stay keep what was made for them; only the ones coming into the block are made
            for (; _achFirst < first; _achFirst++) _achListShown.RemoveAt(0);
            for (; _achFirst > first; ) _achListShown.Insert(0, _achShown[--_achFirst]);
            for (; _achLast > last; _achLast--) _achListShown.RemoveAt(_achListShown.Count - 1);
            for (; _achLast < last; _achLast++) _achListShown.Add(_achShown[_achLast]);
        }
        (_achFirst, _achLast) = (first, last);
        AchList.Padding = new Thickness(0, first * AchRowHeight, 0, (n - last) * AchRowHeight);
        LoadAchIcons(_achApp, _achShown.Skip(first).Take(last - first));
    }

    readonly SearchPause _achSearchPause = new();

    void AchSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (AchList != null) _achSearchPause.Run(_achRows.Count, () => ShowAchList(_achItems != null && !_achLoading && _achApp != 0));
    }

    void AchFilter_Changed(object sender, RoutedEventArgs e) { if (AchList != null) ShowAchList(_achItems != null && !_achLoading && _achApp != 0); }

    /// <summary>The games whose achievements are being read now.</summary>
    readonly HashSet<uint> _achReading = new();

    /// <summary>Reads the game's achievements from Steam (a helper opens the game for it and stops after). One try: an error stays on the page.</summary>
    async Task LoadAchievements()
    {
        var app = _achApp;
        if (app == 0 || _demo) { ShowAchievements(); return; }
        _achLoading = true;
        _achError = null;
        _achAskLock = false;
        ShowAchievements();
        // The game picked again while its first read is still under way (A, B, A): that read's answer is the one shown. A second read
        // found the helper still starting and put "still starting" over the list the first one brought
        if (!_achReading.Add(app)) return;
        List<AchievementState> items = null;
        string why = null;
        var account = Steam.InUseSteamId();
        try
        {
            if (!Steam.IsRunning) why = "Steam isn't open.";
            else if (Games is not SteamGames g) why = "Idle and Achievements are off in Settings > Modules.";
            else items = await g.Achievements(app, Steam.Cs2Running);
        }
        catch (Exception ex) { why = SteamGames.OneLine(ex.Message) ?? "Steam didn't give the achievements."; }
        finally { _achReading.Remove(app); }
        if (app != _achApp) return;   // another game was picked meanwhile
        _achLoading = false;
        if (why != null)
        {
            _achError = why;
            _achItems = null;
            _achSteamId = null;
            _achRows.Clear();
            Log.Warn($"Achievements: game {app} not loaded: {why}");
        }
        else
        {
            _achItems = items;
            _achSteamId = account;
            _achAccount = AchAccountNow();
            _achPending.Clear();
            BuildAchRows();
        }
        ShowAchievements();
        FocusIfLost(PageAchievements, AchMoreBtn, AchGameBtn);
    }

    void AchPick(OwnedGame g)
    {
        if (g == null) return;
        _achApp = g.AppId;
        _achGame = OwnedGames.Shown(g);
        _achItems = null;
        _achError = null;
        _achSteamId = null;
        _achRows.Clear();
        _achPending.Clear();
        _ = LoadAchievements();
    }

    // ------------------------------------------------------------ The game's picker (the line under the title, and the empty page)

    void AchGame_Click(object sender, RoutedEventArgs e)
    {
        if (!_demo) _achGames = AchReadGames();
        var games = AchPickable(_achGames);
        if (games.Count == 0)
        {
            RefreshLibrary();
            Toast(IdleNoGamesText(_achGames != null, _libraryRead != null, _libraryWhy), false);
            return;
        }
        var recent = AchRecent(games, 5);
        var lines = new List<object>(games.Count + 1);
        // the games played last first, then every game (the lines are made as the menu scrolls: a library can be huge)
        MenuLine Line(OwnedGame g) => new() { Text = OwnedGames.Shown(g), Tip = ListMenuTip(OwnedGames.Shown(g)), Pick = () => AchPick(g), Glyph = g.AppId == _achApp ? "" : "" };
        lines.AddRange(recent.Select(Line));
        if (recent.Count > 0) lines.Add(new Separator());
        var first = recent.Select(g => g.AppId).ToHashSet();
        lines.AddRange(games.Where(g => !first.Contains(g.AppId)).Select(Line));
        ListMenu(sender as UIElement, lines).IsOpen = true;
    }

    void AchRecent_Click(object sender, RoutedEventArgs e) => AchPick((sender as FrameworkElement)?.DataContext as OwnedGame);

    // ------------------------------------------------------------ The list: a tick marks a change, Discard and Apply

    /// <summary>
    /// A tick changed (a click, the keyboard, or a screen reader's Toggle, which never raises Click): it marks the change, and the page
    /// draws the counts and Apply N changes once, without filling the list again (the keyboard stays on the tick).
    /// </summary>
    void AchTicked(AchRow r)
    {
        if (r.Protected) return;
        if (r.Target == r.Achieved) _achPending.Remove(r.Id);
        else _achPending[r.Id] = r.Target;
        if (_achDrawQueued) return;
        _achDrawQueued = true;
        Dispatcher.BeginInvoke(() => { _achDrawQueued = false; ShowAchievements(list: false); }, DispatcherPriority.Background);
    }

    void AchDiscard_Click(object sender, RoutedEventArgs e)
    {
        _achPending.Clear();
        foreach (var r in _achRows) r.Target = r.Achieved;
        ShowAchievements();
    }

    async void AchApply_Click(object sender, RoutedEventArgs e)
    {
        var changes = AchChanges(_achRows);
        if (changes.Count > 0) await AchSet(changes, "set");
    }

    /// <summary>Sends the changes, keeps what really changed in the history, and shows the list Steam has after.</summary>
    async Task AchSet(List<AchievementChange> changes, string action)
    {
        if (_achBusy || _achApp == 0 || Games is not SteamGames g || ProjectSays(ProjectSwitch.Achievements)) return;
        // Only on the account the list (and the marks) came from: Steam may have switched since (Accounts, Next account, Steam itself)
        if (AchAccountProblem(_achSteamId, Steam.InUseSteamId()) is string other) { Toast(other, false); return; }
        var app = _achApp;
        var account = _achSteamId;
        _achBusy = true;
        ShowAchievements();
        try
        {
            // more than one "set" takes: the button counts the parts as they go
            var parts = changes.Count > HelperProtocol.MaxChanges
                ? new Progress<(int Done, int Total)>(p => { _achProgress = AchApplyingText(p.Done, p.Total); AchApplyBtn.Content = _achProgress; })
                : null;
            if (parts != null) { _achProgress = AchApplyingText(0, changes.Count); AchApplyBtn.Content = _achProgress; }
            var (items, refused, entry) = await g.SetAchievements(app, Steam.Cs2Running, changes, AchievementHistoryFile, _achGame, action, onlyAccount: account, progress: parts);
            SaveAchHistory();
            var n = entry?.Changes.Count ?? 0;
            Log.Info($"Achievements: {action} in game {app}: {Fmt.CountEn(n, "achievement")} changed" + (refused.Count > 0 ? $", {refused.Count} refused by Steam." : "."));
            if (app == _achApp)
            {
                _achItems = items;
                _achPending.Clear();
                _achAskLock = false;
                BuildAchRows();
            }
            Toast(AchAppliedText(n, refused.Count), refused.Count == 0);
        }
        catch (Exception ex)
        {
            SaveAchHistory();   // what did change before the error is in it
            var why = SteamGames.OneLine(ex.Message);
            Log.Warn($"Achievements: {action} in game {app}: {why}");
            Toast(Loc.T("Couldn't change the achievements: ") + Loc.T(why), Tone.Error);
        }
        finally
        {
            _achBusy = false;
            _achProgress = null;
            ShowAchievements();
            if (AchHistoryPanel.Visibility == Visibility.Visible) ShowAchHistory();
            FocusIfLost(PageAchievements, AchMoreBtn);
        }
    }

    void SaveAchHistory()
    {
        if (_demo || _achievementHistory == null) return;
        try { _achievementHistory.Save(Paths.File(AchievementHistory.FileName)); }
        catch (Exception ex) { Log.Warn("Couldn't save the achievements history (" + ex.Message + ")."); }
    }

    // ------------------------------------------------------------ ⋯: Unlock all, Refresh, History, Lock all…

    void AchMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        var loaded = _achItems != null && !_achLoading;
        AchUnlockAllItem.IsEnabled = loaded && SteamGames.UnlockAll(_achItems).Count > 0;
        AchLockAllItem.IsEnabled = loaded && _achRows.Any(r => r.Achieved && !r.Protected);
        AchRefreshItem.IsEnabled = !_achLoading;
        m.PlacementTarget = b;
        m.Placement = PlacementMode.Bottom;
        m.IsOpen = true;
    }

    /// <summary>Unlock all only marks: every one that can still be unlocked gets its tick, and Apply sends them.</summary>
    void AchUnlockAll_Click(object sender, RoutedEventArgs e)
    {
        if (_achItems == null) return;
        foreach (var c in SteamGames.UnlockAll(_achItems)) _achPending[c.Id] = true;
        foreach (var r in _achRows) if (_achPending.TryGetValue(r.Id, out var t)) r.Target = t;
        ShowAchievements();
    }

    void AchRefresh_Click(object sender, RoutedEventArgs e) => _ = LoadAchievements();

    void AchLockAll_Click(object sender, RoutedEventArgs e)
    {
        _achAskLock = true;
        ShowAchievements();
        // after the menu has closed (it gives the focus back to ⋯ first): Cancel, the safe answer
        FocusLater(AchAskCancel);
    }

    void AchAskCancel_Click(object sender, RoutedEventArgs e)
    {
        _achAskLock = false;
        ShowAchievements();
        FocusLater(AchMoreBtn);
    }

    async void AchLockNow_Click(object sender, RoutedEventArgs e)
    {
        var changes = _achRows.Where(r => r.Achieved && !r.Protected).Select(r => new AchievementChange { Id = r.Id, On = false }).Take(HelperProtocol.MaxApply).ToList();
        if (changes.Count == 0) { _achAskLock = false; ShowAchievements(); FocusLater(AchMoreBtn); return; }
        await AchSet(changes, "lock-all");
    }

    /// <summary>Esc: History closes, or the Lock all question is cancelled.</summary>
    void PageAchievements_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (AchHistoryPanel.Visibility == Visibility.Visible) { AchHistoryClose_Click(sender, e); e.Handled = true; }
        else if (AchAsk.Visibility == Visibility.Visible) { AchAskCancel_Click(sender, e); e.Handled = true; }
    }

    void AchGotIt_Click(object sender, RoutedEventArgs e)
    {
        _s.SteamGamesNoticeSeen = true;
        try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save settings (" + ex.Message + ")."); }
        ShowAchievements();
    }

    // ------------------------------------------------------------ The error's buttons

    void AchTryAgain_Click(object sender, RoutedEventArgs e) => _ = LoadAchievements();

    // Steam opens, then the game loads again by itself (no Try again needed)
    async void AchOpenSteam_Click(object sender, RoutedEventArgs e) { if (await OpenSteamAndWait(sender)) _ = LoadAchievements(); }

    /// <summary>
    /// Open Steam on the Idle and Achievements pages: the button says "Opening Steam…" until Steam runs (20 s at most); true when
    /// it does. Steam takes 5 to 20 s to show, and the page used to stay as it was.
    /// </summary>
    async Task<bool> OpenSteamAndWait(object sender)
    {
        try { Steam.Launch(_s.SteamSilent ? "-silent" : ""); }
        catch (Exception ex) { Toast(ex.Message, Tone.Error); return false; }
        var running = false;
        await Working(sender, "Opening Steam…", async () =>
        {
            for (var i = 0; i < 40 && !(running = Steam.IsRunning); i++) await Task.Delay(500);
            if (running) await Task.Delay(3000);   // its first seconds it doesn't answer the helper yet
        });
        return running;
    }

    void AchCopyDetails_Click(object sender, RoutedEventArgs e)
    {
        var text = $"Pickroute {AppInfo.Version}\nAchievements of game {_achApp}\nSteam open: {(Steam.IsRunning ? "yes" : "no")}\nError: {_achError}";
        // an error from Windows can hold a path with the user's folder in it: cleaned as Copy result is
        text = DiagClean(text, PersonalWords().ToList());
        Copy(sender, text, Loc.T("Details copied."));
    }

    // ------------------------------------------------------------ History (the panel on the right)

    void AchHistory_Click(object sender, RoutedEventArgs e)
    {
        _achOpener = OpenerOf(sender) ?? AchMoreBtn;
        ShowAchHistory();
        AchHistoryPanel.Visibility = AchDim.Visibility = Visibility.Visible;
        FocusLater(AchHistoryCloseBtn);
    }

    void ShowAchHistory()
    {
        var entries = _achApp == 0 ? new List<HistoryEntry>() : AchievementHistoryFile.For(_achApp).ToList();
        AchHistoryGame.Text = _achGame ?? "";
        AchHistoryList.ItemsSource = entries.Select(h => new AchHistoryRow
        {
            Entry = h, Title = AchHistoryTitle(h), When = h.Utc.ToLocalTime().ToString("d MMM yyyy HH:mm", Loc.Culture), CanUndo = !h.Undone && h.Changes?.Count > 0,
        }).ToList();
        AchHistoryNone.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void AchHistoryClose_Click(object sender, RoutedEventArgs e)
    {
        AchHistoryPanel.Visibility = AchDim.Visibility = Visibility.Collapsed;
        FocusLater(_achOpener, AchMoreBtn);
    }

    void AchDim_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => AchHistoryClose_Click(sender, e);

    async void AchUndo_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AchHistoryRow row || _achBusy || Games is not SteamGames g || ProjectSays(ProjectSwitch.Achievements)) return;
        var h = row.Entry;
        // Only on the Steam account it was made on: said before a helper starts
        if (SteamGames.UndoAccountProblem(h.SteamId, Steam.InUseSteamId()) is string other) { Toast(Loc.T(other), false); return; }
        _achBusy = true;
        using var busy = Busy(sender, "Undoing…");   // a helper runs for a few seconds: the History's Undo says so
        try
        {
            var asked = h.Changes.Count;
            var (items, refused) = await g.Undo(h, Steam.Cs2Running, AchievementHistoryFile);
            // What is back leaves the entry: what stays in it is what Steam didn't turn back
            var left = h.Undone ? 0 : h.Changes.Count;
            SaveAchHistory();
            Log.Info($"Achievements: undid a change in game {h.AppId}" + (refused.Count > 0 ? $", {refused.Count} refused by Steam." : "."));
            if (h.AppId == _achApp)
            {
                _achItems = items;
                _achPending.Clear();
                BuildAchRows();
            }
            Toast(AchAppliedText(asked - left, left), left == 0);
        }
        catch (Exception ex)
        {
            SaveAchHistory();
            var why = SteamGames.OneLine(ex.Message);
            Log.Warn($"Achievements: undo in game {h.AppId}: {why}");
            Toast(Loc.T("Couldn't undo: ") + Loc.T(why), Tone.Error);
        }
        finally
        {
            _achBusy = false;
            ShowAchHistory();
            ShowAchievements();
            FocusIfLost(AchHistoryPanel, AchHistoryCloseBtn);
        }
    }

    // ------------------------------------------------------------ Steam's pictures (none in the demo or the recording build)

    /// <summary>Asks for the pictures of the rows in sight, each row once.</summary>
    void LoadAchIcons(uint app, IEnumerable<AchRow> rows)
    {
        if (_demo || Rec.On) return;
        foreach (var r in rows)
        {
            if (r.IconsAsked) continue;
            r.IconsAsked = true;
            _ = LoadAchIcon(app, r, true);
            _ = LoadAchIcon(app, r, false);
        }
    }

    async Task LoadAchIcon(uint app, AchRow r, bool on)
    {
        if (Steam.AchievementIconUrl(app, on ? r.IconFile : r.IconGrayFile) is not string url) return;
        if (!_achIcons.TryGetValue(url, out var img))
        {
            await _achIconGate.WaitAsync();
            try { img = _achIcons.TryGetValue(url, out var had) ? had : AchImage(await Steam.DownloadAchievementIcon(url)); }
            catch { img = null; }   // no network: the grey flag stays
            finally { _achIconGate.Release(); }
            _achIcons[url] = img;
        }
        if (on) r.IconOn = img; else r.IconOff = img;
    }

    static ImageSource AchImage(byte[] bytes)
    {
        if (bytes == null) return null;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = 64;
            b.StreamSource = new MemoryStream(bytes);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }
}

/// <summary>What a row says in its Unlocked column.</summary>
public enum AchShow { Date, Locked, Unlocks, Locks, Servers }

/// <summary>An achievement on the Achievements page: as Steam has it, and its tick.</summary>
public sealed class AchRow : Observable
{
    bool _target;
    ImageSource _on, _off;
    public string Id { get; init; }
    public string Name { get; init; }
    public string Desc { get; init; }
    /// <summary>Unlocked on Steam now.</summary>
    public bool Achieved { get; init; }
    /// <summary>Set by the game's servers: no tick, the app never changes it.</summary>
    public bool Protected { get; init; }
    /// <summary>"12 Mar 2025 21:04" while unlocked.</summary>
    public string Date { get; init; }
    public string IconFile { get; init; }
    public string IconGrayFile { get; init; }
    /// <summary>Its pictures were asked for (when it first came into sight).</summary>
    public bool IconsAsked { get; set; }

    /// <summary>The tick: unlocked after Apply. A change, however it comes (a click, the keyboard, a screen reader's Toggle), calls <see cref="Ticked"/>.</summary>
    public bool Target
    {
        get => _target;
        set { if (Set(ref _target, value)) { Raise(nameof(Changed)); Raise(nameof(Show)); Raise(nameof(StateText)); Raise(nameof(Lit)); Raise(nameof(Icon)); Raise(nameof(HasIcon)); Ticked?.Invoke(this); } }
    }

    /// <summary>The page's handler for a changed tick (set after the row is filled, so filling it calls nothing).</summary>
    public Action<AchRow> Ticked { get; set; }

    public bool Changed => !Protected && Target != Achieved;
    public AchShow Show => Protected ? AchShow.Servers : Changed ? (Target ? AchShow.Unlocks : AchShow.Locks) : Achieved ? AchShow.Date : AchShow.Locked;

    public string StateText => Show switch
    {
        AchShow.Servers => Loc.T("Set by the game's servers"),
        AchShow.Unlocks => Loc.T("Unlocks on Apply"),
        AchShow.Locks => Loc.T("Locks on Apply"),
        AchShow.Date => Date,
        _ => Loc.In("Locked::one achievement"),
    };

    /// <summary>Drawn unlocked (its picture in colour, the flag in Text) as it will be after Apply.</summary>
    public bool Lit => !Protected && Target;
    public ImageSource IconOn { get => _on; set { if (Set(ref _on, value)) { Raise(nameof(Icon)); Raise(nameof(HasIcon)); } } }
    public ImageSource IconOff { get => _off; set { if (Set(ref _off, value)) { Raise(nameof(Icon)); Raise(nameof(HasIcon)); } } }
    /// <summary>Steam's picture for the state shown; null until it came (the flag shows then).</summary>
    public ImageSource Icon => Lit ? _on : _off;
    public bool HasIcon => Icon != null;
    public string Glyph => Protected ? "" : "";
}

/// <summary>A change in History, with Undo.</summary>
public sealed class AchHistoryRow
{
    public HistoryEntry Entry { get; init; }
    public string Title { get; init; }
    public string When { get; init; }
    public bool CanUndo { get; init; }
}
