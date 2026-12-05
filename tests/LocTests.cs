using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// A app em pt-BR, es, ru, tr, de e pl (src/Loc.cs, src/Lang/*.json). O inglês é a chave.
static class LocTests
{
    /// <summary>As línguas da app além do inglês que têm a sua tabela embebida (Lang.&lt;código&gt;.json): os testes de textos correm em todas.</summary>
    internal static string[] Translated => Loc.Codes.Where(c => c != "en" && typeof(Loc).Assembly.GetManifestResourceInfo("Lang." + c + ".json") != null).ToArray();

    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        var keys = Keys(repo);
        check("Idiomas: há textos para traduzir", keys.Count > 300, keys.Count.ToString());

        // cada língua do seletor tem a sua tabela (o alemão chega numa mudança à parte: tirar o "de" daqui quando src/Lang/de.json existir)
        var noTable = Loc.Codes.Where(c => c != "en" && !Translated.Contains(c) && c != "de").ToList();
        check("Idiomas: cada língua do seletor tem a sua tabela em src/Lang", noTable.Count == 0 && Translated.Contains("pl"), string.Join(",", noTable));
        check("Idiomas: o seletor tem Polski e Deutsch, um nome por código", Loc.Names.Length == Loc.Codes.Length
            && Loc.Names[Array.IndexOf(Loc.Codes, "pl")] == "Polski" && Loc.Names[Array.IndexOf(Loc.Codes, "de")] == "Deutsch", string.Join(",", Loc.Names));

        // plurais do polaco: 1 | 2-4, 22-24... | o resto (5-21, 25-31, 112-114...), e o russo continua igual (21 é singular)
        int[] ns = { 1, 2, 4, 5, 11, 12, 14, 21, 22, 25, 101, 102, 112, 122 };
        var plIdx = string.Join(",", ns.Select(n => Loc.PluralIndex("pl", n, 3)));
        var ruIdx = string.Join(",", ns.Select(n => Loc.PluralIndex("ru", n, 3)));
        check("Idiomas: as formas do plural em polaco", plIdx == "0,1,1,2,2,2,2,2,1,2,2,1,2,1", plIdx);
        check("Idiomas: as formas do plural em russo ficam iguais", ruIdx == "0,1,1,2,2,2,2,0,1,2,0,1,2,1", ruIdx);
        check("Idiomas: com duas formas (es, de) só o 1 é singular", Loc.PluralIndex("de", 1, 2) == 0 && Loc.PluralIndex("de", 21, 2) == 1 && Loc.PluralIndex("es", 0, 2) == 1, "");
        var plT = Loc.Load("pl");
        var badPl = plT.Where(kv => kv.Value.Contains('|') && kv.Value.Split('|').Length != 3 && !kv.Key.Contains('|')).Select(kv => kv.Key).ToList();
        check("Idiomas pl: cada plural tem as três formas (1, 2-4, 5+)", badPl.Count == 0, string.Join(" | ", badPl));

        foreach (var code in Translated)
        {
            var t = Loc.Load(code);
            var missing = keys.Where(k => !t.ContainsKey(k)).ToList();
            check($"Idiomas {code}: nenhuma chave em falta", missing.Count == 0, missing.Count + ": " + string.Join(" | ", missing.Take(5)));
            // os marcadores {0} {1}... iguais ao inglês
            var bad = keys.Where(k => t.TryGetValue(k, out var v) && !Same(k, v)).ToList();
            check($"Idiomas {code}: os marcadores {{0}} iguais ao inglês", bad.Count == 0, bad.Count + ": " + string.Join(" | ", bad.Take(3)));
        }

        // plurais: a forma do russo (1, 2-4, 5+)
        var ru = Loc.Load("ru");
        check("Idiomas: Fmt.Count no inglês continua igual", Loc.Lang != "en" || Fmt.Count(1, "account") == "1 account" && Fmt.Count(3, "account") == "3 accounts", "");

        // nenhum texto visível novo fora do mecanismo: Toast e avisos com literal cru
        var raw = new List<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(repo, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains(Path.Combine("src", "Privado")) || f.Contains(Path.Combine("src", "obj")) || f.Contains(Path.Combine("src", "bin"))) continue;
            var lines = File.ReadAllLines(f);
            for (var i = 0; i < lines.Length; i++)
                if (Regex.IsMatch(lines[i], @"\bToast\(\s*\$?""") && !lines[i].Contains("void Toast") && !lines[i].Contains("Toast(\"Demo:"))
                    raw.Add(Path.GetFileName(f) + ":" + (i + 1));
        }
        check("Idiomas: nenhum Toast com texto cru (passa por Loc.T ou Loc.F)", raw.Count == 0, raw.Count + ": " + string.Join(" ", raw.Take(8)));
    }

    static bool Same(string en, string tr)
    {
        static string P(string s) => string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).OrderBy(x => x));
        return P(en) == P(tr);
    }

    internal static HashSet<string> Keys(string repo)
    {
        var p = Process.Start(new ProcessStartInfo("node", $"\"{Path.Combine(repo, "tools", "loc-keys.mjs")}\" --all") { RedirectStandardOutput = true, UseShellExecute = false });
        var json = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return JsonSerializer.Deserialize<string[]>(json).ToHashSet();
    }
}
