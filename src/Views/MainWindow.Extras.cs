using System.Windows;
using SRT.Core;

namespace SRT;

// 1.2 extras (Models.Extras.cs): the notice center fills from every toast (the bell in the top bar, MainWindow.Notices.cs), the weekly
// drops count down on Accounts and remind the accounts marked for it, and Discord shows CS2 through the app when turned on. The demo
// keeps the notices and the drops in memory only.
public partial class MainWindow
{
    NoticeCenter _notices;
    WeeklyDrops _weeklyDrops;
    DiscordPresence _discord;
    DateTime? _cs2Since;
    /// <summary>The area the next toast is about, when the code that shows it knows better than the page that is open.</summary>
    NoticeArea? _noticeArea;

    /// <summary>The notice center, made the first time it's needed (in memory only in the demo or a copy that writes nothing).</summary>
    NoticeCenter Notices => _notices ??= MakeNotices();

    /// <summary>The kind of the next toast (NoticeKind), when the code that shows it knows the app will see the end of it.</summary>
    string _noticeKind;

    /// <summary>The one account the next toast is about (a SteamID64): its row in the notice center opens Accounts on it.</summary>
    string _noticeAccount;

    NoticeCenter MakeNotices()
    {
        var n = new NoticeCenter(_demo || Paths.ReadOnly ? null : Paths.File(NoticeCenter.FileName), _s?.NoticeKeepDays ?? NoticeCenter.KeepDaysDefault);
        n.Changed += () => Dispatcher.BeginInvoke(ShowNoticeBell);
        return n;
    }

    WeeklyDrops Drops => _weeklyDrops ??= _demo ? new WeeklyDrops() : WeeklyDrops.Load(Paths.File(WeeklyDrops.FileName));

    /// <summary>Every toast goes to the notice center too (in English, as the Log keeps it), with the page it came from.</summary>
    void NoteNotice(string text, string tone)
    {
        try
        {
            var level = NoticeCenter.LevelOf(tone);
            Notices.Add(_noticeArea ?? NoticeCenter.AreaOf(PageNow()), level, Loc.En(text), read: !_noticeUnread && NoticeCenter.SeenAsItCame(level, IsVisible, _noticeArea != null),
                kind: _noticeKind, account: _noticeAccount);
        }
        catch (Exception ex) { Log.WarnOnce("notices", "The notice center missed a notice (" + ex.Message + ")."); }
    }

    /// <summary>A toast about a problem the app will see the end of (NoticeKind): it is resolved in the notice center then.</summary>
    void ToastKind(string kind, string text, Tone tone)
    {
        _noticeKind = kind;
        try { Toast(text, tone); }
        finally { _noticeKind = null; }
    }

    /// <summary>
    /// A note said once only: it goes in unread in the notice center, also with the window open or minimized (where an Info goes in read),
    /// since the toast leaves in seconds and it doesn't come again.
    /// </summary>
    void ToastUnread(string text, Tone tone)
    {
        _noticeUnread = true;
        try { Toast(text, tone); }
        finally { _noticeUnread = false; }
    }

    bool _noticeUnread;

    /// <summary>
    /// The page that is open, by its id in the sidebar's registry ("Connection", "NetworkTest"…), or "App" while the window is in the
    /// notification area. Every page of the registry counts, so a notice from any of them opens it again from the bell.
    /// </summary>
    string PageNow()
    {
        if (!IsVisible || PageNet == null) return "App";
        return PageRegistry.All.FirstOrDefault(p => PageOf(p.Id) is FrameworkElement el && el.Visibility == Visibility.Visible)?.Id ?? "App";
    }

    /// <summary>
    /// Every tick: Discord (it has its page and its own switch, off by default), then the weekly drops: the reminder, the hours since
    /// the reset and the countdown on Accounts. Nothing of the drops in the demo (its accounts and clock are made up).
    /// </summary>
    void WatchExtras()
    {
        var now = DateTime.UtcNow;
        if (_demo) StopDiscord(); else WatchDiscord(now);
        if (PageDiscord?.IsVisible == true) DcShowState();
        if (_demo) return;
        WatchDrops(now);
        WatchAutoBackup(DateTime.Now);   // Settings > Maintenance > Backup and restore > Back up automatically (MainWindow.Backup.cs)
        if (PageAccounts?.IsVisible == true) ShowDrops(now);
    }

    void WatchDrops(DateTime now)
    {
        if (Drops is not WeeklyDrops d) return;
        // every account with public hours, also one never marked: its first reading starts the week (WeeklyDrops.NoteAllHours)
        var changed = d.NoteAllHours(_accounts.Select(a => (a.SteamId, a.Meta.Profile?.Cs2Hours)), now);
        var due = d.Due(_s.DropReminders && _s.DropsShown, _accounts.Select(a => a.SteamId), now);   // Show weekly drops off: no reminder either
        if (due.Count > 0)
        {
            d.Reminded(now);
            changed = true;
            var names = due.Select(id => _accounts.FirstOrDefault(a => a.SteamId == id)?.Name).Where(n => n != null).ToList();
            if (names.Count > 0)
            {
                _noticeArea = NoticeArea.Drops;
                _noticeAccount = due.Count == 1 ? due[0] : null;   // one account: its row opens Accounts on it
                try { Toast(WeeklyDrops.ReminderText(names), Tone.Info); }
                finally { _noticeArea = null; _noticeAccount = null; }
                // an Info toast has no Windows notification of its own; Settings > General > Notifications can turn this one off
                if (!IsVisible && _s.WindowsNotices) _tray?.Balloon("Pickroute", WeeklyDrops.ReminderText(names));
            }
        }
        if (changed && !Paths.ReadOnly)
            try { d.Save(Paths.File(WeeklyDrops.FileName)); } catch (Exception ex) { Log.WarnOnce("drops-save", "Couldn't save the weekly drops (" + ex.Message + ")."); }
    }

