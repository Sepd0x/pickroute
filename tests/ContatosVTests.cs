#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// (1) O Closest 3 escolhe por um só tipo de medição feita na mesma ronda, nunca
// conta "no answer" como 0 e uma região fraca por perda não ganha pela média; (2) a linha da última medição diz a ligação e marca como
// antigo, sem apagar, quando a ligação muda; (3) Regions > Copy diagnostics sem IP, contas, nomes de presets nem pastas do utilizador;
// (4) Settings > Privacy > What the app contacts, com a lista conferida contra cada endereço do código (como o docs/TELEMETRY.md).
// E a release: a partir da 1.1.0 só leva o Pickroute.exe, e a app monta os endereços com esse nome.
static class ContatosVTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static RegionQuality Q(int lost, int avg, int jitter = 1, int sent = 20) => new(sent, lost, avg, jitter);

    public static void Run(Action<string, bool, string> check)
    {
        // ---------------- (1) Closest 3: uma ronda, um tipo de número
        var rows = new (string, int, RegionQuality?)[]
        {
            ("a", 30, Q(0, 25)),            // testada, boa
            ("b", 31, Q(19, 10)),           // 1 resposta em 20: média baixa, mas fraca por perda
            ("c", 32, Q(4, 15)),            // 20% de perda: fraca por perda, não ganha
            ("d", 33, Q(0, 40)),
            ("e", 34, Q(0, 50)),
            ("f", 5, null),                 // ping de 1 eco de um Refresh antigo, não testada nesta ronda
            ("g", -1, Q(20, 0)),            // sem resposta: média 0, nunca conta como 0
        };
        var t = Regions.ClosestOfRound(rows!, testRound: true, 3);
        check("Closest 3: depois do teste, só as testadas, pela média, sem as fracas por perda nem as sem resposta", t.Ids.SequenceEqual(new[] { "a", "d", "e" }) && t.FromTest
            && t.Measured == 6 && t.Valid == 3, string.Join(",", t.Ids));
        var r = Regions.ClosestOfRound(rows!, testRound: false, 3);
        check("Closest 3: depois de um Refresh, só o ping desse Refresh (o sem resposta fica de fora)", r.Ids.SequenceEqual(new[] { "f", "a", "b" }) && !r.FromTest && r.Valid == 6, string.Join(",", r.Ids));
        var poucas = Regions.ClosestOfRound(new (string, int, RegionQuality?)[] { ("a", 20, Q(0, 20)), ("b", 25, Q(10, 22)), ("c", 30, null) }!, true, 3);
        check("Closest 3: com menos de três válidas não escolhe e diz quantas mediu", poucas.Ids.Count == 1 && poucas.Measured == 2 && poucas.Valid == 1, string.Join(",", poucas.Ids));
        var nunca = Regions.ClosestOfRound(new (string, int, RegionQuality?)[] { ("x", -2, null), ("y", -1, null), ("z", 40, null) }!, false, 3);
        check("Closest 3: não medida (-2) e sem resposta (-1) nunca entram", nunca.Ids.SequenceEqual(new[] { "z" }) && nunca.Measured == 2, "");
        check("Closest 3: o limite da perda é o mesmo do 'weak'", Quality.BadLossPct == 20 && Q(4, 15).Level == QualityLevel.Bad && Q(3, 15).Level != QualityLevel.Bad, "");
        var now = DateTime.Now;
        check("Closest 3: o teste é a ronda mais nova só se veio depois do Refresh e mediu alguma", MainWindow.TestIsNewest(now, now, 3) && !MainWindow.TestIsNewest(now, now.AddSeconds(1), 3)
            && !MainWindow.TestIsNewest(default, default, 0) && !MainWindow.TestIsNewest(now, now, 0), "");
        check("Closest 3: a mensagem diz porquê e o que fazer", MainWindow.ClosestTestText(5, 2).Contains("5 regions") && MainWindow.ClosestTestText(5, 2).Contains("Refresh"), MainWindow.ClosestTestText(5, 2));
        var reg = Read("src", "Views", "MainWindow.Regions.cs");
        check("Closest 3: o Closest 3 lê da ronda certa e recusa números de outra ligação", reg.Contains("Regions.ClosestOfRound(ClosestRows(state), TestIsNewest(state), 3)")
            && reg.Contains("if (Stale()) { Toast(") && !reg.Contains("Regions.Closest(MeasuredPings(state), 3)"), "");
        check("Closest 3: o teste guarda que regiões mediu", Read("src", "Views", "MainWindow.RegionTest.cs").Contains("state.TestedIds = results.Keys.ToHashSet();"), "");

        // ---------------- (2) a última medição: hora, ligação, antiga quando a ligação muda
        var at = DateTime.Now.AddMinutes(-2);
        check("Última medição: o teste diz a ligação", MainWindow.TestSourceText(false, 0, 0, at, at, MainWindow.PathText(false, false)) is { } s1 && s1.Contains(" through the phone (estimated ping, not the game's own ping)")
            && MainWindow.TestSourceText(false, 0, 0, at, at, MainWindow.PathText(true, false))!.Contains(" without the phone ("), "");
        check("Última medição: as palavras da ligação são as da página", MainWindow.PathText(true, true) == " on the phone's connection (the PC has no other network)" && MainWindow.PathText(true, false) == " without the phone", "");
        check("Última medição: antiga só quando a ligação mudou", MainWindow.StaleText(true) == " · old: the connection changed since" && MainWindow.StaleText(false) == ""
            && MainWindow.PingsStale(true, pingedHome: false, nowHome: true) && !MainWindow.PingsStale(true, true, true), "");
        check("Última medição: os números já não se apagam quando a ligação muda; com a página aberta mede outra vez", !reg.Contains("r.PingMs = -2; r.Quality = null;")
            && reg.Contains("if (PageRegions.IsVisible && PingVia?.LocalIp != null) _ = PingRegions(quiet: true);") && reg.Contains("+ path + old"), "");

        // ---------------- (3) Copy diagnostics: sem IP, contas, presets nem pastas do utilizador
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var d = new MainWindow.RegionDiag("1.1.0", "Counter-Strike 2 (730)", null, "in place, checks out", new[] { "fra", "ams", "vie" }, 30, 1234567, DateTime.Now.AddMinutes(-6), false,
            "test", DateTime.Now.AddMinutes(-1), false, false, true,
            $"Couldn't change the Firewall: access denied for 203.0.113.5 at {profile}\\AppData\\Local\\x and C:\\Users\\someone\\cs2.exe, account nightfall_main");
        var txt = MainWindow.RegionsDiagnostics(d, new[] { "nightfall_main" }, DateTime.Now);
        check("Copy diagnostics: diz versão, jogo, Firewall, regra, regiões, idade da lista, medição e erro", txt.Contains("Pickroute 1.1.0") && txt.Contains("Game: Counter-Strike 2 (730)")
            && txt.Contains("Windows Firewall: on") && txt.Contains("Region rule: in place, checks out") && txt.Contains("Allowed: 3 of 30 (fra, ams, vie)")
            && txt.Contains("Valve's list: revision 1234567, read 6 min ago") && txt.Contains("Last measurement: Test each region (ICMP), 1 min ago, through the phone, old: the connection changed since")
            && txt.Contains("Last error on the page: Couldn't change the Firewall"), txt);
        check("Copy diagnostics: sem IP, sem a conta, sem a pasta do utilizador", !txt.Contains("203.0.113.5") && !txt.Contains("nightfall_main") && !txt.Contains(profile, StringComparison.OrdinalIgnoreCase)
            && !txt.Contains("someone") && !txt.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && txt.Contains("%USERPROFILE%"), txt);
        check("Copy diagnostics: os presets nem entram (o que se copia não tem onde os pôr)", typeof(MainWindow.RegionDiag).GetProperties().All(p => !p.Name.Contains("Preset")), "");
        var diag = Read("src", "Views", "MainWindow.RegionDiag.cs");
        check("Copy diagnostics: a regra lê-se como no 30 s (Firewall.Verify) e o texto passa pelas máscaras do Save bug report", diag.Contains("Firewall.Verify(r)") && diag.Contains("Rec.Scrub(text, personal)")
            && diag.Contains("PersonalWords().ToList()"), "");
        var xaml = Read("src", "MainWindow.xaml");
        // na dobra do aviso, com a linha da regra: abre-se sozinha quando a regra falha; na fila de cima, em russo, empurrava o Refresh para fora
        var fold = xaml[xaml.IndexOf("x:Name=\"RegionsWarningFold\"", StringComparison.Ordinal)..xaml.IndexOf("x:Name=\"RegionsTipFold\"", StringComparison.Ordinal)];
        check("Copy diagnostics: o botão é uma palavra (LinkBtn) na Regions, junto da linha da regra", fold.Contains("x:Name=\"RegionsDiagBtn\" Style=\"{StaticResource LinkBtn}\"")
            && fold.IndexOf("x:Name=\"RegionsDiagBtn\"", StringComparison.Ordinal) > fold.IndexOf("x:Name=\"RegionsRule\"", StringComparison.Ordinal), "");

        // ---------------- (4) What the app contacts: cada endereço do código na lista, nenhum a mais
        var code = Directory.GetFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|Privado)[\\/]")).Select(File.ReadAllText).ToList();
        var inCode = code.SelectMany(c => Regex.Matches(c, @"https?://([A-Za-z0-9.-]+\.[A-Za-z]{2,})").Select(m => m.Groups[1].Value.ToLowerInvariant()))
            .Concat(SteamWeb.Hosts).Append(Net.EchoIp).Distinct().ToList();
        var listed = Contacts.Hosts.ToList();
        var semLinha = inCode.Where(h => !listed.Contains(h, StringComparer.OrdinalIgnoreCase) && !Contacts.BrowserOnly.Contains(h)).ToList();
        var orfas = listed.Where(h => !inCode.Contains(h, StringComparer.OrdinalIgnoreCase)).ToList();
        check("What the app contacts: cada endereço que o código contacta está na lista", inCode.Count > 10 && semLinha.Count == 0, string.Join(", ", semLinha));
        check("What the app contacts: a lista não tem endereços que o código já não usa", orfas.Count == 0, string.Join(", ", orfas));
        check("What the app contacts: o que só abre no browser não é contado como contactado", Contacts.BrowserOnly.All(h => !listed.Contains(h)) && inCode.Contains("leetify.com"), "");
        var doc = Read("docs", "TELEMETRY.md");
        var sec = doc[doc.IndexOf("\n## What the app contacts", StringComparison.Ordinal)..];
        check("What the app contacts: docs/TELEMETRY.md tem a mesma lista, cada endereço e cada linha", listed.All(h => sec.Contains($"`{h}`")) && Contacts.All.All(c => sec.Contains(c.What.TrimEnd('.')))
            && Regex.Matches(sec, @"^\| (?!Service|---)", RegexOptions.Multiline).Count == Contacts.All.Length, "");
        check("What the app contacts: a procura contada (/v1/latest) está lá", Contacts.All.Any(c => c.Hosts.Contains("stats.cs2ipchanger.workers.dev") && c.What.Contains("update check")), "");
        var tudo = new Contacts.State(true, true, true, true, true, true, SteamGames: true, DiscordOwnApp: true, Discord: true, DataUpdates: true);
        var nada = new Contacts.State(false, false, false, false, false, false);
        var on = MainWindow.ContactLines(tudo).ToList();
        var off = MainWindow.ContactLines(nada).ToList();
        // a configuração do projeto do GitHub é a única que liga com uma definição desligada (só com a contagem da procura desligada)
        check("What the app contacts: o GitHub da configuração do projeto só com a procura ligada e a contagem desligada", MainWindow.ContactLines(tudo with { CountUpdates = false })
            .Single(l => l.Hosts.Contains("raw.githubusercontent.com")).On == "On now" && on.Single(l => l.Hosts.Contains("raw.githubusercontent.com")).On == "Off now", "");
        check("What the app contacts: diz ligado ou desligado com as definições de agora", on.Count == Contacts.All.Length && on.All(l => l.On == "On now" || l.Hosts.Contains("raw.githubusercontent.com"))
            // 1.2.4: mais as respostas do programador, que não dependem de nenhuma definição (só de relatórios enviados)
            && off.Count(l => l.On == "On now") == 6 && off.Where(l => l.On == "On now").All(l => l.Name is "Steam" or "Valve's relays" || l.What.StartsWith("Feature ideas", StringComparison.Ordinal)
                || l.What.StartsWith("Report a problem", StringComparison.Ordinal) || l.What.StartsWith("Replies from the developer", StringComparison.Ordinal)
                || l.What.StartsWith("The test under load", StringComparison.Ordinal)), string.Join("; ", off.Select(l => l.Name + "=" + l.On)));
        check("What the app contacts: sem o telemóvel, os sites do IP, o ipwho.is e o Google ficam desligados", MainWindow.ContactLines(tudo with { Phone = false })
            .Where(l => l.Hosts.Contains("ipify") || l.Hosts.Contains("ipwho.is") || l.Hosts.Contains("dl.google.com")).All(l => l.On == "Off now"), "");
        var privacy = xaml[xaml.IndexOf("Header=\"Privacy\"", StringComparison.Ordinal)..xaml.IndexOf("Header=\"Pages\"", StringComparison.Ordinal)];
        // no painel do See what is sent (o que vai, e para onde): a Privacy fica com as 7 coisas para clicar que o DESIGN.md deixa
        var painel = privacy[privacy.IndexOf("x:Name=\"StatsPreview\"", StringComparison.Ordinal)..];
        check("What the app contacts: Settings > Privacy > What the app contacts, só de leitura, por baixo do que é enviado", painel.Contains("<TextBlock Text=\"What the app contacts\"")
            && painel.Contains("<TextBlock x:Name=\"ContactsText\"") && !privacy.Contains("<Expander") && Read("src", "Views", "MainWindow.Telemetry.cs").Contains("ShowContacts();   // What the app contacts, under what is sent"), "");

        // ---------------- textos nas 4 línguas
        var keys = new[] { "Copy diagnostics", "What the app contacts", "On now", "Off now", " · old: the connection changed since", " · tested {0}{1} (estimated ping, not the game's own ping)",
            "Diagnostics copied. No IPs, accounts, preset names or user folders in them.", "The ping on the page was measured on another connection. Press Refresh to measure it on the one the game uses now.",
            "The last test measured {0} and only {1} gave a usable result (answers, under 20% loss). Press Refresh to measure every region, then Closest 3 again." }
            .Concat(Contacts.All.Select(c => c.What)).Concat(new[] { "Pickroute's server", "Public IP", "Valve's relays", "Your servers" }).ToList();
        foreach (var lang in LocTests.Translated)
        {
            var tr = Loc.Load(lang);
            var falta = keys.Where(k => !tr.ContainsKey(k) || tr[k].Length == 0).ToList();
            check($"Textos: {lang} tem os textos novos", falta.Count == 0 && tr[" · tested {0}{1} (estimated ping, not the game's own ping)"].Contains("{1}"), string.Join(" | ", falta));
        }

        // ---------------- A release só com o Pickroute.exe
        var redir = Updater.FromLatestRedirect(new Uri("https://github.com/Sepd0x/pickroute/releases/tag/v1.1.1"))!;
        check("Release: o redirect monta o Pickroute.exe, o .sha256 e o .sig", redir.ExeUrl == "https://github.com/Sepd0x/pickroute/releases/download/v1.1.1/Pickroute.exe"
            && redir.ShaUrl == redir.ExeUrl + ".sha256" && redir.SigUrl == redir.ExeUrl + ".sha256.sig" && redir.Asset == "Pickroute.exe", redir.ExeUrl);
        var w = Updater.FromWorker("{\"stable\":\"v99.0.0\",\"test\":null}", false, "1.1.0")!;
        check("Release: a procura pelo Worker também", w.ExeUrl.EndsWith("/v99.0.0/Pickroute.exe") && w.Asset == "Pickroute.exe", w.ExeUrl);
        string Asset(string name) => $"{{\"name\":\"{name}\",\"browser_download_url\":\"https://github.com/Sepd0x/pickroute/releases/download/v1.1.1/{name}\",\"size\":100}}";
        var api = Updater.PickLatest($"[{{\"tag_name\":\"v1.1.1\",\"html_url\":\"https://github.com/Sepd0x/pickroute/releases/tag/v1.1.1\",\"assets\":[{Asset("Pickroute.exe")},{Asset("Pickroute.exe.sha256")},{Asset("Pickroute.exe.sha256.sig")}]}}]")!;
        check("Release: a API funciona com só o Pickroute.exe", api.Asset == "Pickroute.exe" && api.ExeUrl!.EndsWith("/Pickroute.exe") && api.SigUrl!.EndsWith("/Pickroute.exe.sha256.sig")
            && MainWindow.NoInstallReason(api, true) == null, api.ExeUrl ?? "");
        var semExe = Updater.PickLatest("[{\"tag_name\":\"v1.1.1\",\"assets\":[]}]")!;
        check("Release: sem exe, a mensagem nomeia o Pickroute.exe", MainWindow.NoInstallReason(semExe, true)!.Contains("Pickroute.exe"), MainWindow.NoInstallReason(semExe, true) ?? "");
        check("Release: o .sha256 do Pickroute.exe é lido com esse nome", Updater.ParseSha256(new string('a', 64) + "  Pickroute.exe\n", "Pickroute.exe") == new string('a', 64)
            && Updater.ParseSha256(new string('a', 64) + "  CS2IPChanger.exe\n", "Pickroute.exe") == null, "");
        var rel = Read(".github", "workflows", "release.yml");
        check("Release: o workflow só põe o Pickroute.exe e o seu .sha256 na release", rel.Contains("$files = 'out/Pickroute.exe', 'out/Pickroute.exe.sha256'") && !rel.Contains("Move-Item")
            && rel.Contains("subject-path: out/Pickroute.exe") && !rel.Contains("'out/CS2IPChanger.exe'") && !rel.Contains("CS2IPChanger.exe.sha256"), "");
        var key = Read("tools", "release-key.mjs");
        check("Release: o release-key assina um ficheiro só", key.Contains("const EXES = ['Pickroute.exe'];") && !key.Contains("'CS2IPChanger.exe'"), "");
        check("Release: o VirusTotal lê o Pickroute.exe (e o nome antigo nas releases de antes)", Read(".github", "workflows", "virustotal.yml").Contains("-p Pickroute.exe || gh release download"), "");
        check("Release: o Worker só dá tags de releases com o Pickroute.exe", Read("worker", "stats", "src", "latest.js").Contains("const EXE = 'Pickroute.exe';"), "");
        check("Release: o exe instalado também se chama Pickroute.exe; as releases antigas ainda se leem", AppIds.ExeName == "Pickroute.exe" && Updater.AssetNames.SequenceEqual(new[] { "Pickroute.exe", "CS2IPChanger.exe" }), "");
        check("Release: o CHANGELOG diz às betas o que fazer", Read("CHANGELOG.md").Contains("The betas up to beta.14 can't update themselves to it") && Read("docs", "RELEASING.md").Contains("From 1.1.0 that is the only exe on a release"), "");
    }
}
