using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Idle: Steam counts hours in the games you pick while you do something else, through the games engine (MainWindow.SteamGames.cs,
// Core/Steam/Local/SteamGames.cs). Three zones, each game in one of them: Running now (with its time and Stop; CS2 open is there as
// "Counted by CS2 itself"), Needs your OK (a game still in Steam's refund window waits for Idle anyway) and Library (the games of
// the account signed in to Steam, installed or not, ticked to start). Nothing starts by itself and nothing is tried again by itself. Shown only with Idle and
// Achievements on (Settings > Pages, AppPart.SteamGames).
public partial class MainWindow
{
    /// <summary>The games of the account signed in to Steam (null = not read yet for it).</summary>
    List<OwnedGame> _idleGames;
    /// <summary>The games ticked in Library, to start.</summary>
    readonly HashSet<uint> _idlePicked = new();
    /// <summary>The games waiting for your OK (still in the refund window): app -> when it was bought (Unix seconds, 0 = not known).</summary>
    readonly Dictionary<uint, uint> _idleAsk = new();
    /// <summary>The games that didn't start, with why (in English).</summary>
    readonly Dictionary<uint, string> _idleFailed = new();
    bool _idleStarting, _idleRunFolded, _idleCs2Shown, _idleRunAll, _idleDrawQueued;
    string _idleSort = "last";
    List<IdleRunRow> _idleRunRows = new();
    /// <summary>Running now's clocks: only while the page is open and a game runs.</summary>
    DispatcherTimer _idleClock;
    /// <summary>The demo's Steam (src/Privado); null = the real one. Set to null here: without src/Privado (the public build) nothing
    /// else sets it, and the build would warn.</summary>
    IdleNow _idleDemo = null;

    /// <summary>What the page draws from: Steam open, CS2 open, the Steam name, the engine's games.</summary>
    public sealed record IdleNow(bool SteamOpen, bool Cs2Open, string Account, IReadOnlyList<GameSession> Sessions);

    IdleNow ReadIdleNow()
    {
        if (_idleDemo != null) return _idleDemo;
        // Steam open, CS2 open and the account in use each look at the processes: one look for the three (each letter typed in the
        // search, each tick and each filter draws the page)
        using (SessionProcesses.Reuse()) return new IdleNow(Steam.IsRunning, Steam.Cs2Running, AchAccountNow(), _games?.Sessions ?? Array.Empty<GameSession>());
    }

    // ------------------------------------------------------------ Texts and rules (static, so the tests read them without a window)

    /// <summary>"4 running", "5.2 h this session", "Steam: atlas", "4 of 32 at once"; with Steam closed only that.</summary>
    public static List<string> IdleSummaryParts(bool steamOpen, int running, TimeSpan session, string account, int atOnce)
    {
        if (!steamOpen) return new() { Loc.T("Steam isn't running") };
        var parts = new List<string> { Loc.F("{0} running", running) };
        if (running > 0) parts.Add(Loc.F("{0} this session", IdleHoursText((int)session.TotalMinutes)));
        if (!string.IsNullOrWhiteSpace(account)) parts.Add(Loc.F("Steam: {0}", account));
        if (running > 0) parts.Add(Loc.F("{0} of {1} at once", Math.Max(running, atOnce), SteamGames.MaxGames));
        return parts;
    }

    public static string IdleStartButton(int n) => n == 1 ? Loc.T("Start 1 game") : Loc.F("Start {0} games", n);

    /// <summary>How long a game has idled: "1:24" (hours:minutes).</summary>
    public static string IdleClock(TimeSpan t) => t < TimeSpan.Zero ? "0:00" : ((int)t.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + t.Minutes.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>Steam's hours of a game: "45 min", "412.6 h", "1,284 h" (no tenths from a thousand on), in the app's language ("412,6 ч").</summary>
    public static string IdleHoursText(int minutes)
    {
        var h = minutes / 60.0;
        return h >= 1000 ? Loc.F("{0} h", h.ToString("#,0", Loc.Culture))
            : minutes >= 60 ? Loc.F("{0} h", h.ToString("0.0", Loc.Culture))
            : Loc.F("{0} min", Math.Max(0, minutes));
    }

    /// <summary>Running now's right column: "412.6 h in all"; empty when Steam doesn't say.</summary>
    public static string IdleTotal(int? minutes) => minutes is int m ? Loc.F("{0} in all", IdleHoursText(m)) : "";

    /// <summary>
    /// <see cref="IdleTotal"/> in three pieces, so only the number is in mono: "" "412.6" " h in all" (in Russian "всего " "412,6" " ч").
    /// The words go where the language puts them. All three empty when Steam doesn't say.
    /// </summary>
    public static (string Lead, string Number, string Tail) IdleTotalParts(int? minutes)
    {
        if (minutes is not int m) return ("", "", "");
        var h = m / 60.0;
        var (number, unit) = h >= 1000 ? (h.ToString("#,0", Loc.Culture), "{0} h")
            : m >= 60 ? (h.ToString("0.0", Loc.Culture), "{0} h")
            : (Math.Max(0, m).ToString(CultureInfo.InvariantCulture), "{0} min");
        const string mark = "\u0001";
        var whole = string.Format(CultureInfo.InvariantCulture, Loc.T("{0} in all"), string.Format(CultureInfo.InvariantCulture, Loc.T(unit), mark));
        var at = whole.IndexOf(mark, StringComparison.Ordinal);
        return at < 0 ? ("", number, " " + whole) : (whole[..at], number, whole[(at + 1)..]);
    }

    /// <summary>Library's Hours column: "22.9"; "—" when Steam doesn't say.</summary>
    public static string IdleHoursCell(int? minutes) => minutes is int m ? (m / 60.0).ToString("0.0", Loc.Culture) : "—";

    /// <summary>Running now's rows shown before "Show all N": fewer when the page is short (150 % and 200 % scale), so Library stays in sight.</summary>
    public static int IdleRunCap(double pageHeight) => pageHeight > 0 && pageHeight < 700 ? 2 : 5;

    /// <summary>A new page height that crosses 700 px changes the rows shown: Running now is cut again (a resize, a maximise, a scale change).</summary>
    public static bool IdleRunRefit(int shownCap, double pageHeight) => IdleRunCap(pageHeight) != shownCap;

    /// <summary>Library's Last played: Today, Yesterday, 4 days ago, Last week, 3 weeks ago, then the month ("Oct 2026"); Never.</summary>
    public static string IdleLastPlayed(long unix, DateTime nowUtc)
    {
        if (unix <= 0) return Loc.T("Never");
        var t = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
        var days = (int)Math.Floor((nowUtc - t).TotalDays);
        return days < 1 ? Loc.T("Today")
            : days < 2 ? Loc.T("Yesterday")
            : days < 7 ? Loc.F("{0} days ago", days)
            : days < 14 ? Loc.T("Last week")
            : days < 35 ? Loc.F("{0} weeks ago", days / 7)
            : t.ToLocalTime().ToString("MMM yyyy", Loc.Culture);
    }

    /// <summary>The game's two letters in its box: the first of the first two words ("Left 4 Dead 2" L4, "Counter-Strike 2" CS),
    /// or the first two of a one-word name ("Hades" HA).</summary>
    public static string IdleInitials(string name)
    {
        var words = (name ?? "").Split(new[] { ' ', '-', ':' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray())).Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return "?";
        var s = words.Count >= 2 ? words[0][..1] + words[1][..1] : words[0][..Math.Min(2, words[0].Length)];
        return s.ToUpper(CultureInfo.InvariantCulture);
    }

    /// <summary>Needs your OK's line starts with when the game was bought: "Bought 2 days ago:".</summary>
    public static string IdleBought(uint purchasedUnix, DateTime nowUtc)
    {
        if (purchasedUnix == 0) return Loc.T("Bought less than 14 days ago:");
        var days = (int)Math.Floor((nowUtc - DateTimeOffset.FromUnixTimeSeconds(purchasedUnix).UtcDateTime).TotalDays);
        return days < 1 ? Loc.T("Bought today:") : days < 2 ? Loc.T("Bought yesterday:") : Loc.F("Bought {0} days ago:", days);
    }

    /// <summary>A start that failed because the helper itself couldn't start (not a game's own problem): the page's error block.</summary>
    public static bool IdleHelperError(string why) => why != null && (why.Contains("Steam helper", StringComparison.Ordinal) || why.Contains("Explorer", StringComparison.Ordinal));

    /// <summary>The error block: the title, what it means (and that nothing idles when nothing does), and whether it is UAC.</summary>
    public static (string Title, string Text, bool Uac) IdleError(string why, int running)
    {
        why = SteamGames.OneLine(why) ?? "Couldn't start the Steam helper.";
        var uac = why.Contains("UAC is off", StringComparison.Ordinal);
        var text = uac ? Loc.T("Explorer runs as admin (UAC is off?), so the helper can't start without admin.")
            : why.StartsWith("Couldn't start the Steam helper", StringComparison.Ordinal) ? Loc.T("Windows didn't let it start.")
            : Loc.T(why);
        if (running == 0) text += " " + Loc.T("No game is idling.");
        return (Loc.T("Couldn't start the Steam helper"), text, uac);
    }

    /// <summary>Why a game that idled stopped, for its row in Library; null when you stopped it or it waits for your OK.</summary>
    public static string IdleStopNote(bool idle, GameRunState state, string why) =>
        idle && state is GameRunState.Stopped or GameRunState.Failed && why != null && why != "Stopped."
        && !why.StartsWith("Bought less than 14 days ago", StringComparison.Ordinal) ? why : null;

    /// <summary>A Library row's last column: a start that failed (just now, or the game's last one, which never ran) says it didn't
    /// start, even with the tick taken off; a game that ran and stopped by itself says stopped.</summary>
    public static IdleStatus IdleRowStatus(bool failedNow, GameRunState? lastNoted) =>
        failedNow || lastNoted == GameRunState.Failed ? IdleStatus.Failed : lastNoted == GameRunState.Stopped ? IdleStatus.Stopped : IdleStatus.None;

    /// <summary>Why a tick can't start (Steam's limit with the ones running and ticked, CS2 open); null when it can.</summary>
    public static string IdleTickProblem(uint app, bool cs2Open, int live, int picked) => SteamGames.StartProblem(app, cs2Open, live + picked, false);

    public static bool IdleNeverPlayed(OwnedGame g) => (g.Minutes ?? 0) == 0 && g.LastPlayed <= 0;

    /// <summary>Library's line with no games: being read, why it couldn't be (in English, translated here), or none found.</summary>
    public static string IdleNoGamesText(bool hasList, bool reading, string why) =>
        !hasList && reading ? Loc.T("Reading this Steam account's games…")
        : why != null ? Loc.T(why)
        : Loc.T("No games of this Steam account were found.");

    /// <summary>The ticks kept when the library changes: only games of the new list (a tick of the old account's game never starts).</summary>
    public static void IdleKeepOwned(ISet<uint> picked, IEnumerable<OwnedGame> games)
    {
        if (games == null) return;
        var own = games.Select(g => g.AppId).ToHashSet();
        foreach (var id in picked.Where(id => !own.Contains(id)).ToList()) picked.Remove(id);
    }

    /// <summary>Library's filter (all, installed, never played) and the search (its name).</summary>
    public static bool IdleMatches(OwnedGame g, string filter, string q) =>
        (filter switch { "installed" => g.Installed, "never" => IdleNeverPlayed(g), _ => true })
        && (string.IsNullOrWhiteSpace(q) || OwnedGames.Shown(g).Contains(q.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The games Library shows: not the tools, not the ones in Running now or Needs your OK, not CS2 while it is open.</summary>
    public static List<OwnedGame> IdleLibrary(IEnumerable<OwnedGame> games, ISet<uint> elsewhere, bool cs2Open) =>
        (games ?? []).Where(g => g.AppId != 0 && !OwnedGames.IsTool(g) && !elsewhere.Contains(g.AppId) && !(cs2Open && g.AppId == SteamGames.Cs2AppId)).ToList();

    /// <summary>Library's order: last played (newest first), most hours, or by name.</summary>
    public static List<OwnedGame> IdleSorted(IEnumerable<OwnedGame> games, string sort)
    {
        var name = new Func<OwnedGame, string>(OwnedGames.Shown);
        return (sort switch
        {
            "hours" => games.OrderByDescending(g => g.Minutes ?? -1).ThenBy(name, StringComparer.CurrentCultureIgnoreCase),
            "name" => games.OrderBy(name, StringComparer.CurrentCultureIgnoreCase),
            _ => games.OrderByDescending(g => g.LastPlayed).ThenBy(name, StringComparer.CurrentCultureIgnoreCase),
        }).ToList();
    }

    public static string IdleSortText(string sort) => sort switch { "hours" => Loc.T("Most hours"), "name" => Loc.T("Name"), _ => Loc.T("Last played") };

    // ------------------------------------------------------------ The page

    /// <summary>The page opens (or Refresh): the library of the account signed in to Steam, read again when it's due (MainWindow.SteamGames.cs).</summary>
    void ShowIdlePage(bool force = false)
    {
        if (!_demo)
        {
            _idleGames = LibraryNow();
            RefreshLibrary(force);
        }
        // the filter's words are of games (masculine in es and pt-BR, where the same English word elsewhere is of accounts)
        IdleFAllText.Text = Loc.In("All::games");
        IdleFInstalledText.Text = Loc.In("Installed::games");
        System.Windows.Automation.AutomationProperties.SetName(IdleFAll, IdleFAllText.Text);
        System.Windows.Automation.AutomationProperties.SetName(IdleFInstalled, IdleFInstalledText.Text);
        ShowIdle();
    }

    static bool IdleLive(GameSession s) => s.State is GameRunState.Running or GameRunState.Starting;

    OwnedGame IdleGame(uint app) => _idleGames?.FirstOrDefault(g => g.AppId == app);

    string IdleName(uint app) => IdleGame(app) is OwnedGame g ? OwnedGames.Shown(g)
        : app == SteamGames.Cs2AppId ? "Counter-Strike 2" : "App " + app.ToString(CultureInfo.InvariantCulture);

    string IdleFilter => IdleFInstalled.IsChecked == true ? "installed" : IdleFNever.IsChecked == true ? "never" : "all";

    /// <summary>The page from what it knows. <paramref name="library"/> false keeps Library's rows as they are (a tick: the keyboard stays on it).</summary>
    void ShowIdle(bool library = true)
    {
        if (PageIdle == null) return;
        var now = ReadIdleNow();
        var steam = now.SteamOpen;
        var live = now.Sessions.Where(s => s.Idle && IdleLive(s)).ToList();
        // A game idling now (started again by an automation, or the start that failed went through later) isn't "didn't start" nor
        // waiting for your OK any more: both stayed until the app closed
        foreach (var s in live) { _idleFailed.Remove(s.AppId); _idleAsk.Remove(s.AppId); }
        var nowUtc = DateTime.UtcNow;
        _idleCs2Shown = now.Cs2Open;

        // The title's line, Start N games, the first-time line
        ShowIdleSummary(now, live, nowUtc);
        var toStart = IdleToStart().Count;
        IdleStartBtn.Visibility = steam && toStart > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleStartBtn.Content = IdleStartButton(toStart);
        IdleStartBtn.IsEnabled = !_idleStarting;
        IdleNotice.Visibility = steam && _s?.SteamGamesNoticeSeen != true ? Visibility.Visible : Visibility.Collapsed;

        // The error: the helper couldn't start
        var helper = _idleFailed.Values.FirstOrDefault(IdleHelperError);
        IdleErrorBox.Visibility = steam && helper != null ? Visibility.Visible : Visibility.Collapsed;
        if (helper != null)
        {
            var (title, text, uac) = IdleError(helper, live.Count);
            IdleErrorTitle.Text = title;
            IdleErrorText.Text = text;
            IdleUacBtn.Visibility = uac ? Visibility.Visible : Visibility.Collapsed;
            IdleTryAgainBtn.IsEnabled = !_idleStarting;
        }

        // Running now: the games idling (or starting), then CS2 while it is open
        _idleRunRows = live.Select(s => new IdleRunRow
        {
            AppId = s.AppId, Name = IdleName(s.AppId), Initials = IdleInitials(IdleName(s.AppId)), Starting = s.State == GameRunState.Starting,
            StartedUtc = s.StartedUtc, Minutes = IdleGame(s.AppId)?.Minutes, Clock = IdleClock(s.Elapsed(nowUtc)),
        }).ToList();
        if (now.Cs2Open && live.All(s => s.AppId != SteamGames.Cs2AppId))
            _idleRunRows.Add(new IdleRunRow { AppId = SteamGames.Cs2AppId, Name = IdleName(SteamGames.Cs2AppId), Initials = "CS", Cs2 = true, Minutes = IdleGame(SteamGames.Cs2AppId)?.Minutes });
        IdleRunZone.Visibility = steam && _idleRunRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleRunCount.Text = live.Count.ToString(CultureInfo.InvariantCulture);
        IdleStopAllBtn.Visibility = live.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleRunFit();
        IdleFoldBtn.ToolTip = _idleRunFolded ? Loc.T("Show the games running") : Loc.T("Hide the games running");
        System.Windows.Automation.AutomationProperties.SetName(IdleFoldBtn, (string)IdleFoldBtn.ToolTip);
        IdleFoldGlyph.Text = _idleRunFolded ? "" : "";

        // Needs your OK: a start that waits for you
        IdleAskZone.Visibility = steam && _idleAsk.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleAskCount.Text = _idleAsk.Count.ToString(CultureInfo.InvariantCulture);
        IdleAskList.ItemsSource = _idleAsk.Select(a => new IdleAskRow
        {
            AppId = a.Key, Name = IdleName(a.Key), Initials = IdleInitials(IdleName(a.Key)), Bought = IdleBought(a.Value, nowUtc),
            Rest = Loc.T("idling can use up Steam's 2 hours for a refund."),
        }).ToList();

        // Library: every other game, ticked to start
        IdleLibZone.Visibility = steam ? Visibility.Visible : Visibility.Collapsed;
        IdleEmpty.Visibility = steam ? Visibility.Collapsed : Visibility.Visible;
        if (library) ShowIdleLibrary(now, live);
        IdleClockFit();
        // a row that went (Stop, Idle anyway, Don't idle, a game that started) or Start N games hidden: the keyboard goes on in the bar
        FocusIfLost(PageIdle, IdleSortBtn, IdleMoreBtn, IdleRefreshEmptyBtn);
    }

    /// <summary>The rows Running now shows (the cap of <see cref="IdleRunCap"/>), last worked out for this page height.</summary>
    int _idleRunCap = 5;

    /// <summary>A few rows, then Show all N: at 150 % and 200 % scale Library stays in sight.</summary>
    void IdleRunFit()
    {
        var cap = _idleRunCap = IdleRunCap(PageIdle.ActualHeight);
        IdleRunList.ItemsSource = _idleRunAll || _idleRunRows.Count <= cap ? _idleRunRows : _idleRunRows.Take(cap).ToList();
        IdleRunList.Visibility = _idleRunFolded ? Visibility.Collapsed : Visibility.Visible;
        IdleRunMoreBtn.Visibility = !_idleRunFolded && _idleRunRows.Count > cap ? Visibility.Visible : Visibility.Collapsed;
        IdleRunMoreBtn.Content = _idleRunAll ? Loc.T("Show less") : Loc.F("Show all {0}", _idleRunRows.Count);
    }

    /// <summary>The window got taller or shorter across 700 px (or the scale changed): Running now is cut again, not only when it fills.</summary>
    void PageIdle_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged && PageIdle.IsVisible && IdleRunRefit(_idleRunCap, e.NewSize.Height)) IdleRunFit();
    }

    void IdleRunMore_Click(object sender, RoutedEventArgs e)
    {
        _idleRunAll = !_idleRunAll;
        ShowIdle(library: false);
    }

    void ShowIdleSummary(IdleNow now, List<GameSession> live, DateTime nowUtc)
    {
        var session = now.Sessions.Where(s => s.Idle).Aggregate(TimeSpan.Zero, (t, s) => t + s.Elapsed(nowUtc));
        var parts = IdleSummaryParts(now.SteamOpen, live.Count, session, now.Account, now.Sessions.Count(IdleLive));
        IdleSummary.Inlines.Clear();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) IdleSummary.Inlines.Add(new Run("  ·  ") { Foreground = Ui.Faint });
            IdleSummary.Inlines.Add(new Run(parts[i]));
        }
    }

    /// <summary>The ticked games Start N games starts: not the ones that didn't start (Try again does those).</summary>
    List<uint> IdleToStart() => _idlePicked.Where(a => !_idleFailed.ContainsKey(a)).ToList();

    void ShowIdleLibrary(IdleNow now, List<GameSession> live)
    {
        var elsewhere = live.Select(s => s.AppId).Concat(_idleAsk.Keys).ToHashSet();
        // in Library's order already: a filter keeps the order, so the search and the filters don't sort again
        var lib = IdleLibrary(IdleSortedCached(), elsewhere, now.Cs2Open);
        IdleLibCount.Text = lib.Count.ToString(CultureInfo.InvariantCulture);
        IdleCountAll.Text = lib.Count.ToString(CultureInfo.InvariantCulture);
        IdleCountInstalled.Text = lib.Count(g => g.Installed).ToString(CultureInfo.InvariantCulture);
        IdleCountNever.Text = lib.Count(IdleNeverPlayed).ToString(CultureInfo.InvariantCulture);
        IdleSortName.Text = IdleSortText(_idleSort);
        System.Windows.Automation.AutomationProperties.SetName(IdleSortBtn, Loc.F("Order: {0}", IdleSortName.Text));
        var stops = now.Sessions.Select(s => (s.AppId, s.State, Why: IdleStopNote(s.Idle, s.State, s.Why))).Where(x => x.Why != null).GroupBy(x => x.AppId).ToDictionary(x => x.Key, x => x.Last());
        var nowUtc = DateTime.UtcNow;
        var lang = Loc.Lang;
        if (_idleRowMemo.Count > 2 * lib.Count + 1000) _idleRowMemo.Clear();
        var shown = lib.Where(g => IdleMatches(g, IdleFilter, IdleSearch.Text)).Select(g =>
        {
            var failed = _idleFailed.TryGetValue(g.AppId, out var why);
            GameRunState? noted = null;
            if (!failed && stops.TryGetValue(g.AppId, out var stop)) (noted, why) = (stop.State, stop.Why);
            var picked = _idlePicked.Contains(g.AppId);
            var status = IdleRowStatus(failed, noted);
            var whyText = why == null ? null : Loc.T(SteamGames.OneLine(why));
            // the row made last time for the same game, when nothing it shows changed (its texts cost the most with many games)
            if (_idleRowMemo.TryGetValue(g.AppId, out var had) && IdleRowStill(had, g, lang, nowUtc) && had.Row.Picked == picked && had.Row.Status == status && had.Row.Why == whyText)
                return had.Row;
            var row = new IdleGameRow
            {
                AppId = g.AppId, Name = OwnedGames.Shown(g), Game = g, NowUtc = nowUtc, Picked = picked,   // Initials, Hours and Last when shown
                Status = status,
                Why = whyText,
                Ticked = IdleTicked,
            };
            _idleRowMemo[g.AppId] = new IdleRowMade(g.Name, g.Minutes, g.LastPlayed, lang, row);
            return row;
        }).ToList();
        // the engine said a game started or stopped while the keyboard was on a tick: back on the same game's tick after
        // A visit (or a tick of the engine) that changes nothing keeps the rows on the screen: they were all made again each time
        if (!IdleSameRows(_idleLib, shown))
        {
            var keep = Keyboard.FocusedElement is FrameworkElement { DataContext: IdleGameRow had } fe && IdleList.IsAncestorOf(fe) ? had.AppId : (uint?)null;
            _idleLib = shown;
            IdleRowsFit(reset: true);
            if (keep is uint k && shown.FindIndex(x => x.AppId == k) is var i && i >= _idleFirst && i < _idleLast) FocusRowTick(IdleList, i - _idleFirst);
        }
        IdleNoMatch.Visibility = lib.Count > 0 && shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleNoGames.Visibility = lib.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (lib.Count == 0) IdleNoGames.Text = IdleNoGamesText(_idleGames != null, _libraryRead != null, _libraryWhy);
    }

    /// <summary>A Library row as it was made: from what name, minutes and last played, in which language.</summary>
    public sealed record IdleRowMade(string Name, int? Minutes, long LastPlayed, string Lang, IdleGameRow Row);

    readonly Dictionary<uint, IdleRowMade> _idleRowMemo = new();
    (List<OwnedGame> Games, string Sort, string Lang, List<OwnedGame> Sorted) _idleSortMemo;

    /// <summary>
    /// The row made before still says the same: the same name, hours and language, and a last played that reads the same now (never
    /// played, or over 40 days ago: a month that doesn't move; the days and weeks of a recent one are said again each time).
    /// </summary>
    public static bool IdleRowStill(IdleRowMade had, OwnedGame g, string lang, DateTime nowUtc) =>
        had != null && g != null && had.Row != null && had.Name == g.Name && had.Minutes == g.Minutes && had.LastPlayed == g.LastPlayed && had.Lang == lang
        && (g.LastPlayed <= 0 || nowUtc - DateTimeOffset.FromUnixTimeSeconds(g.LastPlayed).UtcDateTime > TimeSpan.FromDays(40));

    /// <summary>Every game in Library's order, sorted once for the same list, order and language (a search or a filter only filters it).</summary>
    List<OwnedGame> IdleSortedCached()
    {
        var games = _idleGames ?? new List<OwnedGame>();
        if (!ReferenceEquals(_idleSortMemo.Games, games) || _idleSortMemo.Sort != _idleSort || _idleSortMemo.Lang != Loc.Lang)
            _idleSortMemo = (games, _idleSort, Loc.Lang, IdleSorted(games, _idleSort));
        return _idleSortMemo.Sorted;
    }

    /// <summary>The library would show the same rows: the same games in the same order, with the same texts, tick and state.</summary>
    public static bool IdleSameRows(IReadOnlyList<IdleGameRow> had, IReadOnlyList<IdleGameRow> now)
    {
        if (had == null || now == null || had.Count != now.Count) return false;
        for (var i = 0; i < had.Count; i++)
        {
            var (a, b) = (had[i], now[i]);
            if (ReferenceEquals(a, b)) continue;
            if (a.AppId != b.AppId || a.Name != b.Name || a.Initials != b.Initials || a.Hours != b.Hours || a.Last != b.Last
                || a.Picked != b.Picked || a.Status != b.Status || a.Why != b.Why) return false;
        }
        return true;
    }

    // ------------------------------------------------------------ Library: only the rows in sight are made

    // Library scrolls with the page, under Running now and Needs your OK, so a virtualizing panel can't tell which rows are in
    // sight (inside the page's scroll it gets all the room it asks for, and makes every row). The page keeps every row in _idleLib;
    // the list holds the ones around the view, and the rows above and below it are empty room of the same height (the list's
    // padding). It looks and scrolls the same, and 1,000 games make about 40 rows instead of 1,000.

    /// <summary>A Library row's height (the row template's Height).</summary>
    public const double IdleRowHeight = 40;
    /// <summary>Rows are added and taken away in blocks this big, half a block past each edge of the view, so a scroll changes them now and then.</summary>
    public const int IdleRowBlock = 16;
    /// <summary>Every row Library shows now (search, filter and order applied); the list holds rows [_idleFirst, _idleLast) of it.</summary>
    List<IdleGameRow> _idleLib = new();
    readonly System.Collections.ObjectModel.ObservableCollection<IdleGameRow> _idleLibShown = new();
    int _idleFirst, _idleLast;
    bool _idleRowsHooked;

    /// <summary>
    /// The rows to make for a view from <paramref name="top"/> to <paramref name="bottom"/> (in the list's own pixels, row 0 at 0): the
    /// ones it touches and half a block more each way, rounded out to whole blocks. Never past <paramref name="count"/>.
    /// </summary>
    public static (int First, int Last) IdleRowWindow(double top, double bottom, int count, double rowHeight = IdleRowHeight, int block = IdleRowBlock)
    {
        if (count <= 0 || rowHeight <= 0 || block <= 0) return (0, 0);
        if (double.IsNaN(top) || double.IsNaN(bottom) || bottom < top) (top, bottom) = (0, 0);
        var from = (int)Math.Max(0, Math.Min(count, Math.Floor(top / rowHeight) - block / 2));
        var to = (int)Math.Max(0, Math.Min(count, Math.Ceiling(bottom / rowHeight) + block / 2));
        var first = Math.Min(from / block * block, count);
        var last = Math.Min((to + block - 1) / block * block, count);
        return (first, Math.Max(first, last));
    }

    /// <summary>
    /// The list holds the rows around the view now. <paramref name="reset"/>: _idleLib is new, so every row is put in again. Before
    /// the page has a size (the first visit), a screen's height of rows from the top.
    /// </summary>
    void IdleRowsFit(bool reset = false)
    {
        if (!_idleRowsHooked)
        {
            _idleRowsHooked = true;
            IdleList.ItemsSource = _idleLibShown;
            // the page's own scroll only: the search box and the menus scroll inside themselves too, and their event comes up here
            IdleScroll.ScrollChanged += (_, e) => { if (e.OriginalSource == IdleScroll) IdleRowsFit(); };
        }
        double top = 0, bottom = SystemParameters.VirtualScreenHeight;
        if (IdleList.IsVisible && IdleScroll.ViewportHeight > 0)
        {
            try
            {
                var view = IdleScroll.TransformToDescendant(IdleList).TransformBounds(new Rect(0, 0, IdleScroll.ViewportWidth, IdleScroll.ViewportHeight));
                (top, bottom) = (view.Top, view.Bottom);
            }
            catch (InvalidOperationException) { }   // not laid out together yet
        }
        var n = _idleLib.Count;
        var (first, last) = IdleRowWindow(top, bottom, n);
        if (!reset && first == _idleFirst && last == _idleLast) return;
        if (reset || last <= _idleFirst || first >= _idleLast || _idleLibShown.Count != _idleLast - _idleFirst)
        {
            _idleLibShown.Clear();
            for (var i = first; i < last; i++) _idleLibShown.Add(_idleLib[i]);
        }
        else
        {
            // the rows that stay keep what was made for them; only the ones coming into the block are made
            for (; _idleFirst < first; _idleFirst++) _idleLibShown.RemoveAt(0);
            for (; _idleFirst > first; ) _idleLibShown.Insert(0, _idleLib[--_idleFirst]);
            for (; _idleLast > last; _idleLast--) _idleLibShown.RemoveAt(_idleLibShown.Count - 1);
            for (; _idleLast < last; _idleLast++) _idleLibShown.Add(_idleLib[_idleLast]);
        }
        (_idleFirst, _idleLast) = (first, last);
        IdleList.Padding = new Thickness(0, first * IdleRowHeight, 0, (n - last) * IdleRowHeight);
    }

    readonly SearchPause _idleSearchPause = new();

    void IdleSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (IdleList != null && PageIdle.IsVisible) _idleSearchPause.Run(_idleGames?.Count ?? 0, () => { if (PageIdle.IsVisible) ShowIdle(); });
    }

    void IdleFilter_Changed(object sender, RoutedEventArgs e) { if (IdleList != null && PageIdle.IsVisible) ShowIdle(); }

    /// <summary>The engine said a game started, stopped or failed (MainWindow.SteamGames.cs, on the UI thread).</summary>
    void IdleGamesChanged() { if (PageIdle?.IsVisible == true) ShowIdle(); }

    // ------------------------------------------------------------ Running now's clocks

    void PageIdle_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => IdleClockFit();

    /// <summary>The clock runs only while the page is open and something idles; otherwise it stops.</summary>
    void IdleClockFit()
    {
        var want = PageIdle.IsVisible && _idleRunRows.Any(r => !r.Cs2 && !r.Starting);
        if (want && _idleClock == null)
        {
            _idleClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _idleClock.Tick += IdleClock_Tick;
        }
        if (_idleClock == null) return;
        if (want && !_idleClock.IsEnabled) _idleClock.Start();
        else if (!want && _idleClock.IsEnabled) _idleClock.Stop();
    }

    void IdleClock_Tick(object sender, EventArgs e)
    {
        if (!PageIdle.IsVisible) { IdleClockFit(); return; }
        var now = ReadIdleNow();
        if (now.Cs2Open != _idleCs2Shown || !now.SteamOpen) { ShowIdle(); return; }   // CS2 or Steam changed: the zones change
        var nowUtc = DateTime.UtcNow;
        foreach (var r in _idleRunRows.Where(r => !r.Cs2)) r.Clock = IdleClock(nowUtc - r.StartedUtc);
        ShowIdleSummary(now, now.Sessions.Where(s => s.Idle && IdleLive(s)).ToList(), nowUtc);
    }

    // ------------------------------------------------------------ Starting and stopping

    /// <summary>
    /// A Library tick changed (a click, the keyboard, or a screen reader's Toggle, which never raises Click). Steam's limit and CS2 open
    /// untick it again with why. The page draws Start N games once, without filling Library again (the keyboard stays on the tick).
    /// </summary>
    void IdleTicked(IdleGameRow r)
    {
        if (r.Picked == _idlePicked.Contains(r.AppId)) return;   // already so (the tick put back after a refusal)
        _idleFailed.Remove(r.AppId);
        if (r.Status == IdleStatus.Failed) { r.Status = IdleStatus.None; r.Why = null; }
        if (r.Picked)
        {
            var now = ReadIdleNow();
            var live = now.Sessions.Count(IdleLive);
            if (IdleTickProblem(r.AppId, now.Cs2Open, live, IdleToStart().Count(a => a != r.AppId)) is string no)
            {
                Dispatcher.BeginInvoke(() => r.Picked = false);   // after the binding has finished writing the tick
                Toast(Loc.T(no), false);
                return;
            }
            _idlePicked.Add(r.AppId);
        }
        else _idlePicked.Remove(r.AppId);
        if (_idleDrawQueued) return;
        _idleDrawQueued = true;
        Dispatcher.BeginInvoke(() => { _idleDrawQueued = false; ShowIdle(library: false); }, DispatcherPriority.Background);
    }

    async void IdleStart_Click(object sender, RoutedEventArgs e) => await IdleStart(IdleToStart(), refundOk: false);

    async void IdleTryAgain_Click(object sender, RoutedEventArgs e)
    {
        var again = _idleFailed.Keys.Where(_idlePicked.Contains).ToList();
        foreach (var a in again) _idleFailed.Remove(a);
        await IdleStart(again, refundOk: false);
    }

    /// <summary>Starts the games, all at once; each one's answer goes to its zone (running, waiting for your OK, or didn't start).</summary>
    async Task IdleStart(List<uint> apps, bool refundOk)
    {
        if (apps.Count == 0 || _idleStarting || ProjectSays(ProjectSwitch.Idle)) { ShowIdle(); return; }
        if (Games is not SteamGames g) { if (!_demo) Toast(Loc.T("Idle and Achievements are off in Settings > Modules."), false); ShowIdle(); return; }
        _idleStarting = true;
        ShowIdle();
        var cs2 = Steam.Cs2Running;
        try
        {
            var results = await Task.WhenAll(apps.Select(async a => (App: a, R: await g.StartIdle(a, cs2, refundOk))));
            foreach (var (a, (res, why)) in results)
            {
                if (res is StartResult.Started or StartResult.AlreadyRunning) { _idlePicked.Remove(a); _idleFailed.Remove(a); _idleAsk.Remove(a); }
                else if (res == StartResult.NeedsRefundOk) { _idlePicked.Remove(a); _idleAsk[a] = g.Get(a)?.Purchased ?? 0; }
                else
                {
                    _idleFailed[a] = why ?? "Steam couldn't take the game.";
                    _idleAsk.Remove(a);
                    Log.Warn($"Idle: game {a} didn't start: {SteamGames.OneLine(why)}");
                }
            }
            var started = results.Count(x => x.R.Result is StartResult.Started);
            if (started > 0) Log.Info($"Idle: {Fmt.CountEn(started, "game")} started.");
        }
        catch (Exception ex) { Toast(Loc.T("Couldn't start the games: ") + Loc.T(SteamGames.OneLine(ex.Message)), Tone.Error); }
        finally
        {
            _idleStarting = false;
            ShowIdle();
        }
    }

    async void IdleStop_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not IdleRunRow r || r.Cs2 || _games == null) return;
        try { await _games.Stop(r.AppId); }
        catch (Exception ex) { Log.Warn($"Idle: game {r.AppId} didn't stop: {SteamGames.OneLine(ex.Message)}"); Toast(Loc.T("Couldn't stop the game: ") + Loc.T(SteamGames.OneLine(ex.Message)), Tone.Error); }
        finally { ShowIdle(); }
    }

    async void IdleStopAll_Click(object sender, RoutedEventArgs e)
    {
        if (_games == null) return;
        // Only the idle: a game open for Achievements isn't Idle's to stop
        try { await _games.StopIdle("Stopped."); }
        catch (Exception ex) { Log.Warn("Idle: Stop all: " + SteamGames.OneLine(ex.Message)); Toast(Loc.T("Couldn't stop the game: ") + Loc.T(SteamGames.OneLine(ex.Message)), Tone.Error); }
        finally { ShowIdle(); }
    }

    void IdleFold_Click(object sender, RoutedEventArgs e)
    {
        _idleRunFolded = !_idleRunFolded;
        ShowIdle();
    }

    async void IdleAnyway_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not IdleAskRow r) return;
        // Taken off the question only by the start's answer (IdleStart): with another start under way it returned at once, and the
        // game was gone from the question and from the ticks
        if (_idleStarting) { Toast(Loc.T("Games are still starting. Try again in a moment."), false); return; }
        await IdleStart(new List<uint> { r.AppId }, refundOk: true);
    }

    void IdleDont_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not IdleAskRow r) return;
        _idleAsk.Remove(r.AppId);
        ShowIdle();
    }

    // ------------------------------------------------------------ The bar: order, ⋯ (Refresh, Untick all)

    void IdleSortBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        m.PlacementTarget = b;
        m.Placement = PlacementMode.Bottom;
        m.IsOpen = true;
    }

    void IdleSort_Click(object sender, RoutedEventArgs e)
    {
        _idleSort = sender == IdleSortHours ? "hours" : sender == IdleSortByName ? "name" : "last";
        ShowIdle();
    }

    void IdleMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        IdleUntickItem.IsEnabled = _idlePicked.Count > 0;
        m.PlacementTarget = b;
        m.Placement = PlacementMode.Bottom;
        m.IsOpen = true;
    }

    // A library the same as before changed nothing on the page: the empty page's button says it is reading, and the end is said
    async void IdleRefresh_Click(object sender, RoutedEventArgs e)
    {
        ShowIdlePage(force: true);
        if (_libraryRead is Task read) await Working(sender, "Reading…", () => read);
        if (_libraryWhy == null && !_demo) Toast(Loc.T("Steam library read again."), true);
    }

    void IdleUntick_Click(object sender, RoutedEventArgs e)
    {
        _idlePicked.Clear();
        _idleFailed.Clear();
        ShowIdle();
    }

    void IdleGotIt_Click(object sender, RoutedEventArgs e)
    {
        _s.SteamGamesNoticeSeen = true;
        try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save settings (" + ex.Message + ")."); }
        ShowIdle();
    }

    // ------------------------------------------------------------ The error's and the empty page's buttons

    // Steam opens, then the page reads the library by itself (no Refresh needed)
    async void IdleOpenSteam_Click(object sender, RoutedEventArgs e) { if (await OpenSteamAndWait(sender)) ShowIdlePage(force: true); }

    /// <summary>Windows' own UAC settings: the slider goes up from Never notify, and Windows wants a restart for it.</summary>
    void IdleUac_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "UserAccountControlSettings.exe")) { UseShellExecute = true })?.Dispose();
            Toast(Loc.T("Move the slider up from Never notify, then restart Windows."), Tone.Info);
        }
        catch (Exception ex) { Toast(Loc.T("Couldn't open the UAC settings: ") + ex.Message, Tone.Error); }
    }

    void IdleCopyDetails_Click(object sender, RoutedEventArgs e)
    {
        var lines = _idleFailed.Select(f => $"Game {f.Key}: {SteamGames.OneLine(f.Value)}");
        var text = $"Pickroute {AppInfo.Version}\nIdle\nSteam open: {(Steam.IsRunning ? "yes" : "no")}\n" + string.Join("\n", lines);
        // an error from Windows can hold a path with the user's folder in it: cleaned as Copy result is
        text = DiagClean(text, PersonalWords().ToList());
        Copy(sender, text, Loc.T("Details copied."));
    }
}

