using System.Windows;
using SRT.Core;

namespace SRT;

// "Only what you use": a switch per part of the app (Models.Parts.cs). With the phone
// off, no adb, no iPhone search, no quality pings and no home IP questions (api.ipify.org, ipv4.icanhazip.com, checkip.amazonaws.com,
// ipwho.is), which before went out every 90 s also for someone who only uses Regions. With Accounts, Configs and Profiles off, the
// Steam accounts watcher doesn't run. Regions needs none of them: Valve's list, CS2's process for the preset on start and the update
// check stay. Opening a part's page (or Phone setup, or turning protection on) turns it back on at once, without a restart.
public partial class MainWindow
{
    /// <summary>The 5 s tick's background jobs that a part can hold.</summary>
    public readonly record struct TickJobs(bool SteamAccounts, bool Quality, bool Phone, bool PublicIps);

    /// <summary>
    /// What the 5 s tick starts. With every part on these are the tick's conditions from before the parts, unchanged: the accounts
    /// watcher and the quality check every tick (each has its own wait), the phone every other tick, the IPs after 90 s (15 s with CS2
    /// open), never while Change IP runs or a check is still running.
    /// </summary>
    /// <param name="unwatched">A2 (1.1.2): protection is on and no phone is ready on adb, so nothing checks the phone's Wi-Fi every 2 s
    /// (an Android without USB debugging, an iPhone). An Android that joins your home Wi-Fi by itself moves its USB sharing onto it while the
    /// PC's adapter stays the same; only the IP check sees it. With CS2 open the IPs are then checked every tick (5 s) instead of every 15 s.</param>
    public static TickJobs JobsAt(Parts parts, bool changingIp, int ipRunning, double secondsSinceIpCheck, bool cs2Running, int second, bool unwatched = false) => new(
        parts.SteamAccounts,
        parts.Phone,
        parts.Phone && !changingIp && second % 10 < 5,
        parts.Phone && !changingIp && ipRunning == 0 && secondsSinceIpCheck > (cs2Running ? (unwatched ? FastIpEvery : 15) : 90));

    /// <summary>A2: the IP check's wait with CS2 open and no phone watched on adb (every 5 s tick, a little under it to never skip one).</summary>
    public const double FastIpEvery = 4;

    /// <summary>
    /// In a match, the phone's Wi-Fi coming back on is checked every 2 s (the 1 s timer). Only with the phone part on, and
    /// only with a phone the last read saw ready on adb: with none, the 10 s tick looks for one as before, instead of "adb devices"
    /// and two USB searches every 2 s for the whole match.
    /// </summary>
    public static bool PhoneInMatch(Parts parts, bool demo, bool changingIp, bool adbFound, int second, bool cs2Running, bool phoneReady) =>
        parts.Phone && !demo && !changingIp && adbFound && second % 2 == 0 && cs2Running && phoneReady;

    /// <summary>
    /// The same rule, with CS2 looked for only when everything else says yes. Looking for cs2.exe lists every process on the PC:
    /// 10 to 15 ms on the window's thread, every second, was most of what the app did at rest (in the window and in the tray).
    /// </summary>
    public static bool PhoneInMatch(Parts parts, bool demo, bool changingIp, bool adbFound, int second, Func<bool> cs2Running, bool phoneReady) =>
        PhoneInMatch(parts, demo, changingIp, adbFound, second, true, phoneReady) && cs2Running();

    /// <summary>Longest wait for a full phone read in a match: the 10 s tick's read, plus room for one it skipped while the 2 s one ran.</summary>
    public const double FullReadEvery = 15;

    /// <summary>
    /// The 2 s check reads only the phone's Wi-Fi (Adb.WifiOnly) while a full read (model, carrier, network, battery) came less than
    /// <see cref="FullReadEvery"/> seconds ago; any other refresh reads everything.
    /// </summary>
    public static bool WifiOnlyRead(bool wifiOnly, bool phoneReady, double secondsSinceFull) =>
        wifiOnly && phoneReady && secondsSinceFull < FullReadEvery;

    /// <summary>The part a page belongs to; null for the pages that are always on (Regions, Log, Settings).</summary>
    public static AppPart? PartOfPage(string page) => page switch
    {
        "Connection" or "Servers" => AppPart.Phone,
        "Accounts" => AppPart.Accounts,
        "Cleanup" => AppPart.Cleanup,
        "Configs" => AppPart.Configs,
        "Profiles" => AppPart.Profiles,
        "Idle" => AppPart.SteamGames,
        "Achievements" => AppPart.Achievements,
        "Crosshairs" => AppPart.Crosshairs,
        "Discord" => AppPart.Discord,
        _ => null,
    };

    /// <summary>
    /// The parts after the first start's door. Pick my regions turns the phone off, unless protection is on (the phone is what it
    /// uses); the phone door, Show me around and Later leave everything as it is.
    /// </summary>
    public static Parts AfterDoor(Parts parts, Texts.Door door, bool protOn) =>
        door == Texts.Door.Regions && !protOn ? parts.With(AppPart.Phone, false) : parts;

