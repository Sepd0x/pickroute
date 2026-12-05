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
        AccDrops.Text = WeeklyDrops.SummaryText(_accounts.Count(a => d.Claimed(a.SteamId, utc)), _accounts.Count, utc);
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
        ShowDrops(utc);
        Toast(DropMarkedText(a.Name, claimed), Tone.Info, "Undo", () =>
        {
            if (Drops.Accounts.TryGetValue(a.SteamId, out var now)) now.ClaimedAt = was;
            SaveDrops();
            ShowDrops(AppClock.UtcNow);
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
        ShowDrops(AppClock.UtcNow);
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
