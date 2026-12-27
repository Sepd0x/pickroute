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

        // as pastas verdadeiras do OneDrive têm um tag de reparse que não leva a outro sítio: não são ligações
        static bool Segura(string dir) { try { using var h = SafeFile.Hold(dir); return SafeFile.Same(h.Real, dir); } catch (IOException) { return false; } }
        var comTag = EscritasTests.Pasta(tmp, "segurar", "com-tag");
        var posto = CfgJuncaoTests.PoeTag(comTag) && File.GetAttributes(comTag).HasFlag(FileAttributes.ReparsePoint);
        check("Escritas: uma pasta com um tag de reparse que não leva a outro sítio segura-se como as outras", posto && Segura(comTag), $"{posto}");
        check("Escritas: uma junção continua recusada", SafeFile.IsReparse(cheia) && !Segura(cheia) && Segura(alvo), "");
        var leva = EscritasTests.Pasta(tmp, "segurar", "leva");
        posto = CfgJuncaoTests.PoeTag(leva, 0x20001234) && File.GetAttributes(leva).HasFlag(FileAttributes.ReparsePoint);
        check("Escritas: um tag desconhecido que diz que leva a outro sítio também é recusado", posto && !Segura(leva), $"{posto}");
    }
}
