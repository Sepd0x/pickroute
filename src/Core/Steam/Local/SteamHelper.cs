using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// The Steam helper: the app's own exe started again as <c>--steam-app &lt;appid&gt; &lt;pipe&gt;</c>, without admin, one per game.
/// While it lives Steam shows you in that game and counts its hours (the idle), and it reads and changes that game's
/// achievements when the app asks. It makes the pipe, waits 15 s for the app to connect, then connects to Steam as the game.
/// It leaves by itself, saying why, when: the app goes (the pipe closes), Steam closes, Steam switches account, or Steam can't
/// take the game. Past a short wait for a Steam still signing in (<see cref="SignInWait"/>), it never tries again: the app decides.
/// Started as <c>--steam-app library &lt;pipe&gt;</c> it is the library helper (<see cref="RealLibrary"/>): no game, it only says which
/// games the signed-in account owns. It writes no file and never runs as admin.
/// </summary>
public static class SteamHelper
{
    public const string Arg = "--steam-app";
    /// <summary>Tests only: a game without Steam (<see cref="FakeGame"/>), with its mode next.</summary>
    public const string FakeArg = "--fake";

    public const int ExitOk = 0, ExitArgs = 2, ExitElevated = 3, ExitNoApp = 4, ExitNoSteam = 5, ExitEnded = 6, ExitBroken = 7;

