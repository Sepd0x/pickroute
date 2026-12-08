using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Page settings: a page's own settings open on the page, in a panel on the right, instead of sending you to a Settings page of
// every group. Each setting lives in one place: the groups of a page leave Settings when the window is made (MovePageGroups) and
// stay in the panel. Find a setting and Ctrl+K still find them, and open them on their page.
public partial class MainWindow
{
    /// <summary>
    /// A page's own groups (English names), by the page's tag (its title's Page settings link), in the order they show in its
    /// panel. Regions has none: its gear opens a strip on the page (RegionsInfo).
    /// </summary>
    public static readonly Dictionary<string, string[]> PageSettingsGroups = new()
    {
        ["net"] = ["Protection", "Mobile data", "Change IP"],
        // Protection first on Servers too, as the whole page showed before (CS2 only through the phone, Use the app with protection
        // off, on and off with CS2). There is one panel: the same group shows on both pages, and Find a setting opens it on Connection.
        ["servers"] = ["Protection", "Player flags"],
        ["accounts"] = ["View", "Weekly drops"],
        // the network the test runs on
        ["networktest"] = ["Mobile data"],
    };

    /// <summary>
    /// The app's sections that also change what a page does: links under its panel. A page with no groups of its own (Configs,
    /// Profiles) opens Settings at the first of them, as its Page settings did before.
    /// </summary>
    public static readonly Dictionary<string, string[]> PageSettingsAlso = new()
    {
        ["net"] = ["Quick actions and keys"],
        ["servers"] = ["Steam and CS2"],
        ["accounts"] = ["Quick actions and keys", "Steam and CS2", "Privacy"],
        ["configs"] = ["Steam and CS2"],
        ["profiles"] = ["Steam and CS2", "Privacy"],
        // the pages that show an account's or a network's name also lead to Privacy (Hide usernames)
        ["networktest"] = ["Steam and CS2", "Privacy"],
        ["crosshairs"] = ["Steam and CS2"],
        ["idle"] = ["Steam and CS2", "Modules", "Privacy"],
        ["achievements"] = ["Steam and CS2", "Modules", "Privacy"],
        ["cleanup"] = ["Steam and CS2", "Modules"],
    };

    /// <summary>The page each tag opens (the ids of PageRegistry).</summary>
    public static readonly Dictionary<string, string> PageTitles = new()
    {
        ["net"] = "Connection", ["servers"] = "Servers", ["networktest"] = "NetworkTest", ["accounts"] = "Accounts", ["configs"] = "Configs",
        ["crosshairs"] = "Crosshairs", ["idle"] = "Idle", ["achievements"] = "Achievements", ["profiles"] = "Profiles", ["cleanup"] = "Cleanup",
    };

    /// <summary>The page whose panel has a group, or null for a group of Settings.</summary>
    public static string PageOfGroup(string group) => PageSettingsGroups.FirstOrDefault(kv => kv.Value.Contains(group)).Key;

    string _panelPage;

    /// <summary>
    /// Once, before the texts are translated: each page's own groups move from Settings to the panel, in the order of
    /// PageSettingsGroups. They keep their switches, names and handlers; only where they show changes.
    /// </summary>
    void MovePageGroups()
    {
        foreach (var name in PageSettingsGroups.Values.SelectMany(g => g))
        {
            if (SetGroups.Children.OfType<HeaderedContentControl>().FirstOrDefault(h => h.Header as string == name) is not { } group) continue;
            SetGroups.Children.Remove(group);
            PagePanelGroups.Children.Add(group);
        }
    }

    void PageSettingsLink_Click(object sender, RoutedEventArgs e) => OpenPagePanel((sender as FrameworkElement)?.Tag as string);