    /// <summary>The phone part can't go off while protection is on: protection is what uses it.</summary>
    public static bool PartOffHeld(AppPart part, bool protOn) => part == AppPart.Phone && protOn;

    /// <summary>The Log line when a part turns on or off.</summary>
    public static string PartLogText(AppPart part, bool on, string why)
    {
        var by = string.IsNullOrEmpty(why) ? "" : " (" + why + ")";
        // What turned it off goes right after "are off", so "(Settings > Pages)" no longer reads as where Phone setup is
        if (part == AppPart.Phone && !on)
            return "Phone features (Connection, Servers) are off" + by
                + ": no adb, no iPhone search, no quality pings and no home IP questions until you turn them on in Settings > Modules or open Phone setup.";
        if (part == AppPart.SteamGames) return "Idle is " + (on ? "on" : "off") + by + ".";
        if (part == AppPart.Cleanup) return "Steam cleanup is " + (on ? "on" : "off") + by + ".";
        return (part != AppPart.Phone ? part + (on ? " is on" : " is off") : "Phone features (Connection, Servers) are on") + by + ".";
    }

    /// <summary>The phone gate (PhoneWork) follows the saved part from the start; the demo has everything on.</summary>
    void ApplyPartsAtStart() => PhoneWork.Set(_s.PartPhone || _demo);

    /// <summary>
    /// Turns a part on or off now, without a restart (the first start's door, a page or Phone setup opened; Settings later).
    /// Turned on, its work starts at once instead of waiting for the next tick. Saved, so the next start opens the same way.
    /// </summary>
    void SetPart(AppPart part, bool on, string why)
    {
        if (_s == null || _s.Parts.Has(part) == on) return;
        if (!on && PartOffHeld(part, _protOn)) return;
        _s.SetPart(part, on);
        if (part == AppPart.Phone) PhoneWork.Set(on || _demo);
        if (!_demo)
        {
            try { SaveSettings(); }
            catch (Exception ex) { Log.Warn("Couldn't save which parts of the app are on (" + ex.Message + ")."); }
        }
        Log.Info(PartLogText(part, on, why));
        if (on) StartPart(part);
        else if (part == AppPart.Phone && !_demo) PhonePartOff();
        else if (part == AppPart.SteamGames || part == AppPart.Achievements && !_s.Parts.GamesEngine) SteamGamesOff();
        else if (part == AppPart.Discord) StopDiscord();   // nothing goes to Discord while its page is off
        ShowContacts();   // Settings > Privacy > What the app contacts follows the parts
        ApplyPartsUi();
    }

    // ------------------------------------------------------------ What shows (the sidebar, Settings > Pages, the top bar and the status line)

    /// <summary>A page shows in the sidebar while its part is on; Regions, Log and Settings always.</summary>
    public static bool NavShown(Parts parts, string page) => PartOfPage(page) is not AppPart part || parts.Has(part);

    /// <summary>
    /// The top bar's state chip and the status line under the page are the phone's (its state, IP, mobile data and the quick switch's
    /// hotkey): they show only with the phone part on.
    /// </summary>
    public static bool PhoneBarsShown(Parts parts) => parts.Phone;

    /// <summary>
    /// Next account with the parts as they are: with the phone off it is only the account switch (no IP, no rejoin), and only
    /// with Accounts on; with Accounts off it has no account step.
    /// </summary>
    public static SwitchSteps PartSteps(SwitchSteps steps, Parts parts) =>
        steps with
        {
            Ip = steps.Ip && parts.Phone,
            Rejoin = steps.Rejoin && parts.Phone,
            Account = steps.Account && parts.Accounts,
        };

    /// <summary>The quick switch shows with the phone on (as before), and with it off only when it switches an account.</summary>
    public static bool QuickShown(Parts parts, SwitchSteps steps) => parts.Phone || steps.Account;

    /// <summary>
    /// The parts when the first start's doors close: the ticks under Choose what shows for Accounts, Configs and Profiles; the
    /// phone from the door (Pick my regions off, Play through my phone on), unless its tick was changed by hand with any door
    /// but the phone's. Protection on keeps the phone.
    /// </summary>
    public static Parts DoorParts(Parts ticks, bool phoneTouched, Texts.Door door, bool protOn)
    {
        var p = AfterDoor(ticks, door, protOn);
        if (door == Texts.Door.Phone) p = p.With(AppPart.Phone, true);
        else if (phoneTouched) p = p.With(AppPart.Phone, ticks.Phone || protOn);
        return p;
    }

    /// <summary>The install's What goes in step picked the parts: the doors hide Choose what shows and no door changes them.</summary>
    public static bool DoorsKeepParts(bool partsChosen) => partsChosen;

