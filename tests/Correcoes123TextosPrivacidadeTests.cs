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
        var old = new[] { "asks before it sends anything", "before anything is sent", "Off: nothing is sent", "nothing is counted or sent", "Usage stats are off: nothing is sent",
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
            var page = Read($"site/{l}index.html");
            check($"Textos: a FAQ da home em {l.TrimEnd('/')} tem o sinal na língua da página", !page.Contains(S1) && page.Contains("FAQPage"), l);
        }
    }
}