/// <summary>What a Library row says in its last column.</summary>
public enum IdleStatus { None, Failed, Stopped }

/// <summary>A game in Running now: its time, or CS2 counting its own hours.</summary>
public sealed class IdleRunRow : Observable
{
    string _clock;
    public uint AppId { get; init; }
    public string Name { get; init; }
    public string Initials { get; init; }
    /// <summary>CS2 open: Steam counts its hours by itself, no Stop.</summary>
    public bool Cs2 { get; init; }
    public bool Starting { get; init; }
    public DateTime StartedUtc { get; init; }
    /// <summary>Steam's minutes of the game (null when Steam doesn't say).</summary>
    public int? Minutes { get; init; }
    /// <summary>"412.6 h in all", for a screen reader; the screen has it in pieces, only the number in mono.</summary>
    public string Total => MainWindow.IdleTotal(Minutes);
    public string TotalLead => MainWindow.IdleTotalParts(Minutes).Lead;
    public string TotalNumber => MainWindow.IdleTotalParts(Minutes).Number;
    public string TotalTail => MainWindow.IdleTotalParts(Minutes).Tail;
    public string Clock { get => _clock; set => Set(ref _clock, value); }
    public string StateText => Cs2 ? Loc.T("Counted by CS2 itself") : Starting ? Loc.T("Starting…") : Loc.T("Running");
    public bool ShowClock => !Cs2 && !Starting;
    /// <summary>Stop's name for a screen reader: which game ("Stop Hollow Knight").</summary>
    public string StopName => Loc.F("Stop {0}", Name);
}

