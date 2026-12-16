using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT;
using SRT.Core;

// O cartão para partilhar (src/Core/ShareCard.cs, src/Views/ShareCardView.cs): uma regra por teste. Nada de IP, operador, rede,
// conta, servidor ou caminho na imagem; textos honestos quando o telemóvel é pior; o modo streamer tira a cidade e a data; o
// "CS2 max ping" do Network test (o Matchmaking Doctor); o ban vencido só conta com um IP novo pelo telemóvel.
static class CartaoPartilharTests
{
    // IPs de documentação e nomes inventados: o que o cartão nunca pode mostrar
    static readonly string[] Pessoal = { "198.51.100.23", "203.0.113.7", "2001:db8::1", "Vodafone", "MEO", "MyHotspot-5G", "player_one", "Jogador Dois",
        "EXAMPLE.GG | Retakes #3", "Lisboa", "DESKTOP-ABC123" };

    static ShareFacts Ban(int? phone, int? home, bool showCity = true, bool hide = false) => new()
    {
        Kind = ShareKind.BanBeaten, NewRange = true, Continent = "Europe", City = "Madrid", Place = showCity ? SharePlace.City : SharePlace.Region, Hide = hide,
        When = new DateTime(2026, 12, 4, 21, 10, 0),
        Phone = phone == null ? null : new ShareSide(phone, 6, 0, BloatGrade.B), Home = home == null ? null : new ShareSide(home, 2, 0, BloatGrade.A),
    };

    static ShareFacts Compare(int? phone, int? home) => Ban(phone, home) with { Kind = ShareKind.Compare, NewRange = null };

    public static void Run(Action<string, bool, string> check)
    {
        Regras(check);
        MaxPingLinha(check);
        BanVencido(check);
        Fonte(check);
        Imagem(check);
    }

