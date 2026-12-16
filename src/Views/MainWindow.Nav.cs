using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using SRT.Core;

namespace SRT;

// The sidebar, drawn from PageRegistry: the app's pages and, later, the modules' ones. Nothing about the pages is in the XAML.
// From 1336 px of window (in DIP, at the window's zoom) it is a 200 px list: Pinned on top (a star pins a page), then each group
// under a title that folds it, Log and Settings at the foot. Under that, 104 px of tiles: Pinned, then a tile per group that opens
// in place, the foot. Settings > Appearance > Sidebar picks Automatic, Expanded (the list) or Compact (the tiles). docs/DESIGN.md.
public partial class MainWindow
{
    /// <summary>Every button of a page in the sidebar, by the page's id (a pinned page has two: in Pinned and in its group).</summary>
    readonly Dictionary<string, List<RadioButton>> _navs = new();
    readonly Dictionary<RadioButton, string> _navId = new();
    /// <summary>The group tiles (Compact) and the group titles (the list), by group, and what each holds.</summary>
    readonly Dictionary<NavGroup, (ToggleButton Head, List<FrameworkElement> Items)> _navGroups = new();

    /// <summary>The page on screen.</summary>
    string _page = "Connection";

    /// <summary>The pages Pinned shows now (their pinned copy carries the page's old name).</summary>
    HashSet<string> _pinnedIds = new();

    /// <summary>The sidebar is the list now (else the tiles).</summary>
    bool _listNow;

    /// <summary>A group opened in the tiles (Compact): they start closed, and stay as they were left (kept).</summary>
    bool TileOpen(NavGroup g) => _s?.NavTilesOpen?.Contains(g.ToString()) == true;

    /// <summary>The tiles' open groups with <paramref name="g"/> opened or closed.</summary>
    public static List<string> TilesToggled(IEnumerable<string> open, NavGroup g, bool isOpen)
    {
        var list = (open ?? []).Where(k => k != g.ToString()).ToList();
        if (isOpen) list.Add(g.ToString());
        return list;
    }

    /// <summary>Pinned's key among the folded groups (the list's Pinned title folds too).</summary>
    const string PinnedKey = "Pinned";

    // The app's pages by their old names, so the code that opens one (NavRegions.IsChecked = true) reads as before
    RadioButton NavNet => NavOf("Connection");
    RadioButton NavServers => NavOf("Servers");
    RadioButton NavRegions => NavOf("Regions");
    RadioButton NavNetworkTest => NavOf("NetworkTest");
    RadioButton NavAccounts => NavOf("Accounts");
    RadioButton NavConfigs => NavOf("Configs");
    RadioButton NavCrosshairs => NavOf("Crosshairs");
    RadioButton NavIdle => NavOf("Idle");
    RadioButton NavAchievements => NavOf("Achievements");
    RadioButton NavCleanup => NavOf("Cleanup");
    RadioButton NavAutomations => NavOf("Automations");
    RadioButton NavProfiles => NavOf("Profiles");
    RadioButton NavLog => NavOf("Log");
    RadioButton NavSettings => NavOf("Settings");

    /// <summary>The page's main button (in its group, not the pinned copy), or null while it isn't in the sidebar.</summary>
    RadioButton NavOf(string id) => _navs.TryGetValue(id, out var l) && l.Count > 0 ? l[^1] : null;

    /// <summary>The element that shows a page: the app's own pages. A module's page will be what the app builds from its declared UI.</summary>
    FrameworkElement PageOf(string id) => id switch
    {
        "Connection" => PageNet, "Servers" => PageServers, "Regions" => PageRegions, "NetworkTest" => PageNetworkTest, "Accounts" => PageAccounts,
        "Configs" => PageConfigs, "Crosshairs" => PageCrosshairs, "Discord" => PageDiscord, "Idle" => PageIdle, "Achievements" => PageAchievements, "Cleanup" => PageCleanup, "Automations" => PageAutomations, "Profiles" => PageProfiles, "Log" => PageLog, "Settings" => PageSettings, _ => null,
    };

    /// <summary>A page shows in the sidebar: the app's foot always, a part's page while its part is on.</summary>
    bool PageOn(PageEntry p) => p.Group == NavGroup.Bottom || _s == null || NavShown(_s.Parts, p.Id);

