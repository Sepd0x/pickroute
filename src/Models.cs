using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SRT.Core;

namespace SRT;

public sealed partial class Settings
{
    public string Mode { get; set; } = "servers";         // "servers" = list only · "all" = whole PC · "home" = no phone (home connection, no protection)
    /// <summary>No phone: CS2 and the servers use the home connection, nothing is blocked. Accounts, Configs, Profiles and Regions still work.</summary>
    [JsonIgnore] public bool NoPhone => Mode == "home";
    /// <summary>Whole PC through the phone, always or while CS2 is open.</summary>
    [JsonIgnore] public bool WholePc => !NoPhone && (Mode == "all" || GameMode);
    public string EgressAdapterId { get; set; }           // null = automatic USB phone
    public string EgressSsid { get; set; }                // Wi-Fi adapter: only valid when connected to this hotspot
    public bool LockCs2 { get; set; } = true;             // cs2.exe can only go out through the protected connection
    /// <summary>A phone connection was checked at least once. Until then cs2.exe isn't locked, so trying the app without a phone
    /// (and closing it) never leaves CS2 unable to connect at home.</summary>
    public bool PhoneSeen { get; set; }
    /// <summary>The first-run tour was shown. It opens by itself once, only before a phone is seen; Settings > General opens it again.</summary>
    public bool TourSeen { get; set; }
    /// <summary>The first start's "How Pickroute works" page was shown (once, before the doors; never to someone updating, see MainWindow.SafeDue).</summary>
    public bool SafeSeen { get; set; }
    /// <summary>The version whose What's new was shown (or that was installed new, which has nothing to show). Null in a settings file
    /// from before: that copy was updated, so What's new shows once (Core/WhatsNew.cs).</summary>
    public string WhatsNewSeen { get; set; }
    /// <summary>The first start's door: "regions", "phone", or null (none picked). With no phone yet the app opens on
    /// Regions, unless "phone" was picked (MainWindow.StartOnRegions).</summary>
    public string StartDoor { get; set; }
    /// <summary>App language: null or "auto" follows Windows, else en, pt-BR, es, ru, tr, de or pl (Settings > General, Loc.cs).</summary>
    public string Language { get; set; }
    /// <summary>The sidebar's Pinned pages by id, in order; null = PageRegistry.DefaultPinned. An id whose page is gone stays (it comes back pinned).</summary>
    public List<string> PinnedPages { get; set; }
    /// <summary>The sidebar: Automatic (the list from 1336 px wide, else tiles), Expanded (always the list) or Compact (always tiles). Settings > Pages.</summary>
    public SideMode SideMode { get; set; }
    /// <summary>The groups folded in the sidebar's list ("Steam"...), so it opens as it was left.</summary>
    public List<string> NavFolded { get; set; }
    /// <summary>The groups opened in the sidebar's tiles ("Steam"...), so they open as they were left.</summary>
    public List<string> NavTilesOpen { get; set; }
    /// <summary>Regions said once what the phone adds (most new users use Regions and never plug in a phone).</summary>
    public bool RegionsPitchSeen { get; set; }
    /// <summary>The phone was last seen as an iPhone (beta.12): a hotspot over Wi-Fi alone can't tell, so this decides there.</summary>
    public bool PhoneIsIphone { get; set; }
    /// <summary>The way picked on Phone setup's first screen: "auto" (ADB), "usb" or "hotspot"; null = not picked (PhoneSetup.PathFor).</summary>
    public string PhoneSetupPath { get; set; }
    /// <summary>How many times automatic control was offered after the phone worked by hand (at most PhoneSetup.AdbOffersMax).</summary>
    public int AdbOffers { get; set; }
    /// <summary>No thanks was pressed on that offer: it never comes back (Connection > Phone keeps its Install button).</summary>
    public bool AdbNoThanks { get; set; }
    // CS2 open = whole PC through the phone connection. Off for new installs since beta.10: only CS2 (and Steam) use the phone,
    // so OBS, Discord and downloads stay at home, as the site says. Saved settings keep their value.
    public bool GameMode { get; set; }
    public bool SteamOnEgress { get; set; } = true;       // Steam talks to Valve through the same connection as CS2
    public string Cs2Path { get; set; }
    public bool KeepPcOffPhone { get; set; } = true;
    public string ChangeMethod { get; set; } = "data";    // "data" | "airplane"
    public int OffSeconds { get; set; } = 4;
    public int MaxAttempts { get; set; } = 3;

    /// <summary>
    /// Change IP's numbers in the ranges Page settings takes (1 to 60 s off, 1 to 10 attempts), for a file edited by hand or a
    /// backup: -5 showed "phone data off for -5 s", and 2 000 000 000 attempts ran past the end of an int. The same object.
    /// </summary>
    public Settings ChangeIpInRange()
    {
        OffSeconds = Math.Clamp(OffSeconds, 1, 60);
        MaxAttempts = Math.Clamp(MaxAttempts, 1, 10);
        return this;
    }

    /// <summary>The most pinned pages a settings file keeps (the app has 15 pages; the rest is room for modules).</summary>
    public const int MaxPinned = 64;

    /// <summary>
    /// Pinned pages as read from a file edited by hand or a backup: only the app's own pages and ids that can be a module's
    /// ("maker.page": a module turned off keeps its place, as <see cref="SRT.Core.PageRegistry.Remove"/> says), each once, at most
    /// <see cref="MaxPinned"/>. 3 000 made-up names stayed in the list and were written back at every save. No list stays no list
    /// (the default pages). The same object.
    /// </summary>
    public Settings PinnedKnown()
    {
        if (PinnedPages == null) return this;
        PinnedPages = PinnedPages.Where(id => !string.IsNullOrWhiteSpace(id) && id.Length <= 100
                && (SRT.Core.PageRegistry.Find(id) != null || id.Contains('.') && !id.StartsWith('.') && !id.EndsWith('.') && !id.Any(char.IsWhiteSpace)))
            .Distinct(StringComparer.Ordinal).Take(MaxPinned).ToList();
        return this;
    }

    public bool RequireNew16 { get; set; }               // Change IP keeps trying until the /16 differs from the IP before
    public bool RequireGoodLink { get; set; }            // Change IP keeps trying while the new connection's jitter is too high
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Settings > Updates: a new version installs by itself or waits for your click (Core/UpdateChoice.cs). Not asked yet in a
    /// settings file from before: it waits for the click.</summary>
    public SRT.Core.UpdateInstall UpdateInstall { get; set; }
    /// <summary>
    /// The line on Idle and Achievements ("You use these at your own risk") was closed with Got it: one flag for both pages. Which
    /// of them show is Settings.PartSteamGames.
    /// </summary>
    public bool SteamGamesNoticeSeen { get; set; }
    /// <summary>Connection > Checks shows every row, not only the ones that need you (beta.11).</summary>
    public bool ChecksShowAll { get; set; }
    /// <summary>
    /// The usage stats notice was accepted (App.StatsGate, before the app opens). False until then: nothing is sent and
    /// no ID is made. Settings from beta.7 and the beta.8 tests (UsageStats) don't have it, so they see the notice once.
    /// </summary>
    public bool StatsAccepted { get; set; }
    /// <summary>
    /// Which usage stats notice was accepted (Telemetry.NoticeVersion). An accept from before beta.9 has 0 here: that notice said the
    /// ID was new every day, so it shows once more, saying what changed.
    /// </summary>
    public int StatsNotice { get; set; }
    /// <summary>
    /// 1.0.0: Settings > Send usage stats is off (or Don't send, Turn off before 1.1.0, was picked in the first notice). Off: nothing is counted or sent and the
    /// install ID is kept. False (also in an older settings file, so everyone who accepted in the beta stays on) means on.
    /// </summary>
    public bool StatsOff { get; set; }
    /// <summary>
    /// Install brought this settings file from an older copy that had answered the notice: it is asked again, but the start isn't a
    /// first start (no new install counted, What's new still shown). Set by SettingsBackup.TameFile.
    /// </summary>
    public bool StatsAskAgain { get; set; }
    public DateTime? LastUpdateCheck { get; set; }
    /// <summary>
    /// 1.2.4: the last check that wasn't an early one at start asking GitHub (MainWindow.CheckDue): the daily check is due 24 h after it,
    /// so that early check doesn't push the counted one (and the project config with it) by up to 12 h. Null in a settings file from
    /// before: LastUpdateCheck counts.
    /// </summary>
    public DateTime? LastDailyCheck { get; set; }
    /// <summary>
    /// Settings > Updates > Count my daily update check. On, the automatic check asks the project's server, which
    /// counts the requests per day and channel (no ID, no IP kept); off, it asks GitHub. Null in a settings file from before 1.1.0:
    /// decided once at the start (<see cref="CountDefault"/>), so nobody who said Don't send gets it turned on.
    /// </summary>
    public bool? CountUpdateCheck { get; set; }
    /// <summary>
    /// 1.2.3: this install's first start is still to be counted (Updater.SignalFirst, MainWindow.FirstOpenSignal). Set once at a new
    /// install's first start with the count on, cleared when the server took it. False in a settings file from before: an update never counts as new.
    /// </summary>
    public bool FirstOpenPending { get; set; }
    /// <summary>The last check that asked GitHub itself (by hand, or the weekly one): the Worker is asked only within a week of it (Updater.ViaWorker).</summary>
    public DateTime? LastGithubCheck { get; set; }

