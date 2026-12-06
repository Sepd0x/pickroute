namespace SRT.Core;

/// <summary>The monthly plan warning that is due: none, 80 % used, or used up.</summary>
public enum DataWarning { None, Near, Over }

/// <summary>
/// Mobile data used through the phone: the bytes in and out of the phone's adapter, read from Windows' counters every few seconds.
/// All of it is the phone's data (whatever went through that adapter), the app's or not.
/// </summary>
public sealed class DataMeter
{
    string _id;
    long _last = -1;

    /// <summary>Since the app started.</summary>
    public long Session { get; private set; }

    /// <summary>
    /// Takes the adapter's total (bytes in + out) and returns what was added since the last reading. The first reading of an adapter
    /// only sets the start. A total lower than before means Windows started the counter again (the phone was plugged in again):
    /// the new total is all new. A failed reading (-1) of the same adapter keeps the last good one, so what went through in the
    /// meantime counts on the next reading instead of being lost; no adapter, or another one, starts again.
    /// </summary>
    public long Add(string adapterId, long total)
    {
        if (adapterId == null) { _id = null; _last = -1; return 0; }
        if (total < 0) { if (adapterId != _id) { _id = null; _last = -1; } return 0; }
        if (adapterId != _id || _last < 0) { _id = adapterId; _last = total; return 0; }
        var d = total >= _last ? total - _last : total;
        _last = total;
        Session += d;
        return d;
    }

    /// <summary>
    /// "2026-11": the plan's month the bytes count for (local time, the way a carrier counts), named after the month it started in.
    /// A plan that renews on day 15 counts 15 November to 14 December as "2026-11"; day 1 (the default) is the calendar month.
    /// </summary>
    public static string Month(DateTime now, int renewDay = 1) => Start(now, renewDay).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The day the plan's month that <paramref name="now"/> falls in started. A renew day past the end of a month is that month's
    /// last day (31 is 30 November and 28 or 29 February).
    /// </summary>
    public static DateTime Start(DateTime now, int renewDay = 1)
    {
        renewDay = Math.Clamp(renewDay, 1, 31);
        static DateTime On(DateTime m, int day) => new(m.Year, m.Month, Math.Min(day, DateTime.DaysInMonth(m.Year, m.Month)));
        var start = On(now, renewDay);
        return now.Date >= start ? start : On(now.AddMonths(-1), renewDay);
    }

    /// <summary>The month's total after adding: a new month starts from zero.</summary>
    public static (string Month, long Bytes) AddToMonth(string month, long bytes, long added, DateTime now, int renewDay = 1)
    {
        var m = Month(now, renewDay);
        return (m, (month == m ? bytes : 0) + added);
    }

    /// <summary>The limit (GB a month, 0 = off) was passed by this addition.</summary>
    public static bool Crossed(long before, long after, double limitGb) =>
        limitGb > 0 && before < Bytes(limitGb) && after >= Bytes(limitGb);

    public static long Bytes(double gb) => (long)(gb * 1_000_000_000);

    /// <summary>The first warning comes at this share of the monthly plan, the second when the plan is used up.</summary>
    public const double NearShare = 0.8;

    /// <summary>
    /// Which monthly plan warning is due now: Near at 80 %, Over at 100 %, each once a month (<paramref name="nearMonth"/> and
    /// <paramref name="overMonth"/> are the months they were shown). Past 100 % straight away only Over comes. Not only on the
    /// crossing: a plan set below what was already used this month warns on the next tick. Nothing while CS2 is open (it waits, so
    /// no notification comes up over a match), with the plan off, or for a month that isn't the current one.
    /// </summary>
    public static DataWarning Due(long monthBytes, double planGb, string month, string nearMonth, string overMonth, DateTime now, bool cs2Open, int renewDay = 1)
    {
        if (planGb <= 0 || cs2Open || month == null || month != Month(now, renewDay)) return DataWarning.None;
        var plan = Bytes(planGb);
        if (monthBytes >= plan) return overMonth == month ? DataWarning.None : DataWarning.Over;
        if (monthBytes >= (long)(plan * NearShare)) return nearMonth == month || overMonth == month ? DataWarning.None : DataWarning.Near;
        return DataWarning.None;
    }

    /// <summary>"85 MB", "1.24 GB" (decimal, like carriers and phones count), with the app language's decimal sign ("1,24 GB" in pt-BR;
    /// it was a point in every language). Never the culture of Windows.</summary>
    public static string Text(long bytes) =>
        bytes < 1_000_000_000
            ? (bytes / 1_000_000.0).ToString(bytes < 10_000_000 ? "0.0" : "0", Loc.Culture) + " MB"
            : (bytes / 1_000_000_000.0).ToString("0.00", Loc.Culture) + " GB";

    /// <summary>Windows' byte counters for an adapter (in + out), -1 if it isn't there.</summary>
    public static long Read(string adapterId)
    {
        if (adapterId == null) return -1;
        try
        {
            var n = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(i => i.Id == adapterId);
            if (n == null) return -1;
            var s = n.GetIPStatistics();
            return s.BytesReceived + s.BytesSent;
        }
        catch { return -1; }
    }
}
