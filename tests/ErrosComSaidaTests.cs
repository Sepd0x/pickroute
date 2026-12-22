using System.IO;
using SRT;
using SRT.Core;

// Erros com saída (7 dez.): cada erro diz o que fazer e, num toast, ganha Report a problem com o erro já escrito (sem IP de casa,
// nomes de conta nem a pasta do utilizador); Help na procura do Ctrl+K; listas que a procura esvazia dizem-no; o Remove tira as
// launch options que a app pôs (só as dela); a app pergunta antes de reiniciar o Steam por uma conta nova.
static class ErrosComSaidaTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        Relatorio(check);
        Textos(check);
        Procura(check);
        LaunchOptions(check);
        Steam(check);
        Traducoes(check);
        InstaladorEmCamadas(check);
    }

    // Passo 3 do instalador em camadas: o que é e o que se envia, logo as duas escolhas; o resto do aviso atrás de See the full list
    static void InstaladorEmCamadas(Action<string, bool, string> check)
    {
        var blocks = SetupWindow.StatsBlocks();
        var (first, later) = SetupWindow.StatsLayers(blocks);
        check("Instalador em camadas: à vista o que é e o que se envia, atrás o resto, sem perder nenhum bloco",
            first.Count == 2 && first[0].Title == null && first[1].Text.Contains(Telemetry.NoticeSent) && first.Concat(later).SequenceEqual(blocks), "");
        var src = Read("src", "Views", "SetupWindow.cs");
        int At(string s) => src.IndexOf(s, StringComparison.Ordinal);
        check("Instalador em camadas: as escolhas vêm antes do See the full list, e o resto do aviso vai para dentro dele",
            At("AddBlock(_body, first[i]") > 0 && At("Choice(\"stats\", Loc.T(\"Send usage stats\")") > At("AddBlock(_body, first[i]")
            && At("_body.Children.Add(more);") > At("Choice(\"stats\", Loc.T(\"Don't send usage stats\")") && src.Contains("foreach (var b in later) AddBlock(rest, b, 10);"), "");
    }

    static void Traducoes(Action<string, bool, string> check)
    {
        var keys = new[] { MainWindow.NoNetworkBackText, MainWindow.JoinSteamErrorText, MainWindow.RuleUnconfirmedText, MainWindow.RestartSteamTitle,
            MainWindow.RestartSteamText, Texts.RndisFix, Installer.CopyMismatchText, "The app said:", "What I was doing:", "Help", "Guides on the website",
            "No server matches the search.", "No account matches. Clear the search or the filters.", "No flag matches the search.", "No line matches. Clear the search or pick All.",
            "Tick In rotation on an account in Accounts, or add another one.", "{0} Try again. The Log has the details." };
        foreach (var code in LocTests.Translated)
        {
            var json = File.ReadAllText(Path.Combine(Repo, "src", "Lang", code + ".json"));
            var missing = keys.Where(k => !json.Contains(System.Text.Json.JsonSerializer.Serialize(k, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + ": \"")).ToList();
            check($"Erros: {code} tem os textos novos", missing.Count == 0, string.Join(" | ", missing));
        }
    }

    static void Relatorio(Action<string, bool, string> check)
    {
        check("Erros: um erro sem botão ganha Report a problem", MainWindow.ReportsErrors("Error", hasAction: false), "");
        check("Erros: um erro com o seu botão fica com ele, e avisos não ganham Report",
            !MainWindow.ReportsErrors("Error", hasAction: true) && !MainWindow.ReportsErrors("Warn", false) && !MainWindow.ReportsErrors("Ok", false), "");
        var user = Environment.UserName;
        var raw = $"Couldn't save C:\\Users\\{user}\\AppData\\x for nightfall_main from 203.0.113.7";
        var t = MainWindow.ErrorReportText(raw, new[] { "203.0.113.7" }, new[] { "nightfall_main", user });
        check("Erros: o relatório já traz o erro e um sítio para dizer o que se fazia",
            t.StartsWith("The app said: Couldn't save") && t.TrimEnd().EndsWith("What I was doing:"), t);
        check("Erros: o relatório não leva o IP de casa, o nome da conta nem o utilizador do Windows",
            !t.Contains("203.0.113.7") && !t.Contains("nightfall_main") && (user.Length < 3 || !t.Contains(user)), t);
        check("Erros: um erro enorme fica curto no relatório", MainWindow.ErrorReportText(new string('a', 5000), null, null).Length < 800, "");
        // Hide usernames ligado: o IP do telemóvel ou de um servidor (que o Clean não conhece) sai mascarado como no toast
        var ips = "Couldn't reach 198.51.100.23 through 192.0.2.44 (range 203.0.x.x)";
        var oculto = MainWindow.ErrorReportText(ips, new[] { "203.0.113.7" }, null, maskIps: true);
        var aberto = MainWindow.ErrorReportText(ips, new[] { "203.0.113.7" }, null);
        check("Erros: com Hide usernames o relatório pré-escrito não mostra IPs",
            !oculto.Contains("198.51.100.23") && !oculto.Contains("192.0.2.44") && !oculto.Contains("203.0.x.x") && oculto.Contains("•••.•••.•••.•••"), oculto);
        check("Erros: sem Hide usernames o relatório fica como estava", aberto.Contains("198.51.100.23") && aberto.Contains("192.0.2.44"), aberto);
        string said = null;
        check("Erros: o toast do cartão sai uma vez por erro novo",
            MainWindow.SayOnce(ref said, "x") && !MainWindow.SayOnce(ref said, "x") && MainWindow.SayOnce(ref said, "y") && !MainWindow.SayOnce(ref said, null), "");
    }

    static void Textos(Action<string, bool, string> check)
    {
        var steps = new (string Name, string Text, string Step)[]
        {
            ("rede de volta", MainWindow.NoNetworkBackText, "press Change IP again"),
            ("firewall das regiões", MainWindow.RegionsRuleErrorText("access denied."), "tries again in 2 minutes"),
            ("atualização", MainWindow.UpdateFailedText("the SHA-256 doesn't match"), "This version keeps working"),
            ("join", MainWindow.JoinSteamErrorText, "press Join again"),
            ("troca de conta", MainWindow.SwitchErrorText(new IOException("could not open the folder config (5)")), "Close Steam"),
            ("troca de conta, outro erro", MainWindow.SwitchErrorText(new InvalidOperationException("x")), "Try again"),
            ("ADB", MainWindow.AdbDownloadErrorText("it took too long"), "press Install phone tool (ADB) again"),
            ("sem conta seguinte", MainWindow.NoNextAccountText(null), "Tick In rotation"),
            ("limpeza", MainWindow.CleanErrorText("in use"), "Recycle Bin"),
            ("regra nas Checks", MainWindow.RuleUnconfirmedText, "Turn protection off and on"),
            ("driver", Texts.RndisFix, "Device Manager"),
            ("instalador", Installer.CopyMismatchText, "run the installer again"),
            ("não confirmado", MainWindow.UnconfirmedHero().Sub, "Phone setup"),
        };
        foreach (var (name, text, step) in steps)
            check($"Erros: {name} diz o que fazer", text.Contains(step), text);
        check("Erros: o join não mostra o endereço steam:// nem o IP", !MainWindow.JoinSteamErrorText.Contains("steam://"), "");
        check("Erros: o cartão do não confirmado ficou curto (era 45 palavras)", MainWindow.UnconfirmedHero().Sub.Split(' ').Length <= 25, MainWindow.UnconfirmedHero().Sub);
        var xaml = Read("src", "MainWindow.xaml");
        check("Erros: Configs e Profiles sem contas dizem como as ter",
            xaml.Contains("No Steam accounts on this PC yet. Log in to Steam once with Remember me checked") && xaml.Contains("show up here. Log in to Steam once"), "");
        check("Erros: Hide usernames diz que também esconde o mapa no Discord", xaml.Contains("the map, server and score on Discord"), "");
        check("Erros: Kill switch só aparece com o nome de Protection", Firewall.Meaning(Firewall.RuleName).StartsWith("Protection:"), Firewall.Meaning(Firewall.RuleName));
        check("Erros: a paragem do tour chama-se Connection, como a página", Texts.Tour.Any(t => t.Title == "Connection") && !Texts.Tour.Any(t => t.Title == "Status"), "");
        var kick = Read("src", "Views", "MainWindow.Kick.cs");
        check("Erros: a pergunta de reabrir o CS2 sem -condebug", kick.Contains("opens again with its console log on"), "");
    }

    static void Procura(Action<string, bool, string> check)
    {
        var hits = MainWindow.HelpHits(() => { }, () => { }, () => { }, _ => { });
        var found = MainWindow.SearchResults("help", hits);
        check("Help: o Ctrl+K encontra a ajuda com \"help\"", found.Count == hits.Count && hits.Count >= 4, string.Join(", ", found.Select(h => h.Title)));
        check("Help: tour, guias, Report a problem e ideia", new[] { "Guides on the website", Texts.TourAgain, "Report a problem", "Suggest an idea" }.All(t => hits.Any(h => h.Title == t)), "");
        string opened = null;
        MainWindow.HelpHits(() => { }, () => { }, () => { }, u => opened = u)[0].Run();
        check("Help: os guias abrem a página dos guias do site", opened == MainWindow.GuidesUrl && opened.StartsWith("https://") && opened.EndsWith("/guides/"), opened);
        check("Help: \"bug\" leva ao Report a problem", MainWindow.SearchResults("bug", hits).FirstOrDefault()?.Title == "Report a problem", "");
        check("Listas: a procura que esconde tudo diz-o", MainWindow.NoMatch("x", 3, false), "");
        check("Listas: sem procura, lista vazia ou com linhas, não diz nada",
            !MainWindow.NoMatch("", 3, false) && !MainWindow.NoMatch("x", 0, false) && !MainWindow.NoMatch("x", 3, true), "");
        var xaml = Read("src", "MainWindow.xaml");
        check("Listas: Servers, Accounts, Player flags e Log têm a frase", new[] { "ServerNoMatch", "AccNoMatch", "FlagNoMatch", "LogNoMatch" }.All(n => xaml.Contains($"x:Name=\"{n}\"")), "");
    }

    const string Vdf = "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"{0}\"\n\t\t\t\t\t}\n\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n";
    static string Cfg(string options) => Vdf.Replace("{0}", options);

    static void LaunchOptions(Action<string, bool, string> check)
    {
        check("Remove: tira só as opções que a app pôs", Cs2LaunchOptions.Strip("-novid -condebug -conclearlog", "-novid") == "-novid", "");
        check("Remove: as que já lá estavam antes da app ficam", Cs2LaunchOptions.Strip("-condebug -novid -conclearlog", "-condebug") == "-condebug -novid", Cs2LaunchOptions.Strip("-condebug -novid -conclearlog", "-condebug"));
        check("Remove: sem opções antes, fica vazio", Cs2LaunchOptions.Strip("-condebug -conclearlog", null) == "", "");
        check("Remove: uma palavra parecida não é tocada", Cs2LaunchOptions.Strip("+exec x-condebug", null) == "+exec x-condebug", "");
        var p = Cs2LaunchOptions.Unpatch(Cfg("+fps_max 0 -condebug -conclearlog"), "+fps_max 0");
        check("Remove: o ficheiro muda só nessa linha", p.Changed && p.Text == Cfg("+fps_max 0") && p.After == "+fps_max 0", p.Text ?? p.Why);
        check("Remove: sem nada da app, o ficheiro fica", !Cs2LaunchOptions.Unpatch(Cfg("-novid"), null).Changed, "");
        check("Remove: um ficheiro que não se lê bem fica", !Cs2LaunchOptions.Unpatch("\"UserLocalConfigStore\" { \"x\"", null).Changed, "");

        // Uma pasta de Steam a fingir: duas contas, só uma escrita pela app (tem cópia), e o Steam fechado
        var root = Path.Combine(Path.GetTempPath(), "srt-unpatch-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ud = Path.Combine(root, "userdata");
            var bk = Path.Combine(root, "launch-options");
            foreach (var id in new[] { "11", "22" }) Directory.CreateDirectory(Path.Combine(ud, id, "config"));
            Directory.CreateDirectory(bk);
            File.WriteAllText(Path.Combine(ud, "11", "config", "localconfig.vdf"), Cfg("-novid -condebug -conclearlog"));
            File.WriteAllText(Path.Combine(ud, "22", "config", "localconfig.vdf"), Cfg("-condebug -conclearlog"));
            File.WriteAllText(Path.Combine(bk, "11-localconfig-20261201-100000.vdf"), Cfg("-novid"));
            var r = Cs2LaunchOptions.RemoveAll(ud, bk, () => false);
            check("Remove: a conta que a app escreveu volta ao que tinha",
                File.ReadAllText(Path.Combine(ud, "11", "config", "localconfig.vdf")) == Cfg("-novid") && r.Count(x => x.Changed) == 1, string.Join("; ", r.Select(x => x.Id32 + " " + x.Why)));
            check("Remove: a conta que a app nunca escreveu fica como está", File.ReadAllText(Path.Combine(ud, "22", "config", "localconfig.vdf")) == Cfg("-condebug -conclearlog"), "");
            File.WriteAllText(Path.Combine(ud, "11", "config", "localconfig.vdf"), Cfg("-novid -condebug -conclearlog"));
            check("Remove: com o Steam aberto não toca em nada e di-lo",
                Uninstall.RemoveLaunchOptions(ud, bk, () => true) == Uninstall.LaunchOptionsSteamOpen
                && File.ReadAllText(Path.Combine(ud, "11", "config", "localconfig.vdf")).Contains("-condebug"), "");
            var o = new Uninstall.Outcome(null, null, null, new Uninstall.Files(false, false, false, new Uninstall.Leftovers()), false, true, null, Uninstall.LaunchOptionsSteamOpen);
            check("Remove: o resultado diz onde as tirar à mão", Uninstall.Result(o, root).Text.Contains("Steam > CS2 > Properties"), "");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        check("Remove: corre no Uninstall.Run", Read("src", "Core", "Uninstall.cs").Contains("var launch = RemoveLaunchOptions("), "");
    }

    static void Steam(Action<string, bool, string> check)
    {
        var src = Read("src", "Views", "MainWindow.LaunchOptions.cs");
        var ask = src.IndexOf("await Ask(Loc.T(RestartSteamTitle)", StringComparison.Ordinal);
        var close = src.IndexOf("await Steam.Close()) { Log.Warn(\"CS2 launch options: Steam didn't close", StringComparison.Ordinal);
        check("Steam: pergunta antes de reiniciar por uma conta nova", ask > 0 && close > ask, "");
        // Relatório #6: com Not now as automações deixaram de ver o servidor e nada no ecrã o ligava a essa escolha
        check("Steam: a pergunta diz o que se perde até a Steam reiniciar: o servidor, os kicks e os bans, com o CS2 aberto pela Steam",
            MainWindow.RestartSteamText is var pergunta && pergunta.IndexOf("Until then", StringComparison.Ordinal) is var ate and > 0
            && pergunta[ate..].Contains("open CS2 from Steam") && pergunta[ate..].Contains("can't see your server, kicks or bans"), MainWindow.RestartSteamText);
        // Só com o CS2 aberto pela Steam: aberto pela app leva o -condebug na linha de comandos, por isso a frase não pode dizer mais do que isso
        check("Steam: o CS2 aberto pela app escreve o log da consola sem as launch options", SRT.Core.Cs2Launch.WritesConsole(SRT.Core.Cs2Launch.SteamArgs), SRT.Core.Cs2Launch.SteamArgs);
        var docs = Read("docs", "PRIVACY-AND-SECURITY.md") + Read("docs", "SETUP.md");
        check("Steam: os docs já não dizem que fecha o Steam sem perguntar", !docs.Contains("except once when a new Steam account") && !docs.Contains("and says so)"), "");
    }
}