    /// <summary>
    /// The count's first value: on for a new install (the stats notice of this first start says so, whatever the answer) and for an
    /// install whose usage stats are on; off for an install from before 1.1.0 that said Don't send (or turned the stats off).
    /// </summary>
    public static bool CountDefault(bool firstStart, bool statsOn) => firstStart || statsOn;
    /// <summary>The window asked once whether the older install folder, kept only for its SRT_Dados, goes to the Recycle Bin (Relocate.AskOldData).
    /// Yes or no, it never asks again.</summary>
    public bool OldFolderAsked { get; set; }
    public string UpdateLatest { get; set; }              // highest version seen on GitHub at the last check
    /// <summary>That version is a test version (a pre-release on GitHub).</summary>
    public bool UpdateLatestTest { get; set; }
    /// <summary>The version whose notice was shown in the window, and the one a Windows notification said (UpdateNotice): each once per version.</summary>
    public string UpdateTold { get; set; }
    public string UpdateToldByWindows { get; set; }
    /// <summary>The version the app installed by itself, until its notice has been on screen: closed before that, the next start says it.</summary>
    public string UpdatedToSay { get; set; }
    /// <summary>Settings > Updates > Get test versions: the update also offers the pre-releases, the test channel. Off (also in an older
    /// settings file): only the stable versions, the one GitHub marks Latest.</summary>
    public bool TestVersions { get; set; }
    /// <summary>The Steam Web API key, in memory only. settings.json keeps it encrypted for this Windows user (SteamApiKeySealed).</summary>
    [JsonIgnore]
    public string SteamApiKey
    {
        get => _apiKey;
        set { _apiKey = value; if (value != null) { ApiKeyLost = false; _unreadable = null; } }   // a key pasted here replaces a lost one
    }
    string _apiKey, _unreadable, _sealed, _sealedFor;

    /// <summary>
    /// The key encrypted with DPAPI (Secret.Seal). From another Windows user or PC it can't be read: the key is then empty,
    /// <see cref="ApiKeyLost"/> says so, and the encrypted text is kept as it is (it still works for its own user) until a key is pasted.
    /// </summary>
    public string SteamApiKeySealed
    {
        get
        {
            if (_apiKey == null) return _unreadable;
            if (_sealed != null && _sealedFor == _apiKey) return _sealed;
            try { _sealed = Secret.Seal(_apiKey, "SteamApiKey"); _sealedFor = _apiKey; }
            catch (Exception ex) { Log.Warn("Couldn't encrypt the Steam Web API key (" + ex.Message + "); the one saved before stays."); }
            return _sealed;
        }
        set
        {
            if (ApiKeyMigrated || string.IsNullOrEmpty(value)) return;   // the plain key of an older version wins: it's the one that reads
            var key = Secret.Open(value, "SteamApiKey");
            if (key != null) { SteamApiKey = key; _sealed = value; _sealedFor = key; }
            else { _apiKey = null; _unreadable = value; ApiKeyLost = true; }
        }
    }
    /// <summary>beta.7 and before kept the key in plain text under "SteamApiKey": read once (the next save encrypts it), never written.</summary>
    [JsonPropertyName("SteamApiKey")]
    public string SteamApiKeyPlain
    {
        get => null;
        set { if (!string.IsNullOrWhiteSpace(value) && _apiKey == null) { SteamApiKey = value.Trim(); ApiKeyMigrated = true; } }
    }
    /// <summary>No key at all, not even one that can't be read here: bug reports and diagnostics leave it out this way.</summary>
    public void ForgetApiKey() { _apiKey = _unreadable = _sealed = _sealedFor = null; ApiKeyLost = false; }
    [JsonIgnore] public bool ApiKeyLost { get; private set; }
    [JsonIgnore] public bool ApiKeyMigrated { get; private set; }
    public bool LaunchCs2 { get; set; }
    public bool SteamSilent { get; set; }
    public bool SteamOffline { get; set; }
    public bool StreamerMode { get; set; }
    /// <summary>Hide usernames also turns on by itself while OBS or Streamlabs is open.</summary>
    public bool AutoStreamer { get; set; } = true;
    public bool AutoQuery { get; set; } = true;
    public bool CleanupOnExit { get; set; }
    /// <summary>Protection turns on by itself when the app starts (also with Windows). Off by default: you turn it on (Guard.OnAtStart).</summary>
    public bool ProtectOnStart { get; set; }
    /// <summary>
    /// With protection off, Servers, Join and Log in with CS2 work on the home connection and nothing is blocked (Settings > Protection,
    /// with a warning when you turn it on). Off by default: then those wait for protection, as before.
    /// </summary>
    public bool UseWithProtectionOff { get; set; }
    /// <summary>The window's X hides it in the notification area; the app keeps running (Quit is in the icon's menu).</summary>
    public bool CloseToTray { get; set; }
    /// <summary>
    /// Where the window was the last time it closed: its normal size and place, in Windows' own pixels, and whether it was maximized.
    /// It opens there again while that still fits on a screen; else in the middle of the main screen (MainWindow.Place.cs). Null
    /// until the window first moves.
    /// </summary>
    public WindowPlace LastWindow { get; set; }
    /// <summary>The "still running in the notification area" notice was shown once.</summary>
    public bool TrayHinted { get; set; }
    /// <summary>Mobile data counted through the phone's adapter this month ("2026-11"), and the monthly plan (GB, 0 = off).</summary>
    public string DataMonth { get; set; }
    public long DataMonthBytes { get; set; }
    public double DataWarnGb { get; set; }
    /// <summary>The month the plan's used-up warning was shown.</summary>
    public string DataWarnedMonth { get; set; }
    /// <summary>The month the 80 % warning was shown (or passed over by the used-up one).</summary>
    public string DataNearMonth { get; set; }
    /// <summary>The day of the month the mobile data plan renews (1 = the calendar month): the plan's month runs from it.</summary>
    public int DataResetDay { get; set; } = 1;
    /// <summary>The close question (keep protection or turn it off) was answered once: the answer is CleanupOnExit, changed in Settings.</summary>
    public bool CloseAsked { get; set; }
    public int DefaultPort { get; set; } = 27015;
    public bool LegacyCleaned { get; set; }
    /// <summary>
    /// No Firewall rule named before (AppIds.LegacyRulePrefixes) was left after a sync (Guard: until then it looks
    /// each sync). Saved under a new name with Pickroute, so a PC that had only the v9 names renamed looks once more.
    /// </summary>
    [JsonPropertyName("RulesRenamedPickroute")]
    public bool RulesRenamed { get; set; }
    public string LastHomeIp { get; set; }
    /// <summary>
    /// LastHomeIp was measured through a home connection (1.0.0). One saved before may be the phone's own IP (with the PC's Wi-Fi
    /// off), so only this one is compared with the phone's IP when the PC has no home network now.
    /// </summary>
    public bool LastHomeIpFromHome { get; set; }
    /// <summary>
    /// When LastHomeIp was last measured through a home connection (UTC; null = never, or saved before this was kept). A home IP
    /// changes (the router restarts): with no home network on the PC, an old one no longer makes the Status say "Protected"
    /// (MainWindow.HomeIpFresh); it blocks nothing by itself.
    /// </summary>
    public DateTime? LastHomeIpAt { get; set; }
    public string LastServer { get; set; }                // IP:port of the last server you joined through the app
    public DateTime? LastServerAt { get; set; }
    public string AccountSort { get; set; } = "recent";
    /// <summary>Accounts as "cards" or "rows". Null until picked: from 12 accounts the page offers rows.</summary>
    public string AccountsView { get; set; }
    public bool AutoJoinFollowed { get; set; }            // a followed player moves to another server while CS2 is open: offer to join
    /// <summary>-condebug -conclearlog in CS2's launch options of every account, added while Steam is closed (Cs2LaunchOptions).</summary>
    public bool Cs2LaunchOptions { get; set; } = true;
    /// <summary>An account new on this PC while Steam is open: Steam is restarted once so it gets them before CS2 opens (Cs2LaunchOptions.ForNewAccount).</summary>
    public bool Cs2LaunchOptionsNewAccount { get; set; } = true;
    public string HotkeySwitch { get; set; } = DefaultHotkeySwitch;   // global hotkey for Switch (never Ctrl+Alt: that is AltGr)
    public string HotkeyRejoin { get; set; } = DefaultHotkeyRejoin;   // global hotkey for Change IP & rejoin
    public const string DefaultHotkeySwitch = "Ctrl+Shift+F9", DefaultHotkeyRejoin = "Ctrl+Shift+F10";
    public bool SwitchIp { get; set; } = true;            // Switch: change the IP first
    public bool SwitchAccount { get; set; } = true;       // Switch: log in to the next account
    public bool SwitchRejoin { get; set; } = true;        // Switch: join the last server again
    public bool SwitchOpenWith { get; set; } = true;      // Switch: open the "Open with CS2" programs with CS2
    public bool CommandSounds { get; set; } = true;       // a short sound when a command starts and ends (heard in game)
    public bool AutoModeByQuality { get; set; } = true;   // weak phone connection: Whole PC drops to Game only until it's fine again
    public string WholePcBeforeWeak { get; set; }         // "all" | "game": the Whole PC mode to go back to (null = none dropped)
    public List<OpenWithItem> OpenWithCs2 { get; set; } = new();
    public List<IpHistoryEntry> IpHistory { get; set; } = new();
}

