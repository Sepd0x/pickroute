using System.IO;
using System.Net;
using System.Net.Http;
using SRT.Core;

// Rede: estado da Steam (a Steam está em baixo ou és tu), teste de bufferbloat (nota A+ a F) e o diagnóstico de um botão.
// As respostas da Steam estão em tests/fixtures: GetServerInfo e o 403 sem chave gravados; o estado do CS2 com a forma documentada
// da Valve (pede chave). Nada aqui vai à rede.
static class RedeExtraTests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "fixtures", name));

    /// <summary>Responde a tudo com a função dada e guarda os URLs pedidos.</summary>
    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<Uri> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Asked) Asked.Add(request.RequestUri);
            return Task.FromResult(answer(request));
        }
    }

    static HttpResponseMessage Text(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    public static void Run(Action<string, bool, string> check)
    {
        SteamState(check);
        Bloat(check);
        Diag(check);
        Counts(check);
    }

    static void SteamState(Action<string, bool, string> check)
    {
        var info = Fixture("steam-serverinfo-2026-12-04.json");
        var denied = Fixture("steam-cs2status-nokey-2026-12-04.html");
        check("Steam: a resposta gravada do GetServerInfo é reconhecida", SteamStatus.ServerInfoOk(info), info);
        check("Steam: a página 403 sem chave não passa por resposta do GetServerInfo", !SteamStatus.ServerInfoOk(denied) && !SteamStatus.ServerInfoOk(""), "");

        var ok = new Fake(_ => Text(HttpStatusCode.OK, info));
        var probe = SteamStatus.ProbeWeb(new HttpClient(ok), CancellationToken.None).GetAwaiter().GetResult();
        check("Steam: o GetServerInfo sem chave responde e conta como certo", probe.Answered && probe.Ok && probe.Status == 200
            && ok.Asked.Single().ToString() == SteamStatus.ServerInfoUrl && !ok.Asked.Single().Query.Contains("key"), probe.ToString());
        var busy = SteamStatus.ProbeWeb(new HttpClient(new Fake(_ => Text(HttpStatusCode.ServiceUnavailable, "busy")))).GetAwaiter().GetResult();
        check("Steam: um 503 é resposta da Valve mas não está certa", busy.Answered && !busy.Ok && busy.Status == 503, busy.ToString());
        var none = SteamStatus.ProbeWeb(new HttpClient(new Fake(_ => throw new HttpRequestException("no route")))).GetAwaiter().GetResult();
        check("Steam: sem resposta nenhuma não rebenta", none == SteamWebProbe.NoAnswer, none.ToString());

        var cs2 = SteamStatus.ParseCs2(Fixture("steam-cs2status-shape.json"));
        check("Steam: o estado do CS2 lê o login, o matchmaking e os datacenters", cs2 != null && cs2.Logon == ServiceLevel.Ok && cs2.Matchmaking == ServiceLevel.Ok
            && cs2.SearchSecondsAvg == 45 && cs2.OnlinePlayers == 912345 && cs2.Datacenters.Count == 5, "");
        check("Steam: datacenter offline está em baixo, capacidade baixa ou surge é lento, full com carga alta está bem",
            SteamStatus.DatacentersDown(cs2).SequenceEqual(new[] { "Chile" }) && cs2.Datacenters.Single(d => d.Name == "Peru").Level == ServiceLevel.Slow
            && cs2.Datacenters.Single(d => d.Name == "EU North").Level == ServiceLevel.Ok, string.Join(",", SteamStatus.DatacentersDown(cs2)));
        check("Steam: o 403 e lixo não dão estado do CS2", SteamStatus.ParseCs2(denied) == null && SteamStatus.ParseCs2("{}") == null && SteamStatus.ParseCs2("{\"result\":{}}") == null, "");
        check("Steam: as palavras da Valve", SteamStatus.Level("normal") == ServiceLevel.Ok && SteamStatus.Level("Delayed") == ServiceLevel.Slow
            && SteamStatus.Level("surge") == ServiceLevel.Slow && SteamStatus.Level("critical") == ServiceLevel.Down && SteamStatus.Level("offline") == ServiceLevel.Down
            && SteamStatus.Level(null) == ServiceLevel.Unknown && SteamStatus.Level("whatever") == ServiceLevel.Unknown, "");

        var noKey = new Fake(_ => Text(HttpStatusCode.OK, "{}"));
        check("Steam: sem chave não pede o estado do CS2", SteamStatus.FetchCs2(new HttpClient(noKey), "  ").GetAwaiter().GetResult() == null && noKey.Asked.Count == 0, "");
        var refused = new Fake(_ => Text(HttpStatusCode.Forbidden, denied));
        check("Steam: chave recusada (403) não dá estado e não rebenta", SteamStatus.FetchCs2(new HttpClient(refused), "TESTKEY").GetAwaiter().GetResult() == null
            && refused.Asked.Single().Host == "api.steampowered.com" && refused.Asked.Single().Scheme == "https", "");
        var good = new Fake(_ => Text(HttpStatusCode.OK, Fixture("steam-cs2status-shape.json")));
        check("Steam: com chave lê o estado do CS2", SteamStatus.FetchCs2(new HttpClient(good), "TESTKEY").GetAwaiter().GetResult()?.Scheduler == "normal", "");
        check("Steam: a chave vai escapada só no URL do pedido", SteamStatus.Cs2Url(" a b ") == SteamStatus.Cs2StatusUrl + "?key=a%20b", SteamStatus.Cs2Url(" a b "));
        check("Steam: se o pedido falhar a exceção não sai (podia levar o URL com a chave)",
            SteamStatus.FetchCs2(new HttpClient(new Fake(r => throw new HttpRequestException(r.RequestUri.ToString()))), "TESTKEY").GetAwaiter().GetResult() == null, "");

        // A resposta: Valve, tu, ou ninguém
        var up = new SteamWebProbe(true, true, 200, 80);
        Cs2ServersStatus Cs(string logon, string sched) => new(logon, "normal", sched, null, null, Array.Empty<Cs2Datacenter>());
        check("Steam: nada responde e a internet também não: és tu", SteamStatus.Verdict(SteamWebProbe.NoAnswer, false, null, 0) == SteamVerdict.YourInternet, "");
        check("Steam: a Valve não responde mas a internet sim: é a Steam", SteamStatus.Verdict(SteamWebProbe.NoAnswer, true, null, 0) == SteamVerdict.SteamDown, "");
        check("Steam: sem saber da internet não decide", SteamStatus.Verdict(SteamWebProbe.NoAnswer, null, null, 0) == SteamVerdict.Unknown
            && SteamStatus.Verdict(null, true, null, 0) == SteamVerdict.Unknown, "");
        check("Steam: um 503 da Valve é a Steam", SteamStatus.Verdict(new SteamWebProbe(true, false, 503, 90), null, null, 0) == SteamVerdict.SteamDown, "");
        check("Steam: login do CS2 lento ou matchmaking em baixo", SteamStatus.Verdict(up, true, Cs("delayed", "normal"), 0) == SteamVerdict.Cs2Slow
            && SteamStatus.Verdict(up, true, Cs("normal", "offline"), 5) == SteamVerdict.Cs2Down, "");
        check("Steam: a Valve bem mas a Steam deste PC caiu 2 vezes: és tu", SteamStatus.Verdict(up, true, Cs("normal", "normal"), 2) == SteamVerdict.DropsHere
            && SteamStatus.Verdict(up, null, null, 1) == SteamVerdict.AllGood, "");
        check("Steam: de quem é o problema", SteamStatus.IsValves(SteamVerdict.Cs2Slow) && SteamStatus.IsYours(SteamVerdict.DropsHere)
            && !SteamStatus.IsYours(SteamVerdict.AllGood) && !SteamStatus.IsValves(SteamVerdict.Unknown), "");
        check("Steam: cada resposta tem frase e o que é da Valve diz que um IP novo não ajuda",
            Enum.GetValues<SteamVerdict>().All(v => SteamStatus.Text(v, 3).Length > 0) && SteamStatus.Fix(SteamVerdict.Cs2Down).Contains("new IP won't help")
            && SteamStatus.Fix(SteamVerdict.AllGood) == "" && SteamStatus.Text(SteamVerdict.DropsHere, 3).Contains("3 times"), "");

        // As quedas deste PC: só as dos últimos 30 min, sem as que a própria app provocou ao trocar o IP
        var now = new DateTime(2026, 12, 4, 12, 0, 0);
        var drops = new[] { now.AddMinutes(-40), now.AddMinutes(-20), now.AddMinutes(-10), now.AddMinutes(-5).AddSeconds(5), now.AddMinutes(1) };
        check("Steam: quedas recentes sem as da troca de IP", SteamStatus.RecentDrops(drops, now, new[] { now.AddMinutes(-5) }) == 2
            && SteamStatus.RecentDrops(drops, now) == 3 && SteamStatus.RecentDrops(null, now) == 0, SteamStatus.RecentDrops(drops, now, new[] { now.AddMinutes(-5) }).ToString());

        var log = Path.Combine(Path.GetTempPath(), "pickroute-rede-extra-log.txt");
        File.WriteAllText(log,
            "[2026-12-04 11:00:00] [Logged On, 4, 7] [U:1:1] RecvMsgClientLogOnResponse() : processing complete\n"
            + "[2026-12-04 11:10:00] [Logged Off, 4, 0] [U:1:1] ConnectionDisconnected('I/O Operation Failed') : 'OK' (203.0.113.4:27022, WebSocket)\n"
            + "[2026-12-04 11:10:05] [Logged On, 4, 7] [U:1:1] RecvMsgClientLogOnResponse() : processing complete\n"
            + "[2026-12-04 11:20:00] [Logged Off, 4, 0] [U:1:1] ConnectionDisconnected('Disconnected By Remote Host') : 'OK' (203.0.113.4:27022, WebSocket)\n"
            + "[2026-12-04 11:20:09] [Logging On, 4, 7] [U:1:1] RecvMsgClientLogOnResponse() : 'Try Another CM'\n"
            + "[2026-12-04 11:21:00] [Logged On, 4, 7] [U:1:1] LogOff()\n"
            + "[2026-12-04 11:21:01] [Logged Off, 4, 0] [U:1:1] ConnectionDisconnected('Logged Off') : 'OK' (203.0.113.4:27022, WebSocket)\n");
        var w = new SteamLogWatcher();
        w.Poll(log);
        File.AppendAllText(log, "[2026-12-04 11:30:00] [Logged Off, 4, 0] [U:1:1] ConnectionDisconnected('I/O Operation Failed') : 'OK' (203.0.113.4:27022, WebSocket)\n");
        w.Poll(log);
        check("Steam: o log guarda as quedas (a 1.ª leitura incluída), sem a saída de sessão, e os logins recusados",
            w.Drops.Count == 3 && w.Drops[0] == new DateTime(2026, 12, 4, 11, 10, 0) && w.Drops[^1] == new DateTime(2026, 12, 4, 11, 30, 0) && w.Refusals.Count == 1,
            $"{w.Drops.Count} quedas, {w.Refusals.Count} recusas");
    }

    /// <summary>O LOAD_MAX do servidor (worker/stats/src/load.js), lido do ficheiro.</summary>
    static long WorkerLoadMax()
    {
        var js = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "worker", "stats", "src", "load.js"));
        var m = System.Text.RegularExpressions.Regex.Match(js, @"export const LOAD_MAX = ([\d_]+);");
        return m.Success ? long.Parse(m.Groups[1].Value.Replace("_", "")) : -1;
    }

    static RegionInfo Region(string id, params string[] relays) => new(id, id, "", "", "Europe", new[] { id }, relays);

    static void Bloat(Action<string, bool, string> check)
    {
        var scale = new (int? Ms, BloatGrade G)[] { (0, BloatGrade.APlus), (4, BloatGrade.APlus), (5, BloatGrade.A), (29, BloatGrade.A), (30, BloatGrade.B),
            (59, BloatGrade.B), (60, BloatGrade.C), (199, BloatGrade.C), (200, BloatGrade.D), (399, BloatGrade.D), (400, BloatGrade.F), (null, BloatGrade.Unknown) };
        check("Bufferbloat: a escala A+ a F pelo aumento do ping", scale.All(s => Bufferbloat.Rate(s.Ms) == s.G), "");
        check("Bufferbloat: a pior das duas notas, sem medir não piora", Bufferbloat.Worse(BloatGrade.A, BloatGrade.D) == BloatGrade.D
            && Bufferbloat.Worse(BloatGrade.Unknown, BloatGrade.B) == BloatGrade.B && Bufferbloat.Worse(BloatGrade.C, BloatGrade.Unknown) == BloatGrade.C, "");
        check("Bufferbloat: um eco perdido com carga conta como o tempo limite", Bufferbloat.Increase(RegionQuality.From(new[] { 20, 20 }), new[] { 30, -1 }) == 495
            && Bufferbloat.Increase(RegionQuality.From(new[] { 40 }), new[] { 30 }) == 0, "");
        check("Bufferbloat: o orçamento por defeito avisa 16 MB, dos dados do telemóvel", BloatBudget.Default.MaxMegabytes == 16
            && Bufferbloat.CostText(BloatBudget.Default, true).Contains("16 MB") && Bufferbloat.CostText(BloatBudget.Default, true).Contains("mobile data")
            && !Bufferbloat.CostText(BloatBudget.Default, false).Contains("mobile"), Bufferbloat.CostText(BloatBudget.Default, true));
        check("Bufferbloat: o orçamento divide-se pelas ligações sem passar", SpeedLoad.Shares(12_000_000, 4).SequenceEqual(new long[] { 3_000_000, 3_000_000, 3_000_000, 3_000_000 })
            && SpeedLoad.Shares(10, 3).SequenceEqual(new long[] { 4, 4, 2 }) && SpeedLoad.Shares(0, 4).Count == 0, string.Join(",", SpeedLoad.Shares(10, 3)));
        check("Bufferbloat: nenhum pedido passa do máximo do servidor (mais ligações em vez disso)",
            SpeedLoad.Shares(20_000_000, 4).Count == 5 && SpeedLoad.Shares(20_000_000, 4).All(s => s <= SpeedLoad.MaxPerRequest)
            && SpeedLoad.Shares(BloatBudget.Default.DownBytes, BloatBudget.Default.Streams).All(s => s <= SpeedLoad.MaxPerRequest)
            && SpeedLoad.MaxPerRequest == WorkerLoadMax(), string.Join(",", SpeedLoad.Shares(20_000_000, 4)));
        check("Bufferbloat: a carga vem do servidor do projeto, por https, e não de terceiros", SpeedLoad.DownUrl(5) == Updater.WorkerBase + "/v1/load/down?bytes=5"
            && SpeedLoad.UpUrl == Updater.WorkerBase + "/v1/load/up" && SpeedLoad.UpUrl.StartsWith("https://") && SpeedLoad.Host == new Uri(Updater.WorkerBase).Host, SpeedLoad.UpUrl);

        var pings = new Dictionary<string, int> { ["fra"] = 40, ["mad"] = 25, ["lis"] = -1, ["par"] = 30 };
        var regions = new[] { Region("fra", "203.0.113.1"), Region("mad", "203.0.113.2", "203.0.113.3"), Region("lis", "203.0.113.4"), Region("par") };
        check("Bufferbloat: o relay é o 1.º da região mais perto que respondeu", Bufferbloat.PickRelay(regions, pings) == "203.0.113.2"
            && Bufferbloat.PickRelay(regions, new Dictionary<string, int> { ["lis"] = -1 }) == null && Bufferbloat.PickRelay(regions, null) == null, "");

        // O teste com cargas e ecos falsos: 20 ms em repouso, +150 com a descarga, +10 com o envio
        var budget = new BloatBudget(5_000_000, 2_000_000, TimeSpan.FromMilliseconds(300), 2);
        var busy = 0;
        BloatLoad Load(int addMs, long bytes) => async (b, stop) =>
        {
            // fica assim até à fase seguinte, para nenhum eco desta fase ler o repouso
            Volatile.Write(ref busy, addMs);
            try { await Task.Delay(Timeout.Infinite, stop); } catch (OperationCanceledException) { }
            return Math.Min(b, bytes);
        };
        var steps = new List<string>();
        var r = Bufferbloat.Run("phone", () => 20 + Volatile.Read(ref busy), Load(150, 9_000_000), Load(10, 1_500_000), budget, CancellationToken.None,
            new SyncProgress(steps), gapMs: 10, idleEchoes: 5).GetAwaiter().GetResult();
        check("Bufferbloat: mede repouso, descarga e envio pela ordem, e a nota é a pior", r.Error == null && r.Idle.AvgMs == 20 && r.DownIncreaseMs == 150 && r.UpIncreaseMs == 10
            && r.Grade == BloatGrade.C && steps.SequenceEqual(new[] { "idle", "down", "up" }), $"{r.DownIncreaseMs} {r.UpIncreaseMs} {r.Grade} {string.Join(",", steps)}");
        check("Bufferbloat: não passa do orçamento e diz quanto gastou", r.Down.Bytes == 5_000_000 && r.Up.Bytes == 1_500_000 && r.BytesUsed == 6_500_000, r.BytesUsed.ToString());
        check("Bufferbloat: a frase do resultado", Bufferbloat.Text(r) == "Grade C: ping 20 ms at rest, +150 ms while downloading, +10 ms while uploading.", Bufferbloat.Text(r));

        var loads = 0;
        BloatLoad Counted(long bytes) => (b, s) => { Interlocked.Increment(ref loads); return Task.FromResult(bytes); };
        var quiet = Bufferbloat.Run("phone", () => -1, Counted(1), Counted(1), budget, CancellationToken.None, gapMs: 0, idleEchoes: 3).GetAwaiter().GetResult();
        check("Bufferbloat: o relay calado em repouso não gasta dados", quiet.Error == "no-answer" && quiet.Grade == BloatGrade.Unknown && loads == 0, quiet.Error);
        var limited = Bufferbloat.Run("home", () => 20, (b, s) => throw new BloatLimitedException(TimeSpan.FromMinutes(1)), Counted(1), budget, CancellationToken.None, gapMs: 0, idleEchoes: 2).GetAwaiter().GetResult();
        check("Bufferbloat: o servidor a pedir para esperar dá 'limited'", limited.Error == "limited" && limited.Grade == BloatGrade.Unknown, limited.Error);
        var nothing = Bufferbloat.Run("home", () => 20, Counted(0), Counted(0), budget, CancellationToken.None, gapMs: 5, idleEchoes: 2).GetAwaiter().GetResult();
        check("Bufferbloat: sem carga não há nota", nothing.Error == "no-load" && nothing.Grade == BloatGrade.Unknown, nothing.Error);
        using (var stop = new CancellationTokenSource(150))
        {
            var cancelled = false;
            try { Bufferbloat.Run("phone", () => 20, Load(100, 1), Load(100, 1), new BloatBudget(1, 1, TimeSpan.FromSeconds(30), 1), stop.Token, gapMs: 10, idleEchoes: 3).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { cancelled = true; }
            check("Bufferbloat: Stop para logo", cancelled, "");
        }

        var phone = new BloatResult("phone", RegionQuality.From(new[] { 30 }), new BloatPhase(new[] { 40 }, 2_000_000, TimeSpan.FromSeconds(1)), new BloatPhase(new[] { 35 }, 2_000_000, TimeSpan.FromSeconds(1)), null);
        var home = new BloatResult("home", RegionQuality.From(new[] { 10 }), new BloatPhase(new[] { 130 }, 2_000_000, TimeSpan.FromSeconds(1)), new BloatPhase(new[] { 15 }, 2_000_000, TimeSpan.FromSeconds(1)), null);
        check("Bufferbloat: compara o telemóvel com casa pelo pior aumento", Bufferbloat.Better(phone, home) == "phone" && Bufferbloat.Better(home, phone) == "home"
            && Bufferbloat.Better(phone, phone) == null && Bufferbloat.Better(phone, null) == null && Bufferbloat.Better(quiet, home) == null, "");
        check("Bufferbloat: menos de 1 MB movido não conta como fase", !new BloatPhase(new[] { 40 }, 999_999, TimeSpan.FromSeconds(1)).Ran
            && new BloatPhase(new[] { 40 }, 2_000_000, TimeSpan.FromSeconds(2)).Mbps == 8, "");

        // A carga da Cloudflare com um servidor falso
        var down = new Fake(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[long.Parse(System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query)["bytes"])]),
        });
        var moved = SpeedLoad.Download(new HttpClient(down), 3)(1_000_000, CancellationToken.None).GetAwaiter().GetResult();
        check("Bufferbloat: a descarga pede a parte de cada ligação ao servidor do projeto e conta o que chega", moved == 1_000_000 && down.Asked.Count == 3
            && down.Asked.All(u => u.Host == SpeedLoad.Host && u.Scheme == "https" && u.AbsolutePath == "/v1/load/down"), moved.ToString());
        var got = 0L;
        var up = new Fake(req => { Interlocked.Add(ref got, req.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult().Length); return Text(HttpStatusCode.OK, ""); });
        var sent = SpeedLoad.Upload(new HttpClient(up), 2)(300_000, CancellationToken.None).GetAwaiter().GetResult();
        check("Bufferbloat: o envio manda zeros e conta-os", sent == 300_000 && got == 300_000 && up.Asked.All(u => u.AbsolutePath == "/v1/load/up"), $"{sent} {got}");
        // O servidor só dá carga a quem manda o cabeçalho próprio (LOAD_HEADER no load.js), e o envio vai como application/octet-stream
        var marked = new List<string>();
        var both = new Fake(req =>
        {
            lock (marked) marked.Add($"{req.Method} {(req.Headers.TryGetValues(SpeedLoad.Header, out var v) ? string.Join(",", v) : "-")} {req.Content?.Headers.ContentType?.MediaType ?? "-"}");
            return req.Method == HttpMethod.Get ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[10]) } : Text(HttpStatusCode.OK, "");
        });
        SpeedLoad.Download(new HttpClient(both), 2)(20, CancellationToken.None).GetAwaiter().GetResult();
        SpeedLoad.Upload(new HttpClient(both), 2)(20, CancellationToken.None).GetAwaiter().GetResult();
        var js = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "worker", "stats", "src", "load.js"));
        check("Bufferbloat: a descarga e o envio levam o cabeçalho que o servidor exige, o envio como octet-stream",
            marked.Count == 4 && marked.Count(m => m == "GET 1 -") == 2 && marked.Count(m => m == "POST 1 application/octet-stream") == 2
            && js.Contains($"export const LOAD_HEADER = '{SpeedLoad.Header}';"), string.Join(" | ", marked));
        var tooMany = new Fake(_ =>
        {
            var m = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            m.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
            return m;
        });
        TimeSpan? after = null;
        try { SpeedLoad.Download(new HttpClient(tooMany), 2)(1_000, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (BloatLimitedException e) { after = e.RetryAfter; }
        check("Bufferbloat: o 429 do servidor passa com o tempo de espera", after == TimeSpan.FromSeconds(60), after?.ToString() ?? "sem exceção");
    }

    sealed class SyncProgress(List<string> list) : IProgress<string>
    {
        public void Report(string value) { lock (list) list.Add(value); }
    }

    static void Diag(Action<string, bool, string> check)
    {
        var rows = new[]
        {
            new DiagCheckRow("egress", "Phone connection", true, false, false, "Phone (USB)"),
            new DiagCheckRow("firewall", "Windows Firewall", false, false, false, "Off"),
            new DiagCheckRow("quality", "Connection quality", null, true, false, "fair"),
            new DiagCheckRow("regions", "Matchmaking regions", null, true, true, "2 blocked"),
            new DiagCheckRow("diff", "Phone IP is not your home IP", null, false, false, "Waiting for the phone's IP"),
        };
        var items = Diagnosis.FromChecks(rows, phoneLine: false);
        DiagItem Of(string k) => items.Single(i => i.Key == k);
        check("Diagnóstico: as linhas dos Checks mantêm a cor (vermelho a corrigir, âmbar a ver, verde bem, cinzento por ver)",
            Of("egress").Level == DiagLevel.Ok && Of("firewall").Level == DiagLevel.Bad && Of("quality").Level == DiagLevel.Warn
            && Of("regions").Level == DiagLevel.Skipped && Of("diff").Level == DiagLevel.Skipped, string.Join(",", items.Select(i => i.Key + ":" + i.Level)));
        check("Diagnóstico: só o que precisa de ti tem o que fazer", Of("firewall").Fix.Contains("Windows Firewall") && Of("quality").Fix.Length > 0 && Of("egress").Fix == ""
            && Of("firewall").Detail == "Off", "");
        check("Diagnóstico: com a linha do telemóvel a ligação ao telemóvel não se repete", Diagnosis.FromChecks(rows, phoneLine: true).All(i => i.Key != "egress"), "");
        check("Diagnóstico: cada linha dos Checks que pode ficar vermelha tem o que fazer",
            Telemetry.CheckKeys.Values.Append("vpn").Where(k => k is not ("pc" or "regions")).All(k => Diagnosis.CheckFix(k).Length > 0) && Diagnosis.CheckFix("pc") == "", "");

        check("Diagnóstico: sem telemóvel a linha do telemóvel fica por ver", Diagnosis.Phone(new PhoneSetupState(), noPhone: true).Level == DiagLevel.Skipped, "");
        var done = new PhoneSetupState { AdbTool = true, AdbState = "device", Tethered = true };
        check("Diagnóstico: telemóvel pronto", Diagnosis.Phone(done, false).Level == DiagLevel.Ok, "");
        var noDebug = new PhoneSetupState { AdbTool = true, AdbState = "none", Tethered = true, Usb = new PhoneUsbState(true, null, "Samsung") };
        var nd = Diagnosis.Phone(noDebug, false);
        check("Diagnóstico: ligado sem depuração USB é a ver (só falta o Change IP)", nd.Level == DiagLevel.Warn && nd.Fix == PhoneSetup.Advice(PhoneStep.NoUsbDebugging), nd.Fix);
        var noUsb = Diagnosis.Phone(new PhoneSetupState { AdbTool = true, AdbState = "none" }, false);
        check("Diagnóstico: sem cabo é a corrigir, com o conselho do Phone setup", noUsb.Level == DiagLevel.Bad && noUsb.Fix == PhoneSetup.Advice(PhoneStep.NoUsb), noUsb.Fix);

        check("Diagnóstico: moradas locais (bloqueio de um filtro) e públicas",
            Diagnosis.LocalOnly(new[] { IPAddress.Parse("0.0.0.0") }) && Diagnosis.LocalOnly(new[] { IPAddress.Parse("192.168.1.10"), IPAddress.Parse("10.1.2.3"), IPAddress.Loopback })
            && Diagnosis.LocalOnly(new[] { IPAddress.Parse("172.20.0.1"), IPAddress.Parse("169.254.3.3") })
            && !Diagnosis.LocalOnly(new[] { IPAddress.Parse("203.0.113.5") }) && !Diagnosis.LocalOnly(new[] { IPAddress.Parse("203.0.113.5"), IPAddress.Parse("0.0.0.0") })
            && !Diagnosis.LocalOnly(new[] { IPAddress.Parse("172.32.0.1") }) && !Diagnosis.LocalOnly(Array.Empty<IPAddress>()), "");
        DnsProbe Res(Func<string, CancellationToken, Task<IPAddress[]>> f, int timeout = 3000) => Diagnosis.Resolve("api.steampowered.com", timeout, f).GetAwaiter().GetResult();
        var pub = Res((h, ct) => Task.FromResult(new[] { IPAddress.Parse("198.51.100.7") }));
        var blocked = Res((h, ct) => Task.FromResult(new[] { IPAddress.Any }));
        var failed = Res((h, ct) => throw new System.Net.Sockets.SocketException(11001));
        var hung = Res(async (h, ct) => { await Task.Delay(Timeout.Infinite, ct); return null; }, timeout: 100);
        check("Diagnóstico: a procura de nomes responde, bloqueada, falha ou fica sem resposta no tempo limite",
            pub.Answered && !pub.LocalOnly && blocked.Answered && blocked.LocalOnly && !failed.Answered && !hung.Answered && hung.Ms < 2000, $"{hung.Ms} ms");
        check("Diagnóstico: DNS sem resposta, bloqueado, lento e bem",
            Diagnosis.Dns(new[] { failed, failed }).Level == DiagLevel.Bad && Diagnosis.Dns(new[] { pub, blocked }).Level == DiagLevel.Bad
            && Diagnosis.Dns(new[] { pub, new DnsProbe("steamcommunity.com", true, 1500, false) }).Level == DiagLevel.Warn
            && Diagnosis.Dns(new[] { pub, failed }).Level == DiagLevel.Warn
            && Diagnosis.Dns(new[] { new DnsProbe("a", true, 12, false), new DnsProbe("b", true, 30, false) }) is { Level: DiagLevel.Ok } ok && ok.Detail.Contains("30 ms")
            && Diagnosis.Dns(null).Level == DiagLevel.Skipped && Diagnosis.DnsHosts.Contains("api.steampowered.com"), "");

        check("Diagnóstico: relays sem ping medido, calados, longe e bem",
            Diagnosis.Relays(null).Level == DiagLevel.Skipped && Diagnosis.Relays(new Dictionary<string, int> { ["fra"] = -1 }).Level == DiagLevel.Warn
            && Diagnosis.Relays(new Dictionary<string, int> { ["sgp"] = 160, ["fra"] = -1 }).Level == DiagLevel.Warn
            && Diagnosis.Relays(new Dictionary<string, int> { ["fra"] = 35, ["mad"] = 28, ["lis"] = -1 }).Detail == "2 of 3 regions answer, the closest in 28 ms.", "");

        var mine = Diagnosis.Steam(SteamVerdict.DropsHere, 3, hasKey: false);
        var valve = Diagnosis.Steam(SteamVerdict.Cs2Down, 0, hasKey: true);
        var fine = Diagnosis.Steam(SteamVerdict.AllGood, 0, hasKey: false);
        check("Diagnóstico: Steam do teu lado é a corrigir, da Valve a ver, e sem chave diz o que a chave junta",
            mine.Level == DiagLevel.Bad && valve.Level == DiagLevel.Warn && fine.Level == DiagLevel.Ok && fine.Detail.Contains("Steam Web API key")
            && !Diagnosis.Steam(SteamVerdict.AllGood, 0, hasKey: true).Detail.Contains("key")
            && Diagnosis.Steam(SteamVerdict.Unknown, 0, false).Level == DiagLevel.Skipped, fine.Detail);

        var all = Diagnosis.Order(items.Append(mine).Append(null).Append(Diagnosis.Dns(new[] { pub })));
        check("Diagnóstico: primeiro o que corrigir, depois o que ver, o que está bem e o que ficou por ver",
            all.Select(i => i.Level).SequenceEqual(all.Select(i => i.Level).OrderBy(l => (int)l)) && all[0].Key == "firewall" && all[1].Key == "steamstatus", string.Join(",", all.Select(i => i.Key)));
        check("Diagnóstico: o resumo", Diagnosis.Summary(all) == "To fix: 2. To watch: 1." && Diagnosis.Summary(new[] { fine }) == "Nothing wrong found.", Diagnosis.Summary(all));
        var text = Diagnosis.Text(all);
        check("Diagnóstico: o texto para copiar tem uma linha por item e o que fazer por baixo", text.StartsWith("To fix: 2.") && text.Contains("[x] Windows Firewall: Off")
            && text.Contains("     " + Diagnosis.CheckFix("firewall")) && text.Contains("[ok] Addresses (DNS)"), text);
    }

    static void Counts(Action<string, bool, string> check)
    {
        var bands = TelemetryTests.Contract().GetProperty("bands");
        List<string> Band(string fam) => bands.GetProperty(fam).EnumerateArray().Select(x => x.GetString()).ToList();
        check("Contrato: as respostas do estado da Steam estão no contrato", Enum.GetValues<SteamVerdict>().Select(Telemetry.SteamVerdictKey).OrderBy(x => x).SequenceEqual(Band("ss").OrderBy(x => x)), "");
        var keys = new[] { Telemetry.BloatKey(null), Telemetry.BloatKey(new BloatResult("phone", RegionQuality.From(new[] { 20 }), null, null, "limited")) }
            .Concat(new[] { 0, 10, 40, 100, 300, 600 }.Select(ms => Telemetry.BloatKey(new BloatResult("phone", RegionQuality.From(new[] { 20 }),
                new BloatPhase(new[] { 20 + ms }, 2_000_000, TimeSpan.FromSeconds(1)), null, null)))).ToList();
        check("Contrato: as notas do bufferbloat estão no contrato, iguais pelo telemóvel e em casa",
            keys.Distinct().Count() == 8 && keys.All(Band("bbph").Contains) && Band("bbph").SequenceEqual(Band("bbhm")), string.Join(",", keys));
        check("Contrato: as bandas do diagnóstico e as suas linhas estão no contrato", Enumerable.Range(-1, 12).Select(Telemetry.FixesBand).All(Band("diag").Contains)
            && Telemetry.DiagKeys.SequenceEqual(Band("diagk")) && Telemetry.CheckKeys.Values.All(Telemetry.DiagKeys.Contains), "");
        var counts = Telemetry.DiagnosisCounts(new[]
        {
            new DiagItem("firewall", "x", DiagLevel.Bad, "Off at 198.51.100.7", ""), new DiagItem("dns", "x", DiagLevel.Bad, "", ""),
            new DiagItem("dns", "x", DiagLevel.Bad, "", ""), new DiagItem("made-up", "x", DiagLevel.Bad, "", ""), new DiagItem("relays", "x", DiagLevel.Warn, "", ""),
        });
        check("Diagnóstico: conta quantas linhas a corrigir e quais, nunca o texto", counts.SequenceEqual(new[] { "diag_4p", "diagk_firewall", "diagk_dns" }),
            string.Join(",", counts));
    }
}
