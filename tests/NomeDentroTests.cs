using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SRT.Core;

// O nome Pickroute também por dentro: o exe, a pasta de instalação, a pasta da ProgramData, a tarefa, a entrada das Aplicações
// instaladas e o User-Agent. Uma cópia instalada na pasta antiga muda-se sozinha (src/Core/Relocate.cs). Tudo em pastas temporárias,
// com a chave de registo debaixo de HKCU\Software\SRT-Test-... e o Agendador de tarefas em memória: nada disto pede admin.
// Os testes dos nomes (Nomes) falham na 1.1.1; os da mudança usam a API nova.
static class NomeDentroTests
{
    public delegate void Chk(string name, bool ok, string detail = "");

    public static async Task Run(Action<string, bool, string> report)
    {
        Chk check = (n, ok, d) => report(n, ok, d);
        Nomes(check);
        NomesQueFicam(check);
        NomeAntigoSoNoAppIds(check);
        QuandoCorre(check);
        CopiaEMove(check);
        VersaoMaisNovaFica(check);
        DadosNasDuas(check);
        FicheiroPreso(check);
        LigacaoRecusada(check);
        DesfazTudo(check);
        VersaoMaisVelhaVolta(check);
        AdotaOsDados(check);
        InstallDeDownloads(check);
        ChaveAntiga(check);
        await Tarefa(check);
        Atalhos(check);
        await PastaAntiga(check);
        await RemoveETiraAsDuas(check);
        await PontaAPonta(check);
        await ExtraidaEmUso(check);
        await AdbDePastaAlheia(check);
        await CorteAMeio(check);
    }