/// <summary>A program you picked to open when the app opens CS2 (Discord, Spotify, a stats tracker…).</summary>
public sealed class OpenWithItem : Observable
{
    bool _on = true;
    public string Path { get; set; }
    public bool Enabled { get => _on; set => Set(ref _on, value); }
    /// <summary>Opened with "Run as administrator": Windows asks (UAC), the app's own admin rights are never passed on.</summary>
    public bool AsAdmin { get; set; }
    [JsonIgnore] public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

public sealed class IpHistoryEntry
{
    /// <summary>Previous IPs keeps this many, the newest.</summary>
    public const int Max = 30;

    /// <summary>The newest <see cref="Max"/>, newest first: a settings.json from another version or written by hand kept every one it had
    /// (and wrote them all back at each save of the settings) until the next new IP.</summary>
    public static List<IpHistoryEntry> Recent(IEnumerable<IpHistoryEntry> history) =>
        (history ?? []).Where(h => h != null).OrderByDescending(h => h.Time).Take(Max).ToList();

    public DateTime Time { get; set; }
    public string Ip { get; set; }
    public string Isp { get; set; }
    public string Reason { get; set; }
    [JsonIgnore] public string TimeText => Time.ToString(Time.Date == AppClock.Today ? "HH:mm" : "d MMM", System.Globalization.CultureInfo.InvariantCulture);
    [JsonIgnore] public string ReasonText => Reason switch { "trocado" => Loc.T("changed"), "detetado" => Loc.T("detected"), _ => Reason };   // not only at startup (also when the phone comes back)
    /// <summary>"ISP · City · Country" without the country, so the city still fits at the smallest window (the tooltip has it all).</summary>
    [JsonIgnore] public string IspShort => Isp?.Split(" · ") is { Length: >= 3 } p ? string.Join(" · ", p[..^1]) : Isp;

    /// <summary>
    /// The row as Previous IPs shows it. With Hide usernames on (and the eye not pressed) a copy: the IP as •••.•••.•••.•••, as the home IP
    /// then, and only the carrier (its town and country say where you are). Off, the entry itself. Never saved.
    /// </summary>
    public IpHistoryEntry Shown(bool hide) => !hide ? this
        : new IpHistoryEntry { Time = Time, Ip = Ip == null ? null : Fmt.MaskIp(Ip, all: true), Isp = Isp?.Split(" · ")[0], Reason = Reason };
}

public sealed class CheckItem : Observable
{
    bool? _ok; bool _waiting; string _detail, _help;
    public string Title { get; init; }
    /// <summary>Settable: a row whose explanation depends on the protection state (VPN app) changes it with the state.</summary>
    public string Help { get => _help; set => Set(ref _help, value); }
    public bool? Ok { get => _ok; set { if (Set(ref _ok, value)) { Raise(nameof(Glyph)); Raise(nameof(Brush)); Raise(nameof(DetailBrush)); } } }
    /// <summary>What the row shows: <see cref="Masked"/> with Hide usernames on, else the text as it was set.</summary>
    public string Detail { get => _masked ?? _detail; set => Set(ref _detail, value); }
    /// <summary>The text as it was set, whole: the Network test reads it (and masks it the same way when it draws), and so does the bug report.</summary>
    public string FullDetail => _detail;
    string _masked;
    /// <summary>With Hide usernames on, the detail with its IP and network name as ••• (<see cref="ChecksView.Hidden"/>); null shows it as it is.</summary>
    public string Masked { get => _masked; set { if (Set(ref _masked, value)) Raise(nameof(Detail)); } }
    /// <summary>Not OK yet, but safe: blocked while waiting for the phone (amber, not red).</summary>
    public bool Waiting { get => _waiting; set { if (Set(ref _waiting, value)) { Raise(nameof(Brush)); Raise(nameof(DetailBrush)); } } }
    public string Glyph => Ok switch { true => "", false => "", _ => "" };
    public Brush Brush => Waiting ? Ui.Warn : Ok switch { true => Ui.Good, false => Ui.Bad, _ => Ui.Faint };
    /// <summary>The detail text is coloured only for a warning or an error; OK and waiting rows stay quiet.</summary>
    public Brush DetailBrush => Waiting ? Ui.Warn : Ok == false ? Ui.Bad : Ui.Muted;
    /// <summary>Amber for something you chose (regions you turned off): worth seeing in Show all, but nothing to fix.</summary>
    public bool Chosen { get; init; }
    /// <summary>Red or amber: the row asks something of you (beta.11, the Checks only show these unless Show all is on).</summary>
    public bool Attention => Ok == false || (Waiting && !Chosen);
    bool _shown = true;
    public bool Shown { get => _shown; set => Set(ref _shown, value); }

    string _actionText;
    /// <summary>A button under the detail that fixes it ("Close and reopen CS2", already translated). Null: no button.</summary>
    public string ActionText { get => _actionText; set { if (Set(ref _actionText, value)) Raise(nameof(HasAction)); } }
    public Func<Task> Action { get; set; }
    public bool HasAction => ActionText != null;
}

/// <summary>
/// The Checks panel folded (11 rows were "green noise" and amber read as "my internet is broken"): only
/// the rows that need you, a one-line summary, and Show all (remembered) for everyone who wants every row.
/// </summary>
public static class ChecksView
{
    public static bool Shows(bool attention, bool showAll) => showAll || attention;

    /// <summary>
    /// The one line over the rows. While an IP change runs (<paramref name="changing"/>) the drop is on purpose: the line says so
    /// instead of "All good" or "2 checks need you" over a phone that is reconnecting; a red row still counts.
    /// </summary>
    public static string Summary(int total, int ok, int attention, bool protOn = true, bool changing = false, int red = 0) =>
        changing && red == 0 ? Loc.T("IP change in progress: the checks update when it's done.")
        : attention == 1 ? Loc.T("1 check needs you.") : attention > 1 ? Loc.F("{0} checks need you.", attention)
        : !protOn ? Loc.T("Protection is off, so there is little to check yet.")
        : ok == total ? Loc.F("All {0} checks OK.", total) : Loc.T("All good: nothing needs you.");

