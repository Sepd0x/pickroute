using System.Windows.Threading;

namespace SRT;

/// <summary>
/// A search over a very long list (a library of hundreds of thousands of games, a game with thousands of achievements) waits for a
/// pause in the typing: each letter filtered the whole list again and the window stopped for a moment at each one. A short list
/// is filtered at each letter, as before.
/// </summary>
public sealed class SearchPause
{
    /// <summary>From this many rows the search waits for the pause.</summary>
    public const int From = 5000;
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(250);

    DispatcherTimer _timer;
    Action _then;

    /// <summary>True while a search waits for the pause.</summary>
    public bool Waiting => _timer?.IsEnabled == true;

    /// <summary>Runs <paramref name="then"/> now for a short list, or after the pause for a long one (a newer letter starts the wait again).</summary>
    public void Run(int rows, Action then)
    {
        _timer?.Stop();
        if (rows < From) { _then = null; then(); return; }
        _then = then;
        if (_timer == null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = Wait };
            _timer.Tick += (_, _) => { _timer.Stop(); var a = _then; _then = null; a?.Invoke(); };
        }
        _timer.Start();
    }
}
