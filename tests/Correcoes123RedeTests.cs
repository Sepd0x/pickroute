#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// 1.2.3, rede: o que fica na rede quando a app sai de cena (fim de sessão do Windows, crash, restauro sem owned.json), o arranque com
// uma sync que lança, a Firewall desligada num só perfil e as respostas do netsh noutras línguas. Um teste por correção, pelo
// comportamento (Guard com um broker que grava, placas e Firewall de mentira); a fonte só onde é a janela ou o Windows a sério.
static class Correcoes123RedeTests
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

    internal static string OwnedFile(int metricIf = -1)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-rede123-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        var file = Path.Combine(dir, "owned.json");
        if (metricIf >= 0) Store.Save(file, new Guard.OwnedState { MetricIf = metricIf, Boot = DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64) });
        return file;
    }

    internal static void Drop(string file) { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }

    /// <summary>Um broker que grava cada pedido e guarda as regras numa Firewall em memória (o Guard lê-as daqui).</summary>
    internal sealed class Gravador : INetworkBroker
    {
        public readonly List<string> Calls = new();
        public readonly HashSet<string> Rules = new();
        public FirewallCheck? Issue;
        public Guard.FirewallView View => new(() => Issue, _ => true, () => { lock (Calls) { var r = new FirewallRules(); r.AddRange(Rules); return r; } });

        public void ApplyRule(Firewall.FwRule rule) { lock (Calls) { Calls.Add("apply " + rule.Name); Rules.Add(rule.Name); } }
        public void RemoveRule(string name) { lock (Calls) { Calls.Add("remove " + name); Rules.Remove(name); } }
        public int BlockEverySource(string name) { lock (Calls) Calls.Add("block-all " + name); return 1; }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) { lock (Calls) Calls.Add("route " + prefix); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Func<ProcResult> Metric = () => new ProcResult(0, "");   // o que o Windows responde ao pedido da métrica
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) { lock (Calls) Calls.Add($"metric {index} {on}"); return Task.FromResult(Metric()); }
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) { lock (Calls) Calls.Add("reset " + string.Join(",", indexes)); return Task.FromResult(new ProcResult(0, "")); }
        public List<string> Seen() { lock (Calls) return Calls.ToList(); }
    }

    internal static Guard.RouteTable NoRoutes => new(() => Task.FromResult(new List<Net.Route>()), _ => Task.FromResult(new ProcResult(0, "")));

    public static async Task Run(Action<string, bool, string> check)
    {
        FimDeSessao(check);
        await RestauroNoHotspot(check);
        Crash(check);
        await Arranque(check);
        await FirewallNumPerfil(check);
        await NetshNoutraLingua(check);
    }

    // ------------------------------------------------------------ Windows a desligar com Keep

    // Com Keep e o CS2 fechado, o kill switch e o cadeado do CS2 passam a bloquear de qualquer ligação antes de a app sair (como no fecho
    // com Keep e no crash): com a app fechada nada vigia o IP local do telemóvel, e um Android no Wi-Fi de casa pode ficar com o mesmo.
    static void FimDeSessao(Action<string, bool, string> check)
    {
        var file = OwnedFile();
        try
        {
            var rec = new Gravador();
            var ok = new Guard(file, net: rec, routes: NoRoutes).SessionEnding(cleanAll: false, cs2Running: false, TimeSpan.FromSeconds(2));
            var calls = rec.Seen();
            var closed = calls.Where(c => c.StartsWith("block-all ", StringComparison.Ordinal)).Select(c => c[10..]).ToHashSet();
            var firstRemove = calls.FindIndex(c => c.StartsWith("remove ", StringComparison.Ordinal));
            check("Fim de sessão com Keep e o CS2 fechado: o kill switch e o cadeado do CS2 passam a bloquear de qualquer ligação, antes de tirar as do PC inteiro",
                ok && closed.SetEquals(new[] { Firewall.RuleName, Firewall.Cs2RuleName }.Concat(Firewall.GameLockNames)) && firstRemove > calls.FindLastIndex(c => c.StartsWith("block-all ", StringComparison.Ordinal))
                && Firewall.WholePcRules.All(n => calls.Contains("remove " + n)), string.Join(" | ", calls));

            var rec2 = new Gravador();
            new Guard(file, net: rec2, routes: NoRoutes).SessionEnding(cleanAll: false, cs2Running: true, TimeSpan.FromSeconds(2));
            // O Windows fecha o CS2 também: com o CS2 aberto fecham-se como com ele fechado (o fecho com Keep sem o Windows a desligar não muda)
            check("Fim de sessão com Keep e o CS2 aberto: o Windows fecha o CS2 também, o kill switch e o cadeado passam a bloquear de qualquer ligação",
                rec2.Seen().Count(c => c.StartsWith("block-all ", StringComparison.Ordinal)) == 2 + Firewall.GameLockNames.Length && Firewall.WholePcRules.All(n => rec2.Seen().Contains("remove " + n)), string.Join(" | ", rec2.Seen()));

            var rec3 = new Gravador();
            new Guard(file, net: rec3, routes: NoRoutes).SessionEnding(cleanAll: true, cs2Running: false, TimeSpan.FromSeconds(2));
            check("Fim de sessão com Turn off when closing: sai a proteção toda, sem fechar nada antes",
                Firewall.RulesToRemove(keepRegions: true).All(n => rec3.Seen().Contains("remove " + n)) && !rec3.Seen().Any(c => c.StartsWith("block-all ", StringComparison.Ordinal)), string.Join(" | ", rec3.Seen()));
        }
        finally { Drop(file); }

        // Lido na fonte: o fim de sessão do Windows só acontece com a janela aberta
        var end = Body(Src("Views", "MainWindow.Window.cs"), "void OnSessionEnding()");
        check("Fim de sessão: a janela passa pelo Guard.SessionEnding, com o CS2 lido uma vez", end.Contains("_guard.SessionEnding(all, cs2, TimeSpan.FromSeconds(2))")
            && end.Contains("var all = CleanAtSessionEnd(_s.CleanupOnExit, _protOn, cs2);"), "");
    }

    // ------------------------------------------------------------ Save mobile data num hotspot: restauro sem owned.json

    // O Save mobile data também se aplica a um hotspot (PcOffPhoneNext aceita IsWifi). Sem owned.json, o restauro é o que lhe devolve
    // a rota por defeito: tem de pedir também a placa Wi-Fi, não só as IsPhone (e o tools\restore.cmd também).
    static async Task RestauroNoHotspot(Action<string, bool, string> check)
    {
        var hotspot = new Adapter { Index = 9931, Name = "Wi-Fi test", Id = "{wifi-hotspot-test}", Up = true, IsWifi = true, LocalIp = "192.0.2.30", Gateway = "192.0.2.1", Ssid = "Hotspot test" };
        var usb = new Adapter { Index = 9933, Name = "Phone test", Id = "{phone-rede123-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.40", Gateway = "192.0.2.33" };
        var home = new Adapter { Index = 9932, Name = "Home test", Id = "{home-rede123-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
        var applies = Guard.PcOffPhoneNext(true, "servers", "servers", hotspot, true, -1, true, 999) == Guard.PcOffPhoneStep.Apply;

        var file = OwnedFile();
        var rec = new Gravador();
        var g = new Guard(file, routes: NoRoutes, net: rec, firewall: rec.View, scan: () => new List<Adapter> { hotspot, usb, home });
        try { await g.RestoreAll(Array.Empty<string>(), keepRegions: false); }
        finally { Drop(file); }
        var reset = rec.Seen().FirstOrDefault(c => c.StartsWith("reset ", StringComparison.Ordinal)) ?? "";
        var asked = reset.Length > 6 ? reset[6..].Split(',').Select(int.Parse).ToHashSet() : new HashSet<int>();
        check("Restauro sem owned.json: a placa Wi-Fi do hotspot também recebe de volta a rota por defeito, com a do telemóvel USB e sem a de casa",
            applies && asked.SetEquals(new[] { hotspot.Index, usb.Index }), $"aplica-se no hotspot {applies}, {reset}");

        var cmd = File.ReadAllLines(Path.Combine(SecurityTests.Repo(), "tools", "restore.cmd")).FirstOrDefault(l => l.Contains("IgnoreDefaultRoutes")) ?? "";
        check("restore.cmd: devolve a rota por defeito também às placas Wi-Fi (NdisPhysicalMedium 9), sem perder os telemóveis",
            cmd.Contains("-or $_.NdisPhysicalMedium -eq 9 }") && cmd.Contains("-match 'Remote NDIS|"), "");
    }

    // ------------------------------------------------------------ Crash com Save mobile data ligado

    // Um crash devolve à placa do telemóvel a rota por defeito e a métrica automática, como o fecho com Keep: sem isso, sem a rede de
    // casa o PC fica sem internet pelo telemóvel até reiniciar.
    static void Crash(Action<string, bool, string> check)
    {
        var was = NetworkBroker.Current;
        var rec = new Gravador();
        try
        {
            NetworkBroker.Current = rec;
            var ok = Guard.RemoveOnCrash(TimeSpan.FromSeconds(2), metricIf: 9931);
            var calls = rec.Seen();
            check("Crash com Save mobile data ligado: a placa recebe de volta a rota por defeito e a métrica, e as regras saem como antes",
                ok && calls.Contains("metric 9931 False") && Firewall.WholePcRules.All(n => calls.Contains("remove " + n))
                && calls.Contains("block-all " + Firewall.RuleName), string.Join(" | ", calls));
            rec.Calls.Clear();
            Guard.RemoveOnCrash(TimeSpan.FromSeconds(2));
            check("Crash sem Save mobile data: nenhum pedido à placa", !rec.Seen().Any(c => c.StartsWith("metric ", StringComparison.Ordinal)), string.Join(" | ", rec.Seen()));
        }
        finally { NetworkBroker.Current = was; }

        // O Guard sabe em que placa está o Save mobile data (o owned.json desta sessão do Windows) e esquece-a quando a devolve
        var file = OwnedFile(9931);
        try
        {
            var rec2 = new Gravador();
            var g = new Guard(file, routes: NoRoutes, net: rec2, firewall: rec2.View, scan: () => new List<Adapter>());
            var before = g.MetricIf;
            g.KeepOnClose(cs2Running: true).GetAwaiter().GetResult();
            check("Crash: o Guard diz a placa do Save mobile data enquanto está aplicado, e -1 depois de a devolver", before == 9931 && g.MetricIf == -1, $"{before} {g.MetricIf}");
        }
        finally { Drop(file); }

        // Lido na fonte: o crash só se vê com o processo a cair; a placa vem do Guard da app
        var app = Src("App.xaml.cs");
        var handler = app[app.IndexOf("AppDomain.CurrentDomain.UnhandledException +=", StringComparison.Ordinal)..];
        check("Crash: o tratamento do erro fatal passa a placa do Guard da app", handler[..handler.IndexOf("};", StringComparison.Ordinal)]
            .Contains("Guard.RemoveOnCrash(TimeSpan.FromSeconds(2), metricIf: Guard.Live?.MetricIf ?? -1);"), "");
        check("Crash: o Guard da app é o que a janela faz (sem ficheiro próprio)", Src("Core", "Network", "Guard.cs").Contains("public Guard() : this(Paths.File(AppIds.Files.Owned), later: NewerLeftovers.Undo.Windows, findGame: RegionGames.FindInstalledExe) { Live = this; }")
            && Src("MainWindow.xaml.cs").Contains("readonly Guard _guard = new();"), "");
    }

    // ------------------------------------------------------------ O arranque com uma sync que lança

    // Uma sync que lança no arranque (o SyncNow volta a lançar o erro) não pode deixar a app sem o tick de 5 s, sem ouvir as mudanças
    // de rede e sem o PowerModeChanged: o erro diz-se como os outros e o arranque continua.
    static async Task Arranque(Action<string, bool, string> check)
    {
        Exception? said = null;
        var after = false;
        var ok = await App.StartPart(async () => { await Task.Yield(); throw new IOException("settings.json is in use"); }, ex => said = ex);
        after = true;
        check("Arranque: uma parte que lança diz o erro e o arranque continua", !ok && said is IOException && after, said?.Message ?? "");
        var fine = await App.StartPart(() => Task.CompletedTask, _ => said = null);
        check("Arranque: uma parte que corre bem não diz nada", fine && said != null, "");

        // Lido na fonte: o Startup só corre com a janela. A sync fica dentro da parte; o tick, a rede e o sono vêm depois dela
        var start = Body(Src("MainWindow.xaml.cs"), "async Task Startup()");
        int part = start.IndexOf("await App.StartPart(async () =>", StringComparison.Ordinal), sync = start.IndexOf("await SyncNow(force: true)", StringComparison.Ordinal),
            close = start.IndexOf("\n            });", part < 0 ? 0 : part, StringComparison.Ordinal), tick = start.IndexOf("_tick.Start()", StringComparison.Ordinal),
            net = start.IndexOf("NetworkAddressChanged", StringComparison.Ordinal), power = start.IndexOf("PowerModeChanged", StringComparison.Ordinal);
        check("Arranque: a primeira sync corre dentro do StartPart, e o tick, as mudanças de rede e o PowerModeChanged começam depois dele",
            part > 0 && part < sync && sync < close && close < tick && close < net && close < power, $"{part} {sync} {close} {tick} {net} {power}");
    }

    // ------------------------------------------------------------ Firewall desligada num só perfil

    // Com a Firewall desligada só no perfil Public, as regras que sobraram continuam a bloquear nos outros: desligar a proteção tem de as
    // tirar. Com o serviço parado (ou a Firewall por ler) não se consegue, e ficam para quando ela voltar, como antes.
    static async Task FirewallNumPerfil(Action<string, bool, string> check)
    {
        var phone = new Adapter { Index = 9941, Name = "Phone test", Id = "{phone-fw123-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1" };
        var home = new Adapter { Index = 9942, Name = "Home test", Id = "{home-fw123-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
        var s = new Settings { Mode = "servers", LockCs2 = false, KeepPcOffPhone = false, SteamOnEgress = false, LegacyCleaned = true, RulesRenamed = true };
        var off = new SyncRequest(new[] { "203.0.113.5" }) { On = false, Force = true };

        async Task<List<string>> With(FirewallCheck issue)
        {
            var file = OwnedFile();
            var rec = new Gravador { Issue = issue };
            rec.Rules.Add(Firewall.RuleName);
            rec.Rules.Add(Firewall.Cs2RuleName);
            var g = new Guard(file, routes: NoRoutes, net: rec, firewall: rec.View, scan: () => new List<Adapter> { phone, home });
            try { await g.Sync(s, off); }
            finally { Drop(file); }
            return rec.Seen();
        }

        var oneProfile = await With(new FirewallCheck(FirewallIssue.Off, "Windows Firewall is off for the profile: Public"));
        check("Firewall desligada num só perfil: desligar a proteção tira o kill switch e o cadeado do CS2 que sobraram",
            oneProfile.Contains("remove " + Firewall.RuleName) && oneProfile.Contains("remove " + Firewall.Cs2RuleName), string.Join(" | ", oneProfile));
        var stopped = await With(new FirewallCheck(FirewallIssue.ServiceStopped, "The Windows Defender Firewall service isn't running, so Windows Firewall blocks nothing"));
        check("Firewall com o serviço parado: não tenta tirar nada (ficam para quando ela voltar)", !stopped.Any(c => c.StartsWith("remove ", StringComparison.Ordinal)), string.Join(" | ", stopped));
        check("Firewall: tirar regras dá com ela ligada, desligada num perfil ou com política de grupo; não parada nem por ler",
            Guard.RulesRemovable(FirewallIssue.None) && Guard.RulesRemovable(FirewallIssue.Off) && Guard.RulesRemovable(FirewallIssue.GroupPolicy)
            && !Guard.RulesRemovable(FirewallIssue.ServiceStopped) && !Guard.RulesRemovable(FirewallIssue.Unreadable), "");
    }

    // ------------------------------------------------------------ netsh noutra língua e página de código

    // "A rota já não existe" e "já existe" no texto do próprio Windows (o que o netsh escreve), em qualquer língua, e lido na página de
    // código OEM em que o netsh escreve: em UTF-8 o "não" chegava estragado e nem o português era reconhecido.
    static async Task NetshNoutraLingua(Action<string, bool, string> check)
    {
        check("Rota já não existe: reconhecida no texto do Windows noutra língua (espanhol, francês, alemão)",
            Guard.RouteAlreadyGone("Elemento no encontrado.\r\n", "Elemento no encontrado") && Guard.RouteAlreadyGone("Élément introuvable.", "Élément introuvable")
            && Guard.RouteAlreadyGone("Element nicht gefunden.", "Element nicht gefunden") && !Guard.RouteAlreadyGone("Acceso denegado.", "Elemento no encontrado"), "");
        check("Rota já existe: reconhecida no texto do Windows noutra língua",
            Guard.RouteAlreadyThere("El objeto ya existe.", "El objeto ya existe") && !Guard.RouteAlreadyThere("Elemento no encontrado.", "El objeto ya existe"), "");
        var notFound = Guard.WindowsText(1168);
        check("Rota já não existe: o texto deste Windows para ERROR_NOT_FOUND é reconhecido sem o passar",
            notFound != null && Guard.RouteAlreadyGone(notFound + ".") && !Guard.RouteAlreadyGone("Access is denied."), notFound ?? "");
        var exists = Guard.WindowsText(5010);
        check("Rota já existe: o texto deste Windows para ERROR_OBJECT_ALREADY_EXISTS é reconhecido sem o passar",
            exists != null && Guard.RouteAlreadyThere(exists + "."), exists ?? "");

        // Um programa da consola do Windows escreve na página OEM: lida com Proc.Oem, a acentuação chega inteira
        var r = await Proc.Run("cmd", "/d /c echo café É", 10000, output: Proc.Oem);
        check("Proc.Run: a saída de um programa da consola lida na página de código OEM chega com os acentos", Proc.Oem != null && r.Ok && r.Output == "café É", r.Output);
        var routes = Src("Core", "Network", "Routes.cs");
        check("netsh: as respostas a pôr e tirar rotas são lidas na página OEM",
            Regex.Matches(routes, @"Proc\.Run\(""netsh"", \$""interface ipv4 (add|delete) route [^\n]*, output: Proc\.Oem\)").Count == 2, "");
    }
}
