namespace SRT.Core;

public static partial class Updater
{
    /// <summary>
    /// How long to wait before each new try at a rename while another program holds the file, 6 s in all: an antivirus reads a new exe for a
    /// moment, and Windows doesn't rename a file that is open that way. The update failed at the first try.
    /// </summary>
    public static readonly TimeSpan[] HeldWaits = [.. new[] { 100, 250, 500, 1000, 2000, 2000 }.Select(ms => TimeSpan.FromMilliseconds(ms))];

    /// <summary>
    /// One rename of an update, tried again only while another program holds the file (ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION).
    /// Any other error, or a file still held at the end, is thrown as it came. It sleeps: never on the window's thread.
    /// </summary>
    public static void Rename(string from, string to, bool replace = false, Action<TimeSpan> sleep = null)
    {
        for (var i = 0; ; i++)
        {
            try { File.Move(from, to, replace); return; }
            catch (IOException ex) when (i < HeldWaits.Length && UpdateFailure.WindowsCode(ex) is 32 or 33)
            {
                if (i == 0) Log.Info($"Update: another program is using {Path.GetFileName(from)}. Trying again for a few seconds.");
                (sleep ?? Thread.Sleep)(HeldWaits[i]);
            }
        }
    }
}
