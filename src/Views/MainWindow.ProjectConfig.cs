using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// The project config (Core/RemoteConfig.cs): the last good block from disk at start, a new one from the daily update check, the
// parts it turns off said where you use them, and the project's notices in a band at the top of the page. Each change goes to the Log.
public partial class MainWindow
{
    ProjectConfig _project;
    ProjectNoticeState _projectNoticeState;
    Border _projectBand;
    TextBlock _projectBandText;
    Button _projectBandUpdate;
    Border _projectBandStrip;
    ProjectNotice _bandNotice;
    bool _projectExpiredSaid;
    readonly HashSet<string> _projectRefused = [];

    /// <summary>At start, before anything asks: the kept block, the notices' memory, and the update check's answers from now on. Nothing in the demo.</summary>
    void StartProjectConfig()
    {
        if (_demo || Rec.On) return;
        _project = new ProjectConfig(Paths.ReadOnly ? null : Paths.File(RemoteConfig.FileName), RemoteConfig.KeyInUse);
        ProjectSwitches.Config = _project;
        _projectNoticeState = Store.Peek<ProjectNoticeState>(Paths.File(ProjectNoticeState.FileName)) ?? new();
        if (_project.Active(DateTime.UtcNow) is { } c)
        {
            var off = c.Off.Where(o => RemoteConfig.ForVersion(AppInfo.Version, o.From, o.To)).Select(o => RemoteConfig.NameOf(o.What)).Distinct().ToList();
            Log.Info($"Project config {c.Serial} in force until {c.Expires:yyyy-MM-dd}: " + (off.Count == 0 ? "nothing turned off." : string.Join(", ", off) + " turned off."));
        }
        RemoteConfig.Received += raw => Dispatcher.BeginInvoke(() => TakeProjectConfig(raw));
        Loaded += (_, _) => ShowProjectBand();   // a kept notice shows as the window opens, not at the first tick
    }

    /// <summary>A block from the update check: taken or refused, said in the Log either way (a refused one once).</summary>
    void TakeProjectConfig(string raw)
    {
        if (_project == null) return;
        var now = DateTime.UtcNow;
        var res = _project.Offer(raw, AppInfo.Version, now);
        if (res.Outcome == ProjectConfig.Outcome.Refused)
        {
            if (_projectRefused.Add(raw)) Log.Warn("Project config refused: " + res.Why + ". Nothing changed.");
            return;
        }
        if (res.Outcome != ProjectConfig.Outcome.Taken) return;
        _projectExpiredSaid = false;
        foreach (var line in res.Changes)
        {
            Log.Info(line);
            try { Notices?.Add(NoticeArea.App, NoticeLevel.Info, line); } catch { }
        }
        // Idle turned off while games run: they stop (nothing else is ever stopped by it)
        if (ProjectSwitches.Off(ProjectSwitch.Idle) != null && _games != null) _ = _games.StopAll("Turned off by the project.");
        ShowProjectBand();
    }

    /// <summary>
    /// Every tick: a block that has just expired is said once in the Log, and the band follows the rules (CS2 open hides it, the week
    /// between news, Project news off).
    /// </summary>
    void WatchProject()
    {
        if (_project != null && !_projectFetching && DateTime.Now >= _projectRetryAt && RemoteConfig.GithubInUse is string url
            && RemoteConfig.GithubDue(_s.CheckUpdates, _s.CountUpdateCheck, _s.LastProjectConfigFetch, DateTime.Now))
            _ = FetchProjectConfig(url);
        if (_project?.Current is not { } c) return;
        if (c.Expired(DateTime.UtcNow) && !_projectExpiredSaid)
        {
            _projectExpiredSaid = true;
            Log.Info($"Project config {c.Serial} has expired: everything is as it came.");
        }
        ShowProjectBand();
    }

    bool _projectFetching;
    DateTime _projectRetryAt;

    /// <summary>
    /// With the update check's count off (so the check never asks our server): the same signed block, once a day, from the file in
    /// the repo on GitHub. Nothing is sent but the request for the file. A failure tries again in an hour.
    /// </summary>
    async Task FetchProjectConfig(string url)
    {
        _projectFetching = true;
        try
        {
            using var cts = new CancellationTokenSource(30000);
            var raw = await RemoteConfig.FromGithub(url, ct: cts.Token);
            _s.LastProjectConfigFetch = DateTime.Now;
            try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save the settings after reading the project config: " + ex.Message); }
            if (raw != null) TakeProjectConfig(raw);
        }
        catch (Exception ex)
        {
            _projectRetryAt = DateTime.Now.AddHours(1);
            Log.Info("Project config: GitHub didn't answer (" + ex.Message + "). Trying again later.");
        }
        finally { _projectFetching = false; }
    }

    /// <summary>
    /// Where a part turned off by the project is used: the toast says "Turned off by the project: &lt;reason&gt;. It comes back with an
    /// update." and the Log says it too. True when it is off (the caller stops there).
    /// </summary>
    bool ProjectSays(ProjectSwitch s)
    {
        if (ProjectSwitches.Off(s) is not { } o) return false;
        Toast(ProjectSwitches.Text(o), Tone.Warn);
        Log.Info($"{RemoteConfig.NameOf(s)}: turned off by the project ({RemoteConfig.TextFor(o.Reason, "en")}).");
        return true;
    }

