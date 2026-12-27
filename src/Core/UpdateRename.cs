namespace SRT.Core;

public static partial class Updater
{
    /// <summary>
    /// How long to wait before each new try at a rename while another program holds the file, 6 s in all: an antivirus reads a new exe for a
    /// moment, and Windows doesn't rename a file that is open that way. The update failed at the first try.
    /// </summary>
    public static readonly TimeSpan[] HeldWaits = [.. new[] { 100, 250, 500, 1000, 2000, 2000 }.Select(ms => TimeSpan.FromMilliseconds(ms))];

    /// <summary>The same while no exe is at the usual name (the middle of <see cref="Swap"/>): under a second, then the old one goes back.</summary>
    public static readonly TimeSpan[] GapWaits = [.. new[] { 100, 250, 500 }.Select(ms => TimeSpan.FromMilliseconds(ms))];

    /// <summary>
    /// One rename of an update, tried again only while another program holds the file (ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION).
    /// Any other error, or a file still held at the end, is thrown as it came. It sleeps: never on the window's thread.
    /// </summary>
    public static void Rename(string from, string to, bool replace = false, Action<TimeSpan> sleep = null, IReadOnlyList<TimeSpan> waits = null)
    {
        waits ??= HeldWaits;
        for (var i = 0; ; i++)
        {
            try { File.Move(from, to, replace); return; }
            catch (IOException ex) when (i < waits.Count && UpdateFailure.WindowsCode(ex) is 32 or 33)
            {
                if (i == 0) Log.Info($"Update: another program is using {Path.GetFileName(from)}. Trying again for a moment.");
                (sleep ?? Thread.Sleep)(waits[i]);
            }
        }
    }

    /// <summary>
    /// Waits until nothing holds the file, and changes nothing: Windows asks for the same rights to rename it to the name it already has.
    /// Still held after <see cref="HeldWaits"/>: the same error as <see cref="Rename"/>.
    /// </summary>
    public static void WaitUntilFree(string file) => Rename(file, file);
}