    /// <summary>Something goes to Discord: Rich Presence is on and so is the Discord page (Settings > Modules).</summary>
    public static bool DiscordSends(bool presenceOn, Parts parts) => presenceOn && parts.Discord;

    /// <summary>
    /// The Discord page may ask Pickroute's site whether it serves a picture: only while something goes to Discord
    /// (<see cref="DiscordSends"/>), never in the demo. With Show CS2 on Discord off, opening the page contacts nobody.
    /// </summary>
    public static bool DiscordAsksSite(bool demo, bool presenceOn, Parts parts) => !demo && DiscordSends(presenceOn, parts);

    void WatchDiscord(DateTime now)
    {
        var cs2 = Steam.Cs2Running;
        _cs2Since = cs2 ? _cs2Since ?? now : null;
        // CS2 closed: the server the app opened and what CS2 said this run are the last run's (a join made before CS2 opens stays)
        if (_dcCs2Was && !cs2) { _appJoin.Forget(); _gsiHeard = false; }
        _dcCs2Was = cs2;
        if (ProjectSwitches.Off(ProjectSwitch.Discord) != null) { _dcPaused = true; StopDiscord(); return; }   // turned off by the project (Core/RemoteConfig.cs)
        _dcPaused = false;
        var look = _s.DiscordLook ??= new DiscordLook();
        var id = DiscordText.AppIdFor(look);
        if (!DiscordSends(_s.DiscordPresence, _s.Parts) || !DiscordPresence.IsId(id)) { StopDiscord(); return; }
        if (_discord != null && _discord.ClientId != id) StopDiscord();   // another application: Discord needs a new handshake
        _discord ??= new DiscordPresence(id) { SiteHas = DiscordSiteImages.Has };
        // Pickroute's pictures go only once the site serves them (a dead link is a "?" on Discord); asked once, the next tick sends them
        DiscordSiteImages.Check(DiscordSiteImages.FilesOf(look), now);
        _ = _discord.Update(true, PresenceNow(cs2), now, look);
    }

    /// <summary>
    /// What the app knows now, for Discord and its preview: CS2 open, since when, protected, and where (menu, matchmaking or a
    /// community server, from console.log). A community server in your list gives its name (your label, else the name it answers
    /// with; never its address) and the map it answered with; <see cref="_cs2Map"/> wins when the console says the map.
    /// </summary>
    PresenceState PresenceNow(bool cs2)
    {
        if (!cs2) return new PresenceState(false, null, _protOn);
        // console.log first; without it (CS2 opened without -condebug) the server the app opened, then CS2's own word that it is on a map
        var gsiMap = _match.Last?.Map;
        var (where, addr) = DiscordText.WhereNow(_kicks.OnValve, _kicks.Server, _appJoin.Server(gsiMap, _gsiHeard, DateTime.UtcNow), gsiMap);
        var srv = addr != null ? _servers.FirstOrDefault(x => x.Key == addr) : null;
        var name = srv == null ? null : !string.IsNullOrWhiteSpace(srv.Label) ? srv.Label : srv.ServerName;
        // Hide usernames, the streamer mode and the recording build hide where you play and since when on Discord too
        return new PresenceState(true, _cs2Since, _protOn, where, _cs2Map ?? gsiMap ?? srv?.Map, name, HideLogins, Cs2GameState.ScoreForDiscord(GameScore, HideLogins),
            GameRound, GameModeNow, _match.InMatch ? _matchSince : null,
            srv is { HasPlayers: true } && srv.Answered == true ? $"{srv.PlayerCount}/{srv.MaxPlayers}" : null, OnMap ? _match.Last?.Phase ?? MatchPhase.None : MatchPhase.None);
    }

    /// <summary>The server the app opened last (Join on Servers): where CS2 is when console.log can't say.</summary>
    readonly AppJoin _appJoin = new();
    bool _dcCs2Was;

    /// <summary>The project turned Discord off for now (the Discord page says so).</summary>
    bool _dcPaused;

    /// <summary>The map CS2 is on, when console.log or CS2's Game State Integration says it (null until one of them does).</summary>
    string _cs2Map = null;

    /// <summary>Discord turned off, the extras off or the app closing: the pipe closes and Discord takes the activity away.</summary>
    void StopDiscord()
    {
        if (_discord == null) return;
        try { _discord.Dispose(); } catch { }
        _discord = null;
    }
}
