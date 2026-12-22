namespace SRT.Core;

/// <summary>
/// The attempts of an Android Change IP: the phone's data off and on, the wait for the new IP through the phone, and whether to try
/// again (the same IP, the same range with the option on, a jittery connection). The phone, Windows and the waits come in as
/// functions, so a cable that drops and comes back in the middle of any step can be played without a phone.
/// Cancel (the token) ends it after the step that is running returns: the phone's data is always turned back on (Adb.Cycle), and
/// nothing else is started.
/// </summary>
public static class IpChangeRun
{
    /// <param name="First">The phone's IP before the change (null: not known).</param>
    /// <param name="Earlier">The IPs before it: which ranges the carrier gives (IpRangeRule).</param>
    /// <param name="StaleTether">The phone's adapter came back from a drop and nothing answered through it since: USB tethering is
    /// turned off and on before the first attempt.</param>
    /// <param name="Banned">The IPs your accounts were banned on (IpRangeRule.BannedIps).</param>
    public sealed record Options(Adb.Method Method, int MaxAttempts, int OffSeconds, bool Hotspot, string First, IReadOnlyList<string> Earlier,
        bool RequireNew16, bool RequireGoodLink, bool StaleTether = false, IReadOnlyList<string> Banned = null);

    public sealed class Ops
    {
        /// <summary>The phone's data (or airplane mode) off and on: the error (null when it worked) and the method really used.</summary>
        public Func<Adb.Method, CancellationToken, Task<(string Error, Adb.Method Used)>> Cycle;
        /// <summary>The new IP through the phone, or null when none answered within the time.</summary>
        public Func<TimeSpan, CancellationToken, Task<string>> WaitIp;
        /// <summary>Asks for USB tethering (true: also when Windows sees it, since nothing came through). True when Windows sees the phone after.</summary>
        public Func<bool, CancellationToken, Task<bool>> Tether;
        /// <summary>
        /// As <see cref="Tether"/>, with the attempt and the number of attempts: it says itself what it does, once it has decided
        /// (turned off and on, or left as it is), so the progress and the Log never say two things. Used instead of Tether when set.
        /// </summary>
        public Func<bool, int, int, CancellationToken, Task<bool>> TetherAt;
        /// <summary>The connection on the new IP (attempt, of), or null when it can't be measured now.</summary>
        public Func<string, int, int, CancellationToken, Task<LinkQuality>> Measure;
        public Action<string> Progress = _ => { };
        public Action<string> Info = _ => { };
    }

    /// <param name="Error">Adb.Cycle's error: the phone refused, went away, or its data couldn't be turned back on.</param>
    /// <param name="Cancelled">Cancel was pressed: <paramref name="Got"/> is the IP seen by then, if any.</param>
    public sealed record Result(string Got, int Tries, int GoodRetries, QualityLevel? Measured, string Error, bool Cancelled);

    /// <summary>The wait for the network after the data comes back on, and after USB tethering was asked for again.</summary>
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(50), AfterTether = TimeSpan.FromSeconds(30);

