using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Input;
using SRT;
using SRT.Core;

// "Is Pickroute safe?" no primeiro arranque: uma página curta antes das duas portas, uma só vez e só numa instalação nova, com o
// admin e a firewall em palavras simples, como tudo se desfaz e o mesmo Check this file do About. E a frase do Change IP que
// mandava para o Settings quando a caixa Keep changing já está por baixo do Change IP.
static class PrimeiroArranqueTests
{
    static string Repo => SecurityTests.Repo();
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static string[] Langs => LocTests.Translated;

    public static void Run(Action<string, bool, string> check)
    {
        Quando(check);
        Pagina(check);
        Textos(check);
        RangeNote(check);
        CaixaGsi(check);
    }

    // Settings > Steam and CS2 > CS2 > Read live match data from CS2: a caixa do GameStateOn, aplicada logo, nas 4 línguas
    const string GsiSub = "Lets Pickroute read your map, mode, round and score, on this PC only, for Discord and Idle (CS2's Game State Integration). Off: no score on Discord, and Idle keeps running in a match.";

    static void CaixaGsi(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        string Group(string header)
        {
            var g = xaml[xaml.IndexOf("Header=\"" + header + "\">", StringComparison.Ordinal)..];
            return g[..g.IndexOf("</HeaderedContentControl>", StringComparison.Ordinal)];
        }
        var cs2 = Group("CS2");
        var steam = Group("Steam");
        check("GSI caixa: no grupo CS2 da secção Steam and CS2, um Switch com o nome e a linha que dizem para que serve",
            cs2.Contains("<CheckBox x:Name=\"GameStateBox\" Style=\"{StaticResource Switch}\" Click=\"GameStateBox_Click\"")
            && cs2.Contains("<TextBlock Text=\"Read live match data from CS2\"/>") && cs2.Contains("Text=\"" + GsiSub + "\""), "");
        check("GSI caixa: o grupo CS2 tem as duas caixas do CS2, na ordem de antes (opções de arranque, depois a partida); o Steam fica com a chave",
            cs2.IndexOf("x:Name=\"LaunchOptsBox\"", StringComparison.Ordinal) is > 0 and var lo && cs2.IndexOf("x:Name=\"LaunchOptsBtn\"", StringComparison.Ordinal) > lo
            && cs2.IndexOf("x:Name=\"GameStateBox\"", StringComparison.Ordinal) > lo && steam.Contains("x:Name=\"ApiKeyPwd\"") && !steam.Contains("LaunchOptsBox")
            && xaml.IndexOf("Header=\"CS2\">", StringComparison.Ordinal) > xaml.IndexOf("Header=\"Steam\">", StringComparison.Ordinal), "");
        check("GSI caixa: o grupo CS2 está na secção Steam and CS2 e a procura encontra-o",
            MainWindow.SectionOf("CS2") == "Steam and CS2" && MainWindow.SectionGroups("Steam and CS2").SequenceEqual(new[] { "Steam", "CS2", "Open with CS2" })
            && MainWindow.SettingWords["CS2"].Contains("launch options") && MainWindow.SettingWords["CS2"].Contains("game state integration"), "");
        check("GSI caixa: mostra o que está guardado", Src("Views", "MainWindow.Settings.cs").Contains("GameStateBox.IsChecked = _s.GameStateOn;"), "");
        var gs = Src("Views", "MainWindow.GameState.cs");
        var click = gs[gs.IndexOf("void GameStateBox_Click", StringComparison.Ordinal)..];
        check("GSI caixa: o clique guarda, diz no Log e aplica logo (desligar fecha a porta e tira o cfg sem esperar pelo tick)",
            click.Contains("_s.GameStateOn = GameStateBox.IsChecked == true;") && click.Contains("SaveSettings();") && click.Contains("Log.Info(")
            && click.Contains("WatchGameState();"), "");
        check("GSI caixa: ligada pela pessoa mas desligada pelo projeto, diz porquê (e guarda a escolha)",
            click.Contains("if (_s.GameStateOn && ProjectSays(ProjectSwitch.GameState)) return;"), "");
        var keys = new[] { "Read live match data from CS2", GsiSub,
            "Puts gamestate_integration_pickroute.cfg in CS2's cfg folder. CS2 then sends the match to the app on 127.0.0.1 with the app's own token. For Discord's {map} and {score}, and to stop Idle when a match starts." };
        check("GSI caixa: os textos nas 4 línguas, com os marcadores {map} e {score} intactos",
            Langs.All(l => Loc.Load(l) is var t && keys.All(t.ContainsKey) && t[keys[2]].Contains("{map}") && t[keys[2]].Contains("{score}")), "");
        check("GSI caixa: a PRIVACY e o CHANGELOG dizem onde desligar, não só no settings.json",
            File.ReadAllText(Path.Combine(Repo, "docs", "PRIVACY-AND-SECURITY.md")).Contains("Settings > Steam and CS2 > CS2 > Read live match data from CS2")
            && File.ReadAllText(Path.Combine(Repo, "CHANGELOG.md")).Contains("untick Settings > Steam and CS2 > CS2 > Read live match data from CS2"), "");
        check("GSI caixa: o nome antigo saiu (línguas, Log)", Langs.All(l => !Loc.Load(l).ContainsKey("Read the match from CS2"))
            && !Src("Views", "MainWindow.GameState.cs").Contains("Read the match from CS2"), "");
    }

