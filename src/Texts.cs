namespace SRT;

/// <summary>
/// Every visible text added with the onboarding (first-run tour, Phone setup's ADB download, cable and USB
/// debugging guides, the Regions note), in one place, so the app can be translated (pt-BR, es, ru, tr, de, pl) without hunting through the XAML.
/// XAML reads these with {x:Static local:Texts.Name}. Older texts still live where they are used; move them here as they are touched.
/// Menu names on the phone ("About phone", "Developer options"...) are the ones the phone shows in English: a translation uses the
/// names the phone shows in that language.
/// </summary>
public static class Texts
{
    public const string RegionPresets = "Region presets";
    public const string RegionGame = "Game";
    public const string RegionPresetApply = "Apply preset";
    public const string RegionPresetSave = "Save current selection";
    public const string RegionPresetRename = "Rename preset";
    public const string RegionPresetRemove = "Remove preset";
    public const string RegionPresetStart = "Apply when CS2 starts";
    public const string RegionPresetStartHint = "Keep the app open. If CS2 has already measured the regions, restart it between matches.";

    // ------------------------------------------------------------ Phone setup: the phone tool (ADB), downloaded by the app

    public const string AdbTitle = "Phone tool (ADB)";
    public const string AdbStarting = "Free, from Google, about 7 MB. Downloading it now, nothing to do.";
    public const string AdbOnMobileData = "Free, from Google, about 7 MB. The PC is on the phone's mobile data right now, so it waits for you: press Install.";
    public const string AdbInstall = "Install";
    public const string AdbTryAgain = "Try again";
    public const string AdbUnpacking = "Unpacking…";
    public const string AdbChecking = "Checking Google's signature…";
    public const string AdbInstalledToast = "Phone tool installed. Next: USB debugging on the phone.";
    /// <summary>The automatic way: the phone is plugged in and known (not an iPhone) before anything is downloaded.</summary>
    public const string AdbAfterPhone = "Free, from Google, about 7 MB. It downloads once your phone is plugged in.";

