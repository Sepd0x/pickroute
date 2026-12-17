using System.Diagnostics;
using System.IO;
using SRT;
using SRT.Core;

// Change IP com o cabo USB a cair e a voltar. Depois de o cabo voltar, o Windows via outra vez a placa do telemóvel e o telemóvel
// dizia que o tethering estava ligado (sys.usb.state com rndis), mas nada passava por ela: o TurnOnTethering dizia "already on" e não
// pedia nada, e cada tentativa esperava 50 s + 30 s pela rede até acabar sem IP. O Cancel não aparecia num Change IP sozinho
// (e numa troca com rejoin só parava depois da troca inteira). As tentativas correm aqui num mundo falso (o telemóvel, o Windows e o
// relógio), com o cabo a sair e a voltar a meio de cada passo e o Cancel em cada passo.
static class TrocaIpCaboTests
{
    /// <summary>O telemóvel, a placa no Windows e o relógio, em segundos que não passam de verdade.</summary>
    sealed class Mundo
    {
        public double T;
        public bool Cabo = true, AdbVe = true, Placa = true, Rndis = true, Partilha = true, Dados = true;
        public bool AviaoTiraTether;   // alguns telemóveis desligam o tethering por USB em modo de avião
        public bool Antigo;            // o TurnOnTethering de antes: "already on" sempre que o Windows vê a placa
        public readonly List<(double At, Action<Mundo> Do)> Eventos = new();
        public readonly CancellationTokenSource Cts = new();
        public double? CancelarEm, CanceladoEm;
        public string CancelarNoPasso;
        public int OpsDepoisDoCancel;
        public readonly List<string> Passos = new(), Log = new();
        int _ip = 10;
        public string Ip => Cabo && Placa && Partilha && Dados ? $"203.0.113.{_ip}" : null;

        public static void TiraCabo(Mundo m) { m.Cabo = m.AdbVe = m.Placa = m.Partilha = false; }
        /// <summary>O cabo volta: o adb e a placa voltam (o telemóvel ficou em modo rndis), mas nada passa por ela.</summary>
        public static void PoeCabo(Mundo m) { m.Cabo = m.AdbVe = true; m.Placa = m.Rndis; }

        void Avanca(double s)
        {
            var fim = T + s;
            while (T < fim)
            {
                T = Math.Min(fim, T + 0.5);
                foreach (var e in Eventos.Where(e => e.At <= T).ToList()) { Eventos.Remove(e); e.Do(this); }
                if (CancelarEm is double c && T >= c) Cancela();
            }
        }

        void Cancela() { if (Cts.IsCancellationRequested) return; Cts.Cancel(); CanceladoEm = T; }

        void Op(string nome)
        {
            Passos.Add(nome);
            if (Cts.IsCancellationRequested) OpsDepoisDoCancel++;
            if (CancelarNoPasso == nome) { CancelarNoPasso = null; CancelarEm = T + 1; }
        }

        Task<(string, Adb.Method)> Cycle(Adb.Method how, CancellationToken ct)
        {
            Op("cycle");
            if (!AdbVe) return Task.FromResult<(string, Adb.Method)>((SRT.Core.Adb.Gone, how));
            Dados = false;
            if (how == SRT.Core.Adb.Method.Airplane && AviaoTiraTether) { Rndis = Placa = Partilha = false; }
            for (var i = 0; i < 8 && !ct.IsCancellationRequested; i++) Avanca(0.5);   // 4 s desligado; o Cancel corta
            // o "on" tenta durante uns 20 s enquanto o adb não volta; cancelado e sem telemóvel, só mais uma vez (Adb.Cycle)
            for (var i = 0; i < 4 && !AdbVe && !(ct.IsCancellationRequested && i > 0); i++) Avanca(5);
            if (!AdbVe) return Task.FromResult<(string, Adb.Method)>(("Turned data off but could not turn it back on: error: device offline (turn it on manually on the phone)", how));
            Dados = true;
            _ip++;
            return Task.FromResult<(string, Adb.Method)>((null, how));
        }

        Task<string> WaitIp(TimeSpan max, CancellationToken ct)
        {
            Op("wait");
            var t0 = T;
            Avanca(2.5);
            while (T - t0 < max.TotalSeconds && !ct.IsCancellationRequested)
            {
                if (Ip is string ip) return Task.FromResult(ip);
                Avanca(2);
            }
            return Task.FromResult<string>(null);
        }

