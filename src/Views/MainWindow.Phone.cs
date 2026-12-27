using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Phone and IP change
public partial class MainWindow
{
    /// <param name="wifiOnly">The 2 s check in a match: only the phone's Wi-Fi, while a full read is recent (WifiOnlyRead).</param>
    async Task RefreshPhone(bool wifiOnly = false)
    {
        // One read at a time: a second one (the 2 s check while adb is slow, the tick on top of it) is skipped, never stacked
        if (_demo || _phoneBusy || !_s.PartPhone) return;   // phone part off, no adb and no USB search
        _phoneBusy = true;
        try { await RefreshPhoneCore(wifiOnly); }
        finally { _phoneBusy = false; }
    }

    /// <summary>When the phone was last read in full (model, carrier, network, battery and Wi-Fi).</summary>
    DateTime _phoneFullAt;

    /// <summary>adb's port is the app's own adb or Google's, at the last read of the phone (AdbServerTrusted).</summary>
    bool _adbTrusted;

    /// <summary>The phone says USB tethering is on (null = not read yet), read with its addresses (ReadPhoneAddresses).</summary>
    bool? _phoneTetherOn;

    /// <summary>The phone is an iPhone (beta.11): no ADB, so the Phone box, Phone setup and Change IP have its own steps.</summary>
    bool _iphone;

    /// <summary>
    /// An iPhone is on the cable right now: Apple on USB or Apple's tethering adapter, seen in this session. The protection decision
    /// (MobileUnconfirmedNow) uses this and not the saved kind: an Android plugged in after an
    /// iPhone, that the USB scan can't name, must not pass for the iPhone that was there before.
    /// </summary>
    bool _appleOnUsb;

