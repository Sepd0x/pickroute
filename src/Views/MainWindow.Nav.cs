using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

// The sidebar, drawn from PageRegistry: the app's pages and, later, the modules' ones. Nothing about the pages is in the XAML.
public partial class MainWindow
{
    /// <summary>Every button of a page in the sidebar, by the page's id (a pinned page has two: in Pinned and in its group).</summary>
    readonly Dictionary<string, List<RadioButton>> _navs = new();
    readonly Dictionary<RadioButton, string> _navId = new();

    /// <summary>The page on screen.</summary>
    string _page = "Connection";

    // The app's pages by their old names, so the code that opens one (NavRegions.IsChecked = true) reads as before
    RadioButton NavNet => NavOf("Connection");
    RadioButton NavServers => NavOf("Servers");
    RadioButton NavRegions => NavOf("Regions");
    RadioButton NavAccounts => NavOf("Accounts");
    RadioButton NavConfigs => NavOf("Configs");
    RadioButton NavProfiles => NavOf("Profiles");
    RadioButton NavLog => NavOf("Log");
    RadioButton NavSettings => NavOf("Settings");

    /// <summary>The page's main button (in its group, not the pinned copy), or null while it isn't in the sidebar.</summary>
    RadioButton NavOf(string id) => _navs.TryGetValue(id, out var l) && l.Count > 0 ? l[^1] : null;

    /// <summary>The element that shows a page: the app's own pages. A module's page will be what the app builds from its declared UI.</summary>
    FrameworkElement PageOf(string id) => id switch
    {
        "Connection" => PageNet, "Servers" => PageServers, "Regions" => PageRegions, "Accounts" => PageAccounts,
        "Configs" => PageConfigs, "Profiles" => PageProfiles, "Log" => PageLog, "Settings" => PageSettings, _ => null,
    };

    /// <summary>A page shows in the sidebar: the app's foot always, a part's page while its part is on.</summary>
    bool PageOn(PageEntry p) => p.Group == NavGroup.Bottom || _s == null || NavShown(_s.Parts, p.Id);

    /// <summary>A page's name and tooltip in the app's language (a module from outside sends its own already).</summary>
    static string PageText(PageEntry p, string text) => text == null ? null : p.Translated ? Loc.T(text) : text;

    /// <summary>(Re)draws the sidebar from the registry: the pages that show, by group, the foot (Log, Settings) at the bottom.</summary>
    void BuildNav()
    {
        if (SideNavTop == null) return;
        foreach (var b in _navId.Keys) if (b.Name.Length > 0 && FindName(b.Name) == b) UnregisterName(b.Name);
        SideNavTop.Children.Clear();
        SideNavBottom.Children.Clear();
        _navs.Clear();
        _navId.Clear();
        foreach (var p in PageRegistry.Shown(PageOn))
            (p.Group == NavGroup.Bottom ? SideNavBottom : SideNavTop).Children.Add(NavButton(p, main: true));
        // the page on screen left the sidebar: Regions, which is always there
        if (!_navs.ContainsKey(_page)) _page = "Regions";
        MarkNav();
        if (SideBar.ActualHeight > 0) FitSideNav();
    }

    /// <summary>A page's tile: the Nav style (the icon over the name), its tooltip, its UI Automation name; the main one also by FindName.</summary>
    RadioButton NavButton(PageEntry p, bool main)
    {
        var b = new RadioButton
        {
            Style = (Style)FindResource("Nav"), Tag = p.Glyph, Content = PageText(p, p.Name), ToolTip = PageText(p, p.Tip),
            GroupName = "nav-" + _navId.Count,   // each its own: the code keeps one page checked (MarkNav), in Pinned and in its group
        };
        if (main && p.AutomationId is string aid)
        {
            b.Name = aid;
            RegisterName(aid, b);
        }
        AutomationProperties.SetAutomationId(b, main ? p.AutomationId ?? "Nav_" + p.Id : "Pin_" + p.Id);
        b.Checked += Nav_Checked;
        _navId[b] = p.Id;
        (_navs.TryGetValue(p.Id, out var l) ? l : _navs[p.Id] = new()).Add(b);
        return b;
    }

    bool _marking;

    /// <summary>The page on screen is checked everywhere it shows (Pinned and its group), every other one not.</summary>
    void MarkNav()
    {
        _marking = true;
        try { foreach (var (b, id) in _navId) b.IsChecked = id == _page; }
        finally { _marking = false; }
    }
}
