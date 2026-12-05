using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

/// <summary>The commands a second start can pass to the copy that is open (Stream Deck, AutoHotkey, the Jump List). A closed list.</summary>
public enum CommandKind { ChangeIp, NextAccount, Account, ProtectOn, ProtectOff }

/// <summary>One command. <see cref="Account"/> only for <see cref="CommandKind.Account"/>: a login, a Steam name or a SteamID64.</summary>
public sealed record AppCommand(CommandKind Kind, string Account = null);

/// <summary>The open copy's answer. Busy: the command came too soon after the others (<see cref="Commands.MinGap"/>, <see cref="Commands.MaxPerMinute"/>; said quietly).</summary>
public sealed record CommandReply(bool Ok, string Text, bool Busy = false)
{
    public static CommandReply Yes(string text) => new(true, text);
    public static CommandReply No(string text) => new(false, text);
}

/// <summary>
/// Commands for the copy that is open: change-ip, next-account, account &lt;name&gt;, protect on|off, sent over a named pipe and
/// run as their buttons would, with the same questions. Two senders: <see cref="PowerShellArgs"/> (the Jump List, Stream Deck,
/// AutoHotkey: no admin, so no UAC on each press) and "Pickroute.exe --cmd ..." (for a tool that already runs as admin; the exe
/// asks for admin). The pipe is only for the same Windows user in the same Windows session, only the closed list, at most one
/// command every 2 s and 20 a minute. Turn off protection never happens by command: it opens the question in the window, which a
/// program without admin rights can't click (Windows keeps it from sending input to an admin window).
/// </summary>
public static class Commands
{
    /// <summary>The command line's word for a command.</summary>
    public const string Arg = "--cmd";

    /// <summary>The longest account name taken (Steam logins are at most 64 characters, Steam names 32).</summary>
    public const int MaxName = 64;

    /// <summary>The longest line on the pipe, in bytes: a command word and an account name fit with room to spare.</summary>
    public const int MaxLine = 300;

    /// <summary>Commands closer than this to the last one are not run (a held key on a Stream Deck, a script in a loop).</summary>
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(2);

    /// <summary>At most this many commands run in any minute.</summary>
    public const int MaxPerMinute = 20;

    /// <summary>A command that only opens its question in the window and waits for the click there: Turn off protection.</summary>
    public static bool NeedsClick(CommandKind kind) => kind == CommandKind.ProtectOff;

    /// <summary>How long the open copy waits for a connected sender's line before it hangs up.</summary>
    public static readonly TimeSpan ReadWait = TimeSpan.FromSeconds(2);

    public const string ChangeIpWord = "change-ip", NextAccountWord = "next-account", AccountWord = "account", ProtectWord = "protect";

    /// <summary>The command words, as the usage text and README list them.</summary>
    public static readonly string[] Words = [ChangeIpWord, NextAccountWord, AccountWord, ProtectWord];

