namespace SRT.Core;

/// <summary>
/// "Only what you use": the parts of the app that can be off. Regions is always on.
/// Phone is Connection and Servers: with it off, no adb, no iPhone search, no quality pings and no home IP questions (api.ipify.org,
/// ipv4.icanhazip.com, checkip.amazonaws.com, ipwho.is). Accounts, Configs and Profiles share the Steam accounts watcher.
/// SteamGames is Idle and Achievements: off from the start, for everyone (also settings saved before it), until it is turned on.
/// </summary>
/// Since 1.2 Steam cleanup (Cleanup) and Achievements are parts of their own, apart from Accounts and Idle (SteamGames): a settings
/// file from before has neither, and each follows the part it was in, so an update shows the same pages.
/// Crosshairs and Discord (1.2) have a switch of their own too: on unless turned off, so whoever had them keeps them.
public enum AppPart { Phone, Accounts, Configs, Profiles, SteamGames, Cleanup, Achievements, Crosshairs, Discord }

/// <summary>Which parts are on (Settings.PartPhone and the rest). <see cref="All"/> is how the app always worked: Idle and Achievements off.
/// Cleanup and Achievements left out follow Accounts and SteamGames (Idle), as they did when they were in those parts; Crosshairs
/// and Discord left out are on, as they always showed.</summary>
public readonly record struct Parts
{
    public Parts(bool Phone, bool Accounts, bool Configs, bool Profiles, bool SteamGames = false, bool? Cleanup = null, bool? Achievements = null,
        bool Crosshairs = true, bool Discord = true)
    {
        this.Phone = Phone;
        this.Accounts = Accounts;
        this.Configs = Configs;
        this.Profiles = Profiles;
        this.SteamGames = SteamGames;
        this.Cleanup = Cleanup ?? Accounts;
        this.Achievements = Achievements ?? SteamGames;
        this.Crosshairs = Crosshairs;
        this.Discord = Discord;
    }

    public bool Phone { get; init; }
    public bool Accounts { get; init; }
    public bool Configs { get; init; }
    public bool Profiles { get; init; }
    /// <summary>Idle (the name stays: settings files and the project config know it).</summary>
    public bool SteamGames { get; init; }
    /// <summary>Steam cleanup.</summary>
    public bool Cleanup { get; init; }
    public bool Achievements { get; init; }
    public bool Crosshairs { get; init; }
    /// <summary>The Discord page; off, nothing goes to Discord either.</summary>
    public bool Discord { get; init; }

    public static readonly Parts All = new(true, true, true, true);

    /// <summary>The games engine (Core/Steam/Local) may run: Idle or Achievements is on.</summary>
    public bool GamesEngine => SteamGames || Achievements;

    public bool Has(AppPart part) => part switch
    {
        AppPart.Phone => Phone,
        AppPart.Accounts => Accounts,
        AppPart.Configs => Configs,
        AppPart.Profiles => Profiles,
        AppPart.SteamGames => SteamGames,
        AppPart.Cleanup => Cleanup,
        AppPart.Achievements => Achievements,
        AppPart.Crosshairs => Crosshairs,
        AppPart.Discord => Discord,
        _ => true,
    };

    public Parts With(AppPart part, bool on) => part switch
    {
        AppPart.Phone => this with { Phone = on },
        AppPart.Accounts => this with { Accounts = on },
        AppPart.Configs => this with { Configs = on },
        AppPart.Profiles => this with { Profiles = on },
        AppPart.SteamGames => this with { SteamGames = on },
        AppPart.Cleanup => this with { Cleanup = on },
        AppPart.Achievements => this with { Achievements = on },
        AppPart.Crosshairs => this with { Crosshairs = on },
        AppPart.Discord => this with { Discord = on },
        _ => this,
    };

    /// <summary>The Steam accounts watcher runs while any page that shows the accounts is on (Accounts, Configs or Profiles).</summary>
    public bool SteamAccounts => Accounts || Configs || Profiles;
}

/// <summary>
/// The last gate before the phone, the IP sites and ipwho.is: Net.HomePublicIp, Net.EgressPublicIp, Net.Lookup, Adb (find and run)
/// and the USB phone search ask here first. Off, they return at once with nothing sent and nothing started, also from a path the
/// window forgot to hold. The window turns it on and off with Settings.PartPhone (MainWindow.Parts.cs).
/// </summary>
public static class PhoneWork
{
    static volatile bool _on = true;

    /// <summary>Phone work may run. On until the window says otherwise, so the tests and the tools work as before.</summary>
    public static bool On => _on;

    public static void Set(bool on) => _on = on;

    /// <summary>Calls held back while off (diagnostics and tests).</summary>
    public static int Held => _held;
    static int _held;

    /// <summary>
    /// Tests only: every call that passes the gate goes through here first with what it is ("home-ip", "phone-ip", "ipwho.is", "adb",
    /// "usb"); false stops it there, so a test counts the calls without sending anything. Null in the app.
    /// </summary>
    public static Func<string, bool> Probe { get; set; }

    /// <summary>The call may go ahead: phone work is on and no test probe stopped it.</summary>
    public static bool May(string what)
    {
        if (!_on) { Interlocked.Increment(ref _held); return false; }
        return Probe?.Invoke(what) ?? true;
    }
}
