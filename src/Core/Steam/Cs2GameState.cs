using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SRT.Core;

/// <summary>Where the match is, as CS2 says it in map.phase. None: CS2 didn't say, or said something the app doesn't know.</summary>
public enum MatchPhase { None, Warmup, Live, Intermission, GameOver }

/// <summary>Where the round is, as CS2 says it in round.phase.</summary>
public enum RoundPhase { None, FreezeTime, Live, Over }

/// <summary>
/// What CS2 said in one Game State Integration POST, only the fields the app uses. Map: null in the menu. Every text was checked
/// against a short list of characters (<see cref="GameStateJson"/>); none is ever used as a path, a command or a server address.
/// </summary>
public sealed record GameSnapshot(string Map, string Mode, MatchPhase Phase, int? Round, int? ScoreCt, int? ScoreT, RoundPhase RoundPhase, string RoundWinner)
{
    public static readonly GameSnapshot Menu = new(null, null, MatchPhase.None, null, null, null, RoundPhase.None, null);

    /// <summary>
    /// CS2 sent a map whose name the app doesn't take (too long, or with a character outside the short list). No map to show, but CS2
    /// is on a server: never read as "in the menu".
    /// </summary>
    public bool MapUnreadable { get; init; }

    /// <summary>CS2 said it is in the menu: no map at all. A map with a name the app doesn't take is not the menu.</summary>
    public bool InMenu => Map == null && !MapUnreadable;
}

public enum MatchEventKind { Started, Changed, Ended }

/// <summary>A match started, changed (round, score, phase) or ended. <paramref name="Why"/>: why it ended, in English, for the Log.</summary>
public sealed record MatchEvent(MatchEventKind Kind, GameSnapshot State, string Why = null);

/// <summary>Whether a POST's body was taken.</summary>
public enum GsiVerdict { Ok, BadJson, NoToken, WrongToken }

/// <summary>
/// Reads the body CS2 posts. The token is checked first, in constant time, and nothing else is read before it matches. JSON is read
/// with a small depth, a repeated "auth" or "token" is refused (two of them could make two readers disagree), and only the few fields
/// the app uses are taken, each against a short list of characters or values. What isn't known is left out, never guessed.
/// </summary>
public static class GameStateJson
{
    public const int MaxDepth = 16;
    /// <summary>The token's length: 32 random bytes as lowercase hex.</summary>
    public const int TokenChars = 64;
    /// <summary>A round number or score past this isn't CS2's: left out.</summary>
    public const int MaxCount = 200;

    /// <summary>A new token: 32 random bytes from the system's generator, as lowercase hex.</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenChars / 2)).ToLowerInvariant();

