using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Log > Feature ideas (Core/Ideas.cs): everyone's ideas, most voted first, a vote, a new idea, Delete my votes. The list is asked
// when the panel opens; nothing else goes out until a button is pressed. In the demo and the recording build: a sample list, nothing sent.
public partial class MainWindow
{
    /// <summary>One row of the list, as the panel draws it.</summary>
    public sealed class IdeaRow
    {
        public int N { get; init; }
        public string Text { get; init; }
        public string State { get; init; }
        public int K { get; init; }
        public bool Voted { get; init; }
        public bool Mine { get; init; }
        public bool Idle { get; init; } = true;
        /// <summary>The first idea done: the "Done" title goes over it.</summary>
        public bool DoneHead { get; init; }
        public string DoneTitle => Loc.T("Done").ToUpper(Loc.Culture);
        public bool CanVote => State is "new" or "planned";
        public bool ShowVoted => CanVote && Voted;
        public bool ShowVote => CanVote && !Voted;
        public string Votes => K.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public string VotesTip => Fmt.Count(K, "vote");
        public string VoteText => Loc.T("Vote");
        public string VotedText => Loc.T("Voted");
        public string VoteTip => Loc.T(Voted ? "Take your vote back" : "Vote for this idea");
        /// <summary>The buttons' names for a screen reader, with the idea they are for (six "Vote" in a row said nothing).</summary>
        public string VoteName => Loc.F("Vote: {0}", Text);
        public string VotedName => Loc.F("Voted: {0}", Text);
        public string StateText => Loc.T(StateName(State));
        public Brush StateBrush => State switch { "planned" => Ui.Accent, "done" => Ui.Good, "wont" => Ui.Faint, _ => Ui.Muted };
        public string Extra => Mine ? "  ·  " + Loc.T("Yours") : "";
        /// <summary>Done and Won't do: the votes and the idea at 70 %; the state line stays whole, so "Won't do" keeps 4.5:1.</summary>
        public double Dim => CanVote ? 1 : 0.7;
    }

    /// <summary>The state as the panel says it.</summary>
    public static string StateName(string s) => s switch { "planned" => "Planned", "done" => "Done", "wont" => "Won't do", _ => "New" };

    /// <summary>
    /// The order of the panel: the open ones (New, Planned) by votes, then Won't do, then Done at the end under its title; the oldest
    /// first among equals. Done in the middle of the votes (41, 33, 25 done, 17) read as a sorting mistake.
    /// </summary>
    public static List<Ideas.Idea> IdeasOrder(IEnumerable<Ideas.Idea> list) =>
        list.OrderBy(i => i.S switch { "wont" => 1, "done" => 2, _ => 0 }).ThenByDescending(i => i.K).ThenBy(i => i.N).ToList();

    /// <summary>The row of <paramref name="ordered"/> that gets the "Done" title over it: the first one done (-1: none is).</summary>
    public static int IdeasDoneHead(IReadOnlyList<Ideas.Idea> ordered)
    {
        for (var i = 0; i < ordered.Count; i++) if (ordered[i].S == "done") return i;
        return -1;
    }

    /// <summary>What the panel says when the server didn't take a request, by the error word of Core/Ideas.cs.</summary>
    public static string IdeasError(string error) => Loc.T(error switch
    {
        "short" => "Write a little more: at least 10 letters.",
        "long" => "That's too long: 300 characters at most.",
        "limit" => "That's 3 ideas from this PC today. Vote for others, or try again tomorrow.",
        "full" => "The list takes no new ideas for today. Try again tomorrow.",
        "closed" => "An idea like this one was closed already.",
        "gone" => "That idea isn't on the list any more.",
        "busy" => "Pickroute's server is busy. Try again in a minute.",
        "offline" => "Couldn't reach Pickroute's server. Check the connection and try again.",
        _ => "Pickroute's server didn't take it. Try again later.",
    });

    List<Ideas.Idea> _ideas = new();
    readonly HashSet<int> _demoVotes = new(), _demoMine = new();
    bool _ideasBusy;
    bool IdeasOffline => _demo || Rec.On;

    async void Ideas_Click(object sender, RoutedEventArgs e) => await OpenIdeas();

    /// <summary>Opens the panel and asks for the list (the only thing sent without a button inside it: no ID, no body).</summary>
    public async Task OpenIdeas()
    {
        IdeasPane.Visibility = Visibility.Visible;
        IdeaInput_TextChanged(null, null);
        _ = Dispatcher.BeginInvoke(() => Keyboard.Focus(IdeaInput), System.Windows.Threading.DispatcherPriority.Input);
        if (IdeasOffline) { _ideas = Ideas.Sample(); ShowIdeas(); return; }
        IdeasNote(Loc.T("Loading the list…"));
        _ideasBusy = true;
        ShowIdeas();
        var (list, error) = await Ideas.List();
        _ideasBusy = false;
        if (list != null) _ideas = list;
        ShowIdeas(list == null ? IdeasError(error) : null);
    }

