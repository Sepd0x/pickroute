using SRT.Core;

namespace SRT;

// 28 Nov 2026, package F ("Only what you use", asked by the owner): a switch per part of the app (Models.Parts.cs). With the phone
// off, no adb, no iPhone search, no quality pings and no home IP questions (api.ipify.org, ipv4.icanhazip.com, checkip.amazonaws.com,
// ipwho.is), which before went out every 90 s also for someone who only uses Regions. With Accounts, Configs and Profiles off, the
// Steam accounts watcher doesn't run. Regions needs none of them: Valve's list, CS2's process for the preset on start and the update
// check stay. Opening a part's page (or Phone setup, or turning protection on) turns it back on at once, without a restart.
public partial class MainWindow
{
    /// <summary>The 5 s tick's background jobs that a part can hold.</summary>
    public readonly record struct TickJobs(bool SteamAccounts, bool Quality, bool Phone, bool PublicIps);

    /// <summary>
    /// What the 5 s tick starts. With every part on these are the tick's conditions from before package F, unchanged: the accounts
    /// watcher and the quality check every tick (each has its own wait), the phone every other tick, the IPs after 90 s (15 s with CS2
    /// open), never while Change IP runs or a check is still running.
    /// </summary>
    public static TickJobs JobsAt(Parts parts, bool changingIp, int ipRunning, double secondsSinceIpCheck, bool cs2Running, int second) => new(
        parts.SteamAccounts,
        parts.Phone,
        parts.Phone && !changingIp && second % 10 < 5,
        parts.Phone && !changingIp && ipRunning == 0 && secondsSinceIpCheck > (cs2Running ? 15 : 90));

    /// <summary>In a match, the phone's Wi-Fi coming back on is checked every 2 s (the 1 s timer). Only with the phone part on.</summary>
    public static bool PhoneInMatch(Parts parts, bool demo, bool changingIp, bool adbFound, int second, bool cs2Running) =>
        parts.Phone && !demo && !changingIp && adbFound && second % 2 == 0 && cs2Running;

    /// <summary>The part a page belongs to; null for the pages that are always on (Regions, Log, Settings).</summary>
    public static AppPart? PartOfPage(string page) => page switch
    {
        "Connection" or "Servers" => AppPart.Phone,
        "Accounts" => AppPart.Accounts,
        "Configs" => AppPart.Configs,
        "Profiles" => AppPart.Profiles,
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
        var text = part != AppPart.Phone ? part + (on ? " is on" : " is off")
            : on ? "Phone features (Connection, Servers) are on"
            : "Phone features (Connection, Servers) are off: no adb, no iPhone search, no quality pings and no home IP questions until you open Connection or Phone setup";
        return text + (string.IsNullOrEmpty(why) ? "." : " (" + why + ").");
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
        ShowContacts();   // plan V: Settings > Privacy > What the app contacts follows the parts
    }

    /// <summary>Turns a part on if it was off (a page of it opened, Phone setup, protection turned on). Nothing happens when it is on.</summary>
    void PartWanted(AppPart part, string why) => SetPart(part, true, why);

    /// <summary>A part just turned on: its work runs now. Before the start is done (no tick yet) the start itself runs it.</summary>
    void StartPart(AppPart part)
    {
        if (_demo || !_tick.IsEnabled) return;
        if (part == AppPart.Phone)
        {
            _qualityAt = DateTime.MinValue;
            _ = RefreshPhone();
            _ = RefreshPublicIps();
        }
        else WatchSteamAccounts();
    }
}
