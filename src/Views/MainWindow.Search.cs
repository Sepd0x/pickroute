using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Search, Ctrl+K, in the top bar: the sidebar's pages, Quick actions and every setting, in one list. The same words as Find a
// setting (FindSettings): a word of the query starts a word of the name, what it does or its extra words.
public partial class MainWindow
{
    /// <summary>One result: its name, what it is (Page, Action, Setting), where (the group), the words it is found by, its icon, what a pick does.</summary>
    public sealed record SearchHit(string Title, string Kind, string Detail, string Words, string Glyph, Action Run, bool IsSetting = false, System.Windows.Media.Geometry Mark = null);

    List<SearchHit> _searchAll = new();
    List<SearchHit> _searchShown = new();
    int _searchAt;

    void SearchOpen_Click(object sender, MouseButtonEventArgs e) => OpenSearch();

    /// <summary>Opens the search (Ctrl+K or a click on the field): the list of what can be found is made now, from the window as it is.</summary>
    void OpenSearch()
    {
        if (!TopBarActs(LayerOpen())) { FocusTopLayer(); return; }   // a page or setting picked here opened under the layer
        // one menu at a time: the Quick actions menu closes (it stayed open under the search)
        QuickMenuBtn.IsChecked = false;
        CloseNoticePop();
        _searchAll = SearchItems();
        SearchBox.Text = "";
        ShowSearch();
        SearchPop.IsOpen = true;
        Dispatcher.BeginInvoke(() => { SearchBox.Focus(); Keyboard.Focus(SearchBox); }, DispatcherPriority.Input);
    }

    void SearchPop_Closed(object sender, EventArgs e) => SearchBox.Text = "";

    /// <summary>The pages that show, the Quick actions that show, and the settings that show (by their group).</summary>
    List<SearchHit> SearchItems()
    {
        var list = new List<SearchHit>();
        foreach (var p in PageRegistry.Shown(PageOn))
        {
            var group = p.Group == NavGroup.Bottom ? "" : Loc.T(PageRegistry.GroupLook(p.Group).Name);
            var id = p.Id;
            list.Add(new(PageText(p, p.Name), Loc.T("Page"), group, $"{p.Name} {p.Id} {PageText(p, p.Tip)}", p.Glyph, () => ShowPage(id), Mark: MarkOf(p)));
        }
        if (_s?.Parts.Accounts != false)
            list.Add(new(Loc.T("Next account"), Loc.T("Action"), _s?.HotkeySwitch ?? "", "Next account switch account login rotation Quick actions", "", () => QaNext_Click(this, null)));
        if (_s?.Parts.Phone != false)
        {
            list.Add(new(Loc.T("Change IP & rejoin"), Loc.T("Action"), _s?.HotkeyRejoin ?? "", "Change IP & rejoin reconnect server new IP Quick actions", "", () => QaRejoin_Click(this, null)));
            list.Add(new(Loc.T("Change IP"), Loc.T("Action"), "", "Change IP new IP phone Quick actions", "", () => QaChange_Click(this, null)));
        }
        // Profiles' copy from a link was only in the template's copy menu: found here by the words people use for it
        if (_s?.PartProfiles != false)
            list.Add(new(Loc.T("Copy a look from a Steam profile link"), Loc.T("Action"), Loc.T("Profiles"),
                "Copy look profile link Steam clone avatar picture name bio template Profiles", "", () => _ = LookFromLink(null)));
        list.AddRange(HelpHits(() => OpenTour(auto: false), () => OpenFeedback("problem"), () => OpenFeedback("idea"),
            url => { if (OpenUrl(url) is string why) Toast(why, Tone.Warn); }));
        foreach (var s in SettingsIndex().Where(s => ShownInSettings(s.Target)))
        {
            var hit = s;
            list.Add(new(s.Title, Loc.T("Setting"), s.Group, $"{s.Words} {s.Text}", "", () => OpenSetting(hit), IsSetting: true));
        }
        return list;
    }

    /// <summary>The website's guides, found by Help in Ctrl+K.</summary>
    public const string GuidesUrl = "https://sepd0x.github.io/pickroute/guides/";

    /// <summary>
    /// Help in Ctrl+K: "help" (or what you'd type when stuck) finds the tour, the guides, Report a problem and Suggest an idea. Before,
    /// the search knew pages, actions and settings only, and "help" found nothing.
    /// </summary>
    public static List<SearchHit> HelpHits(Action tour, Action problem, Action idea, Action<string> open)
    {
        var help = Loc.T("Help");
        const string glyph = "";
        return new()
        {
            new(Loc.T("Guides on the website"), help, "", "Help guides how to manual FAQ docs website support", glyph, () => open(GuidesUrl)),
            new(Loc.T(Texts.TourAgain), help, "", "Help tour start again first steps how to", glyph, tour),
            new(Loc.T("Report a problem"), help, "", "Help report problem bug error broken crash support", glyph, problem),
            new(Loc.T("Suggest an idea"), help, "", "Help suggest idea feature request feedback", glyph, idea),
        };
    }