        /// <summary>O TurnOnTethering: a mesma decisão (Adb.TetherAsk), o telemóvel e o Windows do mundo.</summary>
        Task<bool> Tether(bool again, CancellationToken ct)
        {
            Op("tether");
            var step = SRT.Core.Adb.TetherAsk(Placa, Placa && AdbVe && Rndis, !Antigo && again);
            if (step == SRT.Core.Adb.TetherStep.AlreadyOn) { Log.Add("USB tethering is already on"); return Task.FromResult(true); }
            if (!AdbVe) return Task.FromResult(false);
            Avanca(step == SRT.Core.Adb.TetherStep.Reset ? 4 : 2);
            if (ct.IsCancellationRequested || !Cabo) { if (!Cabo) for (var i = 0; i < 30 && !ct.IsCancellationRequested; i++) Avanca(1); return Task.FromResult(false); }
            var mudou = step == SRT.Core.Adb.TetherStep.Reset || !Rndis;
            Rndis = true;
            Placa = true;
            if (mudou) Partilha = true;   // pedir o mesmo modo outra vez não muda nada no telemóvel
            Log.Add(step == SRT.Core.Adb.TetherStep.Reset ? "USB tethering off and on" : "USB tethering request");
            return Task.FromResult(true);
        }

        Task<LinkQuality> Measure(string ip, int attempt, int of, CancellationToken ct)
        {
            Op("measure");
            Avanca(3);   // os primeiros segundos depois de os dados voltarem
            var sent = 0;
            for (; sent < 10 && !ct.IsCancellationRequested; sent++) Avanca(1);   // Quality.Measure: um ping de cada vez, o Cancel para
            return Task.FromResult(new LinkQuality(sent, 0, 40, 5, "4G"));
        }

