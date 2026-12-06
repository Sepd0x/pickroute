using System.Windows;
using SRT.Core;

namespace SRT;

// CS2's weekly drops on Accounts (Core/WeeklyDrops.cs keeps them in drops.json): a line under the title ("Weekly drops · 2 of 8 marked ·
// reset in about 4 d 8 h", "about" as Valve publishes no time), a gift on each account (lit, with a check, once this week's drop is
// marked as claimed; a click marks it, with Undo), the weekly reminder per account in its right-click menu, and in Accounts > Page
// settings > Weekly drops the switches for all of it and for the reminders. Marked, never "claimed" as fact: the app can't check Steam.
public partial class MainWindow
{
    /// <summary>The line under the title and each account's gift, reminder and hours this week, as drops.json has them now.</summary>
    void ShowDrops(DateTime utc)
    {
        if (AccDrops == null || Drops is not WeeklyDrops d) return;
        var shown = _s?.DropsShown != false;
        var all = _accounts.Concat(_accHiddenItems).ToList();
        foreach (var a in all)
        {
            a.DropsShown = shown;
            a.DropClaimed = shown && d.Claimed(a.SteamId, utc);
            a.DropRemind = shown && d.Reminds(a.SteamId);
            a.DropHours = WeeklyDrops.HoursText(d.HoursSince(a.SteamId, a.Meta.Profile?.Cs2Hours, utc));
        }
        AccDrops.Visibility = shown && _accounts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowAccHead();   // the table's Drop goes with the gifts
        AccDrops.Text = WeeklyDrops.SummaryText(_accounts.Count(a => d.Claimed(a.SteamId, utc)), _accounts.Count, utc);
        AccDropsLinkText.Text = DropFilterText(_dropFilter);
    }

    /// <summary>1.2.0. Which accounts show by their weekly drop (only while Show weekly drops is on). Not saved: All at each start.</summary>
    DropFilter _dropFilter = DropFilter.All;

    /// <summary>The link's text: "Show: all accounts", "Show: marked", "Show: not marked", "Show: reminder on".</summary>
    public static string DropFilterText(DropFilter f) => f switch
    {
        DropFilter.Marked => Loc.T("Show: marked"),
        DropFilter.NotMarked => Loc.T("Show: not marked"),
        DropFilter.Reminder => Loc.T("Show: reminder on"),
        _ => Loc.T("Show: all accounts"),
    };

    /// <summary>Accounts' list with the drop filter (ApplyAccountFilter): nothing filtered while the drops are hidden.</summary>
    IEnumerable<AccountItem> DropFiltered(IEnumerable<AccountItem> list)
    {
        if (_dropFilter == DropFilter.All || _s?.DropsShown == false || Drops is not WeeklyDrops d) return list;
        var utc = AppClock.UtcNow;
        return list.Where(a => WeeklyDrops.Passes(_dropFilter, d.Claimed(a.SteamId, utc), d.Reminds(a.SteamId)));
    }

