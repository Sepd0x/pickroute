#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using SRT;
using SRT.Core;

// 1.2.3, a primeira abertura contada sem ID: uma instalação nova diz uma vez ao Worker do projeto que abriu pela primeira vez
// (GET /v1/first?ch=stable|test), seja qual for a resposta às estatísticas, com os mesmos interruptores do sinal de app aberta.
// Pelo comportamento: o pedido num Worker falso, o settings.json gravado e lido como na abertura seguinte, o Log. Nenhum pedido sai do PC.
static class Correcoes123PrimeiraAberturaTests
{
    const string W = Updater.WorkerBase;

    sealed class FakeWorker : HttpMessageHandler
    {
        public readonly List<(string Method, string Url, string[] Headers, bool Body, string Ua, string? Open)> Seen = new();
        public Func<HttpResponseMessage> Answer = () => new HttpResponseMessage(HttpStatusCode.NoContent);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add((r.Method.Method, r.RequestUri!.AbsoluteUri, r.Headers.Select(h => h.Key).ToArray(), r.Content != null, r.Headers.UserAgent.ToString(),
                r.Headers.TryGetValues(Updater.OpenHeader, out var v) ? string.Join(",", v) : null));
            return Task.FromResult(Answer());
        }
        public int First => Seen.Count(x => x.Url.Contains("/v1/first"));
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-first123-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A start of the app on <paramref name="file"/>: settings.json read as the app reads it, and saved the same way.</summary>
    static Settings Load(string file) => Store.Load(file, () => new Settings());

