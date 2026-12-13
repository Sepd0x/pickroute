#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// A Firewall do Guard por comportamento, sem COM: as escritas vão a um broker que grava (INetworkBroker) e as leituras a uma Firewall
// em memória (Guard.FirewallView) que guarda o que o broker escreveu. As placas são de mentira (Guard com scan próprio) e a tabela de
// rotas também, por isso nada mexe na rede deste PC. Antes só havia testes que liam o texto do Guard (RevisaoGTests).
static class GuardFirewallTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    /// <summary>A Firewall em memória: o broker escreve nela, o Guard lê dela.</summary>
    sealed class FakeFirewall : INetworkBroker
    {
        public readonly Dictionary<string, Firewall.FwRule> Rules = new();
        public readonly List<string> Calls = new();
        public string? Off;                       // a Firewall do Windows desligada (CheckEnabled)
        public string? Refuse;                    // o nome de uma regra que o Windows recusa escrever
        public Func<Firewall.FwRule, bool>? BeforeVerify;   // o teste segura a leitura a meio
        public string? Stuck;                     // o nome de uma regra que o Windows não tira
        public Func<string, ProcResult>? RouteAnswer;   // o que o Windows responde ao pedido de uma rota (por defeito, feito)
        public FirewallCheck? Issue;               // outra razão (serviço parado, política de grupo): vence o Off
        public Guard.FirewallView View => new(() => Issue ?? (FirewallCheck?)Off, Verify, Remaining);

        public void ApplyRule(Firewall.FwRule rule)
        {
            lock (Rules)
            {
                Calls.Add("apply " + rule.Name);
                if (rule.Name == Refuse) throw new UnauthorizedAccessException("Access is denied.");
                Rules[rule.Name] = rule;
            }
        }
        public void RemoveRule(string name) { lock (Rules) { Calls.Add("remove " + name); if (name != Stuck) Rules.Remove(name); } }
        public int BlockEverySource(string name)
        {
            lock (Rules)
            {
                Calls.Add("block-all " + name);
                if (!Rules.TryGetValue(name, out var r)) return 0;
                Rules[name] = r with { AllowLocalIp = null, LocalAddresses = "*" };
                return 1;
            }
        }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { lock (Rules) Calls.Add("banned-except"); }
        public (int Removed, int Left) RemoveLegacyRules() { lock (Rules) Calls.Add("legacy"); return (0, 0); }
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) { lock (Rules) Calls.Add($"route {prefix}"); return Task.FromResult(RouteAnswer?.Invoke(prefix) ?? new ProcResult(0, "")); }
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));

        bool Verify(Firewall.FwRule want)
        {
            if (BeforeVerify?.Invoke(want) == false) return false;
            lock (Rules)
            {
                // Como o Firewall.Verify: sem regra só está certo quando não há nada para bloquear
                if (!Rules.TryGetValue(want.Name, out var have)) return want.RemoteIps != null && want.RemoteIps.Count == 0;
                return Same(have.RemoteIps, want.RemoteIps) && have.Program == want.Program && have.AllowLocalIp == want.AllowLocalIp
                    && have.Protocol == want.Protocol && have.RemotePorts == want.RemotePorts && have.LocalAddresses == want.LocalAddresses;
            }
        }

        static bool Same(IReadOnlyCollection<string>? a, IReadOnlyCollection<string>? b) =>
            a == null ? b == null : b != null && a.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x));

        FirewallRules Remaining() { lock (Rules) { var r = new FirewallRules(); r.AddRange(Rules.Keys); return r; } }

        public string[] Written() { lock (Rules) return Calls.Where(c => c.StartsWith("apply ", StringComparison.Ordinal)).Select(c => c[6..]).ToArray(); }
        public bool Has(string name) { lock (Rules) return Rules.ContainsKey(name); }
        public Firewall.FwRule? Get(string name) { lock (Rules) return Rules.TryGetValue(name, out var r) ? r : null; }
    }

    // Placas de mentira: o telemóvel e a rede de casa, com índices que este PC não tem
    static readonly Adapter Phone = new() { Index = 9901, Name = "Phone test", Id = "{phone-test}", Up = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1", IsPhone = true };
    static readonly Adapter Home = new() { Index = 9902, Name = "Home test", Id = "{home-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
    static readonly string[] Servers = { "203.0.113.5", "203.0.113.6" };

    static string OwnedFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-guardfw-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        return Path.Combine(dir, "owned.json");
    }

    static (Guard G, FakeFirewall Fw) Make(List<Adapter>? adapters = null)
    {
        var fw = new FakeFirewall();
        var list = adapters ?? new List<Adapter> { Phone, Home };
        var g = new Guard(OwnedFile(), routes: new Guard.RouteTable(() => Task.FromResult(new List<Net.Route>()), _ => Task.FromResult(new ProcResult(0, ""))),
            net: fw, firewall: fw.View, scan: () => list.ToList());
        return (g, fw);
    }

    static Settings S(string mode = "servers", bool game = false) => new() { Mode = mode, GameMode = game, LockCs2 = false, KeepPcOffPhone = false, SteamOnEgress = false, LegacyCleaned = true, RulesRenamed = true };

    static SyncRequest Trusted(bool force = false, bool on = true) => new(Servers) { Force = force, VerifiedKey = Guard.KeyOf(Phone), On = on };

    public static async Task Run(CheckFn check)
    {
        await Servers_(check);
        await NotTrusted(check);
        await WholePc(check);
        await HomeAndOff(check);
        await FirewallOff(check);
        await ProtecaoVerificada(check);
        await OneRefused(check);
        await Cs2Lock(check);
        await Released(check);
        await Close(check);
        await KeepLeftARule(check);
        await RouteRefused(check);
        await OwnedNotSaved(check);
    }

    static List<string> LogWhile(Action work)
    {
        var lines = new List<string>();
        void On(LogEntry e) { lock (lines) lines.Add(e.Level + " " + e.Text); }
        Log.Added += On;
        try { work(); } finally { Log.Added -= On; }
        lock (lines) return lines.ToList();
    }

    // Fechar com Keep quando o Windows não tira uma regra do PC inteiro: fica dito no Log, com o nome da regra
    static async Task KeepLeftARule(CheckFn check)
    {
        var (g, fw) = Make();
        await g.Sync(S("all"), Trusted());
        fw.Stuck = Firewall.WholePcRules[0];
        var log = LogWhile(() => g.KeepOnClose(cs2Running: false).GetAwaiter().GetResult());
        check("Guard Firewall: uma regra do PC inteiro que ficou ao fechar com Keep vai para o Log como erro, pelo nome",
            fw.Has(Firewall.WholePcRules[0]) && log.Any(l => l.StartsWith("Error", StringComparison.Ordinal) && l.Contains(Firewall.WholePcRules[0]) && l.Contains("didn't remove")), string.Join(" | ", log));

        var (g2, _) = Make();
        await g2.Sync(S("all"), Trusted());
        var quiet = LogWhile(() => g2.KeepOnClose(cs2Running: false).GetAwaiter().GetResult());
        check("Guard Firewall: com tudo tirado, fechar com Keep não escreve esse erro", !quiet.Any(l => l.Contains("didn't remove")), string.Join(" | ", quiet));
    }

    // O Windows recusa uma rota: não fica como da app e a sync seguinte pede-a outra vez; "já existe" conta como da app
    static async Task RouteRefused(CheckFn check)
    {
        var (g, fw) = Make();
        fw.RouteAnswer = _ => new ProcResult(1, "Access is denied.");
        await g.Sync(S(), Trusted());
        var asked = fw.Calls.Count(c => c.StartsWith("route 203.0.113.", StringComparison.Ordinal));
        check("Guard Firewall: uma rota recusada não fica na lista das rotas da app", asked == Servers.Length && g.Owned().Routes.Count == 0, string.Join(" | ", g.Owned().Routes));
        await g.Sync(S(), Trusted(force: true));
        check("Guard Firewall: e a sync seguinte pede-a outra vez", fw.Calls.Count(c => c.StartsWith("route 203.0.113.", StringComparison.Ordinal)) == asked * 2, string.Join(" | ", fw.Calls));
        check("Guard Firewall: com a rota recusada o kill switch fica na mesma", fw.Has(Firewall.RuleName), "");

        var (g2, fw2) = Make();
        fw2.RouteAnswer = _ => new ProcResult(1, "The object already exists.");
        await g2.Sync(S(), Trusted());
        check("Guard Firewall: uma rota que o Windows diz já existir conta como da app", Servers.All(s => g2.Owned().Routes.Any(o => o.StartsWith(s + "/32|", StringComparison.Ordinal))),string.Join(" | ", g2.Owned().Routes));
    }

    // O owned.json preso ao arrancar: as rotas não ficam registadas, e o Log di-lo uma vez
    static async Task OwnedNotSaved(CheckFn check)
    {
        var file = OwnedFile();
        File.WriteAllText(file, "{}");
        var fw = new FakeFirewall();
        Guard g;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            g = new Guard(file, routes: new Guard.RouteTable(() => Task.FromResult(new List<Net.Route>()), _ => Task.FromResult(new ProcResult(0, ""))),
                net: fw, firewall: fw.View, scan: () => new List<Adapter> { Phone, Home });
        var lines = new List<string>();
        void On(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += On;
        try { await g.Sync(S(), Trusted()); await g.Sync(S(), Trusted(force: true)); } finally { Log.Added -= On; }
        int said;
        lock (lines) said = lines.Count(l => l.Contains("owned.json couldn't be opened when the app started"));
        check("Guard Firewall: com o owned.json preso ao arrancar, o Log diz uma vez que as rotas não ficam registadas",
            said == 1 && File.ReadAllText(file) == "{}", said + " / " + File.ReadAllText(file));
    }

    // Jogo só (servers) com o telemóvel confiável: o kill switch deixa os servidores sair só pelo IP local do telemóvel
    static async Task Servers_(CheckFn check)
    {
        var (g, fw) = Make();
        var rep = await g.Sync(S(), Trusted());
        var kill = fw.Get(Firewall.RuleName);
        check("Guard Firewall: o kill switch bloqueia os servidores da lista fora do IP local do telemóvel",
            kill != null && kill.AllowLocalIp == Phone.LocalIp && kill.RemoteIps.OrderBy(x => x).SequenceEqual(Servers) && kill.Program == null, string.Join(" | ", fw.Calls));
        check("Guard Firewall: a regra do teste do IP é escrita para o telemóvel", fw.Get(Firewall.EchoRuleName)?.AllowLocalIp == Phone.LocalIp);
        check("Guard Firewall: sem a trava do CS2, a regra dela sai", fw.Calls.Contains("remove " + Firewall.Cs2RuleName) && !fw.Has(Firewall.Cs2RuleName));
        check("Guard Firewall: fora do PC inteiro, as regras de DNS e IPv6 saem", Firewall.WholePcRules.All(n => fw.Calls.Contains("remove " + n) && !fw.Has(n)));
        check("Guard Firewall: o relatório diz o kill switch confirmado", rep.Error == null && rep.KillSwitchOk && rep.Egress?.Index == Phone.Index, rep.Error ?? "");
        var firstCalls = fw.Calls.Count;
        check("Guard Firewall: a Firewall vem antes das rotas", fw.Calls.FindIndex(c => c.StartsWith("apply ", StringComparison.Ordinal)) < fw.Calls.FindIndex(c => c.StartsWith("route ", StringComparison.Ordinal)), string.Join(" | ", fw.Calls));

        // A sync seguinte, com tudo igual e confirmado, não reescreve nada
        fw.Calls.Clear();
        await g.Sync(S(), Trusted());
        check("Guard Firewall: tudo igual e confirmado, nada é reescrito", fw.Written().Length == 0, string.Join(" | ", fw.Calls));

        // Uma regra apagada por outro programa volta na sync seguinte
        fw.Rules.Remove(Firewall.RuleName);
        fw.Calls.Clear();
        rep = await g.Sync(S(), Trusted());
        check("Guard Firewall: o kill switch apagado por fora volta na sync seguinte", fw.Written().Contains(Firewall.RuleName) && fw.Has(Firewall.RuleName) && rep.KillSwitchOk, string.Join(" | ", fw.Calls));

        // Um servidor novo na lista reescreve o kill switch com ele
        fw.Calls.Clear();
        await g.Sync(S(), new SyncRequest(Servers.Append("203.0.113.7").ToArray()) { VerifiedKey = Guard.KeyOf(Phone) });
        check("Guard Firewall: um servidor novo entra no kill switch", fw.Get(Firewall.RuleName)?.RemoteIps.Contains("203.0.113.7") == true, string.Join(" | ", fw.Calls));
        _ = firstCalls;
    }

    // Sem confiança (a chave do telemóvel mudou e o IP ainda não foi medido): o kill switch fecha tudo
    static async Task NotTrusted(CheckFn check)
    {
        var (g, fw) = Make();
        var rep = await g.Sync(S(), new SyncRequest(Servers) { VerifiedKey = "outra|0.0.0.0" });
        var kill = fw.Get(Firewall.RuleName);
        check("Guard Firewall: telemóvel ainda não confiável, o kill switch bloqueia de todos os IPs locais", kill != null && kill.AllowLocalIp == null && rep.Egress == null && rep.Distrust == Distrust.Unchecked);
        check("Guard Firewall: e o teste do IP continua a poder sair pelo telemóvel", fw.Get(Firewall.EchoRuleName)?.AllowLocalIp == Phone.LocalIp);

        // Sem telemóvel nenhum: tudo bloqueado também
        var (g2, fw2) = Make(new List<Adapter> { Home });
        var rep2 = await g2.Sync(S(), Trusted());
        check("Guard Firewall: sem telemóvel, o kill switch bloqueia tudo", fw2.Get(Firewall.RuleName)?.AllowLocalIp == null && rep2.Egress == null && rep2.Candidate == null);
    }

    // PC inteiro: DNS só pelo telemóvel e IPv6 bloqueado; ao voltar ao jogo só, saem
    static async Task WholePc(CheckFn check)
    {
        var (g, fw) = Make();
        var rep = await g.Sync(S("all"), Trusted());
        check("Guard Firewall: PC inteiro escreve DNS (UDP e TCP) só pelo IP do telemóvel",
            fw.Get(Firewall.DnsUdpRuleName) is { } u && u.AllowLocalIp == Phone.LocalIp && u.RemotePorts == "53" && u.Protocol == Firewall.NET_FW_IP_PROTOCOL_UDP
            && fw.Get(Firewall.DnsTcpRuleName) is { } t && t.AllowLocalIp == Phone.LocalIp && t.Protocol == Firewall.NET_FW_IP_PROTOCOL_TCP, string.Join(" | ", fw.Calls));
        check("Guard Firewall: e bloqueia o IPv6 todo", fw.Get(Firewall.Ipv6RuleName)?.LocalAddresses == Firewall.AllIpv6);
        check("Guard Firewall: o relatório confirma o DNS e o IPv6", rep.DnsOk == true && rep.Ipv6Ok == true);

        await g.Sync(S("servers"), Trusted());
        check("Guard Firewall: de volta ao jogo só, as regras do PC inteiro saem", Firewall.WholePcRules.All(n => !fw.Has(n)));

        // O modo do jogo: PC inteiro só com o CS2 aberto
        await g.Sync(S("servers", game: true), Trusted() with { Cs2Running = true });
        var withCs2 = Firewall.WholePcRules.All(fw.Has);
        await g.Sync(S("servers", game: true), Trusted());
        check("Guard Firewall: modo do jogo, PC inteiro só enquanto o CS2 está aberto", withCs2 && Firewall.WholePcRules.All(n => !fw.Has(n)));

        // Sem confiança, nada de DNS só pelo telemóvel (o PC ficaria sem nomes)
        var (g2, fw2) = Make();
        await g2.Sync(S("all"), new SyncRequest(Servers) { VerifiedKey = "outra|0.0.0.0" });
        check("Guard Firewall: PC inteiro sem confiança não escreve o DNS nem o IPv6", Firewall.WholePcRules.All(n => !fw2.Has(n)) && fw2.Get(Firewall.RuleName)?.AllowLocalIp == null);
    }

    // No phone e proteção desligada: as regras da proteção saem; desligada ainda mede o IP pelo telemóvel
    static async Task HomeAndOff(CheckFn check)
    {
        var (g, fw) = Make();
        await g.Sync(S("all"), Trusted());
        fw.Calls.Clear();
        var rep = await g.Sync(S("home"), Trusted());
        check("Guard Firewall: No phone tira as regras da proteção", Firewall.ProtectionRuleNames.All(n => !fw.Has(n)) && rep.EffectiveMode == "home", string.Join(" | ", fw.Calls));
        check("Guard Firewall: No phone não escreve regra nenhuma", fw.Written().Length == 0, string.Join(" | ", fw.Calls));

        var (g2, fw2) = Make();
        await g2.Sync(S(), Trusted());
        fw2.Calls.Clear();
        var off = await g2.Sync(S(), Trusted(on: false));
        check("Guard Firewall: desligada, o kill switch e o resto saem", !fw2.Has(Firewall.RuleName) && Firewall.WholePcRules.All(n => !fw2.Has(n)) && off.EffectiveMode == "off");
        check("Guard Firewall: desligada, só a regra do teste do IP volta a ser escrita", fw2.Written().SequenceEqual(new[] { Firewall.EchoRuleName }), string.Join(" | ", fw2.Calls));
    }

    // A Firewall do Windows desligada: nada é escrito e o relatório diz porquê
    static async Task FirewallOff(CheckFn check)
    {
        var (g, fw) = Make();
        fw.Off = "Windows Firewall is off for the Public profile";
        var rep = await g.Sync(S(), Trusted());
        check("Guard Firewall: com a Firewall do Windows desligada nada é escrito", fw.Written().Length == 0 && rep.FirewallProblem == fw.Off && !rep.KillSwitchOk, string.Join(" | ", fw.Calls));
        fw.Off = null;
        rep = await g.Sync(S(), Trusted());
        check("Guard Firewall: ligada outra vez, as regras são escritas", fw.Has(Firewall.RuleName) && rep.KillSwitchOk);
    }

    // "Protected" só depois de verificar: a Firewall a correr e a mandar nas regras, e as regras lidas de volta (ProtectionCheck)
    static async Task ProtecaoVerificada(CheckFn check)
    {
        var stopped = new FirewallCheck(FirewallIssue.ServiceStopped, "The Windows Defender Firewall service isn't running, so Windows Firewall blocks nothing");
        var policy = new FirewallCheck(FirewallIssue.GroupPolicy, "A group policy runs Windows Firewall on this PC and ignores the app's rules");

        // Serviço parado: nada é escrito, o relatório diz qual e nunca fica verde
        var (g, fw) = Make();
        fw.Issue = stopped;
        var rep = await g.Sync(S(), Trusted());
        check("Proteção verificada: com o serviço da Firewall parado nada é escrito e o relatório diz porquê",
            fw.Written().Length == 0 && rep.FirewallIssue == FirewallIssue.ServiceStopped && rep.FirewallProblem == stopped.Text && !rep.KillSwitchOk, string.Join(" | ", fw.Calls));
        check("Proteção verificada: com o serviço parado nunca fica verde", ProtectionCheck.Gap(rep, Servers.Length, false) == ProtectionGap.Firewall && !ProtectionCheck.Holds(rep));

        // Política de grupo depois de ligada: as regras já escritas ficam (tirá-las deixava passar o IP de casa), mas nada fica verde
        var (g2, fw2) = Make();
        var ok = await g2.Sync(S(), Trusted());
        fw2.Calls.Clear();
        fw2.Issue = policy;
        var gp = await g2.Sync(S(), Trusted());
        check("Proteção verificada: uma política de grupo a meio tira o verde e diz qual", ProtectionCheck.Holds(ok) && !ProtectionCheck.Holds(gp)
            && gp.FirewallIssue == FirewallIssue.GroupPolicy && ProtectionCheck.Gap(gp, Servers.Length, false) == ProtectionGap.Firewall
            && ProtectionCheck.Text(ProtectionGap.Firewall, gp).Title == Firewall.IssueTitle(FirewallIssue.GroupPolicy), gp.FirewallProblem ?? "");
        check("Proteção verificada: com a política de grupo as regras já escritas ficam no sítio", fw2.Has(Firewall.RuleName) && !fw2.Calls.Any(c => c.StartsWith("remove", StringComparison.Ordinal)), string.Join(" | ", fw2.Calls));

        // A regra apagada por fora: a sync seguinte lê-a de volta, escreve-a outra vez e só então confirma
        fw2.Issue = null;
        lock (fw2.Rules) fw2.Rules.Remove(Firewall.RuleName);
        var back = await g2.Sync(S(), Trusted());
        check("Proteção verificada: o kill switch apagado por fora volta e é lido de volta", fw2.Has(Firewall.RuleName) && back.KillSwitchOk && ProtectionCheck.Holds(back));
        // ... e se o Windows recusar escrevê-la outra vez, o bloqueio fica por confirmar e não há verde
        lock (fw2.Rules) fw2.Rules.Remove(Firewall.RuleName);
        fw2.Refuse = Firewall.RuleName;
        var refused = await g2.Sync(S(), Trusted());
        check("Proteção verificada: apagada e recusada, o bloqueio não está confirmado e não há verde",
            !refused.KillSwitchOk && ProtectionCheck.Gap(refused, Servers.Length, false) == ProtectionGap.Block && !ProtectionCheck.Holds(refused) && g2.FirewallWriteError != null);
        fw2.Refuse = null;

        // Hibernação e regresso: ao acordar o serviço ainda não arrancou e a ligação é medida outra vez (sem VerifiedKey)
        var (g3, fw3) = Make();
        var before = await g3.Sync(S(), Trusted());
        fw3.Issue = stopped;
        var waking = await g3.Sync(S(), new SyncRequest(Servers) { Force = true });
        check("Proteção verificada: ao acordar com o serviço parado não fica verde e diz qual", ProtectionCheck.Holds(before) && !ProtectionCheck.Holds(waking)
            && waking.FirewallIssue == FirewallIssue.ServiceStopped && ProtectionCheck.Gap(waking, Servers.Length, false) == ProtectionGap.Firewall);
        fw3.Issue = null;
        var after = await g3.Sync(S(), Trusted());
        check("Proteção verificada: com o serviço de volta, o bloqueio é lido outra vez e a proteção volta", ProtectionCheck.Holds(after) && after.FirewallIssue == FirewallIssue.None && after.FirewallProblem == null);

        // Proteção desligada com a política de grupo: o relatório guarda a razão (a Regions diz que o Windows não aplica a regra)
        var (g4, fw4) = Make();
        fw4.Issue = policy;
        var home = await g4.Sync(S(), Trusted(on: false));
        check("Proteção verificada: desligada, o relatório guarda a razão da Firewall", home.EffectiveMode == "off" && home.FirewallIssue == FirewallIssue.GroupPolicy
            && home.FirewallProblem == policy.Text && ProtectionCheck.Gap(home, Servers.Length, false) == ProtectionGap.NotOn);
    }

    // Uma regra recusada não deixa as outras num IP antigo
    static async Task OneRefused(CheckFn check)
    {
        var (g, fw) = Make();
        fw.Refuse = Firewall.EchoRuleName;
        var rep = await g.Sync(S("all"), Trusted());
        check("Guard Firewall: uma regra recusada não impede as outras", fw.Has(Firewall.RuleName) && Firewall.WholePcRules.All(fw.Has) && !fw.Has(Firewall.EchoRuleName), string.Join(" | ", fw.Calls));
        check("Guard Firewall: o kill switch continua confirmado", rep.KillSwitchOk);
        fw.Refuse = null;
        fw.Calls.Clear();
        await g.Sync(S("all"), Trusted());
        check("Guard Firewall: a regra recusada é tentada outra vez na sync seguinte", fw.Has(Firewall.EchoRuleName), string.Join(" | ", fw.Calls));
    }

    // A trava do CS2: o UDP do cs2.exe só pelo telemóvel
    static async Task Cs2Lock(CheckFn check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-guardfw-cs2-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var cs2 = Path.Combine(dir, "cs2.exe");
        File.WriteAllBytes(cs2, new byte[] { 0x4D, 0x5A });
        // O cs2.exe a fingir não tem a assinatura da Valve, que o CS2 guardado precisa: aqui conta como assinado
        Steam.TestSigned = p => string.Equals(p, cs2, StringComparison.OrdinalIgnoreCase);
        try
        {
            var (g, fw) = Make();
            var s = S();
            s.LockCs2 = true;
            s.Cs2Path = cs2;
            var rep = await g.Sync(s, Trusted());
            var expect = rep.Cs2Found ?? cs2;   // um CS2 aberto neste PC ganha ao guardado
            var rule = fw.Get(Firewall.Cs2RuleName);
            check("Guard Firewall: a trava do CS2 bloqueia o UDP do cs2.exe fora do telemóvel",
                rule != null && rule.Program == expect && rule.Protocol == Firewall.NET_FW_IP_PROTOCOL_UDP && rule.AllowLocalIp == Phone.LocalIp && rep.Cs2LockOk == true, string.Join(" | ", fw.Calls));
            s.LockCs2 = false;
            await g.Sync(s, Trusted());
            check("Guard Firewall: desligar a trava tira a regra", !fw.Has(Firewall.Cs2RuleName));
        }
        finally { Steam.TestSigned = null; try { Directory.Delete(dir, true); } catch { } }
    }

    // M1 (1.1.2) por comportamento: o Windows a encerrar a meio de uma sync do PC inteiro (a sync segura a leitura das regras) e o
    // RemoveRulesNow sem o gate. Nenhuma regra do PC inteiro pode ficar (sobrevivia ao reinício e deixava o PC sem DNS).
    static async Task Released(CheckFn check)
    {
        var (g, fw) = Make();
        await g.Sync(S("all"), Trusted());
        fw.Rules.Remove(Firewall.RuleName);   // a sync seguinte tem de reescrever
        var inRead = new ManualResetEventSlim();
        var go = new ManualResetEventSlim();
        fw.BeforeVerify = _ => { inRead.Set(); go.Wait(TimeSpan.FromSeconds(10)); return true; };
        var sync = g.Sync(S("all"), Trusted());
        inRead.Wait(TimeSpan.FromSeconds(10));
        var removing = Task.Run(() => g.RemoveRulesNow(Firewall.WholePcRules, TimeSpan.FromSeconds(3)));
        await Task.Delay(200);
        fw.BeforeVerify = null;
        go.Set();
        var rep = await sync;
        var inTime = await removing;
        check("Guard Firewall: Windows a encerrar a meio de uma sync, nenhuma regra do PC inteiro fica", Firewall.WholePcRules.All(n => !fw.Has(n)), string.Join(" | ", fw.Calls));
        check("Guard Firewall: e a sync a meio não escreve nada depois", rep.Error != null && inTime, rep.Error ?? "");
        fw.Calls.Clear();
        rep = await g.Sync(S("all"), Trusted());
        check("Guard Firewall: depois disso nenhuma sync escreve", fw.Written().Length == 0 && rep.Error != null, string.Join(" | ", fw.Calls));
    }

    // Fechar com Keep e Turn off protection
    static async Task Close(CheckFn check)
    {
        var (g, fw) = Make();
        await g.Sync(S("all"), Trusted());
        fw.Rules[Firewall.BannedIpRuleName] = new Firewall.FwRule(Firewall.BannedIpRuleName, new[] { "203.0.113.9" }, null, null, "test");
        await g.KeepOnClose(cs2Running: false);
        check("Guard Firewall: fechar com Keep deixa o kill switch e a regra do IP",
            fw.Has(Firewall.RuleName) && fw.Has(Firewall.EchoRuleName), string.Join(" | ", fw.Calls));
        check("Guard Firewall: e tira o PC inteiro e o bloqueio dos IPs banidos", Firewall.WholePcRules.All(n => !fw.Has(n)) && !fw.Has(Firewall.BannedIpRuleName));
        check("Guard Firewall: com o CS2 fechado o kill switch passa a bloquear de todas as ligações, pelo broker, antes de tirar o resto",
            fw.Rules[Firewall.RuleName].LocalAddresses == "*" && fw.Rules[Firewall.RuleName].AllowLocalIp == null
            && fw.Calls.IndexOf("block-all " + Firewall.RuleName) is >= 0 and var b && b < fw.Calls.IndexOf("remove " + Firewall.WholePcRules[0]), string.Join(" | ", fw.Calls));

        var (g3, fw3) = Make();
        await g3.Sync(S("all"), Trusted());
        var kill = fw3.Rules[Firewall.RuleName];
        await g3.KeepOnClose(cs2Running: true);
        check("Guard Firewall: com o CS2 aberto o kill switch fica como estava (o jogo segue pelo telemóvel)",
            // 1.2.3: só os cadeados do Dota 2 e do Deadlock (fechados) passam a bloquear tudo; o kill switch e o do CS2 não
            fw3.Rules[Firewall.RuleName] == kill && fw3.Calls.Where(c => c.StartsWith("block-all ", StringComparison.Ordinal)).All(c => Firewall.GameLockNames.Contains(c[10..])), string.Join(" | ", fw3.Calls));

        var (g2, fw2) = Make();
        await g2.Sync(S("all"), Trusted());
        var region = new Firewall.FwRule(Firewall.RulesToRemove(false).Except(Firewall.RulesToRemove(true)).First(), new[] { "203.0.113.50" }, null, null, "test");
        fw2.Rules[region.Name] = region;
        var left = await g2.RestoreAll(Servers, keepRegions: true);
        check("Guard Firewall: Turn off protection tira todas as regras da app menos a das regiões",
            Firewall.RulesToRemove(true).All(n => !fw2.Has(n)) && fw2.Has(region.Name), string.Join(" | ", fw2.Calls));
        check("Guard Firewall: e confirma pela leitura que não ficou nada", left == null, left ?? "");
        left = await g2.RestoreAll(Servers, keepRegions: false);
        check("Guard Firewall: --restore tira também a das regiões", !fw2.Has(region.Name) && left == null, left ?? "");
    }
}
