using System.Windows.Media;
using SRT.Core;

namespace SRT;

public class RegionSettings
{
    public List<string> BlockedRegions { get; set; } = new();   // Regions page: cities whose Valve relays cs2.exe can't reach
    public List<string> RegionsKeep { get; set; }                 // set by a shortcut: only these stay on (ids or "continent:Europe"); null = turned off one by one
    public long RegionsRevision { get; set; }                     // revision of Valve's relay list the rule was last built from
    public int RegionsMaxPing { get; set; } = 60;                // the "Ping under" shortcut
    public List<RegionPreset> RegionPresets { get; set; } = new();
    public Guid? RegionPresetOnStart { get; set; }
}

public sealed partial class Settings : RegionSettings
{
    public RegionSettings DotaRegions { get; set; } = new();
    public RegionSettings DeadlockRegions { get; set; } = new();
    /// <summary>Regions > Play in on CS2: what it did and what was there before, for Back to how it was (null: not playing in a place).</summary>
    public PlayInState PlayIn { get; set; }
    /// <summary>The pops CS2's last ping table listed (codes only): Play in counts only these when CS2's console.log has no table now.</summary>
    public List<string> Cs2RatedPops { get; set; }

    /// <summary>
    /// The Play in read from settings.json, made safe to use: lists that came as null are empty, texts are cut, and the max pings
    /// from before keep only SteamIDs with values CS2 takes. One with no place or a max ping CS2 doesn't take is dropped (nothing
    /// of it could be shown or put back).
    /// </summary>
    public Settings PlayInChecked()
    {
        if (PlayIn is not { } p) return this;
        if (string.IsNullOrEmpty(p.Key) || p.MaxPing < MaxPing.Cs2Lowest || p.MaxPing > MaxPing.Cs2Highest) { PlayIn = null; return this; }
        static string Cut(string t) => t is { Length: > PlayInState.MaxText } ? t[..PlayInState.MaxText] : t;
        static List<string> Ids(List<string> l) => (l ?? new()).Where(x => !string.IsNullOrEmpty(x)).Select(Cut).Distinct(StringComparer.Ordinal).ToList();
        (p.Key, p.Name, p.NearestOff, p.NearestVia) = (Cut(p.Key), Cut(p.Name ?? p.Key), Cut(p.NearestOff), Cut(p.NearestVia));
        (p.Keep, p.Along, p.PrevBlocked) = (Ids(p.Keep), Ids(p.Along), Ids(p.PrevBlocked));
        if (p.PrevKeep != null) p.PrevKeep = Ids(p.PrevKeep);
        p.PrevMaxPing = (p.PrevMaxPing ?? new()).Where(kv => kv.Key is { Length: > 0 and <= 20 } && kv.Key.All(char.IsAsciiDigit)
            && kv.Value >= MaxPing.Cs2Lowest && kv.Value <= MaxPing.Cs2Highest).ToDictionary(kv => kv.Key, kv => kv.Value);
        return this;
    }
}

/// <summary>What Regions > Play in did, saved so the card and Back to how it was outlive a restart. No account names, only SteamIDs.</summary>
public sealed class PlayInState
{
    /// <summary>The most characters a text of it keeps when read back (a place's key or name is a few dozen).</summary>
    public const int MaxText = 200;
    public string Key { get; set; }
    public string Name { get; set; }
    public List<string> Keep { get; set; } = new();
    public List<string> Along { get; set; } = new();
    public int MaxPing { get; set; }
    public int Best { get; set; }
    public int Worst { get; set; }
    public string NearestOff { get; set; }
    public int NearestOffMs { get; set; }
    public string NearestVia { get; set; }
    public bool Estimated { get; set; }
    /// <summary>It fits only with a steady ping (Madrid at 14 with 25, CS2's lowest): the card warns.</summary>
    public bool Tight { get; set; }
    /// <summary>
    /// Saved before anything changes and set once the regions and the ping limit are in: an app that closed in between (a crash,
    /// Windows shutting down) finds it false at the next start and offers Back to how it was.
    /// </summary>
    public bool Done { get; set; }
    public DateTime At { get; set; }
    /// <summary>CS2's own table, newer than <see cref="At"/>, was read and the max ping checked against it.</summary>
    public bool Checked { get; set; }
    /// <summary>The sync of the max ping written (Configs' Undo puts the backups back while it is the last one).</summary>
    public string SyncId { get; set; }
    public int Accounts { get; set; }
    public List<string> PrevBlocked { get; set; } = new();
    public List<string> PrevKeep { get; set; }
    /// <summary>Each account's max ping before (SteamID, ms), for Back once Configs' Undo can't (another sync came after).</summary>
    public Dictionary<string, int> PrevMaxPing { get; set; } = new();
}