    public static readonly TimeSpan ConnectWait = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);
    /// <summary>How long it waits for Steam's answer with the stats.</summary>
    public static readonly TimeSpan StatsWait = TimeSpan.FromSeconds(10);
    /// <summary>How long a Steam that is still starting or signing in (an account switch restarts it) gets before the game fails.</summary>
    public static readonly TimeSpan SignInWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Connects with <paramref name="once"/>: a try that failed only because Steam wasn't ready yet is made again every second until
    /// <paramref name="max"/> has passed; any other answer (connected, or a failure waiting won't fix) comes back at once.
    /// </summary>
    public static string ConnectWaiting(Func<(string Why, bool NotReady)> once, TimeSpan max, Action<TimeSpan> sleep, Func<DateTime> now = null)
    {
        now ??= () => DateTime.UtcNow;
        var until = now() + max;
        while (true)
        {
            var (why, notReady) = once();
            if (why == null || !notReady || now() >= until) return why;
            sleep(TimeSpan.FromSeconds(1));
        }
    }

    static readonly Regex PipeName = new("^pickroute-steam-[0-9a-f]{32}$", RegexOptions.CultureInvariant);

    public static string NewPipeName() => "pickroute-steam-" + Guid.NewGuid().ToString("N");

    public static bool IsHelper(string[] args) => args is { Length: >= 1 } && args[0] == Arg;

    /// <summary>The word in a game's place for the library helper: no game, it only says which games the signed-in account owns.</summary>
    public const string LibraryWord = "library";

    /// <param name="AppId">The game, or 0 for the library helper.</param>
    public sealed record Options(uint AppId, string Pipe, string Fake)
    {
        public bool Library => AppId == 0;
    }

    /// <summary>The command line, or null when it isn't one this version starts: a game id above 0 (or "library") and a pipe name it made.</summary>
    public static Options Parse(string[] args)
    {
        if (args is not [Arg, var app, var pipe, ..] || !PipeName.IsMatch(pipe)) return null;
        uint id = 0;
        if (app != LibraryWord && (!uint.TryParse(app, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id == 0)) return null;
        string fake = null;
        if (args.Length == 5 && args[3] == FakeArg) fake = args[4];
        else if (args.Length != 3) return null;
        return new Options(id, pipe, fake);
    }

    /// <summary>The arguments the app starts a helper with (the inverse of <see cref="Parse"/>); game 0 is the library helper.</summary>
    public static string[] Args(uint appId, string pipe, string fake = null)
    {
        var app = appId == 0 ? LibraryWord : appId.ToString(CultureInfo.InvariantCulture);
        return fake == null ? [Arg, app, pipe] : [Arg, app, pipe, FakeArg, fake];
    }

    /// <summary>The helper's whole life, as this process is (admin or not).</summary>
    public static int Run(string[] args) => Run(args, Adb.Elevated);

    /// <summary>The helper's whole life. <paramref name="elevated"/>: it refuses to run as admin (it loads Steam's DLL and talks to it).</summary>
    public static int Run(string[] args, bool elevated)
    {
        if (elevated) return ExitElevated;
        var o = Parse(args);
        if (o == null) return ExitArgs;
        using var pipe = new NamedPipeServerStream(o.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        // The tests' fake game waits 3 s, so the "nobody connected" case doesn't hold the suite up
        try { pipe.WaitForConnectionAsync().Wait(o.Fake != null ? TimeSpan.FromSeconds(3) : ConnectWait); } catch { return ExitNoApp; }
        if (!pipe.IsConnected) return ExitNoApp;
        using IHelperGame game = o.Fake != null ? new FakeGame(o.AppId, o.Fake) : o.Library ? new RealLibrary() : new RealGame(o.AppId);
        var reader = new LineReader(pipe);
        void Say(HelperReply r)
        {
            try { HelperProtocol.WriteLine(pipe, HelperProtocol.Write(r), CancellationToken.None).Wait(TimeSpan.FromSeconds(5)); } catch { }
        }
        if (game.Connect() is string why)
        {
            Say(new HelperReply { Event = HelperProtocol.EventEnded, Error = why });
            return ExitNoSteam;
        }
        Task<string> next = null;
        var checkAt = DateTime.UtcNow + CheckEvery;
        while (true)
        {
            next ??= reader.Next(CancellationToken.None);
            var wait = checkAt - DateTime.UtcNow;
            bool got;
            try { got = next.Wait(wait < TimeSpan.Zero ? TimeSpan.Zero : wait); }
            catch { return ExitBroken; }   // a line too long, or the pipe broke mid-line
            if (got)
            {
                var line = next.Result;
                next = null;
                if (line == null) return ExitOk;   // the app closed the pipe: it went, or it stopped this game
                var req = HelperProtocol.Read<HelperRequest>(line);
                if (!HelperProtocol.Valid(req)) return ExitBroken;
                var reply = Handle(game, req);
                Say(reply);
                if (req.Op == HelperProtocol.OpQuit) return ExitOk;
                continue;
            }
            checkAt = DateTime.UtcNow + CheckEvery;
            if (game.Check() is string ended)
            {
                Say(new HelperReply { Event = HelperProtocol.EventEnded, Error = ended });
                return ExitEnded;
            }
        }
    }

    public static HelperReply Handle(IHelperGame game, HelperRequest req)
    {
        HelperReply r;
        try
        {
            r = req.Op switch
            {
                HelperProtocol.OpHello => game.Hello(),
                HelperProtocol.OpAchievements => game.Achievements(),
                HelperProtocol.OpSet => game.Set(req.Changes),
                HelperProtocol.OpLibrary => LibraryPage(game, req.From),
                _ => new HelperReply { Ok = true },
            };
        }
        catch (Exception ex) { r = new HelperReply { Error = ex.Message }; }
        r.Re = req.Re;
        return r;
    }

    /// <summary>The library read for page 0, kept for the pages after it (the same helper answers them all).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IHelperGame, HelperReply> Libraries = new();

    /// <summary>
    /// One page of the library: up to <see cref="SteamLibrary.PageApps"/> apps from <paramref name="from"/>, with their names cut as the
    /// app keeps them, and where the next page starts (0 on the last). Page 0 reads the library; the others reuse that reading.
    /// </summary>
    public static HelperReply LibraryPage(IHelperGame game, int from)
    {
        if (from == 0 || !Libraries.TryGetValue(game, out var all))
        {
            all = game.Library();
            Libraries.AddOrUpdate(game, all);
        }
        if (!all.Ok || all.Games == null) return new HelperReply { Ok = all.Ok, Error = all.Error, SteamId = all.SteamId, Games = all.Games == null ? null : new() };
        var page = all.Games.Skip(from).Take(SteamLibrary.PageApps).ToList();
        var next = from + page.Count;
        return new HelperReply { Ok = true, SteamId = all.SteamId, Games = SteamLibrary.Clean(page), Next = page.Count > 0 && next < all.Games.Count ? next : 0 };
    }

    /// <summary>
    /// Changes the achievements of a list the game already gave: each must exist and not be protected (set by the game's servers);
    /// one already in the asked state is skipped. Returns what to change and what to refuse, with why. Used by both games.
    /// </summary>
    public static (List<AchievementChange> Apply, List<string> Refused) Plan(IReadOnlyList<AchievementState> now, IEnumerable<AchievementChange> asked)
    {
        var byId = now.GroupBy(a => a.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var apply = new List<AchievementChange>();
        var refused = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in asked)
        {
            if (!seen.Add(c.Id)) continue;
            if (!byId.TryGetValue(c.Id, out var a)) refused.Add(c.Id + ": not in this game");
            else if (a.Protected) refused.Add(c.Id + ": protected (only the game's servers change it)");
            else if (a.Achieved != c.On) apply.Add(c);
        }
        return (apply, refused);
    }
}

/// <summary>What the helper talks to: Steam itself, or <see cref="FakeGame"/> in the tests.</summary>
public interface IHelperGame : IDisposable
{
    /// <summary>Null when connected as the game, otherwise why not.</summary>
    string Connect();
    HelperReply Hello();
    HelperReply Achievements();
    HelperReply Set(List<AchievementChange> changes);
    /// <summary>The games the signed-in account owns (the library helper only; a game's helper says it isn't one).</summary>
    HelperReply Library() => new() { Error = "This Steam helper runs a game, not the library." };
    /// <summary>Null while all is well; otherwise why the helper must leave (Steam closed, another account).</summary>
    string Check();
}

/// <summary>
/// The library helper through the running Steam: connected without a game (Steam shows none and counts no hours), it reads this PC's
/// Steam cache for the candidates (<see cref="SteamLibrary"/>) and keeps the ones the signed-in account owns. It changes nothing.
/// </summary>
public sealed class RealLibrary : IHelperGame
{
    readonly SteamClientNative _c = new();
    readonly ProcessAlive _steam = new(Steam.ProcessName);
    string _steamDir;
    ulong _steamId;

    public string Connect()
    {
        _steamDir = Steam.InstallDir();
        if (_steamDir == null) return "Steam isn't installed on this PC.";
        return SteamHelper.ConnectWaiting(() =>
        {
            if (!_steam.Now()) return ("Steam isn't running.", false);
            var why = _c.ConnectWithoutGame(_steamDir);
            var notReady = _c.NotReady;
            if (why == null && (_steamId = _c.SteamId) == 0) (why, notReady) = ("Steam isn't signed in to an account yet.", true);
            if (why != null) _c.Dispose();
            return (why, notReady);
        }, SteamHelper.SignInWait, Thread.Sleep);
    }

    public HelperReply Hello() => new() { Ok = true, AppId = 0, SteamId = _steamId.ToString(CultureInfo.InvariantCulture) };

    public HelperReply Library()
    {
        var candidates = SteamLibrary.ReadCandidates(_steamDir, out var why);
        if (candidates == null || candidates.Count == 0) return new HelperReply { Error = why };
        if (_c.SteamId != _steamId) return new HelperReply { Error = "Steam switched to another account." };
        return new HelperReply { Ok = true, SteamId = _steamId.ToString(CultureInfo.InvariantCulture), Games = SteamLibrary.Owned(candidates, _c.Owns) };
    }

    public HelperReply Achievements() => new() { Error = "The library helper has no game." };
    public HelperReply Set(List<AchievementChange> changes) => new() { Error = "The library helper has no game." };

    public string Check()
    {
        if (!_steam.Now()) return "Steam was closed.";
        var id = _c.SteamId;
        return id != 0 && id != _steamId ? "Steam switched to another account." : null;
    }

    public void Dispose() { _c.Dispose(); _steam.Dispose(); }
}

/// <summary>The game through the running Steam (<see cref="SteamClientNative"/>).</summary>
public sealed class RealGame : IHelperGame
{
    readonly uint _appId;
    readonly SteamClientNative _c = new();
    string _steamDir;
    ulong _steamId;

    // Asked every 2 s while the game idles: held by handle, not a listing of every process each time (ProcessAlive)
    readonly ProcessAlive _steam = new(Steam.ProcessName);

    public RealGame(uint appId) { _appId = appId; }

    public string Connect()
    {
        _steamDir = Steam.InstallDir();
        if (_steamDir == null) return "Steam isn't installed on this PC.";
        return SteamHelper.ConnectWaiting(() =>
        {
            if (!_steam.Now()) return ("Steam isn't running.", false);
            var why = _c.Connect(_steamDir, _appId);
            var notReady = _c.NotReady;
            if (why == null && (_steamId = _c.SteamId) == 0) (why, notReady) = ("Steam isn't signed in.", true);
            if (why != null) _c.Dispose();
            return (why, notReady);
        }, SteamHelper.SignInWait, Thread.Sleep);
    }

    public HelperReply Hello()
    {
        var bought = _c.PurchasedAt(_appId);
        return new()
        {
            Ok = true, AppId = _c.AppId, SteamId = _steamId.ToString(CultureInfo.InvariantCulture), Language = _c.Language,
            Owned = _c.Owns(_appId), Purchased = bought,
            // a free game's license is dated the day it was added: read the package cache only when that date would ask first
            Free = SteamGames.InRefundWindow(bought, DateTime.UtcNow) && SteamLibrary.FreeGame(_steamDir, _appId),
        };
    }

    /// <summary>Waits for one of Steam's stats callbacks for this game; its result, or null when it didn't come in time.</summary>
    int? WaitFor(int callbackId)
    {
        var until = DateTime.UtcNow + SteamHelper.StatsWait;
        while (DateTime.UtcNow < until)
        {
            foreach (var cb in _c.Callbacks())
                if (cb.Id == callbackId && (uint)(cb.GameId & 0xFFFFFF) == _appId) return cb.Result;
            Thread.Sleep(100);
        }
        return null;
    }

    List<AchievementState> Read(out string why)
    {
        why = null;
        _c.Callbacks();   // drop what was waiting
        if (_c.RequestUserStats(_steamId) == 0) { why = "Steam refused to send this game's stats."; return null; }
        var res = WaitFor(SteamClientNative.UserStatsReceivedId);
        if (res == null) { why = "Steam didn't send this game's stats in time."; return null; }
        if (res != 1) { why = $"Steam couldn't send this game's stats (error {res})."; return null; }
        var file = StatsSchema.FilePath(_steamDir, _appId);
        if (!File.Exists(file)) { why = "This game has no achievements (Steam has no schema for it)."; return null; }
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); } catch (Exception ex) { why = "Couldn't read the game's schema: " + ex.Message; return null; }
        var defs = StatsSchema.Achievements(bytes, _appId, _c.Language, out why);
        if (defs == null) return null;
        var list = new List<AchievementState>(defs.Count);
        foreach (var d in defs)
        {
            if (!_c.GetAchievement(d.Id, out var on, out var t)) continue;   // in the schema but not live (SAM skips these too)
            list.Add(new AchievementState
            {
                Id = d.Id, Name = d.Name, Desc = d.Description, Icon = d.Icon, IconGray = d.IconGray, Hidden = d.Hidden, Protected = d.Protected,
                Achieved = on, Unlocked = on ? t : 0,
            });
        }
        return list;
    }

    public HelperReply Achievements()
    {
        var list = Read(out var why);
        return list == null ? new HelperReply { Error = why } : new HelperReply { Ok = true, Items = list };
    }

    public HelperReply Set(List<AchievementChange> changes)
    {
        var now = Read(out var why);
        if (now == null) return new HelperReply { Error = why };
        var (apply, refused) = SteamHelper.Plan(now, changes);
        var failed = new List<string>(refused);
        var changed = 0;
        foreach (var c in apply)
            if (_c.SetAchievement(c.Id, c.On)) changed++; else failed.Add(c.Id + ": Steam refused the change");
        if (changed > 0)
        {
            if (!_c.StoreStats()) return new HelperReply { Error = "Steam refused to save the changes.", Failed = failed };
            var stored = WaitFor(SteamClientNative.UserStatsStoredId);
            if (stored is int s && s != 1) return new HelperReply { Error = $"Steam couldn't save the changes (error {s}).", Failed = failed };
        }
        var after = Read(out why);
        return after == null ? new HelperReply { Error = why, Failed = failed } : new HelperReply { Ok = true, Items = after, Failed = failed };
    }

    public string Check()
    {
        if (!_steam.Now()) return "Steam was closed.";
        _c.Callbacks();   // nothing waits for them between requests: they don't pile up in the pipe (SAM runs them on a timer too)
        var id = _c.SteamId;
        if (id != 0 && id != _steamId) return "Steam switched to another account.";
        return null;
    }

    public void Dispose() { _c.Dispose(); _steam.Dispose(); }
}

