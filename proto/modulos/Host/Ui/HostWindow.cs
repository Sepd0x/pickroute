using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pickroute.ModuleHost.Engine;
using Pickroute.ModuleHost.Sandbox;
using Pickroute.ModuleHost.Ui;
using Pickroute.Modules;

namespace Pickroute.ModuleHost;

/// <summary>
/// A stand-in for the app's window: a sidebar with the module, what its box is, and its page on the right, drawn by the app.
/// "Run action" plays an automation; the log line shows the triggers and notifications the module sends.
/// </summary>
sealed class HostWindow : Window
{
    readonly string _source, _shot;
    readonly ContentControl _page = new();
    readonly TextBlock _box = new(), _log = new();
    readonly RadioButton _nav = new() { IsChecked = true, GroupName = "nav" };
    readonly List<string> _lines = [];
    ModuleSession _s;
    UiRenderer _ui;
    bool _pendingRender;

    public HostWindow(string[] args)
    {
        string Arg(string n) { var i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        _source = Arg("--module") ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "out", "sc"));
        _shot = Arg("--shot");
        Title = "Pickroute modules (prototype)";
        Width = 1040; Height = _shot is null ? 760 : 1180;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI");
        FontSize = 13;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new Border { Padding = new Thickness(16, 18, 16, 16) };
        side.SetResourceReference(Border.BackgroundProperty, "Side");
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "MODULES", FontSize = 11, Margin = new Thickness(4, 0, 0, 8), Foreground = (Brush)FindResource("Faint") });
        if (TryFindResource("Nav") is Style navStyle) _nav.Style = navStyle;
        sp.Children.Add(_nav);
        _box.TextWrapping = TextWrapping.Wrap;
        _box.Margin = new Thickness(4, 18, 0, 12);
        _box.FontSize = 11.5;
        _box.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        sp.Children.Add(_box);
        var run = new Button { Content = "Run action: mark claimed", Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
        run.Click += async (_, _) => { if (_s is not null) { var d = await _s.RunActionAsync("mark-claimed"); Log("automation: mark-claimed " + (d.Ok ? "done" : d.Error)); } };
        var restart = new Button { Content = "Restart module", HorizontalAlignment = HorizontalAlignment.Left };
        restart.Click += async (_, _) => await StartModule();
        if (TryFindResource("Btn") is Style btn) { run.Style = btn; restart.Style = btn; }
        sp.Children.Add(run);
        sp.Children.Add(restart);
        _log.TextWrapping = TextWrapping.Wrap;
        _log.Margin = new Thickness(4, 16, 0, 0);
        _log.FontSize = 11;
        _log.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        sp.Children.Add(_log);
        side.Child = sp;
        grid.Children.Add(side);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _page };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        Content = grid;

        _ui = new UiRenderer(this, async e => { if (_s is not null) await _s.SendAsync(e); });
        Loaded += async (_, _) => await StartModule();
        Closed += async (_, _) => { if (_s is not null) { await _s.StopAsync(TimeSpan.FromSeconds(1)); await _s.DisposeAsync(); } };
        PreviewLostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => { if (_pendingRender) Render(); });
    }

    void Log(string line)
    {
        _lines.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + line);
        if (_lines.Count > 8) _lines.RemoveAt(0);
        _log.Text = string.Join("\n", _lines);
    }

    async Task StartModule()
    {
        if (_s is not null) { await _s.StopAsync(TimeSpan.FromSeconds(1)); await _s.DisposeAsync(); _s = null; }
        _page.Content = _ui.Build(null, []);
        try
        {
            var (dir, m) = Store.Install(_source, "sc");
            _nav.Content = m.Pages.FirstOrDefault()?.Title ?? m.Name;   // the sidebar entry comes from the manifest
            _nav.Tag = m.Pages.FirstOrDefault()?.Icon;
            var rec = Lifecycle.Enable(Lifecycle.Install(m, ["notify"]));
            _s = await ModuleSession.StartAsync(dir, m, rec, BoxOptions.Store(Native.Elevated()));
            _s.PageChanged += _ => Dispatcher.BeginInvoke(Render);
            _s.Fired += (_, t, _) => Dispatcher.BeginInvoke(() => Log("trigger: " + t));
            _s.Notified += (_, n) => Dispatcher.BeginInvoke(() => Log("notification: " + n));
            _s.Logged += (_, l) => Dispatcher.BeginInvoke(() => Log(l));
            _s.Ended += _ => Dispatcher.BeginInvoke(() => Log("module ended"));
            await Task.Delay(400);
            var (ws, priv) = _s.Memory();
            _box.Text = $"Own process {_s.Pid}, AppContainer, not admin, in a Job Object (256 MB, 25 % CPU, no child processes). "
                + $"Started in {_s.StartTime.TotalMilliseconds:0} ms; {ws / 1048576.0:0} MB working set, {priv / 1048576.0:0} MB private.";
            if (_s.Page is not null) Render();
        }
        catch (Exception ex) { _page.Content = _ui.Build(null, ["couldn't start the module: " + ex.Message]); }
    }

    void Render()
    {
        if (Keyboard.FocusedElement is TextBox t && _page.IsAncestorOf(t)) { _pendingRender = true; return; }
        _pendingRender = false;
        _page.Content = _ui.Build(_s?.Page, _s?.PageProblems ?? []);
        if (_shot is not null && _s?.Page is not null && _box.Text.Length > 0) Dispatcher.BeginInvoke(Shot, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    void Shot()
    {
        var c = (FrameworkElement)Content;
        var bmp = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, c.ActualWidth, c.ActualHeight));
        bmp.Render(bg);
        bmp.Render(c);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(_shot)) enc.Save(f);
        Close();
    }
}
