using System.Text;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// How CS2 left a server. Steam = Steam or VAC refused the account (a new IP doesn't help). NoAnswer = the connection: the server
/// stopped answering (or never did). Vpn = the server blocks VPNs and proxies (said in the console before the kick or ban).
/// Full = the server is full (or made room for a reserved slot). MapChange and Quit are not about you: nothing to offer.
/// </summary>
public enum KickKind { None, Kick, Ban, Steam, NoAnswer, Vpn, Full, MapChange, Quit }

/// <summary>
/// The reasons the app acts on, not only shows: a ban said by the engine's code alone (no words to add), a server that never
/// answered (not a timeout in the game), a reserved slot (not worth waiting for a free one), a join refused with no reason (not
/// marked as a ban: a whitelist or Prime only server does that too). Other = any other reason, or none.
/// </summary>
public enum KickReason { Other, Banned, NeverAnswered, ReservedSlot, RefusedJoin }

public static class KickReasons
{
    /// <summary>The words for a reason the app acts on (null for Other: its words come from the code or the server).</summary>
    public static string Text(KickReason r) => r switch
    {
        KickReason.Banned => Loc.T("banned"),
        KickReason.NeverAnswered => Loc.T("the server never answered"),
        KickReason.ReservedSlot => Loc.T("kicked to make room for a reserved slot"),
        KickReason.RefusedJoin => Loc.T("the server refused the join without saying why"),
        _ => null,
    };
}

/// <summary>
/// One disconnect from a community server, as the app understood it. Reason: in words, from the code or the server's message
/// (null if neither says); given only Why, the words of Why. Minutes: how long the ban is, if the server said (0 = permanent).
/// BanCode: the engine code itself was a ban (BANADDED, KICKBANADDED, REJECT_BANNED, STEAM_BANNED), also under a VPN block.
/// </summary>
public sealed record Disconnect(KickKind Kind, string Line, string Server, string Reason = null, int? Minutes = null, bool BanCode = false, int? SignOn = null,
    KickReason Why = KickReason.Other)
{
    public string Reason { get; init; } = Reason ?? KickReasons.Text(Why);

    /// <summary>" (kicked by a vote)" after "You were kicked from the server", or empty: a plain "banned" adds nothing.</summary>
    public string ReasonInBrackets => Reason != null && Why != KickReason.Banned ? Loc.F(" ({0})", Reason) : "";

    /// <summary>The same in English, for the Log.</summary>
    public string ReasonInBracketsEn => Reason != null && Why != KickReason.Banned ? $" ({Loc.En(Reason)})" : "";

    /// <summary>"for 30 minutes", "permanently" or empty.</summary>
    public string For => ForIn(false);

    /// <summary>The same in English, for the Log.</summary>
    public string ForEn => ForIn(true);

    string ForIn(bool en)
    {
        string C(int n, string one) => en ? (n == 1 ? "1 " + one : $"{n} {one}s") : Fmt.Count(n, one);
        string Pre(string count) => en ? " for " + count : Loc.F(" for {0}", count);
        return Minutes switch
        {
            null => "",
            0 => en ? " permanently" : Loc.T(" permanently"),
            < 60 => Pre(C(Minutes.Value, "minute")),
            < 60 * 24 when Minutes % 60 == 0 => Pre(C(Minutes.Value / 60, "hour")),
            _ when Minutes % (60 * 24) == 0 => Pre(C(Minutes.Value / (60 * 24), "day")),
            _ => Pre(C(Minutes.Value, "minute")),
        };
    }

    /// <summary>Only a ban or a VPN block brings Next account; a kick only a rejoin.</summary>
    public bool WantsSwitch => Kind is KickKind.Ban or KickKind.Vpn;
}

