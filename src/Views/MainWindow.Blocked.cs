using System.Windows;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

// A server Game only blocked: CS2 went to a server that isn't on Servers while the mode is Game only and CS2 only through the phone
// is on, so the block keeps it away (it never sees the home IP, and the phone doesn't carry it). Without a word the join just
// times out and looks like a broken app. Connection says so in an amber strip at the top, with Add to my servers, the modes that
// would let it in, and Not now; the Game only card says "1 blocked" and Checks has a row. Nothing is added by itself.
public partial class MainWindow
{
    /// <summary>The servers Game only blocked since the app started, newest last, with when; gone once added or set aside.</summary>
    readonly List<(string Server, DateTime At)> _blocked = new();
    CheckItem _cBlocked;
    string _blockedShown;

    /// <summary>
    /// A server CS2 went to is blocked by the mode: Game only (not Whole PC while CS2 is open), protection on and CS2 only through the
    /// phone on, and the server's IP isn't on the list. Valve's servers, the menu and local maps have no address and never count.
    /// By IP, as the Firewall and the routes are: another port of a listed IP goes through the phone and isn't blocked.
    /// </summary>
    public static bool BlockedByGameOnly(string server, IEnumerable<string> listed, string mode, bool gameMode, bool noPhone, bool protOn, bool lockCs2) =>
        server != null && mode != "all" && !gameMode && !noPhone && protOn && lockCs2 && !listed.Any(l => ServerNetwork.Ip(l) == ServerNetwork.Ip(server));

    /// <summary>The Game only card's count and the Checks row: "1 blocked", "1 server blocked by Game only".</summary>
    public static string BlockedCardText(int n) => n <= 0 ? "" : Loc.F("{0} blocked", n);

    public static string BlockedCheckText(int n) => n == 1 ? Loc.T("1 server blocked by Game only") : Loc.F("{0} servers blocked by Game only", n);

    /// <summary>The modes that let any server in, for the strip's Change mode: (mode, Whole PC while CS2 is open, its name).</summary>
    public static readonly (string Mode, bool Game, string Name)[] ModesThatLetIn =
    [
        ("servers", true, Loc.Key("Whole PC while CS2 is open")),
        ("all", false, Loc.Key("Whole PC, always")),
    ];

    /// <summary>
    /// A community server CS2 joins ("IP:port"), from the console's join event (Cs2Console.Joined, subscribed in the window's
    /// constructor). The same as the console's "Connected to" line read in MainWindow.Kick.cs: the second of the two is let go (SameBlock).
    /// </summary>
    void OnCs2JoinedServer(string key) => NoteBlocked(key);

    /// <summary>The join event: the join itself (map null) can be a block; the map said later on the same server is not a new one.</summary>
    void OnCs2Joined(string key, string map) { if (map == null) OnCs2JoinedServer(key); else OnAutoMap(key, map); }

    /// <summary>The last server noted as blocked and when, kept after Not now so the same attempt doesn't bring the strip back.</summary>
    (string Server, DateTime At) _blockNoted;

    /// <summary>
    /// The same server told again within 60 s is one block: the join event and the console's line, or a try CS2 wrote as
    /// "Connecting to" and then closed when the server never answered (Cs2Console.TriedServer), which takes CS2 10 to 30 s.
    /// </summary>
    public static bool SameBlock(string server, string noted, DateTime? at, DateTime now) =>
        server == noted && at is DateTime t && now - t < TimeSpan.FromSeconds(60);

    /// <summary>Called with each server CS2 connects to: true when Game only blocked it (the strip shows, the "joined" offer doesn't).</summary>
    bool NoteBlocked(string server)
    {
        if (!BlockedByGameOnly(server, _servers.Select(x => x.Key), _s.Mode, _s.GameMode, _s.NoPhone, _protOn, _s.LockCs2)) return false;
        if (!PhoneNotices(_s.Parts, _demo)) return true;   // Servers is off: nothing to add it to, and nothing to say on Connection
        if (SameBlock(server, _blockNoted.Server, _blockNoted.Server == null ? null : _blockNoted.At, AppClock.Now)) return true;
        _blockNoted = (server, AppClock.Now);
        _blocked.RemoveAll(b => b.Server == server);
        _blocked.Add((server, AppClock.Now));
        Log.Warn($"Game only blocked {server}: it isn't on Servers, and CS2 only through the phone is on. Add it to play it through the phone.");
        ShowBlocked(server);
        return true;
    }

