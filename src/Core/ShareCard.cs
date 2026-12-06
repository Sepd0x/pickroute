using System.Globalization;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>What a share card is about: the Network test's phone against home, or a server that had blocked your IP letting the phone's new one in.</summary>
public enum ShareKind { Compare, BanBeaten }

/// <summary>How much of the place goes on the card: none unless the person picks it.</summary>
public enum SharePlace { None, Region, City }

/// <summary>
/// One connection on the card, as it was measured: the ping at rest to a Valve relay, its jitter and loss, and the bufferbloat grade
/// under load. Null where it wasn't measured.
/// </summary>
public sealed record ShareSide(int? PingMs, int? JitterMs, int? LossPct, BloatGrade Grade)
{
    public bool Measured => PingMs != null || Grade != BloatGrade.Unknown;

    /// <summary>The Network test's last test under load of one connection (null when there is none or it didn't answer).</summary>
    public static ShareSide Of(NetLoad l) => l == null || l.Error != null && l.IdleMs == null ? null
        : new ShareSide(l.IdleMs, l.IdleMs == null ? null : l.IdleJitterMs, l.IdleMs == null ? null : l.IdleLossPct, l.Grade);
}

/// <summary>
/// What the card may say, and nothing else: numbers, words of a closed list, and a place from Valve's list of regions. No field
/// can hold an IP, a carrier, a network, an account or a server: the card can't print what it is never given.
/// </summary>
public sealed record ShareFacts
{
    public ShareKind Kind { get; init; }
    public ShareSide Phone { get; init; }
    public ShareSide Home { get; init; }
    /// <summary>A ban beaten: the new IP is in another /16 than the blocked one (null: not known).</summary>
    public bool? NewRange { get; init; }
    /// <summary>The Valve region of the measurement: its continent (Regions.ContinentOrder) and city. Shown only as asked.</summary>
    public string Continent { get; init; }
    public string City { get; init; }
    /// <summary>What of the place the person chose to show: nothing (the start), the continent, or the continent and the city.</summary>
    public SharePlace Place { get; init; }
    /// <summary>Hide usernames or streamer mode: no city and no date.</summary>
    public bool Hide { get; init; }
    /// <summary>When it was measured (local), for the date in the corner (never on a ban card: with the time, a server's admin could match it).</summary>
    public DateTime? When { get; init; }
}

/// <summary>One side of the card: its name, the ping in large, and jitter, loss and bufferbloat in one line under it.</summary>
public sealed record ShareColumn(string Label, string Ping, string Detail);

/// <summary>Everything the card prints, already in words. <paramref name="HeadlineGood"/>: the headline's second sentence, in Good (null for none).</summary>
public sealed record ShareCardText(string Kicker, string Headline, string HeadlineGood, IReadOnlyList<string> Chips, ShareColumn Home, ShareColumn Phone, string Diff,
    string Note, string Site, string Tagline, string Footer)
{
    public bool HasNumbers => Home != null && Phone != null;

    /// <summary>Every piece of text on the card, for the check that nothing personal is on it.</summary>
    public IEnumerable<string> All()
    {
        yield return Kicker;
        yield return Headline;
        yield return HeadlineGood;
        foreach (var c in Chips) yield return c;
        foreach (var col in new[] { Home, Phone }.Where(c => c != null)) { yield return col.Label; yield return col.Ping; yield return col.Detail; }
        yield return Diff;
        yield return Note;
        yield return Site;
        yield return Tagline;
        yield return Footer;
    }
}

/// <summary>
/// The share card: a picture to paste in Discord or Reddit. A factual connection report, not a boast: the server had blocked the old
/// IP and the phone's new one got in, and home and phone side by side as measured, even when the phone is worse (mobile data usually
/// has the higher ping, and the card always says so). Never an IP, a carrier, a network's name, an account, a server or a path:
/// <see cref="Safe"/> checks every word against those before the picture is made, and a word that leaks is left out.
/// </summary>
public static class ShareCard
{
    /// <summary>The site on every card.</summary>
    public const string Site = "sepd0x.github.io/pickroute";
    /// <summary>The picture's size in pixels at 1x (Discord and Reddit show 1200 by 630 whole); it is saved at 2x.</summary>
    public const int Width = 1200, Height = 630;
    /// <summary>Within this many ms the two pings are "about the same".</summary>
    public const int SameMs = 5;

