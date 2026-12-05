using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

/// <summary>
/// What's new (Core/WhatsNew.cs): the version's lines, each with its button on the right, and Got it. The look of the app's
/// message window (NoticeWindow): the top line, one group, one blue button. A line's button closes this and opens its place.
/// </summary>
public sealed class WhatsNewWindow : Window
{
    /// <summary>Every line's button is this wide (the longest text in the four languages fits).</summary>
    public const double ButtonWidth = 170;

    /// <summary>Where a line's button goes (a page's id, or "Settings:" and a group); null when it was closed with Got it.</summary>
    public string Picked { get; private set; }

    public WhatsNewWindow(string version, IReadOnlyList<WhatsNew.Item> items)
    {
        Title = Loc.T("What's new");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(FontFamilyProperty, "UiFont");
        FontSize = 12;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };

        var rows = new StackPanel();
        var sub = new TextBlock { Text = "Pickroute " + Updater.Clean(version.Split('+')[0]), Margin = new Thickness(0, 0, 0, 12) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        rows.Children.Add(sub);
        foreach (var item in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            // The same width for every button, so they line up
            var btn = new Button { Content = Loc.T(item.Button), Width = ButtonWidth, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Tag = item.Target };
            btn.Click += (_, _) => { Picked = item.Target; Close(); };
            DockPanel.SetDock(btn, Dock.Right);
            row.Children.Add(btn);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = Loc.T(item.Title), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var what = new TextBlock { Text = Loc.T(item.Text), TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 2, 0, 0) };
            what.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            text.Children.Add(what);
            row.Children.Add(text);
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 8), Child = row };
            line.SetResourceReference(Border.BorderBrushProperty, "Line");
            rows.Children.Add(line);
        }
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        var later = new TextBlock { Text = Loc.T("View this again in Settings > About."), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        later.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        var ok = new Button { Content = Loc.T("Got it"), IsDefault = true, IsCancel = true, Margin = new Thickness(0) };
        ok.SetResourceReference(StyleProperty, "Primary");
        ok.Click += (_, _) => Close();
        DockPanel.SetDock(ok, Dock.Right);
        foot.Children.Add(ok);
        foot.Children.Add(later);
        rows.Children.Add(foot);

        var group = new HeaderedContentControl { Header = new TextBlock { Text = Loc.T("What's new") }, Content = rows, Margin = new Thickness(14, 14, 14, 6), Padding = new Thickness(18, 20, 18, 16) };
        group.SetResourceReference(StyleProperty, "Group");
        var top = new Border();
        top.SetResourceReference(Border.BackgroundProperty, "TopLine");
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(top);
        Grid.SetRow(group, 1);
        grid.Children.Add(group);
        var frame = new Border { BorderThickness = new Thickness(1), Child = grid };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        frame.SetResourceReference(Border.BorderBrushProperty, "Edge");
        Content = frame;
    }

    /// <summary>The buttons' texts, in order (the tests read the window without showing it).</summary>
    public IEnumerable<string> ButtonTexts() =>
        FindButtons(Content as DependencyObject).Select(b => b.Content as string);

    static IEnumerable<Button> FindButtons(DependencyObject d)
    {
        if (d == null) yield break;
        if (d is Button b) yield return b;
        foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            foreach (var x in FindButtons(child)) yield return x;
    }
}