    void ShowBlocked(string server)
    {
        _blockedShown = server;
        BlockedTitle.Text = Loc.T("Game only blocked a server") + ": ";
        BlockedWhat.Text = server;
        BlockedWhy.Text = Loc.T("This server isn't on your list. Your connection mode blocks unlisted servers, so they never see your home IP in CS2.");
        BlockedAddBtn.Visibility = BlockedModeBtn.Visibility = Visibility.Visible;
        BlockedLaterBtn.Content = Loc.T("Not now");
        BlockedStrip.Visibility = Visibility.Visible;
        RefreshBlocked();
    }

    /// <summary>The strip's "how long ago", the card's count and the Checks row, from the list.</summary>
    void RefreshBlocked()
    {
        if (BlockedStrip == null) return;
        var at = _blocked.FirstOrDefault(b => b.Server == _blockedShown).At;
        BlockedWhen.Text = at == default ? "" : " · " + Fmt.Ago(at);
        ModeBlockedCount.Text = BlockedCardText(_blocked.Count);
        ModeBlockedCount.Visibility = _blocked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Checks has a row only for the blocks the strip isn't showing, so one block isn't said three times at once
        var others = ChecksBlockedCount(_blocked.Select(b => b.Server), _blockedShown);
        if (others == 0)
        {
            if (_cBlocked != null) { _checks.Remove(_cBlocked); _cBlocked = null; RefreshChecksView(); }
            return;
        }
        if (_cBlocked == null)
        {
            _cBlocked = new CheckItem { Title = Loc.T("Unlisted servers"), Waiting = true,
                Help = Loc.T("Game only lets CS2 reach only the servers on your Servers page. Add the server, or pick a Whole PC mode, to join it.") };
            _checks.Add(_cBlocked);
        }
        _cBlocked.Detail = BlockedCheckText(others);
    }

    /// <summary>How many blocked servers Checks lists: all of them but the one the strip shows.</summary>
    public static int ChecksBlockedCount(IEnumerable<string> blocked, string shown) => blocked.Count(s => s != shown);

    async void BlockedAdd_Click(object sender, RoutedEventArgs e)
    {
        if (_blockedShown is not string server) return;
        await AddFromText(server);
        if (!_servers.Any(x => x.Key == server)) return;   // not added (a full list, a bad address): AddFromText said why
        _blocked.RemoveAll(b => b.Server == server);
        BlockedTitle.Text = Loc.T("Added to Servers.") + " ";
        BlockedWhat.Text = "";
        BlockedWhen.Text = "";
        BlockedWhy.Text = Loc.T("The route is ready: join it again in CS2.");
        BlockedAddBtn.Visibility = BlockedModeBtn.Visibility = Visibility.Collapsed;
        BlockedLaterBtn.Content = Loc.T("Close");
        _blockedShown = null;
        RefreshBlocked();
    }

    /// <summary>Change mode: a menu with the modes that would have let the server in; a pick changes the mode as its card does.</summary>
    void BlockedMode_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = sender as UIElement, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, LayoutTransform = ZoomTransform(_zoom) };
        foreach (var (mode, game, name) in ModesThatLetIn)
        {
            var item = new MenuItem { Header = Loc.F("{0}: lets any server in", Loc.T(name)) };
            item.Click += async (_, _) =>
            {
                bool set;
                using (Busy(BlockedModeBtn, "Changing…")) set = await SetMode(mode, game, ask: true);   // the rules take a few seconds
                if (!set) { ApplySettingsToUi(); return; }
                ApplySettingsToUi();
                _blocked.Clear();
                BlockedStrip.Visibility = Visibility.Collapsed;
                _blockedShown = null;
                RefreshBlocked();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Not now (or Close after Add): the strip goes; the server stays out, and a new block shows it again.</summary>
    void BlockedLater_Click(object sender, RoutedEventArgs e)
    {
        if (_blockedShown is string server) _blocked.RemoveAll(b => b.Server == server);
        _blockedShown = null;
        BlockedStrip.Visibility = Visibility.Collapsed;
        RefreshBlocked();
    }
}