    /// <summary>A phone test and a home test this close together, to the same relay, are one Test under load (one click tests both).</summary>
    public static readonly TimeSpan SameRun = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The region and the date (UTC) of the Network test's card, from its last phone and home tests. Each test replaces only its own
    /// side, so the two can come from different days or relays: the card has one place and one date, so a region only when both
    /// were measured to it, and a date only when both come from the same Test under load. With one side, that side's.
    /// </summary>
    public static (string Region, DateTime? Utc) CompareOf(NetLoad phone, NetLoad home)
    {
        if (phone == null || home == null) { var one = phone ?? home; return (one?.Region, one?.Utc); }
        var sameRun = phone.Region == home.Region && (phone.Utc - home.Utc).Duration() <= SameRun;
        return (phone.Region == home.Region ? phone.Region : null, sameRun ? (phone.Utc > home.Utc ? phone.Utc : home.Utc) : null);
    }

    public static ShareCardText Build(ShareFacts f)
    {
        var chips = new List<string>();
        var ban = f.Kind == ShareKind.BanBeaten;
        var headline = ban ? Loc.T("Old IP blocked.") : Loc.T("Home vs. mobile data");
        var good = ban ? Loc.T("Connected on a new IP.") : null;
        if (f.Kind == ShareKind.BanBeaten)
            chips.Add(f.NewRange switch { true => Loc.T("New IP, new range"), false => Loc.T("New IP, same range"), _ => Loc.T("New IP") });
        if (Place(f) is string place) chips.Add(place);

        ShareColumn home = null, phone = null;
        string diff = null;
        if (f.Phone?.Measured == true || f.Home?.Measured == true)
        {
            home = Column(Loc.T("Home"), f.Home);
            phone = Column(Loc.T("Phone"), f.Phone);
            diff = Diff(f.Phone?.PingMs, f.Home?.PingMs);
        }
        var date = f.Hide || f.Kind == ShareKind.BanBeaten || f.When is not DateTime w ? null : w.ToString("d MMM yyyy", Loc.Culture);
        var footer = Loc.T("No IPs or names on this card") + (date != null ? "  ·  " + date : "");
        return new ShareCardText(Loc.T("CS2 connection report"), headline, good, chips, home, phone, diff, Note(f), Site,
            Loc.T("Free Windows app · CS2 through your phone's mobile data"), footer);
    }

    static ShareColumn Column(string label, ShareSide s) => new(label, Ms(s?.PingMs),
        string.Join("   ", new[]
        {
            Loc.F("Jitter {0}", Ms(s?.JitterMs)), Loc.F("Loss {0}", Pct(s?.LossPct)),
            Loc.F("Bufferbloat {0}", s == null || s.Grade == BloatGrade.Unknown ? "—" : Bufferbloat.GradeText(s.Grade)),
        }));

