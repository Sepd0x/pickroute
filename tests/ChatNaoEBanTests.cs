#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 1.2: o chat, uma mensagem de plugin ou o nome de um jogador não fazem um ban. Um código do motor só conta na linha que o próprio
// motor escreve (o canal logo a seguir à hora, as palavras dele, o código logo a seguir), e só esse código põe o servidor na
// firewall. O "Connected to" do chat não muda o servidor, um nome com "you are banned" não faz de um voto um ban, e o motivo de um
// kick chega ao aviso e ao Log curto e sem caracteres que virem o texto.
static class ChatNaoEBanTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    const string T = "12/04 21:00:10 ";
    const string Srv = "203.0.113.20:27015";
    const string Other = "198.51.100.6:27015";

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    static string Phase(string code) =>
        T + $"[Client] Disconnection during connection phase. Sign-on state: 6 (SIGNONSTATE_FULL). Disconnect reason: NETWORK_DISCONNECT_{code}.";

    static (DisconnectTracker K, Disconnect? D) Run(params string[] lines)
    {
        var k = new DisconnectTracker();
        var at = new DateTime(2026, 12, 4, 21, 0, 0);
        foreach (var l in lines) { k.Feed(l, at); at = at.AddSeconds(5); }
        return (k, k.Take(at));
    }

    public static void Run(CheckFn check)
    {
        CodigosDoMotor(check);
        LigacaoDoChat(check);
        NomesNaoSaoPistas(check);
        MotivoLimpo(check);
    }

    // A2: um código do motor no chat, numa mensagem de plugin ou num nome não é ban, e nunca chega à firewall
    static void CodigosDoMotor(CheckFn check)
    {
        var fake = new[]
        {
            T + "[VIP] Bob: NETWORK_DISCONNECT_KICKBANADDED",
            T + "★ Bob : NETWORK_DISCONNECT_REJECT_BANNED",
            T + "NETWORK_DISCONNECT_KICKBANADDED connected.",
            T + "[Welcome] NETWORK_DISCONNECT_KICKBANADDED has joined the game",
            // Um jogador chamado "Disconnect" ou "[Client] Disconnect reason" num plugin que escreve "nome: texto" sem tags
            T + "Disconnect: NETWORK_DISCONNECT_KICKBANADDED",
            T + "[Client] Disconnect reason: NETWORK_DISCONNECT_KICKBANADDED",
            // Um código depois das palavras do motor, com mais texto à frente, não é o motor
            T + "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKBANADDED lol",
            T + "[Client] Disconnected from server: Bob says NETWORK_DISCONNECT_KICKBANADDED",
            T + "[VIP] Bob: [Client] Disconnected from server: NETWORK_DISCONNECT_KICKBANADDED",
        };
        foreach (var l in fake)
            check("Chat não é ban: " + l[T.Length..], Cs2Console.Classify(l) == KickKind.None && !Cs2Console.IsBanCode(l) && Cs2Console.EngineCode(l) == null,
                Cs2Console.Classify(l).ToString());

        var variants = new[] { "KICKED_COMPETITIVECOOLDOWN", "STEAM_LOGGED_IN_ELSEWHERE", "KICKED_NOSTEAMLOGIN", "STEAM_LOGON", "KICKED_VOTEDOFF", "TIMEDOUT" };
        foreach (var c in variants)
        {
            var l = T + "[VIP] Bob: NETWORK_DISCONNECT_" + c;
            check("Chat não é código: " + c, Cs2Console.Classify(l) == KickKind.None && !Cs2Console.IsCooldown(l) && !Cs2Console.LoggedInElsewhere(l)
                && !Cs2Console.IsNoSteamLogon(l), Cs2Console.Classify(l).ToString());
        }
        check("Chat não é No Steam logon (também sem código)", !Cs2Console.IsNoSteamLogon(T + "[VIP] Bob: no steam logon lol")
            && !Cs2Console.IsNoSteamLogon(T + "Bob: NOSTEAMLOGIN"));
        check("Palavras de ban fora de uma linha do motor não são ban", Cs2Console.Classify(T + "[VIP] Bob: disconnected and banned lol") == KickKind.None
            && Cs2Console.Classify(T + "Disconnect: You have been banned from this server.") == KickKind.None);

        // As linhas reais do motor continuam a contar, em todos os canais
        var real = new[]
        {
            T + "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKBANADDED",
            T + "[Client] Disconnecting from server: NETWORK_DISCONNECT_REJECT_BANNED",
            Phase("KICKBANADDED"),
            T + "[Networking] Netchan 'server' closed unexpectedly: NETWORK_DISCONNECT_STEAM_BANNED",
            T + "[SteamNetSockets] [#3363449582 UDP steamid:(hidden):27005 'server'] closed by peer (2006): NETWORK_DISCONNECT_STEAM_BANNED",
            T + "[NetSteamConn] Steam Net connection #3363449582 UDP steamid:(hidden):27005 'server' closed by peer, reason 2006: NETWORK_DISCONNECT_BANADDED",
            T + $"[NetSteamConn] Closing Steam Net Connection on socket 'client' to {Srv}, handle #557194791 (2055 NETWORK_DISCONNECT_KICKBANADDED)",
        };
        foreach (var l in real)
            check("Motor continua ban: " + l[T.Length..Math.Min(l.Length, T.Length + 60)], Cs2Console.Classify(l) == KickKind.Ban && Cs2Console.IsBanCode(l),
                Cs2Console.Classify(l).ToString());
        check("Motor: os outros códigos continuam no sítio deles", Cs2Console.IsCooldown(Phase("KICKED_COMPETITIVECOOLDOWN"))
            && Cs2Console.LoggedInElsewhere(Phase("STEAM_LOGGED_IN_ELSEWHERE")) && Cs2Console.IsNoSteamLogon(Phase("KICKED_NOSTEAMLOGIN"))
            && Cs2Console.Classify(Phase("KICKED_VOTEDOFF")) == KickKind.Kick && Cs2Console.Classify(Phase("TIMEDOUT")) == KickKind.NoAnswer);
        check("Motor: o servidor local do próprio jogo nunca é kick nem ban",
            Cs2Console.Classify(T + "[Server] Disconnect client 'x' from server: NETWORK_DISCONNECT_KICKBANADDED") == KickKind.None
            && !Cs2Console.IsBanCode(T + "[Server] Disconnect client 'x' from server: NETWORK_DISCONNECT_KICKBANADDED")
            && Cs2Console.Classify(T + "[Server] Disconnect client 'x' from server: NETWORK_DISCONNECT_SHUTDOWN (Server shutdown)") == KickKind.Quit);
        // As formas curtas sem canal (do Source 1) não são do CS2: no console.log real todas as linhas do motor têm o canal
        check("Forma curta sem canal já não conta", Cs2Console.Classify("Disconnect: NETWORK_DISCONNECT_KICKBANADDED") == KickKind.None
            && Cs2Console.Classify("Connection rejected by server: NETWORK_DISCONNECT_REJECT_BANNED") == KickKind.None);

        // No seguimento: o chat a meio de um jogo não dá nada; o ban real a seguir dá, com o código
        var (_, nada) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[VIP] Bob: NETWORK_DISCONNECT_KICKBANADDED", T + "★ Bob : NETWORK_DISCONNECT_REJECT_BANNED");
        check("Seguimento: o chat não dá desconexão nenhuma", nada == null, nada?.Kind.ToString() ?? "");
        var (_, ban) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[VIP] Bob: NETWORK_DISCONNECT_KICKBANADDED", Phase("KICKBANADDED"));
        check("Seguimento: o ban real dá ban com o código", ban is { Kind: KickKind.Ban, BanCode: true, Server: Srv }, ban?.Kind + " " + ban?.BanCode);

        // A firewall: só com o código do motor
        check("Firewall: ban com o código do motor leva o IP", MainWindow.BanMarkIp(ban!, "192.0.2.10") == "192.0.2.10");
        var (_, dito) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[AdminPlus] Your IP address has been banned from this server.",
            T + "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED");
        check("Firewall: um ban só dito numa mensagem marca a conta mas não leva o IP", dito is { Kind: KickKind.Ban, BanCode: false }
            && MainWindow.BanMarkIp(dito, "192.0.2.10") == null, dito?.Kind + " " + dito?.BanCode);
        check("Firewall: sem desconexão, sem IP", MainWindow.BanMarkIp(null!, "192.0.2.10") == null);
        var kick = Src("Views/MainWindow.Kick.cs");
        check("Firewall: todas as marcas da consola passam pelo BanMarkIp", !kick.Contains("d.Minutes, ServersSeeIp())")
            && System.Text.RegularExpressions.Regex.Matches(kick, @"BanMarkIp\(d, ServersSeeIp\(\)\)").Count == 4);
    }

    // A1: o "Connected to" do chat não muda o servidor
    static void LigacaoDoChat(CheckFn check)
    {
        foreach (var l in new[] { $"[ALL] Bob: Connected to '{Other}'", $"[VIP] Bob: CL:  Connected to '{Other}'", $"Bob: Connected to '{Other}'",
                     "[ALL] Bob: Connected to '=[A:1:1:1]'", "[VIP] Bob: [Client] CL:  Connected to '=[A:1:1:1]'", $"[Client] CL:  Connected to '{Other}' lol" })
            check("Ligação do chat não conta: " + l, !Cs2Console.IsConnectLine(T + l) && !Cs2Console.IsJoin(T + l) && Cs2Console.ConnectedServer(T + l) == null
                && !Cs2Console.IsValveServer(T + l) && !Cs2Console.IsMenu(T + l));
        check("Ligação real conta", Cs2Console.IsJoin(T + $"[Client] CL:  Connected to '{Srv}'") && Cs2Console.ConnectedServer(T + $"[Client] CL:  Connected to '{Srv}'") == Srv
            && Cs2Console.IsValveServer(T + "[Client] CL:  Connected to '=[A:1:1658008576:52830]'") && Cs2Console.IsMenu(T + "[Client] CL:  Connected to 'loopback:1'"));

        var k = new DisconnectTracker();
        var at = DateTime.Now;
        k.Feed(T + $"[Client] CL:  Connected to '{Srv}'", at);
        k.Feed(T + $"[ALL] Bob: Connected to '{Other}'", at);
        k.Feed(T + $"[VIP] Bob: CL:  Connected to '{Other}'", at);
        check("Seguimento: o chat não muda o servidor", k.Server == Srv, k.Server ?? "null");
        k.Feed(T + "[VIP] Bob: Connected to '=[A:1:1:1]'", at);
        check("Seguimento: o chat não faz parecer um servidor da Valve", !k.OnValve && k.Server == Srv);
        k.Feed(Phase("KICKBANADDED"), at);
        var d = k.Take(at);
        check("Seguimento: o ban a seguir fica no servidor certo", d is { Kind: KickKind.Ban, Server: Srv }, d?.Server ?? "null");

        var w = new JoinWatch();
        check("Joined: o chat não dispara", w.Feed(T + $"[VIP] Bob: CL:  Connected to '{Other}'") == null && w.Feed(T + $"[ALL] Bob: Connected to '{Other}'") == null);
    }

    // A3: o nome de um jogador numa mensagem do servidor não vira pista de ban; um voto nunca vira ban
    static void NomesNaoSaoPistas(CheckFn check)
    {
        var (_, voto) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[Welcome] you are banned for 52 weeks connected", Phase("KICKED_VOTEDOFF"));
        check("Pista: kick por voto depois de um nome com \"banned\" fica kick", voto is { Kind: KickKind.Kick, Minutes: null }, voto?.Kind + " " + voto?.Minutes);
        var (_, votoTexto) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "You are banned for 52 weeks", Phase("KICKED_VOTEDOFF"));
        check("Pista: um voto nunca vira ban, nem com a frase toda", votoTexto is { Kind: KickKind.Kick }, votoTexto?.Kind.ToString() ?? "null");
        var (_, admin) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[Welcome] you are banned for 52 weeks connected", Phase("KICKED"));
        check("Pista: um aviso de entrada com o nome não faz de um kick um ban", admin is { Kind: KickKind.Kick }, admin?.Kind.ToString() ?? "null");
        var (_, chat) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[VIP] Bob: you are banned forever", Phase("KICKED"));
        check("Pista: o chat atrás das tags de um plugin não faz de um kick um ban", chat is { Kind: KickKind.Kick }, chat?.Kind.ToString() ?? "null");
        var (_, vpn) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[Welcome] VPN detected connected", Phase("KICKED"));
        check("Pista: um nome \"VPN detected\" num aviso de entrada não é bloqueio de VPN", vpn is { Kind: KickKind.Kick }, vpn?.Kind.ToString() ?? "null");

        check("Pista: \"Player your account was banned\" é de outro", Cs2Console.HintOf(T + "Player your account was banned for 52 weeks") == null);
        check("Pista: \"Your account was banned\" continua a ser tua", Cs2Console.HintOf(T + "Your account was banned for 52 weeks") is { Ban: true, Minutes: 52 * 7 * 24 * 60 });
        check("Pista: com um sinal à frente da mensagem continua a ser tua", Cs2Console.HintOf(T + "[CSS] » You have been banned for cheating for 60 minutes by Console!") is { Ban: true, Minutes: 60 });
        var (_, real) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[CSS] You have been banned for cheating for 60 minutes by Console!", Phase("KICKED"));
        check("Pista: a mensagem real do plugin de admin antes do KICKED continua a dar ban de 60 min", real is { Kind: KickKind.Ban, Minutes: 60 }, real?.Kind + " " + real?.Minutes);
        var (_, vpnReal) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "[AntiVPN] VPN/Proxy detected! Disconnecting...", Phase("KICKED"));
        check("Pista: o aviso real de VPN continua a contar", vpnReal is { Kind: KickKind.Vpn }, vpnReal?.Kind.ToString() ?? "null");
    }

    // A4: o motivo do kick vem do servidor: curto, numa linha, sem caracteres que virem ou escondam o texto
    static void MotivoLimpo(CheckFn check)
    {
        const char Rlo = '\u202E', Rlm = '\u200F', Lri = '\u2066', Fsi = '\u2068';
        var longo = Cs2Console.HintOf(T + "You were kicked for " + new string('A', 400_000));
        check("Motivo: 400 000 caracteres ficam no limite", longo?.Reason is string r && r.Length <= Cs2Console.MaxReason + 20 && r.EndsWith('…'), longo?.Reason?.Length.ToString() ?? "null");
        var virado = Cs2Console.HintOf(T + "You were kicked for " + Rlo + "exe.nepo" + Rlm + Lri + " now");
        check("Motivo: U+202E e as marcas de direção saem", virado?.Reason is string v && !v.Any(c => c is Rlo or Rlm or Lri), virado?.Reason ?? "null");
        var (_, d) = Run(T + $"[Client] CL:  Connected to '{Srv}'", T + "You were kicked for " + Rlo + new string('B', 5000), Phase("KICKED"));
        check("Motivo: chega ao aviso e ao Log curto e limpo", d is { Kind: KickKind.Kick } && d.ReasonInBracketsEn.Length <= Cs2Console.MaxReason + 30
            && !d.ReasonInBracketsEn.Contains(Rlo) && !d.ReasonInBrackets.Contains(Rlo), d?.ReasonInBracketsEn.Length.ToString() ?? "null");

        check("Limpar: uma linha só", Cs2Console.CleanText("a\r\nb\tc\u2028d", 50) == "a b c d");
        check("Limpar: as letras de etiqueta invisíveis e o espaço de largura zero saem", Cs2Console.CleanText("x\U000E0073" + Fsi + "\u200By", 50) == "xy");
        var emoji = Cs2Console.CleanText(new string('a', 8) + "\U0001F600\U0001F600", 10);
        check("Limpar: nunca corta um carácter ao meio", emoji == new string('a', 8) + "…" && !emoji.Any(char.IsSurrogate), emoji);
        check("Limpar: texto curto fica igual, também em árabe", Cs2Console.CleanText("\u0637\u0631\u062F", 10) == "\u0637\u0631\u062F" && Cs2Console.CleanText("", 10) == "");
        check("Log: as linhas da consola passam pela limpeza", Src("Views/MainWindow.Kick.cs").Contains("static string Cut(string line) => Cs2Console.CleanText(line, 220);"));
    }
}
