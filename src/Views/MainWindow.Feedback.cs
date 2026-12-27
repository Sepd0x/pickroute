using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Notifications and dialog
public partial class MainWindow
{
    enum Tone { Ok, Warn, Error, Info }

    void Toast(string text, bool ok) => Toast(text, ok ? Tone.Ok : Tone.Warn);

    /// <summary>The Windows notifications shown while the window is hidden (BalloonGate).</summary>
    readonly BalloonGate _balloons = new();

    void Toast(string text, Tone tone) => PushToast(text, tone, null, null);

    /// <summary>The toasts on screen (two at most) and the ones in ToastBox (the newest) and ToastPrev (the one before) now.</summary>
    readonly ToastStack _toasts = new();
    ToastItem _toastShown, _toastPrevShown;

    /// <summary>How far ToastPrev sits above ToastBox's place (ToastBox's height and 8 px).</summary>
    double _prevLift;

    /// <summary>
    /// A toast that never gets a button, not even an error's Report a problem: what it says is no fault of the app, and its own words say
    /// what to do.
    /// </summary>
    void ToastNoButton(string text, Tone tone) => PushToast(text, tone, null, null, noButton: true);

    /// <param name="group">The toasts it goes with (<see cref="ToastItem.Group"/>).</param>
    /// <param name="until">When it goes, instead of its tone's usual time.</param>
    /// <param name="noButton">Never a button (<see cref="ToastNoButton"/>).</param>
    ToastItem PushToast(string text, Tone tone, string action, Func<Task> run, string group = null, DateTime? until = null, bool noButton = false)
    {
        text = Loc.T(text);   // a text the caller already translated stays as it is
        if (_autoJoining && tone != Tone.Ok) _autoToast = text;   // why an automation's join stopped, for its record
        // What the notification said stays in the Log after it fades (in English)
        var english = Loc.En(text);
        Log.Notice(tone switch { Tone.Ok => LogLevel.Ok, Tone.Error => LogLevel.Error, Tone.Info => LogLevel.Info, _ => LogLevel.Warn }, english);
        NoteNotice(text, tone.ToString());   // the notice center (MainWindow.Extras.cs), only with the extras on
        // From here on it is on screen: with Hide usernames on, its IPs (the phone's new IP, a server's) as ••• (the Log keeps them)
        text = Screen(text);
        // The window is in the notification area: what a tray command or the tick has to say comes as a Windows notification.
        // At most a few an hour, never the same text twice in 10 minutes (BalloonGate): the Log and the window keep the rest
        // Settings > General > Notifications > Windows notifications off: only problems and the protection notices (NoticeCenter.WindowsNotice)
        if (!IsVisible && NoticeCenter.WindowsNotice(NoticeCenter.LevelOf(tone.ToString()), _noticeKind, _s?.WindowsNotices != false) && _tray != null && _balloons.Allow(text, DateTime.Now)) _tray.Balloon(tone == Tone.Error ? Loc.T("Pickroute: problem") : "Pickroute", text);
        // OK and notes stay 3 s or more, warnings 6 s or more, an error until it is closed or solved; the same words again count up
        var now = DateTime.Now;
        var item = _toasts.Push(new ToastItem
        {
            Text = text, Tone = tone.ToString(), Kind = _noticeKind, Group = group, Sticky = tone == Tone.Error && until == null,
            Until = until ?? now + ToastStack.Life(tone.ToString(), text.Length, action != null), ActionText = action == null ? null : Loc.T(action), Action = run, NoButton = noButton,
        }, now);
        ShowToasts();
        if (action == null && item != null && item == _toasts.Newest)
        {
            LinkToSettings(text);   // "… Settings > Privacy …" gets Open Settings
            OfferReport(item, english);
        }
        return item;
    }

    /// <summary>
    /// An error with no button of its own gets Report a problem: the form opens with the error already written (as the Log has it,
    /// in English, with the home IP, names and the Windows user hidden), so the one who hit it has a way on.
    /// </summary>
    void OfferReport(ToastItem item, string english)
    {
        if (!ReportsErrors(item.Tone, item.Action != null, item.NoButton)) return;
        item.Action = () => { ReportError(english); return Task.CompletedTask; };
        item.ActionText = Loc.T("Report a problem");
        ShowToasts();
    }

    /// <summary>Which toasts get Report a problem: errors that have no other button (but never a <see cref="ToastNoButton"/>).</summary>
    public static bool ReportsErrors(string tone, bool hasAction, bool noButton = false) => tone == nameof(Tone.Error) && !hasAction && !noButton;

