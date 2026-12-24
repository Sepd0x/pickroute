using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

// Players on the servers: flags, following a player, joining them
public partial class MainWindow
{
    readonly ObservableCollection<PlayerFlag> _flags = new();
    DateTime _profilesAt = DateTime.MinValue;
    ServerItem _followServer;

    /// <summary>The players under an open server row: as many columns of about 210 px as fit, so the chips fill the row.</summary>
    void PlayerGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.UniformGrid g || g.ActualWidth <= 0) return;
        var cols = PlayerColumns(g.ActualWidth);
        if (g.Columns != cols) g.Columns = cols;
    }

    /// <summary>Columns of player chips for a width: 210 px each plus the 6 px gap, at least one.</summary>
    public static int PlayerColumns(double width) => Math.Max(1, (int)((width + 6) / 216));

    void LoadFlags()
    {
        if (!_demo) foreach (var f in Store.Load(Paths.File("flags.json"), () => new List<PlayerFlag>()).Where(f => f != null && !string.IsNullOrWhiteSpace(f.Name))) _flags.Add(f);   // M4: [null] in the file
        _flagView = new System.Windows.Data.ListCollectionView(_flags);
        _flagView.CustomSort = PlayerFlags.Comparer(FlagSort.Newest);
        FlagList.ItemsSource = _flagView;
        // the panel opened, the window resized, or the bar over the list grew (the search from 12 flags, Select several)
        PagePanelScroll.ScrollChanged += (_, e) => { if (e.ViewportHeightChange != 0 || e.ExtentHeightChange != 0) FitFlagList(); };
        UpdateFlagsEmpty();
    }

    /// <summary>
    /// Many flags added or removed at once (Remove of the ticked ones, Undo, Import): the list in Settings lets go of them first and is
    /// made again after, with its search, label, order and place. Told one by one, a sorted view of 50 000 flags looks each one up
    /// in the whole list (minutes); made again, it sorts once.
    /// </summary>
    void ChangeFlags(Action change)
    {
        var old = _flagView;
        if (old == null) { change(); return; }
        FlagList.ItemsSource = null;
        old.DetachFromSourceCollection();
        try { change(); }
        finally
        {
            _flagView = new System.Windows.Data.ListCollectionView(_flags) { CustomSort = PlayerFlags.Comparer(_flagSort) };
            FlagList.ItemsSource = _flagView;
            ApplyFlagView();
        }
    }

    /// <summary>The flags Settings shows: all of them, or those the search finds (the list itself stays whole for the matching).</summary>
    System.Windows.Data.ListCollectionView _flagView;

    /// <summary>From this many flags Settings shows a search above the list.</summary>
    public const int FlagSearchFrom = 12;

    /// <summary>From this many flags Settings shows the order, the label filter, Followed only, Select and how many there are.</summary>
    public const int FlagToolsFrom = 2;

    /// <summary>A flag the search finds: its name, its Steam name, its label, its SteamID or its note has the text (case ignored).</summary>
    public static bool FlagMatches(PlayerFlag f, string q) => string.IsNullOrWhiteSpace(q) || PlayerFlags.Shown(f, q, null, false);

    /// <summary>"20,000 flags", or "12 of 20,000" while a search is on; numbers in the app's language, never Windows' (a German Windows gave "20.000").</summary>
    public static string FlagCountText(int shown, int total, bool searching)
    {
        string N(int n) => n.ToString("N0", Loc.Culture);
        return searching ? Loc.F("{0} of {1}", N(shown), N(total)) : Loc.F("{0} flags", N(total));
    }

    /// <summary>The link beside Page settings on Servers: "Player flags (43)", or only "Player flags" with none.</summary>
    public static string FlagsLinkText(int count) => count <= 0 ? Loc.T("Player flags") : Loc.F("Player flags ({0})", count.ToString("N0", Loc.Culture));

    void FlagsLink_Click(object sender, RoutedEventArgs e) => OpenPanelAt("servers", "Player flags");

    /// <summary>The lowest the flag list gets, so it is never a small box inside the panel.</summary>
    public const double FlagListMin = 200;

    /// <summary>
    /// How tall the flag list may get: the panel's visible height less what is over the list in its group (the title, its line, the
    /// bar), so with Player flags at the top of the panel the list fills the rest and there is no small box scrolling inside a big one.
    /// It must stay a number: the list makes only the rows on the screen, and with no limit it made all 20 000 (38 s, 2 GB).
    /// </summary>
    public static double FlagListMaxHeight(double viewport, double above)
    {
        if (double.IsNaN(viewport) || double.IsInfinity(viewport) || viewport <= 0) return 400;
        if (double.IsNaN(above) || double.IsInfinity(above) || above < 0) above = 0;
        return Math.Max(FlagListMin, Math.Floor(viewport - above - PanelGroupGap - 8));
    }

    /// <summary>The flag list's limit from the panel as it is now (after the panel or the bar over the list changes size).</summary>
    void FitFlagList()
    {
        if (FlagList == null || PagePanelScroll == null) return;
        var group = FindAncestor<HeaderedContentControl>(FlagList);
        var above = group != null && group.IsVisible && FlagList.IsVisible ? FlagList.TranslatePoint(new Point(0, 0), group).Y : 0;
        var h = FlagListMaxHeight(PagePanelScroll.ViewportHeight, above);
        if (Math.Abs(FlagList.MaxHeight - h) >= 1) FlagList.MaxHeight = h;
    }

    static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        for (d = d == null ? null : LogicalTreeHelper.GetParent(d); d != null; d = LogicalTreeHelper.GetParent(d))
            if (d is T t) return t;
        return null;
    }

    void FlagSearch_Changed(object sender, TextChangedEventArgs e) => ApplyFlagView();

    void FlagView_Changed(object sender, RoutedEventArgs e) => ApplyFlagView();

    /// <summary>The filter's lines before the labels: All labels, Followed only, Name only.</summary>
    public const int FlagFilterFixed = 3;

    /// <summary>The label the filter has picked, or null for the first lines (All labels, Followed only, Name only).</summary>
    string FlagLabelPicked => FlagLabelFilter.SelectedIndex >= FlagFilterFixed ? FlagLabelFilter.SelectedItem as string : null;

    /// <summary>The filter's second line, Followed only.</summary>
    bool FlagFollowedPicked => FlagLabelFilter.SelectedIndex == 1;

    /// <summary>The filter's third line, Name only: the flags with no Steam profile, which a new name loses.</summary>
    bool FlagNameOnlyPicked => FlagLabelFilter.SelectedIndex == 2;

    /// <summary>The search, the label, Followed only, Name only and the order on the list Settings shows (the list itself stays whole).</summary>
    void ApplyFlagView()
    {
        if (_flagView == null) return;
        var q = FlagSearch.Text;
        var label = FlagLabelPicked;
        var followed = FlagFollowedPicked;
        var nameOnly = FlagNameOnlyPicked;
        _flagView.Filter = string.IsNullOrWhiteSpace(q) && label == null && !followed && !nameOnly ? null
            : o => PlayerFlags.Shown(o as PlayerFlag, q, label, followed, nameOnly);
        var sort = Enum.TryParse<FlagSort>((FlagSortBox.SelectedItem as ComboBoxItem)?.Tag as string, out var s) ? s : FlagSort.Newest;
        if (_flagSort != sort) { _flagSort = sort; _flagView.CustomSort = PlayerFlags.Comparer(sort); }
        UpdateFlagsEmpty();
    }

    FlagSort _flagSort = FlagSort.Newest;

    /// <summary>The labels the filter offers, made again when one is added or the last of one goes (the pick stays when it still exists).</summary>
    void FillLabelFilter()
    {
        var labels = PlayerFlags.Labels(_flags);
        var now = new List<string> { Loc.T("All labels"), Loc.T("Followed only"), Loc.T("Name only (no Steam profile)") }.Concat(labels).ToList();
        if (FlagLabelFilter.ItemsSource is List<string> had && had.SequenceEqual(now)) return;
        var picked = FlagLabelPicked;
        var fixedAt = picked == null ? FlagLabelFilter.SelectedIndex : 0;
        FlagLabelFilter.SelectionChanged -= FlagView_Changed;
        FlagLabelFilter.ItemsSource = now;
        var at = picked == null ? Math.Clamp(fixedAt, 0, FlagFilterFixed - 1) : now.FindIndex(FlagFilterFixed, l => string.Equals(l, picked, StringComparison.OrdinalIgnoreCase));
        FlagLabelFilter.SelectedIndex = Math.Max(0, at);
        FlagLabelFilter.SelectionChanged += FlagView_Changed;
        if (picked != null && at < FlagFilterFixed) ApplyFlagView();   // the label it showed is gone: All labels
    }

    void SaveFlags()
    {
        if (!_demo) Store.Save(Paths.File("flags.json"), _flags.ToList());
        _seenSavedAt = AppClock.Now;   // the "last seen" times went with it
        _seenDirty = false;
        _flagIndex = null;   // a name may have changed (a new Steam name, a profile set or cleared)
        _flagView?.Refresh();   // a new label or name sorts again
        UpdateFlagsEmpty();
        ApplyFlags();
    }

    void UpdateFlagsEmpty()
    {
        FlagsEmpty.Visibility = _flags.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searching = !string.IsNullOrWhiteSpace(FlagSearch.Text) || FlagLabelFilter.SelectedIndex > 0;
        // the bar itself always shows, for ⋯ (Import with no flags yet, Export with one); the order, the label and the count from 2
        var tools = _flags.Count >= FlagToolsFrom || searching || FlagPicking ? Visibility.Visible : Visibility.Collapsed;
        FlagSortBox.Visibility = FlagLabelFilter.Visibility = FlagCount.Visibility = tools;
        FlagSearch.Visibility = _flags.Count >= FlagSearchFrom || !string.IsNullOrWhiteSpace(FlagSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
        FlagCount.Text = FlagCountText(searching && _flagView != null ? _flagView.Count : _flags.Count, _flags.Count, searching);
        FlagsLink.Content = FlagsLinkText(_flags.Count);
        FlagNoMatch.Visibility = NoMatch(searching ? "x" : "", _flags.Count, _flagView == null || _flagView.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        FillLabelFilter();
        UpdatePickBar();
    }

    List<PlayerRow> ToRows(ServerItem s, List<A2SPlayer> list)
    {
        // the name as the row shows it (hidden and direction marks out) is the one matched against the flags, which keep it the same way
        var rows = list?.Select(p => new PlayerRow { Name = p.Name, Score = p.Score, Time = p.Time, Server = s }).ToList();
        rows?.ForEach(r => r.Flag = FlagFor(r.Name));
        if (rows != null) NoteSeen(s, rows.Select(r => r.Flag));
        return rows;
    }

    // ------------------------------------------------------------ Last seen (only on this PC)

    DateTime _seenSavedAt = DateTime.MinValue;
    bool _seenDirty, _seenMoved;

    /// <summary>
    /// Flagged players on a server of your list now: each one's Last seen becomes that server. flags.json is written only now and then
    /// (<see cref="PlayerFlags.SeenSaveDue"/>), never every 30 s refresh: with 50 000 flags the file is several MB.
    /// </summary>
    void NoteSeen(ServerItem s, IEnumerable<PlayerFlag> seen)
    {
        if (s == null) return;
        var now = AppClock.Now;
        foreach (var f in seen.Where(f => f != null).Distinct())
        {
            var r = PlayerFlags.MarkSeen(f, s.Key, ServerShownName(s), now);
            if (r == 0) continue;
            _seenDirty = true;
            _seenMoved |= r == 2;
        }
        if (!_seenDirty || _demo || !PlayerFlags.SeenSaveDue(_seenMoved, _seenSavedAt, now)) return;
        _seenDirty = _seenMoved = false;
        _seenSavedAt = now;
        _ = Store.SaveInBackground(Paths.File("flags.json"), _flags.ToList());
    }

    /// <summary>A server's name as a flag keeps it: its name in your list or from the server, never only the address.</summary>
    static string ServerShownName(ServerItem s) => !string.IsNullOrWhiteSpace(s?.Label) ? s.Label.Trim() : !string.IsNullOrWhiteSpace(s?.ServerName) ? s.ServerName.Trim() : null;

    /// <summary>On closing: "last seen" times not written yet go to disk.</summary>
    void SaveSeenOnClose()
    {
        if (_seenDirty && !_demo) { _seenDirty = false; Store.Save(Paths.File("flags.json"), _flags.ToList()); }
    }

    /// <summary>
    /// The flags by name (PlayerMatch.Index), made again after the list or a flag's names change: a flag added or removed (the list's
    /// CollectionChanged) and every save (a new Steam name comes in with SaveFlags).
    /// </summary>
    Dictionary<string, PlayerFlag> _flagIndex;
    bool _flagIndexHooked;

    PlayerFlag FlagFor(string name)
    {
        if (!_flagIndexHooked) { _flagIndexHooked = true; _flags.CollectionChanged += (_, _) => _flagIndex = null; }
        _flagIndex ??= PlayerMatch.Index(_flags, f => new[] { f.Name, f.Persona });
        return PlayerMatch.Find(_flagIndex, name);
    }

    /// <summary>Matches every player on every server to the flags again (after a flag changes or a name comes from a profile).</summary>
    void ApplyFlags()
    {
        foreach (var s in _servers.Where(s => s.Players != null))
        {
            foreach (var p in s.Players) p.Flag = FlagFor(p.Name);
            s.RaiseFlags();
        }
    }

    void SrvPlayers_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ServerItem s && s.HasPlayerList) s.Expanded = !s.Expanded;
    }

    /// <summary>Double-click on the open player list must not join the server.</summary>
    static bool InPlayerList(DependencyObject d)
    {
        while (d != null && d is not ListBoxItem)
        {
            if (d is FrameworkElement { Tag: "players" }) return true;
            d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    // ------------------------------------------------------------ Flags (right-click a player)

    static PlayerRow Pl(object sender) => (sender as FrameworkElement)?.DataContext as PlayerRow;

    void PlayerStaff_Click(object sender, RoutedEventArgs e) => QuickFlagSaid(QuickFlag(Pl(sender), "Staff", PlayerFlag.StaffColor), "Staff");

    /// <summary>A label nobody has yet: Cheater starts yellow, so it isn't read as Staff's red.</summary>
    public const string CheaterColor = "#E3BF4B";

    void PlayerCheater_Click(object sender, RoutedEventArgs e) => QuickFlagSaid(QuickFlag(Pl(sender), "Cheater", CheaterColor), "Cheater");

    /// <summary>
    /// What Flag as Staff / Cheater says. A flag with no Steam profile asks for it there, with Add Steam profile (Edit flag): matched by
    /// name, a player who changes name is no longer seen, and a staff automation stops seeing them.
    /// </summary>
    void QuickFlagSaid(PlayerRow p, string label)
    {
        if (p == null) return;
        var f = FlagFor(p.Name);
        if (f?.SteamId != null) { Toast(Loc.F("{0}: {1}.", f.Shown, f.Label), true); return; }
        Toast(QuickFlagText(p.Name, label), Tone.Ok, Loc.T("Add Steam profile"),
            () => FlagFor(p.Name) is { } now ? EditFlag(now, p.Name) : Task.CompletedTask);   // the flag may be gone by the click
    }

    /// <summary>The toast of a flag made by name only: what is lost without the profile, and how to add it.</summary>
    public static string QuickFlagText(string name, string label) => label == "Cheater"
        ? Loc.F("{0} flagged as Cheater by name only. Others can use that name, and a name change loses the flag. Add their Steam profile so it stays on this player.", name)
        : Loc.F("{0} flagged as Staff by name only. Others can use that name, and a name change loses the flag. Add their Steam profile so it stays on this player.", name);

    /// <summary>
    /// Flag as Staff / Flag as Cheater: one click. The colour is that label's (<see cref="PlayerFlags.LabelColor"/>); a flag that
    /// already has the label keeps its own. Null when nothing was done (the list is full).
    /// </summary>
    PlayerRow QuickFlag(PlayerRow p, string label, string fallback)
    {
        if (p == null || (p.Flag == null && FlagsFull())) return null;
        var had = p.Flag;
        if (had != null && string.Equals(had.Label?.Trim(), label, StringComparison.OrdinalIgnoreCase)) return p;
        var color = PlayerFlags.LabelColor(_flags.Where(x => x != had), label, fallback);
        var f = had ?? NewFlag(p.Name, p.Server);
        f.Label = label;
        f.Color = color;
        SaveFlags();
        return p;
    }

    async void PlayerFlag_Click(object sender, RoutedEventArgs e)
    {
        if (Pl(sender) is not PlayerRow p) return;
        await EditFlag(p.Flag, p.Name, p.Server);
    }

    /// <summary>Note… on a player: a flag without one gets one first (the note lives on the flag, as a Custom flag would).</summary>
    async void PlayerNote_Click(object sender, RoutedEventArgs e)
    {
        if (Pl(sender) is not PlayerRow p) return;
        if (p.Flag is PlayerFlag had) { await NoteFor(had); return; }
        if (FlagsFull()) return;
        if (await AskNote(null, p.Name) is not string note || note.Length == 0) return;
        if (p.Flag != null || FlagsFull()) return;   // flagged meanwhile (another click), or the list filled up
        var color = PlayerFlags.LabelColor(_flags, Loc.T("Noted"), PlayerFlag.Colors[5]);
        var f = NewFlag(p.Name, p.Server);
        f.Label = Loc.T("Noted");   // grey, so it isn't read as Staff; Edit flag changes it
        f.Color = color;
        f.Note = note;
        SaveFlags();
        Toast(Loc.F("Note saved on {0}, with a grey \"Noted\" flag. Change the flag in Edit flag.", p.Name), true);
    }

    /// <summary>Note… on a flag: write, change or clear (empty) its note.</summary>
    async Task NoteFor(PlayerFlag f)
    {
        if (await AskNote(f.Note, f.Shown) is not string note) return;
        if (note == (f.Note ?? "")) return;
        f.Note = note.Length == 0 ? null : note;
        SaveFlags();
        Toast(note.Length == 0 ? Loc.F("Note removed from {0}.", f.Shown) : Loc.F("Note saved on {0}.", f.Shown), true);
    }

    /// <summary>The note dialog: the text (hidden marks out, up to <see cref="PlayerFlag.MaxNote"/> characters), "" to clear, null when cancelled.</summary>
    async Task<string> AskNote(string current, string who)
    {
        DialogInput.Text = current ?? "";
        DialogInput.Tag = Loc.T("E.g. Plays AWP on Mirage, kicks for spawn camping");
        if (!await Ask(Loc.F("Note on {0}", who), Loc.T("Your own words about this player. Stays on this PC only. Leave it empty to remove the note."), Loc.T("Save"), Loc.T("Cancel"),
                inputs: 1, label1: Loc.T("Note"))) return null;
        return NoteInput(DialogInput.Text);
    }

    /// <summary>What a typed note keeps: hidden marks out, trimmed, cut at <see cref="PlayerFlag.MaxNote"/> characters (never half a character).</summary>
    public static string NoteInput(string typed)
    {
        var note = PlayerFlags.NoteText(typed ?? "") ?? "";
        if (note.Length <= PlayerFlag.MaxNote) return note;
        var cut = PlayerFlag.MaxNote;
        if (char.IsHighSurrogate(note[cut - 1])) cut--;
        return note[..cut].TrimEnd();
    }

    void PlayerCopyId_Click(object sender, RoutedEventArgs e) { if (Pl(sender)?.Flag is PlayerFlag f) CopyFlagId(f); }
    void PlayerCopyLink_Click(object sender, RoutedEventArgs e) { if (Pl(sender)?.Flag is PlayerFlag f) CopyFlagLink(f); }
    void PlayerOpenProfile_Click(object sender, RoutedEventArgs e) { if (Pl(sender)?.Flag is PlayerFlag f) OpenFlagProfile(f); }

    void CopyFlagId(PlayerFlag f) { if (f.SteamId != null) Copy(f.SteamId, Loc.T("SteamID64 copied.")); }
    void CopyFlagLink(PlayerFlag f) { if (PlayerFlags.ProfileLink(f.SteamId) is string link) Copy(link, Loc.T("Profile link copied.")); }
    void OpenFlagProfile(PlayerFlag f) { if (PlayerFlags.ProfileLink(f.SteamId) is string link) OpenUrl(link); }

    void PlayerFollow_Click(object sender, RoutedEventArgs e)
    {
        if (Pl(sender) is not PlayerRow p) return;
        var f = p.Flag;
        if (f == null)
        {
            if (FlagsFull()) return;
            var color = PlayerFlags.LabelColor(_flags, Loc.T("Followed"), PlayerFlag.Colors[3]);
            f = NewFlag(p.Name, p.Server);
            f.Label = Loc.T("Followed");   // the chip and Servers > Page settings > Player flags show it as it is saved
            f.Color = color;
        }
        SetFollow(f, !f.Follow);
    }

    void PlayerCopy_Click(object sender, RoutedEventArgs e)
    {
        if (Pl(sender) is not PlayerRow p) return;
        try { Clipboard.SetText(p.Name); Toast(Loc.T("Name copied."), true); } catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void PlayerUnflag_Click(object sender, RoutedEventArgs e) { if (Pl(sender)?.Flag is PlayerFlag f) RemoveFlag(f); }

    /// <summary>
    /// The list is at <see cref="PlayerFlag.Max"/>: says so (and what to do) and adds nothing. Every way to add a flag asks this first; a
    /// file with more (written by hand) is still read whole.
    /// </summary>
    bool FlagsFull()
    {
        if (!PlayerFlag.Full(_flags.Count)) return false;
        Toast(PlayerFlag.FullText(), Tone.Warn);
        return true;
    }

    /// <param name="on">The server the player was flagged on (right-click on its list), kept as where it was flagged and last seen.</param>
    PlayerFlag NewFlag(string name, ServerItem on = null)
    {
        var now = AppClock.Now;
        var f = new PlayerFlag { Name = name.Trim(), Added = now };
        if (on != null)
        {
            f.AddedOn = new FlagPlace { Server = on.Key, Name = ServerShownName(on), At = now };
            f.LastSeen = new FlagPlace { Server = on.Key, Name = ServerShownName(on), At = now };
        }
        _flags.Add(f);
        return f;
    }

    void SetFollow(PlayerFlag f, bool on)
    {
        f.Follow = on;
        f.SeenOn = null;
        SaveFlags();
        Toast(on ? Loc.F("Following {0}. You get a notice when they show up on another server in your list.", f.Shown)
                 : Loc.F("You no longer follow {0}.", f.Shown), true);
        ShowContacts();   // D15: What the app contacts says steamcommunity.com is on while someone is followed
        if (on) _ = CheckFollowed();
    }

    void RemoveFlag(PlayerFlag f) => RemoveFlags(new[] { f });

    /// <summary>
    /// Removes flags, with Undo on the toast: they come back where they were, with their note, label and Follow. A flag added again
    /// meanwhile (the same SteamID, or the same name without one) is not doubled.
    /// </summary>
    void RemoveFlags(IReadOnlyList<PlayerFlag> list)
    {
        var picked = list.Where(f => f != null).ToHashSet(ReferenceEqualityComparer.Instance);
        var gone = _flags.Select((f, i) => (Flag: f, At: i)).Where(x => picked.Contains(x.Flag)).ToList();
        if (gone.Count == 0) return;
        void Out() { for (var i = gone.Count - 1; i >= 0; i--) _flags.RemoveAt(gone[i].At); }
        if (gone.Count == 1) Out(); else ChangeFlags(Out);
        if (_followServer != null && gone.Any(x => x.Flag.SeenOn == _followServer.Key)) HideFollowBar();
        foreach (var x in gone) x.Flag.Picked = false;
        SaveFlags();
        var followed = gone.Any(x => x.Flag.Follow);
        if (followed) ShowContacts();   // the last followed player gone, steamcommunity.com may be off now
        Toast(RemovedText(gone.Count, gone[0].Flag.Shown), Tone.Info, Loc.T("Undo"), () =>
        {
            var back = FlagsToRestore(_flags, gone);
            void In() { foreach (var x in back) _flags.Insert(Math.Min(x.At, _flags.Count), x.Flag); }
            if (back.Count == 1) In(); else ChangeFlags(In);
            SaveFlags();
            if (followed) { ShowContacts(); _ = CheckFollowed(); }
            Toast(back.Count == 1 ? Loc.F("{0} is flagged again.", back[0].Flag.Shown) : Loc.F("{0} flags are back.", back.Count), true);
            return Task.CompletedTask;
        });
    }

    public static string RemovedText(int n, string first) => n == 1 ? Loc.F("Flag removed from {0}.", first) : Loc.F("{0} flags removed.", n);

    /// <summary>
    /// What Undo puts back: the removed flags in their old order, less any that the list has again (the same SteamID, or the same name
    /// for one without), and only as many as still fit under <see cref="PlayerFlag.Max"/>.
    /// </summary>
    public static List<(PlayerFlag Flag, int At)> FlagsToRestore(IReadOnlyCollection<PlayerFlag> now, IEnumerable<(PlayerFlag Flag, int At)> gone)
    {
        var ids = now.Where(f => f.SteamId != null).Select(f => f.SteamId).ToHashSet();
        var names = PlayerMatch.Index(now.Where(f => f.SteamId == null), f => new[] { f.Name });
        var there = now.ToHashSet(ReferenceEqualityComparer.Instance);
        var back = new List<(PlayerFlag, int)>();
        foreach (var x in gone.OrderBy(x => x.At))
        {
            if (there.Contains(x.Flag)) continue;
            if (x.Flag.SteamId != null ? ids.Contains(x.Flag.SteamId) : PlayerMatch.Find(names, x.Flag.Name) != null) continue;
            if (now.Count + back.Count >= PlayerFlag.Max) break;
            back.Add((x.Flag, x.At));
        }
        return back;
    }

    /// <summary>Flag name, color and (optionally) the Steam profile. existing == null adds a new flag for that name.</summary>
    async Task EditFlag(PlayerFlag existing, string name, ServerItem on = null)
    {
        DialogInput.Text = existing?.Label ?? "";
        DialogInput.Tag = Loc.T("E.g. Staff, Cheater, Friend");
        DialogInput2.Text = existing?.SteamId ?? "";
        DialogInput2.Tag = Loc.T("steamcommunity.com/id/… or SteamID64");
        var who = existing?.Shown ?? name;
        var ask = Ask(Loc.F("Flag {0}", who), Loc.T("Stays on this PC only. Without a Steam profile, anyone with this name matches, and a new name loses them."), Loc.T("Save"), Loc.T("Cancel"),
                inputs: 2, label1: Loc.T("Label"), label2: Loc.T("Steam profile (optional)"), color: existing?.Color ?? NewFlagColor(DialogInput.Text));
        // a new flag's colour follows the label typed; a flag you have keeps its own
        var unhook = existing == null ? ColorFollowsLabel(DialogInput) : null;
        try { if (!await ask) return; }
        finally { unhook?.Invoke(); }
        var label = LabelTyped(DialogInput.Text);
        var color = _dialogColor;
        var profile = DialogInput2.Text.Trim();
        string id = null;
        if (profile.Length > 0)
        {
            id = await ResolveProfile(profile);
            if (id == null) { Toast(Loc.T("Couldn't read that profile. Use a steamcommunity.com link or a SteamID64."), false); return; }
        }
        var f = existing ?? (id != null ? _flags.FirstOrDefault(x => x.SteamId == id) : null);
        if (f == null && FlagsFull()) return;
        f ??= NewFlag(name, on);
        f.Label = label;
        if (color != null) f.Color = color;
        if (f.SteamId != id) { f.SteamId = id; f.Persona = null; f.RaiseInfo(); }   // the row's menu (Copy SteamID64…) and its lines follow
        SaveFlags();
        if (id != null) await RefreshProfiles(new[] { f });
        Toast(Loc.F("{0}: {1}.", f.Shown, f.Label) + (id == null ? Loc.T(" Matched by name.") : ""), true);
    }

    /// <summary>The label a typed text saves as: trimmed, Staff when left empty.</summary>
    public static string LabelTyped(string text) => string.IsNullOrWhiteSpace(text) ? "Staff" : text.Trim();

    /// <summary>The colour the dialog proposes for a new flag with what is typed as its label.</summary>
    string NewFlagColor(string typed) => PlayerFlags.LabelColor(_flags, LabelTyped(typed), PlayerFlag.StaffColor);

    /// <summary>
    /// While the dialog of a new flag is open: each change of the label puts that label's colour on the swatches, until a colour is
    /// clicked (then it is yours). Returns what unhooks it.
    /// </summary>
    Action ColorFollowsLabel(TextBox input)
    {
        var byHand = false;
        RoutedEventHandler picked = (_, _) => byHand = true;
        TextChangedEventHandler typed = (_, _) => { if (!byHand) ProposeColor(NewFlagColor(input.Text)); };
        DialogColors.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, picked);
        input.TextChanged += typed;
        return () =>
        {
            DialogColors.RemoveHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, picked);
            input.TextChanged -= typed;
        };
    }

    /// <summary>Picks a colour on the dialog's swatches as if clicked, without counting as a pick by hand.</summary>
    void ProposeColor(string color)
    {
        if (DialogColors.Visibility != Visibility.Visible || string.Equals(color, _dialogColor, StringComparison.OrdinalIgnoreCase)) return;
        var swatch = DialogColors.Children.OfType<RadioButton>().FirstOrDefault(b => string.Equals(b.Tag as string, color, StringComparison.OrdinalIgnoreCase));
        if (swatch != null) swatch.IsChecked = true;   // its Checked keeps the colour for Save
        else
        {
            foreach (var b in DialogColors.Children.OfType<RadioButton>()) b.IsChecked = false;
            _dialogColor = color;   // a colour from an imported file that the swatches don't have
        }
    }

    async Task<string> ResolveProfile(string input)
    {
        if (_demo) return PlayerMatch.ParseProfile(input).SteamId ?? (PlayerMatch.ParseProfile(input).Vanity != null ? "76561198000000042" : null);
        try { return await Steam.ResolveProfile(input, _s.SteamApiKey); }
        catch (Exception ex) { Log.Warn("Steam profile: " + ex.Message); return null; }
    }

    /// <summary>Current Steam name and, with public game details, the server from the profile.</summary>
    async Task RefreshProfiles(IEnumerable<PlayerFlag> list)
    {
        var withId = list.Where(f => f.SteamId != null).ToList();
        if (_demo || withId.Count == 0) return;
        try
        {
            var got = await Steam.FetchSummaries(withId.Select(f => f.SteamId).Distinct().ToList(), _s.SteamApiKey);
            var renamed = false;
            foreach (var f in withId)
            {
                if (!got.TryGetValue(f.SteamId, out var x)) continue;
                // compared as kept (PlayerMatch.CleanName): a name with hidden marks isn't "renamed" on every check, and the Log gets it clean
                var persona = PlayerMatch.CleanName(x.Persona);
                if (!string.IsNullOrWhiteSpace(persona) && persona != f.Persona)
                {
                    if (f.Persona != null) Log.Info($"Flagged player {f.Persona} is now called {persona}.");
                    f.Persona = persona;
                    renamed = true;
                }
                f.ProfileServer = PlayerMatch.ServerKey(x.GameServer);
            }
            if (renamed) SaveFlags();
        }
        catch (Exception ex) { Log.Warn("Steam profiles: " + ex.Message); }
    }

    // ------------------------------------------------------------ Settings > Player flags

    static PlayerFlag Fl(object sender) => (sender as FrameworkElement)?.DataContext as PlayerFlag;

    void FlagFollow_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) SetFollow(f, f.Follow); }
    async void FlagEdit_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) await EditFlag(f, f.Name); }
    void FlagRemove_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) RemoveFlag(f); }
    async void FlagNote_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) await NoteFor(f); }
    void FlagCopyName_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) Copy(f.Shown, Loc.T("Name copied.")); }
    void FlagCopyId_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) CopyFlagId(f); }
    void FlagCopyLink_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) CopyFlagLink(f); }
    void FlagOpenProfile_Click(object sender, RoutedEventArgs e) { if (Fl(sender) is PlayerFlag f) OpenFlagProfile(f); }

    // ------------------------------------------------------------ Settings > Player flags: Select

    /// <summary>Select is on: each flag has a box, and the bar over the list acts on the ticked ones.</summary>
    bool FlagPicking => FlagList.Tag is true;

    void FlagSelect_Click(object sender, RoutedEventArgs e)
    {
        var on = !FlagPicking;
        if (!on) foreach (var f in _flags.Where(f => f.Picked)) f.Picked = false;
        FlagList.Tag = on;
        UpdateFlagsEmpty();
    }

    /// <summary>
    /// ⋯ next to the count: Select several (Stop selecting while it is on), and the ticked ones' actions only then. With no flags only
    /// Import works (<see cref="FlagMoreEnabled"/>).
    /// </summary>
    void FlagMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        FlagSelectItem.Header = FlagPicking ? Loc.T("Stop selecting") : Loc.T("Select several");
        var (select, picked, export) = FlagMoreEnabled(_flags.Count, FlagPicking);
        FlagSelectItem.IsEnabled = select;
        FlagPickAllItem.IsEnabled = FlagPickLabelItem.IsEnabled = picked;
        FlagExportItem.IsEnabled = export;
        m.PlacementTarget = b;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    /// <summary>Which lines of ⋯ work: Select several with a flag (or to stop), the ticked ones' actions while selecting, Export with a flag. Import always.</summary>
    public static (bool Select, bool Picked, bool Export) FlagMoreEnabled(int count, bool picking) => (count > 0 || picking, picking, count > 0);

    void FlagPick_Click(object sender, RoutedEventArgs e) => UpdatePickBar();

    /// <summary>Ticks every flag the list shows now (its search and filters), or unticks them when they are all ticked.</summary>
    void FlagPickAll_Click(object sender, RoutedEventArgs e)
    {
        var shown = (_flagView ?? (System.Collections.IEnumerable)_flags).OfType<PlayerFlag>().ToList();
        var on = !shown.All(f => f.Picked);
        foreach (var f in shown) f.Picked = on;
        UpdatePickBar();
    }

    List<PlayerFlag> PickedFlags() => _flags.Where(f => f.Picked).ToList();

    void UpdatePickBar()
    {
        FlagPickBar.Visibility = FlagPicking ? Visibility.Visible : Visibility.Collapsed;
        if (FlagPicking) FlagPickCount.Text = PickBarText(_flags.Count(f => f.Picked));
    }

    public static string PickedText(int n) => n == 0 ? Loc.T("Tick the flags to change.") : n == 1 ? Loc.T("1 selected") : Loc.F("{0} selected", n.ToString("N0", Loc.Culture));

    /// <summary>The bar over the list while Select several is on: how many, and where the rest is.</summary>
    public static string PickBarText(int n) => PickedText(n) + (n > 0 ? "." : "") + " " + Loc.T("Change label, Select all shown and Stop selecting are in More, next to the count.");

    void FlagPickRemove_Click(object sender, RoutedEventArgs e)
    {
        var list = PickedFlags();
        if (list.Count == 0) { Toast(Loc.T("Tick the flags to change."), false); return; }
        RemoveFlags(list);
    }

    /// <summary>One label and colour for every ticked flag, with Undo on the toast (each gets its own back).</summary>
    async void FlagPickLabel_Click(object sender, RoutedEventArgs e)
    {
        var list = PickedFlags();
        if (list.Count == 0) { Toast(Loc.T("Tick the flags to change."), false); return; }
        DialogInput.Text = list.Select(f => f.Label).Distinct().Count() == 1 ? list[0].Label : "";
        DialogInput.Tag = Loc.T("E.g. Staff, Cheater, Friend");
        if (!await Ask(Loc.T("Change label"), PickedText(list.Count) + ". " + Loc.T("Every ticked flag gets this label and colour. Their names, profiles and notes stay."), Loc.T("Save"), Loc.T("Cancel"),
                inputs: 1, label1: Loc.T("Label"), color: list[0].Color)) return;
        var label = PlainText.Strip(DialogInput.Text)?.Trim();
        if (string.IsNullOrEmpty(label)) label = "Staff";
        if (label.Length > 200) label = label[..200];
        // the dialog starts on the first one's colour: left there, each flag keeps its own
        var color = string.Equals(_dialogColor, list[0].Color, StringComparison.OrdinalIgnoreCase) ? null : _dialogColor;
        var before = list.Select(f => (Flag: f, f.Label, f.Color)).ToList();
        SetLabels(list, label, color);
        SaveFlags();
        Toast(LabelsText(list.Count, label), Tone.Info, Loc.T("Undo"), () =>
        {
            foreach (var x in before) { x.Flag.Label = x.Label; x.Flag.Color = x.Color; }
            SaveFlags();
            Toast(Loc.T("Labels back as they were."), true);
            return Task.CompletedTask;
        });
    }

    public static string LabelsText(int n, string label) => n == 1 ? Loc.F("1 flag is now {0}.", label) : Loc.F("{0} flags are now {1}.", n.ToString("N0", Loc.Culture), label);

    /// <summary>The label (and colour, when one was picked) on each flag.</summary>
    public static void SetLabels(IEnumerable<PlayerFlag> list, string label, string color)
    {
        foreach (var f in list)
        {
            f.Label = label;
            if (color != null) f.Color = color;
        }
    }

    // ------------------------------------------------------------ Settings > Player flags: Export and Import

    void FlagExport_Click(object sender, RoutedEventArgs e)
    {
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to export."), false); return; }
        if (_flags.Count == 0) { Toast(Loc.T("Nothing to export yet."), false); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = Loc.T("Player flags") + " (*.json)|*.json", FileName = "Pickroute player flags.json", Title = Loc.T("Export player flags") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            SafeFile.WriteExport(dlg.FileName, new System.Text.UTF8Encoding(false).GetBytes(PlayerFlags.ExportJson(_flags)));
            Log.Ok($"Player flags: exported {Fmt.CountEn(_flags.Count, "flag")}.");
            Toast(Loc.F("Exported to {0}. It has your player flags and their notes, nothing else.", dlg.FileName), true);
        }
        catch (Exception ex) { Log.Error("Player flags export: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't export: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    async void FlagImport_Click(object sender, RoutedEventArgs e)
    {
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to import."), false); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Player flags") + " (*.json)|*.json", Title = Loc.T("Import player flags") };
        if (dlg.ShowDialog(this) != true) return;
        List<PlayerFlag> found;
        int bad;
        try
        {
            if (new FileInfo(dlg.FileName).Length > PlayerFlags.MaxImportBytes) { Toast(Loc.T("That file is too big for a list of player flags."), false); return; }
            found = PlayerFlags.Parse(await File.ReadAllBytesAsync(dlg.FileName), AppClock.Now, out bad);
        }
        catch (Exception ex) { Log.Warn("Player flags import: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't import: ") + Cs2ConfigStore.WhyText(ex), false); return; }
        if (found == null) { Toast(Loc.T("That isn't a file of player flags. Use one made with Export in Player flags."), false); return; }
        var plan = PlayerFlags.Merge(_flags, found, bad);
        if (plan.Nothing)
        {
            Toast(plan.Already > 0 ? Loc.T("You have every flag in that file already.") : Loc.T("No player flags in that file could be read."), false);
            return;
        }
        if (!await Ask(Loc.T("Import player flags?"), PlayerFlags.ImportQuestion(plan), Loc.T("Import"), Loc.T("Cancel"))) return;
        var room = PlayerFlag.Max - _flags.Count;   // flags added while the question was open
        var ids = _flags.Where(x => x.SteamId != null).Select(x => x.SteamId).ToHashSet();
        var add = plan.New.Where(f => f.SteamId == null || !ids.Contains(f.SteamId)).Take(Math.Max(0, room)).ToList();
        ChangeFlags(() => { foreach (var f in add) _flags.Add(f); });
        foreach (var (f, note) in plan.Notes) if (!f.HasNote) f.Note = note;
        SaveFlags();
        Log.Info($"Player flags: imported {Fmt.CountEn(add.Count, "flag")}" + (plan.Notes.Count > 0 ? $", {plan.Notes.Count} notes" : "") + (plan.Bad > 0 ? $", {plan.Bad} damaged left out." : "."));
        Toast(add.Count == 1 ? Loc.T("Imported 1 player flag.") : Loc.F("Imported {0} player flags.", add.Count.ToString("N0", Loc.Culture)), true);
    }

    async void FlagAdd_Click(object sender, RoutedEventArgs e)
    {
        DialogInput.Text = "";
        DialogInput.Tag = Loc.T("steamcommunity.com/id/… or SteamID64");
        DialogInput2.Text = "";
        DialogInput2.Tag = Loc.T("E.g. Staff, Cheater, Friend");
        var ask = Ask(Loc.T("Add a flag by profile"), Loc.T("The name comes from the Steam profile and follows name changes. Stays on this PC only."), Loc.T("Add"), Loc.T("Cancel"),
                inputs: 2, label1: Loc.T("Steam profile"), label2: Loc.T("Label"), color: NewFlagColor(""));
        var unhook = ColorFollowsLabel(DialogInput2);
        try { if (!await ask) return; }
        finally { unhook(); }
        using var busy = Busy(sender, "Adding…");   // one or two calls to Steam: the button says so until the toast
        var id = await ResolveProfile(DialogInput.Text);
        if (id == null) { Toast(Loc.T("Couldn't read that profile. Use a steamcommunity.com link or a SteamID64."), false); return; }
        var label = LabelTyped(DialogInput2.Text);
        var f = _flags.FirstOrDefault(x => x.SteamId == id);
        if (f == null)
        {
            if (FlagsFull()) return;
            string persona = _demo ? "demo_player" : null;
            if (!_demo)
            {
                try { (await Steam.FetchSummaries(new[] { id }, _s.SteamApiKey)).TryGetValue(id, out var x); persona = PlayerMatch.CleanName(x?.Persona); }
                catch (Exception ex) { Log.Warn("Steam profile: " + ex.Message); }
            }
            if (string.IsNullOrWhiteSpace(persona)) { Toast(Loc.T("Couldn't read the name on that profile. Try again in a minute."), false); return; }
            f = NewFlag(persona);
            f.SteamId = id;
            f.Persona = persona;
        }
        f.Label = label;
        if (_dialogColor != null) f.Color = _dialogColor;
        SaveFlags();
        Toast(Loc.F("{0}: {1}.", f.Shown, f.Label), true);
    }

    // ------------------------------------------------------------ Following

    /// <summary>The server CS2 last joined, from its console. Null when CS2 is closed or the console isn't readable.</summary>
    string CurrentServer => _demo || !Steam.Cs2Running ? null : _consoleServer;

    /// <summary>After each refresh: where each followed player is now (the profile's server first, then the name).</summary>
    async Task CheckFollowed()
    {
        // Two refreshes at once saw the same player twice and started two joins: one check at a time.
        if (_checkingFollowed) return;
        var followed = _flags.Where(f => f.Follow).ToList();
        if (followed.Count == 0) return;
        _checkingFollowed = true;
        try { await CheckFollowedCore(followed); }
        finally { _checkingFollowed = false; }
    }

    bool _checkingFollowed;

    async Task CheckFollowedCore(List<PlayerFlag> followed)
    {
        // With a key one call covers every profile; without one, the public XML is read less often.
        if ((DateTime.Now - _profilesAt).TotalSeconds >= (string.IsNullOrWhiteSpace(_s.SteamApiKey) ? 120 : 25))
        {
            _profilesAt = DateTime.Now;
            await RefreshProfiles(followed);
        }
        var mine = CurrentServer;
        foreach (var f in followed)
        {
            var byProfile = f.ProfileServer != null ? _servers.FirstOrDefault(s => s.Key == f.ProfileServer) : null;
            if (byProfile != null) NoteSeen(byProfile, new[] { f });   // the profile says it: a server of your list, seen without its player list
            var at = byProfile ?? _servers.FirstOrDefault(s => s.Players?.Any(p => p.Flag == f) == true);
            if (at == null)
            {
                // Gone for a while: the next time they show up counts as new.
                if (f.SeenOn != null && DateTime.Now - f.SeenAt > TimeSpan.FromMinutes(5)) f.SeenOn = null;
                continue;
            }
            // A move is a player the app was watching on another server a moment ago. The first time they show up (the app just
            // started, protection just turned on and the list was read for the first time) is not a move: it only tells you.
            var moved = f.SeenOn != null && at.Key != f.SeenOn && DateTime.Now - f.SeenAt < TimeSpan.FromMinutes(2);
            f.SeenAt = DateTime.Now;
            if (at.Key == f.SeenOn) continue;
            f.SeenOn = at.Key;
            if (at.Key == mine) continue;
            OnFollowedFound(f, at, byProfile != null, moved);
        }
    }

    /// <summary>
    /// Auto-join never starts on its own ("as soon as protection turned on it tried to join a server without me asking").
    /// It only offers the join, and only when the player you follow moved while CS2 is open; otherwise the bar and a toast say it.
    /// </summary>
    public static bool FollowAutoJoins(bool autoJoinOn, bool moved, bool cs2Running) => autoJoinOn && moved && cs2Running;

    void OnFollowedFound(PlayerFlag f, ServerItem at, bool byProfile, bool moved)
    {
        _followServer = at;
        var how = byProfile ? "" : f.SteamId == null ? Loc.T(" (matched by name)") : Loc.T(" (by name)");
        FollowText.Text = Loc.F("{0} ({1}) is on {2}{3}.", f.Shown, f.Label, at.Title, how);
        FollowBar.Visibility = Visibility.Visible;
        NeedsYou(Tones.Kind.Notice);
        Log.Info($"Followed player {f.Shown} is on {at.Key} ({at.Title})" + (byProfile ? ", from the Steam profile." : ", by name."));
        // an automation of yours that joins them takes it: the app's own join question isn't asked as well
        if (AutoFollowed(f, at, byProfile)) return;
        if (FollowAutoJoins(_s.AutoJoinFollowed, moved, _demo || Steam.Cs2Running)) _ = AutoJoinFollowed(f, at);
        else if (!PageServers.IsVisible) Toast(Loc.F("{0} is on {1}. Join from Servers.", f.Shown, at.Title), Tone.Info);   // on Servers the bar says it
    }

    async Task AutoJoinFollowed(PlayerFlag f, ServerItem at)
    {
        // not inside a running command either: the offer took its "asking you" and the next hotkey's take-over stopped the command
        if (_rejoining || _changingIp || _switching || Dialog.Visibility == Visibility.Visible || _command != null) return;
        // With CS2 open the app can't be sure you're not mid-match, so it always asks.
        if (!_demo && !await Ask(Loc.T("Join the player you follow?"), Loc.F("{0} is on {1}. CS2 is open: if you're on a server, joining leaves it.", f.Shown, at.Title), Loc.T("Join"), Loc.T("Stay"), offer: true)) return;
        Log.Info($"Auto-join: following {f.Shown} to {at.Key}.");
        HideFollowBar();
        await Join(at);
    }

    async void FollowJoin_Click(object sender, RoutedEventArgs e)
    {
        var s = _followServer;
        HideFollowBar();
        if (s != null && _servers.Contains(s)) await Join(s);
    }

    void FollowDismiss_Click(object sender, RoutedEventArgs e) => HideFollowBar();

    void HideFollowBar() { FollowBar.Visibility = Visibility.Collapsed; _followServer = null; }
}
