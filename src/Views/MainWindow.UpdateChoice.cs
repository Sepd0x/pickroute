using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Updates by themselves or with a click (Core/UpdateChoice.cs): the two choices in Settings > Updates, the one question somebody who
// already had the app gets after updating (a band over the page, never a dialog), and what an update the app installed by itself says.
public partial class MainWindow
{
    Border _updateAsk;
    DispatcherTimer _updateAskWait;

    /// <summary>This copy can replace its own exe. The demo shows what an installed copy does.</summary>
    bool CanInstallUpdates => _demo || Updater.CanSelfUpdate;

    // ------------------------------------------------------------ Settings > Updates

    /// <summary>
    /// The two choices as they are now: off while the update check is off (there is nothing to install), and in a copy that can't replace
    /// itself the lines say that instead of promising it.
    /// </summary>
    void ShowUpdateChoice() => ShowUpdateChoice(CanInstallUpdates);

    void ShowUpdateChoice(bool can)
    {
        var auto = can && _s.UpdateInstall == UpdateInstall.Automatic;
        AutoUpdateRadio.IsChecked = auto;
        AskUpdateRadio.IsChecked = !auto;
        AutoUpdateRadio.IsEnabled = can && _s.CheckUpdates;
        AskUpdateRadio.IsEnabled = _s.CheckUpdates;
        AutoUpdateSub.Text = Loc.T(!can ? UpdateChoice.CantAutoSub : _s.CheckUpdates ? UpdateChoice.AutoSub : UpdateChoice.OffSub);
        AskUpdateSub.Text = Loc.T(can ? UpdateChoice.AskSub : UpdateChoice.CantAskSub);
        if (!_s.CheckUpdates) HideUpdateAsk();
    }

    void UpdateChoice_Click(object sender, RoutedEventArgs e) => SetUpdateInstall(AutoUpdateRadio.IsChecked == true);

    /// <summary>The choice, from Settings or from the question. Either one answers the question for good.</summary>
    void SetUpdateInstall(bool automatic)
    {
        _s.UpdateInstall = automatic ? UpdateInstall.Automatic : UpdateInstall.AskFirst;
        SaveSettings();
        Log.Info(automatic ? "Updates install automatically: on." : "Updates install automatically: off. Nothing installs until you click Update.");
        HideUpdateAsk();
        ShowUpdateChoice();
    }

    // ------------------------------------------------------------ The one question after an update

    /// <summary>
    /// At the start, with the settings read: a new install that didn't come through the install's options keeps the click and is never
    /// asked; somebody who already had the app is asked once, when the window is in front with nothing open on top.
    /// </summary>
    void UpdateChoiceAtStart(bool newInstall)
    {
        if (_demo || Rec.On) return;
        if (HasUpdatedToSay(_startArgs)) Loaded += (_, _) => _ = SayUpdatedByItself(AppInfo.Version);
        if (newInstall && _s.UpdateInstall == UpdateInstall.NotAsked)
        {
            KeepAskFirst();
            return;
        }
        if (!UpdateChoice.AskDue(_s.UpdateInstall, newInstall, _s.CheckUpdates, CanInstallUpdates)) return;
        Loaded += (_, _) =>
        {
            _updateAskWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _updateAskWait.Tick += (_, _) => UpdateAskTick();
            _updateAskWait.Start();
        };
    }

    void UpdateAskTick()
    {
        // answered in Settings meanwhile, or the update check was turned off: nothing to ask in this start
        if (!UpdateChoice.AskDue(_s.UpdateInstall, false, _s.CheckUpdates, CanInstallUpdates)) { _updateAskWait?.Stop(); return; }
        if (!UpdateRetry.InFront(IsVisible, IsActive, WindowState == WindowState.Minimized) || WhatsNewBusy() || _doorsDue) return;
        _updateAskWait?.Stop();
        AskUpdateChoice();
    }

    /// <summary>
    /// Shows the question and, in the same moment, keeps the click as the answer: closed or ignored, it never comes back, and nothing
    /// installs by itself without a yes.
    /// </summary>
    void AskUpdateChoice()
    {
        if (!ShowUpdateAsk()) return;
        KeepAskFirst();
    }

    void KeepAskFirst()
    {
        _s.UpdateInstall = UpdateInstall.AskFirst;
        try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save how updates install: " + ex.Message); }
    }

    bool ShowUpdateAsk()
    {
        if (_updateAsk == null)
        {
            var auto = new Button { Content = Loc.T(UpdateChoice.AutoTitle), Style = (Style)FindResource("RowPrimary"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            auto.Click += UpdateAskAuto_Click;
            var ask = new Button { Content = Loc.T(UpdateChoice.AskTitle), Style = (Style)FindResource("RowBtn"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ask.Click += UpdateAskFirst_Click;
            (_updateAsk, var strip, var text) = AddBand(auto, ask);
            if (_updateAsk == null) return false;
            SRT.Look.SetRound(_updateAsk, true);   // the pages' round buttons
            strip.Background = (Brush)FindResource("Info");
            text.Text = Loc.T(UpdateChoice.Question);
            AutomationProperties.SetName(_updateAsk, Loc.T("Updates"));
        }
        _updateAsk.Visibility = Visibility.Visible;
        return true;
    }

    void HideUpdateAsk()
    {
        if (_updateAsk != null) _updateAsk.Visibility = Visibility.Collapsed;
    }

    void UpdateAskAuto_Click(object sender, RoutedEventArgs e) => AnswerUpdateAsk(true);
    void UpdateAskFirst_Click(object sender, RoutedEventArgs e) => AnswerUpdateAsk(false);

    void AnswerUpdateAsk(bool automatic)
    {
        SetUpdateInstall(automatic);
        Toast(Loc.T("Saved. Change this anytime in Settings > Updates."), true);
    }

    // ------------------------------------------------------------ After an update the app installed by itself

    /// <summary>
    /// Nobody was looking when it installed, so it waits for the window to be in front; then once, the version and what changed, with
    /// its release notes a click away. Written down until then: closed before anyone looked, the next start says it
    /// (<see cref="HasUpdatedToSay"/>).
    /// </summary>
    async Task SayUpdatedByItself(string version)
    {
        KeepUpdatedToSay(version);
        while (!UpdateRetry.InFront(IsVisible, IsActive, WindowState == WindowState.Minimized))
        {
            if (_closingDone) return;
            await Task.Delay(1000);
        }
        SayUpdatedNow(version);
    }

    void SayUpdatedNow(string version)
    {
        KeepUpdatedToSay(null);
        ToastUpdatedByItself(version);
    }

    void KeepUpdatedToSay(string version)
    {
        if (_s.UpdatedToSay == version) return;
        _s.UpdatedToSay = version;
        try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save which version installed by itself: " + ex.Message); }
    }

    /// <summary>The last run installed this version by itself and closed before saying so. A note of another version goes, without a word.</summary>
    bool HasUpdatedToSay(IReadOnlyCollection<string> args)
    {
        if (_s.UpdatedToSay == null || args.Contains(AppIds.Args.ByItself)) return false;   // the update that has just run says its own
        if (_s.UpdatedToSay == AppInfo.Version) return true;
        KeepUpdatedToSay(null);
        return false;
    }

    void ToastUpdatedByItself(string version) =>
        Toast(UpdateChoice.UpdatedSays(version), Tone.Ok, Loc.T("What changed"), () =>
        {
            if (OpenUrl(FileCheck.ReleaseUrl(version)) is string why) Toast(why, Tone.Warn);
            return Task.CompletedTask;
        });
}
