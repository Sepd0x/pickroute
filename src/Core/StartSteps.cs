using System.Diagnostics;

namespace SRT.Core;

/// <summary>
/// The window's start after the first sync, one step at a time: each step runs in its own turn of the window's queue (the window
/// draws and answers clicks between two steps), a step that holds the window for long is named in the Log, and a step that throws
/// is said and the start goes on with the next one. Before, the steps ran as one piece: right after Windows started, the window
/// didn't respond for 18 s and the Log could only say "MainWindow.Startup".
/// </summary>
public static class StartSteps
{
    /// <summary>A step that holds the window at least this long is named in the Log.</summary>
    public static readonly TimeSpan Slow = TimeSpan.FromSeconds(2);

    /// <summary>The Log's line for a step that held the window (null under <see cref="Slow"/>).</summary>
    public static string SlowLine(string name, TimeSpan took) =>
        took < Slow ? null : $"Start: \"{name}\" held the window for {took.TotalSeconds:0.0} s.";

    /// <param name="between">What lets the window draw and answer before each step (the dispatcher's yield; a test passes its own).</param>
    /// <param name="warn">Where a slow step's line goes.</param>
    /// <param name="failed">Where a step that threw goes (the app says it like any other error).</param>
    /// <param name="elapsed">How long a step took (a test passes its own clock).</param>
    /// <param name="stop">Asked before each step: true ends the start there (the window is closing: a click can now land between steps).</param>
    /// <returns>False when <paramref name="stop"/> ended it. A step is timed up to its first wait: what it does after one isn't.</returns>
    public static async Task<bool> Run(IEnumerable<(string Name, Action Run)> steps, Func<Task> between, Action<string> warn, Action<string, Exception> failed,
        Func<Action, TimeSpan> elapsed = null, Func<bool> stop = null)
    {
        elapsed ??= Time;
        foreach (var (name, run) in steps)
        {
            await between();
            if (stop?.Invoke() == true) return false;
            Exception error = null;
            var took = elapsed(() =>
            {
                try { run(); }
                catch (Exception ex) { error = ex; }
            });
            if (error != null) failed(name, error);
            if (SlowLine(name, took) is string line) warn(line);
        }
        return true;
    }

    static TimeSpan Time(Action a)
    {
        var sw = Stopwatch.StartNew();
        a();
        return sw.Elapsed;
    }
}
