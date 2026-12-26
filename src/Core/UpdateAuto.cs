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
    public static TimeSpan? Wait(Updater.Release r) => r is { Since: { } since, AnsweredAt: { } now } ? since + Age - now : null;
}