/// <summary>
/// A game without Steam, for the tests: five achievements (one protected) kept in memory. The mode says how it behaves:
/// "ok"; "nosteam" (Connect fails); "end" (Check says Steam closed after 3 s); "slow" (each answer takes 1 s); "new" (bought
/// 2 days ago); "newfree" (a free game added 2 days ago); "notowned" (the account doesn't own it); "noisy" (the hello fails with a long error over several lines);
/// "signing" (Steam is still signing in for the first two tries, then takes the game); "refused" (signed in, but Steam refuses a game
/// the account doesn't own). As game 0 it is the library helper (<see cref="Library"/>), with "other" for a second account.
/// </summary>
public sealed class FakeGame : IHelperGame
{
    /// <summary>The account the fake game says it runs on: account id 1, no real person's.</summary>
    public const string FakeSteamId = "76561197960265729";

    readonly uint _appId;
    readonly string _mode;
    readonly DateTime _start = DateTime.UtcNow;
    readonly List<AchievementState> _items;

    public FakeGame(uint appId, string mode)
    {
        _appId = appId;
        _mode = mode;
        _items = Enumerable.Range(1, 5).Select(i => new AchievementState
        {
            Id = "ACH_" + i, Name = "Achievement " + i, Desc = "Do thing " + i, Icon = $"a{i}.jpg", IconGray = $"g{i}.jpg",
            Hidden = i == 4, Protected = i == 5, Achieved = i == 1, Unlocked = i == 1 ? 1_700_000_000u : 0,
        }).ToList();
    }