    static Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The window follows the parts: the sidebar, a page that went off, the bars and the Settings > Pages switches.</summary>
    void ApplyPartsUi()
    {
        if (_s == null || SideNavTop == null) return;
        var p = _s.Parts;
        // The sidebar is drawn again from the registry with the parts that are on (PageOn); a page on screen that went off
        // goes to Regions, which is always there
        var before = _page;
        if (ActualWidth > 0) _listNow = PageRegistry.ShowList(_s.SideMode, ActualWidth / _zoom, _listNow);   // Settings > Appearance > Sidebar, now read
        BuildNav();
        if (_page != before) ShowPage(_page);
        SideStatusChip.Visibility = StatusLine.Visibility = Shown(PhoneBarsShown(p));
        PartPhoneBox.IsChecked = p.Phone;
        PartAccountsBox.IsChecked = p.Accounts;
        PartConfigsBox.IsChecked = p.Configs;
        PartProfilesBox.IsChecked = p.Profiles;
        PartSteamGamesBox.IsChecked = p.SteamGames;
        PartCleanupBox.IsChecked = p.Cleanup;
        PartAchievementsBox.IsChecked = p.Achievements;
        PartCrosshairsBox.IsChecked = p.Crosshairs;
        PartDiscordBox.IsChecked = p.Discord;
        if (IsLoaded) UpdateQuickInfo();
    }

    /// <summary>Settings > Pages: a switch turns its part on or off now. The phone stays on while protection is on, and says why.</summary>
    void PartSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox box || !Enum.TryParse<AppPart>(box.Tag as string, out var part)) return;
        var on = box.IsChecked == true;
        if (!on && PartOffHeld(part, _protOn))
        {
            box.IsChecked = true;
            Toast(Loc.T("Turn protection off first: it uses the phone."), false);
            return;
        }
        SetPart(part, on, "Settings > Modules");
    }

    // The doors' Choose what shows: the ticks start as the parts are; the phone's tick counts only if it was changed
    bool _doorPhoneTouched;

    void ResetDoorTicks()
    {
        var p = _s.Parts;
        DoorPartPhone.IsChecked = p.Phone;
        DoorPartAccounts.IsChecked = p.Accounts;
        DoorPartConfigs.IsChecked = p.Configs;
        DoorPartProfiles.IsChecked = p.Profiles;
        _doorPhoneTouched = false;
        DoorTicksPane.Visibility = Visibility.Collapsed;
        DoorChooseChev.Text = DoorChevron(false);
        // Screen readers get its name in the app's language, as the doors (Loc.Apply only swaps visible texts)
        System.Windows.Automation.AutomationProperties.SetName(DoorChooseBtn, Loc.T("Choose what shows"));
    }

    /// <summary>The chevron after Choose what shows: down while the ticks are closed, up while they are open.</summary>
    public static string DoorChevron(bool open) => open ? "  " : "  ";

    void DoorChoose_Click(object sender, RoutedEventArgs e)
    {
        var open = DoorTicksPane.Visibility != Visibility.Visible;
        DoorTicksPane.Visibility = Shown(open);
        DoorChooseChev.Text = DoorChevron(open);    }

    void DoorPart_Click(object sender, RoutedEventArgs e)
    {
        if (sender == DoorPartPhone) _doorPhoneTouched = true;
    }

    // Idle and Achievements have no tick at the doors: they stay as they are
    // Steam cleanup follows the Accounts tick there, as it did before it was a part of its own; Achievements stays as it is
    Parts DoorTicks() => new(DoorPartPhone.IsChecked == true, DoorPartAccounts.IsChecked == true, DoorPartConfigs.IsChecked == true, DoorPartProfiles.IsChecked == true,
        _s.PartSteamGames, DoorPartAccounts.IsChecked == true, _s.Parts.Achievements, _s.Parts.Crosshairs, _s.Parts.Discord);

    /// <summary>Turns a part on if it was off (a page of it opened, Phone setup, protection turned on). Nothing happens when it is on.</summary>
    void PartWanted(AppPart part, string why) => SetPart(part, true, why);

    /// <summary>
    /// The phone part just turned off: the adb server the app started stops now instead of at exit (it kept
    /// watching USB with "no phone checks" in Settings > Pages), and Wait for a slot stops asking its server.
    /// </summary>
    void PhonePartOff()
    {
        Adb.KillOwnServer();
        _fullRetry = null;
        if (_slotServer != null)
        {
            Log.Info($"Stopped waiting for a slot on {_slotServer.Key}: Connection and Servers is off.");
            StopSlotWait();
        }
    }

    /// <summary>A part just turned on: its work runs now. Before the start is done (no tick yet) the start itself runs it.</summary>
    void StartPart(AppPart part)
    {
        // the games engine starts only when a page asks for it; Crosshairs has no work of its own, Discord's runs on the tick
        if (_demo || !_tick.IsEnabled || part is AppPart.SteamGames or AppPart.Achievements or AppPart.Crosshairs or AppPart.Discord) return;
        if (part == AppPart.Phone)
        {
            _qualityAt = DateTime.MinValue;
            _ = RefreshPhone();
            _ = RefreshPublicIps();
        }
        else
        {
            WatchSteamAccounts();
            // Copies queued before Configs was turned off waited for it; they go in now (still not while CS2 is open)
            if (part == AppPart.Configs)
            {
                try { FlushCfgQueue(); }
                catch (Exception ex) { Log.Warn("Config sync after turning Configs on: " + Cs2ConfigStore.Why(ex)); }
            }
        }
    }
}
