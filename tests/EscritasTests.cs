using System.IO;
using System.Runtime.InteropServices;
using SRT.Core;

// O que a app faz em pastas que um programa sem admin pode mudar: atalhos, a limpeza da Steam e a cópia antiga. Uma ligação posta
// no caminho nunca leva a operação para outro sítio, e numa pasta normal tudo continua igual. Sem admin, só com pastas inventadas
// numa pasta temporária; a ida para a Reciclagem é trocada por uma função do teste.
static class EscritasTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-escritas-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            EscritasAtalhoTests.Run(check, tmp);
            EscritasMudarAtalhosTests.Run(check, tmp);
            EscritasTirarAtalhosTests.Run(check, tmp);
            EscritasSegurarTests.Run(check, tmp);
            EscritasLimpezaTests.Run(check, tmp);
            EscritasCopiaAntigaTests.Run(check, tmp);
        }
        finally { try { SRT.Program.DeleteTree(tmp); } catch { } }
    }

    /// <summary>Uma pasta nova com este caminho dentro da pasta do teste.</summary>
    public static string Pasta(string tmp, params string[] partes) => Directory.CreateDirectory(Path.Combine([tmp, .. partes])).FullName;

    /// <summary>Tenta passar a pasta a junção pelos dois pedidos: com o direito de escrever, e só com o de escrever atributos.</summary>
    public static bool Junta(string dir, string alvo) => CfgJuncaoTests.FazJuncao(dir, alvo) || CfgJuncaoTests.FazJuncao(dir, alvo, CfgJuncaoTests.SoAtributos);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool CreateHardLinkW(string novo, string existente, IntPtr nada);
}
