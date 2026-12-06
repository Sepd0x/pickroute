namespace SRT.Core;

/// <summary>
/// When CS2's weekly drops (the weekly care package) reset. Valve publishes no time. What the guides say, as of December 2026:
/// most put it on Wednesday at 01:00 UTC (Tuesday evening in the Americas); some tie it to US time, so it would move to 02:00 UTC in
/// the northern winter, or to 00:00 UTC in the summer. So the app counts down to 01:00 UTC and says "about": the reset is surely past
/// at 02:00 UTC (<see cref="SureAfter"/>), which is when the reminder comes, and it can't come before 00:00 UTC (<see cref="Earliest"/>).
/// The game's own XP bar tooltip has the exact time left.
/// </summary>
public static class DropReset
{
    /// <summary>The hour (UTC, on Wednesday) most sources give.</summary>
    public const int LikelyHourUtc = 1;
    /// <summary>How far the sources spread around it: an hour each way.</summary>
    public static readonly TimeSpan Spread = TimeSpan.FromHours(1);
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>The likely reset that started the week <paramref name="utc"/> is in (the last Wednesday 01:00 UTC at or before it).</summary>
    public static DateTime Last(DateTime utc)
    {
        utc = Utc(utc);
        var day = utc.Date.AddDays(-(((int)utc.DayOfWeek - (int)DayOfWeek.Wednesday + 7) % 7));
        var at = DateTime.SpecifyKind(day.AddHours(LikelyHourUtc), DateTimeKind.Utc);
        return at > utc ? at - Week : at;
    }

    /// <summary>The next likely reset after <paramref name="utc"/>.</summary>
    public static DateTime Next(DateTime utc) => Last(utc) + Week;

    /// <summary>The time left to the next likely reset.</summary>
    public static TimeSpan Left(DateTime utc) => Next(utc) - Utc(utc);

    /// <summary>The reset can't be before this (an hour before the likely time).</summary>
    public static DateTime Earliest(DateTime reset) => reset - Spread;

    /// <summary>The reset is surely past by this (an hour after the likely time): the reminder waits for it.</summary>
    public static DateTime SureAfter(DateTime reset) => reset + Spread;

    /// <summary>
    /// A drop claimed at <paramref name="claimedUtc"/> still counts at <paramref name="utc"/>: no reset can lie between them. A claim
    /// in the hour before the likely reset counts for the new week (the game offered a drop then, so it had reset); one before that
    /// hour is the week before's once the likely reset passed.
    /// </summary>
    public static bool StillCounts(DateTime claimedUtc, DateTime utc) => Utc(claimedUtc) >= Earliest(Last(utc)) && Utc(claimedUtc) <= Utc(utc) + Spread;

    /// <summary>
    /// The week (its likely reset) a drop claimed at <paramref name="claimedUtc"/> is kept under in the history: the same rule as
    /// <see cref="StillCounts"/>, so a claim in the hour before the likely reset is the new week's.
    /// </summary>
    public static DateTime WeekOf(DateTime claimedUtc) => Last(Utc(claimedUtc) + Spread);

    /// <summary>Within an hour of the likely reset: the countdown says "resetting about now".</summary>
    public static bool Near(DateTime utc)
    {
        utc = Utc(utc);
        var next = Next(utc);
        var last = Last(utc);
        return next - utc <= Spread || utc - last < Spread;
    }

    /// <summary>A local time turned to UTC; an unspecified one is taken as UTC already.</summary>
    public static DateTime Utc(DateTime t) => t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);

    /// <summary>What the countdown says: "about 2 d 5 h", or "resetting about now" within an hour of it.</summary>
    public static string CountdownText(DateTime utc) => Near(utc) ? Loc.T("Weekly drops: resetting about now") : Loc.F("Weekly drops reset in about {0}", Fmt.Left(Left(utc)));
}

/// <summary>One account's weekly drop, as this PC knows it. Stays in drops.json; nothing is sent anywhere.</summary>
public sealed class DropAccount
{
    /// <summary>A reminder for this account when the drops reset (also needs Settings.DropReminders).</summary>
    public bool Remind { get; set; }
    /// <summary>When you marked this account's drop as claimed (UTC). It counts until the next reset (<see cref="DropReset.StillCounts"/>).</summary>
    public DateTime? ClaimedAt { get; set; }
    /// <summary>CS2 hours on the public profile when this week (its <see cref="HoursWeek"/>, a likely reset) was first seen.</summary>
    public double? HoursAtWeekStart { get; set; }
    public DateTime? HoursWeek { get; set; }
    /// <summary>
    /// 1.2.0. The weeks (their likely reset, UTC) this account's drop was marked as claimed, newest first, at most
    /// <see cref="WeeklyDrops.HistoryWeeks"/>: the drop history. Only on this PC.
    /// </summary>
    public List<DateTime> Weeks { get; set; } = new();
}

