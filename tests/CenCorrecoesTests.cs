using System.IO;
using SRT;
using SRT.Core;

// Small fixes found by walking real cases of the game and of the connection: the app opened in the middle of a match, the server CS2
// crashed on, another Windows user's game, the timeout left by the app's own Change IP, the PC asleep or the clock moving, and a map
// change counted as a join. One test per finding, with the console lines in order and with real times.
static class CenCorrecoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    const string Valve = "=[A:1:1658008576:52830]", Srv = "203.0.113.20:27015", Velho = "203.0.113.30:27015";
    static string L(string hora, string resto) => $"12/08 {hora} " + resto;
    static string Ligou(string hora, string para) => L(hora, $"[Client] CL:  Connected to '{para}'");
    static string Voto(string hora) => L(hora, "[Client] Disconnection during connection phase. Sign-on state: 6 (SIGNONSTATE_FULL). Disconnect reason: NETWORK_DISCONNECT_KICKED_VOTEDOFF.");

    public static void Run(Action<string, bool, string> check)
    {
        AppAbertaAMeio(check);
        CrashNoServidorCerto(check);
        OutrosJogosDestaSessao(check);
        TimeoutDepoisDaTroca(check);
        PcSuspensoERelogio(check);
        MudancaDeMapaNaoEEntrada(check);
    }

    // ---- 1. The app opened (or reopened by an update) in the middle of a Valve match

    static void AppAbertaAMeio(Action<string, bool, string> check)
    {
        var cs2 = new DateTime(2026, 12, 8, 21, 0, 0);
        var agora = new DateTime(2026, 12, 8, 21, 40, 0);
        var linhas = new[]
        {
            "12/07 23:10:00 [Client] CL:  Connected to '" + Velho + "'",   // yesterday's session, in the same file
            Ligou("21:00:20", "loopback:1"),
            Ligou("21:03:10", Valve),
            L("21:20:00", "[Client] Map: \"de_mirage\""),
        };
        var achou = Cs2Console.LastConnectSince(linhas, cs2, agora);
        check("Correções: app aberta a meio, o último Connected to desde o arranque do CS2 é a partida da Valve", achou == linhas[2], achou ?? "nada");

        var antes = new DisconnectTracker();
        antes.Feed(Voto("21:41:00"), agora);
        check("Correções: sem o ponto de partida, um voto numa partida da Valve parecia um kick (o erro)", antes.Take(agora) != null, "");

        var depois = new DisconnectTracker();
        depois.Feed(achou, agora);
        depois.Feed(Voto("21:41:00"), agora);
        check("Correções: com o ponto de partida, um voto numa partida da Valve fica em paz", depois.OnValve && depois.Take(agora) == null, "");

        check("Correções: um Connected to de antes do arranque do CS2 não conta", Cs2Console.LastConnectSince(linhas.Take(1), cs2, agora) == null, "");
        check("Correções: no menu, o menu ganha à partida anterior",
            Cs2Console.LastConnectSince(linhas.Append(Ligou("21:39:00", "loopback:1")), cs2, agora) is string m && Cs2Console.IsMenu(m), "");
        check("Correções: linhas sem hora não contam (não se sabe de que sessão são)",
            Cs2Console.LastConnectSince(new[] { $"[Client] CL:  Connected to '{Srv}'" }, cs2, agora) == null, "");

        var ano = Cs2Console.TimeOf("12/31 23:59:00 [Client] CL:  Connected to '" + Srv + "'", new DateTime(2027, 1, 1, 0, 10, 0));
        check("Correções: 12/31 lido a 1 de janeiro é do ano anterior", ano == new DateTime(2026, 12, 31, 23, 59, 0), ano?.ToString("s") ?? "nada");
        check("Correções: uma data que não existe não rebenta", Cs2Console.TimeOf("02/30 10:00:00 x", agora) == null, "");

        var tmp = Path.Combine(Path.GetTempPath(), "cen-corr-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            File.WriteAllText(tmp, "aaaa\n" + Ligou("21:03:10", Valve) + "\r\n" + "meia linha");
            var todas = ConsoleTail.LastLines(tmp);
            var cortadas = ConsoleTail.LastLines(tmp, 14 + Ligou("21:03:10", Valve).Length);
            check("Correções: LastLines lê as linhas inteiras e deixa a que se escreve", todas.Count == 2 && todas[1] == Ligou("21:03:10", Valve), string.Join("|", todas));
            check("Correções: LastLines deixa de fora a primeira linha cortada", cortadas.Count == 1 && cortadas[0] == Ligou("21:03:10", Valve), string.Join("|", cortadas));
            check("Correções: LastLines sem ficheiro dá nada", ConsoleTail.LastLines(tmp + ".nao").Count == 0, "");
        }
        finally { try { File.Delete(tmp); } catch { } }

        check("Correções: o tail não está a ler antes da primeira leitura", !new ConsoleTail().Reading(tmp), "");

        var kick = Src("Views", "MainWindow.Kick.cs");
        var i = kick.IndexOf("if (!_cs2Console.Reading(path)) CatchUpConsole(path);", StringComparison.Ordinal);
        var loop = kick.IndexOf("foreach (var line in _cs2Console.ReadNew(path))", StringComparison.Ordinal);
        check("Correções: a janela apanha onde o CS2 está antes da primeira leitura do console", i > 0 && loop > i, "");
        check("Correções: o ponto de partida só diz onde está (sem kicks, joins nem partidas das linhas velhas)",
            kick.Contains("_kicks.Feed(line, DateTime.Now);\n        _joinWatch.Feed(line);\n        _consoleServer = _kicks.Server;", StringComparison.Ordinal), "");
    }

    // ---- 2. CS2 crashes: the 5 min wait and "go back to the last server" only for the server it was on

    static void CrashNoServidorCerto(Action<string, bool, string> check)
    {
        var cs2 = new DateTime(2026, 12, 8, 21, 0, 0);
        var ontem = cs2.AddDays(-1);
        check("Correções: crash numa partida da Valve não nomeia um servidor da comunidade",
            MainWindow.CrashServer(null, true, Velho, ontem, cs2) == null && MainWindow.CrashServer(null, true, Velho, cs2.AddMinutes(5), cs2) == null, "");
        check("Correções: crash num servidor do console é esse servidor", MainWindow.CrashServer(Srv, false, Velho, cs2.AddMinutes(5), cs2) == Srv, "");
        check("Correções: crash sem console e sem join nesta sessão não nomeia o servidor de ontem", MainWindow.CrashServer(null, false, Velho, ontem, cs2) == null, "");
        check("Correções: crash sem console depois de um join da app nesta sessão é esse servidor", MainWindow.CrashServer(null, false, Velho, cs2.AddMinutes(5), cs2) == Velho, "");

        // Depois de um crash, outro servidor expulsou com "No Steam logon" 3 min depois: a app não promete que outro serve já
        var ate = new DateTime(2026, 12, 20, 20, 54, 0);
        check("Correções: depois de um crash a app diz a hora e que outros servidores também podem expulsar, e nunca que outro serve já",
            new[] { MainWindow.AfterCrashToast(ate), MainWindow.AfterCrashLog(Srv, ate) }.All(t => t.Contains("20:54") && t.Contains("No Steam logon") && (t.Contains("Any server may kick you") ||t.Contains("also ones you weren't on"))
                && !t.Contains("right away")) && MainWindow.AfterCrashLog(Srv, ate).Contains(Srv), MainWindow.AfterCrashToast(ate));
        check("Correções: o Rejoin depois de o CS2 fechar só volta ao servidor onde estava",
            MainWindow.RejoinTarget(AutoTrigger.Cs2Closed, null, Velho) == null && MainWindow.RejoinTarget(AutoTrigger.Cs2Closed, Srv, Velho) == Srv, "");
        check("Correções: os outros gatilhos continuam a usar o último servidor", MainWindow.RejoinTarget(AutoTrigger.Kicked, null, Velho) == Velho, "");

        var steam = Src("Views", "MainWindow.SteamWatch.cs");
        check("Correções: o crash usa o servidor onde o CS2 estava, não o último da app",
            steam.Contains("var on = CrashServer(_consoleServer, _kicks.OnValve, _s.LastServer, _s.LastServerAt, start);", StringComparison.Ordinal)
            && steam.Contains("Server = on });", StringComparison.Ordinal) && steam.Contains("_cs2CrashServer = on;", StringComparison.Ordinal)
            && !steam.Contains("_cs2CrashServer = _s.LastServer", StringComparison.Ordinal), "");
        var auto = Src("Views", "MainWindow.AutomationServer.cs");
        check("Correções: o plano e o passo Rejoin usam o mesmo alvo",
            auto.Split("BackTo(e) == null) return new(false, Loc.T(\"no server to rejoin\"));").Length == 3
            && !auto.Contains("case AutoCatalog.Rejoin:\n                return ListServer(e.Server ?? _s.LastServer)", StringComparison.Ordinal), "");
        check("Correções: o Test de uma automação de crash ainda mostra um servidor",
            Src("Views", "MainWindow.Automation.cs").Contains("Exit = t.Closes == CloseKind.Crash ? Cs2Exit.Crash : Cs2Exit.Normal, Server = _consoleServer ?? _s.LastServer },", StringComparison.Ordinal), "");
    }

    // ---- 3. Dota 2, Deadlock (and CS2 in the temporary regions) count in this Windows session only

    static void OutrosJogosDestaSessao(Action<string, bool, string> check)
    {
        var jogos = Src("Core", "Network", "RegionGames.cs");
        check("Correções: 'até fechar o jogo' não conta o jogo de outro utilizador do PC",
            !jogos.Contains("GetProcessesByName", StringComparison.Ordinal) && jogos.Contains("SessionProcesses.Any(", StringComparison.Ordinal), "");
        var janela = Src("Views", "MainWindow.RegionGames.cs");
        check("Correções: o preset ao abrir o Dota 2 ou o Deadlock não vem do jogo de outro utilizador",
            !janela.Contains("Process.GetProcessesByName", StringComparison.Ordinal) && janela.Contains("SessionProcesses.Named(", StringComparison.Ordinal), "");
    }

    // ---- 4. The timeout the app's own Change IP leaves behind

    static void TimeoutDepoisDaTroca(Action<string, bool, string> check)
    {
        var joined = new DateTime(2026, 12, 8, 21, 0, 0);
        var start = joined.AddMinutes(12);
        var end = start.AddSeconds(19);
        check("Correções: o timeout 12 s depois do fim da troca de IP é da troca, não da ligação",
            MainWindow.LostToOwnChange(start, end, joined, end.AddSeconds(12)), "");
        check("Correções: depois de entrar outra vez num servidor, um timeout já é da ligação",
            !MainWindow.LostToOwnChange(start, end, end.AddSeconds(30), end.AddMinutes(1)), "");
        check("Correções: muito depois da troca, um timeout já é da ligação",
            !MainWindow.LostToOwnChange(start, end, joined, end + MainWindow.LostToChangeFor + TimeSpan.FromSeconds(1)), "");
        check("Correções: sem troca, ou com o relógio para trás, não é da troca",
            !MainWindow.LostToOwnChange(null, null, joined, end) && !MainWindow.LostToOwnChange(start, end, joined, end.AddMinutes(-5)), "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("Correções: o timeout depois da troca não diz \"that's the connection\" nem dispara Connection lost",
            kick.Contains("LostToOwnChange(_ipChangeStartAt, _ipChangeEndAt, _joinedAt, DateTime.Now)", StringComparison.Ordinal)
            && phone.Contains("(_ipChangeStartAt, _ipChangeEndAt) = (DateTime.Now, null);", StringComparison.Ordinal)
            && phone.Contains("_ipChangeEndAt = DateTime.Now;", StringComparison.Ordinal), "");
    }

    // ---- 5. The PC asleep and the clock moving in the middle of a match

    static GameSnapshot S(int round = 5) => new("de_mirage", "competitive", MatchPhase.Live, round, 2, 2, RoundPhase.Live, null);

    static void PcSuspensoERelogio(Action<string, bool, string> check)
    {
        var at = DateTime.UtcNow.Date.AddDays(-1).AddHours(21);
        var m = new MatchTracker();
        m.Feed(S(), at);
        for (var s = 1; s <= 20; s++) m.Tick(at.AddSeconds(s), true);
        var acordou = m.Tick(at.AddMinutes(10).AddSeconds(20), true);
        check("Correções: o PC a acordar de 10 min a dormir não acaba a partida como \"CS2 stopped sending\"",
            acordou.Count == 0 && m.InMatch, string.Join(",", acordou.Select(e => e.Why)));
        for (var s = 21; s <= 120; s++) { var e = m.Tick(at.AddMinutes(10).AddSeconds(s), true); if (e.Count > 0) { acordou = e; break; } }
        check("Correções: o CS2 calado 90 s depois de o PC acordar continua a acabar a partida",
            acordou is [{ Why: "CS2 stopped sending" }] && !m.InMatch, string.Join(",", acordou.Select(e => e.Why)));

        var f = new MatchTracker();
        f.Feed(S(), at);
        f.Tick(at.AddSeconds(1), true);
        var frente = f.Tick(at.AddMinutes(3).AddSeconds(2), true);
        check("Correções: o relógio a saltar 3 min para a frente não acaba a partida", frente.Count == 0 && f.InMatch, string.Join(",", frente.Select(e => e.Why)));

        var b = new MatchTracker();
        b.Feed(S(), at);
        b.Tick(at.AddSeconds(1), true);
        var back = at.AddHours(-1);
        var fim = new List<MatchEvent>();
        for (var s = 0; s <= 120 && fim.Count == 0; s++) fim.AddRange(b.Tick(back.AddSeconds(s), true));
        check("Correções: com o relógio 1 h para trás, o CS2 calado acaba a partida ao fim de 90 s", fim is [{ Why: "CS2 stopped sending" }], fim.Count + "");
        var c = new MatchTracker();
        c.Feed(S(), at);
        check("Correções: o CS2 fechado ao acordar acaba como \"CS2 closed\"", c.Tick(at.AddMinutes(30), false) is [{ Why: "CS2 closed" }], "");
    }

    // ---- 6. A map change leaves the server and joins it again: not a new join

    static void MudancaDeMapaNaoEEntrada(Action<string, bool, string> check)
    {
        var to = Ligou("21:10:00", Srv);
        check("Correções: a reconexão ao mesmo servidor na troca de mapa não conta outro join", !MainWindow.CountsAsJoin(to, Srv), "");
        check("Correções: entrar vindo do menu (mesmo servidor) ou noutro servidor conta", MainWindow.CountsAsJoin(to, null) && MainWindow.CountsAsJoin(to, Velho), "");
        check("Correções: um servidor da Valve conta; o menu e um mapa local não",
            MainWindow.CountsAsJoin(Ligou("21:10:00", "=[A:1:3069967378:52874]"), null) && !MainWindow.CountsAsJoin(Ligou("21:10:00", "loopback:1"), Srv), "");
    }
}
