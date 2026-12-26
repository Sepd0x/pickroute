using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using SRT;
using SRT.Core;

// O Windows que recusa arrancar o exe novo por política: o update diz-o sem o caminho, a mudança de pasta não
// tenta outra vez com o mesmo exe, a pasta extraída com uma DLL carregada fica inteira, e a pasta antiga que só ficou pelo SRT_Dados
// é perguntada uma vez.
static class BloqueioWindowsTests
{
    const uint LoadAsDatafile = 0x2, LoadAsImageResource = 0x20;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool FreeLibrary(IntPtr module);

    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

        // (a) O update recusado pelo Windows
        foreach (var code in new[] { 4551, 4556, 4557, 4558, 4559, 1260 })
            check($"Update: o código {code} é o Windows a bloquear", Updater.BlockedByWindows(new Win32Exception(code)) && Updater.WindowsBlockCode(new Win32Exception(code)) == code, "");
        check("Update: o bloqueio dentro de outra exceção também conta", Updater.BlockedByWindows(new InvalidOperationException("x", new Win32Exception(4551))), "");
        check("Update: outros erros não são bloqueio do Windows", !Updater.BlockedByWindows(new Win32Exception(5)) && !Updater.BlockedByWindows(new Win32Exception(2))
            && !Updater.BlockedByWindows(new IOException("x")) && !Updater.BlockedByWindows(new InvalidDataException("x")) && !Updater.BlockedByWindows(null)
            && Updater.WindowsBlockCode(new IOException("x")) == 0, "");
        var says = Updater.BlockedSays("v1.2.0+abc", "v1.2.1");
        check("Update: sem saber a versão nova, a frase fica inteira na mesma", Updater.BlockedSays("1.2.0", null) == "Windows is blocking Pickroute. You're still on 1.2.0 and it works. Click Update to try again.", Updater.BlockedSays("1.2.0", null));
        check("Update: o texto diz a versão bloqueada e a que fica, sem caminho nem nome do exe", says.StartsWith("Windows is blocking Pickroute 1.2.1. You're still on 1.2.0 ") && !says.Contains("+abc") && !says.Contains('\\')
            && !says.Contains(".exe", StringComparison.OrdinalIgnoreCase) && !says.Contains(AppIds.LegacyName), says);
        check("Update: o texto diz só o que se sabe (sem causa adivinhada), que esta versão funciona e que se pode tentar outra vez, sem mandar buscar o mesmo ficheiro à mão",
            !says.Contains("because") && says.Contains("it works") && says.Contains("Click Update to try again") && !says.Contains("http") && !says.Contains(ShareCard.Site)
            && !says.Contains("Smart App") && !says.Contains("website") && !says.Contains("release page"), says);
        var update = Src("Views", "MainWindow.Update.cs");
        check("Update: o bloqueio tem o seu texto em vez do erro cru, e conta upd_blocked",
            MainWindow.UpdateFailureSays(new Win32Exception(4551, "raw"), "1.2.0") is var blocked && !blocked.Contains("raw") && blocked.Contains("Windows") && blocked.Contains("1.2.0")
            && update.Contains("== UpdateFailKind.WindowsRefused) Telemetry.Count(\"upd_blocked\");"), "");
        check("Update: upd_blocked está na lista do que se conta", File.ReadAllText(Path.Combine(repo, "docs", "TELEMETRY.md")).Contains("`upd_blocked`"), "");
        const string blockedKey = "Windows is blocking {0}. You're still on {1} and it works. Click Update to try again.";
        const string laterKey = "Windows is blocking {0} for now. Pickroute will try again by itself. You're still on {1}.";
        foreach (var lang in new[] { "de", "es", "pl", "pt-BR", "ru", "tr" })
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repo, "src", "Lang", lang + ".json")))!;
            var ok = map.TryGetValue(blockedKey, out var t) && t.Contains("{0}") && map.TryGetValue(laterKey, out var l) && l.Contains("{0}")
                && map.TryGetValue("Pickroute runs from {0} with your settings now. The old folder {1} still has an older copy of your settings folder.", out var o) && o.Contains("{0}") && o.Contains("{1}");
            check($"Textos novos traduzidos em {lang}", ok, "");
        }

        // (b) A mudança de pasta bloqueada pelo Windows não tenta outra vez com o mesmo exe
        var a = new string('a', 64);
        var b = new string('b', 64);
        check("Mudança: sem SHA guardado tenta", Relocate.ShouldTry(null, a) && Relocate.ShouldTry("", a), "");
        check("Mudança: o mesmo exe bloqueado não tenta outra vez", !Relocate.ShouldTry(a, a) && !Relocate.ShouldTry(a.ToUpperInvariant(), a), "");
        check("Mudança: um exe novo (update) tenta outra vez", Relocate.ShouldTry(a, b), "");
        check("Mudança: sem o SHA deste exe tenta (como antes)", Relocate.ShouldTry(a, null), "");
        check("Mudança: só o bloqueio do Windows guarda o SHA", Relocate.ShaToKeep(new Win32Exception(4551), a.ToUpperInvariant()) == a
            && Relocate.ShaToKeep(new Win32Exception(1260), a) == a && Relocate.ShaToKeep(new Win32Exception(32), a) == null
            && Relocate.ShaToKeep(new IOException("in use"), a) == null && Relocate.ShaToKeep(new Win32Exception(4551), null) == null, "");
        var pd = Path.Combine(Path.GetTempPath(), "pr-bloq-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            check("Mudança: sem ficheiro não há SHA guardado", Relocate.ReadBlocked(pd) == null, "");
            check("Mudança: guarda e lê o SHA", Relocate.WriteBlocked(pd, a) && Relocate.ReadBlocked(pd) == a, "");
            check("Mudança: um SHA novo substitui o antigo", Relocate.WriteBlocked(pd, b) && Relocate.ReadBlocked(pd) == b, "");
            check("Mudança: não guarda o que não é SHA-256", !Relocate.WriteBlocked(pd, "x") && !Relocate.WriteBlocked(pd, null) && Relocate.ReadBlocked(pd) == b, "");
            File.WriteAllText(Path.Combine(pd, Relocate.BlockedFile), "não é um sha");
            check("Mudança: um ficheiro estragado conta como nenhum (tenta)", Relocate.ReadBlocked(pd) == null, "");
        }
        finally { try { SRT.Program.DeleteTree(pd); } catch { } }
        var program = Src("Program.cs");
        var step = program[program.IndexOf("static int? RelocateStep(", StringComparison.Ordinal)..program.IndexOf("static void StartCopy(", StringComparison.Ordinal)];
        check("Mudança: lê o SHA bloqueado antes de mexer em alguma coisa", step.IndexOf("Relocate.ReadBlocked(p.NewProgramData)", StringComparison.Ordinal) is var r and > 0
            && r < step.IndexOf("Relocate.WaitOlderClosed(", StringComparison.Ordinal) && r < step.IndexOf("Relocate.Move(", StringComparison.Ordinal), "");
        // O arranque pela tarefa de logon (--logon-start como SYSTEM abre o exe com --tray na sessão; a tarefa antiga abre-o com --tray)
        // passa pelo mesmo passo 1, e a regra não olha para os argumentos
        var guard = step.Split('\n').First(l => l.Contains("Relocate.ReadBlocked(p.NewProgramData)"));
        check("Mudança: a regra vale para qualquer arranque, também o da tarefa de logon", !guard.Contains("args") && Relocate.Runs([AppIds.Args.Tray], true, true)
            && Relocate.Runs([AppIds.Args.Tray, AppIds.Args.Updated], true, true) && Src("Core", "LogonStart.cs").Contains("[AppIds.Args.Tray]")
            && program.IndexOf("if (LogonStart.Is(args)) return LogonStart.Run(args);", StringComparison.Ordinal) < program.IndexOf("RelocateStep(args, singleFile)", StringComparison.Ordinal), guard);
        check("Mudança: guarda o SHA depois de desfazer, e o Log diz porquê uma vez", step.IndexOf("Relocate.Undo(m, p);", StringComparison.Ordinal) is var u and > 0
            && step.IndexOf("Relocate.WriteBlocked(p.NewProgramData, sha)", StringComparison.Ordinal) > u && step.Contains("It doesn't try again with this version"), "");

        // (e) Uma DLL carregada (imagem mapeada, sem handle aberto) faz a pasta ficar inteira
        var net = Path.Combine(Path.GetTempPath(), "pr-dll-" + Guid.NewGuid().ToString("N")[..8]);
        var v1 = Path.Combine(net, "net", "Pickroute", "v1");
        var mod = IntPtr.Zero;
        try
        {
            Directory.CreateDirectory(v1);
            File.WriteAllText(Path.Combine(v1, "a.dll"), "a");   // antes por nome: o apagar antigo levava-a antes de parar
            var dll = Path.Combine(v1, "b.dll");
            File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), dll);
            mod = LoadLibraryExW(dll, IntPtr.Zero, LoadAsImageResource | LoadAsDatafile);   // mapeada como imagem, não corre código
            check("DLL: mapeada para o teste", mod != IntPtr.Zero, Marshal.GetLastWin32Error().ToString());
            var readOpens = false;
            try { using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Delete)) readOpens = true; } catch { }
            check("DLL: abrir só para leitura passa numa DLL mapeada (o teste antigo não a via)", readOpens, "");
            check("DLL: mapeada, a pasta é dada como ocupada e fica inteira", !SRT.Program.DeleteTreeIfFree(v1) && File.Exists(Path.Combine(v1, "a.dll")) && File.Exists(dll), "");
            FreeLibrary(mod); mod = IntPtr.Zero;
            check("DLL: livre, a pasta vai inteira", SRT.Program.DeleteTreeIfFree(v1) && !Directory.Exists(v1), "");
        }
        finally
        {
            if (mod != IntPtr.Zero) FreeLibrary(mod);
            try { SRT.Program.DeleteTree(net); } catch { }
        }
        var only = Path.Combine(Path.GetTempPath(), "pr-ro-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(only);
            var ro = Path.Combine(only, "c.dll");
            File.WriteAllText(ro, "c");
            File.SetAttributes(ro, FileAttributes.ReadOnly);
            bool kept;
            using (new FileStream(Path.Combine(only, "c.dll"), FileMode.Open, FileAccess.Read, FileShare.Read)) kept = !SRT.Program.DeleteTreeIfFree(only);
            check("DLL: ocupada, o só de leitura volta a ser só de leitura", kept && File.GetAttributes(ro).HasFlag(FileAttributes.ReadOnly), "");
        }
        finally { try { SRT.Program.DeleteTree(only); } catch { } }

        // (c) A pasta antiga que só ficou pelo SRT_Dados: pergunta uma vez, e só com as definições na pasta nova
        check("Pasta antiga: pergunta com tudo certo", Relocate.AskOldData(true, true, true, true, false), "");
        check("Pasta antiga: não pergunta outra vez (sim ou não)", !Relocate.AskOldData(true, true, true, true, true), "");
        check("Pasta antiga: não pergunta sem as definições na pasta nova, nem se as da antiga são mais recentes", !Relocate.AskOldData(true, true, false, true, false) && !Relocate.AskOldData(true, true, true, false, false), "");
        check("Pasta antiga: não pergunta se a pasta antiga já não tem SRT_Dados, ou se ficou por outra razão", !Relocate.AskOldData(true, false, true, true, false) && !Relocate.AskOldData(false, true, true, true, false), "");
        var root = Path.Combine(Path.GetTempPath(), "pr-old-" + Guid.NewGuid().ToString("N")[..8]);
        var places = new Relocate.Places(Path.Combine(root, "old"), Path.Combine(root, "new"), Path.Combine(root, "pd-old"), Path.Combine(root, "pd-new"));
        try
        {
            var oldData = Path.Combine(places.OldDir, AppIds.DataFolder);
            var newData = Path.Combine(places.NewDir, AppIds.DataFolder);
            Directory.CreateDirectory(oldData);
            Directory.CreateDirectory(newData);
            check("Pasta antiga: sem definições na nova não conta", Relocate.NewSettings(places) == (false, false), "");
            File.WriteAllText(Path.Combine(newData, AppIds.Files.Settings), "não é json");
            check("Pasta antiga: definições estragadas na nova não contam", Relocate.NewSettings(places) == (false, false), "");
            File.WriteAllText(Path.Combine(oldData, AppIds.Files.Settings), "{}");
            File.WriteAllText(Path.Combine(newData, AppIds.Files.Settings), "{}");
            File.SetLastWriteTimeUtc(Path.Combine(oldData, AppIds.Files.Settings), DateTime.UtcNow.AddDays(-1));
            check("Pasta antiga: definições na nova, mais recentes", Relocate.NewSettings(places) == (true, true), "");
            File.SetLastWriteTimeUtc(Path.Combine(oldData, AppIds.Files.Settings), DateTime.UtcNow.AddDays(1));
            check("Pasta antiga: as da antiga mais recentes não deixam perguntar", Relocate.NewSettings(places) == (true, false), "");
            var sent = new List<string>();
            var lines = new List<string>();
            check("Pasta antiga: vai para a Reciclagem e o Log diz", Relocate.RecycleOldDir(places, _ => false, d => { sent.Add(d); return true; }, lines.Add)
                && sent.SequenceEqual(new[] { places.OldDir }) && lines.Any(l => l.StartsWith("Sent ")), string.Join(";", lines));
            sent.Clear(); lines.Clear();
            check("Pasta antiga: se falha, fica e o Log diz", !Relocate.RecycleOldDir(places, _ => false, d => false, lines.Add) && lines.Any(l => l.Contains("couldn't go to the Recycle Bin"))
                && !Relocate.RecycleOldDir(places, _ => false, d => throw new IOException("x"), lines.Add) && Directory.Exists(places.OldDir), "");
            check("Pasta antiga: uma pasta que outros mudam não vai", !Relocate.RecycleOldDir(places, _ => true, d => { sent.Add(d); return true; }, _ => { }) && sent.Count == 0, "");
        }
        finally { try { SRT.Program.DeleteTree(root); } catch { } }
        var relocate = Src("Core", "Relocate.cs");
        check("Pasta antiga: só quando o resto já aponta para a nova", relocate.Contains("var onlyData = key && task && links && sameUser && !old && HasData(p.OldDir)"), "");
        check("Pasta antiga: a app guarda o resultado do Finish", Src("App.xaml.cs").Contains("Relocate.Last = await Relocate.Finish("), "");
        var ask = update[update.IndexOf("async Task AskOldFolderAtStart()", StringComparison.Ordinal)..];
        check("Pasta antiga: marca como perguntada antes de perguntar, e envia só para a Reciclagem", ask.IndexOf("_s.OldFolderAsked = true;", StringComparison.Ordinal) is var m and > 0
            && m < ask.IndexOf("await Ask(", StringComparison.Ordinal) && ask.Contains("Relocate.RecycleOldDir(p, Relocate.Unsafe, SteamCleanup.Recycle,")
            && Src("Core", "Steam", "SteamCleanup.cs").Contains("0x40 | 0x10 | 0x4 | 0x4000 /* ALLOWUNDO, NOCONFIRMATION, SILENT, WANTNUKEWARNING */"), "");
        check("Pasta antiga: a pergunta corre no arranque", Src("MainWindow.xaml.cs").Contains("=> _ = AskOldFolderAtStart())"), "");
    }
}
