namespace SRT;

// 1.2 extras: weekly drops (Core/WeeklyDrops.cs, on Accounts), backup and restore (Core/SettingsBackup.cs, Settings > Maintenance >
// Backup), Discord Rich Presence (Core/DiscordPresence.cs, its page) and the notice center (Core/Notices.cs, the bell in the top bar).
// Each on screen since 1.2.0; the hidden ExtrasPreview switch that ran them before their pages is gone (an old settings.json that
// still has it reads fine: an unknown name is skipped).
public sealed partial class Settings
{
    /// <summary>Discord shows what you play through the app. Off by default: nothing talks to Discord until you turn it on.</summary>
    public bool DiscordPresence { get; set; }

    /// <summary>From before the Discord page: never on screen, kept so an old settings.json still reads. {protected} in a line does it now.</summary>
    public bool DiscordShowProtection { get; set; }

    /// <summary>What Discord shows, as each person writes it (Core/DiscordLook.cs). As it comes: Pickroute's lines, nothing shared.</summary>
    public SRT.Core.DiscordLook DiscordLook { get; set; } = new();

    /// <summary>Looks saved by name on the Discord page (Core/DiscordLook.cs, DiscordProfiles), at most 10. None as it comes.</summary>
    public List<SRT.Core.DiscordProfile> DiscordProfiles { get; set; } = new();

    /// <summary>
    /// CS2's Game State Integration (Core/Steam/Cs2GameState.cs): the app writes gamestate_integration_pickroute.cfg into CS2's cfg
    /// folder and CS2 posts the map, mode, round and score to 127.0.0.1. On by default; off takes the cfg away and closes the port.
    /// </summary>
    public bool GameStateOn { get; set; } = true;

    /// <summary>A reminder when CS2's weekly drops reset, for the accounts marked in drops.json. Off by default.</summary>
    public bool DropReminders { get; set; }

    /// <summary>Accounts shows the weekly drops (the line under the title, each account's mark). On by default; off hides all of it.</summary>
    public bool DropsShown { get; set; } = true;

    /// <summary>
    /// Settings > General > Notifications > Windows notifications: with the window in the notification area, warnings also come as a
    /// Windows notification. On by default. Problems and the protection notices come either way (NoticeCenter.WindowsNotice).
    /// </summary>
    public bool WindowsNotices { get; set; } = true;

    /// <summary>Settings > General > Notifications > Keep notifications for: 7, 14 or 30 days (NoticeCenter.KeepDaysOf). 14 by default.</summary>
    public int NoticeKeepDays { get; set; } = SRT.Core.NoticeCenter.KeepDaysDefault;

    /// <summary>
    /// Settings > Maintenance > Backup and restore > Back up automatically: once a week, into SRT_Dados\backups, the last
    /// SettingsBackup.AutoKeep kept. On for a new install (<see cref="NewInstall"/>); off in a settings file from before, so an
    /// update writes no backups nobody asked for.
    /// </summary>
    public bool AutoBackup { get; set; }

    /// <summary>
    /// The settings of a new install (no settings file yet): the defaults, plus what only a new install starts with. Only local
    /// things here: the weekly backup stays in SRT_Dados and nothing leaves the PC.
    /// </summary>
    public static Settings NewInstall() => new() { AutoBackup = true, PinnedPages = SRT.Core.PageRegistry.NewInstallPinned.ToList() };

    /// <summary>When the last automatic backup was made (never in a backup).</summary>
    public DateTime? LastAutoBackupAt { get; set; }

    /// <summary>When the last backup was saved on this PC (Settings > Maintenance > Backup and restore says it). Never in a backup.</summary>
    public DateTime? LastBackupAt { get; set; }

    /// <summary>Where the last backup was saved on this PC, for Show in folder. Never in a backup (a path of this PC).</summary>
    public string LastBackupFile { get; set; }

    /// <summary>
    /// Settings > Updates > Project news: the project's news notices (Core/RemoteConfig.cs), one a week at most. On by default. Security
    /// notices show either way.
    /// </summary>
    public bool ProjectNews { get; set; } = true;

    /// <summary>
    /// Settings > Updates > Data updates (Core/DataUpdates.cs): the signed lists and settings for this version, once a day with Check for
    /// updates on. On by default. Off: the app uses the data it came with.
    /// </summary>
    public bool DataUpdates { get; set; } = true;

    /// <summary>
    /// Settings > About > Undo system changes was used: the app puts no rule back by itself (the block on servers that banned the
    /// IP), also at the next start, until protection is turned on again.
    /// </summary>
    public bool SystemUndone { get; set; }

    /// <summary>The section of Settings last open (General, Updates, About…), where Settings opens next time. Null: General.</summary>
    public string SettingsSection { get; set; }

    /// <summary>When the project config file was last read from GitHub (only with the update check's count off; once a day).</summary>
    public DateTime? LastProjectConfigFetch { get; set; }
}
