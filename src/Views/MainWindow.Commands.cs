using System.Windows;
using System.Windows.Shell;
using SRT.Core;

namespace SRT;

// Commands from outside the window (the Jump List, Stream Deck, AutoHotkey; Core/Commands.cs). Each runs as its button does, with the
// same questions: the pipe only says which button; nothing here skips a question, and Turn off protection waits for the click.
public partial class MainWindow
{
    CommandServer _commandServer;

    /// <summary>Opens the pipe for commands (not in the demo). Every command, taken or not, is written to the Log.</summary>
    void StartCommands()
    {
        if (_demo || _commandServer != null) return;
        try
        {
            var me = Commands.Caller.Current();
            _commandServer = CommandServer.Start(Commands.PipeName(me.Session, me.UserSid), me,
                (c, admin) => Dispatcher.Invoke(() => OnCommand(c)),
                line => { if (line.StartsWith("Command line:", StringComparison.Ordinal)) Log.Info(line); else Log.Warn(line); });
        }
        catch (Exception ex) { Log.Warn("Commands from the command line and the Jump List won't work: " + ex.Message); }
    }

    void StopCommands()
    {
        _commandServer?.Dispose();
        _commandServer = null;
    }

    /// <summary>
    /// One command, on the window's thread: it starts what the button starts and says at once whether it started. What happens next
    /// (the questions, the steps, how it ended) is in the app, as for a click.
    /// </summary>
    CommandReply OnCommand(AppCommand c)
    {
        const string from = "Command line";
        // closing or Remove everything under way: nothing new starts
        if (!TakesCommands(_closingDone, _removing))
        {
            Log.Info($"{from}: {c.Kind} not run, the app is closing.");
            return CommandReply.No(Loc.T("The app is closing."));
        }
        switch (c.Kind)
        {
            case CommandKind.ChangeIp:
                Log.Info($"{from}: Change IP.");
                // as the notification area's Change IP: the question with CS2 open, the phone checks, a toast when it can't
                _ = RunCommand(Loc.T("Change IP"), Loc.T("starting…"), () => ChangeIp(confirm: true));
                return CommandReply.Yes(null);
            case CommandKind.NextAccount:
                if (_accounts.Count < 2)
                {
                    Log.Info($"{from}: Next account not run, fewer than 2 saved accounts.");
                    Toast(Loc.T("Switching account needs at least 2 saved accounts. Add one on Accounts."), false);
                    return CommandReply.No(Loc.T("Switching account needs at least 2 saved accounts. Add one on Accounts."));
                }
                Log.Info($"{from}: Next account.");
                // as its hotkey: on an iPhone, when it would change the IP, nothing starts and a toast says why
                _ = SwitchFromHotkey(from);
                return CommandReply.Yes(null);
            case CommandKind.Account:
                var a = Commands.FindAccount(_accounts, c.Account, x => x.SteamId, x => x.Login, x => x.SteamName, out var why);
                if (a == null)
                {
                    Log.Info($"{from}: log in not run. {Loc.En(why)}");
                    Toast(why, false);   // the reply goes to a window you don't see (a Jump List line): the app says it too
                    return CommandReply.No(why);
                }
                if (a.Active)
                {
                    Log.Info($"{from}: {a.Name} is already the account in use.");
                    Toast(Loc.F("{0} is already the account in use.", a.Name), Tone.Info);
                    return CommandReply.Yes(null);
                }
                Log.Info($"{from}: log in to {a.Name}.");
                // as its Log in button on Accounts: the question with CS2 open, CS2 after the log in as that page has it
                _ = RunCommand(Loc.T("Log in"), Loc.F("logging in to {0}…", a.Name), () => SwitchTo(a, OptCs2.IsChecked == true));
                return CommandReply.Yes(null);
            case CommandKind.ProtectOn:
                Log.Info($"{from}: Turn on protection.");
                // as the tray's Turn on: the question with CS2 open opens the window
                if (!PhoneKnown) { ShowFromTray(); NavNet.IsChecked = true; _ = RunPhoneSetup(); return CommandReply.Yes(null); }
                _ = RunCommand(Loc.T("Turn on protection"), Loc.T("turning on…"), () => TurnProtectionOn(ask: true));
                return CommandReply.Yes(null);
            case CommandKind.ProtectOff when Commands.NeedsClick(c.Kind):
                Log.Info($"{from}: Turn off protection, waiting for the click in the window.");
                // never by command: the question opens in the window and only its click turns protection off (a program without
                // admin rights can't click in an admin window)
                ShowFromTray();
                _ = TurnProtectionOff(ask: true);
                return CommandReply.Yes(null);
            default:
                return CommandReply.No(CommandServer.UsageText);
        }
    }

    string _jumpSig;

    /// <summary>The window is closing: the Jump List is written one last time for while the app is closed.</summary>
    bool _closing;

    /// <summary>
    /// The Jump List leaves the accounts out with Hide usernames on (or a stream app open), and, written at close, also with "while OBS or
    /// Streamlabs is open" on: Windows keeps the list after the app closes, and the app can't see OBS open then.
    /// </summary>
    public static bool JumpHidesNames(bool hideLogins, bool autoStreamer, bool closing) => hideLogins || (closing && autoStreamer);

    /// <summary>
    /// The taskbar icon's Jump List (right-click): Change IP, Next account and the last accounts used. Each line starts Windows
    /// PowerShell without admin, which hands the command to this copy (no UAC on each click); with the app closed it opens the app.
    /// Written again only when what it shows changed.
    /// </summary>
    void UpdateJumpList()
    {
        if (_demo || _removing || _s == null || _hwnd == IntPtr.Zero || Application.Current == null) return;
        var entries = Commands.JumpEntries(_s.Parts.Phone, _s.NoPhone, _s.Parts.Accounts, _accounts.Count,
            _accounts.Select(a => new Commands.JumpAccount(a.SteamId, a.Name, a.Meta.LastUsed, a.Active)), JumpHidesNames(HideLogins, _s.AutoStreamer, _closing));
        var exe = Environment.ProcessPath;
        var sig = Loc.Lang + "\n" + exe + "\n" + string.Join("\n", entries.Select(e => e.Category + "|" + e.Title + "|" + Commands.ToLine(e.Command)));
        if (sig == _jumpSig) return;
        _jumpSig = sig;
        try
        {
            var list = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
            foreach (var e in entries)
                list.JumpItems.Add(new JumpTask
                {
                    Title = e.Title, CustomCategory = e.Category, ApplicationPath = Commands.PowerShellPath,
                    Arguments = Commands.PowerShellArgs(e.Command, openExe: exe), IconResourcePath = exe,
                });
            JumpList.SetJumpList(Application.Current, list);
            list.Apply();
        }
        catch (Exception ex) { Log.Warn("The taskbar icon's Jump List couldn't be written: " + ex.Message); }
    }

    /// <summary>Remove everything: the Jump List goes too (its lines would start a copy that is gone).</summary>
    public static void ClearJumpList()
    {
        try
        {
            if (Application.Current == null) return;
            var empty = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
            JumpList.SetJumpList(Application.Current, empty);
            empty.Apply();
        }
        catch (Exception ex) { Log.Warn("The taskbar icon's Jump List couldn't be cleared: " + ex.Message); }
    }
}
