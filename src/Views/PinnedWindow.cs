using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

/// <summary>
/// Edit pinned pages: the pages Pinned shows at the top of the sidebar, in order, each with a tick and Move up and Move down; under
/// them the other pages, each with a tick that pins it at the end. Reset puts back the three the app starts with. Nothing changes
/// until Save. Opened from Pinned's pencil in the sidebar, a page's right-click menu and Settings > Appearance. The look of What's new.
/// </summary>
public sealed class PinnedWindow : Window
{
    /// <summary>The pinned ids after Save (with the ids of pages that don't show now kept at the end); null when it was closed without saving.</summary>
    public List<string> Saved { get; private set; }

    readonly IReadOnlyList<PageEntry> _pages;
    readonly Func<PageEntry, string> _name;
    readonly List<string> _original;
    List<string> _work;
    readonly StackPanel _rows = new();

    /// <param name="pages">The pages that show in the sidebar now (not its foot), in its order.</param>
    /// <param name="pinned">Pinned as saved (null: the three the app starts with).</param>
    /// <param name="name">A page's name in the app's language.</param>
    public PinnedWindow(IEnumerable<PageEntry> pages, IEnumerable<string> pinned, Func<PageEntry, string> name, ResourceDictionary look = null)
    {
        _pages = pages.Where(p => p.Group != NavGroup.Bottom).ToList();
        _name = name ?? (p => p.Name);
        _original = (pinned ?? PageRegistry.DefaultPinned).Distinct().ToList();
        _work = Shown(_original);
        if (look != null) foreach (var key in new[] { "OptSub", "SetRow", "SetSq" }) if (look.Contains(key)) Resources[key] = look[key];
        Title = Loc.T("Edit pinned pages");
        Width = 440;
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
        FontSize = 13;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) try { DragMove(); } catch { } };

        var body = new StackPanel();
        var intro = new TextBlock { Text = Loc.T("Pinned pages stay at the top of the sidebar. Tick a page to pin it, and use the arrows to change the order."), TextWrapping = TextWrapping.Wrap, LineHeight = 18, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 12) };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        body.Children.Add(intro);
        body.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 260), Focusable = false });

        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = Loc.T("Save"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0), MinWidth = 88 };
        save.SetResourceReference(StyleProperty, "Primary");
        save.Click += (_, _) => { Saved = MainWindow.PinnedSaved(_original, _work, _pages.Select(p => p.Id)); Close(); };
        var cancel = new Button { Content = Loc.T("Cancel"), IsCancel = true, Margin = new Thickness(0), MinWidth = 88 };
        cancel.Click += (_, _) => Close();
        var reset = new Button { Content = Loc.T("Restore defaults"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 0), ToolTip = Loc.T("Pin Connection, Regions and Accounts again, as at the start") };
        reset.SetResourceReference(StyleProperty, "LinkBtn");
        reset.Click += (_, _) => { _work = Shown(PageRegistry.DefaultPinned); Draw(); };
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        foot.Children.Add(save);
        foot.Children.Add(cancel);
        foot.Children.Add(reset);
        body.Children.Add(foot);

        // The frame of the app's dialogs: the title inside the box and round buttons (Look.Round on the frame below)
        var title = new TextBlock { Text = Loc.T("Edit pinned pages") };
        title.SetResourceReference(StyleProperty, "DialogTitle");
        var group = new HeaderedContentControl { Header = title, Content = body, Margin = new Thickness(14, 14, 14, 6), Padding = new Thickness(18, 12, 18, 16) };
        group.SetResourceReference(StyleProperty, "DialogGroup");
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
        Look.SetRound(frame, true);
        Content = frame;
        Draw();
    }

    /// <summary>The ids in <paramref name="ids"/> whose page shows, in that order.</summary>
    List<string> Shown(IEnumerable<string> ids) => ids.Where(id => _pages.Any(p => p.Id == id)).Distinct().ToList();

    /// <summary>The list again: the pinned pages in order, then the others in the sidebar's order.</summary>
    void Draw()
    {
        _rows.Children.Clear();
        _rows.Children.Add(Caption(Loc.T("Pinned"), 0));
        if (_work.Count == 0) _rows.Children.Add(Note(Loc.T("Nothing pinned yet. Tick a page below.")));
        for (var i = 0; i < _work.Count; i++) _rows.Children.Add(Row(_pages.First(p => p.Id == _work[i]), true, i));
        var rest = _pages.Where(p => !_work.Contains(p.Id)).ToList();
        if (rest.Count > 0) _rows.Children.Add(Caption(Loc.T("Other pages"), 16));
        foreach (var p in rest) _rows.Children.Add(Row(p, false, -1));
    }

    FrameworkElement Row(PageEntry p, bool pinned, int at)
    {
        var name = _name(p);
        var row = new DockPanel { LastChildFill = true };
        if (pinned)
        {
            var down = Arrow("", Loc.F("Move {0} down", name), at < _work.Count - 1, () => Move(p.Id, 1));
            var up = Arrow("", Loc.F("Move {0} up", name), at > 0, () => Move(p.Id, -1));
            DockPanel.SetDock(down, Dock.Right);
            DockPanel.SetDock(up, Dock.Right);
            row.Children.Add(down);
            row.Children.Add(up);
        }
        var tick = new CheckBox { IsChecked = pinned, VerticalAlignment = VerticalAlignment.Center, Tag = p.Id };
        tick.SetResourceReference(StyleProperty, "Check");
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = p.Glyph, FontSize = 14, Width = 22, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        icon.SetResourceReference(TextBlock.ForegroundProperty, pinned ? "Accent" : "Muted");
        label.Children.Add(icon);
        label.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        tick.Content = label;
        AutomationProperties.SetName(tick, Loc.F(pinned ? "Unpin {0}" : "Pin {0}", name));
        tick.Click += (_, _) => { _work = MainWindow.PinToggled(_work, p.Id); Draw(); Refocus(p.Id); };
        row.Children.Add(tick);
        var line = new Border { Child = row, Padding = new Thickness(0, 6, 0, 6) };
        line.SetResourceReference(Border.BorderBrushProperty, "Line");
        line.BorderThickness = new Thickness(0, 1, 0, 0);
        return line;
    }

    Button Arrow(string glyph, string name, bool on, Action click)
    {
        var b = new Button { Content = glyph, IsEnabled = on, Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), ToolTip = name };
        b.SetResourceReference(StyleProperty, "Ghost");
        b.SetResourceReference(FontFamilyProperty, "Icons");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    void Move(string id, int by)
    {
        _work = MainWindow.PinMoved(_work, id, by);
        Draw();
        Refocus(id);
    }

    /// <summary>Draw made every row new: the keyboard stays on the page that was just moved or ticked.</summary>
    void Refocus(string id) => Dispatcher.BeginInvoke(() =>
    {
        foreach (var b in _rows.Children.OfType<Border>()) if (b.Child is DockPanel d && d.Children.OfType<CheckBox>().FirstOrDefault() is { } c && c.Tag as string == id) { c.Focus(); return; }
    }, System.Windows.Threading.DispatcherPriority.Loaded);

    static TextBlock Caption(string text, double top)
    {
        var t = new TextBlock { Text = text.ToUpper(Loc.Culture), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        return t;
    }

    static TextBlock Note(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        return t;
    }

    /// <summary>The ids pinned now in the window, in order (the tests read the window without showing it).</summary>
    public IReadOnlyList<string> Working => _work;

    /// <summary>Ticks or moves a page as a click would (the tests).</summary>
    public void Toggle(string id) { _work = MainWindow.PinToggled(_work, id); Draw(); }
    public void MoveBy(string id, int by) => Move(id, by);
    public void Reset() { _work = Shown(PageRegistry.DefaultPinned); Draw(); }
    public void SaveNow() => Saved = MainWindow.PinnedSaved(_original, _work, _pages.Select(p => p.Id));
}
