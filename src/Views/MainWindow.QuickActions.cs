using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Input;
using SRT.Core;

namespace SRT;

// Quick actions: the three commands of the IP and the account in one place, with fixed names (Next account, Change IP & rejoin,
// Change IP), each with the line of the steps a click runs and its key. The top bar's pill shows the main one; its arrow opens the
// menu. The buttons on Connection, the status bar, the notification area and Accounts keep theirs, with the same names.
public partial class MainWindow
{
    public enum QuickAction { None, Next, Rejoin }

    /// <summary>One step of a command's line: struck through when Settings has it on but it can't run now.</summary>
    public readonly record struct QuickStep(string Text, bool Struck);

    /// <summary>
    /// What a click runs, said next to the name: the steps in order (" › "), then why a step is left out (<see cref="Warn"/>, in
    /// Warn), then a quiet note (<see cref="Tail"/>, in Faint). <see cref="Blocked"/>: the whole command can't run now; the line is
    /// then what it needs, and the name goes grey (the click still answers: it opens what is missing).
    /// </summary>
    public sealed record QuickLine(IReadOnlyList<QuickStep> Steps, string Warn, string Tail, bool Blocked)
    {
        /// <summary>The line as plain text, for a tooltip and the Log ("new IP (left out) › log in to atlas · new IP off: iPhone").</summary>
        public string Plain => string.Join(" · ", new[]
        {
            Steps.Count == 0 ? null : string.Join(" › ", Steps.Select(s => s.Struck ? Loc.F("{0} (left out)", s.Text) : s.Text)),
            Warn, Tail,
        }.Where(x => !string.IsNullOrEmpty(x)));
    }

    /// <summary>
    /// The pill's command: Next account while it has an account to go to (two accounts or more, its account step on and the
    /// Accounts part on); else Change IP &amp; rejoin while the phone part is on; else none (the pill hides).
    /// </summary>
    public static QuickAction QuickMain(int accounts, bool accountStep, Parts parts) =>
        accounts >= 2 && accountStep && parts.Accounts ? QuickAction.Next : parts.Phone ? QuickAction.Rejoin : QuickAction.None;

    /// <summary>
    /// Next account's line. <paramref name="ipWanted"/>: Settings has the IP step (and the phone part is on);
    /// <paramref name="ipOff"/>: why the IP stays now, or null; <paramref name="rejoinWanted"/>: Settings has the rejoin step,
    /// <paramref name="rejoinOk"/>: there is a last server in your list.
    /// </summary>
    public static QuickLine NextLine(bool ipWanted, string ipOff, bool account, string who, int accounts, bool rejoinWanted, bool rejoinOk)
    {
        if (account && accounts < 2) return new([], Loc.T("Needs 2 accounts"), Loc.T("add one on Accounts"), true);
        var steps = new List<QuickStep>();
        var warn = new List<string>();
        if (ipWanted) steps.Add(new(Loc.T("new IP"), ipOff != null));
        if (ipWanted && ipOff != null) warn.Add(Loc.F("new IP off: {0}", ipOff));
        if (account) steps.Add(new(who == null ? Loc.T("log in to the next account") : Loc.F("log in to {0}", who), false));
        if (rejoinWanted && rejoinOk) steps.Add(new(Loc.T("rejoin last server"), false));
        if (rejoinWanted && !rejoinOk) warn.Add(Loc.T("no server to rejoin"));
        if (account && who == null) warn.Add(Loc.T("no account free now"));
        if (steps.Count == 0) return new([], Loc.T("No steps on"), Loc.T("pick them in Settings > Quick actions and keys"), true);
        return new(steps, warn.Count == 0 ? null : string.Join(" · ", warn), null, false);
    }

    /// <summary>
    /// Change IP &amp; rejoin's line: new IP, then back to the last server with the same account. <paramref name="canRun"/>: the IP
    /// can change, or it joins on the home connection on purpose; <paramref name="ipOff"/>: why the new IP is left out (protection off
    /// with "Use the app with protection off"), or null.
    /// </summary>
    public static QuickLine RejoinLine(bool noPhone, bool lastInList, bool canRun, string ipOff)
    {
        if (noPhone) return new([], Loc.T("Off in no phone mode"), null, true);
        if (!lastInList) return new([], Loc.T("Needs a server"), Loc.T("join one from Servers"), true);
        if (!canRun) return new([], Loc.T("Needs Phone setup"), Loc.T("a click opens it"), true);
        return new([new(Loc.T("new IP"), ipOff != null), new(Loc.T("rejoin last server, same account"), false)],
            ipOff == null ? null : Loc.F("new IP off: {0}", ipOff), null, false);
    }

