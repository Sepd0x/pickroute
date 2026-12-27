using System.IO;
using SRT.Core;

// Segurar uma pasta vazia não chega para ninguém a passar a junção: com HoldShut não se abre para escrever, mas quem pede só para
// escrever atributos ainda a passa. Com um ficheiro preso lá dentro (KeepFilled) já não, e o ficheiro sai sozinho no fim.
static class EscritasSegurarTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        var alvo = EscritasTests.Pasta(tmp, "segurar", "alvo");
        bool Passa(string nome, uint acesso)
        {
            var dir = EscritasTests.Pasta(tmp, "segurar", nome);
            using var h = SafeFile.HoldShut(dir);
            return h != null && CfgJuncaoTests.FazJuncao(dir, alvo, acesso);
        }
        bool escrever = Passa("a", CfgJuncaoTests.Escrever), atributos = Passa("b", CfgJuncaoTests.SoAtributos);
        Console.WriteLine($"HoldShut, pasta vazia passa a junção: a escrever {escrever}, só atributos {atributos}");

        var cheia = EscritasTests.Pasta(tmp, "segurar", "cheia");
        bool passou, apagou = true;
        using (var preso = SafeFile.KeepFilled(cheia))
        {
            var f = Directory.GetFiles(cheia).SingleOrDefault();
            try { File.Delete(f!); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { apagou = false; }
            passou = EscritasTests.Junta(cheia, alvo);
        }
        check("Escritas: com um ficheiro preso lá dentro a pasta não se esvazia nem passa a junção, e no fim não fica nada",
            !escrever && !passou && !apagou && Directory.GetFileSystemEntries(cheia).Length == 0, $"{escrever} {passou} {apagou}");
        check("Escritas: numa pasta que já é uma junção não se prende nada", CfgJuncaoTests.FazJuncao(cheia, alvo) && SafeFile.KeepFilled(cheia) == null
            && Directory.GetFileSystemEntries(alvo).Length == 0, "");
    }
}
