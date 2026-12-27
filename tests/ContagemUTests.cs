#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using SRT;
using SRT.Core;

// A procura de atualizações automática passa pelo Worker do projeto, que conta
// os pedidos por dia e canal, sem ID, sem IP e sem versão. A app manda só o canal, valida as tags, recusa versão igual ou mais velha e
// monta os endereços do GitHub; à mão, uma vez por semana, com o contador desligado ou com o Worker em baixo vai ao GitHub sem contar.
// Interruptor "Count daily update checks": ligado em instalações novas e com as estatísticas ligadas, desligado em quem já tinha a app
// e disse Don't send. Aqui nenhum pedido sai do PC: o Worker é um handler falso e o GitHub uma função falsa.
static class ContagemUTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>Um Worker falso: guarda cada pedido tal como chegou e responde o que lhe mandarem.</summary>
    sealed class FakeWorker : HttpMessageHandler
    {
        public readonly List<(string Method, string Url, string[] Headers, bool Body, string Ua)> Seen = new();
        public Func<HttpResponseMessage> Answer = () => Json("{\"stable\":\"v99.0.0\",\"test\":\"v99.1.0-beta.1\"}");
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add((r.Method.Method, r.RequestUri!.AbsoluteUri, r.Headers.Select(h => h.Key).ToArray(), r.Content != null, r.Headers.UserAgent.ToString()));
            return Task.FromResult(Answer());
        }
    }

    static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK, string type = "application/json") =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, type) };

    const string W = Updater.WorkerBase;

    public static void Run(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0);
        var gh = new Updater.Release("99.0.0", "v99.0.0", "https://github.com/Sepd0x/pickroute/releases/tag/v99.0.0", "x", "x");
        int ghCalls = 0;
        Task<Updater.Release> Github(bool test, CancellationToken ct) { ghCalls++; return Task.FromResult(gh); }
        Settings S(bool count = true, DateTime? lastGh = null, bool on = true, bool test = false) =>
            new() { CheckUpdates = on, CountUpdateCheck = count, LastGithubCheck = lastGh ?? now.AddDays(-2), TestVersions = test };

        // ---- o pedido, letra a letra: GET, só ?ch=, nada de versão, ID, corpo, cookies ou cabeçalhos extra
        check("Update check: o URL é exatamente o do Worker com ?ch=stable", Updater.LatestUrl(W, false) == "https://stats.cs2ipchanger.workers.dev/v1/latest?ch=stable", Updater.LatestUrl(W, false));
        check("Update check: o canal de teste é ?ch=test", Updater.LatestUrl(W, true) == "https://stats.cs2ipchanger.workers.dev/v1/latest?ch=test", "");
        var w = new FakeWorker();
        var r1 = MainWindow.RunCheck(S(), false, now, W, w, Github).Result!;
        var (method, url, heads, body, ua) = w.Seen.Single();
        check("Update check: a procura automática pergunta ao Worker (e conta)", r1.Worker && ghCalls == 0 && r1.Release?.Version == "99.0.0", $"{r1.Worker} {ghCalls}");
        check("Update check: o pedido é um GET ao URL exato, com a query só com ch", method == "GET" && url == Updater.LatestUrl(W, false)
            && new Uri(url).Query == "?ch=stable", url);
        check("Update check: sem corpo e sem cabeçalhos além do User-Agent constante (sem versão)", !body && heads.SequenceEqual(new[] { "User-Agent" }) && ua == AppIds.UserAgent
            && !ua.Contains(AppInfo.Version), string.Join(",", heads) + " " + ua);
        check("Update check: o URL nunca leva a versão da app", !url.Contains(AppInfo.Version) && !url.Contains("1.0.1") && !url.Contains("version"), url);
        // teste de literal: o URL só se faz em LatestUrl, a partir do endereço e do canal, sem a versão
        var upd = Read("src", "Core", "Updater.cs");
        var lu = upd[upd.IndexOf("public static string LatestUrl(", StringComparison.Ordinal)..];
        lu = lu[..lu.IndexOf('\n')];
        check("Update check: literal: LatestUrl só tem o endereço e o canal (nada de Version)", lu.Contains("\"/v1/latest?ch=\"") && !lu.Contains("Version") && !lu.Contains("AppInfo"), lu);
        check("Update check: literal: só um sítio no código monta /v1/latest", System.Text.RegularExpressions.Regex.Matches(upd, "/v1/latest").Count == 3   // a doc, o resumo de LatestUrl e o próprio
            && Directory.GetFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin") && !f.Contains(Path.DirectorySeparatorChar + "obj") && !f.EndsWith("Updater.cs"))
                .All(f => !File.ReadAllText(f).Contains("/v1/latest")), "");
        check("Update check: a ligação ao Worker não guarda cookies nem segue redirecionamentos", upd.Contains("new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }"), "");

        // ---- zero pedidos ao Worker: contador desligado, procura desligada, à mão, sem procura ao GitHub há uma semana
        w = new FakeWorker(); ghCalls = 0;
        var off = MainWindow.RunCheck(S(count: false), false, now, W, w, Github).Result!;
        check("Update check: contador desligado: zero pedidos ao Worker, vai ao GitHub", w.Seen.Count == 0 && ghCalls == 1 && !off.Worker, $"{w.Seen.Count} {ghCalls}");
        w = new FakeWorker(); ghCalls = 0;
        var none = MainWindow.RunCheck(S(on: false), false, now, W, w, Github).Result;
        check("Update check: procura desligada: zero pedidos ao Worker e ao GitHub", none == null && w.Seen.Count == 0 && ghCalls == 0, "");
        w = new FakeWorker(); ghCalls = 0;
        var nullCount = new Settings { CheckUpdates = true, CountUpdateCheck = null, LastGithubCheck = now.AddDays(-1) };
        MainWindow.RunCheck(nullCount, false, now, W, w, Github).Wait();
        check("Update check: contador por decidir (null) conta como desligado", w.Seen.Count == 0 && ghCalls == 1, "");
        w = new FakeWorker(); ghCalls = 0;
        MainWindow.RunCheck(S(), true, now, W, w, Github).Wait();
        check("Update check: à mão (os interruptores, force): vai ao GitHub e não conta", w.Seen.Count == 0 && ghCalls == 1, "");
        w = new FakeWorker(); ghCalls = 0;
        var week = S(lastGh: now.AddDays(-7).AddMinutes(-1));
        MainWindow.RunCheck(week, false, now, W, w, Github).Wait();
        check("Update check: uma vez por semana a automática vai ao GitHub, e marca a data", w.Seen.Count == 0 && ghCalls == 1 && week.LastGithubCheck == now, "");
        w = new FakeWorker(); ghCalls = 0;
        MainWindow.RunCheck(week, false, now.AddHours(25), W, w, Github).Wait();
        check("Update check: no dia seguinte volta ao Worker", w.Seen.Count == 1 && ghCalls == 0, "");
        w = new FakeWorker(); ghCalls = 0;
        var fresh = new Settings { CheckUpdates = true, CountUpdateCheck = true };
        MainWindow.RunCheck(fresh, false, now, W, w, Github).Wait();
        check("Update check: nunca perguntou ao GitHub: a primeira vai ao GitHub", w.Seen.Count == 0 && ghCalls == 1 && fresh.LastGithubCheck == now, "");
        check("Update check: uma data do futuro não deixa ir ao Worker", !Updater.ViaWorker(false, true, W, now.AddDays(3), now), "");
        w = new FakeWorker(); ghCalls = 0;
        MainWindow.RunCheck(S(), false, now, null, w, Github).Wait();
        check("Update check: sem Worker nesta build (Debug, testes): GitHub", w.Seen.Count == 0 && ghCalls == 1, "");
        check("Update check: os testes e as builds Debug nunca usam o Worker verdadeiro", Updater.WorkerInUse != Updater.WorkerBase
            && upd.Contains("#if DEBUG || PRIVADO") && upd.Contains("\"SRT_UPDATE_URL\""), Updater.WorkerInUse ?? "null");

        // ---- 1.2.4, pela ligação: a decisão (CheckDue), o pedido (RunCheck com o tipo) e o que fica gravado (TakeCheck), como a app faz
        // ao arrancar e no temporizador. Horas em UTC: o servidor conta por dia UTC
        {
            var fw = new FakeWorker(); ghCalls = 0;
            var d = new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc).ToLocalTime();
            var s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = d.AddDays(-2), LastUpdateCheck = d.AddHours(-25) };
            void Open(DateTime t, bool atStart, bool byHand = false)
            {
                var res = MainWindow.RunCheck(s, MainWindow.CheckDue(s, byHand, atStart, default, t), t, W, fw, Github).Result;
                if (res != null) MainWindow.TakeCheck(s, false, res, t);
            }
            Open(d, true);
            check("Update check: dia D 01:00 (UTC), ao arrancar: a diária vai ao Worker e conta", fw.Seen.Count == 1 && ghCalls == 0, $"{fw.Seen.Count} {ghCalls}");
            Open(d.AddHours(13), false);
            check("Update check: D 14:00 com a app aberta (o temporizador): nada, a diária só 24 h depois", fw.Seen.Count == 1 && ghCalls == 0, $"{fw.Seen.Count} {ghCalls}");
            Open(d.AddHours(13), true);
            check("Update check: D 14:00 ao arrancar: procura outra vez, no GitHub, sem contar (o mesmo dia UTC)", fw.Seen.Count == 1 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
            Open(d.AddHours(24.5), true);
            check("Update check: D+1 01:30 ao arrancar: a diária conta outra vez (a das 14:00 não a empurrou)", fw.Seen.Count == 2 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
            Open(d.AddHours(25), false);
            check("Update check: e não conta duas vezes no mesmo dia UTC", fw.Seen.Count == 2 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");

            // A antecipada num dia UTC novo conta e passa a ser a diária desse dia: a diária seguinte não conta outra vez no mesmo dia UTC
            fw = new FakeWorker(); ghCalls = 0;
            var e = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc).ToLocalTime();
            s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = e.AddDays(-2), LastUpdateCheck = e, LastDailyCheck = e };
            Open(e.AddHours(16.5), true);
            check("Update check: D+1 00:30 ao arrancar (dia UTC novo): a antecipada vai ao Worker e conta", fw.Seen.Count == 1 && ghCalls == 0, $"{fw.Seen.Count} {ghCalls}");
            Open(e.AddHours(24), false);
            check("Update check: D+1 08:00 com a app aberta: a diária não conta outra vez no mesmo dia UTC", fw.Seen.Count == 1 && ghCalls == 0, $"{fw.Seen.Count} {ghCalls}");

            // Uma procura à mão (Check now, os interruptores) vai ao GitHub e não mexe na diária: com a diária no dia anterior às 20:00 e um
            // Check now às 02:00, a app aberta às 14:30 ia ao GitHub (o mesmo dia UTC do Check now) e esse dia ficava sem contagem
            fw = new FakeWorker(); ghCalls = 0;
            var f = new DateTime(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc).ToLocalTime();
            s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = f.AddDays(-2), LastUpdateCheck = f.AddHours(-25) };
            Open(f, false);
            check("Update check: D-1 20:00 (UTC): a diária conta", fw.Seen.Count == 1 && ghCalls == 0, $"{fw.Seen.Count} {ghCalls}");
            Open(f.AddHours(6), false, byHand: true);
            check("Update check: D 02:00, Check now: vai ao GitHub sem contar", fw.Seen.Count == 1 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
            Open(f.AddHours(18.5), true);
            check("Update check: D 14:30 ao arrancar: conta (o dia D ainda não tinha contagem; o Check now não conta)", fw.Seen.Count == 2 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
            Open(f.AddHours(24), false);
            check("Update check: D 20:00 com a app aberta: não conta outra vez no dia D", fw.Seen.Count == 2 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");

            // Com a contagem desligada a diária vai ao GitHub na mesma: ligar o Check for updates (procura à mão) com a diária vencida
            // perguntava ao GitHub duas vezes em 5 s (a à mão e a diária do temporizador). Agora a à mão vale como diária
            fw = new FakeWorker(); ghCalls = 0;
            var g = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc).ToLocalTime();
            s = new Settings { CheckUpdates = true, CountUpdateCheck = false, LastGithubCheck = g.AddDays(-2), LastUpdateCheck = g.AddHours(-30), LastDailyCheck = g.AddHours(-30) };
            Open(g, false, byHand: true);
            Open(g.AddSeconds(5), false);
            check("Update check: contagem desligada, ligar o Check for updates com a diária vencida: uma só pergunta ao GitHub", fw.Seen.Count == 0 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");

            // Uma procura à mão tapava a antecipada contada num dia UTC novo: diária no dia D às 23:00, Check now em D+1 às 05:00, app
            // aberta às 11:30 (6,5 h depois da à mão): nada, e D+1 podia ficar sem contagem
            fw = new FakeWorker(); ghCalls = 0;
            var h = new DateTime(2026, 12, 1, 23, 0, 0, DateTimeKind.Utc).ToLocalTime();
            s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = h.AddDays(-2), LastUpdateCheck = h.AddHours(-25) };
            Open(h, false);
            Open(h.AddHours(6), false, byHand: true);
            check("Update check: D 23:00 a diária conta e D+1 05:00 o Check now vai ao GitHub", fw.Seen.Count == 1 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
            Open(h.AddHours(12.5), true);
            check("Update check: D+1 11:30 ao arrancar: conta (a à mão não tapa a contagem do dia novo)", fw.Seen.Count == 2 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
            Open(h.AddHours(24), false);
            check("Update check: D+1 23:00 com a app aberta: não conta outra vez em D+1", fw.Seen.Count == 2 && ghCalls == 1, $"{fw.Seen.Count} {ghCalls}");
        }

        // ---- Worker em baixo ou resposta estranha: GitHub, sem contar
        foreach (var (name, answer) in new (string, Func<HttpResponseMessage>)[]
        {
            ("503", () => Json("later", HttpStatusCode.ServiceUnavailable, "text/plain")),
            ("HTML", () => Json("<html>", HttpStatusCode.OK, "text/html")),
            ("tag que não é versão", () => Json("{\"stable\":\"latest\",\"test\":null}")),
            ("tag com barra", () => Json("{\"stable\":\"v9.9.9/../x\",\"test\":null}")),
            ("campo a mais", () => Json("{\"stable\":\"v99.0.0\",\"test\":null,\"notes\":\"x\"}")),
            ("sem stable", () => Json("{\"test\":\"v99.0.0-beta.1\"}")),
            ("lista", () => Json("[]")),
            ("enorme", () => Json("{\"stable\":\"v99.0.0\",\"test\":null}" + new string(' ', 5000))),
            ("sem rede", () => throw new HttpRequestException("no route")),
        })
        {
            w = new FakeWorker { Answer = answer }; ghCalls = 0;
            var res = MainWindow.RunCheck(S(), false, now, W, w, Github).Result!;
            check($"Update check: Worker {name}: pergunta ao GitHub, sem contar", w.Seen.Count == 1 && ghCalls == 1 && !res.Worker && res.Release == gh, $"{w.Seen.Count} {ghCalls}");
        }

        // ---- tags: igual ou mais velha ignorada, a nova com os endereços do GitHub montados pela app
        var cur = Updater.Clean(AppInfo.Version);   // sem o "+commit" da build
        check("Update check: a mesma versão não é oferecida", Updater.FromWorker($"{{\"stable\":\"v{cur}\",\"test\":null}}", false, cur) == null, cur);
        check("Update check: uma mais velha não é oferecida", Updater.FromWorker("{\"stable\":\"v0.1.0-beta.9\",\"test\":null}", false, cur) == null, "");
        var nova = Updater.FromWorker("{\"stable\":\"v99.0.0\",\"test\":\"v99.1.0-beta.1\"}", false, cur)!;
        check("Update check: a nova estável com os endereços do releases/latest", nova.Version == "99.0.0" && !nova.Test
            && nova.ExeUrl == "https://github.com/Sepd0x/pickroute/releases/download/v99.0.0/Pickroute.exe"   // o único nome das releases
            && nova.ShaUrl == nova.ExeUrl + ".sha256" && nova.SigUrl == nova.ExeUrl + ".sha256.sig"
            && nova.PageUrl == "https://github.com/Sepd0x/pickroute/releases/tag/v99.0.0", nova.ExeUrl);
        var teste = Updater.FromWorker("{\"stable\":\"v99.0.0\",\"test\":\"v99.1.0-beta.1\"}", true, cur)!;
        check("Update check: no canal de teste a de teste, se for mais nova", teste.Version == "99.1.0-beta.1" && teste.Test, teste.Version);
        var velhaTeste = Updater.FromWorker("{\"stable\":\"v99.0.0\",\"test\":\"v98.0.0-beta.1\"}", true, cur)!;
        check("Update check: no canal de teste a estável, se a de teste for mais velha", velhaTeste.Version == "99.0.0" && !velhaTeste.Test, "");
        w = new FakeWorker { Answer = () => Json($"{{\"stable\":\"v{cur}\",\"test\":null}}") }; ghCalls = 0;
        var igual = MainWindow.RunCheck(S(), false, now, W, w, Github).Result!;
        check("Update check: o Worker diz a mesma versão: nada novo, nada ao GitHub", igual.Worker && igual.Release == null && ghCalls == 0, "");
        var mw = Read("src", "Views", "MainWindow.Update.cs");
        check("Update check: \"nada novo\" do Worker não apaga a versão que o GitHub disse", mw.Contains("if (!res.Worker || r != null)"), "");
        check("Update check: as notas da versão nunca vêm do Worker (FromWorker só lê stable e test)", upd.Contains("p.Name is not (\"stable\" or \"test\")"), "");
        check("Update check: a assinatura e o SHA-256 ficam iguais (o Download não mudou de caminho)", upd.Contains("if (!SignedByProject(r.Version, shaFile, Encoding.UTF8.GetString(sig)))")
            && upd.Contains("var want = await SignedHash(http, r, ct);") && upd.Contains("if (have != want)"), "");   // GetSmall: never more than a few KB

        // ---- a migração: quem já tinha a app e disse Don't send fica desligado; instalação nova e estatísticas ligadas, ligado
        check("Update check: instalação nova: ligado (mesmo que responda Don't send)", Settings.CountDefault(firstStart: true, statsOn: false), "");
        check("Update check: já tinha a app e aceitou as estatísticas: ligado", Settings.CountDefault(firstStart: false, statsOn: true), "");
        check("Update check: já tinha a app e disse Don't send: desligado", !Settings.CountDefault(firstStart: false, statsOn: false), "");
        var old = JsonSerializer.Deserialize<Settings>("{\"StatsAccepted\":true,\"StatsNotice\":5,\"StatsOff\":true,\"CheckUpdates\":true}")!;
        check("Update check: um settings.json de antes da 1.1.0 não tem o valor (null, decide-se uma vez)", old.CountUpdateCheck == null && new Settings().CountUpdateCheck == null, "");
        var ctor = Read("src", "MainWindow.xaml.cs");
        var at = ctor.IndexOf("if (_s.CountUpdateCheck == null)", StringComparison.Ordinal);
        check("Update check: o arranque decide pelo estado das estatísticas, depois da resposta ao aviso, e guarda", at > ctor.IndexOf("_s.StatsOff = stats.Off;", StringComparison.Ordinal) && at > 0
            && ctor.Contains("Settings.CountDefault(stats.FirstStart || _demo, _s.StatsAccepted && !_s.StatsOff)"), "");
        check("Update check: um valor já decidido nunca é mudado no arranque", ctor.IndexOf("_s.CountUpdateCheck = Settings.CountDefault", StringComparison.Ordinal) > at
            && System.Text.RegularExpressions.Regex.Matches(ctor, @"_s\.CountUpdateCheck = ").Count == 1, "");

        // ---- Settings e o aviso
        var xaml = Read("src", "MainWindow.xaml");
        var cu = xaml.IndexOf("x:Name=\"CheckUpdatesBox\"", StringComparison.Ordinal);
        check("Update check: o interruptor está logo a seguir ao Check for updates", cu > 0 && xaml.IndexOf("x:Name=\"CountUpdatesBox\"", StringComparison.Ordinal) is var cn && cn > cu
            && cn < xaml.IndexOf("x:Name=\"TestVersionsBox\"", StringComparison.Ordinal) && xaml.Contains("Text=\"Count daily update checks\""), "");
        // O sinal anónimo (a procura e, com a app aberta, de vez em quando) vai com este interruptor: o subtítulo e a dica dizem isso, sem dizer para que se conta
        var cuBox = xaml[xaml.IndexOf("x:Name=\"CountUpdatesBox\"", StringComparison.Ordinal)..xaml.IndexOf("x:Name=\"TestVersionsBox\"", StringComparison.Ordinal)];
        check("Update check: o interruptor diz que é um sinal anónimo sem ID, também de vez em quando com a app aberta, e que desligado pergunta ao GitHub",
            cuBox.Contains("Text=\"An anonymous signal with no ID. Off: the check asks GitHub instead.\"")
            && cuBox.Contains("While the app is open it also sends that signal now and then. Off: the check asks GitHub (it also does once a week, when you check by hand and for a second check on the same UTC day when the app opens).\">"), "");
        // 1.2.4: ao arrancar procura também 12 h depois da última, por isso pode haver duas procuras num dia: "cerca de uma vez por dia"
        check("Update check: o Check for updates já não diz que é só no GitHub", !xaml.Contains("Once a day, on GitHub.") && xaml.Contains("About once a day.")
            && !xaml.Contains("Once a day at most."), "");
        check("Update check: o aviso diz a frase nova nas duas listas", Telemetry.NoticeShort.Contains(Telemetry.NoticeDontSend) && Telemetry.NoticeText.Contains(Telemetry.NoticeDontSend)
            && Telemetry.NoticeDontSend == "Don't send turns off the usage stats. Apart from them, the app sends an anonymous signal with no ID to check for updates and now and then: Settings > Updates > Count daily update checks.", "");
        check("Update check: o NoticeVersion fica no 5", Telemetry.NoticeVersion == 5, "");
        foreach (var lang in LocTests.Translated)
        {
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Lang", lang + ".json"))!;
            var keys = new[] { "Count daily update checks", "An anonymous signal with no ID. Off: the check asks GitHub instead.", Telemetry.NoticeDontSend,
                SRT.SetupWindow.CheckUpdatesSub };   // a linha do Check for updates, verdadeira com e sem clique
            check($"Update check: {lang} tem os textos novos, e o aviso nomeia o interruptor como a Settings o chama", keys.All(k => t.TryGetValue(k, out var v) && v.Length > 0)
                && t[Telemetry.NoticeDontSend].Contains(t["Count daily update checks"]) && t[Telemetry.NoticeDontSend].Contains(t["Settings"])
                && !t.ContainsKey("Once a day, on GitHub. Nothing installs without your OK and a matching SHA-256."), lang);
        }

        // ---- docs/TELEMETRY.md: a secção Update check tem uma linha por campo da query e nenhuma a mais
        var doc = Read("docs", "TELEMETRY.md");
        var secs = doc.Split("\n## ").Skip(1).ToDictionary(s => s[..s.IndexOf('\n')].Trim(), s => s);
        var rows = secs.TryGetValue("Update check", out var sec)
            ? System.Text.RegularExpressions.Regex.Matches(sec, @"^\| `([^`|]+)`", System.Text.RegularExpressions.RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList() : new();
        var sent = new Uri(Updater.LatestUrl(W, false)).Query.TrimStart('?').Split('&').Select(p => p.Split('=')[0]).ToList();
        check("Update check: docs/TELEMETRY.md > Update check tem cada campo enviado e nenhum a mais", rows.Count > 0 && rows.SequenceEqual(sent), string.Join(",", rows));
        // os textos públicos dizem o servidor e não o caminho do pedido
        check("Update check: docs/TELEMETRY.md diz o servidor, sem o caminho do pedido", sec != null && sec.Contains("`stats.cs2ipchanger.workers.dev`") && !sec.Contains("/v1/"), "");
        foreach (var (f, must) in new[] { ("README.md", "### Update check"), ("docs/PRIVACY-AND-SECURITY.md", "## The update check") })
        {
            var text = Read(f.Split('/'));
            check($"Update check: {f} explica o sinal e a base legal", text.Contains(must) && text.Contains("legitimate interest (GDPR art. 6(1)(f))")
                && text.Contains("Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count daily update checks."), f);
        }
        check("Update check: a página de privacidade já não diz que a procura só fala com o GitHub", !Read("docs", "PRIVACY-AND-SECURITY.md").Contains("| api.github.com, github.com | Update check, once a day (can be turned off) |"), "");
        foreach (var l in new[] { "", "pt-br/", "es/", "ru/", "tr/", "de/", "pl/" })
        {
            var page = Read(("site/" + l + "is-it-safe/index.html").Split('/'));
            // Every language names the app's switches as the app shows them in that language (src/Lang/<code>.json); English as is
            var code = l.TrimEnd('/') is "pt-br" ? "pt-BR" : l.TrimEnd('/');
            var named = l != ""
                ? Loc.Load(code).TryGetValue("Count daily update checks", out var own) && page.Contains(own)
                : page.Contains("Count daily update checks");
            check($"Update check: a guia is-it-safe {(l == "" ? "en" : l.TrimEnd('/'))} fala da contagem e não diz que desligar não manda nada", named
                && !page.Contains("nothing is sent then"), "");
        }
        check("Update check: llms.txt fala da contagem", Read("site", "llms.txt").Contains("Count daily update checks"), "");
        // O nome de antes só fica onde se conta a história: o CHANGELOG, as notas das versões antigas e as migrações do servidor
        const string deAntes = "Count my daily update check";
        var repo = SecurityTests.Repo();
        var comNomeVelho = new[] { "README.md", "llms.txt" }.Select(f => Path.Combine(repo, f))
            .Concat(new[] { ("docs", "*.md"), ("site", "*.html"), ("site", "*.txt"), ("tools/i18n", "*.json"), ("src/Lang", "*.json"), ("src/Core", "*.cs"), ("src/Views", "*.cs") }
                .SelectMany(p => Directory.EnumerateFiles(Path.Combine(repo, p.Item1), p.Item2, SearchOption.AllDirectories)))
            .Concat(Directory.EnumerateFiles(Path.Combine(repo, "tools"), "*.mjs")).Concat(Directory.EnumerateFiles(Path.Combine(repo, "worker", "stats", "dashboard"), "*.js"))
            .Append(Path.Combine(repo, "src", "MainWindow.xaml")).Append(Path.Combine(repo, "worker", "stats", "src", "brief.js"))
            .Where(f => !Path.GetFileName(f).StartsWith("release-", StringComparison.Ordinal) && File.ReadAllText(f).Contains(deAntes)).Select(f => Path.GetRelativePath(repo, f)).ToList();
        check("Update check: o interruptor tem um só nome em todo o lado", comNomeVelho.Count == 0, string.Join(", ", comNomeVelho));
        // 1.2.4: a procura antecipada ao arrancar, no mesmo dia UTC, vai ao GitHub; cada sítio que diz quando se pergunta ao GitHub diz também esta
        const string second = "for a second check on the same UTC day when the app opens";
        var ghWhat = Contacts.All.Where(c => c.Hosts.Contains("api.github.com")).Select(c => c.What).ToList();
        var said = new[] { ("README.md", Read("README.md")), ("docs/PRIVACY-AND-SECURITY.md", Read("docs", "PRIVACY-AND-SECURITY.md")), ("docs/TELEMETRY.md", doc),
            ("llms.txt", Read("llms.txt")), ("site/llms.txt", Read("site", "llms.txt")), ("a dica do Count daily update checks", cuBox), ("Contacts (GitHub)", string.Join("\n", ghWhat)) };
        var semCaso = said.Where(x => !x.Item2.Contains(second)).Select(x => x.Item1).ToList();
        check("Update check: cada texto que diz quando se pergunta ao GitHub diz também a segunda procura do dia ao arrancar", ghWhat.Count == 1 && semCaso.Count == 0, string.Join(", ", semCaso));
    }
}
