namespace SRT.Core;

public sealed partial class Cs2ConfigStore
{
    /// <summary>
    /// The settings of an account whose copy was cut short really changed since, in a file that was read. <see cref="ChangedAfterCut"/> also
    /// counts one that couldn't be read, to be safe, and the page can't say of that one that its settings changed. Only for what is shown.
    /// </summary>
    public bool ReadChangedAfterCut(string steamId, IReadOnlyCollection<string> cats)
    {
        if (CutOf(steamId, cats) is not CfgCut cut || cut.Damaged) return false;
        var parts = PartsIn(cats);
        return Shas(steamId, Read(steamId)).Any(x => x.Value != null && parts.Contains(x.Key) && !cut.Knows(x.Key, x.Value));
    }
}
