using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// What "Did it work with your phone?" says about the phone: its brand and model (from ADB on Android, read by the app, never
/// typed), the system and its main version, and how it is connected. Never the phone's name, serial, IMEI, carrier or any IP.
/// <paramref name="Model"/> null: not known (an Android without USB debugging). <paramref name="Link"/>: usb, hotspot or iphone_usb.
/// </summary>
public sealed record PhoneFacts(string Brand, string Model, string Os, string OsVersion, string Link)
{
    /// <summary>Asked once per phone and way of connecting: this key is kept on the PC only (telemetry.json), never sent.</summary>
    public string Key => $"{Brand}|{Model}|{Link}";
}

/// <summary>
/// "Did it work with your phone?" (1.2.0): one line with Yes and No at the end of Phone setup and on Connection, only with the usage
/// stats on. The answer goes once, to POST /v1/phone, with no install ID and no country (worker/stats keeps counts per day).
/// </summary>
public static class PhoneAsk
{
    /// <summary>The ways of connecting, the steps and the size the Worker takes (worker/stats/contract.json "phone").</summary>
    public static readonly string[] Links = { "usb", "hotspot", "iphone_usb" };
    public static readonly string[] Steps = { "noadbtool", "adbfailed", "nousb", "usbdrivererror", "nousbdebugging", "unauthorized", "offline", "tetheroff", "wifion", "pconphone", "hotspot", "done" };

    /// <summary>A step red for this long in Phone setup asks too, so a phone that never gets there is counted as well.</summary>
    public const int StuckSeconds = 90;

    static readonly Regex BrandOk = new(@"^[a-z0-9][a-z0-9 ._-]{0,19}$", RegexOptions.CultureInvariant);
    static readonly Regex ModelOk = new(@"^[A-Za-z0-9][A-Za-z0-9 ._+()-]{0,39}$", RegexOptions.CultureInvariant);

    /// <summary>The brand as the phone gives it (ro.product.brand) or as Windows' USB list names its maker, lowercased; null if it doesn't look like one.</summary>
    public static string BrandOf(string b)
    {
        var s = (b ?? "").Trim().ToLowerInvariant();
        return BrandOk.IsMatch(s) && s != "android" ? s : null;
    }

    /// <summary>The model as the phone gives it (ro.product.model, set by its maker: "SM-S918B", "Pixel 8"); null if it doesn't look like one.</summary>
    public static string ModelOf(string m)
    {
        var s = (m ?? "").Trim();
        return ModelOk.IsMatch(s) ? s : null;
    }

    /// <summary>
    /// The facts for the phone the PC sees now. An iPhone is only "iPhone" (the app can't read its model or iOS version). An
    /// Android gives its brand, model and version over ADB; without ADB only the maker Windows names on USB, if any. Null when
    /// nothing says what the phone is (a hotspot with no cable and no ADB): then nothing is asked.
    /// </summary>
    public static PhoneFacts Facts(bool iphone, bool hotspot, PhoneInfo adb, string usbVendor)
    {
        if (iphone) return new PhoneFacts("apple", "iPhone", "ios", null, hotspot ? "hotspot" : "iphone_usb");
        var ready = adb?.Ready == true;
        var brand = ready ? BrandOf(adb.Brand) ?? BrandOf(usbVendor) : BrandOf(usbVendor);
        var model = ready ? ModelOf(adb.Model) : null;
        if (brand == null && model == null) return null;
        return new PhoneFacts(brand ?? "unknown", model, "android", ready ? Telemetry.AndroidOf(adb.Android) : null, hotspot ? "hotspot" : "usb");
    }

    /// <summary>A step's name as the Worker takes it, or null (a Yes never carries one).</summary>
    public static string StepOf(bool ok, string step) => !ok && Steps.Contains(step) ? step : null;

    /// <summary>The body of POST /v1/phone: these fields and nothing else. No install ID, no country, no time.</summary>
    public static string Body(PhoneFacts f, bool ok, string step, bool dev) => JsonSerializer.Serialize(new
    {
        v = 1, app = Updater.Clean(AppInfo.Version.Split('+')[0]), brand = f.Brand, model = f.Model, os = f.Os, osv = f.OsVersion, link = f.Link,
        ok, step = StepOf(ok, step), dev,
    });

    /// <summary>What is kept for an answer: the key for Yes and Not now, the key with "|no" for No (asked again once it works).</summary>
    public static string AskedKey(PhoneFacts f, bool? ok) => ok == false ? f.Key + "|no" : f.Key;

    /// <summary>
    /// Show the line: stats on, a phone the app can name, not answered for it, and the connection working (<paramref name="ready"/>)
    /// or Phone setup stuck on a step. After a No, only once it works: a phone that got there later counts as a Yes too.
    /// </summary>
    public static bool Due(bool statsOn, PhoneFacts f, IEnumerable<string> asked, bool ready, int stuckSeconds)
    {
        if (!statsOn || f == null) return false;
        var a = (asked ?? Array.Empty<string>()).ToList();
        if (a.Contains(f.Key)) return false;
        if (a.Contains(f.Key + "|no")) return ready;
        return ready || stuckSeconds >= DataNow.Value(DataParam.PhoneStuckSeconds);
    }

    /// <summary>The phone as the line names it: "Samsung SM-S918B", "iPhone", or the maker alone when the model isn't known.</summary>
    public static string PhoneName(PhoneFacts f) =>
        f.Os == "ios" ? "iPhone"
        : f.Model == null ? (f.Brand == "unknown" ? Loc.T("An Android phone") : Loc.F("A {0} phone", Cap(f.Brand)))
        : f.Model.StartsWith(f.Brand, StringComparison.OrdinalIgnoreCase) ? f.Model : Cap(f.Brand) + " " + f.Model;

    static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The way of connecting as the line says it.</summary>
    public static string LinkName(string link) => link switch
    {
        "hotspot" => Loc.T("Hotspot over Wi-Fi"),
        "iphone_usb" => Loc.T("iPhone over USB"),
        _ => Loc.T("USB tethering"),
    };

    /// <summary>
    /// What goes, shown under the question before anything is sent: the phone, its system, the way of connecting, the answer and,
    /// with No, the step it was at. <paramref name="stepTitle"/>: that step as Phone setup names it (null = every step was green: a
    /// No then sends "done").
    /// </summary>
    public static string Preview(PhoneFacts f, string stepTitle)
    {
        var os = f.Os == "ios" ? "iOS" : f.OsVersion != null ? "Android " + f.OsVersion : "Android";
        var app = "Pickroute " + Updater.Clean(AppInfo.Version.Split('+')[0]);
        return Loc.T(Texts.AskWhy) + " " + (stepTitle == null
            ? Loc.F("Optional report: {0}, {1}, {2}, {3} and your answer. No ID or IP.", PhoneName(f), os, LinkName(f.Link), app)
            : Loc.F("Optional report: {0}, {1}, {2}, {3}, your answer, and that setup stopped at {4}. No ID or IP.", PhoneName(f), os, LinkName(f.Link), app, stepTitle));
    }
}
