using System.Globalization;

namespace SRT.Core;

/// <summary>The Network test's answer: can you play, and how well.</summary>
public enum NetVerdict { Good, Issues, Broken }

/// <summary>A line of a run as the history keeps it: its key (a closed list, <see cref="Telemetry.DiagKeys"/>) and its level. Never its text.</summary>
public sealed class NetLine
{
    public string Key { get; set; }
    public DiagLevel Level { get; set; }
}

/// <summary>
/// One run of the Network test as the history keeps it: the answer, the kind of connection (usb, hotspot, home, none), numbers and the
/// lines' keys. No IP, no network or phone name, no text: what a line found can name an address, so only its key and level stay.
/// </summary>
public sealed class NetRun
{
    public DateTime Utc { get; set; }
    public NetVerdict Verdict { get; set; }
    public bool NoInternet { get; set; }
    public string Via { get; set; }
    public bool Protected { get; set; }
    public int Seconds { get; set; }
    public List<NetLine> Lines { get; set; } = new();
    public SteamVerdict Steam { get; set; }
    /// <summary>CS2 matchmaking at Valve (Unknown without a Steam Web API key).</summary>
    public ServiceLevel Matchmaking { get; set; }
    public bool HasKey { get; set; }
    /// <summary>This PC's Steam drops from Valve in the last 30 minutes.</summary>
    public int Drops { get; set; }
    public int? DnsMs { get; set; }
    public int? RelayMs { get; set; }
}

/// <summary>A test under load on one connection ("phone" or "home"), as the history keeps it: the grade and the ping's numbers only.</summary>
public sealed class NetLoad
{
    public DateTime Utc { get; set; }
    public string Via { get; set; }
    public BloatGrade Grade { get; set; }
    public int? IdleMs { get; set; }
    /// <summary>The ping at rest's jitter and loss (null in a file from before they were kept, or with no answer).</summary>
    public int? IdleJitterMs { get; set; }
    public int? IdleLossPct { get; set; }
    /// <summary>The region of the relay pinged (its id in the Regions list, city and country, like "madrid-spain"): the share card's place, only if asked.</summary>
    public string Region { get; set; }
    public int? DownMs { get; set; }
    public int? UpMs { get; set; }
    /// <summary>What the test used, in whole MB.</summary>
    public int Mb { get; set; }
    public bool Protected { get; set; }
    /// <summary>null, or Bufferbloat's own word: no-answer, limited, fast, no-load.</summary>
    public string Error { get; set; }
    /// <summary>The speed the download and the upload reached, whole Mbit/s (null when not measured, or in a file from before).</summary>
    public int? DownMbps { get; set; }
    public int? UpMbps { get; set; }
    /// <summary>The grade came from a load shorter than 2 s (<see cref="BloatResult.Short"/>).</summary>
    public bool Short { get; set; }

    public static NetLoad From(BloatResult r, DateTime utc, bool protectedOn, string region = null) => r == null ? null : new NetLoad
    {
        Utc = utc, Via = r.Via == "phone" ? "phone" : "home", Grade = r.Grade, IdleMs = r.Idle?.NoAnswer == false ? r.Idle.AvgMs : null,
        IdleJitterMs = r.Idle?.NoAnswer == false ? r.Idle.JitterMs : null, IdleLossPct = r.Idle?.NoAnswer == false ? r.Idle.LossPct : null,
        Region = RegionId(region) ? region : null,
        DownMs = r.DownIncreaseMs, UpMs = r.UpIncreaseMs, Mb = (int)Math.Ceiling(r.BytesUsed / 1_000_000.0), Protected = protectedOn,
        Error = r.Error is "no-answer" or "limited" or "fast" or "no-load" ? r.Error : null,
        DownMbps = r.DownMbps, UpMbps = r.UpMbps, Short = r.Short,
    };

    /// <summary>
    /// A region id as <see cref="Regions.Group"/> makes it: letters and digits joined by dashes ("madrid-spain", "são-paulo-brazil"), up
    /// to 64 characters. No dots, colons or slashes, so never an IP or a path.
    /// </summary>
    public static bool RegionId(string id) =>
        id is { Length: > 0 and <= 64 } && id[0] != '-' && id[^1] != '-' && id.All(c => char.IsLetterOrDigit(c) || c == '-');
}

