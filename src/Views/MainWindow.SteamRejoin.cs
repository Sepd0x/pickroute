using SRT.Core;

namespace SRT;

// After a CS2 crash or a "No Steam logon" kick: what the app says, and the one button that restarts Steam and goes back in
public partial class MainWindow
{
    /// <summary>The button of both notifications.</summary>
    public const string SteamRejoinAction = "Restart Steam and rejoin";

    /// <summary>The two notifications with it (<see cref="ToastItem.Group"/>): they go together.</summary>
    const string SteamRejoinGroup = "steam-rejoin";

    /// <summary>
    /// After a crash. It used to say another server was fine right away: 3 min after a crash on one server, another one kicked with
    /// "No Steam logon" while Steam stayed connected to Valve. So it only says what can happen, on any server.
    /// </summary>
    public static string AfterCrashToast(DateTime until) =>
        Loc.F("CS2 crashed. Any server may kick you with \"No Steam logon\" until about {0}. Restarting Steam may help.", until.ToString("HH:mm"));

    /// <summary>The same for the Log, with the server CS2 was on.</summary>
    public static string AfterCrashLog(string server, DateTime until) =>
        $"CS2 crashed on {server}. Until about {until:HH:mm} servers can kick with \"No Steam logon\", also ones you weren't on: the old session may still count.";

    /// <summary>CS2 crashed on a server: the Log line and the notification, which stays as long as what it says is true.</summary>
    void OnCs2Crash(string server, DateTime until)
    {
        Log.Warn(AfterCrashLog(server, until));
        ToastWithSteamRejoin(AfterCrashToast(until), Tone.Warn, ListServer(server), until);
    }

    /// <summary>
    /// The notification of a "No Steam logon" kick. Back to the server that kicked, or the one the app joined in this CS2; none after a
    /// Valve match.
    /// </summary>
    void SayNoSteamLogon(bool said)
    {
        var back = ListServer(CrashServer(_consoleServer, _kicks.OnValve, _s.LastServer, _s.LastServerAt, _cs2StartedAt ?? DateTime.MaxValue));
        ToastWithSteamRejoin(NoSteamLogonToast(OnHome, said, back != null), Tone.Error, back);
    }

    /// <summary>
    /// A notification with <see cref="SteamRejoinAction"/>, or without it when there is no server to go back to (one that isn't in the
    /// Servers list, a Valve match). It goes when CS2 is on a server again (<see cref="SteamRejoinOver"/>).
    /// </summary>
    /// <param name="until">How long it stays; null: an error's, until it is closed.</param>
    void ToastWithSteamRejoin(string text, Tone tone, ServerItem s, DateTime? until = null)
    {
        if (s == null) { Toast(text, tone); return; }
        ToastItem item = null;
        async Task Click()
        {
            // the other notification has the same button for the same trouble
            SteamRejoinOver();
            if (await SteamRejoin(s) || item == null) return;
            // refused (another command still runs, or a question of yours is open): the button comes back instead of being lost
            item.Action = Click;
            _toasts.Push(item, DateTime.Now);
            ShowToasts();
        }
        item = PushToast(text, tone, SteamRejoinAction, Click, SteamRejoinGroup, until);
    }

    /// <summary>The click: a normal Join with Steam restarted first. False when it didn't start.</summary>
    async Task<bool> SteamRejoin(ServerItem s)
    {
        if (ListServer(s.Key) is not { } now) { Toast(Loc.T("The server isn't in your Servers list"), Tone.Warn); return true; }
        var started = false;
        await RunCommand(Loc.T("Join"), Loc.F("joining {0}…", now.Title), () => { started = true; return Connect(now, freshSteam: true); });
        return started;
    }

    /// <summary>CS2 is on a server, or one of the two was clicked: neither notification is about now any more.</summary>
    void SteamRejoinOver()
    {
        if (_toasts.Drop(SteamRejoinGroup)) ShowToasts();
    }

    /// <summary>
    /// What Restart Steam and rejoin asks right before it closes CS2: the notification can be minutes old, and by now you may be on
    /// another server or in a Valve match. Null: nothing to ask (CS2 closed, loading or in the menu, as right after the kick).
    /// </summary>
    /// <param name="to">The server the click goes to.</param>
    string SteamRestartQuestion(ServerItem to)
    {
        var place = Cs2PlaceNow();
        return SteamRestartAsks(Steam.Cs2Running, place, ConsoleStateNow)
            ? SteamRestartText(place == JoinLook.Valve ? null : ListServer(place)?.Title ?? place, place == JoinLook.Valve, to.Title, again: place == to.Key)
            : null;
    }

    /// <summary>The question itself: what you leave and where you go. Where CS2 is may not be known: then what happens if you are in a match.</summary>
    /// <param name="again">CS2 is on that same server already.</param>
    public static string SteamRestartText(string server, bool onValve, string to, bool again) =>
        onValve ? Loc.F("You are in a Valve match. CS2 closes, you leave the match and join {0}.", to)
        : server == null ? Loc.T(" CS2 closes and opens again.").Trim() + "\n\n" + ReopenWarning(null, false)
        : again ? Loc.F("You are on {0}. CS2 closes and joins it again.", server)
        : Loc.F("You are on {0}. CS2 closes, you leave it and join {1}.", server, to);

    /// <summary>Closing CS2 now is asked first: it is on a server, or its console can't say where it is.</summary>
    public static bool SteamRestartAsks(bool cs2Running, string place, ConsoleState console) =>
        cs2Running && (place != null || console is ConsoleState.Off or ConsoleState.Unread or ConsoleState.Quiet);

    /// <summary>The restart may close CS2 now: nothing to lose, or you said yes.</summary>
    async Task<bool> SteamRestartAllowed(ServerItem to) =>
        SteamRestartQuestion(to) is not { } text || await Ask(Loc.T(RestartSteamTitle), text, Loc.T(SteamRejoinAction), Loc.T("Not now"), danger: true);
}