    /// <summary>Change IP's line: a new IP only, or what it needs.</summary>
    public static QuickLine ChangeLine(bool noPhone, bool ready) =>
        noPhone ? new([], Loc.T("Off in no phone mode"), null, true)
        : !ready ? new([], Loc.T("Needs Phone setup"), Loc.T("a click opens it"), true)
        : new([new(Loc.T("new IP only"), false)], null, null, false);

    /// <summary>
    /// Why Next account's IP step (on in Settings) stays the same now, in a few words for its line, or null when the IP changes.
    /// The same reasons a click logs: no phone mode, an iPhone (its IP changes by hand), the phone not ready on ADB, protection off
    /// with "Use the app with protection off".
    /// </summary>
    string NextIpOffWhy(SwitchSteps runs)
    {
        if (!SwitchChoice.Ip || !_s.Parts.Phone) return null;
        if (_s.NoPhone) return Loc.T("no phone mode");
        if (!runs.Ip) return IphoneByHand ? Loc.T("iPhone") : Loc.T("phone not ready");
        return IpStep(_protOn, _s.UseWithProtectionOff) == IpWhenOff.Skip ? Loc.T("protection is off") : null;
    }

    /// <summary>Change IP &amp; rejoin's line now (the same rules as its button on Connection).</summary>
    QuickLine RejoinLineNow()
    {
        var lastInList = _s.LastServer != null && _servers.Any(x => x.Key == _s.LastServer);
        var homeNoBan = OnHome && !BannedOnLast();
        var skip = !BannedOnLast() && IpStep(_protOn, _s.UseWithProtectionOff) == IpWhenOff.Skip;
        return RejoinLine(_s.NoPhone, lastInList, RejoinEnabled(false, lastInList, _s.NoPhone, ChangeIpReady, homeNoBan), skip ? Loc.T("protection is off") : null);
    }

    QuickLine _nextLine;

    /// <summary>The menu's three rows: which show (by the parts), their lines, their keys; a command that can't run goes grey.</summary>
    void ShowQuickMenu(QuickLine next)
    {
        if (QaNext == null) return;
        _nextLine = next;
        var p = _s.Parts;
        QaNext.Visibility = p.Accounts ? Visibility.Visible : Visibility.Collapsed;
        QaRejoin.Visibility = QaChange.Visibility = p.Phone ? Visibility.Visible : Visibility.Collapsed;
        var rejoin = RejoinLineNow();
        var change = ChangeLine(_s.NoPhone, ChangeIpReady);
        Fill(QaNextName, QaNextSteps, next);
        Fill(QaRejoinName, QaRejoinSteps, rejoin);
        Fill(QaChangeName, QaChangeSteps, change);
        // a screen reader says the row's name and then its line of steps
        AutomationProperties.SetName(QaNext, Loc.T("Next account"));
        AutomationProperties.SetName(QaRejoin, Loc.T("Change IP & rejoin"));
        AutomationProperties.SetName(QaChange, Loc.T("Change IP"));
        AutomationProperties.SetHelpText(QaNext, next.Plain);
        AutomationProperties.SetHelpText(QaRejoin, rejoin.Plain);
        AutomationProperties.SetHelpText(QaChange, change.Plain);
        QaNextKey.Text = string.IsNullOrEmpty(_s.HotkeySwitch) ? Loc.T("no key") : _s.HotkeySwitch;
        QaRejoinKey.Text = string.IsNullOrEmpty(_s.HotkeyRejoin) ? Loc.T("no key") : _s.HotkeyRejoin;
        QuickMenuHead.Text = Loc.T("Quick actions").ToUpper(Loc.Culture);
        // a key that is set in Text, "no key" quieter in Faint, so the real keys stand out
        foreach (var k in new[] { QaNextKey, QaRejoinKey, QaChangeKey }) k.Foreground = k.Text == Loc.T("no key") ? Ui.Faint : Ui.Text;

        static void Fill(TextBlock name, TextBlock steps, QuickLine line)
        {
            name.Foreground = line.Blocked ? Ui.Faint : Ui.Text;
            steps.Inlines.Clear();
            for (var i = 0; i < line.Steps.Count; i++)
            {
                if (i > 0) steps.Inlines.Add(new Run(" › "));
                var r = new Run(line.Steps[i].Text);
                if (line.Steps[i].Struck) r.TextDecorations = TextDecorations.Strikethrough;
                steps.Inlines.Add(r);
            }
            if (!string.IsNullOrEmpty(line.Warn))
            {
                if (steps.Inlines.Count > 0) steps.Inlines.Add(new Run(" · "));
                steps.Inlines.Add(new Run(line.Warn) { Foreground = Ui.Warn });
            }
            if (!string.IsNullOrEmpty(line.Tail)) steps.Inlines.Add(new Run((steps.Inlines.Count > 0 ? " · " : "") + line.Tail));
        }
    }

