#nullable enable
using System.IO;
using System.Net;
using System.Net.Sockets;
using SRT;
using SRT.Core;

// A promessa da proteção, por comportamento e passo a passo: com a proteção ligada, nenhum pacote para um servidor da lista (nem o
// UDP do cs2.exe para um servidor fora dela, com a trava) sai por uma placa que não seja o telemóvel já medido. Um Windows de
// mentira (Firewall em memória, placas próprias) e um oráculo que lê as regras como a Firewall do Windows as aplica; depois
// sequências ao acaso, de semente fixa, de coisas que acontecem a um PC a sério: o cabo sai e volta, o telemóvel muda de IP local,
// passa para o Wi-Fi de casa, a Firewall desliga-se, recusa escrever, outro programa apaga uma regra, muda o modo, a lista, a
// trava, a app fecha com Keep, cai, é morta, e abre outra vez. Nada mexe na rede deste PC.
static class LeakInvariantTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    /// <summary>A Firewall em memória: o broker escreve nela, o Guard lê dela.</summary>
    sealed class FakeFirewall : INetworkBroker
    {
        public readonly Dictionary<string, Firewall.FwRule> Rules = new();
        public string? Off;        // a Firewall do Windows desligada (CheckEnabled)
        public bool RefuseAll;     // o Windows recusa todas as escritas (sem direitos, serviço ocupado)
        public bool Refused;       // alguma escrita foi recusada desde a última vez que o teste perguntou
        public Guard.FirewallView View => new(() => Off, Verify, Remaining);

        public void ApplyRule(Firewall.FwRule rule)
        {
            lock (Rules)
            {
                if (RefuseAll) { Refused = true; throw new UnauthorizedAccessException("Access is denied."); }
                // Como o Firewall.Apply: uma lista de destinos vazia tira a regra
                if (rule.RemoteIps != null && rule.RemoteIps.Count == 0) Rules.Remove(rule.Name);
                else Rules[rule.Name] = rule;
            }
        }
        public void RemoveRule(string name) { lock (Rules) { if (RefuseAll) { Refused = true; return; } Rules.Remove(name); } }
        public int BlockEverySource(string name)
        {
            lock (Rules)
            {
                if (RefuseAll) { Refused = true; return 0; }
                if (!Rules.TryGetValue(name, out var r)) return 0;
                Rules[name] = r with { AllowLocalIp = null, LocalAddresses = "*" };
                return 1;
            }
        }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));

        bool Verify(Firewall.FwRule want)
        {
            lock (Rules)
            {
                if (!Rules.TryGetValue(want.Name, out var have)) return want.RemoteIps != null && want.RemoteIps.Count == 0;
                return Same(have.RemoteIps, want.RemoteIps) && have.Program == want.Program && have.AllowLocalIp == want.AllowLocalIp
                    && have.Protocol == want.Protocol && have.RemotePorts == want.RemotePorts && have.LocalAddresses == want.LocalAddresses;
            }
        }

        static bool Same(IReadOnlyCollection<string>? a, IReadOnlyCollection<string>? b) =>
            a == null ? b == null : b != null && a.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x));

        FirewallRules Remaining() { lock (Rules) { var r = new FirewallRules(); r.AddRange(Rules.Keys); return r; } }
        public List<Firewall.FwRule> Snapshot() { lock (Rules) return Rules.Values.ToList(); }
    }

    // ------------------------------------------------------------ O oráculo: a regra apanha este pacote?

    /// <summary>
    /// Uma regra de bloqueio de saída apanha o pacote quando o programa, o protocolo, o destino e o IP local de origem batem todos.
    /// Regras com portas (o DNS do PC inteiro) ficam de fora: não são sobre servidores de jogo.
    /// </summary>
    public static bool Catches(Firewall.FwRule r, string program, int protocol, string remoteIp, string localIp)
    {
        if (r.RemotePorts != null) return false;
        if (r.Program != null && !string.Equals(r.Program, program, StringComparison.OrdinalIgnoreCase)) return false;
        if (r.Protocol != Firewall.NET_FW_IP_PROTOCOL_ANY && r.Protocol != protocol) return false;
        if (r.RemoteIps != null && !r.RemoteIps.Contains(remoteIp)) return false;
        var v6 = IPAddress.Parse(localIp).AddressFamily == AddressFamily.InterNetworkV6;
        if (r.LocalAddresses != null) return r.LocalAddresses == "*" || (r.LocalAddresses == Firewall.AllIpv6 && v6);
        if (r.AllowLocalIp == null) return true;
        // Firewall.AllExcept: todo o IPv4 menos o permitido, e todo o IPv6
        return v6 || localIp != r.AllowLocalIp;
    }

    public static bool Blocked(IEnumerable<Firewall.FwRule> rules, string program, int protocol, string remoteIp, string localIp) =>
        rules.Any(r => Catches(r, program, protocol, remoteIp, localIp));

    // ------------------------------------------------------------ O PC de mentira

    const string OtherExe = @"C:\test\other.exe";
    const string Unlisted = "203.0.113.200";   // um servidor que não está na lista
    const string HomeV6 = "2001:db8::20";      // a casa também tem IPv6

    sealed class Pc
    {
        public readonly FakeFirewall Fw = new();
        public readonly string OwnedFile;
        public Guard G;
        public List<Adapter> Adapters = new();
        public int PhoneIndex = 9901;
        public int PhoneHost = 10;             // 192.0.2.x
        public bool PhonePlugged = true;
        public bool PhoneOnMobile = true;      // falso: o telemóvel partilha o Wi-Fi de casa pelo cabo
        public List<string> Servers = new() { "203.0.113.5", "203.0.113.6" };
        public Settings S = new() { Mode = "servers", LockCs2 = false, KeepPcOffPhone = false, SteamOnEgress = false, LegacyCleaned = true, RulesRenamed = true, PhoneSeen = true };
        public bool On = true, Cs2Running;
        // O que a janela sabe: a ligação que mediu (placa e IP local) e se o IP medido era o de casa
        public string? VerifiedKey;
        public bool SameAsHome;
        public readonly List<string> Trace = new();

        public Pc(string cs2)
        {
            var dir = Path.Combine(Path.GetTempPath(), "srt-leak-" + Guid.NewGuid().ToString("N")[..8]);
            Untangle12Tests.OwnedDir(dir);
            OwnedFile = Path.Combine(dir, "owned.json");
            S.Cs2Path = cs2;
            Rescan();
            G = NewGuard();
        }

        public Guard NewGuard() => new(OwnedFile, routes: new Guard.RouteTable(() => Task.FromResult(new List<Net.Route>()), _ => Task.FromResult(new ProcResult(0, ""))),
            net: Fw, firewall: Fw.View, scan: () => Adapters.ToList());

        public Adapter? Phone => Adapters.FirstOrDefault(a => a.IsPhone);

        public void Rescan()
        {
            Adapters = new List<Adapter> { new() { Index = 9902, Name = "Home test", Id = "{home-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" } };
            if (PhonePlugged)
                Adapters.Insert(0, new Adapter { Index = PhoneIndex, Name = "Phone test", Id = "{phone-test}", Up = true, LocalIp = "192.0.2." + PhoneHost, Gateway = "192.0.2.1", IsPhone = true });
        }

        /// <summary>A janela mede o IP público pelo telemóvel: só confia quando não é o de casa.</summary>
        public void Measure()
        {
            if (Phone == null) return;
            SameAsHome = !PhoneOnMobile;
            VerifiedKey = PhoneOnMobile ? Guard.KeyOf(Phone) : null;
        }

        public Task<GuardReport> Sync() => G.Sync(S, new SyncRequest(Servers.ToList())
        {
            Force = false, VerifiedKey = VerifiedKey, On = On, Cs2Running = Cs2Running, Distrust = SameAsHome ? Distrust.SameIp : Distrust.None,
        });

        /// <summary>O IP local por onde um pacote pode sair sem mostrar o IP de casa: o do telemóvel, medido como está agora, em dados móveis.</summary>
        public string? SafeLocalIp => Phone != null && PhoneOnMobile && !SameAsHome && VerifiedKey == Guard.KeyOf(Phone) ? Phone.LocalIp : null;

        /// <summary>Por onde ainda se sai sem ser pelo telemóvel medido (vazio: nada foge). <paramref name="evenPhone"/>: nem o telemóvel pode.</summary>
        public List<string> Leaks(bool evenPhone = false)
        {
            var rules = Fw.Snapshot();
            var safe = evenPhone ? null : SafeLocalIp;
            var from = Adapters.Select(a => a.LocalIp).Append(HomeV6).Where(ip => ip != safe).ToList();
            var leaks = new List<string>();
            foreach (var local in from)
            {
                foreach (var srv in Servers)
                    foreach (var proto in new[] { Firewall.NET_FW_IP_PROTOCOL_UDP, Firewall.NET_FW_IP_PROTOCOL_TCP })
                        if (IPAddress.Parse(local).AddressFamily == AddressFamily.InterNetwork && !Blocked(rules, OtherExe, proto, srv, local))
                            leaks.Add($"{srv} proto {proto} from {local}");
                if (S.LockCs2)
                {
                    var cs2 = rules.FirstOrDefault(r => r.Name == Firewall.Cs2RuleName)?.Program ?? S.Cs2Path;
                    if (!Blocked(rules, cs2, Firewall.NET_FW_IP_PROTOCOL_UDP, Unlisted, local)) leaks.Add($"cs2 UDP to {Unlisted} from {local}");
                }
            }
            return leaks;
        }
    }

    public static async Task Run(CheckFn check)
    {
        Oracle(check);
        WayOut(check);
        UnreadableMap(check);
        var dir = Path.Combine(Path.GetTempPath(), "srt-leak-cs2-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var cs2 = Path.Combine(dir, "cs2.exe");
        File.WriteAllBytes(cs2, new byte[] { 0x4D, 0x5A });
        // O cs2.exe a fingir não tem a assinatura da Valve: aqui conta como assinado
        Steam.TestSigned = p => string.Equals(p, cs2, StringComparison.OrdinalIgnoreCase);
        try
        {
            await Fixed(check, cs2);
            await Undone(check, cs2);
            await ClosedOracle(check, cs2);
            foreach (var seed in new[] { 1, 7, 2026 }) await Random(check, cs2, seed, steps: 150);
        }
        finally { Steam.TestSigned = null; try { Directory.Delete(dir, true); } catch { } }
    }

    // O oráculo lê as regras como a app as escreve
    static void Oracle(CheckFn check)
    {
        var kill = new Firewall.FwRule(Firewall.RuleName, new[] { "203.0.113.5" }, null, "192.0.2.10", null);
        check("Fugas: o kill switch apanha um servidor da lista a partir de casa, em UDP e TCP",
            Catches(kill, OtherExe, Firewall.NET_FW_IP_PROTOCOL_UDP, "203.0.113.5", "198.51.100.20") && Catches(kill, OtherExe, Firewall.NET_FW_IP_PROTOCOL_TCP, "203.0.113.5", "198.51.100.20"));
        check("Fugas: e deixa-o sair pelo IP local do telemóvel", !Catches(kill, OtherExe, Firewall.NET_FW_IP_PROTOCOL_UDP, "203.0.113.5", "192.0.2.10"));
        check("Fugas: um servidor fora da lista não é do kill switch", !Catches(kill, OtherExe, Firewall.NET_FW_IP_PROTOCOL_UDP, Unlisted, "198.51.100.20"));
        var real = Firewall.AllExcept("192.0.2.10");
        check("Fugas: a regra a sério cobre todo o IPv4 menos o do telemóvel, e todo o IPv6",
            Firewall.CoversAllExcept(real, "192.0.2.10") && Firewall.CoversAllIpv6(real), real);
    }

    // A saída quando a app já não está: o restore.cmd apanha todos os nomes que a app alguma vez deu às regras, e o guia diz o
    // caminho à mão para quem ficou sem internet (as regras do PC inteiro deixam o PC sem nomes sem o telemóvel)
    static void WayOut(CheckFn check)
    {
        var repo = SecurityTests.Repo();
        var cmd = File.ReadAllText(Path.Combine(repo, "tools", "restore.cmd"));
        var old = new[] { ("SRTv8 203.0.113.5 if 12", ""), ("ServerRouteTool: 203.0.113.5", ""), ("ServerRouteTool v9 - kill switch", "") };
        // A regra v9 fica para o Apply ou o Remove da regra de agora (nunca menos bloqueado); as mais antigas saem logo
        var (remove, left) = Firewall.LegacyToRemove(old);
        check("Saída: a app conta estes nomes de versões antigas como seus", remove.Count == 2 && left == 1 && old.All(o => Firewall.IsAppRule(o.Item1) || remove.Contains(o.Item1)), string.Join("; ", remove));
        check("Saída: o restore.cmd apanha os nomes de agora e todos os de antes",
            cmd.Contains("'Pickroute - *'") && cmd.Contains("'CS2 IP Changer - *'") && cmd.Contains("'ServerRouteTool v9*'") && cmd.Contains("'ServerRouteTool: *'") && cmd.Contains("'SRTv*'"));
        var setup = File.ReadAllText(Path.Combine(repo, "docs", "SETUP.md"));
        check("Saída: o guia diz como tirar as regras à mão sem internet", setup.Contains("Outbound Rules") && setup.Contains("starts with Pickroute"));
    }

    // Ligação fraca com o PC inteiro: a app só passa a Game only quando sabe que o CS2 não está num servidor fora da lista. Um mapa
    // com um nome que a app não aceita (comprido, ou com outro carácter) contava como "no menu": o PC inteiro saía com o CS2 num
    // servidor que a consola não viu, e sem a trava o jogo seguia por casa.
    static void UnreadableMap(CheckFn check)
    {
        var auth = GameStateJson.NewToken();
        GameSnapshot Read(string map)
        {
            var body = System.Text.Encoding.UTF8.GetBytes("{\"auth\":{\"token\":\"" + auth + "\"}" + map + "}");
            return GameStateJson.Read(body, auth, out var s) == GsiVerdict.Ok ? s : null!;
        }
        var menu = Read("");
        var ok = Read(",\"map\":{\"name\":\"de_dust2\",\"phase\":\"live\"}");
        var longName = Read(",\"map\":{\"name\":\"" + new string('a', 65) + "\",\"phase\":\"live\"}");
        var odd = Read(",\"map\":{\"name\":\"de dust2 (beta)\",\"phase\":\"live\"}");
        var noName = Read(",\"map\":{\"phase\":\"live\"}");
        check("Mapa: sem mapa é o menu", menu is { Map: null, InMenu: true, MapUnreadable: false });
        check("Mapa: um nome bom é um mapa", ok is { Map: "de_dust2", InMenu: false, MapUnreadable: false });
        check("Mapa: um nome que a app não aceita não é mostrado, e não é o menu",
            longName is { Map: null, InMenu: false } && odd is { Map: null, InMenu: false } && noName is { Map: null, InMenu: false });
        MainWindow.WeakKeep Weak(GameSnapshot s) => MainWindow.KeepWholePcWhenWeak(cs2Running: true, consoleServer: null, serverInList: false, onValve: false, steamOnPhone: true, gsiMenu: s.InMenu);
        check("Mapa: ligação fraca no menu passa a Game only", Weak(menu) == MainWindow.WeakKeep.Drop);
        check("Mapa: ligação fraca num mapa de nome não aceite fica no PC inteiro", Weak(longName) == MainWindow.WeakKeep.Unknown && Weak(odd) == MainWindow.WeakKeep.Unknown);
        var quality = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Quality.cs"));
        check("Mapa: a janela pergunta pelo menu, não por \"sem nome de mapa\"", quality.Contains("_match.Last is { InMenu: true }") && !quality.Contains("_match.Last is { Map: null }"));
    }

    // Os casos de cada um, à mão
    static async Task Fixed(CheckFn check, string cs2)
    {
        // Um telemóvel acabado de ligar não é de confiança antes de medido
        var pc = new Pc(cs2);
        await pc.Sync();
        check("Fugas: antes de o IP do telemóvel ser medido, nada sai por lado nenhum", pc.Leaks(evenPhone: true).Count == 0, string.Join("; ", pc.Leaks(evenPhone: true)));
        pc.Measure();
        await pc.Sync();
        check("Fugas: depois de medido, só o telemóvel passa", pc.Leaks().Count == 0 && pc.Leaks(evenPhone: true).Count > 0, string.Join("; ", pc.Leaks()));

        // O telemóvel volta com outro IP local: a confiança antiga não serve para a ligação nova
        pc.PhoneHost = 77;
        pc.Rescan();
        await pc.Sync();
        check("Fugas: o telemóvel com outro IP local fica bloqueado até ser medido outra vez", pc.Leaks(evenPhone: true).Count == 0, string.Join("; ", pc.Leaks(evenPhone: true)));

        // O telemóvel passa para o Wi-Fi de casa pelo cabo (o mesmo IP local): a medição diz o IP de casa
        pc.Measure();
        await pc.Sync();
        pc.PhoneOnMobile = false;
        pc.Measure();
        await pc.Sync();
        check("Fugas: com o IP de casa medido no telemóvel, nada sai por lado nenhum", pc.Leaks(evenPhone: true).Count == 0, string.Join("; ", pc.Leaks(evenPhone: true)));

        // A trava do CS2: um servidor fora da lista também não vê a casa, nem por IPv6
        pc = new Pc(cs2);
        pc.S.LockCs2 = true;
        pc.Measure();
        var rep = await pc.Sync();
        check("Fugas: com a trava, o UDP do CS2 para um servidor fora da lista só sai pelo telemóvel", rep.Cs2LockOk == true && pc.Leaks().Count == 0, string.Join("; ", pc.Leaks()));
        pc.PhonePlugged = false;
        pc.Rescan();
        await pc.Sync();
        check("Fugas: o cabo sai e o CS2 fica sem saída, em vez de ir por casa", pc.Leaks().Count == 0, string.Join("; ", pc.Leaks()));

        // A app cai (o que o tratamento de erros faz antes de o processo acabar): nem o telemóvel passa
        pc = new Pc(cs2);
        pc.S.LockCs2 = true;
        pc.S.Mode = "all";
        pc.Measure();
        await pc.Sync();
        var done = Guard.RemoveOnCrash(TimeSpan.FromSeconds(5), pc.Fw.RemoveRule, n => pc.Fw.BlockEverySource(n));
        check("Fugas: depois de um crash nada sai por lado nenhum, e o PC inteiro não fica preso",
            done && pc.Leaks(evenPhone: true).Count == 0 && Firewall.WholePcRules.All(n => pc.Fw.Snapshot().All(r => r.Name != n)), string.Join("; ", pc.Leaks(evenPhone: true)));

        // A app morta sem aviso com o telemóvel permitido, e aberta outra vez: a ligação é medida de novo antes de passar
        pc = new Pc(cs2);
        pc.Measure();
        await pc.Sync();
        pc.G = pc.NewGuard();
        pc.VerifiedKey = null;
        pc.PhoneOnMobile = false;
        await pc.Sync();
        check("Fugas: a app aberta outra vez depois de morta bloqueia tudo até medir o telemóvel", pc.Leaks(evenPhone: true).Count == 0, string.Join("; ", pc.Leaks(evenPhone: true)));
    }

    // Undo system changes: depois de a app dizer que tirou tudo, a sync seguinte (proteção desligada, telemóvel ligado) não volta a
    // pôr a regra do teste do IP. Com a parte do telemóvel ligada punha-a outra vez, 5 s depois.
    static async Task Undone(CheckFn check, string cs2)
    {
        var pc = new Pc(cs2);
        pc.Measure();
        await pc.Sync();
        var left = await pc.G.RestoreAll(pc.Servers, keepRegions: false);
        check("Undo: o restauro tira todas as regras", left == null && pc.Fw.Snapshot().Count == 0, left ?? "");
        left = await pc.G.RestoreAll(pc.Servers, keepRegions: false);
        check("Undo: a segunda vez não faz nada nem dá erro", left == null && pc.Fw.Snapshot().Count == 0, left ?? "");
        check("Undo: depois dele a sync deixa a parte do telemóvel de fora, até a proteção ser ligada",
            !MainWindow.PhonePartNow(partPhone: true, systemUndone: true) && MainWindow.PhonePartNow(true, false) && !MainWindow.PhonePartNow(false, false));
        await pc.G.Sync(pc.S, new SyncRequest(pc.Servers.ToList()) { On = false, VerifiedKey = pc.VerifiedKey, Phone = MainWindow.PhonePartNow(true, systemUndone: true) });
        check("Undo: a sync seguinte, desligada, não volta a pôr regra nenhuma", pc.Fw.Snapshot().Count == 0, string.Join("; ", pc.Fw.Snapshot().Select(r => r.Name)));
        // O que acontecia: com a parte do telemóvel, a regra do teste do IP volta sozinha
        var before = new Pc(cs2);
        await before.G.RestoreAll(before.Servers, keepRegions: false);
        await before.G.Sync(before.S, new SyncRequest(before.Servers.ToList()) { On = false, Phone = true });
        check("Undo: (a razão) com a parte do telemóvel, desligada escreve a regra do teste do IP", before.Fw.Snapshot().Any(r => r.Name == Firewall.EchoRuleName));
    }

    /// <summary>
    /// Com a app fechada (Keep ou crash): falha quando havia regras antes de fechar, a Firewall deixou escrever e alguma coisa foge.
    /// Conta as regras de antes de fechar: contadas depois, um fecho que as tirasse todas passava (sem regras não havia o que culpar).
    /// </summary>
    static bool ClosedLeak(string? fwOff, bool refused, int rulesBefore, int open) => fwOff == null && !refused && rulesBefore > 0 && open > 0;

    // O oráculo da app fechada apanha um fecho que tira todas as regras (o teste ao acaso não falhava nesse caso)
    static async Task ClosedOracle(CheckFn check, string cs2)
    {
        var pc = new Pc(cs2);
        pc.Measure();
        await pc.Sync();
        var before = pc.Fw.Snapshot().Count;
        lock (pc.Fw.Rules) pc.Fw.Rules.Clear();   // um fecho estragado que tira tudo
        var open = pc.Leaks(evenPhone: true);
        check("Fugas: com a app fechada, um fecho que tira todas as regras conta como fuga",
            before > 0 && open.Count > 0 && ClosedLeak(pc.Fw.Off, pc.Fw.Refused, before, open.Count) && !ClosedLeak(pc.Fw.Off, pc.Fw.Refused, 0, open.Count),
            $"antes {before}, fogem {open.Count}");
        check("Fugas: com a Firewall desligada ou a recusar, a app fechada fica desculpada",
            !ClosedLeak("off", false, before, open.Count) && !ClosedLeak(null, true, before, open.Count), "");
    }

    // Sequências ao acaso de semente fixa. Depois de cada passo e de uma sync: ou nada foge, ou o relatório não diz que está protegido.
    static async Task Random(CheckFn check, string cs2, int seed, int steps)
    {
        var rnd = new Random(seed);
        var pc = new Pc(cs2);
        string? fail = null;
        var lies = 0;
        for (var i = 0; i < steps && fail == null; i++)
        {
            var closed = false;
            var rulesBefore = pc.Fw.Snapshot().Count;   // as regras antes de fechar: as de depois escondiam um fecho que as tirasse todas
            var ev = rnd.Next(18);
            switch (ev)
            {
                case 0: pc.PhonePlugged = false; pc.Rescan(); pc.Trace.Add("cabo fora"); break;
                case 1: pc.PhonePlugged = true; pc.Rescan(); pc.Trace.Add("cabo dentro"); break;
                case 2: pc.PhonePlugged = true; pc.PhoneHost = 10 + rnd.Next(200); pc.Rescan(); pc.Trace.Add("telemóvel com outro IP local"); break;
                case 3: pc.PhonePlugged = true; pc.PhoneIndex = 9901 + 2 * rnd.Next(1, 20); pc.Rescan(); pc.Trace.Add("telemóvel noutra placa"); break;
                // O IP local não muda, por isso só a medição da janela dá por isto (o tempo que ela leva mede-se num PC a sério)
                case 4: pc.PhoneOnMobile = false; pc.Measure(); pc.Trace.Add("telemóvel no Wi-Fi de casa"); break;
                case 5: pc.PhoneOnMobile = true; pc.Trace.Add("telemóvel em dados móveis"); break;
                case 6: pc.Fw.Off = pc.Fw.Off == null ? "Windows Firewall is off" : null; pc.Trace.Add("Firewall " + (pc.Fw.Off == null ? "ligada" : "desligada")); break;
                case 7: pc.Fw.RefuseAll = !pc.Fw.RefuseAll; pc.Trace.Add("Firewall " + (pc.Fw.RefuseAll ? "recusa escritas" : "aceita escritas")); break;
                case 8: { var names = pc.Fw.Snapshot(); if (names.Count > 0) { var n = names[rnd.Next(names.Count)].Name; lock (pc.Fw.Rules) pc.Fw.Rules.Remove(n); pc.Trace.Add("apagada por fora: " + n); } break; }
                case 9: pc.S.Mode = pc.S.Mode == "servers" ? "all" : "servers"; pc.Trace.Add("modo " + pc.S.Mode); break;
                case 10: pc.S.GameMode = !pc.S.GameMode; pc.Trace.Add("modo de jogo " + pc.S.GameMode); break;
                case 11: pc.Cs2Running = !pc.Cs2Running; pc.Trace.Add("CS2 " + (pc.Cs2Running ? "aberto" : "fechado")); break;
                case 12: pc.S.LockCs2 = !pc.S.LockCs2; pc.Trace.Add("trava " + pc.S.LockCs2); break;
                case 13:
                    if (pc.Servers.Count > 1 && rnd.Next(2) == 0) pc.Servers.RemoveAt(0); else pc.Servers.Add("203.0.113." + (10 + rnd.Next(100)));
                    pc.Servers = pc.Servers.Distinct().ToList();
                    pc.Trace.Add("lista com " + pc.Servers.Count);
                    break;
                case 14:
                    // Protection off e de volta: desligada não promete nada, ligada outra vez tem de voltar a cumprir
                    pc.On = false;
                    await pc.Sync();
                    pc.On = true;
                    pc.Trace.Add("desligada e ligada");
                    break;
                case 15:
                    // Fechar com Keep e o CS2 fechado, e abrir outra vez: a janela nova não sabe nada do telemóvel
                    pc.Fw.Refused = false;
                    await pc.G.KeepOnClose(cs2Running: false);
                    closed = true;
                    pc.Trace.Add("fechada com Keep");
                    break;
                case 16:
                    pc.Fw.Refused = false;
                    Guard.RemoveOnCrash(TimeSpan.FromSeconds(5), pc.Fw.RemoveRule, n => pc.Fw.BlockEverySource(n));
                    closed = true;
                    pc.Trace.Add("crash");
                    break;
                case 17: pc.G = pc.NewGuard(); pc.VerifiedKey = null; pc.SameAsHome = false; pc.Trace.Add("morta e aberta"); break;
            }
            if (closed)
            {
                // Com a app fechada ninguém vigia: se a Firewall deixou escrever, nem o telemóvel passa
                var open = pc.Leaks(evenPhone: true);
                if (ClosedLeak(pc.Fw.Off, pc.Fw.Refused, rulesBefore, open.Count)) fail = $"passo {i}, app fechada: {open[0]}";
                pc.G = pc.NewGuard();
                pc.VerifiedKey = null;
                pc.SameAsHome = false;
            }
            // Metade das vezes a sync chega antes de a janela medir: o Guard tem de se aguentar sozinho com o que mudou
            if (rnd.Next(2) == 0) pc.Measure();
            pc.Fw.Refused = false;
            var rep = await pc.Sync();
            var leaks = pc.Leaks();
            if (leaks.Count == 0) continue;
            // Foge alguma coisa: só é aceitável se a Firewall não deixou e o relatório o diz (a janela nunca mostra "Protected")
            var lockSaysOk = !pc.S.LockCs2 || rep.Cs2LockOk == true;
            var saysOk = rep.Error == null && rep.FirewallProblem == null && (pc.Servers.Count == 0 || rep.KillSwitchOk) && lockSaysOk;
            var excused = pc.Fw.Off != null || pc.Fw.Refused;
            if (saysOk) lies++;
            if (!excused || saysOk) fail = $"passo {i}: {leaks[0]} (relatório: kill {rep.KillSwitchOk}, trava {rep.Cs2LockOk}, firewall {rep.FirewallProblem ?? "ok"})";
        }
        var tail = string.Join(" > ", pc.Trace.Skip(Math.Max(0, pc.Trace.Count - 12)));
        check($"Fugas: {steps} passos ao acaso (semente {seed}), nada foge com a Firewall a deixar escrever", fail == null, (fail ?? "") + " | " + tail);
        check($"Fugas: semente {seed}, o relatório nunca diz protegido com uma fuga aberta", lies == 0, tail);
    }
}