    public static void Nomes(Chk check)
    {
        var root = Root();
        check("Nome: o exe é Pickroute.exe", AppIds.Name == "Pickroute" && AppIds.ExeName == "Pickroute.exe", AppIds.ExeName);
        check("Nome: a pasta de instalação é Program Files\\Pickroute", AppIds.InstallDir.EndsWith(@"\Pickroute"), AppIds.InstallDir);
        check("Nome: a pasta da ProgramData é ProgramData\\Pickroute", AppIds.ProgramDataDir.EndsWith(@"\Pickroute"), AppIds.ProgramDataDir);
        check("Nome: a tarefa de arranque chama-se Pickroute", Autostart.TaskName == "Pickroute", Autostart.TaskName);
        check("Nome: a entrada das Aplicações instaladas é ...\\Uninstall\\Pickroute", Installer.UninstallKey == @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pickroute", Installer.UninstallKey);
        check("Nome: o User-Agent é Pickroute/0.1", AppIds.UserAgent == "Pickroute/0.1", AppIds.UserAgent);
        var csproj = root == null ? "" : File.ReadAllText(Path.Combine(root, "src", "ServerRouteTool.csproj"));
        check("Nome: o csproj faz Pickroute.exe e Pickroute-Recording.exe",
            csproj.Contains("<AssemblyName>Pickroute</AssemblyName>") && csproj.Contains("<AssemblyName>Pickroute-Recording</AssemblyName>") && !csproj.Contains("CS2IPChanger"));
        var release = root == null ? "" : File.ReadAllText(Path.Combine(root, ".github", "workflows", "release.yml"));
        check("Nome: o release.yml já não muda o nome do exe", release.Contains("out/Pickroute.exe") && !release.Contains("Move-Item out/CS2IPChanger.exe"));
        var restore = root == null ? "" : File.ReadAllText(Path.Combine(root, "tools", "restore.cmd"));
        check("Nome: o restore.cmd apaga as duas tarefas (Pickroute e a das cópias antigas)",
            restore.Contains("/Delete /TN \"Pickroute\"") && restore.Contains("/Delete /TN \"CS2 IP Changer\""));
        check("Nome: o zip de diagnóstico chama-se Pickroute-diagnostics",
            root != null && File.ReadAllText(Path.Combine(root, "src", "Core", "Report.cs")).Contains("{AppIds.Name}-diagnostics-"));
    }

    // O que fica com o nome antigo de propósito: o que uma cópia antiga, um ficheiro guardado ou uma release já usam
    static void NomesQueFicam(Chk check)
    {
        check("Fica: o cadeado de instância única é o das cópias antigas (as duas veem-se)", AppIds.InstanceLock == @"Global\CS2IPChanger.Instance"
            && AppIds.ShowEvent == @"Local\CS2IPChanger.Show" && AppIds.UninstallEvent == @"Local\CS2IPChanger.Uninstall");
        var msg = System.Text.Encoding.UTF8.GetString(Updater.SignedMessage("v1.2.3", "abc"u8.ToArray()));
        check("Fica: a mensagem assinada da release começa como as cópias instaladas a conferem", msg == "CS2IPChanger 1.2.3\nabc", msg);
        check("Fica: as entropias dos segredos guardados", AppIds.SecretPrefix == "CS2IPChanger");
        check("Fica: o servidor das estatísticas", Updater.WorkerBase == "https://stats.cs2ipchanger.workers.dev"
            && File.ReadAllText(Path.Combine(Root()!, "src", "Core", "Telemetry.cs")).Contains("\"https://stats.cs2ipchanger.workers.dev/v1\""));
        check("Atualizações: lê as releases com Pickroute.exe e as antigas com CS2IPChanger.exe",
            Updater.AssetNames.SequenceEqual(new[] { "Pickroute.exe", "CS2IPChanger.exe" }), string.Join(",", Updater.AssetNames));
        check("Atualizações: o repo é Sepd0x/pickroute e o nome antigo ainda conta", Updater.Repo == "Sepd0x/pickroute"
            && Updater.IsRepoUrl("https://github.com/Sepd0x/cs2-ip-changer/releases/download/v1.0.0/x", "/releases/download/"), Updater.Repo);
        check("Processos: a cópia nova encontra uma aberta com o nome antigo", AppIds.ProcessNames("Pickroute").SequenceEqual(new[] { "Pickroute", "CS2IPChanger" }));
    }

    // O nome antigo não se vê: nem nas traduções, nem no XAML (fora de comentários), nem nos docs e no site. O código (só o
    // AppIds.cs, e a lista do que fica de propósito) é visto pela guarda tests/RepoPublicoTests.cs.
    static void NomeAntigoSoNoAppIds(Chk check)
    {
        var root = Root();
        if (root == null) { check("Nome antigo: repo encontrado", false, ""); return; }
        var src = Path.Combine(root, "src");
        var old = new Regex("CS2IPChanger|CS2 IP Changer");
        var lang = Directory.GetFiles(Path.Combine(src, "Lang"), "*.json").Where(f => old.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
        check("Nome antigo: nenhuma tradução o mostra", lang.Count == 0, string.Join(", ", lang));
        var xaml = Directory.GetFiles(src, "*.xaml").Where(f => old.IsMatch(Regex.Replace(File.ReadAllText(f), "<!--.*?-->", "", RegexOptions.Singleline))).Select(Path.GetFileName).ToList();
        check("Nome antigo: nenhum texto do XAML o mostra", xaml.Count == 0, string.Join(", ", xaml));

        // O README, a ajuda do GitHub, os docs e o site dizem Pickroute; ficam o JSON-LD (alternateName) e o llms.txt, para as
        // máquinas, as notas de versões antigas e o CHANGELOG (história), o DESIGN.md (diz a regra) e o RELEASING.md (as releases antigas)
        var docs = new[] { "README.md" }
            .Concat(Directory.GetFiles(Path.Combine(root, ".github"), "*.md", SearchOption.TopDirectoryOnly).Select(f => Path.GetRelativePath(root, f)))
            .Concat(Directory.GetFiles(Path.Combine(root, ".github", "ISSUE_TEMPLATE")).Select(f => Path.GetRelativePath(root, f)))
            .Concat(Directory.GetFiles(Path.Combine(root, "docs"), "*.md").Select(f => Path.GetRelativePath(root, f))
                .Where(f => !Path.GetFileName(f).StartsWith("release-") && Path.GetFileName(f) is not ("DESIGN.md" or "RELEASING.md")))
            .Concat(Directory.GetFiles(Path.Combine(root, "site"), "*.html", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)));
        var ld = new Regex("<script type=\"application/ld\\+json\">.*?</script>", RegexOptions.Singleline);
        var left = docs.Where(f => old.IsMatch(ld.Replace(File.ReadAllText(Path.Combine(root, f)), ""))).ToList();
        check("Nome antigo: o README, os docs e o site dizem Pickroute (fora do JSON-LD e do llms.txt)", left.Count == 0, string.Join(", ", left));
    }

    static void QuandoCorre(Chk check)
    {
        check("Mudança: corre como admin, no exe único, ao abrir, com --tray e depois de uma atualização",
            Relocate.Runs([], true, true) && Relocate.Runs(["--tray"], true, true) && Relocate.Runs(["--updated", "--on"], true, true));
        check("Mudança: nunca com --restore, --uninstall, --demo, sem admin nem na build de desenvolvimento",
            !Relocate.Runs(["--RESTORE"], true, true) && !Relocate.Runs(["--uninstall"], true, true) && !Relocate.Runs(["--demo"], true, true)
            && !Relocate.Runs([], false, true) && !Relocate.Runs([], true, false));
        var p = Relocate.Real;
        check("Mudança: as pastas reais são as duas de Program Files e as duas da ProgramData",
            p.OldDir.EndsWith(@"\CS2 IP Changer") && p.NewDir.EndsWith(@"\Pickroute") && p.OldProgramData.EndsWith(@"\CS2IPChanger") && p.NewProgramData.EndsWith(@"\Pickroute")
            && Relocate.LegacyExe(p).EndsWith(@"\CS2 IP Changer\CS2IPChanger.exe") && Relocate.NewExe(p).EndsWith(@"\Pickroute\Pickroute.exe"));
        check("Mudança: Remove e o Uninstall do Windows contam as duas pastas como instaladas",
            Installer.IsInstalled(Path.Combine(p.OldDir, "CS2IPChanger.exe")) && Installer.IsInstalled(Path.Combine(p.NewDir, "Pickroute.exe"))
            && !Installer.IsInstalled(Path.Combine(Path.GetTempPath(), "Pickroute.exe")));
    }

    // Passo 1: a cópia da pasta antiga copia o exe (o mesmo ficheiro) e move o SRT_Dados, com o owned.json
    static void CopiaEMove(Chk check)
    {
        using var t = new Tree();
        Relocate.Moved m;
        using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
        check("Passo 1: o exe fica na pasta nova, igual byte a byte", m.CopiedExe && Same(t.OldExe, Relocate.NewExe(t.P)), m.Exe);
        check("Passo 1: o SRT_Dados mudou-se inteiro, com o owned.json", m.MovedData && !Relocate.HasData(t.P.OldDir)
            && File.ReadAllText(Path.Combine(t.P.NewDir, "SRT_Dados", "settings.json")) == Tree.Settings
            && File.Exists(Path.Combine(t.P.NewDir, "SRT_Dados", "owned.json")) && File.Exists(Path.Combine(t.P.NewDir, "SRT_Dados", "configs", "a.cfg")));
        check("Passo 1: o exe antigo fica (reencaminha até ao fim)", File.Exists(t.OldExe));
        check("Passo 1: a cópia e a mudança têm cada uma a sua linha para o Log", m.Lines.Count == 2 && m.Lines[0].StartsWith("Copied ") && m.Lines[1].StartsWith("Moved "), string.Join(" | ", m.Lines));
    }

    // Uma versão igual ou mais nova já na pasta nova fica como está
    static void VersaoMaisNovaFica(Chk check)
    {
        using var t = new Tree();
        Directory.CreateDirectory(t.P.NewDir);
        File.Copy(typeof(AppIds).Assembly.Location, Relocate.NewExe(t.P));   // o Pickroute.dll desta build, com a versão do csproj
        var before = File.ReadAllBytes(Relocate.NewExe(t.P));
        Relocate.Moved m;
        using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "0.1.0", t.P, LinkOnly);
        check("Passo 1: uma versão mais nova na pasta nova não é substituída", !m.CopiedExe && File.ReadAllBytes(Relocate.NewExe(t.P)).SequenceEqual(before) && m.MovedData);
    }