    static void Regras(Action<string, bool, string> check)
    {
        // 1. Nada pessoal: o cartão só leva números, palavras da app e um sítio da lista da Valve
        var cards = new[] { Ban(52, 18), Ban(null, null), Compare(52, 18), Compare(12, 30), Compare(20, 22), Ban(40, null, hide: true) }.Select(ShareCard.Build).ToList();
        var leaks = cards.SelectMany(c => ShareCard.Leaks(c, Pessoal)).ToList();
        check("Cartão: nenhum IP, operador, rede, conta, servidor ou nome do PC no texto", leaks.Count == 0, string.Join(" | ", leaks));
        check("Cartão: leva sempre a marca do site", cards.All(c => c.Site == "sepd0x.github.io/pickroute"), "");

        // 2. O detetor apanha o que tem de apanhar
        check("Cartão: o detetor apanha um IPv4", ShareCard.Leak("from 198.51.100.23 now", null) == "198.51.100.23", "");
        check("Cartão: o detetor apanha um IPv6", ShareCard.Leak("via 2001:db8::1", null) != null, "");
        check("Cartão: o detetor apanha um caminho", ShareCard.Leak(@"C:\Users\x\file", null) != null && ShareCard.Leak("steamapps/common", null) != null, "");
        check("Cartão: o detetor apanha um nome, sem olhar a maiúsculas", ShareCard.Leak("back in on example.gg | retakes #3", Pessoal) != null && ShareCard.Leak("hi PLAYER_ONE", Pessoal) == "player_one", "");
        check("Cartão: o detetor não confunde palavras dentro de outras nem horas", ShareCard.Leak("MEOW 21:10 · 4 Dec 2026", new[] { "MEO" }) == null, "");
        check("Cartão: o detetor ignora palavras de menos de 3 letras", ShareCard.Leak("A+ grade", new[] { "A", "" }) == null, "");

        // 3. Uma cidade que é a de casa (ou um nome) sai do cartão; o título nunca
        var lisboa = ShareCard.Build(Ban(52, 18) with { City = "Lisboa" });
        var safe = ShareCard.Safe(lisboa, Pessoal);
        check("Cartão: a cidade de casa sai do cartão (a região fica)", safe != null && !safe.Chips.Any(c => c.Contains("Lisboa")) && safe.Chips.Contains("Europe")
            && ShareCard.Leaks(safe, Pessoal).Count == 0, string.Join(",", safe?.Chips ?? new List<string>()));
        check("Cartão: com um título que deixasse fugir algo, não há cartão", ShareCard.Safe(lisboa with { Headline = "Back in on 203.0.113.7" }, Pessoal) == null, "");

        // 4. Honesto quando o telemóvel é pior, e um relatório, não uma gabarolice
        var worse = ShareCard.Build(Ban(52, 18));
        var worseText = string.Join(" ", worse.All());
        check("Cartão: telemóvel pior diz que os dados móveis têm mais ping, e o que se ganhou", worse.Note == "Mobile data usually has a higher ping than home. The trade-off here: a new IP.", worse.Note);
        check("Cartão: telemóvel pior mostra a diferença com o sinal +", worse.Diff == "+34 ms against home", worse.Diff);
        check("Cartão: telemóvel pior nunca diz melhor, mais rápido nem ping mais baixo",
            !Regex.IsMatch(worseText, @"\b(better|faster|lower|less lag|beats?|boost)\b", RegexOptions.IgnoreCase), worseText);
        check("Cartão: nenhum cartão diz banido, contornar, evitar nem o nome de uma conta",
            new[] { Ban(52, 18), Ban(null, null), Compare(52, 18) }.Select(ShareCard.Build).SelectMany(c => c.All())
                .All(x => x == null || !Regex.IsMatch(x, @"\b(banned|bypass|evad\w*|evasion|unban\w*|account)\b", RegexOptions.IgnoreCase)), "");
        var cmpWorse = ShareCard.Build(Compare(52, 18));
        check("Cartão: comparação com o telemóvel pior também diz como é, sem promessas",
            cmpWorse.Note == "Mobile data usually has a higher ping than home, and here it does." && cmpWorse.Headline == "Home vs. mobile data" && cmpWorse.HeadlineGood == null, cmpWorse.Note);
        check("Cartão: o ban é um relatório: bloqueado e ligado com um IP novo, o verde só na segunda frase",
            worse.Headline == "Old IP blocked." && worse.HeadlineGood == "Connected on a new IP." && worse.Kicker == "CS2 connection report", worse.Headline);
        check("Cartão: casa e telemóvel tal como são", worse.Home.Ping == "18 ms" && worse.Phone.Ping == "52 ms" && worse.Phone.Detail.Contains("Bufferbloat B")
            && worse.Home.Detail == "Jitter 2 ms   Loss 0 %   Bufferbloat A", worse.Home.Detail);
        check("Cartão: ping mais baixo só quando é mais baixo por mais de 5 ms, e mesmo aí lembra que costuma ser mais alto",
            ShareCard.Build(Compare(12, 30)).Note == "Lower ping on the phone this time. Mobile data usually has a higher one." && ShareCard.Build(Compare(12, 30)).Diff == "−18 ms against home"
            && ShareCard.Build(Compare(20, 24)).Note.StartsWith("About the same") && ShareCard.Build(Compare(24, 20)).Diff == "about the same as home", "");
        check("Cartão: sem os dois pings não compara nada",
            ShareCard.Build(Compare(30, null)).Note.StartsWith("Home not measured, so nothing is compared.") && ShareCard.Build(Compare(null, 30)).Note.StartsWith("Phone not measured")
            && ShareCard.Build(Compare(30, null)).Diff == null && !ShareCard.Build(Ban(null, null)).HasNumbers, "");
        check("Cartão: a linha honesta está sempre lá, também sem medida",
            new[] { Ban(52, 18), Ban(null, null), Compare(30, null), Compare(12, 30) }.Select(ShareCard.Build).All(c => c.Note.Contains("Mobile data usually has a higher")), "");
        check("Cartão: diz o que a app é e onde a ter", worse.Tagline == "Free Windows app · CS2 through your phone's mobile data" && worse.Footer.StartsWith("No IPs or names on this card"), "");
        check("Cartão: o cartão do ban nunca leva a data (com a hora, um admin podia cruzá-la)", !worse.Footer.Contains("2026") && cmpWorse.Footer.Contains("4 Dec 2026"), worse.Footer);

        // 5. Lugar: a região sempre, a cidade só se pedida, nunca escondido; só continentes da lista
        check("Cartão: cidade só quando pedida", ShareCard.Build(Ban(52, 18, showCity: false)).Chips.Contains("Europe") && !ShareCard.Build(Ban(52, 18, showCity: false)).Chips.Any(c => c.Contains("Madrid"))
            && ShareCard.Build(Ban(52, 18)).Chips.Contains("Europe · Madrid"), "");
        var hidden = ShareCard.Build(Compare(52, 18) with { Hide = true });
        check("Cartão: com Hide usernames ou modo streamer, sem cidade e sem data",
            !string.Join(" ", hidden.All()).Contains("Madrid") && !hidden.Footer.Contains("2026") && hidden.Chips.Contains("Europe"), hidden.Footer);
        check("Cartão: sem escolher, nem região nem cidade", ShareCard.Build(Ban(52, 18) with { Place = SharePlace.None }).Chips.SequenceEqual(new[] { "New IP, new range" })
            && ShareCard.Build(Compare(52, 18) with { Place = SharePlace.None }).Chips.Count == 0, "");
        check("Cartão: um continente fora da lista não aparece", ShareCard.Place(Ban(1, 1) with { Continent = "Rua das Flores" }) == null, "");
        check("Cartão: o ban diz se o IP novo é de outra faixa, e di-lo quando é da mesma",
            ShareCard.Build(Ban(1, 1)).Chips[0] == "New IP, new range" && ShareCard.Build(Ban(1, 1) with { NewRange = false }).Chips[0] == "New IP, same range"
            && ShareCard.Build(Ban(1, 1) with { NewRange = null }).Chips[0] == "New IP", "");
        check("Cartão: o nome do ficheiro só tem a data", ShareCard.FileName(new DateTime(2026, 12, 4)) == "pickroute-result-2026-12-04.png", "");

        // 6. Os números do teste sob carga guardam o jitter, a perda e a região (só o id da lista da Valve)
        var r = new BloatResult("phone", RegionQuality.From(new[] { 40, 46, 42, -1 }), null, null, null);
        var load = NetLoad.From(r, DateTime.UtcNow, true, "mad");
        check("Cartão: o teste sob carga guarda o jitter, a perda e a região", load.IdleMs == 43 && load.IdleJitterMs == 5 && load.IdleLossPct == 25 && load.Region == "mad",
            $"{load.IdleMs} {load.IdleJitterMs} {load.IdleLossPct} {load.Region}");
        check("Cartão: uma região que não é um id não fica", NetLoad.From(r, DateTime.UtcNow, true, "198.51.100.23")?.Region == null && NetLoad.From(r, DateTime.UtcNow, true, "C:\\x")?.Region == null
            && NetLoad.From(r, DateTime.UtcNow, true, "2001:db8::1")?.Region == null && NetLoad.From(r, DateTime.UtcNow, true, "-x")?.Region == null
            && NetLoad.From(r, DateTime.UtcNow, true, new string('a', 65))?.Region == null, "");
        // Os ids que a página Regions dá (cidade-país) ficam: é com eles que o cartão encontra a cidade e o continente
        var grupos = Regions.Group(Regions.Parse(File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "fixtures", "sdrconfig.json")), DateTime.UtcNow));
        var recusados = grupos.Where(g => NetLoad.From(r, DateTime.UtcNow, true, g.Id)?.Region != g.Id).Select(g => g.Id).ToList();
        check("Cartão: o teste sob carga guarda o id cidade-país de todas as regiões da lista", grupos.Count > 10 && recusados.Count == 0
            && NetLoad.From(r, DateTime.UtcNow, true, "madrid-spain")?.Region == "madrid-spain" && NetLoad.From(r, DateTime.UtcNow, true, "são-paulo-brazil")?.Region == "são-paulo-brazil",
            string.Join(", ", recusados));
        check("Cartão: sem resposta em repouso, o lado não conta", ShareSide.Of(new NetLoad { Error = "no-answer" }) == null && ShareSide.Of(null) == null
            && ShareSide.Of(load) is { PingMs: 43, JitterMs: 5, LossPct: 25 }, "");
    }

    static void MaxPingLinha(Action<string, bool, string> check)
    {
        var regions = new List<RegionPing>
        {
            new("Madrid", new[] { "mad" }, true, 32),
            new("London", new[] { "lhr" }, false, 45),
        };
        // Londres pela tabela do CS2 (32 de Madrid + 13): o ping direto da app já não conta para as desligadas.
        // Mudado a 16 dez.: o vizinho era Paris, que é só relay (sem servidores do CS2) e por isso já não fecha o intervalo; os números são os mesmos
        var table = MaxPing.ReadTable(new[] { "Measured RTT to 2 POPs.  mm_dedicated_search_maxping=150", "  mad: 32ms via direct route", "  lhr: 45ms via mad (front=32ms, back=13ms)" });
        var range = MaxPing.Range(regions, table);
        check("Max ping: tudo ligado não verifica nada", Diagnosis.MaxPingLine(range, 150, 0).Level == DiagLevel.Skipped, "");
        check("Max ping: sem ping não verifica nada", Diagnosis.MaxPingLine(null, 150, 1).Level == DiagLevel.Skipped, "");
        check("Max ping: sem o valor do CS2 diz o que pôr, sem alarme", Diagnosis.MaxPingLine(range, null, 1) is { Level: DiagLevel.Skipped } s && s.Detail.Contains("between 32 and 44"), "");
        var ok = Diagnosis.MaxPingLine(range, 38, 1);
        check("Max ping: dentro do intervalo está bem", ok.Level == DiagLevel.Ok && ok.Detail == "CS2's max ping (38) fits the regions you allow.", ok.Detail);
        var high = Diagnosis.MaxPingLine(range, 150, 1);
        check("Max ping: o 150 do CS2 deixa entrar Londres, que está desligada: a ver", high.Level == DiagLevel.Warn && high.Detail.Contains("London") && high.Fix.Contains("Max Acceptable Matchmaking Ping"), high.Detail);
        check("Max ping: abaixo da região mais lenta também é a ver", Diagnosis.MaxPingLine(range, 20, 1).Level == DiagLevel.Warn, "");
        var run = NetworkTest.RunOf(new[] { high }, false, SteamVerdict.AllGood, ServiceLevel.Unknown, false, 0, "usb", true, DateTime.UtcNow, 3, null, null);
        check("Max ping: a linha fica no histórico pelo nome, com título e o que fazer", run.Lines.Single().Key == "maxping" && NetworkTest.TitleOf("maxping") == "CS2 max ping"
            && NetworkTest.TodoOf(run, null).Single().How.Contains("Max Acceptable Matchmaking Ping"), "");
        check("Max ping: nunca vai para as estatísticas", !Telemetry.DiagKeys.Contains("maxping") && Telemetry.DiagnosisCounts(new[] { high with { Level = DiagLevel.Bad } }).All(c => !c.Contains("maxping")), "");
    }

    static void BanVencido(Action<string, bool, string> check)
    {
        var bans = new Dictionary<string, ServerBan>
        {
            ["198.51.100.40:27015"] = new() { At = DateTime.Now.AddHours(-2), Name = "EXAMPLE.GG | Retakes #3", Network = "EXAMPLE.GG", Ip = "203.0.113.7" },
            ["198.51.100.41:27015"] = new() { At = DateTime.Now.AddHours(-2), Name = "Other", Ip = null },
        };
        var accounts = new[] { ("player_one", (IEnumerable<KeyValuePair<string, ServerBan>>)bans) };
        var beaten = MainWindow.BeatenBan(accounts, "198.51.100.40:27015", "EXAMPLE.GG | Retakes #3", "EXAMPLE.GG", "192.0.2.9", false);
        check("Ban vencido: entrar com outro IP pelo telemóvel num servidor que baniu o IP antigo conta", beaten?.Ip == "203.0.113.7", beaten?.Ip ?? "null");
        check("Ban vencido: outro servidor da mesma comunidade também conta",
            MainWindow.BeatenBan(accounts, "198.51.100.50:27016", "EXAMPLE.GG | Surf", "EXAMPLE.GG", "192.0.2.9", false) != null, "");
        check("Ban vencido: com o mesmo IP não conta", MainWindow.BeatenBan(accounts, "198.51.100.40:27015", null, null, "203.0.113.7", false) == null, "");
        check("Ban vencido: pela casa não conta (o cartão fala do telemóvel)", MainWindow.BeatenBan(accounts, "198.51.100.40:27015", null, null, "192.0.2.9", true) == null, "");
        check("Ban vencido: sem o IP de agora não conta", MainWindow.BeatenBan(accounts, "198.51.100.40:27015", null, null, null, false) == null, "");
        check("Ban vencido: uma marca à mão (sem IP) não conta", MainWindow.BeatenBan(accounts, "198.51.100.41:27015", "Other", null, "192.0.2.9", false) == null, "");
        bans["198.51.100.40:27015"].Until = DateTime.Now.AddMinutes(-1);
        check("Ban vencido: um ban com tempo que já acabou não conta", MainWindow.BeatenBan(accounts, "198.51.100.40:27015", null, null, "192.0.2.9", false) == null, "");
        check("Ban vencido: a faixa nova diz-se por /16", !IpRange.Same16("203.0.113.7", "192.0.2.9") && IpRange.Same16("203.0.113.7", "203.0.113.200"), "");
    }

    /// <summary>O cartão só lê o que já foi medido: nada nele mexe na rede, na firewall ou nas rotas, nem abre caminho ao cs2.exe.</summary>
    static void Fonte(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        var src = string.Join("\n", new[] { "src/Core/ShareCard.cs", "src/Views/ShareCardView.cs" }.Select(f => File.ReadAllText(Path.Combine(repo, f))));
        check("Cartão: não mexe na rede (sem broker, firewall, rotas, adb nem cs2.exe)",
            !Regex.IsMatch(src, @"NetworkBroker|Firewall\.|Routes\.|Adb\.|cs2\.exe|HttpClient|Ping\(", RegexOptions.IgnoreCase), "");
        var share = File.ReadAllText(Path.Combine(repo, "src/Views/MainWindow.Share.cs"));
        check("Cartão: o botão só lê o histórico e as marcas, não mede nem escreve na rede",
            !Regex.IsMatch(share, @"NetworkBroker|Firewall\.|Routes\.|Adb\.|Bufferbloat\.Run|HttpClient|ApplyRule"), "");
        check("Cartão: o cartão leva as palavras pessoais e os servidores ao detetor", share.Contains("PersonalWords()") && share.Contains("ServerName") && share.Contains("ShareCard.Safe"), "");
        // A app (admin) grava numa pasta que tu escolhes e que outros programas mudam (Imagens): pelo handle, como a exportação dos snapshots
        var xh = File.ReadAllText(Path.Combine(repo, "src/Views/MainWindow.Crosshairs.cs"));
        check("Cartão e miras: Save PNG e Export the list gravam com SafeFile.WriteExport, nunca File.WriteAll*",
            share.Contains("SafeFile.WriteExport(dlg.FileName") && !share.Contains("File.WriteAllBytes(dlg.FileName")
            && xh.Contains("SafeFile.WriteExport(dlg.FileName") && !xh.Contains("File.WriteAllText(dlg.FileName"), "");
        check("Exportações: a cópia de definições e o snapshot também gravam com WriteExport",
            File.ReadAllText(Path.Combine(repo, "src/Core/SettingsBackup.cs")).Contains("SafeFile.WriteExport(zipPath, bytes);")
            && File.ReadAllText(Path.Combine(repo, "src/Core/Steam/Cs2Configs.cs")).Contains("SafeFile.WriteExport(zipPath, ms.ToArray());"), "");
        GravarPorHandle(check);
        PorJuncao(check);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string newFile, string existing, IntPtr security);

    /// <summary>
    /// Prova: a pasta escolhida (Imagens) passa por uma junção posta por um programa sem admin. SafeFile.Write seguia-a e gravava do
    /// outro lado; WriteExport recusa e nada se escreve lá.
    /// </summary>
    static void PorJuncao(Action<string, bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-export-" + Guid.NewGuid().ToString("N")[..8]);
        var alvo = Path.Combine(dir, "so-admins");
        var juncao = Path.Combine(dir, "Imagens");
        Directory.CreateDirectory(alvo);
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{juncao}\" \"{alvo}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            p!.WaitForExit(10000);
            if (!Directory.Exists(juncao)) { check("Exportações: junção de teste criada (mklink /J)", false, ""); return; }
            var recusado = false;
            try { SafeFile.WriteExport(Path.Combine(juncao, "cartao.png"), [1, 2, 3]); } catch (IOException ex) { recusado = ex.Message == SafeFile.ExportLinked; }
            check("Exportações: uma pasta escolhida que passa por uma junção é recusada e nada se grava do outro lado",
                recusado && !File.Exists(Path.Combine(alvo, "cartao.png")), "");
            SafeFile.WriteExport(Path.Combine(dir, "normal.png"), [4]);
            check("Exportações: numa pasta real grava como antes", File.ReadAllBytes(Path.Combine(dir, "normal.png")) is [4], "");
        }
        finally
        {
            try { Directory.Delete(juncao); } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>
    /// Prova do ataque: um programa sem admin deixa no nome que a janela oferece (pickroute-result-AAAA-MM-DD.png) um hard link para um
    /// ficheiro que não pode mudar. Escrito com File.WriteAllBytes, a app (admin) escrevia por cima desse ficheiro; com SafeFile o nome
    /// passa a ser um ficheiro novo e o outro fica como estava.
    /// </summary>
    static void GravarPorHandle(Action<string, bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-cartao-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var alvo = Path.Combine(dir, "so-admins.dll");
            File.WriteAllText(alvo, "original");
            var nome = Path.Combine(dir, ShareCard.FileName(new DateTime(2026, 12, 5)));
            if (!CreateHardLinkW(nome, alvo, IntPtr.Zero)) { Console.WriteLine("SALTO Cartão: hard link (não foi possível criar)"); return; }
            // o que fazia antes: escreve através do hard link
            var antes = Path.Combine(dir, "antes.dll");
            File.WriteAllText(antes, "original");
            var nomeAntes = Path.Combine(dir, "antes.png");
            CreateHardLinkW(nomeAntes, antes, IntPtr.Zero);
            File.WriteAllBytes(nomeAntes, [1, 2, 3]);
            check("Cartão: prova, File.WriteAllBytes escreve através de um hard link", File.ReadAllText(antes) != "original", "");
            SafeFile.Write(nome, [0x89, 0x50, 0x4E, 0x47]);
            check("Cartão: com SafeFile o ficheiro do outro lado do hard link fica como estava", File.ReadAllText(alvo) == "original"
                && File.ReadAllBytes(nome) is [0x89, 0x50, 0x4E, 0x47], File.ReadAllText(alvo));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>A imagem a sério: 2400 por 1260, PNG, e nenhum texto da árvore visual deixa fugir nada.</summary>
    static void Imagem(Action<string, bool, string> check)
    {
        string fail = null;
        var t = new Thread(() =>
        {
            try
            {
                foreach (var f in new[] { Ban(52, 18), Compare(12, 30), Ban(null, null, hide: true) })
                {
                    var card = ShareCardView.Visual(ShareCard.Build(f), Logo());
                    var bmp = ShareCardView.Render(card);
                    var png = ShareCardView.Png(bmp);
                    if (bmp.PixelWidth != 2400 || bmp.PixelHeight != 1260) fail = $"tamanho {bmp.PixelWidth}x{bmp.PixelHeight}";
                    else if (png.Length < 8 || png[1] != 'P' || png[2] != 'N' || png[3] != 'G') fail = "não é PNG";
                    else if (Chunks(png).FirstOrDefault(c => c is "tEXt" or "iTXt" or "zTXt" or "eXIf" or "tIME") is string meta) fail = "metadados no PNG: " + meta;
                    else if (Texts(card).FirstOrDefault(x => ShareCard.Leak(x, Pessoal) != null) is string leak) fail = "fuga: " + leak;
                    if (fail != null) break;
                }
            }
            catch (Exception ex) { fail = ex.GetType().Name + ": " + ex.Message; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Cartão: a imagem é um PNG de 2400 por 1260, sem metadados, e nenhum texto dela deixa fugir nada", fail == null, fail ?? "");
    }

    /// <summary>Os tipos dos blocos de um PNG, pela ordem.</summary>
    static IEnumerable<string> Chunks(byte[] png)
    {
        for (var i = 8; i + 8 <= png.Length;)
        {
            var len = (png[i] << 24) | (png[i + 1] << 16) | (png[i + 2] << 8) | png[i + 3];
            yield return System.Text.Encoding.ASCII.GetString(png, i + 4, 4);
            i += 12 + len;
        }
    }

    static IEnumerable<string> Texts(DependencyObject d)
    {
        if (d is TextBlock tb)
        {
            yield return tb.Text;
            foreach (var r in tb.Inlines.OfType<System.Windows.Documents.Run>()) yield return r.Text;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            foreach (var x in Texts(VisualTreeHelper.GetChild(d, i))) yield return x;
    }

    /// <summary>O logo da janela (o SideLogo do MainWindow.xaml), com as cores do Theme.xaml, para as provas sem a app aberta.</summary>
    internal static ImageSource Logo()
    {
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        var side = Regex.Match(xaml, "<Image x:Name=\"SideLogo\"[\\s\\S]*?</Image>").Value;
        var paths = Regex.Matches(side, "Geometry=\"(M[0-9][^\"]+)\"").Select(m => m.Groups[1].Value).Where(g => !g.StartsWith("M0,0")).ToList();
        if (paths.Count != 2) return null;
        Brush C(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }
        var deep = C(0x2B, 0x74, 0xC2);
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, Geometry.Parse("M0,0 H32 V32 H0 Z")));
        group.Children.Add(new GeometryDrawing(deep, null, Geometry.Parse(paths[0])));
        group.Children.Add(new GeometryDrawing(C(0x5B, 0xA8, 0xF0), null, Geometry.Parse(paths[1])));
        group.Children.Add(new GeometryDrawing(deep, null, new EllipseGeometry(new Point(26.667, 24), 4, 4)));
        group.Children.Add(new GeometryDrawing(C(0xD8, 0xE0, 0x3A), null, new EllipseGeometry(new Point(26.667, 24), 2.667, 2.667)));
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    /// <summary>"--cartao &lt;pasta&gt;": as versões do cartão em PNG, para as ver e comparar (não corre na suite).</summary>
    public static int Shots(string dir)
    {
        Directory.CreateDirectory(dir);
        var t = new Thread(() =>
        {
            var cases = new (string Name, ShareFacts F)[]
            {
                ("ban-telemovel-pior", Ban(52, 18)),
                ("comparar-telemovel-pior", Compare(47, 14)),
                ("comparar-telemovel-melhor", Compare(21, 38)),
                ("ban-sem-medida", Ban(null, null)),
                ("streamer", Compare(52, 18) with { Hide = true }),
            };
            foreach (var (name, f) in cases)
                File.WriteAllBytes(Path.Combine(dir, $"{name}.png"), ShareCardView.Png(ShareCardView.Render(ShareCardView.Visual(ShareCard.Build(f), Logo()), 1)));
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Console.WriteLine("Cartões em " + dir);
        return 0;
    }
}
