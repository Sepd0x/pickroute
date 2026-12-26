using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Threading;
using SRT;
using SRT.Core;

// A instalação em passos (Core/Setup.cs, Views/SetupWindow.cs): língua, o que entra, opções, onde fica, cópia e Open Pickroute.
// Só uma instalação nova passa pelos passos; uma atualização só confirma. E o What's new uma vez depois de cada atualização
// (Core/WhatsNew.cs). Segurança primeiro: nunca uma pasta que um utilizador normal possa escrever.
static class InstaladorTests
{
    static string Repo => SecurityTests.Repo();
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static string[] Langs => LocTests.Translated;

    static string Body(string src, string start)
    {
        var i = src.IndexOf(start, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        int depth = 0, j = open;
        for (; j < src.Length; j++) { if (src[j] == '{') depth++; else if (src[j] == '}' && --depth == 0) break; }
        return src[i..Math.Min(src.Length, j + 1)];
    }

    public static void Run(Action<string, bool, string> check)
    {
        Perfis(check);
        Escolhas(check);
        Seguranca(check);
        CopiaDeInstalacao(check);
        Atalhos(check);
        Janela(check);
        Portas(check);
        Novidades(check);
        Textos(check);
    }

    // ------------------------------------------------------------ Perfil escolhido = páginas certas

    static string[] Pages(Parts p) => PageRegistry.All.Where(e => MainWindow.NavShown(p, e.Id)).Select(e => e.Id).ToArray();

    static void Perfis(Action<string, bool, string> check)
    {
        var always = new[] { "Regions", "NetworkTest", "Automations", "Log", "Settings" };
        var net = Pages(Setup.PartsOf(SetupProfile.Network));
        check("Perfis: Só rede mostra Connection, Servers e o que está sempre (Regions, Network test...), sem Accounts, Configs, Profiles, Idle, Crosshairs nem Discord",
            new[] { "Connection", "Servers" }.Concat(always).All(net.Contains)
            && !new[] { "Accounts", "Cleanup", "Configs", "Profiles", "Idle", "Achievements", "Crosshairs", "Discord" }.Any(net.Contains), string.Join(",", net));
        var player = Pages(Setup.PartsOf(SetupProfile.Player));
        check("Perfis: Jogador junta Accounts, Steam cleanup, Configs, Crosshairs e Discord; sem Profiles, Idle e Achievements",
            new[] { "Connection", "Servers", "Accounts", "Cleanup", "Configs", "Crosshairs", "Discord" }.Concat(always).All(player.Contains)
            && !new[] { "Profiles", "Idle", "Achievements" }.Any(player.Contains), string.Join(",", player));
        var all = Pages(Setup.PartsOf(SetupProfile.Everything));
        check("Perfis: Tudo mostra todas as páginas do registo", PageRegistry.All.All(e => all.Contains(e.Id)), string.Join(",", all));
        check("Perfis: o de partida é o Jogador", Setup.Default == SetupProfile.Player && Setup.ProfileOf(Setup.PartsOf(Setup.Default)) == SetupProfile.Player, "");
        check("Perfis: cada perfil volta a si pelas caixas; caixas mexidas à mão não são nenhum perfil",
            Enum.GetValues<SetupProfile>().All(p => Setup.ProfileOf(Setup.PartsOf(p)) == p)
            && Setup.ProfileOf(new Parts(false, true, false, false, false)) == null, "");
        check("Perfis: as caixas por página são as 9 partes, pela ordem do Settings > Modules",
            SetupWindow.PartRows.Select(r => r.Part).SequenceEqual(new[] { AppPart.Phone, AppPart.Accounts, AppPart.Cleanup, AppPart.Configs, AppPart.Profiles, AppPart.SteamGames, AppPart.Achievements, AppPart.Crosshairs, AppPart.Discord })
            && SetupWindow.PartRows.Select(r => r.Part).OrderBy(p => p).SequenceEqual(Enum.GetValues<AppPart>()), "");

        // Accounts e Steam cleanup, Idle e Achievements passaram a partes separadas: quem atualiza vê as mesmas páginas que via
        var same = true;
        var detail = "";
        foreach (var json in new[]
        {
            "{}", "{\"PartAccounts\":false}", "{\"PartSteamGames\":true}", "{\"PartAccounts\":false,\"PartSteamGames\":true}",
            "{\"PartPhone\":false,\"PartAccounts\":true,\"PartConfigs\":false,\"PartProfiles\":false,\"PartSteamGames\":false}",
        })
        {
            if (!Store.TryParse(json, out Settings old)) { same = false; detail = json; break; }
            var p = old.Parts;
            bool Old(string page) => page switch
            {
                "Connection" or "Servers" => old.PartPhone,
                "Accounts" or "Cleanup" => old.PartAccounts,
                "Configs" => old.PartConfigs,
                "Profiles" => old.PartProfiles,
                "Idle" or "Achievements" => old.PartSteamGames,
                _ => true,
            };
            var diff = PageRegistry.All.Where(e => MainWindow.NavShown(p, e.Id) != Old(e.Id)).Select(e => e.Id).ToList();
            if (diff.Count > 0) { same = false; detail = json + ": " + string.Join(",", diff); break; }
        }
        check("Atualizar: umas definições de antes da 1.2 mostram as mesmas páginas (Steam cleanup segue Accounts, Achievements segue Idle)", same, detail);
        var pinned = new Settings { PartSteamGames = true };
        pinned.SetPart(AppPart.Accounts, false);
        pinned.SetPart(AppPart.SteamGames, false);
        check("Atualizar: depois da primeira mudança cada parte tem o seu valor (desligar Accounts não leva a Steam cleanup, nem o Idle as Achievements)",
            pinned.Parts.Cleanup && pinned.Parts.Achievements && pinned.PartCleanup == true && pinned.PartAchievements == true, "");
        check("Atualizar: o motor dos jogos corre com o Idle ou as Achievements", new Parts(false, false, false, false, false, Achievements: true).GamesEngine
            && new Parts(false, false, false, false, true, Achievements: false).GamesEngine && !Parts.All.GamesEngine
            && Src("Views", "MainWindow.SteamGames.cs").Contains("_s?.Parts.GamesEngine != true"), "");
        check("Perfis: o contador da escolha (tour_setup_*) e o TELEMETRY.md diz quais",
            MainWindow.SetupCount(Setup.PartsOf(SetupProfile.Network)) == "tour_setup_network" && MainWindow.SetupCount(new Parts(false, false, true, false, false)) == "tour_setup_own"
            && File.ReadAllText(Path.Combine(Repo, "docs", "TELEMETRY.md")).Contains("tour_setup_network"), "");
    }

    // ------------------------------------------------------------ O que passa para a primeira abertura

    static void Escolhas(Action<string, bool, string> check)
    {
        var c = new Setup.Choices("pt-BR", Setup.PartsOf(SetupProfile.Player), false);
        var text = Setup.ToText(c);
        check("Escolhas: a linha vai e volta igual", text == "lang=pt-BR;parts=phone,accounts,configs,cleanup,crosshairs,discord;stats=off" && Setup.Parse(text) == c, text);
        check("Escolhas: o que não conhece fica de fora (língua que não há segue o Windows, parte desconhecida, stats sem resposta)",
            Setup.Parse("lang=xx;parts=phone,root,../x;stats=maybe") is { Language: "auto", Stats: null } p && p.Parts == new Parts(true, false, false, false, false, Crosshairs: false, Discord: false)
            && Setup.Parse("lang=en") == null && Setup.Parse("") == null && Setup.Parse(null) == null, "");

        var s = new Settings();
        var applied = Setup.ApplyNew(s, c, settingsExist: false, "1.2.0");
        check("Escolhas: numa instalação nova entram a língua, as partes, as portas sem caixas e o What's new já visto",
            applied && s.Language == "pt-BR" && s.Parts == c.Parts && s.PartsChosen && s.WhatsNewSeen == "1.2.0", "");
        var old = new Settings { Language = "es" };
        check("Escolhas: um settings.json que já existe ganha sempre", !Setup.ApplyNew(old, c, settingsExist: true, "1.2.0") && old.Language == "es" && !old.PartsChosen, "");
        var auto = new Settings();
        Setup.ApplyNew(auto, c with { Language = "auto" }, false, "1.2.0");
        check("Escolhas: a língua do Windows fica a seguir o Windows (null)", auto.Language == null, "");

        var dir = Path.Combine(Path.GetTempPath(), "pickroute-setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var setupFile = Path.Combine(dir, AppIds.Files.Setup);
            var settingsFile = Path.Combine(dir, AppIds.Files.Settings);
            File.WriteAllText(setupFile, text);
            check("Escolhas: o ficheiro lê-se enquanto não há settings.json", Setup.ReadNew(setupFile, settingsFile) == c, "");
            File.WriteAllText(settingsFile, "{}");
            check("Escolhas: com settings.json o ficheiro já não conta", Setup.ReadNew(setupFile, settingsFile) == null, "");
            File.Delete(settingsFile);
            File.WriteAllText(setupFile, text + new string(' ', 2000));
            check("Escolhas: um ficheiro com mais de 1 KB não se lê", Setup.ReadNew(setupFile, settingsFile) == null, "");

            var none = Path.Combine(dir, "none.json");
            var yes = App.StatsGate(Array.Empty<string>(), () => throw new Exception("perguntou"), none, setupStats: true);
            var no = App.StatsGate(Array.Empty<string>(), () => throw new Exception("perguntou"), none, setupStats: false);
            check("Escolhas: a resposta das estatísticas nos passos vale pelo aviso (sem o mostrar), como primeira abertura",
                yes.JustAccepted && !yes.Off && yes.FirstStart && no.JustAccepted && no.Off && no.FirstStart, "");
            File.WriteAllText(settingsFile, JsonSerializer.Serialize(new { StatsAccepted = true, StatsNotice = Telemetry.NoticeVersion }));
            var had = App.StatsGate(Array.Empty<string>(), () => throw new Exception("perguntou"), settingsFile, setupStats: false);
            check("Escolhas: com o aviso já respondido, a resposta dos passos não muda nada", !had.JustAccepted, "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        var app = Src("App.xaml.cs");
        var apply = Body(app, "static void ApplySetup(");
        check("Escolhas: a app guarda as escolhas antes da janela, apaga o ficheiro e muda a língua",
            app.Contains("Setup.ReadNew(setupFile, settingsFile)") && apply.Contains("Store.Save(settingsFile, s)") && apply.Contains("File.Delete(setupFile)") && apply.Contains("Loc.Init(s.Language)")
            && app.IndexOf("ApplySetup(setup", StringComparison.Ordinal) < app.IndexOf("new MainWindow(args, stats)", StringComparison.Ordinal), "");
    }

    // ------------------------------------------------------------ Segurança: nunca uma pasta que um utilizador normal possa escrever

    static void Seguranca(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-onde-" + Guid.NewGuid().ToString("N"));
        var ok = Path.Combine(tmp, "D");
        var bad = Path.Combine(tmp, "E");
        var noPf = Path.Combine(tmp, "F");
        foreach (var r in new[] { ok, bad }) Directory.CreateDirectory(Path.Combine(r, "Program Files"));
        Directory.CreateDirectory(noPf);
        try
        {
            var places = Setup.Places(Installer.Target, new[] { ok, bad, noPf, Path.GetPathRoot(Installer.Target) },
                d => d.StartsWith(bad, StringComparison.OrdinalIgnoreCase) ? "pode ser mudada por programas sem admin" : null);
            check("Onde: Program Files deste PC primeiro; outro disco só pela pasta Program Files dele e só se o teste de segurança passar",
                places.Count == 2 && places[0] == Installer.Target && places[1] == Setup.HomeOn(ok), string.Join(" | ", places));
            check("Onde: um erro do teste conta como recusa", Setup.Places(Installer.Target, new[] { ok }, _ => throw new IOException("x")).Count == 1, "");

            // A pasta temporária pode ser escrita por este utilizador: o teste real recusa-a e a cópia também
            var userDir = Path.Combine(tmp, "Program Files", "Pickroute");
            Directory.CreateDirectory(Path.GetDirectoryName(userDir));
            check("Segurança: uma pasta que um utilizador normal pode escrever é recusada pelo TargetProblem", Installer.TargetProblem(userDir) != null, "");
            var threw = false;
            try { Installer.Install(tmp, userDir, "9.9.9"); } catch (IOException) { threw = true; }
            check("Segurança: o Install recusa-a e não copia nada", threw && !File.Exists(Path.Combine(userDir, AppIds.ExeName)), "");
            check("Segurança: na lista dos passos uma pasta assim nunca aparece",
                !Setup.Places(Installer.Target, new[] { tmp }, Installer.TargetProblem).Any(p => p.StartsWith(tmp, StringComparison.OrdinalIgnoreCase)), "");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        var free = Enumerable.Range('G', 20).Select(c => (char)c + @":\").FirstOrDefault(r => !Directory.Exists(r));
        check("Segurança: IsHome só aceita Program Files\\Pickroute num disco local fixo",
            Installer.IsHome(Installer.Target)
            && !Installer.IsHome(@"C:\Users\Public\Program Files\Pickroute") && !Installer.IsHome(@"C:\Pickroute")
            && !Installer.IsHome(@"\\server\share\Program Files\Pickroute") && !Installer.IsHome(@"C:\Program Files\Pickroute\sub")
            && (free == null || !Installer.IsHome(free + @"Program Files\Pickroute")) && !Installer.IsHome(null), free ?? "");

        var win = Src("Views", "SetupWindow.cs");
        var setup = Src("Core", "Setup.cs");
        check("Segurança: os passos não têm caixa para escrever uma pasta nem botão de procurar",
            !win.Contains("TextBox") && !win.Contains("OpenFolderDialog") && !win.Contains("FolderBrowser") && !win.Contains("SaveFileDialog"), "");
        check("Segurança: nem os passos nem o Setup mexem em permissões de pastas",
            !Regex.IsMatch(win + setup, @"SetAccessControl|AddAccessRule|FileSystemRights|SetOwner|icacls"), "");
        var prog = Src("Program.cs");
        var inst = Body(prog, "static async Task<string> SetupInstall(");
        check("Segurança: o Install dos passos só aceita um sítio da lista e passa pelo Installer.Install (que volta a testar a pasta)",
            inst.Contains("w.Places.Any(p => Installer.SameDir(p, target))") && inst.Contains("install(w.From, target, AppInfo.Version)")
            && prog.Contains("static Task<string> SetupInstall(SetupWindow w) => SetupInstall(w, (from, target, version) => Installer.Install(from, target, version), null);")
            && prog.Contains("=> new(from, places, SetupInstall);")
            && Src("Core", "Installer.cs").Contains("if (TargetProblem(target) is string after) throw new IOException(after);"), "");
        check("Segurança: a lista vem do TargetProblem e dos discos fixos NTFS",
            prog.Contains("Setup.Places(Installer.Target, Setup.FixedRoots(), Installer.TargetProblem)") && setup.Contains("d.DriveType == DriveType.Fixed") && setup.Contains("d.DriveFormat == \"NTFS\""), "");
        check("Segurança: uma cópia noutro disco continua a não correr de uma pasta que outros possam mudar (FolderProblem no arranque)",
            prog.Contains("folderWhy = FolderProblem(Paths.AppDir, Paths.Data)"), "");
        check("Segurança: o ficheiro das escolhas fica no SRT_Dados da pasta instalada, nunca por um link",
            Body(setup, "public static void Write(").Contains("Paths.IsLink(data)") && Body(setup, "public static void Write(").Contains("Paths.LinkFree(file, target)")
            && Body(setup, "public static Choices ReadNew(").Contains("Paths.IsLink(setupFile)"), "");
    }

    // ------------------------------------------------------------ 1.2.2: a cópia de instalação grava as escolhas

    // Uma instalação nova corre na cópia em ProgramData\Pickroute\install, que liga Paths.ReadOnly (Program.Main, staged). Na 1.2.0 e
    // na 1.2.1 o Setup.Write passava pelo Paths.NoLink, que recusa tudo com ReadOnly: o exe ficava copiado e a instalação acabava em
    // "the choices couldn't be saved". As escolhas vão para a pasta instalada, não para a da cópia: os links verificam-se lá.
    static void CopiaDeInstalacao(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"pickroute-inst-{Environment.ProcessId}-{Guid.NewGuid():N}");
        var target = Path.Combine(tmp, "Pickroute");
        var c = new Setup.Choices("pt-BR", Setup.PartsOf(SetupProfile.Player), false);
        var antes = Paths.ReadOnly;
        try
        {
            Directory.CreateDirectory(target);
            Paths.ReadOnly = true;
            string erro = null;
            try { Setup.Write(target, c); } catch (Exception ex) { erro = ex.Message; }
            var file = Path.Combine(target, AppIds.DataFolder, AppIds.Files.Setup);
            check("Cópia de instalação: com Paths.ReadOnly o Setup.Write grava as escolhas na pasta instalada",
                erro == null && File.Exists(file) && Setup.Parse(File.ReadAllText(file)) == c, erro ?? "");
            var noLink = false;
            try { Paths.NoLink(file); } catch (IOException) { noLink = true; }
            check("Cópia de instalação: o Paths.NoLink continua a recusar tudo com ReadOnly (a pasta da própria cópia)", noLink, "");

            // Um SRT_Dados que é um link continua recusado, mesmo com ReadOnly
            var other = Path.Combine(tmp, "Pickroute2");
            var elsewhere = Path.Combine(tmp, "outro");
            Directory.CreateDirectory(other);
            Directory.CreateDirectory(elsewhere);
            var link = Path.Combine(other, AppIds.DataFolder);
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{link}\" \"{elsewhere}\"")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }))
                p!.WaitForExit(10000);
            if (!Directory.Exists(link)) check("Cópia de instalação: junção de teste criada (mklink /J)", false, "");
            else
            {
                var recusou = false;
                try { Setup.Write(other, c); } catch (IOException) { recusou = true; }
                check("Cópia de instalação: um SRT_Dados que é uma junção continua recusado com ReadOnly, e nada vai parar ao outro lado",
                    recusou && !File.Exists(Path.Combine(elsewhere, AppIds.Files.Setup)), "");
                Directory.Delete(link);
            }
        }
        finally
        {
            Paths.ReadOnly = antes;
            try { Directory.Delete(tmp, true); } catch { }
        }

        // O SetupInstall inteiro, como a cópia de instalação o corre (Paths.ReadOnly ligado), numa janela de passos a sério: só a cópia
        // do exe (que pede uma pasta só de administradores) e a pasta do menu Iniciar são de teste. Com o Setup.Write da 1.2.1 acabava em
        // "the choices couldn't be saved".
        var tmp2 = Path.Combine(Path.GetTempPath(), $"pickroute-setup-{Environment.ProcessId}-{Guid.NewGuid():N}");
        var target2 = Path.Combine(tmp2, "Pickroute");
        var programs = Path.Combine(tmp2, "Start");
        string fim = "não correu", erro2 = null, exe2 = null, copiou = null;
        Setup.Choices escolhas = null;
        List<string> textos = null;
        var th = new Thread(() =>
        {
            var antes2 = Paths.ReadOnly;
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                Paths.ReadOnly = true;
                var w = new SetupWindow(Path.Combine(tmp2, "Downloads"), new[] { target2 }, _ => Task.FromResult<string>(null))
                    { Target = target2, Desktop = false, StartWithWindows = false };
                escolhas = w.Choices;
                var task = global::SRT.Program.SetupInstall(w, (from, t, version) =>
                {
                    copiou = t;
                    Directory.CreateDirectory(t);
                    var exe = Path.Combine(t, AppIds.ExeName);
                    File.WriteAllBytes(exe, new byte[] { 0x4D, 0x5A });
                    return new Installer.Result(exe, null, 1, 0, false);
                }, programs);
                var frame = new DispatcherFrame();
                task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                using (new System.Threading.Timer(_ => frame.Continue = false, null, 20000, Timeout.Infinite))
                    Dispatcher.PushFrame(frame);
                fim = task.IsCompleted ? task.Result : "não acabou em 20 s";
                exe2 = w.Exe;
                textos = w.Texts();
            }
            catch (Exception ex) { erro2 = ex.ToString(); }
            finally { Paths.ReadOnly = antes2; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        try
        {
            var file2 = Path.Combine(target2, AppIds.DataFolder, AppIds.Files.Setup);
            check("Cópia de instalação: o SetupInstall inteiro, com Paths.ReadOnly, acaba sem erro e grava as escolhas dos passos na pasta instalada",
                erro2 == null && fim == null && Installer.SameDir(copiou ?? "", target2) && File.Exists(file2) && Setup.Parse(File.ReadAllText(file2)) == escolhas,
                erro2 ?? fim ?? "");
            check("Cópia de instalação: depois das escolhas, o menu Iniciar aponta para o exe instalado e a janela diz que está instalado",
                exe2 == Path.Combine(target2, AppIds.ExeName) && File.Exists(Shortcuts.StartMenu(programs)) && textos != null && textos.Contains("Pickroute is installed"),
                string.Join(" | ", textos ?? new()));
        }
        finally { try { Directory.Delete(tmp2, true); } catch { } }

        var prog = Src("Program.cs");
        check("Cópia de instalação: a cópia em ProgramData liga Paths.ReadOnly e é ela que corre os passos (por isso o Setup.Write não pode depender dele)",
            prog.Contains("var staged = Installer.SameDir(Paths.AppDir, Installer.StageDir);") && prog.Contains("if (folderWhy != null || staged || appDirUnsafe || dataUnsafe) Paths.ReadOnly = true;")
            && Body(prog, "static async Task<string> SetupInstall(").Contains("Setup.Write(target, w.Choices)"), "");
        check("Cópia de instalação: o Setup.Write não passa pelo Paths.NoLink",
            !Body(Src("Core", "Setup.cs"), "public static void Write(").Contains("Paths.NoLink("), "");
    }

    // ------------------------------------------------------------ Atalho só se pedido; Remove tira tudo o que a instalação pôs

    static void Atalhos(Action<string, bool, string> check)
    {
        var inst = Body(Src("Program.cs"), "static async Task<string> SetupInstall(");
        check("Atalho: o do ambiente de trabalho só se pedido; o menu Iniciar sempre",
            inst.Contains("if (w.Desktop && Shortcuts.AddDesktop(r.Exe)") && inst.Contains("Shortcuts.KeepStartMenu(r.Exe, programs, target)"), "");
        check("Arrancar com o Windows: só se pedido, pela mesma tarefa do Settings",
            inst.Contains("if (w.StartWithWindows && await Autostart.TurnOn(r.Exe)"), "");
        check("Opções: o atalho vem ligado (como antes) e arrancar com o Windows desligado",
            Src("Views", "SetupWindow.cs").Contains("public bool Desktop { get; set; } = true;") && Src("Views", "SetupWindow.cs").Contains("public bool StartWithWindows { get; set; }\n"), "");

        check("Remove: o que a instalação põe sem atalho nem tarefa não leva atalho nem tarefa",
            !Setup.Puts(false, false).Contains(Setup.Footprint.Desktop) && !Setup.Puts(false, false).Contains(Setup.Footprint.Task)
            && Setup.Puts(true, true).Contains(Setup.Footprint.Desktop) && Setup.Puts(true, true).Contains(Setup.Footprint.Task), "");
        check("Remove: tudo o que a instalação pode pôr tem quem o tire", Enum.GetValues<Setup.Footprint>().All(Setup.Removed.Contains), "");
        var un = Src("Core", "Uninstall.cs");
        check("Remove: o Uninstall tira atalhos, tarefa, entrada do Windows, ProgramData, SRT_Dados e o exe",
            un.Contains("Autostart.TurnOff()") && un.Contains("Shortcuts.RemoveAll(") && un.Contains("Installer.Unregister(") && un.Contains("RemoveTree(root ?? Root, left)")
            && un.Contains("RemoveTree(dataDir, left, programData: false)") && un.Contains("File.Delete(exe)"), "");

        // Os atalhos a sério, em pastas falsas: o Remove tira os dois e só os que abrem a app
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-atalhos-" + Guid.NewGuid().ToString("N"));
        var appDir = Path.Combine(tmp, "app");
        var progs = Path.Combine(tmp, "programs");
        var desk = Path.Combine(tmp, "desktop");
        foreach (var d in new[] { appDir, progs, desk }) Directory.CreateDirectory(d);
        var exe = Path.Combine(appDir, AppIds.ExeName);
        File.WriteAllText(exe, "");
        try
        {
            var noDesk = Shortcuts.KeepStartMenu(exe, progs, appDir) == null && File.Exists(Shortcuts.StartMenu(progs)) && !File.Exists(Shortcuts.Desktop(desk));
            check("Atalho: sem o pedir não há atalho no ambiente de trabalho", noDesk, "");
            check("Atalho: pedido, aparece", Shortcuts.AddDesktop(exe, desk) == null && File.Exists(Shortcuts.Desktop(desk)), "");
            var gone = Shortcuts.RemoveAll(exe, new[] { progs, desk });
            check("Remove: os dois atalhos saem", gone == 2 && !File.Exists(Shortcuts.StartMenu(progs)) && !File.Exists(Shortcuts.Desktop(desk)), gone.ToString());
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // ------------------------------------------------------------ A janela dos passos (numa thread STA, sem a mostrar)

    static void Janela(Action<string, bool, string> check)
    {
        Exception err = null;
        var results = new List<(string, bool, string)>();
        var th = new Thread(() =>
        {
            try
            {
                var other = @"D:\Program Files\Pickroute";
                var from = Path.Combine(Path.GetTempPath(), "Downloads");
                var w = new SetupWindow(from, new[] { Installer.Target, other }, _ => Task.FromResult<string>(null));
                var t0 = w.Texts();
                results.Add(("Janela: começa na língua, com as 5 línguas e Next", w.At == SetupWindow.Step.Language && Loc.Names.All(t0.Contains) && t0.Contains("Next") && t0.Contains("Install Pickroute"), string.Join(" | ", t0.Take(6))));
                // Não "nothing is copied": esta janela já corre da cópia temporária em ProgramData
                results.Add(("Janela: o passo 1 é curto, diz que nada se instala antes do Install e não mostra o caminho dos Downloads",
                    t0.Any(x => x.Contains("Nothing is installed until you click Install.")) && !t0.Any(x => x.Contains("Nothing is copied"))
                    && !t0.Any(x => x.Contains(from)), ""));
                w.Go(SetupWindow.Step.Parts);
                var t1 = w.Texts();
                results.Add(("Janela: Choose your modules tem os 3 perfis e as 7 caixas por página", SetupWindow.ProfileRows().All(r => t1.Contains(r.Title)) && SetupWindow.PartRows.All(r => t1.Contains(r.Title)) && t1.Contains("Step 2 of 4") && t1.Contains("Choose your modules"),
                    string.Join(" | ", SetupWindow.ProfileRows().Select(r => r.Title).Concat(SetupWindow.PartRows.Select(r => r.Title)).Append("Step 2 of 4").Append("Choose your modules").Where(x => !t1.Contains(x)))));
                w.Parts = new Parts(true, false, true, false, false);
                w.Go(SetupWindow.Step.Parts);
                var custom = Walk(w).OfType<RadioButton>().Where(r => r.GroupName == "profile").ToList();
                results.Add(("Janela: caixas que não batem com um perfil marcam Custom (e só ele)",
                    custom.Count(r => r.IsChecked == true) == 1 && custom.Last().IsChecked == true && custom.Last().Visibility == System.Windows.Visibility.Visible && !custom.Last().IsHitTestVisible, ""));
                w.Parts = Setup.PartsOf(Setup.Default);
                w.Go(SetupWindow.Step.Options);
                results.Add(("Janela: Opções espera pela resposta das estatísticas (nenhuma escolhida à partida)", w.Stats == null && !w.NextEnabled && w.Texts().Contains("Send usage stats") && w.Texts().Contains("Don't send usage stats"), ""));
                results.Add(("Janela: a contagem da atualização também se escolhe aqui, ligada como numa instalação nova", w.CountUpdates && w.Texts().Contains("Count my daily update check"), ""));
                results.Add(("Janela: o texto das estatísticas é o do aviso de hoje (em blocos)", SetupWindow.StatsBlocks().All(b => w.Texts().Contains(b.Text)), ""));
                w.Stats = false;
                w.AutoUpdates = false;   // as duas perguntas do passo: as estatísticas e como se instalam as atualizações
                w.Go(SetupWindow.Step.Options);
                results.Add(("Janela: com as duas respostas, Next deixa seguir", w.NextEnabled, ""));
                w.Go(SetupWindow.Step.Where);
                var t3 = w.Texts();
                results.Add(("Janela: Install location mostra os sítios, a razão do Program Files, o resumo e o botão Install",
                    t3.Contains(Installer.Target) && t3.Contains(other) && t3.Contains(SetupWindow.WhyProgramFiles) && t3.Contains("Install") && w.Target == Installer.Target
                    && t3.Contains("Ready to install") && t3.Contains("Modules: CS2 player") && t3.Contains("Usage stats: Off"), string.Join(" | ", t3)));
                results.Add(("Janela: as escolhas saem como a linha do ficheiro", w.Choices == new Setup.Choices("auto", Setup.PartsOf(Setup.Default), false, true, true, false), ""));   // o último: atualizações com clique, a resposta dada acima
                results.Add(("Janela: o resumo diz Check for updates antes da contagem", t3.Contains("Check for updates: Yes") && t3.IndexOf("Check for updates: Yes") < t3.IndexOf("Count my daily update check: Yes"), string.Join(" | ", t3)));
                w.Go(SetupWindow.Step.Options);
                var opt = w.Texts();
                var boxes = Walk(w).OfType<System.Windows.Controls.CheckBox>().ToList();
                var checkBox = boxes.FirstOrDefault(b => Walk(b).OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == "Check for updates"));
                var countBox = boxes.FirstOrDefault(b => Walk(b).OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == "Count my daily update check"));
                results.Add(("Janela: Setup options tem Check for updates ligado, com a linha do uma vez por dia e só com assinatura válida, e sem Get test versions",
                    w.CheckUpdates && checkBox?.IsChecked == true && opt.Contains(SetupWindow.CheckUpdatesSub) && !opt.Contains("Get test versions")
                    && opt.IndexOf("Check for updates") < opt.IndexOf("Count my daily update check"), string.Join(" | ", opt)));
                if (checkBox != null)
                {
                    checkBox.IsChecked = false;   // as a click leaves it, then the click itself
                    checkBox.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                }
                results.Add(("Janela: desligar Check for updates desliga a contagem e passa para as escolhas",
                    checkBox != null && !w.CheckUpdates && countBox?.IsEnabled == false && w.Choices.Check == false
                    && SetupWindow.Summary(w.Parts, true, false, false, true, w.CheckUpdates).Contains("Count my daily update check: No"), $"{w.CheckUpdates} {countBox?.IsEnabled}"));
                results.Add(("Janela: sem caixa de texto em nenhum passo", !Walk(w).OfType<TextBox>().Any(), ""));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Janela: os passos constroem-se sem erro", err == null, err?.ToString() ?? "");
        foreach (var (n, ok, d) in results) check(n, ok, d);
        check("Janela: num ecrã pequeno a 150 % o passo rola e os botões ficam à vista (1366x768: 485 de altura útil)",
            SetupWindow.BodyRoom(728 / 1.5) < 728 / 1.5 - 150 && SetupWindow.BodyRoom(1040) == 840 && SetupWindow.BodyRoom(300) == 240
            && Src("Views", "SetupWindow.cs").Contains("MaxHeight = BodyRoom(SystemParameters.WorkArea.Height)"), "");
        var sumNo = SetupWindow.Summary(new Parts(true, false, true, false, false), false, false, null, false);
        var sumYes = SetupWindow.Summary(Setup.PartsOf(SetupProfile.Everything), true, true, true, true);
        check("Janela: o resumo antes do Install diz o que foi escolhido",
            sumNo.SequenceEqual(new[] { "Modules: Custom", "Desktop shortcut: No", "Start with Windows: No", "Usage stats: Off", "Check for updates: Yes", "Count my daily update check: No" })
            && sumYes.SequenceEqual(new[] { "Modules: Everything", "Desktop shortcut: Yes", "Start with Windows: Yes", "Usage stats: On", "Check for updates: Yes", "Count my daily update check: Yes" }), string.Join(" | ", sumNo));
        check("Janela: sem Check for updates o resumo diz No nos dois (sem verificação não há nada para contar)",
            SetupWindow.Summary(Setup.PartsOf(SetupProfile.Everything), true, true, true, true, checkUpdates: false).TakeLast(2)
                .SequenceEqual(new[] { "Check for updates: No", "Count my daily update check: No" }), "");
        check("Escolhas: Check for updates vai na linha e chega ao settings; sem ela fica ligado como antes",
            Setup.ToText(new Setup.Choices("en", Parts.All, true, true, false)).EndsWith(";count=on;check=off", StringComparison.Ordinal)
            && Setup.Parse("lang=en;parts=phone;check=off") is { Check: false } && Setup.Parse("lang=en;parts=phone;check=maybe") is { Check: null }
            && ApplyCheck(false) == false && ApplyCheck(true) == true && ApplyCheck(null) == true, "");
        check("Escolhas: a contagem da atualização vai na linha e entra no settings",
            Setup.Parse("lang=en;parts=phone;count=off") is { Count: false } && ApplyCount(false) == false && ApplyCount(null) == null, "");
        var prog = Src("Program.cs");
        var run = Body(prog, "static int RunInstall(");
        check("Atualizar salta os passos: só uma instalação nova os mostra; o resto confirma como antes",
            run.Contains("Setup.Needed(from, target, AppIds.LegacyInstallDir, existing)") && run.Contains("return InstallWindow(from, target).ShowAndWait()"), "");
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-novo-" + Guid.NewGuid().ToString("N"));
        var from = Path.Combine(tmp, "Downloads");
        var target = Path.Combine(tmp, "Program Files", "Pickroute");
        Directory.CreateDirectory(from);
        try
        {
            var fresh = Setup.Needed(from, target, Path.Combine(tmp, "old"));
            Directory.CreateDirectory(Path.Combine(from, AppIds.DataFolder));
            var withData = Setup.Needed(from, target, null);
            Directory.Delete(Path.Combine(from, AppIds.DataFolder));
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, AppIds.ExeName), "");
            var installed = Setup.Needed(from, target, null);
            check("Atualizar: nova = passos; com SRT_Dados para trazer, com a app já lá ou instalada noutro disco = só confirma",
                fresh && !withData && !Setup.Needed(from, Path.Combine(tmp, "x"), null, existing: target) && !installed, $"{fresh} {withData} {installed}");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static bool ApplyCheck(bool? check)
    {
        var s = new Settings();
        Setup.ApplyNew(s, new Setup.Choices("en", Parts.All, true, true, check), false, "1.2.0");
        return s.CheckUpdates;
    }

    static bool? ApplyCount(bool? count)
    {
        var s = new Settings();
        Setup.ApplyNew(s, new Setup.Choices("en", Parts.All, true, count), false, "1.2.0");
        return s.CountUpdateCheck;
    }

    static IEnumerable<System.Windows.DependencyObject> Walk(System.Windows.DependencyObject d)
    {
        yield return d;
        foreach (var c in System.Windows.LogicalTreeHelper.GetChildren(d).OfType<System.Windows.DependencyObject>())
            foreach (var x in Walk(c)) yield return x;
    }

    // ------------------------------------------------------------ As portas não repetem a escolha

    static void Portas(Action<string, bool, string> check)
    {
        var start = Src("Views", "MainWindow.Start.cs");
        var close = Body(start, "void CloseDoors(");
        check("Portas: com as partes escolhidas na instalação, o Choose what shows desaparece e nenhuma porta as muda",
            MainWindow.DoorsKeepParts(true) && !MainWindow.DoorsKeepParts(false)
            && Body(start, "void OpenDoors(").Contains("DoorChooseBtn.Visibility = Shown(!DoorsKeepParts(_s.PartsChosen))")
            && close.IndexOf("if (DoorsKeepParts(_s.PartsChosen)) return;", StringComparison.Ordinal) < close.IndexOf("DoorParts(DoorTicks()", StringComparison.Ordinal)
            && close.Contains("if (DoorsKeepParts(_s.PartsChosen)) return;"), "");
        check("Portas: um settings antigo não tem PartsChosen e as portas perguntam como antes", !new Settings().PartsChosen, "");
    }

    // ------------------------------------------------------------ What's new

    static void Novidades(Action<string, bool, string> check)
    {
        var items = WhatsNew.For("1.2.0");
        var xaml = Src("MainWindow.xaml");
        check("What's new: a 1.2 tem 5 a 8 páginas novas, frases curtas, sem travessões",
            items.Length is >= 5 and <= 8 && items.All(i => i.Text.Length <= 130 && !i.Text.Contains('—') && !i.Text.Contains('–')), items.Length.ToString());
        check("What's new: cada linha é uma página que existe, com o interruptor da sua parte (ou nenhum quando está sempre ligada)",
            items.Concat(WhatsNew.Others).All(i => PageRegistry.Find(i.Page) != null && i.Part == MainWindow.PartOfPage(i.Page)), "");
        check("What's new: nome a negrito à parte, sem prometer segundos nem desfazer",
            items.All(i => i.Title.Length is > 0 and <= 30) && !items.Any(i => i.Text.Contains("seconds") || i.Text.Contains("undo")), "");
        check("What's new: a 1.2.3 mostra as da 1.2; uma versão sem lista não mostra nada", WhatsNew.For("1.2.3").Length == items.Length && WhatsNew.For("v1.2.0-beta.2").Length == items.Length && WhatsNew.For("9.9.0").Length == 0, "");
        check("What's new: uma vez depois de cada atualização; nunca numa instalação nova nem no demo",
            WhatsNew.Due(null, "1.2.0", false) && WhatsNew.Due("1.1.1", "1.2.0", false) && !WhatsNew.Due("1.2.0", "1.2.0", false) && !WhatsNew.Due("1.2.0", "1.2.4", false)
            && !WhatsNew.Due(null, "1.2.0", true) && !WhatsNew.Due(null, "1.2.0", false, demo: true) && !WhatsNew.Due(null, "9.9.0", false), "");
        check("What's new: uma instalação nova marca a sua versão como vista", WhatsNew.SeenAtNewInstall(true, null) && !WhatsNew.SeenAtNewInstall(false, null) && !WhatsNew.SeenAtNewInstall(true, "1.2.0"), "");
        check("What's new: nunca com o CS2 aberto, nem por cima de outra coisa, nem com a janela fora do ecrã",
            WhatsNew.MayShow(true, false, false) && !WhatsNew.MayShow(true, false, true) && !WhatsNew.MayShow(true, true, false) && !WhatsNew.MayShow(false, false, false), "");
        var cs = Src("Views", "MainWindow.WhatsNew.cs");
        check("What's new: espera pelo CS2 fechado (Steam.Cs2Running) e marca visto quando abre",
            cs.Contains("WhatsNew.MayShow(IsVisible && WindowState != WindowState.Minimized, WhatsNewBusy(), Steam.Cs2Running)")
            && cs.IndexOf("_s.WhatsNewSeen = version;   // seen when it opens", StringComparison.Ordinal) < cs.IndexOf("ShowWhatsNew(auto: true)", StringComparison.Ordinal), "");
        check("What's new: também em Settings > About, com o botão What's new",
            xaml.Contains("x:Name=\"AboutWhatsNewBtn\"") && xaml.Contains("Click=\"AboutWhatsNew_Click\"") && cs.Contains("void AboutWhatsNew_Click("), "");
        check("What's new: a janela chama-se do arranque com a primeira abertura (nova instalação = sem novidades)",
            Src("MainWindow.xaml.cs").Contains("WhatsNewAtStart(stats.FirstStart);"), "");

        Exception err = null;
        List<string> buttons = null;
        var th = new Thread(() =>
        {
            try { buttons = new WhatsNewWindow("1.2.0", new Settings().Parts).ButtonTexts().Where(b => b != null).ToList(); }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("What's new: a janela acaba em Not now e Save (sem botões por linha: os interruptores escolhem)",
            err == null && buttons != null && buttons.SequenceEqual(new[] { "Save", "Not now" }), err?.Message ?? string.Join(",", buttons ?? new()));
    }

    // ------------------------------------------------------------ Textos nas 4 línguas, curtos e sem travessões

    static void Textos(Action<string, bool, string> check)
    {
        var src = Src("Views", "SetupWindow.cs") + Src("Views", "WhatsNewWindow.cs") + Src("Views", "MainWindow.WhatsNew.cs") + Src("Views", "PinnedWindow.cs")
            + Body(Src("Program.cs"), "static async Task<string> SetupInstall(");
        var keys = Regex.Matches(src, @"Loc\.[TF]\(""((?:[^""\\]|\\.)*)""").Select(m => Regex.Unescape(m.Groups[1].Value))
            .Concat(SetupWindow.PartRows.SelectMany(r => new[] { r.Title, r.Sub }))
            .Concat(SetupWindow.ProfileRows().SelectMany(r => new[] { r.Title, r.Sub }))
            .Concat(WhatsNew.For("1.2.0").Concat(WhatsNew.Others).SelectMany(i => new[] { i.Title, i.Text }))
            .Append(WhatsNew.AlsoFor("1.2.0"))
            .Append(SetupWindow.WhyProgramFiles)
            .Distinct().ToList();
        foreach (var lang in Langs)
        {
            var json = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Repo, "src", "Lang", lang + ".json")));
            var missing = keys.Where(k => !json.ContainsKey(k)).ToList();
            check($"Textos ({lang}): a instalação e o What's new estão traduzidos", missing.Count == 0, string.Join(" | ", missing.Take(5)));
            var holes = keys.Where(k => json.TryGetValue(k, out var v) && Regex.Matches(k, @"\{\d\}").Count != Regex.Matches(v, @"\{\d\}").Count).ToList();
            check($"Textos ({lang}): os {{0}} batem certo", holes.Count == 0, string.Join(" | ", holes.Take(3)));
            check($"Textos ({lang}): sem travessões", keys.All(k => !json.TryGetValue(k, out var v) || !v.Contains('—')), "");
        }
        check("Textos: em inglês sem travessões", keys.All(k => !k.Contains('—') && !k.Contains('–')), "");
    }

    // ------------------------------------------------------------ --admin: uma instalação a sério numa pasta só de admins, e o Remove

    public static void Admin(Action<string, bool, string> check)
    {
        var root = Path.Combine(AppIds.ProgramDataDir, "test-install");
        var pf = Path.Combine(root, "Program Files");
        var target = Path.Combine(pf, AppIds.InstallFolder);
        var from = Path.Combine(Path.GetTempPath(), "pickroute-from-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(from);
        try
        {
            Adb.SafeDir(AppIds.ProgramDataDir);
            Adb.SafeDir(root);
            Adb.SafeDir(pf);
            check("Instalação (admin): a pasta de teste só de admins", Installer.TargetProblem(target) == null, Installer.TargetProblem(target) ?? "");
            var r = Installer.Install(from, target, "9.9.9");
            Setup.Write(target, new Setup.Choices("es", Setup.PartsOf(SetupProfile.Network), true));
            check("Instalação (admin): o exe está lá e a pasta continua só de admins", File.Exists(r.Exe) && !Adb.UsersCanWrite(target) && Adb.AdminOnly(pf), "");
            check("Instalação (admin): as escolhas ficam no SRT_Dados da pasta instalada, que também só os admins mudam",
                Setup.Parse(File.ReadAllText(Path.Combine(target, AppIds.DataFolder, AppIds.Files.Setup)))?.Language == "es" && !Adb.UsersCanWrite(Path.Combine(target, AppIds.DataFolder)), "");
            var removed = Uninstall.RemoveFiles(true, r.Exe, Path.Combine(target, AppIds.DataFolder), root: Path.Combine(root, "pd-fake"), installDir: target);
            check("Instalação (admin): o Remove tira o exe, o SRT_Dados e a pasta", !removed.AppRefused && !removed.DataRefused && !Directory.Exists(target), removed.Left.Count.ToString());
        }
        catch (Exception ex) { check("Instalação (admin): sem exceção", false, ex.Message); }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
            try { Directory.Delete(from, true); } catch { }
        }
    }
}