    /// <summary>The command line asks for a command (the first word is --cmd, in any case).</summary>
    public static bool IsCommand(IReadOnlyList<string> args) => args is { Count: > 0 } && string.Equals(args[0], Arg, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What follows --cmd (or a line from the pipe, split). Null when it isn't one of the commands, with why in English (for the Log).
    /// Words in any case; an account name is kept as typed, trimmed, and only if <see cref="CleanName"/> takes it.
    /// </summary>
    public static AppCommand Parse(IReadOnlyList<string> words, out string why)
    {
        why = null;
        if (words == null || words.Count == 0 || string.IsNullOrWhiteSpace(words[0])) { why = "no command"; return null; }
        var w = words[0].Trim().ToLowerInvariant();
        switch (w)
        {
            case ChangeIpWord when words.Count == 1: return new(CommandKind.ChangeIp);
            case NextAccountWord when words.Count == 1: return new(CommandKind.NextAccount);
            case ProtectWord when words.Count == 2:
                var on = words[1]?.Trim().ToLowerInvariant();
                if (on == "on") return new(CommandKind.ProtectOn);
                if (on == "off") return new(CommandKind.ProtectOff);
                why = "protect takes on or off";
                return null;
            case AccountWord when words.Count == 2:
                var name = words[1]?.Trim();
                if (!CleanName(name)) { why = "the account name is empty, longer than " + MaxName + " characters or has control characters"; return null; }
                return new(CommandKind.Account, name);
            case ChangeIpWord or NextAccountWord or ProtectWord or AccountWord:
                why = "wrong number of words after " + w;
                return null;
            default:
                why = "not a command";
                return null;
        }
    }

    /// <summary>What follows --cmd on the command line (args[0] is --cmd).</summary>
    public static AppCommand FromArgs(IReadOnlyList<string> args, out string why) =>
        IsCommand(args) ? Parse(args.Skip(1).ToList(), out why) : Fail("no --cmd", out why);

    static AppCommand Fail(string text, out string why) { why = text; return null; }

    /// <summary>An account name the pipe carries: 1 to <see cref="MaxName"/> characters, no control characters (no new line), not only spaces.</summary>
    public static bool CleanName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxName && !name.Any(char.IsControl) && !name.Any(c => char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    /// <summary>The command as one line on the pipe (without the new line): the word, then the argument after one space.</summary>
    public static string ToLine(AppCommand c) => c.Kind switch
    {
        CommandKind.ChangeIp => ChangeIpWord,
        CommandKind.NextAccount => NextAccountWord,
        CommandKind.ProtectOn => ProtectWord + " on",
        CommandKind.ProtectOff => ProtectWord + " off",
        CommandKind.Account => AccountWord + " " + c.Account,
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    /// <summary>A line from the pipe back to a command: the first word, and the rest of the line as its one argument.</summary>
    public static AppCommand FromLine(string line, out string why)
    {
        if (string.IsNullOrEmpty(line)) { why = "an empty line"; return null; }
        var at = line.IndexOf(' ');
        return Parse(at < 0 ? [line] : [line[..at], line[(at + 1)..]], out why);
    }

    /// <summary>The arguments that start this command (the Jump List, the README): an account name in quotes, inner quotes left out.</summary>
    public static string ArgsFor(AppCommand c) => Arg + " " + (c.Kind == CommandKind.Account ? AccountWord + " \"" + c.Account.Replace("\"", "") + "\"" : ToLine(c));

    /// <summary>The command's name in the Log, without the account (the window logs which account it found).</summary>
    public static string LogName(AppCommand c) => c.Kind == CommandKind.Account ? AccountWord : ToLine(c);

    /// <summary>
    /// The account an <see cref="CommandKind.Account"/> command means: a SteamID64 first, then a login, then a Steam name, each
    /// without case. Two accounts with that Steam name: none (Why says so); the reply never repeats a name (a stream may show it).
    /// </summary>
    public static T FindAccount<T>(IEnumerable<T> accounts, string name, Func<T, string> steamId, Func<T, string> login, Func<T, string> steamName, out string why) where T : class
    {
        why = null;
        var list = accounts?.ToList() ?? [];
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) { why = Loc.T("No saved account matches that name."); return null; }
        static bool Same(string a, string b) => a != null && string.Equals(a.Trim(), b, StringComparison.OrdinalIgnoreCase);
        foreach (var pick in new[] { steamId, login })
            if (list.FirstOrDefault(a => Same(pick(a), name)) is T found) return found;
        var byName = list.Where(a => Same(steamName(a), name)).Take(2).ToList();
        if (byName.Count == 1) return byName[0];
        why = byName.Count > 1 ? Loc.T("Two saved accounts have that Steam name. Use the login or the SteamID64 instead.") : Loc.T("No saved account matches that name.");
        return null;
    }

    // ------------------------------------------------------------ Jump List

    /// <summary>A line of the taskbar icon's Jump List. Category null: Windows' Tasks.</summary>
    public sealed record JumpEntry(string Category, string Title, AppCommand Command);

    /// <summary>An account as the Jump List needs it.</summary>
    public readonly record struct JumpAccount(string SteamId, string Name, DateTime? LastUsed, bool Active);

    /// <summary>How many recent accounts the Jump List shows.</summary>
    public const int JumpAccounts = 5;

    /// <summary>
    /// The Jump List: Change IP (phone part on, not in no phone mode), Next account (Accounts part on, 2 accounts or more), then the
    /// accounts last logged in to by the app, newest first, without the one in use. With logins hidden (Hide usernames, a stream
    /// app open, the recording build) no account is listed: the Jump List shows on screen. An account goes by its SteamID64 only.
    /// </summary>
    public static List<JumpEntry> JumpEntries(bool phone, bool noPhone, bool accountsPart, int accountCount, IEnumerable<JumpAccount> accounts, bool hideNames, int max = JumpAccounts)
    {
        var list = new List<JumpEntry>();
        if (phone && !noPhone) list.Add(new(null, Loc.T("Change IP"), new(CommandKind.ChangeIp)));
        if (accountsPart && accountCount >= 2) list.Add(new(null, Loc.T("Next account"), new(CommandKind.NextAccount)));
        if (!accountsPart || hideNames || accounts == null) return list;
        foreach (var a in accounts.Where(a => !a.Active && a.LastUsed != null && IsSteamId(a.SteamId)).OrderByDescending(a => a.LastUsed).Take(max))
        {
            var name = new string((a.Name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (name.Length > MaxName) name = name[..MaxName];
            list.Add(new(Loc.T("Recent accounts"), name.Length == 0 ? a.SteamId : name, new(CommandKind.Account, a.SteamId)));
        }
        return list;
    }

    // ------------------------------------------------------------ The sender without admin (PowerShell)

    /// <summary>Windows PowerShell, from System32 by its full path (never one found in the current folder or the PATH).</summary>
    public static string PowerShellPath => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>
    /// The sender as a PowerShell script block: it finds this session's and user's pipe, writes its arguments as one line, and reads
    /// the answer. The app not open: with <paramref name="openExe"/> it starts the app instead (the Jump List), else it says so. A
    /// refusal says why in a small box; a command that came too soon says nothing. <paramref name="pipeName"/> is for the tests only.
    /// No double quote inside, so the whole block goes in one pair of quotes on a command line.
    /// </summary>
    public static string ClientScript(string openExe = null, string pipeName = null)
    {
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var name = pipeName != null ? Q(pipeName)
            : Q(AppIds.Name + ".Commands.") + "+(Get-Process -Id $PID).SessionId+'.'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value";
        var notOpen = openExe != null ? "Start-Process -FilePath " + Q(openExe) : "$t='Pickroute isn''t open. Open it first.'";
        return "& {$t=$null;$p=[IO.Pipes.NamedPipeClientStream]::new('.'," + name + ",'InOut','None','Identification');"
            + "try{$p.Connect(3000);$w=[IO.StreamWriter]::new($p);$w.WriteLine($args -join ' ');$w.Flush();"
            + "$r=[IO.StreamReader]::new($p).ReadLine();if($r -like 'no *'){$t=$r.Substring(3)}}"
            + "catch [TimeoutException]{" + notOpen + "}catch{$t=$_.Exception.Message}finally{$p.Dispose()};"
            + "if($t){[void](New-Object -ComObject WScript.Shell).Popup($t,30,'Pickroute',48);exit 1}}";
    }

    /// <summary>
    /// PowerShell's arguments that send <paramref name="c"/> (an account goes by what is given: the Jump List gives a SteamID64). Everything
    /// after -Command is PowerShell code, so an account name that isn't only letters, digits, _ . - goes in single quotes, with its
    /// double quotes left out (they would end the command line's own quotes): a name like "a;b" or "$(x)" is sent as text, never run.
    /// </summary>
    public static string PowerShellArgs(AppCommand c, string openExe = null, string pipeName = null) =>
        "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + ClientScript(openExe, pipeName) + "\" "
        + (c.Kind == CommandKind.Account && !PlainWord(c.Account) ? AccountWord + " " + PsQuoted(c.Account) : ToLine(c));

    /// <summary>Only ASCII letters, digits, _ . and -: safe as it is on a PowerShell line.</summary>
    static bool PlainWord(string s) => !string.IsNullOrEmpty(s) && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '-');

    /// <summary>
    /// Text in PowerShell's single quotes: each quote PowerShell takes as one (' and the typographic U+2018 to U+201B) doubled, double quotes
    /// left out (the command line's own).
    /// </summary>
    public static string PsQuoted(string s)
    {
        var sb = new StringBuilder("'");
        foreach (var ch in s ?? "")
        {
            if (ch == '"') continue;
            sb.Append(ch);
            if (ch == '\'' || ch >= (char)0x2018 && ch <= (char)0x201B) sb.Append(ch);
        }
        return sb.Append('\'').ToString();
    }

    /// <summary>A SteamID64: 17 digits.</summary>
    public static bool IsSteamId(string s) => s is { Length: 17 } && s.All(char.IsAsciiDigit);

    /// <summary>The pipe's name: one per Windows session and user, so two users signed in at once each reach their own copy.</summary>
    public static string PipeName(int session, string userSid) => $"{AppIds.Name}.Commands.{session}.{userSid}";

    /// <summary>The open copy's pipe name for this process (the same user and session reach it).</summary>
    public static string PipeNameHere()
    {
        using var id = WindowsIdentity.GetCurrent();
        return PipeName(System.Diagnostics.Process.GetCurrentProcess().SessionId, id.User?.Value);
    }

    // ------------------------------------------------------------ Who may send

    /// <summary>A side of the pipe: its Windows user, its session, whether it runs as admin. Known: it could be read.</summary>
    public readonly record struct Caller(string UserSid, int Session, bool Elevated, bool Known = true)
    {
        /// <summary>This process.</summary>
        public static Caller Current()
        {
            using var id = WindowsIdentity.GetCurrent();
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            return new(id.User?.Value, p.SessionId, TokenElevated(id.AccessToken));
        }
    }

    /// <summary>
    /// Why the open copy (<paramref name="me"/>) doesn't take a command from <paramref name="them"/>, in English for the Log; null when
    /// it does. Only the same Windows user in the same session, with or without admin rights (a Stream Deck button can't ask for admin
    /// on each press): the closed list holds only what a click of yours does, and Turn off protection waits for the click in the
    /// window (<see cref="NeedsClick"/>).
    /// </summary>
    public static string Refused(Caller me, Caller them)
    {
        if (!them.Known || string.IsNullOrEmpty(them.UserSid)) return "the sender couldn't be identified";
        if (!string.Equals(me.UserSid, them.UserSid, StringComparison.OrdinalIgnoreCase)) return "it came from another Windows user";
        if (me.Session != them.Session) return "it came from another Windows session";
        return null;
    }

    /// <summary>
    /// The pipe's access list: read and write for your Windows user only (its owner too), and nothing over the network. The open copy
    /// still checks each sender's session (<see cref="Refused"/>): the list alone would let your user in from another session.
    /// </summary>
    public static PipeSecurity Security(SecurityIdentifier user)
    {
        var s = new PipeSecurity();
        s.SetOwner(user);
        s.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return s;
    }

    internal static bool TokenElevated(SafeAccessTokenHandle token)
    {
        var p = Marshal.AllocHGlobal(4);
        try { return GetTokenInformation(token, TokenElevationClass, p, 4, out _) && Marshal.ReadInt32(p) != 0; }   // unreadable counts as not admin
        finally { Marshal.FreeHGlobal(p); }
    }

    const int TokenElevationClass = 20;

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(SafeAccessTokenHandle token, int infoClass, IntPtr info, int length, out int returned);
}

/// <summary>
/// The open copy's end: one sender at a time, one line each (<see cref="Commands.MaxLine"/> bytes, <see cref="Commands.ReadWait"/>
/// at most), one line back. Every command, taken or not, goes to the Log through <c>log</c>.
/// </summary>
public sealed class CommandServer : IDisposable
{
    readonly string _name;
    readonly Commands.Caller _me;
    readonly Func<AppCommand, bool, CommandReply> _run;
    readonly Action<string> _log;
    readonly Func<DateTime> _now;
    readonly CancellationTokenSource _cts = new();
    readonly Queue<DateTime> _ran = new();

    /// <summary>Ends when the server stops (disposed) or can't make its pipe (another program made it first: said in the Log).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    CommandServer(string name, Commands.Caller me, Func<AppCommand, bool, CommandReply> run, Action<string> log, Func<DateTime> now)
    {
        _name = name; _me = me; _run = run; _log = log; _now = now ?? (() => DateTime.UtcNow);
    }

    /// <param name="me">Who the open copy is: the tests pass another session to see a sender refused.</param>
    /// <param name="run">Runs a command (on the window's thread) and says whether it started; it never waits for the command to end.
    /// Its second argument: the sender runs as admin.</param>
    public static CommandServer Start(string name, Commands.Caller me, Func<AppCommand, bool, CommandReply> run, Action<string> log, Func<DateTime> now = null)
    {
        var s = new CommandServer(name, me, run, log, now);
        s.Running = Task.Run(s.Loop);
        return s;
    }

    async Task Loop()
    {
        var user = new SecurityIdentifier(_me.UserSid);
        var said = false;
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                // One instance at a time, and only if nobody made the name first: while it exists nobody can add another
                pipe = NamedPipeServerStreamAcl.Create(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, Commands.MaxLine, Commands.MaxLine, Commands.Security(user));
                said = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Made by another program first: commands wait until it lets go (a second start checks whose pipe it reached)
                if (!said) _log?.Invoke("Commands from the command line and the Jump List won't work for now: " + ex.Message);
                said = true;
                try { await Task.Delay(TimeSpan.FromSeconds(5), _cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                continue;
            }
            using (pipe)
            {
                try { await pipe.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                catch (IOException) { continue; }
                try { await Serve(pipe).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
                catch (Exception ex) { _log?.Invoke("A command from the command line failed: " + ex.Message); }
            }
        }
    }

    async Task Serve(NamedPipeServerStream pipe)
    {
        CommandReply reply;
        string line = null, bad = null;
        using (var wait = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
        {
            wait.CancelAfter(Commands.ReadWait);
            try { line = await new LineReader(pipe, Commands.MaxLine).Next(wait.Token).ConfigureAwait(false); }
            catch (InvalidDataException) { bad = "longer than " + Commands.MaxLine + " bytes"; }
            catch (OperationCanceledException) when (!_cts.IsCancellationRequested) { bad = "nothing sent in time"; }
        }
        // Who sent it, read after the line: Windows only tells the pipe's other side once something came through it
        var who = WhoIs(pipe);
        var why = Commands.Refused(_me, who);
        if (why != null)
        {
            Quiet($"A command from the command line was refused: {why}.");
            reply = CommandReply.No(Loc.T("Pickroute only takes commands from your own Windows account, in the same Windows session."));
        }
        else if (bad != null || line == null)
        {
            Quiet($"A command from the command line was refused: {bad ?? "nothing sent"}.");
            reply = CommandReply.No(UsageText);
        }
        else if (Commands.FromLine(line, out var notOne) is not AppCommand cmd)
        {
            Quiet($"A command from the command line was refused: {notOne}.");
            reply = CommandReply.No(UsageText);
        }
        else if (TooSoon(_ran, _now()) is string soon)
        {
            Quiet($"Command line: {Commands.LogName(cmd)} not run, {soon}.");
            reply = new(false, Loc.T("Too many commands at once. Try again in a moment."), Busy: true);
        }
        else
        {
            _ran.Enqueue(_now());
            if (!who.Elevated && _me.Elevated) _log?.Invoke($"Command line: {Commands.LogName(cmd)} from a program without admin rights (allowed: it is on the list).");
            reply = _run(cmd, who.Elevated) ?? CommandReply.No(Loc.T("The command couldn't start."));
        }
        var text = (reply.Ok ? "ok " : reply.Busy ? "busy " : "no ") + (reply.Text ?? "").Replace('\r', ' ').Replace('\n', ' ');
        var bytes = Encoding.UTF8.GetBytes(text + "\n");
        using var send = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        send.CancelAfter(Commands.ReadWait);
        await pipe.WriteAsync(bytes, send.Token).ConfigureAwait(false);
        await pipe.FlushAsync(send.Token).ConfigureAwait(false);
        // Until the sender reads the answer and hangs up, for ReadWait at most: whatever else it still sends is read and dropped
        // (a sender stuck writing a long line would otherwise never get to the answer)
        var sink = new byte[512];
        try { while (await pipe.ReadAsync(sink, send.Token).ConfigureAwait(false) > 0) { } }
        catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
    }

    /// <summary>The most lines a minute for commands refused or not run: a program in a loop would otherwise push the rest out of the Log.</summary>
    public const int MaxQuietPerMinute = 5;

    readonly Queue<DateTime> _quiet = new();
    int _unsaid;

    /// <summary>A refused command's line, at most <see cref="MaxQuietPerMinute"/> a minute; the next one written says how many were left out.</summary>
    void Quiet(string text)
    {
        if (!QuietNow(_quiet, _now())) { _unsaid++; return; }
        var more = _unsaid;
        _unsaid = 0;
        _log?.Invoke(more > 0 ? $"{text} ({more} more refused or not run before it, not written.)" : text);
    }

    /// <summary>Whether a refused command's line goes to the Log now (<paramref name="said"/>: when the last ones went; older than a minute go).</summary>
    public static bool QuietNow(Queue<DateTime> said, DateTime now)
    {
        while (said.Count > 0 && now - said.Peek() >= TimeSpan.FromMinutes(1)) said.Dequeue();
        if (said.Count >= MaxQuietPerMinute) return false;
        said.Enqueue(now);
        return true;
    }

    /// <summary>
    /// Why a command can't run now (in English, for the Log), or null: one every <see cref="Commands.MinGap"/> and
    /// <see cref="Commands.MaxPerMinute"/> in any minute. <paramref name="ran"/> holds when the last ones ran (older than a minute go).
    /// </summary>
    public static string TooSoon(Queue<DateTime> ran, DateTime now)
    {
        while (ran.Count > 0 && now - ran.Peek() >= TimeSpan.FromMinutes(1)) ran.Dequeue();
        if (ran.Count > 0 && now - ran.Last() < Commands.MinGap) return "it came less than " + Commands.MinGap.TotalSeconds + " s after the last one";
        if (ran.Count >= Commands.MaxPerMinute) return "already " + Commands.MaxPerMinute + " commands in the last minute";
        return null;
    }

    /// <summary>The sender's user, session and rights, from its own token (identification level: read, never used to act).</summary>
    static Commands.Caller WhoIs(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var session)) return default;
        string sid = null;
        var elevated = false;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var id = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                // Without the sender's token this would be the app's own: then nobody is known
                if (id.ImpersonationLevel == TokenImpersonationLevel.None) return;
                sid = id.User?.Value;
                elevated = Commands.TokenElevated(id.AccessToken);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { return default; }
        return sid == null ? default : new(sid, (int)session, elevated);
    }

    /// <summary>What the second start shows when the command wasn't one of the list.</summary>
    public static string UsageText => Loc.F("Pickroute didn't understand that command. Use one of: {0}.", string.Join(", ", Usage));

    /// <summary>The commands as they are typed.</summary>
    public static readonly string[] Usage =
    [
        Commands.Arg + " " + Commands.ChangeIpWord, Commands.Arg + " " + Commands.NextAccountWord,
        Commands.Arg + " " + Commands.AccountWord + " \"name\"", Commands.Arg + " " + Commands.ProtectWord + " on|off",
    ];

    public void Dispose()
    {
        _cts.Cancel();
        try { Running.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);
}

/// <summary>
/// The second start's end: it sends the command and reads the answer. It talks only to the open copy of the app in this Windows
/// session (the pipe's process is checked first), so a program that made a pipe of the same name hears nothing.
/// </summary>
public static class CommandClient
{
    public const int ExitOk = 0, ExitRefused = 1, ExitNotOpen = 2, ExitBusy = 3;

    /// <summary>The whole second start: the exit code and the text to show (null: nothing to show, the open copy says how it went).</summary>
    public static (int Code, string Text) FromCommandLine(IReadOnlyList<string> args)
    {
        if (Commands.FromArgs(args, out _) is not AppCommand cmd) return (ExitRefused, CommandServer.UsageText);
        if (!AppOpen()) return (ExitNotOpen, NotOpenText);
        var (code, text) = Send(cmd, Commands.PipeNameHere(), TimeSpan.FromSeconds(3), OpenCopy);
        return (code, code is ExitOk or ExitBusy ? null : text);
    }

    public static string NotOpenText => Loc.T("Pickroute isn't open. Open it first: the command goes to the app that is open.");

    /// <summary>The single-instance lock is held: a copy runs somewhere on this PC.</summary>
    static bool AppOpen()
    {
        try { if (!Mutex.TryOpenExisting(AppIds.InstanceLock, out var m)) return false; m.Dispose(); return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>
    /// The pipe's process is the app (its name), open in this Windows session, and runs as admin when this start does: a program
    /// without admin rights that named itself Pickroute and made the pipe in the gap between two senders is never talked to.
    /// </summary>
    public static bool OpenCopy(int pid)
    {
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            if (p.SessionId != me.SessionId || !AppIds.ProcessNames(me.ProcessName).Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) return false;
            return !Commands.Caller.Current().Elevated || ProcessElevated(pid);
        }
        catch { return false; }
    }

    /// <summary>Another process runs as admin (false when its token can't be read).</summary>
    static bool ProcessElevated(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(h, 0x8, out var token)) return false;   // TOKEN_QUERY
            using (token) return Commands.TokenElevated(token);
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr process, int access, out SafeAccessTokenHandle token);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);

    /// <summary>Sends one command and reads the answer. <paramref name="serverOk"/> checks the pipe's process before anything is sent.</summary>
    public static (int Code, string Text) Send(AppCommand cmd, string pipeName, TimeSpan wait, Func<int, bool> serverOk)
    {
        try
        {
            // Identification: the open copy may read who sent the command, never act as this process
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification);
            try { pipe.Connect((int)wait.TotalMilliseconds); }
            catch (TimeoutException) { return (ExitNotOpen, NoAnswerText); }
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || !serverOk(pid)) return (ExitRefused, NoAnswerText);
            var line = Encoding.UTF8.GetBytes(Commands.ToLine(cmd) + "\n");
            if (line.Length > Commands.MaxLine) return (ExitRefused, CommandServer.UsageText);
            pipe.Write(line);
            pipe.Flush();
            var read = new LineReader(pipe, Commands.MaxLine * 4).Next(CancellationToken.None);
            if (!read.Wait(TimeSpan.FromSeconds(10)) || read.Result is not string reply) return (ExitRefused, NoAnswerText);
            var space = reply.IndexOf(' ');
            var (word, text) = space < 0 ? (reply, "") : (reply[..space], reply[(space + 1)..]);
            return word switch { "ok" => (ExitOk, text), "busy" => (ExitBusy, text), _ => (ExitRefused, text) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AggregateException or InvalidOperationException)
        {
            return (ExitRefused, NoAnswerText);
        }
    }

    public static string NoAnswerText => Loc.T("Pickroute is open but didn't answer the command. If it runs in another Windows account or is an older version, use its window.");

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
}
