using System.IO;
using SRT;
using SRT.Core;

// Guard, Firewall e rotas: o fecho da app, a métrica do telemóvel, a regra do CS2, o IP de casa, a tabela de rotas e o nome do Wi-Fi.
// Nada aqui escreve na Firewall nem nas rotas do PC: o Guard só corre com a tabela de rotas e o PowerShell a fingir.
static class RevisaoETests
{
    public static async Task Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
        check("Guard e rotas: as fontes leem-se", Src("MainWindow.xaml").Length > 0, "");
        Closing(check, Src);
        UmaCopia(check, Src);
        await GuardAndRoutes(check, Src);
    }

    // O cadeado de uma cópia: uma cópia que perdeu e deixou a mensagem "already running" aberta não pode travar os arranques seguintes
    static void UmaCopia(Action<string, bool, string> check, Func<string[], string> src)
    {
        var name = @"Local\srt-teste-uma-copia-" + Guid.NewGuid().ToString("N")[..8];
        bool OnThread(Func<bool> f) { var r = false; var t = new Thread(() => r = f()); t.Start(); t.Join(); return r; }
        using var dono = new ManualResetEventSlim(); using var largar = new ManualResetEventSlim(); using var largou = new ManualResetEventSlim();
        var primeira = false;
        var t1 = new Thread(() => { var (m, f) = InstanceLock.Take(name); primeira = f; dono.Set(); largar.Wait(); m.ReleaseMutex(); m.Dispose(); largou.Set(); });
        t1.Start(); dono.Wait();
        Mutex perdedora = null;
        var segunda = OnThread(() => { var (m, f) = InstanceLock.Take(name); perdedora = m; return f; });   // perde e fica com o handle (a janela aberta)
        largar.Set(); largou.Wait(); t1.Join();
        Mutex terceiraM = null;
        var terceira = OnThread(() => { var (m, f) = InstanceLock.Take(name); terceiraM = m; return f; });
        check("Uma cópia: a primeira fica com o cadeado e a segunda perde", primeira && !segunda, $"{primeira} {segunda}");
        check("Uma cópia: com a primeira fechada e a mensagem da que perdeu ainda aberta, a seguinte arranca", terceira, terceira.ToString());
        perdedora?.Dispose(); terceiraM?.Dispose();
        var app = src(new[] { "App.xaml.cs" });
        check("Uma cópia: a que perde larga o cadeado antes de mostrar a mensagem", app.Contains("InstanceLock.Take(InstanceName)")
            && app.IndexOf("_single?.Dispose();") is int d && d > 0 && d < app.IndexOf("AlreadyRunningWindow(OpenInOtherSession())"), "");
    }

    static string OwnedFile(int metricIf, params string[] routes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-revisaoe-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);   // as admin (the GitHub runner) the Guard only reads an owned.json from an admin-only folder
        var file = Path.Combine(dir, "owned.json");
        Store.Save(file, new Guard.OwnedState { Routes = routes.ToList(), MetricIf = metricIf, Boot = DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64) });
        return file;
    }

    static async Task GuardAndRoutes(Action<string, bool, string> check, Func<string[], string> src)
    {
        string Src(params string[] p) => src(p);
        var guard = Src("Core", "Network", "Guard.cs");

        // Telemóvel tirado com a métrica aplicada: sem PowerShell a cada sync, e o aviso uma vez
        check("Um adaptador que já não existe não tem métrica a devolver",
            Guard.MetricGone(7, new[] { new Adapter { Index = 5 } }) && !Guard.MetricGone(7, new[] { new Adapter { Index = 7 } }) && !Guard.MetricGone(-1, Array.Empty<Adapter>()), "");
        check("A sync esquece-a sem PowerShell (o fecho, o Turn off e o --restore continuam a tentar)",
            Body(guard, "async Task KeepPcOffPhone(").Contains("if (step == PcOffPhoneStep.Undo && MetricGone(_metricAppliedTo, adapters))")
            && !Body(guard, "async Task RestoreMetric()").Contains("Net.Scan()"), "");
        // (a placa ainda lá está; a que o Windows já tirou não é erro nenhum: TelemovelSaiuTests.cs)
        var failing = new Guard(OwnedFile(7), (a, ms) => Task.FromResult(new ProcResult(1, "Access is denied.")), scan: () => new() { new Adapter { Index = 7, IsPhone = true } });
        var warned = 0;
        void Seen(LogEntry e) { if (e.Text.StartsWith("Couldn't give the phone's adapter its default route back")) warned++; }
        Log.Added += Seen;
        try
        {
            await failing.ReleasePcOffPhone();
            Log.Info("Revisão E3: outra linha no meio (o Log junta linhas iguais seguidas)");
            await failing.ReleasePcOffPhone();
        }
        finally { Log.Added -= Seen; }
        check("O mesmo erro de devolver a métrica vai ao Log uma vez", warned == 1, $"{warned} linhas");
        check("E a métrica continua marcada para o próximo arranque ou o --restore", failing.PcOffPhoneApplied && failing.Owned().MetricIf == 7, "");

        // Game only: o comportamento fica (o lado seguro), o texto deixa de prometer o CS2 inteiro pelo telemóvel
        check("A opção Steam through the phone diz que o matchmaking precisa dela em Game only com o CS2 trancado",
            Src("MainWindow.xaml").Contains("Text=\"Avoids the 'No Steam logon' kick. In Game only with CS2 only through the phone on, matchmaking needs it. Steam downloads also use mobile data.\""), "");
        var docs = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "FEATURES.md"));
        var pages = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tools", "site-pages.mjs"));
        check("O FEATURES e o guia do site dizem que um servidor fora da lista pode não ligar",
            docs.Contains("a community server that isn't on your list may not connect until you add it") && pages.Contains("a community server that isn't on your list may not connect until you add it"), "");
        check("O comportamento não mudou (os blocos da Valve só com Steam through the phone)", guard.Contains("if (s.SteamOnEgress && egress != null)"), "");

        // A regra do CS2 vai para o cs2.exe que corre, não para uma cópia antiga guardada
        var libs = new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" };
        var inLib = Path.Combine(@"D:\SteamLibrary", Steam.Cs2InLibrary);
        var saved = Path.Combine(@"C:\Program Files (x86)\Steam", Steam.Cs2InLibrary);
        Func<string, bool> valve = _ => true, naoValve = _ => false;
        check("Com o CS2 a correr, a regra vai para o cs2.exe que corre (numa biblioteca, assinado pela Valve)", Steam.PickCs2(saved, true, new[] { inLib }, libs, valve) == inLib, "");
        // Ataque: as bibliotecas vêm do HKCU e do libraryfolders.vdf, graváveis sem admin. Um programa junta uma biblioteca sua e corre
        // lá um cs2.exe: sem a assinatura da Valve não leva a regra; e com o CS2 guardado a correr, nada lhe tira a regra
        var plantada = Path.Combine(@"C:\Temp\x", Steam.Cs2InLibrary);
        var comPlantada = libs.Append(@"C:\Temp\x").ToArray();
        check("Uma biblioteca plantada com um cs2.exe sem a assinatura da Valve não leva a regra", Steam.PickCs2(saved, true, new[] { plantada }, comPlantada, p => p == saved) == saved
            && Steam.PickCs2(null, false, new[] { plantada }, comPlantada, naoValve) == null, "");
        check("Com o CS2 guardado a correr, mais nada leva a regra (nem um assinado noutra biblioteca, posto antes na lista)",
            Steam.PickCs2(saved, true, new[] { plantada, saved }, comPlantada, valve) == saved, "");
        var codigoSteam = Src("Core", "Steam", "SteamAccounts.cs");
        check("A assinatura confirmada é a da Valve (Adb.IsValveSigned), lembrada por ficheiro, também na procura nas bibliotecas",
            codigoSteam.Contains("var ok = Adb.IsValveSigned(path);") && codigoSteam.Contains(".Where(File.Exists).FirstOrDefault(ValveSignedCached);")
            && !codigoSteam.Contains("?? there.FirstOrDefault()"), "");
        check("Com o CS2 fechado, o guardado (assinado) vale enquanto existe", Steam.PickCs2(@"C:\old\cs2.exe", true, Array.Empty<string>(), libs, valve) == @"C:\old\cs2.exe"
            && Steam.PickCs2(@"C:\old\cs2.exe", false, Array.Empty<string>(), libs, valve) == null && Steam.PickCs2(@"C:\old\cs2.exe", true, new string[] { null }, libs, valve) == @"C:\old\cs2.exe", "");
        // Ataque: o cs2.exe verdadeiro (assinado) copiado para uma "biblioteca" em %TEMP% e arrancado por outro programa. A assinatura não
        // prova o sítio: um novo só conta quando foi a Steam (steam.exe assinado) a abri-lo. E nunca um sem assinatura, nem o guardado
        Func<string, bool> soSteamAbre = p => p == inLib, ninguemAbre = _ => false;
        check("Um cs2 assinado numa biblioteca que a Steam não abriu não tira a regra ao guardado",
            Steam.PickCs2(saved, true, new[] { plantada }, comPlantada, valve, ninguemAbre) == saved && Steam.PickCs2(null, false, new[] { plantada }, comPlantada, valve, ninguemAbre) == null, "");
        check("O CS2 que a Steam abriu noutra biblioteca (o jogo mudou de sítio) leva a regra, mesmo com o guardado no disco",
            Steam.PickCs2(saved, true, new[] { plantada, inLib }, comPlantada, valve, soSteamAbre) == inLib, "");
        check("O guardado sem a assinatura da Valve não leva a regra, nem a correr", Steam.PickCs2(saved, true, Array.Empty<string>(), libs, naoValve) == null
            && Steam.PickCs2(saved, true, new[] { saved }, libs, naoValve) == null, "");
        // Recurso seguro: sem nenhum candidato assinado (um CS2 sem a assinatura, ou o Windows sem a conseguir ver aqui) a regra não
        // fica de fora: vai para o CS2 de antes, com aviso. A assinatura só escolhe entre candidatos
        var existe = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { inLib };
        check("Sem assinatura: o guardado a correr leva a regra", Steam.PickCs2Unsigned(saved, true, new[] { saved }, libs, null, existe.Contains) == saved, "");
        check("Sem assinatura: o CS2 que a Steam abriu numa biblioteca vem antes do guardado parado",
            Steam.PickCs2Unsigned(saved, true, new[] { plantada, inLib }, comPlantada, soSteamAbre, existe.Contains) == inLib, "");
        check("Sem assinatura: com o CS2 fechado, o guardado; sem guardado, o da biblioteca",
            Steam.PickCs2Unsigned(saved, true, Array.Empty<string>(), libs, null, existe.Contains) == saved
            && Steam.PickCs2Unsigned(null, false, Array.Empty<string>(), libs, null, existe.Contains) == inLib, "");
        check("Sem assinatura: nunca um cs2 fora das bibliotecas nem um que a Steam não abriu, e sem nada, nenhum",
            Steam.PickCs2Unsigned(null, false, new[] { Path.Combine(Path.GetTempPath(), "cs2.exe") }, libs, null, _ => false) == null
            && Steam.PickCs2Unsigned(null, false, new[] { plantada }, comPlantada, ninguemAbre, _ => false) == null, "");
        var corpoFind = Body(Src("Core", "Steam", "SteamAccounts.cs"), "public static string FindCs2(");
        check("O FindCs2 só cai no recurso sem assinatura quando nenhum assinado aparece, e avisa no Log e nas Checks",
            corpoFind.IndexOf("FirstOrDefault(ValveSignedCached)", StringComparison.Ordinal) < corpoFind.IndexOf("found = PickCs2Unsigned(", StringComparison.Ordinal)
            && corpoFind.Contains("Cs2Unsigned = found;") && corpoFind.Contains("Log.WarnOnce(\"cs2-unsigned\"")
            && Src("Views", "MainWindow.Protection.cs").Contains("rep.Cs2LockOk == true && Steam.Cs2Unsigned != null ? Loc.T(\"CS2 isn't signed by Valve: the lock uses the CS2 in your Steam library\")"), "");
        System.Security.Cryptography.X509Certificates.X500DistinguishedName Nome(string s) => new(s);
        check("Assinatura da Valve: aceita O=Valve Corp. e O=Valve Corporation (C=US), não outro nome nem outro país",
            Adb.IsSubject(Nome("CN=Valve Corp., O=Valve Corp., L=Bellevue, S=Washington, C=US"), "Valve Corp.", "US")
            && Adb.IsSubject(Nome("CN=Valve Corporation, O=Valve Corporation, C=US"), "Valve Corporation", "US")
            && !Adb.IsSubject(Nome("CN=Valve Corp., O=Valve Corp. Fake, C=US"), "Valve Corp.", "US") && !Adb.IsSubject(Nome("O=Valve Corp., C=CA"), "Valve Corp.", "US")
            && Src("Core", "Phone", "Adb.cs").Contains("IsSubject(cert.SubjectName, \"Valve Corp.\", \"US\") || IsSubject(cert.SubjectName, \"Valve Corporation\", \"US\")"), "");
        // Com o CS2 instalado neste PC: o cs2.exe verdadeiro passa no IsValveSigned (sem CS2, não há nada para ver e o teste não corre)
        var steamDir = Steam.InstallDir();
        string vdfLibs = null;
        try { if (steamDir != null) vdfLibs = File.ReadAllText(Path.Combine(steamDir, "steamapps", "libraryfolders.vdf")); } catch { }
        var cs2Real = steamDir == null ? null : OwnedGames.Libraries(steamDir, vdfLibs).Select(l => Path.Combine(l, Steam.Cs2InLibrary)).FirstOrDefault(File.Exists);
        if (cs2Real != null) check("Assinatura da Valve: o cs2.exe instalado neste PC passa no IsValveSigned", Adb.IsValveSigned(cs2Real), "");
        var pai = Steam.ParentPid(Environment.ProcessId);
        check("Processo pai: lê-se o do próprio processo, e não foi a Steam a abri-lo", pai > 0 && pai != Environment.ProcessId
            && !Steam.StartedBySteam(Environment.ProcessId, Path.GetTempPath(), _ => true) && Steam.ParentPid(-5) == 0, pai.ToString());
        // Ataque: um programa sem admin arranca um "cs2.exe" seu (em %TEMP%): a regra do CS2 iria para ele e o jogo a sério sairia por casa
        var falso = Path.Combine(Path.GetTempPath(), "cs2.exe");
        check("Um cs2 a correr fora das bibliotecas da Steam não leva a regra (fica o guardado)", Steam.PickCs2(saved, true, new[] { falso }, libs, valve) == saved
            && Steam.PickCs2(saved, true, new[] { falso, inLib }, libs, valve) == inLib && Steam.PickCs2(null, false, new[] { falso }, libs, valve) == null, "");
        check("O guardado a correr vale mesmo fora das bibliotecas", Steam.PickCs2(@"E:\Jogos\cs2.exe", true, new[] { @"e:\jogos\CS2.EXE" }, libs, valve) == @"e:\jogos\CS2.EXE", "");
        check("O FindCs2 usa essa ordem, com as bibliotecas e quem abriu o CS2", Body(Src("Core", "Steam", "SteamAccounts.cs"), "public static string FindCs2(")
            .Contains("PickCs2(saved, saved != null && File.Exists(saved), running, libs, bySteam: p => pids.TryGetValue(p, out var id) && StartedBySteam(id, dir))"), "");

        // O IP de casa nunca se mede por uma VPN (o telemóvel a partilhar o Wi-Fi de casa passava)
        var vpn = new Adapter { Index = 40, IsVpn = true, Up = true, Gateway = "10.8.0.1" };
        var home = new Adapter { Index = 18, IsWifi = true, Up = true, Gateway = "192.0.2.1" };
        check("O IP de casa nunca se mede por uma VPN", MainWindow.HomeIf(new GuardReport { Adapters = new() { vpn, home }, PcDefaultIndex = 40 }, null) == -1, "");
        check("Pela rede de casa continua a medir-se", MainWindow.HomeIf(new GuardReport { Adapters = new() { vpn, home }, PcDefaultIndex = 18 }, null) == 18
            && MainWindow.HomeIf(new GuardReport { Adapters = new() { home }, PcDefaultIndex = 18, PcDefaultIsEgress = true }, null) == -1, "");
        check("À espera do IP de casa com uma VPN, o Status manda desligar a VPN um momento",
            MainWindow.NoHomeSub("Servers and CS2", true).Contains("turn the VPN off for a moment") && !MainWindow.NoHomeSub("Servers and CS2", true).Contains("Close CS2")
            && MainWindow.NoHomeSub("Servers and CS2", false) == "Servers and CS2 stay blocked. Close CS2 (or pick Game only) for a moment so the app can read your home IP and compare it with the phone's.", "");

        // Uma leitura falhada da tabela de rotas não é "não há rotas"
        check("netsh com timeout não é uma tabela vazia", Net.ParseRoutes(new ProcResult(-2, "Timed out: netsh interface ipv4 show route")) == null
            && Net.ParseRoutes(new ProcResult(0, "")) == null, "");
        var table = Net.ParseRoutes(new ProcResult(0, "No       Manual    1    203.0.113.9/32             23  192.168.42.129\nNo       System    256  127.0.0.0/8                 1  Loopback Pseudo-Interface 1\n"));
        check("Uma tabela lida continua a dar as rotas", table?.Count == 2 && table[0] == new Net.Route("203.0.113.9/32", 23, "192.168.42.129"), "");
        var owned = new[] { new RouteKey("203.0.113.9/32", 23, "192.168.42.129") };
        check("Sem tabela nada se esquece; com ela, o que o Windows tirou", Guard.GoneFrom(owned, null).Count == 0 && Guard.GoneFrom(owned, new List<Net.Route>()).Count == 1
            && Guard.GoneFrom(owned, table).Count == 0, "");
        const string key = "203.0.113.9/32|23|192.168.42.129";
        var blind = new Guard(OwnedFile(-1, key), (a, ms) => Task.FromResult(new ProcResult(0, "")), new Guard.RouteTable(() => Task.FromResult<List<Net.Route>>(null), rt => Task.FromResult(new ProcResult(0, ""))));
        await blind.RemoveIps(new[] { "203.0.113.9" }, new Settings());
        check("Com a tabela por ler o Guard não lança nem esquece a rota", blind.Owned().Routes.Contains(key), "");
        check("E o Turn off diz que não confirmou as rotas", Body(guard, "public Task<string> RestoreAll(").Contains("left.Add(\"routes (could not read the route table)\")"), "");

        // Rotas do sistema no telemóvel (on-link) nunca são da app, e o next hop on-link lê-se como 0.0.0.0
        var phone = new[] { new Adapter { Index = 23, IsPhone = true, Up = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" } };
        var none = new HashSet<string>();
        var sys = Net.ParseRouteLine("No       System    256  192.168.42.47/32           23  Ethernet 3");
        check("On-link lê-se como 0.0.0.0", sys?.NextHop == "0.0.0.0" && sys.Prefix == "192.168.42.47/32" && sys.Index == 23, sys?.ToString() ?? "null");
        check("Uma rota do sistema no telemóvel nunca é da app (lida de qualquer forma)",
            !Guard.IsOurs(sys, none, phone, -1, none, anyHostOnPhone: true) && !Guard.IsOurs(new Net.Route("192.168.42.47/32", 23, "Ethernet"), none, phone, -1, none, anyHostOnPhone: true)
            && !Guard.IsOurs(new Net.Route("255.255.255.255/32", 23, "0.0.0.0"), none, phone, -1, none, anyHostOnPhone: true), "");
        check("Um /32 de servidor no telemóvel com o gateway continua a ser da app",
            Guard.IsOurs(new Net.Route("198.51.100.7/32", 23, "192.168.42.129"), none, phone, -1, none, anyHostOnPhone: true)
            && Guard.IsOurs(Net.ParseRouteLine("No       Manual    1    203.0.113.9/32             23  192.168.42.129"), none, phone, -1, new HashSet<string> { "203.0.113.9" }), "");
        check("Uma rota on-link da app (adaptador sem gateway) bate com o owned.json",
            Guard.IsOurs(Net.ParseRouteLine("No       Manual    1    203.0.113.9/32             31  Wi-Fi"), new HashSet<string> { "203.0.113.9/32|31|0.0.0.0" }, phone, -1, none), "");

        // Proteção desligada: uma regra que não saiu tenta-se outra vez, uma vez por minuto
        var t0 = new DateTime(2026, 11, 6, 20, 0, 0);
        check("Depois de uma regra que ficou, espera um minuto", !Guard.HomeRewriteDue(false, true, t0, t0.AddSeconds(60)) && Guard.HomeRewriteDue(false, true, t0.AddSeconds(61), t0.AddSeconds(60)), "");
        check("Sem nada a sobrar, como antes (muda, reescreve; pedido, reescreve)",
            Guard.HomeRewriteDue(false, true, t0, default) && !Guard.HomeRewriteDue(false, false, t0, default) && Guard.HomeRewriteDue(true, false, t0, t0.AddSeconds(60)), "");
        check("A assinatura do modo desligado só fica sem bloqueio a sobrar (lido, sem contar um Firewall ilegível)",
            Body(guard, "async Task<GuardReport> HomeMode(").Contains("if (removable && Firewall.BlockLeft(_fw.Remaining(), unreadableCounts: false))")   // _fw: a Firewall do Windows (GuardFirewallTests)
            && Body(guard, "async Task<GuardReport> HomeMode(").Contains("errors.Add(\"a protection rule is still there\");"), "");

        // Ao acordar do sono o telemóvel é medido outra vez
        var main = Src("MainWindow.xaml.cs");
        check("Ao acordar do sono o telemóvel é medido outra vez",
            main.Contains("SystemEvents.PowerModeChanged += OnPowerModeChanged") && Body(main, "void OnPowerModeChanged(").Contains("PowerModes.Resume")
            && Body(main, "void OnPowerModeChanged(").Contains("_verifiedKey = null;") && Body(main, "void OnPowerModeChanged(").Contains("Dispatcher.BeginInvoke"), "");
        check("E o evento sai ao fechar", Body(Src("Views", "MainWindow.Window.cs"), "protected override void OnClosed(").Contains("SystemEvents.PowerModeChanged -= OnPowerModeChanged;"), "");

        // Sem a permissão de localização do Windows, o nome do Wi-Fi não se sabe (não é "não ligado ao hotspot")
        const string guid = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";
        var located = Net.SsidsFrom($"There is 1 interface on the system:\r\n\r\n    Name                   : Wi-Fi\r\n    GUID                   : {guid}\r\n    State                  : connected\r\n    SSID                   : Ana's phone\r\n    BSSID                  : 00:11:22:33:44:55\r\n");
        check("Com o netsh a responder, o SSID de cada adaptador", !located.Unreadable && located.ByGuid[guid] == "Ana's phone", "");
        var disconnected = Net.SsidsFrom($"There is 1 interface on the system:\r\n\r\n    Name                   : Wi-Fi\r\n    GUID                   : {guid}\r\n    State                  : disconnected\r\n");
        check("Desligado é sem rede, não por saber", !disconnected.Unreadable && disconnected.ByGuid[guid] == null, "");
        var refused = Net.SsidsFrom("Network shell commands need location permission to access WLAN information. Turn on Location services on the Location page in Privacy & security settings.\r\n");
        check("Sem GUID nenhum, o nome não se sabe", refused.Unreadable && refused.ByGuid.Count == 0, "");
        var wifi = new Adapter { Index = 12, Id = "{" + guid + "}", IsWifi = true, Up = true, LocalIp = "172.20.10.2", Gateway = "172.20.10.1", SsidUnknown = true };
        Net.PickEgress(new List<Adapter> { wifi }, wifi.Id, "Ana's phone", out var why);
        check("O Status manda ligar a localização em vez de dizer que o PC não está no hotspot", why == Net.SsidLocationText && why.Contains("Location"), why ?? "");
        check("E escolher o hotspot diz o mesmo", Src("Views", "MainWindow.Protection.cs").Contains("Toast(a.SsidUnknown ? Loc.T(Net.SsidLocationText) : Loc.T(\"First connect the PC's Wi-Fi"), "");
    }

    static string Body(string src, string start)
    {
        var i = src.IndexOf(start);
        if (i < 0) return "";
        var end = src.IndexOf("\n    }\n", i);
        return end < 0 ? src[i..] : src[i..end];
    }

    static void Closing(Action<string, bool, string> check, Func<string[], string> src)
    {
        string Src(params string[] p) => src(p);
        var win = Src("Views", "MainWindow.Window.cs");
        var guard = Src("Core", "Network", "Guard.cs");
        var app = Src("App.xaml.cs");
        var closing = Body(win, "async void OnClosing(");
        var keep = Body(win, "async Task KeepAndClose()");
        var onClose = Body(guard, "public Task KeepOnClose(bool cs2Running,");

        // Whole PC: fechar com Keep tira as regras do DNS e do IPv6 (sobrevivem a reiniciar e deixam o PC sem nomes sem o telemóvel)
        check("As regras do Whole PC são o DNS e o IPv6, e só essas",
            Firewall.WholePcRules.OrderBy(n => n).SequenceEqual(new[] { Firewall.DnsUdpRuleName, Firewall.DnsTcpRuleName, Firewall.Ipv6RuleName }.OrderBy(n => n))
            && !Firewall.WholePcRules.Contains(Firewall.RuleName) && !Firewall.WholePcRules.Contains(Firewall.Cs2RuleName) && !Firewall.WholePcRules.Contains(Firewall.EchoRuleName), "");
        check("O ramo do Keep tira-as sempre, também sem a métrica aplicada",
            closing.Contains("if (!_s.CleanupOnExit && _protOn)\n        {\n            e.Cancel = true;\n")
            && closing[closing.IndexOf("if (!_s.CleanupOnExit && _protOn)", StringComparison.Ordinal)..] is var keepBranch
            && keepBranch.IndexOf("await KeepAndClose();", StringComparison.Ordinal) is > 0 and var kc && kc < keepBranch.IndexOf("e.Cancel = true;\n        // Removing the block", StringComparison.Ordinal)
            && !closing.Contains("if (!_guard.PcOffPhoneApplied) return;")
            && keep.Contains("await _guard.KeepOnClose(Steam.Cs2Running, Guard.OtherGamesOpen());"), "");
        check("O Keep tira o DNS e o IPv6 e as rotas 0/1 e 128/1 só com o CS2 fechado (o jogo aberto precisa delas)",
            onClose.Contains("foreach (var n in Firewall.WholePcRules) if (rules.Error != null || Firewall.Has(rules, n)) _net.RemoveRule(n);")
            && onClose.Contains("if (!cs2Running && !(gamesOpen?.Count > 0)) await RemoveSplitRoutes(_scan());") && onClose.Contains("await RestoreMetric();")   // 1.2.3: e com o Dota 2 e o Deadlock fechados; _scan: Net.Scan (GuardFirewallTests passa as suas)
            && !onClose.Contains("RemoveRule(Firewall.RuleName)") && !onClose.Contains("RemoveAll("), "");
        check("O kill switch que fica ainda mantém o jogo no arranque seguinte com o CS2 aberto",
            Guard.OnAtStart(false, Array.Empty<string>(), false, leftOn: Firewall.BlockLeft(new[] { Firewall.RuleName }), cs2Running: true, noPhone: false), "");

        // "Keep protection and close" com o CS2 aberto devolve a rota por defeito ao telemóvel, e o Quit do aviso depois de um update também
        // 1.2.3: o mesmo ramo com o Dota 2 ou o Deadlock pelo telemóvel (inMatch = OpenGameNames(Steam.Cs2Running, OtherGamesOnPhone()))
        var cs2 = closing[closing.IndexOf("if (inMatch.Count > 0 && !_restored && _protOn")..];
        check("Fechar com o CS2 aberto passa pelo Keep (rota por defeito do telemóvel e regras do Whole PC)",
            cs2.IndexOf("await KeepAndClose();") is var i && i > 0 && i < cs2.IndexOf("_closingDone = true;"), "");

        // Turn off and close: o que o RestoreAll não tirou diz-se antes de a app fechar
        check("O que ficou mostra-se", MainWindow.CloseLeftText("rule \"x\"", false) == "rule \"x\"" && MainWindow.CloseLeftText(null, false) == null, "");
        check("Nunca com o Windows a encerrar (nada pode segurar o fim de sessão)", MainWindow.CloseLeftText("rule \"x\"", true) == null, "");
        check("O fecho já não engole o resultado nem a exceção",
            !win.Contains("keepRegions: true); } catch { }") && closing.Contains("left = await _guard.RestoreAll(") && closing.Contains("catch (Exception ex) { left = ex.Message;")
            && closing.Contains("if (CloseLeftText(left, _sessionEnding) is string what)") && closing.Contains("App.RestoredWindow(what, false).ShowAndWait();"), "");

        // A pergunta "CS2 is still open" nunca aparece com o Windows a encerrar: segue como Keep
        check("Com o Windows a encerrar o CS2 aberto fica como Keep, sem pergunta",
            cs2.IndexOf("if (!_sessionEnding)") is var s && s > 0 && s < cs2.IndexOf("\"CS2 is still open\""), "");

        // Depois do Keep nenhuma sync volta a pôr as regras ou a métrica (nem uma que já estava na fila)
        check("O Keep e o fim de sessão marcam o Guard como solto antes de esperar pelo _gate",
            onClose.IndexOf("_released = true;") is var r && r > 0 && r < onClose.IndexOf("await _gate.WaitAsync();"), "");
        var sync = Body(guard, "public Task<GuardReport> Sync(");
        check("Uma sync depois disso não escreve nada", sync.IndexOf("if (_released)") is var x && x > 0 && x < sync.IndexOf("SyncCore("), "");
        check("O Keep também pára as syncs da janela, e a resposta de uma que já ia a meio não se mostra",
            keep.Contains("_restored = true;") && keep.Contains("_tick.Stop();") && Src("Views", "MainWindow.Protection.cs").Contains("if (!_restored && !_sessionEnding)\n            {\n                if (FromSync(_s, rep)) SaveSettings();"), "");
    }
}