/// <summary>
/// Reads CS2's console.log (written with -condebug) and spots a kick or ban from the server. A disconnect counts only on CS2's own
/// lines (its channel right after the time, its words, then the code): chat, plugins' messages and players' names can write anything.
/// </summary>
public static class Cs2Console
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    /// <summary>...\game\bin\win64\cs2.exe -> ...\game\csgo\console.log</summary>
    public static string LogPath(string cs2Exe)
    {
        if (string.IsNullOrEmpty(cs2Exe)) return null;
        try
        {
            var game = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(cs2Exe)!, "..", ".."));
            return Path.Combine(game, "csgo", "console.log");
        }
        catch { return null; }
    }

    // Steam lost its session with Valve (the "No Steam logon" family): Steam dropped, the VAC check or the ticket never came back,
    // the ticket was cancelled or used twice. Not the account and not an admin: a new IP won't help, joining again once Steam is
    // back does. LOGGED_IN_ELSEWHERE is not one of them: another PC has the account.
    const string SteamSession = @"NOSTEAMLOGIN|NOSTEAMTICKET|no steam logon|NETWORK_DISCONNECT_STEAM_(LOGON|DROPPED|VAC_CHECK_TIMEDOUT|AUTHCANCELLED|AUTHALREADYUSED|TICKET)\b";
    // Every console line starts with the time ("11/06 21:43:13 "), so chat and typed commands come after it
    const string Time = @"^\s*(\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?";

    // CS2's own lines about leaving a server: the time, the engine's channel, the engine's words, then the code right after them.
    // Chat and plugin messages never start like this: a plugin's tags ("[VIP] Bob: ...") are not an engine channel, and a Steam name
    // (32 characters at most) is too short to fake the channel and the words before the ": " a plugin puts after it.
    // [Server] is the game's own local server (the menu, a local map): its lines are about the players on it, never a kick from a community server.
    static readonly Regex Engine = new(Time + @"\[(?<ch>Client|Networking|NetSteamConn|SteamNetSockets|Server)\]\s+(?:"
        + @"(?:CL:\s+)?Disconnect(?:ed|ing)? from server:"
        + @"|Disconnection during connection phase\.(?:\s+Sign-on state:\s*\d+\s*\([^()]{0,40}\)\.)?\s+Disconnect reason:"
        + @"|Netchan '[^']{0,64}' closed unexpectedly:"
        + @"|Closing Steam Net Connection on socket '[^']{0,64}' to [^,]{0,80}, handle #\d+ \(\d+"
        + @"|Steam Net connection #\d+ [^,]{0,160}? closed by (?:peer|app), reason \d+:"
        + @"|\[#\d+[^\]]{0,160}\] (?:closed by (?:app|peer)|problem detected locally)[^()]{0,80}\(\d+\):?"
        + @"|Disconnect client '.{0,80}' from server:"
        + @"|SV:\s+Server shutting down:"
        + @")\s*(?<rest>.*)$", O);
    // The code comes first after the engine's words, and only the engine's own ending follows it: "." or ")" or " (59)"
    static readonly Regex CodeFirst = new(@"^(?<code>NETWORK_DISCONNECT_[A-Z0-9_]+)\b[.)]?(?:\s+\([^()]{0,40}\))?\s*$", O);
    // CS2 can say a join failed with no code (Source 1's words); only as the whole line of an engine channel
    static readonly Regex RetriesFailed = new(Time + @"\[(?:Client|Networking)\]\s+(?:CL:\s+)?Connection failed after \d+ retries\.?\s*$", O);

    readonly record struct EngineSays(string Code, string Rest, bool Local);

    /// <summary>What an engine line about leaving a server says: its code (null if none, or not right after the engine's words) and the rest.</summary>
    static EngineSays? Said(string line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        var m = Engine.Match(line);
        if (!m.Success) return null;
        var rest = m.Groups["rest"].Value;
        var c = CodeFirst.Match(rest);
        return new EngineSays(c.Success ? c.Groups["code"].Value.ToUpperInvariant() : null, rest, m.Groups["ch"].Value.Equals("Server", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The engine's code on one of CS2's own lines about leaving a server ("[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED"),
    /// or null: chat, a plugin's message, a player's name or the game's own local server never give one, whatever they write.
    /// </summary>
    public static string EngineCode(string line) => Said(line) is { Local: false, Code: string c } ? c : null;

    // Chat, other players leaving and commands typed in the console are never about you.
    static readonly Regex[] Ignore =
    {
        new(Time + @"(\*DEAD\*\s*)?(\[(ALL|CT|T|TEAM|SPEC|SPECTATOR)\]|\((Counter-)?Terrorist\)|\(Spectator\))", O),
        new(Time + @"\]", O),
        new(@"left the game|player_disconnect", O),
        // "No Steam logon" is a Steam session problem, not an admin: a new IP would not help.
        new(SteamSession, O),
    };

    // Steam or VAC said no: it's about the account, so changing the IP and rejoining is no use.
    // STEAM_BANNED is not one of them: it's the server's own ban list refusing the SteamID ("STEAM UserID ... is banned").
    // Untrusted, convicted, insecure (-insecure), input automation and Valve's cooldown are about the account or the game too.
    static readonly Regex SteamStrong = new(@"NETWORK_DISCONNECT_KICKED_VAC\w*|NETWORK_DISCONNECT_(KICKED_)?VACBANNED|NETWORK_DISCONNECT_STEAM_(?!BANNED\b)\w*"
        + @"|NETWORK_DISCONNECT_KICKED_(UNTRUSTEDACCOUNT|CONVICTEDACCOUNT|INSECURECLIENT|INPUTAUTOMATION|COMPETITIVECOOLDOWN)\b|NETWORK_DISCONNECT_REJECT_STEAM\b", O);

    static readonly Regex CooldownCode = new(@"NETWORK_DISCONNECT_KICKED_COMPETITIVECOOLDOWN\b", O);

    /// <summary>
    /// Valve's competitive cooldown refused the account. CS2 doesn't say for how long (not in the console, nor in a file the app can
    /// read), so the app asks you the time instead of guessing it.
    /// </summary>
    public static bool IsCooldown(string line) => EngineCode(line) is string c && CooldownCode.IsMatch(c);

    // The line is about the connection ending or being refused.
    static readonly Regex Context = new(
        @"\bdisconnect(ed|ing|ion)?\b|NETWORK_DISCONNECT_|closed by peer|\b(connection|connect)\s+(was\s+)?rejected|\brejected\b.{0,40}\bconnect|server rejected", O);

    // Enough on their own (engine reason codes). Ban codes: SimpleAdmin and CS2Fixes ban with KICKBANADDED, a banned player
    // joining again gets REJECT_BANNED (SimpleAdmin) or KICKBANADDED (CS2Fixes); STEAM_BANNED is the server's ban list (seen
    // in game). A message to you ("you have been banned") is only a hint for the code that follows.
    static readonly Regex BanCode = new(@"NETWORK_DISCONNECT_(KICK)?BANADDED\b|NETWORK_DISCONNECT_(REJECT_|STEAM_)?BANNED\b", O);
    static readonly Regex[] BanStrong = { BanCode };
    static readonly Regex[] KickStrong =
    {
        new(@"NETWORK_DISCONNECT_KICKED\w*", O),
        // The game refused the join (a plugin's ClientConnect said no) or the server dropped you, with no reason given
        new(@"NETWORK_DISCONNECT_(REJECTED_BY_GAME|DISCONNECT_BY_SERVER)\b", O),
    };

    // Full: the engine's own refusal, or a reserved slots plugin making room (it kicks with the same code)
    static readonly Regex FullCode = new(@"NETWORK_DISCONNECT_REJECT_(SERVERFULL|RESERVED_FOR_LOBBY)\b", O);

    // The connection to the server timed out or broke: it never answered or stopped answering, or the network dropped.
    static readonly Regex NoAnswer = new(@"NETWORK_DISCONNECT_(CONNECT_REQUEST_TIMEDOUT|TIMEDOUT|CONNECTION_FAILURE|LOST|REMOTE_TIMEOUT(_CONNECTING)?|LOCALPROBLEM_\w+)\b|Connection failed after \d+ retries", O);

    // Not about you: a map change (a workshop map is downloaded, then CS2 joins again), a restart, a new server.
    static readonly Regex MapChangeCode = new(@"NETWORK_DISCONNECT_(LOOPDEACTIVATE|LOOP_LEVELLOAD_ACTIVATE|RECONNECTION|SERVER_SHUTDOWN|HOST_ENDGAME|CLIENT_DIFFERENT_MAP|CHANGELEVEL)\b", O);
    // You left: the menu, the console's disconnect, quitting the game.
    static readonly Regex QuitCode = new(@"NETWORK_DISCONNECT_(DISCONNECT_BY_USER|EXITING|REQUEST_HOSTSTATE_IDLE|LOOPSHUTDOWN|SHUTDOWN)\b", O);

    static readonly Regex SignOn = new(@"Sign-on state:\s*(\d+)", O);

    /// <summary>"Sign-on state: 6 (SIGNONSTATE_FULL)" on a disconnect line: how far the join got (6 = in the game). Null if not on the line.</summary>
    public static int? SignOnState(string line)
    {
        var m = SignOn.Match(line ?? "");
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) ? n : null;
    }

    /// <summary>Which of two results of one disconnect counts: a VPN block over a ban over a Steam refusal over full over a kick over a timeout.</summary>
    public static KickKind Stronger(KickKind a, KickKind b) => Rank(b) > Rank(a) ? b : a;

    static int Rank(KickKind k) => k switch
    {
        KickKind.Vpn => 8, KickKind.Ban => 7, KickKind.Steam => 6, KickKind.Full => 5, KickKind.Kick => 4, KickKind.NoAnswer => 3,
        KickKind.MapChange => 2, KickKind.Quit => 1, _ => 0,
    };

    /// <summary>Kinds the app says something about (a map change, quitting or nothing are silent).</summary>
    public static bool Acts(KickKind k) => k is KickKind.Kick or KickKind.Ban or KickKind.Steam or KickKind.NoAnswer or KickKind.Vpn or KickKind.Full;

    // Only with a disconnect or reject on the same line.
    static readonly Regex BanWeak = new(@"\b(banned|ban(id|ip)?|banadded)\b", O);
    static readonly Regex KickWeak = new(@"\bkick(ed)?\b", O);

    // Only the engine's own line, as a whole: "12/04 16:06:23 [Client] CL:  Connected to '203.0.113.20:27015'". The same words in
    // chat ("[ALL] Bob: Connected to '…'", or a plugin's "[VIP] Bob: …") don't move the app to another server.
    static readonly Regex ConnectLine = new(Time + @"\[Client\]\s+CL:\s{2,}Connected to '(?<to>[^']{1,80})'\s*$", O);
    static readonly Regex Address = new(@"^\d{1,3}(?:\.\d{1,3}){3}:\d{1,5}$", O);

    static string ConnectedTo(string line)
    {
        var m = ConnectLine.Match(line ?? "");
        return m.Success ? m.Groups["to"].Value : null;
    }

    /// <summary>"[Client] CL:  Connected to '1.2.3.4:27015'" (loopback, local maps and Valve's servers return null). Only a
    /// server the list could keep (<see cref="ServerAddress.Key"/>): a line another program wrote to console.log with the home router
    /// or a LAN address never becomes the server you are on, nor one whose ban the firewall blocks.</summary>
    public static string ConnectedServer(string line) => ConnectedTo(line) is string to && Address.IsMatch(to) ? ServerAddress.Key(to) : null;

    // A try at a community server, whether or not it got in: "Connecting to 1.2.3.4:27015", and the Steam connection to it closing
    // ("Closing Steam Net Connection on socket 'client' to 1.2.3.4:27015, handle #…", the line CS2 writes when any join ends).
    // Only the engine's own lines, right after the date and its [Client] or [NetSteamConn] tag: never chat, which a player can type.
    static readonly Regex Tried = new(@"^(?:\d\d/\d\d \d\d:\d\d:\d\d )?(?:\[Client\] (?:CL:\s+)?Connecting to '?|\[NetSteamConn\] Closing Steam Net Connection on socket 'client' to )(\d{1,3}(?:\.\d{1,3}){3}:\d{1,5})(?!\d)", O);

    /// <summary>
    /// The server ("IP:port") of a try CS2 wrote before or after "Connected to": a server a firewall rule keeps away may never get as
    /// far as "Connected to", so the blocked-server check also looks at these. Null on other lines, loopback and Valve's relays.
    /// </summary>
    public static string TriedServer(string line)
    {
        var m = Tried.Match(line ?? "");
        return m.Success ? m.Groups[1].Value : null;
    }

    // A connection CS2 opens: "[NetSteamConn] Opened Steam Net Connection on socket 'client' to 203.0.113.20:27015, connection #…", or to
    // "=[A:1:801634312:53137]" for Valve's. It is the one line every try in real logs has, from its start: "Sending connect to" only comes
    // once the server answers, and one that never answers never gets it.
    static readonly Regex Opened = new(Time + @"\[NetSteamConn\]\s+Opened Steam Net Connection on socket 'client' to (?<to>[^,\s]{1,80}),", O);

    /// <summary>
    /// Where CS2 starts to connect, before it is there: a server ("IP:port") or a Valve match (<see cref="JoinLook.Valve"/>). Null on
    /// other lines, and for an address the list couldn't keep (as <see cref="ConnectedServer"/>).
    /// </summary>
    public static string ConnectingTo(string line)
    {
        var m = Opened.Match(line ?? "");
        if (!m.Success) return null;
        var to = m.Groups["to"].Value;
        return ValveConnect.IsMatch(to) ? JoinLook.Valve : Address.IsMatch(to) ? ServerAddress.Key(to) : null;
    }

    /// <summary>Any "[Client] CL:  Connected to '…'": a server, the main menu (loopback) or a Valve relay. CS2 is somewhere else now.</summary>
    public static bool IsConnectLine(string line) => ConnectedTo(line) != null;

    static readonly Regex LineTime = new(@"^\s*(\d{2})/(\d{2})\s+(\d{2}):(\d{2}):(\d{2})\s", O);

    /// <summary>
    /// The time a console line starts with ("12/08 21:43:13 "), in the year that puts it nearest before <paramref name="near"/> (a line
    /// from 12/31 read on 01/01 is last year's). Null without one, or with a date that doesn't exist.
    /// </summary>
    public static DateTime? TimeOf(string line, DateTime near)
    {
        var m = LineTime.Match(line ?? "");
        if (!m.Success) return null;
        int P(int g) => int.Parse(m.Groups[g].Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var year in new[] { near.Year, near.Year - 1 })
            try
            {
                var t = new DateTime(year, P(1), P(2), P(3), P(4), P(5));
                if (t <= near.AddDays(1)) return t;
            }
            catch (ArgumentOutOfRangeException) { }
        return null;
    }

    /// <summary>
    /// The last "Connected to" CS2 wrote since <paramref name="since"/> (when it started): where CS2 is when the app opens, or comes back
    /// from an update, with CS2 already running (the console tail only reads what comes after). A line without a time, or from before
    /// CS2 started (the last session's file), doesn't count. Null: none.
    /// </summary>
    public static string LastConnectSince(IEnumerable<string> lines, DateTime since, DateTime now)
    {
        string last = null;
        foreach (var line in lines ?? Enumerable.Empty<string>())
            if (IsConnectLine(line) && WrittenSince(line, since, now)) last = line;
        return last;
    }

    /// <summary>The line has a time, and it is <paramref name="since"/> or later (the console's time has no fractions: 2 s of room).</summary>
    public static bool WrittenSince(string line, DateTime since, DateTime now) => TimeOf(line, now) is DateTime at && at >= since.AddSeconds(-2);

    /// <summary>CS2's main menu has loaded: it connects to its own "loopback" map. A join sent before this gets lost.</summary>
    public static bool IsMenu(string line) => ConnectedTo(line)?.StartsWith("loopback", StringComparison.OrdinalIgnoreCase) == true;

    // Valve's own servers (matchmaking) are reached through Valve's relays (SDR) by an anonymous game server SteamID:
    // "Connected to '=[A:1:4005189648:51168]'". A community server is an address ("1.2.3.4:27015").
    static readonly Regex ValveConnect = new(@"^=?\[A:1:\d+:\d+\]", O);

    /// <summary>A Valve server (matchmaking): kicks and bans there aren't the community's, so the app leaves them alone.</summary>
    public static bool IsValveServer(string line) => ConnectedTo(line) is string to && ValveConnect.IsMatch(to);

    /// <summary>
    /// CS2 joined a server, a community one (an address) or Valve's (a relay). The menu (loopback),
    /// a local map and anything else CS2 "connects" to are not a join, so the stats' "join" isn't the same as "opened CS2".
    /// </summary>
    public static bool IsJoin(string line) => IsConnectLine(line) && !IsMenu(line) && (ConnectedServer(line) != null || IsValveServer(line));

    // CS2 says the map it loads right after it connects, and again at each map change: "[Client] Map: "de_anubis"". The menu's is "<empty>".
    // Only the engine's own line, as a whole: the same words in chat ("[ALL] Bob: [Client] Map: "de_nuke"") don't count.
    static readonly Regex MapLine = new(Time + @"\[Client\]\s+Map:\s+""(?<map>[^""<>]{1,120})""\s*$", O);

    /// <summary>The map on a "[Client] Map: "…"" line, or null (another line, or the menu's "&lt;empty&gt;").</summary>
    public static string MapOf(string line)
    {
        var m = MapLine.Match(line ?? "");
        return m.Success ? m.Groups["map"].Value.Trim() : null;
    }

    /// <summary>
    /// CS2 joined a community server ("IP:port") and, a moment later and at each map change, the map it is on (null until CS2 says).
    /// Raised from the window's thread as the console log is read; Valve's servers, the menu and local maps don't raise it. A handler
    /// that throws is left out, so one can't stop the others or the console watch.
    /// </summary>
    public static event Action<string, string> Joined;

    public static void RaiseJoined(string key, string map)
    {
        foreach (var h in Joined?.GetInvocationList() ?? Array.Empty<Delegate>())
            try { ((Action<string, string>)h)(key, map); } catch { }
    }

    static readonly Regex NoSteamLogon = new(SteamSession, O);
    static readonly Regex NoSteamLogonSaid = new(@"NOSTEAMLOGIN|no steam logon|NETWORK_DISCONNECT_STEAM_LOGON\b", O);
    static readonly Regex Elsewhere = new(@"NETWORK_DISCONNECT_STEAM_LOGGED_IN_ELSEWHERE\b", O);

    /// <summary>The "No Steam logon" kick and its family: Steam lost its session (another network, a crash). Not the admin, and a new IP won't help.</summary>
    public static bool IsNoSteamLogon(string line) => Said(line) is { Local: false } s && (s.Code != null ? NoSteamLogon.IsMatch(s.Code)
        : !s.Rest.Contains("NETWORK_DISCONNECT_", StringComparison.OrdinalIgnoreCase) && NoSteamLogon.IsMatch(s.Rest));

    /// <summary>The code is "No Steam logon" itself (what CS2 shows), not another code of the same family (Steam dropped, the VAC check timed out).</summary>
    public static bool SaysNoSteamLogon(string line) => NoSteamLogonSaid.IsMatch(line ?? "");

    /// <summary>Steam ended the session because the account logged in somewhere else (another PC).</summary>
    public static bool LoggedInElsewhere(string line) => EngineCode(line) is string c && Elsewhere.IsMatch(c);

    // Codes that already say why it was a game rule (a vote, AFK, team kills): a VPN notice said before doesn't change them
    static readonly Regex GameReasonCode = new(@"NETWORK_DISCONNECT_KICKED_(VOTEDOFF|IDLE|TEAMKILLING|TK_START|TEAMHURTING|HOSTAGEKILLING|SUICIDE)\b", O);

    static readonly Regex IdleCode = new(@"NETWORK_DISCONNECT_KICKED_IDLE\b", O);
    static readonly Regex AfkWords = new(@"\b(afk|idle|inactiv\w*|away from keyboard)\b", O);

    /// <summary>
    /// A kick for being AFK: the engine's own idle code on one of CS2's lines, or the server's reason saying AFK or idle (a plugin's
    /// words: weaker, but the reason only ever comes from the server's own disconnect, never from chat).
    /// </summary>
    public static bool IsAfk(string line, string reason) => EngineCode(line) is string c && IdleCode.IsMatch(c) || AfkWords.IsMatch(reason ?? "");

    /// <summary>The kick's code says it was a game rule (a vote, AFK, team kills, hostages, suicides).</summary>
    public static bool IsGameReason(string line) => GameReasonCode.IsMatch(line ?? "");

    /// <summary>
    /// How CS2 left the server, from one of its own lines only (<see cref="EngineCode"/>): the same code or words in chat, in a plugin's
    /// message or in a player's name are None. Without a code, the engine line's own words ("Disconnecting from server: Kicked by admin").
    /// </summary>
    public static KickKind Classify(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return KickKind.None;
        if (RetriesFailed.IsMatch(line)) return KickKind.NoAnswer;
        if (Said(line) is not EngineSays s) return KickKind.None;
        if (s.Code is string code)
        {
            // The game's own local server shutting down or changing map: never a kick from a community server
            if (s.Local) return MapChangeCode.IsMatch(code) ? KickKind.MapChange : QuitCode.IsMatch(code) ? KickKind.Quit : KickKind.None;
            if (NoSteamLogon.IsMatch(code)) return KickKind.None;   // No Steam logon: said on its own (IsNoSteamLogon)
            if (SteamStrong.IsMatch(code)) return KickKind.Steam;
            if (BanStrong.Any(r => r.IsMatch(code))) return KickKind.Ban;
            if (FullCode.IsMatch(code)) return KickKind.Full;
            if (KickStrong.Any(r => r.IsMatch(code))) return KickKind.Kick;
            if (NoAnswer.IsMatch(code)) return KickKind.NoAnswer;
            if (MapChangeCode.IsMatch(code)) return KickKind.MapChange;
            if (QuitCode.IsMatch(code)) return KickKind.Quit;
            return KickKind.None;
        }
        // A code somewhere else on the line is not the engine's: something written after its words
        if (s.Local || s.Rest.Contains("NETWORK_DISCONNECT_", StringComparison.OrdinalIgnoreCase) || NoSteamLogon.IsMatch(s.Rest)) return KickKind.None;
        if (BanWeak.IsMatch(s.Rest)) return KickKind.Ban;
        if (KickWeak.IsMatch(s.Rest)) return KickKind.Kick;
        return KickKind.None;
    }

    /// <summary>
    /// The engine's own code was a ban (not a message, not the same words in chat): the account is banned there, also when the reason
    /// was a VPN. Only this puts the server behind the firewall for the IP.
    /// </summary>
    public static bool IsBanCode(string line) => EngineCode(line) is string c && BanCode.IsMatch(c);

    static string CodeOf(string line) => EngineCode(line) ?? "";

    /// <summary>The reason the app acts on in a code: only "never answered" is said by a code alone.</summary>
    public static KickReason WhyOf(string line) =>
        CodeOf(line) is "NETWORK_DISCONNECT_CONNECT_REQUEST_TIMEDOUT" or "NETWORK_DISCONNECT_REMOTE_TIMEOUT_CONNECTING" ? KickReason.NeverAnswered : KickReason.Other;

    /// <summary>What a code means, in words for the toast and the Log (null when the code says no more than "kicked").</summary>
    public static string ReasonOf(string line)
    {
        if (WhyOf(line) is var why and not KickReason.Other) return KickReasons.Text(why);
        return CodeOf(line) switch
        {
            "NETWORK_DISCONNECT_KICKED_VOTEDOFF" => Loc.T("kicked by a vote"),
            "NETWORK_DISCONNECT_KICKED_IDLE" => Loc.T("kicked for being AFK"),
            "NETWORK_DISCONNECT_KICKED_TEAMKILLING" or "NETWORK_DISCONNECT_KICKED_TK_START" => Loc.T("kicked for team kills"),
            "NETWORK_DISCONNECT_KICKED_TEAMHURTING" => Loc.T("kicked for team damage"),
            "NETWORK_DISCONNECT_KICKED_HOSTAGEKILLING" => Loc.T("kicked for killing hostages"),
            "NETWORK_DISCONNECT_KICKED_SUICIDE" => Loc.T("kicked for suicides"),
            "NETWORK_DISCONNECT_REJECTED_BY_GAME" => Loc.T("the server refused the join"),
            "NETWORK_DISCONNECT_DISCONNECT_BY_SERVER" => Loc.T("the server dropped you"),
            "NETWORK_DISCONNECT_REJECT_BANNED" => Loc.T("the server refused you: banned"),
            "NETWORK_DISCONNECT_STEAM_BANNED" => Loc.T("on the server's ban list"),
            "NETWORK_DISCONNECT_REJECT_RESERVED_FOR_LOBBY" => Loc.T("reserved for a lobby"),
            "NETWORK_DISCONNECT_SERVER_SHUTDOWN" => Loc.T("the server shut down or restarted"),
            _ => null,
        };
    }

    // ------------------------------------------------------------ what the server says before it kicks

    // The kick text itself never reaches CS2 (the engine sends only a code), but plugins tell the player first, in chat or the
    // middle of the screen: SimpleAdmin "You have been banned for {reason} for {N} minutes by {admin}!" (5 s before the kick),
    // VPN blockers "VPN/Proxy detected! Disconnecting...", AFK managers "You're Idle/AFK. Move or you'll be kicked". Such a line
    // only describes a disconnect that comes with a code; on its own it never counts (another player's ban is said to everyone).
    static readonly Regex VpnText = new(@"\b(vpn|proxy|proxies|vps)\b.{0,40}\b(detected|not allowed|blocked|forbidden|disable|usage|prohibited)\b|\b(detected|no|anti)[\s-]?(vpn|proxy)\b", O);
    // Also "You're banned", "You are still banned", "You've been banned", and the ban on the IP or the account itself ("Your IP address
    // has been banned"). A ban from a team (cs2-ctban "You are banned from CT!"), the chat or the mic is not a ban from the server.
    const string BannedTail = @"\s+(currently\s+|still\s+)?(permanently\s+|temporarily\s+)?(been\s+)?banned\b"
        + @"(?!\s+from\s+(the\s+|using\s+)?(chat|voice|mic|ct|t|counter-terrorists?|terrorists?|team|joining\s+(ct|t|the\s+team))\b)";
    const string YourBannedP = @"your\s+(ip(\s+address)?|account|steam\s?id(64)?)\s+(is|has\s+been|was)" + BannedTail;
    const string YouBannedP = @"you('re|'ve|\s+(have\s+been|are|were|got))" + BannedTail + "|" + YourBannedP;
    static readonly Regex YourFirst = new("^" + YourBannedP, O);
    static readonly Regex YouBanned = new(@"\b(" + YouBannedP + ")", O);
    // A ban message speaks to you from its first word: "Bob: you are banned" (chat behind a plugin's tags) or a player called
    // "you are banned for 52 weeks" in a welcome message is someone else's text.
    static readonly Regex YouBannedFirst = new("^(" + YouBannedP + ")", O);
    static readonly Regex YouKicked = new(@"\byou('ve\s+been|\s+(have\s+been|were|got))\s+kicked\b(?:\s+for\s+(?<why>.+?))?(?:\s+by\s|[!.]|$)", O);
    // CS2-AdminPlus: "You were kicked by vote. Reason: …"
    static readonly Regex ByVote = new(@"\bkicked\s+by\s+(a\s+)?vote\b", O);
    // CS2-AdminPlus's reservation, said to the one who makes room: "Server is full! Reservation system is active."
    static readonly Regex Reservation = new(@"\bserver\s+is\s+full\b.{0,40}\breserv(ation|ed)\b", O);
    static readonly Regex Afk = new(@"\byou('re|\s+are)\s+(idle|afk)\b|\byou\b.{0,40}\b(afk|idle)\b|\b(afk|idle)\b.{0,40}\byou('ll|\s+will)\b", O);
    static readonly Regex Reserved = new(@"\breserved\s+slot", O);
    static readonly Regex Duration = new(@"\bfor\s+(\d{1,7})\s*(seconds?|secs?|minutes?|mins?|m|hours?|hrs?|h|days?|d|weeks?|w|months?|years?)\b", O);
    static readonly Regex Permanent = new(@"\bpermanent(ly)?\b|\bforever\b", O);
    // Messages to everyone about someone else ("Foo was kicked: VPN detected", "Player Foo ...") are never about you
    static readonly Regex ThirdPerson = new(@"\b(was|has\s+been|got|is\s+being)\s+(kicked|banned|removed|disconnected)\b|\bplayer\b", O);
    // The console's time and the plugin's tags in front ("11/01 18:54:41 [AntiVPN] "), so a message that starts with "VPN" can be seen
    static readonly Regex Lead = new(@"^\s*(\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?((\[[^\]]{1,30}\]|\{[^}]{1,30}\})\s*)*", O);
    static readonly Regex VpnFirst = new(@"^((vpn|proxy)\b[\w/ ]{0,20}?\s*(detected|is not allowed|not allowed|blocked)|(detected|anti|no)[\s-]?(vpn|proxy))\b", O);
    static readonly Regex YouFirst = new(@"^you(r|'re|'ve|'ll)?\b", O);
    // A sign in front of the message ("★ ", "» "), after the tags
    static readonly Regex Signs = new(@"^[^\p{L}\p{N}\[\{]{1,6}", O);
    // A welcome message with a player's name in it ("[Welcome] you are banned for 52 weeks connected") is about that player
    static readonly Regex Announce = new(@"\b(connected|joined|joining|connecting|entered)\b", O);

    /// <summary>The message without the console's time, the plugin's tags and a sign in front.</summary>
    static string Message(string line) => Lead.Replace(Signs.Replace(Lead.Replace(line, ""), ""), "");

    /// <summary>The most of a kick's reason said in the toast, the question and the Log.</summary>
    public const int MaxReason = 120;

    /// <summary>
    /// What a server message before the kick adds: VPN, a ban and its length, the kick's reason. Null for other lines, and for
    /// lines about another player: only a message that speaks to you from its first word ("You…", "Your IP…", or a VPN notice) counts.
    /// </summary>
    public static Hint HintOf(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || Ignore.Take(3).Any(r => r.IsMatch(line))) return null;
        var msg = Message(line);
        // "Your IP address has been banned" reads like a message about someone else ("has been banned"), but it is your own: only that
        // part is left out of the check, so "Player your account was banned" stays someone else's
        var yours = YourFirst.Match(msg);
        if (ThirdPerson.IsMatch(yours.Success ? msg[yours.Length..] : msg) || Announce.IsMatch(msg)) return null;
        var you = YouFirst.IsMatch(msg);
        if (VpnText.IsMatch(msg) && (you || VpnFirst.IsMatch(msg)))
            return new Hint(Vpn: true, Ban: YouBanned.IsMatch(msg), Minutes: MinutesIn(msg), Reason: Loc.T("VPN or proxy blocked"));
        if (YouBannedFirst.IsMatch(msg)) return new Hint(false, true, MinutesIn(msg), null);
        var k = YouKicked.Match(msg);
        if (k.Success && k.Index == 0) return new Hint(false, false, null, ByVote.IsMatch(msg) ? Loc.T("kicked by a vote")
            : k.Groups["why"].Success && CleanText(k.Groups["why"].Value.Trim().TrimEnd('!', '.'), MaxReason) is { Length: > 0 } why ? Loc.F("kicked for {0}", why) : null);
        if (Afk.IsMatch(msg)) return new Hint(false, false, null, Loc.T("kicked for being AFK"));
        if ((you && Reserved.IsMatch(msg) && KickWeak.IsMatch(msg)) || Reservation.IsMatch(msg)) return new Hint(false, false, null, null, Full: true, Why: KickReason.ReservedSlot);
        return null;
    }

    /// <summary>
    /// Text from a server or the console for a toast, a question and the Log: one line, without control characters or the ones that turn
    /// text around or hide it (U+202E, the direction marks, zero width), at most <paramref name="max"/> characters with "…" when cut.
    /// </summary>
    public static string CleanText(string text, int max)
    {
        if (string.IsNullOrEmpty(text) || max < 2) return text ?? "";
        var sb = new StringBuilder(Math.Min(text.Length, max + 2));
        var space = false;
        foreach (var r in text.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(r);
            if (cat is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Surrogate) continue;
            if (Rune.IsControl(r) || Rune.IsWhiteSpace(r) || cat is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
            {
                space = sb.Length > 0;
                continue;
            }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(r.ToString());
            if (sb.Length > max) break;
        }
        if (sb.Length <= max) return sb.ToString();
        var cut = max - 1;
        if (char.IsLowSurrogate(sb[cut])) cut--;   // never half a character
        return sb.ToString(0, cut).TrimEnd() + "…";
    }

    /// <summary>"for 30 minutes" = 30, "for 2 hours" = 120, "permanently" = 0; the last length on the line (the reason can say "for" too). A length said wins over "permanent".</summary>
    public static int? MinutesIn(string line)
    {
        var all = Duration.Matches(line ?? "");
        if (all.Count == 0) return Permanent.IsMatch(line ?? "") ? 0 : null;
        var m = all[^1];
        if (!long.TryParse(m.Groups[1].Value, out var n)) return null;
        var u = m.Groups[2].Value.ToLowerInvariant();
        long minutes = u.StartsWith('s') ? (n + 59) / 60 : u.StartsWith("mo", StringComparison.Ordinal) ? n * 60 * 24 * 30 : u.StartsWith('m') ? n
            : u.StartsWith('h') ? n * 60 : u.StartsWith('d') ? n * 60 * 24 : u.StartsWith('w') ? n * 60 * 24 * 7 : n * 60 * 24 * 365;
        return minutes is > 0 and <= int.MaxValue ? (int)minutes : null;
    }

    /// <summary>Any disconnect line that is not chat (logged as a sample to learn the real format).</summary>
    public static bool IsDisconnect(string line) =>
        !string.IsNullOrWhiteSpace(line) && Context.IsMatch(line) && !Ignore.Take(3).Any(r => r.IsMatch(line));
}

/// <summary>A server message before a disconnect: whether it was about a VPN, a ban, its length (0 = permanent), the reason, a full server.</summary>
public sealed record Hint(bool Vpn, bool Ban, int? Minutes, string Reason, bool Full = false, KickReason Why = KickReason.Other)
{
    public string Reason { get; init; } = Reason ?? KickReasons.Text(Why);
}

/// <summary>
/// Follows CS2's console as it comes, one batch of new lines at a time: which server CS2 is on (a community server, the menu or
/// a Valve server) and the strongest disconnect of the batch, with what the server said in the half minute before it.
/// Valve's servers (matchmaking) are left alone: no kick, ban or rejoin there.
/// </summary>
public sealed class DisconnectTracker
{
    /// <summary>The community server CS2 is on now ("1.2.3.4:27015"); null in the menu, on a local map or on a Valve server.</summary>
    public string Server { get; private set; }
    /// <summary>CS2 is on a Valve server (matchmaking, through Valve's relays).</summary>
    public bool OnValve { get; private set; }

    static readonly TimeSpan HintWindow = TimeSpan.FromSeconds(30);
    Hint _hint;
    DateTime _hintAt;
    KickKind _kind;
    string _line, _server;
    bool _banCode;
    int? _signOn;

    /// <summary>One console line. Connect lines move CS2 somewhere else; a disconnect line counts if it's the strongest of the batch.</summary>
    public void Feed(string line, DateTime now)
    {
        if (string.IsNullOrEmpty(line)) return;
        if (Cs2Console.IsConnectLine(line))
        {
            OnValve = Cs2Console.IsValveServer(line);
            // The menu (loopback) or a Valve relay counts too: a later kick there is not about the last community server.
            // The kick read before it keeps the server it happened on; joining another community server drops it.
            Server = Cs2Console.ConnectedServer(line);
            // What the last server said doesn't follow CS2 to the next one
            if (Server != null || OnValve) { Reset(); _hint = null; }
            return;
        }
        if (OnValve) return;
        if (Cs2Console.HintOf(line) is Hint h) { _hint = h; _hintAt = now; }
        var k = Cs2Console.Classify(line);
        if (Cs2Console.IsBanCode(line)) _banCode = true;
        // The furthest the join got, from this disconnect's own lines
        if (k != KickKind.None) _signOn = Cs2Console.SignOnState(line) ?? _signOn;
        if (k != KickKind.None && Cs2Console.Stronger(_kind, k) != _kind) { _kind = k; _line = line; _server = Server; }
    }

    /// <summary>The disconnect of this batch, if any, and starts the next batch. Null when nothing happened (or only on a Valve server).</summary>
    public Disconnect Take(DateTime now)
    {
        if (_kind == KickKind.None) return null;
        var kind = _kind;
        var reason = Cs2Console.ReasonOf(_line);
        var why = Cs2Console.WhyOf(_line);
        void From(Hint h) { reason = h.Reason; why = h.Why; }
        int? minutes = Cs2Console.MinutesIn(_line) is int lm && Cs2Console.Classify(_line) == KickKind.Ban && !_line.Contains("NETWORK_DISCONNECT_") ? lm : null;
        var hint = _hint != null && now - _hintAt <= HintWindow ? _hint : null;
        // A code that already says why (a vote, AFK, team kills) is never changed by a message before it: a vote never becomes a ban
        // or a VPN block. A VPN notice (also the server's rules, said to everyone) doesn't change a full server either.
        if (Cs2Console.IsGameReason(_line) || (hint is { Vpn: true } && kind == KickKind.Full)) hint = null;
        if (hint != null && kind is KickKind.Kick or KickKind.Ban or KickKind.Full)
        {
            if (hint.Vpn) { kind = KickKind.Vpn; From(hint); }
            else if (hint.Ban && kind == KickKind.Kick) kind = KickKind.Ban;   // a ban plugin that kicks with a plain "kicked"
            else if (hint.Full && kind == KickKind.Kick) { kind = KickKind.Full; From(hint); }
            else if (hint.Reason != null && kind == KickKind.Kick && reason == null) From(hint);
            else if (hint.Full && kind == KickKind.Full) From(hint);
            minutes ??= hint.Minutes;
            _hint = null;   // used: a second disconnect doesn't take it again
        }
        // Kicked before getting into the game, with no reason given: a ban plugin refusing a banned player, but also a whitelist, Prime
        // only or a minimum Steam level. Said as a refused join, never marked as a ban.
        if (kind == KickKind.Kick && reason == null && _signOn is int st && st < 6) why = KickReason.RefusedJoin;
        // Full while already in the game: a reserved slots plugin made room
        if (kind == KickKind.Full && reason == null)
        {
            if (_signOn == 6) why = KickReason.ReservedSlot;
            else reason = Loc.T("the server is full");
        }
        if (kind == KickKind.Ban && reason == null && _banCode) why = KickReason.Banned;
        var d = new Disconnect(kind, _line, _server, reason, kind is KickKind.Ban or KickKind.Vpn ? minutes : null, _banCode, _signOn, why);
        Reset();
        return d;
    }

    void Reset() { _kind = KickKind.None; _line = _server = null; _banCode = false; _signOn = null; }

    /// <summary>CS2 closed: the next session starts nowhere, with nothing said before.</summary>
    public void Forget() { Server = null; OnValve = false; _hint = null; Reset(); }
}

/// <summary>
/// What CS2 writes to its console when it leaves a server ("Source2 engine networking summary"): UPSTREAM is what your PC sent,
/// DOWNSTREAM what the server sent. On mobile data the ping is usually fine and the trouble is upload jitter: your messages
/// reach the server late and it smooths them, which feels like lag.
/// </summary>
public sealed class NetReport
{
    public int Seconds { get; set; }
    public int? PingP50 { get; set; }
    public int? PingP95 { get; set; }
    public int? JitterUp { get; set; }
    public int? JitterDown { get; set; }
    /// <summary>Your messages that reached the server late and were corrected or smoothed (%).</summary>
    public double? UpLate { get; set; }
    /// <summary>Your messages the server missed because they came too late (%).</summary>
    public double? UpMissedLate { get; set; }
    /// <summary>Server ticks your PC missed because they came too late (%).</summary>
    public double? DownMissedLate { get; set; }
    /// <summary>Packets lost on the way, both directions.</summary>
    public int Dropped { get; set; }

    /// <summary>
    /// Late messages or late server ticks enough to feel in game (a guess from 4G matches, 58 to 64% late, until a
    /// wired match gives a baseline). A dropped packet now and then is not.
    /// </summary>
    public bool Laggy => UpLate >= 25 || UpMissedLate >= 2 || DownMissedLate >= 2;

    /// <summary>
    /// One short Log line, to compare matches by the phone's place, its IP and the time. CS2 writes the summary for each connection
    /// (a map change on a community server is a new one), so the time is that stretch only: "for the last 26 min", not "after 26 min",
    /// which read as the whole time on the server (9, 22 and 26 min in one 57 min stay).
    /// </summary>
    public string Line(string via, string server) =>
        $"CS2 network for the last {(Seconds >= 60 ? $"{Seconds / 60} min" : $"{Seconds} s")}" + (server != null ? $" on {server}" : "") + $" ({via}): "
        + $"ping {N(PingP50)} ms (P95 {N(PingP95)}), jitter {N(JitterUp)} ms up, {N(JitterDown)} ms down, "
        + $"your messages late {P(UpLate)}, lost late {P(UpMissedLate)}, server ticks lost late {P(DownMissedLate)}, "
        + Fmt.CountEn(Dropped, "packet") + " dropped.";

    /// <summary>
    /// What usually helps on mobile data, for a laggy match and at the end of Phone setup. Only things on the phone and the cable:
    /// no CS2 console commands (the CS:GO ones people pass around, like cl_interp, don't exist in CS2).
    /// </summary>
    public static string Tips(bool hotspot) => Tips(hotspot, false);

    /// <summary>The same in English, for the Log.</summary>
    public static string TipsEn(bool hotspot) => Tips(hotspot, true);

    static string Tips(bool hotspot, bool english)
    {
        var usb = Loc.T("Use the USB cable instead of the hotspot (Wi-Fi adds its own jitter). ");
        var rest = Loc.T("Turn off the phone's battery saver, use 5G if your plan and the area have it, and keep the phone a little away from the PC case (near a window helps the signal).");
        return english ? (hotspot ? Loc.En(usb) : "") + Loc.En(rest) : (hotspot ? usb : "") + rest;
    }

    static string N(int? v) => v?.ToString() ?? "?";
    static string P(double? v) => v is double d ? d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" : "?";
}

/// <summary>Reads the network summary from the console lines as they come; returns it once the summary ends.</summary>
public sealed class NetReportReader
{
    const RegexOptions O = RegexOptions.CultureInvariant | RegexOptions.Compiled;
    static readonly Regex Start = new(@"Source2 engine networking summary\.\s+([\d,]+) seconds", O);
    // Report lines are indented under [Client]; "[Client] Disconnecting from server" (one space) ends the summary.
    // Lines of other channels ("[Localization System] ...") can come in between and are skipped.
    static readonly Regex Body = new(@"\[Client\]\s{3,}(\S.*)$", O);
    static readonly Regex ClientLine = new(@"\[Client\]", O);
    static readonly Regex Pct = new(@"^[\d,]+ \(([\d.]+)%\)\s+([\d,]+) \([\d.]+%\) dropped\s+[\d,]+ \(([\d.]+)%\) late", O);
    static readonly Regex P50 = new(@"\bP50:(\d+)", O);
    static readonly Regex P95 = new(@"\bP95:(\d+)", O);
    static readonly Regex Lost = new(@"^[\d,]+ \([\d.]+%\)\s+([\d,]+) \([\d.]+%\) dropped", O);

    NetReport _r;
    bool _down;
    int _skipped;

    /// <summary>
    /// Feeds one console line. Returns the finished summary on the first [Client] line after it (or a new summary), null otherwise.
    /// </summary>
    public NetReport Feed(string line)
    {
        if (line == null) return null;
        var s = Start.Match(line);
        if (s.Success)
        {
            var before = Flush();
            _r = new NetReport { Seconds = Int(s.Groups[1].Value) ?? 0 };
            return before;
        }
        if (_r == null) return null;
        var b = Body.Match(line);
        if (!b.Success)
        {
            // Another channel's line in the middle of the summary; a long run of them means the summary was cut short
            if (!ClientLine.IsMatch(line) && ++_skipped < 50) return null;
            return Flush();
        }
        var text = b.Groups[1].Value;
        var colon = text.IndexOf(':');
        var name = (colon < 0 ? text : text[..colon]).TrimEnd(' ', '.');
        var value = colon < 0 ? "" : text[(colon + 1)..].Trim();
        switch (name)
        {
            case "UPSTREAM (client->server)": _down = false; break;
            case "DOWNSTREAM (server->client)": _down = true; break;
            case "Corrected/smoothed" when !_down && Pct.Match(value) is { Success: true } m:
                _r.UpLate = Num(m.Groups[3].Value);
                break;
            case "Missed" when Pct.Match(value) is { Success: true } m:
                if (_down) _r.DownMissedLate = Num(m.Groups[3].Value); else _r.UpMissedLate = Num(m.Groups[3].Value);
                break;
            case "Misdelivered lifetime" when Lost.Match(value) is { Success: true } m:
                _r.Dropped += Int(m.Groups[1].Value) ?? 0;
                break;
            case "Jitter (ms)":
                if (_down) _r.JitterDown = Int(P50.Match(value).Groups[1].Value); else _r.JitterUp = Int(P50.Match(value).Groups[1].Value);
                break;
            case "Network ping (ms)":
                _r.PingP50 = Int(P50.Match(value).Groups[1].Value);
                _r.PingP95 = Int(P95.Match(value).Groups[1].Value);
                break;
        }
        return null;
    }

    /// <summary>
    /// The summary read so far, if it has numbers, and starts over. For CS2 closing right after it wrote one (quit from a match):
    /// no next line comes, and a half-read summary must not run into the next session.
    /// </summary>
    public NetReport Flush()
    {
        var done = _r;
        _r = null;
        _down = false;
        _skipped = 0;
        return done != null && (done.PingP50 != null || done.UpLate != null) ? done : null;
    }

    static double? Num(string v) => double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    static int? Int(string v) => int.TryParse(v.Replace(",", ""), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
}

/// <summary>Follows a growing text file: returns only the complete lines added since the last read.</summary>
public sealed class ConsoleTail
{
    string _path;
    long _pos = -1;

    public void Reset() { _path = null; _pos = -1; }

    /// <summary>The tail is already reading <paramref name="path"/> (false before its first read: it will start at the end).</summary>
    public bool Reading(string path) => path != null && path == _path && _pos >= 0;

    /// <summary>The whole lines in the last <paramref name="max"/> bytes of the file (none when it can't be read). Read only, shared.</summary>
    public static List<string> LastLines(string path, int max = 512 * 1024)
    {
        var lines = new List<string>();
        try
        {
            if (path == null || !File.Exists(path)) return lines;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, fs.Length - max);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[fs.Length - start];
            var n = 0;
            while (n < buf.Length) { var r = fs.Read(buf, n, buf.Length - n); if (r <= 0) break; n += r; }
            var text = Encoding.UTF8.GetString(buf, 0, n).Split('\n');
            // the first piece may be half a line (cut by the start), the last one still being written
            for (var i = start > 0 ? 1 : 0; i < text.Length - 1; i++)
            {
                var t = text[i].TrimEnd('\r');
                if (t.Length > 0) lines.Add(t);
            }
        }
        catch { }
        return lines;
    }

    /// <summary>
    /// The next <see cref="ReadNew"/> returns what comes after the file's end now (from the start if there is no file yet, or if it is
    /// started again shorter). For a file about to be written: CS2 just being opened.
    /// </summary>
    public void StartAt(string path)
    {
        _path = path;
        try { _pos = path != null && File.Exists(path) ? new FileInfo(path).Length : 0; } catch { _pos = 0; }
    }

    public List<string> ReadNew(string path)
    {
        var lines = new List<string>();
        if (path == null || !File.Exists(path)) return lines;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // First read: what is already there is old, start from the end.
            if (path != _path || _pos < 0) { _path = path; _pos = fs.Length; return lines; }
            if (fs.Length < _pos) _pos = 0;   // CS2 started the file again
            if (fs.Length == _pos) return lines;
            var start = Math.Max(_pos, fs.Length - 512 * 1024);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[fs.Length - start];
            var n = 0;
            while (n < buf.Length) { var r = fs.Read(buf, n, buf.Length - n); if (r <= 0) break; n += r; }
            // A line still being written stays for the next read.
            var end = Array.LastIndexOf(buf, (byte)'\n', Math.Max(0, n - 1));
            if (end < 0) { if (start > _pos) _pos = start; return lines; }
            _pos = start + end + 1;
            foreach (var l in Encoding.UTF8.GetString(buf, 0, end + 1).Split('\n'))
            {
                var t = l.TrimEnd('\r');
                if (t.Length > 0) lines.Add(t);
            }
        }
        catch { }
        return lines;
    }
}

/// <summary>
/// Which community server and map CS2 is on, from the console log, for <see cref="Cs2Console.Joined"/>: Feed gives a (server, map)
/// to raise when CS2 joins a server (map null) and when the map is said or changes there. Another "Connected to" (the menu, a
/// local map, a Valve server) ends it, and so does CS2 closing (Reset).
/// </summary>
public sealed class JoinWatch
{
    string _server, _map;

    public (string Server, string Map)? Feed(string line)
    {
        if (Cs2Console.IsConnectLine(line))
        {
            _server = Cs2Console.ConnectedServer(line);
            _map = null;
            return _server != null ? (_server, null) : null;
        }
        if (_server == null || Cs2Console.MapOf(line) is not string map || map == _map) return null;
        _map = map;
        return (_server, map);
    }

    public void Reset() => _server = _map = null;
}
