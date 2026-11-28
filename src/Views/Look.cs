using System.Windows;

namespace SRT;

/// <summary>
/// 26 Nov (the App v3 design): a page that sets <c>local:Look.Round="True"</c> draws the shared buttons round (Btn, Primary
/// and a plain Button as 28 px pills, Primary filled with the accent). The code keeps picking the styles by the same keys
/// ("Primary", "Btn", the plain Button), so the page changes look without the code that picks the main button changing.
/// Inherited, so it is set once on the page.
/// </summary>
public static class Look
{
    public static readonly DependencyProperty RoundProperty = DependencyProperty.RegisterAttached("Round", typeof(bool), typeof(Look),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetRound(DependencyObject d) => (bool)d.GetValue(RoundProperty);
    public static void SetRound(DependencyObject d, bool v) => d.SetValue(RoundProperty, v);

    /// <summary>
    /// QA 28 Nov (Q15): a text that can end in "..." shows its whole self as a tip, only while it is cut. On a TextBlock, or on a
    /// control whose text is a TextBlock inside it (a Settings list item). An element with a tip of its own keeps it.
    /// </summary>
    public static readonly DependencyProperty TrimTipProperty = DependencyProperty.RegisterAttached("TrimTip", typeof(bool), typeof(Look),
        new PropertyMetadata(false, OnTrimTip));

    public static bool GetTrimTip(DependencyObject d) => (bool)d.GetValue(TrimTipProperty);
    public static void SetTrimTip(DependencyObject d, bool v) => d.SetValue(TrimTipProperty, v);

    static void OnTrimTip(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        if (fe.ReadLocalValue(FrameworkElement.ToolTipProperty) == DependencyProperty.UnsetValue)
            fe.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding(fe is System.Windows.Controls.TextBlock ? "Text" : "Content")
            { RelativeSource = System.Windows.Data.RelativeSource.Self });
        fe.ToolTipOpening += (_, a) => { if (!Trimmed(fe)) a.Handled = true; };
    }

    /// <summary>Whether the element's text (its own, or the first TextBlock inside it) doesn't fit in the room it was given.</summary>
    public static bool Trimmed(FrameworkElement fe)
    {
        var tb = fe as System.Windows.Controls.TextBlock ?? FirstText(fe);
        if (tb == null || string.IsNullOrEmpty(tb.Text) || tb.ActualWidth <= 0) return false;
        var ft = new System.Windows.Media.FormattedText(tb.Text, System.Globalization.CultureInfo.CurrentUICulture, tb.FlowDirection,
            new System.Windows.Media.Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize,
            System.Windows.Media.Brushes.Black, System.Windows.Media.VisualTreeHelper.GetDpi(tb).PixelsPerDip);
        if (tb.TextWrapping == TextWrapping.NoWrap) return ft.WidthIncludingTrailingWhitespace > tb.ActualWidth + 0.5;
        ft.MaxTextWidth = tb.ActualWidth;
        if (!double.IsNaN(tb.LineHeight)) ft.LineHeight = tb.LineHeight;
        return ft.Height > tb.ActualHeight + 0.5;
    }

    static System.Windows.Controls.TextBlock FirstText(DependencyObject d)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is System.Windows.Controls.TextBlock t) return t;
            if (FirstText(c) is { } found) return found;
        }
        return null;
    }
}

/// <summary>
/// Log (26 Nov, App v3): a line's lead ("Config (Sync now):") in SemiBold and the rest after it. ConverterParameter "head" gives the
/// lead with its colon, anything else the rest. A line with no short lead before its first ": " is all rest.
/// </summary>
public sealed class LogPart : System.Windows.Data.IValueConverter
{
    /// <summary>Where the lead ends (after the colon), or 0 when the line has none: a colon and a space within the first 60 characters,
    /// with no sentence ending before it.</summary>
    public static int LeadEnd(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        var i = s.IndexOf(": ", System.StringComparison.Ordinal);
        if (i <= 0 || i > 60) return 0;
        var lead = s[..i];
        return lead.Contains(". ") || lead.Contains('\n') ? 0 : i + 1;
    }

    public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var s = value as string ?? "";
        var end = LeadEnd(s);
        return (parameter as string) == "head" ? s[..end] : s[end..];
    }

    public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.DependencyProperty.UnsetValue;
}

/// <summary>
/// Settings > Player flags (26 Nov, App v3): the name of "kestrel · Staff" in SemiBold, apart from its label. Values: the flag's Title
/// (which follows the Steam name) and its Label; the Title without " · Label" at its end.
/// </summary>
public sealed class FlagName : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var title = values.Length > 0 ? values[0] as string ?? "" : "";
        var tail = " · " + (values.Length > 1 ? values[1] as string ?? "" : "");
        return title.EndsWith(tail, System.StringComparison.Ordinal) ? title[..^tail.Length] : title;
    }

    public object[] ConvertBack(object value, System.Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture) => null;
}

/// <summary>A small label in capitals ("IP SERVERS SEE"): the text stays the translated one, only shown in upper case.</summary>
public sealed class UpperText : System.Windows.Data.IValueConverter
{
    public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        (value as string)?.ToUpper(System.Globalization.CultureInfo.GetCultureInfo(Loc.Lang)) ?? "";

    public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.DependencyProperty.UnsetValue;
}