    /// <summary>Settings' lower list: a page's settings open on that page; Modules shows the pages on and off in Settings.</summary>
    void SetPageNav_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string page) return;
        if (page == "modules") ShowSection("Modules");
        else OpenPagePanel(page);
    }

    /// <summary>Opens a page with its panel: the page's groups, the others hidden, and the app's sections that touch it as links.</summary>
    void OpenPagePanel(string page)
    {
        if (page == null || !PageTitles.TryGetValue(page, out var id)) return;
        if (!PageSettingsGroups.TryGetValue(page, out var groups))
        {
            if (PageSettingsAlso.TryGetValue(page, out var only))
            {
                ClosePagePanel();
                NavSettings.IsChecked = true;
                Dispatcher.BeginInvoke(() => ShowSection(only[0]), DispatcherPriority.Loaded);
            }
            return;
        }
        if (_page != id) ShowPage(id);
        _panelPage = page;
        foreach (var h in PagePanelGroups.Children.OfType<HeaderedContentControl>())
            h.Visibility = groups.Contains(Loc.En(h.Header as string)) ? Visibility.Visible : Visibility.Collapsed;
        PagePanelTitle.Text = Loc.F("{0} settings", Loc.T(PageRegistry.Find(id)?.Name ?? id));
        PagePanelLinks.Children.Clear();
        foreach (var s in PageSettingsAlso.GetValueOrDefault(page) ?? [])
        {
            var b = new Button { Style = (Style)FindResource("LinkBtn"), Content = Loc.T(s), Tag = s, Margin = new Thickness(0, 0, 16, 4) };
            b.Click += SetSectionLink_Click;
            PagePanelLinks.Children.Add(b);
        }
        PagePanelAlso.Visibility = PagePanelLinks.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PagePanel.Visibility = Visibility.Visible;
        PagePanelScroll.ScrollToTop();
        Log.Info($"Page settings: {id}.");
    }

    /// <summary>
    /// Opens a page's panel with one of its groups at the top (Servers' Player flags link): the groups keep their order, the panel
    /// is scrolled down to that one once it is laid out.
    /// </summary>
    void OpenPanelAt(string page, string group)
    {
        OpenPagePanel(page);
        if (_panelPage != page) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (PagePanelGroups.Children.OfType<HeaderedContentControl>().FirstOrDefault(h => Loc.En(h.Header as string) == group) is not { IsVisible: true } g
                || PagePanelScroll.Content is not UIElement content) return;
            PagePanelScroll.ScrollToVerticalOffset(PanelGroupOffset(g.TranslatePoint(new Point(0, 0), content).Y));
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Space left over a group brought to the top of the panel.</summary>
    public const double PanelGroupGap = 12;

    /// <summary>Where the panel scrolls to put a group at its top: <see cref="PanelGroupGap"/> over its title, never below 0.</summary>
    public static double PanelGroupOffset(double groupTop) => Math.Max(0, groupTop - PanelGroupGap);

    void ClosePagePanel()
    {
        if (PagePanel == null) return;
        PagePanel.Visibility = Visibility.Collapsed;
        _panelPage = null;
    }

    void PagePanelClose_Click(object sender, RoutedEventArgs e) => ClosePagePanel();

    /// <summary>A click on the dimmed page, outside the panel, closes it.</summary>
    void PagePanelShade_Down(object sender, System.Windows.Input.MouseButtonEventArgs e) { ClosePagePanel(); e.Handled = true; }

    /// <summary>The panel closes when another page opens: it belongs to the page it was opened on.</summary>
    public static bool PanelStays(string panelPage, string pageId) => panelPage != null && PageTitles.GetValueOrDefault(panelPage) == pageId;

    /// <summary>Esc closes the panel while it is open and no dialog is on top.</summary>
    public static bool PagePanelEsc(bool open, bool dialogOpen, System.Windows.Input.Key key) => open && !dialogOpen && key == System.Windows.Input.Key.Escape;

    // ------------------------------------------------------------ Accounts > Page settings > View

    /// <summary>The View box's pick as it is saved: Automatic (null), Always table ("rows"), Always cards ("cards").</summary>
    public static string AccViewOf(int index) => index switch { 1 => "rows", 2 => "cards", _ => null };

    public static int AccViewIndex(string view) => view switch { "rows" => 1, "cards" => 2, _ => 0 };

    void AccViewBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_uiLock || !IsLoaded || AccViewBox.SelectedIndex < 0) return;
        var view = AccViewOf(AccViewBox.SelectedIndex);
        if (view == _s.AccountsView) return;
        _s.AccountsView = view;
        SaveSettings();
        ApplyAccountView();
    }
}