    async Task RefreshPhoneCore(bool wifiOnly = false)
    {
        _adb ??= Adb.Find();
        // An iPhone first: it never shows up in ADB, and "install the phone tool" or "turn on USB debugging" would send you the wrong way
        if (_phone?.Ready != true && await IphoneState() is (true, var tethered))
        {
            AdbInstallBtn.Visibility = Visibility.Collapsed;
            if (_s.NoPhone) SetPhone(Ui.Faint, Loc.T("iPhone not in use"), Loc.T("No phone mode is on"));
            else if (tethered) SetPhone(Ui.Good, Loc.T("iPhone connected"), Loc.T("Change IP: the app tells you when to turn Airplane Mode on and off, then shows the new IP."));
            else SetPhone(Ui.Warn, Loc.T("iPhone found, no connection yet"), Loc.T(PhoneSetup.IphoneHotspot));
            UpdatePhoneCheck();
            return;
        }
        _iphone = false;
        if (_adb == null)
        {
            SetPhone(Ui.Faint, Loc.T("Phone tool not installed"), Loc.T("ADB, free from Google, about 7 MB. Phone setup installs it for you."));
            AdbInstallBtn.Visibility = Visibility.Visible;
            return;
        }
        AdbInstallBtn.Visibility = Visibility.Collapsed;
        // One stray Wi-Fi answer (an adb error, a timeout) neither flips the block nor lifts it: see Adb.SteadyWifi.
        var (read, full) = await Adb.Read(_adb, _phone, WifiOnlyRead(wifiOnly, _phone?.Ready == true, (DateTime.UtcNow - _phoneFullAt).TotalSeconds));
        if (full) _phoneFullAt = DateTime.UtcNow;
        read = await RecoverAdb(read);
        var info = Adb.SteadyWifi(read, _phone, ref _wifiOnReads);
        _phone = info;   // SetPhone below redraws the buttons for it (PhoneFirstRun)
        // Only answers from the app's adb (or Google's) on adb's port vouch for mobile data (MobileUnconfirmedNow)
        _adbTrusted = info?.Ready == true && await Task.Run(AdbServerTrusted);
        // The USB connection the PC goes out through has to be the phone ADB reads (a USB-C Ethernet adapter with the NCM driver, or a
        // second phone, is named like one): its addresses are read on each full read, and a change is acted on at once
        if (info?.Ready == true && full && !PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi))
        {
            var (ipsBefore, tetherBefore) = (Net.PhoneUsbIps.ToHashSet(), _phoneTetherOn);
            await ReadPhoneAddresses(info.Serial);
            if (!ipsBefore.SetEquals(Net.PhoneUsbIps) || tetherBefore != _phoneTetherOn) { await SyncNow(force: true); _ = RefreshPublicIps(); }
        }
        if (info?.Ready == true) NotePhoneKind(false);
        // The phone left ADB after it was there (the cable out): when it is back with no connection, tethering goes on by itself once
        if (info?.Ready == true) _adbSeenReady = true;
        else if (info != null && _adbSeenReady) _phoneLeftAdb = true;
        // Back after the cable dropped while Change IP had the data off or airplane mode on, and its "on" never got through
        if (info?.Ready == true && !_changingIp && Adb.PendingOn?.Serial == info.Serial && Adb.PendingOn is { } pending && await Adb.ResendPendingOn(info.Serial))
        {
            Log.Ok($"The phone is back: sent \"{pending.On}\", which Change IP couldn't send while the cable was out.");
            // The red "turn it on by hand" toast is solved now: it goes, so it doesn't stay over this one (it was sticky)
            try { ResolveToasts(NoticeKind.PhoneData); Notices.Resolve(NoticeKind.PhoneData); } catch (Exception ex) { Log.WarnOnce("notices-resolve-data", "The notice center missed a resolve (" + ex.Message + ")."); }
            Toast(PhoneBackText(pending.On), true);
        }
        Telemetry.Phone(info);
        DiagPhone(info);
        // Not "Try reinstalling ADB": there is no button for that here. What helps, and Phone setup tries again
        if (info != null) _adbNoStartSaid = null;
        if (info == null)
        {
            SetPhone(Ui.Bad, Loc.T("Phone tool didn't start"), Loc.T(AdbNoStartText));
            // said once until it starts again: the toast's Report a problem is the way on when closing the other tools didn't help
            if (SayOnce(ref _adbNoStartSaid, AdbNoStartText)) Toast(Loc.T("Phone tool didn't start") + ". " + Loc.T(AdbNoStartText), Tone.Error);
        }
        else if (info.State == "none")
        {
            // ADB sees nothing: Windows may still see the phone, with its USB driver failed (code 10 until a restart, on Samsung).
            var usb = await Task.Run(PhoneUsb.Scan);
            NoteUsb(usb);
            if (usb.Problem is int code) SetPhone(Ui.Bad, Loc.T("Phone driver failed"), PhoneSetup.Advice(PhoneStep.UsbDriverError, code, usb.Vendor == "Samsung"));
            // No jargon before there is a reason for it: Phone setup explains USB debugging when it's the step
            else SetPhone(Ui.Faint, Loc.T("Phone not found"), usb.Seen ? Loc.T("Phone plugged in. Press Phone setup to finish.") : Loc.T(Texts.PhoneBoxPlugIn));
        }
        else if (!info.Ready) SetPhone(Ui.Warn, Loc.T("Waiting for authorization"), info.Summary);
        else if (info.WifiOn && info.WifiConnected == false)
            SetPhone(Ui.Good, Loc.T("Ready to change IP"), info.Summary + " · " + Loc.T("Wi-Fi on, not connected (still mobile data)"));
        else if (info.WifiOn)
            SetPhone(Ui.Warn, Loc.T("Phone Wi-Fi is on"),
                (info.WifiSsid != null ? Loc.F("Connected to {0}.", NetShown(info.WifiSsid)) + " " : "") + Loc.T("With Wi-Fi on, the PC may get your home network instead of mobile data."));
        else if (_last != null && _last.Egress == null && _last.Candidate == null)
            SetPhone(Ui.Warn, Loc.T("Phone found, no connection yet"), info.Summary + ". " + Loc.T("Turn on USB tethering."));
        else SetPhone(Ui.Good, Loc.T("Ready to change IP"), info.Summary);
        PhoneNotInUse();
        // The same rule as the block (PhoneWifiOn): on the hotspot the button stays hidden, since on some phones turning Wi-Fi off
        // also stops the hotspot (Change IP leaves it alone for that reason). The Phone box still warns when Wi-Fi is on.
        WifiOffBtn.Visibility = info?.Ready == true && PhoneWifiOn && !PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi) ? Visibility.Visible : Visibility.Collapsed;
        UpdatePhoneCheck();
        // No phone adapter by its name: the phone says which addresses it shares on, and an adapter with one as its gateway is the phone
        // (a driver name the app doesn't know). Read again at most every 5 s, only while there is none.
        if (info?.Ready == true && _last?.Adapters != null && _last.Candidate == null && !_last.Adapters.Any(a => a.IsPhone && a.Up && a.LocalIp != null))
        {
            await ReadPhoneAddresses(info.Serial);
            if (_last.Adapters.Any(a => !a.IsWifi && a.Up && a.Gateway != null && Net.PhoneUsbIps.Contains(a.Gateway)))
            {
                Log.Info("Found the phone's USB tethering by its address (Windows gives its adapter a name the app didn't know).");
                await SyncNow(force: true);
                _ = RefreshPublicIps();
            }
        }
        // Tethering on in the phone but Windows has no phone adapter: happens after the cable flickers.
        // No phone mode has no candidate, so the adapters say whether Windows sees the phone.
        if (info?.Ready == true && _last != null && _last.Candidate == null && !(_last.Adapters?.Any(a => a.IsPhone && a.Up && a.LocalIp != null) ?? false)
            && !PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi) && await Adb.TetheringOn(_adb, info.Serial))
        {
            _tetherMissingSince ??= DateTime.UtcNow;
            if (!_tetherHinted && TetherHintDue(_tetherAskedAt, _tetherMissingSince.Value, DateTime.UtcNow))
            {
                _tetherHinted = true;
                Log.Warn("The phone has USB tethering on, but Windows doesn't see it. Unplug the cable and plug it back in, or turn tethering off and on.");
                Toast(Loc.T("Windows doesn't see the phone's USB tethering. Unplug the cable and plug it back in."), false);
            }
        }
        else { _tetherHinted = false; _tetherMissingSince = null; }

        // Back on the cable after it was pulled out, with protection on and no connection: the phone often comes back in file transfer
        // or charging mode. USB tethering is turned on as Turn on USB tethering does, once per time the phone left (no loop)
        if (info?.Ready == true && _last != null)
        {
            if (_last.Candidate != null || (_last.Adapters?.Any(a => a.IsPhone && a.Up && a.LocalIp != null) ?? false)) _phoneLeftAdb = false;
            else if (TetherAfterCable(_phoneLeftAdb, _protOn, _s.NoPhone, PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi), PhoneWifiOn,
                         IpChanging || TetherBusy || _command != null || _setupBusy != null || SetupPane.Visibility == Visibility.Visible)
                     && !await Adb.TetheringOn(_adb, info.Serial))
            {
                _phoneLeftAdb = false;   // asked once: a phone that doesn't take it isn't asked again until it leaves and comes back
                _ = TetherOnAfterCable();
            }
        }

        // Compared with the last change handled here, not with _phone before this read: Phone setup's own reads
        // (ReadSetupState) also write _phone, and when they saw the Wi-Fi first this never blocked or dropped the trust
        if (PhoneWifiOn != _wifiHandled)
        {
            _wifiHandled = PhoneWifiOn;
            if (PhoneWifiOn) { if (PhoneWifiOnText(_phone.WifiSsid, _protOn, _s.NoPhone) is string t) Log.Warn(t); _verifiedKey = null; }
            else Log.Ok("The phone's Wi-Fi is off again. Checking the phone's IP before trusting it.");
            await SyncNow(force: true);
            if (!PhoneWifiOn) _ = RefreshPublicIps();
        }
    }

    /// <summary>The phone's Wi-Fi state the last refresh acted on.</summary>
    bool _wifiHandled;

    /// <summary>What the Log says when the phone's Wi-Fi comes on. Only protection on blocks anything; in No phone mode the phone's Wi-Fi doesn't matter.</summary>
    public static string PhoneWifiOnText(string ssid, bool protOn, bool noPhone)
    {
        if (noPhone) return null;
        var on = "The phone's Wi-Fi is on" + (ssid != null ? $" (connected to {ssid})" : "") + ".";
        return on + (protOn ? " Servers and CS2 blocked until it's off." : " Turn it off before you turn on protection.");
    }

    int? _usbProblem;
    int _wifiOnReads;

    /// <summary>A failed USB driver goes to the Log once (the vendor and the code only, never the device's serial).</summary>
    void NoteUsb(PhoneUsbState usb)
    {
        if (usb.Problem == _usbProblem) return;
        _usbProblem = usb.Problem;
        if (usb.Problem is int code) Log.Warn($"Windows sees the phone ({usb.Vendor}) but its USB driver failed (code {code}). Unplug it, use another USB port or cable, or restart the phone.");
        else Log.Info("The phone's USB driver works again.");
    }

    /// <summary>"Mobile data" check: the phone shares its data and not the home Wi-Fi.</summary>
    void UpdatePhoneCheck()
    {
        PhoneFirstRun();
        // Change IP only makes sense with the phone ready on ADB, or an iPhone connected (and not in the no phone mode).
        var iphone = _iphone && _phone?.Ready != true;
        ChangeIpBtn.IsEnabled = !IpChanging && ChangeIpReady;
        var drop = IpChangeDrops ? " " + Loc.T("If you are on a server, you will drop.") : "";
        ChangeIpBtn.ToolTip = _s.NoPhone ? Loc.T("Off in the no phone mode: pick another option under What goes through the phone.")
            : iphone ? Loc.T("Tells you when to turn Airplane Mode on and off on the iPhone, then shows the new IP.") + drop
            : Loc.T("Turns the phone's mobile data off and on to get a new IP from your carrier. Needs Phone setup done first.") + drop;
        UpdateRejoinBtn();
        UpdateDataCheck();
        UpdateNetAsk();
    }

    /// <summary>
    /// Change IP can run: the phone ready on ADB, or an iPhone whose connection is up, protected or still being checked (with
    /// protection off there is never a protected one). Never in No phone mode.
    /// </summary>
    public static bool CanChangeIp(bool noPhone, bool adbReady, bool iphone, bool iphoneUp) => !noPhone && (adbReady || iphone && iphoneUp);

    /// <summary>
    /// The one rule for "the phone can change its IP now": the Change IP button, Change IP & rejoin (RejoinEnabled) and the IP step
    /// of Next account on an iPhone (QuickChoice) follow it. With the account step the switch also needs ADB (SwitchChangesIp).
    /// </summary>
    bool ChangeIpReady => CanChangeIp(_s.NoPhone, _phone?.Ready == true, IphoneByHand, PhoneLink.Exit(_last) != null);

    /// <summary>The Mobile data row of Checks. While an IP change runs it says the data is off (or coming back), never green.</summary>
    void UpdateDataCheck()
    {
        // The phone's connection, protected or still being checked: on the hotspot the phone's Wi-Fi says nothing (PhoneLink.WifiOn)
        var egress = PhoneLink.Exit(_last);
        if (_changingData != null && !_s.NoPhone)
        {
            _cPhoneData.Ok = null;
            _cPhoneData.Waiting = false;
            _cPhoneData.Detail = _changingData;
        }
        else if (_s.NoPhone)
        {
            _cPhoneData.Ok = null;
            _cPhoneData.Waiting = false;
            _cPhoneData.Detail = Loc.T("Off: no phone mode");
        }
        // Through the hotspot the phone shares its data, unless it says its Wi-Fi is on a network: then it may share that one (the row below says so)
        else if (egress != null && egress.IsWifi && !PhoneWifiOn)
        {
            _cPhoneData.Ok = null;
            _cPhoneData.Waiting = false;
            _cPhoneData.Detail = Loc.T("Through the hotspot: the phone is already using its data");
        }
        else if (_phone?.Ready != true)
        {
            _cPhoneData.Ok = null;
            _cPhoneData.Waiting = false;
            _cPhoneData.Detail = _adb == null ? Loc.T("Needs Phone setup") : Loc.T("Phone not found (check the USB cable)");
        }
        else
        {
            var wifi = PhoneLink.WifiOn(_phone, egress?.IsWifi);
            (_cPhoneData.Ok, _cPhoneData.Waiting) = DataRow(wifi, _last?.KillSwitchOk == true, _last?.Unprotected == true);
            var detail = wifi ? Loc.T("Phone Wi-Fi is on") + (_phone.WifiSsid != null ? $" ({_phone.WifiSsid})" : "") : $"{_phone.Carrier} · {_phone.NetType}".Trim(' ', '·');
            _cPhoneData.Detail = _last?.Unprotected == true ? DataDetailOff(detail) : detail;
        }
    }

    /// <summary>
    /// The Mobile data row with the phone on ADB. Protection off: grey, and it doesn't count as needing you (red and amber only
    /// while protection is on, like the Phone connection row). Wi-Fi on with the block confirmed: blocked and safe (amber); with
    /// protection on and no block, a real risk (red).
    /// </summary>
    public static (bool? Ok, bool Waiting) DataRow(bool wifiOn, bool killSwitchOk, bool unprotected) =>
        unprotected ? (null, false) : wifiOn && killSwitchOk ? (null, true) : (!wifiOn, false);

    /// <summary>The Mobile data row with protection off: what the phone says, and that it isn't in use.</summary>
    public static string DataDetailOff(string detail) => (string.IsNullOrEmpty(detail) ? "" : detail + " · ") + Loc.T("not in use: protection is off");

    async void WifiOff_Click(object sender, RoutedEventArgs e)
    {
        if (_phone?.Ready != true) return;
        // Mid Change IP the data is off on purpose: turning the Wi-Fi off reads that as "data off" and turned it back on, cutting the change short
        if (IpChanging) { Toast(WifiBusyText, Tone.Warn); return; }
        // Two phones: the Wi-Fi of the one on USB debugging says nothing about the one sharing the connection
        if (await AdbPhoneNotTheConnection(PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi))) { SayAdbPhoneElsewhere("Turn off phone Wi-Fi"); return; }
        // The phone takes a few seconds to answer and to move to mobile data: the button says so until the IPs are read again
        await Working(sender, "Turning off…", async () =>
        {
            await TurnPhoneWifiOff();
            await Task.Delay(5000);
            await RefreshPhone();
            await RefreshPublicIps();
        });
    }

    async Task TurnPhoneWifiOff()
    {
        var serial = _phone?.Serial;
        // Read before Wi-Fi goes off: a phone with mobile data off would be left with no internet (Adb.PhoneNetSteps)
        var dataOn = await Adb.MobileDataOn(_adb, serial);
        var r = await Adb.DisableWifi(_adb, serial);
        if (r.Ok) { Log.Ok("Phone Wi-Fi turned off: tethering now uses mobile data."); Toast(Loc.T("Phone Wi-Fi turned off."), true); }
        else if (Adb.IsGone(r.Output)) { Log.Warn("Turning off the phone Wi-Fi: " + Adb.Gone); Toast(Loc.T(Adb.Gone), false); return; }
        else { Log.Warn("Turning off the phone Wi-Fi: " + r.Output); Toast(Loc.T("The phone refused. Turn off Wi-Fi manually."), false); }
        await TurnPhoneDataOn(serial, dataOn);
    }

    /// <summary>Mobile data on, unless the phone says it already is. Said in the Log only when the phone said it was off.</summary>
    async Task TurnPhoneDataOn(string serial, bool? dataOn)
    {
        if (!Adb.PhoneNetSteps(false, dataOn, false).DataOn) return;
        if (dataOn == false) Log.Warn("Mobile data is off on the phone: turning it on.");
        var r = await Adb.EnableData(_adb, serial);
        if (!r.Ok && dataOn == false) { Log.Warn("Turning on the phone's mobile data: " + r.Output); Toast(Loc.T("Turn on mobile data on the phone."), false); }
    }

    void SetPhone(Brush dot, string state, string detail)
    {
        PhoneDot.Fill = dot;
        PhoneState.Text = state;
        PhoneDetail.Text = detail;
        (RoutePhoneName.Text, RoutePhoneDetail.Text) = RoutePhone(_phone?.Ready == true ? _phone.Model : null, _iphone, detail);
        PhoneFirstRun();
    }

    /// <summary>
    /// The phone's column on Connection's route: its model on top and the rest of the line under it
    /// ("Pixel 8" / "o2 · 5G · 82%"); with no phone ready, "iPhone" or "No phone" and the whole line.
    /// </summary>
    public static (string Name, string Detail) RoutePhone(string model, bool iphone, string detail)
    {
        detail ??= "";
        if (!string.IsNullOrWhiteSpace(model))
            return (model, detail.StartsWith(model + " · ", StringComparison.Ordinal) ? detail[(model.Length + 3)..] : detail == model ? "" : detail);
        return (iphone ? "iPhone" : Loc.T("No phone"), detail);
    }

    /// <summary>
    /// Until a phone has been seen once, Phone setup is the one button to press: it goes first, as the only primary, and the single
    /// steps it does by itself (install ADB, USB tethering) stay hidden. After that the buttons are back as before.
    /// </summary>
    /// <summary>Turn on USB tethering only when it can work and isn't on yet.</summary>
    public static bool ShowTetherButton(bool firstRun, bool phoneReady, bool tethered) => !firstRun && phoneReady && !tethered;

    /// <summary>
    /// Phone setup is the blue button on the first run, and when protection is on and the phone is gone: Status leaves Change IP and
    /// rejoin grey then (StatusPrimary, fixFirst), so the fix is the one to press. With the phone's Wi-Fi on, Turn off phone Wi-Fi is.
    /// </summary>
    public static bool SetupPrimary(bool firstRun, bool phoneLost, bool phoneWifiOn) => firstRun || phoneLost && !phoneWifiOn;

    void PhoneFirstRun()
    {
        var first = !PhoneKnown && !_s.NoPhone;
        AdbInstallHost.Visibility = first ? Visibility.Collapsed : Visibility.Visible;
        // USB tethering can only be asked of a phone ADB sees: while it isn't found the button would only fail.
        // Not while the phone's tethering already carries the connection (it showed "Turn on USB tethering" next to "Ready to change IP")
        TetherHost.Visibility = ShowTetherButton(first, _phone?.Ready == true, _last?.Egress?.IsPhone == true || _last?.Candidate?.IsPhone == true) ? Visibility.Visible : Visibility.Collapsed;
        // Protection on and the phone gone (seen before, Wi-Fi off): Phone setup is the fix, so it is the one blue button then too
        // Blocked because the mobile data can't be confirmed counts too: Phone setup opens on USB debugging
        var lost = _protOn && !_s.NoPhone && _last != null && (PhoneLink.Exit(_last) == null || _last.Distrust == Distrust.Unconfirmed);
        PhoneSetupBtn.Style = (Style)FindResource(SetupPrimary(first, lost, PhoneWifiOn) ? "Primary" : typeof(Button));
        WifiOffBtn.Style = (Style)FindResource(first ? typeof(Button) : "Primary");
        var at = PhoneButtons.Children.IndexOf(PhoneSetupBtn);
        var want = first ? 0 : PhoneButtons.Children.Count - 1;
        if (at != want)
        {
            PhoneButtons.Children.Remove(PhoneSetupBtn);
            PhoneButtons.Children.Insert(want, PhoneSetupBtn);
        }
    }

    /// <summary>
    /// The first start: what's missing of Steam and CS2, each with what to do. Empty when both are there. The phone has its
    /// own first run (Phone setup goes first until a phone is seen), so it isn't asked here.
    /// </summary>
    public static List<string> StartProblems(bool steam, bool cs2)
    {
        var p = new List<string>();
        if (!steam) p.Add(Loc.T("Steam wasn't found on this PC. Accounts, Join and Rejoin need it: install Steam, log in, then open the app again."));
        else if (!cs2) p.Add(Loc.T("CS2 wasn't found in your Steam libraries. Install it in Steam. If it's on a drive Steam doesn't list, open CS2 once while the app is open and the app finds it."));
        return p;
    }

    async void FirstStartCheck()
    {
        var saved = _s.Cs2Path;
        var (steam, found) = await Task.Run(() =>
        {
            var installed = Steam.InstallDir() != null;
            return (installed, installed ? Steam.FindCs2(saved) : null);
        });
        if (NoteCs2(_s, found)) SaveSettings();
        var cs2 = found != null;
        var p = StartProblems(steam, cs2);
        if (p.Count == 0) { Log.Ok("First start: Steam and CS2 found."); return; }
        Log.Warn("First start: " + string.Join(" ", p.Select(Loc.En)));
        // No "the phone comes next": the two doors come next, and most people want Regions.
        // A question with something to do, not just OK: with Steam there, its button opens CS2's install in Steam
        var (ok, cancel) = StartProblemButtons(steam);
        if (await Ask(Loc.T("Before you start"), string.Join("\n\n", p), ok, cancel) && steam)
            try { Steam.OpenUrl(Cs2InstallUrl); }
            catch (Exception ex) { Log.Warn("First start: " + ex.Message); Toast(ex.Message, false); }
    }

    /// <summary>steam://install/730 opens Steam's install window for CS2 (app 730).</summary>
    public const string Cs2InstallUrl = "steam://install/730";

    /// <summary>The first start's buttons: with Steam, "Install CS2 in Steam" and Later; without it only OK (there's no Steam to open).</summary>
    public static (string Ok, string Cancel) StartProblemButtons(bool steam) =>
        steam ? (Loc.T("Install CS2 in Steam"), Loc.T("Later")) : (Loc.T("OK"), null);

    async void AdbInstall_Click(object sender, RoutedEventArgs e)
    {
        var ok = await Ask(Loc.T("Install phone tool (ADB)"), Loc.T("Download Google's official platform-tools (about 7 MB) from dl.google.com into the app's settings folder? You only need to do this once.") + MobileDataNote(), Loc.T("Download"));
        if (!ok) return;
        await InstallAdb(t => ProgressText.Text = t, showProgress: true);
    }

    /// <summary>Downloads ADB (you pressed Install, or opened Phone setup without it). True when it's installed.</summary>
    async Task<bool> InstallAdb(Action<string> report, bool showProgress, Action<double> percent = null)
    {
        AdbInstallBtn.IsEnabled = false;
        _adbError = null;
        if (showProgress) ShowProgress(Loc.T("Downloading the phone tool (ADB) from Google…"));
        try
        {
            _adb = await Adb.Download(new Progress<string>(report), percent == null ? null : new Progress<double>(percent));
            if (_adb != null) { Log.Ok("ADB installed at " + _adb); Toast(Loc.T(showProgress ? "ADB installed." : Texts.AdbInstalledToast), true); }
            else { _adbError = Loc.T("adb.exe was not found in it"); Toast(Loc.T("Downloaded, but adb.exe was not found."), Tone.Error); }
        }
        catch (Exception ex)
        {
            _adbError = AdbErrorText(ex);
            Log.Error("ADB download: " + ex.Message);
            if (showProgress) Toast(AdbDownloadErrorText(_adbError), Tone.Error);
        }
        finally { if (showProgress) HideProgress(); AdbInstallBtn.IsEnabled = true; await RefreshPhone(); }
        return _adb != null;
    }

    /// <summary>Why the last ADB download failed, short (Phone setup shows it in the row with Try again).</summary>
    string _adbError;

    /// <summary>The download's failure in a few words: no internet, too slow, or what the server said.</summary>
    public static string AdbErrorText(Exception ex) => ex switch
    {
        OperationCanceledException => Loc.T("it took too long"),   // the request's 3 minutes, or 30 s without a byte (Adb.DownloadStall)
        System.Net.Http.HttpRequestException { StatusCode: { } code } => Loc.F("Google answered {0}", (int)code),
        System.Net.Http.HttpRequestException => Loc.T("no connection to dl.google.com"),
        IOException => Loc.T("the file couldn't be saved"),
        _ => ex.GetType().Name,
    };

    /// <summary>Install phone tool (ADB) that failed: the short reason (<see cref="AdbErrorText"/>), then the way on.</summary>
    public static string AdbDownloadErrorText(string why) =>
        Loc.F("Couldn't download the phone tool: {0}. Check the internet and press Install phone tool (ADB) again.", why);

    /// <summary>Phone setup's own download of ADB: in the row, with the MB and a bar (with no progress, people left Phone setup here).</summary>
    async Task SetupInstallAdb(bool auto)
    {
        if (_setupBusy != null || _adb != null) return;
        _setupBusy = PhoneStep.NoAdbTool;
        _setupPercent = 0;
        // The dashboard's "pressed Install" (Setup_ clicks): also when Phone setup starts the download by itself
        Telemetry.Click("Setup_" + PhoneSetup.Key(PhoneStep.NoAdbTool));
        if (auto) { Telemetry.Count("adb_auto"); Log.Info("Phone setup: downloading the phone tool (ADB) from Google."); }
        void Busy(string text) { if (text != null) _setupBusyText = text; if (_setupState != null && SetupPane.Visibility == Visibility.Visible) ShowSetup(_setupState); }
        bool ok;
        try
        {
            Busy(Texts.AdbDownloading(0, null));
            ok = await InstallAdb(Busy, showProgress: false, percent: p => { _setupPercent = p; Busy(null); });
        }
        finally { _setupBusy = null; _setupBusyText = null; _setupPercent = null; }
        _adbFailed = ok ? null : _adbError ?? Loc.T("unknown error");
        Telemetry.Count(ok ? "adb_ok" : "adb_fail");
        await ReadSetupNow();
    }

    /// <summary>The last ADB download from Phone setup failed (the row says why and offers Try again); null after one that worked.</summary>
    string _adbFailed;
    double? _setupPercent;

    static string WifiBusyText => Loc.F("Still busy with {0}. {1} didn't start.", Loc.T("Change IP"), Loc.T("Turn off phone Wi-Fi"));
    static string TetherBusyText =>Loc.F("Still busy with {0}. {1} didn't start.", Loc.T("Change IP"), Loc.T("USB tethering"));
    static string ChangeIpTetherBusyText => Loc.F("Still busy with {0}. {1} didn't start.", Loc.T("USB tethering"), Loc.T("Change IP"));

    public static string TetherAgainText => Loc.T("USB tethering is already starting. Give it a moment.");

    /// <summary>
    /// USB tethering requests running now: the button, after the cable came back, the reset after no answer, Phone setup's step and
    /// Turn on protection. Change IP and the others wait while any runs. A count, not a yes/no: with two at once, the first to end
    /// cleared it while the other still ran.
    /// </summary>
    int _tetherRuns;
    bool TetherBusy => _tetherRuns > 0;

    /// <summary>A USB tethering request, counted as running until it ends (<see cref="TetherBusy"/>).</summary>
    async Task<T> Tethering<T>(Func<Task<T>> ask)
    {
        _tetherRuns++;
        try { return await ask(); }
        finally { _tetherRuns--; }
    }

    async void Tether_Click(object sender, RoutedEventArgs e) => await TetherClicked();

    async Task TetherClicked()
    {
        if (_phone?.Ready != true) { Toast(Loc.T("The phone has to be ready on ADB first."), false); return; }
        if (_demo) { Toast(Loc.F("USB tethering is on: Windows sees the phone as {0}.", "Ethernet 2"), true); return; }
        // Change IP asks for tethering itself: a second request resets the phone's USB link again and hid its progress
        if (IpChanging) { Toast(TetherBusyText, Tone.Warn); return; }
        // Being turned on already (by itself after the cable or no answer, Phone setup, Turn on protection): the same, a second request
        // resets the phone's USB link under the first. A note, not a warning: what was asked for is on its way
        if (TetherBusy) { Toast(TetherAgainText, Tone.Info); return; }
        TetherBtn.IsEnabled = false;
        ShowProgress(Loc.T("Turning on USB tethering…"));
        try
        {
            var (adapter, why) = await Tethering(() => TurnOnTethering(t => ProgressText.Text = t));
            if (adapter != null) Toast(Loc.F("USB tethering is on: Windows sees the phone as {0}.", adapter.Name), true);
            else Toast(why, false);
        }
        finally { HideProgress(); TetherBtn.IsEnabled = true; }
    }

    /// <summary>The phone was ready on ADB at least once in this session.</summary>
    bool _adbSeenReady;
    /// <summary>The phone left ADB since it last had a connection (the cable out): cleared once tethering is asked for, or it is connected.</summary>
    bool _phoneLeftAdb;

    /// <summary>
    /// The phone is back on ADB after it left (the cable out), with no phone connection: USB tethering goes on by itself only with
    /// protection on, not on the hotspot, not with the phone's Wi-Fi on (it would share the home Wi-Fi), and not while Change IP,
    /// another command or Phone setup is busy (those ask for it themselves). The caller checks the phone's tethering is off too.
    /// </summary>
    public static bool TetherAfterCable(bool phoneLeft, bool protOn, bool noPhone, bool hotspot, bool phoneWifiOn, bool busy) =>
        phoneLeft && protOn && !noPhone && !hotspot && !phoneWifiOn && !busy;

    /// <summary>What Turn on USB tethering does, started by the app once the phone is back on the cable (TetherAfterCable).</summary>
    async Task TetherOnAfterCable()
    {
        // Looked at again: the caller asked the phone whether tethering was on in between, and the button, a Change IP from the tray
        // or an automation could start meanwhile. Those ask for tethering themselves; a second request resets the phone's USB link.
        // Another command (a Join, a Log in, a test) doesn't ask for it: the phone counts as still to be turned on, for the next read
        if (IpChanging || TetherBusy) return;
        if (_command != null || _setupBusy != null) { _phoneLeftAdb = true; return; }
        TetherBtn.IsEnabled = false;
        try
        {
            Log.Info("The phone is back on the cable without USB tethering: turning it on, as Turn on USB tethering does.");
            ShowProgress(Loc.T("Turning on USB tethering…"));
            var (adapter, why) = await Tethering(() => TurnOnTethering(t => ProgressText.Text = t));
            if (adapter != null) Toast(Loc.F("USB tethering is on: Windows sees the phone as {0}.", adapter.Name), true);
            else Toast(why, false);
        }
        catch (Exception ex) { Log.Warn("Turning on USB tethering after the cable came back: " + ex.Message); }
        finally { if (!IpChanging) HideProgress(); TetherBtn.IsEnabled = true; }   // a Change IP started meanwhile keeps its progress
    }

    /// <summary>
    /// Asks the phone for USB tethering (rndis) and waits up to 30 s for Windows to add the phone's adapter. Returns that adapter,
    /// or null with what to do by hand. ADB stays connected on the phones tried (Android 15); if it drops, it comes back on its own.
    /// </summary>
    /// <param name="nothingThrough">Nothing came through the phone (Change IP's wait, or no answer after the cable dropped and came
    /// back): with Windows seeing it and the phone saying it's on, tethering is turned off and on (Adb.TetherAsk).</param>
    async Task<(Adapter Adapter, string Why)> TurnOnTethering(Action<string> report, bool nothingThrough = false, CancellationToken ct = default)
    {
        // Asking again while it's on resets the phone's USB link and drops the connection for up to a minute: only ask when Windows
        // doesn't see it. The phone has to say tethering is on too, so a USB modem or another phone isn't taken for this one.
        var on = Net.PickEgress(await Task.Run(Net.Scan), null, null);
        var step = Adb.TetherAsk(on != null, on != null && await Adb.TetheringOn(_adb, _phone?.Serial), nothingThrough);
        if (step == Adb.TetherStep.AlreadyOn)
        {
            Log.Info($"USB tethering is already on (Windows sees the phone as {on.Name}).");
            return (on, null);
        }
        // Changing the USB mode resets the phone's USB link, so adb often reports an error even when it worked (Android 15):
        // what counts is Windows seeing the phone below, not adb's answer.
        // The phone dropped on the way here (Change IP's airplane mode, a call): nothing to ask, and nothing to wait 30 s for
        if (!Adb.ValidSerial(_phone?.Serial)) return (null, Loc.T(Adb.Gone));
        if (ct.IsCancellationRequested || CommandCancelled) return (null, Loc.T("Cancelled."));
        _tetherAskedAt = DateTime.UtcNow;
        if (step == Adb.TetherStep.Reset)
        {
            // The adapter is there and the phone says it shares, but nothing came through: after a cable drop the phone can stay in
            // the mode without sharing, and asking for the same mode changes nothing
            Log.Info($"USB tethering is on (Windows sees the phone as {on.Name}), but nothing comes through it: turning it off and on on the phone.");
            var reset = await Adb.ResetUsbTether(_adb, _phone.Serial);
            Log.Info("USB tethering off and on: " + (reset.Ok ? "sent" : "sent (adb dropped while the phone switched its USB mode)"));
            await Pause(2000, ct);   // Windows takes the old adapter away first: the one seen below is the phone's new one
        }
        else
        {
            var r = await Adb.EnableUsbTether(_adb, _phone.Serial);
            Log.Info("USB tethering request: " + (r.Ok ? "sent" : "sent (adb dropped while the phone switched its USB mode)"));
        }
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TetherWait)
        {
            await Pause(1000, ct);
            if (CommandCancelled || ct.IsCancellationRequested) return (null, Loc.T("Cancelled."));
            report?.Invoke(Loc.F("Turning on USB tethering: waiting for Windows to see the phone ({0} s)…", (int)sw.Elapsed.TotalSeconds));
            var phone = Net.PickEgress(await Task.Run(Net.Scan), null, null);
            if (phone != null)
            {
                // The status line says it at the same moment as the Log: it stayed on "waiting for Windows…" through the sync below
                report?.Invoke(Loc.F("USB tethering is on: Windows sees the phone as {0}.", phone.Name));
                Log.Ok($"USB tethering is on: Windows sees the phone as {phone.Name} after {(int)sw.Elapsed.TotalSeconds} s.");
                await SyncNow(force: true);
                _ = RefreshPublicIps();
                return (phone, null);
            }
        }
        Log.Warn($"USB tethering: the phone took the request, but Windows didn't add its adapter within {TetherWait.TotalSeconds:0} s.");
        await SyncNow(force: true);
        return (null, Loc.F("Windows didn't see the phone's tethering within {0} s.", TetherWait.TotalSeconds.ToString("0")) + " " + PhoneSetup.Advice(PhoneStep.TetherOff));
    }

    /// <summary>Windows can take 20 s or more to add the phone's adapter after the USB mode changes.</summary>
    public static readonly TimeSpan TetherWait = TimeSpan.FromSeconds(30);
    DateTime _tetherAskedAt = DateTime.MinValue;

    /// <summary>
    /// "Tethering on, but Windows doesn't see it" is only said when it lasts: the phone has been missing for longer than Windows
    /// may take to add it, counted from the first check that missed it or from the app's last request, whichever came later.
    /// Tethering turned on in the phone's own settings, or a cable plugged back in, gets the same time as a request.
    /// </summary>
    public static bool TetherHintDue(DateTime askedAt, DateTime missingSince, DateTime now) =>
        now - (askedAt > missingSince ? askedAt : missingSince) > TetherWait;
    DateTime? _tetherMissingSince;

    // ------------------------------------------------------------ Phone setup

    async void PhoneHelp_Click(object sender, RoutedEventArgs e) => await RunPhoneSetup();

    /// <summary>A click on the phone in Connection's route (its name and its state) opens Phone setup, as the button on the right.</summary>
    async void RoutePhone_Click(object sender, MouseButtonEventArgs e) => await RunPhoneSetup();

    /// <summary>Demo only (development build): the panel with made-up steps.</summary>
    partial void DemoPhoneSetup();

    // ------------------------------------------------------------ The Phone setup panel (beta.10): steps that check themselves

    readonly System.Collections.ObjectModel.ObservableCollection<SetupStepRow> _setupRows = new();
    DispatcherTimer _setupTimer;
    PhoneSetupState _setupState;
    PhoneStep? _setupBusy;
    string _setupBusyText;
    bool _setupReading;
    string _setupFirstTodo;

    /// <summary>Opens the panel: every 2 s it reads the phone again and redraws the steps, until you close it.</summary>
    async Task RunPhoneSetup()
    {
        var wasOpen = SetupPane.Visibility == Visibility.Visible;
        PartWanted(AppPart.Phone, "Phone setup opened");   // before the setup reads the phone
        SetupSteps.ItemsSource = _setupRows;
        if (!wasOpen) ResetSetupAsk();
        if (!wasOpen) _focusBeforeSetup = Keyboard.FocusedElement;
        SetupPane.Visibility = Visibility.Visible;
        // The keyboard into the panel (the button that opened it is under the shade now): its first control, then Tab goes round
        // inside it and Esc closes it (MainWindow.Layers.cs)
        if (!wasOpen) _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (TopLayer() == SetupPane) FocusTopLayer(); }));
        if (_demo) { DemoPhoneSetup(); return; }
        if (wasOpen) return;
        Log.Info("Phone setup opened.");
        _hotspotAsked = false;   // Use the hotspot is asked again in each Phone setup
        _setupChoosing = _tetherFailed = _adbOfferShown = false;
        _setupFirstTodo = _setupLeft = _setupStepKey = null;
        if (_setupTimer == null)
        {
            _setupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _setupTimer.Tick += SetupTick;
            SetupPane.IsVisibleChanged += (_, _) => _setupTimer.IsEnabled = SetupPane.IsVisible;
        }
        _setupTimer.IsEnabled = SetupPane.IsVisible;
        await ReadSetupNow();
    }

    /// <summary>
    /// The automatic way downloads the phone tool by itself once the phone is on the cable and known (1.2.1: before, it started when
    /// Phone setup opened, for an iPhone or a charge-only cable too). Picking Set up automatic control is the yes. Not on mobile data
    /// (the row waits for Install) and not again after a failed one (Try again).
    /// </summary>
    async Task AutoInstallIfKnown(PhoneSetupState st)
    {
        if (_demo || st?.Path != SetupPath.Auto || _setupBusy != null) return;
        if (AutoInstallAdb(_adb != null, _adbFailed != null, MobileDataNote().Length > 0, st.Iphone, PhoneSetup.PhoneKnown(st))) await SetupInstallAdb(auto: true);
    }

    /// <summary>
    /// Phone setup downloads the phone tool by itself: missing, not failed already, not on mobile data, not for an iPhone (no ADB there),
    /// and only once the phone is plugged in and known (<paramref name="phoneKnown"/>, PhoneSetup.PhoneKnown).
    /// </summary>
    public static bool AutoInstallAdb(bool adbThere, bool failedBefore, bool onMobileData, bool iphone, bool phoneKnown) =>
        !adbThere && !failedBefore && !onMobileData && !iphone && phoneKnown;

    string _setupStepKey;
    DateTime _setupStepSince = DateTime.UtcNow;
    /// <summary>Demo only: how long the step to do now has been on screen, to capture the hints that come after a while.</summary>
    partial void DemoSetupSeconds(ref int seconds);

    async void SetupTick(object sender, EventArgs e) => await ReadSetupNow();

    async Task ReadSetupNow()
    {
        if (_setupReading || _setupBusy != null) return;
        _setupReading = true;
        PhoneSetupState st = null;
        try { ShowSetup(st = await ReadSetupState()); }
        catch (Exception ex) { Log.Warn("Phone setup: " + ex.Message); }
        finally { _setupReading = false; }
        if (st != null && SetupPane.IsVisible) await AutoInstallIfKnown(st);
    }

    /// <summary>Draws the steps from what was read. The summary says what to do now, or that the phone is ready.</summary>
    void ShowSetup(PhoneSetupState st)
    {
        _setupState = st;
        // 1.2.1: no way picked yet (or Choose another way): the three ways, and nothing else
        var choosing = st.Path == null;
        SetupChoose.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        SetupScroll.Visibility = SetupSummaryRow.Visibility = choosing ? Visibility.Collapsed : Visibility.Visible;
        SetupTitle.Text = Loc.T(choosing ? Texts.ChooseTitle : "Phone setup");
        if (choosing)
        {
            ShowChooser(st);
            SetupAsk.Visibility = SetupOffer.Visibility = Visibility.Collapsed;
            SetupFoot.Text = "";
            SetupCloseBtn.Content = Loc.T("Close setup");
            SetupCloseBtn.Style = (Style)FindResource("Btn");
            SetupTurnOnBtn.Visibility = Visibility.Collapsed;
            return;
        }
        var samsung = st.Usb.Vendor == "Samsung" || _phone?.Model?.StartsWith("SM-", StringComparison.OrdinalIgnoreCase) == true;
        var steps = PhoneSetup.Steps(st, samsung, _phone?.Model, _s.EgressSsid);
        var now = PhoneSetup.Current(steps);
        // The usage counts: where it stood when you opened it, and where it is now (counted when you close it).
        // The hotspot's Connection row has its own name there (CountKey), not USB tethering's
        _setupFirstTodo ??= PhoneSetup.CountKey(steps, st);
        _setupLeft = PhoneSetup.CountKey(steps, st);
        // How long the step to do now has been the one (the cable and Allow steps add what to try after a while), and USB debugging
        // turning on is said out loud: the person is looking at the phone, not at the PC
        var key = PhoneSetup.StepKey(steps);
        if (key != _setupStepKey)
        {
            if (!_demo && PhoneSetup.DebugJustOn(_setupStepKey, key)) { Log.Ok("USB debugging is on."); Toast(Texts.DebugSeenToast, true); }
            _setupStepKey = key;
            _setupStepSince = DateTime.UtcNow;
        }
        var seconds = (int)(DateTime.UtcNow - _setupStepSince).TotalSeconds;
        DemoSetupSeconds(ref seconds);
        var rows = steps.Select(i => new SetupStepRow(i, now, _setupBusy == i.Step ? _setupBusyText : null, _setupBusy == null,
            i == now ? PhoneSetup.LiveDetail(i, seconds, st.Iphone) : null, _setupBusy == i.Step ? _setupPercent : null)).ToList();
        // Only when something on screen changed: it is read every 2 s, and drawing the rows again took the keyboard off a step's
        // button (Install, Try again) and made a screen reader read the list again
        if (SetupRowsChanged(_setupRows.Select(r => r.Key), rows.Select(r => r.Key)))
        {
            var focused = (Keyboard.FocusedElement as Button)?.Content as string;
            var hadFocus = SetupSteps.IsKeyboardFocusWithin;
            _setupRows.Clear();
            foreach (var r in rows) _setupRows.Add(r);
            if (hadFocus) Dispatcher.BeginInvoke(() =>
            {
                // back on the button with the same words, else on the panel's first control
                var same = SetupButtons().FirstOrDefault(b => b.IsVisible && b.Content as string == focused);
                if (same != null) same.Focus(); else FocusTopLayer();
            }, DispatcherPriority.Loaded);
        }
        ShowSetupAsk(st, steps, now, seconds);
        ShowGuide(now?.Step == PhoneStep.NoUsbDebugging && _setupBusy == null && !st.SeenBefore ? st : null);
        var summary = SetupSummaryText(steps, now, st.Hotspot && !st.Iphone, _protOn, PhoneSetup.CableWithoutAdb(st));
        if (summary != SetupSummary.Text)
        {
            SetupSummary.Text = summary;
            // said out loud when it changes (it is set every 2 s): the person is looking at the phone, not at the list
            try { UIElementAutomationPeer.CreatePeerForElement(SetupSummary)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); } catch { }
        }
        SetupFoot.Text = _s.NoPhone ? Loc.T("You picked No phone under What goes through the phone, so the app isn't using the phone right now.")
            // On the hotspot with no home connection left: said, never changed by itself (Whole PC or USB is the person's choice)
            : now == null && st.Hotspot && st.HomeLost ? SetupNextText(_protOn, st.Iphone || st.AdbState == "device", _s.HotkeyRejoin) + "\n" + Loc.T(Texts.HotspotNoHome)
            : now == null ? SetupNextText(_protOn, st.Iphone || st.AdbState == "device", _s.HotkeyRejoin) + "\n" + Loc.T("If the game lags:") + " " + NetReport.Tips(_last?.Egress?.IsWifi == true)
            : Loc.T("Updates by itself. Do the highlighted step: the list moves on when it's done.");
        ShowAdbOffer(st, now == null);
        var (closeText, closePrimary, turnOn) = SetupEnd(now == null, _protOn, _s.NoPhone);
        SetupCloseBtn.Content = Loc.T(closeText);
        SetupCloseBtn.Style = (Style)FindResource(closePrimary ? "Primary" : "Btn");
        SetupTurnOnBtn.Visibility = turnOn ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The rows are drawn again only when what they show changed (each row's <see cref="SetupStepRow.Key"/>).</summary>
    public static bool SetupRowsChanged(IEnumerable<string> before, IEnumerable<string> now) => !before.SequenceEqual(now);

    /// <summary>The buttons of the steps on screen now.</summary>
    IEnumerable<Button> SetupButtons()
    {
        for (var i = 0; i < SetupSteps.Items.Count; i++)
            if (SetupSteps.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject row)
                foreach (var b in Kids<Button>(row)) yield return b;
    }

    static IEnumerable<T> Kids<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var k in Kids<T>(c)) yield return k;
        }
    }

    /// <summary>
    /// How Phone setup ends: nothing left to do with protection off gives Close setup and Turn on protection (the step that was
    /// missing after Done); with protection on, or in No phone, Done as before; a step still to do, Close setup. Never a bare
    /// "Close": that is the window's X, which closes the app.
    /// </summary>
    public static (string Close, bool ClosePrimary, bool TurnOn) SetupEnd(bool ready, bool protOn, bool noPhone) =>
        !ready ? ("Close setup", false, false)
        : !protOn && !noPhone ? ("Close setup", false, true)
        : ("Done", true, false);

    /// <summary>Phone setup's Turn on protection: closes the panel and turns it on as the Connection button does (with the CS2 question).</summary>
    async void SetupTurnOn_Click(object sender, RoutedEventArgs e)
    {
        SetupClose_Click(sender, e);
        if (_protOn || _s.NoPhone) return;   // read again: the 2 s refresh may have changed it
        await RunCommand(Loc.T("Turn on protection"), Loc.T("turning on…"), () => TurnProtectionOn(ask: true));
    }

    /// <summary>
    /// The line at the top of Phone setup: what is next, or that the phone is ready. On the hotspot the ADB rows only wait for
    /// Change IP, so nothing left to do there is ready too (it said "3 of 6 done" for good before).
    /// </summary>
    public static string SetupSummaryText(IReadOnlyList<PhoneSetup.SetupItem> steps, PhoneSetup.SetupItem now, bool hotspot, bool protOn, bool cableNoAdb = false)
    {
        var ok = steps.Count(i => i.State == PhoneSetup.StepState.Ok);
        if (now != null) return Loc.F("{0} of {1} done. Next: {2}.", ok, steps.Count, now.Title);
        if (steps.All(i => i.State == PhoneSetup.StepState.Ok)) return SetupReadyText(protOn);
        var protect = protOn ? "" : " " + Loc.T("Turn on protection so servers see its IP instead of your home IP.");
        // Over the cable with tethering on and no phone tool: ready to play, as on the hotspot (USB debugging only waits for Change IP)
        return hotspot ? Loc.T(Texts.HotspotReady) + protect : cableNoAdb ? Loc.T(Texts.CableReady) + protect : Loc.F("{0} of {1} done.", ok, steps.Count);
    }

    /// <summary>
    /// Phone setup's last words with nothing left to do: where to go next (CS2 and a server, after Turn on protection when it is
    /// off), and how to get a new IP when Change IP works here (the phone tool on, or an iPhone); the in-game key when one is set.
    /// </summary>
    public static string SetupNextText(bool protOn, bool canChangeIp, string hotkey)
    {
        var next = Loc.T(protOn ? Texts.SetupNextOn : Texts.SetupNextOff);
        if (!canChangeIp) return next;
        next += " " + Loc.T(Texts.SetupNextChangeIp);
        return string.IsNullOrWhiteSpace(hotkey) ? next : next + " " + Loc.F(Texts.SetupNextHotkey, hotkey);
    }

    /// <summary>Phone setup with every step done. With protection off servers still see the home IP, so it says what is left.</summary>
    public static string SetupReadyText(bool protOn) => protOn
        ? Loc.T("The phone is ready. The app checks its IP, then servers see it instead of your home IP.")
        : Loc.T("The phone is ready. Turn on protection so servers see its IP instead of your home IP.");

    /// <summary>A Phone setup step in the Log's words ("the USB cable step"), not its internal key ("nousb") alone.</summary>
    public static string SetupStepName(PhoneStep step) => step switch
    {
        PhoneStep.NoAdbTool or PhoneStep.AdbFailed => "phone tool (ADB)",
        PhoneStep.NoUsb => "USB cable",
        PhoneStep.UsbDriverError => "USB driver",
        PhoneStep.NoUsbDebugging => "USB debugging",
        PhoneStep.Unauthorized => "allow this PC",
        PhoneStep.Offline => "phone not answering",
        PhoneStep.TetherOff => "USB tethering",
        PhoneStep.WifiOn => "phone Wi-Fi",
        PhoneStep.PcOnPhone => "PC on the phone",
        _ => "last",
    };

    IInputElement _focusBeforeSetup;

    void SetupClose_Click(object sender, RoutedEventArgs e)
    {
        SetupPane.Visibility = Visibility.Collapsed;
        _setupTimer?.Stop();
        // The keyboard back to the button that opened it (Phone setup on Connection, the doors' button), or to the layer on top
        var back = _focusBeforeSetup as UIElement;
        _focusBeforeSetup = null;
        if (back is { IsVisible: true, Focusable: true, IsEnabled: true } && (TopLayer() is not { } top || top.IsAncestorOf(back))) Keyboard.Focus(back);
        else FocusTopLayer();
        if (_demo || _setupFirstTodo == null) return;
        CountSetupClosed();
        Log.Info("Phone setup closed" + (PhoneSetup.Current(PhoneSetup.Steps(_setupState ?? new PhoneSetupState())) is { } left ? " at the " + SetupStepName(left.Step) + " step (" + PhoneSetup.Key(left.Step) + ")." : ": the phone is ready."));
        _ = RefreshPhone();
    }

    string _setupLeft;

    /// <summary>
    /// Counts this opening of Phone setup once: the step when it opened and the step when it closed. Also at app exit with the panel
    /// still open (Telemetry.AtExit), which before lost the count.
    /// </summary>
    void CountSetupClosed()
    {
        if (_demo) return;
        foreach (var n in PhoneSetup.ClosedCounts(_setupFirstTodo, _setupLeft)) Telemetry.Count(n);
        _setupFirstTodo = _setupLeft = null;
    }

    /// <summary>
    /// Phone setup's hotspot question, once the Wi-Fi was read again: a question that opened meanwhile (a new account's Restart Steam?,
    /// an offer) is answered first, instead of being closed with a no.
    /// </summary>
    async Task<bool> AskHotspot(string ssid)
    {
        await OpenQuestionFirst();
        return await Ask(Loc.T("Phone hotspot"), HotspotAskText(NetShown(ssid)), Loc.T("It's the phone"));
    }

    /// <summary>The button of a step: the app does it, the row says what is happening, then the steps are read again.</summary>
    async void SetupAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SetupStepRow row) return;
        if (_demo) { Toast("Demo: " + row.Action + ".", true); return; }   // demo only: stays in English
        var step = row.Item.Step;
        // Use the hotspot needs nothing from the phone tool, so it works even while that downloads (its row is busy then).
        // 1.2.1: it is the hotspot way, from the cable row or USB tethering's
        if (row.Item.Quiet) { await PickSetupPath(SetupPath.Hotspot); return; }
        if (_setupBusy != null) return;
        // Install (on mobile data) and Try again: the download in the row, no second question (pressing it is the yes)
        if (step == PhoneStep.NoAdbTool) { await SetupInstallAdb(auto: false); return; }
        Telemetry.Click("Setup_" + PhoneSetup.CountKey(step, _setupState));   // Wi-Fi list and It's the phone are Setup_hotspot, not Setup_tetheroff
        string Busy(string text) { _setupBusyText = text; if (_setupState != null) ShowSetup(_setupState); return text; }
        _setupBusy = step;
        string why = null;
        var failed = false;
        try
        {
            switch (step)
            {
                case PhoneStep.UsbDriverError:
                    // Only the iPhone's rows have this button: Apple Devices brings its network driver
                    Busy(Loc.T("Opening Apple Devices in the Microsoft Store…"));
                    // Through Explorer, as the signed-in user (a link opened by this process is looked up with its admin rights)
                    if (ShellLaunch.OpenAsUser(PhoneSetup.AppleDevicesStoreUri, "", null) is string storeErr)
                    {
                        Log.Warn("Couldn't open the Microsoft Store: " + storeErr);
                        why = Loc.T("Couldn't open the Microsoft Store. Open it and install \"Apple Devices\" (by Apple).");
                        break;
                    }
                    Log.Info("Phone setup opened Apple Devices in the Microsoft Store, for the iPhone's network driver.");
                    Toast(Loc.T("In the Microsoft Store, press Get. When it's installed, unplug the iPhone and plug it in again."), true);
                    break;
                case PhoneStep.AdbFailed:
                    Busy(Loc.T("Starting the phone tool again…"));
                    _adb = Adb.Find();
                    break;
                // The phone offline in ADB: Try again restarts the tool's connection (once more than the automatic restart)
                case PhoneStep.Offline:
                    Busy(Loc.T("Starting the phone tool again…"));
                    if (_adb != null && await Adb.RestartServer(_adb, _phone) is { Ready: true } back) { _phone = back; Log.Ok("ADB sees the phone again."); }
                    break;
                // Only while the hotspot is still being joined: a cable plugged in meanwhile gives the row back to USB tethering
                // (on the hotspot way a charging cable changes nothing)
                case PhoneStep.TetherOff when _setupState != null && PhoneSetup.JoiningHotspot(_setupState):
                    if (_setupState.WifiJoined is not { } ssid) { OpenWifiList(); break; }
                    // Read again now (the last report can be 5 s old): the network must still be the one the row named
                    var wifi = HotspotJoined(await Task.Run(Net.Scan), _hotspotFrom, _hotspotFromGateway);
                    if (wifi?.Ssid != ssid) { why = Loc.T(Texts.HotspotMoved); break; }
                    // The same question as Connection > Phone > How the PC connects to the phone (the app can't tell a phone from a router)
                    if (!await AskHotspot(ssid)) break;
                    Busy(Loc.T("Using the phone's hotspot…"));
                    Telemetry.Count("phone_hotspot_ok");
                    await UseOffer(new ConnectionOffer(wifi.Id, ssid, null, true));
                    _hotspotAsked = false;
                    await Task.Delay(1500);
                    break;
                // A hotspot is picked and the PC isn't on it: the Wi-Fi list (the row turns green by itself once it is back)
                case PhoneStep.TetherOff when _setupState != null && PhoneSetup.HotspotAway(_setupState):
                    OpenWifiList();
                    break;
                case PhoneStep.TetherOff when _setupState?.Offer is { CanUse: true } offer:
                    Busy(Loc.T(offer.Ssid != null ? "Using the phone's hotspot…" : "Using the phone over USB…"));
                    await UseOffer(offer);
                    await Task.Delay(1500);
                    break;
                // The hotspot way before Wi-Fi list was pressed in this Phone setup: the list, and watch for the network it joins
                case PhoneStep.TetherOff when _setupState?.Path == SetupPath.Hotspot:
                    StartHotspot();
                    break;
                case PhoneStep.TetherOff when IpChanging:
                    why = TetherBusyText;
                    break;
                case PhoneStep.TetherOff when TetherBusy:
                    why = TetherAgainText;   // being turned on already (by itself, or Turn on protection): a second request resets it
                    break;
                case PhoneStep.TetherOff:
                    Busy(Loc.T("Turning on USB tethering…"));
                    // Change IP (the tray, an automation) waits for it, as for Turn on USB tethering
                    var (adapter, w) = await Tethering(() => TurnOnTethering(t => Busy(t)));
                    // The phone said no: the row says to do it in the phone's settings, with Try again (1.2.1)
                    _tetherFailed = adapter == null && !CommandCancelled;
                    if (adapter == null) why = w;
                    break;
                case PhoneStep.WifiOn when IpChanging:
                    why = WifiBusyText;
                    break;
                case PhoneStep.WifiOn:
                    if (await AdbPhoneNotTheConnection(PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi))) { why = AdbPhoneElsewhereText("Turn off phone Wi-Fi", Net.PhoneUsbIps?.Count > 0); break; }
                    Busy(Loc.T("Turning off the phone's Wi-Fi…"));
                    await TurnPhoneWifiOff();
                    await Task.Delay(3000);
                    await RefreshPhone();
                    break;
                case PhoneStep.PcOnPhone:
                    Busy(Loc.T("Keeping the rest of the PC on your home network…"));
                    if (!_s.KeepPcOffPhone)
                    {
                        _s.KeepPcOffPhone = true;
                        _uiLock = true;
                        try { KeepOffBox.IsChecked = true; } finally { _uiLock = false; }
                        SaveSettings();
                        Log.Info("Phone setup turned on Save mobile data, so the rest of the PC stays on the home network.");
                    }
                    await SyncNow(force: true);
                    await Task.Delay(1500);
                    break;
            }
        }
        catch (Exception ex) { Log.Error("Phone setup: " + ex.Message); why = SetupStepErrorText(ex.Message); failed = true; }
        finally { _setupBusy = null; _setupBusyText = null; }
        // a step that threw is an error (with Report a problem); the others are what to do next
        if (why != null) Toast(why, failed ? Tone.Error : Tone.Warn);
        await ReadSetupNow();
    }

    async Task<PhoneSetupState> ReadSetupState()
    {
        _adb ??= Adb.Find();
        var read = _adb == null ? null : await RecoverAdb(await Adb.Status(_adb, _phone));
        var info = _adb == null ? null : Adb.SteadyWifi(read, _phone, ref _wifiOnReads);
        if (info != null) _phone = info;
        var usb = info?.Ready == true ? PhoneUsbState.None : await Task.Run(PhoneUsb.Scan);
        // The phone's own addresses first: an adapter Windows names in a way the app doesn't know is still found by its gateway
        var phoneIps = info?.Ready == true ? await ReadPhoneAddresses(info.Serial) : null;
        var adapters = await Task.Run(Net.Scan);
        var phone = Net.PickEgress(adapters, _s.EgressAdapterId, _s.EgressSsid, out var linkProblem);
        var hotspot = PhoneLink.IsHotspot(_s.EgressSsid, phone?.IsWifi);
        var other = phone != null && PhoneLink.HasHome(adapters, phone);
        var mode = PhoneLink.EffectiveMode(_protOn, _s.Mode, _s.GameMode, Steam.Cs2Running);
        _appleOnUsb = info?.Ready != true && (PhoneUsb.IsIphone(usb) || PhoneUsb.IsIphone(phone));
        var iphone = NotePhoneKind(PhoneUsb.IphoneSeen(info?.Ready == true, usb, phone, _s.EgressSsid));
        var st = new PhoneSetupState
        {
            AdbTool = _adb != null,
            AdbState = _adb == null ? "none" : info?.State,
            Usb = usb,
            Hotspot = hotspot,
            Tethered = phone != null && !hotspot,
            WifiOn = PhoneLink.WifiOn(info, phone?.IsWifi),
            PcOnPhone = Guard.NeedsPcOffPhone(mode, true, Net.BestInterface(Net.PcProbeIp), phone?.Index ?? -1, other),
            Iphone = iphone,
            AppleDriver = !iphone || phone != null || await Task.Run(PhoneUsb.AppleNetDriver),
            Offer = iphone ? null : ConnectionOffer.Find(adapters, phoneIps, _s.EgressAdapterId, !string.IsNullOrEmpty(_s.EgressSsid), phone),
            AdbFailed = _adb == null ? _adbFailed : null,
            AdbWaits = _adb == null && MobileDataNote().Length > 0,
            PcWifi = adapters.Any(a => a.IsWifi),
            HotspotAsked = _hotspotAsked,
            WifiJoined = _hotspotAsked ? HotspotJoined(adapters, _hotspotFrom, _hotspotFromGateway)?.Ssid : null,
            WifiNameHidden = _hotspotAsked && HotspotNameHidden(adapters),
            HotspotProblem = PhoneSetup.HotspotProblemText(hotspot, phone != null, linkProblem, _s.EgressSsid),
            SeenBefore = _phoneSeenReady,
            HotspotDropsHome = PhoneSetup.HotspotDropsHome(adapters),
            HotspotElsewhere = hotspot && phone == null && WifiNow(adapters).Any(a => a.Ssid != null && a.Ssid != _s.EgressSsid),
            HomeLost = phone != null && !other,
            TetherFailed = _tetherFailed,
        };
        return st with { Path = PhoneSetup.PathFor(st, PhoneSetup.ParsePath(_s.PhoneSetupPath), _setupChoosing) };
    }

    // ------------------------------------------------------------ Phone setup's first screen: three ways (1.2.1)

    /// <summary>Choose another way was pressed: the first screen until a way is picked (in this Phone setup only).</summary>
    bool _setupChoosing;
    /// <summary>Turn on USB tethering didn't work in this Phone setup: the row says to do it by hand, with Try again.</summary>
    bool _tetherFailed;
    /// <summary>The offer of automatic control was counted in this Phone setup (once per opening).</summary>
    bool _adbOfferShown;

    /// <summary>
    /// The three ways. Automatic control is the recommended one, with the panel's one blue button; with an iPhone on the cable USB
    /// tethering is, and the automatic one says Android only. The hotspot is never greyed out: when it would drop the PC's home
    /// internet (one Wi-Fi, no cable to the router), an amber line under it says so before it is picked.
    /// </summary>
    void ShowChooser(PhoneSetupState st)
    {
        var iphone = st.Iphone;
        ChooseAutoCard.BorderBrush = iphone ? Ui.Line : Ui.Accent;
        ChooseUsbCard.BorderBrush = iphone ? Ui.Accent : Ui.Line;
        ChooseAutoRecommended.Visibility = iphone ? Visibility.Collapsed : Visibility.Visible;
        ChooseUsbRecommended.Visibility = iphone ? Visibility.Visible : Visibility.Collapsed;
        ChooseAutoBtn.Style = (Style)FindResource(iphone ? "Btn" : "Primary");
        ChooseUsbBtn.Style = (Style)FindResource(iphone ? "Primary" : "Btn");
        var (warn, noWifi) = ChooserHotspotNote(st.HotspotDropsHome, st.PcWifi);
        ChooseHotspotWarn.Text = warn == null ? "" : Loc.T(warn);
        ChooseHotspotWarn.Foreground = noWifi ? Ui.Faint : Ui.Warn;
        ChooseHotspotWarn.Visibility = warn == null ? Visibility.Collapsed : Visibility.Visible;
        ChooseHotspotBtn.IsEnabled = !noWifi;
    }

    /// <summary>
    /// The line under the hotspot on the first screen: none, the amber warning that the home internet may drop (the hotspot stays
    /// pickable: some people want the whole PC on mobile data), or, with no Wi-Fi at all, that it can't be used (the one case greyed out).
    /// </summary>
    public static (string Text, bool NoWifi) ChooserHotspotNote(bool dropsHome, bool pcWifi) =>
        !pcWifi ? (Texts.ChooseHotspotNoWifi, true) : dropsHome ? (Texts.ChooseHotspotOneWifi, false) : (null, false);

    async void ChooseAuto_Click(object sender, RoutedEventArgs e) => await PickSetupPath(SetupPath.Auto);
    async void ChooseUsb_Click(object sender, RoutedEventArgs e) => await PickSetupPath(SetupPath.Usb);
    async void ChooseHotspot_Click(object sender, RoutedEventArgs e) => await PickSetupPath(SetupPath.Hotspot);

    /// <summary>Continue without automatic control, on a row of the automatic way: the same phone, by USB tethering by hand.</summary>
    async void SetupSecond_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast("Demo: " + Texts.ContinueWithoutAuto + ".", true); return; }   // demo only: stays in English
        await PickSetupPath(SetupPath.Usb);
    }

    /// <summary>Choose another way, under Phone setup's summary: back to the three ways.</summary>
    void SetupChooseAnother_Click(object sender, RoutedEventArgs e)
    {
        _setupChoosing = true;
        if (_setupState != null) ShowSetup(_setupState with { Path = null });
    }

    /// <summary>
    /// A way picked: kept (Phone setup opens on it next time), said in the Log, and the steps read again. The hotspot opens Windows'
    /// Wi-Fi list at once, as Use the hotspot did. The automatic way downloads the phone tool once the phone is known (AutoInstallIfKnown).
    /// </summary>
    async Task PickSetupPath(SetupPath path)
    {
        _setupChoosing = false;
        if (!_demo)
        {
            _s.PhoneSetupPath = PhoneSetup.PathKey(path);
            SaveSettings();
            Log.Info("Phone setup: the " + PhoneSetup.PathKey(path) + " way.");
        }
        if (path == SetupPath.Hotspot) { if (!_demo) StartHotspot(); }
        else _hotspotAsked = false;
        if (_demo) { DemoPhoneSetup(); return; }
        if (_setupState != null) ShowSetup(_setupState with { Path = path, HotspotAsked = _hotspotAsked });
        await ReadSetupNow();
    }

    /// <summary>
    /// After the phone works by hand (an Android, no phone tool on it): automatic control offered under the steps, counted once per
    /// Phone setup, at most PhoneSetup.AdbOffersMax times, never again after No thanks (PhoneSetup.OfferAdb).
    /// </summary>
    void ShowAdbOffer(PhoneSetupState st, bool ready)
    {
        var manual = st.Path is SetupPath.Usb or SetupPath.Hotspot;
        if (!_adbOfferShown && ready && manual && (st.Tethered || st.Hotspot) && PhoneSetup.OfferAdb(st.Iphone, st.AdbState == "device", _s.AdbOffers, _s.AdbNoThanks))
        {
            _adbOfferShown = true;
            if (!_demo) { _s.AdbOffers++; SaveSettings(); }
        }
        SetupOffer.Visibility = _adbOfferShown && ready && manual && !_s.AdbNoThanks && !st.Iphone ? Visibility.Visible : Visibility.Collapsed;
    }

    async void AdbOfferYes_Click(object sender, RoutedEventArgs e) => await PickSetupPath(SetupPath.Auto);

    void AdbOfferNo_Click(object sender, RoutedEventArgs e)
    {
        if (!_demo) { _s.AdbNoThanks = true; SaveSettings(); Log.Info("Automatic control: No thanks (not offered again)."); }
        SetupOffer.Visibility = Visibility.Collapsed;
    }

    /// <summary>The phone was ready on ADB earlier in this session: when it drops, Phone setup says how to get it back, not how to plug it in.</summary>
    bool _phoneSeenReady;

    /// <summary>adb's server was already restarted for this drop (Adb.RestartWorth): once, until the phone is ready again.</summary>
    bool _adbRestarted;

    /// <summary>
    /// adb lost the phone (offline, or nothing listed while the cable is still there): its server is restarted once and the phone read
    /// again. The rest of the time the read comes back as it was.
    /// </summary>
    async Task<PhoneInfo> RecoverAdb(PhoneInfo info)
    {
        if (info?.Ready == true) { _phoneSeenReady = true; _adbRestarted = false; return info; }
        if (_adb == null || info == null || !Adb.RestartWorth(info.State, true, _phoneSeenReady, _adbRestarted, _changingIp)) return info;
        // The cable is still there when Windows sees the phone on USB or its tethering adapter is up
        var cable = info.State == "offline" || (await Task.Run(PhoneUsb.Scan)).Seen
            || (_last?.Adapters?.Any(a => a.IsPhone && !a.IsWifi && a.Up) ?? false);
        if (!Adb.RestartWorth(info.State, cable, _phoneSeenReady, _adbRestarted, _changingIp)) return info;
        _adbRestarted = true;
        Log.Info(info.State == "offline" ? "ADB shows the phone offline: restarting ADB once." : "ADB lost the phone, but it is still on the cable: restarting ADB once.");
        var again = await Adb.RestartServer(_adb, _phone);
        if (again?.Ready == true) { Log.Ok("ADB sees the phone again."); _phoneSeenReady = true; }
        else Log.Warn("ADB still doesn't see the phone after a restart. Phone setup says what to try.");
        return again ?? info;
    }

    // ------------------------------------------------------------ The phone's hotspot from Phone setup's cable step

    bool _hotspotAsked;
    string _hotspotFrom, _hotspotFromGateway;

    /// <summary>
    /// Use the hotspot: remember the Wi-Fi the PC is on now (its name, and its gateway for when Windows hides the name), so only a
    /// network it joins after this is offered; then open Windows' Wi-Fi list.
    /// </summary>
    void StartHotspot()
    {
        var now = WifiNow(_last?.Adapters ?? new()).FirstOrDefault();
        _hotspotAsked = true;
        _hotspotFrom = now?.Ssid;
        _hotspotFromGateway = now?.Gateway;
        Telemetry.Count("phone_hotspot_ask");
        Log.Info("Phone setup: Use the hotspot.");
        OpenWifiList();
        if (_setupState != null) ShowSetup(_setupState with { HotspotAsked = true });
    }

    /// <summary>The PC's connected Wi-Fi networks (up, with an address).</summary>
    static IEnumerable<Adapter> WifiNow(IEnumerable<Adapter> adapters) => adapters.Where(a => a.IsWifi && a.Up && a.LocalIp != null);

    /// <summary>
    /// The Wi-Fi network the PC joined after Use the hotspot (<paramref name="from"/> and <paramref name="fromGateway"/>: the one it
    /// was on then, null = none): another name and another gateway, so the home network a laptop was already on is never offered as
    /// the phone, not even when its name only shows later (Location turned on meanwhile).
    /// </summary>
    public static Adapter HotspotJoined(IEnumerable<Adapter> adapters, string from, string fromGateway = null) =>
        WifiNow(adapters).FirstOrDefault(a => a.Ssid != null && !string.Equals(a.Ssid, from, StringComparison.Ordinal)
            && (fromGateway == null || !string.Equals(a.Gateway, fromGateway, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The PC is on a Wi-Fi network whose name Windows hides (Location off): it can't be confirmed as the phone.</summary>
    public static bool HotspotNameHidden(IEnumerable<Adapter> adapters) => WifiNow(adapters).Any(a => a.Ssid == null && a.SsidUnknown);

    /// <summary>Windows' list of Wi-Fi networks, then its Settings page if the list can't be opened.</summary>
    public static readonly string[] WifiListLinks = { "ms-availablenetworks:", "ms-settings:network-wifi" };

    /// <summary>
    /// Opens the first of <paramref name="links"/> that <paramref name="open"/> takes (it gives null when it opened, else why not,
    /// as ShellLaunch.OpenAsUser does). False when none opened: the caller says how to get there by hand.
    /// </summary>
    public static bool OpenFirst(IEnumerable<string> links, Func<string, string> open, Action<string, string> failed = null)
    {
        foreach (var link in links)
        {
            if (open(link) is not string why) return true;
            failed?.Invoke(link, why);
        }
        return false;
    }

    /// <summary>
    /// Windows' Wi-Fi list. Through Explorer, as the signed-in user, like every other link the app opens: this process runs
    /// as admin, and a link it opens itself is looked up in the user's own registry (HKCU), which any program can write.
    /// </summary>
    void OpenWifiList()
    {
        if (OpenFirst(WifiListLinks, link => ShellLaunch.OpenAsUser(link, "", null), (link, why) => Log.Warn($"Couldn't open {link}: {why}"))) return;
        Toast(Loc.T("Open the Wi-Fi list from the network icon on the taskbar and connect to the phone's hotspot."), false);
    }

    List<Adb.PhoneAddress> _phoneAddrs;
    DateTime _phoneAddrsAt = DateTime.MinValue;
    (string Owner, bool Ok) _adbOwner;

    /// <summary>The program on adb's port is the app's adb or Google's (<see cref="AdbPort.Trusted"/>); the signature is read once per program.</summary>
    bool AdbServerTrusted()
    {
        var owner = AdbPort.Owner();
        if (owner != null && string.Equals(owner, _adbOwner.Owner, StringComparison.OrdinalIgnoreCase)) return _adbOwner.Ok;
        var ok = AdbPort.Trusted(owner, _adb);
        _adbOwner = (owner, ok);
        if (!ok) Log.WarnOnce("adb-port", owner == null
            ? "The phone tool's port had no program the app could read, so the phone's USB address isn't used to find its adapter."
            : "Another program (" + Path.GetFileName(owner) + ") answers on the phone tool's port, so the phone's USB address isn't used to find its adapter.");
        return ok;
    }

    /// <summary>
    /// The phone's sharing addresses over ADB, read again at most every 5 s; the USB ones go to Net.Scan, so the phone's adapter is
    /// found whatever Windows calls it.
    /// </summary>
    async Task<List<Adb.PhoneAddress>> ReadPhoneAddresses(string serial)
    {
        if (_adb == null || serial == null) return _phoneAddrs;
        if (_phoneAddrs != null && DateTime.UtcNow - _phoneAddrsAt < TimeSpan.FromSeconds(5)) return _phoneAddrs;
        _phoneAddrsAt = DateTime.UtcNow;
        try
        {
            // A read that failed (an adb error, a timeout) says nothing: the phone's addresses and tethering stay as they were, as the
            // Wi-Fi does (Adb.SteadyWifi). Taken as "none", it moved the PC's way out and blocked the game until the next read
            var list = await Adb.SharingAddresses(_adb, serial);
            if (list == null) return _phoneAddrs;
            var usb = list.Where(a => !a.Wifi).Select(a => a.Ip).ToList();
            // Only answers from the app's adb (or Google's) mark an adapter as the phone's: another program listening on adb's port
            // could name the home router as the phone's address and have the home connection taken for the phone
            if (usb.Count > 0 && !await Task.Run(AdbServerTrusted)) usb.Clear();
            if (!usb.ToHashSet().SetEquals(Net.PhoneUsbIps)) Net.SetPhoneUsbIps(usb);
            // No USB address listed: whether the phone says USB tethering is on (PhoneLink.AdbPhoneIsExit); not read, as it was
            if ((usb.Count > 0 ? true : await Adb.TetherState(_adb, serial)) is bool tether) _phoneTetherOn = tether;
            _phoneAddrs = list;
        }
        catch (Exception ex) { Log.Warn("Could not read the phone's addresses: " + ex.Message); }
        return _phoneAddrs;
    }

    /// <summary>Phone setup's "Use it": the connection the PC already has from the phone (its hotspot, or the USB cable when pinned elsewhere).</summary>
    async Task UseOffer(ConnectionOffer offer)
    {
        _s.EgressAdapterId = offer.AdapterId;
        _s.EgressSsid = offer.Ssid;
        _distrust = false;
        SaveSettings();
        EgressCombo.Tag = null;
        Log.Info(offer.Ssid != null ? $"Phone connection: hotspot \"{offer.Ssid}\" (Phone setup saw the PC on it)." : "Phone connection: phone over USB (automatic).");
        await SyncNow(force: true);
        _ = RefreshPublicIps();
    }

    async void ChangeIp_Click(object sender, RoutedEventArgs e) => await RunCommand(Loc.T("Change IP"), Loc.T("starting…"), () => ChangeIp(confirm: true));

    /// <summary>The carrier kept the same IP. Airplane mode is suggested only where it would be new: not already the method, never on the hotspot.</summary>
    public static string SameIpToast(bool airplane, bool hotspot) =>
        Loc.T("The carrier kept giving the same IP.") + " " + (airplane || hotspot ? Loc.T("Wait a few minutes and try again.") : Loc.T("Try Airplane mode in Connection > Page settings > Change IP > Method, or wait a few minutes."));

    /// <summary>Cycles the phone's data until the carrier gives a new IP. True if the IP really changed (and isn't the home IP).</summary>
    /// <summary>
    /// The phone's IP before a Change IP: the one shown, else the newest in the history (the phone's IP hadn't answered yet). With
    /// none, the carrier giving back the same IP counted as a new one.
    /// </summary>
    public static string IpBeforeChange(string shown, string newestInHistory) => shown ?? newestInHistory;

    /// <summary>
    /// The phone on ADB isn't the one the PC's connection comes from (PhoneLink.AdbPhoneElsewhere). When the last read says so, its
    /// addresses are read again first (they are read every 10 s or so), so a phone that just turned on tethering isn't refused.
    /// </summary>
    async Task<bool> AdbPhoneNotTheConnection(bool hotspot)
    {
        if (hotspot || _phone?.Ready != true || !AdbPhoneElsewhere()) return false;
        _phoneAddrsAt = DateTime.MinValue;
        await ReadPhoneAddresses(_phone.Serial);
        if (!AdbPhoneElsewhere()) return false;
        // The connection's gateway is the last report's, up to 5 s old: Android 11 and later give tethering a new subnet each time it
        // comes back (the PC waking, the cable, the reset after no answer). Windows' adapters are read again too before saying no
        var exit = Net.PickEgress(await Task.Run(_scanNow ?? Net.Scan), _s.EgressAdapterId, _s.EgressSsid);
        return PhoneLink.AdbPhoneElsewhere(exit, Net.PhoneUsbIps, _phoneTetherOn);
    }

    /// <summary>Tests only: Windows' adapters, instead of this PC's (<see cref="AdbPhoneNotTheConnection"/>).</summary>
    Func<List<Adapter>> _scanNow = null;

    bool AdbPhoneElsewhere() => PhoneLink.AdbPhoneElsewhere(PhoneLink.Exit(_last), Net.PhoneUsbIps, _phoneTetherOn);

    /// <summary>Change IP or Turn off phone Wi-Fi refused for <see cref="AdbPhoneNotTheConnection"/>: the Log and a toast (<paramref name="action"/> in English).</summary>
    void SayAdbPhoneElsewhere(string action)
    {
        Log.Warn($"{action} didn't start: the phone on ADB isn't the one sharing the PC's connection (another phone or a USB adapter is), so nothing was sent to it.");
        Toast(AdbPhoneElsewhereText(action, Net.PhoneUsbIps?.Count > 0), Tone.Warn);
    }

    /// <summary>What to do when the phone on USB debugging isn't the one sharing the connection (<paramref name="action"/>: the button, in English).</summary>
    /// <param name="shares">That phone shares its internet over USB too, and the PC uses another connection: sharing it again changes nothing.</param>
    public static string AdbPhoneElsewhereText(string action, bool shares)
    {
        var what = action == "Change IP" ? Loc.T("Couldn't change IP") : Loc.T("Couldn't turn off the phone's Wi-Fi");
        return shares
            ? Loc.F("{0}: the phone with USB debugging isn't the one giving this PC internet. Use one phone for both.", what)
            : Loc.F("{0}: the phone connected for USB debugging isn't sharing its internet with this PC. Turn on its USB tethering or hotspot, then try again.", what);
    }

    async Task<bool> ChangeIp(bool confirm)
    {
        if (IpChanging) return false;
        // USB tethering being turned on (the button, or by itself once the cable is back): Change IP asks for it again, which resets
        // the phone's USB link under the first request
        if (TetherBusy) { Toast(ChangeIpTetherBusyText, Tone.Warn); return false; }
        if (_demo) { Toast("Demo: IP changed.", true); return false; }   // demo only: stays in English
        PartWanted(AppPart.Phone, "Change IP");   // from the tray or a hotkey with the phone part off
        if (_s.NoPhone) { Toast(Loc.T("No phone mode: there is no IP to change. Pick another option under What goes through the phone."), false); return false; }
        // beta.11: an iPhone has no ADB: the change is guided (you toggle Airplane Mode, the app waits and measures)
        if (_iphone && _phone?.Ready != true) return await IphoneChangeIp();
        // USB tethering, or the phone's hotspot (saved by name) with the cable plugged in only for ADB.
        // With protection off there is no egress in the report: the saved hotspot name decides, as Phone setup does
        var hotspot = PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi);
        if (_last?.Egress != null && !_last.Egress.IsPhone && !hotspot)
        {
            Toast(Loc.T("The chosen connection is not a phone: the Change IP button only works with a phone over ADB (USB tethering, or its hotspot with the cable plugged in)."), false);
            return false;
        }
        if (_adb == null || _phone?.Ready != true)
        {
            Toast(_adb == null ? Loc.T("Install the phone tool first (button under Phone).") : Loc.T("The phone is not ready on ADB. See \"Phone setup\"."), false);
            return false;
        }
        // Two phones: the one on USB debugging only charging, another sharing the connection. Its data would go off and on, not this one's
        if (await AdbPhoneNotTheConnection(hotspot)) { SayAdbPhoneElsewhere("Change IP"); return false; }
        // With protection off CS2 is on the home connection and doesn't drop, unless the whole PC is on the phone
        if (confirm && Steam.Cs2Running && IpChangeDrops && !await Ask(Loc.T("CS2 is open"), Loc.T("If you are on a server, you will be disconnected when the IP changes. Continue?"), Loc.T("Change IP"))) return false;
        // The phone's addresses and the question above are waited for: another Change IP (the hotkey again, an automation) or a
        // USB tethering request may have started meanwhile
        if (IpChanging) return false;
        if (TetherBusy) { Toast(ChangeIpTetherBusyText, Tone.Warn); return false; }

        // Cancel in the top bar stops it at any step (CancelWhile): the phone's data is turned back on, protection stays as it is
        var ct = _commandCts?.Token ?? CancellationToken.None;
        // Started on a connection that came back from a drop with nothing through it since (checked before trust goes below)
        var staleTether = TetherStale(_droppedSinceAnswer, _noAnswerSince != null, hotspot);
        (string Ip, string Range, bool SameRange)? newIp = null;   // a new IP came: checked through the phone before it turns green
        var steamCut = false;   // an IP came back: Steam's old connections are cut once Valve's blocks are back on the phone (finally)
        (_ipChangeStartAt, _ipChangeEndAt) = (DateTime.Now, null);   // a timeout CS2 writes just after the change is the change's (LostToOwnChange)
        _changingIp = true;
        ShowCancel();
        // Everything after the flag runs inside the try: an error in the sync below would leave "Still busy with Change IP" until the app restarts
        try
        {
            _ipChangeQuiet = true;   // until the new IP is checked and synced (finally): the drop is on purpose
            if (_command != null) Step(_commandStep ?? "");   // the pill says the command alone from here (PillText)
            (_changeCut, _changeCutFrom) = (false, null);   // a new change says its own result
            // Protection off: the phone's IP changes all the same (servers see it once protection is on). The new IP isn't known yet: untrusted (servers and CS2 blocked) until it is measured again.
            _verifiedKey = null;
            await SyncNow(force: true);
            ChangeIpBtn.IsEnabled = false;
            RejoinBtn.IsEnabled = false;
            ChangeIpBtn.Content = Loc.T("Changing…");
            var method = _s.ChangeMethod == "airplane" ? Adb.Method.Airplane : Adb.Method.MobileData;
            var first = IpBeforeChange(_egressPublic, _history.FirstOrDefault()?.Ip);
            string got = null;
            var goodRetries = 0;
            var tries = 0;
            QualityLevel? measured = null;
            var took = Stopwatch.StartNew();   // for the stats: how long, how many attempts, the quality (Telemetry.IpChange)
            _ipChangedAt = DateTime.Now.AddTicks(-(DateTime.Now.Ticks % TimeSpan.TicksPerSecond));
            Diag.Write("change-ip", new { from = first });
            // On the hotspot the phone's Wi-Fi is left alone: on some phones turning it off also stops the hotspot.
            // Not PhoneLink.WifiOn on purpose: Wi-Fi on with no network also goes off, or the phone may join the home Wi-Fi while its data is off.
            if (_phone?.WifiOn == true && !hotspot)   // the phone can be gone by now (a read after the awaits above)
            {
                ShowProgress(Loc.T("The phone's Wi-Fi is on: turning it off to use mobile data…"));
                await TurnPhoneWifiOff();
                await Pause(3000, ct);
            }
            var off = Math.Clamp(_s.OffSeconds, 1, 60);
            _ipCheckSeen = null;   // no IP check of this change yet (TetherForChangeIp)
            var (earlier, banned) = (_history.Select(h => h.Ip).ToList(), BannedIps());   // for the new IP's range (IpRangeRule)
            var run = await IpChangeRun.Run(new(method, _s.MaxAttempts, _s.OffSeconds, hotspot, first, earlier, _s.RequireNew16, _s.RequireGoodLink, staleTether, banned),
                new IpChangeRun.Ops
                {
                    // On the hotspot airplane mode is never used, not even as the fallback where "svc data" is missing: it drops the hotspot
                    Cycle = (how, c) => Adb.Cycle(_adb, _phone?.Serial, how, off, allowAirplane: !hotspot, ct: c),
                    WaitIp = WaitForEgressIp,
                    TetherAt = TetherForChangeIp,
                    Measure = MeasureNewLink,
                    Progress = ShowProgress,
                    Info = Log.Info,
                }, ct);
            (got, tries, goodRetries, measured) = (run.Got, run.Tries, run.GoodRetries, run.Measured);
            if (run.Error != null)
            {
                Log.Error(run.Error);
                // The phone left while its data was off: the "on" waits for it (ResendPendingOn). The Log says how this change ended,
                // and the first IP through the phone afterwards says what it came back with (RefreshPublicIpsCore)
                if (Adb.PendingOn is { } left)
                {
                    (_changeCut, _changeCutFrom) = (true, first);
                    Log.Warn(ChangeCutText(left.On));
                    ToastKind(NoticeKind.PhoneData, CycleErrorText(run.Error, hotspot), Tone.Error);
                }
                else Toast(CycleErrorText(run.Error, hotspot), Tone.Error);
                return false;
            }
            // Cancelled before a new IP came: nothing else is done. A new IP that came all the same counts as changed, below.
            if (ChangeStopped(run.Cancelled, got, first))
            {
                Log.Info($"Change IP cancelled after {Fmt.CountEn(tries, "attempt", "attempts")}: the phone's data is on, protection is as it was.");
                Toast(Loc.T("Change IP stopped. Protection is as it was."), Tone.Info);
                return false;
            }

            // Not cut here: Valve's blocks are off the phone until the new IP is checked, and Steam reconnected through the home network
            steamCut = got != null;
            if (got != null && got != first && got != (_homePublic ?? _s.LastHomeIp))
                Telemetry.IpChange(ByAirplane(method, hotspot), took.Elapsed, tries, measured, goodRetries);
            Diag.Write("ip-changed", new { from = first, to = got });
            var home = _homePublic ?? _s.LastHomeIp;
            if (got != null && got == home)
            {
                _distrust = true;
                Telemetry.Count("ip_home_back");
                Toast(HomeBackText(_protOn), Tone.Error);
            }
            else if (got != null && first == null)
            {
                var range = RangeNote(got, first, IpRangeRule.Of(got, first, banned, earlier), _s.RequireNew16, out var sameRange);
                _egressPublic = got;
                _egressInfo = await PhoneIpInfo(got);
                AddHistory(got, _egressInfo, "trocado", _ipChangedAt);
                ResetQuality();
                Log.Ok($"Mobile data back on: {got} (the IP before wasn't known, so it can't be compared). {Loc.En(range)}");
                newIp = (got, range, sameRange);   // green and said once it is checked through the phone (finally)
                return true;
            }
            else if (got != null && got != first)
            {
                var range = RangeNote(got, first, IpRangeRule.Of(got, first, banned, earlier), _s.RequireNew16, out var sameRange);
                _egressPublic = got;
                _egressInfo = await PhoneIpInfo(got);
                AddHistory(got, _egressInfo, "trocado", _ipChangedAt);
                ResetQuality();
                if (sameRange) Log.Warn($"IP changed: {first} → {got}. {Loc.En(range)}");
                else Log.Ok($"IP changed: {first} → {got}. {Loc.En(range)}");
                newIp = (got, range, sameRange);
                return true;
            }
            else if (got != null && got == first)
            {
                Telemetry.Count("ip_same");
                Toast(SameIpToast(method == Adb.Method.Airplane, hotspot), false);
            }
            else
            {
                Telemetry.Count("ip_no_network");
                Toast(Loc.T(NoNetworkBackText), false);
            }
            return false;
        }
        finally
        {
            _changingIp = false;
            ShowCancel();
            _ipChangeEndAt = DateTime.Now;
            ChangeIpBtn.Content = Loc.T("Change IP");
            UpdatePhoneCheck();
            // A new IP: "Checking new IP…" until the check through the phone; the same IP or a failure said their own way above
            if (newIp != null) ShowIpCheck();
            else HideProgress();
            ShowIps();
            try
            {
                await SyncNow(force: true);
                // Measures the new connection: only a confirmed IP that isn't the home one lifts the block.
                await RefreshPublicIps();
                await SyncNow();   // waits for the sync that trust started, so no report from before it raises the alarm
                if (CutSteamAfterChange(steamCut, _s.SteamOnEgress, _last?.SteamRoutesOk)) { ResetSteamAfterIpChange(); _steamCutAt = DateTime.Now; }
            }
            finally
            {
                _ipChangeQuiet = false;
                UpdatePhoneCheck();   // the button comes back once the new IP is checked, not before (IpChanging)
                if (newIp is var (ip, range, sameRange))
                {
                    HideProgress();
                    var verified = VerifiedPhoneIp() == ip;
                    if (verified) FlashNewIp();   // green only once the phone's IP is confirmed
                    Toast(NewIpText(ip, verified, _protOn) + (range.Length > 0 ? " " + range : ""), (verified || !_protOn) && !sameRange);
                }
            }
        }
    }

    /// <summary>The phone's IP once the check through the phone confirmed it (the same test the iPhone's change waits for), or null.</summary>
    string VerifiedPhoneIp() => _egressFailSince == null && _verifiedKey != null && _verifiedKey == _last?.CandidateKey ? _egressPublic : null;

    /// <summary>
    /// What a change that brought a new IP says once it is checked: verified through the phone, or not yet (then it stays grey and
    /// your servers stay blocked until it is). Protection off: the phone's IP changed, servers see it once protection is on.
    /// </summary>
    public static string NewIpText(string ip, bool verified, bool protOn) =>
        !protOn ? Loc.F("New IP: {0}.", ip) + " " + Loc.T("Protection is off: turn it on so servers see this IP.")
        : verified ? Loc.F("New IP verified: {0}.", ip)
        : Loc.F("New IP {0}, not confirmed through the phone yet: your servers stay blocked until it is.", ip);

    /// <summary>The stats' method of a Change IP: airplane mode as picked, but never on the hotspot (it goes with data off and on there).</summary>
    public static bool ByAirplane(Adb.Method picked, bool hotspot) => !hotspot && picked == Adb.Method.Airplane;

    /// <summary>The English error of Adb.Cycle, in the app's language for the toast (the Log keeps the English).</summary>
    /// <param name="hotspot">On the phone's hotspot the other method isn't there (airplane mode would turn the hotspot off): the cable is.</param>
    public static string CycleErrorText(string err, bool hotspot = false)
    {
        const string back = "Turned data off but could not turn it back on: ", hand = " (turn it on manually on the phone)";
        if (err == Adb.Gone) return Loc.T("The phone isn't connected any more (the cable or USB debugging dropped).");
        // The phone's own words (a java.lang.SecurityException) stay in the Log; the toast says what to try
        if (err.StartsWith(Adb.Refused, StringComparison.Ordinal)) return Loc.T(hotspot ? PhoneRefusedHotspotText : PhoneRefusedText);
        // Not adb's own words ("* daemon not running…"): what it means, and that the app finishes it when the phone is back (ResendPendingOn)
        if (err.StartsWith(back, StringComparison.Ordinal) && err.EndsWith(hand, StringComparison.Ordinal)) return Loc.T(DataStillOffText);
        return err;
    }

    /// <summary>Change IP with no mobile network back in time: what to check on the phone, then the button again.</summary>
    public const string NoNetworkBackText = "The phone had no mobile signal after the change. Check that airplane mode is off and mobile data is on, then press Change IP again.";

    /// <summary>Set while the phone tool's failure to start was already said in a toast.</summary>
    string _adbNoStartSaid;

    public const string AdbNoStartText ="Close other Android tools (Android Studio, scrcpy), then open Phone setup. Restarting the PC also helps.";

    /// <summary>A Phone setup step that threw: which way on, after what went wrong (it was "Something failed:" and the message).</summary>
    public static string SetupStepErrorText(string error) =>
        Loc.F("This step didn't finish: {0} Press its button again. If it fails again, unplug the phone and plug it back in.", EndSentence(error));

    public const string PhoneRefusedText ="The phone didn't allow the change. Pick the other method in Connection > Page settings > Change IP > Method, then press Change IP again.";

    public const string PhoneRefusedHotspotText = "The phone didn't allow turning its mobile data off, and on its hotspot the app can't use airplane mode (it would turn the hotspot off). Use USB tethering with the cable instead, or turn airplane mode on and off on the phone yourself.";

    public const string DataStillOffText ="The phone stopped answering while its data was off (or airplane mode on). The app turns it back on as soon as the phone answers again; if it doesn't, turn it on by hand on the phone.";

    /// <summary>A Change IP the cable cut while the phone's data was off: true until the IP it came back with is in the Log.</summary>
    bool _changeCut;
    /// <summary>The phone's IP before that change (null when it wasn't known).</summary>
    string _changeCutFrom;

    /// <summary>The Log's line for a Change IP that ended because the phone left with its data off (or airplane mode on).</summary>
    public static string ChangeCutText(string on) => on != null && on.Contains("airplane", StringComparison.Ordinal)
        ? "Change IP didn't finish: the phone left while airplane mode was on. The app turns it off as soon as the phone answers again."
        : "Change IP didn't finish: the phone left while its mobile data was off. The app turns it back on as soon as the phone answers again.";

    /// <summary>
    /// After a Change IP the cable cut, the first IP through the phone: what the Log says (a new IP, the same one, or the home IP) and
    /// whether it is good news. Null while there is nothing to say: no cut change, no answer yet, or another change running.
    /// </summary>
    public static (string Line, bool Ok)? ChangeCutBack(bool cut, string from, string ip, bool home, bool changing) =>
        !cut || ip == null || changing ? null
        : home ? ($"After the Change IP that didn't finish, the phone came back with your home IP ({ip}).", false)
        : from == null ? ($"After the Change IP that didn't finish, the phone came back with the IP {ip}.", true)
        : ip != from ? ($"After the Change IP that didn't finish, the phone came back with a new IP: {from} → {ip}.", true)
        : ($"After the Change IP that didn't finish, the phone came back with the same IP: {ip}.", false);

    /// <summary>The toast once the "on" that was left went through: it follows the one that said the data was still off.</summary>
    public static string PhoneBackText(string on) => on != null && on.Contains("airplane", StringComparison.Ordinal)
        ? Loc.T("The phone answers again: airplane mode is off.") : Loc.T("The phone answers again: its mobile data is on.");

    /// <summary>Change IP came back with the home IP: the phone shares the home Wi-Fi. Only protection on blocks your servers then.</summary>
    public static string HomeBackText(bool protOn) => protOn
        ? Loc.T("The phone came back with your home IP. Your servers stay blocked: turn off the phone's Wi-Fi.")
        : Loc.T("The phone came back with your home IP: it is sharing your Wi-Fi. Turn off the phone's Wi-Fi.");

    /// <summary>
    /// "Keep changing until the connection is good": 10 pings to the IP test address, only through the phone. Null when the test
    /// route isn't on the phone (the home connection would be measured instead), so nothing is decided on it.
    /// </summary>
    async Task<LinkQuality> MeasureNewLink(string ip, int attempt, int of, CancellationToken ct)
    {
        ShowProgress(Loc.F("Attempt {0}/{1}: checking the connection on {2}…", attempt, of, ip));
        await Pause(3000, ct);   // the first seconds after data comes back are always rough
        if (ct.IsCancellationRequested) return null;
        var egress = Net.PickEgress(await Task.Run(Net.Scan), _s.EgressAdapterId, _s.EgressSsid);
        if (egress != null && Net.BestInterface(Net.EchoIp) != egress.Index) await SyncNow(force: true);
        if (egress == null || Net.BestInterface(Net.EchoIp) != egress.Index)
        {
            Log.Info($"New IP {ip}: the connection check was skipped (the test route isn't on the phone right now).");
            return null;
        }
        return await Quality.Measure(Net.EchoIp, _phone?.Ready == true ? _phone.NetType : null, count: 10, ct: ct);
    }

    /// <summary>The IPs your accounts were banned on, for the range of a new one (IpRangeRule).</summary>
    List<string> BannedIps() =>
        IpRangeRule.BannedIps(AllAccounts.Where(a => a.Meta.ServerBans != null).SelectMany(a => a.Meta.ServerBans.Values), _history);

    /// <summary>
    /// What to know of the new IP's range (IpRangeRule, the rule the attempts used): the same as before the change, one with a ban of
    /// yours, or neither. <paramref name="warn"/>: a server may refuse it.
    /// </summary>
    public static string RangeNote(string ip, string before, IpRangeRule.Verdict verdict, bool keepsChanging, out bool warn)
    {
        warn = verdict != IpRangeRule.Verdict.New;
        var r = IpRange.Slash16(ip);
        if (r == null) return "";
        return verdict switch
        {
            IpRangeRule.Verdict.New => Loc.F("New range ({0}.x.x).", r),
            IpRangeRule.Verdict.SameAsBefore => Loc.F("Same range ({0}.x.x) as {1}.", r, before) + " " + (keepsChanging ? Loc.T("If the server banned that range, change again.")
                : Loc.T("If the server banned that range, change again or tick \"Keep changing until the IP is in a new range\" under Change IP.")),
            _ => Loc.F("Another range ({0}.x.x), but one of your accounts was banned on an IP in it. If a server refuses it, change again.", r),
        };
    }

    /// <summary>The new IP's ISP and country, asked through the phone and never through home (see Net.Lookup).</summary>
    async Task<Net.IpInfo> PhoneIpInfo(string ip)
    {
        var egress = Net.PickEgress(await Task.Run(Net.Scan), _s.EgressAdapterId, _s.EgressSsid);
        return await Net.Lookup(ip, egress?.Index ?? -1, egress?.LocalIp);
    }

    async Task<string> WaitForEgressIp(TimeSpan max, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await Pause(2500, ct);
        while (sw.Elapsed < max && !ct.IsCancellationRequested)
        {
            var adapters = await Task.Run(Net.Scan);
            var egress = Net.PickEgress(adapters, _s.EgressAdapterId, _s.EgressSsid);
            _ipCheckSeen = (0, null);   // Windows doesn't see the phone on this round
            if (egress != null)
            {
                // If the cable came back with another adapter, the IP-test route has to be rebuilt before asking.

                if (Net.BestInterface(Net.EchoIp) != egress.Index) await SyncNow(force: true);
                _ipCheckSeen = (Net.BestInterface(Net.EchoIp), egress.Index);   // where this ask goes (Net.EgressPublicIp reads the same)
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(6000);
                    var ip = await Net.EgressPublicIp(egress, cts.Token);
                    if (ip != null) return ip;
                }
                catch { }
            }
            await Pause(2000, ct);
        }
        return null;
    }

    /// <summary>
    /// Turning USB tethering off and on only helps when the IP check really went through the phone and nothing came back. When
    /// Windows sends the check through another connection (the route to it is missing, or a VPN takes it), the phone is fine: the
    /// reset changed nothing, ran on every attempt, and each one made the phone show up again as a storage device.
    /// </summary>
    public static bool TetherResetHelps(bool nothingThrough, int checkInterface, int? phoneInterface) =>
        nothingThrough && phoneInterface != null && checkInterface == phoneInterface;

    /// <summary>
    /// Where the last IP check of Change IP's attempt went, read when it was asked: Windows' interface for it and the phone's (null:
    /// Windows didn't see the phone). Null before the first wait of a Change IP, and again once the tethering step used it.
    /// </summary>
    (int Check, int? Phone)? _ipCheckSeen;

    /// <summary>
    /// What the tethering reset is decided on: the route the attempt's IP check really took, not the route now. If the route came
    /// back to the phone after the attempt, the check never went through the phone, so turning USB off and on wouldn't help.
    /// Read now only when nothing was asked yet (the reset before the first attempt, after a drop).
    /// </summary>
    public static (int Check, int? Phone) TetherSignal((int Check, int? Phone)? seenInAttempt, int checkNow, int? phoneNow) =>
        seenInAttempt ?? (checkNow, phoneNow);

    async Task<bool> TetherForChangeIp(bool again, int attempt, int of, CancellationToken c)
    {
        var phone = Net.PickEgress(await Task.Run(Net.Scan), _s.EgressAdapterId, _s.EgressSsid);
        var (check, phoneIndex) = TetherSignal(_ipCheckSeen, Net.BestInterface(Net.EchoIp), phone?.Index);
        _ipCheckSeen = null;
        var reset = TetherResetHelps(again, check, phoneIndex);
        // Said once it is decided: the progress and the Log say the same thing
        if (reset) ShowProgress(Loc.F("Attempt {0}/{1}: nothing comes through the phone's USB tethering: turning it off and on again…", attempt, of));
        if (again && !reset && phoneIndex != null)
            Log.Info("Change IP: Windows doesn't send the IP check through the phone (another connection or a VPN takes it), so USB tethering is left as it is.");
        return (await TurnOnTethering(ShowProgress, reset, c)).Adapter != null;
    }

    /// <summary>A wait that Cancel cuts short (it returns, it doesn't throw).</summary>
    static async Task Pause(int ms, CancellationToken ct)
    {
        try { await Task.Delay(ms, ct); } catch (OperationCanceledException) { }
    }

    /// <summary>
    /// The phone's adapter came back from a drop (<paramref name="droppedSinceAnswer"/>) and its IP hasn't answered since: the phone
    /// may still be in USB tethering mode with nothing going through, so Change IP turns tethering off and on first. Never on the hotspot.
    /// </summary>
    public static bool TetherStale(bool droppedSinceAnswer, bool noAnswer, bool hotspot) => droppedSinceAnswer && noAnswer && !hotspot;

    /// <summary>Change IP ends as cancelled: Cancel was pressed before a new IP came (one that came all the same counts as changed).</summary>
    public static bool ChangeStopped(bool cancelled, string got, string first) => cancelled && (got == null || got == first);
}