    // Quando abre: uma vez, numa instalação nova, antes das portas; nunca a quem atualiza
    static void Quando(Action<string, bool, string> check)
    {
        var novo = MainWindow.DoorsDue(false, false, false, false);
        check("Seguro: abre numa instalação nova que ainda não a viu", novo && MainWindow.SafeDue(false, novo), "");
        check("Seguro: vista uma vez, não volta (as portas ainda vêm a seguir)", !MainWindow.SafeDue(true, novo) && novo, "");
        check("Seguro: nunca a quem já usa a app (visita ou portas vistas, telemóvel já visto), nem no demo nem na gravação",
            !MainWindow.SafeDue(false, MainWindow.DoorsDue(true, false, false, false)) && !MainWindow.SafeDue(false, MainWindow.DoorsDue(false, true, false, false))
            && !MainWindow.SafeDue(false, MainWindow.DoorsDue(false, false, true, false)) && !MainWindow.SafeDue(false, MainWindow.DoorsDue(false, false, false, true)), "");
        check("Seguro: um settings.json novo começa por não vista", !new Settings().SafeSeen, "");
        var antigo = JsonSerializer.Deserialize<Settings>("{\"TourSeen\":true,\"PhoneSeen\":false}")!;
        check("Seguro: um settings de quem atualiza (sem o campo, portas já vistas) não a mostra",
            !antigo.SafeSeen && !MainWindow.SafeDue(antigo.SafeSeen, MainWindow.DoorsDue(antigo.TourSeen, antigo.PhoneSeen, false, false)), "");
        check("Seguro: guarda-se", JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(new Settings { SafeSeen = true }))!.SafeSeen, "");

