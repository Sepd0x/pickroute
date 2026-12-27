using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

/// <summary>
/// A new install in short steps, in one window (Core/Setup.cs): Language, What goes in, Options, Where, then the copy and Open
/// Pickroute. The look of the app's message window (NoticeWindow): the top line, one group, one blue button. Back goes one step back;
/// nothing is copied or changed before Install. The language picked changes this window at once.
/// </summary>
public sealed class SetupWindow : Window
{
    public enum Step { Language, Parts, Options, Where, Install }

    /// <summary>Copies and sets up (Program.SetupInstall); null = done, else why not. Runs once Install is clicked.</summary>
    readonly Func<SetupWindow, Task<string>> _install;
    readonly string _from;

    public Step At { get; private set; } = Step.Language;
    /// <summary>The folder the app was started from (Downloads): the install copies SRT_Dados from it when there is one.</summary>
    public string From => _from;
    /// <summary>The app's language: a code of Loc.Codes, or "auto" to follow Windows.</summary>
    public string AppLanguage { get; set; }
    public Parts Parts { get; set; } = Setup.PartsOf(Setup.Default);
    public bool Desktop { get; set; } = true;
    public bool StartWithWindows { get; set; }
    /// <summary>The usage stats answer: none picked at the start, as the notice's two even buttons; Next waits for one.</summary>
    public bool? Stats { get; set; }
    public IReadOnlyList<string> Places { get; }
    public string Target { get; set; }
    /// <summary>The installed exe, once the copy is done.</summary>
    public string Exe { get; set; }

    readonly TextBlock _heading = new(), _count = new(), _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    readonly StackPanel _body = new();
    readonly ProgressBar _busy = new() { IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly Button _back = new(), _cancel = new() { IsCancel = true }, _next = new() { IsDefault = true, Margin = new Thickness(0) };
    readonly ScrollViewer _scroll;
    bool _working;
    bool _listOpen;

    public SetupWindow(string from, IReadOnlyList<string> places, Func<SetupWindow, Task<string>> install)
    {
        _from = from;
        _install = install;
        Places = places;
        Target = places[0];
        AppLanguage = "auto";   // the window opens in the language of Windows (Program.Styles)
        Title = "Pickroute";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(FontFamilyProperty, "UiFont");
        FontSize = 12;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not ButtonBase) try { DragMove(); } catch { } };