    void IdeasNote(string text)
    {
        IdeasStatus.Text = text ?? "";
        IdeasStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    void ShowIdeas(string note = null)
    {
        var local = IdeasOffline ? null : Ideas.Load();
        bool voted(int n) => IdeasOffline ? _demoVotes.Contains(n) : local.Voted.Contains(n);
        bool mine(int n) => IdeasOffline ? _demoMine.Contains(n) : local.Mine.Contains(n);
        var ordered = IdeasOrder(_ideas);
        var doneHead = IdeasDoneHead(ordered);
        IdeasList.ItemsSource = ordered.Select((i, at) => new IdeaRow
        {
            N = i.N, Text = i.T, State = i.S, K = i.K, Voted = voted(i.N), Mine = mine(i.N), Idle = !_ideasBusy, DoneHead = at == doneHead,
        }).ToList();
        if (note != null) IdeasNote(note);
        else if (!_ideasBusy) IdeasNote(_ideas.Count == 0 ? Loc.T("No ideas yet. Yours can be the first.") : null);
        IdeaInput_TextChanged(null, null);
    }

    async void IdeaVote_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not IdeaRow row || _ideasBusy) return;
        if (ProjectSwitches.Says(ProjectSwitch.Ideas) is string off) { IdeasNote(off); return; }
        var on = !row.Voted;
        if (IdeasOffline)
        {
            if (on) _demoVotes.Add(row.N); else _demoVotes.Remove(row.N);
            _ideas = _ideas.Select(i => i.N == row.N ? i with { K = Math.Max(0, i.K + (on ? 1 : -1)) } : i).ToList();
            ShowIdeas();
            return;
        }
        _ideasBusy = true;
        ShowIdeas();
        var r = await Ideas.Vote(row.N, on);
        _ideasBusy = false;
        if (r.Error == null) _ideas = _ideas.Select(i => i.N == r.N ? i with { K = r.K } : i).ToList();
        else if (r.Error is "gone" or "closed" && await Ideas.List() is ({ } fresh, null)) _ideas = fresh;
        ShowIdeas(r.Error == null ? null : IdeasError(r.Error));
    }

    async void IdeaSend_Click(object sender, RoutedEventArgs e)
    {
        var c = Ideas.Clean(IdeaInput.Text);
        if (c.Why != null) { IdeasNote(IdeasError(c.Why)); return; }
        if (ProjectSwitches.Says(ProjectSwitch.Ideas) is string off) { IdeasNote(off); return; }
        if (IdeasOffline)
        {
            var n = _ideas.Select(i => i.N).DefaultIfEmpty(0).Max() + 1;
            _ideas.Add(new Ideas.Idea(n, c.Text, "new", 1));
            _demoVotes.Add(n);
            _demoMine.Add(n);
            IdeaInput.Clear();
            ShowIdeas(Loc.T("Thanks. Your idea is on the list."));
            return;
        }
        _ideasBusy = true;
        ShowIdeas(Loc.T("Sending…"));
        var r = await Ideas.Send(c.Text);
        _ideasBusy = false;
        if (r.Error != null) { ShowIdeas(IdeasError(r.Error)); return; }
        IdeaInput.Clear();
        if (await Ideas.List() is ({ } fresh, null)) _ideas = fresh;
        else if (!_ideas.Any(i => i.N == r.N)) _ideas.Add(new Ideas.Idea(r.N, r.Text, "new", r.K));
        ShowIdeas(SentText(r));
    }

    /// <summary>What the panel says after a send the server took: a new idea or a vote for one, listed now or once it's checked.</summary>
    public static string SentText(Ideas.Sent r) => Loc.T(r.Held
        ? r.Dup ? "Someone sent this idea already: your vote went to it. It will be on the list once it's checked." : "Thanks. Your idea will be on the list once it's checked."
        : r.Dup ? "Someone had this idea already: your vote went to it." : "Thanks. Your idea is on the list.");

    void IdeaInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IdeaInput == null || IdeaSendBtn == null) return;
        var text = IdeaInput.Text ?? "";
        var c = Ideas.Clean(text);
        IdeaCount.Text = $"{text.Length}/{Ideas.Max}";
        IdeaSendBtn.IsEnabled = !_ideasBusy && c.Why == null;
        IdeaHint.Text = Loc.T(c.Removed ? "A link, email, IP or long number in it will be taken out." : "Links, emails, IPs and long numbers are taken out before it is sent.");
        IdeaHint.Foreground = c.Removed ? Ui.Warn : Ui.Faint;
    }

    async void IdeasForget_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ask(Loc.T("Delete my votes"), Loc.T("Takes back every vote from this PC and removes it as the sender of its ideas. The ideas' text stays on the list. "
                + "A new ideas ID is made the next time you vote or send one."), Loc.T("Delete my votes"), danger: true)) return;
        if (IdeasOffline) { _demoVotes.Clear(); _demoMine.Clear(); ShowIdeas(); Toast(Loc.T("Your votes were deleted."), true); return; }
        using var busy = Busy(sender, "Deleting…");   // the server can take seconds
        if (!await Ideas.Forget()) { Toast(Loc.T("Couldn't reach Pickroute's server. Nothing was deleted; try again later."), Tone.Warn); return; }
        Toast(Loc.T("Your votes were deleted."), true);
        if (IdeasPane.Visibility == Visibility.Visible && await Ideas.List() is ({ } fresh, null)) _ideas = fresh;
        ShowIdeas();
    }

    void IdeasClose_Click(object sender, RoutedEventArgs e) => IdeasPane.Visibility = Visibility.Collapsed;

    /// <summary>A click on the dark area around the panel closes it, like Close.</summary>
    void IdeasBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != IdeasPane) return;
        e.Handled = true;
        IdeasPane.Visibility = Visibility.Collapsed;
    }

    /// <summary>Esc closes the panel (a question over it takes the key first); Enter in the box sends.</summary>
    void IdeasPane_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Dialog.Visibility == Visibility.Visible) return;
        if (e.Key == Key.Escape) { IdeasPane.Visibility = Visibility.Collapsed; e.Handled = true; }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement == IdeaInput && IdeaSendBtn.IsEnabled) { IdeaSend_Click(IdeaSendBtn, null); e.Handled = true; }
    }
}
