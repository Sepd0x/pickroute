using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using SRT;
using SRT.Core;

// Códigos para partilhar um preset de regiões e uma mira (src/Core/ShareCode.cs): ida e volta sem perdas, códigos estragados, gigantes
// ou de uma versão mais nova recusados, e nada pessoal no código (o id do preset, a conta de onde veio a mira, datas, caminhos).
static class PartilharTests
{
    const string Xh = "CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe";
    const string Legacy = "CSGO-Cn37R-YE7vo-pLCAL-aURmZ-z6zkG";

    static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static JsonObject Inside(string code) =>
        (JsonObject)JsonNode.Parse(Convert.FromBase64String(Pad(code[(code.IndexOf('.') + 1)..].Replace('-', '+').Replace('_', '/'))));

    static string Pad(string s) => s + new string('=', (4 - s.Length % 4) % 4);

    public static void Run(Action<string, bool, string> check)
    {
        IdaEVolta(check);
        Recusados(check);
        NadaPessoal(check);
        Mostrar(check);
        Paginas(check);
    }

    // As páginas: a caixa de colar dos Crosshairs aceita o link, a mensagem copiada leva só nome e link, e a pergunta da Regions diz o que vem
    static void Paginas(Action<string, bool, string> check)
    {
        var msg = ShareCode.CrosshairMessage(new SavedCrosshair { Name = "Main", Code = Legacy, From = "login_x" });
        var (code, err, conv) = MainWindow.XhPasteCheck(msg);
        check("Partilhar: a caixa Add crosshair lê a mensagem copiada (código do CS2 de hoje)", code == CrosshairCode.ToCurrent(Legacy) && err == null && !conv, err ?? code ?? "");
        check("Partilhar: a mensagem da mira só tem o nome e o link", msg.Contains("“Main”") && msg.Contains(ShareCode.Page + "#x1.") && !msg.Contains("login_x"), msg);
        var preset = new RegionPreset(Guid.NewGuid(), "EU", new() { "ams" }, null);
        var pm = ShareCode.PresetMessage(preset, RegionGames.Cs2);
        check("Partilhar: a mensagem do preset tem nome, jogo e link, e lê-se de volta", pm.Contains("“EU”") && pm.Contains("(CS2)") && ShareCode.Read(pm).Preset?.Name == "EU", pm);
        var (c2, e2, _) = MainWindow.XhPasteCheck(pm);
        check("Partilhar: um preset colado na caixa da mira diz para o importar na Regions", c2 == null && e2 == Loc.T("This is a regions preset: import it on Regions, under Preset."), e2 ?? "");
        var (c3, e3, _) = MainWindow.XhPasteCheck("my crosshair (v x1.5abcdefghijklmnopq): " + Xh);
        check("Partilhar: uma mensagem com um código do CS2 e algo parecido com um código nosso lê o do CS2", c3 == Xh && e3 == null, e3 ?? "");
        var (c4, e4, _) = MainWindow.XhPasteCheck(ShareCode.Page + "#x1.eyJuIjoiTWFpbiIsImMiOiJDU3Zi");
        check("Partilhar: um link cortado diz que não é um código inteiro", c4 == null && e4 != null, e4 ?? "");

        var regions = new List<RegionInfo>
        {
            new("ams", "Amsterdam", null, "NL", "Europe", new[] { "ams" }, new[] { "192.0.2.1" }),
            new("fra", "Frankfurt", null, "DE", "Europe", new[] { "fra" }, new[] { "192.0.2.2" }),
        };
        var q = ShareCode.PresetQuestion(new SharedPreset(RegionGames.Cs2, "EU", new() { "ams", "ashburn-old-united-states" }, null), regions, new[] { "fra" });
        check("Partilhar: a revisão diz o jogo, o que deixa e bloqueia, a diferença para agora, o que falta pelo nome e que nada muda",
            q.Contains(Loc.F("For {0}.", "CS2")) && q.Contains(Loc.F("Allows {0} of {1} regions: {2}.", 1, 2, "Frankfurt")) && q.Contains(Loc.F("Blocks the remaining {0}.", 1))
            && q.Contains(Loc.F("Compared with now, it turns on: {0}.", "Frankfurt")) && q.Contains(Loc.F("Compared with now, it turns off: {0}.", "Amsterdam"))
            && q.Contains(Loc.F("Not in Valve's list today, so left out: {0}.", "Ashburn Old")) && q.Contains(Loc.T("Saving does not change your current region settings.")), q);
        var same = ShareCode.PresetQuestion(new SharedPreset(RegionGames.Cs2, "EU", new() { "ams" }, null), regions, new[] { "ams" });
        check("Partilhar: a revisão diz quando as regiões são as de agora", same.Contains(Loc.T("The same regions you have on now.")), same);
        var many = ShareCode.PresetQuestion(new SharedPreset(RegionGames.Dota2, "X", Enumerable.Range(0, 20).Select(i => "r" + i).ToList(), null), null);
        check("Partilhar: sem a lista lida mostra os ids como palavras e corta ao 12.º", many.Contains("R11") && !many.Contains("R12,") && many.Contains("8"), many);
        var keepNoList = ShareCode.PresetQuestion(new SharedPreset(RegionGames.Cs2, "X", new(), new() { "continent:Europe", "madrid-spain" }), null);
        check("Partilhar: um atalho sem a lista mostra o continente e a cidade", keepNoList.Contains(Loc.F("Allows only: {0}.", Loc.T("Europe") + ", Madrid")), keepNoList);
        check("Partilhar: um id volta a palavras (sem o país, mesmo quando a cidade é o país)", ShareCode.CityOf("los-angeles-united-states") == "Los Angeles" && ShareCode.CityOf("são-paulo-brazil") == "São Paulo" && ShareCode.CityOf("singapore-singapore") == "Singapore" && ShareCode.CityOf("hong-kong-hong-kong") == "Hong Kong" && ShareCode.CityOf("ab") == "Ab", ShareCode.CityOf("los-angeles-united-states"));
        var off = new SharedPreset(RegionGames.Cs2, "Off", new() { "ams", "fra" }, null);
        var gone = new SharedPreset(RegionGames.Cs2, "Gone", new(), new() { "lima-pe" });
        check("Partilhar: um preset que não deixa nenhuma região ligada é recusado antes de guardar (com a lista lida)",
            ShareCode.LeavesNothing(off, regions) && ShareCode.LeavesNothing(gone, regions) && !ShareCode.LeavesNothing(off, null)
            && !ShareCode.LeavesNothing(new SharedPreset(RegionGames.Cs2, "All", new(), null), regions), "");
        var all = ShareCode.PresetQuestion(new SharedPreset(RegionGames.Cs2, "All", new(), null), regions);
        check("Partilhar: um preset com tudo ligado di-lo", all.Contains(Loc.T("Allows every region.")), all);
        var saved = new List<RegionPreset>
        {
            new(Guid.NewGuid(), "Mine", new() { "fra", "ams" }, null),
            new(Guid.NewGuid(), "Madrid", new() { "ams" }, new() { "madrid-spain" }),
        };
        check("Partilhar: um preset com as mesmas regiões que um guardado é reconhecido, qualquer que seja a ordem e o nome",
            ShareCode.SameAs(saved, new SharedPreset(RegionGames.Cs2, "x", new() { "ams", "fra" }, null))?.Name == "Mine"
            && ShareCode.SameAs(saved, new SharedPreset(RegionGames.Cs2, "x", new(), new() { "madrid-spain" }))?.Name == "Madrid"
            && ShareCode.SameAs(saved, new SharedPreset(RegionGames.Cs2, "x", new() { "ams" }, null)) == null && ShareCode.SameAs(null, off) == null, "");

        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        check("Partilhar: os botões estão na Regions (Copy share link, Import a preset…) e no … de cada mira",
            xaml.Contains("Click=\"RegionPresetShare_Click\"") && xaml.Contains("Click=\"RegionPresetImport_Click\"") && xaml.Contains("Click=\"XhRowShare_Click\""), "");
    }