    public static string Toggle(bool showAll) => showAll ? Loc.T("Show less") : Loc.T("Show all");
    /// <summary>The toggle's tooltip, which changes with its name.</summary>
    public static string ToggleTip(bool showAll) => showAll ? Loc.T("Only the checks that need you") : Loc.T("Every check, also the ones that are fine");

    /// <summary>
    /// The VPN that carries the PC's traffic now (the adapter Windows picks for the internet, <paramref name="pcDefaultIndex"/>), or
    /// null. A VPN adapter that is only up (Tailscale or ZeroTier without an exit node, a VPN app idle in the tray) changes nothing.
    /// </summary>
    public static string VpnOn(IEnumerable<Adapter> adapters, int pcDefaultIndex) =>
        adapters?.FirstOrDefault(a => a is { IsVpn: true, IsPhone: false, Up: true } && a.Index == pcDefaultIndex) is { } v ? (v.Description is { Length: > 0 } d ? d : v.Name) : null;

    /// <summary>
    /// The row says why ("Turn it off before you play" with no reason made people stop). Nothing
    /// stronger until it is tested with a VPN's kill switch: the app's routes and rules still send your servers and CS2 through the phone.
    /// </summary>
    public static string VpnDetail(string name) => Loc.F("On ({0}). Not tested with the app yet: if CS2 or your servers don't connect, turn it off while you play.", name);

    public static string VpnHelp => Loc.T("A VPN carries your PC's traffic. Your servers and CS2 still go through the phone (its IP is what they see), but the app wasn't tested with every VPN app and its kill switch.");

    /// <summary>Protection off or No phone: nothing goes through the phone, so servers and CS2 see the VPN's IP.</summary>
    public static string VpnHelpOff => Loc.T("A VPN carries your PC's traffic. Protection isn't on, so servers and CS2 see the VPN's IP, not the phone's. The app wasn't tested with every VPN app and its kill switch.");

    public static string VpnHelpFor(bool unprotected) => unprotected ? VpnHelpOff : VpnHelp;

    /// <summary>
    /// A row's text as Connection's Checks and the Network test's lines show it. With Hide usernames on, every IP is •••.•••.•••.•••
    /// (as the home IP then) and each network name in <paramref name="networks"/> (the hotspot's SSID) is •••. Off, the text as it is.
    /// </summary>
    public static string Hidden(string text, bool hide, IEnumerable<string> networks = null)
    {
        if (!hide || string.IsNullOrEmpty(text)) return text;
        text = Fmt.MaskIps(text);
        // the longest first: "Casa 5G" goes whole before "Casa" could leave "••• 5G"
        foreach (var n in (networks ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length))
            text = System.Text.RegularExpressions.Regex.Replace(text, @"(?<!\w)" + System.Text.RegularExpressions.Regex.Escape(n) + @"(?!\w)", Rec.Mask,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return text;
    }
}

// ------------------------------------------------------------ Servers

public sealed class ServerItem : Observable
{
    public string Ip { get; set; }
    public int Port { get; set; }
    public string Label { get; set; }
    string _network;
    /// <summary>Community name you set by hand: servers with the same one share bans (null = from the name tag).</summary>
    public string Network { get => _network; set { if (Set(ref _network, value)) Raise(nameof(Tip)); } }
    bool _fav;
    public bool Favorite { get => _fav; set { if (Set(ref _fav, value)) Raise(nameof(StarGlyph)); } }

    string _name, _map, _players, _ping, _route = "—";
    int _pingMs = -1, _playerCount, _max;
    bool? _protected;
    bool _isLast, _expanded;
    DateTime? _lastAt;
    List<PlayerRow> _playerList;

    /// <summary>The last server you joined through the app (gets a different color in the list).</summary>
    [JsonIgnore] public bool IsLast { get => _isLast; set { if (Set(ref _isLast, value)) Raise(nameof(LastText)); } }
    [JsonIgnore] public DateTime? LastAt { get => _lastAt; set { if (Set(ref _lastAt, value)) Raise(nameof(LastText)); } }
    [JsonIgnore] public string LastText => !IsLast ? null : LastAt == null ? Loc.T("Last server you joined") : Loc.F("You played here {0}", Fmt.Ago(LastAt));

    [JsonIgnore] public string Key => $"{Ip}:{Port}";
    [JsonIgnore] public string StarGlyph => Favorite ? "" : "";
    /// <summary>The server's name for the toasts and questions: your label, its name, else its IP:port ("Server not
    /// responding" also went into texts about servers that were never asked).</summary>
    [JsonIgnore] public string Title => !string.IsNullOrWhiteSpace(Label) ? Label : !string.IsNullOrWhiteSpace(ServerName) ? ServerName : Key;
    /// <summary>The list's first line (the IP:port is on the second): without a name, whether it was asked and didn't answer.</summary>
    [JsonIgnore] public string RowTitle => !string.IsNullOrWhiteSpace(Label) ? Label : !string.IsNullOrWhiteSpace(ServerName) ? ServerName
        : Answered == false ? Loc.T("Not responding") : Loc.T("No name yet");
    bool? _answered;
    /// <summary>The last time it was asked: true it answered, false it didn't, null not asked (yet, or since the connection changed).</summary>
    [JsonIgnore] public bool? Answered { get => _answered; set { if (Set(ref _answered, value)) Raise(nameof(RowTitle)); } }
    [JsonIgnore] public string ServerName { get => _name; set { if (Set(ref _name, value)) { Raise(nameof(Title)); Raise(nameof(RowTitle)); } } }
    [JsonIgnore] public string Map { get => _map; set => Set(ref _map, value); }
    [JsonIgnore] public string PlayersText { get => _players; set { if (Set(ref _players, value)) Raise(nameof(PlayersName)); } }
    /// <summary>The player count's button for a screen reader: "Players 14/16" (not only "14/16"), and whether its list is open.</summary>
    [JsonIgnore] public string PlayersName => Loc.F("Players {0}", PlayersText);
    [JsonIgnore] public string PlayersStatus => Loc.T(Expanded ? "open" : "closed");
    [JsonIgnore] public int PlayerCount { get => _playerCount; set { if (Set(ref _playerCount, value)) { Raise(nameof(Fill)); Raise(nameof(PlayersTip)); } } }
    [JsonIgnore] public int MaxPlayers { get => _max; set { if (Set(ref _max, value)) { Raise(nameof(Fill)); Raise(nameof(HasPlayers)); Raise(nameof(PlayersTip)); } } }
    int _bots;
    /// <summary>Bots among <see cref="PlayerCount"/>: the server drops one to make room for a player, so they don't make it full.</summary>
    [JsonIgnore] public int Bots { get => _bots; set { if (Set(ref _bots, value)) Raise(nameof(PlayersTip)); } }
    [JsonIgnore] public bool HasPlayers => MaxPlayers > 0;
    [JsonIgnore] public double Fill => MaxPlayers > 0 ? Math.Min(1, (double)PlayerCount / MaxPlayers) * 60 : 0;
    [JsonIgnore] public string PingText { get => _ping; set => Set(ref _ping, value); }
    [JsonIgnore] public int PingMs { get => _pingMs; set { if (Set(ref _pingMs, value)) Raise(nameof(PingBrush)); } }
    [JsonIgnore] public Brush PingBrush => PingMs < 0 ? Ui.Faint : PingMs < 60 ? Ui.Good : PingMs < 120 ? Ui.Warn : Ui.Bad;
    [JsonIgnore] public string RouteText { get => _route; set => Set(ref _route, value); }
    [JsonIgnore] public bool? Protected { get => _protected; set { if (Set(ref _protected, value)) { Raise(nameof(RouteBrush)); Raise(nameof(RouteBg)); Raise(nameof(RouteTextBrush)); } } }
    [JsonIgnore] public Brush RouteBrush => Protected switch { true => Ui.Good, false => Ui.Bad, _ => Ui.Warn };
    [JsonIgnore] public Brush RouteBg => Protected switch { true => Ui.GoodSoft, false => Ui.BadSoft, _ => Ui.WarnSoft };
    [JsonIgnore] public Brush RouteTextBrush => Protected switch { true => Ui.Faint, false => Ui.Bad, _ => Ui.Warn };    /// <summary>Who is on the server now (A2S). Null when the server didn't answer.</summary>
    [JsonIgnore] public List<PlayerRow> Players
    {
        get => _playerList;
        set { if (Set(ref _playerList, value)) { if (value is not { Count: > 0 }) Expanded = false; RaiseFlags(); Raise(nameof(HasPlayerList)); } }
    }
    [JsonIgnore] public bool HasPlayerList => Players is { Count: > 0 };
    [JsonIgnore] public DateTime PlayersAt { get; set; }
    /// <summary>When it last answered (A2S): the server automations reuse an answer under 30 s old instead of asking again.</summary>
    [JsonIgnore] public DateTime AnsweredAt { get; set; }
    bool _hidden;
    /// <summary>The server gives the player count but not the list (a server setting).</summary>
    [JsonIgnore] public bool PlayersHidden { get => _hidden; set { if (Set(ref _hidden, value)) Raise(nameof(PlayersTip)); } }
    [JsonIgnore] public string PlayersTip => PlayersTipText(PlayersHidden, AboveMax.Is(PlayerCount - Bots, MaxPlayers));

