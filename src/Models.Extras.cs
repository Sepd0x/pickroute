using System.Text.Json.Serialization;

namespace SRT;

// 1.2 extras whose pages come later: weekly drops (Core/WeeklyDrops.cs), backup and restore (Core/SettingsBackup.cs),
// Discord Rich Presence (Core/DiscordPresence.cs) and the notice center (Core/Notices.cs). With ExtrasPreview off (the default, and
// there is no switch on screen yet) none of them runs in the released app; the development build (Debug) runs them always.
public sealed partial class Settings
{
    /// <summary>Hidden switch: the extras run before their pages exist. Only in settings.json until the pages come.</summary>
    public bool ExtrasPreview { get; set; }

    /// <summary>The extras run: <see cref="ExtrasPreview"/> on, or a Debug build.</summary>
    [JsonIgnore]
    public bool ExtrasOn =>
#if DEBUG
        true;
#else
        ExtrasPreview;
#endif

    /// <summary>Discord shows what you play through the app. Off by default: nothing talks to Discord until you turn it on.</summary>
    public bool DiscordPresence { get; set; }

    /// <summary>From before the Discord page: never on screen, kept so an old settings.json still reads. {protected} in a line does it now.</summary>
    public bool DiscordShowProtection { get; set; }

    /// <summary>What Discord shows, as each person writes it (Core/DiscordLook.cs). As it comes: Pickroute's lines, nothing shared.</summary>
    public SRT.Core.DiscordLook DiscordLook { get; set; } = new();

    /// <summary>
    /// CS2's Game State Integration (Core/Steam/Cs2GameState.cs): the app writes gamestate_integration_pickroute.cfg into CS2's cfg
    /// folder and CS2 posts the map, mode, round and score to 127.0.0.1. On by default; off takes the cfg away and closes the port.
    /// </summary>
    public bool GameStateOn { get; set; } = true;

    /// <summary>A reminder when CS2's weekly drops reset, for the accounts marked in drops.json. Off by default.</summary>
    public bool DropReminders { get; set; }

    /// <summary>
    /// Settings > Updates > Project news: the project's news notices (Core/RemoteConfig.cs), one a week at most. On by default. Security
    /// notices show either way.
    /// </summary>
    public bool ProjectNews { get; set; } = true;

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
