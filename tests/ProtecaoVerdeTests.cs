#nullable enable
using System.Diagnostics;
using System.IO;
using SRT;
using SRT.Core;

// O verde "Protected" só depois de verificar, por um só caminho: a Firewall do Windows (os dois serviços, cada perfil em uso, a
// política de grupo) em Firewall.Judge, e o relatório inteiro lido de volta em ProtectionCheck.Gap. O Windows é simulado (FirewallState);
// a leitura real só lê, sem admin.
static class ProtecaoVerdeTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    // Um Windows em que tudo está bem: os dois serviços a correr, o perfil Privado em uso e ligado, sem política de grupo
    static readonly FirewallState Bom = new() { BfeRunning = true, MpsRunning = true, Profiles = 2, EnabledProfiles = 2, ModifyState = 0 };

    public static void Run(CheckFn check)
    {
        Firewall_(check);
        Verde(check);
        UmSoCaminho(check);
        Tempo(check);
    }

    static void Firewall_(CheckFn check)
    {
        check("Verde verificado: com tudo bem a Firewall não tem nada a dizer", Firewall.Judge(Bom) == null);

        var bfe = Firewall.Judge(Bom with { BfeRunning = false });
        check("Verde verificado: o Base Filtering Engine parado é dito pelo nome", bfe?.Issue == FirewallIssue.ServiceStopped && bfe.Text.Contains("Base Filtering Engine"), bfe?.Text ?? "");
        var mps = Firewall.Judge(Bom with { MpsRunning = false });
        check("Verde verificado: o serviço Windows Defender Firewall parado é dito pelo nome", mps?.Issue == FirewallIssue.ServiceStopped && mps.Text.Contains("Windows Defender Firewall"), mps?.Text ?? "");
        check("Verde verificado: um serviço que o Windows não soube dizer conta como parado (nunca verde sem verificar)",
            Firewall.Judge(Bom with { MpsRunning = null })?.Issue == FirewallIssue.ServiceStopped && Firewall.Judge(Bom with { BfeRunning = null })?.Issue == FirewallIssue.ServiceStopped);
        // A causa primeiro: com o serviço parado o perfil "desligado" é consequência
        check("Verde verificado: o serviço parado vem antes do perfil desligado",
            Firewall.Judge(Bom with { MpsRunning = false, EnabledProfiles = 0 })?.Issue == FirewallIssue.ServiceStopped);

        var read = Firewall.Judge(Bom with { ReadError = "Class not registered" });
        check("Verde verificado: a Firewall que não se lê não fica verde", read?.Issue == FirewallIssue.Unreadable && read.Text.Contains("Class not registered"), read?.Text ?? "");

        var pub = Firewall.Judge(Bom with { Profiles = 4 | 2, EnabledProfiles = 2 });
        check("Verde verificado: o perfil Público em uso e desligado é dito, como antes", pub?.Issue == FirewallIssue.Off && pub.Text == "Windows Firewall is off for the profile: Public", pub?.Text ?? "");
        check("Verde verificado: um perfil desligado que não está em uso não conta", Firewall.Judge(Bom with { Profiles = 2, EnabledProfiles = 2 }) == null
            && Firewall.Judge(Bom with { Profiles = 1 | 2 | 4, EnabledProfiles = 7 }) == null);
        var all = Firewall.Judge(Bom with { Profiles = 1 | 4, EnabledProfiles = 0 });
        check("Verde verificado: cada perfil em uso e desligado aparece", all?.Text == "Windows Firewall is off for the profile: Domain, Public", all?.Text ?? "");

        var gp = Firewall.Judge(Bom with { ModifyState = Firewall.GpOverride });
        check("Verde verificado: a política de grupo que ignora as regras locais não fica verde", gp?.Issue == FirewallIssue.GroupPolicy && gp.Text.Contains("group policy"), gp?.Text ?? "");
        check("Verde verificado: \"regras de entrada sem efeito\" (2) não conta, a app só escreve regras de saída", Firewall.Judge(Bom with { ModifyState = 2 }) == null);
        check("Verde verificado: o perfil desligado vem antes da política de grupo", Firewall.Judge(Bom with { EnabledProfiles = 0, ModifyState = 1 })?.Issue == FirewallIssue.Off);

        // O título e o que fazer, por razão
        var titles = new[] { FirewallIssue.Off, FirewallIssue.ServiceStopped, FirewallIssue.Unreadable, FirewallIssue.GroupPolicy }.Select(Firewall.IssueTitle).ToList();
        check("Verde verificado: cada razão tem o seu título", titles.Distinct().Count() == 4 && titles[0] == "Windows Firewall is off", string.Join(" | ", titles));
        const string without = "nothing is blocked if the phone drops";
        check("Verde verificado: desligada, o que fazer é o de sempre (e diz qual firewall tomou conta)",
            Firewall.IssueHint(FirewallIssue.Off, new[] { "Bitdefender Firewall" }, without) == Firewall.OffHint(new[] { "Bitdefender Firewall" }, without));
        var svc = Firewall.IssueHint(FirewallIssue.ServiceStopped, null!, without);
        check("Verde verificado: serviço parado, diz onde o pôr a correr", svc.Contains("services.msc") && svc.Contains(without), svc);
        var pol = Firewall.IssueHint(FirewallIssue.GroupPolicy, null!, without);
        check("Verde verificado: política de grupo, diz a quem pedir", pol.Contains("work or school") && pol.Contains(without), pol);
        var unr = Firewall.IssueHint(FirewallIssue.Unreadable, null!, without);
        check("Verde verificado: sem leitura, diz o que tentar", unr.Contains("restart the PC") && unr.Contains(without), unr);

        FirewallCheck? text = "Windows Firewall is off (test)";
        check("Verde verificado: um texto sozinho é uma Firewall desligada (as Firewalls de mentira dos testes)", text?.Issue == FirewallIssue.Off && ((FirewallCheck?)(string?)null) == null);
    }

    static readonly Adapter Phone = new() { Index = 9901, Name = "Phone test", Id = "{phone-test}", Up = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1", IsPhone = true };

    // Um relatório em que tudo foi lido de volta: dois servidores, as duas rotas e o bloqueio
    static GuardReport Ok(Action<Dictionary<string, bool>>? routes = null, string mode = "servers", string? fw = null, FirewallIssue issue = FirewallIssue.None,
        bool kill = true, bool? cs2 = true, bool full = false, string? error = null, Adapter? egress = null, bool noEgress = false)
    {
        var r = new Dictionary<string, bool> { ["203.0.113.5"] = true, ["203.0.113.6"] = true };
        routes?.Invoke(r);
        return new GuardReport
        {
            Adapters = new() { Phone }, Egress = noEgress ? null : egress ?? Phone, EffectiveMode = mode, FirewallProblem = fw, FirewallIssue = issue,
            KillSwitchOk = kill, Cs2LockOk = cs2, RouteOk = r, FullModeOk = full, Error = error,
        };
    }

    static void Verde(CheckFn check)
    {
        check("Verde verificado: com tudo lido de volta fica verde", ProtectionCheck.Gap(Ok(), 2, true) == ProtectionGap.None);
        check("Verde verificado: um erro na sync não fica verde", ProtectionCheck.Gap(Ok(error: "x"), 2, true) == ProtectionGap.Error && ProtectionCheck.Gap(null!, 2, true) == ProtectionGap.Error);
        check("Verde verificado: desligada e sem telemóvel não ficam verdes", ProtectionCheck.Gap(Ok(mode: "off"), 2, true) == ProtectionGap.NotOn && ProtectionCheck.Gap(Ok(mode: "home"), 2, true) == ProtectionGap.NotOn);
        check("Verde verificado: a Firewall com um problema não fica verde, mesmo com tudo o resto confirmado",
            ProtectionCheck.Gap(Ok(fw: "A group policy runs Windows Firewall on this PC and ignores the app's rules", issue: FirewallIssue.GroupPolicy), 2, true) == ProtectionGap.Firewall);
        check("Verde verificado: sem ligação do telemóvel não fica verde", ProtectionCheck.Gap(Ok(noEgress: true), 2, true) == ProtectionGap.NoConnection);
        check("Verde verificado: o bloqueio por confirmar não fica verde", ProtectionCheck.Gap(Ok(kill: false), 2, true) == ProtectionGap.Block);
        check("Verde verificado: uma rota por confirmar não fica verde", ProtectionCheck.Gap(Ok(r => r["203.0.113.6"] = false), 2, true) == ProtectionGap.Routes
            && ProtectionCheck.Gap(Ok(r => r.Remove("203.0.113.6")), 2, true) == ProtectionGap.Routes);
        check("Verde verificado: a trava do CS2 por confirmar não fica verde; desligada ou sem cs2.exe não conta",
            ProtectionCheck.Gap(Ok(cs2: false), 2, true) == ProtectionGap.Cs2Lock && ProtectionCheck.Gap(Ok(cs2: false), 2, false) == ProtectionGap.None
            && ProtectionCheck.Gap(Ok(cs2: null), 2, true) == ProtectionGap.None);
        check("Verde verificado: o PC inteiro precisa das duas metades, do DNS e do IPv6 (as rotas dos servidores vão nelas)",
            ProtectionCheck.Gap(Ok(mode: "all", full: false), 2, true) == ProtectionGap.WholePc
            && ProtectionCheck.Gap(Ok(r => r.Clear(), mode: "all", full: true), 2, true) == ProtectionGap.None
            && ProtectionCheck.Gap(Ok(mode: "all", full: true, kill: false), 2, true) == ProtectionGap.Block
            && ProtectionCheck.Gap(Ok(r => r.Clear(), mode: "all", full: true), 0, true) == ProtectionGap.None);
        check("Verde verificado: sem servidores e só o jogo, não há nada a dizer \"Protected\"", ProtectionCheck.Gap(Ok(r => r.Clear()), 0, true) == ProtectionGap.NothingToProtect);

        // Holds é a mesma conta que o alarme de queda já fazia
        var same = true;
        foreach (var egress in new[] { false, true })
            foreach (var fwOk in new[] { false, true })
                foreach (var kill in new[] { false, true })
                {
                    var rep = Ok(noEgress: !egress, fw: fwOk ? null : "off", kill: kill);
                    same &= ProtectionCheck.Holds(rep) == (rep.Egress != null && rep.FirewallProblem == null && rep.KillSwitchOk);
                }
        check("Verde verificado: a proteção \"segura\" (o alarme de queda) é a mesma conta de antes", same && !ProtectionCheck.Holds(null!));

        // O que a janela mostra em vez do verde
        var fwRep = Ok(fw: "The Windows Defender Firewall service isn't running, so Windows Firewall blocks nothing", issue: FirewallIssue.ServiceStopped);
        var (t, s) = ProtectionCheck.Text(ProtectionGap.Firewall, fwRep);
        check("Verde verificado: em vez do verde, o título e a linha dizem qual falhou", t == "Windows Firewall isn't running" && s.StartsWith(fwRep.FirewallProblem!, StringComparison.Ordinal), t + " · " + s);
        check("Verde verificado: cada falha tem a sua linha", new[] { ProtectionGap.Block, ProtectionGap.Routes, ProtectionGap.Cs2Lock, ProtectionGap.WholePc, ProtectionGap.Error }
            .Select(g => ProtectionCheck.Text(g, Ok()).Sub).Distinct().Count() == 5);
        check("Verde verificado: vermelho onde o IP de casa pode aparecer, âmbar no resto",
            MainWindow.GapKind(ProtectionGap.Firewall) == "bad" && MainWindow.GapKind(ProtectionGap.Block) == "bad" && MainWindow.GapKind(ProtectionGap.Error) == "bad"
            && MainWindow.GapKind(ProtectionGap.Routes) == "warn" && MainWindow.GapKind(ProtectionGap.Cs2Lock) == "warn" && MainWindow.GapKind(ProtectionGap.WholePc) == "warn");

        // O alarme quando a Firewall deixa de aplicar as regras com o telemóvel lá: diz a razão, não "a ligação caiu"
        var gpDrop = Ok(fw: "A group policy runs Windows Firewall on this PC and ignores the app's rules", issue: FirewallIssue.GroupPolicy, kill: false);
        var toastDrop = MainWindow.DropToast(MainWindow.DropReason(gpDrop), false, false);
        check("Verde verificado: o alarme diz que foi a Firewall, não o telemóvel", toastDrop.StartsWith("A group policy runs Windows Firewall on this PC and ignores the app's rules. ", StringComparison.Ordinal)
            && !toastDrop.Contains("dropped") && MainWindow.DropReason(new GuardReport { EgressProblem = "x" }) == "x", toastDrop);

        // A Regions e a bandeja: "region blocking on" só com a Firewall a aplicar a regra, e o aviso diz a razão
        check("Verde verificado: a Regions só diz \"region blocking on\" com a Firewall a aplicar a regra",
            MainWindow.RegionBlockingOn(3, true, null, null) && !MainWindow.RegionBlockingOn(3, true, null, "Windows Firewall is off for the profile: Public")
            && !MainWindow.RegionBlockingOn(0, true, null, null) && !MainWindow.RegionBlockingOn(3, false, null, null) && !MainWindow.RegionBlockingOn(3, true, "x", null));
        var (toast, warn) = MainWindow.TrayRegionToast(30, 27, false, false, "A group policy runs Windows Firewall on this PC and ignores the app's rules", false, FirewallIssue.GroupPolicy);
        check("Verde verificado: a bandeja avisa da política de grupo sem mandar ligar a Firewall",
            warn && toast == "A group policy runs Windows Firewall on this PC and ignores the app's rules. The rule is in place, but Windows doesn't enforce it.", toast);
        check("Verde verificado: com a Firewall desligada a bandeja diz o mesmo de antes",
            MainWindow.RegionsNotEnforced("Windows Firewall is off", FirewallIssue.Off) == "Windows Firewall is off. The rule is in place, but Windows doesn't enforce it until the Firewall is back on.");
    }

    // Todos os caminhos passam pela mesma verificação: Guard.Sync lê a Firewall numa só linha, e o verde só sobe pela porta do SetHero
    static void UmSoCaminho(CheckFn check)
    {
        var guard = Src("Core", "Network", "Guard.cs");
        check("Um só caminho: a Firewall é lida numa só linha do Guard, em cada sync", Count(guard, "_fw.Check()") == 1 && !guard.Contains("Firewall.CheckEnabled()")
            && guard.Contains("public static readonly FirewallView Windows = new(Firewall.Check, Firewall.Verify, Firewall.Remaining);"), "");
        var all = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)).Select(File.ReadAllText).ToList();
        check("Um só caminho: ninguém lê a Firewall por fora do Guard", all.Sum(t => Count(t, "Firewall.Check()") + Count(t, "Firewall.CheckEnabled()")) == 0);
        check("Um só caminho: só um sítio pede o verde", all.Sum(t => Count(t, "SetHero(\"good\"")) == 1);

        var prot = Src("Views", "MainWindow.Protection.cs");
        var set = prot.IndexOf("void SetHero(string kind, string title, string sub)", StringComparison.Ordinal);
        var gate = prot.IndexOf("if (kind == \"good\") (kind, title, sub) = GreenOrWhy(kind, title, sub);", set, StringComparison.Ordinal);
        var wanted = prot.IndexOf("_heroWanted = (kind, title, sub);", set, StringComparison.Ordinal);
        check("Um só caminho: o SetHero passa o verde pela verificação antes de tudo o resto (barra do topo, bandeja, rota)", set > 0 && gate > set && wanted > gate, "");
        check("Um só caminho: a porta usa o último relatório, os servidores e a trava do CS2",
            prot.Contains("var gap = ProtectionCheck.Gap(_last, _servers.Select(s => s.Ip).Distinct().Count(), _s.LockCs2);"), "");
        check("Um só caminho: o alarme de queda usa a mesma conta", prot.Contains("var protectedNow = ProtectionCheck.Holds(rep);"), "");
        check("Um só caminho: os avisos da Firewall dizem a razão e o que fazer",
            Count(prot, "Firewall.IssueTitle(rep.FirewallIssue)") == 2 && prot.Contains("FirewallHint(issue, Loc.T(\"nothing is blocked if the phone drops\"))"), "");

        // Ligar, arranque, regresso do sono e mudança de rede: todos sincronizam pelo Guard antes de mostrar o estado
        var start = Src("MainWindow.xaml.cs");
        check("Um só caminho: Turn on sincroniza antes de dizer que ligou", prot.IndexOf("await SyncNow(force: true);", prot.IndexOf("async Task<bool> TurnProtectionOn", StringComparison.Ordinal), StringComparison.Ordinal)
            < prot.IndexOf("Log.Ok(\"Protection turned on.\");\n        _ = RefreshPublicIps();", StringComparison.Ordinal), "");
        var resume = start.IndexOf("void OnPowerModeChanged", StringComparison.Ordinal);
        check("Um só caminho: o regresso do sono mede a ligação outra vez e sincroniza",
            resume > 0 && start.IndexOf("_verifiedKey = null;", resume, StringComparison.Ordinal) < start.IndexOf("_ = SyncNow(force: true);", resume, StringComparison.Ordinal), "");
        check("Um só caminho: a mudança de rede e o arranque sincronizam",
            start.Contains("NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(async () =>\n                {\n                    await SyncNow();") && start.Contains("await SyncNow(force: true);"), "");
        var regions = Src("Views", "MainWindow.Regions.cs");
        check("Um só caminho: a Regions lê a Firewall do mesmo relatório",
            regions.Contains("var fwOff = off > 0 ? _last?.FirewallProblem?.TrimEnd('.') : null;") && regions.Contains("RegionsNotEnforced(fwOff, _last?.FirewallIssue ?? FirewallIssue.Off)")
            && regions.Contains("RegionBlockingOn(off, state.RuleOn, state.Error, fwOff)"), "");
    }

    static int Count(string s, string what)
    {
        var n = 0;
        for (var i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    // O verde não pode ficar mais lento do que um segundo: a leitura real (serviços, perfis, política de grupo) só lê, sem admin
    static void Tempo(CheckFn check)
    {
        Firewall.Check();   // a 1.ª vez carrega o COM
        var times = new List<double>();
        FirewallCheck? last = null;
        for (var i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            last = Firewall.Check();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        var svc = Stopwatch.StartNew();
        var bfe = Firewall.ServiceRunning("BFE");
        var mps = Firewall.ServiceRunning("MpsSvc");
        var svcMs = svc.Elapsed.TotalMilliseconds;
        times.Sort();
        check("Verde verificado: a verificação da Firewall fica muito abaixo de um segundo", times[2] < 1000,
            $"mediana {times[2]:0.0} ms, máx {times[4]:0.0} ms; serviços {svcMs:0.0} ms (BFE {bfe}, MpsSvc {mps}); {last?.Text ?? "a Firewall aplica as regras"}");
        check("Verde verificado: os serviços leem-se sem admin", bfe != null && mps != null, $"BFE {bfe}, MpsSvc {mps}");
    }
}
