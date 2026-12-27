using System.IO;
using SRT.Core;

// Remover a app tira os atalhos dela
static class EscritasTirarAtalhosTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        var exe = Path.Combine(EscritasTests.Pasta(tmp, "tirar", "app"), AppIds.ExeName);
        File.WriteAllText(exe, "x");
        string normal = EscritasTests.Pasta(tmp, "tirar", "normal"), fora = EscritasTests.Pasta(tmp, "tirar", "fora"), ligada = EscritasTests.Pasta(tmp, "tirar", "ligada");
        Shortcuts.Make(Shortcuts.Desktop(normal), exe);
        var la = Shortcuts.Desktop(fora);
        Shortcuts.Make(la, exe);
        var feita = EscritasTests.Junta(ligada, fora);
        var n = Shortcuts.RemoveAll(exe, [ligada, Path.Combine(tmp, "tirar", "nao-ha"), normal]);
        check("Escritas: remover não apaga o atalho do outro lado de uma junção", feita && File.Exists(la), $"{feita} {n}");
        check("Escritas: e o da pasta normal sai na mesma", !File.Exists(Shortcuts.Desktop(normal)) && n == 1, n.ToString());
    }
}
