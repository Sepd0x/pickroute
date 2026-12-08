using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SRT;

// Ctrl+F puts the keyboard in the search of the page that is open (Accounts, Servers, Idle, Achievements, the Log...), as Settings
// already did with Find a setting. A page with no search, or a layer, a page's panel or a menu of the top bar over the page: the key
// does nothing here.
public partial class MainWindow
{
    /// <summary>
    /// The search box Ctrl+F goes to on a page (its x:Name), or null: none on that page, a panel of the page over it (Compare,
    /// History, Apply to accounts) or the box not on screen. Copy config has its own filter, so there it is that one.
    /// <paramref name="shown"/> says whether an element of the window (by x:Name) is on screen.
    /// </summary>
    public static string PageFindBox(string page, Func<string, bool> shown)
    {
        var box = page switch
        {
            "Servers" => "ServerSearch",
            "Accounts" => "AccSearch",
            "Configs" => shown("CfgComparePanel") ? null : shown("CfgCopyPanel") ? "CfgToSearch" : "CfgAccSearch",
            "Crosshairs" => shown("XhApplyPanel") ? null : "XhSearch",
            "Achievements" => shown("AchHistoryPanel") ? null : "AchSearch",
            "Idle" => "IdleSearch",
            "Log" => "LogSearch",
            "Settings" => "SetFind",
            _ => null,
        };
        return box != null && shown(box) ? box : null;
    }

    /// <summary>After the window's own keys (OnPreviewKeyDown): Settings' Ctrl+F is taken there first.</summary>
    void PageFindKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (LayerOpen() || PagePanel.Visibility == Visibility.Visible || NoticePop.IsOpen || MenuOwnsKeys(SearchPop.IsOpen, QuickMenu.IsOpen)) return;
        if (PageFindBox(_page, n => FindName(n) is UIElement u && u.IsVisible) is not { } name || FindName(name) is not TextBox box || !box.IsEnabled) return;
        box.Focus();
        box.SelectAll();
        e.Handled = true;
    }
}
