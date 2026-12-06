using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pickroute.Modules;

namespace Pickroute.ModuleHost.Ui;

/// <summary>
/// Draws a module's page with the app's own styles from Theme.xaml (H1, Sub, Group, Btn, Primary, Danger, Switch, FieldBox,
/// OptSub and the brushes). The module only ever sees events: which button, which switch, which text. Danger buttons ask first.
/// Text is only ever text (TextBlock.Text), never markup.
/// </summary>
sealed class UiRenderer(FrameworkElement owner, Func<UiEvent, Task> send)
{
    Style S(string key) => owner.TryFindResource(key) as Style;
    Brush B(string key) => owner.TryFindResource(key) as Brush ?? Brushes.Gray;

    public FrameworkElement Build(UiPage page, IReadOnlyList<string> problems)
    {
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        if (problems.Count > 0)
        {
            root.Children.Add(Status(new UiStatus("This module sent a page the app can't show", Tone.Bad, string.Join("; ", problems.Take(5)))));
            return root;
        }
        if (page is null)
        {
            root.Children.Add(Empty(new UiEmpty("Starting...", "The module hasn't sent its page yet.")));
            return root;
        }
        foreach (var n in page.Children) root.Children.Add(Node(n));
        return root;
    }

    FrameworkElement Node(UiNode n) => n switch
    {
        UiHeader h => Header(h),
        UiGroup g => Group(g),
        UiStatus s => Status(s),
        UiButtons b => Buttons(b),
        UiToggle t => Toggle(t),
        UiField f => Field(f),
        UiList l => List(l),
        UiTable t => Table(t),
        UiEmpty e => Empty(e),
        _ => new TextBlock { Text = "?" },
    };

