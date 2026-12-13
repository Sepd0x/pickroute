using System.IO;
using SRT.Core;

// Instalação nova com um SRT_Dados deixado numa pasta que outros podem mudar: X:\Program Files\Pickroute\SRT_Dados num disco onde
// programas sem admin escrevem (um disco de dados, uma cópia portátil posta lá). O Setup.Kept escolhia essa pasta como alvo, a cópia
// falhava ("can be changed by programs without admin rights") e não havia como escolher outro sítio. Agora salta-a, como o passo
// Where (Setup.Places) já fazia, e a instalação segue para os Program Files do sistema. Uma pasta boa continua a ser escolhida.
static class Correcoes123PastaGuardadaTests
{
    static string Temp()
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-123c3-kept-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Temp();
        try
        {
            string Home(string disk) => Path.Combine(tmp, disk, "Program Files", AppIds.InstallFolder);
            void Data(string disk)
            {
                Directory.CreateDirectory(Path.Combine(Home(disk), AppIds.DataFolder));
                File.WriteAllText(Path.Combine(Home(disk), AppIds.DataFolder, AppIds.Files.Settings), "{}");
            }
            Directory.CreateDirectory(Path.Combine(tmp, "C", "Program Files"));   // o sistema: sem nada da app
            Data("D");
            Data("E");
            var from = Path.Combine(tmp, "Downloads");
            Directory.CreateDirectory(from);

            // A verificação a sério (Installer.TargetProblem, a de omissão): a pasta temporária é do utilizador que corre os testes,
            // como um disco de dados onde qualquer programa escreve. O "é um sítio de instalação" é dado (sem discos a sério).
            var why = Installer.TargetProblem(Home("D"));
            var real = Setup.Kept(new[] { Home("D") }, _ => true);
            check("Instalar: o SRT_Dados numa pasta que outros podem mudar não vira o alvo da instalação (o Kept salta-a)",
                why != null && real == null, $"{why} | {real}");

            // Sem alvo guardado, a instalação vai para o sítio normal e mostra os passos, como na 1.2.2
            check("Instalar: com essa pasta saltada, a instalação segue para os Program Files do sistema e mostra os passos",
                real == null && Setup.Needed(from, Home("C"), null, existing: real), "");

            // Uma pasta com problema é saltada e a seguinte, boa, é escolhida; o problema que lança também salta
            string Problem(string d) => Installer.SameDir(d, Home("D")) ? "can be changed" : null;
            var next = Setup.Kept(new[] { Home("D"), Home("E") }, _ => true, Problem);
            var throws = Setup.Kept(new[] { Home("D") }, _ => true, _ => throw new IOException("unreadable"));
            check("Instalar: o Kept passa à pasta seguinte quando uma tem problema, e uma que não se consegue verificar também é saltada",
                next != null && Installer.SameDir(next, Home("E")) && throws == null, $"{next} | {throws}");

            // A pasta boa (só admins mudam) continua a ser escolhida e só confirma, como depois de Remove com Keep noutro disco
            var good = Setup.Kept(new[] { Home("C"), Home("D") }, _ => true, _ => null);
            check("Instalar: um SRT_Dados que ficou numa pasta boa continua a ser escolhido e a instalação só confirma",
                good != null && Installer.SameDir(good, Home("D")) && !Setup.Needed(from, Home("C"), null, existing: good), $"{good}");
        }
        finally { Drop(tmp); }
    }
}
