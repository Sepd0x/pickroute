using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// A version you accepted by clicking Update and that Windows (Smart App Control) didn't let start. It often lets the same file start
/// later, once it knows it, so the app keeps the exe and asks again: some minutes after the next start, then every 12 hours at most,
/// for 7 days or until there is a newer version. What is kept here only says when to
/// ask: the release, its signature and the exe's SHA-256 are checked again from GitHub each time (<see cref="Updater.CheckKept"/>).
/// With Install updates automatically picked, a version nobody clicked goes the same way (<see cref="Kept.Auto"/>), with more to pass:
/// <see cref="DecideAuto"/>. Without it, never one you didn't click Update for.
/// </summary>
public static class UpdateRetry
{
    /// <summary>The version Windows refused. Times in UTC; <see cref="Tries"/> counts the click too, so 1 is only the click.
    /// <see cref="Told"/>: the person was told that Windows accepts it now. <see cref="Auto"/>: nobody clicked, the app downloaded it by
    /// itself; then <see cref="Tries"/> starts at 0.</summary>
    public sealed record Kept(string Version, string Sha256, DateTime First, DateTime Last, int Tries, bool Told = false, bool Auto = false)
    {
        /// <summary>An automatic one the app gave up on: its file is gone and only the number stays, so this version is never downloaded or
        /// tried by itself again. A click on Update, or a newer version, clears it.</summary>
        public bool Stopped { get; init; }

        /// <summary>When an automatic one finished downloading (UTC); <see cref="First"/> moves to its first try.</summary>
        public DateTime Got { get; init; }
    }

    /// <summary>What to do with the kept version now.</summary>
    public enum Step
    {
        /// <summary>Not kept any more: no longer newer, too old, a clock that makes no sense, or not what GitHub has now.</summary>
        Forget,
        /// <summary>The 7 days went by and it is still the newest: forgotten too, but said, because the app promised to try again.</summary>
        GiveUp,
        /// <summary>Not yet.</summary>
        Wait,
        /// <summary>Check with GitHub and ask Windows.</summary>
        Ask,
        /// <summary>Windows accepts it, but something is going on: the Update button stays, nothing is installed.</summary>
        KeepButton,
        /// <summary>Windows accepts it and nothing is going on: install.</summary>
        Install,
    }

    /// <summary>The moment the decision is taken in.</summary>
    /// <param name="NowUtc">The PC's clock, which can be wrong.</param>
    /// <param name="Open">How long the app has been open, by a counter the clock doesn't change.</param>
    /// <param name="SinceTry">How long since the last try of this run, by the same counter. Null: none in this run.</param>
    /// <param name="GameOpen">CS2, Dota 2 or Deadlock is open, or any window in full screen is in front (<see cref="FullScreen"/>): Windows shows its own notification with each refusal, and never over a game.</param>
    /// <param name="Quiet">Nothing is going on, so the app may restart itself.</param>
    /// <param name="Accepted">Windows has just said it lets the exe start.</param>
    /// <param name="Automatic">Install updates automatically is picked now (<see cref="UpdateChoice.Automatic"/>).</param>
    /// <param name="OnHomeNet">The PC is on its own connection, with no limit (<see cref="HomeNet"/>).</param>
    public sealed record Moment(DateTime NowUtc, string Current, TimeSpan Open, TimeSpan? SinceTry, bool CheckUpdates, bool GameOpen, bool Quiet, bool Accepted = false,
        bool Automatic = false, bool OnHomeNet = false);

    /// <summary>
    /// What can be going on in the app, each true while it is. A restart cuts all of it: a Profiles run leaves an account half changed, and
    /// a step that closed Steam never opens it again.
    /// </summary>
    public sealed record Doing(bool Protection = false, bool Closing = false, bool Command = false, bool Check = false, bool FirstStart = false, bool WaitingForSlot = false,
        bool Question = false, bool Panel = false, bool OtherWindow = false, bool InUse = false, bool Backup = false, bool Automation = false, bool Idle = false,
        bool Profiles = false, bool SteamStep = false, bool Cleanup = false, bool Achievements = false, bool NetworkTest = false, bool PlayIn = false,
        bool SendingReport = false, bool PhoneStep = false, bool Undoing = false);

    /// <summary>Nothing at all is going on: the app may restart itself. One thing more in <see cref="Doing"/> counts without changing this.</summary>
    public static bool Quiet(Doing d) => d == new Doing();

