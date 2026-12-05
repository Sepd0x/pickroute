using System.IO;
using System.Security.Principal;
using System.Text.RegularExpressions;
using SRT.Core;

// Tudo o que muda a rede do Windows (regras da Firewall, rotas, a métrica da placa do telemóvel) passa por um INetworkBroker; ler
// não pede admin e fica direto. O diário de recuperação diz o que um restauro desfaz, esquece ou deixa. Nada aqui escreve na
// Firewall nem nas rotas deste PC: o broker é um gravador.
static class NetworkBrokerTests
{
    /// <summary>Grava cada pedido em vez de mexer no Windows.</summary>
    sealed class Recorder : INetworkBroker
    {
        public readonly List<string> Calls = new();
        public List<Net.Route> Table;
        public void ApplyRule(Firewall.FwRule rule) => Calls.Add("apply " + rule.Name);
        public void RemoveRule(string name) => Calls.Add("remove " + name);
        public int BlockEverySource(string name) { Calls.Add("block-all " + name); return 1; }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) => Calls.Add("banned-except " + string.Join(",", keep));
        public (int Removed, int Left) RemoveLegacyRules() { Calls.Add("legacy"); return (0, 0); }
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) { Calls.Add($"add {prefix} {via.Index} {metric}"); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> DeleteRoute(Net.Route route) { Calls.Add($"delete {route.Prefix} {route.Index} {route.NextHop}"); Table?.Remove(route); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) { Calls.Add($"metric {index} {on}"); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) { Calls.Add("reset " + string.Join(",", indexes)); return Task.FromResult(new ProcResult(0, "")); }
    }

    static string OwnedFile(int metricIf, params string[] routes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-broker-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        var file = Path.Combine(dir, "owned.json");
        Store.Save(file, new Guard.OwnedState { Routes = routes.ToList(), MetricIf = metricIf, Boot = DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64) });
        return file;
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        await Broker(check);
        Journal(check);
        SourceGuard(check);
    }

    static async Task Broker(Action<string, bool, string> check)
    {
        check("Broker: o de origem é o direto (o mesmo que a app fazia) e nunca fica vazio",
            NetworkBroker.Current is DirectNetworkBroker && Throws(() => NetworkBroker.Current = null), "");

        // O direto passa os mesmos argumentos de sempre ao PowerShell e à remoção de rotas
        var ps = new List<(string Args, int Ms)>();
        var deleted = new List<Net.Route>();
        var direct = new DirectNetworkBroker((a, ms) => { ps.Add((a, ms)); return Task.FromResult(new ProcResult(0, "")); }, r => { deleted.Add(r); return Task.FromResult(new ProcResult(0, "")); });
        await direct.KeepPcOffAdapter(5, true);
        await direct.KeepPcOffAdapter(5, false);
        await direct.ResetPhoneAdapters(new[] { 5, 9 });
        var route = new Net.Route("203.0.113.5/32", 7, "192.0.2.1");
        await direct.DeleteRoute(route);
        check("Broker direto: Save mobile data e o restauro chamam o PowerShell com os argumentos e os 20 s de antes",
            ps.Count == 3 && ps[0] == (Guard.PcOffPhoneArgs(5, true), 20000) && ps[1] == (Guard.PcOffPhoneArgs(5, false), 20000)
            && ps[2] == (Guard.ResetPhonesArgs(new[] { 5, 9 }), 20000), string.Join(" | ", ps));
        check("Broker direto: a remoção de rota usa a que lhe dão (a tabela dos testes)", deleted.SequenceEqual(new[] { route }), "");

        check("Broker: RemoveAll e RemoveProtection tiram os mesmos nomes que a Firewall tirava",
            Names(b => b.RemoveAll(false)).SequenceEqual(Firewall.RulesToRemove(false))
            && Names(b => b.RemoveAll(true)).SequenceEqual(Firewall.RulesToRemove(true))
            && Names(b => b.RemoveProtection()).SequenceEqual(Firewall.ProtectionRuleNames)
            && Firewall.ProtectionRuleNames.Contains(Firewall.RuleName) && !Firewall.ProtectionRuleNames.Contains(Firewall.BannedIpRuleName), "");

        // O Guard escreve só pelo broker: com um gravador, devolver a métrica no fecho é um pedido ao broker, sem PowerShell
        var rec = new Recorder();
        var keep = new Guard(OwnedFile(7), net: rec);
        await keep.KeepOnClose(cs2Running: true);
        check("Guard: o fecho com Keep devolve a métrica pelo broker", rec.Calls.Contains("metric 7 False") && !keep.PcOffPhoneApplied, string.Join(" | ", rec.Calls));

        // O restauro: a rota da app sai pelo broker, as regras todas (Regions também) e a métrica
        var ours = new Net.Route("203.0.113.5/32", 7, "192.0.2.1");
        var rec2 = new Recorder { Table = new List<Net.Route> { ours, new("198.51.100.0/24", 3, "192.0.2.9") } };
        var restore = new Guard(OwnedFile(7, RouteKey.Of(ours).ToString()), routes: new Guard.RouteTable(() => Task.FromResult(rec2.Table.ToList()), _ => throw new InvalidOperationException("only through the broker")), net: rec2);
        await restore.RestoreAll(Array.Empty<string>(), keepRegions: false);
        var phones = Net.Scan().Where(a => a.IsPhone).Select(a => a.Index).ToList();
        check("Guard: o restauro apaga só a rota da app, pelo broker",
            rec2.Calls.Count(c => c.StartsWith("delete ", StringComparison.Ordinal)) == 1 && rec2.Calls.Contains("delete 203.0.113.5/32 7 192.0.2.1") && rec2.Table.Count == 1, string.Join(" | ", rec2.Calls));
        check("Guard: o restauro tira as regras todas e devolve a métrica pelo broker",
            Firewall.RulesToRemove(false).All(n => rec2.Calls.Contains("remove " + n)) && rec2.Calls.Contains("metric 7 False")
            && rec2.Calls.Contains("reset " + string.Join(",", phones)) == (phones.Count > 0), string.Join(" | ", rec2.Calls));

        // O que corre sem Guard (o crash, as regiões) usa o broker da app
        var was = NetworkBroker.Current;
        var rec3 = new Recorder();
        try
        {
            NetworkBroker.Current = rec3;
            check("Crash: as regras de Whole PC saem pelo broker da app", Guard.RemoveOnCrash(TimeSpan.FromSeconds(2))
                && Firewall.WholePcRules.All(n => rec3.Calls.Contains("remove " + n)), string.Join(" | ", rec3.Calls));
            rec3.Calls.Clear();
            var regions = new List<RegionInfo> { new("x-off", "X", null, "Testland", "Europe", new[] { "tsx" }, new[] { "203.0.113.31" }) };
            var exe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            Regions.Apply(regions, new[] { "x-off" }, exe);
            Regions.Apply(regions, Array.Empty<string>(), exe);
            check("Regiões: escrever e tirar a regra passam pelo broker", rec3.Calls.SequenceEqual(new[] { "apply " + RegionGames.Cs2.RuleName, "remove " + RegionGames.Cs2.RuleName }), string.Join(" | ", rec3.Calls));
        }
        finally { NetworkBroker.Current = was; }

        // Ler não pede admin: a janela sem admin continua a ver as regras e as rotas (só escrever é do broker)
        using var me = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator))
            check("Sem admin: lê a Firewall e a tabela de rotas", Firewall.Remaining().Error == null && await Net.ListRoutes() is { Count: > 0 }, "");
    }

    static List<string> Names(Action<INetworkBroker> act)
    {
        var r = new Recorder();
        act(r);
        return r.Calls.Select(c => c["remove ".Length..]).ToList();
    }

    static bool Throws(Action a)
    {
        try { a(); return false; } catch (ArgumentNullException) { return true; }
    }

    static void Journal(Action<string, bool, string> check)
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var j = new RecoveryJournal(() => t);
        const RecoveryJournal.Kind R = RecoveryJournal.Kind.Rule, Rt = RecoveryJournal.Kind.Route, M = RecoveryJournal.Kind.Metric;
        j.Want(R, "kill", "a|b");
        j.Applied(R, "kill", "a|b");
        j.Observed(R, "kill", "a|b");
        j.Want(Rt, "203.0.113.5/32|7|192.0.2.1", "x");
        j.Applied(Rt, "203.0.113.5/32|7|192.0.2.1", "x");
        j.Want(M, "7", "900|Enabled");
        j.Applied(M, "7", "900|Enabled");
        check("Diário: guarda o desejado, o aplicado e o observado de cada coisa", j.Entries.Count == 3 && j.Find(R, "kill") is { Desired: "a|b", Applied: "a|b", Observed: "a|b" }, j.ToJson());

        // Restauro: o que está como foi escrito desfaz-se, o que já saiu esquece-se, o que outro mudou fica
        var now = new Dictionary<(RecoveryJournal.Kind, string), string> { [(R, "kill")] = "a|b", [(M, "7")] = "25|Disabled" };
        string Now(RecoveryJournal.Kind k, string key) => now.TryGetValue((k, key), out var v) ? v : null;
        var plan = RecoveryJournal.Plan(j.Entries, Now);
        check("Diário: desfaz o que está como foi escrito, esquece o que saiu, deixa o que outro mudou",
            plan.Single(s => s.Entry.Kind == R).Step == RecoveryJournal.Step.Undo
            && plan.Single(s => s.Entry.Kind == Rt).Step == RecoveryJournal.Step.Forget
            && plan.Single(s => s.Entry.Kind == M).Step == RecoveryJournal.Step.Leave, string.Join(" | ", plan.Select(s => s.Entry.Key + " " + s.Step)));

        // Idempotente: depois de desfeito (Removed), o mesmo restauro já não tem nada para fazer
        foreach (var s in plan.Where(s => s.Step != RecoveryJournal.Step.Leave)) { j.Want(s.Entry.Kind, s.Entry.Key, null); j.Removed(s.Entry.Kind, s.Entry.Key); }
        now.Remove((R, "kill"));
        var again = RecoveryJournal.Plan(j.Entries, Now);
        check("Diário: o segundo restauro só vê o que ficou (o que outro mudou), nada para desfazer", again.Count == 1 && again[0].Step == RecoveryJournal.Step.Leave
            && j.Find(R, "kill") == null && j.Find(Rt, "203.0.113.5/32|7|192.0.2.1") == null, string.Join(" | ", again.Select(s => s.Entry.Key)));

        // Escrito antes de confirmar: um crash entre o registo e a escrita deixa uma entrada que o restauro resolve
        var c = new RecoveryJournal();
        c.Want(R, "dns", "d");
        c.Applied(R, "dns", "d");
        check("Diário: o registo vem antes da escrita, e um crash a meio resolve-se (escrito: desfaz; não escrito: esquece)",
            RecoveryJournal.Plan(c.Entries, (_, _) => "d").Single().Step == RecoveryJournal.Step.Undo
            && RecoveryJournal.Plan(c.Entries, (_, _) => null).Single().Step == RecoveryJournal.Step.Forget, "");

        // Desvio: o que ainda se quer e não está como se quer (outro programa tirou a regra) volta a escrever-se
        var d = new RecoveryJournal();
        d.Want(R, "kill", "k");
        d.Applied(R, "kill", "k");
        d.Observed(R, "kill", null);
        d.Want(R, "echo", "e");
        d.Applied(R, "echo", "e");
        d.Observed(R, "echo", "e");
        check("Diário: o desvio lista só o que se quer e não está", d.Drift().Select(e => e.Key).SequenceEqual(new[] { "kill" }), "");
        check("Diário: observar o que nunca foi pedido nem escrito não cria entrada", d.Observed(Rt, "nada", "x") == null && d.Entries.Count == 2, "");

        // No disco: lê o que escreveu; o que não parece do diário fica de fora
        var back = RecoveryJournal.FromJson(j.ToJson(), out var dropped);
        check("Diário: lê de volta o que escreveu", dropped == 0 && back.ToJson() == j.ToJson(), back.ToJson());
        var mixed = RecoveryJournal.FromJson("[{\"Kind\":\"Rule\",\"Key\":\"ok\",\"Applied\":\"a\"},{\"Kind\":\"Rule\",\"Key\":\"\",\"Applied\":\"a\"},"
            + "{\"Kind\":\"Rule\",\"Key\":\"vazio\"},{\"Kind\":\"Rule\",\"Key\":\"ok\",\"Applied\":\"b\"},{\"Kind\":\"Rule\",\"Key\":\"longo\",\"Applied\":\"" + new string('x', RecoveryJournal.MaxText + 1) + "\"}]", out var bad);
        check("Diário: sem chave, sem nada aplicado nem desejado, repetida ou longa demais fica de fora", bad == 4 && mixed.Entries.Count == 1 && mixed.Find(R, "ok")?.Applied == "a", bad.ToString());
        RecoveryJournal.FromJson("{nao e json", out var broken);
        var many = "[" + string.Join(",", Enumerable.Range(0, RecoveryJournal.MaxEntries + 1).Select(i => "{\"Kind\":\"Rule\",\"Key\":\"k" + i + "\",\"Applied\":\"a\"}")) + "]";
        var huge = RecoveryJournal.FromJson(many, out var hugeDropped);
        check("Diário: ilegível ou com entradas demais não se usa nada", broken == -1 && huge.Entries.Count == 0 && hugeDropped == RecoveryJournal.MaxEntries + 1, "");
        var full = new RecoveryJournal();
        for (var i = 0; i < RecoveryJournal.MaxEntries; i++) full.Want(R, "k" + i, "x");
        check("Diário: não cresce sem fim", ThrowsInvalid(() => full.Want(R, "mais", "x")) && full.Want(R, "k1", "y") != null, "");
    }

    static bool ThrowsInvalid(Action a)
    {
        try { a(); return false; } catch (InvalidOperationException) { return true; }
    }

    /// <summary>Nada fora do broker escreve na Firewall, nas rotas ou na placa: só o broker direto chama os métodos que pedem admin.</summary>
    static void SourceGuard(Action<string, bool, string> check)
    {
        var src = Path.Combine(SecurityTests.Repo(), "src");
        var writes = new Regex(@"Firewall\.(Apply|Remove|RemoveAll|RemoveProtection|RemoveBannedIpExcept|RemoveLegacy|BlockEverySource)\(|Net\.(AddRoute|DeleteRoute)\(|Proc\.Run\(""powershell""");
        var allowed = new[] { "NetworkBroker.cs", "Firewall.cs", "Routes.cs" };
        var found = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => !allowed.Contains(Path.GetFileName(f)))
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, i, l)))
            .Where(x => !x.l.TrimStart().StartsWith("//", StringComparison.Ordinal) && writes.IsMatch(x.l))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        check("Broker: nada fora dele escreve na Firewall, nas rotas ou na métrica", found.Count == 0, string.Join(", ", found));
    }
}