/// <summary>1.2.0. Which accounts Accounts shows by their weekly drop (the link after the weekly drops line).</summary>
public enum DropFilter { All, Marked, NotMarked, Reminder }

/// <summary>
/// The weekly drops of every account: claimed or not this week, the reminder, the hours since the reset. What the app can't know:
/// whether the drop was really claimed. The game coordinator knows it (the XP bar), and the inventory history on Steam's website shows
/// it, but both need a Steam sign-in, which the app doesn't ask for this. So you mark it, and the app can only hint: CS2 hours on the
/// public profile (no key, no sign-in) grow when you play, and a drop comes from playing. Prime and the XP needed aren't on the
/// profile either.
/// </summary>
public sealed class WeeklyDrops
{
    public const string FileName = "drops.json";
    /// <summary>
    /// The accounts drops.json keeps, as many as a backup takes (<see cref="SettingsBackup.MaxAccounts"/>). It was 500: from the 501st
    /// account on, marking a drop said "Couldn't mark this account".
    /// </summary>
    public const int MaxAccounts = SettingsBackup.MaxAccounts;

    public Dictionary<string, DropAccount> Accounts { get; set; } = new();
    /// <summary>The week the reminder was last shown, so it comes once a week.</summary>
    public DateTime? RemindedWeek { get; set; }

    public static WeeklyDrops Load(string path)
    {
        var d = Store.Load(path, () => new WeeklyDrops()) ?? new WeeklyDrops();
        d.Accounts ??= new();
        foreach (var k in d.Accounts.Where(kv => kv.Value == null || !SteamIds.IsId64(kv.Key)).Select(kv => kv.Key).ToList()) d.Accounts.Remove(k);
        foreach (var a in d.Accounts.Values) a.Weeks = WeeksOf(a);
        return d;
    }

    /// <summary>
    /// An account's history as it should be: at most <see cref="HistoryWeeks"/> weeks, newest first, no week twice. A drops.json from
    /// before 1.2.0 has none: the week of its last mark starts it (a mark in the hour before the reset counts for the new week).
    /// </summary>
    static List<DateTime> WeeksOf(DropAccount a)
    {
        var weeks = (a.Weeks ?? new()).Select(DropReset.Utc).ToList();
        if (weeks.Count == 0 && a.ClaimedAt is DateTime c) weeks.Add(DropReset.WeekOf(c));
        return weeks.Distinct().OrderByDescending(w => w).Take(HistoryWeeks).ToList();
    }

    public void Save(string path) => Store.Save(path, this);

    DropAccount Get(string steamId, bool make)
    {
        if (!SteamIds.IsId64(steamId)) return null;
        if (Accounts.TryGetValue(steamId, out var a)) return a;
        if (!make) return null;
        // Full (every account with public hours counts): the one with only hours, seen the longest ago, makes room, so a mark always goes in
        if (Accounts.Count >= MaxAccounts && RoomFor() == null) return null;
        return Accounts[steamId] = new DropAccount();
    }

    /// <summary>
    /// Takes away the account that has only hours (no mark, history or reminder) whose week is the oldest, and returns its id; null when
    /// every account has something marked.
    /// </summary>
    string RoomFor()
    {
        var go = Accounts.Where(kv => kv.Value.ClaimedAt == null && !kv.Value.Remind && (kv.Value.Weeks?.Count ?? 0) == 0)
            .OrderBy(kv => kv.Value.HoursWeek ?? DateTime.MinValue).Select(kv => kv.Key).FirstOrDefault();
        if (go != null) Accounts.Remove(go);
        return go;
    }

    /// <summary>This account's drop was marked as claimed this week.</summary>
    public bool Claimed(string steamId, DateTime utc) => Get(steamId, false)?.ClaimedAt is DateTime at && DropReset.StillCounts(at, utc);