    /// <summary>Under the phone's ping: "+34 ms against home", "−12 ms against home", "same as home"; null without both.</summary>
    public static string Diff(int? phone, int? home)
    {
        if (phone is not int p || home is not int h) return null;
        var d = p - h;
        if (Math.Abs(d) <= SameMs) return Loc.T("about the same as home");
        return Loc.F("{0} ms against home", (d > 0 ? "+" : "−") + Math.Abs(d).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Nothing unless picked; "Europe" for the region; "Europe · Madrid" for the city, never with Hide usernames (the region then).
    /// Null with no continent of Valve's list.
    /// </summary>
    public static string Place(ShareFacts f)
    {
        if (f.Place == SharePlace.None || string.IsNullOrWhiteSpace(f.Continent) || !Regions.ContinentOrder.Contains(f.Continent)) return null;
        var continent = Loc.T(f.Continent);
        return f.Place == SharePlace.City && !f.Hide && !string.IsNullOrWhiteSpace(f.City) ? continent + " · " + f.City : continent;
    }

    /// <summary>
    /// The line under the numbers, honest either way and always there: mobile data usually has the higher ping, a lower ping on the
    /// phone is said only when it is lower by more than <see cref="SameMs"/>, and with nothing measured it says so.
    /// </summary>
    public static string Note(ShareFacts f)
    {
        var ban = f.Kind == ShareKind.BanBeaten;
        int? p = f.Phone?.PingMs, h = f.Home?.PingMs;
        if (p is int phone && h is int home)
        {
            if (phone - home > SameMs)
                return ban ? Loc.T("Mobile data usually has a higher ping than home. The trade-off here: a new IP.")
                    : Loc.T("Mobile data usually has a higher ping than home, and here it does.");
            if (home - phone > SameMs) return Loc.T("Lower ping on the phone this time. Mobile data usually has a higher one.");
            return Loc.T("About the same ping on both this time. Mobile data usually has a higher one.");
        }
        if (p != null) return Loc.T("Home not measured, so nothing is compared. Mobile data usually has a higher ping.");
        if (h != null) return Loc.T("Phone not measured, so nothing is compared. Mobile data usually has a higher ping.");
        return ban ? Loc.T("Ping not measured. Mobile data usually has a higher ping than home.") : Loc.T("Not measured yet.");
    }

    static string Ms(int? ms) => ms is int m ? Loc.F("{0} ms", m.ToString(CultureInfo.InvariantCulture)) : "—";
    static string Pct(int? pct) => pct is int p ? p.ToString(CultureInfo.InvariantCulture) + " %" : "—";

    // ------------------------------------------------------------ Nothing personal on it

    static readonly Regex Ipv4 = new(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", RegexOptions.CultureInvariant);
    static readonly Regex Ipv6 = new(@"\b[0-9a-f]{1,4}(?::[0-9a-f]{0,4}){2,7}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex PathLike = new(@"[a-z]:\\|\\\\|/users/|steamapps", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The first word a text gives away, or null: an IPv4 or IPv6 address, a path, or one of <paramref name="personal"/> (accounts,
    /// servers, carriers, networks, the home city; words under 3 letters are left out, they would match everything).
    /// </summary>
    public static string Leak(string text, IEnumerable<string> personal)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (Ipv4.Match(text) is { Success: true } m4) return m4.Value;
        if (Ipv6.Match(text) is { Success: true } m6) return m6.Value;
        if (PathLike.Match(text) is { Success: true } mp) return mp.Value;
        foreach (var w in personal ?? Enumerable.Empty<string>())
        {
            var word = w?.Trim();
            if (word == null || word.Length < 3) continue;
            if (Regex.IsMatch(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(word) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return word;
        }
        return null;
    }

    /// <summary>Every piece of text on the card that gives something away (empty: the card is safe).</summary>
    public static List<string> Leaks(ShareCardText card, IEnumerable<string> personal)
    {
        var words = personal?.Where(w => !string.IsNullOrWhiteSpace(w)).ToList() ?? new();
        return card.All().Where(t => Leak(t, words) != null).ToList();
    }

    /// <summary>
    /// The card with each leaking piece left out (a chip, the note) or blanked (the numbers can only hold numbers, so they never
    /// leak). The app's own words (kicker, headline, site, tagline, footer, the columns' names): if one leaks, no card (null).
    /// </summary>
    public static ShareCardText Safe(ShareCardText card, IEnumerable<string> personal)
    {
        var words = personal?.Where(w => !string.IsNullOrWhiteSpace(w)).ToList() ?? new();
        bool Ok(string t) => Leak(t, words) == null;
        if (!new[] { card.Kicker, card.Headline, card.HeadlineGood, card.Site, card.Tagline, card.Footer, card.Home?.Label, card.Phone?.Label }.All(Ok)) return null;
        ShareColumn Col(ShareColumn c) => c == null ? null : c with { Ping = Ok(c.Ping) ? c.Ping : "—", Detail = Ok(c.Detail) ? c.Detail : "" };
        return card with
        {
            // "Europe · Lisboa" with the home city in it keeps "Europe"
            Chips = card.Chips.Select(c => Ok(c) ? c : c.Split(" · ")[0] is var first && first != c && Ok(first) ? first : null).Where(c => c != null).ToList(),
            Home = Col(card.Home), Phone = Col(card.Phone),
            Diff = Ok(card.Diff) ? card.Diff : null,
            Note = Ok(card.Note) ? card.Note : "",
        };
    }

    /// <summary>The file name offered when saving: no name or server in it, only the date.</summary>
    public static string FileName(DateTime local) => "pickroute-result-" + local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".png";
}