        public async Task<IpChangeRun.Result> Corre(Adb.Method method = Adb.Method.MobileData, bool stale = false, bool goodLink = false, string first = "203.0.113.10")
        {
            var ops = new IpChangeRun.Ops { Cycle = Cycle, WaitIp = WaitIp, Tether = Tether, Measure = Measure, Info = Log.Add, Progress = _ => { } };
            return await IpChangeRun.Run(new(method, 3, 4, false, first, [], false, goodLink, stale), ops, Cts.Token);
        }
    }

    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static async Task Run(Action<string, bool, string> check)
    {
        // ---- A causa: o cabo caiu e voltou antes da troca, com a placa lá e nada a passar
        {
            var antes = new Mundo { Antigo = true, Partilha = false };
            var r = await antes.Corre(Adb.Method.Airplane);
            check("Troca com cabo: antes, o tethering 'already on' três vezes e a troca acaba sem IP (o que o Log mostrou)",
                r.Got == null && r.Tries == 3 && antes.Log.Count(l => l.Contains("already on")) == 3, $"ip {r.Got}, tentativas {r.Tries}, {antes.T:0} s");
            var depois = new Mundo { Partilha = false };
            var r2 = await depois.Corre(Adb.Method.Airplane);
            check("Troca com cabo: agora o tethering é desligado e ligado e a troca acaba com IP novo na 1.ª tentativa",
                r2.Got == "203.0.113.11" && r2.Tries == 1 && depois.Log.Contains("USB tethering off and on"), $"ip {r2.Got}, tentativas {r2.Tries}, {depois.T:0} s");
            var dados = new Mundo { Partilha = false };
            var r3 = await dados.Corre(Adb.Method.MobileData);
            check("Troca com cabo: com dados desligados e ligados (sem avião) também volta (antes nem pedia o tethering)",
                r3.Got != null && r3.Tries == 1, $"ip {r3.Got}, tentativas {r3.Tries}");
            var logo = new Mundo { Partilha = false };
            var r4 = await logo.Corre(stale: true);
            check("Troca com cabo: começada depois da queda sem resposta, desliga e liga o tethering primeiro e não espera 50 s",
                r4.Got != null && logo.Passos.First() == "tether" && logo.Passos.Count(p => p == "wait") == 1 && logo.T < 15, $"{string.Join(",", logo.Passos)} em {logo.T:0} s");
        }

        // ---- O cabo a sair e a voltar a meio de cada passo
        foreach (var (passo, sai, volta) in new[] { ("dados desligados", 1.0, 3.0), ("à espera da rede", 5.0, 12.0), ("o regresso dos dados (adb fora 8 s)", 3.5, 11.5) })
        {
            var m = new Mundo();
            m.Eventos.Add((sai, Mundo.TiraCabo));
            m.Eventos.Add((volta, Mundo.PoeCabo));
            var r = await m.Corre();
            check($"Troca com cabo: a cair e a voltar durante {passo}, a troca retoma e acaba com IP novo",
                r.Error == null && r.Got != null && r.Got != "203.0.113.10" && !r.Cancelled, $"ip {r.Got}, erro {r.Error}, {string.Join(",", m.Passos)}");
        }
        {
            var m = new Mundo();
            m.Eventos.Add((5.0, Mundo.TiraCabo));   // à espera da rede, e não volta
            var r = await m.Corre();
            check("Troca com cabo: o cabo sai e não volta, a troca acaba limpa (o telemóvel não está ligado), sem ficar presa",
                r.Error == Adb.Gone && r.Got == null && m.T < 200, $"erro {r.Error}, {m.T:0} s, {string.Join(",", m.Passos)}");
        }
        {
            var m = new Mundo { AviaoTiraTether = true };
            var r = await m.Corre(Adb.Method.Airplane);
            check("Troca com cabo: um telemóvel que tira o tethering em modo de avião continua a ser pedido como antes",
                r.Got != null && m.Log.Contains("USB tethering request") && !m.Log.Contains("USB tethering off and on"), string.Join(" | ", m.Log));
        }
        {
            var m = new Mundo();
            var r = await m.Corre();
            check("Troca com cabo: sem queda nenhuma, a troca é a de sempre (dados, espera, IP) sem mexer no tethering",
                r.Got == "203.0.113.11" && string.Join(",", m.Passos) == "cycle,wait", string.Join(",", m.Passos));
        }

        // ---- O Cancel em cada passo: sai logo, com os dados do telemóvel ligados, e nada mais começa
        foreach (var (passo, nome, stale, good) in new[] { ("dados desligados", "cycle", false, false), ("à espera da rede", "wait", false, false),
                     ("a pedir o tethering", "tether", true, false), ("a medir a ligação nova", "measure", false, true) })
        {
            var m = new Mundo { CancelarNoPasso = nome, Partilha = !stale };
            var r = await m.Corre(stale: stale, goodLink: good);
            var demora = m.T - (m.CanceladoEm ?? double.MaxValue);
            check($"Troca com cabo: Cancel {passo} sai logo, com os dados ligados e sem começar mais nada",
                r.Cancelled && m.Dados && m.OpsDepoisDoCancel == 0 && demora <= 3, $"cancelado {r.Cancelled}, dados {m.Dados}, ops depois {m.OpsDepoisDoCancel}, {demora:0.0} s depois");
        }
        {
            // O caso do Log: o cabo caiu e voltou, cada tentativa espera a rede; o Cancel a meio da 2.ª espera sai já
            var m = new Mundo { Antigo = true, Partilha = false, CancelarEm = 100 };
            var r = await m.Corre(Adb.Method.Airplane);
            check("Troca com cabo: no caso do Log (a esperar a rede ao fim de 100 s), o Cancel sai em menos de 3 s",
                r.Cancelled && m.T - m.CanceladoEm < 3 && m.OpsDepoisDoCancel == 0, $"{m.T - m.CanceladoEm:0.0} s depois");
        }
        {
            var m = new Mundo { CancelarEm = 2 };
            m.Eventos.Add((1.0, Mundo.TiraCabo));   // cabo fora com os dados desligados, e o Cancel
            var r = await m.Corre();
            check("Troca com cabo: Cancel com o cabo fora e os dados desligados não espera 20 s e diz para ligar os dados à mão",
                r.Cancelled && r.Error?.Contains("turn it on manually") == true && m.T - m.CanceladoEm <= 6, $"{r.Error}, {m.T - m.CanceladoEm:0.0} s depois");
        }
        {
            var m = new Mundo();
            m.Cts.Cancel();
            var r = await m.Corre(stale: true);
            check("Troca com cabo: cancelada antes de começar não manda nada ao telemóvel", r.Cancelled && m.Passos.Count == 0, string.Join(",", m.Passos));
        }
        check("Troca com cabo: um IP novo que chegou com o Cancel conta como trocado; sem IP novo, acaba como cancelada",
            !MainWindow.ChangeStopped(true, "203.0.113.20", "203.0.113.10") && MainWindow.ChangeStopped(true, null, "203.0.113.10")
            && MainWindow.ChangeStopped(true, "203.0.113.10", "203.0.113.10") && !MainWindow.ChangeStopped(false, null, "203.0.113.10"), "");

        // ---- O Cancel aparece
        check("Troca com cabo: antes, num Change IP sozinho o Cancel não aparecia", MainWindow.CancelFor(true, false, true, false, false) == MainWindow.CancelKind.None, "");
        check("Troca com cabo: agora o Cancel de um Change IP sozinho para já",
            MainWindow.CancelWhile(true, false, true, false, false, false, false) == MainWindow.CancelKind.Now, "");
        check("Troca com cabo: no Change IP & rejoin, o Cancel durante a troca de IP para já (antes esperava a troca inteira)",
            MainWindow.CancelWhile(true, false, true, false, true, false, false) == MainWindow.CancelKind.Now
            && MainWindow.CancelWhile(true, false, true, false, true, false, true) == MainWindow.CancelKind.Now, "");
        check("Troca com cabo: o login de uma troca de conta continua a acabar o passo primeiro",
            MainWindow.CancelWhile(true, false, false, true, true, false, false) == MainWindow.CancelKind.AfterStep
            && MainWindow.CancelWhile(true, false, false, true, true, false, true) == MainWindow.CancelKind.None, "");
        check("Troca com cabo: sem comando, ou já cancelado, o Cancel não aparece",
            MainWindow.CancelWhile(false, false, true, false, false, false, false) == MainWindow.CancelKind.None
            && MainWindow.CancelWhile(true, false, true, false, false, true, false) == MainWindow.CancelKind.None, "");
        check("Troca com cabo: à espera (sem troca de IP) continua igual",
            MainWindow.CancelWhile(true, true, false, false, false, false, false) == MainWindow.CancelKind.Now
            && MainWindow.CancelWhile(true, false, false, false, false, false, false) == MainWindow.CancelKind.None, "");

        // ---- O pedido do tethering
        check("Troca com cabo: o Windows vê o telemóvel e ele diz que partilha, sem nada a falhar, não se pede outra vez",
            Adb.TetherAsk(true, true, false) == Adb.TetherStep.AlreadyOn, "");
        check("Troca com cabo: o Windows vê o telemóvel e ele diz que partilha, mas nada passa: desliga e liga",
            Adb.TetherAsk(true, true, true) == Adb.TetherStep.Reset, "");
        check("Troca com cabo: o Windows não vê o telemóvel, ou ele diz que não partilha: pede como antes",
            Adb.TetherAsk(false, false, true) == Adb.TetherStep.Ask && Adb.TetherAsk(true, false, true) == Adb.TetherStep.Ask && Adb.TetherAsk(false, false, false) == Adb.TetherStep.Ask, "");
        {
            var sent = new List<string>();
            var waits = 0;
            var r = await Adb.ResetUsbTether("adb", "R58TESTE01", c => { sent.Add(c); return Task.FromResult(new ProcResult(0, "")); }, _ => { waits++; return Task.CompletedTask; });
            check("Troca com cabo: desligar e ligar o tethering manda carregar só e depois rndis",
                r.Ok && string.Join(" | ", sent) == "svc usb setFunctions | svc usb setFunctions rndis" && waits == 1, string.Join(" | ", sent));
            sent.Clear();
            var falhas = 2;
            r = await Adb.ResetUsbTether("adb", "R58TESTE01", c => { sent.Add(c); return Task.FromResult(c.EndsWith("rndis") && falhas-- > 0 ? new ProcResult(1, "error: device offline") : new ProcResult(0, "")); }, _ => Task.CompletedTask);
            check("Troca com cabo: o adb cai ao mudar o modo USB e o rndis volta a ser mandado até passar",
                r.Ok && sent.Count(c => c.EndsWith("rndis")) == 3, string.Join(" | ", sent));
            sent.Clear();
            r = await Adb.ResetUsbTether("adb", "R58TESTE01", c => { sent.Add(c); return Task.FromResult(new ProcResult(1, "error: device 'R58TESTE01' not found")); }, _ => Task.CompletedTask);
            check("Troca com cabo: sem telemóvel, desligar e ligar o tethering não manda mais nada", !r.Ok && sent.Count == 1, string.Join(" | ", sent));
            sent.Clear();
            r = await Adb.ResetUsbTether("adb", null, c => { sent.Add(c); return Task.FromResult(new ProcResult(0, "")); }, _ => Task.CompletedTask);
            check("Troca com cabo: sem número de série não manda nada", !r.Ok && sent.Count == 0, "");
        }

        // ---- O Adb.Cycle de verdade com o Cancel
        {
            var sent = new List<string>();
            using var cts = new CancellationTokenSource(200);
            var sw = Stopwatch.StartNew();
            var (err, _) = await Adb.Cycle("adb", "R58TESTE01", Adb.Method.MobileData, 30, shell: c => { sent.Add(c); return Task.FromResult(new ProcResult(0, "")); }, ct: cts.Token);
            check("Troca com cabo: Cancel com os dados desligados corta os 30 s e liga os dados logo",
                err == null && sw.Elapsed.TotalSeconds < 3 && string.Join(" | ", sent) == "svc data disable | svc data enable" && Adb.PendingOn == null, $"{sw.Elapsed.TotalSeconds:0.0} s: {string.Join(" | ", sent)}");
        }
        {
            var sent = new List<string>();
            using var cts = new CancellationTokenSource(100);
            var sw = Stopwatch.StartNew();
            var (err, _) = await Adb.Cycle("adb", "R58TESTE01", Adb.Method.MobileData, 30, shell: c =>
            {
                sent.Add(c);
                return Task.FromResult(c.EndsWith("enable") ? new ProcResult(1, "error: device 'R58TESTE01' not found") : new ProcResult(0, ""));
            }, ct: cts.Token);
            check("Troca com cabo: Cancel com o cabo fora tenta ligar os dados só mais uma vez (não 20 s) e diz que ficaram desligados",
                err?.StartsWith("Turned data off but could not turn it back on") == true && sent.Count(c => c.EndsWith("enable")) == 2 && sw.Elapsed.TotalSeconds < 8,
                $"{sw.Elapsed.TotalSeconds:0.0} s: {string.Join(" | ", sent)}");
        }

        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var sw = Stopwatch.StartNew();
            var q = await Quality.Measure("192.0.2.1", "4G", count: 10, ct: cts.Token);
            check("Troca com cabo: a medida da ligação nova para com o Cancel em vez de acabar os 10 pings", q.Sent == 0 && sw.Elapsed.TotalSeconds < 1, $"{q.Sent} pings, {sw.Elapsed.TotalSeconds:0.0} s");
        }

