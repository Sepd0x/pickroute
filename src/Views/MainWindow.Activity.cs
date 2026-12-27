using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Commands from hotkeys and buttons: a sound and the activity line at once, the step while it runs, a sound and how it ended
public partial class MainWindow
{
    string _command, _commandStep;
    bool _commandDeclined;
    readonly DispatcherTimer _activityTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    /// <summary>
    /// Runs a command with feedback. The work returns true when it did what was asked; so does this (false when it didn't start,
    /// failed or threw), so an automation counts its failures.
    /// </summary>
    async Task<bool> RunCommand(string name, string firstStep, Func<Task<bool>> work)
    {
        // Your question on screen (a note being typed, Remove everything) is never closed by a command: an automation's step waits
        // for your answer (its time at most), a hotkey or the notification area starts nothing and brings the question up
        if (_autoStep.Value && !await AutoWaitsForQuestion(name)) return false;
        if (UserQuestionOpen()) { AnswerFirst(name); return false; }
        await TakeOver(name);
        if (!BeginCommand(name, firstStep)) return false;
        _commandFlow.Value = true;   // the questions the work asks are this command's
        var ok = false;
        try { ok = await work(); }
        catch (Exception ex) { Log.Error($"{name}: {ex.Message}"); Toast(CommandErrorText(name, ex.Message), Tone.Error); }
        finally { EndCommand(ok); }
        return ok;
    }

    /// <summary>A command that threw: which one stopped and what to do (a bare "A task was canceled." said neither).</summary>
    public static string CommandErrorText(string name, string error) =>
        Loc.F("{0} stopped: {1} Try again. The Log has the details.", name, EndSentence(error));

    CancellationTokenSource _commandCts;
    /// <summary>More than 0: the running command is only waiting (your answer in the app, CS2's menu, Steam, the server after a crash).</summary>
    int _commandWaiting;

    /// <summary>The running command was stopped by a newer one: it returns without doing anything else.</summary>
    bool CommandCancelled => IsCancelled(_command != null, _commandCts?.IsCancellationRequested == true);

    /// <summary>
    /// Only a command that is running can be cancelled: the last command's Cancel stays on its token until the next one starts, and
    /// Phone setup's Turn on (outside any command) said "Cancelled." for it.
    /// </summary>
    public static bool IsCancelled(bool commandRunning, bool tokenCancelled) => commandRunning && tokenCancelled;

    /// <summary>Marks a wait inside the running command: while it lasts, a new command stops it instead of being refused.</summary>
    IDisposable CommandWait()
    {
        var cts = _commandCts;
        _commandWaiting++;
        ShowCancel();
        return new Scope(() => { if (_commandCts == cts && _commandWaiting > 0) _commandWaiting--; ShowCancel(); });
    }

    /// <summary>More than 0: Cancel stops the running command, but a new one is still refused (Steam restarting for a join, protection going on).</summary>
    int _commandStoppable;

    /// <summary>Marks a step that has to end by itself inside a join: Cancel shows and nothing comes after the step.</summary>
    IDisposable CancelOnly()
    {
        var cts = _commandCts;
        _commandStoppable++;
        ShowCancel();
        return new Scope(() => { if (_commandCts == cts && _commandStoppable > 0) _commandStoppable--; ShowCancel(); });
    }