    /// <summary>A page's name and tooltip in the app's language (a module from outside sends its own already).</summary>
    static string PageText(PageEntry p, string text) => text == null ? null : p.Translated ? Loc.T(text) : text;

    IEnumerable<string> Pinned => _s?.PinnedPages ?? (IEnumerable<string>)PageRegistry.DefaultPinned;

    bool Folded(string key) => _s?.NavFolded?.Contains(key) == true;

    /// <summary>The list or the tiles, for the window's width now; redraws when it changes.</summary>
    void FitSideMode()
    {
        if (SideNavTop == null || ActualWidth <= 0) return;
        var list = PageRegistry.ShowList(_s?.SideMode ?? SideMode.Automatic, ActualWidth / _zoom, _listNow);
        if (list == _listNow) return;
        _listNow = list;
        BuildNav();
    }

    /// <summary>
    /// (Re)draws the sidebar from the registry: the pages that show, Pinned first, then each group, the foot at the bottom. Every
    /// page that shows gets its button even inside a folded group (hidden there), so the code can always open it by its button.
    /// </summary>
    void BuildNav()
    {
        if (SideNavTop == null) return;
        foreach (var b in _navId.Keys) if (b.Name.Length > 0 && FindName(b.Name) == b) UnregisterName(b.Name);
        SideNavTop.Children.Clear();
        SideNavBottom.Children.Clear();
        _navs.Clear();
        _navId.Clear();
        _navGroups.Clear();
        _stars.Clear();
        SideColumn.Width = new GridLength(_listNow ? 200 : 104);
        SideLook(_listNow);

        var shown = PageRegistry.Shown(PageOn).ToList();
        var pinned = PageRegistry.PinnedShown(Pinned, PageOn).ToList();
        _pinnedIds = pinned.Select(p => p.Id).ToHashSet();
        _pinCopies.Clear();
        HookNavDrop();
        // Pinned stays with nothing pinned: its title is where a page is dragged to pin it
        {
            var (pinHead, pinItems) = (_listNow ? NavHead(PinnedKey, Loc.T("Pinned"), pinned.Count) : PinnedLabel(), new List<FrameworkElement>());
            // the list's title gets its pencil (Edit pinned pages); the tiles' label is a button that opens it
            _pinHeadEl = _listNow ? PinnedHeadWithEdit((ToggleButton)pinHead) : pinHead;
            SideNavTop.Children.Add(_pinHeadEl);
            foreach (var p in pinned) SideNavTop.Children.Add(Track(pinItems, NavItem(p, main: false)));
            if (pinned.Count == 0 && _listNow)
                SideNavTop.Children.Add(Track(pinItems, new TextBlock { Text = Loc.T("Drag a page here to pin it"), FontSize = 11.5, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(SideInset, 2, 16, 8) }));
            if (_listNow) Fold(pinHead as ToggleButton, pinItems, Folded(PinnedKey));
            // the tiles: a line under the pinned ones, so a pinned page and a group's tile don't read as the same thing (the
            // list has the groups' titles for that)
            else SideNavTop.Children.Add(new Border { Tag = PinnedRuleTag, Height = 1, Width = 48, Background = Ui.Line, Margin = new Thickness(0, PinnedRuleGap, 0, PinnedRuleGap) });
        }
        foreach (var g in shown.Where(p => p.Group != NavGroup.Bottom).GroupBy(p => p.Group))
        {
            var pages = g.ToList();
            // a group of one page in the tiles is that page's tile (a group to open for one page is a click for nothing)
            if (!_listNow && pages.Count == 1) { SideNavTop.Children.Add(NavItem(pages[0], main: true)); continue; }
            var (name, glyph) = PageRegistry.GroupLook(g.Key);
            var head = _listNow ? NavHead(g.Key.ToString(), Loc.T(name), pages.Count) : GroupTile(g.Key, Loc.T(name), glyph, pages.Count);
            var items = new List<FrameworkElement>();
            SideNavTop.Children.Add(head);
            foreach (var p in pages) SideNavTop.Children.Add(Track(items, NavItem(p, main: true)));
            _navGroups[g.Key] = (head, items);
            Fold(head, items, _listNow ? Folded(g.Key.ToString()) : !TileOpen(g.Key));
        }
        foreach (var p in shown.Where(p => p.Group == NavGroup.Bottom)) SideNavBottom.Children.Add(NavItem(p, main: true));

        // the page on screen left the sidebar: Regions, which is always there
        if (!_navs.ContainsKey(_page)) _page = "Regions";
        MarkNav();
        if (SideBar.ActualHeight > 0) FitSideNav();
    }