    /// <summary>
    /// For the Log: what holds back a downloaded version, in words, or null when nothing does. Said apart from the decision
    /// (<see cref="Decide"/>), which never reads it; the tests compare the two. It looks only at what is going on: the connection, the
    /// time since the last try and what GitHub says have their own way.
    /// </summary>
    public static string WhyWaits(Doing d, bool gameOpen, bool fullScreen)
    {
        var why = new List<string>();
        if (d.Protection) why.Add("protection is on");
        if (gameOpen) why.Add("a game is open");
        else if (fullScreen) why.Add("something is in full screen");
        if (!Quiet(d with { Protection = false })) why.Add("the app is in use or busy");
        return why.Count == 0 ? null : string.Join(" and ", why);
    }

    /// <summary>Somebody is using the window. A minimized one can still count as active when nothing else took its place.</summary>
    public static bool InFront(bool visible, bool active, bool minimized) => visible && active && !minimized;

    /// <summary>
    /// Somebody who went to another window a moment ago (to copy an address into a field here) is still using the app: a restart would lose
    /// what they had typed. Longer than one look (<see cref="AfterStart"/>), so the first one after they leave never installs.
    /// </summary>
    public static readonly TimeSpan LeftFor = TimeSpan.FromMinutes(8);

    /// <param name="sinceLeft">How long since the window stopped being in front. Null: it never was in this run.</param>
    public static bool InUse(bool inFront, TimeSpan? sinceLeft) => inFront || JustLeft(inFront, sinceLeft);

    /// <summary>In use only because they left a moment ago: a few minutes more are enough.</summary>
    public static bool JustLeft(bool inFront, TimeSpan? sinceLeft) => !inFront && sinceLeft < LeftFor;

    public static readonly TimeSpan AfterStart = TimeSpan.FromMinutes(5), Every = TimeSpan.FromHours(12), KeepFor = TimeSpan.FromDays(7);

    /// <summary>Kept longer than this, the clock jumped or nobody remembers the click: forgotten without a word.</summary>
    static readonly TimeSpan StaleAfter = TimeSpan.FromDays(60);

    /// <summary>How far ahead of the clock a kept time may be (the clock being set right by a few minutes) before it makes no sense.</summary>
    static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(10);

    /// <summary>
    /// What to do now. <paramref name="known"/>: the newest version the app knows of, before asking GitHub; <paramref name="latest"/>: what
    /// GitHub has just answered (null: not asked yet). A clock set back makes the kept times come from the future: then it is forgotten,
    /// so a wrong clock can only end the tries, never make them more often or longer. The Update button stays in every case.
    /// </summary>
    public static Step Decide(Kept k, Moment m, string known = null, Updater.Release latest = null)
    {
        if (k == null || !Updater.IsNewer(k.Version, m.Current) || Updater.IsNewer(known, k.Version)) return Step.Forget;
        if (k.Stopped) return Step.Wait;   // before the clock: a wrong one never brings it back
        if (k.First > m.NowUtc + ClockSlack || k.Last > m.NowUtc + ClockSlack || k.First > k.Last || m.NowUtc - k.First > StaleAfter) return Step.Forget;
        if (latest != null && (latest.Version != k.Version || latest is not { ExeUrl: not null, ShaUrl: not null, SigUrl: not null })) return Step.Forget;
        if (k.Auto) return DecideAuto(k, m, latest);
        if (m.Accepted) return m.Quiet && !m.GameOpen ? Step.Install : Step.KeepButton;
        if (!m.CheckUpdates || m.GameOpen || m.Open < AfterStart) return Step.Wait;   // giving up is said, so it waits for a good moment too
        if (m.NowUtc - k.First > KeepFor) return Step.GiveUp;
        if (m.SinceTry is { } since) return since >= Every ? Step.Ask : Step.Wait;
        // The first try after the click doesn't wait for the 12 hours when the app was opened again since
        return k.Tries <= 1 || m.NowUtc - k.Last >= Every ? Step.Ask : Step.Wait;
    }

    /// <summary>
    /// A version nobody clicked: every condition holds at each step, also with Windows' yes, or it waits for the next look. It never even
    /// asks Windows while a game is open or somebody uses the app. The choice taken back forgets it at once. It is installed only with
    /// GitHub's answer of this same try in hand (<paramref name="latest"/>), a stable version old enough (<see cref="UpdateAuto.OldEnough"/>).
    /// </summary>
    static Step DecideAuto(Kept k, Moment m, Updater.Release latest)
    {
        if (!m.Automatic || !m.CheckUpdates || !Updater.IsPlain(k.Version)) return Step.Forget;
        if (!m.Quiet || m.GameOpen || !m.OnHomeNet || m.Open < AfterStart) return Step.Wait;
        if (latest != null && (!UpdateAuto.Stable(latest) || !UpdateAuto.OldEnough(latest))) return Step.Wait;
        if (m.Accepted) return latest != null ? Step.Install : Step.Wait;
        if (k.Tries == 0) return Step.Ask;
        if (m.NowUtc - k.First > KeepFor) return Step.GiveUp;
        return m.SinceTry is { } since ? since >= Every ? Step.Ask : Step.Wait : m.NowUtc - k.Last >= Every ? Step.Ask : Step.Wait;
    }

