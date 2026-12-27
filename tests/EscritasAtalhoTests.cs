using System.IO;
using SRT.Core;

// O atalho do ambiente de trabalho, posto ao instalar
static class EscritasAtalhoTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        var exe = Path.Combine(EscritasTests.Pasta(tmp, "atalho", "app"), AppIds.ExeName);
        File.WriteAllText(exe, "x");

        var normal = EscritasTests.Pasta(tmp, "atalho", "normal");
        var erro = Shortcuts.AddDesktop(exe, normal);
        check("Escritas: num ambiente de trabalho normal o atalho aparece, abre a app e fica sozinho na pasta",
            erro == null && Shortcuts.SameFile(Shortcuts.Target(Shortcuts.Desktop(normal)), exe) && Directory.GetFileSystemEntries(normal).Length == 1, erro ?? "");

        // um nome com espaços e acentos, como o do OneDrive
        var onedrive = EscritasTests.Pasta(tmp, "atalho", "OneDrive - Escola Ação", "Ambiente de Trabalho");
        erro = Shortcuts.AddDesktop(exe, onedrive);
        check("Escritas: numa pasta do OneDrive, com acentos, também", erro == null && Shortcuts.SameFile(Shortcuts.Target(Shortcuts.Desktop(onedrive)), exe), erro ?? "");

        var fora = EscritasTests.Pasta(tmp, "atalho", "fora");
        var ligado = EscritasTests.Pasta(tmp, "atalho", "ligado");
        var feita = EscritasTests.Junta(ligado, fora);
        erro = Shortcuts.AddDesktop(exe, ligado);
        check("Escritas: um ambiente de trabalho que é uma junção não leva o atalho para o outro lado, e diz porquê sem rebentar",
            feita && erro != null && Directory.GetFileSystemEntries(fora).Length == 0, $"{feita} {erro}");

        // o nome provisório já lá está e é outro nome de um ficheiro que não é da app
        var posto = EscritasTests.Pasta(tmp, "atalho", "posto");
        var alheio = Path.Combine(tmp, "atalho", "alheio.txt");
        File.WriteAllText(alheio, "do outro lado");
        var link = Shortcuts.Desktop(posto);
        var ha = new[] { ".tmp", ".srt-tmp" }.All(s => EscritasTests.CreateHardLinkW(link + s, alheio, IntPtr.Zero));
        erro = Shortcuts.AddDesktop(exe, posto);
        check("Escritas: um ficheiro posto no nome provisório do atalho não faz a app escrever noutro",
            ha && erro == null && File.ReadAllText(alheio) == "do outro lado" && Shortcuts.SameFile(Shortcuts.Target(link), exe), $"{ha} {erro}");
    }
}
