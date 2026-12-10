using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Erros ainda por corrigir, um teste por erro: cada um diz o comportamento certo e falha enquanto o erro estiver no código. Só corre
// com o seu filtro; entra na corrida completa quando as correções entrarem. Primeiro o comportamento (pastas temporárias, Guard com
// broker e Firewall falsos, adb falso, Cs2ConfigStore num userdata inventado); só se lê a fonte quando o comportamento precisa da
// janela ou do Windows a sério, e cada um desses diz porquê.
static class ErrosPorCorrigirTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        if (open < 0) return "";
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    /// <summary>Um membro com corpo de expressão (=&gt;): da assinatura até ao ; que o fecha.</summary>
    static string Expr(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var end = src.IndexOf(';', i);
        return end < 0 ? src[i..] : src[i..(end + 1)];
    }

    /// <summary>O texto de <paramref name="from"/> (a primeira ou a última vez) até ao <paramref name="to"/> seguinte.</summary>
    static string Between(string src, string from, string to, bool last = false)
    {
        var i = last ? src.LastIndexOf(from, StringComparison.Ordinal) : src.IndexOf(from, StringComparison.Ordinal);
        if (i < 0) return "";
        var j = src.IndexOf(to, i + from.Length, StringComparison.Ordinal);
        return j < 0 ? src[i..] : src[i..j];
    }

    static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-erros-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static async Task Guarded(Action<string, bool, string> check, string name, Func<Task> test)
    {
        try { await test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>Nenhum por corrigir agora: cada teste passou para a corrida completa com a sua correção. Um erro novo entra aqui com Guarded.</summary>
    public static Task Run(Action<string, bool, string> check) => Task.CompletedTask;
}