    /// <summary>
    /// The link after the weekly drops line: which accounts show (all, marked, not marked, reminder on), mark or unmark the shown ones
    /// at once (with Undo), and the drop history.
    /// </summary>
    void AccDropsMenu_Click(object sender, RoutedEventArgs e)
    {
        var m = new System.Windows.Controls.ContextMenu { LayoutTransform = ZoomTransform(_zoom), PlacementTarget = AccDropsMore, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        System.Windows.Controls.MenuItem Item(string text, string glyph, Action run, bool enabled = true)
        {
            var i = new System.Windows.Controls.MenuItem { Header = Loc.T(text), Tag = glyph, IsEnabled = enabled };
            i.Click += (_, _) => run();
            return i;
        }
        // a title over each part, not a thing to click: SHOW (the filter), then ACTIONS
        System.Windows.Controls.MenuItem Title(string text) =>
            new() { Header = Loc.T(text).ToUpper(Loc.Culture), IsEnabled = false, FontSize = 10.5, Foreground = Ui.Faint };
        m.Items.Add(Title("Show"));
        foreach (var f in Enum.GetValues<DropFilter>())
        {
            var label = f switch { DropFilter.Marked => "Marked as claimed", DropFilter.NotMarked => "Not marked", DropFilter.Reminder => "Reminder on", _ => "All accounts" };
            m.Items.Add(Item(label, f == _dropFilter ? "" : null, () => SetDropFilter(f)));
        }
        m.Items.Add(new System.Windows.Controls.Separator());
        m.Items.Add(Title("Actions"));
        // every account the search and filters show, the ones out of the scroll too; how many each action changes, off at 0
        var shown = _accShown.Where(a => !a.Meta.Hidden).Select(a => a.SteamId).ToList();
        var (toMark, toUnmark) = MarkShownCounts(shown.Select(id => Drops.Claimed(id, AppClock.UtcNow)));
        m.Items.Add(Item(Loc.F("Mark shown as claimed ({0})", toMark), "", () => MarkShownDrops(shown, true), toMark > 0));
        m.Items.Add(Item(Loc.F("Unmark shown ({0})", toUnmark), "", () => MarkShownDrops(shown, false), toUnmark > 0));
        m.Items.Add(new System.Windows.Controls.Separator());
        m.Items.Add(Item("Drop history…", "", ShowDropHistory));
        m.IsOpen = true;
    }

    /// <summary>How many of the shown accounts Mark shown as claimed and Unmark shown would change (the not marked, the marked).</summary>
    public static (int ToMark, int ToUnmark) MarkShownCounts(IEnumerable<bool> marked)
    {
        var l = marked.ToList();
        return (l.Count(m => !m), l.Count(m => m));
    }

    /// <summary>
    /// After a mark, an Undo or a reminder changed: the line and the gifts, and the list again while the drop filter shows only some
    /// (an account that no longer passes it leaves the list at once, as with the shown ones).
    /// </summary>
    void DropsChanged(DateTime utc)
    {
        ShowDrops(utc);
        if (_dropFilter != DropFilter.All) ApplyAccountFilter();
    }

    void SetDropFilter(DropFilter f)
    {
        _dropFilter = f;
        AccDropsLinkText.Text = DropFilterText(f);
        _accResort = true;
        ApplyAccountFilter();
    }

    /// <summary>Marks or unmarks this week's drop on the accounts shown, with Undo in the toast.</summary>
    void MarkShownDrops(IReadOnlyList<string> ids, bool claimed)
    {
        var utc = AppClock.UtcNow;
        var before = Drops.MarkAll(ids, utc, claimed);
        if (before.Count == 0) { Toast(claimed ? Loc.T("Every account shown is already marked.") : Loc.T("No account shown is marked."), Tone.Info); return; }
        SaveDrops();
        DropsChanged(utc);
        Toast(MarkedShownText(before.Count, claimed), Tone.Info, "Undo", () =>
        {
            var now = AppClock.UtcNow;
            foreach (var (id, was) in before) Drops.SetClaimedAt(id, was, now);
            SaveDrops();
            DropsChanged(now);
            return Task.CompletedTask;
        });
    }

    /// <summary>What marking the shown accounts says: "Weekly drop marked as claimed on 3 accounts."</summary>
    public static string MarkedShownText(int count, bool claimed) => count == 1
        ? (claimed ? Loc.T("Weekly drop marked as claimed on 1 account.") : Loc.T("Weekly drop unmarked on 1 account."))
        : claimed ? Loc.F("Weekly drop marked as claimed on {0} accounts.", count) : Loc.F("Weekly drop unmarked on {0} accounts.", count);

    /// <summary>The drop history: the last 8 weeks, how many accounts were marked each week and which. Only what you marked here.</summary>
    void ShowDropHistory()
    {
        var utc = AppClock.UtcNow;
        var names = _accounts.GroupBy(a => a.SteamId).ToDictionary(g => g.Key, g => g.First().Name);
        var weeks = Drops.History(names.Keys, utc);
        var now = DropReset.Last(utc);
        var text = string.Join("\n", weeks.Select(w => WeeklyDrops.HistoryLine(w.Week, w.Marked.Select(id => names[id]).ToList(), names.Count, w.Week == now)))
            + "\n\n" + Loc.T("What you marked on this PC. Pickroute can't check Steam, so a mark is not proof the drop was received.");
        new NoticeWindow(Loc.T("Weekly drop history"), text, Loc.T("Close")) { Owner = this }.ShowAndWait();
    }

    void SaveDrops()
    {
        if (_demo || Paths.ReadOnly) return;
        try { Drops.Save(Paths.File(WeeklyDrops.FileName)); }
        catch (Exception ex) { Toast(Loc.F("Couldn't save the weekly drops: {0}", ex.Message), Tone.Error); }
    }

    /// <summary>The gift on a card or row, or the menu's line: marked or unmarked for this week, with Undo in the toast.</summary>
    void AccDrop_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        var utc = AppClock.UtcNow;
        var was = Drops.Accounts.TryGetValue(a.SteamId, out var cur) ? cur.ClaimedAt : null;
        var claimed = !Drops.Claimed(a.SteamId, utc);
        if (!Drops.MarkClaimed(a.SteamId, utc, claimed)) { Toast(Loc.T("Couldn't mark this account."), false); return; }
        SaveDrops();
        DropsChanged(utc);
        Toast(DropMarkedText(a.Name, claimed), Tone.Info, "Undo", () =>
        {
            Drops.SetClaimedAt(a.SteamId, was, AppClock.UtcNow);   // the history of this week follows
            SaveDrops();
            DropsChanged(AppClock.UtcNow);
            return Task.CompletedTask;
        });
    }

    /// <summary>What a click on the gift says: marked or unmarked, for which account.</summary>
    public static string DropMarkedText(string name, bool claimed) =>
        claimed ? Loc.F("{0}: weekly drop marked as claimed.", name) : Loc.F("{0}: weekly drop unmarked.", name);

    /// <summary>Remind me each week, in an account's menu. The first one turns the reminders on too, and says so.</summary>
    void AccDropRemind_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        var on = !Drops.Reminds(a.SteamId);
        if (!Drops.SetRemind(a.SteamId, on)) { Toast(Loc.T("Couldn't mark this account."), false); return; }
        SaveDrops();
        if (on && !_s.DropReminders)
        {
            _s.DropReminders = true;
            DropRemindersBox.IsChecked = true;
            SaveSettings();
            Toast(Loc.F("Reminder on for {0}. Weekly drop reminders are on (Accounts > Page settings).", a.Name), true);
        }
        // the menu closed: only a small bell changed on the card, so the change is said every time
        else Toast(on ? Loc.F("Weekly reminder on for {0}.", a.Name) : Loc.F("Weekly reminder off for {0}.", a.Name), true);
        DropsChanged(AppClock.UtcNow);
    }

    void DropReminders_Click(object sender, RoutedEventArgs e)
    {
        _s.DropReminders = DropRemindersBox.IsChecked == true;
        SaveSettings();
    }

    /// <summary>Show weekly drops: off hides the line and the gifts and stops the reminders; what was marked stays in drops.json.</summary>
    void DropsShown_Click(object sender, RoutedEventArgs e)
    {
        _s.DropsShown = DropsShownBox.IsChecked == true;
        DropRemindersBox.IsEnabled = _s.DropsShown;
        SaveSettings();
        ShowDrops(AppClock.UtcNow);
    }
}
