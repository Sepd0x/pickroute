namespace SRT.Core;

/// <summary>
/// The one-copy lock (<see cref="AppIds.InstanceLock"/>). A named mutex can exist with no owner: a copy that lost and still shows
/// "already running" keeps a handle on it (older versions too, which can't be changed). Deciding by "it already existed" would then
/// refuse every later start, with no copy running. So a copy that didn't create it tries to own it at once: it wins when nobody does.
/// </summary>
public static class InstanceLock
{
    /// <summary>The lock, and whether this copy now owns it. The caller keeps the mutex while it runs and disposes it if it lost.</summary>
    public static (Mutex Lock, bool First) Take(string name)
    {
        var m = new Mutex(true, name, out var created);
        if (created) return (m, true);
        try { return (m, m.WaitOne(0)); }
        catch (AbandonedMutexException) { return (m, true); }   // the copy that held it ended without letting go: it's free
    }
}
