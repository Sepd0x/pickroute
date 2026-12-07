using System.IO;
using System.Net;
using System.Net.Http;
using SRT;
using SRT.Core;

// Network test > Test under load numa linha de casa rápida: a nota sai, diz o que quer dizer para o CS2, e a página mostra o que mede
// enquanto corre. Antes, 12 MB passavam antes do 1.º eco (aos 250 ms) e o teste acabava em "grade ? (no-load)" depois de gastar 16 MB.
static class TesteSobCargaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>Um servidor de carga falso: a descarga manda os bytes pedidos, o envio lê o corpo.</summary>
    sealed class Carga : HttpMessageHandler
    {
        public int Pedidos;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Interlocked.Increment(ref Pedidos);
            if (req.Method == HttpMethod.Post)
            {
                var n = (await req.Content.ReadAsByteArrayAsync(ct)).Length;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(n.ToString()) };
            }
            var bytes = long.Parse(System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query)["bytes"]);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[bytes]) };
        }
    }

    public static void Run(Action<string, bool, string> check)
    {
        // ---------------- A linha de casa rápida: a carga acaba em 120 ms, com o intervalo da app (250 ms)
        var busy = 0;
        BloatLoad Rapida(int ms, long bytes, int addMs) => async (b, stop) =>
        {
            // fica assim até à fase seguinte, para nenhum eco desta fase ler o repouso
            Volatile.Write(ref busy, addMs);
            await Task.Delay(ms, CancellationToken.None);
            return Math.Min(b, bytes);
        };
        var casa = Bufferbloat.Run("home", () => 20 + Volatile.Read(ref busy), Rapida(150, 32_000_000, 40), Rapida(120, 16_000_000, 25), BloatBudget.Home,
            CancellationToken.None, idleEchoes: 3).GetAwaiter().GetResult();
        check("Sob carga: uma linha que move 32 MB em 150 ms dá nota (antes: 'no-load' com tudo gasto)", casa.Error == null && casa.Grade == BloatGrade.B
            && casa.Down.Replies.Count > 0 && casa.Up.Replies.Count > 0 && casa.DownIncreaseMs == 40, $"{casa.Error} {casa.Grade} {casa.Down?.Replies.Count}/{casa.Up?.Replies.Count} +{casa.DownIncreaseMs}");
        check("Sob carga: a nota de um teste curto diz que é uma indicação", casa.Short
            && Bufferbloat.Summary(casa) == "Home: grade B. Playable: a big download on it adds a little ping. The grade is approximate: the test lasted under 2 s.",
            Bufferbloat.Summary(casa));
        check("Sob carga: a velocidade de cada carga em Mbit/s", casa.DownMbps > 1000 && casa.UpMbps > 500, $"{casa.DownMbps} {casa.UpMbps}");

        // ---------------- A velocidade é dos bytes sobre o tempo da carga: um eco ainda fora quando a carga acaba (800 ms numa linha
        // fraca) não entra na conta. Antes, 8 MB em 300 ms saíam como se tivessem levado mais de 800 ms.
        var aCarregar = 0;
        BloatLoad Curta(long bytes) => async (b, stop) =>
        {
            Volatile.Write(ref aCarregar, 1);
            await Task.Delay(300, CancellationToken.None);
            Volatile.Write(ref aCarregar, 0);
            return Math.Min(b, bytes);
        };
        var ecoLento = Bufferbloat.Run("home", () => { if (Volatile.Read(ref aCarregar) == 1) Thread.Sleep(800); return 30; }, Curta(8_000_000), Curta(8_000_000), BloatBudget.Home,
            CancellationToken.None, gapMs: 50, idleEchoes: 2).GetAwaiter().GetResult();
        check("Sob carga: a velocidade não conta a espera pelo último eco", ecoLento.Down is { Bytes: 8_000_000 } d && d.Took < TimeSpan.FromMilliseconds(650) && d.Replies.Count > 0
            && ecoLento.Up is { } u && u.Took < TimeSpan.FromMilliseconds(650), $"{ecoLento.Down?.Took.TotalMilliseconds} {ecoLento.Up?.Took.TotalMilliseconds} {ecoLento.Down?.Replies.Count}");

        // ---------------- Mais rápida do que o 1.º eco: diz porquê, com a velocidade, e não que "moveu pouco"
        var relampago = Bufferbloat.Run("home", () => 20, (b, s) => Task.FromResult(b), (b, s) => Task.FromResult(b), BloatBudget.Home,
            CancellationToken.None, idleEchoes: 2).GetAwaiter().GetResult();
        check("Sob carga: tudo movido antes do 1.º eco é 'fast', sem nota", relampago.Error == "fast" && relampago.Grade == BloatGrade.Unknown
            && Bufferbloat.Text(relampago).StartsWith("This connection moved the test's 48 MB before the first ping could go (", StringComparison.Ordinal)
            && Bufferbloat.Text(relampago).EndsWith(" Mbit/s), too fast for the test to fill it, so there's no grade.", StringComparison.Ordinal), Bufferbloat.Text(relampago));
        var guardado = NetLoad.From(relampago, DateTime.UtcNow, false);
        check("Sob carga: o histórico guarda o 'fast' e a página diz porque não há nota", guardado.Error == "fast"
            && NetworkTest.LoadAdvice(null, guardado) == "Home: no grade, the line moved the test's data before the first ping.", NetworkTest.LoadAdvice(null, guardado));
        check("Sob carga: o que moveu menos de 1 MB continua 'no-load'", BloatResult.LoadError(new BloatPhase(Array.Empty<int>(), 500_000, TimeSpan.FromSeconds(1)),
            new BloatPhase(Array.Empty<int>(), 0, TimeSpan.Zero)) == "no-load", "");
        check("Telemetria: 'fast' conta como sem nota", Telemetry.BloatKey(relampago) == "none", Telemetry.BloatKey(relampago));

        // ---------------- Orçamentos: o telemóvel fica nos 16 MB, casa 48 MB, dentro dos 16 pedidos por minuto do servidor
        int Pedidos(BloatBudget b) => SpeedLoad.Shares(b.DownBytes, b.Streams).Count + SpeedLoad.Shares(b.UpBytes, b.Streams).Count;
        check("Sob carga: 16 MB pelo telemóvel e 48 MB em casa, cada pedido até 4 MB e no máximo 16 por minuto",
            BloatBudget.For(true) == BloatBudget.Default && BloatBudget.For(false) == BloatBudget.Home && BloatBudget.Default.MaxMegabytes == 16 && BloatBudget.Home.MaxMegabytes == 48
            && Pedidos(BloatBudget.Home) <= 16 && Pedidos(BloatBudget.Default) <= 16
            && SpeedLoad.Shares(BloatBudget.Home.DownBytes, 4).All(s => s <= SpeedLoad.MaxPerRequest) && SpeedLoad.Shares(BloatBudget.Home.UpBytes, 4).All(s => s <= SpeedLoad.MaxPerRequest),
            $"{Pedidos(BloatBudget.Home)} {Pedidos(BloatBudget.Default)}");
        var srv = new Carga();
        long contados = 0;
        var http = new HttpClient(srv);
        var desceu = SpeedLoad.Download(http, 4, n => Interlocked.Add(ref contados, n))(BloatBudget.Home.DownBytes, CancellationToken.None).GetAwaiter().GetResult();
        var subiu = SpeedLoad.Upload(http, 4, n => Interlocked.Add(ref contados, n))(BloatBudget.Home.UpBytes, CancellationToken.None).GetAwaiter().GetResult();
        check("Sob carga: cada bloco chega à página enquanto corre, e os pedidos de casa são 12", desceu == 32_000_000 && subiu == 16_000_000
            && Interlocked.Read(ref contados) == 48_000_000 && srv.Pedidos == 12, $"{desceu} {subiu} {contados} {srv.Pedidos}");

        // ---------------- O que a nota quer dizer para o CS2
        check("Conselho: A e A+ estão bem, B jogável, C ou pior diz o que fazer, no telemóvel e em casa",
            Bufferbloat.Advice(BloatGrade.A, false) == "Fine for CS2: a download on it barely moves the ping."
            && Bufferbloat.Advice(BloatGrade.B, true) == "Playable: a big download on it adds a little ping."
            && Bufferbloat.Advice(BloatGrade.D, true).Contains("app updates") && Bufferbloat.Advice(BloatGrade.F, false).Contains("SQM")
            && Bufferbloat.Advice(BloatGrade.Unknown, false) == "", "");
        var t0 = new DateTime(2026, 12, 6, 16, 42, 0);
        var phone = new NetLoad { Utc = t0.AddMinutes(-12).ToUniversalTime(), Via = "phone", Grade = BloatGrade.B, IdleMs = 39, DownMs = 45, UpMs = 31, Mb = 14, Protected = true, DownMbps = 41, UpMbps = 12 };
        var home = new NetLoad { Utc = t0.AddMinutes(-11).ToUniversalTime(), Via = "home", Grade = BloatGrade.A, IdleMs = 18, DownMs = 9, UpMs = 4, Mb = 48, Protected = true, Short = true, DownMbps = 940 };
        var conclusao = NetworkTest.LoadAdvice(phone, home);
        var nota = NetworkTest.LoadNote(phone, home, t0);
        check("Contra casa: primeiro a conclusão (o que a pior nota quer dizer, o teste curto), depois quando e quanto gasta",
            conclusao == "Home holds the ping better under load. Phone: Playable: a big download on it adds a little ping. Home: the grade is approximate, the test lasted under 2 s."
            && nota == "Phone tested 16:30 (14 MB); home 16:31 (48 MB). A test uses up to 16 MB on the phone and 48 MB at home, about 15 s each."
            && NetworkTest.LoadAdvice(null, null) == "", conclusao + " | " + nota);
        check("Contra casa: só casa testada diz que o telemóvel se testa quando estiver ligado",
            NetworkTest.LoadNote(null, home, t0).Contains("Home tested 16:31 (48 MB); the phone is tested when it's connected."), NetworkTest.LoadNote(null, home, t0));
        check("Contra casa: a velocidade em Mbit/s, descarga / envio", NetworkTest.Speed(phone) == "41↓ 12↑" && NetworkTest.Speed(home) == "940↓ ?↑" && NetworkTest.Speed(null) == "—", "");
        check("Enquanto corre: o botão diz que ligação está a testar", MainWindow.NtTestingText("phone") == "Testing phone…" && MainWindow.NtTestingText("home") == "Testing home…"
            && MainWindow.NtTestingText(null) == "Testing…", "");

        // ---------------- Enquanto corre: o que está a medir
        check("Enquanto corre: antes de mover dados diz quanto vai gastar; depois os MB contra o máximo, o ping a mais e um eco perdido",
            MainWindow.NtLiveText("home", "idle", 0, 18, 18) == "Home network · ping at rest · ping 18 ms · will use up to 48 MB"
            && MainWindow.NtLiveText("phone", "idle", 0, -2, null) == "Phone · ping at rest · will use up to 16 MB of mobile data"
            && MainWindow.NtLiveText("home", "down", 12_400_000, 49, 18) == "Home network · downloading 12.4 of 32 MB · ping 49 ms (+31 ms)"
            && MainWindow.NtLiveText("phone", "up", 1_000_000, -2, 39) == "Phone · uploading 1.0 of 4 MB"
            && MainWindow.NtLiveText("phone", "down", 0, -1, 39) == "Phone · downloading 0.0 of 12 MB · a ping was lost", MainWindow.NtLiveText("home", "down", 12_400_000, 49, 18));

        // ---------------- Pela rede do telemóvel (mais lenta): dá nota e não passa dos 16 MB
        // 30 Mbit/s: 3,75 MB por segundo; a fase dura o que o orçamento manda ou até ao fim do tempo (aqui 400 ms em vez de 6 s)
        var curto = BloatBudget.Default with { Phase = TimeSpan.FromMilliseconds(400) };
        BloatLoad Lenta(int addMs) => async (b, stop) =>
        {
            Volatile.Write(ref busy, addMs);
            var t = System.Diagnostics.Stopwatch.StartNew();
            try { await Task.Delay(Timeout.Infinite, stop); } catch (OperationCanceledException) { }
            return Math.Min(b, (long)(t.Elapsed.TotalSeconds * 3_750_000));
        };
        Volatile.Write(ref busy, 0);
        var movel = Bufferbloat.Run("phone", () => 40 + Volatile.Read(ref busy), Lenta(70), Lenta(20), curto, CancellationToken.None, gapMs: 250, idleEchoes: 3).GetAwaiter().GetResult();
        check("Telemóvel: numa linha lenta dá nota, com vários pings sob carga, sem passar dos 16 MB", movel.Error == null && movel.Grade == BloatGrade.C
            && movel.Down.Replies.Count >= 3 && movel.BytesUsed <= BloatBudget.Default.DownBytes + BloatBudget.Default.UpBytes && movel.BytesUsed >= 2_000_000,
            $"{movel.Error} {movel.Grade} {movel.Down?.Replies.Count} {movel.BytesUsed}");
        check("Telemóvel: o que vai gastar está à vista antes de carregar e na nota", Bufferbloat.CostText(BloatBudget.Default, true) == "Uses up to 16 MB of the phone's mobile data."
            && NetworkTest.LoadNote(null, null, DateTime.Now).Contains("up to 16 MB on the phone"), "");

        var nt = Src("Views", "MainWindow.NetworkTest.cs");
        var xaml = Src("MainWindow.xaml");
        check("Enquanto corre: o teste sob carga é um comando (pílula, sons) com o orçamento da ligação e a linha ao vivo",
            nt.Contains("await RunCommand(Loc.T(\"Test under load\"), Loc.T(\"ping at rest\"), async () =>") && nt.Contains("var budget = BloatBudget.For(via == \"phone\");")
            && nt.Contains("live.Tick += (_, _) => NtShowLive();") && nt.Contains("Toast(string.Join(\" \", results.Select(Bufferbloat.Summary))"), "");
        check("Enquanto corre: o diagnóstico diz o que verifica e acaba com som", nt.Contains("Sound(Tones.Kind.Start);") && nt.Contains("Sound(ok ? Tones.Kind.Done : Tones.Kind.Failed);")
            && nt.Contains("new List<string> { Loc.T(\"Running…\"), _ntStep }"), "");
        check("Contra casa: a linha da velocidade está na tabela", xaml.Contains("x:Name=\"NtPhoneSpeed\"") && xaml.Contains("x:Name=\"NtHomeSpeed\"") && xaml.Contains("Text=\"Speed (Mbit/s)\"")
            && nt.Contains("NtPhoneSpeed.Text = NetworkTest.Speed(h.Phone);"), "");
        check("Contra casa: a conclusão por cima, os pormenores 6 px por baixo", xaml.Contains("<TextBlock x:Name=\"NtLoadAdvice\"") && xaml.IndexOf("x:Name=\"NtLoadAdvice\"") < xaml.IndexOf("x:Name=\"NtLoadNote\"")
            && nt.Contains("NtLoadAdvice.Text = last.NoInternet ? \"\" : NetworkTest.LoadAdvice(h.Phone, h.Home);")
            && nt.Contains("NtLoadNote.Margin = new Thickness(0, NtLoadAdvice.Visibility == Visibility.Visible ? 6 : 8, 0, 0);"), "");
    }
}