    /// <summary>The download's progress, in MB with one decimal; the percent only when Google says the size.</summary>
    public static string AdbDownloading(long got, long? total)
    {
        static string Mb(long b) => (b / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        return total is long t && t > 0
            ? Loc.F("Downloading from Google: {0} of {1} MB ({2}%)", Mb(got), Mb(t), Math.Clamp((int)(got * 100 / t), 0, 100))
            : Loc.F("Downloading from Google: {0} MB", Mb(got));
    }

    /// <summary>The download failed: why, what to try, and the way that always works.</summary>
    public static string AdbFailed(string why) =>
        Loc.F("The download didn't work ({0}). Check that the PC has internet and press Try again.", why) + "\n"
        + Loc.T("Still failing? Download \"SDK Platform-Tools for Windows\" from developer.android.com and unzip it into the app's settings folder (Settings > Maintenance > Open settings folder).");

    // ------------------------------------------------------------ Phone setup: the first screen, three ways to connect (1.2.1)

    public const string ChooseTitle = "Connect your phone";
    public const string ChooseSub = "Use your phone's mobile data for CS2. Pick how the PC connects to it.";
    public const string ChooseRecommended = "Recommended";
    public const string ChooseAndroidOnly = "Android only";
    public const string ChooseAutoTitle = "Change IP & rejoin with one key";
    public const string ChooseAutoText = "Press one hotkey to request a new IP and rejoin your server, without touching your phone. Needs an extra permission on the phone.";
    public const string ChooseAutoButton = "Set up automatic control";
    public const string ChooseUsbTitle = "USB tethering";
    public const string ChooseUsbText = "Android or iPhone, by cable. You turn the phone's connection on yourself.";
    public const string ChooseUsbButton = "Connect with USB";
    public const string ChooseHotspotTitle = "Wi-Fi hotspot";
    public const string ChooseHotspotText = "No cable needed. The PC joins your phone's hotspot.";
    public const string ChooseHotspotButton = "Connect with hotspot";
    /// <summary>Under the hotspot, before it is picked, when the PC's only Wi-Fi is its home connection (PhoneSetup.HotspotDropsHome).</summary>
    public const string ChooseHotspotOneWifi = "Your PC uses Wi-Fi for its home connection. Connecting to your phone's hotspot may disconnect your home internet. Use USB tethering or connect your PC to your router with an Ethernet cable to keep other apps on your home connection.";
    public const string ChooseHotspotNoWifi = "This PC has no Wi-Fi, so it can't join a hotspot.";
    public const string ChooseSmallPrint = "All three send the game through the phone and protect it. Automatic control needs Google's official Android tool and a permission on the phone. No root, no app on the phone.";
    public const string ChooseAnother = "Choose another way";
    /// <summary>The second button on the automatic way's rows: the same phone, connected by hand.</summary>
    public const string ContinueWithoutAuto = "Continue without automatic control";

    /// <summary>The app asked the phone for USB tethering and the phone didn't turn it on.</summary>
    public const string TetherAutoFailed = "Your phone doesn't let Pickroute turn on tethering by itself. Turn it on in the phone's settings to continue:";
    /// <summary>The USB way without automatic control: what keeps the phone on mobile data, said once since the app can't check it.</summary>
    public const string CableHotspotByHand = "No data cable? Use the phone's Wi-Fi hotspot instead.";
    public const string UsbKeepData = "Keep mobile data on and the phone's Wi-Fi off, so it shares mobile data, not your home Wi-Fi.";

    /// <summary>The picked hotspot is gone: the PC went back to another Wi-Fi, or the phone turned its hotspot off.</summary>
    public const string HotspotSwitchedAway = "Your PC has switched away from your phone's hotspot. Reconnect it to the phone in the Wi-Fi list before you go on.";
    public const string HotspotGone = "Your phone's hotspot isn't there now. Turn it back on and reconnect the PC. Some phones turn off a hotspot nobody uses.";
    /// <summary>On the hotspot with no other connection left: Game only can't keep the rest of the PC at home. Nothing changes by itself.</summary>
    public const string HotspotNoHome = "Your PC has no home connection while it's on the phone's hotspot, so Game only can't keep other apps at home: everything uses mobile data. To keep them at home, use USB tethering or plug the PC into your router with a cable.";

    /// <summary>After the phone works by hand (an Android): automatic control is offered at most 3 times, and No thanks is for good.</summary>
    public const string AdbOfferTitle = "Want to control your phone from your PC?";
    public const string AdbOfferText = "Automatic control changes your IP and rejoins with one key, and turns tethering back on after a drop, without picking up your phone.";
    public const string AdbOfferNo = "No thanks";

    // ------------------------------------------------------------ Phone setup: the USB cable

    /// <summary>Connection > Phone with nothing on USB (was "a USB cable": the cable has to carry data).</summary>
    public const string PhoneBoxPlugIn = "Plug in your phone with a USB data cable, then press Phone setup.";

    public const string CableTodo = "Plug the phone into the PC with a USB data cable. The one that came with the phone is best: many cheap cables only charge, and then the PC sees nothing.";

    /// <summary>
    /// Phone setup's cable and USB debugging rows when the phone was connected earlier and dropped with the cable still in (a call, or
    /// the phone switching its USB mode). The app already restarted ADB once; these are the steps left, from the quickest.
    /// </summary>
    public const string PhoneDropped = "The phone was connected and dropped off USB. A call, or the phone changing its USB mode, can do this. Try in this order:\n1. Unplug the cable and plug it back in.\n2. On the phone, tap the USB notification and pick USB tethering.\n3. In Developer options, turn USB debugging off and on again.\n4. Still nothing? Restart the phone.";

    /// <summary>The live line under the cable step: what the app sees right now, so it never looks stuck.</summary>
    public static string CableLive(int seconds) => Loc.F("Looking for the phone on USB every 2 s: nothing yet ({0} s).", seconds);

    /// <summary>After this long with nothing on USB, the cable step adds what to try next.</summary>
    public const int CableHelpAfterSeconds = 20;

    /// <summary>The hotspot is offered from the first second now (the cable row's second line), so this is only about the cable.</summary>
    public const string CableStillNothing = "Still nothing? Unlock the phone. Try another cable, or another USB port (one on the back of the PC).";

    // ------------------------------------------------------------ Phone setup: USB debugging, with the steps drawn per brand

    public const string DebugTodo = "Needed for Change IP. Do the 3 steps below on the phone: this says On by itself when it's on.";
    /// <summary>
    /// What USB debugging allows, said straight (1.2.1): the app's use is small, the permission itself is wide, and how to take it back.
    /// Google's signature on the tool says who made it; it doesn't limit what an allowed computer can do.
    /// </summary>
    public const string DebugSafe = "USB debugging lets a computer you allow talk to your phone. Pickroute uses it only to switch mobile data, Wi-Fi and USB tethering and to read the carrier and signal. It installs nothing on the phone and needs no root, and it doesn't read your messages, photos or passwords. The permission itself gives an allowed computer more access than that, so only allow a PC you trust.";
    public const string DebugUndo = "To take it back: Developer options > Revoke USB debugging authorizations, then turn USB debugging off. Tethering by hand keeps working.";
    public const string DebugStillRed = "Done and still not On? Unlock the phone, pull down the notifications, set USB to \"File transfer\", then unplug the cable and plug it back in.";
    public const string DebugSeenToast = "USB debugging is on. Now tap Allow on the phone.";
    public const string GuideYourPhone = "Your phone";
    public const string GuideSeen = "seen on USB";
    public const string GuideNotChecked = "Names can differ between versions: if one isn't there, use the search at the top of Settings.";
    public const string GuideOther = "Other";

    /// <summary>The marks on the drawn screens.</summary>
    public const string MarkTap7 = "tap 7×";
    public const string MarkTurnOn = "turn on";
    public const string MarkAllow = "Allow";

    /// <summary>The phone's own prompt, as Android shows it.</summary>
    public const string PhoneAllowTitle = "Allow USB debugging?";
    public const string PhoneAllowAlways = "Always allow from this computer";
    public const string PhoneAllowButton = "Allow";
    public const string PhoneCancelButton = "Cancel";

    public const string StepAllow = "Unplug the cable and plug it back in. Tick \"Always allow from this computer\", then tap Allow.";

    /// <summary>
    /// One drawn phone screen: its title, the one line to tap (the rest are grey bars, since those differ by model), the mark next to
    /// it, and whether that line is a switch. <paramref name="Prompt"/>: Android's "Allow USB debugging?" question instead of a list.
    /// </summary>
    public sealed record GuideScreen(string Title, string Row, string Mark, bool Switch = false, bool Prompt = false);
    public sealed record GuideStep(GuideScreen Screen, string Text);

    /// <summary>
    /// The USB debugging steps of one brand. <paramref name="Checked"/>: followed on a real phone of that brand (Samsung, beta.11);
    /// the others come from Android's and third-party guides and carry <see cref="GuideNotChecked"/>.
    /// </summary>
    public sealed record UsbGuide(string Brand, string Name, bool Checked, GuideStep[] Steps);

    static readonly GuideStep Allow = new(new(PhoneAllowTitle, PhoneAllowAlways, MarkAllow, Prompt: true), StepAllow);

    public static readonly UsbGuide[] Guides =
    {
        new("samsung", "Samsung", true, new[]
        {
            new GuideStep(new("Software information", "Build number", MarkTap7), "Settings > About phone > Software information. Tap \"Build number\" 7 times; enter your PIN if asked."),
            new GuideStep(new("Developer options", "USB debugging", MarkTurnOn, Switch: true), "Back in Settings, open Developer options (at the end of the list). Turn on \"USB debugging\"."),
            Allow,
        }),
        new("xiaomi", "Xiaomi", false, new[]
        {
            new GuideStep(new("About phone", "OS version", MarkTap7), "Settings > About phone. Tap \"OS version\" 7 times (older phones: \"MIUI version\")."),
            new GuideStep(new("Developer options", "USB debugging", MarkTurnOn, Switch: true), "Settings > Additional settings > Developer options. Turn on \"USB debugging\"."),
            Allow,
        }),
        new("google", "Pixel", false, new[]
        {
            new GuideStep(new("About phone", "Build number", MarkTap7), "Settings > About phone. Tap \"Build number\" 7 times."),
            new GuideStep(new("Developer options", "USB debugging", MarkTurnOn, Switch: true), "Settings > System > Developer options. Turn on \"USB debugging\"."),
            Allow,
        }),
        new("other", GuideOther, false, new[]
        {
            new GuideStep(new("About phone", "Build number", MarkTap7), "Settings > About phone (on some phones, then Software information). Tap \"Build number\" 7 times."),
            new GuideStep(new("Developer options", "USB debugging", MarkTurnOn, Switch: true), "Settings > Developer options (on some phones: Settings > System). Turn on \"USB debugging\"."),
            Allow,
        }),
    };

    // ------------------------------------------------------------ Phone setup: "Allowed on this PC"

    public const int AllowHelpAfterSeconds = 15;
    public const string AllowNoQuestion =
        "No question on the phone? Unlock it and look in the notifications. Still nothing: unplug the cable and plug it back in, or in Developer options tap \"Revoke USB debugging authorizations\" and plug in again.";

    // ------------------------------------------------------------ Phone setup: help where phones fail most (1.2.0)

    /// <summary>After this long on USB tethering, the row adds what stops it most: a greyed out switch, then a missing driver.</summary>
    public const int TetherHelpAfterSeconds = 30;
    // Each starts with the question it answers, so the step's own line stays the first thing to read
    public const string TetherGreyedOut = "USB tethering greyed out? Use a cable that carries data (some only charge) and turn on mobile data. Still greyed out: try another cable or USB port. Some plans block it: use the Wi-Fi hotspot.";
    /// <summary>
    /// 1.2.1: no longer sends everyone to install the generic RNDIS driver by hand. The real error (the USB driver's code) is on the
    /// cable row when Windows reports one, and only code 28 there adds the driver steps (RndisFix).
    /// </summary>
    public const string TetherNoDriver = "On in the phone, but Windows doesn't see it? Windows hasn't made a network connection for the phone yet. Turn USB tethering off and on again. Still nothing: plug into another USB port, then look in Device Manager for a line with a yellow mark: its Properties say what Windows found wrong.";
    /// <summary>Code 28 (no driver) on an Android: often the tethering's own driver (RNDIS), which Windows has but doesn't pick.</summary>
    public const string RndisFix = "Still failing? Open Device Manager and find the phone's line with a yellow mark (it may say \"RNDIS\"). Then Update driver > Browse my computer > Let me pick > Network adapters > Microsoft > \"Remote NDIS Compatible Device\".";
    public const string IphoneTrustReset = "Tapped Don't Trust, or no question? On the iPhone, open Settings, then General > Transfer or Reset iPhone > Reset > Reset Location & Privacy, then plug it in again. This also resets location and privacy permissions for other apps.";

    // ------------------------------------------------------------ Did Pickroute work on this phone? (1.2.0)

    public const string AskQuestion = "Did Pickroute work on this phone?";
    public const string AskWhy = "Help us improve phone compatibility.";
    public const string AskThanks = "Thanks, sent.";
    public const string AskNotSent = "Couldn't send it now. It asks again later.";

    // ------------------------------------------------------------ Regions: what the phone adds (shown once)

    public const string RegionsPitch = "Regions works without a phone. Plug your phone in and servers see your carrier's IP instead of your home IP, and Change IP tries to get you another.";
    public const string RegionsPitchSetup = "Phone setup";
    public const string RegionsPitchHide = "Hide";

    // ------------------------------------------------------------ The first start's doors, Regions and Phone setup

    /// <summary>Regions: the rule's line says it stays when the app is closed, and how to lift it.</summary>
    public const string RegionsStaysOn = "It stays on after you close the app: Allow all removes it.";

    /// <summary>Connection's top button while no phone was ever checked on this PC: it only opens Phone setup, and blocks nothing.</summary>
    public const string SetUpPhone = "Phone setup";
    public const string SetUpPhoneTip = "No phone has been checked on this PC yet. Phone setup walks you through it, then Turn on protection takes its place.";

    /// <summary>The first start's two doors (replace the tour opening by itself; the tour stays behind Show me around).</summary>
    public const string DoorsTitle = "What do you want to do first?";
    public const string DoorRegions = "Pick my regions";
    public const string DoorRegionsText = "Block the far matchmaking regions. No phone needed, and it keeps working with the app closed.";
    public const string DoorRegionsGo = "Open Regions";
    public const string DoorPhone = "Play through my phone";
    public const string DoorPhoneText = "Servers see your carrier's IP, not your home IP, and Change IP tries to get you another. A USB cable or the phone's hotspot.";
    public const string DoorTour = "Show me around";

    /// <summary>Phone setup's cable step offers the phone's hotspot from the first second (2 of the 3 who stopped there on purpose used it).</summary>
    public const string CableHotspot = "No data cable? Use the phone's Wi-Fi hotspot instead. To change IP you need the USB cable.";
    public const string CableNoWifi = "This PC has no Wi-Fi, so the phone's hotspot can't be used here: use the cable.";
    public const string HotspotUse = "Use the hotspot";
    public const string HotspotTodo = "On the phone, turn on the Wi-Fi hotspot. On the PC, connect to it in the Wi-Fi list: it shows here by itself.";
    public const string HotspotAlready = "Already on the phone's hotspot? Pick it in Connection > Phone > How the PC connects to the phone.";
    public const string HotspotWifiList = "Wi-Fi list";
    public const string HotspotItsPhone = "It's the phone";
    public const string HotspotOnlyChangeIp = "Only for Change IP, with the USB cable.";
    public const string HotspotMoved = "The PC's Wi-Fi moved to another network meanwhile. Check the name in the row and try again.";
    public const string HotspotReady = "The phone's hotspot is ready. Change IP needs the USB cable and USB debugging.";

    /// <summary>Pick my regions: what to do on Regions, and the first region turned off said by name.</summary>
    public const string RegionsDoorHint = "Untick the regions you don't want. CS2 stops matching you there, with or without the phone.";
    public const string RegionsFirstBlocked = "{0} is blocked. CS2 won't match you there. Tick it again any time.";

    /// <summary>Over the cable with USB tethering on and no phone tool: the ADB rows wait, as on the hotspot (PhoneSetup.CableWithoutAdb).</summary>
    public const string CableOnlyChangeIp = "Only for Change IP. You can play now and set this up later.";
    public const string CableReady = "Ready to play over the cable. Keep the phone's Wi-Fi off so it uses mobile data. Set up USB debugging when you want Change IP.";

    /// <summary>Phone setup's foot once nothing is left to do: what to do next, so it doesn't end on "ready" with nowhere to go.</summary>
    public const string SetupNextOn = "Next: open CS2 and join a server. It sees the phone's IP, not your home IP.";
    public const string SetupNextOff = "Next: Turn on protection, then open CS2 and join a server. It sees the phone's IP, not your home IP.";
    public const string SetupNextChangeIp = "For a new IP, press Change IP at the top.";
    public const string SetupNextHotkey = "In game, {0} changes it and rejoins.";

    /// <summary>The network the PC's Wi-Fi joined after Use the hotspot, to confirm (the app can't tell a phone's hotspot from a router).</summary>
    public static string HotspotSeen(string ssid) => Loc.F("The PC's Wi-Fi is now on \"{0}\". Is that the phone's hotspot?", ssid);

    /// <summary>
    /// The first start's short safety page, before the doors (MainWindow.Safe.cs): admin and the firewall in plain words, what the
    /// app changes and how it goes, and Check this file. The same facts as Settings > About, said for someone who just clicked Yes.
    /// </summary>
    // Not a question: asking whether it is safe puts the doubt there first (About keeps its "Is it safe?")
    public const string SafeTitle = "How Pickroute works";
    public const string SafeSub = "What it changes on your PC, and how you stay in control.";
    public const string SafeAdmin = "Why it needs admin";
    public const string SafeAdminText = "Only an admin can add Windows firewall rules and routes. Pickroute uses them to block the regions you turn off and to send CS2 through your phone. Programs you add open without admin unless you tick As admin.";
    public const string SafeUndo = "You can undo it all";
    public const string SafeUndoText = "Settings > About shows every rule and route it made, and Undo system changes takes them all out. Uninstalling Pickroute removes them too.";
    // Right after Windows' admin prompt said "Publisher: Unknown": why (no Authenticode certificate), and what the check does
    // instead (the SHA-256 against the release on GitHub). the old line (signed on GitHub) read as the signature Windows had just missed
    public const string SafeCheckText = "Windows said Unknown publisher: there is no paid certificate. This checks the hash against the official release; VirusTotal and the GitHub attestation are on the website.";
    // The VAC question, under Why it needs admin: what the code does (no read or write of CS2's memory, nothing injected; the only
    // look at cs2.exe is its command line, with the right Task Manager uses) and what it does change for CS2, said plainly. What VAC
    // detects only Valve knows, so that isn't promised
    public const string SafeVacText = "Pickroute isn't a cheat and hides nothing from VAC: it never reads or changes CS2's memory or game code. It changes your network, Valve's Game State Integration file, CS2's launch options and, if you ask, its configs.";
    public const string SafeContinue = "Continue";

    /// <summary>The usage counters of the doors (tour_*: the Worker keeps them per install, no deploy needed).</summary>
    public enum Door { Regions, Phone, Tour, Later }
    public static string DoorCount(Door d) => "tour_door_" + d.ToString().ToLowerInvariant();

    // ------------------------------------------------------------ First-run tour (Settings > General > Show the tour again)

    public const string TourSkip = "Skip tour";
    public const string TourBack = "Back";
    public const string TourNext = "Next";
    public const string TourDone = "Done";
    public const string TourLater = "Later";
    public const string TourOpenSetup = "Open Phone setup";
    public const string TourAgain = "Show the tour again";
    public const string TourAgainTip = "The short tour of the app from the first start: Regions, Accounts, Connection, Change IP, Automations and Phone setup.";
    public const string TourAgainHint = "Again in Settings > General > Show the tour again.";

    public static string TourCount(int step, int of) => Loc.F("{0} of {1}", step, of);

    /// <summary>One stop of the tour: the control it points at (an x:Name in MainWindow.xaml), its title and its text.</summary>
    public sealed record TourStop(string Target, string Title, string Text);

    public static readonly TourStop[] Tour =
    {
        new("NavRegions", "Regions", "Pick the matchmaking regions CS2 may use. Works with or without the phone."),
        new("NavAccounts", "Accounts", "Your Steam accounts, one click to log in. Next account at the top changes the IP (with the phone), logs in to the next account and rejoins your last server."),
        new("Hero", "Connection", "What servers see right now. Today that's your home IP. With the phone connected and protection on, they see the phone's IP, and if the phone drops they are blocked instead of seeing your home IP."),
        new("ChangeIpBtn", "Change IP", "Once the phone is set up, this tries to get you another IP from your carrier. Change IP & rejoin also takes you back to the server."),
        new("NavAutomations", "Automations", "Things the app can do by itself, like a new IP when you're banned or closer regions when the ping is high. Pick one, try it with Test, then turn it on."),
        new("PhoneGroup", "Phone setup", "The phone is what changes your IP. Plug it in with a USB data cable and open Phone setup: it installs the phone tool and checks each step for you."),
    };
}