/// <summary>One row on the Regions page.</summary>
public sealed class RegionItem : Observable
{
    bool _allowed = true;
    int _pingMs = -2;   // -2 = not measured, -1 = no answer

    public RegionInfo Info { get; init; }
    public string Id => Info.Id;
    public string City => Info.City;
    /// <summary>The country in the app's language; a US state only in the tooltip ("United States · Virg…" was cut).</summary>
    public string Country => Regions.CountryName(Info.Country);
    /// <summary>The tag after the country of a <see cref="RelayOnly"/> region.</summary>
    public string RelayBadge => Loc.T("Relay only");
    public string Continent => Info.Continent;
    public int ContinentRank => Regions.ContinentRank(Info.Continent);
    public string RelayText => Fmt.Count(Info.RelayIps.Count, "relay", "relays");
    public string Tip => (Info.Area != null ? $"{Info.City}, {Info.Area} · " : "") + Loc.F("Valve code: {0} · {1}", string.Join(", ", Info.Codes), RelayText)
        + (RelayOnly ? "\n" + (RelayTo is { Count: > 0 } to
            ? Loc.F("No CS2 servers here, only a relay. Matches may use {0} through it.", string.Join(", ", to))
            : Loc.T("No CS2 servers here, only a relay.")) : "");

    /// <summary>A CS2 region with no CS2 servers (Paris, Guam): a relay, never where a match is (<see cref="Cs2Sites"/>).</summary>
    public bool RelayOnly { get; init; }
    /// <summary>For a <see cref="RelayOnly"/> region: the cities CS2 puts a match in through it, closest first.</summary>
    public IReadOnlyList<string> RelayTo { get; init; }

    /// <summary>On = CS2 can reach this region. Off = its relays are blocked for cs2.exe.</summary>
    public bool Allowed { get => _allowed; set => Set(ref _allowed, value); }

    bool _hot;
    /// <summary>The mouse is on this region's spoke on the dial: its row lights up as if the mouse were on it.</summary>
    public bool Hot { get => _hot; set => Set(ref _hot, value); }

    public int PingMs
    {
        get => _pingMs;
        set { if (Set(ref _pingMs, value)) { Raise(nameof(PingText)); Raise(nameof(PingBrush)); Raise(nameof(SortPing)); Raise(nameof(NoPing)); } }
    }
    /// <summary>
    /// Nothing answered the ping: "no answer" takes the bar's room too (in the 56 px of the ping it was cut, and longer in the other
    /// languages), and the bar, empty anyway, goes.
    /// </summary>
    public bool NoPing => PingMs == -1;
    RegionQuality _quality;
    /// <summary>
    /// The last Test the connection of this region (null: not tested). Kept in memory only, never saved or sent. The row shows
    /// its word, jitter and loss in place of the ping's bar, and the dial a dot by the ping.
    /// </summary>
    public RegionQuality Quality
    {
        get => _quality;
        set
        {
            if (!Set(ref _quality, value)) return;
            Raise(nameof(Tested)); Raise(nameof(QualityWord)); Raise(nameof(QualityDetail)); Raise(nameof(QualityBrush)); Raise(nameof(QualityTip));
        }
    }
    public bool Tested => _quality != null;
    public string QualityWord => _quality?.Word ?? "";
    public string QualityDetail => _quality?.Detail ?? "";
    public string QualityTip => _quality?.Tip;
    /// <summary>Green, amber, red for good, fair, weak (a state, as the phone's quality); Faint for no answer.</summary>
    public Brush QualityBrush => QualityTone(_quality) switch { "Good" => Ui.Good, "Warn" => Ui.Warn, "Bad" => Ui.Bad, _ => Ui.Faint };

    /// <summary>The theme brush of a test result's word and dot.</summary>
    public static string QualityTone(RegionQuality q) => q == null || q.NoAnswer ? "Faint" : q.Level switch
    {
        QualityLevel.Good => "Good",
        QualityLevel.Fair => "Warn",
        QualityLevel.Bad => "Bad",
        _ => "Faint",
    };

    public int SortPing => PingMs < 0 ? int.MaxValue : PingMs;
    public string PingText => PingMs switch { -2 => "—", -1 => Loc.T("no answer"), _ => Loc.F("{0} ms", PingMs) };
    // The same colors as the Servers page.
    public Brush PingBrush => PingMs < 0 ? Ui.Faint : PingMs < 60 ? Ui.Good : PingMs < 120 ? Ui.Warn : Ui.Bad;
}
