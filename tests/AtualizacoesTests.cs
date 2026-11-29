#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using SRT;
using SRT.Core;

// 29 nov., depois da 1.1.0, o dono: "auto update não funcionou e forçar update só dá a selecionar a opção de test; o Show da API key não
// funciona". Um teste por correção, cada um falhava no código da 1.1.0 (f9fbcda):
// R1 o recurso do redirect de releases/latest segue o nome novo do repo (Sepd0x/pickroute: primeiro um 301 para o releases/latest
//    novo, só depois o 302 para a tag; a 1.1.0 não achava tag nenhuma e o recurso nunca funcionava);
// R2 Settings > Maintenance > Check now: procura já, no canal escolhido, e diz o que encontrou (falhou, há uma nova, é a mais recente);
// R3 o Show da chave já não fica cinzento com os nomes escondidos: o clique diz porquê;
// R4 "the key" da chave da API estava traduzido como tecla do teclado em pt-BR, es e ru.
// Os membros novos leem-se por reflexão, para o ficheiro compilar também no código de antes (e aí falhar).
static class AtualizacoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>GitHub depois do nome novo: o endereço antigo dá 301 para o releases/latest novo, esse dá 302 para a tag.</summary>
    sealed class RenamedGithub : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var u = req.RequestUri!.ToString();
            Asked.Add(u);
            var resp = new HttpResponseMessage(HttpStatusCode.NotFound);
            if (u == "https://github.com/Sepd0x/cs2-ip-changer/releases/latest")
            { resp.StatusCode = HttpStatusCode.MovedPermanently; resp.Headers.Location = new Uri("https://github.com/Sepd0x/pickroute/releases/latest"); }
            else if (u == "https://github.com/Sepd0x/pickroute/releases/latest")
            { resp.StatusCode = HttpStatusCode.Found; resp.Headers.Location = new Uri("https://github.com/Sepd0x/pickroute/releases/tag/v1.1.0"); }
            return Task.FromResult(resp);
        }
    }

    /// <summary>Um redirect para outro sítio: nunca se segue.</summary>
    sealed class ElsewhereGithub(string to) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Calls++;
            var resp = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            resp.Headers.Location = new Uri(to);
            return Task.FromResult(resp);
        }
    }

    public static void Run(Action<string, bool, string> check)
    {
        R1(check);
        R2(check);
        R3(check);
        R4(check);
    }

    static void R1(Action<string, bool, string> check)
    {
        var m = typeof(Updater).GetMethod("LatestByRedirect", BindingFlags.Public | BindingFlags.Static);
        check("Atualizações R1: há um recurso do redirect que se pode testar", m != null, "");
        if (m == null) return;
        Updater.Release? Run(HttpMessageHandler h) => ((Task<Updater.Release?>)m.Invoke(null, [h, CancellationToken.None])!).GetAwaiter().GetResult();

        var gh = new RenamedGithub();
        var r = Run(gh);
        check("Atualizações R1: depois do nome novo, o redirect encontra a 1.1.0", r?.Version == "1.1.0" && r.Test == false, r?.Version ?? "null");
        check("Atualizações R1: os links são os do Pickroute.exe no repo novo",
            r?.ExeUrl == "https://github.com/Sepd0x/pickroute/releases/download/v1.1.0/Pickroute.exe"
            && r.ShaUrl == r.ExeUrl + ".sha256" && r.SigUrl == r.ExeUrl + ".sha256.sig", r?.ExeUrl ?? "");
        // A app já pergunta no endereço do repo novo: um pedido só (o salto do endereço antigo continua aceite, ver abaixo)
        check("Atualizações R1: um pedido, já no endereço do repo novo", gh.Asked.Count == 1 && gh.Asked[0] == "https://github.com/Sepd0x/pickroute/releases/latest", string.Join(" ", gh.Asked));
        check("Atualizações R1: um salto para o releases/latest de qualquer dos dois nomes do repo ainda se segue",
            Updater.RenamedLatest(new Uri("https://github.com/Sepd0x/cs2-ip-changer/releases/latest")) != null
            && Updater.RenamedLatest(new Uri("https://github.com/Sepd0x/pickroute/releases/latest")) != null, "");

        foreach (var to in new[] { "https://evil.example/Sepd0x/pickroute/releases/latest", "https://github.com/someone/pickroute/releases/latest",
                                   "http://github.com/Sepd0x/pickroute/releases/latest", "https://github.com/Sepd0x/pickroute/releases" })
        {
            var h = new ElsewhereGithub(to);
            var x = Run(h);
            check($"Atualizações R1: um redirect para {to} não se segue", x == null && h.Calls == 1, h.Calls.ToString());
        }
        var loop = new ElsewhereGithub("https://github.com/Sepd0x/pickroute/releases/latest");
        check("Atualizações R1: um redirect em círculo para ao fim de três pedidos", Run(loop) == null && loop.Calls == 3, loop.Calls.ToString());

        var upd = Src("Core", "Updater.cs");
        var latest = upd[upd.IndexOf("public static async Task<Release> Latest(")..];
        latest = latest[..latest.IndexOf("\n    }\n")];
        check("Atualizações R1: o Latest usa esse recurso quando a API falha", latest.Contains("await LatestByRedirect(null, ct)"), "");
    }

    static void R2(Action<string, bool, string> check)
    {
        var says = typeof(MainWindow).GetMethod("CheckNowSays", BindingFlags.Public | BindingFlags.Static);
        var resultType = typeof(MainWindow).GetNestedType("UpdateCheckResult");
        var outcomeType = typeof(MainWindow).GetNestedType("UpdateOutcome");
        check("Atualizações R2: há um texto para o Check now", says != null && resultType != null && outcomeType != null, "");
        if (says == null || resultType == null || outcomeType == null) return;
        object Result(string outcome, string? error = null) => Activator.CreateInstance(resultType, Enum.Parse(outcomeType, outcome), error)!;
        string Says(object? last, DateTime? at, string? known, bool test, string current) => (string)says.Invoke(null, [last, at, known, test, current])!;
        var at = new DateTime(2026, 11, 29, 18, 40, 0);

        check("Atualizações R2: antes de procurar diz que ainda não procurou", Says(null, null, null, false, "1.1.0") == "Not checked yet.", Says(null, null, null, false, "1.1.0"));
        var latest = Says(Result("Latest"), at, "1.1.0", false, "1.1.0");
        check("Atualizações R2: sem nada novo diz que é a mais recente e quando", latest == "You have the latest version (1.1.0). Checked " + Fmt.When(at) + ".", latest);
        var found = Says(Result("Found"), at, "1.1.1", false, "1.1.0");
        check("Atualizações R2: com uma nova diz qual e onde carregar", found == MainWindow.UpdateToast("1.1.1", false) && found.Contains("1.1.1"), found);
        var test = Says(Result("Found"), at, "1.2.0-beta.1", true, "1.1.0");
        check("Atualizações R2: uma versão de teste diz que é de teste", test == MainWindow.UpdateToast("1.2.0-beta.1", true), test);
        var failed = Says(Result("Failed", "No such host is known"), at, "1.1.0", false, "1.1.0");
        check("Atualizações R2: falhou diz porquê", failed == "Couldn't check: No such host is known. Try again later.", failed);
        var older = Says(Result("Latest"), at, "1.0.1", false, "1.1.0");
        check("Atualizações R2: uma versão conhecida mais antiga não se oferece", older.StartsWith("You have the latest version"), older);

        var xaml = Src("MainWindow.xaml");
        // em Maintenance, logo a seguir ao grupo App (que já tem as 7 coisas do DESIGN.md), e à cabeça dele
        var maint = xaml[xaml.IndexOf("Header=\"Maintenance\"")..];
        maint = maint[..maint.IndexOf("Header=\"Remove the app\"")];
        check("Atualizações R2: o Check now está em Settings > Maintenance, à cabeça",
            maint.Contains("x:Name=\"CheckNowBtn\"") && maint.Contains("Click=\"CheckNow_Click\"") && maint.Contains("x:Name=\"CheckNowText\"")
            && maint.IndexOf("CheckNowBtn") < maint.IndexOf("OpenData_Click"), "");
        var upd = Src("Views", "MainWindow.Update.cs");
        check("Atualizações R2: procura já (force) e o texto segue cada procura",
            upd.Contains("await CheckForUpdates(force: true)") && upd.Contains("_lastCheck = outcome") && upd.Contains("ShowCheckNow();"), "");
        check("Atualizações R2: uma procura que falha fica dita", upd.Contains("return outcome = new(UpdateOutcome.Failed, ex.Message)"), "");
    }

    static void R3(Action<string, bool, string> check)
    {
        var set = Src("Views", "MainWindow.Settings.cs");
        check("Atualizações R3: o Show da chave já não fica cinzento", !set.Contains("ApiKeyShowBtn.IsEnabled = !HideLogins"), "");
        var click = set[set.IndexOf("void ApiKeyShow_Click")..];
        click = click[..click.IndexOf("\n    }\n")];
        check("Atualizações R3: com os nomes escondidos o clique diz porquê", click.Contains("if (HideLogins) { Toast(ApiKeyShowTip(true"), "");
        check("Atualizações R3: e a chave continua escondida", set.Contains("show &= !HideLogins;"), "");
    }

    static void R4(Action<string, bool, string> check)
    {
        string[] keys = ["Hide usernames is on (Settings > Privacy): the key stays hidden.", "OBS or Streamlabs is open (Settings > Privacy): the key stays hidden.", "Hides the key"];
        foreach (var (code, bad) in new[] { ("pt-BR", "tecla"), ("es", "tecla"), ("ru", "клавиш") })
        {
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", code + ".json")))!;
            var wrong = keys.Where(k => t.TryGetValue(k, out var v) && v.Contains(bad, StringComparison.OrdinalIgnoreCase)).ToList();
            check($"Atualizações R4: em {code} a chave da API não é uma tecla", wrong.Count == 0, string.Join(" | ", wrong));
        }
    }
}
