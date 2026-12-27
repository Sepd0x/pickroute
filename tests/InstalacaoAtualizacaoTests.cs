using System.IO;
using SRT;
using SRT.Core;

// Instalar, mudar de pasta e atualizar: um ficheiro em uso no SRT_Dados não fica de fora em silêncio, os atalhos em subpastas do
// menu Iniciar mudam para o exe novo e guardam os argumentos (--tray), a janela Install diz de onde vêm as definições quando há uma
// cópia na pasta antiga, o primeiro passo não diz que nada foi copiado, uma versão mais nova por assinar não passa por "a mais
// recente", e a atualização lê o exe fora da thread da janela.
static class InstalacaoAtualizacaoTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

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
        var tmp = Path.Combine(Path.GetTempPath(), "srt-instalacao-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            FicheiroEmUso(check, tmp);
            CopiaCortada(check, tmp);
            Atalhos(check, tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        PastaDeDados(check);
        PrimeiroPasso(check);
        PorAssinar(check);
        ForaDaJanela(check);
    }

    static void FicheiroEmUso(Action<string, bool, string> check, string tmp)
    {
        // Um ficheiro aberto por outro programa: antes ficava "omitido", a pasta era promovida e a lista de servidores perdia-se
        var from = Path.Combine(tmp, "orig");
        var data = Path.Combine(from, AppIds.DataFolder);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
        var servers = Path.Combine(data, "servers.json");
        File.WriteAllText(servers, "[\"192.0.2.10\"]");
        var to = Path.Combine(tmp, "dest");
        var msg = "";
        using (new FileStream(servers, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { Installer.CopyData(data, Path.Combine(tmp, "copia"), TimeSpan.FromMilliseconds(300)); }
            catch (IOException ex) { msg = ex.Message; }
            check("Instalar: um ficheiro em uso no SRT_Dados pára a cópia e diz qual é", msg.Contains(servers), msg);

            msg = "";
            try { Installer.InstallData(from, to); } catch (IOException ex) { msg = ex.Message; }
            check("Instalar: com um ficheiro em uso o SRT_Dados não é dado como copiado (nada promovido)",
                msg.Contains(servers) && !Directory.Exists(Path.Combine(to, AppIds.DataFolder)), msg);
        }
        // Fechado o programa, uma nova instalação copia tudo (antes a pasta já existia e nunca mais se copiava)
        var again = Installer.InstallData(from, to);
        check("Instalar: depois de fechado, instalar outra vez copia tudo e não deixa .partial",
            again == (2, 0, false) && File.ReadAllText(Path.Combine(to, AppIds.DataFolder, "servers.json")).Contains("192.0.2.10")
            && !Directory.Exists(Path.Combine(to, AppIds.DataFolder + ".partial")), again.ToString());

        // Um ficheiro largado durante a espera é copiado (uma gravação a meio não faz falhar a instalação)
        var data2 = Path.Combine(tmp, "dados2");
        Directory.CreateDirectory(data2);
        var busy = Path.Combine(data2, "accounts.json");
        File.WriteAllText(busy, "[]");
        var hold = new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var free = Task.Run(async () => { await Task.Delay(300); hold.Dispose(); });
        (int Files, int Skipped) got = (0, 0);
        msg = "";
        try { got = Installer.CopyData(data2, Path.Combine(tmp, "dados2-copia"), TimeSpan.FromSeconds(5)); }
        catch (IOException ex) { msg = ex.Message; }
        free.Wait();
        hold.Dispose();
        check("Instalar: um ficheiro largado durante a espera é copiado", got == (1, 0) && msg == "", got + " " + msg);

        check("Instalar: o aviso do que ficou de fora já não fala de ficheiros em uso",
            Read("src", "Program.cs").Contains("\"Left out {0} from the settings folder (links, or files kept online by OneDrive).\"") && !Read("src", "Program.cs").Contains("or in use)."), "");
    }

    /// <summary>Lê o primeiro bloco e depois falha com um erro de leitura do disco (CRC, 23), que não é "em uso".</summary>
    sealed class LeituraQueFalha(int bytes) : MemoryStream(new byte[bytes])
    {
        int _lidas;
        public override int Read(byte[] buffer, int offset, int count) =>
            ++_lidas > 1 ? throw new IOException("Data error (cyclic redundancy check).", unchecked((int)0x80070017)) : base.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => ++_lidas > 1 ? throw new IOException("Data error (cyclic redundancy check).", unchecked((int)0x80070017)) : base.Read(buffer);
    }

    static void CopiaCortada(Action<string, bool, string> check, string tmp)
    {
        // Um erro de leitura a meio da cópia: o ficheiro fica de fora sem deixar no destino os bytes já escritos (a pasta é promovida)
        var dir = Path.Combine(tmp, "cortada");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, "accounts.json");
        bool? r;
        using (var src = new LeituraQueFalha(300_000)) r = Installer.CopyTo(src, dest);
        check("Instalar: uma leitura que falha a meio deixa o ficheiro de fora sem um pedaço dele no destino",
            r == false && !File.Exists(dest) && Directory.GetFiles(dir).Length == 0, $"{r} {string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName))}");
        var whole = Path.Combine(dir, "servers.json");
        using (var src = new MemoryStream(new byte[300_000])) r = Installer.CopyTo(src, whole);
        check("Instalar: uma cópia inteira fica com o nome certo e o tamanho todo", r == true && new FileInfo(whole).Length == 300_000 && Directory.GetFiles(dir).Length == 1,
            string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName)));
    }

    static void Atalhos(Action<string, bool, string> check, string tmp)
    {
        var oldExe = Path.Combine(tmp, "antiga", AppIds.LegacyExeName);
        var newExe = Path.Combine(tmp, "nova", AppIds.ExeName);
        Directory.CreateDirectory(Path.GetDirectoryName(oldExe)!);
        Directory.CreateDirectory(Path.GetDirectoryName(newExe)!);
        File.WriteAllBytes(oldExe, [0]);
        File.WriteAllBytes(newExe, [0]);
        var menu = Path.Combine(tmp, "menu");
        var top = Path.Combine(menu, "Pickroute.lnk");
        var startup = Path.Combine(menu, "Startup", "Pickroute.lnk");
        var deep = Path.Combine(menu, "Jogos", "Rede", "Pickroute.lnk");
        Shortcuts.Make(top, oldExe);
        Shortcuts.Make(startup, oldExe, AppIds.Args.Tray, 7);   // SW_SHOWMINNOACTIVE
        Shortcuts.Make(deep, oldExe);
        var desk = Path.Combine(tmp, "ambiente");
        var deskDeep = Path.Combine(desk, "Pasta", "Pickroute.lnk");
        Shortcuts.Make(deskDeep, oldExe);

        var lines = new List<string>();
        var ok = Relocate.MoveLinks(oldExe, newExe, [menu, desk], lines.Add, withSubfolders: [menu]);
        check("Mudar de pasta: os atalhos nas subpastas do menu Iniciar abrem o exe novo",
            ok && new[] { top, startup, deep }.All(l => Shortcuts.SameFile(Shortcuts.Target(l), newExe)), string.Join(" | ", lines));
        var (args, show) = Shortcuts.Extras(startup);
        check("Mudar de pasta: o atalho mudado guarda o --tray e o estado da janela", args == AppIds.Args.Tray && show == 7, $"{args} {show}");
        var (topArgs, _) = Shortcuts.Extras(top);
        check("Mudar de pasta: um atalho sem argumentos continua sem eles", string.IsNullOrEmpty(topArgs), topArgs ?? "");
        check("Mudar de pasta: as subpastas do ambiente de trabalho não são percorridas",
            Shortcuts.SameFile(Shortcuts.Target(deskDeep), oldExe), Shortcuts.Target(deskDeep) ?? "");
        check("Mudar de pasta: por defeito percorre as subpastas das duas pastas do menu Iniciar",
            Relocate.StartMenuFolders().Count == 2 && Relocate.LinkFolders().Take(2).SequenceEqual(Relocate.StartMenuFolders())
            && Relocate.StartMenuFolders().Contains(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)), "");
    }

    static void PastaDeDados(Action<string, bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-legado-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string from = Path.Combine(root, "Downloads"), target = Path.Combine(root, "Program Files", "Pickroute"),
                legacy = Path.Combine(root, "Program Files", "CS2 IP Changer");
            Directory.CreateDirectory(Path.Combine(from, AppIds.DataFolder));
            Directory.CreateDirectory(Path.Combine(legacy, AppIds.DataFolder));
            var got = SRT.Program.LegacyDataFor(from, target, legacy);
            var text = SRT.Program.InstallText(from, target, false, null, "1.2.0", legacyData: got);
            check("Install: com duas cópias, diz que ficam as definições da cópia instalada na pasta antiga",
                got == legacy && Installer.LegacyDataWins(target, legacy) && text.Contains(legacy)
                && !text.Contains(Loc.T("copies your settings folder (SRT_Dados) too if there is one there,")), text);
            check("Install: com o aviso de proteção ligada, a mesma promessa", SRT.Program.InstallText(from, target, false, null, "1.2.0", true, got).Contains(legacy), "");
            Directory.CreateDirectory(Path.Combine(target, AppIds.DataFolder));
            check("Install: com SRT_Dados na pasta de instalação, a pasta antiga não conta", SRT.Program.LegacyDataFor(from, target, legacy) == null, "");
            check("Install: sem SRT_Dados ao lado do exe, nada a dizer da pasta antiga",
                SRT.Program.LegacyDataFor(Path.Combine(root, "vazia"), Path.Combine(root, "outra"), legacy) == null, "");
            check("Install: só uma instalação na pasta de sempre pode ficar com a pasta antiga",
                Installer.LegacyFor(Installer.Target) == AppIds.LegacyInstallDir && Installer.LegacyFor(@"D:\Program Files\Pickroute") == null, "");
            check("Install: a janela passa a pasta antiga ao texto",
                Body(Read("src", "Program.cs"), "internal static NoticeWindow InstallWindow(").Contains("LegacyDataFor(from, target, Installer.LegacyFor(target))"), "");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    static void PrimeiroPasso(Action<string, bool, string> check)
    {
        var setup = Read("src", "Views", "SetupWindow.cs");
        check("Instalador: o primeiro passo diz que nada se instala antes do Install, não que nada foi copiado",
            setup.Contains("Loc.T(\"Nothing is installed until you click Install.\")") && !setup.Contains("\"Nothing is copied until you click Install.\""), "");
    }

    static void PorAssinar(Action<string, bool, string> check)
    {
        string A(string tag, string name) => $$"""{"name":"{{name}}","size":5,"browser_download_url":"https://github.com/Sepd0x/pickroute/releases/download/{{tag}}/{{name}}"}""";
        string Trio(string tag) => string.Join(",", A(tag, "Pickroute.exe"), A(tag, "Pickroute.exe.sha256"), A(tag, "Pickroute.exe.sha256.sig"));
        string R(string tag, string assets) => $$"""{"tag_name":"{{tag}}","prerelease":false,"html_url":"https://github.com/Sepd0x/pickroute/releases/tag/{{tag}}","assets":[{{assets}}]}""";

        var list = "[" + R("v1.2.1", A("v1.2.1", "Pickroute.exe")) + "," + R("v1.2.0", Trio("v1.2.0")) + "]";
        var p = Updater.PickLatest(list);
        check("Atualizações: com uma mais nova por assinar, oferece a assinada e diz qual está por assinar",
            p is { Version: "1.2.0", Pending: "1.2.1" } && p.SigUrl != null, $"{p?.Version} {p?.Pending}");
        var signed = Updater.PickLatest("[" + R("v1.2.1", Trio("v1.2.1")) + "," + R("v1.2.0", Trio("v1.2.0")) + "]");
        check("Atualizações: com a mais nova assinada, nada por assinar", signed is { Version: "1.2.1", Pending: null }, $"{signed?.Version} {signed?.Pending}");

        var at = new DateTime(2026, 12, 6, 15, 0, 0);
        var says = MainWindow.CheckNowSays(new MainWindow.UpdateCheckResult(MainWindow.UpdateOutcome.Latest) { Pending = "1.2.1" }, at, "1.2.0", false, "1.2.0");
        check("Check now: com uma mais nova por assinar não diz que é a mais recente",
            says == Loc.F("Version {0} is on GitHub but isn't signed yet, so it can't be installed. You have {1}. Checked {2}.", "1.2.1", "1.2.0", Fmt.When(at)), says);
        var latest = MainWindow.CheckNowSays(new MainWindow.UpdateCheckResult(MainWindow.UpdateOutcome.Latest), at, "1.2.0", false, "1.2.0");
        check("Check now: sem nada por assinar continua a dizer que é a mais recente",
            latest == Loc.F("You have the latest version ({0}). Checked {1}.", "1.2.0", Fmt.When(at)), latest);
        var older = MainWindow.CheckNowSays(new MainWindow.UpdateCheckResult(MainWindow.UpdateOutcome.Latest) { Pending = "1.1.9" }, at, "1.2.0", false, "1.2.0");
        check("Check now: uma por assinar mais velha do que esta não conta", older == latest, older);

        var toast = MainWindow.NothingToInstallSays(p, "1.2.0");
        check("Update: com uma mais nova por assinar diz qual e que ainda não se instala", toast.Contains("1.2.1") && toast != Loc.T("You already have the latest version."), toast);
        check("Update: sem nada por assinar diz que já tem a mais recente",
            MainWindow.NothingToInstallSays(signed with { Version = "1.2.0" }, "1.2.0") == Loc.T("You already have the latest version.")
            && MainWindow.NothingToInstallSays(null, "1.2.0") == Loc.T("You already have the latest version."), "");
        var check1 = Body(Read("src", "Views", "MainWindow.Update.cs"), "async Task<UpdateCheckResult> CheckForUpdates(");
        check("Check now: a procura guarda a versão por assinar", check1.Contains("outcome = new(UpdateOutcome.Latest) { Pending = r.Pending }"), "");
    }

    static void ForaDaJanela(Action<string, bool, string> check)
    {
        var click = Body(Read("src", "Views", "MainWindow.Update.cs"), "async void Update_Click(");
        check("Atualizar: o Install (duas leituras do exe para o SHA-256) corre fora da thread da janela",
            click.Contains("await Task.Run(() => Updater.Install(sha, () => Dispatcher.Invoke(() => LeaveForNew(PrepareExitForUpdate)), t => Dispatcher.Invoke(() => ProgressText.Text = t)"), "");
        var download = Body(Read("src", "Core", "Updater.cs"), "static async Task<string> DownloadNow(");
        check("Atualizar: o SHA-256 do download também se calcula fora da thread da janela",
            download.Contains("await Task.Run(() => Sha256Of(part), ct)") && !download.Contains("var have = Sha256Of(part);"), "");
    }
}