/// <summary>One line of the Phone setup panel: green done, red to do (the current one stands out), grey waiting for the one before.</summary>
public sealed class SetupStepRow
{
    /// <param name="live">The step to do now as it reads while it lasts (PhoneSetup.LiveDetail); null = its usual text.</param>
    /// <param name="percent">The download's progress (0 to 100) while the row's step runs one; null = no bar.</param>
    public SetupStepRow(PhoneSetup.SetupItem item, PhoneSetup.SetupItem now, string busy, bool idle, string live = null, double? percent = null)
    {
        Item = item; Current = item == now; Busy = busy; Idle = idle; Percent = percent;
        // beta.11: only the step to do now is open; the ones after it are only their title, in grey, until it is their turn
        _later = now != null && !Current && item.State != PhoneSetup.StepState.Ok;
        _shown = Current && live != null ? live : PhoneSetup.Shown(item, now);
    }
    public double? Percent { get; }
    public double PercentValue => Percent ?? 0;
    public Visibility PercentVisibility => Percent == null ? Visibility.Collapsed : Visibility.Visible;
    readonly bool _later;
    readonly string _shown;
    /// <summary>After the step to do now: grey, title only, no button.</summary>
    public bool Later => _later;
    public PhoneSetup.SetupItem Item { get; }
    public bool Current { get; }
    public string Busy { get; }
    public bool Idle { get; }
    public string Title => Item.Title;
    public string Detail => Busy ?? _shown;
    public Visibility DetailVisibility => Detail == null ? Visibility.Collapsed : Visibility.Visible;
    public string Action => Item.Action;
    public bool HasAction => Item.Action != null && Item.State == PhoneSetup.StepState.Todo && !_later;
    public bool HasMainAction => HasAction && !Item.Quiet;
    public string Second => Item.Second;
    /// <summary>Continue without automatic control: only on the step to do now (the rows after it are only their title).</summary>
    public bool HasSecond => Item.Second != null && Item.State == PhoneSetup.StepState.Todo && !_later;
    /// <summary>A second way (Use the hotspot) shows even while an earlier step is still to do (the phone tool downloading): it doesn't need it.</summary>
    public bool HasQuietAction => Item.Action != null && Item.Quiet && Item.State == PhoneSetup.StepState.Todo;
    /// <summary>Something went wrong on this step (the phone tool failed, a driver error, the phone not answering): the only red.</summary>
    public bool Failed => Item.State == PhoneSetup.StepState.Todo && PhoneSetup.IsFailure(Item);
    /// <summary>A step to do is amber (its mark a diamond), not red: red is only for a step that failed. Done is green, waiting grey.</summary>
    public Brush Brush => _later ? Ui.Faint : Item.State switch { PhoneSetup.StepState.Ok => Ui.Good, PhoneSetup.StepState.Todo => Failed && Busy == null ? Ui.Bad : Ui.Warn, _ => Ui.Faint };
    public Brush TitleBrush => _later || Item.State == PhoneSetup.StepState.Waiting ? Ui.Faint : Ui.Text;
    public Brush DetailBrush => Busy != null ? Ui.Warn : Current ? Ui.Text : Ui.Faint;
    /// <summary>The step to do now gets a faint band in its colour and a 2 px edge, so it is the first thing you see (the band alone was 1.2:1).</summary>
    public Brush RowBack => !Current ? Brushes.Transparent : Failed ? Ui.BadSoft : Ui.WarnSoft;
    public Visibility EdgeVisibility => Current ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>Everything the row shows, to tell whether it changed since the last read.</summary>
    public string Key => string.Join("\u001f", Item.Step, Item.State, Title, Detail, Action, Current, _later, Idle, Busy, Percent, Failed, HasQuietAction);
    /// <summary>What a screen reader says for the row: its title and where it stands ("USB cable, done").</summary>
    public string SpokenName => Title + ", " + Loc.T(Item.State == PhoneSetup.StepState.Ok ? "done" : Failed ? "failed" : Current ? "do this now" : "waiting");
}
