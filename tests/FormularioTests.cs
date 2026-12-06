#nullable enable
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using SRT;
using SRT.Core;

// Log > Report a problem como formulário na app (src/Core/Feedback.cs, src/Views/MainWindow.FeedbackForm.cs; o servidor em
// worker/stats/src/feedback.js): a limpeza do texto igual à do .zip, o pedido com o ID próprio do formulário e o .zip em base64, o .zip
// do Save bug report encolhido até caber, os erros do servidor por palavras, os dois passos no XAML (nada sai antes do Send do 2.º),
// os cliques que não contam com o ID das estatísticas e os documentos. Com SRT_FEEDBACK_LOCAL=<url> envia também a um Worker local.
static class FormularioTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-formulario-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Feedback.File_ = Path.Combine(tmp, "feedback.json");
            Texto(check);
            Zip(check, tmp);
            Pedidos(check).GetAwaiter().GetResult();
            Local(check).GetAwaiter().GetResult();
            Janela(check);
        }
        finally
        {
            Feedback.TestHttp = null;
            Feedback.File_ = null;
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static void Texto(Action<string, bool, string> check)
    {
        var c = Feedback.Clean("Change IP\r\nfica preso\u0007 em 198.51.100.7 na conta GhostPlayer\n\n\n\nfim", new[] { "198.51.100.7" }, new[] { "GhostPlayer" });
        check("Formulário: o texto fica com as quebras de linha, sem caracteres de controlo, o IP de casa e os nomes tapados",
            c.Why == null && c.Text == "Change IP\nfica preso  em home-ip na conta (hidden)\n\nfim", c.Text.Replace("\n", "\\n"));
        check("Formulário: menos de 10 letras é curto", Feedback.Clean("  it broke ").Why == "short" && Feedback.Clean("it broke again today").Why == null, "");
        check("Formulário: no máximo 4000 caracteres", Feedback.Clean(new string('a', 9000)).Text.Length == Feedback.MaxText, "");
        var js = Read("worker", "stats", "src", "feedback.js");
        check("Formulário: os limites são os do servidor (texto, mínimo, .zip)",
            js.Contains($"FEEDBACK_TEXT = {Feedback.MaxText};") && js.Contains($"FEEDBACK_MIN = {Feedback.Min};") && js.Contains("FEEDBACK_ZIP = 1_500_000;") && Feedback.MaxZip == 1_500_000, "");
    }

    static void Zip(Action<string, bool, string> check, string tmp)
    {
        // O .zip do Save bug report, com os registos da Steam grandes: com menos de cada registo cabe no que o servidor guarda
        var steam = Path.Combine(tmp, "steam");
        Directory.CreateDirectory(Path.Combine(steam, "logs"));
        // Palavras de letras ao acaso, que quase não comprimem e que a limpeza não troca por (hidden) (hex comprido conta como um ID)
        var rnd = new Random(7);
        var noise = new StringBuilder();
        while (noise.Length < 6_000_000)
        {
            for (var i = 0; i < 6; i++) noise.Append((char)('a' + rnd.Next(26)));
            noise.Append(rnd.Next(12) == 0 ? '\n' : ' ');
        }
        File.WriteAllText(Path.Combine(steam, "logs", "connection_log.txt"), noise.ToString());
        var now = "Pickroute test\nhome 198.51.100.7\n";
        var full = Report.Build(now, "{ }", steam, null, new[] { "198.51.100.7" });
        var fit = Feedback.Fit(tail => Report.Build(now, "{ }", steam, null, new[] { "198.51.100.7" }, null, tail));
        check("Formulário: o .zip inteiro passava do limite e o encolhido cabe", full.Length > Feedback.MaxZip && fit != null && fit.Bytes.Length <= Feedback.MaxZip && fit.Tail < Report.TailBytes,
            $"{full.Length} -> {fit?.Bytes.Length} ({fit?.Tail})");
        using (var z = new ZipArchive(new MemoryStream(fit!.Bytes)))
        {
            var nowTxt = new StreamReader(z.GetEntry("now.txt")!.Open()).ReadToEnd();
            check("Formulário: o .zip enviado é o do Save bug report, com o IP de casa tapado", nowTxt.Contains("home home-ip") && !nowTxt.Contains("198.51.100.7")
                && z.GetEntry("steam/connection_log.txt") != null, nowTxt);
        }
        check("Formulário: a lista do 2.º passo tem cada ficheiro do .zip com o seu tamanho",
            fit.Files.Any(f => f.Name == "steam/connection_log.txt" && f.Size <= fit.Tail) && fit.Files.Any(f => f.Name == "now.txt"), string.Join(", ", fit.Files.Select(f => f.Name)));
        check("Formulário: sem nada que caiba, não há .zip", Feedback.Fit(_ => new byte[Feedback.MaxZip + 1]) == null, "");
        var preview = Feedback.Preview("problem", "the text", "10.0.26100", fit);
        check("Formulário: o 2.º passo mostra cada campo e cada ficheiro", preview.Contains("Kind: Problem") && preview.Contains("Windows: 10.0.26100") && preview.Contains("the text")
            && preview.Contains("steam/connection_log.txt") && preview.Contains("random ID"), preview);
        check("Formulário: sem .zip o 2.º passo diz que não vai nenhum", Feedback.Preview("idea", "x", "10.0.1", null).Contains("No .zip."), "");
    }

    static async Task Pedidos(Action<string, bool, string> check)
    {
        string? url = null, body = null;
        var answer = (204, "");
        Feedback.TestHttp = (u, b) => { url = u; body = b; return Task.FromResult(answer); };
        check("Formulário: nada é feito antes do primeiro envio (nem o ID)", !File.Exists(Feedback.File_), "");
        var zip = new byte[] { 0x50, 0x4b, 5, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        var r = await Feedback.Send("problem", "Change IP gets stuck", "10.0.26100", zip);
        using (var d = JsonDocument.Parse(body!))
        {
            var keys = d.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToList();
            var id = d.RootElement.GetProperty("id").GetString();
            check("Formulário: o pedido vai para /v1/feedback com v, id, app, kind, text, win e o .zip em base64, e mais nada",
                r == null && url!.EndsWith("/v1/feedback") && string.Join(",", keys) == "app,id,kind,text,v,win,zip"
                && Convert.FromBase64String(d.RootElement.GetProperty("zip").GetString()!).SequenceEqual(zip), string.Join(",", keys));
            check("Formulário: o ID é próprio do formulário (feedback.json), feito e guardado só ao enviar",
                id is { Length: 32 } && Feedback.Load().Id == id && Path.GetFileName(Feedback.File_) == "feedback.json", id ?? "");
        }
        await Feedback.Send("idea", "an idea for later", "10.0.26100", null);
        check("Formulário: sem .zip o pedido não leva o campo zip", !body!.Contains("\"zip\""), body);
        var errs = new List<string?>();
        foreach (var a in new[] { (429, "{\"error\":\"limit\"}"), (429, "{\"error\":\"full\"}"), (413, ""), (429, "later"), (500, "x"), (400, "{\"error\":\"short\"}") })
        {
            answer = a;
            errs.Add(await Feedback.Send("problem", "Change IP gets stuck", "10.0.26100", null));
        }
        check("Formulário: as respostas do servidor viram palavras (limit, full, big, busy, server, short)", string.Join(",", errs) == "limit,full,big,busy,server,short", string.Join(",", errs));
        Feedback.TestHttp = (_, _) => throw new HttpRequestException("down");
        check("Formulário: sem rede diz offline", await Feedback.Send("problem", "Change IP gets stuck", "10.0.1", null) == "offline", "");
        Feedback.TestHttp = null;
        check("Formulário: um .zip acima do limite nem sai do PC", await Feedback.Send("problem", "Change IP gets stuck", "10.0.1", new byte[Feedback.MaxZip + 1]) == "big", "");
        var texts = new[] { "limit", "full", "big", "busy", "offline", "server" }.Select(MainWindow.FeedbackError).ToList();
        check("Formulário: cada erro tem a sua frase", texts.Distinct().Count() == texts.Count && texts[0].Contains("3 reports"), string.Join(" | ", texts));
    }

    /// <summary>Contra um Worker local (wrangler dev, o D1 local): SRT_FEEDBACK_LOCAL=http://127.0.0.1:8787. Sem a variável, não corre.</summary>
    static async Task Local(Action<string, bool, string> check)
    {
        if (Environment.GetEnvironmentVariable("SRT_FEEDBACK_LOCAL") is not { Length: > 0 } local) return;
        Environment.SetEnvironmentVariable("SRT_FEEDBACK_URL", local);
        try
        {
            using var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            using (var w = new StreamWriter(z.CreateEntry("now.txt").Open())) w.Write("Pickroute local test\n" + new string('x', 200_000));
            var r = await Feedback.Send("problem", "Local test of the Report a problem form, with a zip.", Feedback.Windows, ms.ToArray());
            check("Formulário: o Worker local guardou um relatório com .zip", r == null, r ?? "");
        }
        finally { Environment.SetEnvironmentVariable("SRT_FEEDBACK_URL", null); }
    }

    static void Janela(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        var form = Read("src", "Views", "MainWindow.FeedbackForm.cs");
        var report = Read("src", "Views", "MainWindow.Report.cs");
        check("Formulário: Report a problem abre o formulário na app, e o GitHub fica como Use GitHub instead",
            form.Contains("void ReportProblem_Click(object sender, RoutedEventArgs e) => OpenFeedback(\"problem\");") && !report.Contains("void ReportProblem_Click")
            && xaml.Contains("Click=\"FeedbackGithub_Click\"") && report.Contains("OpenUrl(IssueUrl("), "");
        check("Formulário: Problem e Idea, a caixa de 4000, Attach diagnostic files ligado, Review report, Send report só no 2.º passo",
            xaml.Contains("x:Name=\"FeedbackPane\"") && xaml.Contains("x:Name=\"FbProblem\"") && xaml.Contains("x:Name=\"FbIdea\"")
            && xaml.Contains("x:Name=\"FeedbackInput\" MaxLength=\"4000\"") && xaml.Contains("x:Name=\"FbAttach\" Style=\"{StaticResource Switch}\" Margin=\"0,20,0,0\" IsChecked=\"True\"")
            && xaml.Contains("Click=\"FeedbackNext_Click\" Content=\"Review report\"") && xaml.Contains("Click=\"FeedbackSend_Click\" Content=\"Send report\" Visibility=\"Collapsed\"")
            && xaml.Contains("x:Name=\"FeedbackCheck\" Visibility=\"Collapsed\""), "");
        check("Formulário: o 2.º passo é um resumo legível (mensagem, ficheiros, versões) e os detalhes técnicos abrem por baixo; há o X das perguntas",
            xaml.Contains("x:Name=\"FeedbackSumText\"") && xaml.Contains("x:Name=\"FeedbackSumZip\"") && xaml.Contains("x:Name=\"FeedbackSumWin\"")
            && xaml.Contains("Content=\"Show technical details\"") && xaml.Contains("Visibility=\"Collapsed\"/>\n                        </StackPanel>\n                        <TextBlock x:Name=\"FeedbackStatus\"")
            && xaml.Contains("Margin=\"0,10,8,0\" Click=\"FeedbackClose_Click\"") && MainWindow.FeedbackZipLine(null) == "Not attached.", "");
        check("Formulário: só o Send do 2.º passo chama Feedback.Send, e no demo nada é enviado",
            form.Split("Feedback.Send(").Length == 2 && form.IndexOf("async void FeedbackSend_Click", StringComparison.Ordinal) < form.IndexOf("Feedback.Send(", StringComparison.Ordinal)
            && form.Contains("if (FeedbackOffline) { CloseFeedback(clear: true); Toast(Loc.T(\"Demo: nothing was sent.\"), true); return; }"), "");
        check("Formulário: o .zip é o mesmo do Save bug report (ReportParts e Report.Build)", form.Contains("await ReportParts();") && report.Contains("var (now, json, steamDir, console, hide, personal) = await ReportParts();")
            && form.Contains("Report.Build(now, json, steamDir, console, h, p, tail)"), "");
        check("Formulário: os cliques no formulário não contam no mapa de calor", Read("src", "Views", "MainWindow.Telemetry.cs").Contains("FeedbackPane.Visibility == Visibility.Visible);"), "");
        var contract = JsonDocument.Parse(Read("worker", "stats", "contract.json")).RootElement.GetProperty("notCounted").GetProperty("clicks").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        check("Formulário: Review e Send nunca contam com o ID das estatísticas (a app e o contrato do Worker)",
            Telemetry.NotCounted.Contains("FeedbackNext_Click") && Telemetry.NotCounted.Contains("FeedbackSend_Click") && contract.SetEquals(Telemetry.NotCounted), string.Join(",", contract));
        var tel = Read("docs", "TELEMETRY.md");
        var sec = tel[tel.IndexOf("## Report a problem", StringComparison.Ordinal)..tel.IndexOf("## What the app contacts", StringComparison.Ordinal)];
        check("Formulário: docs/TELEMETRY.md diz cada campo, os limites e os 30 dias",
            new[] { "`v`", "`id`", "`app`", "`kind`", "`win`", "`text`", "`zip`", "3 a day", "30 days", "1.5 MB" }.All(sec.Contains), "");
        check("Formulário: a página de privacidade diz o que é enviado, quem guarda e por quanto tempo",
            Read("docs", "PRIVACY-AND-SECURITY.md") is var priv && priv.Contains("## Report a problem") && priv.Contains("Kept 30 days, then deleted"), "");
    }
}
