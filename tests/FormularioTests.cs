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
            SteamLogs(check, tmp);
            Pedidos(check).GetAwaiter().GetResult();
            Copias(check, tmp);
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
            js.Contains($"FEEDBACK_TEXT = {Feedback.MaxText};") && js.Contains($"FEEDBACK_MIN = {Feedback.Min};") && js.Contains("FEEDBACK_ZIP = 1_000_000;") && Feedback.MaxZip == 1_000_000, "");

        // O corpo com o maior .zip e o texto mais comprido que o JSON mais alonga (cada carácter fora do ASCII escrito como \uXXXX) cabe no
        // FEEDBACK_BODY do servidor: o base64 escrito como string trocava cada sinal de mais por seis caracteres (u002B escapado) e um .zip de 1 000 000 bytes dava
        // 1 437 366 bytes
        var m = System.Text.RegularExpressions.Regex.Match(js, @"FEEDBACK_BODY = ([\d_]+);");
        var limit = m.Success ? long.Parse(m.Groups[1].Value.Replace("_", "")) : 0;
        var zip = new byte[Feedback.MaxZip];
        for (var i = 0; i + 2 < zip.Length; i += 3) { zip[i] = 0xFB; zip[i + 1] = 0xEF; zip[i + 2] = 0xBE; }   // base64 "++++" de ponta a ponta
        var longest = Feedback.Clean(string.Concat(Enumerable.Repeat("é\"😀<", Feedback.MaxText))).Text;
        var body = Feedback.Body(Guid.NewGuid().ToString("N"), "1.2.0-beta.99", "problem", longest, "10.0.26100", zip);
        var bytes = Encoding.UTF8.GetByteCount(body);
        bool same;
        using (var d = JsonDocument.Parse(body)) same = d.RootElement.GetProperty("zip").GetBytesFromBase64().SequenceEqual(zip) && d.RootElement.GetProperty("text").GetString() == longest;
        check("Formulário: o pedido com o maior .zip e o texto mais comprido cabe no FEEDBACK_BODY do servidor (o base64 vai sem escapes)",
            limit > 0 && longest.Length == Feedback.MaxText && bytes <= limit && !body.Contains("\\u002B") && body.Contains("++++") && same, $"{bytes} de {limit}");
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

        // Cada tentativa monta o .zip inteiro: um .zip 3 vezes maior que o registo diz que 1 MB e 512 KB também não cabem, e não se montam
        byte[] small;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true)) using (var w = new StreamWriter(z.CreateEntry("now.txt").Open())) w.Write("x");
            small = ms.ToArray();
        }
        var tried = new List<long>();
        var fit3 = Feedback.Fit(t => { tried.Add(t); return t * 3 <= Feedback.MaxZip ? small : new byte[t * 3]; });
        check("Formulário: o encolher não monta o .zip com registos que o tamanho anterior já diz que não cabem",
            fit3 != null && fit3.Tail == 256 << 10 && tried.SequenceEqual(new long[] { 2 << 20, 256 << 10 }), string.Join(",", tried));
        tried.Clear();
        var none = Feedback.Fit(t => { tried.Add(t); return new byte[Feedback.MaxZip * 50]; });
        check("Formulário: o mais pequeno tenta-se sempre, mesmo quando o anterior diz que não cabe",
            none == null && tried.SequenceEqual(new long[] { 2 << 20, 32 << 10 }), string.Join(",", tried));
        var preview = Feedback.Preview("problem", "the text", "10.0.26100", fit);
        check("Formulário: o 2.º passo mostra cada campo e cada ficheiro", preview.Contains("Kind: Problem") && preview.Contains("Windows: 10.0.26100") && preview.Contains("the text")
            && preview.Contains("steam/connection_log.txt") && preview.Contains("random ID"), preview);
        check("Formulário: sem .zip o 2.º passo diz que não vai nenhum", Feedback.Preview("idea", "x", "10.0.1", null).Contains("No .zip."), "");
    }

    // Os registos da Steam no .zip: a pasta logs feita junção para outra pasta não leva os ficheiros de lá, e de uma pasta com muitos só
    // vão os 8 escritos por último
    static void SteamLogs(Action<string, bool, string> check, string tmp)
    {
        List<string> Names(byte[] zip) { using var z = new ZipArchive(new MemoryStream(zip)); return z.Entries.Select(e => e.FullName).ToList(); }

        var steam = Path.Combine(tmp, "steam-juncao");
        var other = Path.Combine(tmp, "outra-pasta");
        Directory.CreateDirectory(steam);
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "connection_log.txt"), "FICHEIRO DE OUTRA PASTA");
        var logs = Path.Combine(steam, "logs");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{logs}\" \"{other}\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            p.WaitForExit(10000);
        if (Directory.Exists(logs) && File.GetAttributes(logs).HasFlag(FileAttributes.ReparsePoint))
        {
            var zip = Report.Build("now", "{ }", steam, null, null);
            var names = Names(zip);
            using var z = new ZipArchive(new MemoryStream(zip));
            var note = new StreamReader(z.GetEntry("steam/logs-left-out.txt")?.Open() ?? Stream.Null).ReadToEnd();
            check("Formulário: a pasta logs da Steam feita junção não leva para o .zip os ficheiros de outra pasta, e o .zip diz porquê",
                !names.Contains("steam/connection_log.txt") && note.Contains("link or junction") && !Encoding.UTF8.GetString(zip).Contains("OUTRA PASTA"), string.Join(", ", names));
            // A pasta mudada para junção depois da verificação (entre o IsLink e a leitura): cada ficheiro aberto confere a pasta real
            var esperada = Report.SteamLogsReal(steam);
            var recusou = false;
            try { using var s = SafeFile.OpenRead(Path.Combine(logs, "connection_log.txt"), esperada); }
            catch (IOException) { recusou = true; }
            check("Formulário: a pasta logs feita junção depois da verificação também não é lida (a pasta real do ficheiro aberto não é a da Steam)",
                esperada != null && esperada.EndsWith(@"\logs", StringComparison.OrdinalIgnoreCase) && recusou, esperada ?? "sem pasta");
            Directory.Delete(logs);   // só a junção
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, "connection_log.txt"), "da steam");
            using (var s = SafeFile.OpenRead(Path.Combine(logs, "connection_log.txt"), Report.SteamLogsReal(steam)))
                check("Formulário: a pasta logs que é mesmo da Steam lê-se com a mesma verificação", new StreamReader(s).ReadToEnd() == "da steam", "");
            var rep = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Report.cs"));
            check("Formulário: o .zip lê cada registo da Steam com a pasta real esperada",
                rep.Contains("AddTail(\"steam/\" + Path.GetFileName(f), f, true, outside: true, realDir: real);") && rep.Contains("SafeFile.OpenRead(file, realDir)"), "");
            Directory.Delete(logs, true);
        }
        else Console.WriteLine("SALTO Formulário: a pasta logs da Steam em junção (mklink /J não correu)");

        var many = Path.Combine(tmp, "steam-muitos");
        Directory.CreateDirectory(Path.Combine(many, "logs"));
        var start = DateTime.UtcNow.AddHours(-1);
        for (var i = 0; i < 30; i++)
        {
            var f = Path.Combine(many, "logs", $"connection_log_{i:00}.txt");
            File.WriteAllText(f, "log " + i);
            File.SetLastWriteTimeUtc(f, start.AddMinutes(i));
        }
        var got = Names(Report.Build("now", "{ }", many, null, null)).Where(n => n.StartsWith("steam/")).ToList();
        check("Formulário: de uma pasta logs com 30 registos da Steam só vão os 8 escritos por último",
            Report.MaxSteamLogs == 8 && got.SequenceEqual(Enumerable.Range(22, 8).Select(i => $"steam/connection_log_{i:00}.txt")), string.Join(", ", got));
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
            // 1.2.4: mais o t, o token só deste relatório para a resposta do programador (RespostasTests.cs); o contacto só quando é dado
            check("Formulário: o pedido vai para /v1/feedback com v, id, app, kind, text, win, t e o .zip em base64, e mais nada",
                r == null && url!.EndsWith("/v1/feedback") && string.Join(",", keys) == "app,id,kind,t,text,v,win,zip"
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

        // O feedback.json não se consegue gravar (aqui a "pasta" dele é um ficheiro): o envio segue com um ID só desta sessão, o mesmo
        // nos envios seguintes, e nada rebenta para o clique que espera por ele
        var saved = Feedback.File_;
        var savedId = Feedback.Load().Id;
        try
        {
            Feedback.File_ = Path.Combine(saved, "sub", "feedback.json");
            var ids = new List<string?>();
            Feedback.TestHttp = (_, b) => { using var d = JsonDocument.Parse(b); ids.Add(d.RootElement.GetProperty("id").GetString()); return Task.FromResult((204, "")); };
            string? r1 = "?", r2 = "?", threw = null;
            try { r1 = await Feedback.Send("problem", "Change IP gets stuck", "10.0.26100", null); r2 = await Feedback.Send("idea", "an idea for later", "10.0.26100", null); }
            catch (Exception ex) { threw = ex.GetType().Name + ": " + ex.Message; }
            check("Formulário: sem conseguir gravar o ID o relatório vai na mesma, com um ID só desta sessão (o mesmo nos dois envios)",
                threw == null && r1 == null && r2 == null && ids.Count == 2 && ids[0] is { Length: 32 } && ids[0] == ids[1] && ids[0] != savedId && !File.Exists(Feedback.File_),
                threw ?? string.Join(",", ids));
        }
        finally { Feedback.File_ = saved; Feedback.TestHttp = null; }
        var form = Read("src", "Views", "MainWindow.FeedbackForm.cs");
        var send = form[form.IndexOf("async void FeedbackSend_Click", StringComparison.Ordinal)..form.IndexOf("void FeedbackOpenZip_Click", StringComparison.Ordinal)];
        check("Formulário: o Send liberta sempre o formulário (try/finally à volta do envio, e qualquer erro vira uma frase)",
            send.Contains("try { err = await Feedback.Send(kind, _fbText, Feedback.Windows, _fbZip?.Bytes, _fbContact); }") && send.Contains("catch (Exception ex) { err = \"server\";")
            && send.Contains("finally { FeedbackBusy(false); }") && send.Split("FeedbackBusy(false)").Length == 2, "");
        var core = Read("src", "Core", "Feedback.cs");
        check("Formulário: o ID é pedido dentro do try do envio", core.IndexOf("        try\n        {\n            var token = NewToken();\n            var body = Body(IdOrUnsaved(), App, kind, text, win, zip, token, contact);", StringComparison.Ordinal) > 0
            && !core.Contains("Body(IdFor()"), "");

        // Um .zip que não se conseguiu montar não é "grande demais"
        var next = form[form.IndexOf("async void FeedbackNext_Click", StringComparison.Ordinal)..form.IndexOf("static byte[] SampleFeedbackZip", StringComparison.Ordinal)];
        check("Formulário: falhar a montar o .zip diz que não deu para reunir os ficheiros, não que é grande demais",
            next.Contains("catch (Exception ex) { failed = true; _fbZip = null;") && next.Contains("FeedbackError(failed ? \"files\" : \"big\")")
            && MainWindow.FeedbackError("files").StartsWith("Couldn't collect the diagnostic files.") && MainWindow.FeedbackError("files") != MainWindow.FeedbackError("big")
            && MainWindow.FeedbackError("big").Contains("too big"), MainWindow.FeedbackError("files"));
        var missing = new[] { "de", "es", "pl", "pt-BR", "ru", "tr" }.Where(l => !File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", l + ".json"))
            .Contains("\"Couldn't collect the diagnostic files. Untick Attach diagnostic files, or use Save bug report and GitHub instead.\": \"")).ToList();
        check("Formulário: essa frase está nas seis línguas", missing.Count == 0, string.Join(",", missing));
    }

    /// <summary>View diagnostic files: uma cópia de cada vez na pasta de dados; as de antes saem, e só as que têm o nome que a app dá.</summary>
    static void Copias(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "copias");
        Directory.CreateDirectory(dir);
        var other = new[] { "Pickroute-diagnostics-20261206-110000.zip", "Pickroute-report-notes.zip", "Pickroute-report-20261206-1100.zip", "registo.log", "feedback.json" };
        foreach (var n in other) File.WriteAllText(Path.Combine(dir, n), "fica");
        Directory.CreateDirectory(Path.Combine(dir, "Pickroute-report-20261206-100000.zip"));   // uma pasta com o nome: não é uma cópia
        var t = new DateTime(2026, 12, 6, 12, 0, 0);
        var first = Feedback.SaveCopy(dir, new byte[] { 1, 2, 3 }, t);
        var second = Feedback.SaveCopy(dir, new byte[] { 4, 5, 6, 7 }, t.AddSeconds(5));
        var third = Feedback.SaveCopy(dir, new byte[] { 8 }, t.AddSeconds(5));   // no mesmo segundo: o mesmo nome, substituído
        var copies = Directory.GetFiles(dir, "Pickroute-report-2*.zip").Select(Path.GetFileName).Where(n => n!.Length == "Pickroute-report-20261206-120000.zip".Length).ToList();
        check("Formulário: View diagnostic files deixa uma só cópia do .zip na pasta de dados (a de antes sai)",
            Path.GetFileName(first) == "Pickroute-report-20261206-120000.zip" && !File.Exists(first) && second == third && copies.Count == 1 && copies[0] == "Pickroute-report-20261206-120005.zip"
            && File.ReadAllBytes(third).SequenceEqual(new byte[] { 8 }), string.Join(", ", copies));
        check("Formulário: os outros ficheiros da pasta ficam (o bug report, nomes parecidos, uma pasta com o nome)",
            other.All(n => File.ReadAllText(Path.Combine(dir, n)) == "fica") && Directory.Exists(Path.Combine(dir, "Pickroute-report-20261206-100000.zip")), "");
        // Uma cópia aberta noutro programa não impede a nova
        using (new FileStream(third, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var fourth = Feedback.SaveCopy(dir, new byte[] { 9, 9 }, t.AddSeconds(9));
            check("Formulário: uma cópia aberta noutro programa fica, e a nova é gravada na mesma", File.Exists(third) && File.ReadAllBytes(fourth).SequenceEqual(new byte[] { 9, 9 }), "");
        }
        check("Formulário: o botão usa essa cópia", Read("src", "Views", "MainWindow.FeedbackForm.cs").Contains("var path = Feedback.SaveCopy(Paths.Data, _fbZip.Bytes, DateTime.Now);"), "");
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
        // os limites do servidor já não se contam nos textos públicos: diz que há limite, não quais
        check("Formulário: docs/TELEMETRY.md diz cada campo, que há limite por dia e os 30 dias",
            new[] { "`v`", "`id`", "`app`", "`kind`", "`win`", "`text`", "`zip`", "limits how many reports it takes a day", "30 days", "1 MB" }.All(sec.Contains)
            && !sec.Contains("16 bits") && !sec.Contains("3 MB of .zip files a day"), "");
        check("Formulário: a página de privacidade diz o que é enviado, quem guarda e por quanto tempo",
            Read("docs", "PRIVACY-AND-SECURITY.md") is var priv && priv.Contains("## Report a problem") && priv.Contains("Kept 30 days, then deleted"), "");
        check("Formulário: os botões do 2.º passo (detalhes, ver os ficheiros, voltar) também não contam com o ID das estatísticas",
            new[] { "FeedbackDetails_Click", "FeedbackOpenZip_Click", "FeedbackBack_Click" }.All(n => Telemetry.NotCounted.Contains(n) && contract.Contains(n) && xaml.Contains($"Click=\"{n}\"")), "");
        var part = priv[priv.IndexOf("## Report a problem", StringComparison.Ordinal)..priv.IndexOf("## The update check", StringComparison.Ordinal)];
        check("Formulário: a página de privacidade chama o botão pelo nome que tem (View diagnostic files), diz 1 MB e que há limite por dia",
            part.Contains("View diagnostic files") && !priv.Contains("Open the .zip") && xaml.Contains("Content=\"View diagnostic files\"") && part.Contains("at most 1 MB")
            && part.Contains("The server limits how many reports it takes a day.") && !part.Contains("16 bits") && part.Contains("nothing you wrote on the Discord page"), "");
        var table = priv[priv.IndexOf("## What leaves your PC", StringComparison.Ordinal)..priv.IndexOf("Pings and A2S queries", StringComparison.Ordinal)];
        var contacts = Read("src", "Core", "Contacts.cs");
        check("Formulário: a tabela do que sai do PC tem o catbox.moe (só depois de Upload) e o site (só com o Discord ligado), como a lista da app",
            table.Contains("| catbox.moe | Only when you pick a picture with Upload image on the Discord page and press Upload")
            && table.Contains("| sepd0x.github.io (Pickroute's site) | Only with Show CS2 on Discord on")
            && contacts.Contains("[\"catbox.moe\"]") && contacts.Contains("[\"sepd0x.github.io\"]") && tel.Contains("| catbox.moe | `catbox.moe` |") && tel.Contains("`sepd0x.github.io`"), "");
    }
}