/// <summary>A game waiting for your OK: still in Steam's refund window.</summary>
public sealed class IdleAskRow
{
    public uint AppId { get; init; }
    public string Name { get; init; }
    public string Initials { get; init; }
    public string Bought { get; init; }
    public string Rest { get; init; }
    /// <summary>The two buttons' names for a screen reader: which game.</summary>
    public string AnywayName => Loc.F("Idle {0} anyway", Name);
    public string DontName => Loc.F("Don't idle {0}", Name);
}

/// <summary>A game in Library, with its tick.</summary>
public sealed class IdleGameRow : Observable
{
    bool _picked;
    IdleStatus _status;
    string _why;
    public uint AppId { get; init; }
    public string Name { get; init; }
    string _initials, _hours, _last;
    // Made from the game when first read (only the rows in sight are read): a library of hundreds of thousands made every text first
    public string Initials { get => _initials ??= MainWindow.IdleInitials(Name); init => _initials = value; }
    public string Hours { get => _hours ??= Game != null ? MainWindow.IdleHoursCell(Game.Minutes) : null; init => _hours = value; }
    public string Last { get => _last ??= Game != null ? MainWindow.IdleLastPlayed(Game.LastPlayed, NowUtc) : null; init => _last = value; }
    /// <summary>The game the texts come from, and the time its Last played is said at.</summary>
    public OwnedGame Game { get; init; }
    public DateTime NowUtc { get; init; }
    /// <summary>The tick. A change, however it comes (a click, the keyboard, a screen reader's Toggle), calls <see cref="Ticked"/>.</summary>
    public bool Picked { get => _picked; set { if (Set(ref _picked, value)) Ticked?.Invoke(this); } }
    /// <summary>The page's handler for a changed tick (set last when the row is made, so making it calls nothing).</summary>
    public Action<IdleGameRow> Ticked { get; init; }
    public IdleStatus Status { get => _status; set { if (Set(ref _status, value)) Raise(nameof(StatusText)); } }
    /// <summary>Why it didn't start or stopped (the row's tooltip).</summary>
    public string Why { get => _why; set => Set(ref _why, value); }
    public string StatusText => Status switch { IdleStatus.Failed => Loc.T("Didn't start"), IdleStatus.Stopped => Loc.T("Stopped"), _ => "" };
}
