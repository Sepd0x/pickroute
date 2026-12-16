#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using SRT;
using SRT.Core;

// Quantas apps estão abertas: enquanto a app está aberta manda GET /v1/open?ch=stable|test ao Worker do projeto, um ao abrir e
// depois um a cada 30 minutos (3 minutos para cada lado), só com "Check for updates" e "Count my daily update check" ligados.
// Sem versão, sem ID, sem corpo, sem cookies. A procura de atualizações verdadeira continua uma vez por dia. Aqui nenhum pedido
// sai do PC: o Worker é um handler falso.
static class AbertasTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    sealed class FakeWorker : HttpMessageHandler
    {
        public readonly List<(string Method, string Url, string[] Headers, bool Body, string Ua)> Seen = new();
        public Func<HttpResponseMessage> Answer = () => new HttpResponseMessage(HttpStatusCode.NoContent);
        public string? OpenValue;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add((r.Method.Method, r.RequestUri!.AbsoluteUri, r.Headers.Select(h => h.Key).ToArray(), r.Content != null, r.Headers.UserAgent.ToString()));
            OpenValue = r.Headers.TryGetValues(Updater.OpenHeader, out var v) ? string.Join(",", v) : null;
            return Task.FromResult(Answer());
        }
    }

    /// <summary>Um Worker falso com as duas portas: 204 ao sinal (/v1/open) e as tags à procura (/v1/latest), e quantos pedidos teve cada uma.</summary>
    sealed class LatestAndOpen : HttpMessageHandler
    {
        public int Open, Latest;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.RequestUri!.AbsolutePath == "/v1/open") { Interlocked.Increment(ref Open); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); }
            if (r.RequestUri.AbsolutePath == "/v1/latest")
            {
                Interlocked.Increment(ref Latest);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("{\"stable\":\"v99.0.0\",\"test\":\"v99.1.0-beta.1\"}", System.Text.Encoding.UTF8, "application/json") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    const string W = Updater.WorkerBase;

    public static void Run(Action<string, bool, string> check)
    {
        // ---- o pedido, letra a letra
        check("Apps abertas: o URL é exatamente o do Worker com ?ch=stable", Updater.OpenUrl(W, false) == "https://stats.cs2ipchanger.workers.dev/v1/open?ch=stable", Updater.OpenUrl(W, false));
        check("Apps abertas: o canal de teste é ?ch=test", Updater.OpenUrl(W, true) == "https://stats.cs2ipchanger.workers.dev/v1/open?ch=test", "");
        var w = new FakeWorker();
        var ok = Updater.SignalOpen(W, false, w).Result;
        var (method, url, heads, body, ua) = w.Seen.Single();
        check("Apps abertas: um GET ao URL exato, a query só com ch", ok && method == "GET" && url == Updater.OpenUrl(W, false) && new Uri(url).Query == "?ch=stable", url);
        check("Apps abertas: sem corpo e sem cabeçalhos além do User-Agent constante (sem versão) e do x-pickroute-open: 1", !body
            && heads.SequenceEqual(new[] { "User-Agent", Updater.OpenHeader }) && ua == AppIds.UserAgent && w.OpenValue == "1"
            && !ua.Contains(AppInfo.Version), string.Join(",", heads) + " " + ua);
        check("Apps abertas: o cabeçalho é o mesmo que o Worker pede", Updater.OpenHeader == "x-pickroute-open"
            && Read("worker", "stats", "src", "latest.js").Contains("export const OPEN_HEADER = 'x-pickroute-open';"), "");
        check("Apps abertas: o URL nunca leva a versão da app nem um ID", !url.Contains(AppInfo.Version) && !url.Contains("id=") && !url.Contains("version"), url);
        var upd = Read("src", "Core", "Updater.cs");
        var ou = upd[upd.IndexOf("public static string OpenUrl(", StringComparison.Ordinal)..];
        ou = ou[..ou.IndexOf('\n')];
        check("Apps abertas: literal: OpenUrl só tem o endereço e o canal", ou.Contains("\"/v1/open?ch=\"") && !ou.Contains("Version") && !ou.Contains("AppInfo"), ou);
        check("Apps abertas: literal: só um sítio no código monta /v1/open", Directory.GetFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin") && !f.Contains(Path.DirectorySeparatorChar + "obj") && !f.EndsWith("Updater.cs"))
            .All(f => !File.ReadAllText(f).Contains("/v1/open")), "");
        var so = upd[upd.IndexOf("public static async Task<bool> SignalOpen(", StringComparison.Ordinal)..];
        so = so[..so.IndexOf("\n    }\n", StringComparison.Ordinal)];
        check("Apps abertas: sem cookies, sem redirecionamentos, 15 s no máximo, e a resposta não é lida", so.Contains("new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }")
            && so.Contains("CancelAfter(TimeSpan.FromSeconds(15))") && !so.Contains("ReadAs"), "");

        // ---- falhas: nunca rebenta, só diz que não chegou
        foreach (var (name, answer) in new (string, Func<HttpResponseMessage>)[]
        {
            ("503", () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            ("200 em vez de 204", () => new HttpResponseMessage(HttpStatusCode.OK)),
            ("sem rede", () => throw new HttpRequestException("no route")),
        })
        {
            w = new FakeWorker { Answer = answer };
            bool r; string err = "";
            try { r = Updater.SignalOpen(W, true, w).Result; } catch (Exception ex) { r = true; err = ex.Message; }
            check($"Apps abertas: {name}: não conta como enviado e não rebenta", !r && err == "", err);
        }

        // ---- quando sai: as duas definições ligadas, uma build com o Worker, sem demo
        check("Apps abertas: com a procura e a contagem ligadas, sai", Updater.OpenSignalOn(true, true, false, W), "");
        check("Apps abertas: contagem desligada: não sai", !Updater.OpenSignalOn(true, false, false, W), "");
        check("Apps abertas: contagem por decidir (null): não sai", !Updater.OpenSignalOn(true, null, false, W), "");
        check("Apps abertas: procura desligada: não sai", !Updater.OpenSignalOn(false, true, false, W), "");
        check("Apps abertas: demo: não sai", !Updater.OpenSignalOn(true, true, true, W), "");
        check("Apps abertas: sem Worker nesta build (Debug, testes): não sai", !Updater.OpenSignalOn(true, true, false, null) && !Updater.OpenSignalOn(true, true, false, ""), "");
        check("Apps abertas: os testes nunca usam o Worker verdadeiro", Updater.WorkerInUse != Updater.WorkerBase, Updater.WorkerInUse ?? "null");

        // ---- de quanto em quanto: 30 minutos, 3 para cada lado, a média nos 30
        var t0 = new DateTime(2026, 12, 4, 21, 0, 0, DateTimeKind.Utc);
        check("Apps abertas: a meio do intervalo, 30 minutos certos", Updater.NextOpenSignal(t0, 0.5) == t0.AddMinutes(30), "");
        check("Apps abertas: o mais cedo 27 minutos, o mais tarde 33", Updater.NextOpenSignal(t0, 0) == t0.AddMinutes(27) && Updater.NextOpenSignal(t0, 1) == t0.AddMinutes(33), "");
        var rng = new Random(7);
        var gaps = Enumerable.Range(0, 2000).Select(_ => (Updater.NextOpenSignal(t0, rng.NextDouble()) - t0).TotalMinutes).ToArray();
        check("Apps abertas: em média um sinal a cada 30 minutos (um por janela)", Math.Abs(gaps.Average() - 30) < 0.2 && gaps.Min() >= 27 && gaps.Max() <= 33, gaps.Average().ToString("0.00"));
        check("Apps abertas: o primeiro sai logo (sem data, já está na hora)", Updater.OpenSignalDue(default, t0), "");
        check("Apps abertas: antes da hora não sai", !Updater.OpenSignalDue(t0.AddMinutes(29), t0), "");
        check("Apps abertas: na hora sai", Updater.OpenSignalDue(t0, t0) && Updater.OpenSignalDue(t0, t0.AddSeconds(5)), "");
        check("Apps abertas: o relógio atrasado (a próxima a mais de 33 min) não o cala", Updater.OpenSignalDue(t0.AddHours(5), t0), "");

        // ---- ligado à app: em cada tick, a hora em UTC, a próxima marcada antes de enviar, o canal das definições
        var mw = Read("src", "Views", "MainWindow.Update.cs");
        var tick = mw[mw.IndexOf("void OpenSignalTick()", StringComparison.Ordinal)..];
        tick = tick[..tick.IndexOf("\n    }\n", StringComparison.Ordinal)];
        check("Apps abertas: o tick respeita os dois interruptores e a demo", tick.Contains("Updater.OpenSignalOn(_s.CheckUpdates, _s.CountUpdateCheck, _demo, worker)"), "");
        // O envio passou para MainWindow.OpenSignal (o PC do programador fica de fora): o canal corre-se em SinalAbertaPcDevTests
        var send = tick.IndexOf("OpenSignal(_s, _demo, devPc, worker)", StringComparison.Ordinal);
        check("Apps abertas: a próxima é marcada antes de enviar (um pedido lento não manda dois)", send > 0 && tick.IndexOf("_nextOpenSignal = Updater.NextOpenSignal(", StringComparison.Ordinal) < send
            && tick.Contains("DateTime.UtcNow"), "");
        check("Apps abertas: o canal é o das definições (Get test versions)", mw.Contains("var test = s.TestVersions;") && mw.Contains("Updater.SignalOpen(worker, test, handler)"), "");
        check("Apps abertas: o tick de 5 s chama-o, ao lado da procura diária", Read("src", "MainWindow.xaml.cs").Contains("OpenSignalTick();"), "");
        // A procura verdadeira continua uma vez por dia, pelo comportamento: 72 h com a app aberta, um tique por minuto, a decisão, o pedido e o
        // que fica gravado como a app faz (CheckWaits, RunCheck, TakeCheck), e o sinal ao lado (OpenSignalDue, NextOpenSignal, OpenSignal)
        {
            var lo = new LatestAndOpen();
            int gh = 0;
            var rel = new Updater.Release("99.0.0", "v99.0.0", "https://github.com/Sepd0x/pickroute/releases/tag/v99.0.0", "x", "x");
            Task<Updater.Release> Github(bool test, CancellationToken ct) { gh++; return Task.FromResult(rel); }
            var start = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Local);
            var s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = start.AddDays(-2), LastUpdateCheck = start.AddDays(-2) };
            var waits = new MainWindow.CheckWaits();
            var checks = new List<DateTime>();
            var r7 = new Random(7);
            DateTime next = default;
            int signals = 0;
            for (var t = start; t < start.AddHours(72); t = t.AddMinutes(1))
            {
                var kind = waits.Due(s, false, t == start, t);
                if (kind != MainWindow.CheckKind.NotDue)
                {
                    var res = MainWindow.RunCheck(s, kind, t, W, lo, Github).Result;
                    if (res != null) MainWindow.TakeCheck(s, false, res, t);
                    waits.Done(kind, res == null, t);
                    checks.Add(t);
                }
                var u = t.ToUniversalTime();
                if (Updater.OpenSignalDue(next, u))
                {
                    next = Updater.NextOpenSignal(u, r7.NextDouble());
                    if (MainWindow.OpenSignal(s, false, false, W, lo).Result) signals++;
                }
            }
            var between = checks.Zip(checks.Skip(1), (a, b) => b - a).ToArray();
            check("Apps abertas: a procura verdadeira continua uma vez por dia (72 h abertas: 3 procuras, 24 h entre elas, a 1.ª ao arrancar)",
                checks.Count == 3 && lo.Latest + gh == 3 && checks[0] == start && between.All(g => g >= TimeSpan.FromHours(24)),
                $"{checks.Count} procuras, {lo.Latest} ao Worker, {gh} ao GitHub, {string.Join(" ", between.Select(g => g.TotalHours.ToString("0.0")))}");
            check("Apps abertas: e o sinal sai à volta de um a cada 30 minutos nessas 72 h (130 a 160)", signals == lo.Open && signals is >= 130 and <= 160, $"{signals} {lo.Open}");
        }

        // ---- dito em todo o lado, como o sinal anónimo da procura (sem dizer para que se conta): What the app contacts, README, TELEMETRY, privacidade, o site
        var line = Contacts.All.SingleOrDefault(c => c.What.StartsWith("An anonymous signal with no ID, to check for updates and now and then while the app is open"));
        check("Apps abertas: What the app contacts tem a linha, ligada só com os dois interruptores", line != null && line.Hosts.SequenceEqual(new[] { "stats.cs2ipchanger.workers.dev" })
            && line.On(new Contacts.State(true, true, false, false, false, false)) && !line.On(new Contacts.State(true, false, true, true, true, true)) && !line.On(new Contacts.State(false, true, true, true, true, true)), "");
        foreach (var l in LocTests.Translated)
            check($"Apps abertas: a linha está traduzida em {l}", line != null && Read("src", "Lang", l + ".json").Contains("\"" + line.What + "\": \""), l);
        const string s1 = "Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count my daily update check.";
        foreach (var f in new[] { "README.md", "docs/TELEMETRY.md", "docs/PRIVACY-AND-SECURITY.md" })
        {
            var text = Read(f.Split('/'));
            check($"Apps abertas: {f} diz o sinal e o interruptor, sem caminhos nem para que se conta", text.Contains(s1) && !text.Contains("/v1/open") && !text.Contains("how many apps are open"), f);
        }
        foreach (var l in new[] { "", "pt-br/", "es/", "ru/", "tr/", "de/", "pl/" })
        {
            // nas outras línguas, a tradução do item do sinal (tools/i18n/<língua>.json) tem de estar na página, inteira
            var item = l == "" ? s1 : System.Text.Json.JsonDocument.Parse(Read("tools", "i18n", l.TrimEnd('/') + ".json")).RootElement.GetProperty("is-it-safe").EnumerateObject()
                .Where(p => p.Name.StartsWith(s1, StringComparison.Ordinal)).Select(p => p.Value.GetString() ?? "").SingleOrDefault() ?? "";
            var page = Read(("site/" + l + "is-it-safe/index.html").Split('/'));
            check($"Apps abertas: a guia is-it-safe {(l == "" ? "en" : l.TrimEnd('/'))} fala do sinal sem ID, na sua língua", item.Length > 0 && (l == "" || !item.Contains(s1))
                && page.Contains(l == "" ? "<li>" + s1 : "<li>" + item + "</li>") && !page.Contains("how many apps are open"), l);
        }
        var abertasLog = Read("CHANGELOG.md");
        check("Apps abertas: o CHANGELOG diz em [Unreleased] ou na 1.2.0", abertasLog[..abertasLog.IndexOf("## [1.1.1]", StringComparison.Ordinal)].Contains("sends the update check's anonymous signal now and then"), "");
    }
}