/// <summary>
/// The Network test's history in SRT_Dados (network-tests.json): the last <see cref="Max"/> runs, newest first, and the last test under
/// load of the phone and of home. Gone with Settings > Remove everything and with --restore (<see cref="Forget"/>).
/// </summary>
public sealed class NetworkHistory
{
    public const int Max = 20;
    public const string FileName = "network-tests.json";

    public List<NetRun> Runs { get; set; } = new();
    public NetLoad Phone { get; set; }
    public NetLoad Home { get; set; }

    /// <summary>A run goes first; the oldest past <see cref="Max"/> go.</summary>
    public void Add(NetRun run)
    {
        if (run == null) return;
        Runs.Insert(0, run);
        if (Runs.Count > Max) Runs.RemoveRange(Max, Runs.Count - Max);
    }

    /// <summary>A test under load replaces the last one of its connection.</summary>
    public void AddLoad(NetLoad load)
    {
        if (load == null) return;
        if (load.Via == "phone") Phone = load; else Home = load;
    }

    /// <summary>The history from the file. A file written by hand or by another version can say "Runs": null or "Lines": null: those are empty lists here.</summary>
    public static NetworkHistory Load(string path)
    {
        var h = Store.FillLists(Store.Load(path, () => new NetworkHistory()) ?? new NetworkHistory());
        // More than Max in a file from another version or written by hand: the first Max stay (newest first, as Add keeps them)
        if (h.Runs.Count > Max) h.Runs.RemoveRange(Max, h.Runs.Count - Max);
        foreach (var r in h.Runs) Store.FillLists(r);
        return h;
    }

    public void Save(string path) => Store.Save(path, this);

    /// <summary>
    /// Deletes the history and the copies its saves leave (.prev, .tmp), never through a link (<see cref="Paths.NoLink"/>: as admin, a
    /// junction on the way would delete somewhere else). True when nothing of it is left.
    /// </summary>
    public static bool Forget(string path)
    {
        var ok = true;
        foreach (var f in new[] { path, path + ".prev", path + AppIds.Files.TmpSuffix })
            try { if (File.Exists(f)) File.Delete(Paths.NoLink(f)); }
            catch { ok = false; }
        return ok;
    }
}

/// <summary>
/// The Network test page's words and rules, without a window: the answer (Good, Playable with issues, Broken) from the diagnosis
/// (<see cref="Diagnosis"/>), what to do first, the evidence in one line, what changed since the run before, phone against home
/// under load (<see cref="Bufferbloat"/>) and Steam.
/// </summary>
public static class NetworkTest
{
    /// <summary>What a test under load may use, in MB: through the phone, and at home.</summary>
    public static int LoadMb => BloatBudget.Default.MaxMegabytes;
    public static int HomeLoadMb => BloatBudget.Home.MaxMegabytes;

    /// <summary>
    /// Nothing on the internet answers: no name resolved, no Valve relay answered and Steam's Web API didn't answer.
    /// </summary>
    public static bool NoInternet(IReadOnlyCollection<DnsProbe> dns, IReadOnlyDictionary<string, int> pings, SteamWebProbe web) =>
        (dns == null || dns.All(p => !p.Answered)) && (pings == null || pings.Values.All(v => v < 0)) && web?.Answered != true;

    /// <summary>
    /// Whether the internet works, for Steam's answer: a name resolved to a real address or a Valve relay answered. A name that only
    /// resolved to a local address is a filter answering, not the internet, so it proves nothing (false).
    /// </summary>
    public static bool Internet(IEnumerable<DnsProbe> dns, IEnumerable<int> pings) =>
        dns?.Any(p => p.Answered && !p.LocalOnly) == true || pings?.Any(v => v >= 0) == true;

    /// <summary>Steam's names resolved to a local address: a filter or ad blocker on this PC or network answers instead of Steam.</summary>
    public static bool LocalBlock(IEnumerable<DnsProbe> dns) => dns?.Any(p => p.Answered && p.LocalOnly) == true;

