using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Steam accounts
public partial class MainWindow
{
    void LoadAccounts(List<LocalAccount> locals = null)
    {
        if (locals == null)
        {
            try { locals = Steam.ReadAccounts(); }
            catch (Exception ex)
            {
                // Steam writing the file right now: the list on screen stays, and the next tick reads it again (WatchSteamAccounts)
                Log.Warn("Could not read the Steam accounts: " + ex.Message);
                if (_accounts.Count > 0) return;
                locals = new();
            }
        }
        // accounts.json is read once: after that the objects in memory are the truth (a Refresh may still be writing to them)
        _accMeta ??= WithoutEmpty(Store.Load(Paths.File("accounts.json"), () => new Dictionary<string, AccountMeta>()));
        _accounts.Clear();
        // only hidden accounts Steam still has, not old entries in accounts.json
        _accHiddenItems.Clear();
        foreach (var item in AccountItems(locals, _accMeta, Steam.InUseSteamId(), HideLogins, out _accHidden, _accHiddenItems)) _accounts.Add(item);
        if (_accHidden == 0) _showHidden = false;
        _steamIds = locals.Select(l => l.SteamId).ToList();
        ShowGone();
        AccountsEmptyText.Text = AccEmptyText();
        ApplyAccountFilter();
        ShowDrops(AppClock.UtcNow);   // the new cards' drop marks
        if (HideLogins) RemaskLog();
        Log.Info($"{Fmt.CountEn(_accounts.Count, "Steam account")} on this PC.");
        ConfigsAccountsLoaded();   // a new account gets the CS2 config (Configs page)
        // The other pages that list accounts, when they are the one on screen (otherwise they rebuild when they are opened)
        if (PageProfiles.IsVisible) ShowProfiles();
        if (PageConfigs.IsVisible) ShowConfigs();
    }

    /// <summary>Every account Steam has on this PC at the last LoadAccounts (SteamID64s), the hidden ones too.</summary>
    List<string> _steamIds = new();

    /// <summary>The accounts in accounts.json that Steam no longer has on this PC (GoneAccounts), at the last LoadAccounts.</summary>
    List<string> _gone = new();

