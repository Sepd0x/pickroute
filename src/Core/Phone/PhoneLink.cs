namespace SRT.Core;

/// <summary>
/// How the phone is connected, said in one place for the Guard, Status, Checks, Phone setup and Change IP: through its hotspot or
/// a cable, whether its own Wi-Fi may be carrying the home network, whether the PC has a home connection next to it, and the mode
/// protection is really in.
/// </summary>
public static class PhoneLink
{
    /// <summary>The phone's connection in a report: the protected one, or the one still being checked (null = none).</summary>
    public static Adapter Exit(GuardReport report) => report?.Egress ?? report?.Candidate;

    /// <summary>
    /// The phone is used through its hotspot: a hotspot name is saved (only ever saved for a Wi-Fi adapter) and the phone's
    /// connection, when there is one, is Wi-Fi. With protection off or no connection yet the saved name decides.
    /// </summary>
    public static bool IsHotspot(string egressSsid, bool? exitIsWifi) => !string.IsNullOrEmpty(egressSsid) && exitIsWifi != false;

    /// <summary>
    /// The phone's own Wi-Fi is on a network, so USB tethering may be sharing the home network instead of mobile data: the phone
    /// isn't trusted. Wi-Fi on but on no network doesn't count (some phones turn it on for a second or two to scan, and blocking
    /// then moved Steam and the whole PC off the phone and back); unknown (Android 10 and older) still counts. On the hotspot the PC
    /// is on the phone's own network (<paramref name="exitIsWifi"/>): only a Wi-Fi the phone says it is connected to counts, since a
    /// phone that keeps its Wi-Fi on a network while its hotspot is on can share that network instead of mobile data.
    /// </summary>
    public static bool WifiOn(PhoneInfo phone, bool? exitIsWifi) =>
        phone?.Ready == true && phone.WifiOn && (exitIsWifi == true ? phone.WifiConnected == true : phone.WifiConnected != false);

    /// <summary>
    /// What ADB says about the phone can stand for mobile data: the phone is ready, its Wi-Fi was read as a value (a timeout or an
    /// adb error is not "Wi-Fi off"), and adb's port is the app's own adb or Google's (<paramref name="serverTrusted"/>; any program
    /// can listen there first and answer "Wi-Fi off").
    /// </summary>
    public static bool AdbConfirms(PhoneInfo phone, bool serverTrusted) => phone?.Ready == true && !phone.WifiUnknown && serverTrusted;

    /// <summary>
    /// The USB connection the PC goes out through is the phone ADB reads: its gateway is one of the phone's own USB tethering
    /// addresses. When the phone lists none (a name for its interface the app doesn't know), only while it says USB tethering is on
    /// and no other adapter is named like a phone: a USB-C Ethernet adapter with the NCM driver, or a second phone, is not it.
    /// </summary>
    public static bool AdbPhoneIsExit(Adapter exit, IReadOnlyCollection<string> phoneUsbIps, bool? tetherOn, int phoneAdapters) =>
        exit is { IsWifi: false, Gateway: not null }
        && (phoneUsbIps?.Count > 0 ? phoneUsbIps.Contains(exit.Gateway) : tetherOn == true && phoneAdapters <= 1);

    /// <summary>
    /// The phone ADB reads is plainly not the one the PC goes out through over USB: it lists its USB tethering addresses and none is
    /// the connection's gateway, or it lists none and says USB tethering is off (a second phone on the cable only to charge, with
    /// USB debugging allowed). What wasn't read yet (null) never counts. Change IP and Turn off phone Wi-Fi would act on that phone:
    /// its data off and on, its Wi-Fi off, while the connection's phone keeps its IP.
    /// </summary>
    public static bool AdbPhoneElsewhere(Adapter exit, IReadOnlyCollection<string> phoneUsbIps, bool? tetherOn) =>
        exit is { IsWifi: false, Gateway: not null } && (phoneUsbIps?.Count > 0 ? !phoneUsbIps.Contains(exit.Gateway) : tetherOn == false);

    /// <summary>
    /// The PC has a home connection: another active adapter with a gateway that isn't <paramref name="phone"/> (the phone's
    /// connection, null = none) and isn't a phone. Its IP can be compared with the phone's, and Save mobile data can fall back on it.
    /// </summary>
    public static bool HasHome(IEnumerable<Adapter> adapters, Adapter phone) =>
        adapters.Any(a => a.Up && a.Gateway != null && a.Index != phone?.Index && !a.IsPhone);

    /// <summary>A Wi-Fi adapter Windows makes for Wi-Fi Direct or hosted networks: it can't join a second network (PhoneSetup.HotspotDropsHome).</summary>
    public static bool VirtualWifi(Adapter a) =>
        (a?.Description ?? "").Contains("Virtual", StringComparison.OrdinalIgnoreCase) || (a?.Description ?? "").Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The mode protection is really in: "off" while it is turned off (No phone stays "home": it is a choice of mode, not off),
    /// otherwise <see cref="Guard.ModeFor"/>.
    /// </summary>
    public static string EffectiveMode(bool on, string mode, bool gameMode, bool cs2Running) =>
        !on && mode != "home" ? "off" : Guard.ModeFor(mode, gameMode, cs2Running);
}