    /// <summary>
    /// Broken: nothing answers, Steam or CS2 matchmaking is down at Valve, or Steam's names don't resolve. Playable with issues: something
    /// to fix or to watch. Good: nothing.
    /// </summary>
    public static NetVerdict VerdictOf(IEnumerable<DiagItem> items, bool noInternet, SteamVerdict steam)
    {
        var list = items?.Where(i => i != null).ToList() ?? new();
        if (noInternet || steam is SteamVerdict.SteamDown or SteamVerdict.Cs2Down || list.Any(i => i.Key == "dns" && i.Level == DiagLevel.Bad)) return NetVerdict.Broken;
        return list.Any(i => i.Level is DiagLevel.Bad or DiagLevel.Warn) ? NetVerdict.Issues : NetVerdict.Good;
    }

    public static string VerdictWord(NetVerdict v) => v switch
    {
        NetVerdict.Good => Loc.T("Good"),
        NetVerdict.Issues => Loc.T("Playable with issues"),
        _ => Loc.T("Broken"),
    };

    /// <summary>The answer in large: Broken says why when it is one thing.</summary>
    public static string Title(NetRun r) => r.Verdict != NetVerdict.Broken ? VerdictWord(r.Verdict)
        : r.NoInternet ? Loc.T("Broken: nothing on the internet answers")
        : r.Steam == SteamVerdict.SteamDown ? Loc.T("Broken: Steam is down at Valve")
        : r.Steam == SteamVerdict.Cs2Down ? Loc.T("Broken: CS2 matchmaking is down at Valve")
        : r.Lines.Any(l => l.Key == "dns" && l.Level == DiagLevel.Bad) ? Loc.T("Broken: Steam's addresses don't load")
        : VerdictWord(r.Verdict);

    /// <summary>The connection tested, before the line under the answer: "Phone, USB cable".</summary>
    public static string ViaText(string via) => via switch
    {
        "usb" => Loc.T("Phone, USB cable"),
        "hotspot" => Loc.T("Phone, Wi-Fi hotspot"),
        "home" => Loc.T("Home network"),
        _ => Loc.T("No connection"),
    };

    /// <summary>The connection in the title's line: "USB cable".</summary>
    public static string ViaShort(string via) => via switch
    {
        "usb" => Loc.T("USB cable"),
        "hotspot" => Loc.T("Wi-Fi hotspot"),
        "home" => Loc.T("home network"),
        _ => Loc.T("no connection"),
    };