    /// <summary>A toast with one button (beta.11). It stays a little longer, so there is time to press it.</summary>
    void Toast(string text, Tone tone, string action, Func<Task> run) => PushToast(text, tone, action, run);

    /// <summary>Puts the stack on screen: the newest in ToastBox, the one before it just above (ToastPrev), and arms the timer.</summary>
    void ShowToasts()
    {
        var newest = _toasts.Newest;
        var prev = _toasts.Previous;
        var slidDown = false;
        if (newest == null)
        {
            if (ToastBox.Visibility == Visibility.Visible && !_toastLeaving)
            {
                _toastLeaving = true;
                // A toast that came in while this one faded keeps its place
                Motion.FadeOut(ToastBox, () => { if (_toastLeaving) { _toastLeaving = false; ToastBox.Visibility = Visibility.Collapsed; } });
            }
        }
        else
        {
            // Comes up 8 px as it fades in (Motion). The same toast counted up only changes its number; the one above coming down
            // when the newest went slides into place (120 ms); a new one comes in under the old, which moves up
            var showing = ToastBox.Visibility == Visibility.Visible && ToastBox.Opacity > 0.99 && !_toastLeaving;
            var cameDown = newest == _toastPrevShown && newest != _toastShown;
            var prevSeen = ToastPrev.Visibility == Visibility.Visible ? ToastPrev.Opacity : 0;
            var countWas = ToastCount.Visibility == Visibility.Visible;
            var widthWas = ToastBox.ActualWidth;
            if (newest != _toastShown) { ToastBox.BeginAnimation(WidthProperty, null); CountNow(); }
            FillToast(newest, ToastStrip, ToastIcon, ToastText, ToastActionBtn, ToastCount, ToastClose);
            // a new toast, or the same words again, is read out by a screen reader (it said nothing about a kick or a ban)
            if (_toastSaid.Item != newest || _toastSaid.Count != newest.Count) { _toastSaid = (newest, newest.Count); AnnounceToast(newest); }
            if (CountCame(newest == _toastShown && showing, countWas, ToastCount.Visibility == Visibility.Visible)) GrowToast(widthWas);
            _toastLeaving = false;
            ToastBox.Visibility = Visibility.Visible;
            if (TakesOver(cameDown, showing, prevSeen))
            {
                // The box was still fading in (or out) with another toast: it takes the one above from where it is and as it is
                // (the copy up there goes at once below), instead of fading the same words in under it while they fade out up there
                if (!showing) { ToastBox.BeginAnimation(OpacityProperty, null); ToastBox.Opacity = prevSeen; Motion.FadeIn(ToastBox, Motion.Enter, prevSeen); showing = true; }
                Motion.Slide(ToastBox, -_prevLift);
                slidDown = true;
            }
            else if (newest != _toastShown) { ToastBox.BeginAnimation(OpacityProperty, null); ToastBox.Opacity = 0; showing = false; }
            if (!showing) Motion.FadeIn(ToastBox, Motion.Enter, ToastBox.Opacity, Motion.Rise);
        }
        if (prev == null)
        {
            // The one above came down: ToastBox carries it from up here now, so this copy goes at once (fading out, the same
            // toast showed twice for 130 ms, one sliding down and one fading where it was)
            if (ToastPrev.Visibility == Visibility.Visible && _toastPrevShown != null && slidDown)
            {
                ToastPrev.BeginAnimation(OpacityProperty, null);
                ToastPrev.Opacity = 0;
                ToastPrev.Visibility = Visibility.Collapsed;
            }
            else if (ToastPrev.Visibility == Visibility.Visible && _toastPrevShown != null)
                Motion.FadeOut(ToastPrev, () => { if (_toasts.Previous == null) ToastPrev.Visibility = Visibility.Collapsed; });
        }
        else
        {
            // A third toast came: the oldest leaves the stack as the one under it moves up into its place. It went in one frame; a
            // picture of it fades out there instead, under the one moving up (the real box shows that one at once, so no toast is ever
            // on screen twice)
            if (PushedOut(prev, _toastShown, _toastPrevShown, _toasts.Shown.Contains(_toastPrevShown)) && ToastPrev.Visibility == Visibility.Visible && ToastPrev.Opacity > 0.5)
                try { Motion.GhostUnder(ToastPrev, Motion.Restack); }
                catch (Exception ex) { Log.WarnOnce("toast-ghost", "The oldest toast's fade out was skipped (" + ex.Message + ")."); }
            FillToast(prev, ToastPrevStrip, ToastPrevIcon, ToastPrevText, ToastPrevActionBtn, ToastPrevCount, ToastPrevClose);
            PlaceToastPrev(false);
            if (prev != _toastPrevShown)
            {
                ToastPrev.Visibility = Visibility.Visible;
                // the one that was at the bottom moves up from there; one that comes back above fades in
                if (prev == _toastShown) { ToastPrev.BeginAnimation(OpacityProperty, null); ToastPrev.Opacity = 1; Motion.Slide(ToastPrev, _prevLift); }
                else Motion.FadeIn(ToastPrev, Motion.Enter);
            }
        }
        _toastShown = newest;
        _toastPrevShown = prev;
        ArmToastTimer();
    }

