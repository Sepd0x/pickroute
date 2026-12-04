#nullable enable
using System.IO;
using SRT.Core;

// A pasta de instalação antiga depois da mudança para Program Files\Pickroute: o .old de uma atualização sai antes do exe (o Windows
// tem um renome pedido para o reinício que o poria de volta no lugar do exe), os restos de uma atualização feita ainda dali
// (Pickroute.new.exe) também saem, e o servidor do adb da pasta antiga só é parado quando um adb corre mesmo de lá.
static class PastaAntigaTests
{
    public static async Task Run(Action<string, bool, string> check)
    {
        var files = Relocate.OldFiles;
        var oldIdx = Array.IndexOf(files, AppIds.LegacyExeName + AppIds.OldSuffix);
        var exeIdx = Array.IndexOf(files, AppIds.LegacyExeName);
        check("Pasta antiga: o .old sai antes do exe", oldIdx >= 0 && exeIdx >= 0 && oldIdx < exeIdx, string.Join(",", files));
        check("Pasta antiga: os restos de uma atualização feita ainda dali contam", files.Contains(AppIds.NewExeName) && files.Contains(AppIds.NewExeName + ".part"),
            string.Join(",", files));

        // .old preso (a cópia antiga ainda a fechar): o exe fica, e a pasta fica para um arranque seguinte
        using (var t = new Pasta())
        {
            var old = Path.Combine(t.P.OldDir, AppIds.LegacyExeName + AppIds.OldSuffix);
            File.WriteAllText(old, "x");
            bool gone;
            using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.None))
                gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromMilliseconds(600), _ => { });
            check("Pasta antiga: com o .old preso, o exe fica (um reinício não traz a versão antiga de volta)", !gone && File.Exists(t.OldExe) && File.Exists(old), "");
            gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), _ => { });
            check("Pasta antiga: solto o .old, tudo sai no arranque seguinte", gone && !Directory.Exists(t.P.OldDir), "");
        }

        // Uma atualização feita na pasta antiga deixou Pickroute.new.exe e o .part: não prendem a pasta
        using (var t = new Pasta())
        {
            File.WriteAllText(Path.Combine(t.P.OldDir, AppIds.NewExeName), "x");
            File.WriteAllText(Path.Combine(t.P.OldDir, AppIds.NewExeName + ".part"), "x");
            var lines = new List<string>();
            var gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), lines.Add);
            check("Pasta antiga: os restos de Pickroute.new.exe saem e a pasta também", gone && !Directory.Exists(t.P.OldDir), string.Join(" | ", lines));
        }

        // O adb antigo só é parado quando corre mesmo da pasta antiga (kill-server pararia o servidor que estiver a correr, também o novo)
        var oldAdb = @"C:\ProgramData\CS2IPChanger\adb\adb.exe";
        var newAdb = @"C:\ProgramData\Pickroute\adb\adb.exe";
        check("adb antigo: corre da pasta antiga, é parado", Relocate.AdbRunsFrom(oldAdb, new[] { newAdb, oldAdb.ToUpperInvariant() }), "");
        check("adb antigo: só corre o da pasta nova, não se toca", !Relocate.AdbRunsFrom(oldAdb, new[] { newAdb }) && !Relocate.AdbRunsFrom(oldAdb, Array.Empty<string>()), "");

        await CopiaAnteriorAFechar(check);
        await OutraConta(check);

        // O teste --admin procura o adb na pasta da ProgramData com o nome de agora
        var admin = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "AdminTests.cs"));
        check("Testes --admin: o adb corre de AppIds.ProgramDataDir, sem a pasta antiga escrita à mão",
            admin.Contains("Path.Combine(AppIds.ProgramDataDir, \"adb\")") && !admin.Contains("\"CS2IPChanger\", \"adb\""), "");
    }

    // Depois de uma atualização, a cópia anterior solta o cadeado antes de arrancar a nova e só depois fecha a janela, que grava as
    // settings: a mudança espera que nenhuma outra cópia corra da pasta antiga, para o SRT_Dados antigo não voltar a nascer
    static Task CopiaAnteriorAFechar(Action<string, bool, string> check)
    {
        using var t = new Pasta();
        var data = Path.Combine(t.P.OldDir, AppIds.DataFolder);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"DataMonthBytes\":1}");
        var oldRunning = Path.Combine(t.P.OldDir, AppIds.LegacyExeName + AppIds.OldSuffix);
        var newCopy = Path.Combine(t.P.NewDir, AppIds.ExeName);
        int calls = 0, sleeps = 0;
        IEnumerable<(int, string)> Running()
        {
            calls++;
            if (calls < 4) return new[] { (1, t.OldExe), (2, oldRunning), (3, newCopy) };
            // a fechar: grava as settings no SRT_Dados antigo e sai
            if (calls == 4) File.WriteAllText(Path.Combine(data, "settings.json"), "{\"DataMonthBytes\":2}");
            return new[] { (1, t.OldExe), (3, newCopy) };
        }
        Directory.CreateDirectory(t.P.NewDir);   // feita pelo passo 1 antes de mover os dados
        var closed = Relocate.WaitOlderClosed(t.P.OldDir, 1, Running, TimeSpan.FromSeconds(30), _ => sleeps++);
        var moved = closed && Relocate.MoveData(t.P, LinkOnly, TimeSpan.FromSeconds(1), new List<string>());
        check("Mudança depois de uma atualização: espera que a cópia anterior feche (ela própria e uma cópia noutra pasta não contam)", closed && sleeps == 3, $"{sleeps} esperas");
        check("Mudança depois de uma atualização: a última gravação da cópia anterior vai para a pasta nova e a antiga fica sem SRT_Dados",
            moved && !Directory.Exists(data) && File.ReadAllText(Path.Combine(t.P.NewDir, AppIds.DataFolder, "settings.json")).Contains("\"DataMonthBytes\":2"), "");

        sleeps = 0;
        var still = Relocate.WaitOlderClosed(t.P.OldDir, 1, () => new[] { (2, oldRunning) }, TimeSpan.FromMilliseconds(300), _ => { sleeps++; Thread.Sleep(50); });
        check("Mudança depois de uma atualização: se a cópia anterior não fecha, não se muda desta vez", !still && sleeps > 0, "");
        check("Mudança depois de uma atualização: uma cópia com o caminho ilegível conta como a anterior",
            !Relocate.WaitOlderClosed(t.P.OldDir, 1, () => new (int, string)[] { (2, null!) }, TimeSpan.Zero, _ => { }), "");

        var program = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Program.cs"));
        int wait = program.IndexOf("Relocate.WaitOlderClosed(p.OldDir", StringComparison.Ordinal), move = program.IndexOf("Relocate.Move(self", StringComparison.Ordinal);
        check("Mudança depois de uma atualização: o Program.Main espera antes de mover, só com --updated",
            wait > 0 && move > wait && program.LastIndexOf("args.Contains(AppIds.Args.Updated) && !Relocate.WaitOlderClosed", move, StringComparison.Ordinal) > 0, "");
        return Task.CompletedTask;
    }

    // Quem não é admin e escreve a password de um admin no UAC: a app corre como esse admin e não vê os atalhos do utilizador da
    // sessão, por isso a pasta antiga fica (o exe dela abre a cópia nova)
    static async Task OutraConta(Action<string, bool, string> check)
    {
        foreach (var same in new[] { false, true })
        {
            using var t = new Pasta();
            var reg = @"Software\SRT-Test-" + Guid.NewGuid().ToString("N")[..8];
            using var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(reg, true);
            try
            {
                var lines = new List<string>();
                var h = new Relocate.Hooks
                {
                    Root = root, Schtasks = (_, _) => Task.FromResult(new ProcResult(1, "")), MakeTask = (_, _) => Task.FromResult<string>(null!),
                    LinkFolders = Array.Empty<string>(), Unsafe = LinkOnly, StopAdb = _ => { }, Settle = TimeSpan.Zero, FileWait = TimeSpan.FromSeconds(1),
                    Log = lines.Add, SameUser = () => same,
                };
                Directory.CreateDirectory(t.P.NewDir);
                var f = await Relocate.Finish(t.P, Path.Combine(t.P.NewDir, AppIds.ExeName), true, h);
                if (!same)
                    check("Outra conta no UAC: a pasta antiga fica, com o exe que abre a cópia nova, e o Log diz porquê",
                        f.Ran && !f.OldDir && File.Exists(t.OldExe) && lines.Any(l => l.Contains("another Windows account")), string.Join(" | ", lines));
                else
                    check("A mesma conta: a pasta antiga sai", f.Ran && f.OldDir && !Directory.Exists(t.P.OldDir), string.Join(" | ", lines));
            }
            finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(reg, false); } catch { } }
        }
        // Numa sessão com alguém à frente (este PC), quem corre os testes é quem está na sessão; no runner do CI não há ninguém
        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        if (session == 0 || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Console.WriteLine("SALTO Outra conta no UAC: sem utilizador na sessão");
        else check("Outra conta no UAC: quem corre os testes é o utilizador da sessão", Relocate.SignedInUserIsMe(), "");
    }

    static bool LinkOnly(string dir) => Paths.IsLink(dir);

    /// <summary>Uma pasta antiga sem SRT_Dados (os dados já se mudaram), com o exe antigo, numa pasta temporária.</summary>
    sealed class Pasta : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "srt-pasta-" + Guid.NewGuid().ToString("N")[..8]);
        public readonly Relocate.Places P;
        public readonly string OldExe;

        public Pasta()
        {
            P = new(Path.Combine(Root, "Program Files", "CS2 IP Changer"), Path.Combine(Root, "Program Files", "Pickroute"),
                Path.Combine(Root, "ProgramData", "CS2IPChanger"), Path.Combine(Root, "ProgramData", "Pickroute"));
            Directory.CreateDirectory(P.OldDir);
            OldExe = Path.Combine(P.OldDir, AppIds.LegacyExeName);
            File.WriteAllText(OldExe, "exe");
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }
}
