using System.Text.RegularExpressions;

namespace SRT.Core;

// The server automations' own rules, plain code with no window so the tests run them: when a flagged player counts as "joined" (two
// answers in a row), which server of a chain the app moves you to, and the chains it suggests from the names in your Servers list.

/// <summary>
/// "A player you flagged joins your server": a name counts once two answers in a row had it (one answer can be a name the server
/// mixed up, or a player passing through), and fires once per arrival: it is armed again only after two answers in a row without it.
/// A new server, or answers more than <see cref="MaxGap"/> apart, start the count again.
/// </summary>
public sealed class PresenceGate
{
    /// <summary>The server is asked every 30 s: a longer gap (the PC asleep, the phone away) means nobody saw who came and went.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(150);
    /// <summary>
    /// Answers in a row without them before they count as gone (and their next arrival counts again). One answer that misses a name
    /// (a busy server drops the list now and then) doesn't make a "new" arrival of someone who never left.
    /// </summary>
    public const int Reads = 2;

    /// <summary>
    /// Answers in a row with them before they count as arrived. 1 from 7 dez. (1.2.0): a staff seen once fires at once; two in a row
    /// 30 s apart let a staff who came and banned within a minute go by with nothing done.
    /// </summary>
    readonly int _arrive;

    public PresenceGate(int arrive = 1) => _arrive = Math.Max(1, arrive);

    string _server;
    DateTime? _last;
    readonly Dictionary<string, int> _seen = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _gone = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _fired = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>One answer of <paramref name="server"/>: the flagged players it has now. Returns the ones that just arrived.</summary>
    /// <param name="partial">The source says only who came (a line in CS2's console), not who is still there: nobody counts as gone.</param>
    public List<SeenPlayer> Feed(string server, IEnumerable<SeenPlayer> present, DateTime at, bool partial = false)
    {
        if (!string.Equals(server, _server, StringComparison.Ordinal) || _last is { } last && (at - last > MaxGap || at < last))
        {
            _seen.Clear(); _gone.Clear(); _fired.Clear(); _held.Clear();
            _server = server;
        }
        _last = at;
        var now = (present ?? []).Where(p => !string.IsNullOrWhiteSpace(p?.Name)).GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.ById).First(), StringComparer.OrdinalIgnoreCase);
        foreach (var name in partial ? [] : _seen.Keys.Concat(_fired).Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !now.ContainsKey(n)).ToList())
        {
            _seen.Remove(name);
            _gone[name] = _gone.GetValueOrDefault(name) + 1;
            if (_gone[name] >= Reads) { _fired.Remove(name); _gone.Remove(name); _held.Remove(name); }
        }
        var arrived = new List<SeenPlayer>();
        foreach (var (name, p) in now)
        {
            _gone.Remove(name);
            // their Steam profile says it (their SteamID, not a name anyone can pick): one answer is enough
            _seen[name] = p.ById ? _arrive : _seen.GetValueOrDefault(name) + 1;
            if (_seen[name] >= _arrive && _fired.Add(name)) arrived.Add(p);
        }
        return arrived;
    }

    /// <summary>Arrivals a limit held back (the gap between runs, a run still on), each with the limits already said, until they run or leave.</summary>
    readonly Dictionary<string, HashSet<string>> _held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The run for these arrivals was held by a limit: they aren't spent, so the next answer that still has them counts them again
    /// (before, a staff held by the minute between runs never counted again while they stayed). True when one of them wasn't held
    /// by this limit (<paramref name="why"/>) before, so the record says each reason once and not at every answer: with the first
    /// one only, a second limit held an automation for minutes with nothing said.
    /// </summary>
    public bool Hold(IEnumerable<SeenPlayer> arrived, string why = "")
    {
        var first = false;
        foreach (var p in arrived ?? [])
        {
            if (string.IsNullOrWhiteSpace(p?.Name)) continue;
            var name = p.Name.Trim();
            _fired.Remove(name);
            if (!_held.TryGetValue(name, out var said)) _held[name] = said = new();
            first |= said.Add(why);
        }
        return first;
    }

    /// <summary>These arrivals went on to their run: held again later, they are said again.</summary>
    public void Ran(IEnumerable<SeenPlayer> arrived)
    {
        foreach (var p in arrived ?? []) if (!string.IsNullOrWhiteSpace(p?.Name)) _held.Remove(p.Name.Trim());
    }
}

/// <summary>A server of a chain as it answered just now (or didn't). Players: without the bots. Map: as its answer says it (null: not known).</summary>
public sealed record ChainServer(string Key, string Title, bool Answered, int Players, int Bots, int Max, bool Banned = false, bool FlaggedThere = false, string Map = null)
{
    /// <summary>Free slots: bots make room for a player, so they don't take one (as the Servers list counts a full server).</summary>
    public int Free => Math.Max(0, Max - Players);
}

/// <summary>
/// More players (without the bots) than the server's max, as "11/10": real, reserved slots (staff, VIP) let them in. The count is
/// shown as it is; such a server has 0 free slots, never fewer, and is full for you.
/// </summary>
public static class AboveMax
{
    public static bool Is(int humans, int max) => max > 0 && humans > max;

    public static string Text => Loc.T("Above max: reserved slots, often staff or VIP");
}

