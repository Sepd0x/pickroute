using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

/// <summary>
/// What's new (Core/WhatsNew.cs), the one screen after an update: the version's new pages, each with the switch Settings > Modules
/// has for it, set to what the person has now (a page with no switch says Always on), the other pages folded under them, then Not
/// now and Save. Nothing changes until Save; Not now, Esc and the window closing leave every page as it was. The look of the app's
/// message window (NoticeWindow): the top line, one group, one blue button.
/// </summary>
public sealed class WhatsNewWindow : Window
{
    /// <summary>The parts after Save; null when it was closed without saving (nothing changes then).</summary>
    public Parts? Saved { get; private set; }

    /// <summary>Segoe Fluent's ChevronDown and ChevronUp.</summary>
    const string Down = "", Up = "";

    readonly Dictionary<AppPart, CheckBox> _switches = new();
    readonly StackPanel _others = new() { Visibility = Visibility.Collapsed };
    readonly Parts _now;

    /// <summary>The window as an update from 1.1 leaves the pages (the parts a settings file from before reads as).</summary>
    public WhatsNewWindow(string version, IReadOnlyList<WhatsNew.Item> _) : this(version, new Settings().Parts) { }

    /// <param name="now">The parts as they are: each switch starts there.</param>
    /// <param name="phoneHeld">Protection is on: the phone's switch can't go off (it is what protection uses).</param>
    /// <param name="look">Settings' own row styles (Switch, OptSub, SetRow), so the switches look as in Settings > Modules.</param>
    public WhatsNewWindow(string version, Parts now, bool phoneHeld = false, ResourceDictionary look = null)
    {
        _now = now;
        if (look != null) foreach (var key in new[] { "Switch", "OptSub", "SetRow" }) if (look.Contains(key)) Resources[key] = look[key];
        Title = Loc.T("What's new");
        Width = 600;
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
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not ToggleButton) try { DragMove(); } catch { } };

        var head = new StackPanel();
        head.Children.Add(Text("Pickroute " + Updater.Clean(version.Split('+')[0]), "Muted", 0, 4));
        head.Children.Add(Text(Loc.T("Choose which new pages to show in your sidebar. Showing a page starts nothing, and nothing changes until you save."), "Muted", 0, 14));

        var rows = new StackPanel();
        rows.Children.Add(Caption(Loc.T("New in this version")));
        foreach (var item in WhatsNew.For(version)) rows.Children.Add(Row(item, phoneHeld));
        var others = WhatsNew.OthersFor(version);
        if (others.Length > 0)
        {
            foreach (var item in others) _others.Children.Add(Row(item, phoneHeld));
            // a link with a chevron, as the doors' Choose what shows: down while folded, up while open
            var foldText = Loc.F("Your other pages ({0})", others.Length);
            var chev = new TextBlock { Text = "", FontSize = 9, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            chev.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = foldText, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(chev);
            var fold = new Button { Content = label, Margin = new Thickness(-8, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            fold.SetResourceReference(StyleProperty, "LinkBtn");
            AutomationProperties.SetName(fold, foldText);
            AutomationProperties.SetItemStatus(fold, Loc.T("closed"));
            fold.Click += (_, _) =>
            {
                var open = _others.Visibility != Visibility.Visible;
                _others.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chev.Text = open ? "" : "";
                AutomationProperties.SetItemStatus(fold, Loc.T(open ? "open" : "closed"));
            };
            rows.Children.Add(fold);
            rows.Children.Add(_others);
        }
        if (WhatsNew.AlsoFor(version) is string also) rows.Children.Add(Text(Loc.T(also), "Faint", 14, 0));
        // a small screen: the pages scroll, the title and the buttons stay in view
        var scroll = new ScrollViewer
        {
            Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 300), Focusable = false,
        };

        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = true };
        var save = new Button { Content = Loc.T("Save"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0), MinWidth = 88 };
        save.SetResourceReference(StyleProperty, "Primary");
        save.Click += (_, _) => { Saved = WhatsNew.Picked(_now, SwitchStates()); Close(); };
        var notNow = new Button { Content = Loc.T("Not now"), IsCancel = true, Margin = new Thickness(0), MinWidth = 88 };
        notNow.Click += (_, _) => Close();
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(notNow, Dock.Right);
        foot.Children.Add(save);
        foot.Children.Add(notNow);
        foot.Children.Add(Text(Loc.T("Change this anytime in Settings > Modules."), "Faint", 0, 0, center: true));

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(scroll);
        body.Children.Add(foot);
        // The frame of the app's dialogs: the title inside the box and round buttons (Look.Round on the frame below)
        var title = new TextBlock { Text = Loc.T("What's new") };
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
    }

    /// <summary>A page: the switch of Settings > Modules (its name and line on the left), or Always on for a page with no switch.</summary>
    FrameworkElement Row(WhatsNew.Item item, bool phoneHeld)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = Loc.T(item.Title), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var held = item.Part == AppPart.Phone && phoneHeld;
        var sub = new TextBlock { Text = held ? Loc.T("Turn protection off first: it uses the phone.") : Loc.T(item.Text) };
        sub.SetResourceReference(StyleProperty, "OptSub");
        text.Children.Add(sub);
        if (item.Part is AppPart part)
        {
            var box = new CheckBox { Content = text, IsChecked = _now.Has(part), Tag = part, IsEnabled = !held };
            box.SetResourceReference(StyleProperty, "Switch");
            AutomationProperties.SetName(box, Loc.T(item.Title));
            _switches[part] = box;
            return box;
        }
        var row = new DockPanel();
        var always = new TextBlock { Text = Loc.T("Always on"), Margin = new Thickness(24, 1, 0, 0), VerticalAlignment = VerticalAlignment.Top, FontSize = 12 };
        always.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        DockPanel.SetDock(always, Dock.Right);
        row.Children.Add(always);
        row.Children.Add(text);
        var line = new Border { Child = row };
        line.SetResourceReference(StyleProperty, "SetRow");
        return line;
    }

    static TextBlock Caption(string text)
    {
        var t = new TextBlock { Text = text.ToUpper(Loc.Culture), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        return t;
    }

    static TextBlock Text(string text, string brush, double top, double bottom, bool center = false)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, top, 0, bottom), FontSize = 12.5 };
        if (center) t.VerticalAlignment = VerticalAlignment.Center;
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>Each switch shown and how it is now (the tests read the window without showing it).</summary>
    public Dictionary<AppPart, bool> SwitchStates() => _switches.ToDictionary(s => s.Key, s => s.Value.IsChecked == true);

    /// <summary>Turns a switch as a click would (the tests).</summary>
    public void Flip(AppPart part) { if (_switches.TryGetValue(part, out var b) && b.IsEnabled) b.IsChecked = b.IsChecked != true; }

    /// <summary>Opens the other pages as their link would (the captures).</summary>
    public void OpenOthers()
    {
        foreach (var b in FindButtons(Content as DependencyObject).Where(b => b.Content is StackPanel)) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    /// <summary>Whether the other pages are folded away (they start folded).</summary>
    public bool OthersFolded => _others.Visibility != Visibility.Visible;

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
