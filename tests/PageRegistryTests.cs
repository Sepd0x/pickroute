using System.IO;
using SRT;
using SRT.Core;

// O registo das páginas (src/Core/PageRegistry.cs): a barra lateral lê dele e não tem nada fixo no XAML.
static class PageRegistryTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        check("Registo: a barra não tem páginas fixas no XAML", !xaml.Contains("Style=\"{StaticResource Nav}\"") && !xaml.Contains("x:Name=\"NavNet\"")
            && xaml.Contains("<StackPanel x:Name=\"SideNavTop\"") && xaml.Contains("<StackPanel x:Name=\"SideNavBottom\""), "");

        var ids = PageRegistry.All.Select(p => p.Id).ToList();
        check("Registo: as 15 páginas da app", ids.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "Accounts", "Achievements", "Automations", "Cleanup", "Configs", "Connection", "Crosshairs", "Discord", "Idle", "Log", "NetworkTest", "Profiles", "Regions", "Servers", "Settings" }), string.Join(",", ids));
        check("Registo: os grupos", PageRegistry.Find("Connection").Group == NavGroup.Network && PageRegistry.Find("Servers").Group == NavGroup.Network
            && PageRegistry.Find("Regions").Group == NavGroup.Network && PageRegistry.Find("Accounts").Group == NavGroup.Steam && PageRegistry.Find("Profiles").Group == NavGroup.Steam
            && PageRegistry.Find("Configs").Group == NavGroup.CS2 && PageRegistry.Find("Discord").Group == NavGroup.Integrations && PageRegistry.Find("Log").Group == NavGroup.Bottom && PageRegistry.Find("Settings").Group == NavGroup.Bottom, "");
        check("Registo: os módulos das partes com os ids do motor", PageRegistry.Find("Regions").Module == "pickroute.regions" && PageRegistry.Find("Connection").Module == "pickroute.phone"
            && PageRegistry.Find("Servers").Module == "pickroute.phone" && PageRegistry.Find("Accounts").Module == "pickroute.accounts" && PageRegistry.Find("Configs").Module == "pickroute.configs"
            && PageRegistry.Find("Profiles").Module == "pickroute.profiles" && PageRegistry.Find("Log").Module == null && PageRegistry.Find("Settings").Module == null, "");
        check("Registo: os nomes que o teste real e a visita procuram ficam (NavNet...)",
            new[] { "NavNet", "NavServers", "NavRegions", "NavAccounts", "NavConfigs", "NavProfiles", "NavLog", "NavSettings" }.All(a => PageRegistry.All.Any(p => p.AutomationId == a)), "");
        check("Registo: os nomes das páginas da app nas 4 línguas", new[] { "pt-BR", "es", "ru", "tr" }.All(c => Loc.Load(c) is var t
            && PageRegistry.All.All(p => t.ContainsKey(p.Name)) && new[] { NavGroup.Network, NavGroup.Steam, NavGroup.CS2, NavGroup.Automation, NavGroup.Integrations }.All(g => t.ContainsKey(PageRegistry.GroupLook(g).Name))), "");
        check("Registo: por ordem de grupo, o pé no fim", PageRegistry.Shown(_ => true).Select(p => p.Id).SequenceEqual(new[] { "Connection", "Servers", "Regions", "NetworkTest", "Accounts", "Profiles", "Idle", "Achievements", "Cleanup", "Configs", "Crosshairs", "Automations", "Discord", "Log", "Settings" }), "");
        check("Registo: fixadas de origem Connection, Regions e Accounts", PageRegistry.DefaultPinned.SequenceEqual(new[] { "Connection", "Regions", "Accounts" }), "");

        // Um módulo de fora: ícone de um carácter da gama privada, nome até 24 letras, nunca no pé; o texto vem já na língua
        var mod = new PageEntry("example.weekly-drop", "Weekly drop", "", NavGroup.Steam, 5, "Cards this week", "example.weekly-drop");
        check("Registo: um módulo de fora não é traduzido", !mod.Translated && PageRegistry.Find("Regions").Translated, "");
        check("Registo: aceita o módulo certo", PageRegistry.Invalid(mod) == null, PageRegistry.Invalid(mod));
        check("Registo: recusa um ícone que não é da gama privada", PageRegistry.Invalid(mod with { Glyph = "A" }) != null && PageRegistry.Invalid(mod with { Glyph = "" }) != null, "");
        check("Registo: recusa um nome com mais de 24 letras", PageRegistry.Invalid(mod with { Name = new string('a', 25) }) != null && PageRegistry.Invalid(mod with { Name = new string('a', 24) }) == null, "");
        check("Registo: um módulo nunca vai para o pé", PageRegistry.Invalid(mod with { Group = NavGroup.Bottom }) != null, "");
        var changed = 0;
        void Count() => changed++;
        PageRegistry.Changed += Count;
        try
        {
            PageRegistry.Add(mod);
            var added = PageRegistry.Shown(_ => true).Select(p => p.Id).ToList();
            check("Registo: o módulo entra no seu grupo, a seguir às páginas da app", added.IndexOf("example.weekly-drop") == added.IndexOf("Cleanup") + 1 && changed == 1, string.Join(",", added));
            var pinned = new[] { "Connection", "example.weekly-drop", "gone.module", "Log" };
            check("Registo: a fixada de um módulo aparece enquanto ele está ligado", PageRegistry.PinnedShown(pinned, _ => true).Select(p => p.Id).SequenceEqual(new[] { "Connection", "example.weekly-drop" }), "");
            PageRegistry.Remove("example.weekly-drop");
            check("Registo: desligado, a fixada salta-se mas não sai da lista", PageRegistry.PinnedShown(pinned, _ => true).Select(p => p.Id).SequenceEqual(new[] { "Connection" })
                && pinned.Contains("example.weekly-drop") && changed == 2, "");
            var bad = false;
            try { PageRegistry.Add(mod with { Glyph = "A" }); } catch (ArgumentException) { bad = true; }
            check("Registo: Add recusa uma página inválida", bad && PageRegistry.Find("example.weekly-drop") == null, "");
        }
        finally { PageRegistry.Changed -= Count; PageRegistry.Remove("example.weekly-drop"); }
        check("Registo: uma página desligada não aparece (as que ainda não existem também não)", !PageRegistry.Shown(p => p.Id != "Configs").Any(p => p.Id == "Configs"), "");

        // A janela: cada página com o seu elemento, o ecrã das estatísticas pelo id
        var nav = Src("Views", "MainWindow.Nav.cs");
        check("Registo: a janela desenha a barra do registo", nav.Contains("var shown = PageRegistry.Shown(PageOn).ToList();") && nav.Contains("PageRegistry.PinnedShown(Pinned, PageOn)") && Src("MainWindow.xaml.cs").Contains("PageRegistry.Changed +="), "");
        check("Registo: a página aberta acende-se em todos os sítios onde aparece", nav.Contains("foreach (var (b, id) in _navId) b.IsChecked = id == _page;"), "");
        check("Registo: o ecrã das estatísticas é o id da página", MainWindow.TelemetryScreenOf("Connection") == "connection" && MainWindow.TelemetryScreenOf("Settings") == "settings"
            && MainWindow.TelemetryScreenOf("example.weekly-drop") == null, "");
        check("Registo: o tamanho das linhas conta as páginas que há", MainWindow.NavFit(900, 0, 8) == (66, 24) && MainWindow.NavFit(600, 0, 10).Row < MainWindow.NavFit(600, 0, 8).Row, "");
    }
}
