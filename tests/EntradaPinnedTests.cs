#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Quem atualiza vê uma vez o ecrã do que é novo com um interruptor por página, marcado como já usa, e nada muda sem Save; Crosshairs
// e Discord passam a ter interruptor (ligados para quem já os tinha); o Pinned edita-se no lápis, no botão direito e em Settings.
static class EntradaPinnedTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Group(string xaml, string header)
    {
        var at = xaml.IndexOf("Header=\"" + header + "\"", StringComparison.Ordinal);
        if (at < 0) return "";
        var end = xaml.IndexOf("</HeaderedContentControl>", at, StringComparison.Ordinal);
        return end < 0 ? xaml[at..] : xaml[at..end];
    }

    public static void Run(Action<string, bool, string> check)
    {
        PartesNovas(check);
        Instalacao(check);
        EcraNovidades(check);
        Pinned(check);
    }

    // Crosshairs e Discord: um interruptor cada, ligados para quem já tinha a app
    static void PartesNovas(Action<string, bool, string> check)
    {
        var old = "{\"Mode\":\"servers\",\"PartSteamGames\":false,\"IpHistory\":[]}";
        check("Módulos: umas definições da 1.1 (sem os campos novos) têm Crosshairs e Discord ligados",
            Store.TryParse(old, out Settings? o) && o!.Parts.Crosshairs && o.Parts.Discord && new Settings().Parts == Parts.All, "");
        var s = new Settings();
        s.SetPart(AppPart.Crosshairs, false);
        s.SetPart(AppPart.Discord, false);
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-modulos-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "settings.json");
        Store.Save(file, s);
        var back = Store.Load(file, () => new Settings());
        check("Módulos: desligar Crosshairs e Discord fica guardado e o resto não mexe",
            !s.Parts.Crosshairs && !s.Parts.Discord && s.Parts.Phone && s.Parts.Accounts && s.PartCrosshairs == false
            && !back.Parts.Crosshairs && !back.Parts.Discord && back.Parts.Phone, "");
        try { Directory.Delete(dir, true); } catch { }
        check("Módulos: Crosshairs e Discord saem da barra lateral quando desligados",
            MainWindow.PartOfPage("Crosshairs") == AppPart.Crosshairs && MainWindow.PartOfPage("Discord") == AppPart.Discord
            && !MainWindow.NavShown(s.Parts, "Crosshairs") && !MainWindow.NavShown(s.Parts, "Discord") && MainWindow.NavShown(Parts.All, "Discord")
            && MainWindow.NavShown(s.Parts, "NetworkTest") && MainWindow.NavShown(s.Parts, "Automations"), "");
        check("Módulos: com a página do Discord desligada nada vai para o Discord, mesmo com o Rich Presence ligado",
            !MainWindow.DiscordSends(true, s.Parts) && MainWindow.DiscordSends(true, Parts.All) && !MainWindow.DiscordSends(false, Parts.All)
            && Src("Views", "MainWindow.Extras.cs").Contains("if (!DiscordSends(_s.DiscordPresence, _s.Parts)")
            && Src("Views", "MainWindow.Parts.cs").Contains("else if (part == AppPart.Discord) StopDiscord();"), "");
        var p = Parts.All.With(AppPart.Crosshairs, false);
        check("Módulos: With e Has conhecem as partes novas", !p.Has(AppPart.Crosshairs) && p.Has(AppPart.Discord) && p.With(AppPart.Crosshairs, true) == Parts.All, "");

        var xaml = Src("MainWindow.xaml");
        var more = Group(xaml, "More pages");
        check("Settings > Modules: More pages tem os dois interruptores e o What's new, no máximo 7 coisas",
            more.Contains("x:Name=\"PartCrosshairsBox\"") && more.Contains("Tag=\"Crosshairs\"") && more.Contains("x:Name=\"PartDiscordBox\"") && more.Contains("Tag=\"Discord\"")
            && more.Contains("x:Name=\"ModulesWhatsNewBtn\"") && more.Contains("Click=\"AboutWhatsNew_Click\"")
            && Regex.Matches(more, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count <= 7
            && MainWindow.ModuleGroups.Contains("More pages") && MainWindow.SectionOf("More pages") == "Modules", "");
        check("Settings > Modules: o grupo Pages fica como estava (7 interruptores)", Regex.Matches(Group(xaml, "Pages"), "<CheckBox\\b").Count == 7, "");
    }

    // O instalador: a mistura só de rede deixa Crosshairs e Discord de fora; a linha guarda-os
    static void Instalacao(Action<string, bool, string> check)
    {
        var net = Setup.PartsOf(SetupProfile.Network);
        check("Instalação: Network essentials sem Crosshairs nem Discord; CS2 player e Everything com eles",
            !net.Crosshairs && !net.Discord && Setup.PartsOf(SetupProfile.Player).Crosshairs && Setup.PartsOf(SetupProfile.Player).Discord
            && Setup.PartsOf(SetupProfile.Everything) == Parts.All with { SteamGames = true, Achievements = true }, "");
        var c = new Setup.Choices("auto", Setup.PartsOf(SetupProfile.Player).With(AppPart.Discord, false), false);
        var line = Setup.ToText(c);
        check("Instalação: a linha leva crosshairs e deixa discord de fora quando desligado, e lê-se igual",
            line.Contains("crosshairs") && !line.Contains("discord") && Setup.Parse(line)?.Parts == c.Parts, line);
        check("Instalação: o passo das páginas tem os dois interruptores novos e já não diz que estão sempre lá",
            SetupWindow.PartRows.Any(r => r.Part == AppPart.Crosshairs) && SetupWindow.PartRows.Any(r => r.Part == AppPart.Discord)
            && !Src("Views", "SetupWindow.cs").Contains("Crosshairs, Discord, Log and Settings are always available"), "");
    }

    // O ecrã do que é novo: um interruptor por página, como a pessoa a tem, e nada muda sem Save
    static void EcraNovidades(Action<string, bool, string> check)
    {
        var now = new Settings().Parts;   // quem atualiza da 1.1.1: Idle e Achievements desligados
        check("What's new: Not now não muda nada; Save sem mexer também não",
            MainWindow.WhatsNewChanges(now, null).Count == 0 && MainWindow.WhatsNewChanges(now, now).Count == 0, "");
        var picked = WhatsNew.Picked(now, new Dictionary<AppPart, bool> { [AppPart.SteamGames] = true, [AppPart.Discord] = false });
        var ch = WhatsNew.Changes(now, picked);
        check("What's new: Save liga e desliga só o que mudou, uma parte de cada vez",
            ch.Count == 2 && ch.Contains((AppPart.SteamGames, true)) && ch.Contains((AppPart.Discord, false)) && picked.Phone && picked.Accounts, string.Join(",", ch));
        check("What's new: uma parte que o ecrã não mostra fica como estava", WhatsNew.Picked(now, new Dictionary<AppPart, bool>()) == now, "");
        check("What's new: as outras páginas não repetem as novas e todas as partes têm o seu interruptor no ecrã",
            WhatsNew.OthersFor("1.2.0").All(o => !WhatsNew.For("1.2.0").Any(n => n.Part == o.Part))
            && Enum.GetValues<AppPart>().All(p => WhatsNew.For("1.2.0").Concat(WhatsNew.OthersFor("1.2.0")).Any(i => i.Part == p)), "");
        check("What's new: diz as coisas novas sem interruptor numa linha à parte", WhatsNew.AlsoFor("1.2.3") != null && WhatsNew.AlsoFor("9.9.0") == null, "");
        var cs = Src("Views", "MainWindow.WhatsNew.cs");
        check("What's new: cada mudança passa pelo SetPart (como Settings > Modules), com o Log a dizer o quê",
            cs.Contains("foreach (var (part, on) in changes) SetPart(part, on, \"What's new\");") && cs.Contains("new WhatsNewWindow(version, _s.Parts, _protOn, PageSettings.Resources)"), "");

        Exception? err = null;
        Dictionary<AppPart, bool>? start = null, flipped = null, held = null;
        bool folded = false;
        Parts? saved = null;
        var th = new Thread(() =>
        {
            try
            {
                var w = new WhatsNewWindow("1.2.0", now);
                start = w.SwitchStates();
                folded = w.OthersFolded;
                w.Flip(AppPart.SteamGames);
                flipped = w.SwitchStates();
                saved = w.Saved;
                var h = new WhatsNewWindow("1.2.0", now, phoneHeld: true);
                h.Flip(AppPart.Phone);
                held = h.SwitchStates();
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("What's new: os interruptores começam como a pessoa tem (Idle desligado, Crosshairs ligado) e as outras páginas dobradas",
            err == null && start != null && !start[AppPart.SteamGames] && start[AppPart.Crosshairs] && start[AppPart.Phone] && start.Count == Enum.GetValues<AppPart>().Length && folded,
            err?.Message ?? "");
        check("What's new: mexer num interruptor não grava nada antes do Save", err == null && flipped![AppPart.SteamGames] && saved == null, "");
        check("What's new: com a proteção ligada o interruptor do telemóvel não desliga", err == null && held![AppPart.Phone], "");
    }

    // O Pinned: lápis, botão direito, Settings > Appearance e a janela de editar
    static void Pinned(Action<string, bool, string> check)
    {
        check("Pinned: subir e descer, preso nas pontas; uma página que não está fixada não mexe",
            MainWindow.PinMoved(["a", "b", "c"], "c", -1).SequenceEqual(["a", "c", "b"]) && MainWindow.PinMoved(["a", "b", "c"], "a", -1).SequenceEqual(["a", "b", "c"])
            && MainWindow.PinMoved(["a", "b", "c"], "c", 1).SequenceEqual(["a", "b", "c"]) && MainWindow.PinMoved(["a", "b"], "x", 1).SequenceEqual(["a", "b"])
            && MainWindow.PinMoved(null!, "Accounts", -1).SequenceEqual(["Connection", "Accounts", "Regions"]), "");
        check("Pinned: guardar mantém no fim as páginas fixadas que agora não aparecem (um módulo desligado)",
            MainWindow.PinnedSaved(["Connection", "Idle", "Regions"], ["Regions", "Connection"], ["Connection", "Regions", "Accounts"]).SequenceEqual(["Regions", "Connection", "Idle"])
            && MainWindow.PinnedSaved(null!, [], ["Connection", "Regions", "Accounts"]).Count == 0, "");

        string[] abc = ["a", "b", "c"];
        check("Pinned a arrastar: para cima de outra fixada (metade de cima antes, de baixo depois), para o título (primeira), para fora (desafixa)",
            MainWindow.PinDrop(abc, "c", true, "a", false, false).SequenceEqual(["c", "a", "b"]) && MainWindow.PinDrop(abc, "c", true, "a", false, true).SequenceEqual(["a", "c", "b"])
            && MainWindow.PinDrop(abc, "x", false, null, true, false).SequenceEqual(["x", "a", "b", "c"]) && MainWindow.PinDrop(abc, "c", true, null, false, false).SequenceEqual(["a", "b"])
            && MainWindow.PinDrop(abc, "x", false, "b", false, true).SequenceEqual(["a", "b", "x", "c"]), "");
        check("Pinned a arrastar: uma página não fixada largada fora de Pinned não muda nada",
            MainWindow.PinDrop(abc, "x", false, null, false, false).SequenceEqual(abc), "");
        check("Pinned a arrastar: uma fixada largada sobre si própria fica onde estava (não sai de Pinned)",
            MainWindow.PinDrop(abc, "b", true, "b", false, false).SequenceEqual(abc) && MainWindow.PinDrop(abc, "b", true, "b", false, true).SequenceEqual(abc)
            && MainWindow.PinDrop(abc, "b", true, "b", true, false).SequenceEqual(["b", "a", "c"]), "");

        var nav = Src("Views", "MainWindow.Nav.cs");
        check("Pinned a arrastar: cada página da barra (listas e mosaicos) arrasta, a barra aceita o largar e Pinned fica mesmo vazio",
            nav.Contains("DragSource(b, p.Id, pinnedCopy: !main);") && nav.Contains("SideNavTop.AllowDrop = true;") && nav.Contains("SideNavTop.Drop += (_, e) => NavDrag(e, drop: true);")
            && !nav.Contains("if (pinned.Count > 0)") && nav.Contains("Loc.T(\"Drag a page here to pin it\")"), "");
        check("Pinned: cada página da barra tem o menu do botão direito (fixar, subir, descer, editar), nas listas e nos mosaicos",
            nav.Contains("b.ContextMenu = NavMenu(p);")
            && nav.IndexOf("b.ContextMenu = NavMenu(p)", StringComparison.Ordinal) < nav.IndexOf("if (!_listNow || p.Group == NavGroup.Bottom) return b;", StringComparison.Ordinal)
            && nav.Contains("Loc.T(\"Move up\")") && nav.Contains("Loc.T(\"Move down\")") && nav.Contains("Loc.T(\"Edit pinned pages…\")"), "");
        check("Pinned: o título tem o lápis na lista e a etiqueta dos mosaicos abre o editor",
            nav.Contains("_listNow ? PinnedHeadWithEdit((ToggleButton)pinHead) : pinHead") && nav.Contains("Style = (Style)FindResource(\"NavPinnedLabel\")")
            && Regex.Matches(nav, "SetAutomationId\\((edit|b), \"PinnedEdit\"\\)").Count == 2 && Src("Theme.xaml").Contains("x:Key=\"NavPinnedLabel\""), "");
        var appearance = Group(Src("MainWindow.xaml"), "Appearance");
        check("Pinned: Settings > Appearance tem Edit pinned pages", appearance.Contains("x:Name=\"PinnedEditBtn\"") && appearance.Contains("Click=\"PinnedEdit_Click\"")
            && nav.Contains("void PinnedEdit_Click("), "");

        Exception? err = null;
        List<string>? afterToggle = null, afterMove = null, afterReset = null, saved = null;
        var th = new Thread(() =>
        {
            try
            {
                var pages = PageRegistry.Shown(p => p.Id != "Idle" && p.Id != "Achievements").ToList();
                var w = new PinnedWindow(pages, ["Connection", "Idle", "Regions"], p => p.Name);
                w.Toggle("Crosshairs");
                afterToggle = w.Working.ToList();
                w.MoveBy("Crosshairs", -1);
                afterMove = w.Working.ToList();
                w.SaveNow();
                saved = w.Saved;
                w.Reset();
                afterReset = w.Working.ToList();
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Pinned: a janela fixa no fim, sobe, guarda com a página escondida no fim, e Reset volta às três",
            err == null && afterToggle!.SequenceEqual(["Connection", "Regions", "Crosshairs"]) && afterMove!.SequenceEqual(["Connection", "Crosshairs", "Regions"])
            && saved!.SequenceEqual(["Connection", "Crosshairs", "Regions", "Idle"]) && afterReset!.SequenceEqual(PageRegistry.DefaultPinned),
            err?.Message ?? string.Join(",", saved ?? new()));
    }
}