    /// <summary>
    /// A step of the running command that only reads: Cancel shows, and stops the command at once (the step ends by itself, unseen).
    /// False: cancelled, or a newer command took over.
    /// </summary>
    async Task<bool> OrCancelled(Task step)
    {
        using var wait = CommandWait();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = _commandCts?.Token.Register(() => stopped.TrySetResult());
        if (await Task.WhenAny(step, stopped.Task) == step) await step;
        else _ = step.ContinueWith(t => Log.Warn("A step after Cancel: " + t.Exception?.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted);
        return !CommandCancelled;
    }

    public enum CancelKind { None, Now, AfterStep }

    /// <summary>
    /// What Cancel in the top bar does. While a command only waits (your answer, CS2, Steam): it stops now. During an IP change or an
    /// account switch inside Next account or a rejoin: it stops after that step, which always finishes (never cut in half).
    /// </summary>
    public static CancelKind CancelFor(bool command, bool waiting, bool midStep, bool inSwitch, bool cancelled) =>
        !command || cancelled ? CancelKind.None : waiting && !midStep ? CancelKind.Now : midStep && inSwitch ? CancelKind.AfterStep : CancelKind.None;

    /// <summary>Once a stop after the step is asked for, Cancel stays for the waits after it (they stop at once).</summary>
    CancelKind CancelNow => CancelWhile(_command != null, _commandWaiting > 0 || _commandStoppable > 0, _changingIp, _switching, _rejoining, CommandCancelled, _stopAfterStep);

    /// <summary>
    /// Cancel during a command. An Android IP change stops now at any step, alone or inside a rejoin: the phone's data is always turned
    /// back on (Adb.Cycle) and protection stays as it is. With the cable dropping mid-change it could wait minutes with no way out.
    /// A login still finishes its step first (Steam isn't left half switched).
    /// </summary>
    public static CancelKind CancelWhile(bool command, bool waiting, bool changingIp, bool switching, bool rejoining, bool cancelled, bool stopAsked) =>
        CancelFor(command, waiting || changingIp, switching, rejoining, cancelled) is var k && k == CancelKind.AfterStep && stopAsked ? CancelKind.None : k;

    /// <summary>Cancel was pressed during a step of a switch: it ends after that step (see <see cref="StopAfterStep"/>).</summary>
    bool _stopAfterStep;

    /// <summary>
    /// The pill's Cancel steps aside while a question is open: the question's own X and Cancel stop the command, and at the
    /// default 1240 px the pill then has room to say what it waits for ("Join · asking you" was "Join · w…").
    /// </summary>
    public static bool PillCancelShown(CancelKind kind, bool dialogOpen) => kind != CancelKind.None && !dialogOpen;

    void ShowCancel()
    {
        var kind = CancelNow;
        ActivityCancel.Visibility = PillCancelShown(kind, Dialog.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        ActivityCancel.ToolTip = kind == CancelKind.AfterStep ? Loc.T("Stops after the step that is running: the IP change or the login finishes first, then nothing else starts.")
            : _changingIp ? Loc.T("Stops the IP change now: the phone's data is turned back on, and protection stays as it was.")
            : Loc.T("Stops what the app is waiting for. Nothing that already happened is undone.");
        FitSearch();   // Cancel in or out changes what the pill needs
    }

    /// <summary>The pill's Cancel by keyboard (Tab to it, then Enter or Space), as the click: also for screen readers.</summary>
    void ActivityCancel_Key(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space)) return;
        e.Handled = true;
        CancelFromPill();
    }

