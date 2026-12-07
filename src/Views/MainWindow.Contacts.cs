using System.Windows;
using System.Windows.Documents;
using SRT.Core;

namespace SRT;

// Settings > Privacy > What the app contacts, under See what is sent (what is sent, then where). Read only: each
// service from Contacts.All, on or off with the settings as they are now, its addresses and what for. Filled when the panel opens and
// again when a setting it depends on changes.
public partial class MainWindow
{
    /// <summary>
    /// The settings the list reads (Contacts.State). The stats as the Send usage stats switch and See what is sent say them. Following
    /// A followed player's Steam profile is read every 2 minutes while Servers asks its servers.
    /// </summary>
    Contacts.State ContactsNow => new(_s.CheckUpdates, _s.CountUpdateCheck == true, !_s.StatsOff && (_s.StatsAccepted || _demo), _s.PartPhone, _s.PartAccounts, _s.PartProfiles,
        _s.PartPhone && _flags.Any(f => f.Follow), _s.Parts.Achievements,   // the achievements' pictures
        _s.Parts.Discord && DiscordText.AppIdFor(_s.DiscordLook) is var dcId && DiscordPresence.IsId(dcId) && dcId != DiscordPresence.ApplicationId, _s.Parts.Discord && _s.DiscordPresence, _s.DataUpdates);

    void ShowContacts()
    {
        if (ContactsText == null || StatsPreview?.Visibility != Visibility.Visible) return;
        ContactsText.Inlines.Clear();
        var first = true;
        foreach (var (on, name, hosts, what) in ContactLines(ContactsNow))
        {
            if (!first) { ContactsText.Inlines.Add(new LineBreak()); ContactsText.Inlines.Add(new LineBreak()); }
            first = false;
            ContactsText.Inlines.Add(new Run(on) { Foreground = on == Loc.T("On now") ? Ui.Good : Ui.Muted, FontWeight = FontWeights.SemiBold });
            ContactsText.Inlines.Add(new Run("   " + name) { FontWeight = FontWeights.SemiBold });
            if (hosts != "") ContactsText.Inlines.Add(new Run("   " + hosts) { Foreground = Ui.Muted });
            ContactsText.Inlines.Add(new LineBreak());
            ContactsText.Inlines.Add(new Run(what) { Foreground = Ui.Muted });
        }
    }

    /// <summary>Each line of the list with these settings: On or Off, the name, the addresses and what for, in the app's language.</summary>
    public static IEnumerable<(string On, string Name, string Hosts, string What)> ContactLines(Contacts.State s) =>
        Contacts.All.Select(c => (Loc.T(c.On(s) ? "On now" : "Off now"), Loc.T(c.Name), string.Join(", ", c.Shown), Loc.T(c.What)));
}
