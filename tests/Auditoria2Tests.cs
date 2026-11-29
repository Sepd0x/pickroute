#nullable enable
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// 28 nov., a segunda auditoria da 1.1.0 (publish/plano-28nov/AUD2-relatorio.md), um teste por achado: E1 o Guard não acrescenta nada à
// rede com o telemóvel desligado (só tira o que é da app); E2 sem avisos do telemóvel nem contagem de dados com ele desligado (as marcas
// de ban ficam); E3 a Profiles desligada só lembra as contas novas; E4 desligar o telemóvel para o servidor do adb; E5 a espera por vaga
// não pergunta com a Servers desligada; E6 a bandeja diz o que a página diz com a Firewall desligada; E10 a lista dos contactos cobre os
// redirects; D5 sem regra que bloqueia todas as regiões; D15 a lista diz steamcommunity.com com um jogador seguido.
// Os cenários com a janela usam-na sem o construtor (que arrancaria o adb, a rede e a Firewall deste PC), como a AtualizacaoPaginasTests.
static class Auditoria2Tests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static MainWindow Window(Settings s) { var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); Set(w, "_s", s); return w; }
    static void Set(object o, string name, object? v) => o.GetType().GetField(name, Inst)!.SetValue(o, v);
    static object? Get(object o, string name) => o.GetType().GetField(name, Inst)!.GetValue(o);
    static object? Call(object o, string name, params object?[] a) => o.GetType().GetMethod(name, Inst)!.Invoke(o, a);

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    public static void Run(Action<string, bool, string> check)
    {
        GuardPhoneOff(check).GetAwaiter().GetResult();
        Contactos(check);
        Bandeja(check);
        MeiaNoite(check);
        Exception? error = null;
        var t = new Thread(() => { try { Janela(check); Ronda2(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Auditoria 2: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
    }

    static string OwnedFile(int metricIf)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-aud2-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);   // como admin (o runner do GitHub) o Guard só lê um owned.json de uma pasta só de admin
        var file = Path.Combine(dir, "owned.json");
        Store.Save(file, new Guard.OwnedState { MetricIf = metricIf, Boot = DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64) });
        return file;
    }

    // ---------------- E1: telemóvel desligado, proteção desligada, um telemóvel no cabo
    static async Task GuardPhoneOff(Action<string, bool, string> check)
    {
        var phone = new Adapter { Index = 7, Name = "Phone", Id = "{phone}", Up = true, IsPhone = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" };
        var home = new Adapter { Index = 18, Name = "Wi-Fi", Id = "{home}", Up = true, IsWifi = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1" };
        var adapters = new List<Adapter> { phone, home };
        check("E1: com o telemóvel desligado o modo desligado não trabalha com o telemóvel", Guard.HomePhone(false, phone) == null && Guard.HomePhone(true, phone) == phone, "");
        // Antes: o HomeMode recebia o telemóvel, e o Save mobile data (ligado de origem) aplicava-se a ele (PowerShell à placa do telemóvel)
        check("E1: com o telemóvel o Save mobile data mexia na placa dele (o caminho de antes)",
            Guard.PcOffPhoneNext(true, "servers", "off", phone, true, -1, true, 999) == Guard.PcOffPhoneStep.Apply
            && Guard.PcOffPhoneNext(true, "servers", "off", Guard.HomePhone(false, phone), true, -1, true, 999) == Guard.PcOffPhoneStep.None, "");

        var calls = new List<string>();
        var deletes = 0;
        Task<ProcResult> Ps(string a, int ms) { calls.Add(a); return Task.FromResult(new ProcResult(0, "")); }
        var routes = new Guard.RouteTable(() => Task.FromResult(new List<Net.Route>()), _ => { deletes++; return Task.FromResult(new ProcResult(0, "")); });
        var s = new Settings { PartPhone = false, KeepPcOffPhone = true, Mode = "servers" };
        // fwProblem posto: o teste nunca chama a Firewall deste PC (a regra do teste de IP só se escreve com a Firewall ligada e um telemóvel)
        async Task<GuardReport> HomeMode(Guard g) => await (Task<GuardReport>)typeof(Guard).GetMethod("HomeMode", Inst)!
            .Invoke(g, new object?[] { s, new List<string>(), adapters, Guard.HomePhone(s.PartPhone, phone), "Windows Firewall is off (test).", false, "off", Distrust.None })!;

        var clean = new Guard(OwnedFile(-1), Ps, routes);
        var rep = await HomeMode(clean);
        check("E1: nada acrescentado: 0 PowerShell, sem candidato (nem regra do teste de IP nem rota do 1.0.0.1)", calls.Count == 0 && rep.Candidate == null && rep.CandidateKey == null
            && rep.PhoneIndex == -1 && !clean.PcOffPhoneApplied, string.Join(" | ", calls));
        // O que a app já tinha posto (o Save mobile data de antes de desligar) sai: tirar continua a poder
        var applied = new Guard(OwnedFile(7), Ps, routes);
        await HomeMode(applied);
        check("E1: o que era da app sai (a métrica devolvida à placa do telemóvel, uma vez)", calls.Count == 1 && calls[0] == Guard.PcOffPhoneArgs(7, false) && !applied.PcOffPhoneApplied
            && applied.Owned().MetricIf == -1, string.Join(" | ", calls));
        await HomeMode(applied);
        check("E1: e não volta a mexer", calls.Count == 1, calls.Count.ToString());

        var guard = Src("Core", "Network", "Guard.cs");
        check("E1: o SyncCore dá ao modo desligado e ao No phone o telemóvel só com a parte ligada; a proteção ligada não passa por aí",
            guard.Contains("if (mode is \"home\" or \"off\") return await HomeMode(s, ips, adapters, HomePhone(phonePart, candidate), fwProblem, force, mode, distrust);")
            && guard.Contains("r.VerifiedKey, r.On, r.Phone)") && Body(guard, "async Task<GuardReport> HomeMode(").Contains("if (off && phone != null) await EnsureRoutes(new List<string> { Net.EchoIp }, phone, adapters);"), "");
        check("E1: a janela diz ao Guard se a parte está ligada", Src("Views", "MainWindow.Protection.cs").Contains("Phone = _s.PartPhone,"), "");
        // A proteção nunca fica ligada com a parte desligada: ligar liga a parte, e a parte não se desliga com a proteção ligada
        check("E1: a proteção nunca fica ligada com o telemóvel desligado", MainWindow.PartOffHeld(AppPart.Phone, true) && !MainWindow.PartOffHeld(AppPart.Phone, false)
            && MainWindow.AfterDoor(Parts.All, Texts.Door.Regions, protOn: true).Phone
            && Body(Src("Views", "MainWindow.Parts.cs"), "void SetPart(").Contains("if (!on && PartOffHeld(part, _protOn)) return;"), "");
    }

    // ---------------- E10 e D15: a lista do que a app contacta
    static void Contactos(Action<string, bool, string> check)
    {
        foreach (var h in new[] { "avatars.steamstatic.com", "shared.akamai.steamstatic.com", "steamstatic.com", "steamcdn-a.akamaihd.net" })
            check($"E10: um endereço que o AvatarUrl aceita ({h}) está na lista", Steam.AvatarUrl($"https://{h}/x.jpg") && Contacts.Listed(h), "");
        check("E10: o que o AvatarUrl recusa continua fora (a lista não ficou larga de mais)", !Steam.AvatarUrl("https://steamstatic.com.evil.example/x.jpg")
            && !Contacts.Listed("steamstatic.com.evil.example") && !Contacts.Listed("evilsteamstatic.com"), "");
        // github.com/.../releases/download/... responde com um redirect para os servidores de ficheiros do GitHub
        check("E10: o download de uma atualização (o redirect do GitHub) está na lista", Contacts.Listed("objects.githubusercontent.com") && Contacts.Listed("release-assets.githubusercontent.com")
            && Contacts.All.Single(c => c.Hosts.Contains("github.com")).Shown.Contains("*.githubusercontent.com"), "");
        var doc = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "TELEMETRY.md"));
        var sec = doc[doc.IndexOf("\n## What the app contacts", StringComparison.Ordinal)..];
        check("E10: o docs/TELEMETRY.md mostra os mesmos endereços, os dos redirects também", Contacts.Shown.All(h => sec.Contains($"`{h}`")), "");
        check("E10: a página mostra os endereços dos redirects", MainWindow.ContactLines(new Contacts.State(true, true, true, true, true, true)).Any(l => l.Hosts.Contains("*.githubusercontent.com"))
            && MainWindow.ContactLines(new Contacts.State(true, true, true, true, true, true)).Any(l => l.Hosts.Contains("steamcdn-a.akamaihd.net")), "");

        // D15: um jogador seguido em Servers lê o perfil em steamcommunity.com de 2 em 2 minutos, com Accounts e Profiles desligadas
        var regions = new Contacts.State(true, true, false, true, false, false);
        string Community(Contacts.State s) => MainWindow.ContactLines(s).Single(l => l.Hosts.StartsWith("steamcommunity.com")).On;
        check("D15: com um jogador seguido a linha do steamcommunity.com diz On now", Community(regions with { Following = true }) == "On now", "");
        check("D15: sem ninguém seguido (e Accounts e Profiles desligadas) diz Off now", Community(regions) == "Off now", "");
        check("D15: o texto diz porquê", Contacts.All.Any(c => c.Hosts.Contains("steamcommunity.com") && c.What.Contains("a player you flag or follow on Servers")), "");
        var contacts = Src("Views", "MainWindow.Contacts.cs");
        check("D15: seguir conta só com a Servers ligada (sem ela o QueryServers não chega ao CheckFollowed)", contacts.Contains("_s.PartPhone && _flags.Any(f => f.Follow)")
            && Src("Views", "MainWindow.Players.cs").Contains("ShowContacts();   // D15"), "");
        check("D15: o seguimento só corre depois da porta da Servers", Body(Src("Views", "MainWindow.Servers.cs"), "async Task QueryServers(").Contains("await CheckFollowed();")
            && Body(Src("Views", "MainWindow.Servers.cs"), "async Task QueryServers(").Contains("if (_demo || !ServersAsked(_s.Parts)) return;"), "");
        foreach (var lang in new[] { "pt-BR", "es", "ru", "tr" })
        {
            var tr = Loc.Load(lang);
            var what = Contacts.All.Single(c => c.Hosts.Contains("steamcommunity.com")).What;
            check($"D15: {lang} tem o texto novo da linha do Steam", tr.TryGetValue(what, out var v) && v.Length > 0 && !tr.ContainsKey("Profiles, pictures and bans of your Steam accounts."), "");
        }
    }

    // ---------------- E6: a bandeja com a Firewall do Windows desligada
    static void Bandeja(Action<string, bool, string> check)
    {
        var (text, warn) = MainWindow.TrayRegionToast(30, 27, false, false, "Windows Firewall is off.", false);
        check("E6: com a Firewall desligada a notificação diz o que a página diz, em aviso", warn
            && text == "Windows Firewall is off. The rule is in place, but Windows doesn't enforce it until the Firewall is back on." && !text.Contains("can play in"), text);
        var (ok, okWarn) = MainWindow.TrayRegionToast(30, 27, false, false, null, false);
        check("E6: com a Firewall ligada fica como estava", !okWarn && ok == MainWindow.TrayRegionLine(30, 27, false, false, false), ok);
        var (all, allWarn) = MainWindow.TrayRegionToast(30, 0, false, false, "Windows Firewall is off.", true);
        check("E6: Allow all com a Firewall desligada não tem regra que avisar (como a página)", !allWarn && all.StartsWith(MainWindow.TrayRegionLine(30, 0, false, false, false)), all);
        check("E6: o comando da bandeja usa esse texto", Src("Views", "MainWindow.Tray.cs").Contains("TrayRegionToast(state.Rows.Count, state.Rows.Count(r => !r.Allowed), state.Error != null, state.NoGame, _last?.FirewallProblem, state.Game.IsRunning);"), "");
    }

    static void Janela(Action<string, bool, string> check)
    {
        // Sem o construtor, um toast rebenta logo (ToastText não existe): rebentar é ter chegado ao toast
        static bool Toasts(Action a)
        {
            try { a(); return false; }
            catch (TargetInvocationException) { return true; }
        }

        // ---------------- E2: sem avisos do telemóvel nem contagem de dados com ele desligado
        var phone = new Adapter { Index = 7, Id = "{phone}", Up = true, IsPhone = true, LocalIp = "192.168.42.47" };
        var rep = new GuardReport { Candidate = phone, EffectiveMode = "off" };
        check("E2: os dados móveis não se contam com o telemóvel desligado", MainWindow.DataAdapter(false, false, rep) == null
            && MainWindow.DataAdapter(false, true, rep) == phone && MainWindow.DataAdapter(true, true, rep) == null, "");
        check("E2: o tique conta pelo mesmo", Src("Views", "MainWindow.Tray.cs").Contains("var a = DataAdapter(_s.NoPhone, _s.PartPhone, _last);"), "");
        check("E2: os avisos do telemóvel só com ele ligado (o demo tem tudo)", !MainWindow.PhoneNotices(new Settings { PartPhone = false }.Parts, false)
            && MainWindow.PhoneNotices(new Settings().Parts, false) && MainWindow.PhoneNotices(new Settings { PartPhone = false }.Parts, true), "");

        var off = Window(new Settings { PartPhone = false });
        Set(off, "_servers", new ObservableCollection<ServerItem>());
        Set(off, "_addOffered", new HashSet<string>());
        var offToast = Toasts(() => Call(off, "OfferAddJoined", "203.0.113.20:27015"));
        check("E2: entrar num servidor fora da lista não oferece o Add com o telemóvel desligado", !offToast && ((HashSet<string>)Get(off, "_addOffered")!).Count == 0, "");
        var on = Window(new Settings());
        Set(on, "_servers", new ObservableCollection<ServerItem>());
        Set(on, "_addOffered", new HashSet<string>());
        check("E2: com o telemóvel ligado oferece (o caminho de antes)", Toasts(() => Call(on, "OfferAddJoined", "203.0.113.20:27015"))
            && ((HashSet<string>)Get(on, "_addOffered")!).Contains("203.0.113.20:27015"), "");

        var lines = new List<string>();
        void Line(LogEntry e) { lines.Add(e.Text); }
        Log.Added += Line;
        bool kickToast;
        try
        {
            var kick = new Disconnect(KickKind.Kick, "Disconnect: Kicked by Console (aud2 " + Guid.NewGuid().ToString("N")[..6] + ").", "203.0.113.20:27015");
            kickToast = Toasts(() => off.GetType().GetMethod("OnKicked", Inst, new[] { typeof(Disconnect) })!.Invoke(off, new object[] { kick }));
        }
        finally { Log.Added -= Line; }
        check("E2: um kick com o telemóvel desligado vai ao Log, sem toast, sem Add e sem oferta de rejoin", !kickToast
            && lines.Any(l => l.StartsWith("CS2 console (kicked from 203.0.113.20:27015)")) && ((HashSet<string>)Get(off, "_addOffered")!).Count == 0, string.Join(" | ", lines));
        var kickSrc = Src("Views", "MainWindow.Kick.cs");
        check("E2: o caminho calado vem antes do som, e as marcas de ban continuam (são da Accounts)",
            Body(kickSrc, "void OnKicked(Disconnect d)").Contains("if (!PhoneNotices(_s.Parts, _demo)) { KickedQuietly(d, server, inList, what); return; }\n        if (kind != KickKind.Full) System.Media.SystemSounds.Hand.Play();")
            && Body(kickSrc, "void KickedQuietly(").Contains("if (inList != null) MarkServerBan(acc, inList, d.Minutes, ServersSeeIp());")
            && Body(kickSrc, "void KickedQuietly(").Contains("else MarkServerBan(acc, server, null, null, d.Minutes, ServersSeeIp());"), "");
        check("E2: o No Steam logon e o IP banido não avisam com o telemóvel desligado", Body(kickSrc, "void OnNoSteamLogon(").Contains("if (notices) Toast(NoSteamLogonToast(OnHome, said), Tone.Error);")
            && Body(kickSrc, "void WarnBannedIpJoin(").Contains("if (PhoneNotices(_s.Parts, _demo)) Toast(text, Tone.Warn);"), "");

        // ---------------- E3: a Profiles desligada só lembra as contas novas
        const string a = "76561198000000001", b = "76561198000000002";
        var pw = Window(new Settings { PartProfiles = false, ProfileAutoTemplateId = "tpl" });
        Set(pw, "_profKnown", new List<string> { a });
        Set(pw, "_steamIds", new List<string> { a, b });
        var held = (bool)Call(pw, "ProfilesOffRemember")!;
        var known = (List<string>)Get(pw, "_profKnown")!;
        check("E3: com a Profiles desligada a conta nova fica só lembrada (o tique para aí: sem pergunta nem trabalho de perfil)", held && known.Contains(b), string.Join(",", known));
        var again = known.ToList();
        check("E3: ligar a Profiles depois não a trata como nova", MainWindow.NewAccounts(ref again, new[] { a, b }).Count == 0, "");
        ((Settings)Get(pw, "_s")!).PartProfiles = true;
        check("E3: com a Profiles ligada o tique segue como antes", !(bool)Call(pw, "ProfilesOffRemember")!, "");
        check("E3: é a primeira coisa do WatchNewAccounts", Body(Src("Views", "MainWindow.Profiles.cs"), "async void WatchNewAccounts()").Contains("{\n        if (ProfilesOffRemember()) return;\n        if (_demo"), "");

        // ---------------- E4: desligar o telemóvel para o servidor do adb que a app arrancou
        var adbUsed = typeof(Adb).GetField("_used", BindingFlags.NonPublic | BindingFlags.Static)!;
        var was = adbUsed.GetValue(null);
        var probes = new List<string>();
        var pwas = PhoneWork.Probe;
        PhoneWork.Probe = what => { probes.Add(what); return false; };   // conta sem correr nada
        try
        {
            adbUsed.SetValue(null, @"C:\pickroute-test-nope\adb.exe");
            var ph = Window(new Settings { PartPhone = false });
            Call(ph, "PhonePartOff");
            check("E4: desligar o telemóvel manda um kill-server ao adb da app", probes.Count == 1 && probes[0] == "adb-cleanup kill-server" && adbUsed.GetValue(null) == null, string.Join(" | ", probes));
            Call(ph, "PhonePartOff");
            check("E4: uma vez: já parado, não se manda outra vez (nem ao fechar)", probes.Count == 1, string.Join(" | ", probes));
        }
        finally { PhoneWork.Probe = pwas; adbUsed.SetValue(null, was); }
        check("E4: o SetPart chama-o ao desligar o telemóvel", Body(Src("Views", "MainWindow.Parts.cs"), "void SetPart(").Contains("else if (part == AppPart.Phone && !_demo) PhonePartOff();"), "");

        // ---------------- E5: a espera por vaga não pergunta com a Servers desligada
        var sw = Window(new Settings { PartPhone = false, Mode = "home" });
        var srv = new ServerItem { Ip = "203.0.113.30", Port = 27015 };
        Set(sw, "_slotServer", srv);
        Set(sw, "_servers", new ObservableCollection<ServerItem> { srv });
        Set(sw, "_last", new GuardReport { Adapters = new() { new Adapter { Index = 18, Up = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1" } }, PcDefaultIndex = 18 });
        var task = (Task)Call(sw, "SlotCheck")!;
        check("E5: com a Servers desligada a espera não pergunta ao servidor (acaba logo, sem QueryOne)", task.IsCompletedSuccessfully && !(bool)Get(sw, "_slotChecking")!, task.Status.ToString());
        check("E5: e desligar o telemóvel para a espera", Body(Src("Views", "MainWindow.Parts.cs"), "void PhonePartOff()").Contains("StopSlotWait();")
            && Body(Src("Views", "MainWindow.Servers.cs"), "async Task SlotCheck()").Contains("if (!ServersAsked(_s.Parts)) return;"), "");

        // ---------------- D5: a Valve tirou da lista a última região ligada
        RegionInfo R(string id) => new(id, id, id, "PT", "Europe", new[] { id }, new[] { "198.51.100." + id.Length });
        var infos = new List<RegionInfo> { R("fra"), R("lisb") };
        check("D5: todas as regiões da lista bloqueadas é o caso a recusar", Regions.BlocksAll(infos, new[] { "fra", "lisb", "gone" }) && !Regions.BlocksAll(infos, new[] { "fra" })
            && !Regions.BlocksAll(new List<RegionInfo>(), new[] { "fra" }), "");
        var rs = new Settings { BlockedRegions = new() { "fra", "lisb" }, RegionsRevision = 1 };
        var rw = Window(rs);
        Set(rw, "_regionGate", new SemaphoreSlim(1));
        var stateType = typeof(MainWindow).GetNestedType("RegionGameState", BindingFlags.NonPublic)!;
        var state = Activator.CreateInstance(stateType, RegionGames.Cs2, rs)!;
        stateType.GetField("Infos")!.SetValue(state, infos);
        stateType.GetField("Config")!.SetValue(state, new SdrConfig { Revision = 2 });
        stateType.GetField("RuleOn")!.SetValue(state, true);
        var warned = new List<string>();
        void Warn(LogEntry e) { if (e.Text.StartsWith("Regions: none of the regions left on")) warned.Add(e.Text); }
        Log.Added += Warn;
        try
        {
            ((Task)Call(rw, "ApplyRegions", state, true)!).GetAwaiter().GetResult();
            ((Task)Call(rw, "ApplyRegions", state, true)!).GetAwaiter().GetResult();
        }
        finally { Log.Added -= Warn; }
        check("D5: a regra que bloqueava tudo não se escreve e o Log diz porquê, uma vez por lista", warned.Count == 1 && warned[0].Contains("Turn a region on, or press Allow all"), string.Join(" | ", warned));
        check("D5: nada mudou: a regra de antes fica, a revisão também (a próxima leitura volta a ver)", (bool)stateType.GetField("RuleOn")!.GetValue(state)! && rs.RegionsRevision == 1
            && stateType.GetField("Error")!.GetValue(state) == null, "");
        var reg = Src("Views", "MainWindow.Regions.cs");
        check("D5: o SetBlocked e o ApplyRegions usam a mesma regra, e o 30 s não 'repõe' a regra que ficou", Body(reg, "async Task<bool> SetBlocked(").Contains("if (Regions.BlocksAll(state.Infos, blocked))")
            && Body(reg, "async Task ApplyRegions(").Contains("if (Regions.BlocksAll(infos, blocked))")
            && reg.Contains("else if (state.RuleOn && _regionGate.CurrentCount > 0 && !Regions.BlocksAll(state.Infos, blocked))"), "");
    }

    // ---------------- E7, E8, E9 e D9 (o sim do dono a 28 nov., depois da primeira ronda)
    static void Ronda2(Action<string, bool, string> check)
    {
        RegionInfo R(string id, string continent = "Europe") => new(id, id, id, "PT", continent, new[] { id }, new[] { "198.51.100." + id.Length });
        RegionQuality Q(int lost, int avg) => new(20, lost, avg, 1);
        var stateType = typeof(MainWindow).GetNestedType("RegionGameState", BindingFlags.NonPublic)!;
        object State(Settings s, params (string Id, int Ping)[] rows)
        {
            var st = Activator.CreateInstance(stateType, RegionGames.Cs2, s)!;
            stateType.GetField("Infos")!.SetValue(st, rows.Select(r => R(r.Id)).ToList());
            stateType.GetField("Config")!.SetValue(st, new SdrConfig { Revision = 3 });
            var list = (ObservableCollection<RegionItem>)stateType.GetField("Rows")!.GetValue(st)!;
            foreach (var r in rows) list.Add(new RegionItem { Info = R(r.Id), PingMs = r.Ping });
            return st;
        }

        // ---------------- E7: Closest 3 da bandeja a medir, depois Allow all: fica o último clique
        var asks = new MainWindow.TrayAsks();
        var closest = asks.Begin();
        var allow = asks.Begin();
        check("E7: o último pedido da bandeja é o que conta", !asks.Latest(closest) && asks.Latest(allow), "");
        var s7 = new Settings { BlockedRegions = new() { "fra" } };
        var w7 = Window(s7);
        Set(w7, "_demo", true);   // o demo não mede nem escreve na Firewall: a ordem é o que se testa
        var st7 = State(s7, ("fra", -2), ("ams", -2), ("lis", -2), ("mad", -2));
        var lines = new List<string>();
        void Line(LogEntry e) { lines.Add(e.Text); }
        Log.Added += Line;
        bool allowed, picked;
        try
        {
            allowed = ((Task<bool>)Call(w7, "AllowAll", st7)!).GetAwaiter().GetResult();
            picked = ((Task<bool>)Call(w7, "Closest3", st7, true, (Func<bool>)(() => asks.Latest(closest)))!).GetAwaiter().GetResult();
        }
        finally { Log.Added -= Line; }
        check("E7: o Closest 3 que acaba de medir depois de um Allow all não muda nada (BlockedRegions vazio no fim)", allowed && !picked && s7.BlockedRegions.Count == 0
            && lines.Any(l => l.Contains("Closest 3 from the notification area menu changed nothing")), string.Join(" | ", lines));
        var tray = Src("Views", "MainWindow.Tray.cs");
        var body = Body(Src("Views", "MainWindow.Regions.cs"), "async Task<bool> Closest3(");
        check("E7: a pergunta vem logo depois de medir e antes do SetBlocked; o primeiro a acabar já não cala o seguinte",
            body.IndexOf("if (stillWanted?.Invoke() == false)", StringComparison.Ordinal) > body.IndexOf("await PingRegions(quiet: true, state);", StringComparison.Ordinal)
            && body.IndexOf("if (stillWanted?.Invoke() == false)", StringComparison.Ordinal) < body.IndexOf("return await SetBlocked(", StringComparison.Ordinal)
            && tray.Contains("var ask = _trayAsks.Begin();") && tray.Contains("finally { if (_trayAsks.Latest(ask)) _trayRegionsAsked = null; }"), "");

        // ---------------- E8: "Europe only" aplica o continente que a linha mostrava
        var menu = MainWindow.TrayLayout("x", false, false, regions: new MainWindow.TrayRegions("CS2 can play in 30 of 30 regions", true, "Europe", Array.Empty<RegionPreset>(), true));
        var line = menu.Single(l => l.Text == "Europe only");
        // depois de o menu abrir, uma ronda de pings dá a Ásia como a mais perto: a linha continua a ser a da Europa
        var after = Regions.HomeContinent(new[] { R("fra"), R("sgp", "Asia") }, new Dictionary<string, int> { ["sgp"] = 10, ["fra"] = 60 }, "PT");
        check("E8: a chave da linha leva o continente que ela mostra", after == "Asia" && MainWindow.TrayContinent(line.Key) == "Europe" && MainWindow.TrayChangesRegions(line.Key)
            && MainWindow.TrayContinent("continent:") == null && MainWindow.TrayContinent("closest") == null, line.Key);
        check("E8: o comando usa o da linha, não o de agora", tray.Contains("_ when TrayContinent(key) is string continent => await ContinentOnly(state, continent),")
            && !tray.Contains("ContinentOnly(state, ContinentOf(state))"), "");
        check("E8: as estatísticas contam Tray_continent, sem o continente", Body(tray, "void TrayCommand(string key)").Contains("TrayContinent(line) != null ? \"continent\" : line;"), "");

        // ---------------- E9: Ping under com as regras do Closest 3
        var rows = new (string, int, RegionQuality?)[] { ("a", 30, Q(0, 25)), ("b", 5, null), ("c", 60, Q(0, 45)), ("d", 20, Q(5, 15)) };
        var under = Regions.UnderOfRound(rows!, testRound: true, 40);
        check("E9: depois do teste só conta a ronda do teste (a média), sem o ping antigo de 5 ms nem a fraca por perda", under.Ids.SequenceEqual(new[] { "a" }) && under.FromTest && under.Valid == 2, string.Join(",", under.Ids));
        var refresh = Regions.UnderOfRound(rows!, testRound: false, 40);
        check("E9: depois de um Refresh, o ping desse Refresh", refresh.Ids.SequenceEqual(new[] { "b", "d", "a" }) && !refresh.FromTest, string.Join(",", refresh.Ids));
        var s9 = new Settings();
        var w9 = Window(s9);
        Set(w9, "_protOn", true);   // agora pelo telemóvel; os números foram medidos sem ele
        var st9 = State(s9, ("fra", 20), ("ams", 25), ("lis", 30));
        stateType.GetField("PingedHome")!.SetValue(st9, true);
        var stale = (bool)Call(w9, "RoundStale", st9)!;
        var pick9 = Regions.UnderOfRound(((IEnumerable<(string, int, RegionQuality)>)typeof(MainWindow).GetMethod("ClosestRows", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new[] { st9 })!)!, false, 100);
        check("E9: números de outra ligação: o aviso do Refresh e nada muda", stale && pick9.Ids.Count == 3
            && MainWindow.PingUnderRefusal(stale, pick9, 100, "x") == "The ping on the page was measured on another connection. Press Refresh to measure it on the one the game uses now."
            && MainWindow.PingUnderRefusal(false, pick9, 100, "x") == null, "");
        var regs = Src("Views", "MainWindow.Regions.cs");
        check("E9: o botão passa pela mesma porta e pela mesma ronda antes do SetBlocked", Body(regs, "async Task<bool> PingUnder(").Contains("Regions.UnderOfRound(ClosestRows(state), TestIsNewest(state), max)")
            && Body(regs, "async Task<bool> PingUnder(").Contains("if (PingUnderRefusal(RoundStale(state), pick, max, MeasureFirst) is string no) { Toast(no, false); return false; }")
            && Body(regs, "void RegionsUnder_Click(").Contains("_ = PingUnder(_regionGame, (int)RegionsMaxPing.Value);"), "");

        // ---------------- D9: uma ronda sem respostas também fica antiga
        check("D9: uma ronda sem respostas conta como medida, uma por medir não", MainWindow.AnyMeasured(new[] { -1, -1 }, 0) && !MainWindow.AnyMeasured(new[] { -2, -2 }, 0)
            && MainWindow.AnyMeasured(new[] { -2 }, 3), "");
        var st9b = State(s9, ("fra", -1), ("ams", -1));
        stateType.GetField("PingedHome")!.SetValue(st9b, true);
        check("D9: sem respostas, medida em casa e agora pelo telemóvel, fica antiga (antes não ficava)", (bool)Call(w9, "RoundStale", st9b)!
            && !MainWindow.PingsStale(false, true, false), "");
        check("D9: a linha da página, o Copy diagnostics e a nova medição ao mudar de ligação contam a ronda sem respostas",
            regs.Contains("var pinged = AnyMeasured(state);") && Src("Views", "MainWindow.RegionDiag.cs").Contains("var pinged = AnyMeasured(state);")
            && regs.Contains("if (_demo || state.Pinging || state.Testing || !RoundStale(state)) return;"), "");
    }

    // ---------------- D12: a pré-visualização logo depois da meia-noite UTC conta os mesmos dias ativos que o envio
    static void MeiaNoite(Action<string, bool, string> check)
    {
        const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
        var root = Path.Combine(Path.GetTempPath(), "pickroute-aud2-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "stats.json");
        var oldSender = Telemetry.TestSend;
        string? sent = null;
        try
        {
            Telemetry.TestSend = (url, json) => { if (url.EndsWith("/v1", StringComparison.Ordinal)) sent = json; return Task.FromResult(true); };
            Telemetry.Start(false, () => ("home", "none", new Dictionary<string, int>()), true, file);
            var st = typeof(Telemetry).GetField("_st", Static)!.GetValue(null)!;
            // o último dia ativo é ontem: a app ficou aberta depois da meia-noite e o tique de 5 min ainda não marcou hoje
            var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            st.GetType().GetProperty("Active")!.SetValue(st, new List<string> { yesterday });
            var preview = Telemetry.NextSends()!.Report;
            var kept = (List<string>)st.GetType().GetProperty("Active")!.GetValue(st)!;
            check("D12: ver não marca o dia (só o envio o faz)", kept.Count == 1 && kept[0] == yesterday, string.Join(",", kept));
            ((Task)typeof(Telemetry).GetMethod("Send", Static)!.Invoke(null, null)!).GetAwaiter().GetResult();
            using var shown = System.Text.Json.JsonDocument.Parse(preview);
            using var transmitted = System.Text.Json.JsonDocument.Parse(sent ?? "{}");
            var a = shown.RootElement.TryGetProperty("active7", out var x) ? x.GetInt32() : -1;
            var b = transmitted.RootElement.TryGetProperty("active7", out var y) ? y.GetInt32() : -2;
            check("D12: depois da meia-noite a pré-visualização tem os mesmos dias ativos do envio", a == b && a == 2, $"{a}/{b}");
        }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.Start(false, () => (null, null, new()), false, file);
            Telemetry.TestSend = oldSender;
            try { Directory.Delete(root, true); } catch { }
        }
        check("D12: o envio e a pré-visualização usam a mesma lista de dias", Telemetry.ActiveWith(new[] { "2026-11-27" }, new DateTime(2026, 11, 28, 0, 1, 0, DateTimeKind.Utc))
            .SequenceEqual(new[] { "2026-11-27", "2026-11-28" }) && Src("Core", "Telemetry.cs").Contains("static void MarkActive(State st, DateTime utcNow) => st.Active = ActiveWith(st.Active, utcNow);"), "");
    }
}