    FrameworkElement Header(UiHeader h)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        p.Children.Add(new TextBlock { Text = h.Title, Style = S("H1") });
        if (h.Sub is not null) p.Children.Add(new TextBlock { Text = h.Sub, Style = S("Sub"), Margin = new Thickness(0, 4, 0, 0) });
        return p;
    }

    FrameworkElement Group(UiGroup g)
    {
        var inner = new StackPanel();
        foreach (var c in g.Children) inner.Children.Add(Node(c));
        return new HeaderedContentControl { Style = S("Group"), Header = g.Title, Content = inner };
    }

    Brush ToneBrush(Tone t) => t switch { Tone.Good => B("Good"), Tone.Warn => B("Warn"), Tone.Bad => B("Bad"), _ => B("Muted") };

    FrameworkElement Status(UiStatus s)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var dot = new Ellipse { Width = 8, Height = 8, Fill = ToneBrush(s.Tone), Margin = new Thickness(0, 6, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = s.Text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = s.Tone == Tone.Neutral ? B("Text") : ToneBrush(s.Tone), TextWrapping = TextWrapping.Wrap });
        if (s.Detail is not null) text.Children.Add(new TextBlock { Text = s.Detail, Style = S("OptSub") });
        row.Children.Add(text);
        return row;
    }

    Button Button(UiButton b, Thickness margin)
    {
        var btn = new Button
        {
            Content = b.Text,
            IsEnabled = b.Enabled,
            Margin = margin,
            Style = b.Kind switch { ButtonKind.Primary => S("Primary"), ButtonKind.Danger => S("Danger"), _ => S("Btn") },
        };
        btn.Click += async (_, _) =>
        {
            if (b.Kind == ButtonKind.Danger && MessageBox.Show(Window.GetWindow(owner), b.Text + "?", "Are you sure?", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await send(new UiEvent(b.Id, UiKinds.Click));
        };
        return btn;
    }

    FrameworkElement Buttons(UiButtons b)
    {
        var p = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var x in b.Items) p.Children.Add(Button(x, new Thickness(0, 0, 8, 0)));
        return p;
    }

    FrameworkElement Toggle(UiToggle t)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = t.Text });
        if (t.Sub is not null) content.Children.Add(new TextBlock { Text = t.Sub, Style = S("OptSub") });
        var box = new CheckBox { Style = S("Switch"), IsChecked = t.On, Content = content, Tag = t.Id };
        box.Click += async (_, _) => await send(new UiEvent(t.Id, UiKinds.Toggle, box.IsChecked == true ? "true" : "false"));
        return box;
    }

    FrameworkElement Field(UiField f)
    {
        var p = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        p.Children.Add(new TextBlock { Text = f.Label, Style = S("Key") });
        var box = new TextBox
        {
            Style = S("FieldBox"),
            Text = f.Value,
            MaxLength = f.MaxLength,
            Tag = f.Placeholder,
            Width = f.Kind == FieldKind.Number ? 90 : 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            Name = "f_" + new string([.. f.Id.Where(char.IsLetterOrDigit)]),
        };
        if (f.Kind == FieldKind.Number) box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        var last = f.Value;
        async Task Commit()
        {
            if (box.Text == last) return;
            last = box.Text;
            await send(new UiEvent(f.Id, UiKinds.Change, box.Text));
        }
        box.LostKeyboardFocus += async (_, _) => await Commit();
        box.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Commit(); };
        p.Children.Add(box);
        return p;
    }

    FrameworkElement List(UiList l)
    {
        if (l.Items.Length == 0) return l.Empty is null ? new StackPanel() : Empty(l.Empty);
        var p = new StackPanel();
        foreach (var i in l.Items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 1) };
            var border = new Border { Background = B("Surface2"), Padding = new Thickness(12, 8, 12, 8), Child = row };
            if (i.Action is not null)
            {
                var btn = new Button { Content = i.Action, Style = S("Btn"), VerticalAlignment = VerticalAlignment.Center };
                btn.Click += async (_, _) => await send(new UiEvent(l.Id, UiKinds.Item, Item: i.Id));
                DockPanel.SetDock(btn, Dock.Right);
                row.Children.Add(btn);
            }
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = i.Title, Foreground = i.Tone == Tone.Neutral ? B("Text") : ToneBrush(i.Tone) });
            if (i.Sub is not null) text.Children.Add(new TextBlock { Text = i.Sub, Style = S("OptSub") });
            row.Children.Add(text);
            p.Children.Add(border);
        }
        return p;
    }

    FrameworkElement Table(UiTable t)
    {
        if (t.Rows.Length == 0) return t.Empty is null ? new StackPanel() : Empty(t.Empty);
        var g = new Grid();
        foreach (var _ in t.Columns) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r <= t.Rows.Length; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < t.Columns.Length; c++)
            Put(new TextBlock { Text = t.Columns[c], Style = S("Key"), Margin = new Thickness(0, 0, 12, 6) }, 0, c);
        for (var r = 0; r < t.Rows.Length; r++)
            for (var c = 0; c < t.Columns.Length; c++)
            {
                var cell = new Border { BorderBrush = B("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 6, 12, 6),
                    Child = new TextBlock { Text = t.Rows[r][c], Foreground = B("Text"), TextTrimming = TextTrimming.CharacterEllipsis } };
                Put(cell, r + 1, c);
            }
        return g;

        void Put(UIElement e, int row, int col) { Grid.SetRow(e, row); Grid.SetColumn(e, col); g.Children.Add(e); }
    }

    FrameworkElement Empty(UiEmpty e)
    {
        var p = new StackPanel { Margin = new Thickness(0, 10, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        p.Children.Add(new TextBlock { Text = e.Title, Foreground = B("Text"), FontWeight = FontWeights.SemiBold });
        if (e.Sub is not null) p.Children.Add(new TextBlock { Text = e.Sub, Style = S("OptSub") });
        if (e.Button is not null) p.Children.Add(Button(e.Button, new Thickness(0, 10, 0, 0)));
        return p;
    }
}