    /// <summary>The players count's tooltip; "11/10" (more than the max, reserved slots) says why first. The count stays as it is.</summary>
    public static string PlayersTipText(bool hidden, bool aboveMax)
    {
        var tip = hidden
            ? Loc.T("This server hides its player list (it only gives the count). Flags by name can't match here; a flag with a Steam profile still can.")
            : Loc.T("Show who is on the server");
        return aboveMax ? AboveMax.Text + "\n" + tip : tip;
    }
    string _bannedText;
    /// <summary>"Banned: orbit": your accounts this server banned.</summary>
    [JsonIgnore] public string BannedText { get => _bannedText; set { if (Set(ref _bannedText, value)) Raise(nameof(HasBans)); } }
    [JsonIgnore] public bool HasBans => BannedText != null;
    [JsonIgnore] public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value)) { Raise(nameof(ChevronGlyph)); Raise(nameof(PlayersStatus)); } } }
    [JsonIgnore] public string ChevronGlyph => Expanded ? "" : "";
    [JsonIgnore] public PlayerRow FirstFlagged => Players?.FirstOrDefault(p => p.Flag != null);
    [JsonIgnore] public bool HasFlagged => FirstFlagged != null;
    [JsonIgnore] public string FlaggedText
    {
        get
        {
            var f = Players?.Where(p => p.Flag != null).ToList();
            if (f is not { Count: > 0 }) return null;
            return $"{f[0].Flag.Label}: {f[0].Name}" + (f.Count > 1 ? $" +{f.Count - 1}" : "");
        }
    }
    [JsonIgnore] public Brush FlaggedBrush => FirstFlagged?.FlagBrush;
    public void RaiseFlags() { Raise(nameof(FirstFlagged)); Raise(nameof(HasFlagged)); Raise(nameof(FlaggedText)); Raise(nameof(FlaggedBrush)); Raise(nameof(Tip)); }

    [JsonIgnore] public string Tip
    {
        get
        {
            var head = $"{Key}" + (Network != null ? " · " + Loc.F("community {0}", Network) : "") + "\n" + Loc.T("Double-click to join through Steam.");
            if (Players is not { Count: > 0 }) return head;
            return head + "\n" + Loc.T("Click the player count to see who is on.") + "\n\n" + Loc.T("Players now:") + "\n" + string.Join("\n", Players.Take(24).Select(p => p.Name)) + (Players.Count > 24 ? "\n…" : "");
        }
    }
}

/// <summary>A player you flagged. Servers only share names, so without a SteamID the flag matches anyone with that name.</summary>
public sealed class PlayerFlag : Observable
{
    string _label = "Staff", _color = StaffColor, _persona, _note;
    bool _follow, _picked;
    FlagPlace _lastSeen;
    public const string StaffColor = "#F05A4F";
    public static readonly string[] Colors = { StaffColor, "#E3BF4B", "#7CC95A", "#5BA8F0", "#B98AF0", "#9B9B9B" };

    /// <summary>The most flags the app keeps (as many as a backup restores): past it, a new flag is refused with <see cref="FullText"/>.</summary>
    public const int Max = 50_000;
    public static bool Full(int count) => count >= Max;
    public static string FullText() => Loc.F("You have {0} player flags, the most the app keeps. Remove some in Servers > Page settings > Player flags to add more.", Max.ToString("N0", Loc.Culture));

    // Name, Label and Persona come from servers, Steam profiles, files and typing: kept without the characters that turn text around
    // or hide it (PlayerMatch.CleanName), on the way in, so the Log and every toast and row show them as they look
    string _name;
    public string Name { get => _name; set => _name = PlayerMatch.CleanName(value); }   // the name seen on the server, or the profile name when added by link
    public string SteamId { get; set; }
    // Up to 200 characters, as a backup restores (SettingsBackup.Inspect): a longer label made the restore refuse every flag
    public string Label { get => _label; set { if (Set(ref _label, PlainText.Cut(PlayerMatch.CleanName(value), 200))) { Raise(nameof(Title)); Raise(nameof(Info)); } } }
    public string Color { get => _color; set { if (Set(ref _color, value)) { Raise(nameof(Brush)); Raise(nameof(SoftBrush)); } } }
    public bool Follow { get => _follow; set => Set(ref _follow, value); }
    public string Persona { get => _persona; set { if (Set(ref _persona, PlayerMatch.CleanName(value))) { Raise(nameof(Title)); Raise(nameof(Detail)); Raise(nameof(Info)); RaiseNames(); } } }   // current Steam name (from the profile)
    void RaiseNames() { foreach (var n in new[] { nameof(FollowName), nameof(EditName), nameof(RemoveName), nameof(SelectName), nameof(ColorName) }) Raise(n); }
    public DateTime Added { get; set; }
    /// <summary>Your own words about the player (up to <see cref="MaxNote"/> characters). Null in files from before 1.2.0.</summary>
    public string Note { get => _note; set { if (Set(ref _note, value)) { Raise(nameof(HasNote)); Raise(nameof(NoteLine)); Raise(nameof(Info)); } } }
    /// <summary>The note on one line, for the row under the name (the tooltip has it whole).</summary>
    [JsonIgnore] public string NoteLine => HasNote ? string.Join(" ", Note.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : null;
    /// <summary>The server it was flagged on (right-click a player), or null (added by profile link, or a file from before 1.2.0).</summary>
    public FlagPlace AddedOn { get; set; }
    /// <summary>The last server in your list it was seen on and when (by name, or by the profile). Only on this PC.</summary>
    public FlagPlace LastSeen { get => _lastSeen; set { if (Set(ref _lastSeen, value)) { Raise(nameof(Detail)); Raise(nameof(Info)); } } }
    public const int MaxNote = 500;
    /// <summary>Ticked in Player flags while Select is on: Change label and Remove act on these.</summary>
    [JsonIgnore] public bool Picked { get => _picked; set => Set(ref _picked, value); }
    [JsonIgnore] public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    [JsonIgnore] public bool HasSteamId => SteamId != null;
    [JsonIgnore] public string ProfileServer { get; set; }  // IP:port from the profile, when its game details are public
    [JsonIgnore] public string SeenOn { get; set; }         // the server in the list it was last seen on
    [JsonIgnore] public DateTime SeenAt { get; set; }

    [JsonIgnore] public string Shown => Persona ?? Name;
    [JsonIgnore] public string Title => $"{Shown} · {Label}";
    // The row's controls in Player flags, for a screen reader: whose they are ("Follow kestrel"), not the same word on every row
    [JsonIgnore] public string FollowName => Loc.F("Follow {0}", Shown);
    [JsonIgnore] public string EditName => Loc.F("Edit {0}", Shown);
    [JsonIgnore] public string RemoveName => Loc.F("Remove flag: {0}", Shown);
    [JsonIgnore] public string SelectName => Loc.F("Select {0}", Shown);
    [JsonIgnore] public string ColorName => Loc.F("Color of {0}", Shown);
    [JsonIgnore] public string Detail => PlayerFlags.Detail(this, AppClock.Now);
    /// <summary>The row's tooltip: how it is matched, when and where it was flagged and last seen, and the note.</summary>
    [JsonIgnore] public string Info => PlayerFlags.Info(this, AppClock.Now);
    /// <summary>How it is matched: "SteamID …", "SteamID … · was …" or "Matched by name only".</summary>
    [JsonIgnore] public string MatchText => SteamId == null ? Loc.T("Matched by name only") : Persona != null && !PlayerMatch.SameName(Persona, Name) ? Loc.F("SteamID {0} · was {1}", SteamId, Name) : $"SteamID {SteamId}";
    /// <summary>The tooltip and the row read the note, the place and the time again (after an edit that sets no property).</summary>
    public void RaiseInfo() { Raise(nameof(Detail)); Raise(nameof(Info)); Raise(nameof(HasNote)); Raise(nameof(HasSteamId)); }
    [JsonIgnore] public Brush Brush => ToBrush(Color);
    [JsonIgnore] public Brush SoftBrush
    {
        get
        {
            if (Brush is not SolidColorBrush b) return null;
            var soft = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x22, b.Color.R, b.Color.G, b.Color.B));
            soft.Freeze();
            return soft;
        }
    }

    public bool Matches(string playerName) => PlayerMatch.SameName(playerName, Name) || PlayerMatch.SameName(playerName, Persona);

    public static Brush ToBrush(string hex)
    {
        try { var b = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        catch { return Ui.Faint; }
    }
}

