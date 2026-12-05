using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SRT;

/// <summary>
/// An account's picture as the Background of its round Border (Accounts, Profiles, the account menus). The picture used to be an
/// ImageBrush bound inside Border.Background: a brush isn't part of the element tree, so a row made before it joined the list logged
/// "Cannot find governing FrameworkElement ... Path=Avatar" (seen by the UI smoke test on Profiles). Bound on the Border itself, the
/// binding always has its row. The same picture, filled and cut to the border's corners as before; null when there is none.
/// </summary>
public sealed class AvatarBrush : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not ImageSource img) return null;
        var b = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        if (b.CanFreeze) b.Freeze();
        return b;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
