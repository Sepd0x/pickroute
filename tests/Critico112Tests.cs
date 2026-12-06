#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 1.1.2: as correções da revisão crítica de 4 dez. que cabem na 1.1.x, cada uma com o seu teste (B1, B2, M4, A1, A2, M1, M2, M3, B6,
// B10, B11) e o modo streamer que tapava só metade do IP de casa na Connection.
static class Critico112Tests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");
    static string Tmp(string name) => Path.Combine(Path.GetTempPath(), $"pickroute-critico-{Environment.ProcessId}-{name}");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    public static void Run(CheckFn check)
    {
        B1(check);
        B2(check);
        M4(check);
        A1(check);
        A2(check);
        M1(check);
        M2(check);
        M3(check);
        B6(check);
        B10(check);
        B11(check);
        Streamer(check);
    }

    // Pessoa 4 dos utilizadores simulados (streamer): com Hide usernames ligado (ou o OBS aberto), a Connection mostrava metade do IP de
    // casa e, por baixo, "Home IP, hidden · <operadora> · <terra>". Numa stream chega para saber de onde é.
    static void Streamer(CheckFn check)
    {
        const string ip = "203.0.113.45";
        check("Streamer: o IP de casa todo tapado", MainWindow.HomeIpShown(ip, streamer: true, reveal: false) == "•••.•••.•••.•••");
        check("Streamer: sem ele, metade como antes", MainWindow.HomeIpShown(ip, streamer: false, reveal: false) == "203.0.•••.•••");
        check("Streamer: o olho mostra-o (é a pessoa a pedir)", MainWindow.HomeIpShown(ip, true, true) == ip && MainWindow.HomeIpShown(null, true, false) == "—");
        var line = MainWindow.HomeIspShown("Operadora Teste · Terra Teste", cached: false, streamer: true, reveal: false);
        check("Streamer: sem operadora nem terra por baixo", line == "", line);
        check("Streamer: a linha fica só 'Home IP, hidden'", MainWindow.HomeLineText(true, false, line) == Loc.T("Home IP, hidden"));
        check("Streamer: 'última confirmação' fica (não diz onde)", MainWindow.HomeIspShown("Operadora Teste · Terra Teste", true, true, false) == Loc.T("last confirmed"));
        check("Streamer: sem ele, como antes", MainWindow.HomeIspShown("Operadora Teste · Terra Teste", true, false, false) == "Operadora Teste · Terra Teste  ·  " + Loc.T("last confirmed"));
        var prot = Src("Views/MainWindow.Protection.cs");
        var show = Body(prot, "void ShowIps()");
        check("Streamer: a Connection usa as duas regras em todos os sítios do IP de casa", show.Contains("var streamer = HideLogins;") && !show.Contains("Fmt.MaskIp(_homePublic)")
            && System.Text.RegularExpressions.Regex.Matches(show, @"HomeIpShown\(").Count >= 4 && show.Contains("HomeIspShown(_homeInfo?.Short, _homeCached, streamer, _reveal)"));
        var rec = Body(Src("Views/MainWindow.Recording.cs"), "void ApplyHideLogins()");
        check("Streamer: ligar Hide usernames (ou abrir o OBS) redesenha já e tapa o que o olho mostrava", rec.Contains("if (_s != null && HomeIp != null) ShowIps();") && rec.Contains("if (HideLogins && _reveal) { _reveal = false;"));
    }

    // B11: um "adb devices" que passava do tempo (código -2) contava como "sem telemóvel", e o bloqueio pelo Wi-Fi ligado do telemóvel
    // saía até à leitura seguinte. Agora é "não se sabe": fica a última leitura.
    static void B11(CheckFn check)
    {
        var was = Adb.TestRun;
        var code = -2;
        Adb.TestRun = a => Task.FromResult(a == "devices" ? new ProcResult(code, "Timed out: adb.exe devices") : new ProcResult(0, ""));
        try
        {
            var before = new PhoneInfo("R58TESTE01", "device", "Teste", null, null, 80, WifiOn: true, WifiSsid: "rede");
            var kept = Adb.Status("adb.exe", before).GetAwaiter().GetResult();
            check("B11: o tempo esgotado mantém a última leitura (o Wi-Fi ligado continua a bloquear)", ReferenceEquals(kept, before) && kept.WifiOn);
            var first = Adb.Status("adb.exe").GetAwaiter().GetResult();
            check("B11: sem leitura anterior, como antes (sem telemóvel)", first?.State == "none");
            code = 0;
            var none = Adb.Status("adb.exe", before).GetAwaiter().GetResult();
            check("B11: um adb que responde sem aparelhos continua a ser 'sem telemóvel'", none?.State == "none");
            check("B11: a leitura completa e a do Phone setup passam a última leitura", Src("Core/Phone/Adb.cs").Contains("(await Status(adb, before), true)")
                && Src("Views/MainWindow.Phone.cs").Contains("await Adb.Status(_adb, _phone)"));
        }
        finally { Adb.TestRun = was; }
    }

    // B10: o Adb.Status usava a primeira linha do "adb devices", mesmo um emulador ou um telemóvel por autorizar à frente de um pronto:
    // lia o Wi-Fi do aparelho errado e o Change IP mandava os comandos para ele.
    static void B10(CheckFn check)
    {
        var both = "List of devices attached\nemulator-5554\tdevice\nR58TESTE01\tdevice\n";
        check("B10: um emulador à frente não é o telemóvel", Adb.PickDevice(both) == ("R58TESTE01", "device"));
        check("B10: só um emulador: não há telemóvel", Adb.PickDevice("List of devices attached\nemulator-5554\tdevice\n") == null);
        check("B10: um pronto ganha a um por autorizar listado antes", Adb.PickDevice("List of devices attached\nAAA111\tunauthorized\nBBB222\tdevice\n") == ("BBB222", "device"));
        check("B10: sem nenhum pronto, o primeiro que há (para dizer que espera autorização)", Adb.PickDevice("List of devices attached\nAAA111\tunauthorized\n") == ("AAA111", "unauthorized"));
        check("B10: a depuração sem fios (IP:porta) é um telemóvel", Adb.PickDevice("List of devices attached\n192.0.2.7:5555\tdevice\n") == ("192.0.2.7:5555", "device"));
        check("B10: um número de série com caracteres estranhos é ignorado", Adb.PickDevice("List of devices attached\nbad;rm\tdevice\nR58TESTE01\tdevice\n") == ("R58TESTE01", "device")
            && Adb.PickDevice("") == null && Adb.PickDevice(null) == null);
        check("B10: o Status escolhe pelo PickDevice", Body(Src("Core/Phone/Adb.cs"), "public static async Task<PhoneInfo> Status(").Contains("var pick = PickDevice(r.Output);"));
    }

    // B6: depois de um 429, do orçamento cheio ou do servidor em baixo, o relatório tentava outra vez a cada 5 min (o LastSent só anda
    // quando um vai), e o Retry-After era ignorado.
    static void B6(CheckFn check)
    {
        check("B6: depois de uma falha espera 30 min", Telemetry.Backoff(null) == TimeSpan.FromMinutes(30) && Telemetry.Backoff(TimeSpan.FromSeconds(60)) == TimeSpan.FromMinutes(30));
        check("B6: ou o que o servidor pediu, se for mais (até um dia)", Telemetry.Backoff(TimeSpan.FromHours(2)) == TimeSpan.FromHours(2) && Telemetry.Backoff(TimeSpan.FromDays(5)) == TimeSpan.FromDays(1));
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        check("B6: dentro da espera não envia, depois dela sim", !Telemetry.PeriodicNow(true, now, now.AddMinutes(25)) && Telemetry.PeriodicNow(true, now, now.AddMinutes(-1))
            && !Telemetry.PeriodicNow(false, now, DateTime.MinValue));
        var t = Src("Core/Telemetry.cs");
        check("B6: o tique de 5 min respeita a espera", Body(t, "static void OnTick()").Contains("PeriodicNow(Periodic(_st.LastSent, DateTime.UtcNow, PendingMinutes(), _st.Clicks.Count, _st.Counts.Count), DateTime.UtcNow, _retryAt)"));
        check("B6: um relatório que não vai marca a espera (com o Retry-After lido da resposta)", Body(t, "static async Task Send()").Contains("_retryAt = ok ? DateTime.MinValue : DateTime.UtcNow + Backoff(_serverWait);")
            && (Body(t, "static async Task<bool> Post(") + Body(t, "static async Task<bool> PostNow(")).Contains("resp.Headers.RetryAfter"));   // PostNow: o envio em si (B7)
    }

    // M3: "--demo" na build pública saltava o mutex, o marcador e a limpeza do crash, e a janela (que não tem demo fora da build de
    // desenvolvimento) mexia na Firewall e nas rotas a sério.
    static void M3(CheckFn check)
    {
#if PRIVADO
        check("M3: na build de desenvolvimento --demo é a demo", AppIds.Args.IsDemo(new[] { "--demo" }) && !AppIds.Args.IsDemo(new[] { "--tray" }));
#else
        check("M3: na build pública --demo não é nada", !AppIds.Args.IsDemo(new[] { "--demo" }));
#endif
        var ids = Src("Core/AppIds.cs");
        check("M3: o IsDemo só conta o --demo com PRIVADO", System.Text.RegularExpressions.Regex.IsMatch(ids,
            @"#if PRIVADO\s+public static bool IsDemo\(IEnumerable<string> args\) => args\.Contains\(Demo\);\s+#else\s+public static bool IsDemo\(IEnumerable<string> args\) => false;\s+#endif"));
        var app = Src("App.xaml.cs");
        check("M3: o App não lê o --demo de outra forma", !app.Contains("Args.Demo") && System.Text.RegularExpressions.Regex.Matches(app, @"AppIds\.Args\.IsDemo\(args\)").Count >= 6);
    }

    // M2: copiar só a mira para uma conta com o convars preso: o Read do destino vinha vazio, a junção escrevia só a mira e o resto das
    // definições do destino (sensibilidade, viewmodel...) desaparecia, com "Copied".
    static void M2(CheckFn check)
    {
        const string A = "76561198000000041", B = "76561198000000042";
        const string ConvRel = @"local\cfg\cs2_user_convars_0_slot0.vcfg";
        var src = Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"cl_crosshairsize\"\t\t\"2\"\n\t\t\"sensitivity\"\t\t\"1\"\n\t}\n}\n");
        var dst = Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"cl_crosshairsize\"\t\t\"5\"\n\t\t\"sensitivity\"\t\t\"3.5\"\n\t\t\"viewmodel_fov\"\t\t\"68\"\n\t}\n}\n");
        var tmp = Tmp("cfg");
        var ud = Path.Combine(tmp, "Steam", "userdata");
        string P(string id) => Path.Combine(ud, Cs2Config.Id32(id), "730", ConvRel);
        try
        {
            foreach (var (id, t) in new[] { (A, src), (B, dst) }) { Directory.CreateDirectory(Path.GetDirectoryName(P(id))!); File.WriteAllText(P(id), t); }
            var store = new Cs2ConfigStore(ud, Path.Combine(tmp, "configs")) { Cs2Running = () => false };
            var before = File.ReadAllBytes(P(B));
            CfgResult r;
            using (new FileStream(P(B), FileMode.Open, FileAccess.Read, FileShare.None))
                r = store.Push(new CfgJob { SourceId = A, Target = B, Categories = new() { "crosshair" }, Reason = CfgTrigger.Copy }, "m2");
            check("M2: com o destino preso a cópia falha e diz porquê", r.Outcome == CfgOutcome.Failed && r.Detail?.Contains("couldn't be read") == true, $"{r.Outcome} {r.Detail}");
            check("M2: e o ficheiro do destino fica igual, byte a byte", File.ReadAllBytes(P(B)).SequenceEqual(before));
            var ok = store.Push(new CfgJob { SourceId = A, Target = B, Categories = new() { "crosshair" }, Reason = CfgTrigger.Copy }, "m2b");
            var after = File.ReadAllText(P(B));
            check("M2: solto, copia só a mira e guarda o resto do destino", ok.Outcome == CfgOutcome.Copied && after.Contains("\"sensitivity\"\t\t\"3.5\"") && after.Contains("viewmodel_fov")
                && after.Contains("\"cl_crosshairsize\"\t\t\"2\""), $"{ok.Outcome} {ok.Detail}");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // M1: o Windows a encerrar a meio de uma sync: o RemoveRulesNow tirava as regras sem o _gate, e a sync (que já tinha passado a
    // verificação do _released à entrada) voltava a escrever as do PC inteiro (DNS e IPv6), que ficavam depois de reiniciar.
    // As escritas do Guard passam pelo INetworkBroker: o meio da sync confirma-se no código, o resto com um broker que grava.
    static void M1(CheckFn check)
    {
        var g = Src("Core/Network/Guard.cs");
        var write = g.IndexOf("if (force || sig != _fwSignature || repaired)", StringComparison.Ordinal);
        var stop = g.LastIndexOf("if (_released) return new GuardReport", write, StringComparison.Ordinal);
        check("M1: a sync volta a ver o _released depois de ler as regras e antes de as escrever", stop > 0 && write > stop && g.LastIndexOf("ReadBack();", write, StringComparison.Ordinal) < stop);
        check("M1: e antes de cada regra do PC inteiro, pelo broker", g.Contains("foreach (var r in full) { if (_released) break; Try(() => _net.ApplyRule(r)); }"));
        var now = Body(g, "public bool RemoveRulesNow(");
        check("M1: sem o _gate, tira as regras outra vez quando a sync acaba (dentro do limite), pelo broker", now.Contains("if (!got && await _gate.WaitAsync(limit / 3))")
            && now.IndexOf("_released = true;", StringComparison.Ordinal) < now.IndexOf("Task.Run", StringComparison.Ordinal)
            && !now.Contains("Firewall.Remove(", StringComparison.Ordinal));

        var dir = Tmp("m1");
        try
        {
            Untangle12Tests.OwnedDir(dir);
            var rec = new Gravador();
            var guard = new Guard(Path.Combine(dir, "owned.json"), net: rec);
            var ok = guard.RemoveRulesNow(Firewall.WholePcRules, TimeSpan.FromSeconds(2));
            check("M1: o Windows a sair tira as regras do PC inteiro pelo broker", ok && Firewall.WholePcRules.All(n => rec.Calls.Contains("remove " + n)), string.Join(" | ", rec.Calls));
            var n0 = rec.Calls.Count;
            var after = guard.Sync(new Settings(), new SyncRequest(new[] { "203.0.113.5" }) { On = true, Force = true }).GetAwaiter().GetResult();
            check("M1: uma sync depois disso não escreve nada", after.Error != null && rec.Calls.Count == n0, string.Join(" | ", rec.Calls.Skip(n0)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    sealed class Gravador : SRT.Core.INetworkBroker
    {
        public readonly List<string> Calls = new();
        public void ApplyRule(Firewall.FwRule rule) { lock (Calls) Calls.Add("apply " + rule.Name); }
        public void RemoveRule(string name) { lock (Calls) Calls.Add("remove " + name); }
        public int BlockEverySource(string name) { lock (Calls) Calls.Add("block-all " + name); return 1; }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { lock (Calls) Calls.Add("banned-except"); }
        public (int Removed, int Left) RemoveLegacyRules() { lock (Calls) Calls.Add("legacy"); return (0, 0); }
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) { lock (Calls) Calls.Add("add " + prefix); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> DeleteRoute(Net.Route route) { lock (Calls) Calls.Add("delete " + route.Prefix); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) { lock (Calls) Calls.Add($"metric {index} {on}"); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) { lock (Calls) Calls.Add("reset"); return Task.FromResult(new ProcResult(0, "")); }
    }

    // A2: Android sem depuração USB (ou iPhone), proteção ligada, CS2 aberto: se o telemóvel se ligar sozinho ao Wi-Fi de casa, só a
    // medição do IP o vê, e era de 15 em 15 s. Agora a cada tique (5 s).
    static void A2(CheckFn check)
    {
        bool Ips(double since, bool cs2, bool unwatched) => MainWindow.JobsAt(Parts.All, false, 0, since, cs2, 0, unwatched).PublicIps;
        check("A2: CS2 aberto, sem telemóvel vigiado no adb: mede ao tique seguinte (5 s)", Ips(5, true, true) && !Ips(3, true, true));
        check("A2: com o Wi-Fi do telemóvel vigiado pelo adb, como antes (15 s)", !Ips(5, true, false) && Ips(16, true, false));
        check("A2: sem o CS2, como antes (90 s)", !Ips(5, false, true) && Ips(91, false, true));
        check("A2: nunca durante o Change IP nem com uma medição a correr", !MainWindow.JobsAt(Parts.All, true, 0, 60, true, 0, true).PublicIps && !MainWindow.JobsAt(Parts.All, false, 1, 60, true, 0, true).PublicIps);
        check("A2: a janela diz 'sem vigia' só com a proteção ligada e sem telemóvel pronto no adb",
            Src("MainWindow.xaml.cs").Contains("unwatched: _protOn && !(_adb != null && _phone?.Ready == true));"));
    }

    // A1: um adb.exe sozinho (sem AdbWinApi.dll nem AdbWinUsbApi.dll) era copiado e corria como admin; o Windows procurava as DLLs no
    // System32 e depois no PATH herdado, com pastas do utilizador. Agora: os três ou nenhum, e o adb corre na sua pasta com PATH = System32.
    static void A1(CheckFn check)
    {
        var dir = Tmp("adb");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "adb.exe"), "x");
            check("A1: só o adb.exe: falta a AdbWinApi.dll", Adb.MissingFile(dir) == "AdbWinApi.dll", Adb.MissingFile(dir) ?? "null");
            File.WriteAllText(Path.Combine(dir, "AdbWinApi.dll"), "x");
            check("A1: falta a AdbWinUsbApi.dll", Adb.MissingFile(dir) == "AdbWinUsbApi.dll");
            File.WriteAllText(Path.Combine(dir, "AdbWinUsbApi.dll"), "x");
            check("A1: os três: nada em falta", Adb.MissingFile(dir) == null);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        var psi = new System.Diagnostics.ProcessStartInfo(@"C:\ProgramData\CS2IPChanger\adb\adb.exe", "devices");
        Adb.StartIn(psi, @"C:\ProgramData\CS2IPChanger\adb\adb.exe");
        check("A1: o adb corre na sua pasta", psi.WorkingDirectory == @"C:\ProgramData\CS2IPChanger\adb", psi.WorkingDirectory);
        check("A1: com PATH só com o System32", psi.Environment["PATH"] == Environment.SystemDirectory, psi.Environment["PATH"] ?? "null");
        var adb = Src("Core/Phone/Adb.cs");
        var secure = Body(adb, "static string Secure(string adb)");
        check("A1: a cópia segura recusa uma origem sem os três e confirma os três no destino", secure.Contains("if (MissingFile(from) is string gone) throw new InvalidDataException(")
            && secure.Contains("var missing = MissingFile(dir);") && secure.IndexOf("MissingFile(from)", StringComparison.Ordinal) < secure.IndexOf("SafeDir(root);", StringComparison.Ordinal));
        check("A1: a procura salta um adb.exe sem as DLLs e tenta o seguinte", adb.Contains("if (Elevated && MissingFile(Path.GetDirectoryName(c)!) is string gone)"));
        check("A1: o adb arranca pelo StartIn", Body(adb, "static async Task<ProcResult> Run(string adb, string args").Contains("Proc.Run(adb, args, timeout, setup: psi => StartIn(psi, adb))"));
    }

    // M4: "IpHistory": null no settings.json (ou [null] no flags.json) rebentava ao fazer a janela; o erro era engolido e ficava um processo
    // sem janela preso ao mutex ("já está aberta" em cada arranque).
    static void M4(CheckFn check)
    {
        check("M4: o settings.json de teste lê-se", Store.TryParse<Settings>("{\"IpHistory\": null, \"OpenWithCs2\": [null], \"BlockedRegions\": null}", out var s));
        Store.FillLists(s);
        check("M4: uma lista a null volta a lista vazia de umas settings novas", s.IpHistory != null && s.IpHistory.Count == 0 && s.BlockedRegions != null);
        check("M4: itens null numa lista saem", s.OpenWithCs2 != null && s.OpenWithCs2.Count == 0);
        check("M4: listas com conteúdo ficam como estão", Store.TryParse<Settings>("{\"IpHistory\": [{\"Ip\": \"198.51.100.4\"}]}", out var s2) && Store.FillLists(s2).IpHistory.Count == 1);
        // Uma escolha escrita como número que não é nenhum dos seus valores rebentava ao fazer a janela, em cada arranque
        check("M4: uma escolha fora da lista lê-se do ficheiro", Store.TryParse<Settings>("{\"SideMode\": -5}", out var s3) && (int)s3.SideMode == -5);
        check("M4: uma escolha fora da lista volta à de umas settings novas", Store.FillLists(s3).SideMode == new Settings().SideMode);
        check("M4: uma escolha da lista fica como está", Store.TryParse<Settings>("{\"SideMode\": 2}", out var s4) && Store.FillLists(s4).SideMode == SideMode.Compact);
        // As regiões dos outros jogos são um grupo dentro das settings: as listas dele a null paravam a página Regions em cada arranque
        check("M4: as regiões de outro jogo leem-se com a lista a null", Store.TryParse<Settings>("{\"DotaRegions\": {\"BlockedRegions\": null, \"RegionPresets\": [null]}, \"DeadlockRegions\": null}", out var s5)
            && s5.DotaRegions.BlockedRegions == null && s5.DeadlockRegions == null);
        Store.FillLists(s5);
        check("M4: a lista a null dentro de um grupo volta a lista vazia", s5.DotaRegions.BlockedRegions != null && s5.DotaRegions.BlockedRegions.Count == 0 && s5.DotaRegions.RegionPresets.Count == 0);
        check("M4: um grupo a null volta ao de umas settings novas", s5.DeadlockRegions != null && s5.DeadlockRegions.BlockedRegions != null);
        check("M4: o que é null de propósito dentro de um grupo fica null", s5.DotaRegions.RegionsKeep == null && s5.RegionsKeep == null);
        check("M4: um grupo com conteúdo fica como está", Store.TryParse<Settings>("{\"DotaRegions\": {\"BlockedRegions\": [\"fra\"], \"RegionsMaxPing\": 80}}", out var s6)
            && Store.FillLists(s6).DotaRegions.BlockedRegions.Count == 1 && s6.DotaRegions.RegionsMaxPing == 80);
        var mw = Src("MainWindow.xaml.cs");
        check("M4: a janela lê as settings pelo FillLists", mw.Contains("Store.FillLists(Store.Load(Paths.File(AppIds.Files.Settings)"));
        check("M4: um [null] no flags.json não rebenta", Src("Views/MainWindow.Players.cs").Contains(".Where(f => f != null && !string.IsNullOrWhiteSpace(f.Name))"));
        var app = Src("App.xaml.cs");
        var start = Body(app, "protected override void OnStartup(");
        check("M4: o OnStartup faz a janela dentro de um try e fecha a app se falhar", start.Contains("try\n        {\n            w = new MainWindow(args, stats);") && start.Contains("StartFailed(ex,"));
        var failed = Body(app, "void StartFailed(");
        check("M4: a falha fica para o relatório de crash, diz-se e fecha (Shutdown)", failed.Contains("CrashReport.Fatal(ex)") && failed.Contains("Crash.Write(ex, \"start\")")
            && failed.Contains("NoticeWindow.Ask(") && failed.TrimEnd().EndsWith("Shutdown(1);\n    }"));
        // a sessão que falhou ao abrir fecha normalmente (sem marcador): o arranque seguinte pergunta na mesma
        var file = Tmp("report.json");
        try
        {
            CrashReport.Save(CrashReport.ForException(new NullReferenceException("x"), null, TimeSpan.Zero, "1.1.2", "w", DateTime.Now), file);
            var p = CrashReport.Collect(false, null, file, Tmp("hang.json"), _ => new());
            check("M4: o erro ao abrir é a pergunta do arranque seguinte, mesmo sem saída sem fecho", p?.Kind == "dotnet");
        }
        finally { CrashReport.Forget(file); }
    }

    // B2: a limpeza das pastas extraídas de outras versões apagava ficheiro a ficheiro e parava no primeiro em uso, já sem as DLLs que
    // carregam tarde (D3DCompiler, PenImc); uma cópia dessa versão ainda aberta caía com DllNotFoundException.
    static void B2(CheckFn check)
    {
        var dir = Tmp("net");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            foreach (var n in new[] { "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "wpfgfx_cor3.dll", Path.Combine("sub", "x.dll") }) File.WriteAllText(Path.Combine(dir, n), "x");
            bool held;
            // wpfgfx aberto como o carregador o abre (leitura, partilha de leitura e de apagar)
            using (new FileStream(Path.Combine(dir, "wpfgfx_cor3.dll"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                held = SRT.Program.DeleteTreeIfFree(dir);
            check("B2: com uma DLL da pasta em uso não apaga nada", !held && File.Exists(Path.Combine(dir, "D3DCompiler_47_cor3.dll")) && File.Exists(Path.Combine(dir, "PenImc_cor3.dll"))
                && File.Exists(Path.Combine(dir, "sub", "x.dll")));
            File.SetAttributes(Path.Combine(dir, "PenImc_cor3.dll"), FileAttributes.ReadOnly);
            check("B2: livre, apaga a pasta toda (também só de leitura e subpastas)", SRT.Program.DeleteTreeIfFree(dir) && !Directory.Exists(dir));
        }
        finally { try { if (Directory.Exists(dir)) { foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(dir, true); } } catch { } }
        check("B2: a limpeza usa o tudo ou nada", Body(Src("Program.cs"), "public static void CleanOldUnpacked()").Contains("stale.Count(DeleteTreeIfFree)"));
        check("B2: não limpa no arranque depois de um update", Src("App.xaml.cs").Contains("if (!updated) Program.CleanOldUnpacked();"));
    }

    // B1: o update largava o mutex antes de apagar o marcador; a cópia nova via o marcador da antiga e dizia que a última sessão não
    // fechou bem (e, na 1.1.2, perguntava por um crash). Ao contrário, a antiga a fechar apagava o marcador da nova.
    static void B1(CheckFn check)
    {
        var f = Tmp("running.flag");
        try
        {
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, 999_999, "1.1.2", null));
            Crash.Ended(f, Environment.ProcessId);
            check("B1: o fecho não apaga o marcador de outro processo (a cópia nova depois do update)", File.Exists(f));
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, Environment.ProcessId, "1.1.2", null));
            Crash.Ended(f, Environment.ProcessId);
            check("B1: apaga o seu", !File.Exists(f));
            File.WriteAllText(f, DateTime.Now.ToString("O"));
            Crash.Ended(f, Environment.ProcessId);
            check("B1: apaga um marcador de antes da 1.1.2 (sem pid)", !File.Exists(f));
        }
        finally { try { File.Delete(f); } catch { } }
        var up = Src("Views/MainWindow.Update.cs");
        var prep = Body(up, "void PrepareExitForUpdate()");
        check("B1: o update apaga o marcador antes de largar o mutex", prep.IndexOf("Crash.Ended();", StringComparison.Ordinal) is var e && e > 0
            && e < prep.IndexOf("App.ReleaseSingleInstance();", StringComparison.Ordinal), prep);
        check("B1: um update que falha põe o marcador de volta", up.Contains("App.ReacquireSingleInstance(); Crash.Resume();"));
    }
}
