namespace SRT.Core;

/// <summary>
/// Whether a new IP is in a range worth keeping, for "Keep changing until the IP is in a new range" and the note after a change.
/// It counts against the IP the phone had before the change and the ranges where one of your accounts was banned: those are the
/// ranges a server may still refuse. Any other range the carrier gave before is fine: with a carrier that has only a few, comparing
/// with every earlier IP refused them all, and every Change IP used every attempt.
/// </summary>
public static class IpRangeRule
{
    public enum Verdict
    {
        /// <summary>Another range than before, with no ban known in it.</summary>
        New,
        /// <summary>The range the phone was in before the change.</summary>
        SameAsBefore,
        /// <summary>Another range, but one of your accounts was banned on an IP in it.</summary>
        Banned,
        /// <summary>As <see cref="Banned"/>, and so is every other range the carrier gave lately: changing on finds nothing better.</summary>
        BannedLikeTheRest,
    }

    /// <summary>The earlier IPs it takes to say the carrier has no other range: with fewer, one not seen yet may still come.</summary>
    public const int EnoughSeen = 10;

    /// <param name="got">The new IP.</param>
    /// <param name="before">The phone's IP before the change (null: not known).</param>
    /// <param name="banned">The IPs your accounts were banned on (<see cref="BannedIps"/>).</param>
    /// <param name="seen">The phone's earlier IPs, one per change.</param>
    public static Verdict Of(string got, string before, IReadOnlyCollection<string> banned, IReadOnlyCollection<string> seen)
    {
        if (IpRange.Slash16(got) == null) return Verdict.New;
        if (IpRange.Same16(got, before)) return Verdict.SameAsBefore;
        if (IpRange.FirstSame16(got, banned) == null) return Verdict.New;
        var rest = (seen ?? []).Where(ip => IpRange.Slash16(ip) != null && !IpRange.Same16(ip, before)).ToList();
        return seen?.Count >= EnoughSeen && rest.Count > 0 && rest.All(ip => IpRange.FirstSame16(ip, banned) != null) ? Verdict.BannedLikeTheRest : Verdict.Banned;
    }

    /// <summary>Change IP tries again for another range: not for one that is as good as any the carrier has.</summary>
    public static bool ChangeAgain(Verdict v) => v is Verdict.SameAsBefore or Verdict.Banned;

    /// <summary>
    /// The IPs of the bans that still count: the one the server saw when it is known, else (a ban marked by hand) the one the phone
    /// had at that time, from the history (newest first).
    /// </summary>
    public static List<string> BannedIps(IEnumerable<ServerBan> bans, IReadOnlyCollection<IpHistoryEntry> history) =>
        (bans ?? []).Where(b => b is { Over: false })
            .Select(b => !string.IsNullOrEmpty(b.Ip) ? b.Ip : history?.FirstOrDefault(h => h.Time <= b.At)?.Ip)
            .Where(ip => ip != null).Distinct().ToList();
}