    /// <summary>64 lowercase hex characters, nothing else (it is written into the cfg between quotes).</summary>
    public static bool IsToken(string s) => s is { Length: TokenChars } && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static GsiVerdict Read(ReadOnlySpan<byte> body, string token, out GameSnapshot state)
    {
        state = null;
        if (!IsToken(token)) return GsiVerdict.WrongToken;   // no good token of our own: nothing is taken (fails closed)
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = MaxDepth, CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false }); }
        catch (JsonException) { return GsiVerdict.BadJson; }
        catch (ArgumentException) { return GsiVerdict.BadJson; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return GsiVerdict.BadJson;
            if (Single(root, "auth") is not { ValueKind: JsonValueKind.Object } auth) return GsiVerdict.NoToken;
            if (Single(auth, "token") is not { ValueKind: JsonValueKind.String } t) return GsiVerdict.NoToken;
            var sent = Encoding.UTF8.GetBytes(t.GetString() ?? "");
            if (!CryptographicOperations.FixedTimeEquals(sent, Encoding.UTF8.GetBytes(token))) return GsiVerdict.WrongToken;

            var map = Single(root, "map") is { ValueKind: JsonValueKind.Object } m ? m : (JsonElement?)null;
            var round = Single(root, "round") is { ValueKind: JsonValueKind.Object } r ? r : (JsonElement?)null;
            state = map is not JsonElement mp ? GameSnapshot.Menu with { RoundPhase = RoundPhaseOf(Str(round, "phase")) } : new GameSnapshot(
                MapOf(Str(mp, "name")),
                ModeOf(Str(mp, "mode")),
                PhaseOf(Str(mp, "phase")),
                Count(mp, "round"),
                Count(Single(mp, "team_ct"), "score"),
                Count(Single(mp, "team_t"), "score"),
                RoundPhaseOf(Str(round, "phase")),
                Str(round, "win_team") is ("CT" or "T") and var w ? w : null);
            // A map with no usable name is no map to show, but it isn't the menu either: CS2 is on a server the app can't name
            if (map != null && state.Map == null) state =GameSnapshot.Menu with { RoundPhase = state.RoundPhase, MapUnreadable = true };
            return GsiVerdict.Ok;
        }
    }

    /// <summary>The property when it is there exactly once; null when it is missing, or there twice.</summary>
    static JsonElement? Single(JsonElement? o, string name)
    {
        if (o is not { ValueKind: JsonValueKind.Object } obj) return null;
        JsonElement? found = null;
        foreach (var p in obj.EnumerateObject())
            if (p.NameEquals(name))
            {
                if (found != null) return null;
                found = p.Value;
            }
        return found;
    }

    static string Str(JsonElement? o, string name) => Single(o, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    static int? Count(JsonElement? o, string name) =>
        Single(o, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var n) && n is >= 0 and <= MaxCount ? n : null;

    /// <summary>"de_dust2", "workshop/123456/de_x": letters, digits, _ - / and dots, 64 at most. Anything else: null.</summary>
    public static string MapOf(string s) =>
        s is { Length: >= 1 and <= 64 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '/' or '.') && !s.Contains("..", StringComparison.Ordinal) ? s : null;

    /// <summary>"competitive", "scrimcomp2v2": lowercase letters, digits and _, 32 at most. Anything else: null.</summary>
    public static string ModeOf(string s) => s is { Length: >= 1 and <= 32 } && s.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_') ? s : null;

    public static MatchPhase PhaseOf(string s) => s switch
    {
        "warmup" => MatchPhase.Warmup, "live" => MatchPhase.Live, "intermission" => MatchPhase.Intermission, "gameover" => MatchPhase.GameOver,
        _ => MatchPhase.None,
    };

    public static RoundPhase RoundPhaseOf(string s) => s switch
    {
        "freezetime" => RoundPhase.FreezeTime, "live" => RoundPhase.Live, "over" => RoundPhase.Over,
        _ => RoundPhase.None,
    };
}

/// <summary>
/// Turns CS2's posts into a match that starts, changes and ends. Pure: what it is fed and the time decide, so it is tested without CS2.
/// A match starts when a map is there in warmup, live or half time; it ends at game over, back in the menu, on another map, when CS2
/// closes, or when CS2 says nothing for <see cref="Quiet"/> (it sends a heartbeat every 30 s). Nothing is kept on the disk.
/// </summary>
public sealed class MatchTracker
{
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(90);
    /// <summary>The app ticks every 5 s: a longer gap between two ticks is the PC asleep or the clock moving, not CS2.</summary>
    public static readonly TimeSpan TickGap = TimeSpan.FromSeconds(30);
    DateTime _tickAt;

    /// <summary>The last thing CS2 said (null: nothing yet, or it went quiet).</summary>
    public GameSnapshot Last { get; private set; }
    public bool InMatch { get; private set; }
    DateTime _lastAt;

    public IReadOnlyList<MatchEvent> Feed(GameSnapshot s, DateTime nowUtc)
    {
        var events = new List<MatchEvent>();
        if (s == null) return events;
        // A map whose name the app can't read, during a match: CS2 is still on a server, so it isn't the end of the match (the menu has
        // no map at all). It counts as CS2 talking; Last stays the match's last readable post, so the next one is compared with its map.
        if (InMatch && s.MapUnreadable) { _lastAt = nowUtc; return events; }
        var before = Last;
        Last = s;
        _lastAt = nowUtc;
        if (InMatch)
        {
            if (s.Map == null) { End(events, before, "back in the menu"); return events; }
            if (!string.Equals(s.Map, before?.Map, StringComparison.OrdinalIgnoreCase)) End(events, before, "another map");
            else if (s.Phase == MatchPhase.GameOver) { End(events, s, "game over"); return events; }
            else
            {
                if (s != before) events.Add(new MatchEvent(MatchEventKind.Changed, s));
                return events;
            }
        }
        if (s.Map != null && s.Phase is MatchPhase.Warmup or MatchPhase.Live or MatchPhase.Intermission)
        {
            InMatch = true;
            events.Add(new MatchEvent(MatchEventKind.Started, s));
        }
        return events;
    }

