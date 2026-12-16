#nullable enable
using System.IO;
using System.Net.Http;
using System.Text.Json;
using SRT;
using SRT.Core;

// 1.2.4: o programador responde a quem manda problemas e ideias pelo formulário (src/Core/FeedbackReplies.cs,
// src/Views/MainWindow.Replies.cs; o servidor em worker/stats/src/replies.js). Cada relatório leva um token aleatório só dele, guardado
// no feedback.json; a app pergunta pelas respostas no máximo uma vez por dia e só com relatórios abertos; o contacto só vai quando se dá
// e só se for um e-mail ou um nome do Discord; o que vem do servidor é de um desconhecido (campos verificados, cortados, sem caracteres
// escondidos); o cartão do Log mostra a resposta, o "Fixed in" e esconde-se até haver novidades.
static class RespostasTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static async Task Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-respostas-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Feedback.File_ = Path.Combine(tmp, "feedback.json");
            Contacto(check);
            await Envio(check);
            await Perguntar(check);
            await Hostil(check);
            await Responder(check);
            Cartao(check);
            Janela(check);
            Feedback.File_ = Path.Combine(tmp, "feedback-grande.json");
            await Grande(check);
            Feedback.File_ = Path.Combine(tmp, "feedback-cortada.json");
            await Cortada(check);
            Feedback.File_ = Path.Combine(tmp, "feedback-partido.json");
            await Partido(check);
        }
        finally
        {
            Feedback.TestHttp = null;
            Feedback.File_ = null;
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    /// <summary>
    /// The answer to the ask can be long (20 talks of up to 20 messages): it comes through the real HttpClient, from a server on this
    /// PC, and not through TestHttp, which goes around the client's size limit. A huge answer still gives nothing, without throwing.
    /// </summary>
    static async Task Grande(Action<string, bool, string> check)
    {
        Feedback.TestHttp = null;
        var now = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        var tok = Feedback.NewToken();
        Store.Save(Feedback.File_, new Feedback.Local { Sent = { new Feedback.Sent { Token = tok, Kind = "problem", At = now.AddDays(-1), Excerpt = "Change IP gets stuck" } } });
        var dev = string.Join(" ", Enumerable.Repeat("This is a long answer.", 90))[..Feedback.MaxDevText];
        byte[] answer = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { r = new Dictionary<string, object> {
            [tok] = new { @fixed = (string?)null, closed = false, answers = 0, m = Enumerable.Range(0, 17).Select(i => new { who = "dev", ts = 1765800000000L + i, text = dev }) } } }));
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        var servidor = Task.Run(async () =>
        {
            while (true)
            try
            {
                using var c = await l.AcceptTcpClientAsync();
                var s = c.GetStream();
                var buf = new byte[65536];
                var lido = "";
                while (!lido.Contains("\r\n\r\n")) { var n = await s.ReadAsync(buf); if (n == 0) break; lido += System.Text.Encoding.ASCII.GetString(buf, 0, n); }
                var head = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {answer.Length}\r\nConnection: close\r\n\r\n";
                await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes(head));
                try { await s.WriteAsync(answer); } catch (IOException) { }   // the app may stop reading a huge one
            }
            catch { return; }   // l.Stop() at the end ends the wait
        });
        var before = Environment.GetEnvironmentVariable("SRT_FEEDBACK_URL");
        Environment.SetEnvironmentVariable("SRT_FEEDBACK_URL", $"http://127.0.0.1:{port}");
        try
        {
            check("Respostas (grande): o teste pergunta ao servidor deste PC", Feedback.RepliesUrl == $"http://127.0.0.1:{port}/v1/feedback/replies", Feedback.RepliesUrl);
            check("Respostas (grande): a resposta passa dos 16 KB do envio", answer.Length > 16 * 1024, answer.Length.ToString());
            var news = await Feedback.AskReplies(now, force: true);
            var got = Feedback.Load().Sent.Single().Messages;
            check("Respostas (grande): 17 mensagens compridas do programador chegam todas", news is { Count: 1 } && got.Count == 17 && got.All(m => m.Text == dev), $"{news?.Count} {got.Count}");
            answer = new byte[8 * 1024 * 1024];
            Array.Fill(answer, (byte)' ');
            List<Feedback.Sent>? huge = null;
            Exception? ex = null;
            try { huge = await Feedback.AskReplies(now.AddDays(1), force: true); } catch (Exception e) { ex = e; }
            check("Respostas (grande): uma resposta de 8 MB não dá nada e não lança", huge == null && ex == null && Feedback.Load().Sent.Single().Messages.Count == 17, ex?.Message ?? "");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SRT_FEEDBACK_URL", before);
            l.Stop();
            try { await servidor; } catch { }
        }
    }

    /// <summary>
    /// The server's answer cut in the middle (the headers, then the line drops): the report, the ask and your answer each say
    /// offline, as with no network at all, and never throw.
    /// </summary>
    static async Task Cortada(Action<string, bool, string> check)
    {
        Feedback.TestHttp = null;
        var now = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        var tok = Feedback.NewToken();
        Store.Save(Feedback.File_, new Feedback.Local { Sent = { new Feedback.Sent { Token = tok, Kind = "problem", At = now.AddDays(-1), Excerpt = "Change IP gets stuck",
            Messages = { new() { Who = "dev", Ts = 1, Text = "Which phone is it?" } } } } });
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        var quiet = false;
        using var end = new CancellationTokenSource();
        var servidor = Task.Run(async () =>
        {
            while (true)
            try
            {
                using var c = await l.AcceptTcpClientAsync();
                var s = c.GetStream();
                var buf = new byte[65536];
                var lido = "";
                while (!lido.Contains("\r\n\r\n")) { var n = await s.ReadAsync(buf); if (n == 0) break; lido += System.Text.Encoding.ASCII.GetString(buf, 0, n); }
                await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 1000\r\nConnection: close\r\n\r\n{\"r\":"));
                await s.FlushAsync();
                if (quiet) { try { await Task.Delay(30_000, end.Token); } catch (OperationCanceledException) { } continue; }   // says nothing more
                c.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);   // the line ends 994 bytes short of what it said
            }
            catch { return; }   // l.Stop() at the end ends the wait
        });
        var before = Environment.GetEnvironmentVariable("SRT_FEEDBACK_URL");
        Environment.SetEnvironmentVariable("SRT_FEEDBACK_URL", $"http://127.0.0.1:{port}");
        try
        {
            async Task<string> Safe(Func<Task<string?>> f) { try { return await f() ?? "null"; } catch (Exception e) { return e.GetType().Name; } }
            var sent = await Safe(() => Feedback.Send("problem", "Change IP gets stuck after the cable drops.", "10.0.26100", null));
            var asked = await Safe(async () => (await Feedback.AskReplies(now, force: true))?.Count.ToString());
            var answered = await Safe(() => Feedback.Answer(tok, "A Galaxy S21.", now));
            check("Respostas (cortada): a resposta cortada a meio é offline no envio, na pergunta e na tua resposta, sem lançar",
                sent == "offline" && asked == "null" && answered == "offline", $"{sent} {asked} {answered}");
            // the server says nothing after the headers: the clock covers the body too, so it ends as offline, not never
            quiet = true;
            Feedback.HttpWait = TimeSpan.FromSeconds(1.5);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var still = await Safe(() => Feedback.Send("problem", "Change IP gets stuck after the cable drops.", "10.0.26100", null));
            check("Respostas (cortada): um servidor que se cala depois dos cabeçalhos acaba em offline, no tempo do relógio",
                still == "offline" && clock.Elapsed < TimeSpan.FromSeconds(10), $"{still} {clock.Elapsed.TotalSeconds:0.0} s");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SRT_FEEDBACK_URL", before);
            Feedback.HttpWait = TimeSpan.FromSeconds(60);
            end.Cancel();
            l.Stop();
            try { await servidor; } catch { }
        }
    }

    /// <summary>
    /// An answer with a broken character (a lone surrogate, only a server gone bad sends it) is the server's error: nothing thrown,
    /// and it counts as the day's ask, so the app doesn't fetch up to 4 MB again at every chance on a phone's data.
    /// </summary>
    static async Task Partido(Action<string, bool, string> check)
    {
        // a day of its own: the tests before asked at 2026-12-15 09:00, and the 10 minutes after a failed ask hold for the whole app
        var now = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);
        var tok = Feedback.NewToken();
        Store.Save(Feedback.File_, new Feedback.Local { Sent = { new Feedback.Sent { Token = tok, Kind = "problem", At = now.AddDays(-1), Excerpt = "Change IP gets stuck" } } });
        var asks = 0;
        Feedback.TestHttp = (_, _) => { asks++; return Task.FromResult((200, "{\"r\":{\"" + tok + "\":{\"m\":[{\"who\":\"dev\",\"ts\":1,\"text\":\"\\ud800\"}]}}}")); };
        Exception? ex = null;
        List<Feedback.Sent>? got = null;
        try { got = await Feedback.AskReplies(now); } catch (Exception e) { ex = e; }
        check("Respostas (partido): um carácter partido na resposta não lança e conta como a pergunta do dia",
            ex == null && got == null && Feedback.Load().Asked == "2026-12-20", ex?.GetType().Name ?? Feedback.Load().Asked ?? "null");
        Exception? again = null;
        try { await Feedback.AskReplies(now.AddMinutes(11)); } catch (Exception e) { again = e; }
        check("Respostas (partido): e não volta a pedir no mesmo dia", again == null && asks == 1, asks.ToString());
        Feedback.TestHttp = null;
    }

    static void Contacto(Action<string, bool, string> check)
    {
        var ok = new[] { "player@example.com", "  player@example.com ", "ghost_player", "@Ghost.Player", "ab" }.Select(Feedback.CleanContact).ToList();
        check("Respostas: um e-mail ou um nome do Discord passam (aparados, o Discord em minúsculas)",
            string.Join(",", ok) == "player@example.com,player@example.com,ghost_player,@ghost.player,ab", string.Join(",", ok));
        var no = new[] { "", "a", "Ghost Player", "javascript:alert(1)", "x@y", "\"a\"@b.com", "a@b.c", "ok\n@x.com", "name\u202e@evil.com", new string('a', 120) + "@x.com", null };
        check("Respostas: tudo o resto fica de fora (espaços, aspas, quebras, caracteres escondidos, comprido)", no.All(n => Feedback.CleanContact(n) == null), "");
        check("Respostas: no formulário, desligado não vai contacto; ligado e mal escrito pára o passo 1",
            MainWindow.FeedbackContactOf(false, "player@example.com") == null && MainWindow.FeedbackContactOf(true, "não sei") == ""
            && MainWindow.FeedbackContactOf(true, " player@example.com") == "player@example.com", "");
        check("Respostas: o passo 2 diz o contacto, ou que a resposta aparece no Log",
            MainWindow.FeedbackContactLine("ghost_player") == "ghost_player" && MainWindow.FeedbackContactLine(null).Contains("Log"), "");
        var js = Read("worker", "stats", "src", "replies.js");
        check("Respostas: os limites são os do servidor (resposta, perguntas, contacto, mensagens)",
            js.Contains($"THREAD_ANSWER = {Feedback.MaxAnswerText};") && js.Contains($"THREAD_ASK = {Feedback.MaxAsk};") && js.Contains($"CONTACT_MAX = {Feedback.ContactMax};")
            && js.Contains($"THREAD_MSGS = {Feedback.MaxMessages};") && js.Contains($"THREAD_ANSWERS = {Feedback.MaxAnswers};") && js.Contains($"THREAD_DEV_TEXT = {Feedback.MaxDevText};")
            && js.Contains($"THREAD_KEEP_DAYS = {Feedback.KeepDays};"), "");
    }

    static async Task Envio(Action<string, bool, string> check)
    {
        var bodies = new List<string>();
        var answer = (204, "");
        Feedback.TestHttp = (_, b) => { bodies.Add(b); return Task.FromResult(answer); };
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        check("Respostas: antes de enviar nada não há nada a perguntar", !Feedback.AskDue(Feedback.Load(), now) && await Feedback.AskReplies(now) == null && bodies.Count == 0, "");
        var r = await Feedback.Send("problem", "Change IP gets stuck after the cable drops", "10.0.26100", null, " player@example.com ", now);
        string? t1 = null, contact = null;
        using (var d = JsonDocument.Parse(bodies[^1]))
        {
            t1 = d.RootElement.GetProperty("t").GetString();
            contact = d.RootElement.TryGetProperty("contact", out var c) ? c.GetString() : null;
        }
        var l = Feedback.Load();
        check("Respostas: o relatório leva um token de 32 hex só dele, e o contacto limpo", r == null && t1 is { Length: 32 } && t1.All(Uri.IsHexDigit) && t1 == t1.ToLowerInvariant()
            && contact == "player@example.com" && t1 != l.Id, t1 ?? "");
        check("Respostas: o token fica no feedback.json com o tipo, o dia e o começo do texto, nunca o contacto",
            l.Sent.Count == 1 && l.Sent[0].Token == t1 && l.Sent[0].Kind == "problem" && l.Sent[0].At == now && l.Sent[0].Excerpt == "Change IP gets stuck after the cable drops"
            && !File.ReadAllText(Feedback.File_).Contains("player@example.com"), "");
        await Feedback.Send("idea", "an idea for later today", "10.0.26100", null, null, now);
        string? t2;
        using (var d = JsonDocument.Parse(bodies[^1])) { t2 = d.RootElement.GetProperty("t").GetString(); check("Respostas: sem contacto, o pedido não leva o campo", !d.RootElement.TryGetProperty("contact", out _), bodies[^1]); }
        check("Respostas: cada relatório tem o seu token", t2 != t1 && Feedback.Load().Sent.Select(s => s.Token).SequenceEqual(new[] { t2, t1 }), "");
        answer = (429, "{\"error\":\"limit\"}");
        var n = bodies.Count;
        await Feedback.Send("problem", "another one that won't go", "10.0.26100", null, null, now);
        check("Respostas: um relatório que o servidor recusou não guarda token", Feedback.Load().Sent.Count == 2, "");
        check("Respostas: um contacto que não é um nem outro nem sai do PC", await Feedback.Send("problem", "Change IP gets stuck again", "10.0.1", null, "not a contact", now) == "contact" && bodies.Count == n + 1, "");
        // um Worker de antes da 1.2.4 recusa o t (400 bad): a app reenvia uma vez sem t nem contacto, e o relatório chega na mesma
        var old = new List<string>();
        Feedback.TestHttp = (_, b) => { old.Add(b); return Task.FromResult(b.Contains("\"t\":") ? (400, "{\"error\":\"bad\"}") : (204, "")); };
        var saved = Feedback.Load().Sent.Count;
        var ro = await Feedback.Send("problem", "Change IP gets stuck with the old server", "10.0.26100", null, "ghost_player", now);
        check("Respostas: com o Worker velho o relatório vai na mesma, sem token nem contacto, e não fica à espera de resposta",
            ro == null && old.Count == 2 && old[0].Contains("\"t\":") && old[0].Contains("ghost_player") && !old[1].Contains("\"t\":") && !old[1].Contains("ghost_player")
            && Feedback.Load().Sent.Count == saved, string.Join(" | ", old.Select(o => o.Length)));
        old.Clear();
        Feedback.TestHttp = (_, b) => { old.Add(b); return Task.FromResult((400, "{\"error\":\"short\"}")); };
        check("Respostas: um 400 de texto curto não reenvia", await Feedback.Send("problem", "short but long enough", "10.0.26100", null, null, now) == "short" && old.Count == 1, "");
        check("Respostas: a linha do Log diz que esse relatório não pode ter resposta",
            Read("src", "Core", "Feedback.cs").Contains("so the report went without its token") && Read("src", "Core", "Feedback.cs").Contains("the developer can't reply to it in the app"), "");
        Feedback.TestHttp = (_, b) => { bodies.Add(b); return Task.FromResult(answer); };
        answer = (204, "");
    }

    static async Task Perguntar(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        var l = Feedback.Load();
        var (t2, t1) = (l.Sent[0].Token, l.Sent[1].Token);
        string? url = null, body = null;
        var reply = (200, "{\"r\":{}}");
        Feedback.TestHttp = (u, b) => { url = u; body = b; return Task.FromResult(reply); };
        check("Respostas: com relatórios abertos e sem pergunta hoje, é hora de perguntar", Feedback.AskDue(l, now), "");
        var news = await Feedback.AskReplies(now);
        List<string> asked;
        using (var d = JsonDocument.Parse(body!)) asked = d.RootElement.GetProperty("t").EnumerateArray().Select(x => x.GetString()!).ToList();
        check("Respostas: pergunta por POST a /v1/feedback/replies, só com os tokens (nem ID, nem versão)",
            url!.EndsWith("/v1/feedback/replies") && asked.SequenceEqual(new[] { t2, t1 }) && !body!.Contains(l.Id!) && news is { Count: 0 }, body ?? "");
        url = null;
        check("Respostas: no mesmo dia (UTC) não pergunta outra vez", await Feedback.AskReplies(now.AddHours(10)) == null && url == null && !Feedback.AskDue(Feedback.Load(), now.AddHours(10)), "");
        // o programador respondeu ao primeiro e marcou o segundo como resolvido
        reply = (200, JsonSerializer.Serialize(new { r = new Dictionary<string, object> {
            [t1] = new { @fixed = (string?)null, closed = false, answers = 0, m = new[] { new { who = "dev", ts = 1765800000000L, text = "Thanks! Which phone is it?" } } },
            [t2] = new { @fixed = "1.2.5", closed = false, answers = 0, m = Array.Empty<object>() } } }));
        news = await Feedback.AskReplies(now.AddDays(1));
        var after = Feedback.Load();
        check("Respostas: no dia seguinte traz a resposta e o Fixed in, e diz o que é novo uma vez",
            news!.Count == 2 && after.Sent.First(s => s.Token == t1).Messages.Single().Text == "Thanks! Which phone is it?" && after.Sent.First(s => s.Token == t2).Fixed == "1.2.5"
            && after.Sent.First(s => s.Token == t1).CanAnswer, news.Count.ToString());
        var again = await Feedback.AskReplies(now.AddDays(2));
        check("Respostas: a mesma resposta no outro dia já não é novidade", again is { Count: 0 }, again?.Count.ToString() ?? "null");
        // fechado: não pergunta mais por ele; com mais de 90 dias também não
        reply = (200, JsonSerializer.Serialize(new { r = new Dictionary<string, object> { [t2] = new { @fixed = "1.2.5", closed = true, answers = 0, m = Array.Empty<object>() } } }));
        await Feedback.AskReplies(now.AddDays(3));
        body = null;
        await Feedback.AskReplies(now.AddDays(4));
        using (var d = JsonDocument.Parse(body!)) asked = d.RootElement.GetProperty("t").EnumerateArray().Select(x => x.GetString()!).ToList();
        check("Respostas: um fio fechado deixa de ser perguntado", asked.SequenceEqual(new[] { t1 }), string.Join(",", asked));
        body = null;
        check("Respostas: passados 90 dias do envio já não pergunta", await Feedback.AskReplies(now.AddDays(Feedback.KeepDays + 1)) == null && body == null, "");
        // sem rede (a app arrancou com o Windows antes da rede): não conta como a pergunta do dia, tenta outra vez na próxima ocasião,
        // mas nunca antes de 10 minutos (abrir o Log várias vezes não faz pedidos em ciclo)
        var tries = 0;
        Feedback.TestHttp = (_, _) => { tries++; throw new HttpRequestException("down"); };
        var d5 = now.AddDays(5);
        var r1 = await Feedback.AskReplies(d5);
        var r2 = await Feedback.AskReplies(d5.AddMinutes(1));
        check("Respostas: sem rede não rebenta, continua por perguntar nesse dia, e não repete antes de 10 minutos",
            r1 == null && r2 == null && tries == 1 && Feedback.AskDue(Feedback.Load(), d5), tries.ToString());
        await Feedback.AskReplies(d5.AddMinutes(11));
        check("Respostas: passados 10 minutos tenta outra vez", tries == 2, tries.ToString());
        // um Worker de antes da 1.2.4 não tem a rota: 404, nada muda, nada aparece, e não pergunta mais nesse dia
        tries = 0;
        Feedback.TestHttp = (_, _) => { tries++; return Task.FromResult((404, "Pickroute stats. See the README.")); };
        Feedback.ForgetLastTry();
        var old = await Feedback.AskReplies(d5.AddHours(1));
        var again404 = await Feedback.AskReplies(d5.AddHours(3));
        var l404 = Feedback.Load();
        check("Respostas: com o Worker velho (404) não há cartão nem aviso, e só um pedido nesse dia",
            old == null && again404 == null && tries == 1 && !Feedback.AskDue(l404, d5.AddHours(3)) && l404.Sent.First(s => s.Token == t1).Messages.Count == 1
            && l404.Sent.Count == 2, tries.ToString());
        Feedback.TestHttp = (_, _) => Task.FromResult((500, "x"));
        Feedback.ForgetLastTry();
        check("Respostas: um erro do servidor não apaga o que já havia", await Feedback.AskReplies(now.AddDays(6)) == null
            && Feedback.Load().Sent.First(s => s.Token == t1).Messages.Count == 1, "");
        // não lida: a resposta e o Fixed in ficam por ler até o Log os mostrar; uma mensagem nova volta a pô-los por ler
        var unread = Feedback.Unread(Feedback.Load()).Select(s => s.Token).ToList();
        check("Respostas: as duas novidades ficam por ler (ponto no Log e no cartão)", unread.Count == 2 && unread.Contains(t1) && unread.Contains(t2), unread.Count.ToString());
        Feedback.MarkRead(new[] { t1, t2 });
        check("Respostas: abrir o Log com os cartões lê-as, e fica assim depois de reabrir a app (feedback.json)",
            Feedback.Unread(Feedback.Load()).Count == 0 && Feedback.Unread(Store.Peek<Feedback.Local>(Feedback.File_)).Count == 0, "");
        Feedback.ForgetLastTry();
    }

    static async Task Hostil(Action<string, bool, string> check)
    {
        const string mine = "0123456789abcdef0123456789abcdef", other = "fedcba9876543210fedcba9876543210";
        var evil = new Dictionary<string, object>
        {
            [mine] = new { @fixed = "1.2.5; rm", closed = "yes", answers = 99, m = Enumerable.Range(0, 40).Select(i => (object)new { who = i == 0 ? "admin" : i == 1 ? "dev" : "you", ts = i == 2 ? -5L : 1765800000000L,
                text = i == 1 ? "Hi\u202e there\u0007\r\nline\u200b two" + new string('x', 5000) : "ok" }).ToArray() },
            [other] = new { @fixed = "9.9.9", closed = true, answers = 0, m = Array.Empty<object>() },
        };
        var got = Feedback.ReadReplies(JsonSerializer.Serialize(new { r = evil }), new[] { mine })!;
        var t = got.GetValueOrDefault(mine);
        check("Respostas: do servidor só vêm os tokens perguntados", got.Count == 1 && !got.ContainsKey(other), string.Join(",", got.Keys));
        check("Respostas: versão que não é versão, closed que não é true e respostas a mais ficam de fora ou no limite",
            t != null && t.Fixed == null && !t.Closed && t.Answers == Feedback.MaxAnswers, "");
        check("Respostas: no máximo 20 mensagens, só dev ou you, sem caracteres escondidos nem de controlo, cortadas ao tamanho",
            t!.Messages.Count == Feedback.MaxMessages - 1 && t.Messages.All(m => m.Who is "dev" or "you") && t.Messages[0].Text.StartsWith("Hi  there \nline  two")
            && t.Messages[0].Text.Length <= Feedback.MaxDevText && !t.Messages[0].Text.Any(c => c is '\u202e' or '\u0007' or '\u200b' or '\r') && t.Messages[1].Ts == 0,
            t.Messages.Count + " " + t.Messages[0].Text[..20]);
        check("Respostas: o que não é JSON, ou é outra coisa, não é resposta", Feedback.ReadReplies("<html>", new[] { mine }) == null && Feedback.ReadReplies("[1]", new[] { mine }) == null
            && Feedback.ReadReplies("{\"r\":[]}", new[] { mine }) == null && Feedback.ReadReplies(new string('[', 100) + new string(']', 100), new[] { mine }) == null, "");
        await Task.CompletedTask;
    }

    static async Task Responder(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc);
        var t1 = Feedback.Load().Sent.First(s => s.Messages.Count == 1).Token;
        string? url = null, body = null;
        var answer = (204, "");
        Feedback.TestHttp = (u, b) => { url = u; body = b; return Task.FromResult(answer); };
        check("Respostas: uma resposta curta demais nem sai", await Feedback.Answer(t1, " ! ", now) == "short" && url == null, "");
        var r = await Feedback.Answer(t1, "Pixel 8\u0007 on o2", now);
        string? sent;
        using (var d = JsonDocument.Parse(body!)) sent = d.RootElement.GetProperty("text").GetString();
        var s = Feedback.Load().Sent.First(x => x.Token == t1);
        check("Respostas: a resposta vai a /v1/feedback/answer com o token e o texto limpo, e fica no fio como sua",
            r == null && url!.EndsWith("/v1/feedback/answer") && sent == "Pixel 8  on o2" && s.Messages[^1].Who == "you" && s.Answers == 1 && !s.CanAnswer, sent ?? "");
        check("Respostas: a resposta tapa o IP de casa e os nomes, como o relatório",
            Feedback.CleanAnswer("my IP is 198.51.100.7 on GhostPlayer", new[] { "198.51.100.7" }, new[] { "GhostPlayer" }).Text == "my IP is home-ip on (hidden)", "");
        var errs = new List<string?>();
        var states = new List<string>();
        foreach (var a in new[] { (409, "{\"error\":\"wait\"}"), (429, "{\"error\":\"limit\"}"), (404, "{\"error\":\"none\"}"), (429, "{\"error\":\"full\"}"), (429, "later"), (500, "x") })
        {
            answer = a;
            errs.Add(await Feedback.Answer(t1, "one more thing", now));
            var x = Feedback.Load().Sent.First(y => y.Token == t1);
            states.Add(x.Answers + (x.Closed ? "c" : ""));
        }
        check("Respostas: as recusas do servidor viram palavras (wait, limit, none, full, busy, server)", string.Join(",", errs) == "wait,limit,none,full,busy,server", string.Join(",", errs));
        // the server knows better: "limit" (answers sent from another PC) spends the 3 here, "none" (the talk is gone) ends it, and
        // the card stops offering Reply, says why and can be closed with its X; the other refusals change nothing
        var ended = Feedback.Load().Sent.First(y => y.Token == t1);
        var card = MainWindow.CardOf(ended, "1.2.4");
        check("Respostas: depois de limit e de none o Reply sai e o cartão diz porquê",
            string.Join(",", states) == "1,3,3c,3c,3c,3c" && !ended.CanAnswer && !card.Answerable && card.ReplyVis == System.Windows.Visibility.Collapsed
            && card.Quiet == "The developer closed this conversation.", string.Join(",", states) + " " + card.Quiet);
        var texts = new[] { "short", "wait", "limit", "none", "full", "busy", "offline", "server" }.Select(MainWindow.ReplyError).ToList();
        check("Respostas: cada recusa tem a sua frase", texts.Distinct().Count() == texts.Count, string.Join(" | ", texts));
        check("Respostas: um token que não é token nem vai", await Feedback.Answer("../x", "hello there", now) == "server", "");
    }

    static void Cartao(Action<string, bool, string> check)
    {
        var l = Feedback.Load();
        var cards = Feedback.Cards(l);
        check("Respostas: o Log mostra os relatórios com resposta ou Fixed in", cards.Count == 2, cards.Count.ToString());
        var withFix = cards.First(c => c.Fixed != null);
        Feedback.HideCard(withFix.Token);
        check("Respostas: o X esconde o cartão (e conta como lido)", Feedback.Cards(Feedback.Load()).Count == 1 && !Feedback.Load().Sent.First(s => s.Token == withFix.Token).Unread, "");
        var l2 = Feedback.Load();
        l2.Sent.First(s => s.Token == withFix.Token).Messages.Add(new Feedback.Msg { Who = "dev", Ts = 2, Text = "And one more thing" });
        Store.Save(Feedback.File_, l2);
        check("Respostas: e volta quando o programador escreve outra vez", Feedback.Cards(Feedback.Load()).Count == 2, "");

        var s = new Feedback.Sent { Token = new string('a', 32), Kind = "problem", At = new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc), Excerpt = "It breaks", Fixed = "1.2.5",
            Messages = { new() { Who = "dev", Ts = 1, Text = "<b>Fixed</b> https://evil.example" } } };
        var c = MainWindow.CardOf(s, "1.2.4");
        check("Respostas: o cartão diz Fixed in, e numa versão mais velha pede o update", c.Fixed == "Fixed in 1.2.5" && c.Quiet == "Update to 1.2.5 to get the fix." && c.Answerable, c.Quiet ?? "");
        check("Respostas: o texto do programador aparece tal como veio, em texto simples", c.Lines.Single().Text == "<b>Fixed</b> https://evil.example" && c.Lines[0].Who == "", "");
        check("Respostas: na versão com a correção diz quantas respostas faltam", MainWindow.CardOf(s, "1.2.5").Quiet == "You can send 3 more replies", MainWindow.CardOf(s, "1.2.5").Quiet ?? "");
        check("Respostas: o estado diz que espera por ti", MainWindow.CardOf(s, "1.2.5").State == "Waiting for your reply", "");
        s.Answers = 2;
        check("Respostas: com uma só resposta, no singular", MainWindow.CardOf(s, "1.2.5").Quiet == "You can send 1 more reply", "");
        s.Answers = 3;
        var spent = MainWindow.CardOf(s, "1.2.5");
        check("Respostas: gastas as 3, o Reply sai e uma linha diz porquê", !spent.Answerable && spent.ReplyVis == System.Windows.Visibility.Collapsed
            && spent.Quiet == "You've used your 3 replies on this report.", spent.Quiet ?? "");
        s.Answers = 1;
        s.Messages.Add(new() { Who = "you", Ts = 3, Text = "It still happens on Wi-Fi" });
        check("Respostas: depois da tua resposta, o estado diz que espera pelo programador", MainWindow.CardOf(s, "1.2.5").State == "Waiting for the developer"
            && !MainWindow.CardOf(s, "1.2.5").Answerable, "");
        var longLine = new MainWindow.ReplyLine("", string.Join(" ", Enumerable.Repeat("word", 300)), true);
        var shortLine = new MainWindow.ReplyLine("", "Thanks!", true);
        var cut = longLine.MaxHeight;
        longLine.More = true;
        check("Respostas: uma mensagem longa mostra 5 linhas e Show more; Show more mostra-a inteira",
            cut == MainWindow.ReplyLine.ShortHeight && double.IsPositiveInfinity(longLine.MaxHeight) && longLine.MoreText == "Show less"
            && shortLine.MoreVis == System.Windows.Visibility.Collapsed && double.IsPositiveInfinity(shortLine.MaxHeight), "");
        check("Respostas: uma de 1000 caracteres também é cortada", new MainWindow.ReplyLine("", new string('a', 1000), true).Long, "");
        s.Messages.RemoveAt(s.Messages.Count - 1);
        s.Answers = 0;
        check("Respostas: o X diz que só esconde neste PC e que o fio continua", MainWindow.CardOf(s, "1.2.5").HideTip.Contains("on this PC") && MainWindow.CardOf(s, "1.2.5").HideTip.Contains("stays open"), "");
        check("Respostas: o cartão de uma resposta por ler tem o ponto", MainWindow.CardOf(s, "1.2.5").UnreadVis == System.Windows.Visibility.Visible
            && MainWindow.CardOf(new Feedback.Sent { Token = s.Token, Fixed = "1.2.5", Read = "0|1.2.5", Messages = { } }, "1.2.5").UnreadVis == System.Windows.Visibility.Collapsed, "");
        s.Messages.Clear();
        check("Respostas: só com Fixed in, sem mensagem, agradece", MainWindow.CardOf(s, "1.2.5").Lines.Single().Text.Contains("fixed in 1.2.5") && !MainWindow.CardOf(s, "1.2.5").Answerable, "");
        s.Closed = true;
        check("Respostas: fechado diz que acabou e não deixa responder", MainWindow.CardOf(s, "1.2.5").Quiet == "The developer closed this conversation." && !MainWindow.CardOf(s, "1.2.5").Answerable, "");
        // fechado nunca é "Waiting for…", com a última mensagem do programador ou tua, e com respostas por usar
        foreach (var who in new[] { "dev", "you" })
        {
            var closed = new Feedback.Sent { Token = new string('c', 32), Kind = "problem", At = DateTime.UtcNow, Closed = true, Messages = { new() { Who = "dev", Ts = 1, Text = "Hi" } } };
            if (who == "you") closed.Messages.Add(new() { Who = "you", Ts = 2, Text = "Thanks" });
            var cc = MainWindow.CardOf(closed, "1.2.4");
            check($"Respostas: fechado com a última de {who} diz só Closed, sem Reply", cc.State == "Closed" && !cc.Answerable && cc.ReplyVis == System.Windows.Visibility.Collapsed
                && !cc.Quiet.Contains("more repl"), cc.State + " | " + cc.Quiet);
        }
        // o sino abre a resposta que avisou: a não lida vem primeiro no Log, à frente de uma mais recente já lida
        var order = new Feedback.Local { Sent = new() {
            new() { Token = new string('d', 32), At = DateTime.UtcNow, Messages = { new() { Who = "dev", Ts = 900, Text = "newer, read" } }, Read = "1|" },
            new() { Token = new string('e', 32), At = DateTime.UtcNow.AddDays(-3), Messages = { new() { Who = "dev", Ts = 100, Text = "older, not read" } } } } };
        check("Respostas: a resposta por ler aparece primeiro (é a que o sino abre)", Feedback.Cards(order)[0].Token == new string('e', 32), "");
        check("Respostas: o Log mostra a por ler no topo da caixa", Read("src", "Views", "MainWindow.Replies.cs").Contains("if (cards.Count > 0 && cards[0].Unread) ReplyCardsBox.ScrollToTop();"), "");
        var card = MainWindow.CardOf(new Feedback.Sent { Token = new string('b', 32), Kind = "idea", At = DateTime.UtcNow, Excerpt = "x", Messages = { new() { Who = "dev", Ts = 1, Text = "Good idea" } } }, "1.2.4");
        card.Draft = "a";
        var tooShort = card.CanSend;
        card.Draft = "Thanks a lot";
        check("Respostas: Send reply só com texto que chega, e conta até 1000", !tooShort && card.CanSend && card.Count == "12/1000", card.Count);
        card.Busy = true;
        check("Respostas: enquanto envia, não envia outra vez", !card.CanSend, "");
    }

    static void Janela(Action<string, bool, string> check)
    {
        var x = Read("src", "MainWindow.xaml");
        var form = x[x.IndexOf("x:Name=\"FeedbackPane\"", StringComparison.Ordinal)..];
        check("Respostas: no formulário o contacto começa desligado, com a caixa escondida",
            form.Contains("<CheckBox x:Name=\"FbContact\" Style=\"{StaticResource Switch}\" Margin=\"0,16,0,0\" IsChecked=\"False\"")
            && System.Text.RegularExpressions.Regex.IsMatch(form, "<TextBox x:Name=\"FeedbackContactBox\"[^>]*MaxLength=\"100\" Visibility=\"Collapsed\""), "");
        check("Respostas: o passo 2 mostra o contacto", form.Contains("x:Name=\"FeedbackSumContact\""), "");
        var log = x[x.IndexOf("x:Name=\"PageLog\"", StringComparison.Ordinal)..x.IndexOf("Page: Settings", StringComparison.Ordinal)];
        var cards = log[log.IndexOf("x:Name=\"ReplyCards\"", StringComparison.Ordinal)..];
        cards = cards[..cards.IndexOf("</ItemsControl.ItemTemplate>\n                        </ItemsControl>", StringComparison.Ordinal)];
        check("Respostas: o cartão do Log fica escondido sem resposta, por cima da lista, com altura máxima e o seu scroll",
            System.Text.RegularExpressions.Regex.IsMatch(log, "<StackPanel Grid.Row=\"1\">\\s*<Grid x:Name=\"LogTools\"[^>]*/>\\s*<ScrollViewer x:Name=\"ReplyCardsBox\"[^>]*MaxHeight=\"420\" VerticalScrollBarVisibility=\"Auto\"[^>]*Visibility=\"Collapsed\"")
            && log.IndexOf("x:Name=\"ReplyCardsBox\"", StringComparison.Ordinal) < log.IndexOf("x:Name=\"LogList\"", StringComparison.Ordinal), "");
        // no modelo, todo o texto vem do código (traduzido lá): nenhum Text, Content, ToolTip ou Tag escrito à mão com palavras
        var fixedWords = System.Text.RegularExpressions.Regex.Matches(System.Text.RegularExpressions.Regex.Replace(cards, "&#x[0-9A-Fa-f]+;", ""), "\\b(Text|Content|ToolTip|Tag)=\"([^\"{]*\\p{L}{2}[^\"]*)\"").Select(m => m.Value).ToList();
        check("Respostas: no cartão nenhum texto escrito no XAML (o modelo não é traduzido pela janela)", fixedWords.Count == 0, string.Join(" ", fixedWords));
        var win = Read("src", "Views", "MainWindow.Window.cs");
        var upd = Read("src", "Views", "MainWindow.Update.cs");
        check("Respostas: pergunta ao abrir o Log e com a verificação de updates (que já diz se é hora)",
            win.Contains("ShowReplies();\n            _ = AskRepliesNow();") && upd.Contains("_ = AskRepliesNow();"), "");
        var rep = Read("src", "Views", "MainWindow.Replies.cs");
        check("Respostas: no demo e na gravação nada sai", rep.Contains("if (FeedbackOffline || _askingReplies) return;") && rep.Contains("if (FeedbackOffline) { c.Open = false; Toast(Loc.T(\"Demo: nothing was sent.\"), true); return; }"), "");
        check("Respostas: ao arrancar, o ponto do Log e a pergunta do dia", Read("src", "MainWindow.xaml.cs").Contains("ShowReplyState();\n            _ = AskRepliesNow();"), "");
        // o sino: a área Replies abre o Log, abrir o Log lê-a, e as áreas antigas não mudam de número
        check("Respostas: o aviso no sino leva ao Log e abrir o Log lê-o", NoticeCenter.PageOf(NoticeArea.Replies) == "Log" && NoticeCenter.AreasOfPage("Log").SequenceEqual(new[] { NoticeArea.Replies })
            && NoticeCenter.AreaOf("Log") == NoticeArea.App && NoticeCenter.AreaOf("Replies") == NoticeArea.App && (int)NoticeArea.Discord == 16 && (int)NoticeArea.Replies == 17, "");
        var c = new NoticeCenter(null);
        c.Add(NoticeArea.Replies, NoticeLevel.Info, "The developer replied to your report.", DateTime.Now);
        var before = c.Unread;
        foreach (var a in NoticeCenter.AreasOfPage("Log")) c.MarkAllRead(a);
        check("Respostas: o aviso por ler sai do número do sino quando o Log abre", before == 1 && c.Unread == 0, before + " " + c.Unread);
        var rep2 = Read("src", "Views", "MainWindow.Replies.cs");
        check("Respostas: o toast da resposta vai para o sino na área Replies, por ler", rep2.Contains("_noticeArea = NoticeArea.Replies;")
            && NoticeCenter.SeenAsItCame(NoticeLevel.Info, true, reminder: true) == false, "");
        // o ponto na barra lateral: nos dois desenhos (ícones e lista), e guardado quando a barra se refaz
        var theme = Read("src", "Theme.xaml");
        check("Respostas: o Log da barra lateral tem um ponto (Look.Dot) nos dois desenhos",
            System.Text.RegularExpressions.Regex.Matches(theme, "<Trigger Property=\"local:Look.Dot\" Value=\"True\">\\s*<Setter TargetName=\"dot\" Property=\"Visibility\" Value=\"Visible\"/>").Count == 2
            && Read("src", "Views", "MainWindow.Nav.cs").Contains("if (p.Id == \"Log\" && _replyDot) SRT.Look.SetDot(b, true);"), "");
        var doc = Read("docs", "TELEMETRY.md");
        check("Respostas: o docs/TELEMETRY.md fala dos campos t e contact e das respostas", doc.Contains("| `t` |") && doc.Contains("| `contact` |") && doc.Contains("Replies from the developer"), "");
    }
}