        _count.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        _count.Margin = new Thickness(0, 0, 0, 10);
        _back.SetResourceReference(StyleProperty, "Ghost");
        _back.Padding = new Thickness(0, 6, 0, 6);
        _next.SetResourceReference(StyleProperty, "Primary");
        _back.Click += (_, _) => Go(At - 1);
        _cancel.Click += (_, _) => { if (!_working) Close(); };
        _next.Click += async (_, _) => await Next();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_cancel);
        buttons.Children.Add(_next);
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_back, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        foot.Children.Add(_back);
        foot.Children.Add(buttons);
        var inner = new StackPanel();
        inner.Children.Add(_count);
        // On a small screen at 150 % or 200 % the Options step is taller than the screen: the step scrolls, the buttons stay in view.
        // Steps 1 to 4 have one height (Go sets it), so the window and Back, Cancel and Next don't move from step to step
        _scroll = new ScrollViewer
        {
            Content = _body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = BodyRoom(SystemParameters.WorkArea.Height),
        };
        inner.Children.Add(_scroll);
        inner.Children.Add(_status);
        inner.Children.Add(_busy);
        inner.Children.Add(foot);
        // The frame of the app's dialogs: the title inside the box (DialogGroup, DialogTitle) and round buttons (Look.Round on the frame)
        _heading.SetResourceReference(StyleProperty, "DialogTitle");
        var group = new HeaderedContentControl { Header = _heading, Content = inner, Margin = new Thickness(14, 14, 14, 6), Padding = new Thickness(18, 12, 18, 16) };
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
        Go(Step.Language);
    }

    // While the copy runs, Alt+F4 doesn't cut it short
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_working) e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>The step's height: the screen's work area less the frame, the title, the step line and the buttons (about 200), at least 240.</summary>
    public static double BodyRoom(double workHeight) => Math.Max(240, workHeight - 200);

    /// <summary>The step's title, in the app's language.</summary>
    public static string StepTitle(Step s) => s switch
    {
        Step.Language => Loc.T("Install Pickroute"),
        Step.Parts => Loc.T("Choose your modules"),
        Step.Options => Loc.T("Setup options"),
        Step.Where => Loc.T("Install location"),
        _ => Loc.T("Installing"),
    };

    /// <summary>"Step 2 of 4" for the four steps before the copy; nothing on the copy itself.</summary>
    public static string StepCount(Step s) => s == Step.Install ? "" : Loc.F("Step {0} of {1}", (int)s + 1, 4);

    /// <summary>Next may go on: the Options step waits for an answer to the usage stats and, with the update check on, for how updates
    /// install; What goes in needs at least one page.</summary>
    public static bool NextOk(Step s, bool? stats, bool checkUpdates, bool? autoUpdates) => s != Step.Options || stats != null && (!checkUpdates || autoUpdates != null);

    bool CanGoOn(Step s) => NextOk(s, Stats, CheckUpdates, AutoUpdates);

    /// <summary>The main button's text on each step: Next, then Install on Where, then Open Pickroute once installed.</summary>
    public static string NextText(Step s, bool installed) =>
        s == Step.Where ? Loc.T("Install") : s == Step.Install ? (installed ? Loc.T("Open Pickroute") : Loc.T("Try again")) : Loc.T("Next");

    /// <summary>Ready to install: what was picked, one line each, under Install location.</summary>
    /// <remarks>With Check for updates off nothing is checked, so nothing is counted either: the count line says No then.</remarks>
    /// <param name="autoUpdates">How updates install; no line when it isn't given, or with nothing checked.</param>
    public static List<string> Summary(Parts parts, bool desktop, bool startWithWindows, bool? stats, bool countUpdates, bool checkUpdates = true, bool? autoUpdates = null)
    {
        var mix = Setup.ProfileOf(parts) is SetupProfile p ? ProfileRows().First(r => r.Profile == p).Title : "Custom";
        string YesNo(bool b) => Loc.T(b ? "Yes" : "No");
        return
        [
            Loc.F("Modules: {0}", Loc.T(mix)),
            Loc.F("Desktop shortcut: {0}", YesNo(desktop)),
            Loc.F("Start with Windows: {0}", YesNo(startWithWindows)),
            Loc.F("Usage stats: {0}", Loc.T(stats == true ? "On" : "Off")),
            Loc.F("Check for updates: {0}", YesNo(checkUpdates)),
            .. checkUpdates && autoUpdates is bool auto ? new[] { Loc.F("Updates: {0}", Loc.T(auto ? UpdateChoice.AutoTitle : UpdateChoice.AskTitle)) } : [],
            Loc.F("Count daily update checks: {0}", YesNo(checkUpdates && countUpdates)),
        ];
    }

    /// <summary>The line under Check for updates in the install, as in Settings > Updates: how often, and what is true of every install, with a
    /// click or without one. When they install is said by the choice under it (<see cref="UpdateChoice"/>).</summary>
    public const string CheckUpdatesSub = "About once a day. Nothing installs without a valid signature.";

    /// <summary>Why Program Files, in one line.</summary>
    public const string WhyProgramFiles = "Pickroute uses protected Program Files folders because it runs as administrator.";

    public void Go(Step s)
    {
        if (s < Step.Language) return;
        At = s;
        _heading.Text = StepTitle(s);
        _count.Text = StepCount(s);
        _count.Visibility = s == Step.Install ? Visibility.Collapsed : Visibility.Visible;
        _scroll.ScrollToTop();
        _body.Children.Clear();
        if (s != Step.Install) Say(null);
        switch (s)
        {
            case Step.Language: BuildLanguage(); break;
            case Step.Parts: BuildParts(); break;
            case Step.Options: BuildOptions(); break;
            case Step.Where: BuildWhere(); break;
            case Step.Install: BuildInstall(); break;
        }
        _back.Content = Loc.T("Back");
        _back.Visibility = s is > Step.Language and < Step.Install ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Content = Loc.T(s == Step.Install && Exe != null ? "Close" : "Cancel");
        _cancel.Margin = new Thickness(0, 0, 8, 0);
        _next.Content = NextText(s, Exe != null);
        _next.IsEnabled = CanGoOn(s);
    }

    async Task Next()
    {
        if (_working) return;
        switch (At)
        {
            case Step.Where:
                Go(Step.Install);
                await RunInstall();
                break;
            case Step.Install when Exe != null:
                {
                    // A refusal by Windows waits and tries again (Installer.Start): off the window's thread, with the buttons off meanwhile
                    Working = true;
                    Exception failed = null;
                    try { await Task.Run(() => Installer.Start(Exe)); }
                    catch (Exception ex) { failed = ex; }
                    Working = false;
                    if (failed == null) Close();
                    else Say(Loc.F("Installed, but couldn't start it ({0}). Start {1} yourself.", failed.Message, Exe), bad: true);
                }
                break;
            case Step.Install:
                await RunInstall();
                break;
            default:
                Go(At + 1);
                break;
        }
    }

    async Task RunInstall()
    {
        Working = true;
        string error;
        try { error = await _install(this); }
        catch (Exception ex) { error = ex.Message; }
        Working = false;
        if (error != null) Say(Loc.F("Couldn't install: {0}", error), bad: true);
        _cancel.Content = Loc.T(Exe != null ? "Close" : "Cancel");
        _next.Content = NextText(Step.Install, Exe != null);
        _back.Visibility = Exe == null ? Visibility.Visible : Visibility.Collapsed;
        if (Exe != null) _next.Focus();
    }

    bool Working
    {
        set
        {
            _working = value;
            _busy.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _next.IsEnabled = _cancel.IsEnabled = _back.IsEnabled = !value;
        }
    }

    /// <summary>The line under the step: progress, or what went wrong (red).</summary>
    public void Say(string text, bool bad = false)
    {
        _status.Text = text ?? "";
        _status.SetResourceReference(TextBlock.ForegroundProperty, bad ? "Bad" : "Muted");
        _status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ------------------------------------------------------------ The steps

    TextBlock Para(string text, string brush = null, double bottom = 12)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 0, 0, bottom) };
        if (brush != null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    TextBlock Sub(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(0, 4, 0, 8) };
        t.SetResourceReference(StyleProperty, "Sub");
        return t;
    }

    static StackPanel TwoLines(FrameworkElement owner, string title, string sub)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (sub != null)
        {
            var s = new TextBlock { Text = sub, TextWrapping = TextWrapping.Wrap };
            s.SetResourceReference(StyleProperty, "OptSub");
            p.Children.Add(s);
        }
        return p;
    }

    RadioButton Choice(string group, string title, string sub, bool on, Action picked)
    {
        var rb = new RadioButton { GroupName = group, Content = TwoLines(this, title, sub), IsChecked = on };
        rb.SetResourceReference(StyleProperty, "Choice");
        rb.Checked += (_, _) => picked?.Invoke();
        // Round, as a choice of one should be: the theme's Choice is round everywhere (the notice and the questions in the app too)
        return rb;
    }

    CheckBox Check(string title, string sub, bool on, Action<bool> changed, string style = "Check")
    {
        var cb = new CheckBox { Content = TwoLines(this, title, sub), IsChecked = on, Margin = new Thickness(0, 0, 0, 6) };
        cb.SetResourceReference(StyleProperty, style);
        cb.Click += (_, _) => changed(cb.IsChecked == true);
        if (style == "Check")
        {
            // The theme's Check centres its box on one line; here a tick has a line under its name, so the box goes on the name's
            // line and the name takes the step's 12 px, as the round choices and the other steps' ticks do
            cb.FontSize = 12;
            cb.Loaded += (_, _) =>
            {
                if (cb.Template?.FindName("box", cb) is Border { Parent: FrameworkElement holder })
                {
                    holder.VerticalAlignment = VerticalAlignment.Top;
                    holder.Margin = new Thickness(0, 1, 0, 0);
                }
            };
        }
        return cb;
    }

    void BuildLanguage()
    {
        // Short: what it needs and why Program Files. Why not Downloads is in the Log and the old window, not here
        _body.Children.Add(Para(Loc.T("Pickroute needs administrator access to manage your network connection.") + "\n"
            + Loc.T("It installs in Program Files to protect its files from unauthorized changes.") + "\n"
            // Not "nothing is copied": this window already runs from the temporary copy in ProgramData (Installer.StageDir)
            + Loc.T("Nothing is installed until you click Install.")));
        _body.Children.Add(Sub(Loc.T("Language")));
        var windows = Loc.Resolve(null);
        for (var i = 0; i < Loc.Codes.Length; i++)
        {
            var code = Loc.Codes[i];
            _body.Children.Add(Choice("lang", Loc.Names[i], code == windows ? Loc.T("Windows language") : null, Loc.Lang == code, () =>
            {
                if (Loc.Lang == code) return;
                PickLanguage(code);
                Dispatcher.BeginInvoke(() => Go(Step.Language));   // this window, in the new language at once
            }));
        }
    }

    /// <summary>The language picked: the window's texts follow at once; the language of Windows is kept as "follows Windows".</summary>
    public void PickLanguage(string code)
    {
        Loc.Init(code);
        AppLanguage = code == Loc.Resolve(null) ? "auto" : code;
    }

    readonly List<CheckBox> _partBoxes = new();
    readonly List<RadioButton> _profileButtons = new();

    /// <summary>The ticks per page, in the order Settings > Modules shows them, with the pages each one brings.</summary>
    public static readonly (AppPart Part, string Title, string Sub)[] PartRows =
    [
        (AppPart.Phone, "Connection and Servers", "Play through your phone, change your IP and manage servers."),
        (AppPart.Accounts, "Accounts", "Switch between Steam accounts."),
        (AppPart.Cleanup, "Steam cleanup", "Free up space by moving Steam cache files to the Recycle Bin."),
        (AppPart.Configs, "Configs", "Back up and copy CS2 configs between accounts."),
        (AppPart.Profiles, "Profiles", "Use the same profile look across Steam accounts."),
        (AppPart.SteamGames, "Idle", "Count Steam playtime hours. Use at your own risk."),
        (AppPart.Achievements, "Achievements", "Unlock or lock Steam achievements. Use at your own risk."),
        (AppPart.Crosshairs, "Crosshairs", "Save crosshairs and put one on any of your accounts."),
        (AppPart.Discord, "Discord", "Show on your Discord profile that you play CS2 through Pickroute."),
    ];

    /// <summary>The three mixes, each with the line under it.</summary>
    public static (SetupProfile Profile, string Title, string Sub)[] ProfileRows() =>
    [
        (SetupProfile.Network, "Network essentials", "Phone routing, region selection, servers and network tests."),
        (SetupProfile.Player, "CS2 player", "Recommended. Network tools, Steam account switching, cleanup, CS2 configs, crosshairs and Discord."),
        (SetupProfile.Everything, "Everything", "All modules, including Profiles, Idle and Achievements."),
    ];

    RadioButton _custom;
    TextBlock _customize;

    /// <summary>The line over the ticks, with how many are ticked: "Customize modules · 6 of 9 selected".</summary>
    public static string CustomizeTitle(Parts parts) =>
        Loc.F("Customize modules · {0} of {1} selected", PartRows.Count(r => parts.Has(r.Part)), PartRows.Length);

    /// <summary>The Custom row is always there, so the ticks never move under the pointer; it is on (and picked) only while the
    /// ticks match no mix, and greyed while one of the three is picked.</summary>
    public static bool CustomOn(Parts parts) => Setup.ProfileOf(parts) == null;

    /// <summary>The note under the ticks: what is always in, then where to change it, one line each.</summary>
    public static string PartsNote() =>
        Loc.T("Always included: Regions, Network test, Automations, Log and Settings.") + "\n" + Loc.T("Change this anytime in Settings > Modules.");

    void BuildParts()
    {
        _partBoxes.Clear();
        _profileButtons.Clear();
        var now = Setup.ProfileOf(Parts);
        foreach (var (profile, title, sub) in ProfileRows())
        {
            var p = profile;
            var rb = Choice("profile", Loc.T(title), Loc.T(sub), now == p, () => { Parts = Setup.PartsOf(p); SyncParts(); });
            _profileButtons.Add(rb);
            _body.Children.Add(rb);
        }
        // Ticks changed by hand: Custom is picked until they match a mix again (it can't be clicked: the ticks make it). It is
        // always in the list, greyed while a mix is picked, so the ticks under it never jump down under the pointer
        _custom = Choice("profile", Loc.T("Custom"), Loc.T("Your own mix, ticked below."), now == null, null);
        _custom.IsHitTestVisible = _custom.Focusable = false;
        _custom.IsEnabled = CustomOn(Parts);
        _body.Children.Add(_custom);
        _customize = Sub(CustomizeTitle(Parts));
        _body.Children.Add(_customize);
        foreach (var (part, title, sub) in PartRows)
        {
            var pt = part;
            var cb = Check(Loc.T(title), Loc.T(sub), Parts.Has(pt), on => { Parts = Parts.With(pt, on); SyncParts(); });
            cb.Tag = pt;
            _partBoxes.Add(cb);
            _body.Children.Add(cb);
        }
        _body.Children.Add(Para(PartsNote(), "Faint", 0));
    }

    /// <summary>The ticks and the mix follow each other: a mix sets the ticks; ticks that match no mix pick Custom; a mix is
    /// never put back over ticks changed by hand.</summary>
    void SyncParts()
    {
        foreach (var cb in _partBoxes) cb.IsChecked = Parts.Has((AppPart)cb.Tag);
        var now = Setup.ProfileOf(Parts);
        var rows = ProfileRows();
        for (var i = 0; i < _profileButtons.Count; i++) _profileButtons[i].IsChecked = now == rows[i].Profile;
        if (_custom != null)
        {
            _custom.IsEnabled = CustomOn(Parts);
            _custom.IsChecked = now == null;
        }
        if (_customize != null) _customize.Text = CustomizeTitle(Parts);
    }

    /// <summary>Settings > Updates > Count daily update checks, set here too: on for a new install, as the app sets it.</summary>
    public bool CountUpdates { get; set; } = true;

    /// <summary>
    /// The usage stats notice (Telemetry.NoticeShort) in blocks for step 3: the same words in the same order, only split, each
    /// part after the first under a short title. Nothing is added to or taken from the notice.
    /// </summary>
    public static List<(string Title, string Text)> StatsBlocks() =>
    [
        (null, Telemetry.NoticeIntro),
        (Loc.T("What is sent"), Telemetry.NoticeSent + "\n" + Telemetry.NoticeNever),
        (Loc.T("Who keeps them"), Telemetry.NoticeKept),
        (Loc.T("If you don't send"), Loc.T(Telemetry.NoticeDontSend)),
    ];

    /// <summary>
    /// Step 3 in layers: on screen before the two answers, what the stats are and what is (and is never) sent; behind See the full
    /// list, who keeps them, what Don't send does, and the full list. The blocks are the notice's, split, never reworded.
    /// </summary>
    public static (List<(string Title, string Text)> First, List<(string Title, string Text)> Later) StatsLayers(List<(string Title, string Text)> blocks) =>
        (blocks.Take(2).ToList(), blocks.Skip(2).ToList());

    void BuildOptions()
    {
        // First what Next waits for, the two questions with no answer picked for you, so a small screen shows both without scrolling
        // (1080p at 150 %); what is already set comes after them.
        // Check for updates, on as the app sets it, and under it how they install: by themselves or with a click, the same two choices
        // and words as Settings > Updates. Next waits for one of the two only while the check is on
        CheckBox count = null;
        TextBlock pickUpdates = null;
        string AutoLine() => CheckUpdates ? Loc.T("Recommended") + ". " + Loc.T(UpdateChoice.AutoSub) : Loc.T(UpdateChoice.OffSub);
        RadioButton auto = null, ask = null;
        TextBlock autoLine = null;
        auto = Choice("updateinstall", Loc.T(UpdateChoice.AutoTitle), AutoLine(), AutoUpdates == true, () => { AutoUpdates = true; Answered(); });
        ask = Choice("updateinstall", Loc.T(UpdateChoice.AskTitle), Loc.T(UpdateChoice.AskSub), AutoUpdates == false, () => { AutoUpdates = false; Answered(); });
        auto.Tag = ask.Tag = "note";   // greyed with the check off, their lines stay readable: they say why
        autoLine = ((StackPanel)auto.Content).Children.OfType<TextBlock>().Last();
        void Answered()
        {
            _next.IsEnabled = CanGoOn(Step.Options);
            auto.IsEnabled = ask.IsEnabled = CheckUpdates;
            autoLine.Text = AutoLine();
            if (count != null) count.IsEnabled = CheckUpdates;
            if (pickUpdates != null) pickUpdates.Visibility = CheckUpdates && AutoUpdates == null ? Visibility.Visible : Visibility.Collapsed;
        }
        _body.Children.Add(Check(Loc.T("Check for updates"), Loc.T(CheckUpdatesSub), CheckUpdates, on => { CheckUpdates = on; Answered(); }, "Switch"));
        auto.Margin = ask.Margin = new Thickness(22, 0, 0, 9);   // under the name of Check for updates (its box and 8 px): they go with it
        _body.Children.Add(auto);
        _body.Children.Add(ask);
        pickUpdates = Para(Loc.T("Pick one to continue. You can change it later in Settings > Updates."), "Faint", 4);
        pickUpdates.Margin = new Thickness(22, 0, 0, 4);
        _body.Children.Add(pickUpdates);
        Answered();
        _body.Children.Add(Sub(Loc.T(Telemetry.NoticeTitle)));
        // The notice word for word, in layers: what it is and what is sent, then the two answers at once (people missed them under
        // 14 lines and pressed a grey Next); who keeps them, what Don't send does and the full list behind See the full list.
        // Nothing is taken out of the notice, only the order on screen.
        var blocks = StatsBlocks();
        var (first, later) = StatsLayers(blocks);
        void AddBlock(Panel to, (string Title, string Text) b, double after)
        {
            if (b.Title != null)
            {
                var title = new TextBlock { Text = b.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
                title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                to.Children.Add(title);
            }
            to.Children.Add(Para(b.Text, null, after));
        }
        for (var i = 0; i < first.Count; i++) AddBlock(_body, first[i], i == first.Count - 1 ? 12 : 10);
        // Two answers of the same weight, none picked for you (the notice's even buttons)
        // "Pick one to continue" says why Next is grey: it goes once an answer is picked (it stayed under the answer until Back)
        TextBlock pick = null;
        void Picked(bool on) { Stats = on; Answered(); if (pick != null) pick.Visibility = Visibility.Collapsed; }
        _body.Children.Add(Choice("stats", Loc.T("Send usage stats"), null, Stats == true, () => Picked(true)));
        _body.Children.Add(Choice("stats", Loc.T("Don't send usage stats"), null, Stats == false, () => Picked(false)));
        if (Stats == null) _body.Children.Add(pick = Para(Loc.T("Pick one to continue. You can change it later in Settings > Privacy."), "Faint", 12));
        // a link in the accent, as the app's other words to click in a step (+ Add a condition), so it doesn't read as a heading
        // over the two answers
        var more = new Button { Content = Loc.T(_listOpen ? "Hide the full list" : "See the full list"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0) };
        more.SetResourceReference(StyleProperty, "LinkBtn");
        more.SetResourceReference(ForegroundProperty, "Accent");
        var rest = new StackPanel { Margin = new Thickness(0, 6, 0, 8), Visibility = _listOpen ? Visibility.Visible : Visibility.Collapsed };
        foreach (var b in later) AddBlock(rest, b, 10);
        var list = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listText = new TextBlock { Text = Loc.T(Telemetry.NoticeList), TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        listText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        list.Content = listText;
        rest.Children.Add(list);
        more.Click += (_, _) =>
        {
            _listOpen = !_listOpen;
            rest.Visibility = _listOpen ? Visibility.Visible : Visibility.Collapsed;
            more.Content = Loc.T(_listOpen ? "Hide the full list" : "See the full list");
        };
        _body.Children.Add(more);
        _body.Children.Add(rest);
        // The daily update check is counted apart, whatever the answer above: its own switch, here as in Settings > Updates,
        // and like there it waits while there is no check to count
        count = Check(Loc.T("Count daily update checks"), Loc.T("Separate from usage stats: no ID and no IP kept."), CountUpdates, on => CountUpdates = on, "Switch");
        count.IsEnabled = CheckUpdates;
        _body.Children.Add(count);
        _body.Children.Add(Check(Loc.T("Create a desktop shortcut"), Loc.T("Pickroute is always added to the Start menu."), Desktop, on => Desktop = on, "Switch"));
        _body.Children.Add(Check(Loc.T("Start with Windows"), Loc.T("Starts in the notification area when you sign in, without another administrator prompt."), StartWithWindows, on => StartWithWindows = on, "Switch"));
    }

    /// <summary>Settings > Updates > Check for updates, set here too: on for a new install, as the app sets it.</summary>
    public bool CheckUpdates { get; set; } = true;

    /// <summary>Settings > Updates, set here too: updates install by themselves, or wait for a click on Update. Null: not picked yet, and
    /// neither is picked for you.</summary>
    public bool? AutoUpdates { get; set; }

    void BuildWhere()
    {
        foreach (var place in Places)
        {
            var p = place;
            var sub = Installer.SameDir(p, Places[0]) ? Loc.T("Recommended") : Loc.F("Install on drive {0}", Path.GetPathRoot(p)!.TrimEnd('\\'));
            _body.Children.Add(Choice("where", p, sub, Installer.SameDir(p, Target), () => { Target = p; Say(null); }));
        }
        _body.Children.Add(Para(Loc.T(WhyProgramFiles), "Muted", Places.Count > 1 ? 14 : 4));
        if (Places.Count == 1)
            _body.Children.Add(Para(Loc.T("Other drives are offered only when their own Program Files folder can be changed by admins alone. None here."), "Faint", 14));
        _body.Children.Add(Sub(Loc.T("Ready to install")));
        foreach (var line in Summary(Parts, Desktop, StartWithWindows, Stats, CountUpdates, CheckUpdates, AutoUpdates)) _body.Children.Add(Para(line, null, 2));
    }

    void BuildInstall() => _body.Children.Add(Para(Loc.F("Copying to {0}…", Target), "Muted", 0));

    /// <summary>The install is done: what it did, in the body.</summary>
    public void Done(string note)
    {
        _body.Children.Clear();
        _heading.Text = Loc.T("Pickroute is installed");
        _body.Children.Add(Para(Loc.F("Installed in {0}.", Target), null, 6));
        if (!string.IsNullOrEmpty(note)) _body.Children.Add(Para(note, "Muted", 6));
        _body.Children.Add(Para(Loc.T("You can now delete the file you downloaded. Updates go to the installed copy."), "Muted", 0));
    }

    /// <summary>The texts of every button and choice on screen (the tests read the steps without showing the window).</summary>
    public List<string> Texts()
    {
        var list = new List<string>();
        void Walk(DependencyObject d)
        {
            if (d is TextBlock t && !string.IsNullOrEmpty(t.Text)) list.Add(t.Text);
            if (d is ContentControl { Content: string s }) list.Add(s);
            foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) Walk(c);
        }
        Walk(_heading);
        Walk(_count);
        Walk(_body);
        list.Add(_next.Content as string);
        return list;
    }

    /// <summary>The main button can be clicked now.</summary>
    public bool NextEnabled => _next.IsEnabled;

    /// <summary>The choices the installed copy reads at its first start.</summary>
    public Setup.Choices Choices => new(AppLanguage ?? "auto", Parts, Stats, CountUpdates, CheckUpdates, AutoUpdates);
}
