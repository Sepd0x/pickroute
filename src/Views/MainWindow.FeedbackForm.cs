using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SRT.Core;

namespace SRT;

// Log > Report a problem (Core/Feedback.cs): a form in the app for the developer. Step 1: Problem or Idea, what happened, and the bug
// report's .zip with one tick (built as Save bug report builds it). Step 2: everything that goes, field by field and file by file, and
// View diagnostic files to look inside (Show technical details lists every field and file as it goes); only Send report sends it. Use GitHub instead keeps the old way. In the demo and the recording build the
// form works with a sample .zip and nothing is sent.
public partial class MainWindow
{
    Feedback.Attachment _fbZip;
    string _fbText;
    /// <summary>1.2.4: the contact checked on step 1 (null: none), what Send sends.</summary>
    string _fbContact;

    /// <summary>Step 2's Contact line: the contact as it goes, or that the reply comes to the Log only.</summary>
    public static string FeedbackContactLine(string contact) => contact ?? Loc.T("None. The developer's reply shows in the Log.");
    bool _fbBusy;
    bool FeedbackOffline => _demo || Rec.On;
    string FeedbackKind => FbIdea?.IsChecked == true ? "idea" : "problem";

    void ReportProblem_Click(object sender, RoutedEventArgs e) => OpenFeedback("problem");

