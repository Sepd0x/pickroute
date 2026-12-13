#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 1.2.3, os textos de privacidade dizem o verdadeiro: a app pergunta antes de enviar estatísticas de uso, mas o sinal anónimo da procura
// de atualizações (sem ID) vai com Send e com Don't send. Nenhum texto (README, docs, llms.txt, a home e o is-it-safe nas 7 línguas, a app)
// diz que a app pergunta antes de enviar qualquer coisa, que nada é enviado antes da resposta ou que desligada nada é enviado; a FAQ da
// home e o JSON-LD dela dizem o sinal e o interruptor que o desliga.
static class Correcoes123TextosPrivacidadeTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(string rel) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(rel.Split('/')).ToArray())).Replace("\r\n", "\n");

    static readonly string[] Langs = { "", "pt-br/", "es/", "ru/", "tr/", "de/", "pl/" };

    /// <summary>The texts people and AIs read about privacy: the docs, both llms.txt, and the home and the safety guide in every language.</summary>
    internal static List<string> PrivacyTexts() => new[] { "README.md", "docs/PRIVACY-AND-SECURITY.md", "docs/TELEMETRY.md", "llms.txt", "site/llms.txt", "tools/site-pages.mjs" }
        .Concat(Langs.SelectMany(l => new[] { $"site/{l}index.html", $"site/{l}is-it-safe/index.html" })).ToList();

    public static void Run(Action<string, bool, string> check)
    {
        // ---- o que deixou de ser verdade, em inglês e como as traduções o diziam
        // "before anything is sent" alone is also the Profiles guide (the changes shown before they go to Steam): only the stats' sentence counts
        var old = new[] { "asks before it sends anything", "Don't send, before anything is sent", "question comes before anything is sent","Off: nothing is sent", "nothing is counted or sent", "Usage stats are off: nothing is sent",
            "pergunta antes de enviar qualquer coisa", "antes de qualquer envio", "antes de enviar nada", "прежде чем что-либо отправить", "bir şey gönderilmeden önce",
            "bir şey göndermeden önce sorar", "bevor sie etwas sendet", "Vor deiner Zustimmung wird nichts gesendet", "bevor irgendetwas gesendet wird", "zanim cokolwiek wyśle" };
        var still = PrivacyTexts().Where(f => old.Any(o => Read(f).Contains(o))).ToList();
        check("Textos: nenhum texto de privacidade diz que a app pergunta antes de enviar qualquer coisa ou que nada é enviado", still.Count == 0, string.Join(", ", still));
        check("Textos: README, docs/PRIVACY-AND-SECURITY.md, llms.txt e o is-it-safe dizem que pergunta antes das estatísticas de uso",
            new[] { "README.md", "site/is-it-safe/index.html" }.All(f => Read(f).Contains("the app asks before it sends any usage stats"))
            && Read("docs/PRIVACY-AND-SECURITY.md").Contains("The app asks before it sends any usage stats")
            && new[] { "README.md", "site/llms.txt", "llms.txt" }.All(f => Read(f).Contains("first start asks, with Send stats and Don't send, before any usage stats are sent")), "");

        // ---- a app: Settings > Privacy e See what is sent, nas 7 línguas
        var xaml = Read("src/MainWindow.xaml");
        check("Textos: Send usage stats diz que desligada não vão estatísticas de uso (o sinal sem ID continua)",
            xaml.Contains("Text=\"Helps find and fix bugs. Off: no usage stats are sent (or counted), and the app works the same.\"")
            && xaml.Contains("ToolTip=\"Off: no usage stats are sent (or counted). The random ID stays") && !xaml.Contains("Off: nothing is"), "");
        var head = MainWindow.StatsPreviewHeadText(new Telemetry.Preview(false, "{}", "{}", "{}", null), DateTime.UtcNow);
        check("Textos: See what is sent, com as estatísticas desligadas, diz que não vão estatísticas de uso", head.StartsWith("Usage stats are off: no usage stats are sent (or counted).", StringComparison.Ordinal), head);
        var keys = new[] { "Helps find and fix bugs. Off: no usage stats are sent (or counted), and the app works the same.",
            "Off: no usage stats are sent (or counted). The random ID stays, so turning it on again carries on with the same one.",
            "Usage stats are off: no usage stats are sent (or counted). This is what would go out if you turned them on." };
        foreach (var lang in LocTests.Translated)
        {
            var tr = Loc.Load(lang);
            var falta = keys.Where(k => !tr.TryGetValue(k, out var t) || t.Length == 0 || t == k || t.Contains('—') || t.Contains('–')).ToList();
            check($"Textos: {lang} tem os textos da privacidade na sua língua", falta.Count == 0, string.Join(" | ", falta));
        }

        // ---- a FAQ da home: as estatísticas e o sinal sem ID, com o interruptor, no texto e no JSON-LD
        const string S1 = "Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count my daily update check.";
        var home = Read("site/index.html");
        check("Textos: a FAQ da home e o JSON-LD dizem o sinal anónimo sem ID e o interruptor", home.Split(S1 + " The full list is in the").Length == 3, "");
        foreach (var l in Langs.Skip(1))
        {
            // a tradução da resposta (tools/i18n/<língua>.json), até ao link do README, tem de estar na página: na FAQ e no JSON-LD
            var answer = System.Text.Json.JsonDocument.Parse(Read($"tools/i18n/{l.TrimEnd('/')}.json")).RootElement.GetProperty("index").EnumerateObject()
                .Where(p => p.Name.StartsWith("It sends usage stats only if you accept them", StringComparison.Ordinal) && p.Name.Contains(S1)).Select(p => p.Value.GetString() ?? "").SingleOrDefault() ?? "";
            var text = answer.Contains("<a1>") ? answer[..answer.IndexOf("<a1>", StringComparison.Ordinal)] : "";
            var page = Read($"site/{l}index.html");
            var times = text.Length > 0 ? page.Split(text).Length - 1 : 0;
            check($"Textos: a FAQ da home em {l.TrimEnd('/')} tem o sinal na língua da página, também no JSON-LD", text.Length > 0 && !text.Contains(S1) && !page.Contains(S1)
                && (text.Contains('"') || text.Contains('\\') ? times >= 1 : times >= 2), $"{l}: {times}");
        }
    }

    sealed class Taken : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage r, CancellationToken ct)
            => Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
    }

    /// <summary>
    /// O sinal anónimo nos textos e na app, sem explicar a mais: What the app contacts tem uma linha para ele, ligada como o código que o
    /// manda decide; o Log não diz para que se conta; os textos públicos não dão caminhos do servidor nem dizem que se contam aberturas ou instalações.
    /// </summary>
    public static async Task RunSignal(Action<string, bool, string> check)
    {
        const string W = Updater.WorkerBase;
        const string What = "An anonymous signal with no ID, to check for updates and now and then while the app is open (Settings > Updates > Count my daily update check).";
        var lines = Contacts.All.Where(c => c.Hosts.Contains("stats.cs2ipchanger.workers.dev") && (c.What.Contains("update check") || c.What.Contains("signal"))).ToList();
        check("Sinal: What the app contacts tem uma só linha para a procura e o sinal, sem dizer para que se conta", lines.Count == 1 && lines[0].What == What, string.Join(" | ", lines.Select(c => c.What)));
        foreach (var (checkUpdates, count) in new[] { (true, true), (true, false), (false, true), (false, false) })
        {
            var s = Settings.NewInstall();
            s.CheckUpdates = checkUpdates; s.CountUpdateCheck = count;
            var sends = MainWindow.MarkFirstOpen(s, true, false, false, W) && Updater.OpenSignalOn(checkUpdates, count, false, W);
            var state = new Contacts.State(checkUpdates, count, true, true, true, true);
            var shown = MainWindow.ContactLines(state).Where(l => l.What == What).Select(l => l.On).ToList();
            check($"Sinal: Check for updates {(checkUpdates ? "on" : "off")}, Count my daily update check {(count ? "on" : "off")}: a linha diz {(sends ? "On now" : "Off now")}, como o código que o manda",
                lines.Count == 1 && lines[0].On(state) == sends && shown.SequenceEqual(new[] { sends ? "On now" : "Off now" }), string.Join(",", shown));
        }
        foreach (var lang in LocTests.Translated)
            check($"Sinal: a linha de What the app contacts está traduzida em {lang}", Loc.Load(lang).TryGetValue(What, out var t) && t.Length > 0 && t != What && !t.Contains('—') && !t.Contains('–'), lang);
        var telemetry = Read("docs/TELEMETRY.md");
        check("Sinal: a tabela do docs/TELEMETRY.md tem a mesma linha", telemetry.Contains("| Pickroute's server | `stats.cs2ipchanger.workers.dev` | " + What.TrimEnd('.') + " |"), "");

        // o Log quando o servidor recebe o sinal de uma só vez: nenhuma linha que diga o que se conta
        {
            var s = Settings.NewInstall();
            s.CheckUpdates = true; s.CountUpdateCheck = true;
            MainWindow.MarkFirstOpen(s, true, false, false, W);
            var seen = new List<string>();
            void On(LogEntry e) { lock (seen) seen.Add(e.Text ?? ""); }
            Log.Added += On;
            bool sent;
            try { sent = await MainWindow.FirstOpenSignal(s, false, false, W, () => { }, new Taken()); }
            finally { Log.Added -= On; }
            List<string> logged;
            lock (seen) logged = seen.ToList();
            check("Sinal: enviado, o Log não diz que contou uma primeira abertura", sent && !s.FirstOpenPending && !logged.Any(t => t.Contains("first", StringComparison.OrdinalIgnoreCase)
                || t.Contains("count", StringComparison.OrdinalIgnoreCase) || t.Contains("install", StringComparison.OrdinalIgnoreCase)), string.Join(" | ", logged));
            lock (seen) seen.Clear();
            Log.Added += On;
            var s2 = Settings.NewInstall();
            s2.CheckUpdates = true; s2.CountUpdateCheck = true;
            MainWindow.MarkFirstOpen(s2, true, false, false, W);
            try { await MainWindow.FirstOpenSignal(s2, false, false, W, () => throw new IOException("disk full"), new Taken()); }
            finally { Log.Added -= On; }
            lock (seen) logged = seen.ToList();
            check("Sinal: as definições por gravar dizem só isso no Log", logged.Count(t => t.StartsWith("Couldn't save the settings (disk full).", StringComparison.Ordinal)) == 1
                && !logged.Any(t => t.Contains("first", StringComparison.OrdinalIgnoreCase) || t.Contains("counted", StringComparison.OrdinalIgnoreCase)), string.Join(" | ", logged));
        }

        // os textos públicos: sem caminhos do servidor e sem dizer que se contam aberturas, instalações ou apps abertas
        var path = new System.Text.RegularExpressions.Regex(@"(?<![\w.])/v1\b");
        var semCaminho = new[] { "README.md", "docs/PRIVACY-AND-SECURITY.md", "docs/TELEMETRY.md", "llms.txt", "site/llms.txt" }
            .Concat(Langs.Select(l => $"site/{l}is-it-safe/index.html")).Where(f => path.IsMatch(Read(f))).ToList();
        check("Sinal: os textos de privacidade não dão os caminhos do servidor", semCaminho.Count == 0, string.Join(", ", semCaminho));
        var counts = new[] { "opens for the first time", "first start happened", "first-start count", "first starts", "how many apps are open", "count how many", "so new users can be counted",
            "returns can be counted", "virus scanners", "so the dashboard", "HMAC", "16 bits" };
        var explica = PrivacyTexts().Where(f => counts.Any(c => Read(f).Contains(c, StringComparison.OrdinalIgnoreCase)))
            .Concat(Contacts.All.Where(c => counts.Any(x => c.What.Contains(x, StringComparison.OrdinalIgnoreCase))).Select(c => "Contacts: " + c.What)).ToList();
        check("Sinal: nenhum texto de privacidade diz para que se conta o sinal (aberturas, instalações, apps abertas) nem como se protege o servidor", explica.Count == 0, string.Join(", ", explica));

        // o que é de dentro do projeto não aparece nos documentos públicos; a autoridade de proteção de dados é a de cada um
        var internas = new (string File, string[] Words)[]
        {
            ("README.md", new[] { "recording build", "demo never", "(in Portugal, the CNPD)" }),
            ("docs/PRIVACY-AND-SECURITY.md", new[] { "recording build", "(in Portugal, the CNPD)" }),
            ("docs/TELEMETRY.md", new[] { "recording build", "from the demo" }),
            ("docs/DESIGN.md", new[] { "src/Privado", "publish/ui-mapa" }),
            ("docs/SMOKE.md", new[] { "publish/", "src/Privado", "NoPrivado", "--demo" }),
            ("docs/RELEASING.md", new[] { "publish/provas", "publish/config.json", "`fase3`", "`fase4`", "`fase5`" }),
        };
        var ficaram = internas.SelectMany(x => x.Words.Where(w => Read(x.File).Contains(w)).Select(w => x.File + ": " + w)).ToList();
        check("Textos: os documentos públicos não falam do que é de dentro do projeto", ficaram.Count == 0, string.Join(", ", ficaram));
        check("Textos: README e a página de privacidade mandam para a autoridade de proteção de dados de cada um",
            new[] { "README.md", "docs/PRIVACY-AND-SECURITY.md" }.All(f => Read(f).Contains("You can also complain to your data protection authority.")), "");
    }
}