    public static async Task<Result> Run(Options o, Ops ops, CancellationToken ct)
    {
        string got = null;
        var goodRetries = 0;
        var tries = 0;
        QualityLevel? measured = null;
        Result Stopped() => new(got, tries, goodRetries, measured, null, true);
        var max = Math.Max(1, o.MaxAttempts);
        if (ct.IsCancellationRequested) return Stopped();
        // Started on a connection that came back from a drop with nothing through it: the data cycle alone doesn't bring it back
        // USB tethering asked for again because nothing came through: the decision's own words when it says them (TetherAt)
        async Task<bool> TetherAgain(int attempt, int of, bool say)
        {
            if (ops.TetherAt != null) return await ops.TetherAt(true, attempt, of, ct);
            if (say) ops.Progress(Loc.F("Attempt {0}/{1}: nothing comes through the phone's USB tethering: turning it off and on again…", attempt, of));
            return await ops.Tether(true, ct);
        }
        if (o.StaleTether && !o.Hotspot)
        {
            ops.Info(ops.TetherAt != null ? "Change IP: nothing came through the phone since the connection came back, so USB tethering is checked first."
                : "Change IP: nothing came through the phone since the connection came back, so USB tethering is turned off and on first.");
            await TetherAgain(1, max, true);
            if (ct.IsCancellationRequested) return Stopped();
        }
        // Airplane mode picked in Settings isn't used on the hotspot (Quality.MethodFor): the Log says why, once per Change IP
        if (o.Hotspot && o.Method == Adb.Method.Airplane)
            ops.Info("Change IP on the phone's hotspot: mobile data off and on, not airplane mode (it would turn the hotspot off).");
        // A connection too jittery to keep adds an attempt (Quality.GoodRetries at most), so it never uses up the attempts for a new IP
        var afterBadLink = false;   // the last attempt's new IP was too jittery to keep: this one looks for another cell
        for (var attempt = 1; attempt <= max + goodRetries; attempt++)
        {
            var of = max + goodRetries;
            tries = attempt;
            var how = Quality.MethodFor(o.Method, afterBadLink, o.Hotspot);
            afterBadLink = false;
            // Airplane mode only to look for another cell (on the hotspot the method is always data off and on, whatever was picked)
            var cell = how == Adb.Method.Airplane && how != o.Method;
            ops.Progress(cell ? Loc.F("Attempt {0}/{1}: airplane mode for {2} s, so the phone looks for another cell…", attempt, of, o.OffSeconds)
                : Loc.F("Attempt {0}/{1}: phone data off for {2} s…", attempt, of, o.OffSeconds));
            // A new cycle makes the last attempt's IP void: a Cancel during it reported that IP, which the phone no longer has, as the new one
            got = null;
            var (err, used) = await ops.Cycle(how, ct);
            // A phone that refuses airplane mode was left as it was: the retry goes the usual way
            if (err != null && cell && err.StartsWith(Adb.Refused, StringComparison.Ordinal) && !ct.IsCancellationRequested)
            {
                ops.Info("The phone refused airplane mode: trying again with " + (o.Method == Adb.Method.Airplane ? "airplane mode." : "mobile data off and on."));
                how = o.Method;
                (err, used) = await ops.Cycle(how, ct);
            }
            how = used;   // the method the phone really went through (a fallback to airplane mode too)
            if (err != null) return new(got, tries, goodRetries, measured, err, ct.IsCancellationRequested);
            if (ct.IsCancellationRequested) return Stopped();

            ops.Progress(Loc.F("Attempt {0}/{1}: waiting for the mobile network…", attempt, of));
            got = await ops.WaitIp(DataNow.Seconds(DataParam.IpChangeFirstWaitSeconds), ct);
            if (ct.IsCancellationRequested) return Stopped();
            // Nothing came through. Some phones drop USB tethering in airplane mode (Windows no longer sees the phone: asked for again),
            // and after a cable that dropped and came back the phone's adapter can be there with nothing through it (turned off and on).
            if (got == null && !o.Hotspot)
            {
                var back = await TetherAgain(attempt, of, how != Adb.Method.Airplane);
                if (ct.IsCancellationRequested) return Stopped();
                if (back) got = await ops.WaitIp(AfterTether, ct);
                if (ct.IsCancellationRequested) return Stopped();
            }
            if (got == null) { ops.Progress(Loc.T("The network hasn't come back yet…")); continue; }
            if (got == o.First) { ops.Info($"The carrier gave back the same IP ({got})."); continue; }
            // Many admins ban the whole range: optionally keep going until the /16 isn't the one before the change nor one with a ban
            // of yours (IpRangeRule, the rule the range note after the change uses).
            if (o.RequireNew16)
            {
                var range = IpRangeRule.Of(got, o.First, o.Banned, o.Earlier);
                if (attempt < of && IpRangeRule.ChangeAgain(range))
                {
                    ops.Info(range == IpRangeRule.Verdict.SameAsBefore ? $"New IP {got} is in the same range as {o.First}: trying again."
                        : $"New IP {got} is in a range where one of your accounts was banned: trying again.");
                    continue;
                }
                if (range == IpRangeRule.Verdict.BannedLikeTheRest)
                    ops.Info($"New IP {got}: every other range your carrier gave lately has a ban too, so changing again wouldn't find a better one.");
            }
            // On mobile data the lag is upload jitter, and another IP can land on another cell: measured like the Quality check
            if (o.RequireGoodLink && await ops.Measure(got, attempt, of, ct) is LinkQuality q)
            {
                if (ct.IsCancellationRequested) return Stopped();
                measured = q.Level;
                if (Quality.ChangeAgain(q, goodRetries))
                {
                    goodRetries++;
                    afterBadLink = true;
                    ops.Info($"New IP {got}: {q.Text}. Jitter of {Quality.GoodJitterMs} ms or more, or 2 of 10 pings lost: trying again ({goodRetries}/{Quality.GoodRetries})"
                        + (o.Hotspot ? "." : " with airplane mode, so the phone looks for another cell."));
                    continue;
                }
                ops.Info($"New IP {got}: {q.Text}.");
            }
            break;
        }
        return new(got, tries, goodRetries, measured, null, false);
    }
}
