#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using SRT;
using SRT.Core;

// Atualizações e páginas desligadas, um teste por correção: a procura pelo Worker com o corpo lento cai no GitHub; uma data no
// futuro não prende a procura automática; a Servers desligada não pergunta nada aos servidores; a Configs desligada não copia nada
// e a fila espera; sair da Regions para o teste da ligação; as portas esperam pelo telemóvel encontrado ao arrancar (fica como está,
// e o teste prova a razão); o Copy diagnostics tapa a pasta do utilizador.
// Os cenários com a janela usam-na sem o construtor (que arrancaria o adb, a rede e a Firewall deste PC), como os outros testes da janela.
static class AtualizacaoPaginasTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static MainWindow Window(Settings s) { var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); Set(w, "_s", s); return w; }
    static void Set(object o, string name, object? v) => o.GetType().GetField(name, Inst)!.SetValue(o, v);
    static object? Get(object o, string name) => o.GetType().GetField(name, Inst)!.GetValue(o);
    static object? Call(object o, string name, params object?[] a) => o.GetType().GetMethod(name, Inst)!.Invoke(o, a);

    public static void Run(Action<string, bool, string> check)
    {
        SlowWorker(check).GetAwaiter().GetResult();
        Clock(check);
        Exception? error = null;
        var t = new Thread(() => { try { Window(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Atualizações e páginas: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
    }

    // ---------------- O corpo lento do Worker
    sealed class SlowBody(TimeSpan wait) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            await Task.Delay(wait, token);
            await stream.WriteAsync(Encoding.UTF8.GetBytes("{\"stable\":\"v99.0.0\",\"test\":null}"), token);
        }
    }

    sealed class SlowWorkerHandler(TimeSpan wait) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = new SlowBody(wait);
            body.Headers.ContentType = new("application/json");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
        }
    }

    static async Task SlowWorker(Action<string, bool, string> check)
    {
        var was = Updater.WorkerLimit;
        Updater.WorkerLimit = TimeSpan.FromMilliseconds(300);
        try
        {
            var now = DateTime.Now;
            var calls = 0;
            Task<Updater.Release> Github(bool test, CancellationToken ct) { calls++; return Task.FromResult(Updater.FromTag("v98.0.0")); }
            using var outer = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var started = DateTime.UtcNow;
            using var slow = new SlowWorkerHandler(TimeSpan.FromSeconds(3));
            var r = await Updater.Check(false, false, true, now.AddDays(-1), now, "1.1.0", "https://worker.invalid", slow, Github, outer.Token);
            check("O corpo do Worker tem o seu prazo e a procura cai no GitHub enquanto há tempo", !r.Worker && calls == 1 && r.Release?.Version == "98.0.0"
                && DateTime.UtcNow - started < TimeSpan.FromSeconds(2.5), $"{r.Worker} {calls} {(DateTime.UtcNow - started).TotalMilliseconds:0} ms");
            calls = 0;
            using var quick = new SlowWorkerHandler(TimeSpan.FromMilliseconds(20));
            var ok = await Updater.Check(false, false, true, now.AddDays(-1), now, "1.1.0", "https://worker.invalid", quick, Github, outer.Token);
            check("Um corpo dentro do prazo continua a ser a resposta do Worker", ok.Worker && calls == 0 && ok.Release?.Version == "99.0.0", "");
            using var gone = new CancellationTokenSource();
            gone.Cancel();
            var cancelled = false;
            try { await Updater.Check(false, false, true, now.AddDays(-1), now, "1.1.0", "https://worker.invalid", slow, Github, gone.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            check("Quem cancela de fora continua a cancelar (nada ao GitHub)", cancelled && calls == 0, "");
        }
        finally { Updater.WorkerLimit = was; }
        var upd = Src("Core", "Updater.cs");
        check("O prazo cobre cabeçalhos e corpo, e a procura toda tem tempo para o GitHub depois do Worker",
            upd.Contains("limit.CancelAfter(WorkerLimit);") && upd.Contains("await resp.Content.ReadAsStreamAsync(limit.Token).WaitAsync(limit.Token)") && upd.Contains("await CopyWithIdle(src, ms, WorkerLimit, 4096, null, limit.Token)")
            && Src("Views", "MainWindow.Update.cs").Contains("new CancellationTokenSource(50000)"), "");
    }

    // ---------------- O relógio que andou para trás
    static void Clock(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0);
        check("Uma última procura no futuro conta como vencida", MainWindow.AutoCheckDue(now.AddDays(3), default, now), "");
        check("24 h depois sim, 2 h depois não", MainWindow.AutoCheckDue(now.AddHours(-25), default, now) && !MainWindow.AutoCheckDue(now.AddHours(-2), default, now)
            && MainWindow.AutoCheckDue(null, default, now), "");
        check("A hora de espera depois de uma falha conta, mas não mais do que uma hora", !MainWindow.AutoCheckDue(null, now.AddMinutes(40), now)
            && MainWindow.AutoCheckDue(null, now.AddDays(2), now), "");
        // 1.2.4: uma versão que sai 4 h depois da última procura só era vista 24 h depois dela, mesmo com a app reaberta (13 dez.: a
        // 1.2.3 saiu às 19:37 e um PC que procurou às 15:26 só a via no dia seguinte às 15:26). Ao arrancar chega 12 h
        check("Ao arrancar procura 12 h depois da última, e não antes", MainWindow.StartCheckDue(true, now.AddHours(-13), default, now)
            && !MainWindow.StartCheckDue(true, now.AddHours(-11), default, now) && MainWindow.StartCheckDue(true, null, default, now), "");
        check("Fora do arranque (o temporizador) continuam as 24 h", !MainWindow.StartCheckDue(false, now.AddHours(-13), default, now)
            && !MainWindow.AutoCheckDue(now.AddHours(-13), default, now), "");
        check("Ao arrancar, a hora de espera depois de uma falha e o relógio para trás contam como antes", !MainWindow.StartCheckDue(true, now.AddHours(-13), now.AddMinutes(40), now)
            && MainWindow.StartCheckDue(true, now.AddDays(3), default, now), "");
        // Uma decisão só (CheckDue) para o arranque, o temporizador e o Check now
        MainWindow.CheckKind Due(DateTime? last, bool atStart, bool force = false, DateTime? daily = null) =>
            MainWindow.CheckDue(new Settings { LastUpdateCheck = last, LastDailyCheck = daily }, force, atStart, default, now);
        static bool Early(MainWindow.CheckKind k) => k is MainWindow.CheckKind.Early or MainWindow.CheckKind.EarlyUncounted;
        check("A procura antecipada só acontece ao arrancar, entre as 12 e as 24 h",
            Early(Due(now.AddHours(-13), true)) && Due(now.AddHours(-25), true) == MainWindow.CheckKind.Daily
            && Due(now.AddHours(-13), true, force: true) == MainWindow.CheckKind.ByHand
            && Due(now.AddHours(-13), false) == MainWindow.CheckKind.NotDue && Due(now.AddHours(-11), true) == MainWindow.CheckKind.NotDue, "");
        // A antecipada das 14:00 (que foi ao GitHub) empurrava a diária: contada no dia D às 01:00, no D+1 às 01:30 não contava (nem
        // trazia a config do projeto) até às 14:00. A diária conta 24 h a partir da última diária; num settings.json de antes, da última procura
        check("A diária conta a partir da última diária: a antecipada não a empurra",
            Due(now.AddHours(-11.5), false, daily: now.AddHours(-24.5)) == MainWindow.CheckKind.Daily
            && Due(now.AddHours(-11.5), false, daily: now.AddHours(-23)) == MainWindow.CheckKind.NotDue
            && Due(now.AddHours(-25), false) == MainWindow.CheckKind.Daily && Due(now.AddHours(-23), false) == MainWindow.CheckKind.NotDue, "");
        var a = new Settings { CheckUpdates = true, LastUpdateCheck = now.AddHours(-13), LastDailyCheck = now.AddHours(-20) };
        MainWindow.TakeCheck(a, false, new Updater.CheckResult(null, false) { NotDaily = true }, now);
        var b = new Settings { CheckUpdates = true, LastUpdateCheck = now.AddHours(-13) };
        MainWindow.TakeCheck(b, false, new Updater.CheckResult(null, false) { NotDaily = true }, now);
        var c = new Settings { CheckUpdates = true, LastUpdateCheck = now.AddHours(-13), LastDailyCheck = now.AddHours(-20) };
        MainWindow.TakeCheck(c, false, new Updater.CheckResult(null, true), now);
        check("A procura à mão e a antecipada que foram ao GitHub não mexem na diária (num settings.json de antes fica a última procura); as outras movem-na",
            a.LastDailyCheck == now.AddHours(-20) && a.LastUpdateCheck == now && b.LastDailyCheck == now.AddHours(-13) && c.LastDailyCheck == now,
            $"{a.LastDailyCheck} {b.LastDailyCheck} {c.LastDailyCheck}");
        // Uma antecipada que falha (sem rede ainda, arranque com o Windows) fica só no Log: a linha do Check now dizia "Couldn't check" até à procura seguinte
        var failed = new MainWindow.UpdateCheckResult(MainWindow.UpdateOutcome.Failed, "no route");
        check("Uma antecipada que falha não vai para a linha do Check now; a diária e a de mão sim, e a antecipada que corre bem também",
            !MainWindow.ShowsOnCheckNow(MainWindow.CheckKind.Early, failed) && !MainWindow.ShowsOnCheckNow(MainWindow.CheckKind.EarlyUncounted, failed)
            && MainWindow.ShowsOnCheckNow(MainWindow.CheckKind.Daily, failed) && MainWindow.ShowsOnCheckNow(MainWindow.CheckKind.ByHand, failed)
            && MainWindow.ShowsOnCheckNow(MainWindow.CheckKind.Early, new(MainWindow.UpdateOutcome.Latest))
            && !MainWindow.ShowsOnCheckNow(MainWindow.CheckKind.Daily, new(MainWindow.UpdateOutcome.Skipped)), "");
        // O servidor conta no máximo uma procura por dia UTC e instalação: a antecipada no mesmo dia UTC vai ao GitHub (não conta);
        // num dia UTC novo conta (quem abre a app todos os dias um pouco mais cedo só contava dia sim, dia não)
        var noon = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        check("A antecipada no mesmo dia UTC não conta; num dia UTC novo conta",
            MainWindow.EarlyUncounted(true, noon.AddHours(-11.5), noon.AddMinutes(30)) && !Updater.ViaWorker(true, true, "https://w", noon.AddDays(-1), noon)
            && !MainWindow.EarlyUncounted(true, noon.AddHours(-13), noon) && !MainWindow.EarlyUncounted(false, noon.AddHours(-11.5), noon.AddMinutes(30))
            && !MainWindow.EarlyUncounted(true, null, noon), "");
        check("A semanal ao GitHub também (uma data no futuro vai ao GitHub, que a acerta)", !Updater.ViaWorker(false, true, "https://w", now.AddDays(3), now), "");
        var tick = Src("MainWindow.xaml.cs");
        var updW = Src("Views", "MainWindow.Update.cs");
        // 1.2.4: a regra passou para o CheckDue (a diária a partir da última diária); depois as esperas passaram para o CheckWaits (a
        // antecipada que falha tem a sua hora e repete-se): o teste pede o mesmo, que os dois usam a mesma decisão e as mesmas esperas
        check("O temporizador e a procura usam a mesma regra", tick.Contains("_waits.Due(_s, false, false, DateTime.Now) != CheckKind.NotDue")
            && updW.Contains("var kind = _waits.Due(_s, force, atStart, DateTime.Now);")
            && !updW.Contains("(DateTime.Now - t).TotalHours < 24"), "");
        check("Ao arrancar a app pede a procura de arranque, e a procura usa o tipo para perguntar, para as esperas e para a linha do Check now",
            tick.Contains("_ = CheckForUpdates(atStart: true);") && updW.Contains("res = await RunCheck(_s, kind, DateTime.Now, Updater.WorkerInUse, ct: cts.Token);")
            && updW.Contains("_waits.Done(kind, outcome.Outcome == UpdateOutcome.Failed, DateTime.Now);")
            && updW.Contains("if (ShowsOnCheckNow(kind, outcome)) _lastCheck = outcome;"), "");

        // A antecipada que falha ao arrancar (arranque com o Windows, sem rede ainda) perdia-se: o temporizador só fazia a diária, e a
        // hora de espera dela segurava a diária. Agora tem a sua hora e o temporizador repete-a; nunca segura a diária
        var t0 = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc).ToLocalTime();
        var w1 = new MainWindow.CheckWaits();
        var s1 = new Settings { LastUpdateCheck = t0.AddHours(-13), LastDailyCheck = t0.AddHours(-13) };
        var k1 = w1.Due(s1, false, true, t0);
        w1.Done(k1, true, t0);
        check("Uma antecipada que falha ao arrancar repete-se pelo temporizador depois da hora de espera, e não antes",
            Early(k1) && w1.Due(s1, false, false, t0.AddMinutes(30)) == MainWindow.CheckKind.NotDue && Early(w1.Due(s1, false, false, t0.AddMinutes(61))),
            $"{k1} {w1.Due(s1, false, false, t0.AddMinutes(61))}");
        w1.Done(MainWindow.CheckKind.Early, false, t0.AddMinutes(61));
        check("Depois de correr bem, o temporizador volta só à diária", w1.Due(s1, false, false, t0.AddHours(2)) == MainWindow.CheckKind.NotDue, "");
        var w2 = new MainWindow.CheckWaits();
        var s2 = new Settings { LastUpdateCheck = t0.AddHours(-23.5), LastDailyCheck = t0.AddHours(-23.5) };
        var k2 = w2.Due(s2, false, true, t0);
        w2.Done(k2, true, t0);
        check("A falha da antecipada não segura a diária: meia hora depois a diária vence e corre",
            Early(k2) && w2.Due(s2, false, false, t0.AddMinutes(31)) == MainWindow.CheckKind.Daily, $"{k2} {w2.Due(s2, false, false, t0.AddMinutes(31))}");
        var w3 = new MainWindow.CheckWaits();
        w3.Done(MainWindow.CheckKind.Daily, true, t0);
        check("A diária que falha espera a sua hora, como antes", w3.Due(new Settings(), false, false, t0.AddMinutes(30)) == MainWindow.CheckKind.NotDue
            && w3.Due(new Settings(), false, false, t0.AddMinutes(61)) == MainWindow.CheckKind.Daily && !w3.EarlyPending, "");

        // Instalação sem procura nenhuma (o Check for updates ligado depois): a procura à mão gravava só a última procura e a diária
        // esperava 24 h a partir dela; agora a diária fica por fazer
        var n1 = new Settings { CheckUpdates = true };
        MainWindow.TakeCheck(n1, false, new Updater.CheckResult(null, false) { NotDaily = true }, now);
        check("Sem procura nenhuma antes, a procura à mão não empurra a diária", MainWindow.CheckDue(n1, false, false, default, now.AddMinutes(1)) == MainWindow.CheckKind.Daily
            && n1.LastUpdateCheck == now, $"{n1.LastDailyCheck}");

        // Na mudança de hora, 24 h no relógio local são 23 h a sério: a diária corria duas vezes no mesmo dia UTC. As contas fazem-se em UTC
        var spring = Enumerable.Range(0, 366 * 24).Select(h => new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(h))
            .FirstOrDefault(u => TimeZoneInfo.Local.GetUtcOffset(u.AddHours(1)) > TimeZoneInfo.Local.GetUtcOffset(u));
        if (spring != default)
        {
            var before = spring.AddMinutes(-50).ToLocalTime();   // 50 minutes before the clocks go forward
            var dayLater = before.AddDays(1);                     // the same time on the clock the next day: 23 hours later in fact
            check("Na mudança de hora, a diária conta 24 h a sério e não 24 h do relógio", !MainWindow.AutoCheckDue(before, default, dayLater)
                && MainWindow.AutoCheckDue(before, default, dayLater.AddHours(1)), $"{before:o} {dayLater:o}");
        }
        else check("Na mudança de hora, a diária conta 24 h a sério e não 24 h do relógio (este fuso não muda a hora)", MainWindow.AutoCheckDue(now.AddHours(-24), default, now), "");
    }

    static void Window(Action<string, bool, string> check)
    {
        // ---------------- Servers desligada
        var off = new Settings { PartPhone = false, Mode = "home" };
        check("Com a Servers desligada não se pergunta nada aos servidores", !MainWindow.ServersAsked(off.Parts) && MainWindow.ServersAsked(new Settings().Parts), "");
        var w = Window(off);
        Set(w, "_querying", true);
        ((Task)Call(w, "QueryServers", true, true)!).GetAwaiter().GetResult();
        check("Nem fica uma ronda em espera para depois", (bool)Get(w, "_queryAgain")! == false, "");
        Set(w, "_querying", false);
        ((Task)Call(w, "QueryServers", true, false)!).GetAwaiter().GetResult();   // _servers e _last nem existem aqui: chegar lá rebentava
        check("E no modo de casa (onde o PhoneWork não segura) também não", true, "");

        // ---------------- Configs desligada: nada é copiado, a fila espera, as contas novas ficam só lembradas
        var root = Path.Combine(Path.GetTempPath(), "pickroute-aud-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "userdata"));
        var store = new Cs2ConfigStore(Path.Combine(root, "userdata"), Path.Combine(root, "configs"));
        var probes = 0;
        store.Cs2Running = () => { probes++; return true; };
        store.State.Pending.Add(new CfgJob { Target = "76561198000000001", SourceId = "76561198000000002" });
        store.State.Known = new() { "76561198000000001" };
        var cw = Window(new Settings { PartConfigs = false });
        Set(cw, "_cfg", store);
        Set(cw, "_steamIds", new List<string> { "76561198000000001", "76561198000000009" });
        Call(cw, "ConfigsAccountsLoaded");
        check("A Configs desligada não aplica a fila", probes == 0 && store.State.Pending.Count == 1, probes.ToString());
        check("Uma conta nova fica só lembrada (ligar a Configs depois não lhe copia nada como nova)", store.State.Known!.Contains("76561198000000009"), "");
        var cfg = Src("Views", "MainWindow.Configs.cs");
        check("Os quatro gatilhos param com a Configs desligada, e a fila entra quando ela volta",
            System.Text.RegularExpressions.Regex.Matches(cfg, @"if \(_demo \|\| !_s\.PartConfigs\) return;").Count == 3 && cfg.Contains("if (!off) FlushCfgQueue();")
            && Src("Views", "MainWindow.Parts.cs").Contains("if (part == AppPart.Configs)") && Src("Views", "MainWindow.Parts.cs").Contains("try { FlushCfgQueue(); }"), "");
        try { Directory.Delete(root, true); } catch { }

        // ---------------- Sair da Regions para o teste
        var stateType = typeof(MainWindow).GetNestedType("RegionGameState", BindingFlags.NonPublic)!;
        var state = Activator.CreateInstance(stateType, Inst, null, new object[] { RegionGames.Cs2, new RegionSettings() }, null)!;
        using var stop = new CancellationTokenSource();
        Set(state, "TestStop", stop);
        Set(state, "Testing", true);
        var idle = Activator.CreateInstance(stateType, Inst, null, new object[] { RegionGames.Dota2, new RegionSettings() }, null)!;
        var games = Array.CreateInstance(stateType, 2);
        games.SetValue(state, 0);
        games.SetValue(idle, 1);
        var n = (int)typeof(MainWindow).GetMethod("StopRegionTests", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { games })!;
        check("Sair da página para o teste que corre (como o Stop)", stop.IsCancellationRequested && n == 1, n.ToString());
        var reg = Src("Views", "MainWindow.Regions.cs");
        check("A página escondida chama-o", reg.Contains("if (!PageRegions.IsVisible) { StopRegionTests(_regionGames); return; }"), "");

        // ---------------- Fica: as portas esperam pelo telemóvel encontrado ao arrancar
        var tour = Src("Views", "MainWindow.Tour.cs");
        check("As portas não abrem quando o telemóvel foi encontrado ao arrancar (por isso a procura vem antes delas)",
            tour.Contains("|| _command != null || PhoneKnown) return;") && tour.Contains("_doorsDue = DoorsDue(_s.TourSeen, _s.PhoneSeen, _demo, Rec.On);"), "");

        // ---------------- O apelido numa pasta de utilizador com espaço
        var d = new MainWindow.RegionDiag("1.1.0", "CS2", null, "unknown", Array.Empty<string>(), 0, 0, null, false, null, default, false, false, false,
            @"Access denied: D:\Users\Exemplo Apelido\Games and C:\Users\Outra Pessoa");
        var txt = MainWindow.RegionsDiagnostics(d, Array.Empty<string>(), DateTime.Now);
        check("O Copy diagnostics tapa a pasta do utilizador inteira, com espaços", !txt.Contains("Apelido") && !txt.Contains("Exemplo") && !txt.Contains("Pessoa")
            && txt.Contains(@"\Games"), txt);
    }
}
