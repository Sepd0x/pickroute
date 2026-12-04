using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Correções da barra lateral A depois da crítica contra a 1.1.1: as fixadas da imagem aprovada, os grupos que se lembram, o
// Page settings de Servers inteiro, o teclado e o UI Automation nas peças novas, e as medidas das fichas.
static class BarraCorrecoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var nav = Src("Views", "MainWindow.Nav.cs");
        var models = Src("Models.cs");

        // H1: Connection, Regions e Accounts fixadas de origem (Accounts e Profiles a um clique, como na 1.1.1)
        check("Barra H1: fixadas de origem Connection, Regions e Accounts", PageRegistry.DefaultPinned.SequenceEqual(new[] { "Connection", "Regions", "Accounts" }), "");
        check("Barra H1: quem já escolheu as suas fica com elas", MainWindow.PinToggled(new[] { "Connection", "Regions", "Servers" }, "Configs").SequenceEqual(new[] { "Connection", "Regions", "Servers", "Configs" })
            && PageRegistry.PinnedShown(new[] { "Servers" }, _ => true).Select(p => p.Id).SequenceEqual(new[] { "Servers" }), "");
        check("Barra H1: as fichas abertas guardam-se entre arranques", models.Contains("public List<string> NavTilesOpen { get; set; }")
            && nav.Contains("_s.NavTilesOpen") && !nav.Contains("readonly HashSet<NavGroup> _tilesOpen"), "");
        check("Barra H1: abrir e fechar uma ficha guarda", MainWindow.TilesToggled(null, NavGroup.Steam, true).SequenceEqual(new[] { "Steam" })
            && MainWindow.TilesToggled(new[] { "Steam", "Network" }, NavGroup.Steam, false).SequenceEqual(new[] { "Network" })
            && MainWindow.TilesToggled(new[] { "Steam" }, NavGroup.Steam, true).SequenceEqual(new[] { "Steam" }), "");

        // H2: o Page settings de Servers volta a ter o Protection, em primeiro, como a página inteira tinha antes
        check("Barra H2: Page settings de Servers com o Protection em primeiro", MainWindow.PageSettingsGroups["servers"][0] == "Protection"
            && MainWindow.GroupShown("Protection", MainWindow.PageSettingsGroups["servers"]), "");
    }
}