    void ActivityCancel_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;   // the pill itself opens the Log
        CancelFromPill();
    }

    void CancelFromPill()
    {
        var kind = CancelNow;
        if (kind != CancelKind.None && _wanted != null) CancelJoins();   // "Nothing else was started": nor does a wait for a slot join later
        if (kind == CancelKind.AfterStep)
        {
            Log.Info($"{Loc.En(_command)}: Cancel pressed while {StepForLog(_commandStep)}; it stops after this step.");
            _stopAfterStep = true;
            _commandDeclined = true;   // ends quietly
            ShowCancel();
            Toast(Loc.T("Stopping after this step: the IP change or login that is running finishes first."), Tone.Info);
            return;
        }
        if (kind != CancelKind.Now) return;
        Log.Info($"{Loc.En(_command)} cancelled while {StepForLog(_commandStep)}.");
        _commandDeclined = true;   // ends quietly, like a "no" in a dialog
        _commandCts?.Cancel();
        if (Dialog.Visibility == Visibility.Visible && CommandClosesQuestion(_dialogKind)) { CloseDialog(); _dialogTcs?.TrySetResult(false); }
        ShowCancel();
        Toast(_changingIp ? Loc.T("Stopping Change IP: turning the phone's data back on first…") : Loc.T("Cancelled. Nothing else was started."), Tone.Info);
    }

    /// <summary>The step in a Log line that ends with its own full stop: in English, without the step's "…" ("waiting…." read twice).</summary>
    public static string StepForLog(string step) => Loc.En(step)?.TrimEnd('…', '.', ' ') is { Length: > 0 } s ? s : "waiting";

    sealed class Scope(Action end) : IDisposable { public void Dispose() => end(); }

    /// <summary>
    /// In game you can't see a question in the app, and every hotkey you pressed got "still busy" while it waited:
    /// a command that is only waiting is stopped, and the new one runs. Changing the IP or the account is never cut in half.
    /// </summary>
    async Task TakeOver(string name)
    {
        // an automation never takes over a command of yours: it is refused as busy, and your join goes on
        if (_command == null || _commandWaiting <= 0 || _changingIp || _switching || _autoStep.Value) return;
        Log.Info($"{Loc.En(_command)} stopped while {StepForLog(_commandStep)}: {Loc.En(name)} takes over.");
        _commandCts?.Cancel();
        if (Dialog.Visibility == Visibility.Visible && CommandClosesQuestion(_dialogKind)) { CloseDialog(); _dialogTcs?.TrySetResult(false); }
        for (var i = 0; i < 50 && (_command != null || _rejoining); i++) await Task.Delay(100);
    }

    /// <summary>False (with a sound and the reason) when another command is still running.</summary>
    bool BeginCommand(string name, string step)
    {
        if (_command != null || IpChanging || _switching || _rejoining)
        {
            Sound(Tones.Kind.Busy);
            var what = _command ?? (IpChanging ? Loc.T("Change IP") : Loc.T("the account switch"));
            Toast(_commandStep != null ? Loc.F("Still busy with {0} ({1}). {2} didn't start.", what, _commandStep.TrimEnd('…', '.'), name)
                : Loc.F("Still busy with {0}. {1} didn't start.", what, name), Tone.Warn);
            Log.Info($"{Loc.En(name)} ignored: still busy with {Loc.En(what)}.");
            return false;
        }
        // A question from before (rejoin offer after a kick, follow, an automation's) answered by this command instead: close it,
        // or clicking it later would change the IP or switch account mid-match. Yours waits for you instead (RunCommand)
        if (Dialog.Visibility == Visibility.Visible)
        {
            if (!CommandClosesQuestion(_dialogKind)) { AnswerFirst(name); return false; }
            CloseDialog();
            _dialogTcs?.TrySetResult(false);
        }
        _command = name;
        // Any command of yours ends the retry on a full server: it waited for Change IP to finish and joined minutes later
        if (!_autoStep.Value) _fullRetry = null;
        (_wanted, _wantedNext) = (_wantedNext, null);
        _commandDeclined = false;
        _stopAfterStep = false;
        _commandCts = new CancellationTokenSource();
        _commandWaiting = _commandStoppable = 0;
        Sound(Tones.Kind.Start);
        Step(step);
        return true;
    }

    /// <summary>What the running command is doing now (top bar, and the taskbar shows it's busy).</summary>
    void Step(string text)
    {
        if (_command == null) return;
        // "Attempt 1/3: …" reads "Switch · attempt 1/3: …" (but "CS2 …" stays as it is)
        if (text.Length > 1 && char.IsUpper(text[0]) && char.IsLower(text[1])) text = char.ToLowerInvariant(text[0]) + text[1..];
        _commandStep = text;
        _activityTimer.Stop();
        // Connection's own progress line (Change IP, Leak test, connecting the phone) says the step under its words, with its bar:
        // while it is in sight the pill says the command alone and the top bar's line stays off (two bars ran at once there)
        var pageShows = ProgressPanel.IsVisible;
        ActivityText.Text = PillText(_command, text, _changingIp || _changingTitle != null || pageShows);
        ActivityText.Foreground = Ui.Text;
        ActivityIcon.Text = "";
        ActivityIcon.Foreground = (System.Windows.Media.Brush)FindResource("Accent");
        // With fewer animations in Windows the arrows stand still: the text already says it's busy
        if (ActivitySpin.HasAnimatedProperties == false && Motion.On)
            ActivitySpin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(Motion.Spin)) { RepeatBehavior = RepeatBehavior.Forever });
        ActivityPill.Visibility = Visibility.Visible;
        ActivityLine.Visibility = TopLineShown(true, pageShows) ? Visibility.Visible : Visibility.Collapsed;
        Taskbar().ProgressState = TaskbarItemProgressState.Indeterminate;
        // Another page opened (or Connection again) while the command runs: the pill and the line follow
        if (!_progressWatched) { _progressWatched = true; ProgressPanel.IsVisibleChanged += (_, _) => { if (_command != null) Step(_commandStep ?? ""); }; }
        FitSearch();
    }

    bool _progressWatched;

    /// <summary>
    /// The pill's words: the command and its step, or the command alone when the step is said next to it already (during an IP
    /// change the state chip says it, "Reconnecting phone… attempt 1/3"; on Connection its own progress line does), so the pill
    /// stays short and reads whole.
    /// </summary>
    public static string PillText(string command, string step, bool stepShown) =>
        stepShown || string.IsNullOrEmpty(step) ? command : $"{command} · {step}";

    /// <summary>The top bar's thin moving line: while a command runs, unless the page in sight shows its own (one bar at a time).</summary>
    public static bool TopLineShown(bool running, bool pageBarInSight) => running && !pageBarInSight;

    void EndCommand(bool ok)
    {
        var name = _command;
        var declined = !ok && _commandDeclined;
        _command = _commandStep = null;
        _wanted = null;
        // The command's Cancel ends with it: an automation's Change IP runs outside any command and took the last one's cancelled token
        _commandCts = null;
        _commandWaiting = 0;
        _commandStoppable = 0;
        ShowCancel();
        ActivitySpin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        ActivityLine.Visibility = Visibility.Collapsed;
        if (declined)
        {
            // You said no in a dialog: nothing failed.
            ActivityPill.Visibility = Visibility.Collapsed;
            Taskbar().ProgressState = TaskbarItemProgressState.None;
            FitSearch();
            return;
        }
        Sound(ok ? Tones.Kind.Done : Tones.Kind.Failed);
        ActivityIcon.Text = ok ? "" : "";
        ActivityIcon.Foreground = ok ? Ui.Good : Ui.Bad;
        ActivityText.Text = ok ? Loc.F("{0} · done", name) : Loc.F("{0} · didn't finish (see Log)", name);
        ActivityText.Foreground = ok ? Ui.Good : Ui.Bad;
        ActivityPill.Visibility = Visibility.Visible;
        Taskbar().ProgressState = ok ? TaskbarItemProgressState.None : TaskbarItemProgressState.Error;
        Taskbar().ProgressValue = 1;
        _activityTimer.Stop();
        _activityTimer.Tick -= ActivityTimer_Tick;
        _activityTimer.Tick += ActivityTimer_Tick;
        _activityTimer.Start();
        FitSearch();
    }

    void ActivityTimer_Tick(object sender, EventArgs e)
    {
        _activityTimer.Stop();
        if (_command != null) return;
        ActivityPill.Visibility = Visibility.Collapsed;
        Taskbar().ProgressState = TaskbarItemProgressState.None;
        FitSearch();
    }

    void Activity_Click(object sender, MouseButtonEventArgs e) => NavLog.IsChecked = true;

    TaskbarItemInfo Taskbar() => TaskbarItemInfo ??= new TaskbarItemInfo();

    void Sound(Tones.Kind kind) { if (_s.CommandSounds) Tones.Play(kind); }

    /// <summary>
    /// Something that needs you now, heard in game: protection dropped or a kick (Alert), the player you follow is on a server or a
    /// slot opened (Notice). The app's own sound with the sounds on (the Windows scheme can be silent, and its sounds don't go with
    /// the others); Windows' own sound with them off, as before.
    /// </summary>
    void NeedsYou(Tones.Kind kind)
    {
        if (_s.CommandSounds) Tones.Play(kind);
        else (kind == Tones.Kind.Alert ? System.Media.SystemSounds.Hand : System.Media.SystemSounds.Asterisk).Play();
    }
}
