using System.Globalization;

namespace SRT.Core;

public enum GameRunState { Starting, Running, Stopped, Failed }

/// <summary>One game the app runs through a helper: idling, or open for its achievements.</summary>
public sealed class GameSession
{
    public uint AppId { get; init; }
    public GameRunState State { get; internal set; }
    /// <summary>Why it stopped or failed, in English (the page translates it).</summary>
    public string Why { get; internal set; }
    public DateTime StartedUtc { get; internal set; }
    public DateTime? StoppedUtc { get; internal set; }
    /// <summary>The account Steam had when the helper connected.</summary>
    public string SteamId { get; internal set; }
    /// <summary>Started for the idle (true) or only to read or change achievements (false: it stops when that's done).</summary>
    public bool Idle { get; internal set; }
    /// <summary>When the account first bought the game, Unix seconds, as Steam said when the helper connected (0 = not known).</summary>
    public uint Purchased { get; internal set; }
    /// <summary>Free to play, as Steam said when the helper connected: no refund window to keep.</summary>
    public bool Free { get; internal set; }
    internal HelperConnection Conn { get; set; }
    public TimeSpan Elapsed(DateTime nowUtc) => (StoppedUtc ?? nowUtc) - StartedUtc;
}

public enum StartResult { Started, AlreadyRunning, NeedsRefundOk, Refused, Failed }

/// <summary>
/// The idle and the achievements, through one helper per game (<see cref="SteamHelper"/>). The rules:
/// <list type="bullet">
/// <item>At most <see cref="MaxGames"/> games at once (Steam's own limit for "in game").</item>
/// <item>CS2 (730) can idle while CS2 isn't open; when CS2 opens, its idle stops (the real game counts the hours then, and Steam
/// would refuse to start it next to the helper). Its achievements are never changed (<see cref="AchievementsBlocked"/>).</item>
/// <item>A game bought less than 14 days ago asks first: idling can use up the 2 hours of Steam's refund window. A free game doesn't.</item>
/// <item>Everything stops when the app closes (the helpers' job ends them even after a crash), before Steam is closed by the
/// app (account switch, restart), and when Steam's account changes under it.</item>
/// <item>Nothing is ever tried again by itself: a game that fails or stops says why and waits for you.</item>
/// </list>
/// All public methods are meant for one thread (the UI's); the helpers' events come back through <see cref="Changed"/>.
/// </summary>
public sealed class SteamGames : IDisposable
{
    public const int MaxGames = 32;
    public const int MaxWhy = 300;