        // ---- Fora de uma troca: sem resposta depois de uma queda, o tethering é desligado e ligado uma vez
        check("Troca com cabo: sem resposta há 30 s depois de uma queda, desliga e liga o tethering",
            MainWindow.TetherAgainWhenNoAnswer(true, false, false), "");
        check("Troca com cabo: sem queda, no hotspot ou com um comando a correr, não mexe no tethering",
            !MainWindow.TetherAgainWhenNoAnswer(false, false, false) && !MainWindow.TetherAgainWhenNoAnswer(true, true, false) && !MainWindow.TetherAgainWhenNoAnswer(true, false, true), "");
        check("Troca com cabo: o Change IP começa por desligar e ligar o tethering só depois de uma queda sem resposta, fora do hotspot",
            MainWindow.TetherStale(true, true, false) && !MainWindow.TetherStale(true, false, false) && !MainWindow.TetherStale(false, true, false) && !MainWindow.TetherStale(true, true, true), "");

        // ---- A janela usa isto
        var phone = Src("Views", "MainWindow.Phone.cs");
        var prot = Src("Views", "MainWindow.Protection.cs");
        check("Troca com cabo: o Change IP corre as tentativas com o token do comando e o tethering pedido de novo",
            phone.Contains("var ct = _commandCts?.Token ?? CancellationToken.None;") && phone.Contains("await IpChangeRun.Run(")
            && phone.Contains("TetherAt = TetherForChangeIp,") && phone.Contains("return (await TurnOnTethering(ShowProgress, reset, c)).Adapter != null;"), "");
        check("Troca com cabo: o Cancel mostra-se ao começar e ao acabar a troca",
            phone.Contains("_changingIp = true;\n        ShowCancel();") && phone.Contains("_changingIp = false;\n            ShowCancel();"), "");
        check("Troca com cabo: a queda marca-se no relatório e a resposta do IP limpa-a",
            prot.Contains("if (rep.Candidate == null && _last?.Candidate != null) _droppedSinceAnswer = true;") && prot.Contains("if (e != null) _droppedSinceAnswer = false;"), "");
        check("Troca com cabo: sem resposta depois da queda, a proteção desliga e liga o tethering",
            prot.Contains("await Tethering(() => TurnOnTethering(null, nothingThrough: true))"), "");
    }
}
