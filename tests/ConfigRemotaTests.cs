using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using SRT;
using SRT.Core;

// A configuração do projeto (src/Core/RemoteConfig.cs): um bloco assinado com uma chave própria que só desliga partes de uma lista
// fechada e mostra avisos. Vem num cabeçalho da resposta de /v1/latest (o pedido é o mesmo), guarda-se a última boa e funciona sem rede.
// A chave destes testes é gerada aqui; a do projeto nunca entra no repositório.
static class ConfigRemotaTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Block(ECDsa key, string json)
    {
        var b = Encoding.UTF8.GetBytes(json);
        return Convert.ToBase64String(b) + "." + Convert.ToBase64String(key.SignData(RemoteConfig.SignedMessage(b), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    }

    static string Z(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ssZ");

    static string Json(long serial, DateTime issued, DateTime expires, string off = "[]", string notices = "[]", string extra = "") =>
        $"{{\"serial\":{serial},\"issued\":\"{Z(issued)}\",\"expires\":\"{Z(expires)}\",\"off\":{off},\"notices\":{notices}{extra}}}";

    sealed class FakeWorker : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Seen = new();
        public Func<HttpResponseMessage> Answer;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add(r);
            return Task.FromResult(Answer());
        }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        var v = "1.2.0";
        var offIdle = "[{\"what\":\"idle\",\"reason\":{\"en\":\"Steam changed its login.\",\"pt-BR\":\"O Steam mudou o login.\"},\"to\":\"9.9.9\"}]";
        var good = Json(12, now.AddDays(-1), now.AddDays(29), offIdle);

        // ---------------------------------------------------------------- Ler o bloco
        var cfg = RemoteConfig.Read(Block(key, good), pub, now, out var why);
        check("Config: um bloco bem assinado lê-se (número, validade, Idle desligado)", cfg != null && cfg.Serial == 12 && cfg.Off.Count == 1 && cfg.Off[0].What == ProjectSwitch.Idle, why);
        check("Config: assinado com outra chave é recusado", RemoteConfig.Read(Block(other, good), pub, now, out why) == null && why.Contains("signature"), why);
        var parts = Block(key, good).Split('.');
        var mexido = Convert.ToBase64String(Encoding.UTF8.GetBytes(good.Replace("\"serial\":12", "\"serial\":13"))) + "." + parts[1];
        check("Config: o JSON mudado depois de assinado é recusado", RemoteConfig.Read(mexido, pub, now, out why) == null, why);
        check("Config: sem chave na build não se aceita nada", RemoteConfig.Read(Block(key, good), "", now, out why) == null, why);
        check("Config: lixo, sem ponto e com três partes são recusados", RemoteConfig.Read("abc", pub, now, out _) == null && RemoteConfig.Read("a.b.c", pub, now, out _) == null
            && RemoteConfig.Read("", pub, now, out _) == null && RemoteConfig.Read(null, pub, now, out _) == null, "");
        check("Config: a mesma assinatura das atualizações não serve (a mensagem começa por \"Pickroute config\")",
            Encoding.UTF8.GetString(RemoteConfig.SignedMessage([])) == "Pickroute config\n", "");
        check("Config: a chave pública é própria (vazia até ser gerada, e nunca a das atualizações)",
            RemoteConfig.PublicKey != Updater.PublicKey && (RemoteConfig.PublicKey == "" || Convert.FromBase64String(RemoteConfig.PublicKey).Length > 60), RemoteConfig.PublicKey);

        // um bloco feito pelo tools/config-key.mjs (com uma chave deitada fora) lê-se aqui igual
        var fx = System.Text.Json.JsonDocument.Parse(Read("tests", "fixtures", "config-block.json")).RootElement;
        var node = RemoteConfig.Read(fx.GetProperty("block").GetString(), fx.GetProperty("publicKey").GetString(), now, out why, checkDates: false);
        check("Config: o bloco assinado pelo tools/config-key.mjs lê-se na app (Node e .NET iguais)", node?.Serial == 7 && node.Off.Single().What == ProjectSwitch.Discord
            && node.Off[0].From == "1.2.0" && node.Notices.Single().Kind == ProjectNoticeKind.News, why);

        // validade
        check("Config: caducado é recusado", RemoteConfig.Read(Block(key, Json(12, now.AddDays(-31), now.AddMinutes(-1))), pub, now, out why) == null && why.Contains("expired"), why);
        check("Config: a durar mais de 60 dias é recusado", RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(61))), pub, now, out why) == null && why.Contains("longer"), why);
        check("Config: assinado no futuro (mais de 2 dias à frente) é recusado", RemoteConfig.Read(Block(key, Json(12, now.AddDays(3), now.AddDays(20))), pub, now, out why) == null && why.Contains("future"), why);
        check("Config: expires antes de issued é recusado", RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(-1))), pub, now, out _) == null, "");
        check("Config: datas sem Z (fuso) são recusadas", RemoteConfig.Read(Block(key, good.Replace("Z\",\"expires", "\",\"expires")), pub, now, out _) == null, "");

        // tamanho
        var grande = Json(12, now, now.AddDays(10), extra: ",\"pad\":\"" + new string('x', RemoteConfig.MaxBytes) + "\"");
        check("Config: maior que 8 KB é recusado", RemoteConfig.Read(Block(key, grande), pub, now, out why) == null && why == "too big", why);
        check("Config: um cabeçalho maior que 12 KB é recusado antes de qualquer conta", RemoteConfig.Read(new string('A', RemoteConfig.MaxHeader + 1) + ".AA==", pub, now, out why) == null && why == "too big", why);
        var muitos = "[" + string.Join(",", Enumerable.Range(0, RemoteConfig.MaxOff + 1).Select(_ => "{\"what\":\"idle\",\"reason\":\"x\"}")) + "]";
        check("Config: mais de 16 entradas em off é recusado", RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(10), muitos)), pub, now, out _) == null, "");

        // campos desconhecidos
        var novo = Json(12, now, now.AddDays(10),
            "[{\"what\":\"idle\",\"reason\":\"x\",\"color\":\"red\"},{\"what\":\"protection\",\"reason\":\"y\"},{\"what\":\"teleport\",\"reason\":\"z\"}]",
            "[{\"id\":\"a\",\"kind\":\"popup\",\"text\":\"t\"},{\"id\":\"b\",\"kind\":\"news\",\"text\":\"t\",\"link\":\"https://example.com\"}]",
            ",\"turnOn\":[\"everything\"],\"run\":\"calc.exe\"");
        cfg = RemoteConfig.Read(Block(key, novo), pub, now, out why);
        check("Config: campos desconhecidos são ignorados (o bloco lê-se)", cfg != null, why);
        check("Config: só a lista fechada: protection e outros nomes ficam de fora, só o Idle conta", cfg?.Off.Count == 1 && cfg.Off[0].What == ProjectSwitch.Idle, cfg?.Off.Count.ToString());
        check("Config: um tipo de aviso desconhecido fica de fora (popup)", cfg?.Notices.Count == 1 && cfg.Notices[0].Id == "b", "");
        check("Config: um campo conhecido com o tipo errado recusa o bloco", RemoteConfig.Read(Block(key, good.Replace("\"serial\":12", "\"serial\":\"12\"")), pub, now, out _) == null
            && RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(5), "{}")), pub, now, out _) == null
            && RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(5), "[{\"what\":\"idle\",\"reason\":\"x\",\"to\":\"latest\"}]")), pub, now, out _) == null, "");
        check("Config: um texto sem inglês ou mais longo que o limite recusa o bloco",
            RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(5), "[{\"what\":\"idle\",\"reason\":{\"pt-BR\":\"x\"}}]")), pub, now, out _) == null
            && RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(5), "[{\"what\":\"idle\",\"reason\":\"" + new string('x', RemoteConfig.MaxReason + 1) + "\"}]")), pub, now, out _) == null, "");
        check("Config: dois avisos com o mesmo id recusam o bloco",
            RemoteConfig.Read(Block(key, Json(12, now, now.AddDays(5), notices: "[{\"id\":\"a\",\"kind\":\"news\",\"text\":\"t\"},{\"id\":\"a\",\"kind\":\"news\",\"text\":\"u\"}]")), pub, now, out _) == null, "");

        // ---------------------------------------------------------------- Só desliga, e só a lista fechada
        check("Config: a lista fechada é Idle, Achievements, Discord, Ideas, Crash reports, Crosshairs, Game State Integration, Automations, as do servidor e Steam cleanup",
            string.Join(",", Enum.GetNames<ProjectSwitch>()) == "Idle,Achievements,Discord,Ideas,CrashReports,Crosshairs,GameState,Automations,ServerAutomations,SteamCleanup"
            && RemoteConfig.Names.Count == Enum.GetValues<ProjectSwitch>().Length, string.Join(",", Enum.GetNames<ProjectSwitch>()));
        // o código, sem os comentários (que dizem o que nunca faz) e sem o RoutedEventArgs dos cliques
        var core = string.Join("\n", (Read("src", "Core", "RemoteConfig.cs") + "\n" + Read("src", "Views", "MainWindow.ProjectConfig.cs")).Split('\n')
            .Where(l => !l.TrimStart().StartsWith("//"))).Replace("RoutedEventArgs", "");
        var proibido = new[] { "Process.Start", "ShellLaunch", "OpenUrl", "Firewall", "Route", "_protOn", "Protection", "KillSwitch", "Restore", "Uninstall", "Broker", "Assembly.Load", "Settings.Parts" }
            .Where(w => core.Contains(w)).ToList();
        check("Config: o código da configuração não toca na proteção, rotas, firewall, --restore, Remove, nem corre ou abre nada", proibido.Count == 0, string.Join(", ", proibido));
        // quem pergunta só desliga: cada uso fora do núcleo é um "está desligado?" a parar uma ação
        var usos = Directory.EnumerateFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("Privado") && !f.EndsWith("RemoteConfig.cs") && !f.EndsWith("MainWindow.ProjectConfig.cs") && !f.EndsWith("DataUpdates.cs"))
            .SelectMany(f => File.ReadAllLines(f).Select(l => (F: Path.GetFileName(f), L: l.Trim())))
            .Where(x => x.L.Contains("ProjectSwitch") && !x.L.StartsWith("//")).ToList();
        var sitios = usos.Select(u => u.F).Distinct().OrderBy(x => x).ToList();
        check("Config: só as partes da lista perguntam (Idle, Achievements, Crosshairs, Ideas, Crash report, Discord, Game State Integration, Automations, Steam cleanup)",
            sitios.SequenceEqual(new[] { "MainWindow.Achievements.cs", "MainWindow.Automation.cs", "MainWindow.AutomationServer.cs", "MainWindow.Cleanup.cs", "MainWindow.CrashReport.cs",
                "MainWindow.Crosshairs.cs", "MainWindow.Extras.cs", "MainWindow.GameState.cs", "MainWindow.Ideas.cs", "MainWindow.Idle.cs" }), string.Join(", ", sitios));
        check("Config: cada pergunta para a ação (return ou StopDiscord), nunca liga nada",
            usos.All(u => u.L.Contains("return") || u.L.Contains("StopDiscord")), string.Join(" | ", usos.Where(u => !u.L.Contains("return") && !u.L.Contains("StopDiscord")).Select(u => u.L)));
        check("Config: os sete sítios estão ligados (Idle, Achievements x2, Crosshairs, Ideas x2, Discord, Crash x2)",
            usos.Count(u => u.F == "MainWindow.Idle.cs") == 1 && usos.Count(u => u.F == "MainWindow.Achievements.cs") == 2 && usos.Count(u => u.F == "MainWindow.Crosshairs.cs") == 1
            && usos.Count(u => u.F == "MainWindow.Ideas.cs") == 2 && usos.Count(u => u.F == "MainWindow.Extras.cs") == 1 && usos.Count(u => u.F == "MainWindow.CrashReport.cs") == 2
            && usos.Count(u => u.F == "MainWindow.GameState.cs") == 2
            && usos.Count(u => u.F == "MainWindow.Automation.cs") == 1 && usos.Count(u => u.F == "MainWindow.AutomationServer.cs") == 1 && usos.Count(u => u.F == "MainWindow.Cleanup.cs") == 1,
            usos.Count.ToString());   // GameState: o tick e a caixa do Settings (diz porquê e para)
        var program = Read("src", "Program.cs") + Read("src", "App.xaml.cs");
        check("Config: o arranque (--restore, a instância única) nunca a lê: nunca impede a app de abrir", !program.Contains("RemoteConfig") && !program.Contains("ProjectSwitch"), "");

        // o que diz no sítio da função
        cfg = RemoteConfig.Read(Block(key, good), pub, now, out _);
        var off = cfg.OffFor(ProjectSwitch.Idle, v, now);
        check("Config: o texto no sítio da função desligada", ProjectSwitches.Text(off) == "Turned off by the project: Steam changed its login. It comes back with an update.", ProjectSwitches.Text(off));
        check("Config: por versão (to 9.9.9 inclui a 9.9.9, não a 9.9.10)", cfg.OffFor(ProjectSwitch.Idle, "9.9.9", now) != null && cfg.OffFor(ProjectSwitch.Idle, "9.9.10", now) == null, "");
        check("Config: o resto continua ligado", cfg.OffFor(ProjectSwitch.Discord, v, now) == null, "");
        check("Config: caducado não desliga nada (tudo como veio)", cfg.OffFor(ProjectSwitch.Idle, v, cfg.Expires) == null, "");
        check("Config: o texto por língua (pt-BR, pt, a falta cai no inglês)", RemoteConfig.TextFor(off.Reason, "pt-BR") == "O Steam mudou o login." && RemoteConfig.TextFor(off.Reason, "pt") == "O Steam mudou o login."
            && RemoteConfig.TextFor(off.Reason, "tr") == "Steam changed its login.", "");
        ProjectSwitches.Config = null;
        check("Config: sem configuração (testes, demo) nada está desligado", ProjectSwitches.Off(ProjectSwitch.Idle) == null && ProjectSwitches.Says(ProjectSwitch.Idle) == null, "");

        // ---------------------------------------------------------------- Número a subir, guarda a última boa, sem rede
        var dir = Path.Combine(Path.GetTempPath(), "srt-config-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, RemoteConfig.FileName);
            var pc = new ProjectConfig(file, pub);
            var r = pc.Offer(Block(key, good), v, now);
            check("Config: o primeiro bloco é aceite e diz no Log o que desligou", r.Outcome == ProjectConfig.Outcome.Taken
                && r.Changes.Contains("Project config 12: Idle turned off (Steam changed its login.)."), string.Join(" | ", r.Changes));
            check("Config: o mesmo bloco outra vez não muda nada", pc.Offer(Block(key, good), v, now).Outcome == ProjectConfig.Outcome.Same, "");
            var r11 = pc.Offer(Block(key, Json(11, now.AddDays(-1), now.AddDays(20))), v, now);
            check("Config: um número mais baixo é recusado (não se volta atrás)", r11.Outcome == ProjectConfig.Outcome.Refused && r11.Why.Contains("older") && pc.Current.Serial == 12, r11.Why);
            var r12 = pc.Offer(Block(key, Json(12, now.AddDays(-1), now.AddDays(20))), v, now);
            check("Config: o mesmo número com outro conteúdo é recusado", r12.Outcome == ProjectConfig.Outcome.Refused, r12.Why);
            check("Config: recusado com assinatura errada não muda a guardada", pc.Offer(Block(other, Json(99, now, now.AddDays(5))), v, now).Outcome == ProjectConfig.Outcome.Refused && pc.Current.Serial == 12, "");

            var semRede = new ProjectConfig(file, pub);
            check("Config: a última boa fica no disco e vale no arranque seguinte, sem rede", semRede.Active(now)?.Serial == 12 && semRede.Active(now).OffFor(ProjectSwitch.Idle, v, now) != null, "");
            ProjectSwitches.Config = semRede;
            // O relógio da app parado na data da configuração: o teste não caduca com a hora real (a 2 jan. 2027 passava sem testar nada)
            try
            {
                AppClock.StopAt(now.ToLocalTime());
                check("Config: ProjectSwitches lê a guardada", ProjectSwitches.Off(ProjectSwitch.Idle) != null, "");
                AppClock.StopAt(semRede.Current.Expires.AddHours(1).ToLocalTime());
                check("Config: ProjectSwitches pela hora da app: depois de caducar a guardada já não desliga nada", ProjectSwitches.Off(ProjectSwitch.Idle) == null, "");
            }
            finally { AppClock.Run(); }
            ProjectSwitches.Config = null;
            var r13 = pc.Offer(Block(key, Json(13, now, now.AddDays(20))), v, now);
            check("Config: um número mais alto substitui e diz o que volta", r13.Outcome == ProjectConfig.Outcome.Taken && r13.Changes.Contains("Project config 13: Idle back on."), string.Join(" | ", r13.Changes));
            check("Config: o ficheiro no disco guarda o bloco assinado, verificado outra vez ao ler", File.ReadAllText(file).Contains("\"Block\"") && new ProjectConfig(file, pub).Current?.Serial == 13, "");

            var depois = now.AddDays(25);
            var caducada = new ProjectConfig(file, pub);
            check("Config: depois de caducar não vale (tudo como veio), mas continua a impedir números antigos",
                caducada.Active(depois) == null && caducada.Current?.Serial == 13
                && caducada.Offer(Block(key, Json(12, depois.AddDays(-1), depois.AddDays(10))), v, depois).Outcome == ProjectConfig.Outcome.Refused, "");

            File.WriteAllText(file, File.ReadAllText(file).Replace("eyJ", "eyK"));
            check("Config: um ficheiro mexido no disco fica de lado", new ProjectConfig(file, pub).Current == null, "");
            check("Config: com outra chave na build o guardado também fica de lado", new ProjectConfig(Path.Combine(dir, "nada.json"), Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())).Current == null, "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // ---------------------------------------------------------------- O pedido não leva nada novo
        var header = Block(key, good);
        string chegou = null;
        void Took(string s) => chegou = s;
        RemoteConfig.Received += Took;
        try
        {
            var w = new FakeWorker
            {
                Answer = () =>
                {
                    var m = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"stable\":\"v0.0.1\",\"test\":null}", Encoding.UTF8, "application/json") };
                    m.Headers.TryAddWithoutValidation(RemoteConfig.Header, header);
                    return m;
                },
            };
            var s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = now.AddDays(-1) };
            var res = await MainWindow.RunCheck(s, manual: false, now, "https://worker.example", w);
            var req = w.Seen.SingleOrDefault();
            check("Config: o pedido é o mesmo GET /v1/latest?ch=stable, só com o User-Agent, sem corpo",
                req != null && req.Method == HttpMethod.Get && req.RequestUri.AbsoluteUri == "https://worker.example/v1/latest?ch=stable"
                && req.Headers.Select(h => h.Key).SequenceEqual(new[] { "User-Agent" }) && req.Content == null, req?.RequestUri?.ToString());
            check("Config: o bloco do cabeçalho chega a quem o espera", chegou == header && res.Worker, chegou ?? "nada");

            chegou = null;
            w.Answer = () =>
            {
                var m = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"stable\":\"v0.0.1\"}", Encoding.UTF8, "application/json") };
                m.Headers.TryAddWithoutValidation(RemoteConfig.Header, new[] { header, header });
                return m;
            };
            await MainWindow.RunCheck(s, manual: false, now, "https://worker.example", w);
            check("Config: dois cabeçalhos ficam de lado", chegou == null, "");

            var desligada = new FakeWorker { Answer = () => throw new InvalidOperationException("pediu") };
            var nada = await MainWindow.RunCheck(new Settings { CheckUpdates = false, CountUpdateCheck = true, LastGithubCheck = now.AddDays(-1) }, false, now, "https://worker.example", desligada,
                github: (_, _) => throw new InvalidOperationException("pediu ao GitHub"));
            check("Config: com a verificação de atualizações desligada não pede nada", nada == null && desligada.Seen.Count == 0, "");
        }
        finally { RemoteConfig.Received -= Took; }
        // ---------------------------------------------------------------- Com a contagem desligada: o mesmo bloco, do GitHub, uma vez por dia
        check("Config: o ficheiro do GitHub é o do repositório, em main", RemoteConfig.GithubUrl == "https://raw.githubusercontent.com/Sepd0x/pickroute/main/config/pickroute-config.sig", RemoteConfig.GithubUrl);
        check("Config: GitHub só com a verificação ligada e a contagem desligada (com a contagem, vem na resposta do Worker)",
            RemoteConfig.GithubDue(true, false, null, now) && RemoteConfig.GithubDue(true, null, null, now)
            && !RemoteConfig.GithubDue(true, true, null, now) && !RemoteConfig.GithubDue(false, false, null, now) && !RemoteConfig.GithubDue(false, true, null, now), "");
        check("Config: GitHub no máximo uma vez por dia (e um relógio posto para trás não o prende)",
            !RemoteConfig.GithubDue(true, false, now.AddHours(-23), now) && RemoteConfig.GithubDue(true, false, now.AddHours(-24), now) && RemoteConfig.GithubDue(true, false, now.AddDays(2), now), "");
        var gh = new FakeWorker { Answer = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(header + "\n", Encoding.ASCII, "text/plain") } };
        var lido = await RemoteConfig.FromGithub(RemoteConfig.GithubUrl, gh);
        var greq = gh.Seen.Single();
        check("Config: do GitHub só se pede o ficheiro (GET, só o User-Agent, sem corpo nem nada da cópia)",
            greq.Method == HttpMethod.Get && greq.RequestUri.AbsoluteUri == RemoteConfig.GithubUrl && greq.Headers.Select(h => h.Key).SequenceEqual(new[] { "User-Agent" })
            && greq.Content == null && greq.Headers.UserAgent.ToString() == AppIds.UserAgent, greq.RequestUri.ToString());
        check("Config: o bloco do GitHub passa pelas mesmas regras (assinatura e número)", lido == header
            && new ProjectConfig(null, pub).Offer(lido, v, now).Outcome == ProjectConfig.Outcome.Taken, lido?.Length.ToString());
        var g404 = new FakeWorker { Answer = () => new HttpResponseMessage(HttpStatusCode.NotFound) };
        check("Config: sem ficheiro publicado (404) não há configuração e não é erro", await RemoteConfig.FromGithub(RemoteConfig.GithubUrl, g404) == null, "");
        var gBig = new FakeWorker { Answer = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('A', RemoteConfig.MaxHeader + 100)) } };
        var grande2 = false;
        try { await RemoteConfig.FromGithub(RemoteConfig.GithubUrl, gBig); } catch (InvalidDataException) { grande2 = true; }
        check("Config: um ficheiro grande demais do GitHub é recusado", grande2, "");
        var g500 = new FakeWorker { Answer = () => new HttpResponseMessage(HttpStatusCode.InternalServerError) };
        var falhou = false;
        try { await RemoteConfig.FromGithub(RemoteConfig.GithubUrl, g500); } catch (HttpRequestException) { falhou = true; }
        check("Config: outra resposta do GitHub é falha (tenta outra vez mais tarde), não configuração", falhou, "");
        var winSrc = Read("src", "Views", "MainWindow.ProjectConfig.cs");
        check("Config: a janela só lê o GitHub quando GithubDue diz (verificação ligada, contagem desligada, uma vez por dia)",
            winSrc.Contains("RemoteConfig.GithubDue(_s.CheckUpdates, _s.CountUpdateCheck, _s.LastProjectConfigFetch, DateTime.Now)")
            && winSrc.Split('\n').Count(l => l.Contains("FromGithub(")) == 1, "");

        check("Config: o Updater só lê o cabeçalho da resposta (uma linha)", Read("src", "Core", "Updater.cs").Split('\n').Count(l => l.Contains("RemoteConfig.")) == 1, "");

        // ---------------------------------------------------------------- Avisos (secção 3.2)
        var avisos = "[{\"id\":\"bug-1-2-0\",\"kind\":\"security\",\"text\":{\"en\":\"This version has a serious bug: update to 1.2.1.\",\"pt-BR\":\"Esta versão tem um erro grave.\"},\"to\":\"1.2.0\",\"update\":true},"
            + "{\"id\":\"news-a\",\"kind\":\"news\",\"text\":\"First news.\"},{\"id\":\"news-b\",\"kind\":\"news\",\"text\":\"Second news.\",\"until\":\"" + Z(now.AddDays(30)) + "\"}]";
        var ac = RemoteConfig.Read(Block(key, Json(20, now, now.AddDays(40), notices: avisos)), pub, now, out why);
        check("Config: avisos lidos (segurança com Update, notícias com prazo)", ac?.Notices.Count == 3 && ac.Notices[0].Update && ac.Notices[2].Until != null, why);
        var st = new ProjectNoticeState();
        check("Config: nunca com o CS2 aberto", ProjectNotices.Pick(ac, st, v, true, cs2Running: true, now) == null, "");
        var n1 = ProjectNotices.Pick(ac, st, v, true, false, now);
        check("Config: o de segurança vem primeiro", n1?.Id == "bug-1-2-0", n1?.Id);
        check("Config: o de segurança aparece mesmo com Project news desligado", ProjectNotices.Pick(ac, st, v, news: false, false, now)?.Id == "bug-1-2-0", "");
        check("Config: o de segurança é por versão (a 1.2.1 não o vê)", ProjectNotices.Pick(ac, st, "1.2.1", true, false, now)?.Id == "news-a", "");
        ProjectNotices.MarkShown(st, n1, now);
        ProjectNotices.GotIt(st, n1.Id);
        check("Config: Got it apaga-o para sempre", ProjectNotices.Pick(ac, st, v, true, false, now.AddDays(1))?.Id != "bug-1-2-0" && st.Gone.Contains("bug-1-2-0"), "");
        check("Config: Project news desligado esconde as notícias", ProjectNotices.Pick(ac, st, v, news: false, false, now) == null, "");
        var a = ProjectNotices.Pick(ac, st, v, true, false, now);
        check("Config: depois vem a primeira notícia", a?.Id == "news-a", a?.Id);
        check("Config: a primeira vez que aparece conta (e começa a semana)", ProjectNotices.MarkShown(st, a, now) && st.LastNews == now && !ProjectNotices.MarkShown(st, a, now), "");
        check("Config: a que está à vista continua até ao Got it", ProjectNotices.Pick(ac, st, v, true, false, now.AddDays(3))?.Id == "news-a", "");
        ProjectNotices.GotIt(st, "news-a");
        check("Config: no máximo uma notícia nova por semana", ProjectNotices.Pick(ac, st, v, true, false, now.AddDays(6)) == null, "");
        check("Config: passada a semana vem a seguinte", ProjectNotices.Pick(ac, st, v, true, false, now.AddDays(7))?.Id == "news-b", "");
        check("Config: com o prazo passado não aparece", ProjectNotices.Pick(ac, st, v, true, false, now.AddDays(30)) == null, "");
        check("Config: um bloco caducado não mostra avisos", ProjectNotices.Pick(ac, new ProjectNoticeState(), v, true, false, now.AddDays(40)) == null, "");
        check("Config: o texto do aviso na língua da app", RemoteConfig.TextFor(ac.Notices[0].Text, "pt-BR") == "Esta versão tem um erro grave." && RemoteConfig.TextFor(ac.Notices[0].Text, "es") == "This version has a serious bug: update to 1.2.1.", "");
        var gone = new ProjectNoticeState();
        for (var i = 0; i < ProjectNoticeState.MaxGone + 5; i++) ProjectNotices.GotIt(gone, "n" + i);
        check("Config: a lista dos Got it não cresce sem fim (fica com os mais recentes)", gone.Gone.Count == ProjectNoticeState.MaxGone && gone.Gone[^1] == "n204" && !gone.Gone.Contains("n0"), gone.Gone.Count.ToString());
        check("Config: os avisos não levam links (só o Update da app)", !Read("src", "Core", "RemoteConfig.cs").Contains("\"link\"") && !Read("src", "Views", "MainWindow.ProjectConfig.cs").Contains("Hyperlink"), "");

        // ---------------------------------------------------------------- Na janela
        var win = Read("src", "Views", "MainWindow.ProjectConfig.cs");
        check("Config: a faixa nunca é janela nem notificação do Windows (nada de Balloon, ShowAndWait ou MessageBox)",
            !win.Contains("Balloon") && !win.Contains("ShowAndWait") && !win.Contains("MessageBox") && !win.Contains("new NoticeWindow"), "");
        check("Config: cada mudança vai ao Log (aceite, recusada, caducada, aviso mostrado e Got it)",
            win.Contains("Log.Info(line)") && win.Contains("Project config refused: ") && win.Contains("has expired: everything is as it came") && win.Contains("put away (Got it)") && win.Contains("Log.Info($\"Project {"), "");
        check("Config: um aviso guardado aparece logo que a janela abre (não só no primeiro tick) e a faixa é uma linha própria, sem tapar a página",
            win.Contains("Loaded += (_, _) => ShowProjectBand();") && win.Contains("grid.RowDefinitions.Insert(1, new RowDefinition { Height = GridLength.Auto });"), "");
        check("Config: a faixa está descrita no DESIGN", Read("docs", "DESIGN.md").Contains("The project's notice band"), "");
        var models = Read("src", "Models.Extras.cs");
        check("Config: Project news ligado por omissão", new Settings().ProjectNews && models.Contains("public bool ProjectNews { get; set; } = true;"), "");
        var xaml = Read("src", "MainWindow.xaml");
        var iCheck = xaml.IndexOf("x:Name=\"CheckUpdatesBox\"", StringComparison.Ordinal);
        var iNews = xaml.IndexOf("x:Name=\"ProjectNewsBox\"", StringComparison.Ordinal);
        check("Config: o interruptor Project news está em Settings > Updates, logo a seguir a Check now", iNews > iCheck && iCheck > 0
            && xaml[iCheck..iNews].Contains("x:Name=\"TestVersionsBox\"") && xaml[iCheck..iNews].Contains("x:Name=\"CheckNowBtn\"") && xaml.Contains("Click=\"ProjectNews_Click\"")
            && Read("src", "Views", "MainWindow.Settings.cs").Contains("ProjectNewsBox.IsChecked = _s.ProjectNews;"), "");
        check("Config: as notícias com a cor Info, as de segurança com Warn", win.Contains("FindResource(security ? \"Warn\" : \"Info\")"), "");
        check("Config: a configuração lê-se antes da pergunta do relatório de crash", Read("src", "MainWindow.xaml.cs").IndexOf("StartProjectConfig();") is int i1 && i1 > 0
            && i1 < Read("src", "MainWindow.xaml.cs").IndexOf("CrashReportHook();"), "");
        foreach (var lang in LocTests.Translated)
            check($"Config: o texto da função desligada em {lang}", Loc.Load(lang).TryGetValue("Turned off by the project: {0}. It comes back with an update.", out var t) && t.Contains("{0}"), lang);
    }
}
