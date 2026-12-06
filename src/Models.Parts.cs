using System.Text.Json.Serialization;
using SRT.Core;

namespace SRT;

// "Only what you use": one switch per part of the app. All on by default, and a settings file from before
// has none of them, so it reads all on too: nothing changes for anyone who already has the app. Only the first start's
// "Pick my regions" turns the phone off (MainWindow.Parts.cs).
public sealed partial class Settings
{
    /// <summary>Connection and Servers: adb, the iPhone search, the quality pings and the home IP questions. Off: none of them runs.</summary>
    public bool PartPhone { get; set; } = true;
    /// <summary>Accounts. The Steam accounts watcher runs while Accounts, Configs or Profiles is on.</summary>
    public bool PartAccounts { get; set; } = true;
    public bool PartConfigs { get; set; } = true;
    public bool PartProfiles { get; set; } = true;
    /// <summary>Idle and Achievements: off from the start, and a settings file from before has it off too. On, the games engine
    /// (Core/Steam/Local) may start a Steam helper; off, it never does and the games it runs stop.</summary>
    public bool PartSteamGames { get; set; }
    /// <summary>The install's What goes in step picked the parts (Core/Setup.cs): the first start's doors don't ask again what
    /// shows, and Pick my regions leaves them as they were picked.</summary>
    public bool PartsChosen { get; set; }

    /// <summary>Steam cleanup (1.2). Null in a settings file from before: it follows Accounts, the part it was in.</summary>
    public bool? PartCleanup { get; set; }
    /// <summary>Achievements (1.2). Null in a settings file from before: it follows Idle (PartSteamGames), the part it was in.</summary>
    public bool? PartAchievements { get; set; }

    /// <summary>Crosshairs (1.2). Null = on: it always showed, so an update keeps it until it is turned off.</summary>
    public bool? PartCrosshairs { get; set; }
    /// <summary>Discord (1.2). Null = on, as Crosshairs. Off, the page leaves the sidebar and nothing goes to Discord.</summary>
    public bool? PartDiscord { get; set; }

    [JsonIgnore] public Parts Parts => new(PartPhone, PartAccounts, PartConfigs, PartProfiles, PartSteamGames, PartCleanup ?? PartAccounts, PartAchievements ?? PartSteamGames,
        PartCrosshairs ?? true, PartDiscord ?? true);

    public void SetPart(AppPart part, bool on)
    {
        // From the first change on, each has its own value: turning Accounts off no longer takes Steam cleanup with it
        PartCleanup ??= PartAccounts;
        PartAchievements ??= PartSteamGames;
        switch (part)
        {
            case AppPart.Cleanup: PartCleanup = on; break;
            case AppPart.Achievements: PartAchievements = on; break;
            case AppPart.Phone: PartPhone = on; break;
            case AppPart.Accounts: PartAccounts = on; break;
            case AppPart.Configs: PartConfigs = on; break;
            case AppPart.Profiles: PartProfiles = on; break;
            case AppPart.SteamGames: PartSteamGames = on; break;
            case AppPart.Crosshairs: PartCrosshairs = on; break;
            case AppPart.Discord: PartDiscord = on; break;
        }
    }
}
