using System.Windows;
using SRT.Core;

namespace SRT;

// 1.2 extras before their pages (Models.Extras.cs): the notice center fills from every toast, the weekly drops remind the accounts
// marked for it, and Discord shows CS2 through the app when turned on. All of it only with Settings.ExtrasOn; no control on screen yet.
public partial class MainWindow
{
    NoticeCenter _notices;
    WeeklyDrops _weeklyDrops;
    DiscordPresence _discord;
    DateTime? _cs2Since;
    /// <summary>The area the next toast is about, when the code that shows it knows better than the page that is open.</summary>
    NoticeArea? _noticeArea;

    bool ExtrasRun => _s?.ExtrasOn == true && !_demo;

    /// <summary>The notice center, made the first time it's needed; null while the extras are off.</summary>
    NoticeCenter Notices => !ExtrasRun ? null : _notices ??= new NoticeCenter(Paths.ReadOnly ? null : Paths.File(NoticeCenter.FileName));

    WeeklyDrops Drops => !ExtrasRun ? null : _weeklyDrops ??= WeeklyDrops.Load(Paths.File(WeeklyDrops.FileName));

    /// <summary>Every toast goes to the notice center too (in English, as the Log keeps it), with the page it came from.</summary>
    void NoteNotice(string text, string tone)
    {
        try { Notices?.Add(_noticeArea ?? NoticeCenter.AreaOf(PageNow()), NoticeCenter.LevelOf(tone), Loc.En(text)); }
        catch (Exception ex) { Log.WarnOnce("notices", "The notice center missed a notice (" + ex.Message + ")."); }
    }

    /// <summary>The page that is open ("Connection", "Servers"…), or "App" while the window is in the notification area.</summary>
    string PageNow()
    {
        if (!IsVisible || PageNet == null) return "App";
        foreach (var (page, name) in new (FrameworkElement, string)[]
        {
            (PageNet, "Connection"), (PageServers, "Servers"), (PageRegions, "Regions"), (PageAccounts, "Accounts"),
            (PageConfigs, "Configs"), (PageProfiles, "Profiles"), (PageSettings, "Settings"),
        })
            if (page.Visibility == Visibility.Visible) return name;
        return "App";
    }

    /// <summary>
    /// Every tick: Discord (it has its page and its own switch, off by default), then the weekly drops' reminder and the hours since
    /// the reset, which wait for their page (nothing while the extras are off).
    /// </summary>
    void WatchExtras()
    {
        var now = DateTime.UtcNow;
        if (_demo) StopDiscord(); else WatchDiscord(now);
        if (PageDiscord?.IsVisible == true) DcShowState();
        if (!ExtrasRun) return;
        WatchDrops(now);
    }

    void WatchDrops(DateTime now)
    {
        if (Drops is not WeeklyDrops d) return;
        var changed = false;
        foreach (var a in _accounts.Where(a => a.Meta.Profile?.Cs2Hours != null && d.Accounts.ContainsKey(a.SteamId)))
        {
            var week = d.Accounts[a.SteamId].HoursWeek;
            d.NoteHours(a.SteamId, a.Meta.Profile.Cs2Hours, now);
            changed |= d.Accounts[a.SteamId].HoursWeek != week;
        }
        var due = d.Due(_s.DropReminders, _accounts.Select(a => a.SteamId), now);
        if (due.Count > 0)
        {
            d.Reminded(now);
            changed = true;
            var names = due.Select(id => _accounts.FirstOrDefault(a => a.SteamId == id)?.Name).Where(n => n != null).ToList();
            if (names.Count > 0)
            {
                _noticeArea = NoticeArea.Drops;
                try { Toast(WeeklyDrops.ReminderText(names), Tone.Info); }
                finally { _noticeArea = null; }
                if (!IsVisible) _tray?.Balloon("Pickroute", WeeklyDrops.ReminderText(names));   // an Info toast has no Windows notification of its own
            }
        }
        if (changed && !Paths.ReadOnly)
            try { d.Save(Paths.File(WeeklyDrops.FileName)); } catch (Exception ex) { Log.WarnOnce("drops-save", "Couldn't save the weekly drops (" + ex.Message + ")."); }
    }

    void WatchDiscord(DateTime now)
    {
        var cs2 = Steam.Cs2Running;
        _cs2Since = cs2 ? _cs2Since ?? now : null;
        if (ProjectSwitches.Off(ProjectSwitch.Discord) != null) { _dcPaused = true; StopDiscord(); return; }   // turned off by the project (Core/RemoteConfig.cs)
        _dcPaused = false;
        var look = _s.DiscordLook ??= new DiscordLook();
        var id = DiscordText.AppIdFor(look);
        if (!_s.DiscordPresence || !DiscordPresence.IsId(id)) { StopDiscord(); return; }
        if (_discord != null && _discord.ClientId != id) StopDiscord();   // another application: Discord needs a new handshake
        _discord ??= new DiscordPresence(id);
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
        var where = _kicks.OnValve ? PlayWhere.Matchmaking : _kicks.Server != null ? PlayWhere.Community : PlayWhere.Menu;
        var srv = _kicks.Server is string addr ? _servers.FirstOrDefault(x => x.Key == addr) : null;
        var name = srv == null ? null : !string.IsNullOrWhiteSpace(srv.Label) ? srv.Label : srv.ServerName;
        // Hide usernames, the streamer mode and the recording build hide where you play and since when on Discord too
        return new PresenceState(true, _cs2Since, _protOn, where, _cs2Map ?? srv?.Map, name, HideLogins, Cs2GameState.ScoreForDiscord(GameScore, HideLogins));
    }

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
