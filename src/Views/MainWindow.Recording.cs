using System.Windows;
using SRT.Core;

namespace SRT;

// Recording build: Hide logins is always on and the screen filter (Core/Recording.cs) knows what is personal
public partial class MainWindow
{
    /// <summary>Hide logins from Accounts, or the recording build (always on there, the switch is locked).</summary>
    bool HideLogins => Rec.On || _s?.StreamerMode == true || (_s?.AutoStreamer == true && _streamAppOpen);

    bool _streamAppOpen;

    /// <summary>Every tick: OBS or Streamlabs opened or closed changes Hide usernames (Settings > Privacy).</summary>
    void WatchStreaming()
    {
        var open = _s.AutoStreamer && Streaming.AppOpenNow();
        if (open == _streamAppOpen) return;
        _streamAppOpen = open;
        ApplyHideLogins();
        if (!_s.StreamerMode) Log.Info(StreamingLogLine(open, _s.AutoStreamer));
    }

    /// <summary>The Log line when Hide usernames while OBS or Streamlabs is open changes what shows. Off by the switch, OBS is still open.</summary>
    public static string StreamingLogLine(bool open, bool autoOn) =>
        open ? "A streaming program is open: usernames, your home IP and the API key are hidden."
        : autoOn ? "The streaming program closed: usernames show again."
        : "Hide usernames while OBS or Streamlabs is open: off. Usernames show again.";

    void ApplyHideLogins()
    {
        // The hidden accounts too: Show hidden puts them back on the list with whatever they were given last
        foreach (var a in _accounts.Concat(_accHiddenItems)) a.Streamer = HideLogins;
        // Profiles' rows and Configs' rows show the account's name, which is the hidden login when the account has no Steam name
        if (_profRows != null) foreach (var r in _profRows) r.RefreshAccount();
        if (PageConfigs?.IsVisible == true) ShowConfigs();
        ShowApiKey(false);
        RemaskLog();
        // 1.1.2: Connection's home IP, its carrier and town follow it at once; turning it on covers an IP the eye had shown
        if (HideLogins && _reveal) { _reveal = false; RevealBtn.Content = ""; }   // the eye, as in the XAML
        if (_s != null && HomeIp != null) ShowIps();
        // The phone's IPs go like the home one: Previous IPs and the Status box's text (a toast hides them as it comes)
        if (History != null) ShowHistory();
        if (HeroSub != null) RemaskHero();
        // Checks' Show all and the Network test's Show all: the local IP and the hotspot's name
        MaskChecks();
        // and the hotspot's name in How the PC connects to the phone, the page's subtitle and the line under it
        RemaskEgress();
        if (PageNetworkTest?.IsVisible == true) DrawNetworkTest();
        // The module pages show an account's name too ("Steam: name", Apply to accounts): drawn again when open
        if (PageAchievements?.IsVisible == true) ShowAchievements(list: false);
        // The Jump List shows on screen too: its recent accounts go while logins are hidden
        UpdateJumpList();
        if (PageIdle?.IsVisible == true) ShowIdle(library: false);
        XhRefreshNames();
    }

    void AutoStreamer_Click(object sender, RoutedEventArgs e)
    {
        if (_uiLock) return;
        _s.AutoStreamer = AutoStreamerBox.IsChecked == true;
        SaveSettings();
        WatchStreaming();
    }

    /// <summary>
    /// Valve's regions and the country list are public: the home country or city stays readable there (see Rec.Public).
    /// The Servers paste box's placeholder is a made-up example IP (see Rec.ExampleHint).
    /// </summary>
    void MarkPublicLists()
    {
        Rec.SetPublic(RegionList, true);
        Rec.SetPublic(TplCountry, true);
        Rec.SetExampleHint(BulkInput, true);
    }

    /// <summary>Everything the window knows that points to you or to other players. Read before each frame in the recording build.</summary>
    IEnumerable<string> PersonalWords()
    {
        // Tags are your own labels ("main", "new"), not who you are: as words they would blur the same words all over the UI.
        foreach (var a in _accounts.Concat(_accHiddenItems)) { yield return a.Login; yield return a.Name; yield return a.Local.PersonaName; if (!CommonNote(a.Note)) yield return a.Note; }
        foreach (var s in _servers) if (s.Players != null) foreach (var p in s.Players) yield return p.Name;
        foreach (var f in _flags) { yield return f.Name; yield return f.Persona; }
        foreach (var i in new[] { _homeInfo, _egressInfo }) if (i != null) { yield return i.Isp; yield return Net.CarrierName(i.Isp); yield return i.City; yield return i.Country; }
        foreach (var h in _history) if (h.Isp != null) foreach (var part in h.Isp.Split(" · ")) yield return part;
        if (_phone != null) { yield return _phone.Model; yield return _phone.Carrier; yield return _phone.WifiSsid; yield return _phone.Serial; }
        if (_last?.Adapters != null) foreach (var ad in _last.Adapters) yield return ad.Ssid;
        if (_s != null) { yield return _s.EgressSsid; yield return _s.SteamApiKey; }
        foreach (var w in ProfileWords()) yield return w;
        yield return Environment.UserName;
        // The user's folder keeps its first name when the account is renamed, and the Log has paths in it (Bug report saved: ...)
        yield return ProfileFolder;
        yield return Environment.MachineName;
    }

    static readonly string ProfileFolder = Report.ProfileFolderName();

    // A note that is one plain label, like a tag: the app's own text uses these words too.
    static readonly HashSet<string> NoteLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "main", "alt", "new", "old", "smurf", "spare", "backup", "test", "banned", "vac", "limited", "private", "prime", "premier",
        "faceit", "competitive", "casual", "wingman", "trade", "trading", "farm", "unused", "friend", "friends",
    };

    bool CommonNote(string note)
    {
        var n = note?.Trim();
        if (string.IsNullOrEmpty(n) || n.Any(char.IsWhiteSpace)) return false;
        return NoteLabels.Contains(n) || StarterWords.Contains(n);
    }
}