    /// <summary>Every tick of the app: a match ends when CS2 closed or went quiet.</summary>
    public IReadOnlyList<MatchEvent> Tick(DateTime nowUtc, bool cs2Running)
    {
        var events = new List<MatchEvent>();
        // The app itself didn't tick for a while (the PC asleep, the clock moved forward) or the clock went back: CS2's silence in that
        // time isn't CS2's. It gets its Quiet again from now, so a match isn't ended as "stopped sending" on waking up
        var jumped = _tickAt != default && (nowUtc - _tickAt > TickGap || nowUtc < _tickAt) || nowUtc < _lastAt;
        _tickAt = nowUtc;
        if (Last == null) return events;
        if (jumped) _lastAt = nowUtc;
        if (!cs2Running || nowUtc - _lastAt > Quiet)
        {
            if (InMatch) End(events, Last, cs2Running ? "CS2 stopped sending" : "CS2 closed");
            Last = null;
        }
        return events;
    }

    /// <summary>Everything forgotten (the switch turned off): ends the match if one was on.</summary>
    public IReadOnlyList<MatchEvent> Reset(string why)
    {
        var events = new List<MatchEvent>();
        if (InMatch) End(events, Last, why);
        Last = null;
        return events;
    }

    void End(List<MatchEvent> events, GameSnapshot s, string why)
    {
        InMatch = false;
        events.Add(new MatchEvent(MatchEventKind.Ended, s, why));
    }
}

/// <summary>
/// CS2's Game State Integration: the cfg the app writes into CS2's cfg folder, the token and port it keeps, the texts, and the event
/// the rest of the app listens to. The cfg asks only for the map and the round (no player, no Steam ID, no position); CS2 posts them to
/// <see cref="GsiServer"/> on 127.0.0.1 with the token, and nothing it says is kept on the disk.
/// </summary>
public static class Cs2GameState
{
    /// <summary>CS2 reads every gamestate_integration_*.cfg in its cfg folder when it starts.</summary>
    public const string CfgName = "gamestate_integration_pickroute.cfg";
    /// <summary>In SRT_Dados: the token, the port and where the cfg was written (so Remove finds it again).</summary>
    public const string FileName = "game-state.json";
    /// <summary>The port the app asks for first; another one only when this one is taken.</summary>
    public const int DefaultPort = 33733;
    /// <summary>Why the Idle stopped (the Idle page translates it).</summary>
    public const string IdleStopWhy = "A CS2 match started.";

    /// <summary>What game-state.json keeps. Cfgs: the cfg folders the app wrote to.</summary>
    public sealed class Saved
    {
        public string Token { get; set; }
        public int Port { get; set; }
        public List<string> Cfgs { get; set; } = new();
    }

    /// <summary>game-state.json, with a new token or the default port where it has none that is good.</summary>
    public static Saved Load(string file)
    {
        Saved s;
        try { s = Store.Load<Saved>(file, () => new Saved()) ?? new Saved(); } catch { s = new Saved(); }
        if (!GameStateJson.IsToken(s.Token)) s.Token = GameStateJson.NewToken();
        if (s.Port is < 1024 or > 65535) s.Port = DefaultPort;
        s.Cfgs = (s.Cfgs ?? new()).Where(IsOurCfgDir).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        return s;
    }

