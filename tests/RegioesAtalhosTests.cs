#nullable enable
using CultureInfo = System.Globalization.CultureInfo;
using System.IO;
using System.Reflection;
using SRT;
using SRT.Core;

// Regions: presets e atalhos com cidades que saíram da lista, a leitura de hora a hora, a bandeja só confirma o que foi aplicado,
// o Closest 3 do menu e o limite do aviso de dados. O que é novo lê-se por reflexão e no código, para o ficheiro compilar também
// no código de antes e aí falhar.
static class RegioesAtalhosTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    static object? Static(Type t, string name, params object?[] a)
    {
        try { return t.GetMethod(name, BindingFlags.Public | BindingFlags.Static)?.Invoke(null, a); }
        catch (TargetInvocationException e) { throw e.GetBaseException(); }
    }

    static RegionInfo City(string id, string continent = "Europe", params string[] ips) =>
        new(id, id, null, null, continent, new[] { id }, ips.Length > 0 ? ips : new[] { "192.0.2." + (Math.Abs(id.GetHashCode()) % 250 + 1) });

    static string[] Langs => LocTests.Translated;

    public static void Run(Action<string, bool, string> check)
    {
        // ---------------- Presets: "Só Madrid" guardado com 30 cidades; Madrid sai e entram 4 novas (33 sem ela)
        var before = Enumerable.Range(1, 30).Select(i => $"cidade{i}").ToList();
        var only = new RegionPreset(Guid.NewGuid(), "Uma cidade", before.Skip(1).ToList(), new() { before[0] });
        var after = before.Skip(1).Concat(new[] { "nova1", "nova2", "nova3", "nova4" })
            .Select((id, i) => new RegionInfo(id, id, null, null, "Europe", new[] { id }, new[] { $"192.0.2.{i + 1}" })).ToList();
        var r1 = RegionPresets.Resolve(only, after);
        check("Presets: um preset de uma só cidade que saiu da lista não muda nada (nunca abre as cidades novas)", r1 == null,
            $"cidades abertas pelo preset={(r1 == null ? 0 : after.Count - r1.Value.Blocked.Count)}");
        var gone = typeof(RegionPresets).GetMethod("KeptGone");
        check("Presets: KeptGone diz que foi por isso (para o aviso certo)", gone != null && (bool)gone.Invoke(null, new object[] { only, after })!
            && !(bool)gone.Invoke(null, new object[] { only with { Keep = null }, after })!, "");

        var continent = new RegionPreset(Guid.NewGuid(), "Só Ásia", new() { "fra" }, new() { Regions.ContinentKey("Asia") });
        var euOnly = new[] { City("fra"), City("mad"), City("par") };
        check("Presets: um preset de continente sem nenhuma região desse continente também não muda nada",
            RegionPresets.Resolve(continent, euOnly) == null, "");

        var two = new RegionPreset(Guid.NewGuid(), "Madrid e Paris", new() { "fra" }, new() { "mad", "par" });
        var noMad = new[] { City("fra"), City("par"), City("nova") };
        check("Presets: com uma das cidades guardadas ainda na lista, o atalho fica só nela e as novas ficam fora",
            RegionPresets.Resolve(two, noMad)?.Blocked.SetEquals(new[] { "fra", "nova" }) == true, "");
        var manual = new RegionPreset(Guid.NewGuid(), "À mão", new() { "fra" }, null);
        check("Presets: um preset sem atalho (à mão) continua como antes", RegionPresets.Resolve(manual, noMad)?.Blocked.SetEquals(new[] { "fra" }) == true, "");

        // ---------------- O mesmo no atalho vivo: "Only this region" em A, A sai e entram 4 novas
        var shortcut = typeof(MainWindow).GetMethod("ShortcutSet", BindingFlags.Public | BindingFlags.Static);
        HashSet<string>? Live(IEnumerable<RegionInfo> infos, IEnumerable<string> keep) =>
            shortcut?.Invoke(null, new object[] { infos, keep }) as HashSet<string>;
        var liveGone = Live(after, new[] { before[0] });
        check("Atalho vivo: com a cidade do atalho fora da lista, as cidades novas ficam fora (nenhuma abre sem ser escolhida)",
            liveGone != null && after.All(r => liveGone.Contains(r.Id)) && Regions.BlocksAll(after, liveGone),
            $"abertas={(liveGone == null ? -1 : after.Count(r => !liveGone.Contains(r.Id)))}");
        check("Atalho vivo: com a cidade ainda na lista, o atalho fica como antes (só ela ligada, as novas fora)",
            Live(noMad, new[] { "par" })?.SetEquals(new[] { "fra", "nova" }) == true && Live(noMad, new[] { "mad", "par" })?.SetEquals(new[] { "fra", "nova" }) == true, "");
        var keepBody = Body(Src("Views", "MainWindow.Regions.cs"), "bool KeepShortcut(");
        check("Atalho vivo: KeepShortcut usa ShortcutSet e já não sai antes de pôr as novas fora", keepBody.Contains("var now = ShortcutSet(state.Infos, keep);")
            && !keepBody.Contains("The saved set stays.") && keepBody.Contains("Pick again."), "");

        var presets = Src("Views", "MainWindow.RegionPresets.cs");
        var apply = Body(presets, "async Task<bool?> ApplyRegionPreset(");
        const string text = "The regions this preset kept on aren't in Valve's list any more, so nothing changed. Pick the regions again and save the preset.";
        check("Presets: o aviso diz que nada mudou e pede outra escolha, e o Log diz qual preset", apply.Contains("KeptGone(") && apply.Contains(text)
            && apply.Contains("Log.Warn($\"Regions: the preset"), "");
        var langs = Langs.Select(l => (l, Loc.Load(l))).ToList();
        check("Presets: o aviso novo existe nas quatro línguas", langs.All(x => x.Item2.TryGetValue(text, out var v) && !string.IsNullOrWhiteSpace(v) && v != text),
            string.Join(",", langs.Where(x => !x.Item2.ContainsKey(text)).Select(x => x.l)));

        // ---------------- Um atalho que hoje não bloqueia nada (Ping under com as 30 abaixo) continua a ler a lista de hora a hora
        var now = new DateTime(2026, 11, 29, 20, 0, 0);
        bool? Due(int blocked, int kept, bool pending, bool loading, bool pinging, DateTime tried) =>
            Static(typeof(MainWindow), "RefreshDue", blocked, kept, pending, loading, pinging, now, tried) as bool?;
        check("Leitura de hora a hora: sem bloqueios mas com um atalho guardado, a leitura de hora a hora acontece", Due(0, 30, false, false, false, now.AddHours(-1)) == true, "");
        check("Leitura de hora a hora: o resto fica como antes (bloqueios, preset à espera, nada guardado, a carregar ou a medir, antes da hora)",
            Due(5, 0, false, false, false, now.AddHours(-1)) == true && Due(0, 0, true, false, false, now.AddMinutes(-2)) == true
            && Due(0, 0, false, false, false, now.AddHours(-2)) == false && Due(5, 30, false, true, false, now.AddHours(-2)) == false
            && Due(5, 30, false, false, true, now.AddHours(-2)) == false && Due(0, 30, false, false, false, now.AddMinutes(-59)) == false, "");
        var regions = Src("Views", "MainWindow.Regions.cs");
        check("Leitura de hora a hora: a verificação dos 30 s usa RefreshDue com os IDs do atalho", Body(regions, "async Task KeepRegionRule(").Contains("RefreshDue(blocked.Count, state.Settings.RegionsKeep?.Count ?? 0"), "");

        // ---------------- A bandeja só confirma o preset que SetBlocked aplicou
        check("Bandeja: ApplyRegionPreset devolve o resultado de SetBlocked (antes dizia true mesmo recusado)",
            apply.Contains("return await SetBlocked(selection.Blocked") && !apply.Contains("return true;"), "");
        check("Bandeja: Apply na página e no menu só dá true quando a seleção foi aplicada", Body(presets, "async Task<bool> ApplyRegionPresetNow(")
            .Contains("== true"), "");
        check("Bandeja: o preset de arranque continua a parar a leitura da lista quando foi tentado (como antes)",
            Body(presets, "async Task<bool> ApplyPendingRegionPreset(") is var pending && pending.Contains("var applied = await ApplyRegionPreset(state, preset, onStart: true);")
            && pending.Contains("return applied != null;"), "");
        // Depois de Undo system changes o preset de arranque não volta a pôr a regra das regiões (como o --restore)
        check("Undo: depois de Undo system changes o preset de arranque fica parado",
            MainWindow.StartPresetHeld(false, systemUndone: true) && MainWindow.StartPresetHeld(true, false) && !MainWindow.StartPresetHeld(false, false), "");
        check("Undo: o jogo a abrir e o preset à espera perguntam os dois por SystemUndone",
            Body(presets, "async Task<bool> ApplyPendingRegionPreset(").Contains("if (StartPresetHeld(_restored, _s.SystemUndone)")
            && Body(presets, "async void RegionGameStarted(").Contains("if (StartPresetHeld(_restored, _s.SystemUndone)"), "");
        var tray = Src("Views", "MainWindow.Tray.cs");
        check("Bandeja: o menu continua a pedir também state.Error nulo", Body(tray, "async Task TrayRegionCommand(").Contains("await ApplyRegionPresetNow(state, preset) && state.Error == null"), "");

        // ---------------- Um Closest 3 do menu à espera da medição não desfaz uma escolha feita depois na página
        var later = typeof(MainWindow).GetMethod("LaterPick", BindingFlags.Public | BindingFlags.Static);
        check("Closest 3: LaterPick vê uma escolha feita durante a medição", later != null && (bool)later.Invoke(null, new object[] { 4, 5 })!
            && !(bool)later.Invoke(null, new object[] { 4, 4 })!, "");
        var closest = Body(regions, "async Task<bool> Closest3(");
        check("Closest 3: Closest 3 lê o contador antes de medir e não muda nada se houve outra escolha", closest.Contains("var picks = state.Picks;")
            && closest.IndexOf("var picks = state.Picks;", StringComparison.Ordinal) < closest.IndexOf("await PingRegions(", StringComparison.Ordinal)
            && closest.Contains("LaterPick(picks, state.Picks)") && closest.IndexOf("LaterPick(", StringComparison.Ordinal) < closest.IndexOf("ClosestOfRound(", StringComparison.Ordinal), "");
        check("Closest 3: cada escolha (SetBlocked e Allow all sem lista) conta", Body(regions, "async Task<bool> SetBlocked(").Contains("state.Picks++;")
            && Body(regions, "async Task<bool> AllowAllWithoutList(").Contains("state.Picks++;"), "");
        check("Closest 3: continua a desistir quando houve outra escolha no menu", closest.Contains("stillWanted?.Invoke() == false"), "");

        // ---------------- O limite do aviso de dados é o que a caixa mostra
        var limit = MainWindow.DataWarnGbOf("0,04");
        var shown = limit.ToString("0.#", CultureInfo.InvariantCulture);
        check("Aviso de dados: \"0,04\" fica um aviso ativo e a caixa mostra esse mesmo valor", limit > 0 && limit == MainWindow.DataWarnGbOf(shown),
            $"guardado={limit.ToString(CultureInfo.InvariantCulture)}, mostrado={shown}");
        var values = new[] { "0,04", "0.05", "0.14", "1,25", "2.96", "7", "9999.99" };
        check("Aviso de dados: em qualquer valor, guardar e mostrar dão o mesmo (uma casa decimal)", values.All(v =>
            MainWindow.DataWarnGbOf(v) is var g && g == MainWindow.DataWarnGbOf(g.ToString("0.#", CultureInfo.InvariantCulture))),
            string.Join(",", values.Select(v => MainWindow.DataWarnGbOf(v).ToString(CultureInfo.InvariantCulture))));
        check("Aviso de dados: 0 continua a desligar e o resto como antes", MainWindow.DataWarnGbOf("0") == 0 && MainWindow.DataWarnGbOf("0,0") == 0
            && MainWindow.DataWarnGbOf("1,5") == 1.5 && MainWindow.DataWarnGbOf("20000") == 10000 && MainWindow.DataWarnGbOf("-3") == 0
            && MainWindow.DataWarnGbOf("0,04") == 0.1 && MainWindow.DataWarnGbOf("1,25") == 1.3, "");
    }
}
