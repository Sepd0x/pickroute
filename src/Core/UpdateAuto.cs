using System.Net.Http;

namespace SRT.Core;

/// <summary>
/// What a version has to pass to install with nobody clicking (<see cref="UpdateInstall.Automatic"/>). In doubt, it doesn't: the Update
/// button is always there. The signature and the SHA-256 are the click's own (<see cref="Updater.Download"/>, <see cref="Updater.CheckKept"/>).
/// </summary>
public static class UpdateAuto
{
    /// <summary>How long a version is out before it installs by itself, so a bad one can be taken back first.</summary>
    public static readonly TimeSpan Age = TimeSpan.FromHours(24);

    /// <summary>
    /// The release has been as it is now for <see cref="Age"/>, by GitHub's dates and GitHub's clock: the PC's can be wrong. A version
    /// moved from test to stable, edited, or with a file uploaded again starts over. False when GitHub didn't give the dates.
    /// </summary>
    public static bool OldEnough(Updater.Release r) => Wait(r) is { } w && w <= TimeSpan.Zero;

    /// <summary>How long until <see cref="OldEnough"/>; null when GitHub didn't give the dates.</summary>
    public static TimeSpan? Wait(Updater.Release r) => r is { Since: { Year: >= 2020 } since, AnsweredAt: { Year: >= 2020 } now } ? since + Age - now : null;   // an empty date can come as the year 1: not known either

    /// <summary>
    /// What GitHub has now for an automatic install: always the stable channel, whatever Get test versions says, and only from the answer
    /// that has the dates. The one question asked before the download and again before the install. A number with "-" (a beta) is passed over
    /// even when GitHub calls it stable: whoever gets into the releases without the key can change that mark, not the signed number.
    /// </summary>
    public static Task<Updater.Release> Find(HttpMessageHandler net, CancellationToken ct = default) => Updater.LatestFromApi(false, net, ct, plainOnly: true);

    /// <summary>Stable by GitHub's mark and by its signed number.</summary>
    public static bool Stable(Updater.Release r) => r is { Test: false } && Updater.IsPlain(r.Version);

    /// <summary>The newest version the app knows of, as far as an automatic one cares: null for a test version, by its mark or its number.</summary>
    public static string KnownStable(string known, bool knownTest) => !knownTest && Updater.IsPlain(known) ? known : null;

    /// <summary>
    /// Worth asking GitHub for a version to download: the daily check found a stable one newer than this. With Get test versions on it can
    /// only have named the test one, so GitHub is asked anyway (every <see cref="NothingFor"/>).
    /// </summary>
    public static bool WorthAsking(string known, bool knownTest, bool testVersions, string current) => testVersions || Updater.IsNewer(KnownStable(known, knownTest), current);

    /// <summary>This release may be downloaded with nobody clicking: stable, newer, with its three files, and out long enough.</summary>
    public static bool MayDownload(Updater.Release r, string current) =>
        Stable(r) && r is { ExeUrl: not null, ShaUrl: not null, SigUrl: not null } && Updater.IsNewer(r.Version, current) && OldEnough(r);

    /// <summary>After a look that failed or was stopped; after one that found nothing to download.</summary>
    public static readonly TimeSpan FailedFor = TimeSpan.FromHours(1), NothingFor = TimeSpan.FromHours(12);

    /// <summary>How many tries an error that may pass gets (a file in use, a full disk) before the app stops with that version.</summary>
    public const int TriesFor = 3;

    /// <summary>
    /// An automatic install or download that failed: the app stops with this version. At once when trying again can't help (it didn't pass
    /// the check, the version before couldn't go back to its name, or a group policy blocks it); after <see cref="TriesFor"/> tries for the
    /// rest. A refusal Windows can take back isn't counted here: it has its 7 days (<see cref="UpdateRetry.Decide"/>). Neither is a file in
    /// use (<see cref="FileInUse"/>).
    /// </summary>
    public static bool GivesUp(Exception ex, int tries) => UpdateFailure.Of(ex) switch
    {
        UpdateFailKind.RollbackFailed when ex is Updater.RollbackFailedException { OpensNextTime: true } => false,   // it is installed
        UpdateFailKind.NotVerified or UpdateFailKind.RollbackFailed => true,
        UpdateFailKind.WindowsRefused => !UpdateRetry.MayChangeItsMind(ex),
        _ => tries >= TriesFor && !FileInUse(ex),
    };

    /// <summary>
    /// Another program holds one of the files (ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION). Any program can, without admin rights, so it
    /// only puts the install off: counted, three times would be enough to keep a security fix out for good.
    /// </summary>
    public static bool FileInUse(Exception ex) => UpdateFailure.Of(ex) != UpdateFailKind.RollbackFailed && UpdateFailure.WindowsCode(ex) is 32 or 33;

    /// <summary>How long a downloaded version waits for its moment (protection always on, a file in use, a game) before the app says it is there.</summary>
    public static readonly TimeSpan WaitsFor = TimeSpan.FromDays(3);

    /// <summary>Said once per version, and never over a game.</summary>
    public static bool SaysItWaits(UpdateRetry.Kept k, DateTime nowUtc, bool gameOpen) =>
        k is { Auto: true, Stopped: false, Told: false } && !gameOpen && k.Got != default && nowUtc - k.Got >= WaitsFor;

    /// <summary>The note that stops <paramref name="version"/>: see <see cref="UpdateRetry.Kept.Stopped"/>.</summary>
    public static UpdateRetry.Kept Stop(string version, DateTime nowUtc) => new(version, new string('0', 64), nowUtc, nowUtc, 0, Auto: true) { Stopped = true };

    /// <summary>How long after a download that failed: an hour, then 12 once it failed <see cref="TriesFor"/> times in a row.</summary>
    public static TimeSpan AfterFailure(int inARow) => inARow >= TriesFor ? NothingFor : FailedFor;

    /// <summary>
    /// For the Log: the age is all that <see cref="MayDownload"/> misses in this release. Said apart from the decision, which never reads
    /// it: a number with "-", a file that isn't there or dates GitHub didn't give are other reasons, and no age is claimed for them.
    /// </summary>
    public static bool OnlyTooNew(Updater.Release r, string current) => Wait(r) is { } w && w > TimeSpan.Zero && MayDownload(r with { Since = r.Since - Age }, current);

    /// <summary>
    /// A version already downloaded, and GitHub's answer puts it off: how long until it is asked again. Its notes can be edited at any time,
    /// and then the <see cref="Age"/> starts over: an hour, or less when little is missing. Zero: nothing in the release puts it off.
    /// </summary>
    public static TimeSpan AskAgain(Updater.Release r)
    {
        if (Stable(r) && OldEnough(r)) return TimeSpan.Zero;
        return Wait(r) is { } w && w > TimeSpan.Zero && w + TimeSpan.FromMinutes(1) < FailedFor ? w + TimeSpan.FromMinutes(1) : FailedFor;
    }

    /// <summary>When to look again after GitHub named a version that may not be downloaded yet: once it is old enough, if that is all it lacks.</summary>
    public static TimeSpan LookAgain(Updater.Release r, string current) =>
        r != null && Updater.IsNewer(r.Version, current) && Wait(r) is { } w && w > TimeSpan.Zero && w < NothingFor ? w + TimeSpan.FromMinutes(1) : NothingFor;
}
