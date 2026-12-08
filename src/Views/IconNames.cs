using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace SRT;

/// <summary>
/// A button that shows only an icon (a Segoe Fluent glyph as its content: Minimize, Close, Copy IP, Delete snapshot...)
/// told Narrator and other screen readers the icon's private character, so they said nothing useful. Such a button now takes its
/// tooltip as its name for them, bound so a tooltip the code changes later (rows or cards) follows. A switch or button whose content
/// is a panel of lines (Settings' switches, Discord's, the page links in Settings) takes its first line. A name set in the XAML wins.
/// </summary>
public static class IconNames
{
    static bool _hooked;

    /// <summary>With Loc.Hook, first thing in Main (WPF caches a type's class handlers the first time one of its instances is used).</summary>
    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Name((ButtonBase)s)));
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.SizeChangedEvent, new RoutedEventHandler((s, _) => Name((ButtonBase)s)));
    }

    /// <summary>Only a glyph from the private use area (U+E000 to U+F8FF), alone: what Segoe Fluent Icons draws.</summary>
    public static bool IsIcon(object content) => content is string s && s.Length == 1 && s[0] >= (char)0xE000 && s[0] <= (char)0xF8FF;

    public static void Name(ButtonBase b)
    {
        if (!string.IsNullOrEmpty(AutomationProperties.GetName(b)) || BindingOperations.IsDataBound(b, AutomationProperties.NameProperty)) return;
        if (IsIcon(b.Content))
        {
            BindingOperations.SetBinding(b, AutomationProperties.NameProperty, new Binding(nameof(FrameworkElement.ToolTip)) { Source = b, Mode = BindingMode.OneWay, Converter = TipText.Instance });
            return;
        }
        // A switch, a choice or a button whose content is a panel of lines (the setting's name over what it does; an icon next to
        // them): the screen reader read nothing, as UI Automation names a control only by text content. Its name is the first line
        // that isn't an icon, bound so the line's language (Loc) follows
        if (b.Content is Panel p && FirstLine(p) is TextBlock line)
            BindingOperations.SetBinding(b, AutomationProperties.NameProperty, new Binding(nameof(TextBlock.Text)) { Source = line, Mode = BindingMode.OneWay });
    }

    /// <summary>The first TextBlock with words in a panel and the panels inside it, in order; a glyph alone (an icon) doesn't count.</summary>
    public static TextBlock FirstLine(Panel p)
    {
        foreach (var c in p.Children)
        {
            if (c is TextBlock t && !string.IsNullOrWhiteSpace(t.Text) && !IsIcon(t.Text)) return t;
            if (c is Panel inner && FirstLine(inner) is TextBlock found) return found;
        }
        return null;
    }

    /// <summary>A value as a name: the text itself, or "" for anything that isn't text (Theme.xaml: a text box's hint as its name).</summary>
    public static IValueConverter TextOnly => TipText.Instance;

    sealed class TipText : IValueConverter
    {
        public static readonly TipText Instance = new();
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value as string ?? "";
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }
}
