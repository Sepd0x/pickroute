#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 28 nov., pacote F do plano de 28 nov. ("Só o que usas", pedido do Rafael), F1: o motor sem mexer no que se vê. Um interruptor
// por parte (telemóvel, Accounts, Configs, Profiles; Regions sempre). Com o telemóvel desligado não arrancam o adb, a procura de
// iPhone, a medição de qualidade nem as perguntas do IP de casa (api.ipify.org, ipv4.icanhazip.com, checkip.amazonaws.com, ipwho.is).
// O que decide testa-se sem janela (JobsAt, AfterDoor, PartOfPage); a última porta (PhoneWork) com contadores injetados, sem enviar
// nada; o caminho da janela visto no código.
static class SoOQueUsasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        Definicoes(check);
        Porta(check);
        Tique(check);
        await Porteiro(check);
        Janela(check);
    }

    // Quem já tem a app fica com tudo ligado: as definições de antes não têm os campos novos
    static void Definicoes(Action<string, bool, string> check)
    {
        var fresh = new Settings();
        check("F1: uma instalação nova começa com tudo ligado", fresh.Parts == Parts.All, fresh.Parts.ToString());
        var old = "{\"Mode\":\"servers\",\"PhoneSeen\":true,\"TourSeen\":true,\"StartDoor\":\"regions\",\"IpHistory\":[]}";
        check("F1: umas definições antigas (sem os campos novos) abrem com tudo ligado", Store.TryParse(old, out Settings? o) && o!.Parts == Parts.All, "");
        // Ida e volta pelo ficheiro, como a app guarda
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-partes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "settings.json");
        var s = new Settings();
        s.SetPart(AppPart.Phone, false);
        s.SetPart(AppPart.Configs, false);
        Store.Save(file, s);
        var back = Store.Load(file, () => new Settings());
        var raw = File.ReadAllText(file);
        check("F1: o telemóvel desligado fica guardado (o false escreve-se, não volta a ligar ao abrir)",
            !back.PartPhone && back.PartAccounts && !back.PartConfigs && back.PartProfiles && raw.Contains("\"PartPhone\": false"), raw.Length.ToString());
        check("F1: os quatro interruptores e mais nenhum", typeof(Settings).GetProperties().Count(p => p.Name.StartsWith("Part", StringComparison.Ordinal) && p.PropertyType == typeof(bool)) == 4, "");
        check("F1: Parts.With e Has batem certo", Parts.All.With(AppPart.Phone, false) is { Phone: false, Accounts: true, Configs: true, Profiles: true }
            && !Parts.All.With(AppPart.Profiles, false).Has(AppPart.Profiles) && Parts.All.With(AppPart.Phone, false).With(AppPart.Phone, true) == Parts.All, "");
    }

    // A porta "Pick my regions" deixa o telemóvel desligado; as outras não mexem
    static void Porta(Action<string, bool, string> check)
    {
        var after = MainWindow.AfterDoor(Parts.All, Texts.Door.Regions, protOn: false);
        check("F1: Pick my regions desliga só o telemóvel", after == new Parts(false, true, true, true), after.ToString());
        check("F1: Play through my phone, Show me around e Later deixam tudo ligado",
            new[] { Texts.Door.Phone, Texts.Door.Tour, Texts.Door.Later }.All(d => MainWindow.AfterDoor(Parts.All, d, false) == Parts.All), "");
        check("F1: com a proteção ligada, Pick my regions não desliga o telemóvel (é o que ela usa)",
            MainWindow.AfterDoor(Parts.All, Texts.Door.Regions, protOn: true) == Parts.All && MainWindow.PartOffHeld(AppPart.Phone, true)
            && !MainWindow.PartOffHeld(AppPart.Phone, false) && !MainWindow.PartOffHeld(AppPart.Accounts, true), "");
        check("F1: as portas só abrem numa instalação nova (quem já viu a visita ou tem telemóvel nunca passa por aqui)",
            MainWindow.DoorsDue(false, false, false, false) && !MainWindow.DoorsDue(true, false, false, false) && !MainWindow.DoorsDue(false, true, false, false), "");
        var start = Src("Views", "MainWindow.Start.cs");
        check("F1: a porta desliga o telemóvel quando fecha, guardado pelo SetPart",
            Body(start, "void CloseDoors(Texts.Door door)").Contains("if (!AfterDoor(_s.Parts, door, _protOn).Phone) SetPart(AppPart.Phone, false, \"Pick my regions\");"), "");
    }

    // O tique de 5 s: com tudo ligado as condições de antes, com o telemóvel desligado nenhuma das três
    static void Tique(Action<string, bool, string> check)
    {
        int cases = 0, same = 0, offQuiet = 0, offCases = 0, matchSame = 0, matchCases = 0, matchOff = 0;
        var phoneOff = Parts.All.With(AppPart.Phone, false);
        foreach (var changing in new[] { false, true })
        foreach (var running in new[] { 0, 1, 2 })
        foreach (var since in new[] { 0.0, 14.9, 15.1, 60, 89.9, 90.1, 500, 1e9 })
        foreach (var cs2 in new[] { false, true })
        for (var second = 0; second < 60; second++)
        {
            cases++;
            // As condições do OnTick antes do pacote F, copiadas como estavam
            var oldPhone = !changing && second % 10 < 5;
            var oldIps = !changing && running == 0 && since > (cs2 ? 15 : 90);
            var now = MainWindow.JobsAt(Parts.All, changing, running, since, cs2, second);
            if (now == new MainWindow.TickJobs(true, true, oldPhone, oldIps)) same++;
            offCases++;
            var off = MainWindow.JobsAt(phoneOff, changing, running, since, cs2, second);
            if (!off.Phone && !off.PublicIps && !off.Quality && off.SteamAccounts) offQuiet++;
            foreach (var demo in new[] { false, true })
            foreach (var adb in new[] { false, true })
            {
                matchCases++;
                if (MainWindow.PhoneInMatch(Parts.All, demo, changing, adb, second, cs2) == (!demo && !changing && adb && second % 2 == 0 && cs2)) matchSame++;
                if (!MainWindow.PhoneInMatch(phoneOff, demo, changing, adb, second, cs2)) matchOff++;
            }
        }
        check("F1: com tudo ligado o tique faz exatamente o que fazia (telemóvel, IPs, qualidade, contas)", same == cases, $"{same}/{cases}");
        check("F1: com tudo ligado a leitura de 2 s num jogo é a de antes", matchSame == matchCases, $"{matchSame}/{matchCases}");
        check("F1: com o telemóvel desligado o tique não lê o telemóvel, não pergunta os IPs nem mede a qualidade (as contas continuam)", offQuiet == offCases, $"{offQuiet}/{offCases}");
        check("F1: com o telemóvel desligado não há leitura de 2 s num jogo", matchOff == matchCases, $"{matchOff}/{matchCases}");
        check("F1: ligar o telemóvel volta a pôr o tique como antes, sem reiniciar",
            MainWindow.JobsAt(phoneOff.With(AppPart.Phone, true), false, 0, 91, false, 0) == new MainWindow.TickJobs(true, true, true, true), "");

        var noSteam = new Parts(true, false, false, false);
        check("F1: com Accounts, Configs e Profiles desligadas o vigia das contas Steam não corre",
            !MainWindow.JobsAt(noSteam, false, 0, 0, false, 0).SteamAccounts && !noSteam.SteamAccounts, "");
        check("F1: com uma das três ligada o vigia corre (Configs também mostra as contas)",
            new Parts(true, false, true, false).SteamAccounts && new Parts(true, true, false, false).SteamAccounts && new Parts(true, false, false, true).SteamAccounts, "");
    }

    // A última porta antes do telemóvel, dos sites do IP e do ipwho.is, com contadores injetados: nada é enviado nem arrancado
    static async Task Porteiro(Action<string, bool, string> check)
    {
        var asked = new List<string>();
        var phone = new Adapter { Index = 1, LocalIp = "192.0.2.10", Up = true };
        async Task<int> AllCalls()
        {
            var n = 0;
            if (await Net.HomePublicIp(1) == null) n++;
            if (await Net.EgressPublicIp(phone) == null) n++;
            if (await Net.Lookup("198.51.100.77", 1) == null) n++;
            if (Adb.Find() == null) n++;
            if (await Adb.Status(Path.Combine(Path.GetTempPath(), "nao-existe", "adb.exe")) == null) n++;
            if (PhoneUsb.Scan() == PhoneUsbState.None) n++;
            return n;
        }
        try
        {
            PhoneWork.Probe = what => { lock (asked) asked.Add(what); return false; };   // conta e para: nada sai deste PC
            PhoneWork.Set(false);
            var held = PhoneWork.Held;
            var nothing = await AllCalls();
            check("F1: telemóvel desligado: zero chamadas ao HomePublicIp, ao IP do telemóvel, ao ipwho.is, ao adb e à procura por USB",
                asked.Count == 0 && nothing == 6 && PhoneWork.Held - held == 6, $"{asked.Count} pedidos, {nothing} vazios, {PhoneWork.Held - held} retidos");
            check("F1: o porteiro desligado diz porquê no IP do telemóvel", Net.LastEgressError == "phone features are off", Net.LastEgressError ?? "");

            PhoneWork.Set(true);
            await AllCalls();
            var want = new[] { "adb", "home-ip", "ipwho.is", "phone-ip", "usb" };
            check("F1: ligado outra vez, cada chamada volta a chegar ao seu pedido sem reiniciar (o contador para-as antes da rede)",
                asked.Count == 6 && want.All(asked.Contains) && asked.Count(a => a == "adb") == 2, string.Join(",", asked));
        }
        finally { PhoneWork.Probe = null; PhoneWork.Set(true); }
        check("F1: no fim o porteiro fica ligado e sem contador (a app e as outras provas como antes)", PhoneWork.On && PhoneWork.Probe == null, "");

        var adb = Src("Core", "Phone", "Adb.cs");
        check("F1: a limpeza ao sair corre sempre (parar o adb, voltar a ligar os dados do telemóvel)",
            Body(adb, "public static void KillOwnServer()").Contains("always: true") && Body(adb, "public static void SendPendingOn()").Contains("always: true")
            && Body(adb, "public static void StopServer()").Contains("always: true") && Body(adb, "static async Task<ProcResult> Run(").Contains("if (!always && !PhoneWork.May(\"adb\"))"), "");
    }

    // A janela: o que arranca o telemóvel passa pelo interruptor, e abrir a parte liga-a sem reiniciar
    static void Janela(Action<string, bool, string> check)
    {
        var main = Src("MainWindow.xaml.cs");
        var tick = Body(main, "async Task OnTick()");
        check("F1: o tique passa pelo JobsAt (as condições antigas saíram do OnTick)",
            tick.Contains("var jobs = JobsAt(_s.Parts, _changingIp, _ipRunning, (DateTime.Now - _lastIpCheck).TotalSeconds, Steam.Cs2Running, DateTime.Now.Second);")
            && tick.Contains("if (jobs.Quality) _ = WatchQuality();") && tick.Contains("if (jobs.Phone) _ = RefreshPhone();") && tick.Contains("if (jobs.PublicIps) _ = RefreshPublicIps();")
            && tick.Contains("if (_s.Parts.SteamAccounts) WatchSteamAccounts();") && !tick.Contains("DateTime.Now.Second % 10 < 5"), "");
        check("F1: a leitura de 2 s num jogo passa pelo PhoneInMatch",
            main.Contains("if (PhoneInMatch(_s.Parts, _demo, _changingIp, _adb != null, DateTime.Now.Second, Steam.Cs2Running)) _ = RefreshPhone();"), "");
        check("F1: o porteiro segue a definição guardada logo a seguir a ler as definições",
            main.Contains("_s = _demo ? new Settings() : Store.Load(Paths.File(AppIds.Files.Settings), () => new Settings());\n        ApplyPartsAtStart();"), "");
        check("F1: as três entradas do telemóvel param com ele desligado (mudança de rede, volta do repouso e Change IP também passam por aqui)",
            Body(Src("Views", "MainWindow.Phone.cs"), "async Task RefreshPhone()").Contains("if (_demo || _phoneBusy || !_s.PartPhone) return;")
            && Body(Src("Views", "MainWindow.Protection.cs"), "async Task RefreshPublicIps()").Contains("if (!_s.PartPhone) return;")
            && Body(Src("Views", "MainWindow.Quality.cs"), "async Task WatchQuality()").Contains("!_s.PartPhone"), "");

        check("F1: Connection e Servers são o telemóvel; Regions, Log e Settings não têm interruptor",
            MainWindow.PartOfPage("Connection") == AppPart.Phone && MainWindow.PartOfPage("Servers") == AppPart.Phone && MainWindow.PartOfPage("Accounts") == AppPart.Accounts
            && MainWindow.PartOfPage("Configs") == AppPart.Configs && MainWindow.PartOfPage("Profiles") == AppPart.Profiles
            && new[] { "Regions", "Log", "Settings" }.All(p => MainWindow.PartOfPage(p) == null), "");
        var parts = Src("Views", "MainWindow.Parts.cs");
        check("F1: ligar uma parte arranca o seu trabalho logo, sem esperar pelo tique nem reiniciar",
            Body(parts, "void StartPart(AppPart part)").Contains("_ = RefreshPhone();") && Body(parts, "void StartPart(AppPart part)").Contains("_ = RefreshPublicIps();")
            && Body(parts, "void StartPart(AppPart part)").Contains("WatchSteamAccounts();") && Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("if (on) StartPart(part);")
            && Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("PhoneWork.Set(on || _demo)"), "");
        check("F1: abrir Connection, Servers ou a página de uma parte liga-a",
            Body(Src("Views", "MainWindow.Window.cs"), "void Nav_Checked(").Contains("if (nav.IsChecked == true && PartOfPage(title) is AppPart part) PartWanted(part, title + \" opened\");"), "");
        check("F1: Phone setup, ligar a proteção (também da bandeja), Change IP e a proteção ao arrancar ligam o telemóvel",
            Body(Src("Views", "MainWindow.Phone.cs"), "async Task RunPhoneSetup()").Contains("PartWanted(AppPart.Phone, \"Phone setup opened\");")
            && Body(Src("Views", "MainWindow.Protection.cs"), "async Task<bool> TurnProtectionOn(bool ask)").Contains("PartWanted(AppPart.Phone, \"protection turned on\");")
            && Body(Src("Views", "MainWindow.Phone.cs"), "async Task<bool> ChangeIp(bool confirm)").Contains("PartWanted(AppPart.Phone, \"Change IP\");")
            && Body(main, "async Task Startup()").Contains("if (_protOn) PartWanted(AppPart.Phone, \"protection is on\");"), "");
        check("F1: com tudo ligado, ligar uma parte não faz nada (SetPart sai logo)",
            Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("if (_s == null || _s.Parts.Has(part) == on) return;"), "");
        check("F1: a linha do Log diz o que fica parado e como voltar",
            MainWindow.PartLogText(AppPart.Phone, false, "Pick my regions") == "Phone features (Connection, Servers) are off: no adb, no iPhone search, no quality pings and no home IP questions until you open Connection or Phone setup (Pick my regions)."
            && MainWindow.PartLogText(AppPart.Phone, true, "Connection opened") == "Phone features (Connection, Servers) are on (Connection opened)."
            && MainWindow.PartLogText(AppPart.Accounts, false, null) == "Accounts is off.", MainWindow.PartLogText(AppPart.Accounts, false, null));
        check("F1: nenhum XAML mudou nesta parte (o desenho é o F2, depois do sim)", !Src("MainWindow.xaml").Contains("PartPhone"), "");
    }
}
