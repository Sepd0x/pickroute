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
    /// Worth asking GitHub for a version to download: the daily check found a stable one newer than this. With Get test versions on it can
    /// only have named the test one, so GitHub is asked anyway (every <see cref="NothingFor"/>).
    /// </summary>
    public static bool WorthAsking(string known, bool knownTest, bool testVersions, string current) => testVersions || !knownTest && Updater.IsNewer(known, current);

    /// <summary>This release may be downloaded with nobody clicking: stable, newer, with its three files, and out long enough.</summary>
    public static bool MayDownload(Updater.Release r, string current) =>
        r is { Test: false, ExeUrl: not null, ShaUrl: not null, SigUrl: not null } && Updater.IsNewer(r.Version, current) && OldEnough(r);

    /// <summary>After a look that failed or was stopped; after one that found nothing to download.</summary>
    public static readonly TimeSpan FailedFor = TimeSpan.FromHours(1), NothingFor = TimeSpan.FromHours(12);

    /// <summary>When to look again after GitHub named a version that may not be downloaded yet: once it is old enough, if that is all it lacks.</summary>
    public static TimeSpan LookAgain(Updater.Release r, string current) =>
        r != null && Updater.IsNewer(r.Version, current) && Wait(r) is { } w && w > TimeSpan.Zero && w < NothingFor ? w + TimeSpan.FromMinutes(1) : NothingFor;
}