    static void IdaEVolta(Action<string, bool, string> check)
    {
        var keep = new RegionPreset(Guid.NewGuid(), "Madrid only", new() { "ams", "fra" }, new() { "mad", "continent:Europe" });
        var kc = ShareCode.Of(keep, RegionGames.Cs2);
        var kr = ShareCode.Read(kc);
        check("Partilhar: um preset de atalho vai e volta igual (jogo, nome, só estas ligadas)",
            kr.Ok && kr.Preset is { } p1 && p1.Game == RegionGames.Cs2 && p1.Name == "Madrid only" && p1.Keep.SequenceEqual(keep.Keep) && p1.Blocked.Count == 0, kr.Error ?? kc);

        var ids = Enumerable.Range(0, 38).Select(i => "city-" + i.ToString("00") + "-united-states").Concat(new[] { "são-paulo-brazil", "東京-japan" }).ToList();   // as Regions.Group makes them
        var block = new RegionPreset(Guid.NewGuid(), "Sem Ásia — 日本 «test»", ids, null);
        var bc = ShareCode.Of(block, RegionGames.Dota2);
        var br = ShareCode.Read(bc);
        check("Partilhar: um preset de regiões desligadas vai e volta igual, com acentos e outras escritas no nome",
            br.Ok && br.Preset is { } p2 && p2.Game == RegionGames.Dota2 && p2.Name == block.Name && p2.Blocked.SequenceEqual(ids) && p2.Keep == null, br.Error ?? bc);
        var empty = ShareCode.Read(ShareCode.Of(new RegionPreset(Guid.NewGuid(), "All on", new(), null), RegionGames.Deadlock));
        check("Partilhar: um preset com tudo ligado também vai e volta (Deadlock)", empty.Ok && empty.Preset.Blocked.Count == 0 && empty.Preset.Game == RegionGames.Deadlock, empty.Error ?? "");

        check("Partilhar: os códigos cabem numa mensagem (atalho < 120; 40 regiões < 1800, abaixo dos 2000 do Discord)", kc.Length < 120 && bc.Length < 1800, $"{kc.Length} e {bc.Length}");

        var xc = ShareCode.Of(new SavedCrosshair { Name = "k1ng's AWP", Code = Xh, Added = DateTime.UtcNow, From = "conta-secreta" });
        var xr = ShareCode.Read(xc);
        check("Partilhar: uma mira vai e volta igual (nome e código do CS2)", xr.Ok && xr.Crosshair is { Name: "k1ng's AWP", Code: Xh } && xr.Preset == null, xr.Error ?? xc);
        // Um código vem de outra pessoa: um nome com a marca que inverte o texto (ou uma etiqueta acima de U+FFFF) mostraria outro nome
        var virado = ShareCode.Read(ShareCode.Of(new SavedCrosshair { Name = "mira" + (char)0x202E + "exe.gpj", Code = Xh }));
        var etiqueta = ShareCode.Read(ShareCode.Of(new SavedCrosshair { Name = "mira" + char.ConvertFromUtf32(0xE0041), Code = Xh }));
        var comEmoji = ShareCode.Read(ShareCode.Of(new SavedCrosshair { Name = "mira " + char.ConvertFromUtf32(0x1F525), Code = Xh }));
        check("Partilhar: nome com marca bidi ou etiqueta escondida recusado, com emoji passa", !virado.Ok && !etiqueta.Ok && comEmoji.Ok, virado.Error + " | " + etiqueta.Error);
        var old = ShareCode.Read(ShareCode.Of(new SavedCrosshair { Name = "Old", Code = Legacy }));
        check("Partilhar: uma mira guardada com código CSGO sai com o código que o CS2 importa hoje",
            old.Ok && CrosshairCode.IsCs2(old.Crosshair.Code) && old.Crosshair.Code == CrosshairCode.ToCurrent(Legacy), old.Error ?? "");

        var link = ShareCode.Link(xc);
        check("Partilhar: o link é a página do site com o código depois do #", link == "https://sepd0x.github.io/pickroute/share/#" + xc, link);
        check("Partilhar: lê o link, e uma mensagem inteira com o link no meio",
            ShareCode.Read(link).Crosshair?.Code == Xh && ShareCode.Read("my crosshair 👉 " + link + " gl hf").Crosshair?.Code == Xh
            && ShareCode.Read("  " + kc + "\r\n").Preset?.Name == "Madrid only", "");
        check("Partilhar: Has só para texto com código", ShareCode.Has(link) && ShareCode.Has(kc) && !ShareCode.Has(Xh) && !ShareCode.Has("x1") && !ShareCode.Has(null), "");
        var nameTwice = ShareCode.FreePresetName(new[] { keep }, "madrid ONLY");
        var longName = new string('a', RegionPresets.NameLimit);
        var longTwice = ShareCode.FreePresetName(new[] { keep with { Name = longName } }, longName);
        check("Partilhar: um nome que já existe ganha (2), sem passar do limite",
            nameTwice == "madrid ONLY (2)" && longTwice.Length <= RegionPresets.NameLimit && longTwice.EndsWith(" (2)") && ShareCode.FreePresetName(null, "X") == "X", nameTwice + " / " + longTwice);
    }

