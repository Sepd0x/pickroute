#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SRT.Core;

// Remove depois da 1.2.0 (Settings > Remove everything and quit, e Uninstall nas Aplicações instaladas): o que a app pôs no Windows
// sai todo, também o que a 1.2.0 trouxe de novo (o cfg do GSI no CS2, a Jump List) e o que ficou de uma cópia antiga (a tarefa e a
// entrada com o nome antigo, a ProgramData antiga). Tudo em pastas temporárias, com a chave de registo debaixo de HKCU\Software\SRT-Test-...
// e o Agendador de tarefas em memória: nada disto pede admin. As regras e as rotas ficam para os testes --admin.
static class Desinstalar120Tests
{
    public delegate void Chk(string name, bool ok, string detail = "");

    public static async Task Run(Action<string, bool, string> report)
    {
        Chk check = (n, ok, d) => report(n, ok, d);
        await TarefasMesmoComFalha(check);
        await TudoSai(check, everything: true);
        await TudoSai(check, everything: false);
        RestosEPastaAntiga(check, everything: true);
        RestosEPastaAntiga(check, everything: false);
        PastaAntigaComOutrosFicheiros(check);
        OQueORemoveChama(check);
    }

    /// <summary>
    /// Uma 1.2.0 instalada com o que uma atualização deixa ao lado do exe (.old, o download e o .part, uma cópia .tmp) e a pasta antiga
    /// que a mudança não chegou a apagar (a app fechou antes dos 30 s, ou o admin veio de outra conta), com o exe dela, o .old da
    /// atualização da 1.1.1 e, às vezes, um SRT_Dados.
    /// </summary>
    static void RestosEPastaAntiga(Chk check, bool everything)
    {
        var what = everything ? "Delete everything" : "Keep my settings";
        var root = Path.Combine(Path.GetTempPath(), "srt-rm-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var install = Path.Combine(root, "Program Files", AppIds.InstallFolder);
            var data = Path.Combine(install, AppIds.DataFolder);
            var old = Path.Combine(root, "Program Files", AppIds.LegacyDisplayName);
            var oldData = Path.Combine(old, AppIds.DataFolder);
            var pd = Path.Combine(root, "ProgramData", AppIds.Name);
            // Como numa instalação a sério: como admin, pastas que só os admins mudam (o Remove recusa as outras)
            foreach (var d in new[] { install, data, old, oldData, pd }) ComoAdmin.Pasta(d);
            var exe = Path.Combine(install, AppIds.ExeName);
            File.WriteAllText(exe, "1.2.0");
            foreach (var f in Uninstall.UpdateLeftovers(exe)) File.WriteAllText(f, "x");
            File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
            foreach (var n in new[] { AppIds.LegacyExeName, AppIds.LegacyExeName + AppIds.OldSuffix }) File.WriteAllText(Path.Combine(old, n), "x");
            File.WriteAllText(Path.Combine(oldData, "settings.json"), "{}");

            var files = Uninstall.RemoveFiles(everything, exe, data, pd, install, old);

            check($"Remove ({what}): o .old, o download, o .part e o .tmp de uma atualização saem com o exe",
                Uninstall.UpdateLeftovers(exe).All(f => !File.Exists(f)) && !File.Exists(exe) && files.Left.Count == 0,
                string.Join(", ", files.Left.Files.Concat(files.Left.Dirs)));
            check($"Remove ({what}): o .old sai antes do exe (o Windows ia pô-lo no lugar do exe no reinício)",
                Uninstall.UpdateLeftovers(exe)[0] == exe + AppIds.OldSuffix);
            check($"Remove ({what}): o exe e o .old da pasta antiga saem (o exe de lá instalava a app outra vez)",
                !File.Exists(Path.Combine(old, AppIds.LegacyExeName)) && !File.Exists(Path.Combine(old, AppIds.LegacyExeName + AppIds.OldSuffix)) && !files.AppRefused);
            if (everything)
                check("Remove (Delete everything): a pasta de instalação e a pasta antiga saem inteiras, com o SRT_Dados de cada uma",
                    !Directory.Exists(install) && !Directory.Exists(old));
            else
                check("Remove (Keep my settings): as duas pastas ficam só com o SRT_Dados delas",
                    Directory.GetFileSystemEntries(install).Select(Path.GetFileName).SequenceEqual([AppIds.DataFolder])
                    && Directory.GetFileSystemEntries(old).Select(Path.GetFileName).SequenceEqual([AppIds.DataFolder]));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // Um ficheiro que não é da app na pasta antiga fica, e a pasta com ele; sem pasta antiga nada muda
    static void PastaAntigaComOutrosFicheiros(Chk check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-rm-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var old = Path.Combine(root, AppIds.LegacyDisplayName);
            ComoAdmin.Pasta(old);
            File.WriteAllText(Path.Combine(old, AppIds.LegacyExeName), "x");
            File.WriteAllText(Path.Combine(old, "notas.txt"), "da pessoa");
            var left = new Uninstall.Leftovers();
            var ok = Uninstall.RemoveOldInstall(old, everything: true, left);
            check("Remove: na pasta antiga só saem os ficheiros da app; um ficheiro da pessoa fica, e a pasta com ele",
                ok && !File.Exists(Path.Combine(old, AppIds.LegacyExeName)) && File.Exists(Path.Combine(old, "notas.txt")) && left.Count == 0,
                string.Join(", ", left.Files.Concat(left.Dirs)));
            check("Remove: sem pasta antiga não há nada a fazer", Uninstall.RemoveOldInstall(Path.Combine(root, "nao-existe"), true, new Uninstall.Leftovers()));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>O Agendador em memória: /Query e /Delete por nome; um nome em <see cref="Stuck"/> não sai.</summary>
    sealed class Scheduler
    {
        public readonly Dictionary<string, string> Tasks = new();
        public readonly HashSet<string> Stuck = new();
        public Task<ProcResult> Run(string args, int ms)
        {
            var name = Regex.Match(args, "/TN \"([^\"]+)\"").Groups[1].Value;
            if (args.StartsWith("/Query")) return Task.FromResult(Tasks.ContainsKey(name) ? new ProcResult(0, name) : new ProcResult(1, "ERROR: not found"));
            if (args.StartsWith("/Delete"))
                return Task.FromResult(Stuck.Contains(name) ? new ProcResult(1, "ERROR: Access is denied.") : Tasks.Remove(name) ? new ProcResult(0, "") : new ProcResult(1, "ERROR: not found"));
            return Task.FromResult(new ProcResult(-1, "?"));
        }
    }

    // A tarefa Pickroute que o Windows não deixa apagar não segura a das cópias antigas: as duas são tentadas e o erro é dito
    static async Task TarefasMesmoComFalha(Chk check)
    {
        var s = new Scheduler();
        s.Tasks[Autostart.TaskName] = "<Task/>";
        s.Tasks[Autostart.LegacyTaskName] = "<Task/>";
        s.Stuck.Add(Autostart.TaskName);
        var was = Autostart.Schtasks;
        Autostart.Schtasks = s.Run;
        try
        {
            var why = await Autostart.TurnOff();
            check("Remove: a tarefa Pickroute presa não deixa a das cópias antigas para trás", !s.Tasks.ContainsKey(Autostart.LegacyTaskName), string.Join(",", s.Tasks.Keys));
            check("Remove: e diz qual não saiu", why != null && why.Contains(Autostart.TaskName), why ?? "nada");
        }
        finally { Autostart.Schtasks = was; }
    }

    /// <summary>
    /// Uma 1.2.0 instalada (vinda da 1.1.1: o SRT_Dados de tests/Dados111 com os ficheiros que a 1.2.0 junta), o cfg do GSI no CS2, a
    /// tarefa, os atalhos e a entrada das Aplicações instaladas, com os restos do nome antigo. Os passos de Uninstall.Run, um a um.
    /// </summary>
    static async Task TudoSai(Chk check, bool everything)
    {
        var what = everything ? "Delete everything" : "Keep my settings";
        var root = Path.Combine(Path.GetTempPath(), "srt-rm-" + Guid.NewGuid().ToString("N")[..8]);
        var regPath = @"Software\SRT-Test-" + Guid.NewGuid().ToString("N")[..8];
        var reg = Registry.CurrentUser.CreateSubKey(regPath, true);
        var was = Autostart.Schtasks;
        try
        {
            // A instalação
            var install = Path.Combine(root, "Program Files", AppIds.InstallFolder);
            var data = Path.Combine(install, AppIds.DataFolder);
            // Como numa instalação a sério: como admin, pastas que só os admins mudam (o Remove recusa as outras)
            foreach (var d in new[] { install, data }) ComoAdmin.Pasta(d);
            foreach (var f in Directory.GetFiles(Atualizacao111Tests.Dados, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(data, Path.GetRelativePath(Atualizacao111Tests.Dados, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }
            var exe = Path.Combine(install, AppIds.ExeName);
            File.WriteAllText(exe, "1.2.0");
            // O que a 1.2.0 junta ao SRT_Dados
            foreach (var n in new[] { NoticeCenter.FileName, WeeklyDrops.FileName, NetworkHistory.FileName, "ideas.json" }) File.WriteAllText(Path.Combine(data, n), "[]");
            // O CS2, com o cfg do GSI e um cfg da pessoa que fica
            var cs2 = Path.Combine(root, "Steam", "steamapps", "common", "Counter-Strike Global Offensive", "game", "bin", "win64", "cs2.exe");
            var cfg = Cs2GameState.CfgDir(cs2)!;
            Directory.CreateDirectory(Path.GetDirectoryName(cs2)!);
            Directory.CreateDirectory(cfg);
            File.WriteAllText(cs2, "");
            File.WriteAllText(Path.Combine(cfg, "autoexec.cfg"), "bind x");
            var wrote = Cs2GameState.WriteCfg(cfg, Cs2GameState.CfgText(Cs2GameState.DefaultPort, GameStateJson.NewToken()), out _);
            Store.Save(Path.Combine(data, Cs2GameState.FileName), new Cs2GameState.Saved { Port = Cs2GameState.DefaultPort, Cfgs = [cfg] });   // o token: Load faz um quando falta
            // A ProgramData, a de agora e a antiga
            var pd = Path.Combine(root, "ProgramData", AppIds.Name);
            var oldPd = Path.Combine(root, "ProgramData", AppIds.LegacyName);
            foreach (var d in new[] { pd, oldPd }) ComoAdmin.Pasta(d);   // as duas a app fá-las só de admins (SafeDir)
            foreach (var d in new[] { Path.Combine(pd, "adb"), Path.Combine(pd, "net", "1.2.0"), Path.Combine(pd, "task"), Path.Combine(oldPd, "adb") }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(pd, "adb", "adb.exe"), "x");
            File.WriteAllText(Path.Combine(pd, "net", "1.2.0", "w.dll"), "x");
            File.WriteAllText(Path.Combine(oldPd, "adb", "adb.exe"), "x");
            // A tarefa (e a de uma cópia antiga), a entrada das Aplicações instaladas (e a antiga), os atalhos
            var s = new Scheduler();
            s.Tasks[Autostart.TaskName] = "<Task/>";
            s.Tasks[Autostart.LegacyTaskName] = "<Task/>";
            Autostart.Schtasks = s.Run;
            using (var k = reg.CreateSubKey(Installer.UninstallKey, true)) k.SetValue("InstallLocation", install);
            using (var k = reg.CreateSubKey(Installer.LegacyUninstallKey, true)) k.SetValue("InstallLocation", Path.Combine(root, "Program Files", AppIds.LegacyDisplayName));
            var links = Path.Combine(root, "Start Menu");
            var other = Path.Combine(root, "Outra pasta");
            Shortcuts.Make(Path.Combine(links, "Pickroute.lnk"), exe);
            var otherProgram = Path.Combine(root, "outro.exe");
            File.WriteAllText(otherProgram, "");
            Shortcuts.Make(Path.Combine(other, "Pickroute.lnk"), otherProgram);   // de outro programa com o mesmo nome: fica

            // Os passos de Uninstall.Run
            var task = await Autostart.TurnOff();
            var gsi = Cs2GameState.RemoveAll(Path.Combine(data, Cs2GameState.FileName), cs2);
            NetworkHistory.Forget(Path.Combine(data, NetworkHistory.FileName));
            var regWhy = new[] { Installer.Unregister(reg), Installer.Unregister(reg, Installer.LegacyUninstallKey) }.FirstOrDefault(r => r != null);
            var gone = Shortcuts.RemoveAll(exe, [links, other]);
            var files = Uninstall.RemoveFiles(everything, exe, data, pd, install);
            var oldPdOk = Uninstall.RemoveTree(oldPd, files.Left);

            check($"Remove depois da 1.2.0 ({what}): as duas tarefas saem", task == null && s.Tasks.Count == 0, task ?? "");
            check($"Remove depois da 1.2.0 ({what}): o cfg do GSI sai do CS2 e o cfg da pessoa fica",
                wrote == Cs2GameState.Wrote.Written && gsi == null && !File.Exists(Path.Combine(cfg, Cs2GameState.CfgName)) && File.Exists(Path.Combine(cfg, "autoexec.cfg")), gsi ?? "");
            check($"Remove depois da 1.2.0 ({what}): as duas entradas das Aplicações instaladas saem",
                regWhy == null && reg.OpenSubKey(Installer.UninstallKey) == null && reg.OpenSubKey(Installer.LegacyUninstallKey) == null, regWhy ?? "");
            check($"Remove depois da 1.2.0 ({what}): o atalho sai; o Pickroute.lnk de outro programa fica",
                gone == 1 && !File.Exists(Path.Combine(links, "Pickroute.lnk")) && File.Exists(Path.Combine(other, "Pickroute.lnk")));
            check($"Remove depois da 1.2.0 ({what}): a ProgramData de agora e a antiga saem inteiras",
                !files.ProgramDataRefused && oldPdOk && !Directory.Exists(pd) && !Directory.Exists(oldPd) && files.Left.Count == 0, string.Join(", ", files.Left.Files.Concat(files.Left.Dirs)));
            check($"Remove depois da 1.2.0 ({what}): o histórico do Network test sai nas duas escolhas", !File.Exists(Path.Combine(data, NetworkHistory.FileName)));
            if (everything)
                check("Remove depois da 1.2.0 (Delete everything): o exe, o SRT_Dados e a pasta de instalação saem, não fica nada",
                    !File.Exists(exe) && !Directory.Exists(data) && !Directory.Exists(install));
            else
            {
                var kept = Directory.GetFiles(Atualizacao111Tests.Dados, "*", SearchOption.AllDirectories)
                    .All(f => File.ReadAllBytes(Path.Combine(data, Path.GetRelativePath(Atualizacao111Tests.Dados, f))).SequenceEqual(File.ReadAllBytes(f)));
                check("Remove depois da 1.2.0 (Keep my settings): o exe sai, o SRT_Dados fica inteiro e a pasta fica só com ele",
                    !File.Exists(exe) && kept && Directory.GetFileSystemEntries(install).Select(Path.GetFileName).SequenceEqual([AppIds.DataFolder]));
            }
        }
        finally
        {
            Autostart.Schtasks = was;
            reg.Dispose();
            try { Registry.CurrentUser.DeleteSubKeyTree(regPath, false); } catch { }
            try { Directory.Delete(root, true); } catch { }
        }
    }

    // O Remove de dentro da app e o Uninstall das Aplicações instaladas fazem os mesmos passos (o código que corre como admin)
    static void OQueORemoveChama(Chk check)
    {
        string Src(params string[] p) => File.ReadAllText(Path.Combine([SecurityTests.Repo(), "src", .. p]));
        var run = Src("Core", "Uninstall.cs");
        run = run[run.IndexOf("public static async Task<Outcome> Run(", StringComparison.Ordinal)..];
        run = run[..run.IndexOf("public static bool KeepsApp(", StringComparison.Ordinal)];
        foreach (var step in new[] { "restoreNetwork()", "Autostart.TurnOff()", "Adb.StopServer()", "NetworkHistory.Forget(", "RemoveGameState(cs2Saved)",
            "Installer.Unregister()", "Installer.Unregister(key: Installer.LegacyUninstallKey)", "Shortcuts.RemoveAll(exe)", "Shortcuts.RemoveAll(Relocate.LegacyExe(", "RemoveFiles(everything, exe, Paths.Data, oldDir: installed ? Relocate.Real.OldDir : null)" })
            check("Remove: Uninstall.Run tem o passo " + step, run.Contains(step));
        var files = Src("Core", "Uninstall.cs");
        check("Remove: a ProgramData antiga sai com a de agora", files.Contains("if (root == null) pdOk &= RemoveTree(AppIds.LegacyProgramDataDir, left);"));
        var app = Src("App.xaml.cs");
        var tray = Src("Views", "MainWindow.Tray.cs");
        int Before(string text, string first, string then) => text.IndexOf(first, StringComparison.Ordinal) is var a && a >= 0 && text.IndexOf(then, a, StringComparison.Ordinal) > a ? 1 : 0;
        check("Remove: a Jump List fica vazia antes de a app sair (Uninstall das Aplicações instaladas e Remove everything)",
            Before(app, "SRT.MainWindow.ClearJumpList();", "Uninstall.Run(") == 1 && Before(tray, "ClearJumpList();", "Uninstall.Run(") == 1);
        check("Remove: o GSI pára de ouvir antes de o cfg sair", Before(tray, "StopGameState(removeCfg: false);", "Uninstall.Run(") == 1);
    }
}