    /// <summary>
    /// The refusals Windows can take back by itself. 1260 is a group policy: the PC's admin decided it, and asking again only shows
    /// more notifications.
    /// </summary>
    public static bool MayChangeItsMind(Exception ex) => Updater.WindowsBlockCode(ex) is not (0 or 1260);

    /// <summary>The start's cleanup leaves the downloaded exe only for a version still kept here.</summary>
    public static bool KeepsExe(Kept k, string current, DateTime nowUtc) => k is not { Stopped: true } && AtStart(k, current, nowUtc) is not (Step.Forget or Step.GiveUp);

    /// <summary>What the start's cleanup makes of it: one the app gives up on keeps its note a few minutes more, to be said.</summary>
    public static Step AtStart(Kept k, string current, DateTime nowUtc) => Decide(k, new(nowUtc, current, AfterStart, null, true, false, false, Automatic: true));

    /// <summary>
    /// Windows accepts it, but the app is busy: said once per version, never over a game, and only when it could be written down that it
    /// was (otherwise it would come back every 12 hours).
    /// </summary>
    public static void TellAccepted(Kept k, bool gameOpen, Action<string> say, string file = null)
    {
        if (!k.Told && !gameOpen && Write(k with { Told = true }, file)) say(Loc.F("Windows now allows Pickroute {0}. Click Update to install it.", k.Version));
    }

    public static string GaveUpSays(string version) => Loc.F("Pickroute {0} still isn't installed, and the app has stopped trying by itself. Click Update to try again.", version);

    static string StateFile => Paths.File(AppIds.Files.UpdateRetry);
    static readonly Regex Sha = new("^[0-9a-f]{64}$", RegexOptions.Compiled);

    /// <summary>The kept version, or null: none, a link, or a file that isn't one this class wrote.</summary>
    public static Kept Read(string file = null)
    {
        try
        {
            file ??= StateFile;
            if (!File.Exists(file) || Paths.IsLink(file) || new FileInfo(file).Length > 4096) return null;
            var k = JsonSerializer.Deserialize<Kept>(File.ReadAllText(file));
            return k?.Sha256 != null && Sha.IsMatch(k.Sha256) && Updater.IsValid(k.Version) && k.Tries >= (k.Auto ? 0 : 1)
                ? k with { First = k.First.ToUniversalTime(), Last = k.Last.ToUniversalTime(), Got = k.Got == default ? default : k.Got.ToUniversalTime() } : null;
        }
        catch { return null; }
    }

    /// <summary>False when it couldn't be written: the caller doesn't try then, because the next start wouldn't know it did.</summary>
    public static bool Write(Kept k, string file = null)
    {
        try { SafeFile.Write(file ?? Paths.NoLink(StateFile), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(k))); return true; }
        catch (Exception ex) { Log.Warn("Update: couldn't keep the version Windows blocked, to try it again later: " + ErrorWords.Of(ex)); return false; }
    }

    public static void Forget(string file = null)
    {
        try { File.Delete(file ?? Paths.NoLink(StateFile)); } catch { }
    }

    /// <summary>
    /// A new click on Update: the kept version is forgotten only once the download is there. A click with no network used to end the
    /// later tries too.
    /// </summary>
    public static async Task<string> TakeOver(Func<Task<string>> download, string file = null)
    {
        var sha = await download();
        Forget(file);
        return sha;
    }
}

public static partial class Updater
{
    /// <summary>
    /// The SHA-256 of the exe kept from an update Windows refused, only when it is still exactly what <paramref name="r"/> says: the
    /// release's .sha256 comes from GitHub again, its signature is checked again, and the file is hashed again. Null when the file is gone
    /// or is another one. The tests put their own <paramref name="handler"/> and <paramref name="newExe"/>.
    /// </summary>
    public static async Task<string> CheckKept(Release r, CancellationToken ct = default, HttpMessageHandler handler = null, string newExe = null)
    {
        await OffWindow();
        using var http = Http(60, handler);
        var want = await SignedHash(http, r, ct);
        return await KeptMatches(newExe ?? NewExe, want) ? want : null;
    }

    /// <summary>The file itself (not a link to one) is there and has this SHA-256 (hashed off the caller's thread).</summary>
    public static Task<bool> KeptMatches(string file, string want) => Task.Run(() => File.Exists(file) && !Paths.IsLink(file) && Sha256Of(file) == want);

    /// <summary>Deletes the kept exe: it isn't going to be tried again.</summary>
    public static void DropKept()
    {
        try { if (File.Exists(NewExe)) File.Delete(NewExe); } catch { }
    }
}