/// <summary>One player in a server's list, with the flag that matches it (if any).</summary>
public sealed class PlayerRow : Observable
{
    PlayerFlag _flag;
    readonly string _name;
    /// <summary>The name the server sent, without the characters that turn text around or hide it (<see cref="PlayerMatch.CleanName"/>).</summary>
    public string Name { get => _name; init => _name = PlayerMatch.CleanName(value); }
    public int Score { get; init; }
    public TimeSpan Time { get; init; }
    public ServerItem Server { get; init; }
    public PlayerFlag Flag { get => _flag; set { _flag = value; RaiseFlag(); } }
    public bool HasFlag => Flag != null;
    /// <summary>Copy SteamID64, Copy profile link and Open Steam profile: only a flag with the Steam profile has one (servers share names only).</summary>
    public bool HasSteamId => Flag?.SteamId != null;
    public Brush FlagBrush => Flag?.Brush;
    public Brush FlagSoftBrush => Flag?.SoftBrush;
    public string FlagLabel => Flag?.Label;
    public string TimeText => ShortTime(Time);
    /// <summary>
    /// Time on the server in the player chip, hours and minutes like Idle's clocks: "0:38", "1:05" (the tooltip says it in words).
    /// From 100 h it is "99h+" (only servers that send made-up times for bots get there), so it always fits its 56 px column.
    /// </summary>
    public static string ShortTime(TimeSpan t) => t.TotalHours >= 100 ? "99h+" : t < TimeSpan.Zero ? "0:00"
        : ((int)t.TotalHours).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + t.Minutes.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>Time on the server in the tooltip, in words like the rest of the app: "38 min", "1 h 05 min".</summary>
    public static string LongTime(TimeSpan t) => t.TotalMinutes < 1 ? Loc.T("under 1 min") : t.TotalHours < 1 ? Loc.F("{0} min", (int)t.TotalMinutes)
        : t.Minutes == 0 ? Loc.F("{0} h", (int)t.TotalHours) : Loc.F("{0} h {1} min", (int)t.TotalHours, t.Minutes.ToString("00"));
    public string FlagMenuText => Flag == null ? Loc.T("Custom flag…") : Loc.T("Edit flag…");
    public string FollowMenuText => Flag?.Follow == true ? Loc.T("Stop following") : Loc.T("Follow this player");
    public void RaiseFlag()
    {
        foreach (var n in new[] { nameof(Flag), nameof(HasFlag), nameof(HasSteamId), nameof(FlagBrush), nameof(FlagSoftBrush), nameof(FlagLabel), nameof(Tip), nameof(FlagMenuText), nameof(FollowMenuText) }) Raise(n);
    }
    public string Tip => Flag == null
        ? Name + "\n" + Loc.F("{0} pts · {1} on the server", Score, LongTime(Time)) + "\n" + Loc.T("Right-click to flag this player.")
        : Name + "\n" + Loc.F("Flagged: {0}", Flag.Label) + (Flag.SteamId == null ? " " + Loc.T("(by name: anyone with this name matches)") : $" · SteamID {Flag.SteamId}") + (Flag.Follow ? "\n" + Loc.T("You follow this player.") : "")
          + (Flag.HasNote ? "\n" + Loc.F("Note: {0}", Flag.Note.Trim()) : "");
}

// ------------------------------------------------------------ Steam accounts

public sealed class AccountMeta
{
    public string Note { get; set; }
    public string Tags { get; set; }
    public bool Favorite { get; set; }
    public bool Hidden { get; set; }
    public bool ExcludeQuick { get; set; }      // skipped: left out of Switch
    public string LastServer { get; set; }      // IP:port of the last server you joined (through the app) with this account
    public string LastServerName { get; set; }
    public DateTime? LastServerAt { get; set; }
    public DateTime? CooldownUntil { get; set; }
    public Dictionary<string, ServerBan> ServerBans { get; set; }   // IP:port -> a server banned this account (seen in CS2's console or marked by you)
    public DateTime? LastUsed { get; set; }
    public string AvatarPath { get; set; }
    public SteamProfile Profile { get; set; }
}

/// <summary>A ban by a community server. The name keeps the network tag (and Network the community name you set), so the ban also counts on the rest of that network.</summary>
public sealed class ServerBan
{
    public DateTime At { get; set; }
    public string Name { get; set; }
    public string Network { get; set; }
    /// <summary>End of a timed ban the server said in the console (null: permanent, or the length wasn't said).</summary>
    public DateTime? Until { get; set; }
    /// <summary>A timed ban that has ended: it no longer counts, and the next look at the list drops it.</summary>
    public bool Over => Until is DateTime u && u <= AppClock.Now;
    /// <summary>
    /// The public IP the server saw when CS2's console said ban (a user asked: "warn me before I go back in with an IP that was
    /// banned there"). Null for a ban marked by hand or from before beta.13: the app can't know which IP that was.
    /// </summary>
    public string Ip { get; set; }

    /// <summary>
    /// The servers to keep away from while the servers see <paramref name="ip"/>: each ban taken with that IP (not ended), on its own
    /// server and on the servers of your list in the same community. Endpoints "IP:port", each once.
    /// </summary>
    public static List<string> IpTargets(IEnumerable<KeyValuePair<string, ServerBan>> bans, IEnumerable<(string Key, string Name, string Network)> servers, string ip)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(ip)) return list;
        var listed = (servers ?? Enumerable.Empty<(string, string, string)>()).ToList();
        foreach (var (key, b) in bans ?? Enumerable.Empty<KeyValuePair<string, ServerBan>>())
        {
            if (b?.Ip != ip || b.Over || key == null) continue;
            if (!list.Contains(key)) list.Add(key);
            foreach (var s in listed)
                if (s.Key != null && !list.Contains(s.Key) && ServerNetwork.Same(key, b.Name, b.Network, s.Key, s.Name, s.Network)) list.Add(s.Key);
        }
        return list;
    }

    /// <summary>The ban (any account) taken with <paramref name="ip"/> that covers this server or its community; null when none.</summary>
    public static (string Account, string Key, ServerBan Ban)? IpBanFor(IEnumerable<(string Account, IEnumerable<KeyValuePair<string, ServerBan>> Bans)> accounts,
        string ip, string key, string name, string network)
    {
        if (string.IsNullOrEmpty(ip) || key == null) return null;
        foreach (var (acc, bans) in accounts ?? Enumerable.Empty<(string, IEnumerable<KeyValuePair<string, ServerBan>>)>())
            foreach (var (k, b) in bans ?? Enumerable.Empty<KeyValuePair<string, ServerBan>>())
                if (b?.Ip == ip && !b.Over && (k == key || ServerNetwork.Same(k, b.Name, b.Network, key, name, network))) return (acc, k, b);
        return null;
    }
}

public sealed class AccountItem : Observable
{
    public LocalAccount Local { get; }
    public AccountMeta Meta { get; }
    bool _active, _streamer, _busy;
    ImageSource _avatar;

    public AccountItem(LocalAccount local, AccountMeta meta)
    {
        Local = local; Meta = meta;
        LoadAvatar();
    }

