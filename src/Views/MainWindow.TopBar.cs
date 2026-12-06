using System.Windows;

namespace SRT;

// The top bar's search field in a narrow window. It is 250 px wide, after "Pickroute / Page" and before the bell; at the 1020 px
// minimum, and on a laptop at 125 to 200 % scale, that left no room and the field ran under the state chip with the bell hidden
// under it. Now it gives up width first (the bell keeps its place), and drops the Ctrl+K box under 170 px so the words keep room.
public partial class MainWindow
{
    /// <summary>The field's widest, as drawn (docs/DESIGN.md), and its narrowest: the magnifier alone.</summary>
    public const double SearchMax = 250, SearchMin = 28, SearchKeyFrom = 170;

    void TopBar_SizeChanged(object sender, SizeChangedEventArgs e) => FitSearch();

    void FitSearch()
    {
        if (TopBarLeft == null || SearchOpen == null || TopBarLeft.ActualWidth <= 0) return;
        // what sits beside the field in the same row: the crumbs (the separator's 8 px each side), the field's 24 px gap, the bell
        // and its 8 px gap; the activity pill after it fills what is left
        var crumbs = (CrumbApp.Visibility == Visibility.Visible ? CrumbApp.ActualWidth + CrumbSep.ActualWidth + 16 : 0) + PageTitle.ActualWidth;
        var width = SearchWidth(TopBarLeft.ActualWidth, crumbs, NoticeBell.ActualWidth + 8);
        if (Math.Abs(SearchOpen.Width - width) >= 0.5) SearchOpen.Width = width;
        SearchKey.Visibility = width < SearchKeyFrom ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The search field's width in a top bar row of <paramref name="row"/> px: 250 when it fits, less when it doesn't, never under 28.</summary>
    public static double SearchWidth(double row, double crumbs, double bell) => Math.Clamp(Math.Floor(row - crumbs - 24 - bell), SearchMin, SearchMax);
}