/// <summary>Which server of a chain the app moves you to, and why the others weren't.</summary>
public static class ServerPick
{
    /// <summary>
    /// The first server of <paramref name="chain"/> (or the one with the most players with <paramref name="fullest"/>) that answered,
    /// has at least <paramref name="minPlayers"/> players and <paramref name="minSlots"/> free slots, didn't ban this account, has none
    /// of the flagged players, isn't the one you are on nor one in <paramref name="avoid"/> (left a moment ago). Null: none fits; each
    /// line of <paramref name="why"/> says why one didn't, in the chain's order. With <paramref name="maps"/>, only a server whose answer
    /// says one of them (one whose map isn't known doesn't fit).
    /// </summary>
    public static ChainServer Next(IReadOnlyList<ChainServer> chain, string current, IReadOnlyCollection<string> avoid, int minPlayers, int minSlots, bool fullest, out List<string> why,
        IReadOnlyCollection<string> maps = null)
    {
        why = new();
        var ok = new List<ChainServer>();
        // as the map conditions read them: * for any letters (de_*), a Workshop map by its own name
        var want = maps is { Count: > 0 } ? maps.Select(m => m.ToLowerInvariant()).ToList() : null;
        foreach (var s in chain ?? [])
        {
            if (s == null) continue;
            var map = AutoCatalog.MapBase(s.Map) is { } b && b.Any(char.IsAsciiLetterOrDigit) ? b : null;
            var no = s.Key == current ? Loc.T("you are on it")
                : avoid?.Contains(s.Key) == true ? Loc.T("you left it a moment ago")
                : s.Banned ? Loc.T("it banned this account")
                : !s.Answered ? Loc.T("it didn't answer")
                : s.FlaggedThere ? Loc.T("a player you flagged is there")
                : want != null && map == null ? Loc.T("its map isn't known")
                : want != null && !want.Any(p => AutoCatalog.MapMatches(p, map)) ? Loc.F("on {0}, not one of its maps", map)
                : s.Players < minPlayers ? Loc.F("{0} players, fewer than {1}", s.Players, minPlayers)
                : s.Free < Math.Max(1, minSlots) ? (s.Free > 0 ? Loc.F("{0} free slots, fewer than {1}", s.Free, minSlots)
                    : AboveMax.Is(s.Players, s.Max) ? Loc.T("full") + ". " + AboveMax.Text : Loc.T("full"))
                : null;
            if (no != null) why.Add(Loc.F("{0}: {1}", s.Title, no));
            else ok.Add(s);
        }
        if (ok.Count == 0) return null;
        // the most players, and the chain's order between two with as many
        return fullest ? ok.Select((s, i) => (s, i)).OrderByDescending(x => x.s.Players).ThenBy(x => x.i).First().s : ok[0];
    }
}

/// <summary>
/// Chains the app suggests from your Servers list: servers of one community (the community name you set, else the tag at the start of
/// the name, as <see cref="ServerNetwork"/> reads it) and one mode (the rest of the name without its number, maps in brackets and
/// separators). Never by the IP alone (shared hosting puts communities side by side) nor by the mode alone (every community has a
/// "Retakes #1"), and a server that hasn't answered yet (no name) is in none. You confirm and change each one.
/// </summary>
public static class ServerChains
{
    static readonly Regex Prefixes = new(@"^\s*((\[[^\]]{1,12}\]|\([^)]{1,12}\))\s*)+", RegexOptions.Compiled);
    static readonly Regex Brackets = new(@"\[[^\]]*\]|\([^)]*\)", RegexOptions.Compiled);
    static readonly Regex Number = new(@"#\s*(\d+)", RegexOptions.Compiled);
    static readonly Regex Junk = new(@"[•|#:\-–—_.,!*~]+|\d+", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    public sealed record Suggestion(string Name, List<string> Keys);

    /// <summary>The mode part of a name: "[PT] EXAMPLE.GG • Retakes #2 [Only Mirage]" with tag "EXAMPLE.GG" is "retakes". Null: nothing left.</summary>
    public static string Mode(string name, string tag)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var rest = Prefixes.Replace(name, "");
        if (tag != null)
        {
            var at = rest.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) rest = rest.Remove(at, tag.Length);
        }
        rest = Spaces.Replace(Junk.Replace(Brackets.Replace(rest, " "), " "), " ").Trim().ToLowerInvariant();
        return rest.Length == 0 ? null : rest;
    }

    /// <summary>"#12" in the name, for the order (no number: after the numbered ones).</summary>
    public static int Order(string name) => Number.Match(name ?? "") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) ? n : int.MaxValue;

    public static List<Suggestion> Suggest(IEnumerable<(string Key, string Name, string Network)> servers)
    {
        var groups = new Dictionary<(string Community, string Mode), List<(string Key, string Name)>>();
        var shown = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, name, network) in servers ?? [])
        {
            if (key == null || string.IsNullOrWhiteSpace(name)) continue;
            var tag = ServerNetwork.Tag(name);
            var mine = ServerNetwork.Clean(network);
            var community = mine ?? tag;
            if (community == null) continue;
            // with a community name of yours, the head of the name is the mode unless it is that same name ("Surf Beginner #1" in "My clan")
            var mode = Mode(name, mine == null || string.Equals(tag, mine, StringComparison.OrdinalIgnoreCase) ? tag : null);
            if (mode == null) continue;
            var k = (community.ToUpperInvariant(), mode);
            shown.TryAdd(k.Item1, community);
            if (!groups.TryGetValue(k, out var list)) groups[k] = list = new();
            if (list.All(x => x.Key != key)) list.Add((key, name));
        }
        return groups.Where(g => g.Value.Count >= 2)
            .Select(g => new Suggestion($"{shown[g.Key.Community]} · {Cap(g.Key.Mode)}",
                g.Value.OrderBy(x => Order(x.Name)).ThenBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key).Take(AutoStepSetup.MaxChain).ToList()))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
