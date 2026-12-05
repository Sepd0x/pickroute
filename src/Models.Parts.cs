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

    [JsonIgnore] public Parts Parts => new(PartPhone, PartAccounts, PartConfigs, PartProfiles, PartSteamGames);

    public void SetPart(AppPart part, bool on)
    {
        switch (part)
        {
            case AppPart.Phone: PartPhone = on; break;
            case AppPart.Accounts: PartAccounts = on; break;
            case AppPart.Configs: PartConfigs = on; break;
            case AppPart.Profiles: PartProfiles = on; break;
            case AppPart.SteamGames: PartSteamGames = on; break;
        }
    }
}
