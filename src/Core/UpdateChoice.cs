namespace SRT.Core;

/// <summary>Settings > Updates: what happens when a new version is out. Anything that isn't <see cref="Automatic"/> waits for your click.</summary>
public enum UpdateInstall
{
    /// <summary>Not chosen yet (a new settings file, or one from before the choice): the window asks once, and meanwhile it waits for your click.</summary>
    NotAsked,
    /// <summary>Nothing installs until you click Update. Also what no answer to the question leaves.</summary>
    AskFirst,
    /// <summary>The app installs the stable versions by itself.</summary>
    Automatic,
}

/// <summary>
/// How updates install: by themselves or with a click, as each person picks in Settings > Updates, in the install's options, or in the one
/// question somebody who already had the app gets after updating (Views/MainWindow.UpdateChoice.cs). The words are here so the three
/// places say the same.
/// </summary>
public static class UpdateChoice
{
    public static readonly string AutoTitle = Loc.Key("Install updates automatically");
    /// <summary>Both moments: with the app open and nothing going on, or at its next start, for who always has protection on.</summary>
    public static readonly string AutoSub = Loc.Key("Only when you aren't playing or using Pickroute. With protection on, it waits until Pickroute next opens. It restarts and says what changed.");
    /// <summary>The automatic one's line while Check for updates is off: why neither can be picked.</summary>
    public static readonly string OffSub = Loc.Key("Turn on Check for updates to choose.");
    public static readonly string AskTitle = Loc.Key("Ask me first");
    public static readonly string AskSub = Loc.Key("Nothing installs until you click Update.");
    /// <summary>The two lines in a copy that can't replace its own exe (<see cref="Updater.CanSelfUpdate"/>): it promises neither.</summary>
    public static readonly string CantAutoSub = Loc.Key("This copy can't install updates by itself.");
    public static readonly string CantAskSub = Loc.Key("Update opens the release page.");
    /// <summary>The question's line, once, after an update.</summary>
    public static readonly string Question = Loc.Key("Pickroute can now update by itself, never during a game.");

    /// <summary>The app may install a new version with no click: picked, with the update check on, in a copy that can replace itself.</summary>
    public static bool Automatic(UpdateInstall picked, bool checkUpdates, bool canSelfUpdate) => picked == UpdateInstall.Automatic && checkUpdates && canSelfUpdate;

    /// <summary>
    /// The question is due: somebody who already had the app and was never asked. A new install picked in its options (or keeps the click),
    /// and there is nothing to ask with the update check off or in a copy that can't replace itself.
    /// </summary>
    public static bool AskDue(UpdateInstall picked, bool newInstall, bool checkUpdates, bool canSelfUpdate) =>
        picked == UpdateInstall.NotAsked && !newInstall && checkUpdates && canSelfUpdate;

    /// <summary>What an update the app installed by itself says: the version, then what changed in it when there is a line for it.</summary>
    public static string UpdatedSays(string version) =>
        Loc.F("Updated to {0}.", version) + (WhatsNew.ShortFor(version) is string line ? " " + Loc.T(line) : "");
}