    /// <summary>The notice the rules pick now, in the band at the top of the page; none hides it. The first time each shows, the Log says it.</summary>
    void ShowProjectBand()
    {
        if (_project == null) return;
        var now = DateTime.UtcNow;
        var n = ProjectNotices.Pick(_project.Active(now), _projectNoticeState, AppInfo.Version, _s.ProjectNews, Steam.Cs2Running, now);
        if (n == null)
        {
            if (_projectBand != null) _projectBand.Visibility = Visibility.Collapsed;
            _bandNotice = null;
            return;
        }
        if (_projectBand == null && !BuildProjectBand()) return;
        var security = n.Kind == ProjectNoticeKind.Security;
        _bandNotice = n;
        _projectBandText.Text = RemoteConfig.TextFor(n.Text, Loc.Lang);
        _projectBandStrip.Background = (Brush)FindResource(security ? "Warn" : "Info");
        _projectBandUpdate.Visibility = n.Update && UpdateBtn.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_projectBand, security ? Loc.T("Security notice") : Loc.T("Project notice"));
        _projectBand.Visibility = Visibility.Visible;
        if (!ProjectNotices.MarkShown(_projectNoticeState, n, now)) return;
        SaveProjectNotices();
        var en = RemoteConfig.TextFor(n.Text, "en");
        Log.Info($"Project {(security ? "security notice" : "notice")} {n.Id}: {en}");
        try { Notices?.Add(NoticeArea.App, security ? NoticeLevel.Warn : NoticeLevel.Info, en); } catch { }
    }

    void ProjectGotIt_Click(object sender, RoutedEventArgs e)
    {
        if (_bandNotice is not { } n) return;
        ProjectNotices.GotIt(_projectNoticeState, n.Id);
        SaveProjectNotices();
        Log.Info($"Project notice {n.Id} put away (Got it): it won't show again.");
        ShowProjectBand();
    }

    /// <summary>Settings > Updates > Project news. Off: news notices no longer show (a security notice still does).</summary>
    void ProjectNews_Click(object sender, RoutedEventArgs e)
    {
        _s.ProjectNews = ProjectNewsBox.IsChecked == true;
        SaveSettings();
        Log.Info(_s.ProjectNews ? "Project news on: the project's news notices show, one a week at most." : "Project news off: only the project's security notices show.");
        ShowProjectBand();
    }

    void SaveProjectNotices()
    {
        if (Paths.ReadOnly) return;
        try { Store.Save(Paths.File(ProjectNoticeState.FileName), _projectNoticeState); }
        catch (Exception ex) { Log.WarnOnce("project-notices-save", "Couldn't save the project notices (" + ex.Message + ")."); }
    }

    /// <summary>
    /// The band, made the first time a notice shows (until then the window is exactly as before): a row of its own over the pages, so it
    /// never covers a page. A strip on the left (amber for security, the info grey for news), the text, Update when the notice asks for it
    /// and a newer version is known, and Got it.
    /// </summary>
    bool BuildProjectBand()
    {
        var gotIt = new Button { Content = Loc.T("Got it"), Style = (Style)FindResource("RowBtn"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        gotIt.Click += ProjectGotIt_Click;
        _projectBandUpdate = new Button { Content = Loc.T("Update"), Style = (Style)FindResource("RowPrimary"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _projectBandUpdate.Click += Update_Click;
        (_projectBand, _projectBandStrip, _projectBandText) = AddBand(_projectBandUpdate, gotIt);
        return _projectBand != null;
    }

    /// <summary>
    /// A band over the pages, in a new row of its own right under the top bar (over another band, if one shows), not shown yet: a 3 px
    /// strip, the text, and <paramref name="buttons"/> on the right. All null with no window to put it in.
    /// </summary>
    (Border Band, Border Strip, TextBlock Text) AddBand(params Button[] buttons)
    {
        if (ToastBox.Parent is not Grid grid) return default;
        grid.RowDefinitions.Insert(1, new RowDefinition { Height = GridLength.Auto });
        foreach (UIElement c in grid.Children)
        {
            var row = Grid.GetRow(c);
            if (row >= 1) Grid.SetRow(c, row + 1);
            else if (row + Grid.GetRowSpan(c) > 1) Grid.SetRowSpan(c, Grid.GetRowSpan(c) + 1);
        }
        var strip = new Border { Width = 3, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(strip, Dock.Left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons) right.Children.Add(b);
        DockPanel.SetDock(right, Dock.Right);
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Text") };
        var dock = new DockPanel();
        dock.Children.Add(strip);
        dock.Children.Add(right);
        dock.Children.Add(text);
        var band = new Border
        {
            Background = (Brush)FindResource("Surface"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 10, 16, 10), Child = dock, Visibility = Visibility.Collapsed,
        };
        Grid.SetRow(band, 1);
        Grid.SetColumnSpan(band, Math.Max(1, grid.ColumnDefinitions.Count));
        grid.Children.Add(band);
        return (band, strip, text);
    }
}
