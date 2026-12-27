using System.IO;
using SRT;
using SRT.Core;

// O que se promete ao público é o que o código faz. A trava é só do cs2.exe, o Change IP tem um número de tentativas, um servidor que baniu o
// IP continua bloqueado sem proteção, e a lista do que o projeto pode desligar sai da lista fechada do RemoteConfig.
static class PromessasTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>Como as frases públicas dizem cada parte que o projeto pode desligar. As automações do servidor são automações.</summary>
    static string Dito(ProjectSwitch s) => s switch
    {
        ProjectSwitch.CrashReports => "crash reports",
        ProjectSwitch.Crosshairs => "applying crosshairs",
        ProjectSwitch.GameState => "CS2 match info",
        ProjectSwitch.ServerAutomations => "Automations",
        _ => RemoteConfig.NameOf(s),
    };

    /// <summary>As partes que faltam numa frase que começa em <paramref name="inicio"/> e acaba em <paramref name="fim"/>.</summary>
    static string Faltam(string texto, string inicio, string fim)
    {
        var i = texto.IndexOf(inicio, StringComparison.Ordinal);
        var f = i < 0 ? -1 : texto.IndexOf(fim, i, StringComparison.Ordinal);
        if (f < 0) return "a frase não está lá";
        var frase = texto[i..f];
        return string.Join(", ", Enum.GetValues<ProjectSwitch>().Select(Dito).Distinct().Where(p => !frase.Contains(p)));
    }

    public static void Run(Action<string, bool, string> check)
    {
        App(check);
        Docs(check);
        Site(check);
        Vac(check);
    }

    /// <summary>Frases públicas antigas que diziam mais do que a app faz, e porquê.</summary>
    static readonly (string Frase, string Porque)[] Velhas =
    {
        ("nothing leaves from home", "sem telemóvel o resto do PC volta a casa"),
        ("Nothing is blocked", "quem baniu o IP e as regiões continuam bloqueados"),
        ("Nothing falls back", "a Steam volta a casa"),
        ("until the carrier", "o Change IP tem um número de tentativas"),
        ("Discord and downloads stay", "os downloads da Steam podem ir pelo telemóvel"),
        ("where each match", "às vezes o log do CS2 não chega para saber"),
        ("really went", "às vezes o log do CS2 não chega para saber"),
        ("never touches cs2.exe", "a app fecha o CS2 para trocar de conta"),
        ("touches the game process", "a app fecha o CS2 para trocar de conta"),
        ("Phone models players say work", "a lista pode estar vazia"),
    };

    static string Achadas(params string[][] ficheiros) => string.Join(" | ",
        from f in ficheiros let t = Read(f) from v in Velhas where t.Contains(v.Frase) select string.Join("/", f) + ": \"" + v.Frase + "\" (" + v.Porque + ")");

    static void Docs(Action<string, bool, string> check)
    {
        var velhas = Achadas(["README.md"], ["llms.txt"], ["site", "llms.txt"], ["docs", "FEATURES.md"], ["docs", "FAQ.md"], ["docs", "SETUP.md"], ["docs", "PRIVACY-AND-SECURITY.md"]);
        check("Promessas: o README, os docs e o llms.txt não voltam a dizer mais do que a app faz", velhas == "", velhas);
        check("Promessas: o llms.txt da raiz e o do site são o mesmo", Read("llms.txt") == Read("site", "llms.txt"), "");

        // "the app only talks to the services below": as duas que faltavam, com o que a PRIVACY diz delas
        var readme = Read("README.md");
        var i = readme.IndexOf("the app only talks to the services below", StringComparison.Ordinal);
        var tabela = i < 0 ? "" : readme[i..readme.IndexOf("</details>", i, StringComparison.Ordinal)];
        check("Promessas: a lista de serviços do README tem o perfil de um jogador marcado e a resposta do programador",
            tabela.Contains("The profile of a player you flag or follow on Servers") && tabela.Contains("The developer's reply to a report you sent"), "");
        // Como o README chama aos endereços que não escreve por extenso
        static string NoReadme(string h) => h.EndsWith(".workers.dev") ? "Cloudflare Worker" : h.StartsWith("avatars.") ? "Steam's avatar servers" : h;
        var fora = Contacts.Hosts.Where(h => !tabela.Contains(NoReadme(h))).ToList();
        check("Promessas: a lista de serviços do README tem todos os endereços que a app contacta", fora.Count == 0, string.Join(", ", fora));
        var (normal, maximo) = (new Settings().MaxAttempts, new Settings { MaxAttempts = 999 }.ChangeIpInRange().MaxAttempts);
        check("Promessas: o número de tentativas do Change IP nos docs é o da app",
            Read("docs", "FEATURES.md").Contains($"({normal} tries by default, up to {maximo})") && Read("docs", "FAQ.md").Contains($"({normal} by default, up to {maximo})"), "");
        check("Promessas: os docs não dizem que o Change IP continua até a gama mudar",
            !Read("docs", "FEATURES.md").Contains("until the range changes") && !Read("docs", "FAQ.md").Contains("until the range changes"), "");
    }

    static void Site(Action<string, bool, string> check)
    {
        var velhas = Achadas(["site", "index.html"], ["tools", "site-pages.mjs"], ["tools", "site-phones.mjs"]);
        check("Promessas: o site não volta a dizer mais do que a app faz", velhas == "", velhas);
        var faltam = Faltam(Read("site", "is-it-safe", "index.html"), "It can only <b>turn off</b> a few parts", "for example");
        check("Promessas: a página Is it safe? diz todas as partes que o projeto pode desligar (a lista do RemoteConfig)", faltam == "", faltam);
    }

    static void App(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        var faltam = Faltam(xaml, "If a part breaks for everyone", "and show a notice");
        check("Promessas: o About diz todas as partes que o projeto pode desligar (a lista do RemoteConfig)", faltam == "", faltam);

        check("Promessas: a ajuda do CS2 only through the phone e a faixa do servidor bloqueado falam só do CS2 (a trava é do cs2.exe)",
            Read("src", "MainWindow.xaml.cs").Contains("Servers you haven't added never see your home IP in CS2.")
            && Read("src", "Views", "MainWindow.Blocked.cs").Contains("so they never see your home IP in CS2.") && xaml.Contains("so they never see your home IP in CS2."), "");
        // Em Whole PC as rotas levam o PC inteiro pelo telemóvel, páginas do CS2 incluídas: a "internet normal" só vale em Game only
        const string ajudaCs2 = "CS2 game traffic only goes through your phone. Servers you haven't added never see your home IP in CS2. In Game only, web pages inside CS2 still use your normal internet.";
        var semModo = new[] { "pt-BR", "es", "ru", "tr", "de", "pl" }.Where(l => Loc.Load(l) is var t
            && !(t.GetValueOrDefault(ajudaCs2)?.Contains(t.GetValueOrDefault("Game only") ?? "?") == true)).ToList();
        check("Promessas: a ajuda do CS2 only through the phone diz que a internet normal é só em Game only, com o nome do modo em cada língua",
            Read("src", "MainWindow.xaml.cs").Contains(ajudaCs2) && semModo.Count == 0, string.Join(", ", semModo));
        check("Promessas: o Turn on protection e a rota dizem o que os servidores veem, sem \"never\"",
            MainWindow.TurnOnTip.Contains("Servers see the phone's IP, not your home IP.") && !MainWindow.TurnOnTip.Contains("never")
            && MainWindow.RouteServers("good", true).Never == Loc.T("not your home IP"), MainWindow.TurnOnTip);
        check("Promessas: o Change IP não diz que só para com um IP novo (há um número de tentativas)",
            new Settings().MaxAttempts == 3 && !MainWindow.ChangingSub(true).Contains("until") && !xaml.Contains("until the carrier gives a new IP") && !xaml.Contains("until a new IP comes"),
            MainWindow.ChangingSub(true));
        check("Promessas: com a proteção desligada não se diz que nada está bloqueado (quem baniu o IP continua)", !xaml.Contains("nothing is blocked, so servers"), "");
        Bloqueados(check);

        // A operadora pode devolver o mesmo IP: o Change IP tenta, não garante
        var ban = MainWindow.IpBanText("a server", "203.0.113.9", "someone", new DateTime(2026, 12, 1), onHome: false, noPhone: false);
        var tentam = new[] { ban, Texts.RegionsPitch, Texts.DoorPhoneText, Texts.Tour.Select(t => t.Text).FirstOrDefault(t => t.StartsWith("Once the phone is set up")) ?? "" };
        check("Promessas: a app diz que o Change IP tenta conseguir outro IP, não que o dá", tentam.All(t => t.Contains("tries to get you another")),
            string.Join(" | ", tentam.Where(t => !t.Contains("tries to get you another"))));
        check("Promessas: o README e os docs dizem o mesmo", !new[] { Read("README.md"), Read("docs", "FAQ.md"), Read("docs", "FEATURES.md") }
            .Any(t => t.Contains("Change IP gets you") || t.Contains(") gets a new IP, logs into")), "");
    }

    /// <summary>Um broker de mentira: aceita <paramref name="aceita"/> regras e recusa as seguintes, como a Firewall do Windows quando falha.</summary>
    sealed class Broker(int aceita) : INetworkBroker
    {
        public readonly List<string> Postas = new();
        public void ApplyRule(Firewall.FwRule rule)
        {
            if (Postas.Count >= aceita) throw new InvalidOperationException("access denied");
            Postas.Add(rule.Name);
        }
        public void RemoveRule(string name) => Postas.Clear();
        public int BlockEverySource(string name) => 0;
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));
    }

    /// <summary>O que a Connection diz com a proteção desligada, a partir das regras que o Windows aceitou mesmo.</summary>
    static void Bloqueados(Action<string, bool, string> check)
    {
        const string casa = "CS2 and every server see your home IP, and ";
        var regras = Firewall.BannedIpRules(new[] { "203.0.113.37:27015", "203.0.113.40:27015", "203.0.113.37:27016" });

        var (todos, semErro) = new Broker(9).SetBannedIpRules(regras);
        check("Promessas: a Connection diz que os servidores que baniram o IP continuam bloqueados sem proteção",
            todos == 3 && semErro == null && MainWindow.OffSeen(false, 0, todos) == casa + "only the servers that banned your IP are blocked."
            && MainWindow.OffSeen(true, 0, todos).EndsWith(": only the servers that banned your IP are blocked."), $"{todos} {semErro} {MainWindow.OffSeen(false, 0, todos)}");
        check("Promessas: com regiões desligadas e servidores que baniram, a Connection diz os dois",
            MainWindow.OffSeen(false, 2, todos) == casa + "only the regions you turned off and the servers that banned your IP are blocked."
            && MainWindow.OffSeen(false, 2, 0) == casa + "only the regions you turned off are blocked.", MainWindow.OffSeen(false, 2, todos));

        // Só conta o que o Windows aceitou: nenhuma regra, a primeira das duas, e as que saíram com o IP
        var (nenhum, erro) = new Broker(0).SetBannedIpRules(regras);
        var (parte, erro2) = new Broker(1).SetBannedIpRules(regras);
        check("Promessas: um servidor que baniu só conta como bloqueado quando o Windows aceitou a regra",
            nenhum == 0 && erro == "access denied" && MainWindow.OffSeen(false, 0, nenhum) == casa + "nothing is blocked." && parte == 2 && erro2 == "access denied",
            $"{nenhum} {erro}, {parte} {erro2}");
        var limpo = new Broker(9);
        limpo.SetBannedIpRules(regras);
        var (depois, erro3) = limpo.SetBannedIpRules([]);
        check("Promessas: sem ban neste IP as regras saem e já não conta nenhum", depois == 0 && erro3 == null && limpo.Postas.Count == 0, $"{depois} {erro3}");
    }

    static void Vac(Action<string, bool, string> check)
    {
        check("Promessas: a frase do VAC não promete o que o VAC deteta e diz os ficheiros de config",
            !Texts.SafeVacText.Contains("nothing for VAC") && Texts.SafeVacText.Contains("isn't a cheat") && Texts.SafeVacText.Contains("its configs"), Texts.SafeVacText);
        var linguas = new[] { "pt-BR", "es", "ru", "tr", "de", "pl" }.Select(l => (L: l, T: Loc.Load(l).GetValueOrDefault(Texts.SafeVacText))).ToList();
        check("Promessas: a frase do VAC cabe na caixa em todas as línguas (menos de 220 caracteres)",
            Texts.SafeVacText.Length < 220 && linguas.All(x => x.T is { Length: > 0 and < 220 }), string.Join(", ", linguas.Select(x => x.L + " " + (x.T?.Length ?? 0))));
    }
}
