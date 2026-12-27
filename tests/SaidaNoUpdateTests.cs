#nullable enable
using System.IO;
using System.Net;
using SRT;
using SRT.Core;

// O Update com a proteção ligada: a cópia nova arranca com o IP do telemóvel por medir e com as rotas e regras da antiga no sítio. Um
// Windows de mentira (Firewall e tabela de rotas em memória, placas próprias, relógio próprio) diz, a cada chamada, por onde sai a
// Steam, o resto do PC, o DNS e o IPv6. Nada mexe na rede deste PC.
static class SaidaNoUpdateTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static readonly string[] Servers = { "203.0.113.5", "203.0.113.6" };
    const string Rest = "203.0.113.250";   // um site qualquer, fora da lista e da Valve

    /// <summary>O Windows: o que o Guard escreve e lê, com a ordem das chamadas e por onde cada coisa saiu a meio delas.</summary>
    sealed class Pc : INetworkBroker
    {
        public readonly Dictionary<string, Firewall.FwRule> Rules = new();
        public readonly List<Net.Route> Table = new();
        public readonly List<string> Calls = new();
        public readonly HashSet<string> LeftHome = new();   // o que saiu por casa em algum momento desde o Update
        public List<Adapter> Adapters;
        public long Now = 1_000_000;
        public readonly string OwnedFile;
        public Settings S;
        public string? VerifiedKey;
        public bool Cs2;
        public Guard G;

        public static Adapter PhoneAt(int index = 9901, string local = "192.0.2.10", string gateway = "192.0.2.1") =>
            new() { Index = index, Name = "Phone test", Id = "{phone-test}", Up = true, LocalIp = local, Gateway = gateway, IsPhone = true };
        static readonly Adapter Home = new() { Index = 9902, Name = "Home test", Id = "{home-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
        public Adapter? Phone => Adapters.FirstOrDefault(a => a.IsPhone);

        public Pc(string mode, bool steam, bool game = false)
        {
            var dir = Path.Combine(Path.GetTempPath(), "srt-saida-" + Guid.NewGuid().ToString("N")[..8]);
            Untangle12Tests.OwnedDir(dir);
            OwnedFile = Path.Combine(dir, "owned.json");
            Adapters = new() { PhoneAt(), Home };
            S = new Settings { Mode = mode, GameMode = game, SteamOnEgress = steam, LockCs2 = false, KeepPcOffPhone = false, LegacyCleaned = true, RulesRenamed = true, PhoneSeen = true };
            G = NewGuard();
        }

        public bool TableUnreadable;      // o netsh não responde
        public bool FirewallUnreadable;   // o COM da Firewall falha: o Verify diz que não, o Read diz que não sabe

        Guard NewGuard() => new(OwnedFile, routes: new Guard.RouteTable(() => Task.FromResult(TableUnreadable ? null! : Table.ToList()), DeleteRoute), net: this,
            firewall: new Guard.FirewallView(() => null, r => !FirewallUnreadable && Verify(r), Remaining) { Read = r => FirewallUnreadable ? null : Verify(r) },
            scan: () => Adapters.ToList(), ticks: () => Now, movedFrom: MovedFrom);

        public string? MovedFrom;

        /// <summary>A regra do teste do IP como a cópia antiga a deixou, com o exe dela.</summary>
        public void EchoRuleOf(string exe) => Rules[Firewall.EchoRuleName] = Rules[Firewall.EchoRuleName] with { Program = exe };

        /// <summary>A cópia antiga com tudo de pé e o telemóvel medido; depois a nova, com um Guard novo e nada medido.</summary>
        public async Task<Pc> Updated()
        {
            VerifiedKey = Guard.KeyOf(Phone);
            await Sync(update: false);
            G = NewGuard();
            VerifiedKey = null;
            Calls.Clear();
            LeftHome.Clear();
            return this;
        }

        public Task<GuardReport> Sync(bool update = true, Distrust distrust = Distrust.None, bool on = true, bool force = true) => G.Sync(S, new SyncRequest(Servers)
        {
            Force = force, VerifiedKey = VerifiedKey, Distrust = distrust, On = on, Cs2Running = Cs2, AfterUpdate = update, HomeUnread = HomeUnread,
        });
        public bool HomeUnread;           // a janela não conseguiu ler o IP de casa com o PC no telemóvel

        // ---- por onde sai
        static uint Bits(string ip) { var b = IPAddress.Parse(ip).GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        bool OnPhone(string ip) => Table.Where(r =>
        {
            var p = r.Prefix.Split('/');
            var mask = uint.MaxValue << (32 - int.Parse(p[1]));
            return (Bits(ip) & mask) == (Bits(p[0]) & mask);
        }).OrderByDescending(r => int.Parse(r.Prefix.Split('/')[1])).FirstOrDefault()?.Index == Phone?.Index && Phone != null;

        public bool SteamOnPhone => Net.ValvePrefixes.All(p => OnPhone(Net.ProbeIp(p)));
        public bool RestOnPhone => OnPhone(Rest) && OnPhone(Net.PcProbeIp);   // um em cada metade
        public bool DnsAndIpv6Held => Firewall.WholePcRules.All(Rules.ContainsKey) && Rules[Firewall.DnsUdpRuleName].AllowLocalIp == Phone?.LocalIp
            && Rules[Firewall.DnsTcpRuleName].AllowLocalIp == Phone?.LocalIp;
        /// <summary>Os servidores da lista estão bloqueados de todos os IPs locais, o do telemóvel também.</summary>
        public bool ServersBlocked => Rules.TryGetValue(Firewall.RuleName, out var r) && r.AllowLocalIp == null;

        /// <summary>Nenhum servidor da lista pode sair pela rede de casa: a regra está lá e só deixa passar o IP local do telemóvel, ou nenhum.</summary>
        bool ServersHeld => Rules.TryGetValue(Firewall.RuleName, out var r) && Servers.All(s => r.RemoteIps?.Contains(s) == true)
            && (r.LocalAddresses == "*" || r.LocalAddresses == null && (r.AllowLocalIp == null || r.AllowLocalIp == Phone?.LocalIp));

        void Note(string call)
        {
            Calls.Add(call);
            if (!ServersHeld) LeftHome.Add("servers");
            if (!SteamOnPhone) LeftHome.Add("steam");
            if (!RestOnPhone) LeftHome.Add("rest");
            if (!DnsAndIpv6Held) LeftHome.Add("dns/ipv6");
        }

        // ---- o que o Guard escreve
        public void ApplyRule(Firewall.FwRule rule) { lock (Rules) { Rules[rule.Name] = rule; Note("apply " + rule.Name); } }
        public void RemoveRule(string name) { lock (Rules) { Rules.Remove(name); Note("remove " + name); } }
        public int BlockEverySource(string name)
        {
            lock (Rules)
            {
                if (!Rules.TryGetValue(name, out var r)) return 0;
                Rules[name] = r with { AllowLocalIp = null, LocalAddresses = "*" };
                Note("block-all " + name);
                return 1;
            }
        }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1)
        {
            var key = new Net.Route(prefix, via.Index, via.Gateway);
            if (!Table.Contains(key)) Table.Add(key);
            Note("route " + prefix);
            return Task.FromResult(new ProcResult(0, ""));
        }
        public Task<ProcResult> DeleteRoute(Net.Route route) { Table.Remove(route); Note("delete " + route.Prefix); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));

        bool Verify(Firewall.FwRule want)
        {
            lock (Rules)
                return !Rules.TryGetValue(want.Name, out var have) ? want.RemoteIps is { Count: 0 }
                    : have.Program == want.Program && have.AllowLocalIp == want.AllowLocalIp && have.Protocol == want.Protocol && have.RemotePorts == want.RemotePorts
                      && have.LocalAddresses == want.LocalAddresses && (have.RemoteIps ?? Array.Empty<string>()).OrderBy(x => x).SequenceEqual((want.RemoteIps ?? Array.Empty<string>()).OrderBy(x => x));
        }
        FirewallRules Remaining() { lock (Rules) { var r = new FirewallRules(); r.AddRange(Rules.Keys); return r; } }

        public string Seen => $"left by home: [{string.Join(", ", LeftHome)}] | {string.Join(" | ", Calls)}";
    }

    public static async Task Run(CheckFn check)
    {
        await Kept(check);
        await Unread(check);
        await Moved(check);
        await FromWindow(check);
        await HomeRead(check);
        await HomeSilent(check);
        await Past(check);
        await WindowReads(check);
        await Ends(check);
        await SameAsBefore(check);
    }

    // O Update que muda a app da pasta de instalação antiga para a nova: a regra do teste do IP ainda diz o exe antigo
    static async Task Moved(CheckFn check)
    {
        var p = new Relocate.Places(@"C:\test\Old Folder", @"C:\test\New Folder", @"C:\test\pd-old", @"C:\test\pd-new");
        var old = Relocate.LegacyExe(p);
        check("Update com mudança de pasta: só a cópia na pasta nova conhece o exe antigo, e só esse",
            Relocate.MovedFrom(Relocate.NewExe(p), p) == old && Relocate.MovedFrom(old, p) == null && Relocate.MovedFrom(@"C:\test\Downloads\Pickroute.exe", p) == null && Relocate.MovedFrom(null, p) == null);

        async Task<Pc> From(string? movedFrom, string ruleExe)
        {
            var pc = new Pc("all", steam: true) { MovedFrom = movedFrom };
            await pc.Updated();
            pc.EchoRuleOf(ruleExe);
            await pc.Sync();
            await pc.Sync();   // a regra já diz o exe novo
            return pc;
        }
        var moved = await From(old, old);
        check("Update com mudança de pasta: nada sai por casa enquanto o IP não é medido", moved.LeftHome.Count == 0 && moved.ServersBlocked, moved.Seen);
        moved.VerifiedKey = Guard.KeyOf(moved.Phone);
        await moved.Sync();
        check("Update com mudança de pasta: medido o IP, tudo de pé", moved.LeftHome.Count == 0 && !moved.ServersBlocked, moved.Seen);

        var other = await From(old, @"C:\test\Other\tool.exe");
        check("Update: uma regra de outro exe qualquer não faz esperar", !other.RestOnPhone && !other.SteamOnPhone && other.ServersBlocked, other.Seen);
        var none = await From(null, old);
        check("Update sem mudança de pasta: a regra do exe antigo não faz esperar", !none.RestOnPhone && !none.SteamOnPhone && none.ServersBlocked, none.Seen);

        // A placa certa com outro IP local continua a não servir, também com o exe antigo
        var ip = new Pc("all", steam: true) { MovedFrom = old };
        await ip.Updated();
        ip.EchoRuleOf(old);
        ip.Adapters[0] = Pc.PhoneAt(local: "192.0.2.77");
        await ip.Sync();
        check("Update com mudança de pasta: outro IP local não faz esperar", !ip.RestOnPhone && ip.ServersBlocked, ip.Seen);
    }

    // O netsh sem resposta ou a Firewall ocupada não dizem que as rotas saíram: a espera continua, e só até ao fim do prazo
    static async Task Unread(CheckFn check)
    {
        foreach (var (name, set) in new (string, Action<Pc, bool>)[] { ("a tabela de rotas", (p, on) => p.TableUnreadable = on), ("a Firewall", (p, on) => p.FirewallUnreadable = on) })
        {
            var pc = await new Pc("all", steam: true).Updated();
            set(pc, true);
            await pc.Sync();
            check($"Update com proteção: {name} ilegível na 1.ª sync, nada sai por casa", pc.LeftHome.Count == 0, pc.Seen);
            set(pc, false);
            await pc.Sync();
            set(pc, true);
            await pc.Sync();
            check($"Update com proteção: {name} ilegível a meio, nada sai por casa", pc.LeftHome.Count == 0 && pc.ServersBlocked, pc.Seen);
            set(pc, false);
            pc.VerifiedKey = Guard.KeyOf(pc.Phone);
            await pc.Sync();
            check($"Update com proteção: {name} volta e o IP é medido, tudo de pé", pc.LeftHome.Count == 0 && !pc.ServersBlocked, pc.Seen);

            pc = await new Pc("all", steam: true).Updated();
            set(pc, true);
            await pc.Sync();
            pc.Now += (long)Guard.HoldAfterUpdate.TotalMilliseconds;
            await pc.Sync();
            check($"Update com proteção: {name} sempre ilegível, ao fim do prazo o DNS e o IPv6 saem", Firewall.WholePcRules.All(n => !pc.Rules.ContainsKey(n)) && pc.ServersBlocked, pc.Seen);
            set(pc, false);
            await pc.Sync();
            check($"Update com proteção: {name} legível outra vez, as rotas saem", !pc.RestOnPhone && !pc.SteamOnPhone, pc.Seen);
        }

        // Só uma das metades na tabela não é o PC inteiro: as regras de DNS e IPv6 saem com ela, a Steam fica
        var half = await new Pc("all", steam: true).Updated();
        half.Table.RemoveAll(r => r.Prefix == Guard.SplitPrefixes[1]);
        await half.Sync();
        check("Update com proteção: só com uma das metades do PC inteiro, essa sai e a Steam fica", !half.RestOnPhone && half.SteamOnPhone
            && !half.Table.Any(r => Guard.SplitPrefixes.Contains(r.Prefix)) && Firewall.WholePcRules.All(n => !half.Rules.ContainsKey(n)), half.Seen);
    }

    // O que estava no telemóvel antes do Update continua lá, sem um instante por casa, até o IP ser medido e depois
    static async Task Kept(CheckFn check)
    {
        var pc = await new Pc("servers", steam: true).Updated();
        var rep = await pc.Sync();
        check("Update com proteção: a Steam nunca sai por casa enquanto o IP não é medido", !pc.LeftHome.Contains("steam") && pc.SteamOnPhone, pc.Seen);
        check("Update com proteção: entretanto os servidores ficam bloqueados e nada conta como protegido", pc.ServersBlocked && rep.Egress == null && rep.Distrust == Distrust.Unchecked && !ProtectionCheck.Holds(rep));
        pc.Now += 5000;
        await pc.Sync(force: false);
        check("Update com proteção: a sync seguinte, ainda por medir, também não a tira", !pc.LeftHome.Contains("steam"), pc.Seen);
        pc.VerifiedKey = Guard.KeyOf(pc.Phone);
        rep = await pc.Sync();
        check("Update com proteção: medido o IP, tudo de pé sem a Steam ter saído por casa", !pc.LeftHome.Contains("steam") && rep.Egress != null && !pc.ServersBlocked, pc.Seen);

        foreach (var (mode, game, name) in new[] { ("all", false, "Whole PC"), ("servers", true, "CS2 only com o jogo aberto") })
        {
            pc = new Pc(mode, steam: true, game) { Cs2 = game };
            await pc.Updated();
            await pc.Sync();
            check($"Update com proteção, {name}: o PC, o DNS, o IPv6 e a Steam nunca saem por casa", pc.LeftHome.Count == 0 && pc.RestOnPhone && pc.DnsAndIpv6Held, pc.Seen);
            check($"Update com proteção, {name}: os servidores ficam bloqueados até medir", pc.ServersBlocked);
            pc.VerifiedKey = Guard.KeyOf(pc.Phone);
            await pc.Sync();
            check($"Update com proteção, {name}: medido o IP, continua tudo no telemóvel", pc.LeftHome.Count == 0 && !pc.ServersBlocked, pc.Seen);
        }

        // O CS2 fecha antes de medir: o PC volta a casa, como com a app aberta; a Steam fica
        pc = new Pc("servers", steam: true, game: true) { Cs2 = true };
        await pc.Updated();
        await pc.Sync();
        pc.Cs2 = false;
        await pc.Sync();
        check("Update com proteção: o CS2 fecha antes de medir, o PC volta a casa e a Steam fica", !pc.RestOnPhone && pc.SteamOnPhone && Firewall.WholePcRules.All(n => !pc.Rules.ContainsKey(n)), pc.Seen);
    }

    /// <summary>Uma janela sem o resto da app, só com os campos que a sync lê.</summary>
    static MainWindow Window(Settings s, bool justUpdated)
    {
        var w = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        SetField(w, "_s", s);
        SetField(w, "_protOn", true);
        SetField(w, "_justUpdated", justUpdated);
        return w;
    }
    static void SetField(MainWindow w, string name, object? value) =>
        typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(w, value);
    static SyncRequest Ask(MainWindow w) =>
        (SyncRequest)typeof(MainWindow).GetMethod("SyncAsk", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w, new object[] { Servers, true, false })!;

    // O pedido que a janela faz ao Guard, e não um feito pelo teste: aberta por um Update espera, aberta normalmente não
    static async Task FromWindow(CheckFn check)
    {
        foreach (var updated in new[] { true, false })
        {
            var pc = await new Pc("all", steam: true).Updated();
            await pc.G.Sync(pc.S, Ask(Window(pc.S, updated)));
            check(updated ? "Update com proteção: o pedido da própria janela mantém tudo no telemóvel" : "Arranque sem Update: o pedido da própria janela não faz esperar",
                pc.LeftHome.Count == 0 == updated && pc.ServersBlocked, pc.Seen);
        }
    }

    /// <summary>
    /// Uma medição como a janela a faz, com as regras dela: o IP do telemóvel, o de casa por fora das rotas (null: não respondeu) e, sem
    /// ele, outra vez depois de as rotas do PC inteiro saírem. Devolve se confiou no telemóvel.
    /// </summary>
    static async Task<bool> Measure(Pc pc, GuardReport rep, string phoneIp, string? pastHold, string? usual, string saved)
    {
        // Pelo caminho normal só responde com o resto do PC em casa: com ele no telemóvel o Windows não manda o pedido por casa
        string? Home() => MainWindow.HomesPastHold(rep).Count > 0 ? pastHold : pc.RestOnPhone ? null : usual;
        var home = Home();
        if (MainWindow.HoldNeedsHome(rep, phoneIp, home))
        {
            pc.HomeUnread = true;
            rep = await pc.Sync();
            home = Home();
            if (MainWindow.HoldNeedsHome(rep, phoneIp, home)) return false;
        }
        var same = MainWindow.SameAsHome(phoneIp, home ?? saved, rep.HasHome, homeIpFromHome: true);
        pc.VerifiedKey = same ? null : Guard.KeyOf(pc.Phone);
        await pc.Sync(distrust: same ? Distrust.SameIp : Distrust.None);
        return !same;
    }

    // A casa não responde à leitura por fora das rotas: só o PC inteiro vai por casa, para ela se ler; a Steam fica no telemóvel
    static async Task HomeSilent(CheckFn check)
    {
        const string home = "198.51.100.78", mobile = "203.0.113.77";
        foreach (var (name, vpnOnly) in new[] { ("a casa não responde", false), ("a única outra ligação é uma VPN", true) })
        {
            var pc = new Pc("all", steam: true);
            if (vpnOnly) pc.Adapters[1] = new Adapter { Index = 9903, Name = "VPN test", Id = "{vpn-test}", Up = true, IsVpn = true, LocalIp = "192.0.2.90", Gateway = "192.0.2.89" };
            await pc.Updated();
            var rep = await pc.Sync();
            check($"Leitura do IP de casa, {name}: até aí nada saiu por casa", pc.LeftHome.Count == 0 && rep.WholePcHeld && (MainWindow.HomesPastHold(rep).Count == 0) == vpnOnly, pc.Seen);
            pc.HomeUnread = true;
            rep = await pc.Sync();
            check($"Leitura do IP de casa, {name}: saem as duas metades e as regras de DNS e IPv6, para ela se ler", !pc.RestOnPhone && Firewall.WholePcRules.All(n => !pc.Rules.ContainsKey(n)) && !rep.WholePcHeld, pc.Seen);
            check($"Leitura do IP de casa, {name}: a Steam nunca sai do telemóvel e os servidores nunca saem por casa", !pc.LeftHome.Contains("steam") && !pc.LeftHome.Contains("servers") && pc.SteamOnPhone && pc.ServersBlocked, pc.Seen);
            pc.Now += 5000;
            await pc.Sync(force: false);
            check($"Leitura do IP de casa, {name}: na sync seguinte também", !pc.LeftHome.Contains("steam") && !pc.LeftHome.Contains("servers") && !pc.RestOnPhone, pc.Seen);
            pc.Now += (long)Guard.HoldAfterUpdate.TotalMilliseconds;
            await pc.Sync();
            check($"Leitura do IP de casa, {name}: sem nada medido, ao fim do prazo a Steam também vai, e os servidores nunca", !pc.SteamOnPhone && pc.ServersBlocked && !pc.LeftHome.Contains("servers"), pc.Seen);
        }

        var ok = await new Pc("all", steam: true).Updated();
        var trusted = await Measure(ok, await ok.Sync(), mobile, null, home, home);
        check("Leitura do IP de casa: lido pelo caminho normal, confia e a Steam nunca saiu por casa", trusted && !ok.LeftHome.Contains("steam") && ok.RestOnPhone && ok.DnsAndIpv6Held && !ok.ServersBlocked, ok.Seen);

        var noSteam = await new Pc("all", steam: false).Updated();
        await noSteam.Sync();
        noSteam.HomeUnread = true;
        await noSteam.Sync();
        check("Leitura do IP de casa: com a Steam fora do telemóvel não fica nada à espera", !noSteam.RestOnPhone && !noSteam.SteamOnPhone && noSteam.ServersBlocked, noSteam.Seen);
    }

    // O router mudou de IP e o telemóvel está no Wi-Fi de casa: o IP de casa guardado é velho, e só o de agora o mostra
    static async Task HomeRead(CheckFn check)
    {
        const string oldHome = "198.51.100.77", newHome = "198.51.100.78", mobile = "203.0.113.77";
        async Task<(Pc, GuardReport)> Held() { var p = await new Pc("all", steam: true).Updated(); return (p, await p.Sync()); }

        var (pc, rep) = await Held();
        check("IP de casa no Update, Whole PC: lê-se pela placa de casa, nunca pelo telemóvel nem por uma VPN",
            MainWindow.HomesPastHold(rep).Select(a => a.Name).SequenceEqual(new[] { "Home test" })
            && MainWindow.HomesPastHold(new GuardReport { WholePcHeld = true, Adapters = new() { new Adapter { Index = 5, Up = true, LocalIp = "192.0.2.9", Gateway = "192.0.2.1", IsVpn = true } } }).Count == 0);
        var trusted = await Measure(pc, rep, newHome, newHome, newHome, oldHome);
        check("IP de casa velho: o telemóvel no Wi-Fi de casa não passa por dados móveis, e os servidores ficam bloqueados", !trusted && pc.ServersBlocked, pc.Seen);

        (pc, rep) = await Held();
        trusted = await Measure(pc, rep, newHome, null, newHome, oldHome);
        check("IP de casa velho e ilegível com a espera: lê-se depois de as rotas saírem, e os servidores ficam bloqueados", !trusted && pc.ServersBlocked && !pc.RestOnPhone, pc.Seen);

        (pc, rep) = await Held();
        trusted = await Measure(pc, rep, mobile, newHome, newHome, oldHome);
        check("IP de casa lido, telemóvel em dados móveis: confia sem nada ter saído por casa", trusted && !pc.ServersBlocked && pc.LeftHome.Count == 0, pc.Seen);

        // Duas ligações de casa com IPs públicos diferentes: A (índice 5) responde primeiro, B (9) é a que o Windows usa, e o telemóvel está
        // no Wi-Fi de B. Só o caminho normal sabe qual das duas conta, por isso à espera não se lê nenhuma
        const string publicA = "203.0.113.50", publicB = "203.0.113.90";
        Adapter At(int index, string name, string net) => new() { Index = index, Name = name, Id = "{" + name + "}", Up = true, LocalIp = net + ".20", Gateway = net + ".1" };
        async Task<(Pc, GuardReport)> TwoHomes()
        {
            var p = new Pc("all", steam: true);
            p.Adapters = new() { p.Phone!, At(5, "home-a", "198.51.100"), At(9, "home-b", "203.0.113") };
            await p.Updated();
            return (p, await p.Sync());
        }
        (pc, rep) = await TwoHomes();
        check("IP de casa com duas ligações de casa: à espera não se lê nenhuma", rep.WholePcHeld && MainWindow.HomesPastHold(rep).Count == 0, string.Join(", ", MainWindow.HomesPastHold(rep).Select(a => a.Name)));
        trusted = await Measure(pc, rep, phoneIp: publicB, pastHold: publicA, usual: publicB, saved: publicB);
        check("IP de casa com duas ligações de casa: o telemóvel no Wi-Fi da que o Windows usa não fica de confiança", !trusted && pc.ServersBlocked && !pc.LeftHome.Contains("servers"), pc.Seen);
        (pc, rep) = await TwoHomes();
        trusted = await Measure(pc, rep, phoneIp: mobile, pastHold: publicA, usual: publicB, saved: publicB);
        check("IP de casa com duas ligações de casa: em dados móveis confia, e a Steam nunca saiu por casa", trusted && !pc.LeftHome.Contains("steam") && !pc.LeftHome.Contains("servers") && pc.RestOnPhone, pc.Seen);

        var game = await new Pc("servers", steam: true).Updated();
        rep = await game.Sync();
        check("IP de casa no Update, só a Steam no telemóvel: mede-se como sempre", !rep.WholePcHeld && MainWindow.HomesPastHold(rep).Count == 0 && !MainWindow.HoldNeedsHome(rep, mobile, null));
        check("IP de casa sem rede de casa: a espera não depende dele", !MainWindow.HoldNeedsHome(new GuardReport { WholePcHeld = true, HasHome = false }, mobile, null));
        check("IP de casa: sem resposta do telemóvel nada muda", !MainWindow.HoldNeedsHome(new GuardReport { WholePcHeld = true, HasHome = true }, null!, null));
    }

    // O pedido a sério, sem sair deste PC: um servidor em 127.0.0.1 só responde a quem o pede pela placa certa
    static async Task Past(CheckFn check)
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        var served = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var c = await listener.AcceptTcpClientAsync(stop.Token);
                    var s = c.GetStream();
                    _ = await s.ReadAsync(new byte[2048], stop.Token);
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 12\r\nConnection: close\r\n\r\n198.51.100.7"), stop.Token);
                }
            }
            catch { }
        });
        try
        {
            var loop = new Adapter { Index = System.Net.NetworkInformation.NetworkInterface.LoopbackInterfaceIndex, LocalIp = "127.0.0.1" };
            var gone = new Adapter { Index = 999999, LocalIp = "127.0.0.1" };
            check("IP de casa por fora das rotas: responde pela placa pedida", await Net.HomePublicIpPast(new[] { loop }, new[] { url }) == "198.51.100.7");
            check("IP de casa por fora das rotas: por uma placa que não existe não sai por outra", await Net.HomePublicIpPast(new[] { gone }, new[] { url }) == null);
            check("IP de casa por fora das rotas: a segunda placa responde quando a primeira não", await Net.HomePublicIpPast(new[] { gone, loop }, new[] { url }) == "198.51.100.7");

            // Um proxy do sistema neste PC (127.0.0.1): não se chega a ele a partir da placa de casa, e o IP que desse era o da saída dele
            var system = System.Net.Http.HttpClient.DefaultProxy;
            try
            {
                System.Net.Http.HttpClient.DefaultProxy = new WebProxy("http://127.0.0.1:9");   // ninguém responde aí
                check("IP de casa por fora das rotas: um proxy do sistema em 127.0.0.1 não a estraga", await Net.HomePublicIpPast(new[] { loop }, new[] { url }) == "198.51.100.7");
            }
            finally { System.Net.Http.HttpClient.DefaultProxy = system; }

            // Um site que aceita a ligação e nunca responde: desiste no prazo, e a primeira placa não gasta o tempo da segunda
            var mute = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            mute.Start();
            try
            {
                var silent = "http://127.0.0.1:" + ((IPEndPoint)mute.LocalEndpoint).Port;
                var took = System.Diagnostics.Stopwatch.StartNew();
                var none = await Net.HomePublicIpPast(new[] { loop }, new[] { silent, silent, silent }, TimeSpan.FromSeconds(1));
                check("IP de casa por fora das rotas: sem resposta desiste no prazo, uma só vez para os três sites", none == null && took.Elapsed < TimeSpan.FromSeconds(10), took.Elapsed.ToString());
                // Cada placa tem a sua metade do tempo: na primeira só o site mudo gasta a dela, e a segunda ainda lê o outro
                var turn = 0;
                var both = await Net.HomePublicIpPast(new[] { loop, loop }, new OnceSlow(() => turn++ == 0 ? silent : url), TimeSpan.FromSeconds(6));
                check("IP de casa por fora das rotas: uma placa lenta não gasta o tempo da seguinte", both == "198.51.100.7", both ?? "null");
            }
            finally { mute.Stop(); }
        }
        finally { stop.Cancel(); listener.Stop(); await served; }
    }

    /// <summary>Uma lista de um site só, escolhido de cada vez que é lida: o mudo para a primeira placa, o que responde para a segunda.</summary>
    sealed class OnceSlow(Func<string> next) : IReadOnlyList<string>
    {
        public string this[int index] => next();
        public int Count => 1;
        public IEnumerator<string> GetEnumerator() { yield return next(); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // A própria janela: com o PC inteiro à espera pede o IP de casa por fora das rotas, e sem resposta não chega à parte que dá confiança
    static async Task WindowReads(CheckFn check)
    {
        const System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        foreach (var held in new[] { true, false })
        {
            var pc = await new Pc("all", steam: true).Updated();
            var w = Window(pc.S, justUpdated: true);
            var adapters = pc.Adapters.ToList();
            // O resto do PC sai pelo telemóvel nos dois casos: o caminho normal nunca pede o IP de casa, e um pedido só pode ser o novo
            SetField(w, "_last", new GuardReport { Adapters = adapters, Candidate = pc.Phone, PcDefaultIndex = pc.Phone!.Index, HasHome = true, WholePcHeld = held, EffectiveMode = "all" });
            var asked = new List<string>();
            PhoneWork.Probe = what => { lock (asked) asked.Add(what); return false; };   // conta e para: nada sai deste PC
            try { await (Task)typeof(MainWindow).GetMethod("RefreshPublicIpsCore", inst)!.Invoke(w, null)!; }
            catch { }   // esta janela não tem ecrã: depois de ler os IPs não há onde os mostrar
            finally { PhoneWork.Probe = null; }
            check(held ? "A janela, à espera em Whole PC: pede o IP de casa por fora das rotas" : "A janela, sem espera e com o PC no telemóvel: não o pede",
                asked.Contains("phone-ip") && asked.Count(a => a == "home-ip") == (held ? 1 : 0), string.Join(", ", asked));

            SetField(w, "_homeUnread", held);
            var ask = Ask(w);
            check($"A janela diz ao Guard se o IP de casa ficou por ler ({held})", ask.HomeUnread == held && ask.AfterUpdate);
        }
        // Lido na fonte: sem o IP do telemóvel (só um telemóvel a sério responde) não se chega aqui num teste
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Protection.cs")).Replace("\r\n", "\n");
        var core = src[src.IndexOf("async Task RefreshPublicIpsCore()", StringComparison.Ordinal)..];
        int stop = core.IndexOf("if (HoldNeedsHome(rep, e, h))", StringComparison.Ordinal), trust = core.IndexOf("_verifiedKey = verified;", StringComparison.Ordinal);
        var block = stop < 0 ? "" : core[stop..core.IndexOf("\n        }\n", stop, StringComparison.Ordinal)];
        check("A janela: sem o IP de casa para comparar, para antes de confiar, tira o PC do telemóvel e mede outra vez",
            stop > 0 && trust > stop && block.IndexOf("_homeUnread = true;", StringComparison.Ordinal) is > 0 and var a && block.IndexOf("await SyncNow(force: true);", StringComparison.Ordinal) > a
            && block.Contains("await RefreshPublicIpsCore();") && block.TrimEnd().EndsWith("return;", StringComparison.Ordinal), block);
    }

    // Quando deixa de esperar: sai tudo como sempre saiu, e nunca volta a esperar
    static async Task Ends(CheckFn check)
    {
        async Task Ended(string name, Action<Pc> change, Distrust distrust = Distrust.None)
        {
            var pc = await new Pc("all", steam: true).Updated();
            await pc.Sync();
            var held = pc.RestOnPhone && pc.SteamOnPhone;
            change(pc);
            await pc.Sync(distrust: distrust);
            var off = !pc.Table.Any(r => Guard.SplitPrefixes.Contains(r.Prefix) || Net.ValvePrefixes.Contains(r.Prefix)) && Firewall.WholePcRules.All(n => !pc.Rules.ContainsKey(n));
            check($"Update com proteção: {name}, as rotas e as regras do PC inteiro saem e os servidores ficam bloqueados", held && off && pc.ServersBlocked, pc.Seen);
            await pc.Sync();
            check($"Update com proteção: {name}, e não volta a esperar", Firewall.WholePcRules.All(n => !pc.Rules.ContainsKey(n)) && pc.ServersBlocked, pc.Seen);
        }
        await Ended("o IP medido é o de casa", _ => { }, Distrust.SameIp);
        await Ended("o Wi-Fi do telemóvel está ligado", _ => { }, Distrust.PhoneWifi);
        await Ended("o IP de casa não é conhecido", _ => { }, Distrust.NoHome);
        await Ended("o IP nunca é medido em 2 minutos", pc => pc.Now += (long)Guard.HoldAfterUpdate.TotalMilliseconds);
        await Ended("o telemóvel mudou de IP local", pc => pc.Adapters[0] = Pc.PhoneAt(local: "192.0.2.77"));
        await Ended("o telemóvel saiu", pc => { pc.Adapters.RemoveAt(0); pc.Table.Clear(); });
        await Ended("o cabo voltou noutra placa", pc => { pc.Table.Clear(); pc.Adapters[0] = Pc.PhoneAt(index: 9903); });
        await Ended("a ligação caiu e voltou igual entre duas syncs", pc => pc.Table.Clear());

        // Quase no fim ainda espera: o prazo é o prazo
        var late = await new Pc("all", steam: true).Updated();
        await late.Sync();
        late.Now += (long)Guard.HoldAfterUpdate.TotalMilliseconds - 1;
        await late.Sync();
        check("Update com proteção: até ao fim do prazo nada sai por casa", late.LeftHome.Count == 0, late.Seen);

        // Uma queda depois de medido é uma queda como as outras
        var drop = await new Pc("all", steam: true).Updated();
        await drop.Sync();
        drop.VerifiedKey = Guard.KeyOf(drop.Phone);
        await drop.Sync();
        drop.VerifiedKey = null;
        await drop.Sync();
        check("Update com proteção: depois de medido, perder a confiança volta a tirar as rotas", !drop.RestOnPhone && !drop.SteamOnPhone && drop.ServersBlocked, drop.Seen);

        // Desligar a proteção e fechar a app a meio da espera
        var off = await new Pc("all", steam: true).Updated();
        await off.Sync();
        var left = await off.G.RestoreAll(Servers, keepRegions: true);
        check("Update com proteção: desligar a meio tira tudo", left == null && off.Table.Count == 0 && off.Rules.Count == 0, (left ?? "") + " " + off.Seen);
        await off.Sync(on: false);
        await off.Sync();
        check("Update com proteção: ligada outra vez a seguir, não espera por rotas que já não há", Firewall.WholePcRules.All(n => !off.Rules.ContainsKey(n)) && off.ServersBlocked, off.Seen);

        var keep = await new Pc("all", steam: true).Updated();
        await keep.Sync();
        await keep.G.KeepOnClose(cs2Running: false);
        check("Update com proteção: fechar com Keep a meio não deixa o PC sem DNS nem preso ao telemóvel", Firewall.WholePcRules.All(n => !keep.Rules.ContainsKey(n)) && !keep.RestOnPhone && keep.ServersBlocked, keep.Seen);
    }

    // Sem Update, ou sem nada deixado pela cópia antiga, é como sempre foi
    static async Task SameAsBefore(CheckFn check)
    {
        var pc = await new Pc("all", steam: true).Updated();
        await pc.Sync(update: false);
        check("Arranque sem Update: as rotas e as regras do PC inteiro saem até o IP ser medido, como antes",
            !pc.RestOnPhone && !pc.SteamOnPhone && Firewall.WholePcRules.All(n => !pc.Rules.ContainsKey(n)) && pc.ServersBlocked, pc.Seen);

        var clean = new Pc("all", steam: true);
        await clean.Sync();
        check("Update sem nada deixado no telemóvel: nenhuma rota nova nem regra de DNS antes de medir",
            !clean.RestOnPhone && !clean.SteamOnPhone && Firewall.WholePcRules.All(n => !clean.Rules.ContainsKey(n)) && clean.ServersBlocked, clean.Seen);

        var steamOff = await new Pc("servers", steam: true).Updated();
        steamOff.S.SteamOnEgress = false;
        await steamOff.Sync();
        check("Update com a Steam pelo telemóvel entretanto desligada: as rotas dela saem", !steamOff.SteamOnPhone, steamOff.Seen);
    }
}