    /// <summary>
    /// What a helper says (its errors, why it stopped) as the app shows and logs it: one line (line breaks, control and format
    /// characters become spaces), at most <see cref="MaxWhy"/> characters. Null when nothing is left.
    /// </summary>
    public static string OneLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.Length > MaxWhy * 4) text = text[..(MaxWhy * 4)];
        var t = new string(text.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Format ? ' ' : c).ToArray()).Trim();
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        return t.Length > MaxWhy ? t[..(MaxWhy - 1)].TrimEnd() + "…" : t;
    }
    public const uint Cs2AppId = 730;
    public static readonly TimeSpan RefundWindow = TimeSpan.FromDays(14);

    readonly IHelperStarter _starter;
    readonly string _fake;
    readonly Dictionary<uint, GameSession> _games = new();
    readonly object _lock = new();
    bool _disposed;

    /// <summary>A game started, stopped or failed. May come from a helper's thread.</summary>
    public event Action<GameSession> Changed;

    /// <param name="fake">Tests only: the helpers run <see cref="FakeGame"/> in this mode.</param>
    public SteamGames(IHelperStarter starter, string fake = null)
    {
        _starter = starter;
        _fake = fake;
    }

    public IReadOnlyList<GameSession> Sessions { get { lock (_lock) return _games.Values.OrderBy(g => g.StartedUtc).ToList(); } }

    public IReadOnlyList<uint> Idling { get { lock (_lock) return _games.Values.Where(g => g.Idle && g.State is GameRunState.Running or GameRunState.Starting).Select(g => g.AppId).ToList(); } }

    public GameSession Get(uint appId) { lock (_lock) return _games.GetValueOrDefault(appId); }

    int Live { get { lock (_lock) return _games.Values.Count(g => g.State is GameRunState.Running or GameRunState.Starting); } }

    /// <summary>The games that run: a game Steam refused, or one that stopped, stays in <see cref="Sessions"/> with its reason but isn't counted.</summary>
    public static int Running(IEnumerable<GameSession> sessions) => sessions?.Count(x => x.State == GameRunState.Running) ?? 0;

    /// <summary>An automation's Idle step went: more games run than the <paramref name="runningBefore"/> before it, or every game it asked
    /// for runs. A game Steam refused never counts as running.</summary>
    public static bool IdleStepRan(IEnumerable<uint> asked, int runningBefore, IEnumerable<GameSession> sessions)
    {
        var now = sessions?.ToList() ?? [];
        return Running(now) > runningBefore || asked.All(a => now.Any(x => x.AppId == a && x.State == GameRunState.Running));
    }

    /// <summary>Why a game can't start now (null = it can).</summary>
    public static string StartProblem(uint appId, bool cs2Running, int live, bool alreadyLive)
    {
        if (appId == 0) return "Not a game.";
        if (alreadyLive) return null;
        if (appId == Cs2AppId && cs2Running) return "CS2 is open, so its hours already count.";
        if (live >= MaxGames) return $"Steam counts at most {MaxGames} games at once.";
        return null;
    }

    /// <summary>A game first bought less than 14 days ago, by what Steam says (0 = Steam doesn't say: no warning).</summary>
    public static bool InRefundWindow(uint purchasedUnix, DateTime nowUtc) =>
        purchasedUnix != 0 && nowUtc - DateTimeOffset.FromUnixTimeSeconds(purchasedUnix).UtcDateTime < RefundWindow;

    /// <summary>The idle asks first: bought less than 14 days ago, and not a free game (Steam refunds no free game; its license is dated
    /// the day it was added to the library).</summary>
    public static bool AsksForRefund(uint purchasedUnix, bool free, DateTime nowUtc) => !free && InRefundWindow(purchasedUnix, nowUtc);

    /// <summary>
    /// Idle asked for a game already open for Achievements: the refund question first, as when it starts. Not for one already idling,
    /// not with the OK given, and not while it is still starting (its purchase date isn't known yet).
    /// </summary>
    public static bool IdleNeedsRefundOk(bool idle, bool idlingAlready, bool refundOk, bool running, uint purchasedUnix, bool free, DateTime nowUtc) =>
        idle && !idlingAlready && !refundOk && running && AsksForRefund(purchasedUnix, free, nowUtc);

    /// <summary>Achievements the app never changes. CS2: the account is worth too much to touch its stats.</summary>
    public static bool AchievementsBlocked(uint appId) => appId == Cs2AppId;

    /// <summary>
    /// Starts the idle for a game. <paramref name="refundOk"/>: you already said yes to idling a game still in its refund window.
    /// One try: the reason stays in <see cref="GameSession.Why"/> when it doesn't work.
    /// </summary>
    public async Task<(StartResult Result, string Why)> StartIdle(uint appId, bool cs2Running, bool refundOk = false)
    {
        var (s, why) = await Open(appId, cs2Running, idle: true, refundOk).ConfigureAwait(false);
        return (s, why);
    }

    async Task<(StartResult, string)> Open(uint appId, bool cs2Running, bool idle, bool refundOk)
    {
        GameSession g;
        lock (_lock)
        {
            if (_disposed) return (StartResult.Refused, "The app is closing.");
            var have = _games.GetValueOrDefault(appId);
            var live = have?.State is GameRunState.Running or GameRunState.Starting;
            if (StartProblem(appId, cs2Running, _games.Values.Count(x => x.State is GameRunState.Running or GameRunState.Starting), live) is string no)
                return (StartResult.Refused, no);
            if (live)
            {
                // Open for Achievements (no refund question there, it closes at once): idling it asks as a new start does, or Steam's
                // 2 hours for a refund went with no word
                if (IdleNeedsRefundOk(idle, have.Idle, refundOk, have.State == GameRunState.Running, have.Purchased, have.Free, DateTime.UtcNow))
                    return (StartResult.NeedsRefundOk, "Bought less than 14 days ago: idling can use up Steam's 2 hours for a refund.");
                if (idle) have.Idle = true;
                return (StartResult.AlreadyRunning, null);
            }
            g = new GameSession { AppId = appId, State = GameRunState.Starting, StartedUtc = DateTime.UtcNow, Idle = idle };
            _games[appId] = g;
        }
        Changed?.Invoke(g);
        HelperConnection c = null;
        try
        {
            c = await HelperConnection.Open(_starter, appId, _fake).ConfigureAwait(false);
            var hello = await c.Ask(HelperProtocol.OpHello).ConfigureAwait(false);
            if (!hello.Ok) throw new InvalidOperationException(OneLine(hello.Error) ?? "Steam couldn't take the game.");
            if (hello.AppId != appId) throw new InvalidOperationException($"Steam took the helper as game {hello.AppId}, not {appId}.");
            if (!hello.Owned) throw new InvalidOperationException("This Steam account doesn't own the game.");
            g.Purchased = hello.Purchased;
            g.Free = hello.Free;
            if (idle && !refundOk && AsksForRefund(hello.Purchased, hello.Free, DateTime.UtcNow))
            {
                await c.Stop("Waiting for your answer about the refund window.").ConfigureAwait(false);
                c.Dispose();
                Finish(g, GameRunState.Stopped, "Bought less than 14 days ago: idling can use up Steam's 2 hours for a refund.");
                return (StartResult.NeedsRefundOk, g.Why);
            }
            lock (_lock)
            {
                g.SteamId = hello.SteamId;
                g.Conn = c;
                if (_disposed || g.State != GameRunState.Starting) { c.Dispose(); return (StartResult.Refused, g.Why ?? "Stopped while starting."); }
                g.State = GameRunState.Running;
            }
            c.Ended += conn => OnEnded(g, conn);
            if (!c.Alive) OnEnded(g, c);   // it went between the answer and the handler
            Changed?.Invoke(g);
            return (StartResult.Started, null);
        }
        catch (Exception ex)
        {
            c?.Dispose();
            Finish(g, GameRunState.Failed, ex.Message);
            return (StartResult.Failed, ex.Message);
        }
    }

    void OnEnded(GameSession g, HelperConnection c)
    {
        lock (_lock) { if (g.Conn != c || g.State is GameRunState.Stopped or GameRunState.Failed) return; }
        Finish(g, GameRunState.Stopped, c.EndedWhy);
    }

    void Finish(GameSession g, GameRunState state, string why)
    {
        lock (_lock)
        {
            if (g.State is GameRunState.Stopped or GameRunState.Failed) return;
            g.State = state;
            g.Why = OneLine(why);
            g.StoppedUtc = DateTime.UtcNow;
        }
        Changed?.Invoke(g);
    }

    /// <summary>Stops one game. <paramref name="why"/> is kept as the reason.</summary>
    public async Task Stop(uint appId, string why = "Stopped.")
    {
        GameSession g;
        HelperConnection c;
        lock (_lock)
        {
            g = _games.GetValueOrDefault(appId);
            if (g == null || g.State is GameRunState.Stopped or GameRunState.Failed) return;
            c = g.Conn;
        }
        Finish(g, GameRunState.Stopped, why);
        if (c != null) { await c.Stop(why).ConfigureAwait(false); c.Dispose(); }
    }

    /// <summary>Stops every game, all at once (the app closing, an account switch, Steam closing).</summary>
    public async Task StopAll(string why)
    {
        List<uint> ids;
        lock (_lock) ids = _games.Values.Where(g => g.State is GameRunState.Running or GameRunState.Starting).Select(g => g.AppId).ToList();
        await Task.WhenAll(ids.Select(id => Stop(id, why))).ConfigureAwait(false);
    }

    /// <summary>
    /// Idle's Stop all (the page, an automation): only the games idling. A game open for Achievements (reading or applying) was stopped
    /// too, and its Apply cut half-way.
    /// </summary>
    public async Task StopIdle(string why)
    {
        List<uint> ids;
        lock (_lock) ids = IdleIds(_games.Values.Select(g => (g.AppId, g.Idle, g.State)));
        await Task.WhenAll(ids.Select(id => Stop(id, why))).ConfigureAwait(false);
    }

    /// <summary>The games Idle's Stop all stops: running or starting, and started for the idle.</summary>
    public static List<uint> IdleIds(IEnumerable<(uint AppId, bool Idle, GameRunState State)> games) =>
        games.Where(g => g.Idle && g.State is GameRunState.Running or GameRunState.Starting).Select(g => g.AppId).ToList();

    /// <summary>
    /// What the app's tick must stop, from what it sees: CS2 open stops CS2's idle; Steam on another account (or closed) stops
    /// every game started on the old one. Pure, so it is tested without Steam.
    /// </summary>
    public static List<(uint AppId, string Why)> ToStop(IEnumerable<(uint AppId, string SteamId)> live, bool cs2Running, string activeSteamId, bool steamRunning)
    {
        var stop = new List<(uint, string)>();
        foreach (var (app, sid) in live)
        {
            if (!steamRunning) stop.Add((app, "Steam was closed."));
            else if (activeSteamId != null && sid != null && activeSteamId != sid) stop.Add((app, "Steam switched to another account."));
            else if (app == Cs2AppId && cs2Running) stop.Add((app, "CS2 opened: the game itself counts the hours now."));
        }
        return stop;
    }

    /// <summary>
    /// The app is about to open CS2 (Join, Reopen) with a helper on 730 (its idle, or a read of its achievements): Steam counts the
    /// helper as CS2 running and refuses to open the real game next to it, so CS2 never opened and the tick never stopped the idle.
    /// </summary>
    public static bool StopsBeforeCs2Opens(IEnumerable<(uint AppId, GameRunState State)> games) =>
        games.Any(g => g.AppId == Cs2AppId && g.State is GameRunState.Running or GameRunState.Starting);

    /// <summary>Stops the helper on 730 before the app opens CS2 (see <see cref="StopsBeforeCs2Opens"/>). True when one was stopped.</summary>
    public async Task<bool> StopBeforeCs2Opens()
    {
        bool live;
        lock (_lock) live = StopsBeforeCs2Opens(_games.Values.Select(g => (g.AppId, g.State)));
        if (!live) return false;
        await Stop(Cs2AppId, "CS2 opened: the game itself counts the hours now.").ConfigureAwait(false);
        return true;
    }

    /// <summary>The app's tick (every few seconds): applies <see cref="ToStop"/>.</summary>
    public async Task Tick(bool cs2Running, string activeSteamId, bool steamRunning)
    {
        List<(uint, string)> live;
        lock (_lock) live = _games.Values.Where(g => g.State == GameRunState.Running).Select(g => (g.AppId, g.SteamId)).ToList();
        foreach (var (app, why) in ToStop(live, cs2Running, activeSteamId, steamRunning)) await Stop(app, why).ConfigureAwait(false);
    }

    /// <summary>Clears the games that stopped or failed from <see cref="Sessions"/>.</summary>
    public void Forget()
    {
        lock (_lock) foreach (var id in _games.Values.Where(g => g.State is GameRunState.Stopped or GameRunState.Failed).Select(g => g.AppId).ToList()) _games.Remove(id);
    }

    // ------------------------------------------------------------ The library

    /// <summary>
    /// The games the account signed in to Steam owns, installed or not, through a library helper (connected without a game: Steam shows
    /// none and counts no hours), stopped after. The SteamID is the account Steam had. Throws with the reason (Steam closed, not signed in).
    /// </summary>
    public async Task<(string SteamId, List<LibraryApp> Games)> ReadLibrary()
    {
        lock (_lock) if (_disposed) throw new InvalidOperationException("The app is closing.");
        var c = await HelperConnection.Open(_starter, 0, _fake).ConfigureAwait(false);
        try
        {
            var hello = await c.Ask(HelperProtocol.OpHello).ConfigureAwait(false);
            if (!hello.Ok) throw new InvalidOperationException(OneLine(hello.Error) ?? "Steam didn't say which account is signed in.");
            return (hello.SteamId, await ReadPages(from => c.Ask(HelperProtocol.OpLibrary, from: from), hello.SteamId).ConfigureAwait(false));
        }
        finally
        {
            await c.Stop("Done with the library.").ConfigureAwait(false);
            c.Dispose();
        }
    }

    /// <summary>
    /// The whole library, page after page (<see cref="SteamLibrary.PageApps"/> each), so a large one isn't cut: every page for the same
    /// account <paramref name="steamId"/>, and at most <see cref="SteamLibrary.MaxApps"/>. Throws with the reason.
    /// </summary>
    public static async Task<List<LibraryApp>> ReadPages(Func<int, Task<HelperReply>> ask, string steamId)
    {
        var all = new List<LibraryApp>();
        for (var from = 0; ;)
        {
            var r = await ask(from).ConfigureAwait(false);
            if (!r.Ok) throw new InvalidOperationException(OneLine(r.Error) ?? "Steam didn't give the account's games.");
            if (!SteamIds.IsId64(steamId) || r.SteamId != steamId) throw new InvalidOperationException("Steam switched to another account.");
            all.AddRange(r.Games ?? []);
            // a page that doesn't move forward (or goes past the limit) is the last
            if (r.Next <= from || r.Next >= SteamLibrary.MaxApps || all.Count >= SteamLibrary.MaxApps) break;
            from = r.Next;
        }
        return SteamLibrary.Clean(all);
    }

    // ------------------------------------------------------------ Achievements

    /// <summary>
    /// Runs <paramref name="work"/> with a helper for the game: the idle's own when the game is idling, otherwise one opened for this
    /// and stopped after.
    /// </summary>
    async Task<T> WithGame<T>(uint appId, bool cs2Running, Func<HelperConnection, Task<T>> work)
    {
        var g = Get(appId);
        var opened = false;
        if (g?.State != GameRunState.Running)
        {
            var (r, why) = await Open(appId, cs2Running, idle: false, refundOk: true).ConfigureAwait(false);
            if (r is not (StartResult.Started or StartResult.AlreadyRunning)) throw new InvalidOperationException(why ?? "Steam couldn't take the game.");
            opened = r == StartResult.Started;
            g = Get(appId);
        }
        if (g?.Conn == null) throw new InvalidOperationException("The game is still starting. Try again in a moment.");
        try { return await work(g.Conn).ConfigureAwait(false); }
        finally { if (opened && g is { Idle: false }) await Stop(appId, "Done with the achievements.").ConfigureAwait(false); }
    }

    /// <summary>The game's achievements with their state. Throws with the reason.</summary>
    public Task<List<AchievementState>> Achievements(uint appId, bool cs2Running) => WithGame(appId, cs2Running, async c =>
    {
        var r = await c.Ask(HelperProtocol.OpAchievements).ConfigureAwait(false);
        if (!r.Ok) throw new InvalidOperationException(OneLine(r.Error) ?? "Steam didn't give the achievements.");
        return r.Items ?? new List<AchievementState>();
    });

    /// <summary>
    /// Changes achievements and writes what really changed to <paramref name="history"/> (so it can be undone). Refused for
    /// <see cref="AchievementsBlocked"/> games. Returns the list after the change and what Steam or the app refused.
    /// </summary>
    public async Task<(List<AchievementState> Items, List<string> Failed, HistoryEntry Entry)> SetAchievements(uint appId, bool cs2Running,
        IReadOnlyList<AchievementChange> changes, AchievementHistory history, string gameName = null, string action = "set", string onlyAccount = null,
        IProgress<(int Done, int Total)> progress = null)
    {
        if (AchievementsBlocked(appId)) throw new InvalidOperationException("The app doesn't change CS2's achievements.");
        if (changes == null || changes.Count == 0) throw new ArgumentException("Nothing to change.");
        if (changes.Count > HelperProtocol.MaxApply) throw new ArgumentException("Too many changes at once.");
        return await WithGame(appId, cs2Running, async c =>
        {
            // The account is the one the helper runs on now, checked before anything is changed
            if (onlyAccount != null && UndoAccountProblem(onlyAccount, Get(appId)?.SteamId) is string other) throw new InvalidOperationException(other);
            var before = await c.Ask(HelperProtocol.OpAchievements).ConfigureAwait(false);
            if (!before.Ok) throw new InvalidOperationException(OneLine(before.Error) ?? "Steam didn't give the achievements.");
            // Each part with its own wait (SetWait): on the 30 s of a plain question a slow store ended the helper after Steam had taken
            // the first part, and nothing went in the history to undo it
            var (after, failed, why) = await SetInParts(changes, part => c.Ask(HelperProtocol.OpSet, part, SetWait), before.Items, progress).ConfigureAwait(false);
            // one entry for the whole Apply, whatever parts went through (Undo takes back all of it)
            var entry = history?.Add(appId, Get(appId)?.SteamId, gameName, action, before.Items ?? new(), after ?? new(), DateTime.UtcNow, changes.Select(x => x?.Id));
            if (why != null) throw new InvalidOperationException(why + (entry != null ? " (What did change is in the history.)" : ""));
            return (after, failed, entry);
        }).ConfigureAwait(false);
    }

    /// <summary>One "set" part may take Steam longer than a plain question (it stores the stats): its own wait, not the 30 s of the others.</summary>
    public static readonly TimeSpan SetWait = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Sends the changes <see cref="HelperProtocol.MaxChanges"/> at a time (a game with more achievements than one "set" takes), saying
    /// how many went after each part. Stops at the first part Steam refuses, or that the helper doesn't answer once a part went: the list
    /// after the last part that answered, what was refused, and why it stopped (null when every part went).
    /// </summary>
    public static async Task<(List<AchievementState> After, List<string> Failed, string Why)> SetInParts(IReadOnlyList<AchievementChange> changes,
        Func<List<AchievementChange>, Task<HelperReply>> set, List<AchievementState> before, IProgress<(int Done, int Total)> progress = null)
    {
        var after = before;
        var failed = new List<string>();
        for (var done = 0; done < changes.Count;)
        {
            var part = changes.Skip(done).Take(HelperProtocol.MaxChanges).ToList();
            HelperReply r;
            // A helper that stops or doesn't answer after the first part: what the parts before changed is already in Steam, so it comes
            // back as a stop (the history gets the entry that undoes it) and not as an error that would lose it
            try { r = await set(part).ConfigureAwait(false); }
            catch (Exception ex) when (done > 0) { return (after, failed, OneLine(ex.Message) ?? "The Steam helper stopped."); }
            after = r.Items ?? after;
            failed.AddRange(r.Failed ?? []);
            if (!r.Ok) return (after, failed, OneLine(r.Error) ?? "Steam refused the change.");
            done += part.Count;
            progress?.Report((done, changes.Count));
        }
        return (after, failed, null);
    }

    /// <summary>Every achievement of the list that can still be unlocked (not protected, not yet achieved).</summary>
    public static List<AchievementChange> UnlockAll(IEnumerable<AchievementState> items) =>
        items.Where(a => !a.Protected && !a.Achieved).Select(a => new AchievementChange { Id = a.Id, On = true }).ToList();

    /// <summary>Why an undo can't run on the Steam account the helper has now (<paramref name="current"/>): only on the account the
    /// entry was made on (<paramref name="entryAccount"/>). Null when it can.</summary>
    public static string UndoAccountProblem(string entryAccount, string current) =>
        string.IsNullOrEmpty(entryAccount) || string.IsNullOrEmpty(current) ? "The app can't tell which Steam account made this change, so it wasn't undone."
        : !string.Equals(entryAccount, current, StringComparison.Ordinal) ? "This change was made on another Steam account. Switch Steam to that account to undo it."
        : null;

    /// <summary>Undoes one entry of the history: the inverse of what it changed, only on the Steam account it was made on. What is back
    /// to how it was leaves the entry; the entry is marked undone only when all of it is (what Steam refused can be undone again).</summary>
    public async Task<(List<AchievementState> Items, List<string> Failed)> Undo(HistoryEntry entry, bool cs2Running, AchievementHistory history)
    {
        var inverse = AchievementHistory.Inverse(entry);
        if (inverse.Count == 0) throw new InvalidOperationException("This change was already undone.");
        var (items, failed, _) = await SetAchievements(entry.AppId, cs2Running, inverse, history, entry.Game, "undo", entry.SteamId ?? "").ConfigureAwait(false);
        history.MarkUndone(entry, items);
        return (items, failed);
    }

    public void Dispose()
    {
        List<HelperConnection> conns;
        lock (_lock)
        {
            _disposed = true;
            conns = _games.Values.Where(g => g.Conn != null).Select(g => g.Conn).ToList();
            foreach (var g in _games.Values.Where(g => g.State is GameRunState.Running or GameRunState.Starting))
            {
                g.State = GameRunState.Stopped;
                g.Why = "The app closed.";
                g.StoppedUtc = DateTime.UtcNow;
            }
        }
        foreach (var c in conns) try { c.Dispose(); } catch { }
    }

    public static string Hours(TimeSpan t) => t.TotalHours >= 1 ? t.TotalHours.ToString("0.0", CultureInfo.InvariantCulture) + " h" : t.Minutes + " min";
}
