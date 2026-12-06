using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SRT;

/// <summary>A line of a long menu: its text, its glyph (Tag), a tooltip, and what a click does.</summary>
public sealed class MenuLine
{
    public string Text { get; init; }
    public string Glyph { get; init; } = "";
    public string Tip { get; init; }
    public Action Pick { get; init; }
}

// Menus of very many lines: the game picker of Achievements (a library can have hundreds of thousands of games) and the menus of
// accounts (hundreds). Every line was a MenuItem made before the menu opened: a library of 300,000 stopped the window for minutes
// and took gigabytes. Here the lines are data and the menu makes only the ones in sight (MainWindow.xaml, ListMenuTemplate).
public partial class MainWindow
{
    /// <summary>A long line's tooltip: its whole text when the menu would cut it.</summary>
    public static string ListMenuTip(string text) => text is { Length: > 60 } ? text : null;

    /// <summary>A menu under <paramref name="target"/> of <see cref="MenuLine"/>s (and <see cref="Separator"/>s), made as it scrolls.</summary>
    ContextMenu ListMenu(UIElement target, IList<object> lines, PlacementMode placement = PlacementMode.Bottom)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = target, Placement = placement, LayoutTransform = ZoomTransform(_zoom),
            Template = (ControlTemplate)FindResource("ListMenuTemplate"), ItemContainerStyleSelector = new ListMenuStyles((Style)FindResource("ListMenuItem")),
        };
        VirtualizingPanel.SetIsVirtualizing(menu, true);
        // Standard, not Recycling: a separator is its own container, and a recycled MenuItem would be handed to it
        VirtualizingPanel.SetVirtualizationMode(menu, VirtualizationMode.Standard);
        menu.ItemsSource = lines;
        return menu;
    }

    void ListMenuItem_Click(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as MenuLine)?.Pick?.Invoke();

    /// <summary>The MenuItem style for the lines; a separator keeps its own.</summary>
    sealed class ListMenuStyles(Style line) : StyleSelector
    {
        public override Style SelectStyle(object item, DependencyObject container) => item is MenuLine ? line : null;
    }
}
