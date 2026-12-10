#nullable enable
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// Rotas do Guard, regra das regiões, bandeja e Ping under, um teste por correção, cada um falhava antes dela: o Guard desligado só
// apaga as rotas do owned.json; a limpeza só se dá por feita com a tabela lida e as rotas fora; a regra nunca deixa a última região
// permitida sem relays; a página e a bandeja dizem que a regra é a da lista anterior; o Ping under recusa números de outra ligação;
// um segundo Closest 3 da bandeja espera a medição do primeiro; o mapa de cliques começa nos 104 da barra lateral.
// Os campos novos leem-se por reflexão, para o ficheiro compilar também no código de antes (e aí falhar).
static class RotasRegioesTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static MainWindow Window(Settings s) { var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); Set(w, "_s", s); return w; }
    static void Set(object o, string name, object? v) => o.GetType().GetField(name, Inst)!.SetValue(o, v);
    static object? Get(object o, string name) => o.GetType().GetField(name, Inst)?.GetValue(o);
    static object? Call(object o, string name, params object?[] a) => o.GetType().GetMethod(name, Inst)!.Invoke(o, a);
    static bool Try(Func<bool> f) { try { return f(); } catch { return false; } }

    public static void Run(Action<string, bool, string> check)
    {
        GuardF1F2(check).GetAwaiter().GetResult();
        F3(check);
        F7(check);
        SobraDaRegra(check);
        Exception? error = null;
        var t = new Thread(() => { try { Janela(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Rotas e regiões: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
    }

    static string OwnedFile(params string[] routes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-rotas-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        var file = Path.Combine(dir, "owned.json");
        Store.Save(file, new Guard.OwnedState { Routes = routes.ToList(), MetricIf = -1, Boot = DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64) });
        return file;
    }

    // ---------------- O Guard com a parte do telemóvel desligada (o No phone e a proteção desligada)
    static async Task GuardF1F2(Action<string, bool, string> check)
    {
        var phone = new Adapter { Index = 7, Name = "Phone", Id = "{phone}", Up = true, IsPhone = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" };
        var home = new Adapter { Index = 18, Name = "Wi-Fi", Id = "{home}", Up = true, IsWifi = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1" };
        var adapters = new List<Adapter> { phone, home };
        var ours = new Net.Route("203.0.113.9/32", 7, "192.168.42.129");
        var other = new Net.Route("198.51.100.7/32", 7, "192.168.42.129");   // de outro programa, pelo gateway do telemóvel
        var server = new Net.Route("203.0.113.50/32", 7, "192.168.42.129");  // um servidor da lista, mas não posto pela app
        var s = new Settings { PartPhone = false, KeepPcOffPhone = false, Mode = "servers" };
        Task<ProcResult> Ps(string a, int ms) => Task.FromResult(new ProcResult(0, ""));
        // fwProblem posto com o serviço da Firewall parado: o teste nunca chama a Firewall deste PC (desligada num perfil, as regras já saem)
        async Task HomeMode(Guard g)
        {
            Set(g, "_fwIssue", FirewallIssue.ServiceStopped);
            await (Task<GuardReport>)typeof(Guard).GetMethod("HomeMode", Inst)!
                .Invoke(g, new object?[] { s, new List<string> { "203.0.113.50" }, adapters, null, "The Windows Defender Firewall service isn't running (test).", false, "home", Distrust.None })!;
        }
        string? Sig(Guard g) => (string?)Get(g, "_fwSignature");

        // Só sai a rota do owned.json
        var deleted = new List<string>();
        var table = new List<Net.Route> { ours, other, server };
        var g1 = new Guard(OwnedFile(RouteKey.Of(ours).ToString()), Ps, new Guard.RouteTable(() => Task.FromResult(table),
            rt => { deleted.Add(rt.Prefix); return Task.FromResult(new ProcResult(0, "")); }));
        await HomeMode(g1);
        check("Guard sem telemóvel: com o telemóvel desligado só sai a rota que o owned.json diz ser da app (nem a de outro programa, nem um servidor que a app não pôs)",
            deleted.SequenceEqual(new[] { "203.0.113.9/32" }) && g1.Owned().Routes.Count == 0, string.Join(", ", deleted));
        check("Guard sem telemóvel: o --restore continua a reconhecer as rotas da app pela forma (owned.json perdido)",
            Guard.IsOurs(server, new HashSet<string>(), adapters, -1, new HashSet<string> { "203.0.113.50" })
            && Body(Repo("src", "Core", "Network", "Guard.cs"), "public Task<string> RestoreAll(").Contains("await DeleteOurs(routes, adapters, _ => true, set);"), "");

        // A tabela por ler não é "as rotas saíram"
        var lists = 0;
        List<Net.Route>? now = null;
        var refuse = false;
        var warned = new List<string>();
        void Warn(LogEntry e) { if (e.Text.StartsWith("The route table couldn't be read")) warned.Add(e.Text); }
        var g2 = new Guard(OwnedFile(RouteKey.Of(ours).ToString()), Ps, new Guard.RouteTable(() => { lists++; return Task.FromResult(now!); },
            rt => Task.FromResult(refuse ? new ProcResult(1, "Access is denied.") : new ProcResult(0, ""))));
        Log.Added += Warn;
        try
        {
            await HomeMode(g2);
            var afterNull = Sig(g2);
            await HomeMode(g2);   // logo a seguir: espera o minuto, não lê a tabela outra vez
            check("Guard sem telemóvel: com a tabela por ler a limpeza não se dá por feita e tenta-se outra vez daqui a um minuto (o Log diz uma vez)",
                afterNull == null && lists == 1 && (DateTime)Get(g2, "_homeRetryAt")! > DateTime.Now && warned.Count == 1, $"{afterNull} {lists} {warned.Count}");
            // o Windows recusa apagar a rota: continua por fazer
            now = new List<Net.Route> { ours };
            refuse = true;
            Set(g2, "_homeRetryAt", default(DateTime));
            await HomeMode(g2);
            check("Guard sem telemóvel: uma rota que o Windows não apagou também deixa a limpeza por fazer (e a rota continua da app)",
                Sig(g2) == null && lists == 2 && g2.Owned().Routes.Contains(RouteKey.Of(ours).ToString()), $"{Sig(g2)} {lists}");
            refuse = false;
            Set(g2, "_homeRetryAt", default(DateTime));
            await HomeMode(g2);
            var done = Sig(g2);
            await HomeMode(g2);
            check("Guard sem telemóvel: com a tabela lida e a rota fora, fica feita e não se repete", done == "home|fw-off" && lists == 3 && g2.Owned().Routes.Count == 0
                && (DateTime)Get(g2, "_homeRetryAt")! == default, $"{done} {lists}");
        }
        finally { Log.Added -= Warn; }
    }

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    // ---------------- Duas cidades com o mesmo IPv4 (portas diferentes)
    static void F3(Action<string, bool, string> check)
    {
        RegionInfo R(string id, params string[] ips) => new(id, id, id, "PT", "Europe", new[] { id }, ips);
        var shared = new List<RegionInfo> { R("fra", "198.51.100.1"), R("par", "198.51.100.1") };
        check("Regra das regiões: deixar ligada só uma cidade cujo relay uma bloqueada também tem bloqueia todas (recusa-se)",
            Regions.BlocksAll(shared, new[] { "par" }) && Regions.AllowedIps(shared, new[] { "par" }).Count == 0, "");
        var own = new List<RegionInfo> { R("fra", "198.51.100.1", "198.51.100.2"), R("par", "198.51.100.1") };
        check("Regra das regiões: com um relay só dela fica um destino aberto, e isso é permitido",
            !Regions.BlocksAll(own, new[] { "par" }) && Regions.AllowedIps(own, new[] { "par" }).SequenceEqual(new[] { "198.51.100.2" }), "");
        check("Regra das regiões: nada bloqueado nunca é bloquear tudo", !Regions.BlocksAll(shared, Array.Empty<string>()), "");
    }

    /// <summary>Grava os pedidos ao broker; só o RemoveRule conta.</summary>
    sealed class Remocoes : INetworkBroker
    {
        public readonly List<string> Removed = new();
        public void ApplyRule(Firewall.FwRule rule) { }
        public void RemoveRule(string name) => Removed.Add(name);
        public int BlockEverySource(string name) => 0;
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));
    }

    // ---------------- Uma regra de regiões deixada por outra cópia: o Log só diz que saiu quando saiu
    // Sem admin, o Log dizia "Access is denied" e logo a seguir "removed a leftover CS2 rule", com a regra ainda na Firewall.
    static void SobraDaRegra(Action<string, bool, string> check)
    {
        var m = typeof(MainWindow).GetMethod("RemoveLeftoverRule", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var game = RegionGames.Cs2;
        (bool Removed, string Line) Run(INetworkBroker net, bool admin, Func<IEnumerable<string>> read) =>
            m?.Invoke(null, new object[] { net, game, admin, read }) is ValueTuple<bool, string> r ? r : (true, "<sem RemoveLeftoverRule>");

        var semAdmin = new Remocoes();
        var lidas = 0;
        var (saiu, linha) = Run(semAdmin, false, () => { lidas++; return new List<string> { game.RuleName }; });
        check("Regiões: sem admin a sobra nem se tenta tirar e o Log diz que ficou e porquê, sem dizer que saiu",
            m != null && !saiu && semAdmin.Removed.Count == 0 && lidas == 0 && linha.Contains("still in the Firewall") && linha.Contains("administrator") && !linha.Contains("removed a leftover"), linha);

        var recusou = new Remocoes();
        (saiu, linha) = Run(recusou, true, () => new List<string> { game.RuleName });
        check("Regiões: com admin, se a regra continua lá depois de a tirar, o Log não diz que saiu",
            !saiu && recusou.Removed.SequenceEqual(new[] { game.RuleName }) && linha.Contains("still in the Firewall") && !linha.Contains("removed a leftover"), linha);

        (saiu, linha) = Run(new Remocoes(), true, () => new FirewallRules { Error = "Access is denied" });
        check("Regiões: com a Firewall por ler depois de tirar, também não diz que saiu", !saiu && !linha.Contains("removed a leftover"), linha);

        var tirou = new Remocoes();
        (saiu, linha) = Run(tirou, true, () => new List<string>());
        check("Regiões: com admin e a regra fora, o Log diz que a tirou", saiu && tirou.Removed.Count == 1 && linha == "Regions: removed a leftover CS2 rule from another copy of the app.", linha);

        var src = Repo("src", "Views", "MainWindow.Regions.cs");
        check("Regiões: o arranque usa RemoveLeftoverRule e escreve a falha uma só vez",
            src.Contains("RemoveLeftoverRule(NetworkBroker.Current, game, Adb.Elevated, Firewall.Remaining)") && src.Contains("else Log.WarnOnce(\"regions-leftover|\" + game.RuleName, line);")
            && !src.Contains("NetworkBroker.Current.RemoveRule(state.Game.RuleName));\n                Log.Warn("), "");
    }

    // ---------------- O mapa de cliques começa na coluna de 104 da janela
    static void F7(Action<string, bool, string> check)
    {
        var side = typeof(Telemetry).GetField("PageSideBar")?.GetValue(null);
        check("Mapa de cliques: um clique na barra lateral (x = 96, e a 120 com o zoom a 1,25) não conta na página",
            Telemetry.PageCell(96, 10, 1240) == null && Telemetry.PageCell(120 / 1.25, 10, 1240 / 1.25) == null && Telemetry.PageCell(104, 10, 1240) == "s0,0",
            Telemetry.PageCell(96, 10, 1240) ?? "null");
        check("Mapa de cliques: a app, a janela e o dashboard usam o mesmo limite (104)", side is 104.0
            && Repo("src", "MainWindow.xaml").Contains("<ColumnDefinition x:Name=\"SideColumn\" Width=\"104\"/>")
            && Repo("worker", "stats", "dashboard", "ui-map.js").Contains("W: 1240, H: 800, X0: 104,")
            && Repo("worker", "stats", "src", "assets.js").Contains("W: 1240, H: 800, X0: 104,"), side?.ToString() ?? "null");
    }

    // ---------------- A janela sem o construtor (como a Auditoria2Tests)
    static void Janela(Action<string, bool, string> check)
    {
        var stateType = typeof(MainWindow).GetNestedType("RegionGameState", BindingFlags.NonPublic)!;
        RegionInfo R(string id, int n) => new(id, id, id, "PT", "Europe", new[] { id }, new[] { "198.51.100." + n });
        object State(Settings s, params (string Id, int Ping)[] rows)
        {
            var st = Activator.CreateInstance(stateType, RegionGames.Cs2, s)!;
            stateType.GetField("Infos")!.SetValue(st, rows.Select((r, i) => R(r.Id, i + 1)).ToList());
            stateType.GetField("Config")!.SetValue(st, new SdrConfig { Revision = 3 });
            var list = (ObservableCollection<RegionItem>)stateType.GetField("Rows")!.GetValue(st)!;
            foreach (var (r, i) in rows.Select((r, i) => (r, i))) list.Add(new RegionItem { Info = R(r.Id, i + 1), PingMs = r.Ping });
            return st;
        }
        void Field(object st, string name, object? v) => stateType.GetField(name)!.SetValue(st, v);
        ObservableCollection<RegionItem> Rows(object st) => (ObservableCollection<RegionItem>)stateType.GetField("Rows")!.GetValue(st)!;
        var phone = new Adapter { Index = 7, Up = true, IsPhone = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" };
        var wifi = new Adapter { Index = 18, Up = true, IsWifi = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1" };

        // ---------------- Medido com o telemóvel como única rede, de volta ao Wi-Fi de casa com a proteção desligada
        bool Under(string? pingedVia, Settings s)
        {
            var w = Window(s);
            Set(w, "_demo", true);
            Set(w, "_last", new GuardReport { Adapters = new() { phone, wifi }, PcDefaultIndex = 18 });
            var st = State(s, ("fra", 20), ("ams", 30), ("lis", 60), ("mad", 80));
            Field(st, "PingedHome", true);
            if (stateType.GetField("PingedVia") is not { } f) return true;   // o código de antes não sabe a ligação: aplica
            f.SetValue(st, pingedVia);
            var t = (Task<bool>)Call(w, "PingUnder", st, 40)!;
            return Try(() => t.GetAwaiter().GetResult());
        }
        var s5 = new Settings();
        var otherLink = Under("7|192.168.42.47", s5);
        check("Ping under: o Ping under recusa números medidos noutra ligação (o telemóvel), mesmo sem o telemóvel nos dois lados",
            !otherLink && s5.BlockedRegions.Count == 0, string.Join(",", s5.BlockedRegions));
        bool Link(bool any, string? then, string now) => typeof(MainWindow).GetMethod("OtherLink") is { } m && (bool)m.Invoke(null, new object?[] { any, then, now })!;
        var s5b = new Settings();
        var sameLink = Under("18|192.0.2.10", s5b);
        check("Ping under: na mesma ligação aplica como antes", sameLink && s5b.BlockedRegions.SequenceEqual(new[] { "lis", "mad" }), string.Join(",", s5b.BlockedRegions));
        check("Ping under: as duas medições guardam a ligação, e o Closest 3 lê a mesma regra",
            Link(true, "7|a", "18|b") && !Link(true, "18|b", "18|b") && !Link(false, "7|a", "18|b") && !Link(true, null, "18|b")
            && Body(Repo("src", "Views", "MainWindow.Regions.cs"), "async Task PingRegions(").Contains("state.PingedVia = via;")
            && Body(Repo("src", "Views", "MainWindow.RegionTest.cs"), "async Task TestRegions(").Contains("state.PingedVia = via;")
            && Repo("src", "Views", "MainWindow.Regions.cs").Contains("bool Stale() => RoundStale(state);"), "");

        // ---------------- Closest 3 da bandeja a medir, e outro Closest 3 antes de a medição acabar
        var s6 = new Settings();
        var w6 = Window(s6);
        Set(w6, "_demo", true);
        var st6 = State(s6, ("fra", -2), ("ams", -2), ("lis", -2), ("mad", -2));
        Field(st6, "Pinging", true);
        var running = new TaskCompletionSource();
        var hasDone = stateType.GetField("PingDone") != null;
        if (hasDone) Field(st6, "PingDone", running.Task);
        var asks = new MainWindow.TrayAsks();
        asks.Begin();
        var second = asks.Begin();
        var t6 = (Task<bool>)Call(w6, "Closest3", st6, true, (Func<bool>)(() => asks.Latest(second)))!;
        var waited = !t6.IsCompleted;
        // a medição do primeiro acaba: três regiões responderam
        var pings = new[] { 10, 20, 30, 90 };
        foreach (var (r, i) in Rows(st6).Select((r, i) => (r, i))) r.PingMs = pings[i];
        Field(st6, "PingedHome", true);
        Field(st6, "Pinging", false);
        running.SetResult();
        var applied = Try(() => t6.GetAwaiter().GetResult());
        check("Closest 3: o segundo Closest 3 espera a medição em curso e aplica-se (fica a mais longe bloqueada)", hasDone && waited && applied
            && s6.BlockedRegions.SequenceEqual(new[] { "mad" }), $"{hasDone} {waited} {applied} {string.Join(",", s6.BlockedRegions)}");

        // ---------------- A permitida e B bloqueada; a Valve tira A e muda o IP de B
        var s4 = new Settings { BlockedRegions = new() { "fra", "par" }, RegionsRevision = 1 };
        var w4 = Window(s4);
        Set(w4, "_regionGate", new SemaphoreSlim(1));
        var st4 = State(s4, ("par", -2));
        Field(st4, "RuleOn", true);
        ((Task)Call(w4, "ApplyRegions", st4, true)!).GetAwaiter().GetResult();
        var old = Get(st4, "OldRule") is true;
        var line = Try(() => (string)typeof(MainWindow).GetMethod("TrayRegionLine")!.Invoke(null, new object[] { 1, 1, false, false, false, true })!
            == "Valve's list has none of the regions left on: the rule is still the previous list's");
        check("Lista anterior: a regra que ficou é marcada como a da lista anterior, e a bandeja e a página dizem-no em vez de \"0 de 1\"", old && line
            && Repo("src", "Views", "MainWindow.Tray.cs").Contains("st.Loading || !_regionRulesReady && !_demo, st.OldRule),")
            && Repo("src", "Views", "MainWindow.Regions.cs").Contains("RegionsTitle(on, total, state.Error != null, state.NoGame, state.OldRule)"), $"{old} {line}");
        check("Lista anterior: sem a marca a linha é a de sempre", MainWindow.TrayRegionLine(1, 1, false, false, false) == "CS2 can play in 0 of 1 regions", "");
        var key = "\"Valve's list has none of the regions left on: the rule is still the previous list's\":";
        check("Lista anterior: o texto em todas as línguas", LocTests.Translated.All(l => Repo("src", "Lang", l + ".json").Contains(key)), "");
        check("Lista anterior: a marca sai quando a regra volta a escrever-se", Body(Repo("src", "Views", "MainWindow.Regions.cs"), "async Task ApplyRegions(").Contains("state.OldRule = false;"), "");
    }
}