        var tour = Src("Views", "MainWindow.Tour.cs");
        check("Seguro: abre onde as portas abriam (com a janela livre), e as portas depois",
            tour.Contains("OpenFirstStart();") && !Regex.IsMatch(tour, @"^\s*OpenDoors\(\);", RegexOptions.Multiline), "");
        var safe = Src("Views", "MainWindow.Safe.cs");
        var open = safe[safe.IndexOf("void OpenSafe()", StringComparison.Ordinal)..];
        open = open[..open.IndexOf("SafePane.Visibility = Visibility.Visible", StringComparison.Ordinal)];
        check("Seguro: vista guarda-se quando abre (fechar a app a meio não a traz outra vez)",
            open.Contains("_s.SafeSeen = true;") && open.Contains("SaveSettings();") && open.Contains("if (!_demo)"), "");
        var cont = safe[safe.IndexOf("void SafeContinue_Click", StringComparison.Ordinal)..];
        cont = cont[..cont.IndexOf("\n    }", StringComparison.Ordinal)];
        check("Seguro: Continue fecha a página e abre as portas", cont.Contains("SafePane.Visibility = Visibility.Collapsed;") && cont.Contains("OpenDoors();"), "");
        check("Seguro: Esc é Continue com a página aberta, e só então",
            MainWindow.SafeEsc(true, Key.Escape) && !MainWindow.SafeEsc(false, Key.Escape) && !MainWindow.SafeEsc(true, Key.Enter)
            && Src("Views", "MainWindow.Layers.cs").Contains("if (top == SafePane) return SafeKey(e.Key);")
            && Src("Views", "MainWindow.Feedback.cs").Contains("else if (LayerKey(e)) e.Handled = true;"), "");
        check("Seguro: a nota das Regions espera (as portas continuam por abrir enquanto a página está aberta)",
            safe.Contains("if (SafeDue(_s.SafeSeen, _doorsDue)) OpenSafe();") && Src("Views", "MainWindow.Start.cs").Contains("_doorsDue = false;"), "");
        var name = new Regex(@"^[A-Za-z0-9_]{1,48}$");
        check("Seguro: os contadores são tour_safe_* (o Worker junta tour_* por instalação) e não contam no demo",
            safe.Contains("Telemetry.Count(\"tour_safe_shown\");") && safe.Contains("if (!_demo) Telemetry.Count(\"tour_safe_check\");")
            && name.IsMatch("tour_safe_shown") && File.ReadAllText(Path.Combine(Repo, "worker", "stats", "src", "api.js")).Contains("'tour_*'")
            && File.ReadAllText(Path.Combine(Repo, "docs", "TELEMETRY.md")).Contains("`tour_safe_shown`"), "");
        check("Seguro: os cliques na página não entram no mapa de calor da página de baixo",
            Src("Views", "MainWindow.Telemetry.cs").Contains("SafePane.Visibility == Visibility.Visible"), "");
    }

    // A página: uma caixa como a das portas, um só botão cheio, o mesmo Check this file e só links do projeto
    static void Pagina(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var i = xaml.IndexOf("<Grid x:Name=\"SafePane\"", StringComparison.Ordinal);
        check("Seguro: a página existe, por cima da página e por baixo da barra de cima, como as portas", i > 0
            && xaml[i..(xaml.IndexOf('>', i))].Contains("Margin=\"0,40,0,0\" Background=\"#B0000000\" Visibility=\"Collapsed\""), "");
        var pane = xaml[i..xaml.IndexOf("<Grid x:Name=\"StartPane\"", i, StringComparison.Ordinal)];
        check("Seguro: um só Primary, o Continue", Regex.Matches(pane, @"Style=""\{StaticResource Primary\}""").Count == 1
            && pane.Contains("x:Name=\"SafeContinueBtn\" DockPanel.Dock=\"Right\" Style=\"{StaticResource Primary}\""), "");
        check("Seguro: o título, o subtítulo e as duas linhas vêm do Texts (traduzidos)",
            new[] { "SafeTitle", "SafeSub", "SafeAdmin", "SafeAdminText", "SafeUndo", "SafeUndoText", "SafeCheckText", "SafeContinue" }.All(t => pane.Contains("{x:Static local:Texts." + t + "}")), "");
        var about = xaml[xaml.IndexOf("x:Name=\"AboutGroup\"", StringComparison.Ordinal)..];
        const string checkText = "Its fingerprint (SHA-256) against the release on GitHub, signed with the project's key: the check an update gets before it installs.";
        check("Seguro: o Check this file é o do About (o mesmo botão e a mesma dica; a linha é mais simples, o About guarda a técnica)",
            !pane.Contains(checkText) && about.Contains(checkText) && Texts.SafeCheckText.Contains("official release") && pane.Contains("Content=\"Check this file\"")
            && pane.Contains("ToolTip=\"Downloads the release's .sha256 and its signature from GitHub (a few bytes) and compares them with this file.\""), "");
        var aboutCs = Src("Views", "MainWindow.About.cs");
        check("Seguro: os dois botões fazem a mesma verificação (CheckThisFile), cada um com a sua linha de resposta",
            aboutCs.Contains("void AboutCheckFile_Click(object sender, RoutedEventArgs e) => CheckThisFile(AboutCheckFileBtn, AboutFileResult);")
            && Src("Views", "MainWindow.Safe.cs").Contains("CheckThisFile(SafeCheckFileBtn, SafeFileResult, SafeReleaseLink);") && pane.Contains("x:Name=\"SafeFileResult\""), "");
        var tags = Regex.Matches(pane, @"Tag=""(https://[^""]+)""").Select(m => m.Groups[1].Value).ToList();
        check("Seguro: o link da página é a Privacy and security do projeto, aceite pelo AboutUrlOk",
            tags.Count == 1 && tags.All(MainWindow.AboutUrlOk) && tags[0].EndsWith("/docs/PRIVACY-AND-SECURITY.md") && pane.Contains("Click=\"AboutLink_Click\""), string.Join(",", tags));
        check("Seguro: o título afirma, não pergunta (How Pickroute works); o About guarda a pergunta Is it safe?",
            Texts.SafeTitle == "How Pickroute works" && about.Contains("<TextBlock Text=\"Is it safe?\"") && Langs.All(l => !Loc.Load(l).ContainsKey("Is Pickroute safe?")), "");
        check("Seguro: depois de verificar, Compare on GitHub abre a release dessa versão (só quando havia uma para comparar), aceite pelo AboutUrlOk",
            pane.Contains("<Button x:Name=\"SafeReleaseLink\"") && pane.Contains("Visibility=\"Collapsed\"") && aboutCs.Contains("releaseLink.Tag = FileCheck.ReleaseUrl(AppInfo.Version);")
            && MainWindow.AboutUrlOk(FileCheck.ReleaseUrl("1.2.0")) && MainWindow.ReleaseLinkShows(FileCheckResult.Official) && MainWindow.ReleaseLinkShows(FileCheckResult.Different)
            && !MainWindow.ReleaseLinkShows(FileCheckResult.NoRelease) && !MainWindow.ReleaseLinkShows(FileCheckResult.NoNetwork) && !MainWindow.ReleaseLinkShows(FileCheckResult.NotSigned)
            && Src("Views", "MainWindow.Safe.cs").Contains("SafeFileResult.Visibility = SafeReleaseLink.Visibility = Visibility.Collapsed;"), "");
        check("Seguro: a resposta do Check this file é curta nos dois sítios, com o SHA-256 na dica",
            FileCheck.Text(FileCheckResult.Official, "1.2.0").StartsWith("File verified: it matches the signed Pickroute 1.2.0 release.")
            && FileCheck.Text(FileCheckResult.Official, "1.2.0").Length < 130 && FileCheck.Text(FileCheckResult.Different, "1.2.0").Length < 120
            && aboutCs.Contains("result.ToolTip = \"SHA-256: \" + sha.ToLowerInvariant();"), FileCheck.Text(FileCheckResult.Official, "1.2.0").Length.ToString());
        check("Seguro: o link Privacy and security lê-se como link (Accent e o ícone de abrir fora) e tem nome para leitores de ecrã",
            pane.Contains("Foreground=\"{StaticResource Accent}\" AutomationProperties.Name=\"Privacy and security\"") && pane.Contains("<Run Text=\"Privacy and security\"/><Run Text=\"  &#xE8A7;\""), "");
        check("Seguro: o Undo system changes de que a página fala existe no About",
            about.Contains("Content=\"Undo system changes…\"") && Texts.SafeUndoText.Contains("Undo system changes") && Texts.SafeUndoText.Contains("Settings > About"), "");
        check("Seguro: a caixa tem largura fixa e cabe na janela mais pequena", pane.Contains("Style=\"{StaticResource DialogGroup}\" Width=\"560\""), "");
    }

    // Os textos: curtos, nas 4 línguas, sem travessões
    static void Textos(Action<string, bool, string> check)
    {
        var keys = new[] { Texts.SafeTitle, Texts.SafeSub, Texts.SafeAdmin, Texts.SafeAdminText, Texts.SafeUndo, Texts.SafeUndoText, Texts.SafeCheckText, Texts.SafeContinue,
            Texts.SafeVacText, "Check this file", "Privacy and security" };
        var falta = Langs.SelectMany(l => { var t = Loc.Load(l); return keys.Where(k => !t.ContainsKey(k) || string.IsNullOrWhiteSpace(t[k])).Select(k => l + ": " + k); }).ToList();
        check("Seguro: os textos da página estão nas 4 línguas", falta.Count == 0, string.Join(" | ", falta));
        check("Seguro: o admin e a firewall em palavras simples (o que faz e porquê)",
            Texts.SafeAdminText.Contains("firewall rules and routes") && Texts.SafeAdminText.Contains("block the regions") && Texts.SafeAdminText.Contains("CS2 through your phone")
            && Texts.SafeAdminText.Contains("open without admin unless you tick As admin"), "");
        check("Seguro: nada diz que os programas nunca abrem como admin (o Open with CS2 tem a caixa As admin)",
            !Src("MainWindow.xaml").Contains("never as admin") && !Texts.SafeAdminText.Contains("never as admin") && Src("MainWindow.xaml").Contains("Programs you add open without admin unless you tick As admin."), "");
        // 7 dez.: o Check this file explica o Unknown publisher (sem certificado pago) e aponta para o hash, o VirusTotal e a attestation
        check("Seguro: curta (as linhas em menos de 220 caracteres cada, três linhas de texto na caixa)",
            Texts.SafeAdminText.Length < 220 && Texts.SafeUndoText.Length < 220 && Texts.SafeCheckText.Length < 220 && Texts.SafeVacText.Length < 220,
            Texts.SafeAdminText.Length + " " + Texts.SafeUndoText.Length);
        var all = keys.Concat(Langs.SelectMany(l => keys.Select(k => Loc.Load(l).GetValueOrDefault(k) ?? ""))).ToList();
        check("Seguro: sem travessões", all.All(s => !s.Contains('—') && !s.Contains('–')), "");
    }

    // 1.4: a caixa Keep changing já está por baixo do Change IP; a frase depois de um IP na mesma faixa manda para lá
    static void RangeNote(Action<string, bool, string> check)
    {
        var phone = Src("Views", "MainWindow.Phone.cs");
        const string now = "If the server banned that range, change again or tick \\\"Keep changing until the IP is in a new range\\\" under Change IP.";
        check("Faixa: a frase manda para a caixa por baixo do Change IP, não para o Settings", phone.Contains(now) && !phone.Contains("new range\\\" in Settings."), "");
        var en = now.Replace("\\\"", "\"");
        check("Faixa: a frase nova está nas 4 línguas e a velha saiu", Langs.All(l => Loc.Load(l) is var t && t.ContainsKey(en)
            && !t.ContainsKey("If the server banned that range, change again or turn on \"Keep changing until the IP is in a new range\" in Settings.")), "");
        var xaml = Src("MainWindow.xaml");
        check("Faixa: a caixa está mesmo por baixo do Change IP (New16Row, visível com o botão)",
            xaml.Contains("<DockPanel x:Name=\"New16Row\"") && xaml.Contains("Visibility=\"{Binding Visibility, ElementName=ChangeIpBtn}\""), "");
    }
}
