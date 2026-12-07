using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using SRT.Core;

// "Pickroute.exe --cmd ...": comandos para a app aberta (Stream Deck, AutoHotkey) e a Jump List (Core/Commands.cs,
// Views/MainWindow.Commands.cs). Um teste por regra e os ataques: outra sessão, um programa sem admin, linhas enormes, comandos fora
// da lista, um pipe com o mesmo nome feito antes. Sem admin: o pipe real corre neste processo com um nome só do teste.
static class ComandosTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Parse(check);
        Gate(check);
        Acl(check);
        Jump(check);
        Find(check);
        Pipe(check);
        Source(check);
        Ritmo(check);
        Aspas(check);
    }

    /// <summary>
    /// Um programa teu sem admin em ciclo a mandar lixo pelo pipe: antes, uma linha no Log por cada recusa, sem limite (o Log roda aos
    /// 2 MB e o que lá estava ia-se). Agora no máximo 5 linhas por minuto, e a seguinte diz quantas ficaram de fora.
    /// </summary>
    static void Ritmo(Action<string, bool, string> check)
    {
        var q = new Queue<DateTime>();
        var t0 = new DateTime(2026, 12, 5, 20, 0, 0);
        var said = Enumerable.Range(0, 30).Count(i => CommandServer.QuietNow(q, t0.AddSeconds(i)));
        check("Comandos: recusas no Log, no máximo 5 por minuto", said == CommandServer.MaxQuietPerMinute && CommandServer.QuietNow(q, t0.AddSeconds(61)), said.ToString());

        var me = Commands.Caller.Current();
        var log = new List<string>();
        var clock = t0;
        var name = "Pickroute.Commands.teste-" + Guid.NewGuid().ToString("N");
        using (CommandServer.Start(name, me, (_, _) => CommandReply.Yes(null), l => { lock (log) log.Add(l); }, () => clock))
        {
            var answers = Enumerable.Range(0, 30).Select(i => Raw(name, Encoding.UTF8.GetBytes("lixo " + i + "\n"))).ToList();
            int written;
            lock (log) written = log.Count;
            check("Comandos: 30 linhas de lixo seguidas, todas recusadas, só 5 no Log", answers.All(a => a?.StartsWith("no ") == true) && written == CommandServer.MaxQuietPerMinute,
                written + " " + answers.Count(a => a?.StartsWith("no ") == true));
            clock = clock.AddSeconds(61);
            Raw(name, Encoding.UTF8.GetBytes("lixo outra vez\n"));
            string last;
            lock (log) last = log.LastOrDefault() ?? "";
            check("Comandos: um minuto depois volta ao Log e diz quantas ficaram de fora", last.Contains("(25 more refused or not run before it, not written.)"), last);
        }
    }

    /// <summary>
    /// A linha do PowerShell (Jump List, README) é código PowerShell depois de -Command: um nome de conta com ; ou $( ) corria como
    /// código. Prova com a linha antiga (o nome a seguir, sem aspas) e a nova (entre aspas simples): só a antiga cria o ficheiro.
    /// </summary>
    static void Aspas(Action<string, bool, string> check)
    {
        check("Comandos: aspas do PowerShell, as simples e as tipográficas dobradas, as duplas fora",
            Commands.PsQuoted("a'b\"c") == "'a''bc'" && Commands.PsQuoted("x’y") == "'x’’y'" && Commands.PsQuoted("") == "''", Commands.PsQuoted("a'b\"c"));
        check("Comandos: um SteamID64 e um login simples ficam sem aspas (a Jump List como era)",
            Commands.PowerShellArgs(new(CommandKind.Account, "76561198000000001")).EndsWith("\" account 76561198000000001")
            && Commands.PowerShellArgs(new(CommandKind.Account, "alpha_login")).EndsWith("\" account alpha_login"), "");

        var me = Commands.Caller.Current();
        var ran = new List<AppCommand>();
        var clock = new DateTime(2026, 12, 5, 21, 0, 0);
        var name = "Pickroute.Commands.teste-" + Guid.NewGuid().ToString("N");
        var tag = Guid.NewGuid().ToString("N")[..8];
        var antes = Path.Combine(Path.GetTempPath(), "srtps" + tag + "a");
        var agora = Path.Combine(Path.GetTempPath(), "srtps" + tag + "b");
        try
        {
            using (CommandServer.Start(name, me, (c, _) => { lock (ran) ran.Add(c); return CommandReply.Yes(null); }, _ => { }, () => clock))
            {
                var mau = new AppCommand(CommandKind.Account, "a;ni $env:TEMP\\srtps" + tag + "a");
                var velha = "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + Commands.ClientScript(null, name) + "\" " + Commands.ToLine(mau);
                PowerShell(velha);
                check("Comandos: prova, na linha antiga o nome da conta corria como código", File.Exists(antes), antes);
                clock = clock.AddSeconds(3);
                var mau2 = new AppCommand(CommandKind.Account, "a;ni $env:TEMP\\srtps" + tag + "b");
                var ps = PowerShell(Commands.PowerShellArgs(mau2, pipeName: name));
                bool chegou;
                lock (ran) chegou = ran.Contains(mau2);
                check("Comandos: na linha nova o nome vai como texto, nada corre", ps == 0 && !File.Exists(agora) && chegou, ps + " " + string.Join(" | ", ran));
                clock = clock.AddSeconds(3);
                var mau3 = new AppCommand(CommandKind.Account, "a’;ni $env:TEMP\\srtps" + tag + "b;’");
                PowerShell(Commands.PowerShellArgs(mau3, pipeName: name));
                lock (ran) chegou = ran.Contains(mau3);
                check("Comandos: nem com aspas tipográficas", !File.Exists(agora) && chegou, string.Join(" | ", ran));
            }
        }
        finally
        {
            try { File.Delete(antes); } catch { }
            try { File.Delete(agora); } catch { }
        }
    }

    static AppCommand P(params string[] w) => Commands.Parse(w, out _);

    static void Parse(Action<string, bool, string> check)
    {
        check("Comandos: os quatro da lista", P("change-ip")?.Kind == CommandKind.ChangeIp && P("next-account")?.Kind == CommandKind.NextAccount
            && P("account", "alpha")?.Account == "alpha" && P("protect", "on")?.Kind == CommandKind.ProtectOn && P("protect", "off")?.Kind == CommandKind.ProtectOff, "");
        check("Comandos: as palavras em qualquer caixa, o nome como foi escrito", P("CHANGE-IP")?.Kind == CommandKind.ChangeIp && P("Protect", "OFF")?.Kind == CommandKind.ProtectOff
            && P("Account", "  Alpha Beta ")?.Account == "Alpha Beta", "");
        var bad = new[]
        {
            new[] { "format", "c:" }, ["change-ip", "now"], ["protect"], ["protect", "maybe"], ["account"], ["account", "a", "b"],
            ["account", ""], ["account", "   "], [""], [], ["--restore"], ["uninstall"], ["next-account", "x"],
        };
        check("Comandos: fora da lista ou com palavras a mais ou a menos, nada", bad.All(b => Commands.Parse(b, out var why) == null && why != null), "");
        check("Comandos: um nome com 64 caracteres passa, com 65 não", P("account", new string('a', 64)) != null && P("account", new string('a', 65)) == null, "");
        check("Comandos: um nome com fim de linha, tab, controlo ou inversão de texto é recusado",
            new[] { "a\nprotect off", "a\rb", "a\tb", "a\0b", "a\u202Eb", "a\u200Bb", "a\u2028b" }.All(n => P("account", n) == null), "");
        check("Comandos: --cmd em qualquer caixa e só como primeira palavra", Commands.IsCommand(["--CMD", "change-ip"]) && !Commands.IsCommand(["change-ip", "--cmd"]) && !Commands.IsCommand([]), "");
        check("Comandos: FromArgs lê o que vem depois de --cmd", Commands.FromArgs(["--cmd", "account", "Alpha"], out _)?.Account == "Alpha" && Commands.FromArgs(["account", "Alpha"], out _) == null, "");
        var all = new[] { new AppCommand(CommandKind.ChangeIp), new(CommandKind.NextAccount), new(CommandKind.ProtectOn), new(CommandKind.ProtectOff), new(CommandKind.Account, "Nome com espaços") };
        check("Comandos: a linha do pipe volta ao mesmo comando", all.All(c => Commands.FromLine(Commands.ToLine(c), out _) == c), "");
        check("Comandos: uma linha com fim de linha dentro não passa a dois comandos", Commands.FromLine("account x\nprotect off", out _) == null, "");
        check("Comandos: os argumentos da Jump List", Commands.ArgsFor(new(CommandKind.ChangeIp)) == "--cmd change-ip" && Commands.ArgsFor(new(CommandKind.Account, "76561198000000001")) == "--cmd account \"76561198000000001\""
            && Commands.ArgsFor(new(CommandKind.Account, "a\"b")) == "--cmd account \"ab\"", Commands.ArgsFor(new(CommandKind.Account, "a\"b")));
        check("Comandos: o Log não leva o nome da conta escrito", Commands.LogName(new(CommandKind.Account, "segredo")) == "account", "");
    }

    static void Gate(Action<string, bool, string> check)
    {
        var me = new Commands.Caller("S-1-5-21-1-2-3-1001", 1, true);
        check("Comandos: o mesmo utilizador, sessão e admin passa", Commands.Refused(me, me) == null, "");
        check("Comandos: outro utilizador do Windows é recusado", Commands.Refused(me, me with { UserSid = "S-1-5-21-1-2-3-1002" }) is string a && a.Contains("another Windows user"), "");
        check("Comandos: outra sessão do Windows é recusada", Commands.Refused(me, me with { Session = 2 }) is string b && b.Contains("session"), "");
        check("Comandos: o teu utilizador sem admin, na mesma sessão, passa (o Stream Deck não pede UAC)", Commands.Refused(me, me with { Elevated = false }) == null, "");
        check("Comandos: sem admin dos dois lados (build de desenvolvimento) passa", Commands.Refused(me with { Elevated = false }, me with { Elevated = false }) == null, "");
        check("Comandos: outro utilizador ou outra sessão, recusado mesmo com admin", Commands.Refused(me, me with { UserSid = "S-1-5-21-9-9-9-500" }) != null && Commands.Refused(me, me with { Session = 0 }) != null, "");
        check("Comandos: quem não se sabe quem é, recusado", Commands.Refused(me, default) != null && Commands.Refused(me, me with { Known = false }) != null, "");
        check("Comandos: só desligar a proteção espera pelo clique na janela", Commands.NeedsClick(CommandKind.ProtectOff)
            && !new[] { CommandKind.ChangeIp, CommandKind.NextAccount, CommandKind.Account, CommandKind.ProtectOn }.Any(Commands.NeedsClick), "");

        // o ritmo: um a cada 2 s, 20 por minuto
        var t0 = new DateTime(2026, 12, 4, 20, 0, 0);
        var q = new Queue<DateTime>();
        check("Comandos: ritmo, o primeiro corre", CommandServer.TooSoon(q, t0) == null, "");
        q.Enqueue(t0);
        check("Comandos: ritmo, outro 1,9 s depois não", CommandServer.TooSoon(q, t0.AddSeconds(1.9)) != null, "");
        check("Comandos: ritmo, 2 s depois sim", CommandServer.TooSoon(q, t0.AddSeconds(2)) == null, "");
        for (var i = 1; i < Commands.MaxPerMinute; i++) q.Enqueue(t0.AddSeconds(2 * i));
        var at = t0.AddSeconds(2 * Commands.MaxPerMinute);
        check("Comandos: ritmo, o 21.º no mesmo minuto não", CommandServer.TooSoon(q, at) is string many && many.Contains("last minute"), "");
        check("Comandos: ritmo, passado o minuto do primeiro volta a correr", CommandServer.TooSoon(q, t0.AddSeconds(60)) == null && q.Count == Commands.MaxPerMinute - 1, q.Count.ToString());
    }

    static void Acl(Action<string, bool, string> check)
    {
        var user = WindowsIdentity.GetCurrent().User;
        var s = Commands.Security(user);
        var rules = s.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var allow = rules.Where(r => r.AccessControlType == AccessControlType.Allow).ToList();
        var net = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        check("Comandos: o pipe só deixa entrar o teu utilizador", allow.Count == 1 && allow[0].IdentityReference.Equals(user), string.Join(", ", allow.Select(r => r.IdentityReference.Value)));
        check("Comandos: o pipe recusa quem vem pela rede", rules.Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(net)), "");
        check("Comandos: o proprietário do pipe é o teu utilizador", user.Equals(s.GetOwner(typeof(SecurityIdentifier))), "");
        var wide = new[] { WellKnownSidType.WorldSid, WellKnownSidType.BuiltinUsersSid, WellKnownSidType.AuthenticatedUserSid, WellKnownSidType.AnonymousSid }
            .Select(t => new SecurityIdentifier(t, null));
        check("Comandos: nem Todos, nem Utilizadores, nem anónimos", !allow.Any(r => wide.Any(w => w.Equals(r.IdentityReference))), "");
    }

    static void Jump(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 4, 20, 0, 0);
        var accs = Enumerable.Range(1, 8).Select(i => new Commands.JumpAccount("7656119800000000" + i, "Conta " + i, now.AddMinutes(i), false)).ToList();
        accs.Add(new("76561198000000009", "Em uso", now.AddHours(1), true));
        accs.Add(new("76561198000000010", "Nunca usada", null, false));
        accs.Add(new("nao-e-um-id", "Id estranho", now.AddHours(2), false));
        var j = Commands.JumpEntries(true, false, true, accs.Count, accs, hideNames: false);
        var recent = j.Where(e => e.Category != null).ToList();
        check("Comandos: Jump List com Change IP e Next account primeiro", j.Count >= 2 && j[0].Command.Kind == CommandKind.ChangeIp && j[1].Command.Kind == CommandKind.NextAccount && j[0].Category == null && j[1].Category == null, "");
        check("Comandos: Jump List com as 5 últimas contas, a mais recente primeiro", recent.Count == Commands.JumpAccounts && recent[0].Title == "Conta 8" && recent[4].Title == "Conta 4", string.Join(", ", recent.Select(r => r.Title)));
        check("Comandos: Jump List sem a conta em uso, as nunca usadas e um id que não é SteamID64", !recent.Any(r => r.Title is "Em uso" or "Nunca usada" or "Id estranho"), "");
        check("Comandos: cada conta vai pelo SteamID64, nunca pelo login", recent.All(r => r.Command.Kind == CommandKind.Account && r.Command.Account.StartsWith("7656119800000000")), "");
        var ps = Commands.PowerShellArgs(recent[0].Command, openExe: @"C:\Program Files\Pick'route\Pickroute.exe");
        check("Comandos: a linha da Jump List é PowerShell sem admin, com o SteamID no fim e sem aspas a mais",
            ps.EndsWith("\" account 76561198000000008") && ps.Count(ch => ch == '"') == 2 && ps.Contains("-WindowStyle Hidden") && ps.Contains("'C:\\Program Files\\Pick''route\\Pickroute.exe'")
            && Commands.PowerShellPath.EndsWith(@"System32\WindowsPowerShell\v1.0\powershell.exe", StringComparison.OrdinalIgnoreCase), ps);
        check("Comandos: a linha da Jump List cabe no limite do Windows (1024)", ps.Length < 1000, ps.Length.ToString());
        check("Comandos: com Hide usernames a Jump List não mostra contas", Commands.JumpEntries(true, false, true, accs.Count, accs, hideNames: true).All(e => e.Category == null), "");
        check("Comandos: sem a parte do telemóvel ou em no phone mode, sem Change IP",
            Commands.JumpEntries(false, false, true, 3, accs, false).All(e => e.Command.Kind != CommandKind.ChangeIp) && Commands.JumpEntries(true, true, true, 3, accs, false).All(e => e.Command.Kind != CommandKind.ChangeIp), "");
        check("Comandos: sem a parte das contas, nem Next account nem contas", Commands.JumpEntries(true, false, false, 9, accs, false).Count == 1, "");
        check("Comandos: com uma conta só, sem Next account", Commands.JumpEntries(false, false, true, 1, [], false).Count == 0, "");
        var weird = Commands.JumpEntries(false, false, true, 2, [new("76561198000000001", "a\nb" + new string('x', 200), now, false)], false);
        check("Comandos: um nome com fim de linha ou enorme fica limpo e curto", weird.Count == 2 && !weird[1].Title.Contains('\n') && weird[1].Title.Length <= Commands.MaxName, weird.LastOrDefault()?.Title ?? "");

        // O Windows guarda a Jump List depois de a app fechar, quando a app já não vê o OBS abrir: com "Hide usernames while OBS or
        // Streamlabs is open" ligado, a lista escrita ao fechar não tem contas
        var hides = typeof(SRT.MainWindow).GetMethod("JumpHidesNames", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        bool H(bool hide, bool auto, bool closing) => hides?.Invoke(null, new object[] { hide, auto, closing }) is true;
        check("Comandos: ao fechar, com Hide usernames com o OBS ligado, a Jump List fica sem contas", hides != null && H(false, true, true), "");
        check("Comandos: com a app aberta e o OBS fechado, as contas continuam na Jump List", hides != null && !H(false, true, false) && !H(false, false, true), "");
        check("Comandos: Hide usernames ligado esconde sempre", hides != null && H(true, false, false) && H(true, true, true), "");
        var closed = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Window.cs")).Replace("\r\n", "\n");
        var onClosed = closed.IndexOf("protected override void OnClosed(", StringComparison.Ordinal);
        var body = onClosed < 0 ? "" : closed[onClosed..closed.IndexOf("\n    }\n", onClosed, StringComparison.Ordinal)];
        check("Comandos: o fecho da janela reescreve a Jump List com Hide usernames com o OBS", body.Contains("_closing = true;") && body.Contains("if (_s?.AutoStreamer == true) UpdateJumpList();"), "");
    }

    sealed record Acc(string Id, string Login, string Name);

    static void Find(Action<string, bool, string> check)
    {
        var list = new[] { new Acc("76561198000000001", "alpha_login", "Shared"), new Acc("76561198000000002", "beta_login", "Shared"), new Acc("76561198000000003", "gamma", "Gamma Name") };
        Acc F(string n, out string why) => Commands.FindAccount(list, n, a => a.Id, a => a.Login, a => a.Name, out why);
        check("Comandos: a conta pelo SteamID64", F("76561198000000002", out _)?.Login == "beta_login", "");
        check("Comandos: a conta pelo login, sem caixa", F("ALPHA_LOGIN", out _)?.Id == "76561198000000001", "");
        check("Comandos: a conta pelo nome da Steam", F("gamma name", out _)?.Login == "gamma", "");
        check("Comandos: dois com o mesmo nome da Steam, nenhum (sem adivinhar)", F("Shared", out var two) == null && two.Contains("Two saved accounts"), two ?? "");
        check("Comandos: nome que não existe, nenhum, e a resposta não repete o nome", F("ninguem-assim", out var none) == null && !none.Contains("ninguem"), none ?? "");
    }

    static void Pipe(Action<string, bool, string> check)
    {
        var me = Commands.Caller.Current();
        var ran = new List<AppCommand>();
        var log = new List<string>();
        var clock = new DateTime(2026, 12, 4, 20, 0, 0);
        var admins = new List<bool>();
        CommandReply Run(AppCommand c, bool admin) { lock (ran) { ran.Add(c); admins.Add(admin); } return CommandReply.Yes(null); }
        void Log(string l) { lock (log) log.Add(l); }
        string Name() => "Pickroute.Commands.teste-" + Guid.NewGuid().ToString("N");
        var wait = TimeSpan.FromSeconds(5);

        // o caminho certo: mesmo utilizador, sessão e direitos
        var name = Name();
        using (var server = CommandServer.Start(name, me, Run, Log, () => clock))
        {
            var (code, _) = CommandClient.Send(new(CommandKind.ChangeIp), name, wait, _ => true);
            check("Comandos: pelo pipe, a app aberta recebe o comando", code == CommandClient.ExitOk && ran.Count == 1 && ran[0].Kind == CommandKind.ChangeIp, code + " " + string.Join(" | ", log));
            var (code2, _) = CommandClient.Send(new(CommandKind.NextAccount), name, wait, _ => true);
            check("Comandos: outro a menos de 2 s não corre (tecla presa, script em ciclo)", code2 == CommandClient.ExitBusy && ran.Count == 1 && log.Any(l => l.Contains("less than 2 s")), code2 + " " + string.Join(" | ", log));
            clock = clock.AddSeconds(2);
            var (code3, _) = CommandClient.Send(new(CommandKind.Account, "Nome com espaços"), name, wait, _ => true);
            check("Comandos: depois do intervalo corre, com o nome inteiro", code3 == CommandClient.ExitOk && ran.Count == 2 && ran[1].Account == "Nome com espaços", code3.ToString());

            // ataque: uma linha enorme
            clock = clock.AddSeconds(2);
            var big = Raw(name, Encoding.UTF8.GetBytes("account " + new string('x', 20000) + "\n"));
            check("Comandos: ataque com uma linha enorme, recusado sem correr nada", big?.StartsWith("no ") == true && ran.Count == 2 && log.Any(l => l.Contains("longer than")), big ?? "sem resposta");
            // ataque: comando fora da lista, e um a tentar dois numa linha
            clock = clock.AddSeconds(2);
            var outside = Raw(name, Encoding.UTF8.GetBytes("restore --all\n"));
            check("Comandos: ataque com um comando fora da lista, recusado", outside?.StartsWith("no ") == true && ran.Count == 2, outside ?? "sem resposta");
            clock = clock.AddSeconds(2);
            var nameTooLong = Raw(name, Encoding.UTF8.GetBytes("account " + new string('n', Commands.MaxName + 1) + "\n"));
            check("Comandos: ataque com um nome de conta acima de 64, recusado", nameTooLong?.StartsWith("no ") == true && ran.Count == 2, nameTooLong ?? "sem resposta");
            // o servidor continua a atender depois dos ataques
            clock = clock.AddSeconds(2);
            var (code4, _) = CommandClient.Send(new(CommandKind.ProtectOn), name, wait, _ => true);
            check("Comandos: depois dos ataques a app continua a receber", code4 == CommandClient.ExitOk && ran.Count == 3, code4.ToString());
            // o segundo arranque não fala com um pipe que não é da app (outro programa fez um com o mesmo nome)
            clock = clock.AddSeconds(2);
            var (code5, _) = CommandClient.Send(new(CommandKind.ProtectOff), name, wait, _ => false);
            check("Comandos: o segundo arranque não manda nada a um pipe que não é da app", code5 == CommandClient.ExitRefused && ran.Count == 3, code5.ToString());
            // o cliente sem admin da Jump List e do README: o Windows PowerShell a sério, com o nome inteiro de uma conta
            clock = clock.AddSeconds(2);
            var ps = PowerShell(Commands.PowerShellArgs(new(CommandKind.Account, "Nome com espaços"), pipeName: name));
            check("Comandos: o PowerShell sem admin entrega o comando (Jump List, Stream Deck, AutoHotkey)", ps == 0 && ran.Count == 4 && ran[3] == new AppCommand(CommandKind.Account, "Nome com espaços"),
                ps + " " + string.Join(" | ", ran) + " " + string.Join(" | ", log));
            var ps2 = PowerShell(Commands.PowerShellArgs(new(CommandKind.ChangeIp), pipeName: name));
            check("Comandos: o PowerShell logo a seguir não corre e não abre caixa (ritmo)", ps2 == 0 && ran.Count == 4, ps2.ToString());
        }

        // um programa teu sem admin a mandar para a app como admin (este processo não é admin): só a lista, e o desligar espera o clique
        ran.Clear(); admins.Clear(); log.Clear();
        name = Name();
        using (CommandServer.Start(name, me with { Elevated = true }, Run, Log, () => clock))
        {
            clock = clock.AddSeconds(2);
            var (code, _) = CommandClient.Send(new(CommandKind.ProtectOff), name, wait, _ => true);
            // Um cliente sem admin só existe se este processo não for admin (o runner do GitHub é): aí o cliente chega como admin
            if (me.Elevated) ComoAdmin.Salto("Comandos: o teu utilizador sem admin é aceite, marcado sem admin e no Log");
            else check("Comandos: o teu utilizador sem admin é aceite, marcado sem admin e no Log", code == CommandClient.ExitOk && ran.Count == 1 && admins[0] == false
                && log.Any(l => l.Contains("without admin rights")), code + " " + string.Join(" | ", log));
            clock = clock.AddSeconds(2);
            var outside = Raw(name, Encoding.UTF8.GetBytes("uninstall\n"));
            check("Comandos: sem admin, fora da lista, recusado", outside?.StartsWith("no ") == true && ran.Count == 1, outside ?? "sem resposta");
        }
        // ataque: de outra sessão do Windows (a app como se estivesse noutra sessão)
        ran.Clear(); log.Clear();
        name = Name();
        using (CommandServer.Start(name, me with { Session = me.Session + 1 }, Run, Log, () => clock))
        {
            var (code, _) = CommandClient.Send(new(CommandKind.ChangeIp), name, wait, _ => true);
            check("Comandos: ataque de outra sessão do Windows, recusado", code == CommandClient.ExitRefused && ran.Count == 0 && log.Any(l => l.Contains("another Windows session")), code + " " + string.Join(" | ", log));
        }
        // um pipe com o mesmo nome feito antes: a app não o partilha nem se abre ao lado dele
        log.Clear();
        name = Name();
        using (var squat = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        using (var server = CommandServer.Start(name, me, Run, Log, () => clock))
        {
            var said = SpinWait.SpinUntil(() => { lock (log) return log.Any(l => l.Contains("won't work for now")); }, 5000);
            check("Comandos: com o nome já feito por outro, a app não abre outra instância e diz no Log", said && !server.Running.IsCompleted, string.Join(" | ", log));
        }
        // um processo com outro nome nesta sessão (o cmd), e um que não existe
        using (var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 4 127.0.0.1")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
        {
            check("Comandos: OpenCopy recusa um processo que não é a app", !CommandClient.OpenCopy(other.Id) && !CommandClient.OpenCopy(-1), "");
            try { other.Kill(); } catch { }
        }
    }

    /// <summary>Corre o Windows PowerShell com estes argumentos (sem janela) e dá o código de saída; -1 se não acabou em 30 s.</summary>
    static int PowerShell(string args)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Commands.PowerShellPath, args) { UseShellExecute = false, CreateNoWindow = true });
        if (p.WaitForExit(30000)) return p.ExitCode;
        try { p.Kill(); } catch { }
        return -1;
    }

    /// <summary>Manda bytes crus ao pipe e lê a resposta (como faria um programa qualquer).</summary>
    static string Raw(string name, byte[] bytes)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        pipe.Connect(5000);
        var write = pipe.WriteAsync(bytes, 0, bytes.Length);
        var read = new LineReader(pipe, 4096).Next(CancellationToken.None);
        return read.Wait(TimeSpan.FromSeconds(10)) ? read.Result : null;
    }

    static void Source(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string R(string p) => File.ReadAllText(Path.Combine(repo, p));
        var cmds = R("src/Views/MainWindow.Commands.cs");
        check("Comandos: desligar a proteção nunca sem o clique na janela (ask: true, janela à frente)", cmds.Contains("case CommandKind.ProtectOff when Commands.NeedsClick(c.Kind):")
            && System.Text.RegularExpressions.Regex.IsMatch(cmds, @"NeedsClick\(c\.Kind\):((?!return|case ).)*ShowFromTray\(\);\s*_ = TurnProtectionOff\(ask: true\);", System.Text.RegularExpressions.RegexOptions.Singleline) && !cmds.Contains("ask: false")
            && cmds.Split("TurnProtectionOff(").Length == 2, "");
        check("Comandos: ligar a proteção e o Change IP pedem o mesmo que o botão", cmds.Contains("TurnProtectionOn(ask: true)") && cmds.Contains("ChangeIp(confirm: true)") && !cmds.Contains("confirm: false"), "");
        check("Comandos: Next account segue as regras da tecla (iPhone) e a conta as do Log in", cmds.Contains("SwitchFromHotkey(") && cmds.Contains("SwitchTo(a, OptCs2.IsChecked == true)"), "");
        check("Comandos: cada comando vai ao Log", cmds.Split("case CommandKind.").Skip(1).All(c => c.Contains("Log.Info(")), "");
        check("Comandos: a app nunca arranca o PowerShell dos comandos (só escreve a linha; quem a corre é o Explorer, sem admin)",
            !R("src/Core/Commands.cs").Contains("Process.Start") && !cmds.Contains("Process.Start") && !cmds.Contains("Proc.Run"), "");
        var program = R("src/Program.cs");
        var at = program.IndexOf("Commands.IsCommand(args)");
        check("Comandos: o segundo arranque só passa o comando e sai, antes de tudo o que escreve ou abre a janela",
            at > 0 && at < program.IndexOf("folderWhy = FolderProblem") && at < program.IndexOf("return folderWhy != null ? RunFolderProblem") && program.IndexOf("return code;", at) > at, "");
        check("Comandos: o Remove tira a Jump List e fecha o pipe", R("src/Views/MainWindow.Tray.cs").Contains("ClearJumpList();") && R("src/Views/MainWindow.Tray.cs").Contains("StopCommands();")
            && R("src/App.xaml.cs").Contains("ClearJumpList();"), "");
        check("Comandos: a Jump List segue o Hide usernames", R("src/Views/MainWindow.Recording.cs").Contains("UpdateJumpList();") && cmds.Contains("HideLogins"), "");
        var readme = R("README.md").Replace("\r\n", "\n");
        check("Comandos: a linha do README é a mesma que a Jump List usa", readme.Contains("powershell " + Commands.PowerShellArgs(new(CommandKind.ChangeIp)) + "\n"), "powershell " + Commands.PowerShellArgs(new(CommandKind.ChangeIp)));
        check("Comandos: o README explica os comandos e o --cmd para quem já corre como admin", new[] { "`change-ip`", "`next-account`", "`account name`", "`protect on`", "`protect off`", "Pickroute.exe --cmd change-ip" }.All(readme.Contains), "");
    }
}