    /// <summary>The list's one grid: the logo, the groups' titles, the icons and the version start 24 px in, the names 52.</summary>
    public const double SideInset = 24, SideNameAt = 52;

    /// <summary>
    /// The sidebar's top and foot for the list or the tiles. The list: the 24 px logo and the name on the top bar's line (its 40 px
    /// band), so the top bar says only the page; the version on the left. The tiles: the 32 px logo centred 14 px down, the top bar
    /// says "Pickroute / Page" again, the version centred.
    /// </summary>
    void SideLook(bool list)
    {
        SideLogo.Width = SideLogo.Height = list ? 24 : 32;
        SideLogo.HorizontalAlignment = list ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        // the drawing starts 1.5 px into its 32 px grid: at 24 px its disc begins 1 px in
        SideLogo.Margin = new Thickness(list ? SideInset - 1 : 0, list ? 8 : 14, 0, 0);
        SideName.Margin = new Thickness(SideNameAt, 9, 0, 0);
        SideName.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        CrumbApp.Visibility = CrumbSep.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        VersionText.HorizontalAlignment = list ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        VersionText.TextAlignment = list ? TextAlignment.Left : TextAlignment.Center;
        VersionText.Margin = new Thickness(list ? SideInset : 0, 0, 0, 0);
    }

    /// <summary>The tiles' line under Pinned: 1 px of Line, 48 wide, 8 px over and under it (not a row: FitSideNav takes its room apart).</summary>
    const string PinnedRuleTag = "PinnedRule";
    public const double PinnedRuleGap = 8;

    static FrameworkElement Track(List<FrameworkElement> list, FrameworkElement e) { list.Add(e); return e; }

    /// <summary>Folded: the group's pages hide (their buttons stay, for the code); its title or tile shows it.</summary>
    void Fold(ToggleButton head, List<FrameworkElement> items, bool folded)
    {
        if (head == null) return;
        // the list's title is checked while folded (its count shows); a tile is checked while open. Setting it here is not a
        // click: _folding keeps Checked and Unchecked from folding it again
        _folding = true;
        try { head.IsChecked = _listNow ? folded : !folded; }
        finally { _folding = false; }
        // a screen reader says whether it is open, not only "on" or "off" (closed, its pages are not in UI Automation's tree)
        AutomationProperties.SetItemStatus(head, Loc.T(folded ? "closed" : "open"));
        foreach (var i in items) i.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
    }

    bool _folding;

    /// <summary>
    /// A group's title or tile opens or closes when it is checked or unchecked, not on Click: UI Automation's Toggle (a screen
    /// reader, the real-PC test) checks it without a click, and that has to open the group too.
    /// </summary>
    void OnToggled(ToggleButton t, Action toggled)
    {
        RoutedEventHandler h = (_, _) => { if (!_folding) toggled(); };
        t.Checked += h;
        t.Unchecked += h;
    }

    /// <summary>A group's title in the list: NETWORK in capitals, its count while folded, a click folds or opens it (kept).</summary>
    ToggleButton NavHead(string key, string name, int count)
    {
        var h = new ToggleButton { Style = (Style)FindResource("NavHead"), Content = name.ToUpper(Loc.Culture), Tag = count.ToString() };
        AutomationProperties.SetName(h, name);
        AutomationProperties.SetAutomationId(h, "NavGroup_" + key);
        OnToggled(h, () =>
        {
            var folded = h.IsChecked == true;
            _s.NavFolded ??= new();
            _s.NavFolded.Remove(key);
            if (folded) _s.NavFolded.Add(key);
            SaveSettings();
            BuildNav();
            RefocusNav("NavGroup_" + key);
        });
        return h;
    }

