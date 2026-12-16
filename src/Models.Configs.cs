namespace SRT;

// Configs page: CS2's config copied between your accounts (Core/Steam/Cs2Configs.cs)
public sealed partial class Settings
{
    public string ConfigMode { get; set; } = SRT.Core.CfgMode.Off;   // CfgMode: "off" · "main" (from one account) · "previous" (from the account used before) · "latest" (latest change wins)
    public string ConfigMainId { get; set; }              // SteamID64 of the main account ("main" mode)
    public List<string> ConfigCategories { get; set; } = new() { "binds", "crosshair", "game", "video", "hud" };
    public List<string> ConfigOptOut { get; set; } = new();   // SteamID64s whose config the sync never touches
    public bool ConfigOnNewAccount { get; set; } = true;  // a new account on this PC gets the config
    public bool ConfigOnLogin { get; set; } = true;       // before the app logs in to an account or opens CS2
    public bool ConfigProOnNew { get; set; }              // a new account with no crosshair of its own gets a random pro player's crosshair and viewmodel (off until turned on)
    public string ConfigProPick { get; set; } = SRT.Core.ProLook.PickRandom;   // ProLook.Pick*: random · different · favourites · "pro:" + name (always that one)
    public Dictionary<string, string> ConfigOwnLook { get; set; } = new();   // SteamID64 -> pro player: the sync keeps that account's crosshair and viewmodel
    public List<string> XhProFavourites { get; set; } = new();   // Crosshairs > Pro players: the starred ones
    public List<string> XhApplyTo { get; set; }           // Crosshairs > Apply to accounts: SteamID64s ticked at the last Apply; null = none yet
}
