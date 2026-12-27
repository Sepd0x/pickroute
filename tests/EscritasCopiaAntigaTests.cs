using System.IO;
using SRT.Core;

// Depois de instalar, a cópia antiga pode ir para a Reciclagem
static class EscritasCopiaAntigaTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        var lixo = EscritasTests.Pasta(tmp, "copia", "lixo");
        string Dados(string onde) { var d = EscritasTests.Pasta(tmp, "copia", onde, AppIds.DataFolder); File.WriteAllText(Path.Combine(d, "settings.json"), onde); return d; }
        bool Bin(string p, string nome) { if (!Directory.Exists(p)) return false; Directory.Move(p, Path.Combine(lixo, nome)); return true; }

        var normal = Dados("normal");
        check("Escritas: numa pasta normal a cópia antiga vai para a Reciclagem, e a app não deixa lá nada",
            Installer.Recycle(normal, p => Bin(p, "normal")) && Directory.Exists(Path.Combine(lixo, "normal")) && Directory.GetFileSystemEntries(Path.GetDirectoryName(normal)!).Length == 0, "");
        var exe = Path.Combine(Path.GetDirectoryName(normal)!, AppIds.ExeName + AppIds.OldSuffix);
        File.WriteAllText(exe, "x");
        check("Escritas: e o .old também", Installer.Recycle(exe, p => { File.Move(p, Path.Combine(lixo, "old")); return true; }) && !File.Exists(exe), "");

        var fora = Dados("fora");
        var ligada = EscritasTests.Pasta(tmp, "copia", "ligada");
        var feita = EscritasTests.Junta(ligada, Path.GetDirectoryName(fora)!);
        var chamada = false;
        var foi = Installer.Recycle(Path.Combine(ligada, AppIds.DataFolder), p => { chamada = true; return Bin(p, "fora"); });
        check("Escritas: por uma junção não vai nada para a Reciclagem", feita && !foi && !chamada && Directory.Exists(fora), $"{feita} {foi}");

        // trocada a meio, com tudo já verificado
        var meio = Dados("meio");
        var fora2 = Dados("fora2");
        feita = false;
        foi = Installer.Recycle(meio, p =>
        {
            Directory.Move(p, Path.Combine(tmp, "copia", "tirada"));
            feita = EscritasTests.Junta(Path.GetDirectoryName(p)!, Path.GetDirectoryName(fora2)!);
            return Bin(p, "meio");
        });
        check("Escritas: a pasta esvaziada a meio não passa a junção, e a do outro lado fica", !feita && !foi && Directory.Exists(fora2), $"{feita} {foi}");
    }
}
