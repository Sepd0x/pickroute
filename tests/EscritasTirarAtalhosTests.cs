using System.IO;
using SRT.Core;

// Remover a app tira os atalhos dela, também de um ambiente de trabalho que está noutro disco por uma junção, e só os dela
static class EscritasTirarAtalhosTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        string exe = Path.Combine(EscritasTests.Pasta(tmp, "tirar", "app"), AppIds.ExeName), outro = Path.Combine(EscritasTests.Pasta(tmp, "tirar", "outro"), "outro.exe");
        File.WriteAllText(exe, "x");
        File.WriteAllText(outro, "x");
        string Com(string nome, string abre) { var d = EscritasTests.Pasta(tmp, "tirar", nome); Shortcuts.Make(Shortcuts.Desktop(d), abre); return d; }

        var normal = Com("normal", exe);
        var n = Shortcuts.RemoveAll(exe, [Path.Combine(tmp, "tirar", "nao-ha"), normal]);
        check("Escritas: remover tira o atalho de uma pasta normal", n == 1 && Directory.GetFileSystemEntries(normal).Length == 0, n.ToString());

        string nosso = Com("nosso", exe), alheio = Com("alheio", outro), ligada = EscritasTests.Pasta(tmp, "tirar", "ligada"), ligada2 = EscritasTests.Pasta(tmp, "tirar", "ligada2");
        var feitas = EscritasTests.Junta(ligada, nosso) && EscritasTests.Junta(ligada2, alheio);
        n = Shortcuts.RemoveAll(exe, [ligada, ligada2]);
        check("Escritas: remover tira o atalho da app também por uma junção", feitas && n == 1 && !File.Exists(Shortcuts.Desktop(nosso)), $"{feitas} {n}");
        check("Escritas: e deixa um com o mesmo nome que abre outro programa", File.Exists(Shortcuts.Desktop(alheio)), n.ToString());

        // depois de lido, o atalho sai dali e a pasta passa a junção para outra que tem um com o mesmo nome
        string meio = Com("meio", exe), fora = Com("fora", outro);
        var feita = false;
        n = Shortcuts.RemoveAll(exe, [meio], whenRead: () =>
        {
            File.Move(Shortcuts.Desktop(meio), Path.Combine(tmp, "tirar", "tirado.lnk"));
            feita = EscritasTests.Junta(meio, fora);
        });
        check("Escritas: uma pasta trocada a meio não faz apagar o atalho de outro sítio", feita && n == 0 && File.Exists(Shortcuts.Desktop(fora)), $"{feita} {n}");
    }
}