    /// <summary>Opens the form on its first step, with what was written last time still there.</summary>
    public void OpenFeedback(string kind)
    {
        FbIdea.IsChecked = kind == "idea";
        FbProblem.IsChecked = kind != "idea";
        FeedbackStep(check: false);
        FeedbackNote(null);
        FeedbackPane.Visibility = Visibility.Visible;
        FeedbackInput_TextChanged(null, null);
        _ = Dispatcher.BeginInvoke(() => Keyboard.Focus(FeedbackInput), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Report a problem from an error's toast: the form on Problem, with the error written in and the cursor after it.</summary>
    void ReportError(string error)
    {
        OpenFeedback("problem");
        var hide = FeedbackOffline ? new List<string>() : HomeIpsToHide().ToList();
        var personal = FeedbackOffline ? new List<string>() : PersonalWords().ToList();
        FeedbackInput.Text = ErrorReportText(error, hide, personal, maskIps: HideLogins);
        FeedbackInput.CaretIndex = FeedbackInput.Text.Length;
    }

    /// <summary>
    /// What the form starts with when an error opened it: the error as the app said it, cleaned as the report's .zip is (the home IP as
    /// home-ip, logins, Steam names, the Windows user and this PC's names as (hidden)), then a line to say what you were doing.
    /// With Hide usernames on (<paramref name="maskIps"/>), every other IP too, as the toast showed it (Fmt.MaskIps): the box is on screen.
    /// </summary>
    public static string ErrorReportText(string error, IEnumerable<string> hide, IEnumerable<string> personal, bool maskIps = false)
    {
        var said = Report.Clean((error ?? "").Replace("\r\n", " ").Replace('\n', ' ').Trim(), hide, personal);
        if (maskIps) said = Fmt.MaskIps(said);
        if (said.Length > 600) said = PlainText.Cut(said, 600).TrimEnd();
        return Loc.T("The app said:") + " " + said + "\n\n" + Loc.T("What I was doing:") + " ";
    }

    /// <summary>What the form says when the server didn't take it, by the error word of Core/Feedback.cs.</summary>
    public static string FeedbackError(string error) => Loc.T(error switch
    {
        "short" => "Write a little more: at least 10 letters.",
        "big" => "The diagnostic files are too big to send. Untick Attach diagnostic files, or use Save bug report and GitHub instead.",
        // The .zip couldn't be built at all (a log that can't be read, no memory): not a matter of size
        "files" => "Couldn't collect the diagnostic files. Untick Attach diagnostic files, or use Save bug report and GitHub instead.",
        "limit" => "That's 3 reports from this PC today. Try again tomorrow, or use GitHub instead.",
        "full" => "Pickroute's server takes no more reports today. Try again tomorrow, or use GitHub instead.",
        "busy" => "Pickroute's server is busy. Try again in a minute.",
        "offline" => "Couldn't reach Pickroute's server. Check the connection and try again.",
        "contact" => "That isn't an e-mail or a Discord name. Fix it, or untick Let the developer contact me.",
        _ => "Pickroute's server didn't take it. Try again later.",
    });

    /// <summary>
    /// 1.2.4: the contact that goes with the report: null when the switch is off; "" when it is on and what was typed is neither an e-mail
    /// nor a Discord name (the form says so and doesn't go on).
    /// </summary>
    public static string FeedbackContactOf(bool on, string typed) => !on ? null : Feedback.CleanContact(typed) ?? "";

    void FeedbackContact_Click(object sender, RoutedEventArgs e)
    {
        var on = FbContact.IsChecked == true;
        FeedbackContactBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) _ = Dispatcher.BeginInvoke(() => Keyboard.Focus(FeedbackContactBox), System.Windows.Threading.DispatcherPriority.Input);
        FeedbackInput_TextChanged(null, null);
    }

    void FeedbackContact_Changed(object sender, TextChangedEventArgs e) => FeedbackInput_TextChanged(null, null);

    void FeedbackNote(string text, bool bad = false)
    {
        FeedbackStatus.Text = text ?? "";
        FeedbackStatus.Foreground = bad ? Ui.Warn : Ui.Muted;
        FeedbackStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Step 1 (write) or step 2 (check everything that goes, then Send).</summary>
    void FeedbackStep(bool check)
    {
        FeedbackWrite.Visibility = check ? Visibility.Collapsed : Visibility.Visible;
        FeedbackCheck.Visibility = check ? Visibility.Visible : Visibility.Collapsed;
        FeedbackNextBtn.Visibility = check ? Visibility.Collapsed : Visibility.Visible;
        FeedbackCancelBtn.Visibility = check ? Visibility.Collapsed : Visibility.Visible;
        FeedbackSendBtn.Visibility = FeedbackBackBtn.Visibility = check ? Visibility.Visible : Visibility.Collapsed;
        FeedbackOpenZip.Visibility = check && _fbZip != null ? Visibility.Visible : Visibility.Collapsed;
        FeedbackTitle.Text = Loc.T(check ? "Review your report" : FeedbackKind == "idea" ? "Suggest an idea" : "Report a problem");
        FeedbackDetails(show: false);
    }

    /// <summary>Show technical details: every field and every file exactly as it goes, under the summary.</summary>
    void FeedbackDetails(bool show)
    {
        FeedbackPreview.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        FeedbackDetailsBtn.Content = Loc.T(show ? "Hide technical details" : "Show technical details");
    }

    void FeedbackDetails_Click(object sender, RoutedEventArgs e) => FeedbackDetails(FeedbackPreview.Visibility != Visibility.Visible);

    /// <summary>The summary's line for the .zip: its name, how many files and its size, or that none goes.</summary>
    public static string FeedbackZipLine(Feedback.Attachment zip) => zip == null
        ? Loc.T("Not attached.")
        : $"{AppIds.Name}-report.zip  ·  {Fmt.Count(zip.Files.Count, "file")}  ·  {Feedback.Size(zip.Bytes.Length)}";

    void FeedbackKind_Changed(object sender, RoutedEventArgs e)
    {
        if (FeedbackInput == null || FeedbackTitle == null) return;
        FeedbackInput.Tag = Loc.T(FeedbackKind == "idea" ? "What would you like Pickroute to do?" : "What happened, and what did you expect?");
        FeedbackTitle.Text = Loc.T(FeedbackKind == "idea" ? "Suggest an idea" : "Report a problem");
        // An idea rarely needs the logs: the tick follows the kind, and stays as you set it after that
        if (FbAttach != null) FbAttach.IsChecked = FeedbackKind == "problem";
    }

    void FeedbackInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (FeedbackInput == null || FeedbackNextBtn == null) return;
        var text = FeedbackInput.Text ?? "";
        FeedbackCount.Text = $"{text.Length}/{Feedback.MaxText}";
        FeedbackNextBtn.IsEnabled = !_fbBusy && Feedback.Clean(text).Why == null;
    }

    void FeedbackBusy(bool busy)
    {
        _fbBusy = busy;
        FeedbackSendBtn.IsEnabled = FeedbackBackBtn.IsEnabled = FbAttach.IsEnabled = FeedbackInput.IsEnabled = FbContact.IsEnabled = FeedbackContactBox.IsEnabled = !busy;
        FeedbackInput_TextChanged(null, null);
    }

    /// <summary>Review: the text cleaned as it will go and, when ticked, the .zip built now; then everything shown on step 2.</summary>
    async void FeedbackNext_Click(object sender, RoutedEventArgs e)
    {
        if (_fbBusy) return;
        var hide = FeedbackOffline ? new List<string>() : HomeIpsToHide().ToList();
        var personal = FeedbackOffline ? new List<string>() : PersonalWords().ToList();
        var c = Feedback.Clean(FeedbackInput.Text, hide, personal);
        if (c.Why != null) { FeedbackNote(FeedbackError(c.Why), true); return; }
        var contact = FeedbackContactOf(FbContact.IsChecked == true, FeedbackContactBox.Text);
        if (contact == "") { FeedbackNote(FeedbackError("contact"), true); return; }
        _fbContact = contact;
        _fbZip = null;
        if (FbAttach.IsChecked == true)
        {
            FeedbackBusy(true);
            FeedbackNote(Loc.T("Collecting the diagnostics…"));
            var failed = false;
            try
            {
                if (FeedbackOffline) _fbZip = Feedback.Fit(_ => SampleFeedbackZip());
                else
                {
                    var (now, json, steamDir, console, h, p) = await ReportParts();
                    _fbZip = await Task.Run(() => Feedback.Fit(tail => Report.Build(now, json, steamDir, console, h, p, tail)));
                }
            }
            catch (Exception ex) { failed = true; _fbZip = null; Log.Warn("Report a problem: couldn't build the .zip: " + ex.Message); }
            finally { FeedbackBusy(false); }
            // Built and still over the limit with the least of each log is "too big"; not built at all says so
            if (_fbZip == null) { FeedbackNote(FeedbackError(failed ? "files" : "big"), true); return; }
        }
        _fbText = c.Text;
        // The summary in the app's own words, and under Show technical details every field and file as it goes (in English)
        FeedbackSumText.Text = Screen(c.Text);
        FeedbackSumZip.Text = FeedbackZipLine(_fbZip);
        FeedbackSumApp.Text = Updater.Clean(AppInfo.Version.Split('+')[0]);
        FeedbackSumWin.Text = Feedback.Windows;
        FeedbackSumContact.Text = FeedbackContactLine(_fbContact);
        // (with Hide usernames on, IPs on screen as •••, as everywhere else: what goes keeps them)
        FeedbackPreview.Text = Screen(Feedback.Preview(FeedbackKind, c.Text, Feedback.Windows, _fbZip, _fbContact));
        FeedbackNote(null);
        FeedbackStep(check: true);
        FeedbackPreview.ScrollToHome();
        _ = Dispatcher.BeginInvoke(() => Keyboard.Focus(FeedbackSendBtn), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>The demo's .zip: the files Save bug report has, with sample lines, nobody's data.</summary>
    static byte[] SampleFeedbackZip()
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in new[] { ("now.txt", "Pickroute (demo)\n"), (AppIds.Files.Settings, "{ }\n"), ("app/registo.log", "12:00:00 OK  Demo\n"),
                ("steam/connection_log.txt", "(demo)\n"), ("cs2/console.log", "(demo)\n") })
            {
                using var w = new StreamWriter(z.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(string.Concat(Enumerable.Repeat(text, 200)));
            }
        return ms.ToArray();
    }

    void FeedbackBack_Click(object sender, RoutedEventArgs e)
    {
        FeedbackNote(null);
        FeedbackStep(check: false);
    }

    /// <summary>Send: exactly what step 2 shows. On success the form closes and forgets the text; on an error it stays as it was.</summary>
    async void FeedbackSend_Click(object sender, RoutedEventArgs e)
    {
        if (_fbBusy || _fbText == null) return;
        if (FeedbackOffline) { CloseFeedback(clear: true); Toast(Loc.T("Demo: nothing was sent."), true); return; }
        FeedbackBusy(true);
        FeedbackNote(Loc.T("Sending…"));
        var kind = FeedbackKind;
        string err;
        // Whatever goes wrong, the form comes back: its buttons are off only while this waits
        try { err = await Feedback.Send(kind, _fbText, Feedback.Windows, _fbZip?.Bytes, _fbContact); }
        catch (Exception ex) { err = "server"; Log.Warn("Report a problem: couldn't send: " + ex.Message); }
        finally { FeedbackBusy(false); }
        if (err != null) { FeedbackNote(FeedbackError(err), true); return; }
        Log.Ok(kind == "idea" ? "Idea sent to the developer from Report a problem." : "Problem sent to the developer from Report a problem.");
        CloseFeedback(clear: true);
        Toast(Loc.T("Report sent. Thanks for helping improve Pickroute."), true);
    }

    /// <summary>
    /// View diagnostic files: these exact bytes in the app's data folder, shown in File Explorer. The copy of the time before goes
    /// (Feedback.SaveCopy), so looking again doesn't leave one more .zip each time.
    /// </summary>
    void FeedbackOpenZip_Click(object sender, RoutedEventArgs e)
    {
        if (_fbZip == null) return;
        if (FeedbackOffline) { Toast(Loc.T("Demo: the .zip would open in File Explorer."), true); return; }
        try
        {
            var path = Feedback.SaveCopy(Paths.Data, _fbZip.Bytes, DateTime.Now);
            ShellLaunch.OpenAsUser(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"", null);
        }
        catch (Exception ex) { FeedbackNote(Loc.F("Couldn't save the .zip: {0}", ex.Message), true); }
    }

    void CloseFeedback(bool clear = false)
    {
        if (_fbBusy) return;
        FeedbackPane.Visibility = Visibility.Collapsed;
        if (!clear) return;
        FeedbackInput.Clear();
        _fbZip = null;
        _fbText = null;
        // the contact isn't kept for the next report: it goes only when you give it again
        _fbContact = null;
        FeedbackContactBox.Clear();
        FbContact.IsChecked = false;
        FeedbackContactBox.Visibility = Visibility.Collapsed;
        FeedbackPreview.Clear();
    }

    void FeedbackClose_Click(object sender, RoutedEventArgs e) => CloseFeedback();

    /// <summary>A click on the dark area around the form closes it, like Cancel (what was written stays for next time).</summary>
    void FeedbackBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != FeedbackPane) return;
        e.Handled = true;
        CloseFeedback();
    }

    /// <summary>Esc closes the form (a question over it takes the key first); Esc on step 2 goes back to step 1.</summary>
    void FeedbackPane_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Dialog.Visibility == Visibility.Visible || e.Key != Key.Escape) return;
        e.Handled = true;
        if (FeedbackCheck.Visibility == Visibility.Visible && !_fbBusy) FeedbackBack_Click(null, null);
        else CloseFeedback();
    }
}
