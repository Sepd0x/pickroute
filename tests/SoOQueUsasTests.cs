#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// As partes que se desligam (Settings > Pages): o motor e o que se vê. Um interruptor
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
        Desenho(check);
    }

    // Quem já tem a app fica com tudo ligado: as definições de antes não têm os campos novos
    static void Definicoes(Action<string, bool, string> check)
    {
        var fresh = new Settings();
        check("Partes desligadas: uma instalação nova começa com tudo ligado", fresh.Parts == Parts.All, fresh.Parts.ToString());
        var old = "{\"Mode\":\"servers\",\"PhoneSeen\":true,\"TourSeen\":true,\"StartDoor\":\"regions\",\"IpHistory\":[]}";
        check("Partes desligadas: umas definições antigas (sem os campos novos) abrem com tudo ligado", Store.TryParse(old, out Settings? o) && o!.Parts == Parts.All, "");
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
        check("Partes desligadas: o telemóvel desligado fica guardado (o false escreve-se, não volta a ligar ao abrir)",
            !back.PartPhone && back.PartAccounts && !back.PartConfigs && back.PartProfiles && raw.Contains("\"PartPhone\": false"), raw.Length.ToString());
        // 1.2: Steam cleanup e Achievements são partes suas (bool?: num settings antigo seguem Accounts e Idle); PartsChosen é da instalação
        // 1.2: Crosshairs e Discord também (bool?: num settings antigo ficam ligados)
        check("Partes desligadas: os nove interruptores (Idle o quinto, Steam cleanup e Achievements a seguir, Crosshairs e Discord no fim) e mais nenhum",
            typeof(Settings).GetProperties().Count(p => p.Name.StartsWith("Part", StringComparison.Ordinal) && p.Name != "PartsChosen" && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(bool?))) == 9, "");
        check("Partes desligadas: Parts.With e Has batem certo", Parts.All.With(AppPart.Phone, false) is { Phone: false, Accounts: true, Configs: true, Profiles: true }
            && !Parts.All.With(AppPart.Profiles, false).Has(AppPart.Profiles) && Parts.All.With(AppPart.Phone, false).With(AppPart.Phone, true) == Parts.All, "");
    }

    // A porta "Pick my regions" deixa o telemóvel desligado; as outras não mexem
    static void Porta(Action<string, bool, string> check)
    {
        var after = MainWindow.AfterDoor(Parts.All, Texts.Door.Regions, protOn: false);
        check("Partes desligadas: Pick my regions desliga só o telemóvel", after == new Parts(false, true, true, true), after.ToString());
        check("Partes desligadas: Play through my phone, Show me around e Later deixam tudo ligado",
            new[] { Texts.Door.Phone, Texts.Door.Tour, Texts.Door.Later }.All(d => MainWindow.AfterDoor(Parts.All, d, false) == Parts.All), "");
        check("Partes desligadas: com a proteção ligada, Pick my regions não desliga o telemóvel (é o que ela usa)",
            MainWindow.AfterDoor(Parts.All, Texts.Door.Regions, protOn: true) == Parts.All && MainWindow.PartOffHeld(AppPart.Phone, true)
            && !MainWindow.PartOffHeld(AppPart.Phone, false) && !MainWindow.PartOffHeld(AppPart.Accounts, true), "");
        check("Partes desligadas: as portas só abrem numa instalação nova (quem já viu a visita ou tem telemóvel nunca passa por aqui)",
            MainWindow.DoorsDue(false, false, false, false) && !MainWindow.DoorsDue(true, false, false, false) && !MainWindow.DoorsDue(false, true, false, false), "");
        var start = Src("Views", "MainWindow.Start.cs");
        // O fecho passa pelo DoorParts (a porta e os vistos de Choose what shows), cada parte guardada pelo SetPart
        check("Partes desligadas: a porta desliga o telemóvel quando fecha, guardado pelo SetPart",
            Body(start, "void CloseDoors(Texts.Door door)").Contains("var parts = DoorParts(DoorTicks(), _doorPhoneTouched, door, _protOn);")
            && Body(start, "void CloseDoors(Texts.Door door)").Contains("if (parts.Has(part) != _s.Parts.Has(part)) SetPart(part, parts.Has(part), door == Texts.Door.Regions ? \"Pick my regions\" : \"Choose what shows\");"), "");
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
            // As condições do OnTick antes dos interruptores, copiadas como estavam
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
                // Só com um telemóvel visto pronto; com ele, a regra de antes (AdbPartidaTests)
                if (MainWindow.PhoneInMatch(Parts.All, demo, changing, adb, second, cs2, true) == (!demo && !changing && adb && second % 2 == 0 && cs2)) matchSame++;
                if (!MainWindow.PhoneInMatch(phoneOff, demo, changing, adb, second, cs2, true)) matchOff++;
            }
        }
        check("Partes desligadas: com tudo ligado o tique faz exatamente o que fazia (telemóvel, IPs, qualidade, contas)", same == cases, $"{same}/{cases}");
        check("Partes desligadas: com tudo ligado a leitura de 2 s num jogo é a de antes", matchSame == matchCases, $"{matchSame}/{matchCases}");
        check("Partes desligadas: com o telemóvel desligado o tique não lê o telemóvel, não pergunta os IPs nem mede a qualidade (as contas continuam)", offQuiet == offCases, $"{offQuiet}/{offCases}");
        check("Partes desligadas: com o telemóvel desligado não há leitura de 2 s num jogo", matchOff == matchCases, $"{matchOff}/{matchCases}");
        check("Partes desligadas: ligar o telemóvel volta a pôr o tique como antes, sem reiniciar",
            MainWindow.JobsAt(phoneOff.With(AppPart.Phone, true), false, 0, 91, false, 0) == new MainWindow.TickJobs(true, true, true, true), "");

        var noSteam = new Parts(true, false, false, false);
        check("Partes desligadas: com Accounts, Configs e Profiles desligadas o vigia das contas Steam não corre",
            !MainWindow.JobsAt(noSteam, false, 0, 0, false, 0).SteamAccounts && !noSteam.SteamAccounts, "");
        check("Partes desligadas: com uma das três ligada o vigia corre (Configs também mostra as contas)",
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
            check("Partes desligadas: telemóvel desligado: zero chamadas ao HomePublicIp, ao IP do telemóvel, ao ipwho.is, ao adb e à procura por USB",
                asked.Count == 0 && nothing == 6 && PhoneWork.Held - held == 6, $"{asked.Count} pedidos, {nothing} vazios, {PhoneWork.Held - held} retidos");
            check("Partes desligadas: o porteiro desligado diz porquê no IP do telemóvel", Net.LastEgressError == "phone features are off", Net.LastEgressError ?? "");

            PhoneWork.Set(true);
            await AllCalls();
            var want = new[] { "adb", "home-ip", "ipwho.is", "phone-ip", "usb" };
            check("Partes desligadas: ligado outra vez, cada chamada volta a chegar ao seu pedido sem reiniciar (o contador para-as antes da rede)",
                asked.Count == 6 && want.All(asked.Contains) && asked.Count(a => a == "adb") == 2, string.Join(",", asked));
        }
        finally { PhoneWork.Probe = null; PhoneWork.Set(true); }
        check("Partes desligadas: no fim o porteiro fica ligado e sem contador (a app e as outras provas como antes)", PhoneWork.On && PhoneWork.Probe == null, "");

        var adb = Src("Core", "Phone", "Adb.cs");
        check("Partes desligadas: a limpeza ao sair corre sempre (parar o adb, voltar a ligar os dados do telemóvel)",
            Body(adb, "public static void KillOwnServer()").Contains("always: true") && Body(adb, "public static void SendPendingOn()").Contains("always: true")
            && Body(adb, "public static void StopServer()").Contains("always: true") && Body(adb, "static async Task<ProcResult> Run(").Contains("if (!always && !PhoneWork.May(\"adb\"))"), "");
    }

    // A janela: o que arranca o telemóvel passa pelo interruptor, e abrir a parte liga-a sem reiniciar
    static void Janela(Action<string, bool, string> check)
    {
        var main = Src("MainWindow.xaml.cs");
        var tick = Body(main, "async Task OnTick()");
        check("Partes desligadas: o tique passa pelo JobsAt (as condições antigas saíram do OnTick)",
            tick.Contains("var jobs = JobsAt(_s.Parts, _changingIp, _ipRunning, (DateTime.Now - _lastIpCheck).TotalSeconds, Steam.Cs2Running, DateTime.Now.Second,")   // 1.1.2 (A2): + unwatched
            && tick.Contains("if (jobs.Quality) _ = WatchQuality();") && tick.Contains("if (jobs.Phone) _ = RefreshPhone();") && tick.Contains("if (jobs.PublicIps) _ = RefreshPublicIps();")
            && tick.Contains("if (_s.Parts.SteamAccounts) WatchSteamAccounts();") && !tick.Contains("DateTime.Now.Second % 10 < 5"), "");
        check("Partes desligadas: a leitura de 2 s num jogo passa pelo PhoneInMatch",
            main.Contains("if (PhoneInMatch(_s.Parts, _demo, _changingIp, _adb != null, DateTime.Now.Second, () => Steam.Cs2Running, _phone?.Ready == true)) _ = RefreshPhone(wifiOnly: true);"), "");
        check("Partes desligadas: o porteiro segue a definição guardada logo a seguir a ler as definições",
            // 1.1.2 (M4): as listas a null passam pelo FillLists; o Change IP fica nos limites de Page settings (ChangeIpInRange), o Pinned só com páginas que podem existir (PinnedKnown)
            main.Contains("_s = _demo ? new Settings() : Store.FillLists(Store.Load(Paths.File(AppIds.Files.Settings), Settings.NewInstall)).ChangeIpInRange().PinnedKnown();   // M4: no null lists; no file yet = a new install\n        ApplyPartsAtStart();"), "");
        check("Partes desligadas: as três entradas do telemóvel param com ele desligado (mudança de rede, volta do repouso e Change IP também passam por aqui)",
            Body(Src("Views", "MainWindow.Phone.cs"), "async Task RefreshPhone(").Contains("if (_demo || _phoneBusy || !_s.PartPhone) return;")
            && Body(Src("Views", "MainWindow.Protection.cs"), "async Task RefreshPublicIps()").Contains("if (!_s.PartPhone) return;")
            && Body(Src("Views", "MainWindow.Quality.cs"), "async Task WatchQuality()").Contains("!_s.PartPhone"), "");

        check("Partes desligadas: Connection e Servers são o telemóvel; Regions, Log e Settings não têm interruptor",
            MainWindow.PartOfPage("Connection") == AppPart.Phone && MainWindow.PartOfPage("Servers") == AppPart.Phone && MainWindow.PartOfPage("Accounts") == AppPart.Accounts
            && MainWindow.PartOfPage("Configs") == AppPart.Configs && MainWindow.PartOfPage("Profiles") == AppPart.Profiles
            && new[] { "Regions", "Log", "Settings" }.All(p => MainWindow.PartOfPage(p) == null), "");
        var parts = Src("Views", "MainWindow.Parts.cs");
        check("Partes desligadas: ligar uma parte arranca o seu trabalho logo, sem esperar pelo tique nem reiniciar",
            Body(parts, "void StartPart(AppPart part)").Contains("_ = RefreshPhone();") && Body(parts, "void StartPart(AppPart part)").Contains("_ = RefreshPublicIps();")
            && Body(parts, "void StartPart(AppPart part)").Contains("WatchSteamAccounts();") && Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("if (on) StartPart(part);")
            && Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("PhoneWork.Set(on || _demo)"), "");
        check("Partes desligadas: abrir Connection, Servers ou a página de uma parte liga-a",
            Body(Src("Views", "MainWindow.Window.cs"), "void ShowPage(string id)").Contains("if (PartOfPage(id) is AppPart part) PartWanted(part, id + \" opened\");"), "");
        check("Partes desligadas: Phone setup, ligar a proteção (também da bandeja), Change IP e a proteção ao arrancar ligam o telemóvel",
            Body(Src("Views", "MainWindow.Phone.cs"), "async Task RunPhoneSetup()").Contains("PartWanted(AppPart.Phone, \"Phone setup opened\");")
            && Body(Src("Views", "MainWindow.Protection.cs"), "async Task<bool> TurnProtectionOn(bool ask)").Contains("PartWanted(AppPart.Phone, \"protection turned on\");")
            && Body(Src("Views", "MainWindow.Phone.cs"), "async Task<bool> ChangeIp(bool confirm)").Contains("PartWanted(AppPart.Phone, \"Change IP\");")
            && Body(main, "async Task Startup()").Contains("if (_protOn) PartWanted(AppPart.Phone, \"protection is on\");"), "");
        check("Partes desligadas: com tudo ligado, ligar uma parte não faz nada (SetPart sai logo)",
            Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("if (_s == null || _s.Parts.Has(part) == on) return;"), "");
        check("Partes desligadas: a linha do Log diz o que fica parado e como voltar",
            // O porquê logo a seguir a "are off", para não se ler como o sítio do Phone setup
            MainWindow.PartLogText(AppPart.Phone, false, "Pick my regions") == "Phone features (Connection, Servers) are off (Pick my regions): no adb, no iPhone search, no quality pings and no home IP questions until you turn them on in Settings > Modules or open Phone setup."
            && MainWindow.PartLogText(AppPart.Phone, true, "Connection opened") == "Phone features (Connection, Servers) are on (Connection opened)."
            && MainWindow.PartLogText(AppPart.Accounts, false, null) == "Accounts is off.", MainWindow.PartLogText(AppPart.Accounts, false, null));
    }

    // O que se vê: o grupo Pages à parte, o telemóvel desligado sem as coisas dele nas barras
    static void Desenho(Action<string, bool, string> check)
    {
        var off = Parts.All.With(AppPart.Phone, false);
        check("Partes na janela: com o telemóvel desligado Connection e Servers saem da barra lateral; Regions, Log e Settings ficam sempre",
            !MainWindow.NavShown(off, "Connection") && !MainWindow.NavShown(off, "Servers") && MainWindow.NavShown(off, "Accounts")
            && new[] { "Regions", "Log", "Settings" }.All(p => MainWindow.NavShown(new Parts(false, false, false, false), p))
            && new[] { "Connection", "Servers", "Regions", "Accounts", "Configs", "Profiles", "Log", "Settings" }.All(p => MainWindow.NavShown(Parts.All, p)), "");
        check("Partes na janela: cada página segue o seu interruptor",
            !MainWindow.NavShown(Parts.All.With(AppPart.Accounts, false), "Accounts") && !MainWindow.NavShown(Parts.All.With(AppPart.Configs, false), "Configs")
            && !MainWindow.NavShown(Parts.All.With(AppPart.Profiles, false), "Profiles") && MainWindow.NavShown(Parts.All.With(AppPart.Profiles, false), "Configs"), "");
        check("Partes na janela: a barra de cima e a linha de baixo do telemóvel só com o telemóvel ligado",
            MainWindow.PhoneBarsShown(Parts.All) && !MainWindow.PhoneBarsShown(off) && MainWindow.PhoneBarsShown(new Parts(true, false, false, false)), "");

        // New IP + next account: com tudo ligado igual; com o telemóvel desligado só a troca de conta
        int same = 0, onlyAcc = 0, n = 0;
        foreach (var ip in new[] { false, true })
        foreach (var acc in new[] { false, true })
        foreach (var rejoin in new[] { false, true })
        foreach (var open in new[] { false, true })
        {
            n++;
            var s = new MainWindow.SwitchSteps(ip, acc, rejoin, open);
            if (MainWindow.PartSteps(s, Parts.All) == s) same++;
            var o = MainWindow.PartSteps(s, off);
            if (!o.Ip && !o.Rejoin && o.Account == acc && o.OpenWith == open) onlyAcc++;
        }
        check("Partes na janela: com tudo ligado o atalho de cima faz o mesmo que antes", same == n, $"{same}/{n}");
        check("Partes na janela: com o telemóvel desligado o atalho fica só a troca de conta (sem IP nem rejoin)", onlyAcc == n, $"{onlyAcc}/{n}");
        var s1 = new MainWindow.SwitchSteps(true, true, true, false);
        check("Partes na janela: com Accounts desligada não há passo de conta; o atalho só aparece sem telemóvel se trocar de conta",
            !MainWindow.PartSteps(s1, Parts.All.With(AppPart.Accounts, false)).Account && !MainWindow.PartSteps(s1, new Parts(false, false, true, true)).Account
            && MainWindow.QuickShown(off, MainWindow.PartSteps(s1, off)) && !MainWindow.QuickShown(new Parts(false, false, true, true), MainWindow.PartSteps(s1, new Parts(false, false, true, true)))
            && MainWindow.QuickShown(Parts.All, new MainWindow.SwitchSteps(false, false, false, false)), "");

        // As portas e Choose what shows
        var ticks = new Parts(true, false, true, false);
        check("Partes na janela: Pick my regions com os vistos por mexer: telemóvel desligado, o resto pelos vistos",
            MainWindow.DoorParts(ticks, false, Texts.Door.Regions, false) == new Parts(false, false, true, false), "");
        check("Partes na janela: Pick my regions com o visto do telemóvel mexido à mão fica como o visto",
            MainWindow.DoorParts(ticks, true, Texts.Door.Regions, false).Phone && !MainWindow.DoorParts(ticks.With(AppPart.Phone, false), true, Texts.Door.Later, false).Phone, "");
        check("Partes na janela: Play through my phone liga sempre o telemóvel; Later e Show me around seguem os vistos",
            MainWindow.DoorParts(ticks.With(AppPart.Phone, false), true, Texts.Door.Phone, false) == new Parts(true, false, true, false)
            && MainWindow.DoorParts(ticks, false, Texts.Door.Later, false) == ticks && MainWindow.DoorParts(ticks, false, Texts.Door.Tour, false) == ticks, "");
        check("Partes na janela: com a proteção ligada o telemóvel nunca sai pela porta",
            MainWindow.DoorParts(ticks.With(AppPart.Phone, false), true, Texts.Door.Regions, true).Phone && MainWindow.DoorParts(ticks, false, Texts.Door.Regions, true).Phone, "");
        check("Partes na janela: sem abrir Choose what shows tudo é como sem os vistos", MainWindow.DoorParts(Parts.All, false, Texts.Door.Regions, false) == MainWindow.AfterDoor(Parts.All, Texts.Door.Regions, false)
            && MainWindow.DoorParts(Parts.All, false, Texts.Door.Later, false) == Parts.All, "");
        check("Partes na janela: a seta de Choose what shows aponta para baixo fechada e para cima aberta",
            MainWindow.DoorChevron(false).EndsWith("") && MainWindow.DoorChevron(true).EndsWith(""), "");

        // O XAML
        var xaml = Src("MainWindow.xaml");
        var pages = xaml.IndexOf("Header=\"Pages\"", StringComparison.Ordinal);
        // desde os três níveis o grupo Pages é o Modules da lista de baixo (PAGE AND MODULE SETTINGS)
        var app = xaml.IndexOf("Header=\"Appearance\"", StringComparison.Ordinal);
        var privacy = xaml.IndexOf("Header=\"Privacy\"", StringComparison.Ordinal);
        check("Partes na janela: Settings tem o grupo Pages, e Modules leva a ele na lista de baixo",
            privacy > 0 && pages > privacy && app > pages && xaml.Contains("Tag=\"modules\" Click=\"SetPageNav_Click\"") && MainWindow.SectionGroups("Modules").SequenceEqual(new[] { "Pages", "More pages" }), "");
        var group = pages < 0 ? "" : xaml[pages..app];
        var tags = System.Text.RegularExpressions.Regex.Matches(group, "Click=\"PartSwitch_Click\" Tag=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToList();
        // Show Idle (Tag="SteamGames") a seguir ao de Profiles; 1.2: Steam cleanup a seguir a Accounts e Show Achievements a seguir ao Idle
        // 1.2: Crosshairs e Discord no grupo More pages, a seguir ao Pages
        check("Partes na janela: um interruptor por parte, pela ordem da barra lateral", tags.SequenceEqual(new[] { "Phone", "Accounts", "Cleanup", "Configs", "Profiles", "SteamGames", "Achievements", "Crosshairs", "Discord" })
            && tags.All(t => Enum.TryParse<AppPart>(t, out _)) && group.Contains("Text=\"Connection and Servers\"")
            && group.Contains("Regions is always on. A page that is off leaves the sidebar and runs nothing in the background."), string.Join(",", tags));
        check("Partes na janela: as portas têm Choose what shows (palavra simples) e os vistos fechados por baixo",
            xaml.Contains("x:Name=\"DoorChooseBtn\" DockPanel.Dock=\"Left\" Style=\"{StaticResource LinkBtn}\" Click=\"DoorChoose_Click\"")
            && xaml.Contains("<Border x:Name=\"DoorTicksPane\"") && System.Text.RegularExpressions.Regex.IsMatch(xaml, "x:Name=\"DoorTicksPane\"[^>]*Visibility=\"Collapsed\"")
            && System.Text.RegularExpressions.Regex.Matches(xaml, "Click=\"DoorPart_Click\"").Count == 4, "");
        check("Partes na janela: o chip do estado e a linha de baixo têm nome para sair com o telemóvel desligado",
            xaml.Contains("<Grid x:Name=\"SideStatusChip\"") && xaml.Contains("<Border x:Name=\"StatusLine\" Grid.Row=\"2\""), "");

        var parts = Src("Views", "MainWindow.Parts.cs");
        var ui = Body(parts, "void ApplyPartsUi()");
        check("Partes na janela: a janela segue as partes (barra lateral, página que saiu, barras, interruptores, atalho)",
            ui.Contains("BuildNav();") && ui.Contains("if (_page != before) ShowPage(_page);")
            && Src("Views", "MainWindow.Nav.cs").Contains("bool PageOn(PageEntry p) => p.Group == NavGroup.Bottom || _s == null || NavShown(_s.Parts, p.Id);")
            && Src("Views", "MainWindow.Nav.cs").Contains("if (!_navs.ContainsKey(_page)) _page = \"Regions\";")
            && ui.Contains("SideStatusChip.Visibility = StatusLine.Visibility = Shown(PhoneBarsShown(p));") && ui.Contains("UpdateQuickInfo();")
            && Body(parts, "void SetPart(AppPart part, bool on, string why)").Contains("ApplyPartsUi();"), "");
        check("Partes na janela: o interruptor do telemóvel não desliga com a proteção ligada, e diz porquê",
            Body(parts, "void PartSwitch_Click(").Contains("if (!on && PartOffHeld(part, _protOn))") && Body(parts, "void PartSwitch_Click(").Contains("Turn protection off first: it uses the phone."), "");
        check("Partes na janela: a janela abre em Regions quando Connection está desligada",
            Body(Src("Views", "MainWindow.Start.cs"), "void PickStartPage()").Contains("if (!NavShown(_s.Parts, \"Connection\")) NavRegions.IsChecked = true;"), "");
        check("Partes na janela: o atalho de cima passa pelas partes", Src("Views", "MainWindow.Kick.cs").Contains("SwitchSteps QuickChoice => PartSteps(QuickSteps(")
            && Src("Views", "MainWindow.Accounts.cs").Contains("&& QuickShown(_s.Parts, c) ?") && Src("Views", "MainWindow.QuickActions.cs").Contains("parts.Phone ? QuickAction.Rejoin : QuickAction.None"), "");
        check("Partes na janela: Find a setting encontra Pages por sidebar e hide", MainWindow.SettingWords.TryGetValue("Pages", out var w) && w.Contains("sidebar") && w.Contains("hide"), "");
    }
}