    /// <summary>CS2's cfg folder from its cs2.exe (…\game\bin\win64\cs2.exe gives …\game\csgo\cfg). Null if the path isn't that shape.</summary>
    public static string CfgDir(string cs2Exe)
    {
        if (string.IsNullOrWhiteSpace(cs2Exe)) return null;
        try
        {
            var full = Path.GetFullPath(cs2Exe);
            if (!Path.GetFileName(full).Equals("cs2.exe", StringComparison.OrdinalIgnoreCase)) return null;
            var win64 = Path.GetDirectoryName(full);
            var bin = Path.GetDirectoryName(win64);
            var game = Path.GetDirectoryName(bin);
            if (game == null || !Path.GetFileName(win64).Equals("win64", StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(bin).Equals("bin", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.Combine(game, "csgo", "cfg");
        }
        catch { return null; }
    }

    /// <summary>A folder Remove may delete the cfg from: a full local path that ends in csgo\cfg (game-state.json could be old or edited).</summary>
    public static bool IsOurCfgDir(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir) || dir.StartsWith(@"\\", StringComparison.Ordinal) || dir.Any(char.IsControl)) return false;
        var d = Path.TrimEndingDirectorySeparator(dir);
        return Path.GetFileName(d).Equals("cfg", StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(Path.GetDirectoryName(d) ?? "").Equals("csgo", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The cfg. Only the app's own values go in (a port number and a hex token), so nothing can break out of its quotes. CS2 posts the
    /// map and the round, at most every half second, and a heartbeat every 30 s.
    /// </summary>
    public static string CfgText(int port, string token)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (!GameStateJson.IsToken(token)) throw new ArgumentException("not a token", nameof(token));
        return string.Join("\r\n",
            "// Pickroute: CS2 sends the map, the mode, the round and the score to the app, on this PC only (127.0.0.1).",
            "// Nothing about you or other players. Pickroute's Remove everything deletes this file.",
            "\"Pickroute\"",
            "{",
            $"\t\"uri\"\t\"http://127.0.0.1:{port}/\"",
            "\t\"timeout\"\t\"5.0\"",
            "\t\"buffer\"\t\"0.1\"",
            "\t\"throttle\"\t\"0.5\"",
            "\t\"heartbeat\"\t\"30.0\"",
            "\t\"auth\"",
            "\t{",
            $"\t\t\"token\"\t\"{token}\"",
            "\t}",
            "\t\"data\"",
            "\t{",
            "\t\t\"map\"\t\"1\"",
            "\t\t\"round\"\t\"1\"",
            "\t}",
            "}",
            "");
    }

    public enum Wrote { Written, Same, NoFolder, Linked, Failed }

    /// <summary>
    /// Writes the cfg in <paramref name="dir"/> (CS2's own folder: it must be there already, the app never makes it). A folder or file
    /// reached through a link or junction is refused, and the write goes by handle (<see cref="SafeFile"/>): the app runs as admin and
    /// Steam's folders can be changed by programs without admin rights. The same text already there is left as it is.
    /// </summary>
    /// <param name="whenHeld">Called with the folders already held, before the write (the tests).</param>
    public static Wrote WriteCfg(string dir, string text, out string error, Action whenHeld = null)
    {
        error = null;
        if (dir == null || !Directory.Exists(dir)) return Wrote.NoFolder;
        var path = Path.Combine(dir, CfgName);
        if (SafeFile.Linked(dir, path)) { error = SafeFile.SteamLinked; return Wrote.Linked; }
        // Every folder above held while it is written (none can be swapped for a junction half way), and none of them a link
        using var held = SteamCleanup.HoldAbove(path);
        if (held == null) { error = SafeFile.SteamLinked; return Wrote.Linked; }
        try
        {
            whenHeld?.Invoke();
            if (File.Exists(path) && ReadSmall(path) == text) return Wrote.Same;
            // In the folder that was checked while held, not by its path again: an empty one can be made a junction even while held
            SafeFile.Write(Path.GetFullPath(dir), CfgName, new UTF8Encoding(false).GetBytes(text));
            return Wrote.Written;
        }
        catch (Exception ex) { error = ex.Message; return Wrote.Failed; }
    }

    /// <summary>Deletes the cfg from <paramref name="dir"/> if it is there, as itself (never through a link). True: gone or never there.</summary>
    /// <param name="whenHeld">As in <see cref="WriteCfg"/>.</param>
    public static bool RemoveCfg(string dir, out string error, Action whenHeld = null)
    {
        error = null;
        if (!IsOurCfgDir(dir) || !Directory.Exists(dir)) return true;
        var path = Path.Combine(dir, CfgName);
        if (!File.Exists(path)) return true;
        if (SafeFile.Linked(dir, path)) { error = SafeFile.SteamLinked; return false; }
        using var held = SteamCleanup.HoldAbove(path);
        if (held == null) { error = SafeFile.SteamLinked; return false; }
        try
        {
            whenHeld?.Invoke();
            SafeFile.Delete(Path.GetFullPath(dir), CfgName);   // as in WriteCfg
            if (File.Exists(path)) { error = "it is still there"; return false; }
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    /// <summary>
    /// Remove everything and --restore: the cfg goes from every folder game-state.json names and from the CS2 found now. Null when all
    /// went (or none was there), else what stayed.
    /// </summary>
    public static string RemoveAll(string file, string cs2Exe)
    {
        var dirs = new List<string>();
        try { if (File.Exists(file)) dirs.AddRange(Load(file).Cfgs); } catch { }
        if (CfgDir(cs2Exe) is string found) dirs.Add(found);
        var left = new List<string>();
        foreach (var d in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            if (!RemoveCfg(d, out var why)) left.Add(Path.Combine(d, CfgName) + " (" + why + ")");
        return left.Count == 0 ? null : string.Join("; ", left);
    }

    static string ReadSmall(string path)
    {
        using var fs = SafeFile.OpenRead(path);
        var buf = new byte[16 * 1024];
        var n = 0;
        while (n < buf.Length && fs.Read(buf, n, buf.Length - n) is var r && r > 0) n += r;
        return n >= buf.Length ? null : Encoding.UTF8.GetString(buf, 0, n);
    }

    // ------------------------------------------------------------ Texts

    /// <summary>"CT 8 : 5 T" (CS2 doesn't say which side is yours: the cfg doesn't ask for the player). Null outside a match.</summary>
    public static string ScoreText(GameSnapshot s) =>
        s is { Map: not null, ScoreCt: int ct, ScoreT: int t } ? $"CT {ct} : {t} T" : null;

    /// <summary>
    /// The score Discord may get: none while Hide usernames is on (by its switch, while OBS or Streamlabs is open, or in the recording
    /// build), so a stream never shows it on the profile next to the game.
    /// </summary>
    public static string ScoreForDiscord(string score, bool hidden) => hidden ? null : score;

    /// <summary>"competitive" is "Competitive", "scrimcomp2v2" is "Wingman"; another known shape is written out, else null.</summary>
    public static string ModeName(string mode) => mode switch
    {
        null => null,
        "competitive" => "Competitive",
        "premier" => "Premier",
        "scrimcomp2v2" => "Wingman",
        "casual" => "Casual",
        "deathmatch" => "Deathmatch",
        "gungameprogressive" => "Arms Race",
        "survival" => "Danger Zone",
        "training" => "Training",
        "custom" => "Custom",
        _ => GameStateJson.ModeOf(mode) is string m ? char.ToUpperInvariant(m[0]) + m[1..].Replace('_', ' ') : null,
    };

    /// <summary>The Log's line for a match event (in English, as the Log keeps it). No player, no IP.</summary>
    public static string LogLine(MatchEvent e)
    {
        var s = e.State;
        var what = string.Join(", ", new[] { DiscordText.MapName(s?.Map) ?? s?.Map, ModeName(s?.Mode), ScoreText(s) }.Where(x => !string.IsNullOrEmpty(x)));
        return e.Kind switch
        {
            MatchEventKind.Started => "CS2 match started" + (what.Length > 0 ? ": " + what : "") + ".",
            MatchEventKind.Ended => "CS2 match ended (" + e.Why + ")" + (what.Length > 0 ? ": " + what : "") + ".",
            _ => "CS2 match: " + what + ".",
        };
    }

    /// <summary>The idle games to stop when a match starts: the ones idling now (not the ones only reading achievements).</summary>
    public static List<uint> IdleToStop(IEnumerable<GameSession> sessions) => IdleToStop((sessions ?? []).Select(g => (g.AppId, g.Idle, g.State)));

    public static List<uint> IdleToStop(IEnumerable<(uint AppId, bool Idle, GameRunState State)> sessions) =>
        (sessions ?? []).Where(g => g.Idle && g.State is GameRunState.Running or GameRunState.Starting).Select(g => g.AppId).Distinct().ToList();

    // ------------------------------------------------------------ The event

    /// <summary>
    /// A match started, changed or ended, from CS2's Game State Integration. Raised on the window's thread; for the automations and
    /// anything else that waits for a match. A handler that throws is left out, so one can't stop the others.
    /// </summary>
    public static event Action<MatchEvent> Match;

    public static void Raise(MatchEvent e)
    {
        foreach (var h in Match?.GetInvocationList() ?? Array.Empty<Delegate>())
            try { ((Action<MatchEvent>)h)(e); } catch { }
    }
}