    public string SteamId => Local.SteamId;
    public string Login => Local.AccountName;
    public string LoginShown => Streamer && !Rec.On ? "••••••••" : Login;   // recording build: the login is blurred on screen instead
    /// <summary>
    /// The Steam name: the profile's (decoded again here, for profiles saved encoded before beta.10), else the one in loginusers.vdf,
    /// else the login. A bare SteamID64 is skipped: a profile that was never set up shows that instead of a name.
    /// With Hide usernames on, that last step is the hidden login (the title showed the login the line under it hid).
    /// </summary>
    public string Name => SteamName ?? LoginShown;
    /// <summary>The Steam name alone (null when the account has none): never the login, whatever Hide usernames says.</summary>
    public string SteamName => Steam.ShownName(Steam.WebText(Meta.Profile?.Persona)) ?? Steam.ShownName(Local.PersonaName);
    public string Initial => Rec.On ? "?" : Fmt.Initial(Name);

    public bool Active { get => _active; set { if (Set(ref _active, value)) { Raise(nameof(CardBorder)); Raise(nameof(LoginText)); } } }
    /// <summary>The card's button: "In use" on the account Steam is on, "Log in" on the others.</summary>
    public string LoginText => Active ? Loc.T("In use") : Loc.T("Log in");
    public bool Streamer { get => _streamer; set { if (Set(ref _streamer, value)) { Raise(nameof(LoginShown)); Raise(nameof(Name)); Raise(nameof(RotationName)); Raise(nameof(Initial)); Raise(nameof(Tip)); Raise(nameof(LastServerText)); Raise(nameof(ServerBansTip)); } } }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }
    public bool Favorite { get => Meta.Favorite; set { Meta.Favorite = value; Raise(nameof(Favorite)); Raise(nameof(StarGlyph)); } }
    public string StarGlyph => Favorite ? "" : "";
    public string Note => Meta.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Meta.Note);
    public string Tags => Meta.Tags;
    public bool HasTags => !string.IsNullOrWhiteSpace(Meta.Tags);
    public string TagsTip => TagsTipFor(Meta.Tags);
    /// <summary>A row cuts long tags with "…" before the icons: the tip has them in full, then where to change them.</summary>
    public static string TagsTipFor(string tags) => string.IsNullOrWhiteSpace(tags) ? null : tags.Trim() + "\n" + Loc.T("Your tags (right-click > Note and tags)");

    public ImageSource Avatar { get => _avatar; private set => Set(ref _avatar, value); }
    public bool HasAvatar => Avatar != null;

    public void LoadAvatar()
    {
        var path = Rec.On ? null : Meta.AvatarPath;   // recording build: no Steam pictures
        if (!Rec.On && (path == null || !File.Exists(path))) path = Steam.LocalAvatar(SteamId);
        if (path == null || !File.Exists(path)) { Avatar = null; Raise(nameof(HasAvatar)); return; }
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.DecodePixelWidth = 128;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            Avatar = bmp;
        }
        catch { Avatar = null; }
        Raise(nameof(HasAvatar));
    }

    SteamProfile P => Meta.Profile;
    public bool Checked => P != null;
    public bool HasVac => P?.VacBans > 0;
    public bool HasGameBan => P?.GameBans > 0;
    public bool HasTradeBan => P?.TradeBan != null;
    public bool HasCommunityBan => P?.CommunityBan == true;
    public bool Limited => P?.Limited == true;
    public bool Private => P?.Private == true;
    public bool Clean => Checked && !HasVac && !HasGameBan && !HasTradeBan && !HasCommunityBan;
    public string VacText => P == null ? null : P.VacBans > 1 ? $"{P.VacBans} VAC" : "VAC";
    public string GameBanText => P == null ? null : P.GameBans > 1 ? Loc.F("{0} game bans", P.GameBans) : Loc.One("game ban");
    public string BanAgeText => P?.DaysSinceLastBan is int d ? Loc.F("last {0} d ago", d) : null;
    public string LevelText => P?.Level is int l ? Loc.F("Level {0}", l) : null;
    public string HoursText => P?.Cs2Hours is double h ? Loc.F("{0} h CS2", h.ToString("0")) : null;
    public bool HasLevel => P?.Level != null;
    public bool HasHours => P?.Cs2Hours != null;

    public bool InCooldown => Meta.CooldownUntil > AppClock.Now;
    public bool Excluded => Meta.ExcludeQuick;
    public string QuickGlyph => "";
    public Brush QuickBrush => Excluded ? Ui.LineStrong : Ui.Muted;
    /// <summary>Next account can pick this account (the "In rotation" box on the card).</summary>
    public bool InRotation => !Excluded && !Meta.Hidden;   // a hidden account is never picked, even while Show hidden has it on the list
    /// <summary>The box's name for a screen reader, with the account it is for (the row's box has no words of its own).</summary>
    public string RotationName => Loc.F("In rotation: {0}", Name);
    public string QuickTip => Meta.Hidden ? Loc.T("Hidden: Next account never picks a hidden account. Right-click > Show in list to bring it back.")
        : Excluded
        ? Loc.T("Not in rotation: Next account never picks this account. Tick to put it back.")
        : Loc.T("In rotation: Next account can pick this account. Untick to leave it out.");
    // A hidden account's box shows empty and did the opposite (a click took it out of the rotation for when it came
    // back). While hidden the box and the menu line are off: Show in list is what brings it back, with its own In rotation.
    public bool RotationEditable => !Meta.Hidden;
    public string QuickMenuText => Meta.Hidden ? Loc.T("Out of rotation while hidden") : Excluded ? Loc.T("Put back in rotation") : Loc.T("Take out of rotation");
    /// <summary>Hidden from the list, on it only while Show hidden is on: dimmed, and its menu brings it back for good.</summary>
    public double ListOpacity => Meta.Hidden ? 0.5 : 1;
    public string HideMenuText => Meta.Hidden ? Loc.T("Show in list") : Loc.T("Hide from list");
    public bool HasLastServer => Meta.LastServer != null;
    public string LastServerText => Meta.LastServer == null ? null
        // the time first, on one line cut at its end ("ago" wrapped alone onto the card's next line)
        : Loc.F("Last: {0} · {1}", Fmt.Ago(Meta.LastServerAt), !string.IsNullOrWhiteSpace(Meta.LastServerName) ? Meta.LastServerName : HideAddress ? "•••" : Meta.LastServer);
    /// <summary>Hide usernames on (not the recording build, which blurs on screen): server addresses show as •••.</summary>
    bool HideAddress => Streamer && !Rec.On;
    /// <summary>Eligible for Switch: not skipped, no cooldown, no VAC/game ban.</summary>
    public bool Usable => InRotation && !InCooldown && !HasVac && !HasGameBan;
    public string CooldownText => InCooldown ? Loc.F("Cooldown {0}", Fmt.Left(Meta.CooldownUntil.Value - AppClock.Now)) : null;
    public bool HasServerBans => Meta.ServerBans is { Count: > 0 };
    public string ServerBansText => !HasServerBans ? null : Meta.ServerBans.Count == 1 ? Loc.T("banned on 1 server") : Loc.F("banned on {0} servers", Meta.ServerBans.Count);
    /// <summary>The ban that covers this server: on it, or on another server of the same network (see <see cref="ServerNetwork.Same"/>). Null if none.</summary>
    /// <summary>Drops timed bans that have ended. True when one went.</summary>
    public bool DropEndedBans()
    {
        if (Meta.ServerBans == null) return false;
        var over = Meta.ServerBans.Where(b => b.Value?.Over == true).Select(b => b.Key).ToList();
        foreach (var k in over) Meta.ServerBans.Remove(k);
        if (Meta.ServerBans.Count == 0) Meta.ServerBans = null;
        if (over.Count > 0) RefreshAll();
        return over.Count > 0;
    }

    public KeyValuePair<string, ServerBan>? BanFor(string key, string name, string network)
    {
        if (key == null || Meta.ServerBans == null) return null;
        if (Meta.ServerBans.TryGetValue(key, out var direct) && direct?.Over != true) return new(key, direct);
        foreach (var b in Meta.ServerBans)
            if (b.Value?.Over != true && ServerNetwork.Same(b.Key, b.Value?.Name, b.Value?.Network, key, name, network)) return b;
        return null;
    }
    public string ServerBansTip => !HasServerBans ? null
        : Loc.T("Banned by these servers (not a Steam ban):") + "\n" + string.Join("\n", Meta.ServerBans.OrderByDescending(b => b.Value?.At).Select(b => $"• {b.Value?.Name ?? (HideAddress ? "•••" : b.Key)} ({(HideAddress ? "•••" : b.Key)}), {Fmt.When(b.Value?.At)}" + (b.Value?.Until is DateTime u ? ", " + Loc.F("until {0}", Fmt.When(u)) : "")))
          + "\n" + Loc.T("It also counts on servers of the same community (same name tag, or the community name you set on Servers). Next account skips this account there. Right-click > Clear server bans to undo.");

    public Brush CardBorder => Active ? Ui.Accent : Ui.Line;

    public string Tip
    {
        get
        {
            // With Hide usernames on: no SteamID64 (it leads to the profile, and ties your other accounts to you on stream) and no
            // server address (where you play). The recording build blurs them on screen instead.
            var hide = HideAddress;
            var lines = new List<string> { Name, Loc.F("Username: {0}", LoginShown), $"SteamID64: {(hide ? "•••" : SteamId)}" };
            if (P != null)
            {
                lines.Add("");
                lines.Add(Clean ? Loc.T("No Steam bans on record on the public profile.") : Loc.T("Bans on record:"));
                if (HasVac) lines.Add($"• {Fmt.Count(P.VacBans, "VAC ban")}" + (BanAgeText != null ? $", {BanAgeText}" : ""));
                if (HasGameBan) lines.Add($"• {Fmt.Count(P.GameBans, "game ban")}");
                if (HasTradeBan) lines.Add(Loc.F("• Trade ban: {0}", P.TradeBan));
                if (HasCommunityBan) lines.Add(Loc.T("• Steam Community ban"));
                if (Limited) lines.Add(Loc.T("• Limited account (no 5 USD spent)"));
                if (Private) lines.Add(Loc.T("• Private profile: hours and level may not show"));
                if (P.MemberSince != null) lines.Add(Loc.F("Member since {0}", P.MemberSince));
                lines.Add(Loc.F("Checked {0}", Fmt.Ago(P.Checked)));
            }
            else lines.Add("\n" + Loc.T("No status yet: click \"Refresh\"."));
            if (InCooldown) lines.Add("\n" + Loc.F("Cooldown set by you until {0}", Fmt.When(Meta.CooldownUntil)));
            if (Excluded) lines.Add(Loc.T("Not in rotation: Next account never picks it."));
            if (HasServerBans) lines.Add(Loc.F("Banned on {0} in your list: {1}", Fmt.Count(Meta.ServerBans.Count, "server"), hide ? "•••" : string.Join(", ", Meta.ServerBans.Keys)));
            if (Meta.LastServer != null) lines.Add(Loc.F("Last server: {0} ({1}), {2}", hide && Meta.LastServerName == null ? "•••" : Meta.LastServerName ?? Meta.LastServer, hide ? "•••" : Meta.LastServer, Fmt.When(Meta.LastServerAt)));
            if (HasNote) lines.Add("\n" + Loc.F("Note: {0}", Note));
            lines.Add("\n" + Loc.T("Click Log in to switch. Right-click for more options."));
            return string.Join("\n", lines);
        }
    }

    public void RefreshAll()
    {
        foreach (var n in new[]
        {
            nameof(Name), nameof(RotationName), nameof(Initial), nameof(Checked), nameof(HasVac), nameof(HasGameBan), nameof(HasTradeBan), nameof(HasCommunityBan),
            nameof(Limited), nameof(Private), nameof(Clean), nameof(VacText), nameof(GameBanText), nameof(BanAgeText), nameof(LevelText),
            nameof(HoursText), nameof(HasLevel), nameof(HasHours), nameof(InCooldown), nameof(CooldownText), nameof(Tip), nameof(Note),
            nameof(HasNote), nameof(Tags), nameof(HasTags), nameof(TagsTip), nameof(StarGlyph), nameof(Favorite), nameof(Excluded), nameof(InRotation), nameof(Usable), nameof(QuickGlyph), nameof(QuickBrush), nameof(QuickTip), nameof(QuickMenuText), nameof(RotationEditable), nameof(ListOpacity), nameof(HideMenuText),
            nameof(HasLastServer), nameof(LastServerText), nameof(HasServerBans), nameof(ServerBansText), nameof(ServerBansTip),
        }) Raise(n);
    }

    /// <summary>The card's lines that count from now ("Last: 38 min ago", the tip's "Checked 2 h ago"), for a card shown again.</summary>
    public void RefreshTimes()
    {
        Raise(nameof(LastServerText));
        Raise(nameof(Tip));
    }

    // ------------------------------------------------------------ Weekly drops (Core/WeeklyDrops.cs; the window sets them, ShowDrops)

    bool _dropClaimed, _dropRemind;
    string _dropHours;

    /// <summary>This week's drop was marked as claimed: the drop mark on the card is lit (Good).</summary>
    public bool DropClaimed { get => _dropClaimed; set { if (Set(ref _dropClaimed, value)) { Raise(nameof(DropBrush)); Raise(nameof(DropTip)); Raise(nameof(DropMenuText)); } } }
    /// <summary>A reminder for this account when the drops reset: the small bell by the mark.</summary>
    public bool DropRemind { get => _dropRemind; set { if (Set(ref _dropRemind, value)) { Raise(nameof(DropTip)); Raise(nameof(DropRemindMenuText)); } } }
    /// <summary>"2.5 h since the reset", from the public profile's CS2 hours (null when the week has no start yet).</summary>
    public string DropHours { get => _dropHours; set { if (Set(ref _dropHours, value)) { Raise(nameof(HasDropHours)); Raise(nameof(DropTip)); } } }
    public bool HasDropHours => _dropHours != null;
    public Brush DropBrush => DropClaimed ? Ui.Good : Ui.RouteOff;
    public string DropTip => (DropClaimed ? Loc.T("Weekly drop marked as claimed. Click to undo.") : Loc.T("Mark this week's drop as claimed. The app can't check Steam: you mark it."))
        + (DropHours != null ? "\n" + DropHours : "")
        + (DropRemind ? "\n" + Loc.T("Weekly reminder on.") : "")
        + "\n" + Loc.T("Right-click the account for the reminder.");
    public string DropMenuText => DropClaimed ? Loc.T("Unmark weekly drop") : Loc.T("Mark weekly drop as claimed");
    public string DropRemindMenuText => DropRemind ? Loc.T("Turn off weekly drop reminder") : Loc.T("Remind me each week");

    bool _dropsShown = true;
    /// <summary>Settings.DropsShown: off hides the mark on every card and row.</summary>
    public bool DropsShown { get => _dropsShown; set => Set(ref _dropsShown, value); }

    public void TickCooldown()
    {
        Raise(nameof(InCooldown));
        Raise(nameof(CooldownText));
        Raise(nameof(Usable));
    }
}

