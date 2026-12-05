using System.Windows;
using SRT.Core;

namespace SRT;

// CS2's weekly drops on Accounts (Core/WeeklyDrops.cs keeps them in drops.json): the countdown at the end of the title's line ("about",
// as Valve publishes no time), a drop mark on each account (lit when this week's drop is marked as claimed, a click marks it), the
// reminder per account in its right-click menu, and the switch for the reminders in Accounts > Page settings > Weekly drops.
public partial class MainWindow
{
    /// <summary>The countdown and each account's mark, reminder and hours since the reset, as drops.json has them now.</summary>
    void ShowDrops(DateTime utc)
    {
        if (AccDrops == null || Drops is not WeeklyDrops d) return;
        AccDrops.Text = _accounts.Count == 0 ? "" : " · " + DropReset.CountdownText(utc);
        foreach (var a in _accounts.Concat(_accHiddenItems))
        {
            a.DropClaimed = d.Claimed(a.SteamId, utc);
            a.DropRemind = d.Reminds(a.SteamId);
            a.DropHours = WeeklyDrops.HoursText(d.HoursSince(a.SteamId, a.Meta.Profile?.Cs2Hours, utc));
        }
    }

    void SaveDrops()
    {
        if (_demo || Paths.ReadOnly) return;
        try { Drops.Save(Paths.File(WeeklyDrops.FileName)); }
        catch (Exception ex) { Toast(Loc.F("Couldn't save the weekly drops: {0}", ex.Message), Tone.Error); }
    }

    /// <summary>The drop mark on a card or row, or Drop claimed this week in its menu: marked or unmarked for this week.</summary>
    void AccDrop_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        var utc = AppClock.UtcNow;
        var claimed = !Drops.Claimed(a.SteamId, utc);
        if (!Drops.MarkClaimed(a.SteamId, utc, claimed)) { Toast(Loc.T("Couldn't mark this account."), false); return; }
        SaveDrops();
        ShowDrops(utc);
    }

    /// <summary>Remind me when drops reset, in an account's menu. The first one turns the reminders on too, and says so.</summary>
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
}
