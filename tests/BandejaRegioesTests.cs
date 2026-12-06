#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// O menu do ícone muda as regiões do CS2 (estado, atalhos, presets guardados, Allow all).
// O modelo do menu testa-se sem janela; o caminho é o mesmo da página (as mesmas funções), visto no código.
static class BandejaRegioesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    static string[] Langs => LocTests.Translated;

    public static void Run(Action<string, bool, string> check)
    {
        var eu = new RegionPreset(Guid.NewGuid(), "EU & Dubai", new() { "iad" }, null);
        var night = new RegionPreset(Guid.NewGuid(), "Noite", new() { "iad", "fra" }, null);
        var ready = new MainWindow.TrayRegions("CS2 can play in 22 of 30 regions", true, "Europe", new[] { eu, night }, true);
        var menu = MainWindow.TrayLayout("Protection off", on: false, phone: false, regions: ready);
        var keys = menu.Where(l => l.Key != null).Select(l => l.Key).ToList();
        var pe = MainWindow.PresetKey + eu.Id.ToString("N");
        var pn = MainWindow.PresetKey + night.Id.ToString("N");
        check("Bandeja: o menu tem o estado das regiões, Closest 3, o continente, os presets guardados, Allow all e Regions, antes de Quit",
            keys.SequenceEqual(new[] { "state", "open", "on", "switch", "rejoin", "changeip", "regionsstate", "closest", MainWindow.ContinentKey + "Europe", pe, pn, "allowall", "regions", "quit" }), string.Join(",", keys));
        check("Bandeja: a linha do estado diz o título da página e não se clica", menu.Any(l => l.Key == "regionsstate" && l.Text == "CS2 can play in 22 of 30 regions" && !l.Enabled), "");
        check("Bandeja: os nomes são os dos botões da página", menu.First(l => l.Key == "closest").Text == "Closest 3" && menu.First(l => l.Key == MainWindow.ContinentKey + "Europe").Text == "Europe only"
            && menu.First(l => l.Key == "allowall").Text == "Allow all" && menu.First(l => l.Key == pe).Text == "EU & Dubai", "");
        check("Bandeja: três separadores (as regiões num grupo seu)", menu.Count(l => l.Text == null) == 3, "");
        check("Bandeja: sem o estado das regiões o menu é o de antes", MainWindow.TrayLayout("x", false, false).Where(l => l.Key != null).Select(l => l.Key)
            .SequenceEqual(new[] { "state", "open", "on", "switch", "rejoin", "changeip", "regions", "quit" }), "");

        // A lista ainda não carregou: como os botões da página, os atalhos e os presets ficam cinzentos; Allow all segue AllowAllEnabled
        var loading = new MainWindow.TrayRegions(MainWindow.TrayRegionLine(0, 0, false, false, loading: true), false, null, new[] { eu }, MainWindow.AllowAllEnabled(false, false, 8, false));
        var lm = MainWindow.TrayLayout("x", false, false, regions: loading);
        check("Bandeja: sem a lista, Closest 3 e os presets cinzentos, o continente não aparece", !lm.First(l => l.Key == "closest").Enabled && !lm.First(l => l.Key == pe).Enabled && lm.All(l => MainWindow.TrayContinent(l.Key) == null), "");
        check("Bandeja: sem a lista e com regiões desligadas, Allow all continua a funcionar (A5)", lm.First(l => l.Key == "allowall").Enabled
            && !MainWindow.AllowAllEnabled(false, false, 0, false), "");
        check("Bandeja: sem a lista a linha diz o que a página diz", MainWindow.TrayRegionLine(0, 0, false, false, true) == "Loading regions…"
            && MainWindow.TrayRegionLine(0, 3, false, false, false) == "Couldn't load the regions", "");
        check("Bandeja: com a lista a linha é o título da página (CS2 não encontrado, regra falhada, tudo permitido)",
            MainWindow.TrayRegionLine(30, 8, false, false, false) == MainWindow.RegionsTitle(22, 30, false, false)
            && MainWindow.TrayRegionLine(30, 8, false, true, false) == MainWindow.RegionsTitle(22, 30, false, true)
            && MainWindow.TrayRegionLine(30, 8, true, false, false) == MainWindow.RegionsTitle(22, 30, true, false)
            && MainWindow.TrayRegionLine(30, 0, false, false, false) == "All 30 regions allowed: CS2 picks as usual", MainWindow.TrayRegionLine(30, 8, false, true, false));

        // Cada linha corre o seu comando; a do estado não tem
        var ran = new List<string>();
        var items = MainWindow.TrayItems("x", false, false, ran.Add, regions: ready);
        check("Bandeja: a linha do estado das regiões não tem comando (cinzenta)", items.First(i => i.Text == ready.Line) is { Run: null } st && Tray.MenuFlags(st).Flags == Tray.MfGrayed, "");
        foreach (var t in new[] { "Closest 3", "Europe only", "EU & Dubai", "Allow all", "Regions" }) items.First(i => i.Text == t).Run!();
        check("Bandeja: cada linha corre o seu comando, Regions continua a abrir a página", ran.SequenceEqual(new[] { "closest", MainWindow.ContinentKey + "Europe", pe, "allowall", "regions" }), string.Join(",", ran));
        check("Bandeja: as chaves dos presets dão o id e só elas mudam regiões além dos atalhos",
            MainWindow.TrayPresetId(pe) == eu.Id && MainWindow.TrayPresetId("preset:xyz") == null && MainWindow.TrayPresetId("regions") == null
            && MainWindow.TrayChangesRegions("closest") && MainWindow.TrayChangesRegions(pn) && !MainWindow.TrayChangesRegions("regions") && !MainWindow.TrayChangesRegions("quit"), "");
        check("Bandeja: um & no nome do preset aparece como & (no Windows marca a tecla da linha)", Tray.MenuText("EU & Dubai") == "EU && Dubai" && Tray.MenuText(null) == null
            && Src("Core", "Tray.cs").Contains("MenuText(items[i].Text)"), "");

        // O mesmo caminho que a página: as mesmas funções, a mesma verificação, as mesmas mensagens
        var regions = Src("Views", "MainWindow.Regions.cs");
        var trayCs = Src("Views", "MainWindow.Tray.cs");
        var cmd = Body(trayCs, "async Task TrayRegionCommand(string key)");
        check("Bandeja: a página e a bandeja chamam as mesmas funções",
            regions.Contains("void RegionsClosest_Click(object sender, RoutedEventArgs e) => _ = Closest3(_regionGame);")
            && regions.Contains("if (RegionsContinentBtn.Tag is string c) _ = ContinentOnly(_regionGame, c);")
            && regions.Contains("async void RegionsAllowAll_Click(object sender, RoutedEventArgs e) { if (await AllowAll(_regionGame)) Mark(sender as FrameworkElement, \"All allowed\"); }")
            && Src("Views", "MainWindow.RegionPresets.cs").Contains("if (RegionPresetPicker.SelectedItem is RegionPreset preset && await ApplyRegionPresetNow(_regionGame, preset)) Mark(sender as FrameworkElement, \"Applied\");")
            && cmd.Contains("await Closest3(state, measureFirst: true, stillWanted: () => _trayAsks.Latest(ask))") && cmd.Contains("_ when TrayContinent(key) is string continent => await ContinentOnly(state, continent)")
            && cmd.Contains("await AllowAll(state)") && cmd.Contains("await ApplyRegionPresetNow(state, preset)"), "");
        check("Bandeja: a bandeja muda sempre as regiões do CS2, seja qual for o jogo na página", cmd.Contains("var state = _cs2Regions;"), "");
        check("Bandeja: sem lista diz o mesmo que a página (No regions yet), também no Closest 3 e no continente",
            Body(regions, "async Task<bool> Closest3(").Contains("if (NoRegionList(state)) return false;")
            && Body(regions, "async Task<bool> ContinentOnly(").Contains("if (NoRegionList(state) || continent == null) return false;"), "");
        check("Bandeja: CS2 não encontrado e o erro da Firewall chegam à bandeja (Speaks), não só ao jogo da página",
            regions.Contains("if (!quiet && Speaks(state)) Toast(state.Error, false);") && regions.Contains("if (!quiet && Speaks(state)) Toast(state.Error, Tone.Error);")
            && regions.Contains("bool Speaks(RegionGameState state) => state != null && (state == _regionGame || state == _trayRegionsAsked);")
            && cmd.Contains("_trayRegionsAsked = state;") && cmd.Contains("finally { if (_trayAsks.Latest(ask)) _trayRegionsAsked = null; }"), "");
        check("Bandeja: com a proteção ligada e sem telemóvel o Closest 3 mede pelo mesmo caminho e diz o mesmo que a página",
            Body(regions, "async Task<bool> Closest3(").Contains("await PingRegions(quiet: true, state);")
            // a mesma mensagem da página, agora com o que a ronda mediu (ClosestOfRound)
            && Body(regions, "async Task<bool> Closest3(").Contains("ClosestText(pick.Measured, pick.Valid, MeasureFirst)"), "");
        check("Bandeja: as estatísticas contam Tray_preset, nunca o id nem o nome do preset",
            Body(trayCs, "void TrayCommand(string key)").Contains("key = TrayPresetId(line) != null ? \"preset\" : TrayContinent(line) != null ? \"continent\" : line;"), "");
        check("Bandeja: o menu lê as regiões de cada vez que abre", trayCs.Contains("_quickWho, PhoneKnown, TrayRegionsNow());"), "");
        check("Bandeja: os textos do menu estão nas 4 línguas", Langs.All(c => Loc.Load(c) is var t && new[] { "Closest 3", "{0} only", "Allow all", "Loading regions…", "Couldn't load the regions", "Europe" }.All(t.ContainsKey)), "");
    }
}