    /// <summary>A new install's first start: the stats notice's answer (the install's Options step or the notice), the count's first
    /// value as the window decides it, then the mark. The settings saved to <paramref name="file"/>.</summary>
    static (Settings S, bool Marked) NewInstall(string file, bool? setupStats, bool noticeAnswer, string? worker = W, bool demo = false, bool? count = null)
    {
        var stats = App.StatsGate(Array.Empty<string>(), () => noticeAnswer, file, setupStats);
        var s = Settings.NewInstall();
        s.StatsAccepted = true; s.StatsOff = stats.Off;
        s.CountUpdateCheck = count ?? Settings.CountDefault(stats.FirstStart, !stats.Off);
        var marked = MainWindow.MarkFirstOpen(s, stats.FirstStart, demo, false, worker!);
        Store.Save(file, s);
        return (s, marked);
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        // ---- 1. o pedido, letra a letra
        check("1.ª abertura: o URL é exatamente o do Worker com ?ch=stable", Updater.FirstUrl(W, false) == "https://stats.cs2ipchanger.workers.dev/v1/first?ch=stable", Updater.FirstUrl(W, false));
        check("1.ª abertura: o canal de teste é ?ch=test", Updater.FirstUrl(W + "/", true) == "https://stats.cs2ipchanger.workers.dev/v1/first?ch=test", Updater.FirstUrl(W + "/", true));
        foreach (var test in new[] { false, true })
        {
            var w = new FakeWorker();
            var ok = await Updater.SignalFirst(W, test, w);
            var (method, url, heads, body, ua, open) = w.Seen.Single();
            check($"1.ª abertura: um GET ao URL exato ({(test ? "test" : "stable")}), a query só com ch", ok && method == "GET" && url == Updater.FirstUrl(W, test)
                && new Uri(url).Query == (test ? "?ch=test" : "?ch=stable"), url);
            check($"1.ª abertura: sem corpo, só o User-Agent constante e x-pickroute-open: 1, sem versão nem ID ({(test ? "test" : "stable")})", !body
                && heads.SequenceEqual(new[] { "User-Agent", Updater.OpenHeader }) && open == "1" && ua == AppIds.UserAgent
                && !ua.Contains(AppInfo.Version) && !url.Contains(AppInfo.Version) && !url.Contains("id=") && !url.Contains("version"), string.Join(",", heads) + " " + ua + " " + url);
        }
        var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(SecurityTests.Repo(), "worker", "stats", "contract.json"))).RootElement.GetProperty("first");
        check("1.ª abertura: o caminho e o cabeçalho são os do contrato que o Worker lê", new Uri(Updater.FirstUrl(W, false)).AbsolutePath == contract.GetProperty("path").GetString()
            && Updater.OpenHeader == contract.GetProperty("header").GetString()
            && contract.GetProperty("channels").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "stable", "test" }), contract.ToString());

        // ---- 2. a 1.ª abertura de uma instalação nova marca e manda uma vez, com Send e com Don't send
        foreach (var (name, setup, notice) in new (string, bool?, bool)[] { ("Send no instalador", true, true), ("Don't send no instalador", false, true), ("Don't send no aviso", null, false) })
        {
            var dir = TempDir();
            var file = Path.Combine(dir, "settings.json");
            var (s, marked) = NewInstall(file, setup, notice);
            check($"1.ª abertura: {name}: fica marcada e gravada", marked && s.FirstOpenPending && Load(file).FirstOpenPending, "");
            var w = new FakeWorker();
            var saved = 0;
            var sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => { saved++; Store.Save(file, s); }, w);
            check($"1.ª abertura: {name}: manda uma vez e deixa de estar por contar", sent && w.First == 1 && w.Seen.Count == 1 && !s.FirstOpenPending && saved == 1 && !Load(file).FirstOpenPending, $"{w.Seen.Count} {saved}");
        }

        // ---- 3. sem resposta boa fica por contar e vai na abertura seguinte; depois de 204 nunca mais
        {
            var dir = TempDir();
            var file = Path.Combine(dir, "settings.json");
            var (s, _) = NewInstall(file, true, true);
            var w = new FakeWorker { Answer = () => throw new TaskCanceledException("timeout") };
            var sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => Store.Save(file, s), w);
            check("1.ª abertura: timeout: não conta como enviada e fica por contar", !sent && w.First == 1 && s.FirstOpenPending && Load(file).FirstOpenPending, "");
            s = Load(file);   // a abertura seguinte
            w = new FakeWorker { Answer = () => new HttpResponseMessage(HttpStatusCode.InternalServerError) };
            sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => Store.Save(file, s), w);
            check("1.ª abertura: 500: volta a mandar na abertura seguinte e continua por contar", !sent && w.First == 1 && Load(file).FirstOpenPending, "");
            s = Load(file);
            w = new FakeWorker();
            sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => Store.Save(file, s), w);
            check("1.ª abertura: a seguir manda outra vez e com 204 deixa de estar por contar", sent && w.First == 1 && !Load(file).FirstOpenPending, "");
            for (var i = 0; i < 3; i++)
            {
                s = Load(file);
                w = new FakeWorker();
                sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => Store.Save(file, s), w);
                check($"1.ª abertura: depois de 204 não manda mais (abertura {i + 1})", !sent && w.Seen.Count == 0, "");
            }
        }

        // ---- 4. quem atualiza (settings.json de antes, sem o campo) nunca conta como novo
        {
            var dir = TempDir();
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{\"CheckUpdates\": true, \"CountUpdateCheck\": true, \"StatsAccepted\": true, \"StatsNotice\": " + Telemetry.NoticeVersion + ", \"TestVersions\": false}");
            var stats = App.StatsGate(Array.Empty<string>(), () => throw new InvalidOperationException("the notice was answered before"), file, null);
            var s = Load(file);
            var marked = MainWindow.MarkFirstOpen(s, stats.FirstStart, false, false, W);
            var w = new FakeWorker();
            var sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => Store.Save(file, s), w);
            check("1.ª abertura: uma atualização (settings.json antigo) não marca nem manda", !stats.FirstStart && !s.FirstOpenPending && !marked && !sent && w.Seen.Count == 0, "");
            // Don't send dito antes da 1.1.0 (sem a contagem): também nada
            File.WriteAllText(file, "{\"CheckUpdates\": true, \"StatsAccepted\": true, \"StatsOff\": true, \"StatsNotice\": 1}");
            stats = App.StatsGate(Array.Empty<string>(), () => false, file, null);
            s = Load(file);
            check("1.ª abertura: uma atualização com as estatísticas desligadas também não", !MainWindow.MarkFirstOpen(s, stats.FirstStart, false, false, W) && !s.FirstOpenPending, "");
            check("1.ª abertura: uma cópia das definições não leva nem traz o por contar", SettingsBackup.SettingsLeftOut.Contains("FirstOpenPending"), "");
        }

        // ---- 5. contagem desligada, procura desligada, demo ou sem Worker: não marca nem manda
        foreach (var (name, count, check_, demo, worker) in new (string, bool, bool, bool, string?)[]
        {
            ("Count my daily update check desligado", false, true, false, W),
            ("Check for updates desligado", true, false, false, W),
            ("demo", true, true, true, W),
            ("sem Worker nesta build", true, true, false, null),
            ("Worker vazio", true, true, false, ""),
        })
        {
            var dir = TempDir();
            var file = Path.Combine(dir, "settings.json");
            var stats = App.StatsGate(Array.Empty<string>(), () => true, file, true);
            var s = Settings.NewInstall();
            s.CountUpdateCheck = count; s.CheckUpdates = check_;
            var marked = MainWindow.MarkFirstOpen(s, stats.FirstStart, demo, false, worker!);
            check($"1.ª abertura: {name}: não marca", stats.FirstStart && !marked && !s.FirstOpenPending, "");
            s.FirstOpenPending = true;   // marcada antes, desligada depois
            var w = new FakeWorker();
            var sent = await MainWindow.FirstOpenSignal(s, demo, false, worker!, () => { }, w);
            check($"1.ª abertura: {name}: não manda (fica por contar para quando voltar a ligar)", !sent && w.Seen.Count == 0 && s.FirstOpenPending, "");
        }

        // ---- 6. um Worker antigo (404) não rebenta nem enche o Log
        {
            var s = Settings.NewInstall();
            s.CountUpdateCheck = true;
            MainWindow.MarkFirstOpen(s, true, false, false, W);
            var seen = new List<string>();
            void On(LogEntry e) { lock (seen) seen.Add(e.Text ?? ""); }
            Log.Added += On;
            bool sent; string err = "";
            try { sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => { }, new FakeWorker { Answer = () => new HttpResponseMessage(HttpStatusCode.NotFound) }); }
            catch (Exception ex) { sent = true; err = ex.Message; }
            Log.Added -= On;
            List<string> mine;
            lock (seen) mine = seen.Where(t => t.Contains("First-start", StringComparison.OrdinalIgnoreCase) || t.Contains("first start", StringComparison.OrdinalIgnoreCase)).ToList();
            check("1.ª abertura: 404: não lança, não conta como enviada, fica por contar e escreve no máximo uma linha no Log", !sent && err == "" && s.FirstOpenPending && mine.Count <= 1, err + " " + string.Join(" | ", mine));
            bool r; err = "";
            try { r = await Updater.SignalFirst(W, false, new FakeWorker { Answer = () => throw new HttpRequestException("no route") }); } catch (Exception ex) { r = true; err = ex.Message; }
            check("1.ª abertura: sem rede: não lança e não conta como enviada", !r && err == "", err);
        }

        // ---- 7. o PC de quem desenvolve (a mesma marca que põe dev nas estatísticas): não marca nem manda
        {
            var dir = TempDir();
            string F(string n) => Path.Combine(dir, n);
            var (mark, legacy, tel) = (F("dev-pc"), F("old-dev-pc"), F("telemetry.json"));
            check("1.ª abertura: PC sem marca nenhuma não é de quem desenvolve", !Telemetry.DevPcMarked(mark, legacy, tel, false), "");
            check("1.ª abertura: a build de desenvolvimento é", Telemetry.DevPcMarked(mark, legacy, tel, true), "");
            File.WriteAllText(tel, "{\"Mine\": false}");
            check("1.ª abertura: um telemetry.json sem Mine não marca", !Telemetry.DevPcMarked(mark, legacy, tel, false), "");
            File.WriteAllText(tel, "{\"Mine\": true}");
            check("1.ª abertura: uma instalação já guardada como Mine é", Telemetry.DevPcMarked(mark, legacy, tel, false), "");
            File.Delete(tel);
            File.WriteAllText(legacy, "");
            check("1.ª abertura: a marca na pasta antiga é", Telemetry.DevPcMarked(mark, legacy, tel, false), "");
            File.Delete(legacy);
            File.WriteAllText(mark, "");
            var devPc = Telemetry.DevPcMarked(mark, legacy, tel, false);
            check("1.ª abertura: a marca dev-pc da build de desenvolvimento é, e lê-la não escreve nada", devPc && Directory.GetFiles(dir).Length == 1, "");

            var file = F("settings.json");
            var stats = App.StatsGate(Array.Empty<string>(), () => true, file, true);
            var s = Settings.NewInstall();
            s.CountUpdateCheck = true;
            var marked = MainWindow.MarkFirstOpen(s, stats.FirstStart, false, devPc, W);
            check("1.ª abertura: no PC de quem desenvolve a 1.ª abertura não fica marcada", stats.FirstStart && !marked && !s.FirstOpenPending, "");
            s.FirstOpenPending = true;   // marcada antes de a marca aparecer
            var w = new FakeWorker();
            var sent = await MainWindow.FirstOpenSignal(s, false, devPc, W, () => { }, w);
            check("1.ª abertura: no PC de quem desenvolve não manda o /v1/first", !sent && w.Seen.Count == 0, "");
            sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => { }, w);
            check("1.ª abertura: o mesmo pendente sem a marca manda (o teste acima não passa por outro motivo)", sent && w.First == 1, "");
        }

        // ---- 8. o Log de quem disse Don't send não diz que nada é contado (a 1.ª abertura e a procura de atualizações contam sem ID)
        {
            var src = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Replace('\\', '/').Contains("/src/Privado/") && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)).Select(File.ReadAllText));
            check("1.ª abertura: nenhuma linha do Log diz \"Nothing is counted or sent\" (contradizia a linha da 1.ª abertura)", !src.Contains("Nothing is counted or sent"), "");
            check("1.ª abertura: Don't send no aviso e o interruptor dizem que são as estatísticas de uso que não vão",
                src.Contains("\"Usage stats turned off in the notice. No usage stats are counted or sent.\"") && src.Contains("\"Usage stats turned off. No usage stats are counted or sent.\""), "");
            var readme = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "README.md"));
            var row = readme.Split('\n').FirstOrDefault(l => l.StartsWith("| Checking for updates")) ?? "";
            // os textos públicos dizem o sinal anónimo sem ID e o interruptor, sem caminhos nem para que se conta
            check("1.ª abertura: a tabela dos serviços do README diz o sinal anónimo sem ID", row.Contains("an anonymous signal with no ID") && !row.Contains("/v1/") && !row.Contains("first time"), row);
            foreach (var f in new[] { "README.md", "docs/TELEMETRY.md", "docs/PRIVACY-AND-SECURITY.md" })
                check($"1.ª abertura: {f} diz o sinal e o interruptor que o desliga", File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(f.Split('/')).ToArray())) is var text
                    && text.Contains("Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count my daily update check.")
                    && !text.Contains("/v1/first") && !text.Contains("opens for the first time"), f);
        }
    }
}
