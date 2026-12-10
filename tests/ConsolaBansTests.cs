#nullable enable
using System.IO;
using System.Text;
using SRT;
using SRT.Core;

// 1.2: kicks e bans que não se viam. Num PC real o CS2 abriu duas vezes sem -condebug, e das duas foi numa conta que tinha entrado na
// Steam pela primeira vez minutos antes: a Steam faz o localconfig.vdf dela sem as opções, e a app só as punha quando ela própria
// fechava a Steam. Uma conta ficava sempre de fora porque o ficheiro dela não se reescrevia igual. Aqui: o localconfig.vdf mudado só
// na linha do 730, as opções postas sempre que a Steam fecha, o CS2 visto pela linha de comandos assim que abre e as mensagens dos
// plugins de admin que faltavam.
static class ConsolaBansTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    // Um localconfig.vdf como a Steam o escreve, com o que fazia a app deixar a conta de fora: um \n escapado no texto de um amigo
    static string Local(string apps, string nl = "\n") => (
        "\"UserLocalConfigStore\"\n{\n\t\"friends\"\n\t{\n\t\t\"12345\"\n\t\t{\n\t\t\t\"name\"\t\t\"Ana\"\n\t\t\t\"note\"\t\t\"linha 1\\nlinha 2\\t(fim)\"\n\t\t}\n\t}\n"
        + "\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"SteamDefaultDialog\"\t\t\"#app_games\"\n" + apps
        + "\t\t\t}\n\t\t}\n\t}\n}\n").Replace("\n", nl);

    const string Apps730 = "\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1764800000\"\n\t\t\t\t\t}\n\t\t\t\t}\n";

    public static void Run(CheckFn check)
    {
        Patch(check);
        NovaConta(check);
        NovaContaJa(check);
        ArranqueDoCs2(check);
        LinhaDosChecks(check);
        Joined(check);
        Mensagens(check);
        Ligacoes(check);
    }

    static string Without(string text, string inserted) { var i = text.IndexOf(inserted, StringComparison.Ordinal); return i < 0 ? text : text.Remove(i, inserted.Length); }

    static void Patch(CheckFn check)
    {
        // A conta "as it is": o leitor de sempre não reescreve este ficheiro igual (\n e \t perdiam a barra)
        var semOpcoes = Local(Apps730);
        check("Consola: o ficheiro com \\n escapado não dá a volta igual (a causa da conta deixada como estava)", !VdfNode.RoundTrips(semOpcoes));
        var p = Cs2LaunchOptions.Patch(semOpcoes);
        var linha = "\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-condebug -conclearlog\"\n";
        check("Consola: agora a conta recebe as opções, só com uma linha a mais", p.Changed && p.Text != null && Without(p.Text, linha) == semOpcoes, p.Why ?? "");
        check("Consola: o \\n do amigo fica byte a byte", p.Text?.Contains("\"linha 1\\nlinha 2\\t(fim)\"") == true);
        check("Consola: a Steam lê as opções no sítio delas", Cs2LaunchOptions.Of(VdfNode.Parse(p.Text ?? "")) == "-condebug -conclearlog");
        check("Consola: a 2.ª passagem não mexe", Cs2LaunchOptions.Patch(p.Text!) is { Changed: false, Already: true });

        // Com opções da pessoa (aspas escapadas): as duas vão para o fim, o resto do texto tal e qual
        var dele = Local(Apps730.Replace("\"LastPlayed\"", "\"LaunchOptions\"\t\t\"-novid \\\"+exec x.cfg\\\" \"\n\t\t\t\t\t\t\"LastPlayed\""));
        var p2 = Cs2LaunchOptions.Patch(dele);
        check("Consola: opções dele ficam e as duas vão para o fim", p2.Changed && p2.After == "-novid \"+exec x.cfg\" -condebug -conclearlog"
            && p2.Text == dele.Replace("x.cfg\\\" \"", "x.cfg\\\" -condebug -conclearlog\""), p2.After ?? p2.Why ?? "");
        var so1 = Local(Apps730.Replace("\"LastPlayed\"", "\"LaunchOptions\"\t\t\"-CONDEBUG\"\n\t\t\t\t\t\t\"LastPlayed\""));
        check("Consola: só a que falta", Cs2LaunchOptions.Patch(so1) is { Changed: true, After: "-CONDEBUG -conclearlog" });

        // Sem 730 e sem apps: feitos como a Steam, com o recuo dela
        var semApps = Local("");
        var p3 = Cs2LaunchOptions.Patch(semApps);
        var bloco = "\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-condebug -conclearlog\"\n\t\t\t\t\t}\n\t\t\t\t}\n";
        check("Consola: sem apps, o bloco entra antes do } da Steam e mais nada muda", p3.Changed && Without(p3.Text ?? "", bloco) == semApps, p3.Why ?? "");
        var sem730 = Local("\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"440\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-tf\"\n\t\t\t\t\t}\n\t\t\t\t}\n");
        var p4 = Cs2LaunchOptions.Patch(sem730);
        check("Consola: sem 730, entra ao lado dos outros jogos e o 440 fica",
            p4.Changed && Without(p4.Text ?? "", "\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n" + linha + "\t\t\t\t\t}\n") == sem730, p4.Why ?? "");

        // CRLF fica CRLF
        var crlf = Local(Apps730, "\r\n");
        var p5 = Cs2LaunchOptions.Patch(crlf);
        check("Consola: um ficheiro com CRLF recebe a linha com CRLF", p5.Changed && Without(p5.Text ?? "", linha.Replace("\n", "\r\n")) == crlf, p5.Why ?? "");

        // O que continua de fora (a Steam leria uma coisa e a app outra)
        string Left(string t) => Cs2LaunchOptions.Patch(t) is { Changed: false } r ? r.Why : "mudou";
        const string cant = "the file has something the app can't keep exactly, so it was left as it is";
        check("Consola: dois 730 ficam como estão", Left(Local(Apps730.Replace("\t\t\t\t}\n", "\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t}\n\t\t\t\t}\n"))) == cant);
        check("Consola: palavras sem aspas ficam como estão", Left(Local(Apps730) + "#include x\n") == cant);
        check("Consola: uma secção que não fecha fica como está", Left(Local(Apps730).TrimEnd('\n', '}')) == cant);
        // Um { entre aspas é texto, como a Steam o lê: o ficheiro recebe a linha e o resto fica igual
        var chaveta = Local(Apps730.Replace("\"1764800000\"", "\"{\""));
        var pc = Cs2LaunchOptions.Patch(chaveta);
        check("Consola: um { entre aspas é texto e a conta recebe as opções, só com uma linha a mais", pc.Changed && Without(pc.Text ?? "", linha) == chaveta, pc.Why ?? "");
        check("Consola: um nome sem valor antes do } fica como está", Left(Local(Apps730.Replace("\t\t\t\t\t\t\"LastPlayed\"\t\t\"1764800000\"\n", "\t\t\t\t\t\t\"LastPlayed\"\n"))) == cant);
        check("Consola: outro ficheiro e um vazio continuam de fora",
            Left("\"users\"\n{\n}\n") == "it isn't a Steam localconfig.vdf" && Left("") == "the file is empty");
        check("Consola: um LaunchOptions que é secção fica como está",
            Left(Local(Apps730.Replace("\"LastPlayed\"\t\t\"1764800000\"", "\"LaunchOptions\"\n\t\t\t\t\t\t{\n\t\t\t\t\t\t}"))) == cant);
    }

    // A causa a sério: conta nova depois da passagem, a Steam ainda aberta. Só quando a Steam fecha (por quem for) as opções entram.
    static void NovaConta(CheckFn check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-consola-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var ud = Path.Combine(root, "userdata");
            var bk = Path.Combine(root, "backups");
            void Conta(string id, string text) { Directory.CreateDirectory(Path.Combine(ud, id, "config")); File.WriteAllText(Path.Combine(ud, id, "config", "localconfig.vdf"), text, new UTF8Encoding(false)); }
            Conta("111", Local(Apps730));
            Conta("222", Local(Apps730));   // a conta que ficava "as it is"
            var r1 = Cs2LaunchOptions.ApplyAll(ud, bk, () => false);
            check("Conta nova: a passagem com a Steam fechada põe as duas (também a do \\n)", r1.Count == 2 && r1.All(x => x.Changed), string.Join(",", r1.Select(x => x.Id32 + ":" + x.Changed + ":" + x.Why)));

            // A Steam abre, entra uma conta nova: o ficheiro dela vem sem as opções
            var steamAberta = true;
            var visto = false;
            check("Conta nova: com a Steam aberta, não é altura (nada a fazer)", !MainWindow.SteamWentAway(ref visto, closedNow: !steamAberta) && visto);
            Conta("333", Local(""));
            check("Conta nova: 2 de 3 contas, a nova sem as opções", Cs2LaunchOptions.Count(ud) is (2, 3), Cs2LaunchOptions.Count(ud)?.ToString() ?? "null");
            var meio = Cs2LaunchOptions.ApplyAll(ud, bk, () => steamAberta);
            check("Conta nova: com a Steam aberta nada se escreve", meio.All(x => !x.Changed) && Cs2LaunchOptions.Count(ud) is (2, 3));

            // A pessoa fecha a Steam sozinha (ou ela atualiza-se): a app vê-a ir embora e passa outra vez
            steamAberta = false;
            check("Conta nova: a Steam a fechar é vista uma vez", MainWindow.SteamWentAway(ref visto, closedNow: true) && !MainWindow.SteamWentAway(ref visto, closedNow: true));
            var r2 = Cs2LaunchOptions.ApplyAll(ud, bk, () => steamAberta);
            check("Conta nova: na passagem seguinte só a nova muda", r2.Single(x => x.Id32 == "333").Changed && r2.Where(x => x.Id32 != "333").All(x => x.Already), "");
            check("Conta nova: 3 de 3", Cs2LaunchOptions.Count(ud) is (3, 3), Cs2LaunchOptions.Count(ud)?.ToString() ?? "null");
        }
        finally { try { Directory.Delete(root, true); } catch { } }

        var arranque = false;
        check("Conta nova: com a app a arrancar com a Steam fechada, a vigia não conta (a passagem do arranque já trata)", !MainWindow.SteamWentAway(ref arranque, closedNow: true));
    }

    // 1.2.0 no PC do dono: uma conta acabada de criar entrou com a Steam aberta e o primeiro CS2 dela abriu sem -condebug ("CS2 was started
    // without -condebug"); as opções só iam no fecho seguinte da Steam. Agora, com a opção ligada (por defeito), a app reinicia a Steam
    // uma vez assim que ela assentou na conta nova, antes do CS2, e só quando isso é seguro.
    static void NovaContaJa(CheckFn check)
    {
        const string id = "76561198000000001";
        var s10 = TimeSpan.FromSeconds(12);
        (Cs2LaunchOptions.NewAccountStep Step, string Why) F(bool on = true, bool steam = true, string? inUse = id, bool cs2 = false, bool busy = false,
            bool remembered = true, bool auto = true, string? cfg = null, TimeSpan? since = null) =>
            Cs2LaunchOptions.ForNewAccount(on, steam, inUse!, id, cs2, busy, remembered, auto, cfg!, since ?? s10);
        var R = Cs2LaunchOptions.NewAccountStep.Restart;
        var W = Cs2LaunchOptions.NewAccountStep.Wait;
        var D = Cs2LaunchOptions.NewAccountStep.Drop;
        check("Conta nova já: assente na conta, guardada com Remember me e sem localconfig ainda, a Steam reinicia uma vez", F() == (R, null));
        check("Conta nova já: com o localconfig sem as opções (a Steam já o escreveu) também reinicia", F(cfg: Local(Apps730)) == (R, null));
        check("Conta nova já: com o localconfig que já as tem não reinicia (e não diz nada)", F(cfg: Local(Apps730.Replace("\"LastPlayed\"\t\t\"1764800000\"", "\"LaunchOptions\"\t\t\"-novid -condebug -conclearlog\""))) == (D, null));
        check("Conta nova já: um localconfig que a app não consegue manter igual não reinicia a Steam por nada",
            F(cfg: Local(Apps730) + "#include x\n") is (Cs2LaunchOptions.NewAccountStep.Drop, string w1) && w1.Contains("can't keep") && !w1.Contains("so it was left"));
        check("Conta nova já: a Steam ainda a entrar (menos de 10 s), noutra conta ou a app a fechar a Steam para outra coisa: espera",
            F(since: TimeSpan.FromSeconds(3)) == (W, null) && F(inUse: "76561198000000002") == (W, null) && F(inUse: null) == (W, null) && F(busy: true) == (W, null));
        check("Conta nova já: com o CS2 já aberto não fecha nada (fica para o próximo fecho da Steam, com a razão)",
            F(cs2: true) is (Cs2LaunchOptions.NewAccountStep.Drop, string w2) && w2.Contains("CS2"));
        check("Conta nova já: sem Remember me (ou sem ser a conta do próximo login) não reinicia: a Steam abria no ecrã de login",
            F(remembered: false) is (Cs2LaunchOptions.NewAccountStep.Drop, string w3) && w3.Contains("Remember me") && F(auto: false).Step == D);
        check("Conta nova já: desligada, ou com a Steam fechada (o fecho já as pôs), não faz nada",
            F(on: false) == (D, null) && F(steam: false) == (D, null));
        check("Conta nova já: passados 10 minutos sem altura, desiste e diz porquê",
            F(inUse: "76561198000000002", since: TimeSpan.FromMinutes(11)) is (Cs2LaunchOptions.NewAccountStep.Drop, string w4) && w4.Contains("wasn't on")
            && F(busy: true, since: TimeSpan.FromMinutes(11)).Why!.Contains("busy"));

        const string users = "\"users\"\n{\n\t\"76561198000000001\"\n\t{\n\t\t\"AccountName\"\t\t\"a\"\n\t\t\"RememberPassword\"\t\t\"1\"\n\t\t\"AutoLogin\"\t\t\"1\"\n\t}\n"
            + "\t\"76561198000000002\"\n\t{\n\t\t\"AccountName\"\t\t\"b\"\n\t\t\"RememberPassword\"\t\t\"0\"\n\t}\n}\n";
        check("Conta nova já: Remember me lê-se do loginusers.vdf, por conta",
            Steam.RememberedIn(users, id) && !Steam.RememberedIn(users, "76561198000000002") && !Steam.RememberedIn(users, "76561198000000003"));

        check("Conta nova já: ligada por defeito", new Settings().Cs2LaunchOptionsNewAccount);
        var lo = Src("Views/MainWindow.LaunchOptions.cs");
        var acc = Src("Views/MainWindow.Accounts.cs");
        check("Conta nova já: a conta nova vista na lista e a do Add account entram na vigia; a vigia corre a cada tick com as opções ligadas",
            acc.Contains("LaunchOptionsForNewAccounts(added.Select(a => a.SteamId));") && acc.Contains("LaunchOptionsForNewAccounts(_accounts.Select(a => a.SteamId).Where(id => !before.Contains(id)));")
            && lo.Contains("AddLaunchOptionsIfSteamClosed();\n        WatchNewAccountLaunchOptions();"));
        check("Conta nova já: o reinício é um passo da Steam (fechar a app espera por ele), põe as opções com a Steam fechada e só abre a Steam se ela fechou",
            lo.Contains("SteamStepBegins(\"the launch options of a new account\")") && lo.Contains("LogLaunchOptions(await Task.Run(ApplyLaunchOptions), quiet: true);")
            && lo.Contains("if (Steam.Closed)\n                try { Steam.Launch(") && lo.Contains("SteamStepEnds(held);"));
        var st = Src("Views/MainWindow.Settings.cs");
        check("Conta nova já: o interruptor em Settings guarda a escolha e só se usa com as opções ligadas",
            st.Contains("_s.Cs2LaunchOptionsNewAccount = LaunchOptsNewBox.IsChecked == true;") && st.Contains("LaunchOptsNewBox.IsEnabled = _s.Cs2LaunchOptions;")
            && Src("MainWindow.xaml").Contains("x:Name=\"LaunchOptsNewBox\""));
    }

    // O CS2 aberto sem -condebug: a linha de comandos diz logo, sem esperar 90 s pelo console.log
    static void ArranqueDoCs2(CheckFn check)
    {
        const string exe = "\"C:\\Program Files (x86)\\Steam\\steamapps\\common\\Counter-Strike Global Offensive\\game\\bin\\win64\\cs2.exe\"";
        check("Linha de comandos: com -condebug vê-se", Cs2Launch.WritesConsole(exe + " -steam -condebug -conclearlog"));
        check("Linha de comandos: sem ele, não", !Cs2Launch.WritesConsole(exe + " -steam -novid +exec autoexec"));
        check("Linha de comandos: -condebugx não conta, \"-condebug\" entre aspas conta, outra caixa conta",
            !Cs2Launch.WritesConsole(exe + " -condebugx") && Cs2Launch.WritesConsole(exe + " \"-condebug\"") && Cs2Launch.WritesConsole(exe + " -CONDEBUG"));
        check("Linha de comandos: nada é falso", !Cs2Launch.WritesConsole(null!) && !Cs2Launch.WritesConsole(""));
        var propria = Cs2Launch.CommandLineOfThisProcess();
        check("Linha de comandos: o Windows dá a de um processo com acesso limitado", propria != null && propria.Contains("Tests", StringComparison.OrdinalIgnoreCase), propria ?? "null");
        check("Linha de comandos: sem CS2 aberto, não se sabe (nulo)", Cs2Launch.Running || Cs2Launch.WritesConsole() == null);
        var cl = Src("Core/Steam/Cs2Launch.cs");
        check("Linha de comandos: só PROCESS_QUERY_LIMITED_INFORMATION, nada da memória do CS2",
            cl.Contains("const uint QueryLimited = 0x1000;") && cl.Contains("OpenProcess(QueryLimited, false, pid)") && !cl.Contains("ReadProcessMemory") && !cl.Contains("0x0010"));

        var on = MainWindow.NoConsoleLogLine(true);
        var off = MainWindow.NoConsoleLogLine(false);
        check("Aviso: já não manda para um botão em Settings > Steam que mudou de sítio", !on.Contains("Settings > Steam has a button") && !on.Contains("next time Steam is closed (Settings"));
        check("Aviso: diz a causa provável (conta nova) e o que fazer agora", on.Contains("new to Steam") && on.Contains("as soon as Steam closes") && on.Contains("Close and reopen CS2 from Checks"));
        check("Aviso: com a opção desligada diz qual é, sem o caminho Settings > Steam", off.Contains("See kicks and bans when Steam opens CS2") && !off.Contains("Settings > Steam") && off.Contains("Close and reopen CS2"));
        check("Aviso: o toast diz que o CS2 fecha e que a Steam fica", MainWindow.NoConsoleToast.Contains("Close and reopen CS2") && MainWindow.NoConsoleToast.Contains("Steam stays open"));

        // Close and reopen CS2: nunca sozinho, e o aviso diz se sais de uma partida
        check("Reabrir: num servidor diz qual e que sais da partida", MainWindow.ReopenWarning("203.0.113.20:27015", false).Contains("203.0.113.20:27015") && MainWindow.ReopenWarning("203.0.113.20:27015", false).Contains("leave"));
        check("Reabrir: numa partida da Valve também avisa", MainWindow.ReopenWarning(null, true).Contains("Valve match"));
        check("Reabrir: sem consola não se sabe, diz o que acontece se estiveres numa", MainWindow.ReopenWarning(null, false) == Loc.T("If you are in a match, you will drop."));
        var kickSrc = Src("Views/MainWindow.Kick.cs") + Src("Views/MainWindow.Checks.cs") + Src("MainWindow.xaml.cs");
        check("Reabrir: só por clique (o toast e o botão dos Checks), nunca chamado sozinho",
            System.Text.RegularExpressions.Regex.Matches(kickSrc, @"ReopenCs2WithConsole\(\)").Count == 1 && kickSrc.Contains("\"Close and reopen CS2\", ReopenCs2WithConsole)")
            && kickSrc.Contains("_cKicks.Action = s == KicksSeen.NotSeen ? ReopenCs2WithConsole : null;"));
        check("Reabrir: pergunta antes, com o aviso, e o botão diz que fecha",
            kickSrc.Contains("await Ask(Loc.T(\"Close and reopen CS2?\")") && kickSrc.Contains("ReopenWarning(_consoleServer, _kicks.OnValve)"));
    }

    // A linha Kicks and bans dos Checks
    static void LinhaDosChecks(CheckFn check)
    {
        check("Checks: sem CS2 não há linha", MainWindow.KicksState(false, false, false, true) == KicksSeen.None);
        check("Checks: CS2 sem -condebug é não visto", MainWindow.KicksState(true, false, false, false) == KicksSeen.NotSeen);
        check("Checks: com -condebug é visto", MainWindow.KicksState(true, true, false, false) == KicksSeen.Seen);
        check("Checks: sem linha de comandos, o console.log a crescer é visto", MainWindow.KicksState(true, null, true, false) == KicksSeen.Seen);
        check("Checks: sem linha de comandos e o console.log parado 90 s é não visto", MainWindow.KicksState(true, null, false, true) == KicksSeen.NotSeen);
        check("Checks: logo ao abrir, sem saber, ainda não há linha", MainWindow.KicksState(true, null, false, false) == KicksSeen.None);
        check("Checks: os textos dizem visto e não visto", MainWindow.KicksDetail(KicksSeen.Seen).StartsWith("Seen", StringComparison.Ordinal)
            && MainWindow.KicksDetail(KicksSeen.NotSeen).StartsWith("Not seen", StringComparison.Ordinal) && MainWindow.KicksDetail(KicksSeen.NotSeen).Contains("when Steam closes"));

        // Âmbar, não vermelho: não conta como fuga no teste de fugas nem nas estatísticas dos checks vermelhos
        var row = new CheckItem { Title = "Kicks and bans", Waiting = true, ActionText = "Close and reopen CS2" };
        check("Checks: a linha não visto pede atenção (aparece com os Checks dobrados)", row.Attention && row.HasAction);
        check("Checks: e não faz falhar o teste de fugas", MainWindow.LeakFailures(new[] { row }, wholePc: true).Count == 0);
        var checks = Src("Views/MainWindow.Checks.cs");
        check("Checks: nunca vermelho (Ok fica nulo quando não visto)", checks.Contains("_cKicks.Ok = s == KicksSeen.Seen ? true : null;") && checks.Contains("_cKicks.Waiting = s == KicksSeen.NotSeen;"));
        check("Checks: sem ação, sem botão", !new CheckItem { Title = "x" }.HasAction);
        var xaml = Src("MainWindow.xaml");
        check("Checks: o botão da linha está no modelo dos Checks, escondido sem ação",
            xaml.Contains("Content=\"{Binding ActionText}\" Click=\"CheckAction_Click\"") && xaml.Contains("Visibility=\"{Binding HasAction, Converter={StaticResource Vis}}\""));
        check("Checks: a linha é posta em cada tick, fora da demo", Src("MainWindow.xaml.cs").Contains("if (!_demo) UpdateKicksCheck();"));
    }

    // Cs2Console.Joined: servidor e mapa a partir das linhas reais do CS2 (formato de um console.log de 4 dez., IPs de documentação)
    static void Joined(CheckFn check)
    {
        const string t = "12/04 16:06:23 ";
        check("Mapa: \"[Client] Map: \"de_anubis\"\" dá o mapa", Cs2Console.MapOf(t + "[Client] Map: \"de_anubis\"") == "de_anubis");
        check("Mapa: o do menu (<empty>) não conta", Cs2Console.MapOf(t + "[Client] Map: \"<empty>\"") == null);
        check("Mapa: outras linhas com mapas não contam", Cs2Console.MapOf(t + "[Client] Created physics for de_anubis") == null
            && Cs2Console.MapOf(t + "[BuildSparseShadowTree] SST shadow focus region for [de_anubis]") == null);
        check("Mapa: um mapa da oficina com a pasta", Cs2Console.MapOf(t + "[Client] Map: \"workshop/3070284539/de_cache\"") == "workshop/3070284539/de_cache");

        var w = new JoinWatch();
        var got = new List<(string, string?)>();
        void Feed(string line) { if (w.Feed(t + line) is var (s, m)) got.Add((s, m)); }
        Feed("[Client] CL:  Connected to 'loopback:1'");
        Feed("[Client] Map: \"<empty>\"");
        check("Joined: o menu não dispara", got.Count == 0);
        Feed("[Client] CL:  Connected to '203.0.113.20:27015'");
        check("Joined: ligar a um servidor dispara logo, sem mapa", got.Count == 1 && got[0] == ("203.0.113.20:27015", null));
        Feed("[Client] Map: \"de_mirage\"");
        Feed("[Client] Map: \"de_mirage\"");
        check("Joined: o mapa chega depois e repetido não volta a disparar", got.Count == 2 && got[1] == ("203.0.113.20:27015", "de_mirage"));
        Feed("[Client] Disconnecting from server: NETWORK_DISCONNECT_LOOP_LEVELLOAD_ACTIVATE");
        Feed("[Client] Map: \"de_inferno\"");
        check("Joined: a troca de mapa no mesmo servidor dispara com o mapa novo", got.Count == 3 && got[2] == ("203.0.113.20:27015", "de_inferno"));
        Feed("[Client] CL:  Connected to '=[A:1:1658008576:52830]'");
        Feed("[Client] Map: \"de_anubis\"");
        check("Joined: um servidor da Valve não dispara (nem o mapa dele)", got.Count == 3);
        Feed("[Client] CL:  Connected to '198.51.100.7:27016'");
        w.Reset();
        Feed("[Client] Map: \"de_dust2\"");
        check("Joined: depois de o CS2 fechar (Reset) um mapa solto não dispara", got.Count == 4 && got[3] == ("198.51.100.7:27016", null));

        var seen = new List<string>();
        Action<string, string> bad = (_, _) => throw new InvalidOperationException("x");
        Action<string, string> good = (s, m) => seen.Add(s + "|" + m);
        Cs2Console.Joined += bad;
        Cs2Console.Joined += good;
        try { Cs2Console.RaiseJoined("192.0.2.1:27015", "de_nuke"); }
        catch { seen.Add("rebentou"); }
        finally { Cs2Console.Joined -= bad; Cs2Console.Joined -= good; }
        check("Joined: um handler que rebenta não impede os outros nem quem lê a consola", seen.SequenceEqual(new[] { "192.0.2.1:27015|de_nuke" }), string.Join(",", seen));
        var kick = Src("Views/MainWindow.Kick.cs");
        check("Joined: a janela alimenta-o com cada linha e esquece-o quando o CS2 fecha",
            kick.Contains("if (_joinWatch.Feed(line) is var (joined, map))") && kick.Contains("Cs2Console.RaiseJoined(joined, map);")
            && kick.Contains("_cs2Map = DiscordText.MapAfterJoin(map);") && kick.Contains("_joinWatch.Reset();"));
    }

    // Mensagens dos plugins de admin que faltavam (CS2-SimpleAdmin, CS2-AdminPlus, cs2-ctban): ditas ao jogador antes do código
    static void Mensagens(CheckFn check)
    {
        const string t = "12/04 21:00:00 ";
        bool Ban(string s) => Cs2Console.HintOf(t + s) is { Ban: true };
        check("Mensagem: \"You're banned from this server\" é ban", Ban("You're banned from this server."));
        check("Mensagem: \"You've been banned\" é ban", Ban("You've been banned for cheating for 60 minutes by Console!") && Cs2Console.HintOf(t + "You've been banned for cheating for 60 minutes by Console!")?.Minutes == 60);
        check("Mensagem: \"You are still banned\" é ban", Ban("[BAN] You are still banned. Expires in 2 days."));
        check("Mensagem: \"Your IP address has been banned\" é ban (o IP, o que a app troca)", Ban("[AdminPlus] Your IP address has been banned from this server."));
        check("Mensagem: \"Your account is banned\" é ban", Ban("Your account is banned on this server. Appeal at the forum"));
        check("Mensagem: um ban de equipa (\"You are banned from CT!\") não é ban do servidor", !Ban("You are banned from CT!") && !Ban("You are banned from joining CT"));
        check("Mensagem: o ban do chat continua a não ser ban", !Ban("You have been banned from chat for 10 minutes"));
        check("Mensagem: ban de outro (\"X was banned\") continua de fora", !Ban("Bob was banned from the server by vote."));
        var voto = Cs2Console.HintOf(t + "You were kicked by vote. Reason: camping");
        check("Mensagem: \"You were kicked by vote\" dá a razão do voto", voto is { Ban: false } && voto.Reason == Loc.T("kicked by a vote"), voto?.Reason ?? "null");
        var ve = Cs2Console.HintOf(t + "You've been kicked for spamming!");
        check("Mensagem: \"You've been kicked for X\" dá a razão", ve?.Reason == Loc.F("kicked for {0}", "spamming"), ve?.Reason ?? "null");
        var cheio = Cs2Console.HintOf(t + "Server is full! Reservation system is active.");
        check("Mensagem: a reserva do AdminPlus é lugar reservado (não um ban)", cheio is { Full: true, Why: KickReason.ReservedSlot, Ban: false });

        // E no seguimento do desligar: a mensagem do IP banido antes do KICKED faz dele um ban
        var k = new DisconnectTracker();
        var at = DateTime.Now;
        k.Feed(t + "[Client] CL:  Connected to '203.0.113.20:27015'", at);
        k.Feed(t + "Your IP address has been banned from this server.", at);
        k.Feed(t + "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED", at);
        var d = k.Take(at.AddSeconds(5));
        check("Mensagem: IP banido e depois KICKED dá ban no servidor certo", d is { Kind: KickKind.Ban, Server: "203.0.113.20:27015" }, d?.Kind + " " + d?.Server);
    }

    static void Ligacoes(CheckFn check)
    {
        var tick = Src("MainWindow.xaml.cs");
        check("Ligação: a vigia da Steam corre em cada tick", tick.Contains("WatchSteamForLaunchOptions();"));
        var lo = Src("Views/MainWindow.LaunchOptions.cs");
        check("Ligação: a vigia não corre a meio do botão e as passagens não se cruzam",
            lo.Contains("SteamWentAway(ref _steamSeenOpen, Steam.Closed) && !_launchOptsManual") && lo.Contains("lock (LaunchOptsLock)"));
        var kick = Src("Views/MainWindow.Kick.cs");
        check("Ligação: o CS2 é visto pela linha de comandos uma vez por arranque, e esquecido quando fecha",
            kick.Contains("_cs2Flags = Cs2Launch.WritesConsole();") && kick.Contains("_cs2FlagsAsked = false;") && kick.Contains("_cs2LogOk = _condebugHinted = false;"));
        check("Ligação: Reopen CS2 pergunta, fecha pelo Cs2Launch (não é crash) e abre com as opções",
            kick.Contains("await _cs2.Close(\"reopening it with its console log\")") && kick.Contains("Steam.Launch(Cs2Launch.SteamArgs)") && kick.Contains("Loc.T(\"If you are in a match, you will drop.\")"));
    }
}
