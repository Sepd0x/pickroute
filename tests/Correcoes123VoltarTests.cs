#nullable enable
using System.IO;
using Microsoft.Win32;
using SRT.Core;

// 1.2.3, voltar de uma versão mais nova: o serviço de rede órfão, as regras "blocked on mobile data", a marca de ligação limitada
// (DusmSvc UserCost) e os links pickroute:// que ela deixa. Cada um pelo comportamento, com o Windows de mentira (serviços, registo da
// marca, Firewall); os links numa chave de teste do HKCU. A fonte só onde é o arranque, o --restore e o Remove.
static class Correcoes123VoltarTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        if (open < 0) return "";
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-voltar123-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        return dir;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    /// <summary>
    /// Uma Firewall em memória, como a do Windows para a app: a leitura dá só as regras com o prefixo da app (Firewall.Remaining), e
    /// tirar um nome tira também o nome de antes e as cópias "(updating ...)" (Firewall.Remove).
    /// </summary>
    sealed class Firewall0 : INetworkBroker
    {
        public readonly List<string> Calls = new();
        public readonly HashSet<string> Rules = new();
        public Guard.FirewallView View => new(() => null, _ => true, Remaining);
        public FirewallRules Remaining() { lock (Calls) { var r = new FirewallRules(); r.AddRange(Rules.Where(Firewall.IsAppRule)); return r; } }

        public void ApplyRule(Firewall.FwRule rule) { lock (Calls) { Calls.Add("apply " + rule.Name); Rules.Add(rule.Name); } }
        public void RemoveRule(string name)
        {
            lock (Calls)
            {
                Calls.Add("remove " + name);
                foreach (var each in Firewall.LegacyNames(name).Prepend(name).ToList())
                    Rules.RemoveWhere(n => n == each || n.StartsWith(each + " (updating", StringComparison.Ordinal));
                if (name == Firewall.BannedIpRuleName) Rules.RemoveWhere(n => n.StartsWith(name + " (port ", StringComparison.Ordinal));
            }
        }
        public int BlockEverySource(string name) => 0;
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));
        public void Note(string what) { lock (Calls) Calls.Add(what); }
        public List<string> Seen() { lock (Calls) return Calls.ToList(); }
    }

    static Guard.RouteTable NoRoutes => new(() => Task.FromResult(new List<Net.Route>()), _ => Task.FromResult(new ProcResult(0, "")));

    static async Task<(string? Left, List<string> Calls, HashSet<string> Rules)> Restore(bool keepRegions, NewerLeftovers.Undo? later, params string[] rules)
    {
        var dir = TempDir();
        var fw = new Firewall0();
        foreach (var r in rules) fw.Rules.Add(r);
        var g = new Guard(Path.Combine(dir, "owned.json"), routes: NoRoutes, net: fw, firewall: fw.View, scan: () => new List<Adapter>(),
            later: later == null ? null : new NewerLeftovers.Undo(() => { fw.Note("service"); return later.Service(); }, () => { fw.Note("metered"); return later.Metered(); }));
        try { return (await g.RestoreAll(Array.Empty<string>(), keepRegions), fw.Seen(), fw.Rules); }
        finally { Drop(dir); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        Servico(check);
        await ServicoNoRestauro(check);
        await Bloqueios(check);
        Marca(check);
        await MarcaNoRestauro(check);
        Links(check);
    }

    // ------------------------------------------------------------ O serviço PickrouteService

    sealed class Servicos : NewerLeftovers.IServiceControl
    {
        public string? Image;
        public bool Refuse;
        public readonly List<string> Calls = new();
        public string? ImagePath(string name) { Calls.Add("read " + name); return Image; }
        public void StopAndDelete(string name, TimeSpan wait)
        {
            Calls.Add("delete " + name);
            if (Refuse) throw new InvalidOperationException("Access is denied");
            Image = null;
        }
    }

    static void Servico(Action<string, bool, string> check)
    {
        const string ours = "\"C:\\Program Files\\Pickroute\\PickrouteService.exe\"";
        var s = new Servicos { Image = ours };
        var left = NewerLeftovers.RemoveService(s);
        check("Voltar: o serviço PickrouteService que a versão mais nova deixou é parado e apagado",
            left == null && s.Calls.SequenceEqual(new[] { "read PickrouteService", "delete PickrouteService" }), string.Join(", ", s.Calls) + " | " + left);

        var none = new Servicos();
        check("Voltar: sem o serviço, nada se faz e nada fica", NewerLeftovers.RemoveService(none) == null && !none.Calls.Any(c => c.StartsWith("delete")), string.Join(", ", none.Calls));

        var other = new Servicos { Image = "C:\\Tools\\other-service.exe -k net" };
        check("Voltar: um serviço com o mesmo nome mas outro programa não é nosso e fica",
            NewerLeftovers.RemoveService(other) == null && !other.Calls.Any(c => c.StartsWith("delete")), string.Join(", ", other.Calls));

        var refused = new Servicos { Image = ours, Refuse = true };
        check("Voltar: um serviço que o Windows não deixa apagar diz que ficou", NewerLeftovers.RemoveService(refused) == "the service PickrouteService", "");

        // O arranque só tira o órfão: a pasta é a desta cópia, não tem app, ou tem uma app mais velha do que a 1.3
        var svc = @"C:\Program Files\Pickroute\PickrouteService.exe";
        Version? V(string v) => v == "" ? null : Version.Parse(v);
        var sameDir = NewerLeftovers.Orphaned(svc, @"C:\Program Files\Pickroute\Pickroute.exe", _ => new Version(9, 9));
        var noApp = NewerLeftovers.Orphaned(svc, @"C:\Users\Public\Downloads\Pickroute.exe", _ => V(""));
        var older = NewerLeftovers.Orphaned(svc, @"C:\Users\Public\Downloads\Pickroute.exe", _ => V("1.2"));
        var newer = NewerLeftovers.Orphaned(svc, @"C:\Users\Public\Downloads\Pickroute.exe", _ => V("1.3"));
        check("Arranque: o serviço é órfão na pasta desta cópia, sem app ou com uma app 1.2; com uma 1.3 instalada ao lado fica",
            sameDir && noApp && older && !newer, $"{sameDir} {noApp} {older} {newer}");

        var kept = new Servicos { Image = ours };
        NewerLeftovers.RemoveService(kept, exe => NewerLeftovers.Orphaned(exe, @"C:\Users\Public\Downloads\Pickroute.exe", _ => new Version(1, 3)));
        check("Arranque: com a versão mais nova ainda instalada, o serviço dela não é tocado", !kept.Calls.Any(c => c.StartsWith("delete")), string.Join(", ", kept.Calls));

        var app = Src("App.xaml.cs");
        check("Arranque: como admin, a app tira o serviço órfão",
            app.Contains("if (Adb.Elevated && NewerLeftovers.RemoveOrphanedService() is string service)"), "");
        check("O Guard da app (--restore, Remove, Undo system changes) usa o serviço e a marca do Windows",
            Src("Core", "Network", "Guard.cs").Contains("public Guard() : this(Paths.File(AppIds.Files.Owned), later: NewerLeftovers.Undo.Windows, "), "");
    }

    static async Task ServicoNoRestauro(Action<string, bool, string> check)
    {
        var (left, calls, _) = await Restore(false, new NewerLeftovers.Undo(() => null, () => null), Firewall.RuleName);
        var svc = calls.IndexOf("service");
        var rules = calls.IndexOf("remove " + Firewall.RuleName);
        check("--restore e Remove: o serviço sai antes das regras (ele escreve regras suas)", left == null && svc >= 0 && svc < rules, string.Join(", ", calls));

        var (stayed, _, _) = await Restore(false, new NewerLeftovers.Undo(() => "the service PickrouteService", () => null));
        check("--restore e Remove: um serviço que ficou conta como o que ficou (o Remove fica com a app)",
            stayed == "the service PickrouteService" && Uninstall.KeepsApp(stayed), stayed ?? "");

        var (_, off, _) = await Restore(true, new NewerLeftovers.Undo(() => "x", () => "y"));
        check("Turn off protection não toca no serviço nem na marca", !off.Contains("service") && !off.Contains("metered"), string.Join(", ", off));
    }

    // ------------------------------------------------------------ As regras com o prefixo da app

    // As da versão mais nova (bloqueio nos dados móveis com a cópia de uma escrita interrompida, uma qualquer nova, uma com o prefixo
    // antigo), as desta versão (com o nome de antes e a porta de um ban; os cadeados do Dota 2 e do Deadlock são desta versão desde a
    // 1.2.3) e as de outros programas
    static readonly string[] Later =
    {
        "Pickroute - blocked on mobile data (1a2b3c4d)", "Pickroute - blocked on mobile data (0f0f0f0f) (updating 3f2a)",
        "Pickroute - something new", "CS2 IP Changer - something new",
    };
    static readonly string[] Own =
    {
        Firewall.RuleName, Firewall.Cs2RuleName, Firewall.RegionsRuleName, RegionGames.DotaRule, RegionGames.DeadlockRule, Firewall.BannedIpPortName(27015),
        Firewall.EchoRuleName + " (updating 77aa)", "CS2 IP Changer - kill switch",
        "Pickroute - Dota 2 only through the phone", "Pickroute - Deadlock only through the phone",
    };
    static readonly string[] Others = { "Other app - blocked on mobile data (1a2b3c4d)", "Pickroute2 - kill switch", "Steam - Pickroute - x" };

    static async Task Bloqueios(Action<string, bool, string> check)
    {
        check("Regras: as da versão mais nova contam como dela, as desta versão como suas, as de outros programas nem uma nem outra",
            Later.All(Firewall.IsLaterRule) && !Own.Any(Firewall.IsLaterRule) && Own.All(Firewall.IsOwnRule) && !Others.Any(Firewall.IsLaterRule),
            string.Join(", ", Later.Concat(Own).Concat(Others).Where(n => Firewall.IsLaterRule(n) != Later.Contains(n))));

        // O arranque: tira só as desconhecidas com o prefixo
        var start = new Firewall0();
        foreach (var r in Later.Concat(Own).Concat(Others)) start.Rules.Add(r);
        var removed = NewerLeftovers.RemoveLaterRules(start.Remaining(), start);
        check("Arranque: as regras da versão mais nova saem; as desta versão e as de outros programas ficam",
            removed == Later.Length && !start.Rules.Overlaps(Later) && start.Rules.IsSupersetOf(Own) && start.Rules.IsSupersetOf(Others),
            removed + " | " + string.Join(", ", start.Rules));
        var unread = new Firewall0();
        unread.Rules.Add(Later[0]);
        check("Arranque: uma Firewall que não se leu não leva a tirar nada",
            NewerLeftovers.RemoveLaterRules(new FirewallRules { Error = "RPC server unavailable" }, unread) == 0 && unread.Seen().Count == 0, "");
        check("Arranque: como admin, a app tira as regras da versão mais nova",
            Src("App.xaml.cs").Contains("if (Adb.Elevated) NewerLeftovers.RemoveLaterRules(Firewall.Remaining(), NetworkBroker.Current);"), "");

        // --restore, Remove e Undo system changes: todas as do prefixo saem, as de outros programas ficam, e nada diz "rule left"
        var (left, calls, rules) = await Restore(false, null, Later.Concat(Own).Concat(Others).ToArray());
        check("--restore e Remove: todas as regras com o prefixo saem, as de outros programas ficam, e o restauro já não diz \"rule left\"",
            left == null && rules.SetEquals(Others), (left ?? "") + " | " + string.Join(", ", rules));

        // Turn off protection: as desta versão como sempre (a das regiões fica); as da versão mais nova também saem
        var (offLeft, _, offRules) = await Restore(true, null, Later.Append(Firewall.RegionsRuleName).ToArray());
        check("Turn off protection também tira as da versão mais nova (senão diria sempre que uma regra ficou)",
            offLeft == null && offRules.SetEquals(new[] { Firewall.RegionsRuleName }), (offLeft ?? "") + " | " + string.Join(", ", offRules));
    }

    // ------------------------------------------------------------ A marca DusmSvc UserCost

    sealed class Medido : NewerLeftovers.IMeteredSystem
    {
        public readonly Dictionary<string, int?> Cost = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Calls = new();
        public bool Refuse;
        public int? ReadUserCost(string adapter) => Cost.TryGetValue(adapter, out var v) ? v : null;
        public void WriteUserCost(string adapter, int? value)
        {
            if (Refuse) throw new UnauthorizedAccessException("Access is denied");
            Calls.Add($"write {adapter} {(value?.ToString() ?? "none")}");
            Cost[adapter] = value;
        }
        public void RestartDusm() => Calls.Add("restart");
        public ProcResult Netsh(string args) { Calls.Add("netsh " + args); return new ProcResult(0, ""); }
    }

    const string Usb = "{6B29FC40-CA47-1067-B31D-00DD010662DA}", Usb2 = "{0E984725-C51C-4BF4-9960-E1C80E27ABA0}", Mine = "{9A1B2C3D-4E5F-4061-8273-94A5B6C7D8E9}";

    static void Marca(Action<string, bool, string> check)
    {
        var dir = TempDir();
        try
        {
            var file = Path.Combine(dir, NewerLeftovers.MarksFile);
            // Como a versão mais nova o escreve (Store: um Wifi null não vai): o que estava antes guardado em Before
            File.WriteAllText(file, "[\n  { \"Adapter\": \"" + Usb + "\" },\n  { \"Adapter\": \"" + Usb2 + "\", \"Before\": 0 },\n  { \"Adapter\": \"" + Mine
                + "\" },\n  { \"Adapter\": \"" + Usb + "\", \"Wifi\": \"Casa 5G\" },\n  { \"Adapter\": \"HKLM\\\\SOFTWARE\" }\n]");
            var sys = new Medido();
            sys.Cost[Usb] = 2;
            sys.Cost[Usb2] = 2;
            sys.Cost[Mine] = 0;   // mudada à mão depois: é de quem a mudou
            var left = NewerLeftovers.RestoreMarks(sys, file);
            check("Marca: a UserCost=2 que a versão mais nova pôs volta ao que estava (sem valor, ou 0) e o DusmSvc reinicia uma vez",
                left == null && sys.ReadUserCost(Usb) == null && sys.ReadUserCost(Usb2) == 0 && sys.Calls.Count(c => c == "restart") == 1, string.Join(", ", sys.Calls));
            check("Marca: uma placa cujo valor já não é 2 fica como está, e uma entrada que não é placa nem se lê",
                sys.ReadUserCost(Mine) == 0 && !sys.Calls.Any(c => c.Contains(Mine) || c.Contains("HKLM")), string.Join(", ", sys.Calls));
            check("Marca: a do hotspot volta ao custo por defeito do Windows",
                sys.Calls.Contains("netsh wlan set profileparameter name=\"Casa 5G\" cost=Default"), string.Join(", ", sys.Calls));
            check("Marca: com tudo de volta, o ficheiro das marcas sai", !File.Exists(file), "");

            var again = new Medido();
            check("Marca: sem ficheiro, nada se toca no registo", NewerLeftovers.RestoreMarks(again, file) == null && again.Calls.Count == 0, string.Join(", ", again.Calls));

            Store.Save(file, new List<NewerLeftovers.Mark> { new(Usb, null, null) });
            var refused = new Medido { Refuse = true };
            refused.Cost[Usb] = 2;
            var stayed = NewerLeftovers.RestoreMarks(refused, file);
            check("Marca: uma que o Windows não deixa pôr de volta diz que ficou e fica no ficheiro para a próxima",
                stayed == "the metered mark on the phone's connection" && NewerLeftovers.ReadMarks(file).Count == 1, stayed ?? "");
        }
        finally { Drop(dir); }
    }

    static async Task MarcaNoRestauro(Action<string, bool, string> check)
    {
        var (left, calls, _) = await Restore(false, new NewerLeftovers.Undo(() => null, () => "the metered mark on the phone's connection"));
        check("--restore e Remove: a marca é posta de volta, e uma que ficou conta como o que ficou",
            calls.Contains("metered") && left == "the metered mark on the phone's connection", string.Join(", ", calls));
    }

    // ------------------------------------------------------------ pickroute://

    static void Links(Action<string, bool, string> check)
    {
        var key = @"Software\PickrouteTests\voltar-" + Guid.NewGuid().ToString("N")[..8];
        var root = Registry.CurrentUser;
        void Write(string command)
        {
            using var k = root.CreateSubKey(key, true);
            k.SetValue("URL Protocol", "");
            using var c = k.CreateSubKey(@"shell\open\command", true);
            c.SetValue(null, command);
        }
        bool There() { using var k = root.OpenSubKey(key); return k != null; }
        try
        {
            var here = @"C:\Users\Public\Downloads\Pickroute.exe";
            Write("\"C:\\Program Files\\Pickroute\\Pickroute.exe\" --link \"%1\"");
            var r1 = NewerLeftovers.RemoveLinks(here, root, key);
            check("Links: o pickroute:// que abre a app instalada sai (também de uma cópia noutra pasta)", r1 == null && !There(), r1 ?? "");

            Write("\"C:\\Users\\Public\\Downloads\\Pickroute.exe\" --link \"%1\"");
            check("Links: o pickroute:// que abre esta cópia sai", NewerLeftovers.RemoveLinks(here, root, key) == null && !There(), "");

            Write("\"C:\\Tools\\OtherApp\\other.exe\" \"%1\"");
            check("Links: o pickroute:// de outro programa fica", NewerLeftovers.RemoveLinks(here, root, key) == null && There(), "");
            root.DeleteSubKeyTree(key, false);

            check("Links: sem a chave, nada se faz", NewerLeftovers.RemoveLinks(here, root, key) == null && !There(), "");
            check("Links: a chave é HKCU\\Software\\Classes\\pickroute", NewerLeftovers.LinkKey == @"Software\Classes\pickroute", "");
        }
        finally
        {
            try { root.DeleteSubKeyTree(key, false); } catch { }
            try { using var p = root.OpenSubKey(@"Software\PickrouteTests", true); if (p != null && p.SubKeyCount == 0 && p.ValueCount == 0) root.DeleteSubKey(@"Software\PickrouteTests", false); } catch { }
        }

        var restore = Body(Src("App.xaml.cs"), "void RestoreAndExit()");
        var remove = Body(Src("Core", "Uninstall.cs"), "public static async Task<Outcome> Run(");
        check("--restore e Remove tiram os links pickroute://",
            restore.Contains("NewerLeftovers.RemoveLinks(Environment.ProcessPath)") && remove.Contains("NewerLeftovers.RemoveLinks(exe)"), "");
    }
}
