#nullable enable
using System.IO;

// Rede de segurança: um merge que deixa marcadores de conflito num ficheiro (aconteceu no CHANGELOG) falha a suite. Procura em todos
// os ficheiros de texto do repo, fora de binários (um byte 0 nos primeiros 8 KB) e das pastas que não são do repo (.git, bin, obj,
// publish, node_modules, .claude, .vs), uma linha que comece por "<<<<<<< " ou ">>>>>>> " ou que seja só "=======".
static class MarcadoresConflitoTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static readonly HashSet<string> Fora = new(StringComparer.OrdinalIgnoreCase) { ".git", "bin", "obj", "publish", "node_modules", ".claude", ".vs" };

    /// <summary>As linhas (a contar de 1) de um texto que são marcadores de conflito.</summary>
    public static List<int> Linhas(string texto)
    {
        var achadas = new List<int>();
        var linhas = texto.Split('\n');
        for (var i = 0; i < linhas.Length; i++)
        {
            var l = linhas[i].TrimEnd('\r');
            if (l.StartsWith("<<<<<<< ", StringComparison.Ordinal) || l.StartsWith(">>>>>>> ", StringComparison.Ordinal) || l == "=======") achadas.Add(i + 1);
        }
        return achadas;
    }

    static bool Binario(string f)
    {
        using var s = File.OpenRead(f);
        var buf = new byte[8192];
        var n = s.Read(buf, 0, buf.Length);
        return Array.IndexOf(buf, (byte)0, 0, n) >= 0;
    }

    /// <summary>"caminho:linha" de cada marcador nos ficheiros de texto debaixo de <paramref name="raiz"/>.</summary>
    public static List<string> Procurar(string raiz)
    {
        var achados = new List<string>();
        var pastas = new Stack<string>();
        pastas.Push(raiz);
        while (pastas.Count > 0)
        {
            var d = pastas.Pop();
            foreach (var sub in Directory.GetDirectories(d)) if (!Fora.Contains(Path.GetFileName(sub))) pastas.Push(sub);
            foreach (var f in Directory.GetFiles(d))
            {
                if (Binario(f)) continue;
                foreach (var n in Linhas(File.ReadAllText(f))) achados.Add($"{Path.GetRelativePath(raiz, f)}:{n}");
            }
        }
        return achados;
    }

    public static void Run(CheckFn check)
    {
        var noRepo = Procurar(SecurityTests.Repo());
        check("Marcadores de conflito: nenhum ficheiro de texto do repo tem <<<<<<<, ======= ou >>>>>>> de um merge", noRepo.Count == 0, string.Join(", ", noRepo.Take(5)));

        // A prova: uma pasta temporária com um ficheiro partido por um merge, um limpo, um binário e uma pasta publish/ que fica de fora
        var tmp = Path.Combine(Path.GetTempPath(), $"pickroute-marcadores-{Environment.ProcessId}");
        Directory.CreateDirectory(Path.Combine(tmp, "publish"));
        var abre = new string('<', 7) + " HEAD";
        var meio = new string('=', 7);
        var fecha = new string('>', 7) + " main";
        File.WriteAllText(Path.Combine(tmp, "CHANGELOG.md"), $"# Changelog\r\n{abre}\r\n- one side\r\n{meio}\r\n- other side\r\n{fecha}\r\n");
        File.WriteAllText(Path.Combine(tmp, "limpo.md"), "Title\n=========\n\nA line with ======= inside and <<<<<<< too.\n");
        File.WriteAllBytes(Path.Combine(tmp, "imagem.png"), [0x89, 0x50, 0, 0, .. System.Text.Encoding.ASCII.GetBytes("\n" + meio + "\n")]);
        File.WriteAllText(Path.Combine(tmp, "publish", "notas.md"), $"{abre}\n");
        var achados = Procurar(tmp);
        check("Marcadores de conflito: a prova acha as três linhas do ficheiro partido, e só essas",
            achados.SequenceEqual(new[] { "CHANGELOG.md:2", "CHANGELOG.md:4", "CHANGELOG.md:6" }), string.Join(", ", achados));
    }
}