    /// <summary>The title's line counts them, with Clean up…; the size comes after, read off the window.</summary>
    void ShowGone()
    {
        if (_demo) return;
        var gone = GoneAccounts.Find(_accMeta?.Keys, _steamIds);
        ShowGone(gone, 0);
        if (gone.Count == 0) return;
        var f = GoneAccounts.App();
        Task.Run(() => GoneAccounts.Size(gone, f)).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && ReferenceEquals(_gone, gone)) ShowGone(gone, t.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void ShowGone(List<string> gone, long bytes)
    {
        _gone = gone;
        AccGone.Visibility = gone.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AccGoneText.Text = gone.Count > 0 ? " · " + GoneAccounts.Text(gone.Count, bytes) : "";
    }

    /// <summary>Clean up…: asks with the names and the size, then deletes what the app keeps for them. Never by itself.</summary>
    async void AccGone_Click(object sender, RoutedEventArgs e)
    {
        var gone = _gone.ToList();
        if (gone.Count == 0 || _demo || _accMeta == null) return;
        var names = gone.Select(id => _accMeta.TryGetValue(id, out var m) && !string.IsNullOrWhiteSpace(m.Profile?.Persona) ? m.Profile.Persona : id).ToList();
        var f = GoneAccounts.App();
        var bytes = await Task.Run(() => GoneAccounts.Size(gone, f));
        if (!await Ask(Loc.T("Clean up"), GoneAccounts.AskText(names, bytes), Loc.T("Delete"), danger: true)) return;
        gone = GoneAccounts.Find(gone, _steamIds);   // Steam may have one of them again by now
        var (deleted, left) = await Task.Run(() => GoneAccounts.Clean(gone, f));
        foreach (var id in gone) _accMeta.Remove(id);
        SaveAccounts();
        Log.Info($"Accounts: cleaned up {Fmt.CountEn(gone.Count, "account")} no longer in Steam ({Fmt.CountEn(deleted, "file")} deleted"
            + (left.Count > 0 ? $", {Fmt.CountEn(left.Count, "account")} with files still in use" : "") + ").");
        Toast(left.Count == 0 ? Loc.F("Cleaned up: {0} no longer in Steam.", Fmt.Count(gone.Count, "account"))
            : Loc.F("Cleaned up, but some files are in use: close what has them open and try again."), left.Count == 0);
        ShowGone();
    }

    /// <summary>
    /// The accounts in <paramref name="now"/> that <paramref name="known"/> doesn't have; <paramref name="known"/> then has them too (the
    /// caller saves it). No list yet (null) is the first run: every account there now is only remembered, none is new. The one rule for
    /// "a new account": the CS2 config (Configs), the auto template (Profiles) and the "New Steam account" toast (Accounts).
    /// </summary>
    public static List<string> NewAccounts(ref List<string> known, IEnumerable<string> now)
    {
        var ids = now.Distinct().ToList();
        if (known == null) { known = ids; return new(); }
        var have = known.ToHashSet();
        var fresh = ids.Where(id => !have.Contains(id)).ToList();
        known.AddRange(fresh);
        return fresh;
    }

    /// <summary>
    /// The list's items from Steam's accounts. Each account keeps the AccountMeta object it already has in <paramref name="meta"/>, so
    /// a Refresh still running (it writes the profile and the bans into those objects) isn't lost when the list is built again (a kick
    /// on an account just logged in, a new account); a new account gets a new one. Hidden accounts are counted, not listed.
    /// </summary>
    public static List<AccountItem> AccountItems(IEnumerable<LocalAccount> locals, Dictionary<string, AccountMeta> meta, string active, bool streamer, out int hidden,
        List<AccountItem> hiddenItems = null)
    {
        hidden = 0;
        var items = new List<AccountItem>();
        foreach (var l in locals)
        {
            if (!meta.TryGetValue(l.SteamId, out var m)) meta[l.SteamId] = m = new AccountMeta();
            var item = new AccountItem(l, m) { Active = l.SteamId == active, Streamer = streamer };
            // Hidden ones are kept apart: Show hidden puts them on the list (dimmed), never in the rotation, Configs or Profiles
            if (m.Hidden) { hidden++; hiddenItems?.Add(item); continue; }
            items.Add(item);
        }
        return items;
    }

    /// <summary>The hidden accounts Steam still has, and whether Show hidden has them on the Accounts list now (this run only).</summary>
    readonly List<AccountItem> _accHiddenItems = new();
    bool _showHidden;

    // Not read before the first LoadAccounts: saving then would write an empty list over the file
    /// <summary>
    /// An account written as null in accounts.json (edited by hand, cut by another program) is dropped: every read of an account's notes
    /// counts on one being there, and the page failed for that account at each refresh.
    /// </summary>
    public static Dictionary<string, AccountMeta> WithoutEmpty(Dictionary<string, AccountMeta> meta)
    {
        if (meta == null) return new();
        foreach (var id in meta.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList()) meta.Remove(id);
        foreach (var m in meta.Values) Store.FillLists(m);   // "Tags": null and the like, as the settings
        return meta;
    }

    void SaveAccounts() { if (!_demo && _accMeta != null) Store.Save(Paths.File("accounts.json"), _accMeta); }

    DateTime _loginUsersAt, _loginUsersReadAt;
    string _activeSeen;

    /// <summary>Hidden on purpose (right-click > Hide from list): not "missing" from the list.</summary>
    bool AccHiddenId(string id) => _accMeta?.TryGetValue(id, out var m) == true && m.Hidden;

    /// <summary>
    /// Every tick (it runs with protection off too): an account added or logged in outside the app (Steam's own login, another
    /// switcher) shows up on Accounts, Configs and Profiles and becomes the one in use, so ban marks and Switch don't keep acting on
    /// the old one. loginusers.vdf is read when it changed, when Steam is on an account the list doesn't have, and every 30 s anyway:
    /// a read while Steam was writing it (locked, or half written) used to leave the new account out until Steam wrote it again.
    /// </summary>
    void WatchSteamAccounts()
    {
        if (_demo || _switching) return;
        DateTime written = default;
        try { if (Steam.LoginUsersPath is string p && File.Exists(p)) written = File.GetLastWriteTimeUtc(p); } catch { }
        var active = Steam.InUseSteamId();   // today's client leaves ActiveUser at 0: then loginusers.vdf says who
        var unknown = active != null && !_accounts.Any(a => a.SteamId == active) && !AccHiddenId(active);
        // While Refresh runs (it holds the list's items) the list is read again only after it, but who is logged in is still followed:
        // a Refresh of 40 accounts takes over 40 s (the old account stayed "In use" all that time)
        if (!_refreshingAcc && (written != _loginUsersAt || unknown || DateTime.Now - _loginUsersReadAt > TimeSpan.FromSeconds(30)))
        {
            List<LocalAccount> disk;
            try { disk = Steam.ReadAccounts(); }
            catch { return; }   // Steam is writing it: the next tick reads it
            _loginUsersAt = written;
            _loginUsersReadAt = DateTime.Now;
            if (Steam.AccountsDiffer(_accounts.Select(a => a.SteamId), disk, AccHiddenId))
            {
                var before = _accounts.Select(a => a.SteamId).ToList();
                LoadAccounts(disk);
                var fresh = NewAccounts(ref before, _accounts.Select(a => a.SteamId));
                var added = _accounts.Where(a => fresh.Contains(a.SteamId)).ToList();
                LaunchOptionsForNewAccounts(added.Select(a => a.SteamId));
                if (added.Count > 0)
                {
                    // A new account goes where the sort puts it (at the top in Most recent), not at the end of a long list
                    _accResort = true;
                    ApplyAccountFilter();
                    Toast(added.Count == 1 ? Loc.F("New Steam account: {0}.", added[0].Name) : Loc.F("{0} new Steam accounts.", added.Count), true);
                }
            }
        }
        if (active == _activeSeen) return;
        _activeSeen = active;
        if (active == null) return;   // Steam closed or logging in: keep the last one shown
        if (!MarkActive(_accounts.Concat(_accHiddenItems), active)) return;
        if (ActiveAccount() is AccountItem now) Log.Info($"Steam is now logged in to {now.Name}.");
        ApplyAccountFilter();
    }

    /// <summary>"In use" on the account Steam is on, by SteamID64, off on the others. True when one changed.</summary>
    public static bool MarkActive(IEnumerable<AccountItem> items, string active)
    {
        var changed = false;
        foreach (var a in items) { var me = a.SteamId == active; if (a.Active != me) { a.Active = me; changed = true; } }
        return changed;
    }

    /// <summary>Accounts hidden from the list (right-click > Hide from list) that Steam still has on this PC.</summary>
    int _accHidden;

    string AccEmptyText() => Steam.InstallDir() == null ? Loc.T("Steam is not installed on this PC.")
        : _accounts.Count == 0 && _accHidden > 0 ? Loc.T("All your accounts are hidden.\nShow hidden, next to Refresh, shows them again.")
        : Loc.T("No saved accounts found.\nLog in to Steam with \"Remember me\" checked, or use Add account.");

    void AccFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_uiLock || !IsLoaded) return;
        if (AccSort.SelectedItem is ComboBoxItem it && (string)it.Tag != _s.AccountSort) { _s.AccountSort = (string)it.Tag; SaveSettings(); }
        _accResort = true;   // your own sort, filter or search: the order follows it at once
        ApplyAccountFilter();
    }

    /// <summary>
    /// While the Accounts page is on screen, the cards keep their places (a switch moves the account to the top of "Most recent", and
    /// the next click would land on another account). The new order shows on the next visit, or when you change the sort or filter.
    /// </summary>
    bool _accResort, _accVisibleHooked, _accScrollHooked;

    public static List<string> StableOrder(IReadOnlyList<string> shownBefore, IReadOnlyList<string> sorted, bool keep)
    {
        if (!keep || shownBefore == null || shownBefore.Count == 0) return sorted.ToList();
        var pos = new Dictionary<string, int>();
        for (var i = 0; i < shownBefore.Count; i++) pos.TryAdd(shownBefore[i], i);
        return sorted.Where(pos.ContainsKey).OrderBy(id => pos[id]).Concat(sorted.Where(id => !pos.ContainsKey(id))).ToList();
    }

    /// <summary>
    /// Makes <paramref name="list"/> hold <paramref name="target"/> (the same objects, in that order) with as few changes as it can:
    /// items already in place stay, the others move, come in or go. Each item kept keeps its card on screen, so a list that didn't
    /// change costs nothing (Clear and Add built all of them again: 160 ms with 40 accounts, 720 ms with 150). Returns the changes made.
    /// </summary>
    public static int SyncList<T>(ObservableCollection<T> list, IReadOnlyList<T> target) where T : class
    {
        var changes = 0;
        var want = new HashSet<T>(target, ReferenceEqualityComparer.Instance);
        for (var i = list.Count - 1; i >= 0; i--)
            if (!want.Contains(list[i])) { list.RemoveAt(i); changes++; }
        for (var i = 0; i < target.Count; i++)
        {
            if (i < list.Count && ReferenceEquals(list[i], target[i])) continue;
            var at = -1;
            for (var j = i + 1; j < list.Count; j++) if (ReferenceEquals(list[j], target[i])) { at = j; break; }
            if (at >= 0) list.Move(at, i); else list.Insert(i, target[i]);
            changes++;
        }
        while (list.Count > target.Count) { list.RemoveAt(list.Count - 1); changes++; }
        return changes;
    }

    /// <summary>The lines of the cards view, made from <see cref="_accShown"/> (SyncCardRows).</summary>
    readonly ObservableCollection<ListLine> _accCardRows = new();
    int _accColumns = 4;
    bool _accCards;

    /// <summary>
    /// <paramref name="items"/> in lines of <paramref name="columns"/>. A line that holds the same items in the same order is kept
    /// (what it shows stays on the screen); the others are made again. Returns how many lines changed.
    /// </summary>
    public static int Lines<T>(IList<ListLine> lines, IReadOnlyList<T> items, int columns) where T : class
    {
        columns = Math.Max(1, columns);
        var changes = 0;
        var n = (items.Count + columns - 1) / columns;
        for (var i = 0; i < n; i++)
        {
            var part = new object[Math.Min(columns, items.Count - i * columns)];
            for (var k = 0; k < part.Length; k++) part[k] = items[i * columns + k];
            if (i < lines.Count && lines[i].Same(part, columns)) continue;
            if (i < lines.Count) lines[i] = new ListLine(part, columns); else lines.Add(new ListLine(part, columns));
            changes++;
        }
        while (lines.Count > n) { lines.RemoveAt(lines.Count - 1); changes++; }
        return changes;
    }

    void SyncCardRows()
    {
        if (!_accCards) { if (_accCardRows.Count > 0) _accCardRows.Clear(); return; }
        Lines(_accCardRows, _accShown, _accColumns);
    }

    /// <summary>Once: each visit to Accounts sorts again and says the times again ("38 min ago").</summary>
    void HookAccountsVisit()
    {
        if (_accVisibleHooked) return;
        _accVisibleHooked = true;
        PageAccounts.IsVisibleChanged += (_, _) =>
        {
            if (!PageAccounts.IsVisible) return;
            _accResort = true;
            ApplyAccountFilter();
            // The cards stay built between visits now (SyncList): the lines that say "38 min ago" are said again, as a new card did
            foreach (var a in _accShown) a.RefreshTimes();
        };
    }

    void AccountsPanel_SizeChanged(object sender, SizeChangedEventArgs e) => FitAccountColumns();

    /// <summary>Cards of at least 236 px with the 12 px gap after each: four at the usual width, three at 1020. The width is the list's
    /// without its scroll bar, plus the 12 px each line has past it.</summary>
    void FitAccountColumns()
    {
        var sv = AccountsPanel.Template?.FindName("Scroll", AccountsPanel) as ScrollViewer;
        var width = sv?.ViewportWidth > 0 ? sv.ViewportWidth : AccountsPanel.ActualWidth;
        if (width <= 0) return;
        var cols = AccountColumns(width + 12);
        if (cols == _accColumns) return;
        _accColumns = cols;
        SyncCardRows();
    }

    public static int AccountColumns(double width) => Math.Max(1, (int)(width / 248));

    /// <summary>A pick in Add's arrow (Next account, or what it does) closes the arrow's list.</summary>
    void AccAddMore_Picked(object sender, RoutedEventArgs e) => AccAddMore.IsChecked = false;

    /// <summary>The title's line ends with the account Steam is on: "8 of 8 · 2 banned · nightfall in use".</summary>
    void ShowAccInUse()
    {
        var name = _accounts.FirstOrDefault(a => a.Active)?.Name;
        AccInUse.Text = AccInUseText(name, AccCount.Text.Length > 0);
    }

    public static string AccInUseText(string name, bool after) =>
        string.IsNullOrEmpty(name) ? "" : (after ? " · " : "") + Loc.F("{0} in use", name);

    /// <summary>From this many accounts the list shows rows by itself, until a view is picked.</summary>
    public const int RowsFrom = 8;

    /// <summary>
    /// Rows or cards: the view picked with the button, remembered; until one is picked, rows from <see cref="RowsFrom"/>
    /// accounts and cards under (the offer that asked "Many accounts?" did the same by hand, from 12).
    /// </summary>
    public static bool ShowRows(int accounts, string view) => view == "rows" || (view == null && accounts >= RowsFrom);

    void ApplyAccountView()
    {
        var rows = ShowRows(_accounts.Count, _s.AccountsView);
        if (_accCards == !rows && AccountsPanel.ItemsSource != null) { SetViewButton(rows); return; }
        _accCards = !rows;
        SyncCardRows();
        // Rows: one account a line. Cards: lines of cards (ListLine). Either way the list makes only the lines on the screen
        AccountsPanel.ItemTemplate = (DataTemplate)FindResource(rows ? "AccountRow" : "AccountCardRow");
        AccountsPanel.ItemsSource = rows ? _accShown : _accCardRows;
        SetViewButton(rows);
        ShowAccHead();
    }

    void SetViewButton(bool rows)
    {
        // the half that shows now is lit; the View box of Page settings says what was picked (Automatic until one is)
        var on = (Brush)FindResource("Surface3");
        AccTableBtn.Background = rows ? on : Brushes.Transparent;
        AccCardsBtn.Background = rows ? Brushes.Transparent : on;
        AccTableBtn.Foreground = rows ? Ui.Text : Ui.Muted;
        AccCardsBtn.Foreground = rows ? Ui.Muted : Ui.Text;
        var pick = AccViewIndex(_s.AccountsView);
        if (AccViewBox.SelectedIndex != pick) { var was = _uiLock; _uiLock = true; AccViewBox.SelectedIndex = pick; _uiLock = was; }
    }

    /// <summary>The view button flips what shows now (picked or by itself), and the pick is remembered.</summary>
    void AccView_Click(object sender, RoutedEventArgs e)
    {
        _s.AccountsView = (sender as FrameworkElement)?.Tag as string ?? (ShowRows(_accounts.Count, _s.AccountsView) ? "cards" : "rows");
        SaveSettings();
        ApplyAccountView();
    }

    /// <summary>"Ready first" (many accounts): ready now, then in cooldown (the one ending first on top), then out of rotation, then banned.</summary>
    public static int ReadyRank(AccountItem a) => a.HasVac || a.HasGameBan ? 3 : !a.InRotation ? 2 : a.InCooldown ? 1 : 0;

    /// <summary>
    /// "No accounts yet" shows only when the list has nothing to show (with the only account hidden and Show hidden
    /// on, the account came back under the empty panel and its Add account button).
    /// </summary>
    public static bool AccEmptyShows(int accounts, bool showHidden, int hiddenShown) => accounts == 0 && !(showHidden && hiddenShown > 0);

    void ApplyAccountFilter()
    {
        var q = AccSearch.Text.Trim();
        IEnumerable<AccountItem> list = _showHidden ? _accounts.Concat(_accHiddenItems) : _accounts;
        if (q.Length > 0)
            list = list.Where(a => (a.Name ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (a.Login ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                || (a.Note ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (a.Tags ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || a.SteamId.Contains(q));
        if (FReady.IsChecked == true) list = list.Where(a => a.Usable);
        if (FFav.IsChecked == true) list = list.Where(a => a.Favorite);
        if (FClean.IsChecked == true) list = list.Where(a => a.Clean);
        if (FBan.IsChecked == true) list = list.Where(a => a.HasVac || a.HasGameBan || a.HasTradeBan || a.HasCommunityBan);
        if (FCool.IsChecked == true) list = list.Where(a => a.InCooldown);
        if (FOut.IsChecked == true) list = list.Where(a => !a.InRotation);
        list = DropFiltered(list);   // the weekly drops link: marked, not marked, reminder on (MainWindow.Drops.cs)

        var ordered = list.OrderByDescending(a => a.Favorite);
        ordered = _s.AccountSort switch
        {
            "name" => ordered.ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            "clean" => ordered.ThenByDescending(a => a.Clean).ThenBy(a => a.InCooldown).ThenBy(a => a.Name),
            "hours" => ordered.ThenByDescending(a => a.Meta.Profile?.Cs2Hours ?? -1),
            "ready" => ordered.ThenBy(ReadyRank).ThenBy(a => a.InCooldown ? a.Meta.CooldownUntil : null).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => ordered.ThenByDescending(a => a.Meta.LastUsed ?? DateTimeOffset.FromUnixTimeSeconds(a.Local.Timestamp).LocalDateTime),
        };
        var sorted = ordered.ToList();
        var byId = sorted.GroupBy(a => a.SteamId).ToDictionary(g => g.Key, g => g.First());
        var ids = StableOrder(_accShown.Select(a => a.SteamId).ToList(), sorted.Select(a => a.SteamId).ToList(), keep: PageAccounts.IsVisible && !_accResort);
        _accResort = false;
        // With many accounts the page lagged on each visit: only what changed moves, so a visit no longer builds every card again
        SyncList(_accShown, ids.Select(id => byId[id]).ToList());
        SyncCardRows();
        var bans = _accounts.Count(a => a.HasVac || a.HasGameBan);
        var hid = HiddenCountText(_accHidden, _showHidden ? _accShown.Count(a => a.Meta.Hidden) : 0);
        // Shown hidden ones (Show hidden) are counted in "1 hidden", not in "7 of 7"
        var core = _accounts.Count == 0 ? "" : Loc.F("{0} of {1}", _accShown.Count(a => !a.Meta.Hidden), _accounts.Count) + (bans > 0 ? " · " + Loc.F("{0} banned", bans) : "");
        AccCount.Text = string.Join(" · ", new[] { core, hid }.Where(s => !string.IsNullOrEmpty(s)));
        AccCount.ToolTip = _accHidden > 0
            ? (core.Length > 0 ? core + "\n" : "") + Loc.F("{0} hidden.", _accHidden) + " " + HiddenBtnTip(_showHidden)
            : (core.Length > 0 ? core : null);
        AccUnhideBtn.Visibility = ShowUnhide(_accHidden) ? Visibility.Visible : Visibility.Hidden;   // the place stays
        AccUnhideShow.Visibility = _showHidden ? Visibility.Hidden : Visibility.Visible;
        AccUnhideHide.Visibility = _showHidden ? Visibility.Visible : Visibility.Hidden;
        System.Windows.Automation.AutomationProperties.SetName(AccUnhideBtn, HiddenBtnText(_showHidden));
        AccUnhideBtn.ToolTip = HiddenBtnTip(_showHidden);
        AccountsEmpty.Visibility = AccEmptyShows(_accounts.Count, _showHidden, _accHiddenItems.Count) ? Visibility.Visible : Visibility.Collapsed;
        // the search or a filter hid every account: said, so an empty list doesn't look like the accounts were lost
        var narrowed = q.Length > 0 || new[] { FReady, FFav, FClean, FBan, FCool, FOut }.Any(f => f.IsChecked == true) || _dropFilter != DropFilter.All;
        AccNoMatch.Visibility = NoMatch(narrowed ? "x" : "", _accounts.Count, _accShown.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        if (_s.AccountsView == null) ApplyAccountView();   // by itself, the view follows the number of accounts
        ShowAccHead();
        UpdateQuickInfo();
    }

    /// <summary>The table's head (Drop, Rotation): only in the table with accounts on it, Drop only with Show weekly drops on.</summary>
    public static (bool Head, bool Drop) AccHeadShows(bool rows, int shown, bool dropsShown) => (rows && shown > 0, rows && shown > 0 && dropsShown);

    void ShowAccHead()
    {
        var (head, drop) = AccHeadShows(!_accCards, _accShown.Count, _s?.DropsShown != false);
        AccHead.Visibility = head ? Visibility.Visible : Visibility.Collapsed;
        AccHeadDrop.Visibility = drop ? Visibility.Visible : Visibility.Hidden;
    }

    // ------------------------------------------------------------ Quick switch

    /// <summary>When Steam last didn't log in to an account (by SteamID64), in this run of the app.</summary>
    readonly Dictionary<string, DateTime> _loginFailedAt = new();

    /// <summary>The login to an account failed in the last 30 minutes: Next account tries the others first.</summary>
    public static bool LoginFailedLately(DateTime? failedAt, DateTime now) => failedAt is DateTime f && AppClock.Within(f, now, TimeSpan.FromMinutes(30));

    /// <summary>The next account in the rotation: not skipped, no cooldown or ban (nor banned by that server), least recently used.</summary>
    AccountItem NextQuick(ServerItem server = null)
    {
        // The account Steam is on now, as the ban marks see it: the Active flag can be a few seconds behind a login
        var active = ActiveAccount()?.SteamId ?? _accounts.FirstOrDefault(a => a.Active)?.SteamId;
        var now = DateTime.Now;
        return _accounts.Where(a => a.Usable && a.SteamId != active && a.BanFor(server?.Key, server?.ServerName, server?.Network) == null)
            // One whose login just failed goes after the others: it kept its old LastUsed, so every Next account picked it again
            .OrderBy(a => LoginFailedLately(_loginFailedAt.TryGetValue(a.SteamId ?? "", out var f) ? f : null, now))
            .ThenBy(a => a.Meta.LastUsed ?? DateTime.MinValue)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .FirstOrDefault();
    }

    void UpdateQuickInfo()
    {
        // One name, whatever the steps (docs/DESIGN.md): Next account. What a click runs is said next to it, in the menu's line of
        // steps and the tooltip (NextLine): a step Settings has on but that can't run now is struck through, with why.
        var c = QuickChoice;
        var ipOff = NextIpOffWhy(c);
        if (ipOff != null) c = c with { Ip = false };
        // The same pick as the click: with the rejoin step, an account banned on the last server is skipped there too. Only a server
        // you were just on is rejoined (LastServerRecent): one from an earlier game is "no server to rejoin" on the line.
        var recent = c.Rejoin && LastServerRecent;
        var next = c.Account ? NextQuick(recent ? _servers.FirstOrDefault(x => x.Key == _s.LastServer) : null) : null;
        var pool = _accounts.Count(a => a.Usable);
        var who = c.Account ? next?.Name : null;
        var rejoin = recent && _s.LastServer != null && _servers.Any(x => x.Key == _s.LastServer);
        // The main one: Next account with the account it logs in to (the target, in the accent; never "Log in to", which read as
        // signing in to Steam). With fewer than two accounts or no account step, Change IP & rejoin
        var main = QuickMain(_accounts.Count, c.Account, _s.Parts);
        SideQuickLabel.Text = Loc.T(main == QuickAction.Next ? "Next account" : "Change IP & rejoin");
        SideQuickNext.Text = main == QuickAction.Next && who != null ? ShortName(who) : "";
        SideQuickNext.Visibility = SideQuickNext.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        QuickBtn.Content = Loc.T("Next account") + (who == null ? "" : " · " + ShortName(who));
        // The name for the top bar while it runs, the Log and the notification area's menu: always the same
        _quickName = Loc.T("Next account");
        _quickWho = who;
        QuickPill.Visibility = main == QuickAction.None ? Visibility.Collapsed : Visibility.Visible;
        QuickBtn.Visibility = c.Account && _accounts.Count >= 2 && QuickShown(_s.Parts, c) ? Visibility.Visible : Visibility.Collapsed;
        // Always clickable: a click that can't run says why, instead of a grey button that doesn't answer.
        var line = NextLine(SwitchChoice.Ip && _s.Parts.Phone, ipOff, c.Account, who, _accounts.Count, c.Rejoin, rejoin);
        var tip = Loc.T("Next account") + (who == null ? "" : " " + who) + ": " + line.Plain
            + (c.Account ? "\n" + Loc.F("{0} in the rotation (no cooldown or ban).", Fmt.Count(pool, "account")) : "")
            + "\n" + Loc.F("Pick the steps in Settings > Quick actions and keys > Next account. Shortcut anywhere, even in game: {0}.", _s.HotkeySwitch);
        QuickBtn.ToolTip = tip;
        SideQuick.ToolTip = main == QuickAction.Next ? tip : Loc.T("Change IP & rejoin") + ": " + RejoinLineNow().Plain;
        ShowQuickMenu(line);
        ShowAccInUse();
        UpdateJumpList();   // its Next account and recent accounts follow the same list

        ApplyServerBans();   // the ban marks on Servers follow the account in use
    }

    /// <summary>The account's name on the button: at most 10 letters, cut by what you see (an emoji is never cut in half).</summary>
    public static string ShortName(string who)
    {
        var s = new System.Globalization.StringInfo(who);
        return s.LengthInTextElements > 10 ? s.SubstringByTextElements(0, 9) + "…" : who;
    }

    /// <summary>The command's one name, "Next account" (translated), for the top bar while it runs and the Log.</summary>
    string _quickName = Loc.T("Next account");

    /// <summary>The account Next account logs in to now, or null (the notification area's menu shows it after the name).</summary>
    string _quickWho;

    async void Quick_Click(object sender, RoutedEventArgs e) => await QuickSwitch("Next account");

    /// <summary>
    /// The one switch, with the steps picked in Settings (by default: new IP, next account, back to the last server). It runs under its
    /// one name, so the top bar and the Log say "Next account" whatever the steps. True when every step it ran got there (an
    /// automation counts the false ones as failures).
    /// </summary>
    Task<bool> QuickSwitch(string from)
    {
        UpdateQuickInfo();
        var steps = QuickChoice;
        return RunCommand(_quickName, Loc.T("starting…"), () => OtherGamesFirst(from, steps.Account,
            () => RunSwitch(steps, from, ipLeftOut: SwitchChoice.Ip && !steps.Ip ? IpLeftOutWhy : null, recentOnly: true)));
    }

    /// <summary>
    /// A switch with an account step (Next account, the rejoin after a ban): Dota 2 or Deadlock, which close with Steam, are asked
    /// about (or, in an automation, nothing runs) before the IP changes, not after it. The switch inside doesn't ask again for the
    /// games you said yes to (an automation is never told yes).
    /// </summary>
    async Task<bool> OtherGamesFirst(string from, bool account, Func<Task<bool>> run)
    {
        var asked = account && !_demo;
        if (asked && !await OtherGamesMayClose(from)) return false;
        _otherGamesOk.Value = OtherGamesAccepted(asked, _autoStep.Value, Steam.OtherGamesOpen());
        return await run();
    }

    /// <summary>
    /// The games a Next account counts as said yes to (<see cref="_otherGamesOk"/>): the ones open when it asked. Null when it didn't
    /// ask (no account step: the Restart Steam of its rejoin asks then) or in an automation (never told yes).
    /// </summary>
    public static string OtherGamesAccepted(bool asked, bool automation, IReadOnlyCollection<string> open) =>
        asked && !automation ? string.Join(",", open) : null;

    /// <summary>The games a Next account already asked you about (and you said yes): the switch inside it doesn't ask again.</summary>
    readonly AsyncLocal<string> _otherGamesOk = new();

    /// <summary>The account quick switch would use now (also for Switch), or null with the reason shown.</summary>
    AccountItem PickQuick(ServerItem server = null)
    {
        if (_accounts.Count < 2) { Toast(Loc.T("Switching account needs at least 2 saved accounts. Add one on Accounts."), false); return null; }
        var next = NextQuick(server);
        var skipped = _accounts.Where(a => !a.Usable).Select(a =>
            $"{a.Name} ({(a.Excluded ? "not in rotation" : a.InCooldown ? "cooldown" : "ban")})").ToList();   // Log only
        if (skipped.Count > 0) Log.Info("Left out of the rotation: " + string.Join(", ", skipped));
        if (next == null) { Toast(NoNextAccountText(server?.Title), false); return null; }
        if (next.Meta.ExcludeQuick) { Log.Error("Picked an account that is not in rotation; cancelled."); return null; }
        return next;
    }

    void AccToggleQuick_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        // A hidden account is out of the rotation by being hidden; its box and menu line are off, and a click that still gets
        // here (a keyboard, an old menu) changes nothing, so Show in list brings it back as it was
        if (!a.RotationEditable) { a.RefreshAll(); return; }
        a.Meta.ExcludeQuick = !a.Meta.ExcludeQuick;
        a.RefreshAll();
        SaveAccounts();
        ApplyAccountFilter();
        Toast(a.Excluded ? Loc.F("{0} is out of the rotation now.", a.Name) : Loc.F("{0} is back in the rotation.", a.Name), true);
    }

    static AccountItem Acc(object sender) => (sender as FrameworkElement)?.DataContext as AccountItem;

    /// <summary>
    /// ⋯ on an account (card or row): the account's own right-click menu (AccMenu, on the card's border), opened under the button.
    /// The same menu and the same items, so the two ways never drift apart.
    /// </summary>
    void AccMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || MenuHolder(b) is not FrameworkElement holder || holder.ContextMenu is not ContextMenu m) return;
        m.DataContext = b.DataContext;
        m.PlacementTarget = b;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    /// <summary>The nearest element above <paramref name="d"/> that has a right-click menu (the account's card or row).</summary>
    static FrameworkElement MenuHolder(DependencyObject d)
    {
        for (var p = VisualTreeHelper.GetParent(d); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is FrameworkElement { ContextMenu: not null } f) return f;
        return null;
    }

    async void AccSwitch_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a) await RunCommand(Loc.T("Log in"), Loc.F("logging in to {0}…", a.Name), () => SwitchTo(a, OptCs2.IsChecked == true)); }
    async void AccSwitchCs2_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a) await RunCommand(Loc.T("Log in"), Loc.F("logging in to {0}…", a.Name), () => SwitchTo(a, true)); }

    /// <summary>Logs in to the account (closing CS2 first). True if Steam was started on it.</summary>
    async Task<bool> SwitchTo(AccountItem a, bool cs2, bool ask = true, bool openWith = true)
    {
        if (_switching) return false;
        if (_demo)
        {
            foreach (var x in _accounts) x.Active = x == a;
            a.Meta.LastUsed = DateTime.Now;
            UpdateQuickInfo();
            Toast(Loc.F("Demo: logging in to {0}.", a.Name), true);
            return true;
        }
        // Before CS2 is closed for it: a switch Steam won't let happen closes nothing
        if (SwitchProblem(a) is string cant) { Log.Warn("Account switch: " + Loc.En(cant)); Toast(cant, Tone.Error); return false; }
        // Dota 2 or Deadlock close with Steam: asked even when the switch doesn't ask about CS2 (Next account), never by an automation
        if (!await OtherGamesMayClose($"Account switch to {a.Name}")) return false;
        if (Steam.Cs2Running)
        {
            if (ask && !await Ask(Loc.T("CS2 is open"), Loc.F("CS2 and Steam have to close to log in to {0}. Continue?", a.Name), Loc.T("Close and log in"))) return false;
            // Closed only now: a declined switch hides no crash, and a long wait on the dialog doesn't make this exit one
            await _cs2.Close("the account switch");
            // Right after CS2 closes Steam is busy (Cloud sync) and may not close cleanly; a Steam closed the hard way logs back in to
            // the old account. A moment first.
            await Task.Delay(3000);
        }
        _switching = true;
        SlotTells("another account was logged in after the wait started");
        a.Busy = true;
        Step(Loc.F("logging in to {0}…", a.Name));
        Toast(Loc.F("Logging in to {0}…", a.Name), true);
        try
        {
            // Without CS2 locked to the phone connection, the game only opens with confirmed protection. With protection off there is no
            // lock at all (the CS2 lock option does nothing then), so it opens only on the home connection on purpose. Said once logged in.
            string noCs2 = null;
            if (cs2 && !OpensCs2OnLogin(_protOn, _s.LockCs2, OnHome, _last?.Egress != null, _distrust))
            {
                cs2 = false;
                noCs2 = _protOn ? Loc.T("the phone isn't connected (or not trusted yet) and CS2 is not locked to it") : Loc.T("protection is off");
            }
            ConfigsBeforeLogin(a);   // CS2 config copied in, while CS2 is closed (Configs page)
            // Steam first, CS2 only once Steam is really on this account: today's client can come up on another one.
            Steam.LoginState state;
            string other;
            for (var attempt = 1; ; attempt++)
            {
                // The app is closing (or Windows is signing out): Steam isn't closed for a switch the app won't be there to finish
                if (ClosingStopsSwitch(_closingDone, _sessionEnding)) { Log.Info($"Account switch to {a.Name} stopped: the app is closing."); return false; }
                // Steam is closed from here until SwitchTo opens it again: closing the app waits for that (FinishSwitchThenClose)
                var steamStep = Steam.SwitchTo(a.Login, a.SteamId, _s.SteamOffline, _s.SteamSilent ? "-silent" : "", WhileSteamClosed);
                _steamSwitch = steamStep;
                _steamStepWhat = null;
                long stamp;
                try { stamp = await steamStep; }
                finally { if (_steamSwitch == steamStep) _steamSwitch = null; }
                Step(Loc.F("waiting for Steam to log in to {0}…", a.Name));
                (state, other) = await Steam.WaitForLogin(a.SteamId, stamp, TimeSpan.FromSeconds(30));
                Diag.Write("account", new { steamId = a.SteamId, cs2, offline = _s.SteamOffline, login = state.ToString(), other, attempt });
                if (!Steam.RetrySwitch(state, attempt)) break;
                Log.Info($"Steam came up on another account instead of {a.Name}: trying once more.");
                Step(Loc.F("Steam took another account, logging in to {0} again…", a.Name));
            }
            if (state != Steam.LoginState.Target)
            {
                var got = _accounts.FirstOrDefault(x => x.SteamId == other);
                var msg = state == Steam.LoginState.Other
                    ? Loc.F("Steam logged in to {0} instead of {1}. Log in to {1} once in Steam with Remember me, then switch again.", got?.Name ?? Loc.T("another account"), a.Name)
                    : Loc.F("Steam didn't log in to {0} within 30 s. If Steam asks for the password, log in once with Remember me, then switch again.", a.Name);
                Log.Warn(Loc.En(msg) + (cs2 ? " CS2 wasn't opened." : ""));
                Toast(msg, Tone.Error);
                if (a.SteamId != null) _loginFailedAt[a.SteamId] = DateTime.Now;
                if (got != null) { foreach (var x in _accounts) x.Active = x == got; UpdateQuickInfo(); }
                return false;
            }
            // Logged in while the app closes (it let the switch open Steam first): CS2 isn't opened with nothing left to protect it
            if (cs2 && ClosingStopsSwitch(_closingDone, _sessionEnding)) { cs2 = false; Log.Info("CS2 wasn't opened after the switch: the app is closing."); }
            if (noCs2 != null) Toast(Loc.F("Logged in to {0}. CS2 wasn't opened: {1}.", a.Name, noCs2), false);
            if (cs2) Steam.Launch(Cs2Launch.SteamArgs);
            if (cs2 && openWith) OpenWithCs2();
            // A switch you started here, with no CS2 to open: Steam's window came up in front, the app goes back on top.
            if (!cs2 && ask) _ = BackToFront();
            a.Meta.LastUsed = DateTime.Now;
            if (a.SteamId != null) _loginFailedAt.Remove(a.SteamId);
            SaveAccounts();
            Log.Ok($"Switched to {a.Name}" + SwitchedTail(cs2, noCs2 == null ? null : Loc.En(noCs2)));
            foreach (var x in _accounts) x.Active = x == a;
            UpdateQuickInfo();
            WentWell("firstacc");   // 1.2.0: the first switch for the stats; the star request waits while CS2 opens
            _ = Task.Delay(8000).ContinueWith(_ => Dispatcher.Invoke(() =>
            {
                var active = Steam.InUseSteamId();
                if (active != null) foreach (var x in _accounts) x.Active = x.SteamId == active;
                ShowAccInUse();
                ApplyServerBans();
            }));
            return true;
        }
        catch (Exception ex) { Log.Error("Account switch: " + Loc.En(ex.Message)); Toast(SwitchErrorText(ex), Tone.Error); return false; }
        finally { a.Busy = false; _switching = false; UpdateQuickInfo(); }
    }

    /// <summary>Next account with none to pick: why, then how to have one (it only said why).</summary>
    public static string NoNextAccountText(string server) =>
        (server == null ? Loc.T("No account to switch to: all are out of rotation, on cooldown or banned.")
            : Loc.F("No account left for {0}: the others are out of rotation, on cooldown or banned (also by this server's community).", server))
        + " " + Loc.T("Tick In rotation on an account in Accounts, or add another one.");

    /// <summary>
    /// A switch that threw. Steam's account file that couldn't be opened or written is almost always held by Steam or another program
    /// (it was Windows' words alone, in English); anything else gets the step after it.
    /// </summary>
    public static string SwitchErrorText(Exception ex) => ex is IOException or UnauthorizedAccessException
        ? Loc.F("Couldn't change Steam's account file: {0} Close Steam and any program using its folder, then try again.", EndSentence(ex.Message))
        : Loc.F("{0} Try again. The Log has the details.", EndSentence(Loc.T(ex.Message)));

    /// <summary>
    /// The end of the Log's "Switched to" line: CS2 opening, or why CS2 that was asked for wasn't opened (the toast said it, the Log
    /// didn't, so a Next account with CS2 left closed read as a failure with no reason). <paramref name="noCs2En"/> in English.
    /// </summary>
    public static string SwitchedTail(bool cs2, string noCs2En) => cs2 ? " (CS2 opening)." : noCs2En != null ? $". CS2 wasn't opened: {noCs2En}." : ".";

    /// <summary>
    /// Log in opens CS2: on the home connection on purpose (No phone, or protection off with the option), or with protection on and CS2
    /// locked to the phone or the phone connected and trusted. Protection off without the option: no, the CS2 lock isn't running then.
    /// </summary>
    public static bool OpensCs2OnLogin(bool protOn, bool lockCs2, bool onHome, bool egress, bool distrust) =>
        onHome || protOn && (lockCs2 || egress && !distrust);

    public enum OtherGamesStep { Go, Ask, Refuse }

    /// <summary>
    /// Closing Steam with Dota 2 or Deadlock open (<paramref name="open"/> of them): none, go on; from you (a click, a hotkey, Next
    /// account), asked first, as with CS2; from an automation's step, never: the game stays open and nothing closes.
    /// </summary>
    public static OtherGamesStep OtherGamesWhen(int open, bool automation) => open == 0 ? OtherGamesStep.Go : automation ? OtherGamesStep.Refuse : OtherGamesStep.Ask;

    /// <summary>
    /// Before the app closes Steam (account switch, Add account, Restart Steam): Dota 2 or Deadlock open close with it. True when Steam
    /// may close. <paramref name="what"/>: what didn't happen, for the Log (English).
    /// </summary>
    async Task<bool> OtherGamesMayClose(string what)
    {
        var open = Steam.OtherGamesOpen();
        // Asked at the start of Next account, and the answer was yes: not again for the switch inside it (a game opened since: asked)
        if (open.Count > 0 && _otherGamesOk.Value == string.Join(",", open)) return true;
        var names = string.Join(Loc.T(" and "), open);
        switch (OtherGamesWhen(open.Count, _autoStep.Value))
        {
            case OtherGamesStep.Go: return true;
            case OtherGamesStep.Refuse:
                Log.Warn($"{what}: {string.Join(" and ", open)} is open, so Steam wasn't closed (an automation never closes the game).");
                Toast(Loc.F("{0} is open, so Steam wasn't closed: an automation never closes the game. Close {0} first.", names), Tone.Error);
                return false;
            default:
                if (await Ask(Loc.F("{0} is open", names), Loc.F("Steam has to close for this, and {0} closes with it: in a match, you leave it. Continue?", names), Loc.T("Close Steam"))) return true;
                Log.Info($"{what}: not done, {string.Join(" and ", open)} stays open.");
                return false;
        }
    }

    /// <summary>Why Steam can't switch to <paramref name="a"/> now (null = it can), asked before anything is closed or changed for it.</summary>
    static string SwitchProblem(AccountItem a)
    {
        try { return Loc.T(Steam.SwitchProblem(a.SteamId)); }
        catch (Exception ex) { return Loc.T("The account wasn't changed: ") + ex.Message; }
    }

    /// <summary>Steam opens its window a moment after it logs in: the app waits for that, then comes back in front (not when minimized).</summary>
    async Task BackToFront()
    {
        await Task.Delay(2500);
        if (WindowState == WindowState.Minimized || !IsVisible) return;
        Activate();
        Topmost = true;    // Windows only lets a window come forward this way when it isn't the active one
        Topmost = false;
        Focus();
    }

    async void AccAdd_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) return;
        if (!await Ask(Loc.T("Add account"), Loc.T("Steam will close and open on the login screen. Log in with the new account and check \"Remember me\". Then come back here and it shows up in the list."), Loc.T("Open login"))) return;
        if (!await OtherGamesMayClose("Add account")) return;
        // Steam is closed from here until it opens on the login screen: closing the app waits for that (FinishSwitchThenClose)
        if (SteamStepBegins("Add account") is not { } held) return;
        // Steam takes 5 to 15 s to close and open on its login screen: the button says so meanwhile
        try { using (Busy(sender, "Opening Steam…")) await Steam.AddNew(WhileSteamClosed); WaitForNewAccount(); }
        catch (Exception ex) { Toast(ex.Message, false); }
        finally { SteamStepEnds(held); }
    }

    async void WaitForNewAccount()
    {
        // By SteamID, not by count: old hidden entries in accounts.json (Steam no longer has them) made the count never go up
        var before = _accounts.Select(a => a.SteamId).ToHashSet();
        for (var i = 0; i < 60; i++)
        {
            await Task.Delay(5000);
            if (!_accounts.All(a => before.Contains(a.SteamId))) return;   // the tick found it already (and said so)
            List<LocalAccount> disk;
            try { disk = Steam.ReadAccounts(); } catch { continue; }
            if (disk.Any(a => !before.Contains(a.SteamId) && !AccHiddenId(a.SteamId)))
            {
                LoadAccounts(disk);
                LaunchOptionsForNewAccounts(_accounts.Select(a => a.SteamId).Where(id => !before.Contains(id)));
                _accResort = true;
                ApplyAccountFilter();
                Toast(Loc.T("New account added."), true);
                return;
            }
        }
    }

    async void AccRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAccounts(_accounts.ToList());

    async void AccRefreshOne_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a) await RefreshAccounts(new() { a }); }

    async Task RefreshAccounts(List<AccountItem> list)
    {
        if (_demo || _refreshingAcc || list.Count == 0) return;
        _refreshingAcc = true;
        AccRefreshBtn.IsEnabled = false;
        var errors = 0;
        try
        {
            for (var i = 0; i < list.Count; i++)
            {
                var a = list[i];
                AccChecking.Text = CheckingText(i + 1, list.Count);
                try
                {
                    var oldUrl = a.Meta.Profile?.AvatarUrl;
                    var p = await Steam.FetchProfile(a.SteamId, _s.SteamApiKey);
                    a.Meta.Profile = p;
                    if (p.AvatarUrl != null && (p.AvatarUrl != oldUrl || a.Meta.AvatarPath == null || !File.Exists(a.Meta.AvatarPath)))
                    {
                        try { a.Meta.AvatarPath = await Steam.DownloadAvatar(a.SteamId, p.AvatarUrl); } catch { }
                    }
                    a.LoadAvatar();
                    a.RefreshAll();
                    if (p.VacBans > 0 || p.GameBans > 0) Log.Warn($"{a.Name}: {p.VacBans} VAC, {Fmt.CountEn(p.GameBans, "game ban")}.");
                }
                catch (Exception ex) { errors++; Log.Warn($"Couldn't refresh {a.Name}'s profile: {ex.Message}"); }   // the name between fixed words: Report hides it after the account is gone
                if (i % 5 == 4) SaveAccounts();
                if (i < list.Count - 1) await Task.Delay(1100);
            }
            SaveAccounts();
            ApplyAccountFilter();
            Toast(errors == 0 ? Loc.F("{0} refreshed.", Fmt.Count(list.Count, "account")) : Loc.F("Refreshed, with {0}. Steam may be rate limiting requests: try again in a minute.", Fmt.Count(errors, "error")), errors == 0);
        }
        finally
        {
            _refreshingAcc = false;
            AccRefreshBtn.IsEnabled = true;
            AccChecking.Text = "";
        }
    }

    /// <summary>The title's line while Refresh runs: " · Checking 2/4…" after "4 of 4" (on the Refresh button it
    /// doubled the button's width and pushed the filters onto a second line).</summary>
    public static string CheckingText(int n, int of) => " · " + Loc.F("Checking {0}/{1}…", n, of);

    void AccProfile_Click(object sender, RoutedEventArgs e) => OpenUrl(Acc(sender), "https://steamcommunity.com/profiles/{0}");
    void AccLeetify_Click(object sender, RoutedEventArgs e) => OpenUrl(Acc(sender), "https://leetify.com/app/profile/{0}");
    void AccCsstats_Click(object sender, RoutedEventArgs e) => OpenUrl(Acc(sender), "https://csstats.gg/player/{0}");

    static void OpenUrl(AccountItem a, string fmt)
    {
        if (a == null) return;
        OpenUrl(string.Format(fmt, a.SteamId));
    }

    // A clipboard another program holds throws: said, like the other copies, instead of only in the Log
    void AccCopyId_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a) Copy(a.SteamId, Loc.T("SteamID64 copied.")); }
    void AccCopyLink_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a && PlayerFlags.ProfileLink(a.SteamId) is string link) Copy(link, Loc.T("Profile link copied.")); }

    /// <summary>The profile links of the accounts the list shows now (search, filter, Show hidden pick them), one per line, in its order.</summary>
    void AccCopyLinks_Click(object sender, RoutedEventArgs e)
    {
        var ids = _accShown.Select(a => a.SteamId).ToList();
        var text = PlayerFlags.ProfileLinks(ids);
        if (text.Length == 0) { Toast(Loc.T("No accounts on the list."), false); return; }
        Copy(text, AccLinksCopiedText(text.Split(Environment.NewLine).Length));
    }

    public static string AccLinksCopiedText(int n) => n == 1 ? Loc.T("1 profile link copied.") : Loc.F("{0} profile links copied, one per line.", n);
    void AccCopyFriendCode_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a || Steam.Cs2FriendCode(a.SteamId) is not string code) return;
        Copy(code, Loc.F("CS2 friend code copied ({0}). In CS2: Friends > Add a friend.", code));
    }
    void AccCopyLogin_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a) Copy(a.Login ?? "", Loc.T("Username copied.")); }

    async void AccCooldown_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a || sender is not MenuItem mi) return;
        var minutes = int.Parse((string)mi.CommandParameter);
        if (minutes < 0) await AskCooldown(a);
        else SetCooldown(a, minutes);
    }

    /// <summary>Asks how much of the cooldown is left (d, h, m) and sets it.</summary>
    async Task AskCooldown(AccountItem a)
    {
        DialogInput.Text = "";
        DialogInput.Tag = Loc.T("E.g. 21h, 3d, 90m, 2d 12h");
        if (!await Ask(Loc.F("Cooldown for {0}", a.Name), Loc.T("How much time is left? Use d (days), h (hours) and m (minutes)."), Loc.T("Set"), Loc.T("Cancel"), inputs: 1, label1: Loc.T("Time left"))) return;
        var t = Fmt.ParseDuration(DialogInput.Text);
        if (t == null) { Toast(Loc.T("Could not read that duration. Example: 3d 4h"), false); return; }
        SetCooldown(a, (int)Math.Ceiling(t.Value.TotalMinutes));
    }

    void SetCooldown(AccountItem a, int minutes)
    {
        a.Meta.CooldownUntil = minutes == 0 ? null : DateTime.Now.AddMinutes(minutes);
        a.RefreshAll();
        SaveAccounts();
        ApplyAccountFilter();
        Toast(minutes == 0 ? Loc.F("Cooldown cleared for {0}.", a.Name) : Loc.F("{0}: cooldown until {1}.", a.Name, Fmt.When(a.Meta.CooldownUntil)), true);
    }

    void AccClearBans_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a || !a.HasServerBans) return;
        a.Meta.ServerBans = null;
        a.RefreshAll();
        SaveAccounts();
        ApplyServerBans();
        UpdateQuickInfo();
        Toast(Loc.F("Server bans cleared for {0}.", a.Name), true);
    }

    void AccFav_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        a.Favorite = !a.Favorite;
        SaveAccounts();
        ApplyAccountFilter();
    }

    async void AccNote_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        DialogInput.Text = a.Meta.Note ?? "";
        DialogInput.Tag = Loc.T("E.g. main account, premier 15k");
        DialogInput2.Text = a.Meta.Tags ?? "";
        DialogInput2.Tag = Loc.T("E.g. main, faceit");
        if (!await Ask(Loc.F("Note for {0}", a.Name), Loc.T("Stays on this PC only. Search looks here too."), Loc.T("Save"), Loc.T("Cancel"), inputs: 2, label1: Loc.T("Note"), label2: Loc.T("Tags (comma separated)"))) return;
        // Cut to what a backup restores (SettingsBackup.Inspect): a longer note made the restore refuse every account's notes
        a.Meta.Note = string.IsNullOrWhiteSpace(DialogInput.Text) ? null : PlainText.Cut(DialogInput.Text.Trim(), SettingsBackup.MaxAccountNote).TrimEnd();
        a.Meta.Tags = string.IsNullOrWhiteSpace(DialogInput2.Text) ? null : PlainText.Cut(DialogInput2.Text.Trim(), SettingsBackup.MaxAccountTags).TrimEnd();
        a.RefreshAll();
        SaveAccounts();
    }

    void AccHide_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        if (a.Meta.Hidden)
        {
            // On the list only because Show hidden is on: Show in list keeps it there for good (rotation, Configs, Profiles again)
            a.Meta.Hidden = false;
            _accHiddenItems.Remove(a);
            if (!_accounts.Contains(a)) _accounts.Add(a);
            _accHidden = Math.Max(0, _accHidden - 1);
            if (_accHidden == 0) _showHidden = false;
            Toast(Loc.F("{0} is back on the list.", a.Name), true);
        }
        else
        {
            a.Meta.Hidden = true;
            _accounts.Remove(a);
            if (!_accHiddenItems.Contains(a)) _accHiddenItems.Add(a);
            _accHidden++;
            Toast(Loc.F("{0} hidden. Show hidden, next to Refresh, shows the hidden accounts.", a.Name), true);
        }
        a.RefreshAll();
        SaveAccounts();
        AccountsEmptyText.Text = AccEmptyText();
        ApplyAccountFilter();
    }

    /// <summary>beta.12 (App layout): Show hidden sits in the Accounts list bar and only shows while some accounts are hidden.</summary>
    public static bool ShowUnhide(int hidden) => hidden > 0;

    /// <summary>
    /// The hidden part of "3 of 3 · 1 hidden". With Show hidden on, the hidden cards on the list are said to be
    /// there ("1 hidden on the list"), so 4 cards under "3 of 3" add up; a filter that leaves some out says how many of them.
    /// </summary>
    public static string HiddenCountText(int hidden, int shownHidden) =>
        hidden <= 0 ? null
        : shownHidden <= 0 ? Loc.F("{0} hidden", hidden)
        : shownHidden >= hidden ? Loc.F("{0} hidden on the list", hidden)
        : Loc.F("{0} of {1} hidden on the list", shownHidden, hidden);

    /// <summary>One button that switches: Show hidden puts the hidden accounts on the list (dimmed), Hide hidden takes them off again.</summary>
    public static string HiddenBtnText(bool showing) => showing ? Loc.T("Hide hidden") : Loc.T("Show hidden");
    public static string HiddenBtnTip(bool showing) => showing
        ? Loc.T("Takes the hidden accounts off the list again. Right-click one > Show in list to keep it.")
        : Loc.T("Shows the hidden accounts on the list, dimmed. They stay out of the rotation. Right-click one > Show in list to keep it.");

    void ShowHidden_Click(object sender, RoutedEventArgs e)
    {
        _showHidden = !_showHidden && _accHidden > 0;
        _accResort = true;
        ApplyAccountFilter();
    }

    void AccOpt_Click(object sender, RoutedEventArgs e)
    {
        _s.LaunchCs2 = OptCs2.IsChecked == true;
        _s.SteamSilent = OptSilent.IsChecked == true;
        _s.SteamOffline = OptOffline.IsChecked == true;
        if (sender == OptStreamer) _s.StreamerMode = OptStreamer.IsChecked == true;   // the other options share this handler
        ApplyHideLogins();   // the hidden accounts too
        SaveSettings();
    }
}
