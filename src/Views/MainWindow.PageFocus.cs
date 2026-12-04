using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SRT;

// The keyboard on the module pages (Crosshairs, Achievements, Idle, Network test): a panel or a question takes the focus when it
// opens and gives it back to the control it was opened from; a change that hides or turns off the control with the focus puts it
// on the next one that makes sense, so Tab never starts again from the top of the window.
public partial class MainWindow
{
    /// <summary>The control a panel or a question was opened from: for a menu's item, the button the menu hangs from (its ⋯).</summary>
    static IInputElement OpenerOf(object sender) =>
        sender is MenuItem { Parent: ContextMenu { PlacementTarget: IInputElement b } } ? b : sender as IInputElement;

    /// <summary>The focus to the first of these that can take it, once the page has drawn the change (a menu closing gives it back first).</summary>
    void FocusLater(params IInputElement[] to) => Dispatcher.BeginInvoke(() => FocusFirst(to), DispatcherPriority.ContextIdle);

    /// <summary>
    /// Only when the focus was lost (it is on nothing, on the window, or on a control the change hid or turned off): to the first of
    /// these that can take it, while <paramref name="page"/> shows.
    /// </summary>
    void FocusIfLost(UIElement page, params IInputElement[] to) => Dispatcher.BeginInvoke(() =>
    {
        if (page?.IsVisible != true || !FocusLost(Keyboard.FocusedElement, this)) return;
        FocusFirst(to);
    }, DispatcherPriority.ContextIdle);

    /// <summary>The focus is lost: on nothing, on the window itself, or on a control that is hidden or turned off.</summary>
    public static bool FocusLost(IInputElement focused, IInputElement window) =>
        focused == null || focused == window || focused is UIElement { IsVisible: false } or UIElement { IsEnabled: false };

    static void FocusFirst(IEnumerable<IInputElement> to)
    {
        foreach (var c in to)
            if (c is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } u && u.Focus()) return;
    }

    /// <summary>After a list is filled again, the focus back on the tick of the row at <paramref name="index"/> (the same game as before).</summary>
    void FocusRowTick(ItemsControl list, int index)
    {
        if (index < 0) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(index) is DependencyObject row && Inside<CheckBox>(row) is CheckBox tick) tick.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The first <typeparamref name="T"/> drawn inside <paramref name="d"/>.</summary>
    static T Inside<T>(DependencyObject d) where T : DependencyObject
    {
        if (d == null) return null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (Inside<T>(c) is T deeper) return deeper;
        }
        return null;
    }
}
