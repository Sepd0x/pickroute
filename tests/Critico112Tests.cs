#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 1.1.2: as correções da revisão crítica de 4 dez. que cabem na 1.1.x, cada uma com o seu teste (B1, B2, M4, A1, A2, M1, M2, M3, B6,
// B10, B11) e o modo streamer que tapava só metade do IP de casa na Connection.
static class Critico112Tests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");
    static string Tmp(string name) => Path.Combine(Path.GetTempPath(), $"pickroute-critico-{Environment.ProcessId}-{name}");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    public static void Run(CheckFn check)
    {
        B1(check);
        B2(check);
    }

    // B2: a limpeza das pastas extraídas de outras versões apagava ficheiro a ficheiro e parava no primeiro em uso, já sem as DLLs que
    // carregam tarde (D3DCompiler, PenImc); uma cópia dessa versão ainda aberta caía com DllNotFoundException.
    static void B2(CheckFn check)
    {
        var dir = Tmp("net");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            foreach (var n in new[] { "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "wpfgfx_cor3.dll", Path.Combine("sub", "x.dll") }) File.WriteAllText(Path.Combine(dir, n), "x");
            bool held;
            // wpfgfx aberto como o carregador o abre (leitura, partilha de leitura e de apagar)
            using (new FileStream(Path.Combine(dir, "wpfgfx_cor3.dll"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                held = SRT.Program.DeleteTreeIfFree(dir);
            check("B2: com uma DLL da pasta em uso não apaga nada", !held && File.Exists(Path.Combine(dir, "D3DCompiler_47_cor3.dll")) && File.Exists(Path.Combine(dir, "PenImc_cor3.dll"))
                && File.Exists(Path.Combine(dir, "sub", "x.dll")));
            File.SetAttributes(Path.Combine(dir, "PenImc_cor3.dll"), FileAttributes.ReadOnly);
            check("B2: livre, apaga a pasta toda (também só de leitura e subpastas)", SRT.Program.DeleteTreeIfFree(dir) && !Directory.Exists(dir));
        }
        finally { try { if (Directory.Exists(dir)) { foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(dir, true); } } catch { } }
        check("B2: a limpeza usa o tudo ou nada", Body(Src("Program.cs"), "public static void CleanOldUnpacked()").Contains("stale.Count(DeleteTreeIfFree)"));
        check("B2: não limpa no arranque depois de um update", Src("App.xaml.cs").Contains("if (!updated) Program.CleanOldUnpacked();"));
    }

    // B1: o update largava o mutex antes de apagar o marcador; a cópia nova via o marcador da antiga e dizia que a última sessão não
    // fechou bem (e, na 1.1.2, perguntava por um crash). Ao contrário, a antiga a fechar apagava o marcador da nova.
    static void B1(CheckFn check)
    {
        var f = Tmp("running.flag");
        try
        {
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, 999_999, "1.1.2", null));
            Crash.Ended(f, Environment.ProcessId);
            check("B1: o fecho não apaga o marcador de outro processo (a cópia nova depois do update)", File.Exists(f));
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, Environment.ProcessId, "1.1.2", null));
            Crash.Ended(f, Environment.ProcessId);
            check("B1: apaga o seu", !File.Exists(f));
            File.WriteAllText(f, DateTime.Now.ToString("O"));
            Crash.Ended(f, Environment.ProcessId);
            check("B1: apaga um marcador de antes da 1.1.2 (sem pid)", !File.Exists(f));
        }
        finally { try { File.Delete(f); } catch { } }
        var up = Src("Views/MainWindow.Update.cs");
        var prep = Body(up, "void PrepareExitForUpdate()");
        check("B1: o update apaga o marcador antes de largar o mutex", prep.IndexOf("Crash.Ended();", StringComparison.Ordinal) is var e && e > 0
            && e < prep.IndexOf("App.ReleaseSingleInstance();", StringComparison.Ordinal), prep);
        check("B1: um update que falha põe o marcador de volta", up.Contains("App.ReacquireSingleInstance(); Crash.Resume();"));
    }
}