    /// <summary>
    /// The tiles' Pinned label: a small star, PINNED and a pencil, 22 px, in Faint (Text under the pointer). A click opens Edit
    /// pinned pages: the tiles have no star on the pages, so this and the right-click menu are where Pinned is edited.
    /// </summary>
    FrameworkElement PinnedLabel()
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(new TextBlock { Text = "", FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 7, VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(new TextBlock { Text = Loc.T("Pinned").ToUpper(Loc.Culture), FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(new TextBlock { Text = "", FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 9, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)FindResource("NavPinnedLabel"), Content = s, Height = 22, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = Loc.T("Edit pinned pages") };
        AutomationProperties.SetName(b, Loc.T("Edit pinned pages"));
        AutomationProperties.SetAutomationId(b, "PinnedEdit");
        b.Click += (_, _) => EditPinned();
        return b;
    }

    /// <summary>A group's tile (under 1336 px): its icon, its name and its count; a click opens it in place (kept).</summary>
    ToggleButton GroupTile(NavGroup g, string name, string glyph, int count)
    {
        // a group with another company's symbol (Steam's) draws it in the character's place and colour (Look.Mark in NavGroupTile)
        var mark = GroupMarkOf(g);
        var t = new ToggleButton { Style = (Style)FindResource("NavGroupTile"), Content = name, Tag = mark != null ? "" : glyph, Uid = count.ToString(), ToolTip = name };
        if (mark != null) SRT.Look.SetMark(t, mark);
        AutomationProperties.SetName(t, name);
        AutomationProperties.SetAutomationId(t, "NavGroup_" + g);
        OnToggled(t, () =>
        {
            _s.NavTilesOpen = TilesToggled(_s.NavTilesOpen, g, t.IsChecked == true);
            SaveSettings();
            BuildNav();
            RefocusNav("NavGroup_" + g);
        });
        return t;
    }

    static readonly Dictionary<string, System.Windows.Media.Geometry> _marks = new();

    /// <summary>A page's shape (<see cref="PageEntry.Mark"/>) read once and frozen, or null when it draws its character.</summary>
    public static System.Windows.Media.Geometry MarkOf(PageEntry p) => Shape(p?.Mark);

    /// <summary>A group's shape (<see cref="PageRegistry.GroupMark"/>, Steam's symbol) read once and frozen, or null.</summary>
    public static System.Windows.Media.Geometry GroupMarkOf(NavGroup g) => Shape(PageRegistry.GroupMark(g));

    static System.Windows.Media.Geometry Shape(string data)
    {
        if (data == null) return null;
        if (_marks.TryGetValue(data, out var g)) return g;
        g = System.Windows.Media.Geometry.Parse(data);
        g.Freeze();
        return _marks[data] = g;
    }

    /// <summary>
    /// A page in the sidebar: a row with its star (the list) or a tile (the tiles). The main one (in its group) is the one FindName
    /// and UI Automation know by the page's old name (NavNet...), unless the page is pinned: then the pinned copy has it and this
    /// one is Grp_&lt;id&gt;.
    /// </summary>
    FrameworkElement NavItem(PageEntry p, bool main)
    {
        var b = new RadioButton
        {
            Style = (Style)FindResource(_listNow ? "NavRow" : "Nav"), Tag = p.Mark != null ? "" : p.Glyph, Content = PageText(p, p.Name), ToolTip = PageText(p, p.Tip),
            GroupName = "nav-" + _navId.Count,   // each its own: MarkNav keeps one page checked, in Pinned and in its group
        };
        // another company's symbol (Discord's) drawn in the character's colour in place of the character (Look.Mark in Nav and NavRow)
        if (MarkOf(p) is { } mark) SRT.Look.SetMark(b, mark);
        // 1.2.4 (MainWindow.Replies.cs): the Log's dot while a reply from the developer isn't read, kept when the sidebar is made again
        if (p.Id == "Log" && _replyDot) SRT.Look.SetDot(b, true);
        if (!_listNow) b.Height = 54;
        // The page's old name (NavNet...), for FindName (the tour) and UI Automation (the real-PC test), goes on the copy that is
        // always in view: the pinned one when the page is pinned (its group may be closed), else the one in its group
        var holdsName = main ? !_pinnedIds.Contains(p.Id) : true;
        if (holdsName && p.AutomationId is string aid && FindName(aid) == null)
        {
            b.Name = aid;
            RegisterName(aid, b);
        }
        AutomationProperties.SetAutomationId(b, holdsName ? p.AutomationId ?? "Nav_" + p.Id : "Grp_" + p.Id);
        b.Checked += Nav_Checked;
        _navId[b] = p.Id;
        (_navs.TryGetValue(p.Id, out var l) ? l : _navs[p.Id] = new()).Add(b);
        // right-click: pin or unpin, move it in Pinned, Edit pinned pages (the tiles have no star, so this is theirs too).
        // Made with the sidebar, which is drawn again after every change, so it always says the state now
        if (p.Group != NavGroup.Bottom)
        {
            b.ContextMenu = NavMenu(p);
            // and a drag: onto Pinned pins it, inside Pinned moves it, out of Pinned unpins it
            DragSource(b, p.Id, pinnedCopy: !main);
            if (!main) _pinCopies.Add(b);
        }
        if (!_listNow || p.Group == NavGroup.Bottom) return b;

        // the list: the row and its star on the right, shown under the pointer or while the page is pinned
        var pinned = Pinned.Contains(p.Id);
        var star = new Button
        {
            Style = (Style)FindResource("NavStar"), Content = pinned ? "" : "",
            Foreground = pinned ? Ui.Accent : Ui.Faint, Visibility = Visibility.Hidden,
            ToolTip = Loc.T(pinned ? "Unpin" : "Pin to the top"),
        };
        AutomationProperties.SetName(star, Loc.F(pinned ? "Unpin {0}" : "Pin {0}", PageText(p, p.Name)));
        star.Click += (_, _) => TogglePin(p.Id);
        _stars[b] = (star, pinned);
        var row = new Grid();
        row.Children.Add(b);
        row.Children.Add(star);
        // under the pointer, and on the page on screen while it is pinned (the drawing: one star lit, not a column of them)
        row.MouseEnter += (_, _) => star.Visibility = Visibility.Visible;
        row.MouseLeave += (_, _) => star.Visibility = StarShown(b) ? Visibility.Visible : Visibility.Hidden;
        return row;
    }

    /// <summary>The star: pins a page at the end of Pinned, or takes it out. Kept; an id of a page that is gone stays in the list.</summary>
    void TogglePin(string id)
    {
        var list = PinToggled(_s.PinnedPages, id);
        _s.PinnedPages = list;
        SaveSettings();
        Log.Info(list.Contains(id) ? $"Sidebar: {id} pinned." : $"Sidebar: {id} unpinned.");
        BuildNav();
        if (NavOf(id) is { } b) RefocusNav(AutomationProperties.GetAutomationId(b));
    }

    /// <summary>
    /// BuildNav made every button new, so the one that had the focus is gone and Tab started again at the top: the focus goes to
    /// the new one with the same AutomationId (a group's title or tile, a page's row), once it is laid out.
    /// </summary>
    void RefocusNav(string automationId) => Dispatcher.BeginInvoke(() =>
    {
        var all = SideNavTop.Children.OfType<FrameworkElement>().SelectMany(c => c is Grid row ? row.Children.OfType<FrameworkElement>() : [c]);
        if (all.FirstOrDefault(x => AutomationProperties.GetAutomationId(x) == automationId && x.IsVisible) is { } e) e.Focus();
    }, System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>Pinned with <paramref name="id"/> taken out, or added at the end; null pinned = the default three.</summary>
    public static List<string> PinToggled(IEnumerable<string> pinned, string id)
    {
        var list = (pinned ?? PageRegistry.DefaultPinned).ToList();
        if (!list.Remove(id)) list.Add(id);
        return list;
    }

    /// <summary>
    /// Pinned with <paramref name="id"/> moved <paramref name="by"/> places (−1 up, +1 down) among the pinned ids, held at the ends;
    /// an id that isn't pinned leaves the list as it was. Null pinned = the default three.
    /// </summary>
    public static List<string> PinMoved(IEnumerable<string> pinned, string id, int by)
    {
        var list = (pinned ?? PageRegistry.DefaultPinned).Distinct().ToList();
        var at = list.IndexOf(id);
        if (at < 0) return list;
        var to = Math.Clamp(at + by, 0, list.Count - 1);
        list.RemoveAt(at);
        list.Insert(to, id);
        return list;
    }

    /// <summary>
    /// What Edit pinned pages saves: the pages ticked there, in its order, then the ids of <paramref name="original"/> whose page
    /// doesn't show now (a module that is off), so a page comes back pinned when it is turned on again, as with the star.
    /// </summary>
    public static List<string> PinnedSaved(IEnumerable<string> original, IEnumerable<string> edited, IEnumerable<string> shown)
    {
        var showing = shown.ToHashSet();
        var list = edited.Distinct().ToList();
        list.AddRange((original ?? PageRegistry.DefaultPinned).Distinct().Where(id => !showing.Contains(id) && !list.Contains(id)));
        return list;
    }

    /// <summary>A page's right-click menu in the sidebar: pin or unpin, move it in Pinned, and Edit pinned pages.</summary>
    ContextMenu NavMenu(PageEntry p)
    {
        var menu = new ContextMenu { LayoutTransform = ZoomTransform(_zoom) };
        var pinned = PageRegistry.PinnedShown(Pinned, PageOn).Select(x => x.Id).ToList();
        var at = pinned.IndexOf(p.Id);
        MenuItem Item(string text, string glyph, bool on, Action click)
        {
            var i = new MenuItem { Header = text, Tag = glyph, IsEnabled = on };
            i.Click += (_, _) => click();
            menu.Items.Add(i);
            return i;
        }
        if (at < 0) Item(Loc.T("Pin to the top"), "\uE734", true, () => TogglePin(p.Id));
        else
        {
            Item(Loc.T("Unpin"), "\uE735", true, () => TogglePin(p.Id));
            Item(Loc.T("Move up"), "", at > 0, () => MovePin(p.Id, -1));
            Item(Loc.T("Move down"), "", at < pinned.Count - 1, () => MovePin(p.Id, 1));
        }
        menu.Items.Add(new Separator());
        Item(Loc.T("Edit pinned pages…"), "", true, EditPinned);
        return menu;
    }

    /// <summary>Move up and Move down of a page's menu: the order is kept, the sidebar drawn again.</summary>
    void MovePin(string id, int by)
    {
        // moved among the pages Pinned shows: an id whose page is off doesn't take a step
        var showing = PageRegistry.PinnedShown(Pinned, PageOn).Select(x => x.Id).ToList();
        var moved = PinMoved(showing, id, by);
        _s.PinnedPages = PinnedSaved(Pinned, moved, PageRegistry.Shown(PageOn).Select(x => x.Id));
        SaveSettings();
        Log.Info($"Sidebar: {id} moved {(by < 0 ? "up" : "down")} in Pinned.");
        BuildNav();
    }

    /// <summary>Edit pinned pages (Pinned's pencil, a page's menu, Settings > Appearance): Save keeps the new list and its order.</summary>
    void EditPinned()
    {
        var w = new PinnedWindow(PageRegistry.Shown(PageOn), Pinned, p => PageText(p, p.Name), PageSettings.Resources) { Owner = this };
        w.ShowDialog();
        if (w.Saved is not { } list || list.SequenceEqual(Pinned)) return;
        _s.PinnedPages = list;
        SaveSettings();
        Log.Info($"Sidebar: Pinned is now {(list.Count == 0 ? "empty" : string.Join(", ", list))}.");
        BuildNav();
    }

    void PinnedEdit_Click(object sender, RoutedEventArgs e) => EditPinned();

    /// <summary>The pencil next to Pinned's title in the list: Edit pinned pages, always in sight.</summary>
    FrameworkElement PinnedHeadWithEdit(ToggleButton head)
    {
        var edit = new Button
        {
            Style = (Style)FindResource("NavStar"), Content = "", Margin = new Thickness(0, 0, 40, 0),
            VerticalAlignment = VerticalAlignment.Bottom, Height = 24, ToolTip = Loc.T("Edit pinned pages"),
        };
        AutomationProperties.SetName(edit, Loc.T("Edit pinned pages"));
        AutomationProperties.SetAutomationId(edit, "PinnedEdit");
        edit.Click += (_, _) => EditPinned();
        var g = new Grid();
        g.Children.Add(head);
        g.Children.Add(edit);
        return g;
    }

    // ------------------------------------------------------------ Drag a page: onto Pinned pins it, inside Pinned moves it, out of it unpins it

    const string DragFormat = "Pickroute.Page";
    Point _dragFrom;
    string _dragId;
    /// <summary>The pinned copies of the pages (their buttons in Pinned), so a drop knows it landed inside Pinned.</summary>
    readonly HashSet<RadioButton> _pinCopies = new();
    /// <summary>Pinned's title (the list) or label (the tiles), a drop on it pins the page first.</summary>
    FrameworkElement _pinHeadEl;
    Adorner _dropMark;

    /// <summary>
    /// Where a dragged page goes in the pinned pages that show: dropped on Pinned's title, first; on a pinned page, before it (or
    /// after it, in its lower half); anywhere else, out of Pinned if it came from there, else nowhere.
    /// </summary>
    public static List<string> PinDrop(IReadOnlyList<string> showing, string id, bool fromPinned, string target, bool onHead, bool lowerHalf)
    {
        // dropped on itself: nothing moves (it used to leave Pinned, as if dropped outside)
        if (!onHead && target == id) return showing.ToList();
        var list = showing.Where(x => x != id).ToList();
        if (onHead) { list.Insert(0, id); return list; }
        var at = target == null ? -1 : list.IndexOf(target);
        if (at < 0) return fromPinned ? list : showing.ToList();
        list.Insert(lowerHalf ? at + 1 : at, id);
        return list;
    }

    /// <summary>A page's button starts a drag once the pointer moves a few pixels with the button down (a click stays a click).</summary>
    void DragSource(RadioButton b, string id, bool pinnedCopy)
    {
        b.PreviewMouseLeftButtonDown += (_, e) => { _dragFrom = e.GetPosition(this); _dragId = id; };
        b.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragId != id) return;
            var d = e.GetPosition(this) - _dragFrom;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragId = null;
            DragDrop.DoDragDrop(b, new DataObject(DragFormat, (pinnedCopy ? "pinned:" : "page:") + id), DragDropEffects.Move);
            DropMark(null, false);
            if (b.IsMouseCaptured) b.ReleaseMouseCapture();
        };
    }

    /// <summary>The sidebar takes drops once (BuildNav draws its children again, not the panel).</summary>
    bool _dropHooked;

    void HookNavDrop()
    {
        if (_dropHooked || SideNavTop == null) return;
        _dropHooked = true;
        SideNavTop.AllowDrop = true;
        SideNavTop.Background ??= System.Windows.Media.Brushes.Transparent;   // the gaps between rows take the drop too
        SideNavTop.DragOver += (_, e) => NavDrag(e, drop: false);
        SideNavTop.Drop += (_, e) => NavDrag(e, drop: true);
        SideNavTop.DragLeave += (_, _) => DropMark(null, false);
    }

    void NavDrag(DragEventArgs e, bool drop)
    {
        e.Handled = true;
        if (e.Data.GetData(DragFormat) is not string data || _s == null) { e.Effects = DragDropEffects.None; return; }
        var fromPinned = data.StartsWith("pinned:", StringComparison.Ordinal);
        var id = data[(data.IndexOf(':') + 1)..];
        // what is under the pointer: a pinned page, Pinned's title, or anything else in the sidebar
        RadioButton target = null;
        var onHead = false;
        for (var d = e.OriginalSource as DependencyObject; d != null && d != SideNavTop; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
        {
            if (d == _pinHeadEl) { onHead = true; break; }
            if (d is RadioButton r && _navId.ContainsKey(r)) { target = r; break; }
        }
        var inPinned = target != null && _pinCopies.Contains(target);
        var lower = target != null && e.GetPosition(target).Y > target.ActualHeight / 2;
        var showing = PageRegistry.PinnedShown(Pinned, PageOn).Select(p => p.Id).ToList();
        var after = PinDrop(showing, id, fromPinned, inPinned ? _navId[target] : null, onHead, lower);
        var changes = !after.SequenceEqual(showing);
        e.Effects = changes ? DragDropEffects.Move : DragDropEffects.None;
        DropMark(changes && (inPinned || onHead) ? (onHead ? _pinHeadEl : target) : null, onHead || lower);
        if (!drop || !changes) return;
        DropMark(null, false);
        _s.PinnedPages = PinnedSaved(Pinned, after, PageRegistry.Shown(PageOn).Select(p => p.Id));
        SaveSettings();
        Log.Info(after.Contains(id) == showing.Contains(id) ? $"Sidebar: {id} moved in Pinned (dragged)." : after.Contains(id) ? $"Sidebar: {id} pinned (dragged)." : $"Sidebar: {id} unpinned (dragged out).");
        // after the drop, not inside it: BuildNav takes away the button the drag started from
        Dispatcher.BeginInvoke(BuildNav);
    }

    /// <summary>The 2 px accent line where a dragged page would land (over or under a pinned page, under Pinned's title); null hides it.</summary>
    void DropMark(FrameworkElement on, bool below)
    {
        if (_dropMark != null) { AdornerLayer.GetAdornerLayer(_dropMark.AdornedElement)?.Remove(_dropMark); _dropMark = null; }
        if (on == null || AdornerLayer.GetAdornerLayer(on) is not { } layer) return;
        _dropMark = new DropLine(on, below);
        layer.Add(_dropMark);
    }

    sealed class DropLine(UIElement on, bool below) : Adorner(on)
    {
        protected override void OnRender(System.Windows.Media.DrawingContext dc)
        {
            var size = AdornedElement.RenderSize;
            dc.DrawRectangle(Ui.Accent, null, new Rect(8, below ? size.Height - 1 : -1, Math.Max(0, size.Width - 16), 2));
        }

        protected override System.Windows.Media.HitTestResult HitTestCore(System.Windows.Media.PointHitTestParameters p) => null;
    }

    /// <summary>The list's stars, by their row's button, and whether that page is pinned.</summary>
    readonly Dictionary<RadioButton, (Button Star, bool Pinned)> _stars = new();

    bool StarShown(RadioButton b) => _stars.TryGetValue(b, out var s) && s.Pinned && b.IsChecked == true;

    bool _marking;

    /// <summary>
    /// The page on screen is checked everywhere it shows (Pinned and its group), every other one not. A closed group tile that
    /// holds it gets the NavMark, so you see where you are.
    /// </summary>
    void MarkNav()
    {
        _marking = true;
        try { foreach (var (b, id) in _navId) b.IsChecked = id == _page; }
        finally { _marking = false; }
        foreach (var (b, s) in _stars) if (!b.IsMouseOver) s.Star.Visibility = StarShown(b) ? Visibility.Visible : Visibility.Hidden;
        // a closed group tile marks the page on screen inside it, unless Pinned already shows it lit
        var group = PageRegistry.Find(_page)?.Group;
        var litInPinned = _navs.TryGetValue(_page, out var l) && l.Count > 1;
        foreach (var (g, (head, _)) in _navGroups)
        {
            if (_listNow) continue;
            head.ApplyTemplate();
            var lit = g == group && head.IsChecked != true && !litInPinned;
            if (head.Template.FindName("bar", head) is Border bar) bar.Visibility = lit ? Visibility.Visible : Visibility.Hidden;
            // and the tile is lit as a page picked is (Surface2, the icon in Accent, the name white SemiBold): on Profiles with
            // Steam closed no tile was lit, only the 3 px mark showed where you are
            LightGroupTile(head, lit);
        }
        PageIntoView();
    }

    /// <summary>A closed group's tile lit like the page picked (the Nav tile's IsChecked look), or back to its own look.</summary>
    void LightGroupTile(ToggleButton head, bool lit)
    {
        if (head.Template.FindName("icon", head) is TextBlock icon)
        {
            if (lit) icon.Foreground = Ui.Accent; else icon.ClearValue(TextBlock.ForegroundProperty);
        }
        if (head.Template.FindName("b", head) is Border b)
        {
            if (lit) b.Background = (System.Windows.Media.Brush)FindResource("Surface2"); else b.ClearValue(Border.BackgroundProperty);
        }
        if (lit)
        {
            head.Foreground = System.Windows.Media.Brushes.White;
            head.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            head.ClearValue(ForegroundProperty);
            head.ClearValue(FontWeightProperty);
        }
    }

    /// <summary>Settings > Appearance > Sidebar: Automatic, Expanded or Compact.</summary>
    void SideModeBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_s == null || SideModeBox.SelectedIndex < 0) return;
        var mode = (SideMode)SideModeBox.SelectedIndex;
        if (mode == _s.SideMode) return;
        _s.SideMode = mode;
        SaveSettings();
        Log.Info($"Sidebar: {mode}.");
        _listNow = PageRegistry.ShowList(mode, ActualWidth / _zoom, _listNow);
        BuildNav();
    }
}