    void Slow() { if (_mode == "slow") Thread.Sleep(1000); }

    int _tries;

    public string Connect() => _mode switch
    {
        "nosteam" => "Steam isn't running.",
        "refused" => SteamHelper.ConnectWaiting(() => SteamClientNative.Refused(signedIn: true, owns: false), SteamHelper.SignInWait, Thread.Sleep),
        "signing" => SteamHelper.ConnectWaiting(() => ++_tries <= 2 ? SteamClientNative.Refused(signedIn: false, owns: null) : (null, false), SteamHelper.SignInWait, Thread.Sleep),
        _ => null,
    };

    public HelperReply Hello()
    {
        Slow();
        if (_mode == "noisy") return new() { Ok = false, Error = "Steam said no.\r\nOK   a line that isn't the app's\n\u2028" + new string('x', 20_000) };
        var bought = _mode is "new" or "newfree" ? (uint)DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeSeconds() : 1_600_000_000u;
        return new() { Ok = true, AppId = _appId, SteamId = _mode == "other" ? OtherSteamId : FakeSteamId, Language = "english", Owned = _mode != "notowned", Purchased = bought,
            Free = _mode == "newfree" };
    }

    /// <summary>The second account of the library's "other" mode: account id 2, no real person's.</summary>
    public const string OtherSteamId = "76561197960265730";

