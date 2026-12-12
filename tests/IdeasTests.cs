#nullable enable
using System.IO;
using System.Net.Http;
using System.Text.Json;
using SRT;
using SRT.Core;

// Ideias de funções (Log > Feature ideas, src/Core/Ideas.cs, o servidor em worker/stats/src/ideas.js): a limpeza do texto igual à do
// servidor (os mesmos casos), o que vai em cada pedido, o ID das ideias à parte do das estatísticas e só feito ao enviar ou votar,
// a lista sem ID, os erros do servidor ditos por palavras, Delete my votes, a ordem do painel e o painel no XAML.
static class IdeasTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-ideias-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        var file0 = Ideas.File_;
        try
        {
            Ideas.File_ = Path.Combine(tmp, "ideas.json");
            Texto(check);
            Pedidos(check).GetAwaiter().GetResult();
            Painel(check);
        }
        finally
        {
            Ideas.TestHttp = null;
            Ideas.File_ = null;
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    /// <summary>A limpeza dá o mesmo que a do servidor em cada caso do ficheiro partilhado.</summary>
    static void Texto(Action<string, bool, string> check)
    {
        var cases = JsonDocument.Parse(Read("worker", "stats", "test", "ideas-cases.json")).RootElement.GetProperty("cases").EnumerateArray().ToList();
        check("Ideias: há casos partilhados com o servidor", cases.Count >= 15, cases.Count.ToString());
        // A lista traz texto de outras pessoas: sem a marca que inverte o texto, sem quebras, nunca meio emoji no corte
        var lista = Ideas.ParseList(JsonSerializer.Serialize(new { ideas = new object[] {
            new { n = 1, t = "dark" + (char)0x202E + "edom" + (char)0x2028 + "x", s = "new", k = 2 },
            new { n = 2, t = new string('y', Ideas.Max - 1) + char.ConvertFromUtf32(0x1F600), s = "new", k = 0 },
            new { n = 3, t = "" + (char)0x200B + (char)0x202E, s = "new", k = 0 } } }));
        check("Ideias: a lista vem sem marcas bidi nem quebras, e o corte não parte um emoji",
            lista.Count == 2 && lista[0].T == "darkedom x" && lista[1].T == new string('y', Ideas.Max - 1), string.Join(" | ", lista.Select(i => i.T)));
        var bad = new List<string>();
        foreach (var c in cases)
        {
            var r = Ideas.Clean(c.GetProperty("in").GetString());
            var why = c.GetProperty("why").ValueKind == JsonValueKind.Null ? null : c.GetProperty("why").GetString();
            if (r.Why != why || (why != "long" && r.Text != c.GetProperty("out").GetString())) bad.Add($"{c.GetProperty("in").GetString()} -> {r.Text} ({r.Why})");
        }
        check("Ideias: a limpeza do texto é igual à do servidor (links, e-mails, IPs e números longos trocados)", bad.Count == 0, string.Join(" | ", bad.Take(4)));
        check("Ideias: o que passa do dobro do limite é recusado como longo", Ideas.Clean(new string('x', Ideas.Max * 2 + 1)).Why == "long", "");
        check("Ideias: o texto fica no máximo com 300 caracteres", Ideas.Clean(string.Concat(Enumerable.Repeat("ab ", 200))).Text.Length <= Ideas.Max, "");
        check("Ideias: diz que algo vai ser tirado", Ideas.Clean("see example.com for more ideas").Removed && !Ideas.Clean("a plain idea with no links").Removed, "");
        check("Ideias: o limite é o mesmo do servidor", Read("worker", "stats", "src", "ideas.js").Contains($"IDEA_MIN = {Ideas.Min};") && Read("worker", "stats", "src", "ideas.js").Contains($"IDEA_MAX = {Ideas.Max};"), "");
    }

    static async Task Pedidos(Action<string, bool, string> check)
    {
        var sent = new List<(string Method, string Url, string Body)>();
        var answers = new Queue<(int, string)>();
        Ideas.TestHttp = (m, u, b) => { sent.Add((m, u, b)); return Task.FromResult(answers.Count > 0 ? answers.Dequeue() : (500, "")); };

        // A lista: GET sem corpo, sem ID e sem parâmetros; não faz nenhum ID
        answers.Enqueue((200, """{"v":1,"ideas":[{"n":2,"t":"Dark mode","s":"planned","k":5},{"n":3,"t":"","s":"new","k":1},{"n":4,"t":"Odd state","s":"maybe","k":1},{"n":"5","t":"x","s":"new","k":1},{"n":6,"t":"Tray ping","s":"new","k":-3}]}"""));
        var (list, error) = await Ideas.List();
        check("Ideias: a lista é um GET sem corpo, sem ID e sem parâmetros", sent.Count == 1 && sent[0].Method == "GET" && sent[0].Body == null && !sent[0].Url.Contains('?') && sent[0].Url.EndsWith("/v1/ideas"), sent.FirstOrDefault().Url ?? "");
        check("Ideias: da lista só ficam ideias com número, texto e estado conhecido", error == null && list!.Select(i => i.N).SequenceEqual(new[] { 2, 6 }) && list![1].K == 0, string.Join(",", list?.Select(i => i.N) ?? []));
        check("Ideias: abrir a lista não faz o ID das ideias", !File.Exists(Ideas.File_), "");
        answers.Enqueue((429, "later"));
        check("Ideias: a lista com o servidor ocupado diz busy", (await Ideas.List()).Error == "busy", "");
        Ideas.TestHttp = (_, _, _) => throw new HttpRequestException("no network");
        check("Ideias: sem rede a lista diz offline", (await Ideas.List()).Error == "offline", "");
        Ideas.TestHttp = (m, u, b) => { sent.Add((m, u, b)); return Task.FromResult(answers.Count > 0 ? answers.Dequeue() : (500, "")); };

        // Enviar: só v, id, app e o texto limpo; o ID é das ideias, não o das estatísticas, e fica guardado
        sent.Clear();
        check("Ideias: um texto curto nem sai do PC", (await Ideas.Send("ok")).Error == "short" && sent.Count == 0, "");
        answers.Enqueue((201, """{"n":7,"dup":false,"k":1,"s":"new"}"""));
        var s1 = await Ideas.Send("Show the ping in the tray, see example.com");
        var body = JsonDocument.Parse(sent[0].Body).RootElement;
        var keys = body.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToList();
        check("Ideias: enviar leva só v, id, app e o texto limpo", sent[0].Method == "POST" && keys.SequenceEqual(new[] { "app", "id", "t", "v" }) && body.GetProperty("t").GetString() == "Show the ping in the tray, see [link]",
            string.Join(",", keys) + " " + sent[0].Body);
        var local = Ideas.Load();
        var telemetryId = TelemetryId();
        check("Ideias: o ID das ideias é feito ao enviar, aleatório, e não é o das estatísticas", local.Id is { Length: 32 } && body.GetProperty("id").GetString() == local.Id && local.Id != telemetryId, local.Id ?? "");
        check("Ideias: a ideia enviada fica como votada e como sua", s1.Error == null && s1.N == 7 && local.Voted.Contains(7) && local.Mine.Contains(7), "");

        // A mesma ideia já existia: fica um voto, não é "sua"
        answers.Enqueue((200, """{"n":2,"dup":true,"k":6,"s":"planned"}"""));
        var s2 = await Ideas.Send("dark mode please, for the app");
        local = Ideas.Load();
        check("Ideias: uma ideia repetida conta como voto e não como sua", s2.Dup && s2.N == 2 && local.Voted.Contains(2) && !local.Mine.Contains(2), "");

        // O servidor segura as ideias novas até o programador as mostrar (HOLD_NEW): o painel diz que fica à espera, sem dizer que já está na lista
        answers.Enqueue((201, """{"n":8,"dup":false,"k":1,"s":"new","held":true}"""));
        var s3 = await Ideas.Send("Show the carrier name on Connection");
        answers.Enqueue((200, """{"n":8,"dup":true,"k":2,"s":"new","held":true}"""));
        var s4 = await Ideas.Send("show the carrier name on connection!");
        var texts = new[] { MainWindow.SentText(s3), MainWindow.SentText(s4), MainWindow.SentText(s1), MainWindow.SentText(s2) };
        check("Ideias: uma ideia à espera de revisão diz que aparece depois de vista, nova ou repetida", s3.Held && !s3.Dup && s4.Held && s4.Dup && !s1.Held && !s2.Held
            && texts[0].Contains("once it's checked") && texts[1].Contains("once it's checked") && texts[1].Contains("vote") && !texts[2].Contains("checked") && texts.Distinct().Count() == 4
            && Read("worker", "stats", "src", "ideas.js").Contains("export const HOLD_NEW = true;"), string.Join(" | ", texts));
        var langs = LocTests.Translated.Select(code => JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Lang", code + ".json"))).ToList();
        check("Ideias: as duas frases da espera estão traduzidas", langs.All(l => l.ContainsKey("Thanks. Your idea will be on the list once it's checked.")
            && l.ContainsKey("Someone sent this idea already: your vote went to it. It will be on the list once it's checked.")), "");

        // Os erros do servidor, por palavras
        foreach (var (status, answer, want) in new[] { (429, """{"error":"limit"}""", "limit"), (429, """{"error":"full"}""", "full"), (409, """{"error":"closed"}""", "closed"), (429, "later", "busy"), (500, "", "server"), (400, """{"error":"<b>x</b>"}""", "server") })
        {
            answers.Enqueue((status, answer));
            var r = await Ideas.Send("Another good idea for the app");
            check($"Ideias: o servidor responde {status} {answer} e o painel diz {want}", r.Error == want, r.Error ?? "");
        }
        check("Ideias: cada erro tem a sua frase", new[] { "short", "long", "limit", "full", "closed", "gone", "busy", "offline", "server" }.Select(MainWindow.IdeasError).Distinct().Count() == 9, "");

        // Votar: n e on; uma ideia junta a outra fica com o voto na outra
        sent.Clear();
        answers.Enqueue((200, """{"n":2,"k":7,"on":true}"""));
        var v1 = await Ideas.Vote(9, true);
        body = JsonDocument.Parse(sent[0].Body).RootElement;
        local = Ideas.Load();
        check("Ideias: votar leva só v, id, app, n e on, para /v1/ideas/vote", sent[0].Url.EndsWith("/v1/ideas/vote")
            && body.EnumerateObject().Select(p => p.Name).OrderBy(x => x).SequenceEqual(new[] { "app", "id", "n", "on", "v" }) && body.GetProperty("id").GetString() == local.Id, sent[0].Body);
        check("Ideias: o voto numa ideia junta a outra fica na outra", v1.Error == null && v1.N == 2 && v1.K == 7 && local.Voted.Contains(2) && !local.Voted.Contains(9), "");
        answers.Enqueue((200, """{"n":2,"k":6,"on":false}"""));
        await Ideas.Vote(2, false);
        check("Ideias: tirar o voto tira-o daqui também", !Ideas.Load().Voted.Contains(2), "");
        answers.Enqueue((409, """{"error":"closed"}"""));
        check("Ideias: votar numa ideia feita ou que não vai diz closed", (await Ideas.Vote(5, true)).Error == "closed", "");
        answers.Enqueue((404, """{"error":"gone"}"""));
        check("Ideias: votar numa ideia escondida diz gone", (await Ideas.Vote(5, true)).Error == "gone", "");

        // Delete my votes: pede ao servidor e esquece o ID e os votos; sem servidor não esquece nada
        sent.Clear();
        answers.Enqueue((500, ""));
        check("Ideias: Delete my votes sem resposta do servidor não apaga nada aqui", !await Ideas.Forget() && Ideas.Load().Id == local.Id, "");
        answers.Enqueue((204, ""));
        var forgot = await Ideas.Forget();
        check("Ideias: Delete my votes manda o ID para /v1/ideas/forget e esquece-o aqui", forgot && sent.Last().Url.EndsWith("/v1/ideas/forget") && sent.Last().Body.Contains(local.Id!)
            && Ideas.Load().Id == null && Ideas.Load().Voted.Count == 0 && Ideas.Load().Mine.Count == 0, "");
        sent.Clear();
        check("Ideias: Delete my votes sem ID nunca feito não manda nada", await Ideas.Forget() && sent.Count == 0, "");

        // Com mais votos do que um lote, o servidor responde { "more": true }: a app pede outra vez e só esquece o ID quando acabou
        answers.Enqueue((201, """{"n":8,"dup":false,"k":1,"s":"new"}"""));
        await Ideas.Send("Another idea that makes an ID again");
        check("Ideias: enviar outra ideia volta a fazer o ID", Ideas.Load().Id != null, "");
        sent.Clear();
        answers.Enqueue((200, """{"more":true}"""));
        answers.Enqueue((204, ""));
        check("Ideias: Delete my votes pede outra vez enquanto o servidor diz more, e só depois esquece o ID",
            await Ideas.Forget() && sent.Count == 2 && sent.All(s => s.Url.EndsWith("/v1/ideas/forget")) && Ideas.Load().Id == null, sent.Count.ToString());
        answers.Enqueue((201, """{"n":9,"dup":false,"k":1,"s":"new"}"""));
        await Ideas.Send("A third idea that makes an ID again");
        var keep = Ideas.Load().Id;
        sent.Clear();
        for (var i = 0; i < Ideas.ForgetRounds; i++) answers.Enqueue((200, """{"more":true}"""));
        check("Ideias: Delete my votes que não acaba guarda o ID para se pedir outra vez", keep != null && !await Ideas.Forget() && Ideas.Load().Id == keep && sent.Count == Ideas.ForgetRounds, sent.Count.ToString());
        answers.Enqueue((200, """{"more":true}"""));
        answers.Enqueue((429, "later"));
        check("Ideias: Delete my votes a meio com o servidor ocupado guarda o ID", !await Ideas.Forget() && Ideas.Load().Id == keep, "");
    }

    /// <summary>The usage stats ID on this PC, if any (to prove the ideas ID is another one).</summary>
    static string? TelemetryId()
    {
        try { return JsonDocument.Parse(File.ReadAllText(Paths.File("telemetry.json"))).RootElement.GetProperty("Id").GetString(); } catch { return null; }
    }

    static void Painel(Action<string, bool, string> check)
    {
        var order = MainWindow.IdeasOrder(new[] { new Ideas.Idea(1, "a", "done", 50), new Ideas.Idea(2, "b", "new", 3), new Ideas.Idea(3, "c", "wont", 90), new Ideas.Idea(4, "d", "planned", 9), new Ideas.Idea(5, "e", "new", 9) });
        check("Ideias: o painel põe as abertas por votos, depois as que não vão e as feitas no fim", order.Select(i => i.N).SequenceEqual(new[] { 4, 5, 2, 3, 1 }), string.Join(",", order.Select(i => i.N)));
        check("Ideias: só se vota em Nova e Planeada", new MainWindow.IdeaRow { State = "planned" }.CanVote && !new MainWindow.IdeaRow { State = "done" }.CanVote && !new MainWindow.IdeaRow { State = "wont" }.CanVote, "");
        var xaml = Read("src", "MainWindow.xaml");
        var log = xaml[xaml.IndexOf("x:Name=\"PageLog\"", StringComparison.Ordinal)..xaml.IndexOf("x:Name=\"PageSettings\"", StringComparison.Ordinal)];
        check("Ideias: o Log tem o botão Feature ideas ao lado de Report a problem", log.Contains("Click=\"Ideas_Click\"") && log.IndexOf("Ideas_Click", StringComparison.Ordinal) > log.IndexOf("ReportProblem_Click", StringComparison.Ordinal), "");
        check("Ideias: o painel tem a caixa limitada a 300, o Send, Delete my votes e Close", xaml.Contains("x:Name=\"IdeasPane\"") && xaml.Contains("x:Name=\"IdeaInput\" MaxLength=\"300\"")
            && xaml.Contains("Click=\"IdeaSend_Click\"") && xaml.Contains("Click=\"IdeasForget_Click\"") && xaml.Contains("Click=\"IdeasClose_Click\""), "");
        var code = Read("src", "Views", "MainWindow.Ideas.cs");
        check("Ideias: na demo e na versão de gravação nada sai (lista de exemplo)", code.Contains("bool IdeasOffline => _demo || Rec.On;") && code.Contains("_ideas = Ideas.Sample()"), "");
        check("Ideias: os cliques no painel não contam no mapa de calor da página por baixo", Read("src", "Views", "MainWindow.Telemetry.cs").Contains("IdeasPane.Visibility == Visibility.Visible"), "");
        check("Ideias: What the app contacts tem a linha das ideias", Contacts.All.Any(c => c.Hosts.Contains("stats.cs2ipchanger.workers.dev") && c.What.StartsWith("Feature ideas")), "");
        var readme = Read("README.md");
        // o que vai, sem os caminhos dos pedidos (os textos públicos não os dizem)
        check("Ideias: o README diz o que vai nas ideias", readme.Contains("### Feature ideas") && readme.Contains("a random ID made only for ideas") && !readme.Contains("/v1/ideas"), "");
    }
}