    /// <summary>Opening: the lines as of now, and the menu's right edge under the pill's (it opens towards the page, never off the window).</summary>
    void QuickMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (!TopBarActs(LayerOpen())) { QuickMenuBtn.IsChecked = false; FocusTopLayer(); return; }   // not over a layer (MainWindow.Layers.cs)
        UpdateQuickInfo();
        QuickMenu.HorizontalOffset = QuickPill.ActualWidth - ((FrameworkElement)QuickMenu.Child).Width;
        if (!_quickKeys)
        {
            // the keyboard in the menu: Tab and the arrows go round it, Esc closes it, and closing gives the focus back to the arrow
            _quickKeys = true;
            var rows = (Panel)((Border)QuickMenu.Child).Child;
            KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(rows, KeyboardNavigationMode.Cycle);
            QuickMenu.Child.PreviewKeyDown += QuickMenu_Key;
            QuickMenu.Closed += QuickMenu_Closed;
        }
        // the keyboard goes into the menu, on its first row that shows (Enter runs it, the arrows and Tab go round)
        Dispatcher.BeginInvoke(() =>
        {
            if (QuickMenu.IsOpen && QuickMenuFirst() is { } first) { first.Focus(); Keyboard.Focus(first); }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    bool _quickKeys;

    /// <summary>The menu's first row that shows (a part that is off hides its rows).</summary>
    Button QuickMenuFirst() => new[] { QaNext, QaRejoin, QaChange }.FirstOrDefault(b => b.Visibility == Visibility.Visible);

    /// <summary>A pick in the menu closes it (as Accounts' Add arrow does).</summary>
    void QuickMenu_Picked(object sender, RoutedEventArgs e) => QuickMenuBtn.IsChecked = false;

    /// <summary>Esc closes the menu and gives the focus back to its arrow.</summary>
    void QuickMenu_Key(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        QuickMenuBtn.IsChecked = false;
        QuickMenuBtn.Focus();
        e.Handled = true;
    }

    /// <summary>Closed with the focus inside it (a click outside, Esc): the focus goes back to the arrow, not nowhere.</summary>
    void QuickMenu_Closed(object sender, EventArgs e)
    {
        if (QuickMenu.Child.IsKeyboardFocusWithin || Keyboard.FocusedElement == null) QuickMenuBtn.Focus();
    }

    /// <summary>The pill: its main command.</summary>
    void SideQuick_Click(object sender, RoutedEventArgs e)
    {
        if (!TopBarActs(LayerOpen())) { FocusTopLayer(); return; }   // the pill is the top bar's: not over a layer (MainWindow.Layers.cs)
        if (QuickMain(_accounts.Count, QuickChoice.Account, _s.Parts) == QuickAction.Next) QaNext_Click(sender, e);
        else QaRejoin_Click(sender, e);
    }

    async void QaNext_Click(object sender, RoutedEventArgs e)
    {
        // With fewer than two accounts the click goes where one is added, and says so, instead of a switch that can't start
        if (QuickChoice.Account && _accounts.Count < 2) { NavAccounts.IsChecked = true; Toast(Loc.T("Switching account needs at least 2 saved accounts. Add one on Accounts."), false); return; }
        await QuickSwitch("Next account");
    }

    async void QaRejoin_Click(object sender, RoutedEventArgs e)
    {
        var line = RejoinLineNow();
        if (line.Blocked && !_s.NoPhone && _s.LastServer != null && _servers.Any(x => x.Key == _s.LastServer)) { NavNet.IsChecked = true; await RunPhoneSetup(); return; }
        if (line.Blocked && !_s.NoPhone) { NavServers.IsChecked = true; Toast(NoRejoinWhy(_s.LastServer), false); return; }
        await ChangeIpAndRejoin("Quick actions");
    }

    async void QaChange_Click(object sender, RoutedEventArgs e)
    {
        if (!_s.NoPhone && !ChangeIpReady) { NavNet.IsChecked = true; await RunPhoneSetup(); return; }
        await RunCommand(Loc.T("Change IP"), Loc.T("starting…"), () => ChangeIp(confirm: true));
    }

    void QaKeys_Click(object sender, RoutedEventArgs e) => OpenSettingsAt("Hotkeys and sounds");
}
