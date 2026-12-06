using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;

// Os ícones da app são uma fonte nossa (Pickroute Icons, feita por node tools/icon-font/icons.mjs), à frente da Segoe Fluent
// Icons na chave Icons do Theme.xaml. Falha quando a fonte e o desenho deixam de bater, quando um carácter que a app usa não
// está na fonte (fora os botões da janela), quando a fonte sai do exe, ou quando um ícone da barra pesa muito mais ou muito
// menos tinta do que os outros (os símbolos do Discord e da Steam incluídos). Regras em docs/DESIGN.md (Icons).
static class IconesTests
{
    // Windows' own: the window's buttons; E8BD and E8D4 sit behind Discord's and Steam's symbols and never show
    static readonly string[] SegoeOnly = { "E921", "E922", "E923", "E8BB", "E8BD", "E8D4" };

    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string P(string rel) => Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
        string Txt(string rel) => File.ReadAllText(P(rel)).Replace("\r\n", "\n");

        var theme = Txt("src/Theme.xaml");
        var icons = Regex.Match(theme, "<FontFamily x:Key=\"Icons\">([^<]+)</FontFamily>").Groups[1].Value;
        check("Ícones: a chave Icons é a nossa fonte e depois a Segoe", icons == "pack://application:,,,/Assets/Fonts/#Pickroute Icons, Segoe Fluent Icons, Segoe MDL2 Assets", icons);
        check("Ícones: a fonte vai dentro do exe", Txt("src/ServerRouteTool.csproj").Contains("<Resource Include=\"Assets\\Fonts\\PickrouteIcons.ttf\" />"), "");

        var ttf = P("src/Assets/Fonts/PickrouteIcons.ttf");
        GlyphTypeface face = null;
        try { face = new GlyphTypeface(new Uri(ttf)); } catch { }
        check("Ícones: a fonte abre", face != null, ttf);
        if (face == null) return;
        check("Ícones: a fonte chama-se Pickroute Icons", face.FamilyNames.Values.Contains("Pickroute Icons"), string.Join(",", face.FamilyNames.Values));
        var inFont = face.CharacterToGlyphMap.Keys.Select(c => c.ToString("X4")).ToHashSet();

        // the drawing and the font: the same characters, each once
        var src = Txt("tools/icon-font/icons.mjs");
        var drawn = Regex.Matches(src, @"\{ id: '([\w-]+)', cp: '([0-9A-F]{4})', group: '(\w+)'").Select(m => (Id: m.Groups[1].Value, Cp: m.Groups[2].Value, Group: m.Groups[3].Value)).ToList();
        var twice = drawn.GroupBy(d => d.Cp).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        check("Ícones: cada carácter desenhado uma vez", drawn.Count > 50 && twice.Count == 0, $"{drawn.Count} desenhos; {string.Join(",", twice)}");
        var notBuilt = drawn.Where(d => !inFont.Contains(d.Cp)).Select(d => d.Id).ToList();
        var extra = inFont.Where(c => drawn.All(d => d.Cp != c)).ToList();
        check("Ícones: a fonte é a do icons.mjs (node tools/icon-font/icons.mjs)", notBuilt.Count == 0 && extra.Count == 0, $"falta: {string.Join(",", notBuilt)}; a mais: {string.Join(",", extra)}");
        check("Ícones: um só traço para todos", Regex.Matches(src, @"export const W = [\d.]+;").Count == 1 && !src.Contains("stroke-width"), "");

        // every icon character the app asks for is ours, but for the window's buttons
        var used = new Dictionary<string, string>();
        foreach (var f in Directory.GetFiles(P("src"), "*.xaml", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), "&#x([EF][0-9A-Fa-f]{3});"))
                used.TryAdd(m.Groups[1].Value.ToUpperInvariant(), Path.GetFileName(f));
        foreach (var f in Directory.GetFiles(P("src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Privado{Path.DirectorySeparatorChar}")))
            foreach (var line in File.ReadLines(f))
            {
                var pua = line.Where(c => c >= '' && c <= '').Select(c => ((int)c).ToString("X4")).ToList();
                if (pua.Contains("E000") && pua.Contains("F8FF")) continue;   // the range checks
                foreach (var cp in pua) used.TryAdd(cp, Path.GetFileName(f));
                // and the ones written as an escape ("\uE74A" asked for a Segoe arrow the font didn't have)
                foreach (Match m in Regex.Matches(line, @"\\u(E[0-9A-Fa-f]{3}|F[0-8][0-9A-Fa-f]{2})\b"))
                    used.TryAdd(m.Groups[1].Value.ToUpperInvariant(), Path.GetFileName(f));
            }
        var missing = used.Where(u => !inFont.Contains(u.Key) && !SegoeOnly.Contains(u.Key)).Select(u => $"U+{u.Key} ({u.Value})").ToList();
        check("Ícones: todos os caracteres que a app usa são nossos (fora os botões da janela)", used.Count > 50 && missing.Count == 0, string.Join(", ", missing));
        // E710 (Add in Segoe) is the crosshair and E7C1 (a flag in Segoe) the trophy here: an Add button or a flag takes ours
        // (F8B1, F8B0), or it would draw a crosshair or a trophy
        var odd = new List<string>();
        foreach (var f in Directory.GetFiles(P("src"), "*.xaml", SearchOption.AllDirectories))
            foreach (var line in File.ReadLines(f))
            {
                if (line.Contains("&#xE710;") && !line.Contains("rosshair")) odd.Add($"E710: {line.Trim()[..Math.Min(80, line.Trim().Length)]}");
                if (line.Contains("&#xE7C1;") && !line.Contains("chievement")) odd.Add($"E7C1: {line.Trim()[..Math.Min(80, line.Trim().Length)]}");
            }
        check("Ícones: E710 só para miras e E7C1 só para conquistas (Add é F8B1, a bandeira F8B0)", odd.Count == 0, string.Join(" | ", odd));
        var both = SegoeOnly.Where(inFont.Contains).ToList();
        check("Ícones: os botões da janela continuam os do Windows", both.Count == 0, string.Join(",", both));

        // the same ink in the sidebar: each page's and group's icon at 22 px (2x, as measured in the captures), and Discord's and
        // Steam's symbols at their sizes, within 0.6x and 1.6x of the middle one
        double Ink(string cp)
        {
            var g = face.CharacterToGlyphMap[Convert.ToInt32(cp, 16)];
            return face.GetGlyphOutline(g, 44, 44).GetArea();
        }
        var ink = drawn.Where(d => d.Group is "page" or "group").ToDictionary(d => d.Id, d => Ink(d.Cp));
        double Mark(string data, double box)
        {
            var geo = Geometry.Parse(data);
            var b = geo.Bounds;
            var k = box * 2 / Math.Max(b.Width, b.Height);
            var copy = geo.Clone();
            copy.Transform = new ScaleTransform(k, k);
            return copy.GetArea();
        }
        ink["discord"] = Mark(SRT.Core.PageRegistry.DiscordSymbol, 16);
        ink["steam"] = Mark(SRT.Core.PageRegistry.SteamSymbol, 17);
        var mid = ink.Values.OrderBy(v => v).ElementAt(ink.Count / 2);
        var off = ink.Where(i => i.Value < mid * 0.6 || i.Value > mid * 1.6).Select(i => $"{i.Key} {i.Value:0}").ToList();
        check("Ícones: os da barra pesam a mesma tinta (0,6x a 1,6x do do meio)", off.Count == 0, $"meio {mid:0} px²; fora: {string.Join(", ", off)}");
    }
}