    /// <summary>Marks (or unmarks) this week's drop as claimed. False for an id that isn't an account.</summary>
    public bool MarkClaimed(string steamId, DateTime utc, bool claimed = true) => SetClaimedAt(steamId, claimed ? DropReset.Utc(utc) : null, utc);

    /// <summary>How many weeks the drop history keeps per account (half a year).</summary>
    public const int HistoryWeeks = 26;

    /// <summary>
    /// Sets when this account's drop was marked (null: not marked), and the history of this week with it (Undo puts back what was).
    /// The mark is kept under <see cref="DropReset.WeekOf"/>: one in the hour before the likely reset is the new week's, as the
    /// summary counts it. False for an id that isn't an account.
    /// </summary>
    public bool SetClaimedAt(string steamId, DateTime? at, DateTime utc)
    {
        var a = Get(steamId, at != null);
        if (a == null) return at == null;
        var old = a.ClaimedAt is DateTime o && DropReset.StillCounts(o, utc) ? DropReset.WeekOf(o) : (DateTime?)null;
        a.ClaimedAt = at is DateTime t ? DropReset.Utc(t) : null;
        var week = DropReset.Last(utc);
        a.Weeks ??= new();
        a.Weeks.RemoveAll(w => DropReset.Utc(w) == week || DropReset.Utc(w) == old);
        if (Claimed(steamId, utc)) a.Weeks.Insert(0, DropReset.WeekOf(a.ClaimedAt.Value));
        a.Weeks = a.Weeks.Select(DropReset.Utc).Distinct().OrderByDescending(w => w).Take(HistoryWeeks).ToList();
        return true;
    }

    /// <summary>The weeks this account's drop was marked (newest first), this week's included while it still counts.</summary>
    public IReadOnlyList<DateTime> WeeksMarked(string steamId) => Get(steamId, false)?.Weeks?.Select(DropReset.Utc).OrderByDescending(w => w).ToList() ?? new List<DateTime>();

    /// <summary>
    /// 1.2.0. Marks (or unmarks) this week's drop on many accounts at once (the shown ones). Returns what each had before, for Undo
    /// (<see cref="SetClaimedAt"/>); accounts already as asked are left out.
    /// </summary>
    public Dictionary<string, DateTime?> MarkAll(IEnumerable<string> steamIds, DateTime utc, bool claimed)
    {
        var before = new Dictionary<string, DateTime?>();
        foreach (var id in steamIds.Distinct())
        {
            if (Claimed(id, utc) == claimed) continue;
            var was = Get(id, false)?.ClaimedAt;
            if (MarkClaimed(id, utc, claimed)) before[id] = was;
        }
        return before;
    }

    /// <summary>An account passes the drop filter: all, marked this week, not marked, or with its reminder on.</summary>
    public static bool Passes(DropFilter f, bool marked, bool remind) => f switch
    {
        DropFilter.Marked => marked,
        DropFilter.NotMarked => !marked,
        DropFilter.Reminder => remind,
        _ => true,
    };

    /// <summary>
    /// 1.2.0. The drop history of these accounts: for each of the last <paramref name="weeks"/> weeks (this one first), its likely
    /// reset and the accounts marked that week. This week's are the ones the summary counts (<see cref="Claimed"/>), so the two
    /// agree in the hour around the reset too.
    /// </summary>
    public List<(DateTime Week, List<string> Marked)> History(IEnumerable<string> steamIds, DateTime utc, int weeks = 8)
    {
        var ids = steamIds.Distinct().ToList();
        var now = DropReset.Last(utc);
        return Enumerable.Range(0, Math.Clamp(weeks, 1, HistoryWeeks))
            .Select(i => now - TimeSpan.FromDays(7 * i))
            .Select(w => (w, ids.Where(id => (w == now && Claimed(id, utc)) || WeeksMarked(id).Contains(w)).ToList())).ToList();
    }

    /// <summary>One line of the drop history: "Week of 2 Dec: 3 of 8 marked (Ana, Rui, Zé)", "this week" for the current one.</summary>
    public static string HistoryLine(DateTime week, IReadOnlyList<string> names, int accounts, bool thisWeek)
    {
        var when = thisWeek ? Loc.T("This week") : Loc.F("Week of {0}", week.ToLocalTime().ToString("d MMM", Loc.Culture));
        return when + ": " + Loc.F("{0} of {1} marked", names.Count, accounts)
            + (names.Count > 0 ? " (" + string.Join(", ", names.Take(6)) + (names.Count > 6 ? "…" : "") + ")" : "");
    }