    static void Recusados(Action<string, bool, string> check)
    {
        bool No(string text) => ShareCode.Read(text) is { Ok: false, Preset: null, Crosshair: null };
        var good = ShareCode.Of(new RegionPreset(Guid.NewGuid(), "EU", new() { "ams" }, null), RegionGames.Cs2);
        check("Partilhar: texto vazio, sem código ou com um código cortado é recusado",
            No(null) && No("   ") && No("hello") && No(Xh) && No(good[..(good.Length - 5)]) && No("r1.") && No("r1.@@@@"), "");
        check("Partilhar: um código de uma versão mais nova pede para atualizar",
            ShareCode.Read("r2." + good[3..]).Error == Loc.T("This code was made by a newer version of Pickroute: update the app first."), "");
        check("Partilhar: versão 0 recusada", No("r0." + good[3..]), "");
        check("Partilhar: texto gigante recusado antes de ler (mais de 16 KB)", No(new string(' ', ShareCode.MaxText) + good), "");
        check("Partilhar: código gigante recusado (mais de 2048 caracteres)", No("r1." + new string('A', ShareCode.MaxCode + 4)), "");
        check("Partilhar: JSON grande dentro do código recusado",
            No("r1." + B64("{\"g\":730,\"n\":\"" + new string('a', 3200) + "\",\"b\":[]}")), "");

        // Campos mal feitos, um a um
        string R(string json) => "r1." + B64(json);
        string X(string json) => "x1." + B64(json);
        var bad = new (string Why, string Code)[]
        {
            ("não é JSON", R("hello")),
            ("JSON que não é objeto", R("[1,2]")),
            ("campo a mais", R("{\"g\":730,\"n\":\"EU\",\"b\":[],\"ip\":\"203.0.113.5\"}")),
            ("jogo desconhecido", R("{\"g\":440,\"n\":\"EU\",\"b\":[]}")),
            ("jogo como texto", R("{\"g\":\"730\",\"n\":\"EU\",\"b\":[]}")),
            ("sem nome", R("{\"g\":730,\"b\":[]}")),
            ("nome vazio", R("{\"g\":730,\"n\":\"  \",\"b\":[]}")),
            ("nome com quebra de linha", R("{\"g\":730,\"n\":\"a\\nb\",\"b\":[]}")),
            ("nome comprido", R("{\"g\":730,\"n\":\"" + new string('a', RegionPresets.NameLimit + 1) + "\",\"b\":[]}")),
            ("b e k ao mesmo tempo", R("{\"g\":730,\"n\":\"EU\",\"b\":[],\"k\":[\"ams\"]}")),
            ("nem b nem k", R("{\"g\":730,\"n\":\"EU\"}")),
            ("k vazio", R("{\"g\":730,\"n\":\"EU\",\"k\":[]}")),
            ("id com maiúsculas", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"AMS\"]}")),
            ("id com caminho", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"../x\"]}")),
            ("id com hífen no início", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"-de\"]}")),
            ("id com sublinhado", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"frankfurt_de\"]}")),
            ("id com espaço", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"new york-us\"]}")),
            ("id de uma letra", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"a\"]}")),
            ("id comprido", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"" + new string('a', ShareCode.MaxId + 1) + "\"]}")),
            ("id que é número", R("{\"g\":730,\"n\":\"EU\",\"b\":[5]}")),
            ("id repetido", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"ams\",\"ams\"]}")),
            ("continente nas desligadas", R("{\"g\":730,\"n\":\"EU\",\"b\":[\"continent:Europe\"]}")),
            ("continente inventado", R("{\"g\":730,\"n\":\"EU\",\"k\":[\"continent:Atlantis\"]}")),
            ("ids a mais", R("{\"g\":730,\"n\":\"EU\",\"b\":[" + string.Join(",", Enumerable.Range(0, ShareCode.MaxIds + 1).Select(i => $"\"r{i}\"")) + "]}")),
            ("mira sem código", X("{\"n\":\"Main\"}")),
            ("mira com código de partida", X("{\"n\":\"Main\",\"c\":\"CSGO-SxQDP-XcMjz-WeBbK-jMnEe-kWFZJ\"}")),
            ("mira com texto à volta do código", X("{\"n\":\"Main\",\"c\":\"x " + Xh + "\"}")),
            ("mira com campo a mais", X("{\"n\":\"Main\",\"c\":\"" + Xh + "\",\"from\":\"login\"}")),
            ("mira com nome comprido", X("{\"n\":\"" + new string('a', CrosshairLibrary.MaxName + 1) + "\",\"c\":\"" + Xh + "\"}")),
            ("UTF-8 inválido", "r1." + Convert.ToBase64String(new byte[] { 0x7B, 0xFF, 0xFE, 0x7D }).TrimEnd('=')),
            ("JSON fundo", R(new string('[', 40) + new string(']', 40))),
        };
        foreach (var (why, code) in bad) check("Partilhar: recusado: " + why, No(code), ShareCode.Read(code).Error ?? "lido!");
        check("Partilhar: ids como a app os faz passam (cidade-país, acentos, outras escritas)",
            new[] { "frankfurt-germany", "los-angeles-united-states", "são-paulo-brazil", "東京-japan", "ab" }.All(ShareCode.IsRegionId) && !ShareCode.IsRegionId("Frankfurt-de") && !ShareCode.IsRegionId(null), "");
        check("Partilhar: um código de mira lido como mira, não como preset", ShareCode.Read(X("{\"n\":\"Main\",\"c\":\"" + Xh + "\"}")) is { Ok: true, Preset: null }, "");
    }

    static void NadaPessoal(Action<string, bool, string> check)
    {
        var id = Guid.NewGuid();
        var preset = new RegionPreset(id, "EU", new() { "ams" }, null);
        var pc = ShareCode.Of(preset, RegionGames.Cs2);
        var po = Inside(pc);
        check("Partilhar: o código do preset só leva jogo, nome e regiões (nunca o id)",
            po.Select(kv => kv.Key).OrderBy(k => k).SequenceEqual(new[] { "b", "g", "n" }) && !po.ToJsonString().Contains(id.ToString("D")), po.ToJsonString());
        var xh = new SavedCrosshair { Name = "Main", Code = Xh, Added = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc), From = "login_da_conta" };
        var xo = Inside(ShareCode.Of(xh));
        var xs = xo.ToJsonString();
        check("Partilhar: o código da mira só leva nome e código (nunca a conta de onde veio nem a data)",
            xo.Select(kv => kv.Key).OrderBy(k => k).SequenceEqual(new[] { "c", "n" }) && !xs.Contains("login_da_conta") && !xs.Contains("2026"), xs);
        var dirty = ShareCode.Read(ShareCode.Of(new RegionPreset(Guid.NewGuid(), "a\tb\u0007", new(), null), RegionGames.Cs2));
        check("Partilhar: caracteres de controlo no nome saem como espaço (o código lê-se)", dirty.Ok && dirty.Preset.Name == "a b", dirty.Error ?? dirty.Preset?.Name);
    }

    static void Mostrar(Action<string, bool, string> check)
    {
        var regions = new List<RegionInfo> { new("ams", "Amsterdam", null, "NL", "Europe", new[] { "ams" }, new[] { "192.0.2.1" }) };
        var p = new SharedPreset(RegionGames.Cs2, "EU", new() { "ams", "zzz-old-united-states", "continent:Europe" }, null);
        check("Partilhar: o que falta na lista de hoje sai pelo nome (os continentes não contam)", ShareCode.Missing(p, regions).SequenceEqual(new[] { "Zzz Old" }) && ShareCode.Missing(p, null).Count == 0, string.Join(",", ShareCode.Missing(p, regions)));
    }
}