public static class Ui
{
    static Brush B(string key) => (Brush)System.Windows.Application.Current.Resources[key];
    public static Brush Good => B("Good");
    public static Brush GoodSoft => B("GoodSoft");
    public static Brush Warn => B("Warn");
    public static Brush WarnSoft => B("WarnSoft");
    public static Brush Bad => B("Bad");
    public static Brush BadSoft => B("BadSoft");
    public static Brush Faint => B("Faint");
    public static Brush RouteOff => B("RouteOff");
    public static Brush Text => B("Text");
    public static Brush Accent => B("Accent");
    public static Brush Line => B("Line");
    public static Brush LineStrong => B("LineStrong");
    public static Brush Muted => B("Muted");
    public static Brush Info => B("Info");
}

/// <summary>
/// One line of a list that shows several things side by side (Accounts' cards, Profiles' two columns). The list makes only the
/// lines on the screen, which a grid of every item can't do (1 000 accounts made 1 000 cards).
/// </summary>
/// <summary>The window's normal place (Windows' pixels, as GetWindowPlacement gives them) and whether it was maximized (Settings.LastWindow).</summary>
public sealed class WindowPlace
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
    public bool Maximized { get; set; }
}

public sealed class ListLine
{
    public ListLine(IReadOnlyList<object> items, int columns) { Items = items; Columns = columns; }
    public IReadOnlyList<object> Items { get; }
    public int Columns { get; }

    /// <summary>The same objects in the same order, in as many columns.</summary>
    public bool Same(IReadOnlyList<object> items, int columns)
    {
        if (columns != Columns || items.Count != Items.Count) return false;
        for (var i = 0; i < items.Count; i++) if (!ReferenceEquals(items[i], Items[i])) return false;
        return true;
    }
}
