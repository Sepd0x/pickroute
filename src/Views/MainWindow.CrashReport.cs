using System.Windows;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// 1.1.2: the crash report (Core/CrashReport.cs, Core/HangWatch.cs). The window gives its state for a report (screen, CS2, protection),
// starts the stuck-window watch, and when the last session closed by itself asks once it is on screen: the whole report in view,
// Send or Don't send, the same weight. Nothing goes without Send; either answer removes the question from SRT_Dados (crash.txt keeps
// it), and a report sent with Send stays in crash-send.json until it gets there (A7).
public partial class MainWindow
{
    void CrashReportHook()
    {
        if (_demo) return;
        // The screen only while the window is on screen (in the notification area there is none)
        CrashReport.ContextFrom(() => new CrashReport.Context(IsVisible && WindowState != WindowState.Minimized ? TelemetryScreen() : null, Steam.Cs2Running, _heroWanted.Kind == "good"));
        HangWatch.Start(Dispatcher);
        SendKeptCrashReport();
        var unclean = Crash.LastUnclean;
        var last = Crash.Last;
        // The Event Log is read off the window's thread; the question waits for the window to be on screen
        Task.Run(() => CrashReport.Collect(unclean, last)).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result != null) Dispatcher.BeginInvoke(() => AskCrashReport(t.Result), DispatcherPriority.ApplicationIdle);
        }, TaskScheduler.Default);
    }

    bool _crashAsked;

    /// <summary>The question: Send or Don't send (the same weight; Escape and closing are Don't send), the report in full under it.</summary>
    internal NoticeWindow CrashAskWindow(string report) =>
        new(Loc.T("Pickroute closed by itself last time"), Loc.T("Send the report? It helps fix what went wrong. Below is everything it contains: your Windows user, accounts, Steam names and IPs are taken out. Nothing is sent unless you press Send."),
            Loc.T("Send"), Loc.T("Don't send"), more: report, even: true, moreShown: true) { Owner = IsLoaded ? this : null };

    async void AskCrashReport(CrashReport.Pending p)
    {
        if (_crashAsked || p == null) return;
        // Turned off by the project: not asked, nothing sent; the report stays in crash.txt as with Don't send
        if (ProjectSwitches.Off(ProjectSwitch.CrashReports) is { } off) { CrashReport.Forget(); Log.Info($"Crash report not asked: turned off by the project ({RemoteConfig.TextFor(off.Reason, "en")}). It stays in crash.txt on this PC."); return; }
        // Started with Windows (in the notification area): asked when the window is first opened, not over a game
        if (!IsVisible)
        {
            void Shown(object s, DependencyPropertyChangedEventArgs e)
            {
                if (!IsVisible) return;
                IsVisibleChanged -= Shown;
                Dispatcher.BeginInvoke(() => AskCrashReport(p), DispatcherPriority.ApplicationIdle);
            }
            IsVisibleChanged += Shown;
            return;
        }
        _crashAsked = true;
        // Cleaned again with what the window knows now (logins, Steam names, players, the carrier, the city)
        var text = CrashReport.Clean(p.Text, PersonalWords().ToList());
        // The question in the app's language; the report under it stays in English (it is read by whoever fixes the bug)
        var send = CrashAskWindow(text).ShowAndWait();
        CrashReport.Forget();   // the question is answered
        if (!send) { Log.Info("Crash report not sent (Don't send). It stays in crash.txt on this PC."); return; }
        // A7 (1.1.2): what the person saw is kept until it gets there; a failed send is tried again at the next starts
        var body = CrashReport.Body(p, text);
        var sent = CrashReport.Queue(body, DateTime.Now)
            ? await CrashReport.SendQueued(Telemetry.SendCrash, DateTime.Now) == true
            : await Telemetry.SendCrash(body);
        if (sent)
        {
            Log.Ok("Crash report sent.");
            Toast(Loc.T("Report sent. Thank you."), true);
        }
        else
        {
            Log.Warn("The crash report couldn't be sent. The app tries again at the next start (up to 3 times in 7 days); it also stays in crash.txt.");
            Toast(Loc.T("Couldn't send the report. The app tries again the next time it starts."), Tone.Warn);
        }
    }

    /// <summary>A7 (1.1.2): at each start, off the window: a report the person chose to Send that didn't get there goes again (no question).</summary>
    static void SendKeptCrashReport() => Task.Run(async () =>
    {
        if (ProjectSwitches.Off(ProjectSwitch.CrashReports) != null) return;   // kept for a later start, when the project turns it back on
        if (await CrashReport.SendQueued(Telemetry.SendCrash, DateTime.Now) == true) Log.Ok("The crash report you chose to send last time got there now.");
    });
}