    /// <summary>A time on the page: "16:42" today, "Yesterday 21:10", else "3 Dec 21:10".</summary>
    public static string When(DateTime local, DateTime nowLocal)
    {
        var hm = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == nowLocal.Date) return hm;
        if (local.Date == nowLocal.Date.AddDays(-1)) return Loc.F("Yesterday {0}", hm);
        return local.ToString("d MMM", Loc.Culture) + " " + hm;
    }

    /// <summary>The line under the title: "Last run 16:42", "3 s", "USB cable", "protected"; with nothing answering, "no connection".</summary>
    public static List<string> SummaryParts(NetRun r, DateTime nowLocal)
    {
        if (r == null) return new() { Loc.T("Not run yet") };
        var parts = new List<string> { Loc.F("Last run {0}", When(r.Utc.ToLocalTime(), nowLocal)), Loc.F("{0} s", Math.Max(1, r.Seconds)) };
        if (r.NoInternet) parts.Add(Loc.T("no connection"));
        else
        {
            parts.Add(ViaShort(r.Via));
            if (r.Via is "usb" or "hotspot") parts.Add(r.Protected ? Loc.T("protected") : Loc.T("not protected"));
        }
        return parts;
    }

    /// <summary>"7 checks · 1 to fix · 1 to watch" (the parts that are 0 left out).</summary>
    public static string Counts(NetRun r)
    {
        int fix = r.Lines.Count(l => l.Level == DiagLevel.Bad), watch = r.Lines.Count(l => l.Level == DiagLevel.Warn);
        var parts = new List<string> { Loc.F("{0} checks", r.Lines.Count) };
        if (fix > 0) parts.Add(Loc.F("{0} to fix", fix));
        if (watch > 0) parts.Add(Loc.F("{0} to watch", watch));
        return string.Join(" · ", parts);
    }

    /// <summary>The first letter in lower case, unless the word is a name or short form ("CS2", "DNS", "Steam").</summary>
    static string Lower(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length < 2 || !char.IsUpper(s[0]) || !char.IsLower(s[1]) || s.StartsWith("Steam", StringComparison.Ordinal)
            || s.StartsWith("Valve", StringComparison.Ordinal) || s.StartsWith("Windows", StringComparison.Ordinal)) return s;
        return s[..1].ToLower(Loc.Culture) + s[1..];   // text for the screen, in the app's language
    }

    /// <summary>
    /// The line under the answer, always with the connection tested: "Phone, USB cable: the closest allowed region is 96 ms away. Fix 1
    /// first." <paramref name="items"/>: this run's lines with their text (null: a run read back from the history, said by its count).
    /// </summary>
    public static string Line(NetRun r, IReadOnlyCollection<DiagItem> items)
    {
        var via = ViaText(r.Via) + ": ";
        if (r.NoInternet)
            return via + (r.Lines.Any(l => l.Key == "data" && l.Level == DiagLevel.Bad) ? Loc.T("its mobile data is off, so CS2 and Steam can't connect.")
                : Loc.T("nothing answers, so CS2 and Steam can't connect."));
        if (r.Verdict == NetVerdict.Good) return via + Loc.T("nothing wrong found.");
        var fix = r.Lines.Count(l => l.Level == DiagLevel.Bad);
        var first = Diagnosis.Order(items ?? Array.Empty<DiagItem>()).FirstOrDefault(i => i.Level is DiagLevel.Bad or DiagLevel.Warn);
        var firstKey = items != null ? first?.Key : r.Lines.Where(l => l.Level is DiagLevel.Bad or DiagLevel.Warn).OrderBy(l => (int)l.Level).FirstOrDefault()?.Key;
        var what = firstKey is "relays" or "regions" && r.RelayMs is int ms ? Loc.F("the closest region you allow is far, so matches start at {0} ms.", ms)
            : first == null ? Loc.F("{0} to fix, {1} to watch.", fix, r.Lines.Count(l => l.Level == DiagLevel.Warn))
            : Lower(string.IsNullOrEmpty(first.Detail) ? first.Title + "." : first.Detail);
        return via + what + (fix > 0 ? " " + Loc.T("Fix 1 first.") : "");
    }

    /// <summary>A line's short name in "changed since" and in Earlier runs.</summary>
    static string Word(string key, DiagLevel level) => key switch
    {
        "dns" => level == DiagLevel.Bad ? Loc.T("DNS failing") : Loc.T("DNS slow"),
        "relays" or "regions" => Loc.T("region far"),
        "phone" or "egress" => Loc.T("phone offline"),
        "data" => Loc.T("mobile data was off"),
        "steamstatus" => Loc.T("Steam at Valve"),
        "quality" => Loc.T("weak signal"),
        "firewall" => Loc.T("Firewall off"),
        "vpn" => Loc.T("VPN app on"),
        "steam" => Loc.T("Steam not through the phone"),
        _ => Loc.T("a check failed"),
    };

    /// <summary>Earlier runs' words after the answer: "region far, DNS slow"; "no connection" when nothing answered; empty when Good.</summary>
    public static string Reason(NetRun r)
    {
        if (r.NoInternet) return Loc.T("no connection");
        var words = r.Lines.Where(l => l.Level is DiagLevel.Bad or DiagLevel.Warn).OrderBy(l => (int)l.Level).Select(l => Word(l.Key, l.Level)).Distinct().Take(2);
        return string.Join(", ", words);
    }

    /// <summary>
    /// What changed since the run before, for the answer's right: "changed since 16:05: DNS slower"; "same as 16:05"; empty for the first
    /// run. A line counts when its level moved (a line not checked in one of them doesn't).
    /// </summary>
    public static string Changed(NetRun now, NetRun before, DateTime nowLocal)
    {
        if (now == null || before == null) return "";
        var at = When(before.Utc.ToLocalTime(), nowLocal);
        var words = new List<string>();
        if (now.NoInternet && !before.NoInternet) words.Add(now.Lines.Any(l => l.Key is "data" or "phone" or "egress" && l.Level == DiagLevel.Bad) ? Loc.T("phone offline") : Loc.T("connection lost"));
        else if (!now.NoInternet && before.NoInternet) words.Add(Loc.T("connection back"));
        else
            foreach (var l in now.Lines)
            {
                var b = before.Lines.FirstOrDefault(x => x.Key == l.Key);
                if (b == null || b.Level == DiagLevel.Skipped || l.Level == DiagLevel.Skipped || b.Level == l.Level) continue;
                var worse = l.Level < b.Level;
                words.Add(l.Key switch
                {
                    "dns" => worse ? Loc.T("DNS slower") : Loc.T("DNS faster"),
                    "relays" or "regions" => worse ? Loc.T("regions farther") : Loc.T("regions closer"),
                    "phone" or "egress" or "data" => worse ? Loc.T("phone offline") : Loc.T("phone back"),
                    "steamstatus" => worse ? Loc.T("Steam worse") : Loc.T("Steam better"),
                    "quality" => worse ? Loc.T("signal weaker") : Loc.T("signal better"),
                    _ => worse ? Loc.T("a check got worse") : Loc.T("a check got better"),
                });
            }
        words = words.Distinct().Take(2).ToList();
        return words.Count == 0 ? Loc.F("same as {0}", at) : Loc.F("changed since {0}: {1}", at, string.Join(", ", words));
    }

    /// <summary>
    /// A line of What to do: what, why or how, and where it goes ("regions", "phone", or null). <paramref name="Help"/>: a ? that says
    /// the line again in a dialog (a line found by the test; not Run it again).
    /// </summary>
    public sealed record Todo(string What, string How, string Go, bool Help = true);

    /// <summary>
    /// What to do, numbered: to fix first, then to watch. A far region says "Allow a closer region" and opens Regions; the phone's lines open
    /// Phone setup; the rest say what was found and what to do. With nothing answering, "Run it again" last. A run read back from the
    /// history has no text: its lines say their name and the fix (no IPs were kept to say more).
    /// </summary>
    public static List<Todo> TodoOf(NetRun r, IReadOnlyCollection<DiagItem> items)
    {
        var list = new List<Todo>();
        var source = items != null ? Diagnosis.Order(items).Where(i => i.Level is DiagLevel.Bad or DiagLevel.Warn).ToList()
            : r.Lines.Where(l => l.Level is DiagLevel.Bad or DiagLevel.Warn).OrderBy(l => (int)l.Level).Select(l => new DiagItem(l.Key, TitleOf(l.Key), l.Level, "", FixOf(l.Key))).ToList();
        // With nothing answering, Steam and the relays only say it again: Run it again stands for them
        if (r.NoInternet) source = source.Where(i => i.Key is not ("steamstatus" or "relays")).ToList();
        foreach (var i in source)
        {
            if (i.Key is "relays" or "regions") list.Add(new Todo(Loc.T("Allow a closer region"), string.IsNullOrEmpty(i.Detail) ? i.Fix : i.Detail, "regions"));
            else if (i.Key == "data") list.Add(new Todo(Loc.T("Turn on mobile data on the phone"), Loc.T("Or press Phone setup to connect it again."), "phone"));
            else if (i.Key is "phone" or "egress") list.Add(new Todo(string.IsNullOrEmpty(i.Detail) ? i.Title : i.Detail, i.Fix, "phone"));
            else list.Add(new Todo(string.IsNullOrEmpty(i.Detail) ? i.Title : i.Detail.TrimEnd('.'), i.Fix, null));
        }
        // through the phone, it is the phone that comes back; at home, the connection
        if (r.NoInternet) list.Add(new Todo(Loc.T("Run it again"), r.Via is "usb" or "hotspot" ? Loc.T("When the phone is back, to see the rest.") : Loc.T("When the connection is back, to see the rest."), null, false));
        return list;
    }

    /// <summary>Lines kept in the history on this PC that the stats never count (they are never to fix): CS2's max ping against the regions.</summary>
    public static readonly string[] LocalKeys = { "maxping" };

    /// <summary>A line's name by its key, for a run read back from the history.</summary>
    public static string TitleOf(string key) => key switch
    {
        "maxping" => Loc.T("CS2 max ping"),
        "phone" => Loc.T("Phone setup"),
        "dns" => Loc.T("Addresses (DNS)"),
        "relays" => Loc.T("Valve relays"),
        "steamstatus" => Loc.T("Steam status"),
        "vpn" => Loc.T("VPN app"),
        _ => Telemetry.CheckKeys.FirstOrDefault(p => p.Value == key).Key is string t ? Loc.T(t) : key,
    };

    static string FixOf(string key) => key switch
    {
        "phone" => Loc.T("Press Phone setup on the Connection page."),
        "dns" => Loc.T("Restart the router or the phone's mobile data. If it keeps failing, set another DNS (like 1.1.1.1) in Windows."),
        "relays" => Loc.T("Allow a closer region on the Regions page."),
        "steamstatus" => Loc.T("Try again in a few minutes."),
        "maxping" => Loc.T("In CS2: Settings > Game > Max Acceptable Matchmaking Ping."),
        _ => Diagnosis.CheckFix(key),
    };

    /// <summary>What a line that is fine says in the evidence.</summary>
    static string FineWord(string key, string phone) => key switch
    {
        "phone" => string.IsNullOrEmpty(phone) ? Loc.T("phone ready") : Loc.F("phone ready ({0})", phone),
        "egress" => Loc.T("phone connected"),
        "routes" => Loc.T("servers through the phone"),
        "cs2" => Loc.T("CS2 through the phone"),
        "kill" => Loc.T("blocked if the phone drops"),
        "firewall" => Loc.T("Windows Firewall on"),
        "diff" => Loc.T("phone IP not your home IP"),
        "data" => Loc.T("mobile data on"),
        "quality" => Loc.T("good signal"),
        "steam" => Loc.T("Steam through the phone"),
        "dns" => Loc.T("Steam's addresses load"),
        "relays" => Loc.T("relays answer"),
        "steamstatus" => Loc.T("Steam answers"),
        "regions" => Loc.T("regions as you set them"),
        "maxping" => Loc.T("CS2 max ping fits the regions"),
        _ => null,
    };

    /// <summary>
    /// The evidence in one line: "Fine: phone ready (Pixel 8 · o2 · 5G), protected, Windows Firewall on, Steam answers, no drops in 30 min."
    /// Empty when nothing is fine.
    /// </summary>
    public static string Evidence(NetRun r, string phone)
    {
        var words = new List<string>();
        foreach (var l in r.Lines.Where(l => l.Level == DiagLevel.Ok))
        {
            if (FineWord(l.Key, phone) is string w) words.Add(w);
            if (l.Key == "phone" && r.Protected) words.Add(Loc.T("protected"));
        }
        if (r.Steam != SteamVerdict.Unknown && r.Drops == 0) words.Add(Loc.T("no drops in 30 min"));
        words = words.Distinct().ToList();
        return words.Count == 0 ? "" : Loc.T("Fine:") + " " + string.Join(", ", words) + ".";
    }

    // ------------------------------------------------------------ Phone against home

    /// <summary>Which keeps the ping lower under load ("phone", "home"), or null (one not measured, or within 10 ms): as <see cref="Bufferbloat.Better"/>.</summary>
    public static string Better(NetLoad phone, NetLoad home)
    {
        static int? Worst(NetLoad l) => l == null || l.Grade == BloatGrade.Unknown ? null : Math.Max(l.DownMs ?? 0, l.UpMs ?? 0);
        if (Worst(phone) is not int p || Worst(home) is not int h || Math.Abs(p - h) < 10) return null;
        return p < h ? "phone" : "home";
    }

    /// <summary>A cell: "39 ms", "+45 ms", the grade; "—" when not measured.</summary>
    public static string Ms(int? ms, bool plus) => ms is int m ? Loc.F("{0} ms", (plus ? "+" : "") + m.ToString(Loc.Culture)) : "—";

    public static string Grade(NetLoad l) => l == null || l.Grade == BloatGrade.Unknown ? "—" : Bufferbloat.GradeText(l.Grade);

    /// <summary>The Speed cell: "41↓ 12↑" (Mbit/s down and up), "—" when neither was measured.</summary>
    public static string Speed(NetLoad l) => l?.DownMbps == null && l?.UpMbps == null ? "—"
        : (l.DownMbps?.ToString(Loc.Culture) ?? "?") + "↓ " + (l.UpMbps?.ToString(Loc.Culture) ?? "?") + "↑";

    /// <summary>Why a test under load gave no grade, after "Home: no grade, ".</summary>
    public static string NoGradeWhy(string error) => error switch
    {
        "no-answer" => Loc.T("the Valve relay didn't answer the ping"),
        "limited" => Loc.T("the speed test server asked to wait a minute"),
        "fast" => Loc.T("the line moved the test's data before the first ping"),
        _ => Loc.T("the download and upload didn't run"),
    };

    /// <summary>
    /// The conclusion under the table, first: which holds the ping better, what the grade means for CS2 (the worse one's), a test with
    /// no grade and why, and a grade from a short test. Empty when nothing was tested.
    /// </summary>
    public static string LoadAdvice(NetLoad phone, NetLoad home)
    {
        var parts = new List<string>();
        var better = Better(phone, home);
        if (better == "phone") parts.Add(Loc.T("The phone holds the ping better under load."));
        else if (better == "home") parts.Add(Loc.T("Home holds the ping better under load."));
        static string Who(NetLoad l) => l.Via == "phone" ? Loc.T("Phone") : Loc.T("Home");
        var graded = new[] { phone, home }.Where(l => l != null && l.Grade != BloatGrade.Unknown).ToList();
        if (graded.Count > 0)
        {
            var worst = graded.OrderByDescending(l => (int)l.Grade).First();
            var advice = Bufferbloat.Advice(worst.Grade, worst.Via == "phone");
            parts.Add(graded.Count == 2 && Bufferbloat.Advice(graded[0].Grade, graded[0].Via == "phone") == Bufferbloat.Advice(graded[1].Grade, graded[1].Via == "phone")
                ? Loc.F("Phone and home: {0}", advice) : Who(worst) + ": " + advice);
        }
        foreach (var l in new[] { phone, home }.Where(l => l != null && l.Grade == BloatGrade.Unknown))
            parts.Add(Loc.F("{0}: no grade, {1}.", Who(l), NoGradeWhy(l.Error)));
        foreach (var l in graded.Where(l => l.Short))
            parts.Add(Loc.F("{0}: the grade is approximate, the test lasted under 2 s.", Who(l)));
        return string.Join(" ", parts);
    }

    /// <summary>The details under the conclusion: when each was tested, and what a test uses.</summary>
    public static string LoadNote(NetLoad phone, NetLoad home, DateTime nowLocal)
    {
        var parts = new List<string>();
        string Tested(NetLoad l) => When(l.Utc.ToLocalTime(), nowLocal) + (l.Mb > 0 ? " (" + Loc.F("{0} MB", l.Mb) + ")" : "")
            + (l.Protected ? "" : ", " + Loc.T("with protection off"));
        if (phone != null && home != null)
            parts.Add(Loc.F("Phone tested {0}; home {1}.", Tested(phone), Lower(Tested(home))));
        else if (phone != null) parts.Add(Loc.F("Phone tested {0}.", Tested(phone)));
        else if (home != null) parts.Add(Loc.F("Home tested {0}; the phone is tested when it's connected.", Tested(home)));
        else parts.Add(Loc.T("Not tested yet: the ping at rest and while the line downloads and uploads."));
        parts.Add(Loc.F("A test uses up to {0} MB on the phone and {1} MB at home, about 15 s each.", LoadMb, HomeLoadMb));
        return string.Join(" ", parts);
    }

    // ------------------------------------------------------------ Steam

    /// <summary>A Steam row: its name, its mark (good, warn, bad, none) and what it says.</summary>
    public sealed record SteamRow(string Name, string Mark, string Text);

    /// <summary>Steam (Valve answers), CS2 matchmaking (only with a key and an answer) and Steam on this PC (its drops in 30 minutes).</summary>
    public static List<SteamRow> SteamRows(NetRun r)
    {
        var rows = new List<SteamRow>
        {
            r.Steam switch
            {
                SteamVerdict.Unknown or SteamVerdict.YourInternet => new SteamRow(Loc.T("Steam"), "none", Loc.T("Couldn't tell: Steam didn't answer.")),
                SteamVerdict.SteamDown => new SteamRow(Loc.T("Steam"), "bad", Loc.T("Down at Valve")),
                _ => new SteamRow(Loc.T("Steam"), "good", Loc.T("Fine")),
            },
        };
        if (r.Matchmaking != ServiceLevel.Unknown)
            rows.Add(r.Matchmaking switch
            {
                ServiceLevel.Ok => new SteamRow(Loc.T("CS2 matchmaking"), "good", Loc.T("Fine")),
                ServiceLevel.Slow => new SteamRow(Loc.T("CS2 matchmaking"), "warn", Loc.T("Slow at Valve right now")),
                _ => new SteamRow(Loc.T("CS2 matchmaking"), "bad", Loc.T("Down at Valve")),
            });
        rows.Add(r.Drops switch
        {
            0 => new SteamRow(Loc.T("Steam on this PC"), "good", Loc.T("No drops in 30 min")),
            1 => new SteamRow(Loc.T("Steam on this PC"), "warn", Loc.T("Dropped once in 30 min")),
            _ => new SteamRow(Loc.T("Steam on this PC"), "warn", Loc.F("Dropped {0} times in 30 min", r.Drops)),
        });
        return rows;
    }

    /// <summary>The note under Steam: Valve's side ("a new IP won't help"), the key that would add matchmaking, and when it was checked.</summary>
    public static string SteamNote(NetRun r, DateTime nowLocal)
    {
        var parts = new List<string>();
        if (r.Steam == SteamVerdict.Cs2Slow || r.Matchmaking == ServiceLevel.Slow) parts.Add(Loc.T("Slow at Valve: a new IP won't help."));
        else if (SteamStatus.IsValves(r.Steam)) parts.Add(Loc.T("Down at Valve: a new IP won't help."));
        else if (!r.HasKey && !r.NoInternet) parts.Add(SteamStatus.NoKeyHint);
        parts.Add(Loc.F("Checked {0}.", When(r.Utc.ToLocalTime(), nowLocal)));
        return string.Join(" ", parts);
    }

    /// <summary>
    /// A run to keep: the lines' keys and levels only (keys outside the closed list become "check"), Steam's answer and the numbers.
    /// </summary>
    public static NetRun RunOf(IEnumerable<DiagItem> items, bool noInternet, SteamVerdict steam, ServiceLevel matchmaking, bool hasKey, int drops,
        string via, bool protectedOn, DateTime utc, int seconds, int? dnsMs, int? relayMs)
    {
        var list = items?.Where(i => i != null).ToList() ?? new();
        return new NetRun
        {
            Utc = utc, Verdict = VerdictOf(list, noInternet, steam), NoInternet = noInternet, Via = via is "usb" or "hotspot" or "home" ? via : "none",
            Protected = protectedOn, Seconds = seconds, Steam = steam, Matchmaking = matchmaking, HasKey = hasKey, Drops = drops, DnsMs = dnsMs, RelayMs = relayMs,
            Lines = list.Select(i => new NetLine { Key = Telemetry.DiagKeys.Contains(i.Key) || LocalKeys.Contains(i.Key) ? i.Key : "check", Level = i.Level }).ToList(),
        };
    }

    /// <summary>The relays line's detail with a closer region that is turned off: "…96 ms away; Frankfurt answers in 41 ms."</summary>
    public static string CloserHint(string detail, string city, int ms, int bestAllowed) =>
        city == null || ms < 0 || ms >= bestAllowed ? detail : detail.TrimEnd('.') + "; " + Loc.F("{0} answers in {1} ms.", city, ms);
}