    /// <summary>
    /// The library helper (game 0): "ok" is account 1 with Half-Life (owned), Garry's Mod (owned, never installed) and Team Fortress 2
    /// (package 0); "other" is account 2 with Half-Life 2 only.
    /// </summary>
    public HelperReply Library()
    {
        if (_appId != 0) return new() { Error = "This Steam helper runs a game, not the library." };
        Slow();
        var games = _mode == "other"
            ? new List<LibraryApp> { new() { AppId = 220, Name = "Half-Life 2", Kind = "game" } }
            : new List<LibraryApp>
            {
                new() { AppId = 70, Name = "Half-Life", Kind = "game" }, new() { AppId = 4000, Name = "Garry's Mod", Kind = "game" },
                new() { AppId = 440, Name = "Team Fortress 2", Kind = "game", ForEveryone = true },
            };
        return new() { Ok = true, SteamId = _mode == "other" ? OtherSteamId : FakeSteamId, Games = games };
    }

    public HelperReply Achievements() { Slow(); return new() { Ok = true, Items = _items.Select(Copy).ToList() }; }

    public HelperReply Set(List<AchievementChange> changes)
    {
        Slow();
        var (apply, refused) = SteamHelper.Plan(_items, changes);
        foreach (var c in apply)
        {
            var a = _items.First(x => x.Id == c.Id);
            a.Achieved = c.On;
            a.Unlocked = c.On ? 1_700_000_100u : 0;
        }
        return new() { Ok = true, Items = _items.Select(Copy).ToList(), Failed = refused };
    }

    static AchievementState Copy(AchievementState a) => new()
    {
        Id = a.Id, Name = a.Name, Desc = a.Desc, Icon = a.Icon, IconGray = a.IconGray, Hidden = a.Hidden, Protected = a.Protected, Achieved = a.Achieved, Unlocked = a.Unlocked,
    };

    public string Check() => _mode == "end" && DateTime.UtcNow - _start > TimeSpan.FromSeconds(3) ? "Steam was closed." : null;

    public void Dispose() { }
}
