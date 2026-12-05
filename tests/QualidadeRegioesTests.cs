#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Regions > Test the connection. 20 ecos ICMP por região permitida, 8 regiões de cada vez;
// média, jitter, perda e uma palavra com os limites do LinkQuality. Respostas inventadas: nada sai para a rede.
static class QualidadeRegioesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static readonly string[] Langs = { "es", "pt-BR", "ru", "tr" };

    static RegionInfo Region(string id, params string[] ips) => new(id, id, null, "DE", "Europe", new[] { id }, ips);

    public static void Run(Action<string, bool, string> check)
    {
        // ---- o cálculo
        var steady = RegionQuality.From(Enumerable.Repeat(30, 20).ToList());
        check("Test the connection: 20 respostas iguais, média 30, jitter 0, perda 0, boa", steady is { Sent: 20, Lost: 0, AvgMs: 30, JitterMs: 0 } && steady.Level == QualityLevel.Good && steady.Word == "good" && steady.Detail == " ±0 · 0%", steady.ToString());
        // 20, 30, 20, 30…: a diferença entre respostas seguidas é sempre 10 (o jitter dos jogos, como o LinkQuality)
        var saw = RegionQuality.From(Enumerable.Range(0, 20).Select(i => i % 2 == 0 ? 20 : 30).ToList());
        check("Test the connection: jitter é a média da diferença entre respostas seguidas", saw.AvgMs == 25 && saw.JitterMs == 10, saw.ToString());
        var gaps = RegionQuality.From(new[] { 20, -1, 40, -1, 20 });
        check("Test the connection: média e jitter só das respostas (as perdidas não contam), perda pelo que foi enviado", gaps is { Sent: 5, Lost: 2, AvgMs: 27, JitterMs: 20 } && gaps.LossPct == 40, gaps.ToString());
        var one = RegionQuality.From(Enumerable.Repeat(30, 19).Append(-1).ToList());
        check("Test the connection: uma perda em 20 (5%) já é razoável, como na qualidade do telemóvel", one.LossPct == 5 && one.Level == QualityLevel.Fair && one.Word == "fair", one.ToString());
        var four = RegionQuality.From(Enumerable.Repeat(30, 16).Concat(Enumerable.Repeat(-1, 4)).ToList());
        check("Test the connection: 4 perdas em 20 (20%) é fraca", four.LossPct == 20 && four.Level == QualityLevel.Bad && four.Word == "weak", four.ToString());
        var none = RegionQuality.From(Enumerable.Repeat(-1, 20).ToList());
        check("Test the connection: sem nenhuma resposta diz no answer, nunca fraca", none.NoAnswer && none.Level == QualityLevel.Unknown && none.Word == "no answer" && none.Detail == ""
            && RegionItem.QualityTone(none) == "Faint", none.ToString());
        check("Test the connection: sem resposta a dica diz que não quer dizer que a região é má", none.Tip.Contains("doesn't mean the region is bad") && steady.Tip.Contains("Not the game's own ping"), "");

        // ---- os limites: os mesmos do LinkQuality (Quality.Rate), para a média, o jitter e a perda
        QualityLevel L(int avg, int jitter, int lost = 0) => new RegionQuality(20, lost, avg, jitter).Level;
        check("Test the connection: média 79 boa, 80 razoável, 149 razoável, 150 fraca", L(79, 0) == QualityLevel.Good && L(80, 0) == QualityLevel.Fair && L(149, 0) == QualityLevel.Fair && L(150, 0) == QualityLevel.Bad, "");
        check("Test the connection: jitter 19 boa, 20 razoável, 39 razoável, 40 fraca", L(30, 19) == QualityLevel.Good && L(30, 20) == QualityLevel.Fair && L(30, 39) == QualityLevel.Fair && L(30, 40) == QualityLevel.Bad, "");
        check("Test the connection: perda 3 de 20 razoável, 4 de 20 fraca", L(30, 0, 3) == QualityLevel.Fair && L(30, 0, 4) == QualityLevel.Bad, "");
        var same = new[] { (10, 0, 0), (80, 5, 0), (30, 25, 1), (200, 0, 0), (30, 50, 0), (30, 0, 10) }
            .All(x => new RegionQuality(20, x.Item3, x.Item1, x.Item2).Level == Quality.Rate(new LinkQuality(20, x.Item3, x.Item1, x.Item2, null)));
        check("Test the connection: a palavra vem do Quality.Rate, sem limites novos", same && Src("Core", "Network", "RegionQuality.cs").Contains("Quality.Rate(new LinkQuality(Sent, Lost, AvgMs, JitterMs, null))"), "");
        check("Test the connection: sem nota de 0 a 100", !Regex.IsMatch(Src("Core", "Network", "RegionQuality.cs"), @"Score|/ ?100\b|\b100 ?-"), "");
        check("Test the connection: 20 ecos, 8 regiões de cada vez", RegionTest.Echoes == 20 && RegionTest.AtOnce == 8, "");

        // ---- uma região: o primeiro relay que responde, depois os 20 ecos a esse
        {
            var sent = new List<string>();
            var q = RegionTest.One(Region("fra", "10.0.0.1", "10.0.0.2"), ip => { lock (sent) sent.Add(ip); return ip == "10.0.0.2" ? 25 : -1; }, CancellationToken.None, gapMs: 0).GetAwaiter().GetResult();
            check("Test the connection: um relay em baixo não conta como perda: vai ao seguinte", q is { Sent: 20, Lost: 0, AvgMs: 25 } && sent.Count(s => s == "10.0.0.2") == 21 && sent.Count(s => s == "10.0.0.1") == 1, q.ToString());
            var dead = RegionTest.One(Region("gum", "10.0.1.1", "10.0.1.2", "10.0.1.3", "10.0.1.4"), _ => -1, CancellationToken.None, gapMs: 0).GetAwaiter().GetResult();
            check("Test the connection: nenhum relay responde ao ICMP: no answer, depois de tentar 3", dead.NoAnswer && dead.Sent == 3 && dead.Word == "no answer", dead.ToString());
        }

        // ---- todas: 8 de cada vez
        {
            var regions = Enumerable.Range(0, 30).Select(i => Region("r" + i, "10.1." + i + ".1")).ToList();
            int now = 0, most = 0;
            var res = RegionTest.All(regions, ip =>
            {
                var n = Interlocked.Increment(ref now);
                lock (regions) most = Math.Max(most, n);
                Thread.Sleep(2);
                Interlocked.Decrement(ref now);
                return 40;
            }, CancellationToken.None, gapMs: 0).GetAwaiter().GetResult();
            check("Test the connection: as 30 regiões testadas, nunca mais de 8 de cada vez", res.Count == 30 && res.Values.All(v => v.AvgMs == 40) && most <= 8 && most >= 2, $"{res.Count} regiões, no máximo {most} ao mesmo tempo");
        }

        // ---- cancelar: pára já, devolve as que acabaram, e nenhum eco sai depois
        {
            var regions = Enumerable.Range(0, 24).Select(i => Region("c" + i, "10.2." + i + ".1")).ToList();
            using var stop = new CancellationTokenSource();
            int echoes = 0, afterStop = 0;
            var stopped = false;
            var progress = new List<int>();
            var task = RegionTest.All(regions, ip =>
            {
                if (Volatile.Read(ref stopped)) Interlocked.Increment(ref afterStop);
                if (Interlocked.Increment(ref echoes) == 200) { Volatile.Write(ref stopped, true); stop.Cancel(); }
                return 30;
            }, stop.Token, new SyncProgress(progress), gapMs: 1);
            var done = task.Wait(TimeSpan.FromSeconds(20));
            var res = done ? task.Result : new();
            check("Test the connection: cancelar acaba logo e devolve só as regiões terminadas", done && res.Count < regions.Count && res.Values.All(v => v.Sent == 20), $"{res.Count} de {regions.Count}");
            check("Test the connection: depois de cancelar não sai mais nenhum eco (só os que já iam a caminho, no máximo 8)", afterStop <= 8, $"{afterStop}");
            check("Test the connection: o progresso conta as regiões terminadas", progress.Count == res.Count, $"{progress.Count} / {res.Count}");
        }

        // ---- na página: a linha e o mostrador, nada novo guardado nem enviado
        {
            var tested = new RegionItem { Info = Region("fra", "10.0.0.1"), PingMs = 22 };
            var silent = new RegionItem { Info = Region("gum", "10.0.0.2"), PingMs = 180 };
            var off = new RegionItem { Info = Region("lhr", "10.0.0.3"), PingMs = 40, Allowed = false };
            MainWindow.ShowQuality(new[] { tested, silent, off }, new Dictionary<string, RegionQuality> { ["fra"] = saw, ["gum"] = none });
            check("Test the connection: a média passa a ser o ping da região; sem resposta diz no answer; as não testadas ficam como estavam",
                tested.PingMs == 25 && tested.Tested && tested.QualityWord == "good" && silent.PingMs == -1 && silent.PingText == "no answer" && silent.QualityWord == "no answer"
                && off.PingMs == 40 && !off.Tested, $"{tested.PingMs} {silent.PingMs} {off.PingMs}");
            check("Test the connection: verde, âmbar e vermelho para boa, razoável e fraca", RegionItem.QualityTone(steady) == "Good" && RegionItem.QualityTone(one) == "Warn" && RegionItem.QualityTone(four) == "Bad", "");
            check("Test the connection: o botão diz Test the connection e, a correr, Stop the test", MainWindow.TestButtonText(false) == "Test the connection" && MainWindow.TestButtonText(true) == "Stop the test", "");
            var at = DateTime.Now.AddMinutes(-2);
            check("Test the connection: a linha da fonte diz que está a testar, e depois que é ICMP e não o ping do jogo",
                MainWindow.TestSourceText(true, 3, 8, default, default) == " · testing 3 of 8…"
                && MainWindow.TestSourceText(false, 0, 0, at, at)!.EndsWith("(estimated ping, not the game's own ping)")
                && MainWindow.TestSourceText(false, 0, 0, at, at.AddMinutes(1)) == null && MainWindow.TestSourceText(false, 0, 0, default, at) == null, MainWindow.TestSourceText(false, 0, 0, at, at) ?? "");

            var page = Src("Views", "MainWindow.RegionTest.cs");
            var xaml = Src("MainWindow.xaml");
            check("Test the connection: sai pelo mesmo caminho que o ping (IcmpSendEcho2Ex com o IP de origem da ligação do jogo)",
                page.Contains("var local = PingVia?.LocalIp;") && page.Contains("ip => Regions.PingFrom(ip, local)") && Src("Core", "Network", "Regions.cs").Contains("IcmpSendEcho2Ex(h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, Addr(sourceIp)"), "");
            check("Test the connection: com a proteção ligada e sem telemóvel não mede e diz o mesmo que o ping", page.Contains("if (local == null) { Toast(NoPingPathText, false);")
                && Src("Views", "MainWindow.Regions.cs").Contains("if (!quiet) Toast(NoPingPathText, false);"), "");
            check("Test the connection: só as regiões permitidas", page.Contains("state.Rows.Where(r => r.Allowed)"), "");
            check("Test the connection: não corre sozinho: só o botão o começa, e o mesmo botão pára-o",
                Regex.Matches(string.Concat(Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)).Select(File.ReadAllText)), @"\bTestRegions\(").Count == 2
                && page.Contains("if (state.Testing) { state.TestStop?.Cancel(); return; }") && xaml.Contains("Click=\"RegionsTest_Click\""), "");
            check("Test the connection: nada vai para o disco nem para as estatísticas", !page.Contains("SaveSettings") && !page.Contains("Telemetry.") && !Src("Core", "Network", "RegionQuality.cs").Contains("Telemetry")
                && typeof(Settings).GetProperties().All(p => p.PropertyType != typeof(RegionQuality)) && typeof(RegionSettings).GetProperties().All(p => p.PropertyType != typeof(RegionQuality))
                && typeof(RegionItem).GetProperty(nameof(RegionItem.Quality)) != null, "");
            check("Test the connection: nos três jogos: o botão testa o jogo da página, um teste de cada vez", page.Contains("var state = _regionGame;") && page.Contains("_regionGames.Any(g => g.Testing)"), "");
            check("Test the connection: na linha, no lugar da barra, e no mostrador junto ao ping; nenhum bloco de texto novo",
                xaml.Contains("<Run Text=\"{Binding QualityWord, Mode=OneWay}\"") && xaml.Contains("<DataTrigger Binding=\"{Binding Tested}\" Value=\"True\">")
                && Src("Views", "RegionDial.cs").Contains("if (r.Quality != null)") && Src("Views", "RegionDial.cs").Contains("nameof(RegionItem.Quality)"), "");
            // Os números de outro caminho ficam na página marcados como antigos (já não saem), e o Closest 3 não os usa
            check("Test the connection: um teste noutro caminho (proteção ligada ou desligada) fica marcado como antigo e o Closest 3 não o usa", Src("Views", "MainWindow.Regions.cs") is var rg
                && !rg.Contains("r.PingMs = -2; r.Quality = null;") && rg.Contains("StaleText(RoundStale(state))")
                && rg.Contains("bool RoundStale(RegionGameState s) => PingsStale(AnyMeasured(s), s.PingedHome, PingedOnHome) ||") && rg.Contains("if (Stale()) { Toast("), "");
            var keys = new[] { "Test the connection", "Stop the test", "good", "fair", "weak", "no answer", " · testing {0} of {1}…", " · tested {0}{1} (estimated ping, not the game's own ping)",
                "Test stopped: {0} of {1} regions tested.", "No answer to the ICMP echoes. Some relays don't answer them, so this doesn't mean the region is bad.",
                "Average {0} ms · jitter {1} ms · {2}% loss, over {3} ICMP echoes. Not the game's own ping." };
            check("Test the connection: os textos novos estão nas 4 línguas", Langs.All(c => Loc.Load(c) is var t && keys.All(t.ContainsKey)), "");
        }
    }

    /// <summary>Progress sem contexto: conta já, na thread que reporta.</summary>
    sealed class SyncProgress(List<int> into) : IProgress<int>
    {
        public void Report(int value) { lock (into) into.Add(value); }
    }
}