    public bool Reminds(string steamId) => Get(steamId, false)?.Remind == true;

    public bool SetRemind(string steamId, bool on)
    {
        var a = Get(steamId, on);
        if (a == null) return !on;
        a.Remind = on;
        return true;
    }

    /// <summary>
    /// The profile's CS2 hours were read: the first reading of a week is kept as its start. Returns the hours played since the reset
    /// (null when this week has no start yet, or the hours went down, as a profile made private and public again can show).
    /// </summary>
    public double? NoteHours(string steamId, double? hours, DateTime utc)
    {
        if (hours is not double h || h < 0) return null;
        var a = Get(steamId, true);
        if (a == null) return null;
        var week = DropReset.Last(utc);
        if (a.HoursWeek != week || a.HoursAtWeekStart == null) { a.HoursWeek = week; a.HoursAtWeekStart = h; return null; }
        var played = h - a.HoursAtWeekStart.Value;
        return played >= 0 ? played : null;
    }

    /// <summary>
    /// Every account's CS2 hours as its public profile has them (null: none, a private profile). An account with hours starts
    /// counting at its first reading, marked or not. True when a week's start was written (drops.json to save).
    /// </summary>
    public bool NoteAllHours(IEnumerable<(string SteamId, double? Hours)> accounts, DateTime utc)
    {
        var changed = false;
        foreach (var (id, hours) in accounts)
        {
            if (hours == null) continue;
            var a = Get(id, false);
            var (week, start) = (a?.HoursWeek, a?.HoursAtWeekStart);
            NoteHours(id, hours, utc);
            a = Get(id, false);
            changed |= a != null && (a.HoursWeek != week || a.HoursAtWeekStart != start);
        }
        return changed;
    }

    /// <summary>
    /// The hours played since the reset, as <see cref="NoteHours"/> last saw them, without changing anything (the card reads it).
    /// Null when this week has no start yet or the hours went down.
    /// </summary>
    public double? HoursSince(string steamId, double? hours, DateTime utc)
    {
        if (hours is not double h || Get(steamId, false) is not DropAccount a || a.HoursAtWeekStart is not double start || a.HoursWeek != DropReset.Last(utc)) return null;
        return h >= start ? h - start : null;
    }

    /// <summary>The card's line for <see cref="HoursSince"/>: "2.5 h played since the reset".</summary>
    public static string HoursText(double? played) => played is double p ? Loc.F("{0} h played this week", p.ToString("0.#", Loc.Culture)) : null;

    /// <summary>
    /// The accounts to remind now: reminders on, past the reset for sure, not reminded this week, marked for it and not claimed. Empty
    /// otherwise. <see cref="Reminded"/> after showing it.
    /// </summary>
    public List<string> Due(bool remindersOn, IEnumerable<string> steamIds, DateTime utc)
    {
        var week = DropReset.Last(utc);
        if (!remindersOn || DropReset.Utc(utc) < DropReset.SureAfter(week) || RemindedWeek == week) return new();
        return steamIds.Where(id => Reminds(id) && !Claimed(id, utc)).Distinct().ToList();
    }

    public void Reminded(DateTime utc) => RemindedWeek = DropReset.Last(utc);

    /// <summary>The reminder's text, with the accounts' names (as the Accounts page shows them).</summary>
    public static string ReminderText(IReadOnlyList<string> names) => names.Count == 1
        ? Loc.F("CS2's weekly drops have probably reset. Not marked as claimed yet: {0}.", names[0])
        : Loc.F("CS2's weekly drops have probably reset. Not marked as claimed yet on {0} accounts: {1}.", names.Count, string.Join(", ", names.Take(5)) + (names.Count > 5 ? "…" : ""));

    /// <summary>
    /// The line under Accounts' title: "Weekly drops · 2 of 8 marked · reset in about 4 d 8 h" ("resetting about now" within an hour
    /// of it). Marked, not claimed: the app can't check Steam.
    /// </summary>
    public static string SummaryText(int marked, int accounts, DateTime utc) =>
        Loc.F("Weekly drops · {0} of {1} marked · {2}", marked, accounts, DropReset.Near(utc) ? Loc.T("resetting about now") : Loc.F("reset in about {0}", Fmt.Left(DropReset.Left(utc))));
}
