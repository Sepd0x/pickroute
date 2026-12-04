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

        // O teste --admin procura o adb na pasta da ProgramData com o nome de agora
        var admin = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "AdminTests.cs"));
        check("Testes --admin: o adb corre de AppIds.ProgramDataDir, sem a pasta antiga escrita à mão",
            admin.Contains("Path.Combine(AppIds.ProgramDataDir, \"adb\")") && !admin.Contains("\"CS2IPChanger\", \"adb\""), "");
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