    /// <summary>
    /// The toast above comes down into the box (the newest went, or it came again): the box carries it down from up there, also when
    /// the box was still fading another toast in or out (then from the opacity the one above had), so it is never on screen twice.
    /// </summary>
    public static bool TakesOver(bool cameDown, bool showing, double prevSeen) => cameDown && (showing || prevSeen > 0.01);

    /// <summary>The same toast on screen counted up to ×2: its box makes room for the count now (×3 and on fit in that room).</summary>
    public static bool CountCame(bool sameToastOnScreen, bool countWas, bool countNow) => sameToastOnScreen && !countWas && countNow;

    /// <summary>
    /// The toast's box grows to the left for its ×2 in 120 ms from <paramref name="from"/> px, instead of the words jumping 23 px in
    /// one frame. A toast without a count stays as it was. The ×2 itself waits, unseen, until the box has made the whole room for
    /// it and then fades in (on the way it showed cut in half).
    /// </summary>
    void GrowToast(double from)
    {
        if (!Motion.On || from < 1) return;
        ToastBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var to = ToastBox.DesiredSize.Width - ToastBox.Margin.Left - ToastBox.Margin.Right;
        if (to - from < 0.5) return;
        var wait = ++_countWait;
        Motion.MakeRoom(ToastBox, ToastCount, from, to, () => wait == _countWait);
    }

    /// <summary>The ×2 that waits for its room: a newer toast in the box ends the wait (its own count is just there).</summary>
    int _countWait;

    /// <summary>A new toast in the box: no room is being made for anything, so its count (if any) is just there.</summary>
    void CountNow()
    {
        _countWait++;
        Motion.Show(ToastCount);
    }

    /// <summary>The count's room, from ×2 on: as wide as "×99", so ×3 to ×99 never move the words again.</summary>
    static double CountRoom(TextBlock count) => Math.Ceiling(new FormattedText("×99", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(count.FontFamily, count.FontStyle, count.FontWeight, count.FontStretch), count.FontSize, Brushes.White, VisualTreeHelper.GetDpi(count).PixelsPerDip).WidthIncludingTrailingWhitespace);

    /// <summary>
    /// The toast above (<paramref name="prevShown"/>) was pushed out by a third: the one that was at the bottom
    /// (<paramref name="shown"/>) moves up into its place and it is no longer in the stack.
    /// </summary>
    public static bool PushedOut(object prev, object shown, object prevShown, bool prevShownStays) =>
        prev != null && prev == shown && prevShown != null && prevShown != prev && !prevShownStays;

    void FillToast(ToastItem t, Border strip, TextBlock icon, TextBlock text, Button action, TextBlock count, Button close)
    {
        text.Text = t.Text;
        icon.Text = t.Tone switch { "Ok" => "", "Error" => "", "Info" => "", _ => "" };
        icon.Foreground = t.Tone switch { "Ok" => Ui.Good, "Error" => Ui.Bad, "Info" => Ui.Muted, _ => Ui.Warn };
        // The strip on top: the brand line, red for an error.
        strip.Background = t.Tone == "Error" ? Ui.Bad : (Brush)FindResource("TopLine");
        action.Content = t.ActionText;
        action.Visibility = t.Action != null ? Visibility.Visible : Visibility.Collapsed;
        count.Text = "×" + t.Count;
        count.Visibility = t.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        count.MinWidth = t.Count > 1 ? CountRoom(count) : 0;
        close.Visibility = t.Sticky ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The toast a screen reader was last told about, and how many times it had come then.</summary>
    (ToastItem Item, int Count) _toastSaid;

    /// <summary>Warnings and errors interrupt what a screen reader is saying; the rest wait their turn (WCAG 4.1.3, status messages).</summary>
    public static System.Windows.Automation.AutomationLiveSetting ToastLive(string tone) =>
        tone is "Warn" or "Error" ? System.Windows.Automation.AutomationLiveSetting.Assertive : System.Windows.Automation.AutomationLiveSetting.Polite;

    /// <summary>The toast's words as a live region: Windows is told they changed, so Narrator and NVDA read them.</summary>
    void AnnounceToast(ToastItem t)
    {
        try
        {
            System.Windows.Automation.AutomationProperties.SetLiveSetting(ToastText, ToastLive(t.Tone));
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ToastText)
                ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }
        catch (Exception ex) { Log.WarnOnce("toast-live", "A notification wasn't passed to the screen reader (" + ex.Message + ")."); }
    }

