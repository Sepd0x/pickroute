using System.IO;
using SRT.Core;

// Os atalhos que abriam a cópia antiga passam a abrir a nova
static class EscritasMudarAtalhosTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        string antigo = Path.Combine(EscritasTests.Pasta(tmp, "mudar", "antiga"), AppIds.LegacyExeName), novo = Path.Combine(EscritasTests.Pasta(tmp, "mudar", "nova"), AppIds.ExeName);
        File.WriteAllText(antigo, "x");
        File.WriteAllText(novo, "x");
        var log = new List<string>();

        var normal = EscritasTests.Pasta(tmp, "mudar", "normal");
        var meu = Path.Combine(normal, "Jogo.lnk");
        Shortcuts.Make(meu, antigo, AppIds.Args.Tray, 7);
        var ok = Relocate.MoveLinks(antigo, novo, [normal], log.Add, []);
        check("Escritas: numa pasta normal o atalho passa a abrir a cópia nova, com os mesmos argumentos",
            ok && Shortcuts.SameFile(Shortcuts.Target(meu), novo) && Shortcuts.Extras(meu) == (AppIds.Args.Tray, 7), string.Join(" | ", log));

        var fora = EscritasTests.Pasta(tmp, "mudar", "fora");
        var la = Path.Combine(fora, "Jogo.lnk");
        Shortcuts.Make(la, antigo);
        var antes = File.ReadAllBytes(la);
        var ligada = EscritasTests.Pasta(tmp, "mudar", "ligada");
        var feita = EscritasTests.Junta(ligada, fora);
        log.Clear();
        ok = Relocate.MoveLinks(antigo, novo, [ligada, normal], log.Add, []);
        check("Escritas: por uma junção não se escreve no outro lado, o Log diz que ficou um, e o resto segue",
            feita && !ok && File.ReadAllBytes(la).SequenceEqual(antes) && Directory.GetFileSystemEntries(fora).Length == 1 && log.Count > 0, $"{feita} {ok} " + string.Join(" | ", log));

        // só há uma pasta com o nome da antiga na ProgramData, feita por outro programa: não é uma cópia antiga da app
        var pdAntiga = Path.Combine(tmp, "mudar", "pd-antiga");
        ComoAdmin.Pasta(pdAntiga);   // como admin a app volta a conferir a pasta antes de a apagar: a que ela fez é só de admins
        var p = new Relocate.Places(Path.Combine(tmp, "mudar", "nao-ha"), Path.GetDirectoryName(novo)!, pdAntiga, Path.Combine(tmp, "mudar", "pd-nova"));
        Shortcuts.Make(meu, Relocate.LegacyExe(p));
        var chave = @"Software\SRT-Test-" + Guid.NewGuid().ToString("N")[..8];
        using var reg = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(chave, true);
        try
        {
            Relocate.Hooks Ganchos(bool alheia) => new()
            {
                Root = reg, Schtasks = (_, _) => Task.FromResult(new ProcResult(1, "")), MakeTask = (_, _) => Task.FromResult<string>(null!), LinkFolders = [normal],
                Unsafe = Paths.IsLink, UnsafeProgramData = _ => alheia, StopAdb = _ => { }, Settle = TimeSpan.Zero, FileWait = TimeSpan.Zero, Log = _ => { }, SameUser = () => true,
            };
            var f = Relocate.Finish(p, novo, true, Ganchos(true)).GetAwaiter().GetResult();
            check("Escritas: uma pasta que outro programa fez na ProgramData não faz a app mexer nos atalhos, nem sai de lá",
                !f.Ran && Shortcuts.SameFile(Shortcuts.Target(meu), Relocate.LegacyExe(p)) && Directory.Exists(p.OldProgramData), f.ToString());
            f = Relocate.Finish(p, novo, true, Ganchos(false)).GetAwaiter().GetResult();
            check("Escritas: a que é mesmo da app continua a sair, e os atalhos mudam",
                f.Ran && f.Links && Shortcuts.SameFile(Shortcuts.Target(meu), novo) && !Directory.Exists(p.OldProgramData), f.ToString());
        }
        finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(chave, false); } catch { } }
    }
}
