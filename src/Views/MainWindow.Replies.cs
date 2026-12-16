using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

// 1.2.4 (Core/FeedbackReplies.cs): the developer's reply to a report you sent from Report a problem, on a card above the Log's lines.
// The app asks at most once a day, only while a report sent in the last 90 days is open: when the app starts, when the Log opens and
// with the update check. A reply not read yet puts a dot on the Log in the sidebar and on the card, and a notice in the bell (the
// toast's, in the Replies area, which opens the Log); opening the Log with the card reads it. Reply opens a box on the card; X hides
// the card on this PC until the developer writes again. In the demo the card shows a sample talk and nothing is asked or sent.
public partial class MainWindow
{
    /// <summary>One card: the texts already translated, the developer's as plain text (a TextBlock never opens a link).</summary>
    public sealed class ReplyCard : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(params string[] names) { foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n)); }

        public string Token { get; init; }
        public bool Answerable { get; init; }
        public bool Unread { get; init; }
        public Visibility UnreadVis => Unread ? Visibility.Visible : Visibility.Collapsed;
        public string UnreadTip => Loc.T("New reply");
        public string Title { get; init; }
        public string Head { get; init; }
        /// <summary>Where the talk is: waiting for your reply, waiting for the developer, or closed.</summary>
        public string State { get; init; }
        public string Quote { get; init; }
        public string Fixed { get; init; }
        public Visibility FixedVis => Fixed == null ? Visibility.Collapsed : Visibility.Visible;
        public List<ReplyLine> Lines { get; init; }
        public string HideTip => Loc.T("Hide on this PC. The conversation stays open, and a new reply from the developer shows it again.");
        public string ReplyText => Loc.T("Reply");
        public string SendText => Loc.T("Send reply");
        public string CancelText => Loc.T("Cancel");
        public string BoxHint => Loc.T("Write your answer. Plain text, only the developer reads it.");

        bool _open, _busy, _noteBad;
        string _draft = "", _note;
        public string Quiet { get; init; }
        public bool Open { get => _open; set { _open = value; Changed(nameof(BoxVis), nameof(ReplyVis), nameof(Note)); } }
        public bool Busy { get => _busy; set { _busy = value; Changed(nameof(CanSend)); } }
        public string Draft { get => _draft; set { _draft = value ?? ""; Changed(nameof(Draft), nameof(Count), nameof(CanSend)); } }
        public Visibility BoxVis => _open ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ReplyVis => !_open && Answerable ? Visibility.Visible : Visibility.Collapsed;
        public string Count => $"{_draft.Length}/{Feedback.MaxAnswerText}";
        public bool CanSend => !_busy && Feedback.CleanAnswer(_draft).Why == null;
        /// <summary>The line on the right: an error or "Sending…" while there is one, else what the card says quietly.</summary>
        public string Note { get => _note ?? (_open ? null : Quiet); set { _note = value; Changed(nameof(Note)); } }
        /// <summary>The note is an error (Warn), not a quiet line (Faint): the XAML picks the colour.</summary>
        public bool NoteBad { get => _noteBad; set { _noteBad = value; Changed(nameof(NoteBad)); } }
    }

    /// <summary>
    /// A line of the talk: who ("You: " for your answers, nothing for the developer's), the text, and whose (Text or Muted). A long one
    /// shows its first lines (<see cref="ShortHeight"/>) and Show more.
    /// </summary>
    public sealed class ReplyLine : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public const double ShortHeight = 90;   // 5 lines of 18 px
        public ReplyLine(string who, string text, bool dev) { Who = who; Text = text; Dev = dev; }
        public string Who { get; }
        public string Text { get; }
        public bool Dev { get; }
        /// <summary>Long enough to be cut: more than about 5 lines at the card's 900 px.</summary>
        public bool Long => Text.Length > 420 || Text.Count(c => c == '\n') >= 5;
        bool _more;
        public bool More { get => _more; set { _more = value; PropertyChanged?.Invoke(this, new(nameof(MaxHeight))); PropertyChanged?.Invoke(this, new(nameof(MoreText))); } }
        public double MaxHeight => Long && !_more ? ShortHeight : double.PositiveInfinity;
        public Visibility MoreVis => Long ? Visibility.Visible : Visibility.Collapsed;
        public string MoreText => Loc.T(_more ? "Show less" : "Show more");
    }

    /// <summary>
    /// The card for a report with news: the title, "to your problem report of 14 Dec.", where the talk is, your words, the talk (the
    /// last 4 messages), the fix and what you can do now.
    /// </summary>
    public static ReplyCard CardOf(Feedback.Sent s, string current)
    {
        var lines = s.Messages.TakeLast(4).Select(m => m.Who == "dev" ? new ReplyLine("", m.Text, true) : new ReplyLine(Loc.T("You:") + " ", m.Text, false)).ToList();
        if (lines.Count == 0 && s.Fixed != null) lines.Add(new ReplyLine("", Loc.F("Your report was fixed in {0}. Thanks for sending it.", s.Fixed), true));
        var day = s.At.ToLocalTime().ToString("d MMM", Loc.Culture);
        var waitsForYou = s.CanAnswer;
        var quiet = s.Closed ? Loc.T("The developer closed this conversation.")
            : s.Fixed != null && Updater.IsNewer(s.Fixed, current) ? Loc.F("Update to {0} to get the fix.", s.Fixed)
            : s.AnswersLeft == 0 ? Loc.T("You've used your 3 replies on this report.")
            : waitsForYou ? (s.AnswersLeft == 1 ? Loc.T("You can send 1 more reply") : Loc.F("You can send {0} more replies", s.AnswersLeft))
            : Loc.T("Replies come here, in the Log.");
        return new ReplyCard
        {
            Token = s.Token,
            Answerable = waitsForYou,
            Unread = s.Unread,
            Title = Loc.T("Reply from the developer"),
            Head = s.Kind == "idea" ? Loc.F("to your idea of {0}", day) : Loc.F("to your problem report of {0}", day),
            State = s.Closed ? Loc.T("Closed") : waitsForYou ? Loc.T("Waiting for your reply") : Loc.T("Waiting for the developer"),
            Quote = Loc.F("You wrote: “{0}”", s.Excerpt ?? ""),
            Fixed = s.Fixed == null ? null : Loc.F("Fixed in {0}", s.Fixed),
            Lines = lines,
            Quiet = quiet,
        };
    }

    /// <summary>The Log's dot in the sidebar (Look.Dot): on while a reply isn't read. Kept for a sidebar made again (NavItem).</summary>
    bool _replyDot;

    void ShowReplyDot(bool on)
    {
        _replyDot = on;
        if (_navs.TryGetValue("Log", out var list)) foreach (var b in list) SRT.Look.SetDot(b, on);
    }

    /// <summary>
    /// The cards from feedback.json (the demo's sample in the demo), or none. A card that was open keeps its box and what you were
    /// typing. With the Log on screen, what the cards show is read now: their dot stays for this look, the sidebar's and the bell's go.
    /// </summary>
    void ShowReplies()
    {
        if (ReplyCards == null) return;
        List<Feedback.Sent> list;
        if (FeedbackOffline) list = _demo ? new() { DemoReply() } : new();
        else
        {
            try { list = Feedback.Cards(Feedback.Load()); }
            catch (Exception ex) { Log.Warn("Replies from the developer: couldn't read them (" + ex.Message + ")."); list = new(); }
        }
        var current = Updater.Clean(AppInfo.Version.Split('+')[0]);
        var before = (ReplyCards.ItemsSource as List<ReplyCard> ?? new()).ToDictionary(c => c.Token);
        var cards = list.Select(s => CardOf(s, current)).ToList();
        foreach (var c in cards)
            if (before.TryGetValue(c.Token, out var old) && old.Open && c.Answerable) { c.Draft = old.Draft; c.Open = true; }
        ReplyCards.ItemsSource = cards;
        ReplyCardsBox.Visibility = cards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // the reply not read (first, Feedback.Cards) in view: the bell's notice opens the Log on it
        if (cards.Count > 0 && cards[0].Unread) ReplyCardsBox.ScrollToTop();
        if (PageLog.IsVisible && IsVisible)
        {
            if (!FeedbackOffline) Feedback.MarkRead(cards.Select(c => c.Token));
            NoticesSeen("Log");
        }
        ShowReplyState();
    }

    /// <summary>The Log's dot from feedback.json: on while a reply isn't read (the demo: never).</summary>
    void ShowReplyState()
    {
        if (FeedbackOffline) { ShowReplyDot(false); return; }
        try { ShowReplyDot(Feedback.Unread(Feedback.Load()).Count > 0); }
        catch (Exception) { ShowReplyDot(false); }
    }

    /// <summary>The demo's sample: a problem, the developer's answer and the version that fixed it. Nobody's data.</summary>
    static Feedback.Sent DemoReply() => new()
    {
        Token = new string('0', 32), Kind = "problem", At = DateTime.UtcNow.AddHours(-6),
        Excerpt = "Change IP gets stuck after the USB cable drops for a second. It says Waiting for the phone until I restart the app.",
        Fixed = "1.2.5",
        Messages = { new() { Who = "dev", Ts = 1, Text = "Thanks for the report and the files. I could make it happen by unplugging the cable during Change IP: the app waited for a phone that had already come back. It is fixed in 1.2.5." } },
    };

    bool _askingReplies;

    /// <summary>
    /// Asks for the developer's replies when it is time (Feedback.AskReplies: once a UTC day, only with open reports), then shows the
    /// cards and the dot; new news gets one toast with Open (the Log), kept unread in the bell under Replies. Nothing when the server
    /// has no answer (an old one, or no network). Never in the demo or the recording build.
    /// </summary>
    async Task AskRepliesNow()
    {
        if (FeedbackOffline || _askingReplies) return;
        _askingReplies = true;
        try
        {
            var news = await Feedback.AskReplies(DateTime.UtcNow);
            if (news == null) return;
            var onLog = PageLog.IsVisible && IsVisible;
            ShowReplies();
            if (news.Count > 0 && !onLog)
            {
                Log.Info(news.Count == 1 ? "Reply from the developer to a report you sent." : $"Replies from the developer to {news.Count} reports you sent.");
                _noticeArea = NoticeArea.Replies;
                try { Toast(Loc.T("The developer replied to your report."), Tone.Info, Loc.T("Open"), () => { ShowPage("Log"); return Task.CompletedTask; }); }
                finally { _noticeArea = null; }
            }
        }
        catch (Exception ex) { Log.Warn("Replies from the developer: " + ex.Message); }
        finally { _askingReplies = false; }
    }

    static ReplyCard CardFrom(object sender) => (sender as FrameworkElement)?.DataContext as ReplyCard;

    void ReplyOpen_Click(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ReplyCard c) return;
        c.Note = null;
        c.Open = true;
    }

    /// <summary>Show more / Show less on a long message.</summary>
    void ReplyMore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReplyLine l) l.More = !l.More;
    }

    /// <summary>The box takes the keyboard as it opens.</summary>
    void ReplyBox_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox t && t.IsVisible) _ = Dispatcher.BeginInvoke(() => t.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    void ReplyCancel_Click(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ReplyCard c || c.Busy) return;
        c.Note = null;
        c.Open = false;
    }

    /// <summary>What the card says when your answer didn't go, by the error word of Feedback.Answer.</summary>
    public static string ReplyError(string error) => Loc.T(error switch
    {
        "short" => "Write a little more.",
        "wait" => "Wait for the developer's next message to answer again.",
        "limit" => "You've used your 3 replies on this report.",
        "none" => "This conversation has ended.",
        "full" => "Pickroute's server takes no more answers today. Try again tomorrow.",
        "busy" => "Pickroute's server is busy. Try again in a minute.",
        "offline" => "Couldn't reach Pickroute's server. Check the connection and try again.",
        _ => "Pickroute's server didn't take it. Try again later.",
    });

    async void ReplySend_Click(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ReplyCard c || c.Busy) return;
        if (FeedbackOffline) { c.Open = false; Toast(Loc.T("Demo: nothing was sent."), true); return; }
        var hide = HomeIpsToHide().ToList();
        var personal = PersonalWords().ToList();
        var (text, why) = Feedback.CleanAnswer(c.Draft, hide, personal);
        if (why != null) { c.Note = ReplyError(why); c.NoteBad = true; return; }
        c.Busy = true;
        c.Note = Loc.T("Sending…");
        c.NoteBad = false;
        string err;
        try { err = await Feedback.Answer(c.Token, text, DateTime.UtcNow); }
        catch (Exception ex) { err = "server"; Log.Warn("Replies from the developer: couldn't send your answer: " + ex.Message); }
        finally { c.Busy = false; }
        // limit and none end the answers on this report: the card is made again without Reply (its line says why; X still closes it)
        if (err is "limit" or "none") { ShowReplies(); Toast(ReplyError(err), false); return; }
        if (err != null) { c.Note = ReplyError(err); c.NoteBad = true; return; }
        Log.Ok("Your answer went to the developer.");
        c.Open = false;
        ShowReplies();
        Toast(Loc.T("Answer sent to the developer."), true);
    }

    void ReplyHide_Click(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ReplyCard c) return;
        if (!FeedbackOffline) Feedback.HideCard(c.Token);
        if (ReplyCards.ItemsSource is List<ReplyCard> list)
        {
            var left = list.Where(x => x != c).ToList();
            ReplyCards.ItemsSource = left;
            ReplyCardsBox.Visibility = left.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowReplyState();
    }
}