    /// <summary>A setting that shows in Settings now: nothing between it and its group is hidden (a part that is off, a developer option).</summary>
    bool ShownInSettings(FrameworkElement t)
    {
        for (DependencyObject d = t; d != null && d != SetGroups && d != PagePanelGroups; d = LogicalTreeHelper.GetParent(d) ?? System.Windows.Media.VisualTreeHelper.GetParent(d))
            // a whole group hidden because another section or page shows (ShowSection, the panel) still counts: picking it shows it
            if (d is UIElement { Visibility: Visibility.Collapsed } && !(d is HeaderedContentControl && LogicalTreeHelper.GetParent(d) is var p && (p == SetGroups || p == PagePanelGroups))) return false;
        return true;
    }

    /// <summary>A setting picked: its section of Settings, or its page with the panel, opens; it scrolls to it and blinks (as Find a setting does).</summary>
    void OpenSetting(SettingEntry s)
    {
        if (!InPagePanel(s.Target)) NavSettings.IsChecked = true;
        Dispatcher.BeginInvoke(() => ShowSetting(s), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The results for a query: with no words, the pages and the Quick actions (the settings are many: they come with a word);
    /// with words, the best eight of everything (FindSettings' order: the name first).
    /// </summary>
    public static List<SearchHit> SearchResults(string query, IReadOnlyList<SearchHit> all, int max = 8)
    {
        if (string.IsNullOrWhiteSpace(query)) return all.Where(h => !h.IsSetting).Take(max + 4).ToList();
        var items = all.Select(h => (h.Title, $"{h.Detail} {h.Kind}", "", h.Words)).ToList();
        return FindSettings(query, items, max).Select(i => all[i]).ToList();
    }

    void SearchBox_Changed(object sender, TextChangedEventArgs e) => ShowSearch();

    void ShowSearch()
    {
        _searchShown = SearchResults(SearchBox.Text, _searchAll);
        _searchAt = 0;
        SearchList.Children.Clear();
        var style = (Style)((FrameworkElement)SearchPop.Child).FindResource("SearchRow");
        for (var i = 0; i < _searchShown.Count; i++)
        {
            var h = _searchShown[i];
            var row = new DockPanel();
            // a page with another company's symbol (Discord's) shows it like the other icons: Muted, 11 px (the ink of a 15 px line icon), in the same 28 px column
            if (h.Mark != null)
                row.Children.Add(new System.Windows.Shapes.Path { Data = h.Mark, Fill = Ui.Muted, Stretch = System.Windows.Media.Stretch.Uniform, Width = 11, Height = 11,
                    Margin = new Thickness(2, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center });
            else
                row.Children.Add(new TextBlock { Text = h.Glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 15, Foreground = Ui.Muted, Width = 28, VerticalAlignment = VerticalAlignment.Center });
            var right = new TextBlock { Text = string.Join(" · ", new[] { h.Detail, h.Kind }.Where(x => !string.IsNullOrEmpty(x))), FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            row.Children.Add(new TextBlock { Text = h.Title, FontSize = 13, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = style, Content = row, Tag = i == 0 ? "on" : null };
            System.Windows.Automation.AutomationProperties.SetName(b, $"{h.Title}, {h.Kind}");
            var at = i;
            b.Click += (_, _) => PickSearch(at);
            SearchList.Children.Add(b);
        }
        SearchNone.Visibility = _searchShown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Up and Down move the pick, Enter opens it, Escape closes the search.</summary>
    void SearchBox_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { SearchPop.IsOpen = false; e.Handled = true; return; }
        if (e.Key == Key.Enter) { if (_searchShown.Count > 0) PickSearch(_searchAt); e.Handled = true; return; }
        if (e.Key is not (Key.Down or Key.Up) || _searchShown.Count == 0) return;
        _searchAt = (_searchAt + (e.Key == Key.Down ? 1 : -1) + _searchShown.Count) % _searchShown.Count;
        for (var i = 0; i < SearchList.Children.Count; i++) ((Button)SearchList.Children[i]).Tag = i == _searchAt ? "on" : null;
        e.Handled = true;
    }

    void PickSearch(int i)
    {
        if (i < 0 || i >= _searchShown.Count) return;
        var h = _searchShown[i];
        SearchPop.IsOpen = false;
        Log.Info($"Search: {Loc.En(h.Kind)} {Loc.En(h.Title)}.");
        h.Run();
    }
}
