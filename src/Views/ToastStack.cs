namespace SRT;

/// <summary>One toast on screen: its words, tone ("Ok", "Warn", "Error", "Info"), the problem it is about and how long it stays.</summary>
public sealed class ToastItem
{
    public string Text { get; set; }
    public string Tone { get; init; }
    /// <summary>The NoticeKind it is about (a problem the app sees the end of), or null.</summary>
    public string Kind { get; init; }
    /// <summary>When it goes; never while <see cref="Sticky"/>.</summary>
    public DateTime Until { get; set; }
    /// <summary>An error: it stays until it is closed or what it is about is resolved.</summary>
    public bool Sticky { get; set; }
    /// <summary>How many times the same words came while it was on screen (shown as ×2, ×3…).</summary>
    public int Count { get; set; } = 1;
    public string ActionText { get; set; }
    public Func<Task> Action { get; set; }
    /// <summary>It never gets a button, not even an error's Report a problem (MainWindow.ToastNoButton).</summary>
    public bool NoButton { get; init; }
    /// <summary>Toasts that go together once what they offer is done or no longer about now (<see cref="ToastStack.Drop"/>), or null.</summary>
    public string Group { get; init; }

    /// <summary>A problem with protection that isn't solved yet: nothing that only says something went fine pushes it away.</summary>
    public bool Holds => Kind != null && Tone is "Warn" or "Error";
}

/// <summary>
/// The toasts on screen, oldest first: at most <see cref="Max"/>, the newest at the bottom and the one before it just above.
/// The same words again only count up. A third one pushes out the oldest, unless that one is a problem the app is still waiting
/// on (<see cref="ToastItem.Holds"/>): an OK never covers an unresolved protection warning.
/// </summary>
public sealed class ToastStack
{
    public const int Max = 2;

    readonly List<ToastItem> _items = new();

    public IReadOnlyList<ToastItem> Shown => _items;

    public ToastItem Newest => _items.Count > 0 ? _items[^1] : null;

    public ToastItem Previous => _items.Count > 1 ? _items[^2] : null;

    /// <summary>
    /// How long a toast stays: an OK or a note 3 s at least, a warning 6 s, a little longer for long words (14 letters a second);
    /// one with a button 12 s, so there is time to press it. An error stays (<see cref="ToastItem.Sticky"/>).
    /// </summary>
    public static TimeSpan Life(string tone, int length, bool action) =>
        TimeSpan.FromSeconds(action ? Math.Max(12, length / 14.0)
            : tone == "Warn" || tone == "Error" ? Math.Clamp(length / 14.0, 6, 10)
            : Math.Clamp(length / 14.0, 3, 6));

    /// <summary>Puts <paramref name="t"/> on screen and says what it became: the same toast counted up, or the new one.</summary>
    public ToastItem Push(ToastItem t, DateTime now)
    {
        Expire(now);
        var same = _items.FirstOrDefault(i => i.Text == t.Text && i.Tone == t.Tone);
        if (same != null)
        {
            same.Count++;
            if (t.Until > same.Until) same.Until = t.Until;
            same.Sticky |= t.Sticky;
            if (t.Action != null) { same.Action = t.Action; same.ActionText = t.ActionText; }
            _items.Remove(same);
            _items.Add(same);   // back at the bottom, where the eye is
            return same;
        }
        _items.Add(t);
        while (_items.Count > Max)
        {
            // the oldest that doesn't hold its place goes; if all the older ones hold and the new one doesn't, the new one goes
            var drop = _items.Take(_items.Count - 1).FirstOrDefault(i => !i.Holds || t.Holds) ?? t;
            _items.Remove(drop);
            if (drop == t) return null;
        }
        return t;
    }

    /// <summary>Takes away what ran its time. True when something went.</summary>
    public bool Expire(DateTime now) => _items.RemoveAll(i => !i.Sticky && now >= i.Until) > 0;

    /// <summary>What a toast is about was solved (protection back): its warnings and errors go.</summary>
    public bool Resolve(string kind) => _items.RemoveAll(i => i.Kind == kind && i.Holds) > 0;

    /// <summary>The toasts of a group go (<see cref="ToastItem.Group"/>). True when something went.</summary>
    public bool Drop(string group) => _items.RemoveAll(i => i.Group != null && i.Group == group) > 0;

    public bool Close(ToastItem t) => t != null && _items.Remove(t);

    public void Clear() => _items.Clear();

    /// <summary>When the next one goes by itself, or null when none does.</summary>
    public DateTime? NextEnd => _items.Where(i => !i.Sticky).Select(i => (DateTime?)i.Until).Min();
}
