using System.Windows;
using SRT.Core;

namespace SRT;

// Connection: the connection mode (what goes through the phone) apart from the protection. The Leak protection card on the right
// and the Keep changing box under Change IP show settings that live in the page's panel (Page settings): the same setting, kept in
// step both ways, so a click in either place is the other's too.
public partial class MainWindow
{
    /// <summary>The Leak protection card's state, on its right: what the block does for CS2 now.</summary>
    public enum LeakTone { Good, Warn, Muted }

    public static (string Text, LeakTone Tone) LeakStateOf(bool protOn, bool noPhone) =>
        noPhone ? (Loc.Key("Off: no phone"), LeakTone.Warn)
        : protOn ? (Loc.Key("On for CS2"), LeakTone.Good)
        : (Loc.Key("Off"), LeakTone.Muted);

    void UpdateLeakCard()
    {
        if (LeakState == null) return;
        var (text, tone) = LeakStateOf(_protOn, _s?.NoPhone == true);
        LeakState.Text = Loc.T(text);
        LeakState.Foreground = tone switch { LeakTone.Good => Ui.Good, LeakTone.Warn => Ui.Warn, _ => Ui.Muted };
    }

    /// <summary>The card and the box follow the settings (on start, and after a change in the panel).</summary>
    void SyncConnectionCards()
    {
        if (LockCs2Conn == null || _s == null) return;
        LockCs2Conn.IsChecked = _s.LockCs2;
        New16Conn.IsChecked = _s.RequireNew16;
        ModeServersSub.Text = Loc.T(GameOnlySub(_s.LockCs2));
        UpdateLeakCard();
    }

    /// <summary>
    /// The line under Game only. Other servers are only blocked while CS2 only through the phone is on; with it off they are
    /// reached from the home IP, and the line said they were blocked all the same.
    /// </summary>
    public static string GameOnlySub(bool lockCs2) => lockCs2
        ? "Only servers on your list. Unlisted servers are blocked."
        : "Servers on your list go through the phone. Other servers see your home IP.";

    /// <summary>CS2 only through the phone, on the card: the same setting as Page settings > Protection's switch.</summary>
    void LockCs2Conn_Click(object sender, RoutedEventArgs e)
    {
        LockCs2Box.IsChecked = LockCs2Conn.IsChecked == true;
        SettingChanged(sender, e);
    }

    /// <summary>Keep changing until the IP is in a new range, under Change IP: the same setting as Page settings > Change IP's switch.</summary>
    void New16Conn_Click(object sender, RoutedEventArgs e)
    {
        New16Box.IsChecked = New16Conn.IsChecked == true;
        SettingChanged(sender, e);
    }

    /// <summary>
    /// A network's name (the hotspot's SSID) where Connection shows it: the list of how the PC connects, the page's subtitle (the
    /// list's pick), the line under the list and its tooltips. With Hide usernames on it is •••, as in Checks.
    /// </summary>
    public static string NetShown(string name, bool hide) => hide && !string.IsNullOrEmpty(name) ? Rec.Mask : name;

    string NetShown(string name) => NetShown(name, HideLogins);

    /// <summary>Hide usernames changed: the list and the line under it are made again with the names shown or hidden.</summary>
    void RemaskEgress()
    {
        if (EgressCombo == null || _last?.Adapters == null) return;
        EgressCombo.Tag = null;
        FillEgressCombo(_last.Adapters);
        UpdateStatusUi();
    }

    /// <summary>A link on Connection to one of its panel's groups (Advanced, Page settings): the panel opens at that group.</summary>
    void NetSettingsGroup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string group) OpenSettingsAt(group);
    }
}
