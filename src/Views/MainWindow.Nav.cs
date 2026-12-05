using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        if (pinned.Count > 0)
        {
            var (pinHead, pinItems) = (_listNow ? NavHead(PinnedKey, Loc.T("Pinned"), pinned.Count) : PinnedLabel(), new List<FrameworkElement>());
            SideNavTop.Children.Add(pinHead);
            foreach (var p in pinned) SideNavTop.Children.Add(Track(pinItems, NavItem(p, main: false)));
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

    /// <summary>The tiles' Pinned label: a small star and PINNED, 22 px, in Faint.</summary>
    FrameworkElement PinnedLabel()
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 22 };
        s.Children.Add(new TextBlock { Text = "", FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 7, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(new TextBlock { Text = Loc.T("Pinned").ToUpper(Loc.Culture), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return s;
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