    // As duas pastas com SRT_Dados: fica o da nova, o da antiga não se toca (e a pasta antiga nunca se apaga com ele lá)
    static void DadosNasDuas(Chk check)
    {
        using var t = new Tree();
        Directory.CreateDirectory(Path.Combine(t.P.NewDir, "SRT_Dados"));
        File.WriteAllText(Path.Combine(t.P.NewDir, "SRT_Dados", "settings.json"), "{\"novo\":1}");
        Relocate.Moved m;
        using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
        check("Passo 1: com dados nas duas, fica cada um onde estava", !m.MovedData
            && File.ReadAllText(Path.Combine(t.P.NewDir, "SRT_Dados", "settings.json")) == "{\"novo\":1}"
            && File.ReadAllText(Path.Combine(t.P.OldDir, "SRT_Dados", "settings.json")) == Tree.Settings && m.Lines.Any(l => l.Contains("stay where they are")), string.Join(" | ", m.Lines));
    }

    // Um ficheiro preso (a cópia antiga a fechar): espera e move; preso de vez, nada muda e o exe copiado sai
    static void FicheiroPreso(Chk check)
    {
        using (var t = new Tree())
        {
            var held = new FileStream(Path.Combine(t.P.OldDir, "SRT_Dados", "log.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            var release = Task.Run(async () => { await Task.Delay(700); held.Dispose(); });
            var sw = Stopwatch.StartNew();
            Relocate.Moved m;
            using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly, TimeSpan.FromSeconds(10));
            release.Wait();
            check("Passo 1: espera pelo ficheiro preso e depois move", m.MovedData && sw.ElapsedMilliseconds >= 500 && !Relocate.HasData(t.P.OldDir), sw.ElapsedMilliseconds + " ms");
        }
        using (var t = new Tree())
        {
            using var held = new FileStream(Path.Combine(t.P.OldDir, "SRT_Dados", "log.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            Exception err = null;
            try { using var self = File.OpenRead(t.OldExe); Relocate.Move(self, "1.1.2", t.P, LinkOnly, TimeSpan.FromMilliseconds(600)); }
            catch (Exception ex) { err = ex; }
            check("Passo 1: preso de vez, falha sem deixar nada feito", err != null && Relocate.HasData(t.P.OldDir) && !Relocate.HasData(t.P.NewDir)
                && !File.Exists(Relocate.NewExe(t.P)), err?.Message ?? "não falhou");
        }
    }

    // Um SRT_Dados antigo que é uma ligação (junction) é recusado
    static void LigacaoRecusada(Chk check)
    {
        using var t = new Tree();
        var real = Path.Combine(t.Root, "outro");
        Directory.Move(Path.Combine(t.P.OldDir, "SRT_Dados"), real);
        var made = Junction(Path.Combine(t.P.OldDir, "SRT_Dados"), real);
        Exception err = null;
        try { using var self = File.OpenRead(t.OldExe); Relocate.Move(self, "1.1.2", t.P, LinkOnly); }
        catch (Exception ex) { err = ex; }
        check("Passo 1: um SRT_Dados que é uma ligação é recusado e nada fica feito",
            made && err != null && !File.Exists(Relocate.NewExe(t.P)) && !Relocate.HasData(t.P.NewDir) && File.Exists(Path.Combine(real, "settings.json")), err?.Message ?? "não falhou");
    }

    // O exe novo não arrancou: tudo volta para trás
    static void DesfazTudo(Chk check)
    {
        using var t = new Tree();
        Relocate.Moved m;
        using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
        Relocate.Undo(m, t.P);
        check("Passo 1 desfeito: o SRT_Dados volta à pasta antiga e o exe copiado sai",
            Relocate.HasData(t.P.OldDir) && !Relocate.HasData(t.P.NewDir) && !File.Exists(Relocate.NewExe(t.P)) && File.Exists(t.OldExe)
            && File.ReadAllText(Path.Combine(t.P.OldDir, "SRT_Dados", "settings.json")) == Tree.Settings);
    }

    // Uma versão mais velha já na pasta nova: fica de lado (Pickroute.exe.old) até a cópia nova arrancar; se a mudança falhar a meio
    // (na cópia do exe, a mover os dados ou ao arrancar), volta ao seu nome, e a pasta nova nunca fica sem exe
    static void VersaoMaisVelhaVolta(Chk check)
    {
        var velho = Enumerable.Range(0, 5_000).Select(i => (byte)(i * 3)).ToArray();
        Tree Com()
        {
            var t = new Tree();
            Directory.CreateDirectory(t.P.NewDir);
            File.WriteAllBytes(Relocate.NewExe(t.P), velho);
            return t;
        }
        bool SoOVelho(Tree t) => File.Exists(Relocate.NewExe(t.P)) && File.ReadAllBytes(Relocate.NewExe(t.P)).SequenceEqual(velho)
            && !File.Exists(Relocate.NewExe(t.P) + AppIds.OldSuffix);

        using (var t = Com())
        {
            Relocate.Moved m;
            using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
            check("Mudança: a versão mais velha fica de lado como .old e a nova entra no lugar",
                m.CopiedExe && m.Kept == Relocate.NewExe(t.P) + AppIds.OldSuffix && Same(t.OldExe, Relocate.NewExe(t.P))
                && File.ReadAllBytes(m.Kept).SequenceEqual(velho), m.Kept ?? "sem .old");
            Relocate.Undo(m, t.P);
            check("Mudança: desfeita (a cópia nova não arrancou), a versão mais velha volta ao seu nome", SoOVelho(t) && Relocate.HasData(t.P.OldDir));
        }
        using (var t = Com())
        {
            using var held = new FileStream(Path.Combine(t.P.OldDir, "SRT_Dados", "log.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            Exception err = null;
            try { using var self = File.OpenRead(t.OldExe); Relocate.Move(self, "1.1.2", t.P, LinkOnly, TimeSpan.FromMilliseconds(600)); }
            catch (Exception ex) { err = ex; }
            check("Mudança: mover os dados falha a meio e a versão mais velha volta ao seu nome (nunca sem exe)",
                err != null && SoOVelho(t) && Relocate.HasData(t.P.OldDir) && !Relocate.HasData(t.P.NewDir), err?.Message ?? "não falhou");
        }
        using (var t = Com())
        {
            Exception err = null;
            // Um exe que não se consegue ler: a cópia falha depois de a versão mais velha ter ido para o lado
            try { using var self = new FileStream(Path.Combine(t.Root, "so-escrita.bin"), FileMode.Create, FileAccess.Write); Relocate.Move(self, "1.1.2", t.P, LinkOnly); }
            catch (Exception ex) { err = ex; }
            check("Mudança: a cópia do exe falha a meio e a versão mais velha volta ao seu nome", err != null && SoOVelho(t) && Relocate.HasData(t.P.OldDir), err?.Message ?? "não falhou");
        }
        var upd = File.ReadAllText(Path.Combine(Root()!, "src", "Core", "Updater.cs"));
        var win = File.ReadAllText(Path.Combine(Root()!, "src", "Views", "MainWindow.Update.cs"));
        check("Mudança: o .old que ficou de lado sai quando a cópia nova arranca (o mesmo .old de uma atualização)",
            upd.Contains("static string OldExe => Environment.ProcessPath + AppIds.OldSuffix;")
            && win.IndexOf("_ = Updater.CleanupOld();", StringComparison.Ordinal) is var at and > 0
            && at < win.IndexOf("if (!_justUpdated) return;", StringComparison.Ordinal), "");
    }

    // Passo 2: o exe novo arrancou primeiro com os dados ainda na pasta antiga
    static void AdotaOsDados(Chk check)
    {
        using var t = new Tree();
        Directory.CreateDirectory(t.P.NewDir);
        File.Copy(t.OldExe, Relocate.NewExe(t.P));
        var should = Relocate.ShouldAdopt(t.P.NewDir, t.P);
        var moved = Relocate.Adopt(t.P, LinkOnly);
        var note = Relocate.TakeNote(t.P);
        check("Passo 2: a cópia nova sem SRT_Dados leva o da pasta antiga antes de o ler", should && moved && !Relocate.HasData(t.P.OldDir)
            && File.ReadAllText(Path.Combine(t.P.NewDir, "SRT_Dados", "settings.json")) == Tree.Settings);
        check("Passo 2: a linha do Log fica para o passo 3 e a nota sai", note.Count == 1 && note[0].StartsWith("Moved ")
            && !File.Exists(Path.Combine(t.P.NewDir, "SRT_Dados", Relocate.NoteFile)), string.Join(" | ", note));
        check("Passo 2: com dados na pasta nova não corre", !Relocate.ShouldAdopt(t.P.NewDir, t.P));
    }

    // Install de Downloads com uma instalação antiga: os dados que valem são os da instalação antiga
    static void InstallDeDownloads(Chk check)
    {
        using var t = new Tree();
        check("Install: com uma instalação antiga com dados, os de Downloads não se copiam", Installer.LegacyDataWins(t.P.NewDir, t.P.OldDir));
        Directory.CreateDirectory(Path.Combine(t.P.NewDir, "SRT_Dados"));
        check("Install: com dados já na pasta nova, segue como antes", !Installer.LegacyDataWins(t.P.NewDir, t.P.OldDir) && !Installer.LegacyDataWins(t.P.NewDir, null));
    }

    // A entrada antiga das Aplicações instaladas só sai se for da app (a pasta antiga ou a nova) e depois de a nova estar escrita
    static void ChaveAntiga(Chk check)
    {
        using var t = new Tree();
        var lines = new List<string>();
        t.LegacyKey(t.P.OldDir);
        var a = Relocate.DropLegacyKey(t.P, t.Reg, lines.Add);
        check("Chave: a entrada antiga da pasta antiga sai", a && t.Reg.OpenSubKey(Installer.LegacyUninstallKey) == null, string.Join(" | ", lines));
        t.LegacyKey(@"C:\Outro programa");
        var b = Relocate.DropLegacyKey(t.P, t.Reg, lines.Add);
        check("Chave: uma entrada com esse nome para outra pasta fica", b && t.Reg.OpenSubKey(Installer.LegacyUninstallKey) != null);
    }

    static async Task Tarefa(Chk check)
    {
        const string Sid = "S-1-5-21-1000000000-2000000000-3000000000-1001";
        using (var t = new Tree())
        {
            var s = new Scheduler();
            s.Tasks[Autostart.LegacyTaskName] = Autostart.TaskXml(t.OldExe, Sid);
            var ok = await Relocate.MoveTask(t.P, t.Hooks(s), _ => { });
            check("Tarefa: a antiga é feita de novo como Pickroute, para o exe novo e o mesmo utilizador, e só depois apagada",
                ok && s.Tasks.TryGetValue(Autostart.TaskName, out var x) && Shortcuts.SameFile(Autostart.CommandIn(x), Relocate.NewExe(t.P))
                && Relocate.SidIn(x) == Sid && !s.Tasks.ContainsKey(Autostart.LegacyTaskName) && s.Order.IndexOf("make") < s.Order.IndexOf("delete " + Autostart.LegacyTaskName), string.Join(", ", s.Order));
        }
        using (var t = new Tree())
        {
            var s = new Scheduler();
            s.Tasks[Autostart.LegacyTaskName] = Autostart.TaskXml(@"C:\Outro\outro.exe", Sid);
            var ok = await Relocate.MoveTask(t.P, t.Hooks(s), _ => { });
            check("Tarefa: com esse nome mas para outro programa, fica como está", ok && s.Tasks.ContainsKey(Autostart.LegacyTaskName) && !s.Tasks.ContainsKey(Autostart.TaskName));
        }
        using (var t = new Tree())
        {
            var s = new Scheduler();
            s.Tasks[Autostart.LegacyTaskName] = Autostart.TaskXml(t.OldExe, Sid).Replace("<Enabled>true</Enabled>", "<Enabled>false</Enabled>");
            var ok = await Relocate.MoveTask(t.P, t.Hooks(s), _ => { });
            check("Tarefa: desligada no Agendador, só é apagada (não volta ligada)", ok && !s.Tasks.ContainsKey(Autostart.LegacyTaskName) && !s.Tasks.ContainsKey(Autostart.TaskName));
        }
        using (var t = new Tree())
        {
            var s = new Scheduler { MakeFails = true };
            s.Tasks[Autostart.LegacyTaskName] = Autostart.TaskXml(t.OldExe, Sid);
            var ok = await Relocate.MoveTask(t.P, t.Hooks(s), _ => { });
            check("Tarefa: se a nova não se faz, a antiga fica (e a pasta antiga também)", !ok && s.Tasks.ContainsKey(Autostart.LegacyTaskName));
        }
        using (var t = new Tree())
        {
            var ok = await Relocate.MoveTask(t.P, t.Hooks(new Scheduler()), _ => { });
            check("Tarefa: sem tarefa antiga, não há nada a fazer", ok);
        }
    }

    static void Atalhos(Chk check)
    {
        using var t = new Tree();
        var other = Path.Combine(t.Root, "outro.exe");
        File.WriteAllBytes(other, [0]);
        Directory.CreateDirectory(t.P.NewDir);
        File.Copy(t.OldExe, Relocate.NewExe(t.P));
        var mine = Path.Combine(t.Links, "Pickroute.lnk");
        var pinned = Path.Combine(t.Links, "CS2IPChanger.lnk");
        var theirs = Path.Combine(t.Links, "Outro.lnk");
        Shortcuts.Make(mine, t.OldExe);
        Shortcuts.Make(pinned, t.OldExe);
        Shortcuts.Make(theirs, other);
        var lines = new List<string>();
        var ok = Relocate.MoveLinks(t.OldExe, Relocate.NewExe(t.P), [t.Links], lines.Add);
        check("Atalhos: os que abriam o exe antigo abrem o novo, com o mesmo nome", ok && Shortcuts.SameFile(Shortcuts.Target(mine), Relocate.NewExe(t.P))
            && Shortcuts.SameFile(Shortcuts.Target(pinned), Relocate.NewExe(t.P)), string.Join(" | ", lines));
        check("Atalhos: os de outros programas não se tocam", Shortcuts.SameFile(Shortcuts.Target(theirs), other));
    }

    static async Task PastaAntiga(Chk check)
    {
        using (var t = new Tree())
        {
            var gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), _ => { });
            check("Pasta antiga: com SRT_Dados, fica inteira", !gone && File.Exists(t.OldExe) && Relocate.HasData(t.P.OldDir));
        }
        using (var t = new Tree())
        {
            Directory.Delete(Path.Combine(t.P.OldDir, "SRT_Dados"), true);
            File.WriteAllText(Path.Combine(t.P.OldDir, "CS2IPChanger.exe.old"), "x");
            File.WriteAllText(Path.Combine(t.P.OldDir, "nota minha.txt"), "x");
            var gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), _ => { });
            check("Pasta antiga: só os ficheiros da app saem; um ficheiro de outro deixa a pasta", !gone && !File.Exists(t.OldExe)
                && !File.Exists(Path.Combine(t.P.OldDir, "CS2IPChanger.exe.old")) && File.Exists(Path.Combine(t.P.OldDir, "nota minha.txt")));
        }
        using (var t = new Tree())
        {
            Directory.Delete(Path.Combine(t.P.OldDir, "SRT_Dados"), true);
            var lines = new List<string>();
            var gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), lines.Add);
            check("Pasta antiga: sem mais nada, sai", gone && !Directory.Exists(t.P.OldDir) && lines.Any(l => l.StartsWith("Removed ")), string.Join(" | ", lines));
        }
    }

    // Remove e --restore apagam as duas tarefas
    static async Task RemoveETiraAsDuas(Chk check)
    {
        var s = new Scheduler();
        s.Tasks[Autostart.TaskName] = "<Task/>";
        s.Tasks[Autostart.LegacyTaskName] = "<Task/>";
        var was = Autostart.Schtasks;
        Autostart.Schtasks = s.Run;
        try
        {
            var why = await Autostart.TurnOff();
            check("Remove e --restore: as duas tarefas saem", why == null && s.Tasks.Count == 0, why ?? "");
        }
        finally { Autostart.Schtasks = was; }
    }

    // De ponta a ponta: uma 1.1.1 instalada (pasta, ProgramData, entrada, tarefa, atalho) atualiza-se para esta
    static async Task PontaAPonta(Chk check)
    {
        const string Sid = "S-1-5-21-1000000000-2000000000-3000000000-1001";
        using var t = new Tree();
        File.WriteAllText(Path.Combine(t.P.OldDir, "CS2IPChanger.exe.old"), "o 1.1.1 que se atualizou");
        ComoAdmin.Pasta(t.P.OldProgramData);   // a 1.1.1 fê-la só de admins (SafeDir)
        Directory.CreateDirectory(Path.Combine(t.P.OldProgramData, "adb"));
        Directory.CreateDirectory(Path.Combine(t.P.OldProgramData, "net", "CS2IPChanger", "x1"));
        File.WriteAllText(Path.Combine(t.P.OldProgramData, "adb", "adb.exe"), "x");
        File.WriteAllText(Path.Combine(t.P.OldProgramData, "net", "CS2IPChanger", "x1", "w.dll"), "x");
        t.LegacyKey(t.P.OldDir);
        var s = new Scheduler();
        s.Tasks[Autostart.LegacyTaskName] = Autostart.TaskXml(t.OldExe, Sid);
        var link = Path.Combine(t.Links, "Pickroute.lnk");
        Shortcuts.Make(link, t.OldExe);
        var stopped = new List<string>();
        var log = new List<string>();
        var order = new List<string>();

        // A cópia da pasta antiga (o exe novo que a atualização da 1.1.1 lá pôs) arranca: passo 1, e o Program arranca o novo
        Relocate.Moved m;
        using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
        Relocate.Note(t.P, m.Lines);
        // A cópia nova arranca: passo 2 não corre (os dados já lá estão), escreve a sua entrada e faz o passo 3
        var adopt = Relocate.ShouldAdopt(t.P.NewDir, t.P);
        var entry = Installer.KeepRegistered(Relocate.NewExe(t.P), "1.1.2", t.Reg, Installer.UninstallKey, t.P.NewDir);
        var f = await Relocate.Finish(t.P, Relocate.NewExe(t.P), entry == null, t.Hooks(s, a => { order.Add("stop"); stopped.Add(a); }, log.Add,
            d => { order.Add("check"); return Relocate.OldProgramDataUnsafe(d); }));

        string where;
        using (var k = t.Reg.OpenSubKey(Installer.UninstallKey)) where = k?.GetValue("InstallLocation") as string;
        check("1.1.1 para esta: o exe e o SRT_Dados estão na pasta nova, nada se perdeu", !adopt && Same(Relocate.NewExe(t.P), m.Exe)
            && File.ReadAllText(Path.Combine(t.P.NewDir, "SRT_Dados", "settings.json")) == Tree.Settings
            && File.ReadAllText(Path.Combine(t.P.NewDir, "SRT_Dados", "owned.json")) == Tree.Owned && File.Exists(Path.Combine(t.P.NewDir, "SRT_Dados", "configs", "a.cfg")));
        check("1.1.1 para esta: a entrada das Aplicações instaladas é a nova, a antiga saiu",
            f.Ran && f.Key && Installer.SameDir(where ?? "", t.P.NewDir) && t.Reg.OpenSubKey(Installer.LegacyUninstallKey) == null, where ?? "sem entrada");
        check("1.1.1 para esta: Start with Windows é a tarefa Pickroute para o exe novo; a antiga saiu", f.Task
            && s.Tasks.TryGetValue(Autostart.TaskName, out var x) && Shortcuts.SameFile(Autostart.CommandIn(x), Relocate.NewExe(t.P)) && !s.Tasks.ContainsKey(Autostart.LegacyTaskName));
        check("1.1.1 para esta: o atalho abre o exe novo", f.Links && Shortcuts.SameFile(Shortcuts.Target(link), Relocate.NewExe(t.P)));
        check("1.1.1 para esta: a ProgramData antiga saiu, vista primeiro e com o servidor do adb antigo parado antes de sair",
            f.ProgramData && !Directory.Exists(t.P.OldProgramData) && stopped.Count == 1 && stopped[0].EndsWith(@"adb\adb.exe")
            && order.SequenceEqual(["check", "stop"]), string.Join(",", order));
        check("1.1.1 para esta: a pasta antiga saiu", f.OldDir && !Directory.Exists(t.P.OldDir));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        check("1.1.1 para esta: cada passo tem a sua linha no Log, e nenhuma com a pasta do utilizador",
            log.Any(l => l.StartsWith("Moving to the new folder: Copied")) && log.Any(l => l.StartsWith("Moving to the new folder: Moved"))
            && log.Any(l => l.Contains("Installed apps")) && log.Any(l => l.Contains("Start with Windows now")) && log.Any(l => l.Contains("shortcut"))
            && log.Any(l => l.StartsWith("Removed " + t.P.OldProgramData)) && log.Any(l => l == "Removed " + t.P.OldDir + ".")
            && log.All(l => !t.Links.StartsWith(profile, StringComparison.OrdinalIgnoreCase) || !l.Contains(t.Links)), string.Join(" | ", log));
        var again = await Relocate.Finish(t.P, Relocate.NewExe(t.P), true, t.Hooks(s, stopped.Add, log.Add));
        check("1.1.1 para esta: o arranque seguinte já não tem nada a fazer", !again.Ran && s.Tasks.Count == 1 && stopped.Count == 1);
    }

    // Logo a seguir a uma atualização a cópia antiga ainda pode estar a fechar a partir da sua pasta extraída e carregar uma DLL
    // tarde: a ProgramData antiga sai pasta extraída a pasta extraída, inteira ou nada, como a limpeza das versões antigas (1.1.2)
    static async Task ExtraidaEmUso(Chk check)
    {
        using var t = new Tree();
        var v1 = Path.Combine(t.P.OldProgramData, "net", "CS2IPChanger", "x1");
        var v2 = Path.Combine(t.P.OldProgramData, "net", "CS2IPChanger", "x2");
        ComoAdmin.Pasta(t.P.OldProgramData);   // a 1.1.1 fê-la só de admins (SafeDir)
        Directory.CreateDirectory(v1);
        Directory.CreateDirectory(v2);
        foreach (var n in new[] { "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "wpfgfx_cor3.dll" }) File.WriteAllText(Path.Combine(v1, n), "x");
        File.WriteAllText(Path.Combine(v2, "wpfgfx_cor3.dll"), "x");
        using (var self = File.OpenRead(t.OldExe)) Relocate.Move(self, "1.1.2", t.P, LinkOnly);
        var log = new List<string>();
        Relocate.Finished f;
        // wpfgfx aberto como o carregador o abre (leitura, partilha de leitura e de apagar)
        using (new FileStream(Path.Combine(v1, "wpfgfx_cor3.dll"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            f = await Relocate.Finish(t.P, Relocate.NewExe(t.P), true, t.Hooks(new Scheduler(), null, log.Add));
        check("Pasta extraída em uso: a ProgramData antiga fica, e a pasta em uso não perde nenhuma DLL",
            !f.ProgramData && File.Exists(Path.Combine(v1, "D3DCompiler_47_cor3.dll")) && File.Exists(Path.Combine(v1, "PenImc_cor3.dll"))
            && log.Any(l => l.Contains("still in use by an older copy")), string.Join(" | ", log));
        check("Pasta extraída em uso: a que estava livre já saiu", !Directory.Exists(v2));
        var again = await Relocate.Finish(t.P, Relocate.NewExe(t.P), true, t.Hooks(new Scheduler(), null, log.Add));
        check("Pasta extraída em uso: no arranque seguinte, já livre, a ProgramData antiga sai", again.ProgramData && !Directory.Exists(t.P.OldProgramData));
        var relocate = Root() is string root ? File.ReadAllText(Path.Combine(root, "src", "Core", "Relocate.cs")) : "";
        check("Pasta extraída em uso: o Relocate usa o tudo ou nada antes de apagar",
            relocate.Contains("if (OldUnpackedInUse(p.OldProgramData))") && relocate.Contains("!SRT.Program.DeleteTreeIfFree(v)"));
    }

    // Qualquer programa sem admin pode criar a ProgramData antiga e pôr lá um adb.exe: a pasta é vista antes de tudo, e o adb
    // antigo nunca corre (é parado pelo número do processo, nunca com kill-server)
    static async Task AdbDePastaAlheia(Chk check)
    {
        using var t = new Tree();
        var adb = Path.Combine(t.P.OldProgramData, "adb", "adb.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(adb)!);
        File.WriteAllText(adb, "x");
        File.WriteAllText(Path.Combine(t.P.OldProgramData, "adb", "AdbWinApi.dll"), "x");
        using (var self = File.OpenRead(t.OldExe)) Relocate.Move(self, "1.1.2", t.P, LinkOnly);
        var stopped = new List<string>();
        var log = new List<string>();
        var f = await Relocate.Finish(t.P, Relocate.NewExe(t.P), true, t.Hooks(new Scheduler(), stopped.Add, log.Add, _ => true));
        check("ProgramData antiga feita sem admin: o adb de lá nunca é tocado, e a pasta fica como está",
            !f.ProgramData && stopped.Count == 0 && File.Exists(adb) && File.Exists(Path.Combine(t.P.OldProgramData, "adb", "AdbWinApi.dll"))
            && log.Any(l => l.Contains("can be changed by programs without admin rights, so it stays")), string.Join(" | ", log));

        var other = Path.Combine(t.P.NewProgramData, "adb", "adb.exe");
        check("adb antigo: só se para como admin, com a pasta só de admins, e só o processo desse ficheiro",
            Relocate.StopsOldAdb(true, true, adb.ToUpperInvariant(), adb)
            && !Relocate.StopsOldAdb(true, false, adb, adb) && !Relocate.StopsOldAdb(false, true, adb, adb)
            && !Relocate.StopsOldAdb(true, true, other, adb) && !Relocate.StopsOldAdb(true, true, null, adb));

        var src = Root() is string root ? File.ReadAllText(Path.Combine(root, "src", "Core", "Relocate.cs")) : "";
        var i = src.IndexOf("static bool RemoveOldProgramData(");
        var body = i < 0 ? "" : src[i..src.IndexOf("\n    }", i)];
        var stop = src.IndexOf("static void StopAdb(");
        var stopBody = stop < 0 ? "" : src[stop..src.IndexOf("\n    }", stop)];
        check("adb antigo: nada da pasta antiga corre (sem kill-server nem Proc.Run), e a pasta é vista antes do adb",
            body.Length > 0 && stopBody.Length > 0 && !src.Contains("kill-server") && !stopBody.Contains("Proc.") && !stopBody.Contains("Process.Start")
            && stopBody.Contains(".Kill()") && body.IndexOf("OldProgramDataUnsafe") >= 0 && body.IndexOf("OldProgramDataUnsafe") < body.IndexOf("StopAdb"));
    }

    // Um corte a meio (a luz vai abaixo) entre os passos: o arranque seguinte acaba o que ficou
    static async Task CorteAMeio(Chk check)
    {
        // Depois de copiar o exe e antes de mover os dados: o exe antigo arranca outra vez e faz o resto
        using (var t = new Tree())
        {
            Directory.CreateDirectory(t.P.NewDir);
            File.Copy(t.OldExe, Relocate.NewExe(t.P));
            Relocate.Moved m;
            using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
            check("Corte: com o exe já copiado, o arranque seguinte move os dados", m.MovedData && Relocate.HasData(t.P.NewDir) && !Relocate.HasData(t.P.OldDir));
        }
        // Depois de mover os dados e antes de arrancar o novo: um atalho antigo abre o exe antigo, que só arranca o novo
        using (var t = new Tree())
        {
            using (var self = File.OpenRead(t.OldExe)) Relocate.Move(self, "1.1.2", t.P, LinkOnly);
            Relocate.Moved m;
            using (var self = File.OpenRead(t.OldExe)) m = Relocate.Move(self, "1.1.2", t.P, LinkOnly);
            check("Corte: com os dados já na pasta nova, o exe antigo só reencaminha", !m.MovedData && Relocate.HasData(t.P.NewDir) && File.Exists(Relocate.NewExe(t.P)));
        }
        // Depois do passo 3 a meio (a tarefa não se fez): a pasta antiga fica e o exe antigo reencaminha; o arranque seguinte acaba
        using (var t = new Tree())
        {
            const string Sid = "S-1-5-21-1000000000-2000000000-3000000000-1001";
            var s = new Scheduler { MakeFails = true };
            s.Tasks[Autostart.LegacyTaskName] = Autostart.TaskXml(t.OldExe, Sid);
            using (var self = File.OpenRead(t.OldExe)) Relocate.Move(self, "1.1.2", t.P, LinkOnly);
            var f1 = await Relocate.Finish(t.P, Relocate.NewExe(t.P), true, t.Hooks(s));
            var kept = File.Exists(t.OldExe) && s.Tasks.ContainsKey(Autostart.LegacyTaskName);
            s.MakeFails = false;
            var f2 = await Relocate.Finish(t.P, Relocate.NewExe(t.P), true, t.Hooks(s));
            check("Corte: a tarefa que falhou deixa a pasta antiga; no arranque seguinte tudo acaba", !f1.Task && !f1.OldDir && kept
                && f2.Task && f2.OldDir && !Directory.Exists(t.P.OldDir) && s.Tasks.ContainsKey(Autostart.TaskName));
        }
        // A entrada nova não se escreveu: a antiga fica, e a pasta antiga também
        using (var t = new Tree())
        {
            t.LegacyKey(t.P.OldDir);
            using (var self = File.OpenRead(t.OldExe)) Relocate.Move(self, "1.1.2", t.P, LinkOnly);
            var f = await Relocate.Finish(t.P, Relocate.NewExe(t.P), false, t.Hooks(new Scheduler()));
            check("Corte: sem a entrada nova escrita, a antiga e a pasta antiga ficam", !f.Key && !f.OldDir && t.Reg.OpenSubKey(Installer.LegacyUninstallKey) != null && File.Exists(t.OldExe));
        }
    }

    // ------------------------------------------------------------ ajudas

    static bool LinkOnly(string dir) => Paths.IsLink(dir);

    static bool Same(string a, string b) => File.Exists(a) && File.Exists(b) && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "ServerRouteTool.csproj"))) return d.FullName;
        return null;
    }

    static bool Junction(string link, string target)
    {
        var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
        p!.WaitForExit(10000);
        return Paths.IsLink(link);
    }

    /// <summary>Uma instalação 1.1.1 numa pasta temporária: Program Files\CS2 IP Changer com o exe e o SRT_Dados, a ProgramData antiga,
    /// uma pasta de atalhos e uma chave de registo só para o teste.</summary>
    sealed class Tree : IDisposable
    {
        public const string Settings = "{\"Language\":\"en\"}";
        public const string Owned = "{\"Routes\":[]}";
        public readonly string Root = Path.Combine(Path.GetTempPath(), "srt-nome-" + Guid.NewGuid().ToString("N")[..8]);
        public readonly Relocate.Places P;
        public readonly string OldExe, Links;
        readonly string _regPath = @"Software\SRT-Test-" + Guid.NewGuid().ToString("N")[..8];
        public readonly RegistryKey Reg;

        public Tree()
        {
            P = new(Path.Combine(Root, "Program Files", "CS2 IP Changer"), Path.Combine(Root, "Program Files", "Pickroute"),
                Path.Combine(Root, "ProgramData", "CS2IPChanger"), Path.Combine(Root, "ProgramData", "Pickroute"));
            Directory.CreateDirectory(Path.Combine(P.OldDir, "SRT_Dados", "configs"));
            OldExe = Path.Combine(P.OldDir, "CS2IPChanger.exe");
            File.WriteAllBytes(OldExe, Enumerable.Range(0, 70_000).Select(i => (byte)(i * 7)).ToArray());
            File.WriteAllText(Path.Combine(P.OldDir, "SRT_Dados", "settings.json"), Settings);
            File.WriteAllText(Path.Combine(P.OldDir, "SRT_Dados", "owned.json"), Owned);
            File.WriteAllText(Path.Combine(P.OldDir, "SRT_Dados", "configs", "a.cfg"), "bind");
            Links = Path.Combine(Root, "atalhos");
            Directory.CreateDirectory(Links);
            Reg = Registry.CurrentUser.CreateSubKey(_regPath, true);
        }

        public void LegacyKey(string where)
        {
            using var k = Reg.CreateSubKey(Installer.LegacyUninstallKey, true);
            k.SetValue("InstallLocation", where);
            k.SetValue("UninstallString", $"\"{Path.Combine(where, "CS2IPChanger.exe")}\" --uninstall");
        }

        public Relocate.Hooks Hooks(Scheduler s, Action<string> stopAdb = null, Action<string> log = null, Func<string, bool> unsafeProgramData = null) => new()
        {
            Root = Reg, Schtasks = s.Run, MakeTask = s.Make, LinkFolders = [Links], Unsafe = LinkOnly, StopAdb = stopAdb ?? (_ => { }),
            UnsafeProgramData = unsafeProgramData,
            Settle = TimeSpan.Zero, FileWait = TimeSpan.FromSeconds(1), Log = log ?? (_ => { }), SameUser = () => true,
        };

        public void Dispose()
        {
            Reg.Dispose();
            try { Registry.CurrentUser.DeleteSubKeyTree(_regPath, false); } catch { }
            try { Directory.Delete(Root, true); } catch { }
        }
    }

    /// <summary>O Agendador de tarefas em memória: /Query, /Query /XML e /Delete por nome; Make faz a tarefa Pickroute.</summary>
    sealed class Scheduler
    {
        public readonly Dictionary<string, string> Tasks = new();
        public readonly List<string> Order = new();
        public bool MakeFails;

        public Task<ProcResult> Run(string args, int ms)
        {
            var m = Regex.Match(args, "/TN \"([^\"]+)\"");
            var name = m.Groups[1].Value;
            if (args.StartsWith("/Delete"))
            {
                Order.Add("delete " + name);
                return Task.FromResult(Tasks.Remove(name) ? new ProcResult(0, "") : new ProcResult(1, "ERROR: not found"));
            }
            if (args.StartsWith("/Query"))
                return Task.FromResult(Tasks.TryGetValue(name, out var xml) ? new ProcResult(0, args.Contains("/XML") ? xml : name) : new ProcResult(1, "ERROR: not found"));
            return Task.FromResult(new ProcResult(-1, "?"));
        }

        public Task<string> Make(string exe, string sid)
        {
            Order.Add("make");
            if (MakeFails) return Task.FromResult("Access is denied.");
            Tasks[Autostart.TaskName] = Autostart.TaskXml(exe, sid);
            return Task.FromResult<string>(null);
        }
    }
}