    /// <summary>ToastPrev 8 px above the newest; when the newest grows or shrinks it slides along (120 ms).</summary>
    void PlaceToastPrev(bool slide)
    {
        ToastBox.UpdateLayout();
        var lift = ToastBox.ActualHeight + 8;
        if (slide && ToastPrev.Visibility == Visibility.Visible && Math.Abs(lift - _prevLift) > 0.5) Motion.Slide(ToastPrev, lift - _prevLift);
        _prevLift = lift;
        ToastPrev.Margin = new Thickness(0, 0, 28, 28 + lift);
    }

    void ToastBox_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_toasts.Previous != null && e.HeightChanged) PlaceToastPrev(true);
    }

    void ArmToastTimer()
    {
        _toastTimer.Stop();
        if (_toasts.NextEnd is not DateTime end) return;
        _toastTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, (end - DateTime.Now).TotalMilliseconds));
        _toastTimer.Start();
    }

    void ToastTick()
    {
        if (_toasts.Expire(DateTime.Now)) ShowToasts();
        else ArmToastTimer();
    }

    /// <summary>The words of a toast still on screen change (the drop counter's count); false when it isn't there any more.</summary>
    bool RetextToast(string old, string text)
    {
        if (old == null || _toasts.Shown.FirstOrDefault(t => t.Text == old) is not { } item) return false;
        item.Text = text;
        ShowToasts();
        return true;
    }

    /// <summary>What a toast was about is solved (protection is back): its warnings and errors go.</summary>
    void ResolveToasts(string kind)
    {
        if (_toasts.Resolve(kind)) ShowToasts();
    }

    async void ToastAction_Click(object sender, RoutedEventArgs e) => await RunToast(_toasts.Newest);

    async void ToastPrevAction_Click(object sender, RoutedEventArgs e) => await RunToast(_toasts.Previous);

    async Task RunToast(ToastItem t)
    {
        var run = t?.Action;
        if (t != null) { t.Action = null; _toasts.Close(t); ShowToasts(); }
        if (run != null) await run();
    }

    void ToastClose_Click(object sender, RoutedEventArgs e) { _toasts.Close(_toasts.Newest); ShowToasts(); }

    void ToastPrevClose_Click(object sender, RoutedEventArgs e) { _toasts.Close(_toasts.Previous); ShowToasts(); }

    /// <summary>The newest toast goes (a dialog says it already); the one above, if any, comes down to its place.</summary>
    void HideToast()
    {
        _toasts.Close(_toasts.Newest);
        ShowToasts();
    }

    /// <summary>The toast is fading out: a new one stops the fade and comes in from where it is.</summary>
    bool _toastLeaving;

    static readonly Regex AttemptLine = new(@"^Attempt (\d+)/(\d+): (.+)$");

    /// <summary>The part of an IP change a step is in: the phone's data going off and on, the phone reconnecting, the new IP checked.</summary>
    public enum IpPhase { Changing, Reconnecting, Checking }

    /// <summary>The phase of a step, from its English words (IpChangeRun's and MeasureNewLink's progress lines).</summary>
    public static IpPhase PhaseOf(string stepEn) =>
        stepEn == null ? IpPhase.Changing
        : stepEn.Contains("checking the connection", StringComparison.OrdinalIgnoreCase) ? IpPhase.Checking
        : stepEn.Contains("waiting for the mobile network", StringComparison.OrdinalIgnoreCase) || stepEn.Contains("USB tethering", StringComparison.OrdinalIgnoreCase) ? IpPhase.Reconnecting
        : IpPhase.Changing;

    /// <summary>The Status title while an IP change runs: what is happening now, and which attempt.</summary>
    public static string PhaseTitle(IpPhase p, string attempt, string of) => p switch
    {
        IpPhase.Reconnecting => Loc.F("Reconnecting phone… attempt {0}/{1}", attempt, of),
        IpPhase.Checking => Loc.F("Checking new IP… attempt {0}/{1}", attempt, of),
        _ => Loc.F("Changing IP… attempt {0}/{1}", attempt, of),
    };

    // The progress line takes the place of the hero's buttons, so nothing below moves.
    // An IP change ("Attempt 1/3: …") also turns the Status title into what happens now ("Changing IP…", "Reconnecting phone…",
    // "Checking new IP…" with the attempt), so the line under it stays short. The step is read in English (the line comes
    // translated), so the title follows in every language.
    void ShowProgress(string text)
    {
        var m = AttemptLine.Match(Loc.En(text ?? ""));
        if (m.Success)
        {
            var title = PhaseTitle(PhaseOf(m.Groups[3].Value), m.Groups[1].Value, m.Groups[2].Value);
            var rest = m.Groups[3].Value;
            // the step in the app's language: what comes after the "Attempt 1/3: " of the line as it came
            var shown = text.IndexOf(": ", StringComparison.Ordinal) is var at and > 0 && at + 2 < text.Length ? text[(at + 2)..] : rest;
            ProgressText.Text = char.ToUpperInvariant(shown[0]) + shown[1..];
            // The Mobile data check follows the change: off for N s, then coming back.
            _changingData = rest.Contains(" off ", StringComparison.OrdinalIgnoreCase) ? Loc.F("Off for {0} s", _s.OffSeconds) : Loc.T("Coming back on…");
            if (title != _changingTitle)
            {
                _changingTitle = title;
                SetHero(_heroWanted.Kind, _heroWanted.Title, _heroWanted.Sub);
                ShowIps();
                RefreshChecksView();   // the Checks line says the change runs, not "All good" over a phone that is reconnecting
            }
            UpdateDataCheck();
        }
        else ProgressText.Text = Loc.T(text);
        ProgressPanel.Visibility = Visibility.Visible;
        ActionRow.Visibility = Visibility.Hidden;
        Step(text);
    }

    /// <summary>After the change, before the new IP turns green: it is checked through the phone first.</summary>
    void ShowIpCheck()
    {
        _changingTitle = Loc.T("Checking new IP…");
        SetHero(_heroWanted.Kind, _heroWanted.Title, _heroWanted.Sub);
        ShowProgress(Loc.T("Checking the new IP through the phone…"));
        ShowIps();
        RefreshChecksView();
    }

    void HideProgress()
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        ActionRow.Visibility = Visibility.Visible;
        if (_changingTitle == null) return;
        _changingTitle = null;
        _changingData = null;
        SetHero(_heroWanted.Kind, _heroWanted.Title, _heroWanted.Sub);
        ShowIps();
        UpdateDataCheck();
        RefreshChecksView();
    }

    /// <summary>What the Mobile data check says while an IP change runs (null otherwise).</summary>
    string _changingData;

    TaskCompletionSource<bool> _dialogTcs;

    /// <param name="choices">Options to pick one of, each "title\nwhat it means" (Remove: keep settings or delete everything); the first is
    /// picked at the start, the answer is in <see cref="_dialogChoice"/>.</param>
    /// <param name="image">Shows <c>DialogImage</c> (set by the caller) under the text, in a wider box: the share card's preview.</param>
    /// <param name="offer">An offer the app makes by itself (rejoin after a kick, join the player you follow): it waits its time
    /// (<see cref="OfferWait"/>), and a command that starts answers it with a no.</param>
    Task<bool> Ask(string title, string text, string ok, string cancel = "Cancel",
 int inputs = 0, bool danger = false, string label1 = null, string label2 = null, string color = null, string[] choices = null, bool image = false, bool offer = false)
    {
        DialogImageBox.Visibility = image ? Visibility.Visible : Visibility.Collapsed;
        DialogBox.Width = image ? 640 : 480;
        if (!image) DialogImage.Source = null;
        // A command stopped with Cancel asks nothing more: its next question counts as a "no"
        if (_command != null && CommandCancelled) { _dialogCancelClicked = false; return Task.FromResult(false); }
        // An automation's join never waits on a question nobody sees (minimized or in the tray): a "no", and the run says which one
        if (AutoJoinSkipsAsk(_autoJoining, IsVisible && WindowState != WindowState.Minimized))
        {
            _autoAsked = title;
            _dialogCancelClicked = false;
            Log.Info($"Automation join: \"{Loc.En(title)}\" wasn't asked (the app is hidden), so it doesn't join.");
            return Task.FromResult(false);
        }
        var forAuto = _autoJoining || _askingForAuto;
        // An automation's question on screen is never closed by another one: the other waits for its answer, then comes
        // When it comes, it looks again: a question of a command that ended or was stopped meanwhile, or an offer that would now open
        // inside a command, isn't asked (the Log says why)
        if (!forAuto && _autoQuestion is { Task.IsCompleted: false } pending)
        {
            var inCommand = _commandFlow.Value && _command != null;
            var cts = _commandCts;
            return pending.Task.ContinueWith(_ =>
                QueuedAskDrops(offer, inCommand, _command != null && ReferenceEquals(_commandCts, cts) && cts?.IsCancellationRequested == false,
                    CommandBusy, _closingDone || _removing) is { } why
                    ? QueuedAskDropped(title, why)
                    : Ask(title, text, ok, cancel, inputs, danger, label1, label2, color, choices, image, offer),
                TaskScheduler.FromCurrentSynchronizationContext()).Unwrap();
        }
        // ...and an automation's question never closes the one on screen either (a note being typed, Remove everything): it waits
        // for its answer, as long as it would wait for its own, and is a no when that time is up
        if (AutoAskWaits(forAuto, Dialog.Visibility == Visibility.Visible) && _dialogTcs is { Task.IsCompleted: false } open)
            return AutoAskAfter(open.Task, title, () => Ask(title, text, ok, cancel, inputs, danger, label1, label2, color, choices, image));
        // In the notification area the question needs the window; with CS2 in front it never comes over the game: minimized, its
        // taskbar button flashing and a Windows notification. Minimized: it stays so (a hotkey in game) and flashes until opened
        ShowQuestion(ShowFor(!IsVisible && _tray != null, WindowState == WindowState.Minimized, IsActive, Cs2Launch.InFront()), Loc.F("Pickroute asks: {0}", Loc.T(title)));
        if (Dialog.Visibility != Visibility.Visible) _focusBeforeDialog = Keyboard.FocusedElement;
        _dialogColor = color;
        DialogColorLabel.Visibility = DialogColors.Visibility = color != null ? Visibility.Visible : Visibility.Collapsed;
        if (color != null) BuildColorSwatches();
        BuildChoices(choices);
        _dialogTcs?.TrySetResult(false);
        _dialogTcs = new TaskCompletionSource<bool>();
        _dialogCancelClicked = false;
        // An automation's question says how long it waits, and is a "no" when that time is up (never left open for good)
        if (forAuto) { _autoQuestion = _dialogTcs; _ = AutoQuestionTimeout(_dialogTcs, title); }
        // an offer too, the same on screen, minimized or in the notification area
        else if (offer) _ = OfferTimeout(_dialogTcs, title);
        // whose it is: yours is never closed by a command that starts (a hotkey waits for your answer)
        _dialogKind = KindOf(forAuto, offer, _commandFlow.Value && _command != null);
        DialogFirst.Visibility = Visibility.Collapsed;
        if (ToastBox.Visibility == Visibility.Visible) HideToast();   // the dialog says it already
        // in game only the sound gets through; short, so the pill reads whole at the default 1240 px ("Join · asking you")
        if (_command != null) { Sound(Tones.Kind.Ask); Step(Loc.T("asking you")); }
        DialogTitle.Text = Loc.T(title);
        if (forAuto) text = Loc.T(text) + "\n\n" + AutoQuestionNote();   // how long it waits (a text already translated stays as it is)
        else if (offer) text = Loc.T(text) + "\n\n" + OfferNote();
        DialogText.Text = Screen(Loc.T(text));   // with Hide usernames on, no IP in it (a banned phone IP, a server)
        DialogOk.Content = Loc.T(ok);
        DialogOk.Style = (Style)FindResource(danger ? "DangerStrong" : "Primary");
        DialogLabel1.Text = Loc.T(label1);
        DialogLabel2.Text = Loc.T(label2);
        DialogLabel1.Visibility = inputs >= 1 && label1 != null ? Visibility.Visible : Visibility.Collapsed;
        DialogLabel2.Visibility = inputs >= 2 && label2 != null ? Visibility.Visible : Visibility.Collapsed;
        DialogCancel.Content = Loc.T(cancel ?? "");
        DialogCancel.Visibility = cancel == null ? Visibility.Collapsed : Visibility.Visible;
        DialogInput.Visibility = inputs >= 1 ? Visibility.Visible : Visibility.Collapsed;
        DialogInput2.Visibility = inputs >= 2 ? Visibility.Visible : Visibility.Collapsed;
        // The shade fades in and the box rises 6 px as it does (Motion); a question that replaces another one is just there
        // the last dialog's picture still fading goes at once: never two boxes on screen
        _dialogGhost?.Invoke();
        _dialogGhost = null;
        if (Dialog.Visibility != Visibility.Visible) { Motion.FadeIn(Dialog, Motion.Shade); Motion.FadeIn(DialogBox, Motion.Dialog, 0, Motion.DialogRise); }
        Dialog.Visibility = Visibility.Visible;
        ShowCancel();   // the pill's Cancel steps aside while the question is open (its X and Cancel stop the command)
        if (_command != null)
        {
            var wait = CommandWait();
            _dialogTcs.Task.ContinueWith(_ => Dispatcher.BeginInvoke(wait.Dispose));
        }
        // After layout: a control that was collapsed a moment ago can't take focus yet.
        Dispatcher.BeginInvoke(() => { if (inputs > 0) Keyboard.Focus(DialogInput); else Keyboard.Focus(DialogOk); }, DispatcherPriority.Input);
        return _dialogTcs.Task;
    }

    /// <summary>
    /// The last dialog's second button was clicked. False after Escape or when another dialog took its place, so a question
    /// whose two buttons both act (closing the app) can tell "no answer" from its second answer.
    /// </summary>
    bool _dialogCancelClicked;

    /// <summary>The color picked in the dialog (flags).</summary>
    string _dialogColor;

    /// <summary>The option picked in the dialog (0 = the first).</summary>
    int _dialogChoice;

    /// <summary>Called when another option is picked while the dialog is open (the share card draws itself again); null for the rest.</summary>
    Action<int> _dialogChoiceChanged;

    void BuildChoices(string[] choices)
    {
        _dialogChoice = 0;
        DialogChoices.Children.Clear();
        for (var i = 0; i < (choices?.Length ?? 0); i++)
        {
            var parts = choices[i].Split('\n', 2);
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = Loc.T(parts[0]), Foreground = (Brush)FindResource("Text") });
            if (parts.Length > 1) content.Children.Add(new TextBlock { Text = Loc.T(parts[1]), Style = (Style)FindResource("OptSub") });
            var n = i;
            var rb = new RadioButton { Style = (Style)FindResource("Choice"), GroupName = "dialogchoice", Content = content, IsChecked = i == 0 };
            rb.Checked += (_, _) => { _dialogChoice = n; _dialogChoiceChanged?.Invoke(n); };
            DialogChoices.Children.Add(rb);
        }
        DialogChoices.Visibility = choices?.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void BuildColorSwatches()
    {
        DialogColors.Children.Clear();
        foreach (var c in PlayerFlag.Colors)
        {
            var b = new RadioButton
            {
                GroupName = "flagcolor", IsChecked = string.Equals(c, _dialogColor, StringComparison.OrdinalIgnoreCase), Tag = c, Width = 26, Height = 26, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                ToolTip = c, FocusVisualStyle = (Style)FindResource("FocusRing"),
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='RadioButton'>" +
                    "<Border x:Name='o' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' BorderThickness='2' BorderBrush='Transparent' Padding='3'><Border Background='{TemplateBinding Background}'/></Border>" +
                    "<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='o' Property='BorderBrush' Value='#DDDDDD'/></Trigger></ControlTemplate.Triggers></ControlTemplate>"),
                Background = PlayerFlag.ToBrush(c),
            };
            b.Checked += (_, _) => _dialogColor = c;
            DialogColors.Children.Add(b);
        }
    }

    void DialogOk_Click(object sender, RoutedEventArgs e) { CloseDialog(); WantedAgain(); _dialogTcs?.TrySetResult(true); }
    void DialogCancel_Click(object sender, RoutedEventArgs e) { _dialogCancelClicked = sender == DialogCancel; CloseDialog(); if (_dialogCancelClicked) WantedAgain(); _commandDeclined |= _command != null; _dialogTcs?.TrySetResult(false); }

    /// <summary>Takes the fading picture of the last dialog away (a new question comes in where it was).</summary>
    Action _dialogGhost;

    /// <summary>
    /// The dialog goes at once (whatever asks "is a dialog open?" and the click under it get the answer now) and a picture of it fades
    /// out over it in 120 ms, instead of the dialog vanishing in one frame.
    /// </summary>
    void CloseDialog()
    {
        if (Dialog.Visibility != Visibility.Visible) return;
        _dialogGhost?.Invoke();
        try { _dialogGhost = Motion.Ghost(RootBorder, Dialog, new Rect(Dialog.TranslatePoint(new Point(0, 0), RootBorder), Dialog.RenderSize), Motion.DialogOut); }
        catch (Exception ex) { _dialogGhost = null; Log.WarnOnce("dialog-ghost", "The dialog's fade out was skipped (" + ex.Message + ")."); }
        Dialog.Visibility = Visibility.Collapsed;
        FocusAfterDialog();   // the keyboard goes back where it was (Ideas and Feedback lost their Esc after a question over them)
    }

    /// <summary>The X: closes the question without picking either button, like Esc (a full server: neither wait nor join).</summary>
    void DialogClose_Click(object sender, RoutedEventArgs e) => DialogCancel_Click(this, null);

    /// <summary>A click on the dark area around the box closes it the same way.</summary>
    void DialogBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != Dialog) return;
        e.Handled = true;
        DialogCancel_Click(this, null);
    }

    /// <summary>Keys that move the keyboard focus: after one of them the focus ring shows (not after Alt+Tab or a click).</summary>
    public static bool MovesFocus(Key key) => key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down;

    /// <summary>Shows or hides every focus ring at once (FocusRingShown in Theme.xaml).</summary>
    static void FocusRingShown(bool shown)
    {
        var v = shown ? Visibility.Visible : Visibility.Collapsed;
        if (Application.Current is { } app && !Equals(app.Resources["FocusRingShown"], v)) app.Resources["FocusRingShown"] = v;
    }

    protected override void OnActivated(EventArgs e)
    {
        FocusRingShown(false);   // Alt+Tab back: WPF brings back the focus and would draw the ring for it
        base.OnActivated(e);
        NewVersionInFront();
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        FocusRingShown(false);
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (MovesFocus(e.Key)) FocusRingShown(true);
        // the bell's list is on top of everything: Esc closes it first, wherever the keyboard is
        if (NoticePopEsc(NoticePop.IsOpen, e.Key))
        {
            NoticePop.IsOpen = false;
            NoticeBell.Focus();
            e.Handled = true;
            base.OnPreviewKeyDown(e);
            return;
        }
        // the search and Quick actions keep their keys: Enter in the search answered yes to a question under it, Esc said no
        if (MenuOwnsKeys(SearchPop.IsOpen, QuickMenu.IsOpen)) { base.OnPreviewKeyDown(e); return; }
        // Ctrl+F and Ctrl+K act on the page: not with a layer over it (MainWindow.Layers.cs)
        var layerOpen = LayerOpen();
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && PageSettings.Visibility == Visibility.Visible && !layerOpen)
        {
            SetFind.Focus();
            SetFind.SelectAll();
            e.Handled = true;
        }
        // Ctrl+K: the search in the top bar (pages, Quick actions, settings), from any page, not over a layer
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && !layerOpen)
        {
            OpenSearch();
            e.Handled = true;
        }
        if (TopLayer() == Dialog)
        {
            if (e.Key == Key.Escape) { DialogCancel_Click(this, null); e.Handled = true; }
            else if (e.Key == Key.Enter && EnterConfirms(Keyboard.FocusedElement, DialogCancel, DialogClose, DialogBox.IsKeyboardFocusWithin || Dialog.IsKeyboardFocused))
            { DialogOk_Click(this, null); e.Handled = true; }
        }
        else if (LayerKey(e)) e.Handled = true;   // the layer on top only, top first
        base.OnPreviewKeyDown(e);
    }

    /// <summary>
    /// Enter in a question answers yes, except on Cancel and on the X: there the button itself takes the key (in
    /// Configs > Snapshots > Delete, Tab to the X and Enter deleted the snapshot).
    /// </summary>
    public static bool EnterConfirms(object focused, object cancel, object close) => focused != cancel && focused != close;

    /// <summary>
    /// The same, and only with the keyboard in the question: an Enter typed elsewhere (Ideas, the Log's search) as an automation's
    /// question opened by itself answered it yes before its buttons had the keyboard.
    /// </summary>
    public static bool EnterConfirms(object focused, object cancel, object close, bool inQuestion) => inQuestion && EnterConfirms(focused, cancel, close);
}
