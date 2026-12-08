#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using SRT;
using SRT.Core;

// Limites: quem tem tudo em excesso. 300 000 jogos (Idle, Achievements), um jogo com 10 000 conquistas, 1 000 contas, 500 miras,
// o sino cheio, o histórico das automações cheio, nomes de 200 caracteres, CJK, emoji e da direita para a esquerda. Os dados são
// gerados aqui (nunca de contas reais). Medido na app com estes dados: abrir Achievements com 10 000 conquistas parava a janela
// cerca de 20 s e passava de 1 GB (uma linha por conquista e 20 000 imagens pedidas de uma vez); o menu para escolher o jogo, com
// 300 000 jogos, fazia um MenuItem por jogo e chegou aos 3 GB sem abrir; cada letra da pesquisa do Idle refazia e ordenava a
// biblioteca inteira (meio segundo com 100 000); o localconfig.vdf de uma biblioteca enorme era lido em cada visita (segundos);
// importar 500 miras escrevia o ficheiro 500 vezes (cerca de 5 s). Os tempos têm folga para uma máquina ocupada.
static class LimitesTests
{
    static string Src(params string[] rel) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(rel).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-limites-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Conquistas(check);
            Biblioteca(check);
            LeituraDosJogos(check, tmp);
            Pausa(check);
            Menus(check);
            Miras(check, tmp);
            Janelas(check);
            Tetos(check);
            LinhasDoServers(check);
            Lotes(check);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    /// <summary>Names that push a layout: 200 characters, CJK, emoji, right-to-left, and plain ones.</summary>
    public static string Nome(int i, string plain) => (i % 10) switch
    {
        1 => "Extremely Long Name " + i + " " + new string('W', 40) + " The Definitive Ultimate Collector's Edition Remastered Directors Cut Game of the Year Bundle with Every DLC",
        3 => "测试游戏 第" + i + "章 永遠の物語 ～ 끝없는 이야기 ～ 無限の世界へ",
        5 => "🎮🔥 Game 👾🚀✨ " + i,
        7 => "لعبة رقم " + i + " العربية الطويلة جدا עברית ארוכה",
        _ => plain + " " + i,
    };

    public static List<OwnedGame> Jogos(int n)
    {
        var rnd = new Random(5);
        var list = new List<OwnedGame>(n);
        for (var i = 0; i < n; i++)
            list.Add(new OwnedGame
            {
                AppId = (uint)(1_000_000 + i), Name = i % 3 == 2 ? null : Nome(i, "Library game"), Installed = i % 50 == 0, Minutes = i % 4 == 0 ? 0 : rnd.Next(1, 200_000),
                LastPlayed = i % 4 == 0 ? 0 : 1_500_000_000 + rnd.Next(0, 300_000_000),
            });
        return list;
    }

    // ---------------- Achievements: só as linhas à vista, e as imagens só delas
    static void Conquistas(Action<string, bool, string> check)
    {
        var ach = Src("Views", "MainWindow.Achievements.cs");
        var xaml = Src("MainWindow.xaml");
        var box = Regex.Match(xaml, @"<Style x:Key=""AchRowBox"" TargetType=""Border"">\s*<Setter Property=""Height"" Value=""(\d+)""/>");
        check("Conquistas: a altura usada nas contas é a da linha do desenho (AchRowBox)", box.Success && box.Groups[1].Value == MainWindow.AchRowHeight.ToString(), box.Groups[1].Value);
        check("Conquistas: a lista continua no scroll da página, sem painel nem scroll próprios (o desenho de hoje)",
            Regex.IsMatch(xaml, @"<ScrollViewer x:Name=""AchScroll""[\s\S]*?<ItemsControl x:Name=""AchList""[^>]*>\s*<ItemsControl.ItemTemplate>") && !Regex.IsMatch(xaml, @"x:Name=""AchList""[^>]*(MaxHeight|VirtualizingPanel)"), "");
        var show = Regex.Match(ach, @"void ShowAchList\(bool loaded\)\n    \{\n([\s\S]*?)\n    \}\n").Groups[1].Value;
        check("Conquistas: a lista guarda todas as linhas e mostra só as que estão à volta da vista (já não é AchList.ItemsSource = todas)",
            show.Contains("_achShown = shown;") && show.Contains("AchRowsFit(reset: true);") && !ach.Contains("AchList.ItemsSource = shown")
            && ach.Contains("AchList.ItemsSource = _achListShown;") && ach.Contains("AchScroll.ScrollChanged += (_, e) => { if (e.OriginalSource == AchScroll) AchRowsFit(); };")
            && ach.Contains("AchList.Padding = new Thickness(0, first * AchRowHeight, 0, (n - last) * AchRowHeight);")
            && ach.Contains("var (first, last) = IdleRowWindow(top, bottom, n, AchRowHeight);"), "");
        check("Conquistas: as imagens só se pedem para as linhas à vista, cada uma uma vez",
            Regex.Matches(ach, @"LoadAchIcons\(").Count == 2 && ach.Contains("LoadAchIcons(_achApp, _achShown.Skip(first).Take(last - first));")
            && Regex.IsMatch(ach, @"if \(r\.IconsAsked\) continue;\s*\n\s*r\.IconsAsked = true;"), "");
        var (f, l) = MainWindow.IdleRowWindow(0, 1080, 10_000, MainWindow.AchRowHeight);
        var (f2, l2) = MainWindow.IdleRowWindow(52 * 9_990, 52 * 9_990 + 1080, 10_000, MainWindow.AchRowHeight);
        check("Conquistas: com 10 000 e um ecrã de 1080 px, fazem-se menos de 60 linhas no topo e no fim", f == 0 && l <= 60 && l2 == 10_000 && l2 - f2 <= 60, $"({f},{l}) ({f2},{l2})");

        // A pesquisa e os filtros com 10 000 conquistas de nomes e descrições longas
        var rows = Enumerable.Range(0, 10_000).Select(i => new AchRow
        {
            Id = "ACH_" + i, Name = Nome(i, "Achievement"), Desc = i % 10 == 1 ? string.Concat(Enumerable.Repeat("a very long description ", 20)) : "Do the thing number " + i,
            Achieved = i % 3 == 0, Protected = i % 97 == 0,
        }).ToList();
        foreach (var r in rows) r.Target = r.Achieved;
        var sw = Stopwatch.StartNew();
        var a = rows.Count(r => MainWindow.AchMatches(r, "all", "achievement 99"));
        var b = rows.Count(r => MainWindow.AchMatches(r, "locked", "永遠"));
        var c = MainWindow.AchChanges(rows).Count;
        sw.Stop();
        check("Conquistas: pesquisar e filtrar 10 000 (com CJK) e contar as mudanças em menos de 1 s", a > 0 && b > 0 && c == 0 && sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms, {a}/{b}");
        foreach (var r in rows.Where(r => !r.Protected)) r.Target = true;
        check("Conquistas: marcar todas dá uma mudança por cada uma que não estava, nunca as do servidor",
            MainWindow.AchChanges(rows).Count == rows.Count(r => !r.Protected && !r.Achieved) && MainWindow.AchChanges(rows).All(x => x.On), "");
    }

    // ---------------- Idle: ordenar uma vez, reaproveitar as linhas, textos só das linhas à vista
    static void Biblioteca(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var g = new OwnedGame { AppId = 10, Name = "Hades", Minutes = 120, LastPlayed = new DateTimeOffset(now.AddDays(-200)).ToUnixTimeSeconds() };
        var row = new IdleGameRow { AppId = 10, Name = "Hades", Game = g, NowUtc = now };
        check("Idle: uma linha feita do jogo diz o mesmo que antes (iniciais, horas e último jogo, feitos só quando lidos)",
            row.Initials == MainWindow.IdleInitials("Hades") && row.Hours == MainWindow.IdleHoursCell(120) && row.Last == MainWindow.IdleLastPlayed(g.LastPlayed, now), $"{row.Initials} {row.Hours} {row.Last}");
        var given = new IdleGameRow { Name = "Dota 2", Initials = "XX", Hours = "1.0", Last = "Today" };
        check("Idle: os textos dados à linha ficam (os testes e o resto da app)", given.Initials == "XX" && given.Hours == "1.0" && given.Last == "Today"
            && new IdleGameRow().Hours == null && new IdleGameRow { Name = "Left 4 Dead 2" }.Initials == "L4", "");

        var made = new MainWindow.IdleRowMade("Hades", 120, g.LastPlayed, "en", row);
        check("Idle: a linha feita antes serve enquanto o jogo e a língua não mudam e o último jogo é de há mais de 40 dias",
            MainWindow.IdleRowStill(made, g, "en", now), "");
        var recent = new OwnedGame { AppId = 10, Name = "Hades", Minutes = 120, LastPlayed = new DateTimeOffset(now.AddDays(-3)).ToUnixTimeSeconds() };
        check("Idle: um jogo jogado há pouco faz a linha outra vez (os dias e semanas mudam)",
            !MainWindow.IdleRowStill(made with { LastPlayed = recent.LastPlayed }, recent, "en", now), "");
        check("Idle: outro nome, outras horas, outro último jogo ou outra língua fazem a linha outra vez",
            !MainWindow.IdleRowStill(made, new OwnedGame { AppId = 10, Name = "Hades II", Minutes = 120, LastPlayed = g.LastPlayed }, "en", now)
            && !MainWindow.IdleRowStill(made, new OwnedGame { AppId = 10, Name = "Hades", Minutes = 121, LastPlayed = g.LastPlayed }, "en", now)
            && !MainWindow.IdleRowStill(made, new OwnedGame { AppId = 10, Name = "Hades", Minutes = 120, LastPlayed = g.LastPlayed - 1 }, "en", now)
            && !MainWindow.IdleRowStill(made, g, "pt-BR", now) && !MainWindow.IdleRowStill(null!, g, "en", now)
            && MainWindow.IdleRowStill(new MainWindow.IdleRowMade("Hades", 120, 0, "en", row), new OwnedGame { AppId = 10, Name = "Hades", Minutes = 120 }, "en", now), "");
        check("Idle: IdleSameRows aceita as mesmas linhas sem comparar texto a texto", MainWindow.IdleSameRows(new[] { row, given }, new[] { row, given }), "");

        // 300 000 jogos: ordenar uma vez e depois só filtrar dá a mesma ordem que ordenar o filtrado
        var games = Jogos(300_000);
        var sw = Stopwatch.StartNew();
        var sorted = MainWindow.IdleSorted(games, "last");
        var sortMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var lib = MainWindow.IdleLibrary(sorted, new HashSet<uint>(), false);
        var hit = lib.Where(x => MainWindow.IdleMatches(x, "all", "game 12")).ToList();
        var rows = hit.Select(x => new IdleGameRow { AppId = x.AppId, Name = OwnedGames.Shown(x), Game = x, NowUtc = now }).ToList();
        var searchMs = sw.ElapsedMilliseconds;
        check("Idle: filtrar a lista já ordenada dá a mesma ordem que ordenar o que a pesquisa encontra",
            hit.Select(x => x.AppId).SequenceEqual(MainWindow.IdleSorted(lib.Where(x => MainWindow.IdleMatches(x, "all", "game 12")), "last").Select(x => x.AppId)), "");
        check("Idle: com 300 000 jogos, ordenar uma vez em menos de 3 s e cada pesquisa (filtrar e fazer as linhas) em menos de 2 s",
            sortMs < 3000 && searchMs < 2000 && rows.Count == hit.Count, $"ordenar {sortMs} ms, pesquisa {searchMs} ms, {hit.Count} encontrados");
        sw.Restart();
        var all = lib.Select(x => new IdleGameRow { AppId = x.AppId, Name = OwnedGames.Shown(x), Game = x, NowUtc = now }).ToList();
        var allMs = sw.ElapsedMilliseconds;
        check("Idle: as 300 000 linhas sem textos fazem-se em menos de 1 s (antes 1,5 s com todos os textos)", allMs < 1000 && all.Count == 300_000, $"{allMs} ms");

        var idle = Src("Views", "MainWindow.Idle.cs");
        check("Idle: a biblioteca ordena-se uma vez por lista, ordem e língua, e a pesquisa só filtra",
            idle.Contains("var lib = IdleLibrary(IdleSortedCached(), elsewhere, now.Cs2Open);") && idle.Contains("var shown = lib.Where(g => IdleMatches(g, IdleFilter, IdleSearch.Text)).Select(g =>")
            && Regex.IsMatch(idle, @"if \(!ReferenceEquals\(_idleSortMemo\.Games, games\) \|\| _idleSortMemo\.Sort != _idleSort \|\| _idleSortMemo\.Lang != Loc\.Lang\)"), "");
        check("Idle: a linha feita antes volta quando nada do que mostra mudou (tick, estado e porquê incluídos)",
            idle.Contains("if (_idleRowMemo.TryGetValue(g.AppId, out var had) && IdleRowStill(had, g, lang, nowUtc) && had.Row.Picked == picked && had.Row.Status == status && had.Row.Why == whyText)")
            && idle.Contains("AppId = g.AppId, Name = OwnedGames.Shown(g), Game = g, NowUtc = nowUtc, Picked = picked,"), "");
    }

    // ---------------- A leitura dos jogos da Steam: só quando os ficheiros mudam
    static void LeituraDosJogos(Action<string, bool, string> check, string tmp)
    {
        var steam = Path.Combine(tmp, "steam");
        var id64 = "76561198000000001";
        var cfgDir = Path.Combine(steam, "userdata", SteamIds.Id32(id64)!, "config");
        Directory.CreateDirectory(cfgDir);
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        var cfg = Path.Combine(cfgDir, "localconfig.vdf");
        string Config(int n)
        {
            var sb = new StringBuilder("\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n");
            for (var i = 0; i < n; i++)
                sb.Append("\t\t\t\t\t\"").Append(1_000_000 + i).Append("\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"").Append(1_600_000_000 + i).Append("\"\n\t\t\t\t\t\t\"Playtime\"\t\t\"").Append(i % 5000)
                  .Append("\"\n\t\t\t\t\t\t\"cloud\"\n\t\t\t\t\t\t{\n\t\t\t\t\t\t\t\"last_sync_state\"\t\t\"synchronized\"\n\t\t\t\t\t\t}\n\t\t\t\t\t}\n");
            return sb.Append("\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n").ToString();
        }
        File.WriteAllText(cfg, Config(300_000));
        for (var i = 0; i < 2000; i++)
            File.WriteAllText(Path.Combine(steam, "steamapps", $"appmanifest_{1_000_000 + i}.acf"), $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{1_000_000 + i}\"\n\t\"name\"\t\t\"{Nome(i, "Installed game")}\"\n}}\n");
        var sw = Stopwatch.StartNew();
        var played = OwnedGames.Played(steam, id64);
        var playedMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var installed = OwnedGames.Installed(steam);
        check("Jogos: 300 000 no localconfig.vdf leem-se em menos de 8 s (fora da janela), e os 2 000 instalados com os nomes (CJK, emoji, RTL)",
            played.Count == 300_000 && playedMs < 8000 && installed.Count == 2000 && installed.Any(x => x.Name?.Contains("永遠") == true) && installed.Any(x => x.Name?.Contains("العربية") == true),
            $"{playedMs} ms, {played.Count} e {installed.Count}");
        // A biblioteca da conta (o que a Steam diz que tem): 300 000, sem corte (antes ficava nos primeiros 50 000 sem aviso), com os
        // 300 000 jogados e os instalados
        var library = Enumerable.Range(0, 300_000).Select(i => new LibraryApp { AppId = (uint)(1_000_000 + i), Name = Nome(i, "Owned game"), Kind = "game" }).ToList();
        var owned = SteamLibrary.Owned(library, _ => true);
        check("Biblioteca: 300 000 jogos da conta ficam todos (o teto era 50 000, o que cabia numa resposta do auxiliar)",
            owned.Count == 300_000 && SteamLibrary.MaxApps >= 300_000, $"{owned.Count}");
        sw.Restart();
        var games = OwnedGames.ForAccount(owned, id64, played, installed);
        var forMs = sw.ElapsedMilliseconds;
        check("Biblioteca: 300 000 da conta juntos com 300 000 jogados e 2 000 instalados em menos de 8 s (fora da janela)",
            games.Count == 300_000 && games.Count(x => x.Installed) == 2000 && games.Count(x => x.Minutes != null) == 300_000 && forMs < 8000, $"{forMs} ms, {games.Count}");
        Paginas(check);
        var again = OwnedGames.ForAccount(owned, id64, played, installed);
        check("Biblioteca: ler outra vez sem nada mudado dá uma lista igual (Same), e a página fica com a mesma",
            OwnedGames.Same(games, again) && OwnedGames.Same(games, games) && !OwnedGames.Same(games, null!) && !OwnedGames.Same(games, again.Take(10).ToList())
            && Src("Views", "MainWindow.SteamGames.cs").Contains("OwnedGames.ForAccount(apps, dir, id) is var l && OwnedGames.Same(old, l) ? old : l"), "");
        again[7].Minutes = (again[7].Minutes ?? 0) + 1;
        var renamed = OwnedGames.ForAccount(owned, id64, played, installed);
        renamed[9].Name = "Outro nome";
        check("Biblioteca: outras horas ou outro nome fazem uma lista nova", !OwnedGames.Same(games, again) && !OwnedGames.Same(games, renamed), "");
        var steamGames = Src("Views", "MainWindow.SteamGames.cs");
        check("Biblioteca: a mesma lista lida outra vez não refaz as linhas do Idle (só uma lista nova, vazia ou com erro as refaz)",
            MainWindow.LibraryStill(games, games) && !MainWindow.LibraryStill(games, again) && !MainWindow.LibraryStill(null, null)
            && new List<OwnedGame>() is var none && !MainWindow.LibraryStill(none, none)
            && steamGames.Contains("var same = _libraryWhy == null && LibraryStill(_idleGames, games);") && steamGames.Contains("ShowIdle(library: !same);"), "");

        // O leitor de VDF: os textos sem barra invertida tirados de uma vez dão o mesmo que antes
        var n = VdfNode.Parse("\"a\"\n{\n\t\"plain\"\t\t\"x y\"\n\t\"esc\"\t\t\"q\\\"z\\\\w\"\n\t\"empty\"\t\t\"\"\n}\n").Child("a")!;
        check("VDF: textos simples, com escapes e vazios leem-se como antes", n.Get("plain") == "x y" && n.Get("esc") == "q\"z\\w" && n.Get("empty") == "", n.Get("esc") ?? "");
        var cs2 = KeyValues.Cs2.Parse("\"bindings\"\n{\n\t\"\\\"\t\t\"say hi\"\n\t\"k\"\t\t\"v\"\n}\n").Child("bindings")!;
        check("VDF: no CS2 a barra invertida não escapa (a tecla \\ continua a ler-se)", cs2.Get("\\") == "say hi" && cs2.Get("k") == "v", "");
        check("VDF: um texto sem aspas a fechar não parte a leitura", VdfNode.Parse("\"a\"\t\"sem fim") != null, "");
    }

    // ---------------- A pesquisa de uma lista enorme espera pela pausa na escrita
    static void Pausa(Action<string, bool, string> check)
    {
        check("Pausa: a partir de 5 000 linhas, 250 ms", SearchPause.From == 5000 && SearchPause.Wait == TimeSpan.FromMilliseconds(250), "");
        int shortCalls = 0, longCalls = 0;
        string? last = null;
        var t = new Thread(() =>
        {
            var p = new SearchPause();
            foreach (var q in new[] { "a", "ab", "abc" }) p.Run(10, () => shortCalls++);
            foreach (var q in new[] { "l", "li", "lib", "libr" }) p.Run(300_000, () => { longCalls++; last = q; });
            var frame = new DispatcherFrame();
            var stop = new DispatcherTimer(TimeSpan.FromMilliseconds(900), DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            stop.Start();
            Dispatcher.PushFrame(frame);
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Pausa: uma lista curta pesquisa a cada letra; uma enorme só uma vez, com a última letra", shortCalls == 3 && longCalls == 1 && last == "libr", $"{shortCalls} {longCalls} {last}");
        check("Pausa: Idle e Achievements usam-na", Src("Views", "MainWindow.Idle.cs").Contains("_idleSearchPause.Run(_idleGames?.Count ?? 0, () => { if (PageIdle.IsVisible) ShowIdle(); });")
            && Src("Views", "MainWindow.Achievements.cs").Contains("_achSearchPause.Run(_achRows.Count, () => ShowAchList("), "");
    }

    // ---------------- Menus com muitas linhas: só as linhas à vista
    static void Menus(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var tpl = Regex.Match(xaml, @"<ControlTemplate x:Key=""ListMenuTemplate"" TargetType=""ContextMenu"">[\s\S]*?</ControlTemplate>").Value;
        check("Menus: o menu longo faz só as linhas à vista (VirtualizingStackPanel com scroll por linha), com o mesmo aspeto e altura máxima",
            tpl.Contains("<VirtualizingStackPanel IsItemsHost=\"True\"/>") && tpl.Contains("CanContentScroll=\"True\"") && tpl.Contains("MaxHeight=\"480\"")
            && tpl.Contains("Background=\"{StaticResource Surface2}\"") && tpl.Contains("BorderBrush=\"{StaticResource Line}\""), "");
        var style = Regex.Match(xaml, @"<Style x:Key=""ListMenuItem""[\s\S]*?</Style>").Value;
        check("Menus: as linhas cortam um nome enorme com reticências e o clique chega à linha",
            style.Contains("BasedOn=\"{StaticResource {x:Type MenuItem}}\"") && style.Contains("TextTrimming=\"CharacterEllipsis\"") && style.Contains("MaxWidth=\"400\"")
            && style.Contains("<EventSetter Event=\"Click\" Handler=\"ListMenuItem_Click\"/>"), "");
        var menu = Src("Views", "MainWindow.ListMenu.cs");
        check("Menus: virtualizado sem reciclar (o separador é o seu próprio contentor)",
            menu.Contains("VirtualizingPanel.SetIsVirtualizing(menu, true);") && menu.Contains("VirtualizingPanel.SetVirtualizationMode(menu, VirtualizationMode.Standard);")
            && menu.Contains("Template = (ControlTemplate)FindResource(\"ListMenuTemplate\")") && menu.Contains("public override Style SelectStyle(object item, DependencyObject container) => item is MenuLine ? line : null;"), "");
        string Body(string file, string name) => Regex.Match(Src("Views", file), $@"void {name}\(object sender, RoutedEventArgs e\)\n    \{{\n([\s\S]*?)\n    \}}\n").Groups[1].Value;
        foreach (var (file, name) in new[] { ("MainWindow.Achievements.cs", "AchGame_Click"), ("MainWindow.Crosshairs.cs", "XhFrom_Click"), ("MainWindow.Profiles.cs", "TplCopyFrom_Click") })
        {
            var body = Body(file, name);
            check($"Menus: {name} dá linhas ao menu longo, já não um MenuItem por jogo ou conta", body.Contains("ListMenu(") && !body.Contains("new MenuItem") && !body.Contains("new ContextMenu"), body.Length.ToString());
        }
        check("Menus: um nome com mais de 60 caracteres tem o nome inteiro na dica", MainWindow.ListMenuTip(new string('x', 61)) == new string('x', 61) && MainWindow.ListMenuTip("Hades") == null && MainWindow.ListMenuTip(null!) == null, "");
    }

    // ---------------- Miras: importar uma lista grava o ficheiro uma vez
    static void Miras(Action<string, bool, string> check, string tmp)
    {
        var root = Path.Combine(tmp, "miras");
        Directory.CreateDirectory(root);
        var code = Enumerable.Range(0, 1).Select(_ => CrosshairCode.Encode(new ShareCrosshair { Format = XhFormat.Cs2V1, Style = 4, Red = 50, Green = 250, Blue = 50, Alpha = 255, Length = 2, Gap = -1, Thickness = 1, ScreenHeight = 1080 })).First();
        var lib = new CrosshairLibrary(root);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < CrosshairLibrary.MaxItems + 20; i++) lib.Add(Nome(i, "Crosshair"), code, save: false);
        lib.SaveNow();
        sw.Stop();
        var back = new CrosshairLibrary(root);
        check("Miras: 500 de uma vez gravam-se uma vez, em menos de 1 s, e o teto de 500 mantém-se", lib.Items.Count == CrosshairLibrary.MaxItems && back.Items.Count == CrosshairLibrary.MaxItems
            && sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms, {back.Items.Count}");
        check("Miras: nomes enormes ficam no máximo de caracteres, e os iguais ganham (2)", back.Items.All(x => x.Name.Length <= CrosshairLibrary.MaxName + 5)
            && back.Items.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == back.Items.Count, "");
        var one = new CrosshairLibrary(Path.Combine(tmp, "uma"));
        Directory.CreateDirectory(Path.Combine(tmp, "uma"));
        one.Add("só uma", code);
        check("Miras: guardar uma (sem save: false) continua a gravar logo", new CrosshairLibrary(Path.Combine(tmp, "uma")).Items.Count == 1, "");
        var xh = Src("Views", "MainWindow.Crosshairs.cs");
        check("Miras: importar uma lista acrescenta sem gravar e grava uma vez no fim", xh.Contains("if (XhLib.Add(name, cur, save: false) == null) continue;")
            && xh.Contains("if (added > 0) XhLib.SaveNow();"), "");
    }

    // ---------------- Listas dentro de um scroll maior (miras, Apply to accounts, Copy config… > To) e listas que caem
    static void Janelas(Action<string, bool, string> check)
    {
        // RowWindow a sério, sem janela: 1 000 linhas de 36 px dão um ecrã de linhas e o resto é espaço da mesma altura
        int made = -1, came = -1, cameFirst = -1;
        double top = -1, bottom = -1;
        int made2 = -1;
        var t = new Thread(() =>
        {
            var list = new System.Windows.Controls.ItemsControl();
            var scroll = new System.Windows.Controls.ScrollViewer { Content = new System.Windows.Controls.StackPanel { Children = { list } } };
            var w = new RowWindow<int>(scroll, list, 36) { Came = rows => came = rows.Count() };
            w.Show(Enumerable.Range(0, 1000));
            made = list.Items.Count;
            cameFirst = came;
            (top, bottom) = (list.Padding.Top, list.Padding.Bottom);
            w.Show(Enumerable.Range(0, 7));
            made2 = list.Items.Count;
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        var screen = (int)Math.Ceiling(System.Windows.SystemParameters.VirtualScreenHeight / 36) + MainWindow.IdleRowBlock;
        check("Listas: 1 000 linhas de 36 px fazem um ecrã e meio bloco (o resto é espaço da mesma altura por baixo)",
            made > 0 && made <= screen + MainWindow.IdleRowBlock && cameFirst == made && came == 7 && top == 0 && Math.Abs(bottom - (1000 - made) * 36) < 0.5, $"{made} feitas, em baixo {bottom}");
        check("Listas: poucas linhas, todas, e sem espaço a mais", made2 == 7, $"{made2}");

        var xh = Src("Views", "MainWindow.Crosshairs.cs");
        var xaml = Src("MainWindow.xaml");
        string Height(string key) => Regex.Match(xaml, $@"<Style x:Key=""{key}"" TargetType=""Border"">\s*<Setter Property=""Height"" Value=""(\d+)""/>").Groups[1].Value;
        check("Miras: a lista (até 500) faz só as linhas à vista, com a altura do desenho (XhRowBox)",
            xh.Contains("_xhListRows ??= new RowWindow<XhRow>(XhScroll, XhList, XhRowHeight);") && xh.Contains("_xhListRows.Show(shown);") && !xh.Contains("XhList.ItemsSource = shown;")
            && Height("XhRowBox") == MainWindow.XhRowHeight.ToString(), Height("XhRowBox"));
        check("Miras: Apply to accounts faz só as contas à vista nos três grupos, com a altura do desenho (XhAccBox)",
            new[] { "XhCanList", "XhHasList", "XhLaunchList" }.All(n => Regex.IsMatch(xh, $@"new RowWindow<XhAccRow>\(XhApplyScroll, {n}, XhAccRowHeight\)"))
            && xaml.Contains("<ScrollViewer x:Name=\"XhApplyScroll\" Grid.Row=\"1\" Padding=\"22,0\" VerticalScrollBarVisibility=\"Auto\">")
            && Height("XhAccBox") == MainWindow.XhAccRowHeight.ToString() && !xh.Contains("XhCanList.ItemsSource ="), Height("XhAccBox"));
        var drawn = 0;
        var row = new XhRow { Name = "a", MakeImage = _ => { drawn++; return null!; } };
        var acc = new XhAccRow { Name = "b", MakeImage = () => { drawn++; return null!; } };
        var cfgRow = new CfgAccountRow { MakeCrosshair = _ => { drawn++; return null!; } };
        var before = drawn;
        _ = row.Image; _ = row.Small; _ = acc.Image; _ = cfgRow.CrosshairSmall;
        check("Miras e Configs: as imagens das miras só se desenham quando a linha se mostra", before == 0 && drawn == 4, $"{before} {drawn}");
        check("Miras e Configs: as linhas dão as imagens a desenhar, não as desenhadas",
            xh.Contains("MakeImage = size => CrosshairImage(c, size)") && xh.Contains("MakeImage = fit == XhFit.NeedsLaunch ? null : () => CrosshairImage(Cs2Config.ReadCrosshair(set), 22),")
            && Src("Views", "MainWindow.Configs.cs").Contains("MakeCrosshair = size => CrosshairImage(xh, size),"), "");

        var cfg = Src("Views", "MainWindow.Configs.cs");
        var to = Regex.Match(xaml, @"<ItemsControl x:Name=""CfgToList""[\s\S]*?<Border Height=""(\d+)""").Groups[1].Value;
        check("Configs: Copy config… > To faz só as contas à vista, refeito com o filtro e o From",
            cfg.Contains("_cfgToRows ??= new RowWindow<CfgAccountRow>(CfgCopyScroll, CfgToList, CfgToRowHeight);") && cfg.Contains("_cfgToRows.Show(_cfgToView.OfType<CfgAccountRow>());")
            && cfg.Contains("void CfgToSearch_Changed(object sender, TextChangedEventArgs e) => ShowCfgTo();") && !cfg.Contains("CfgToList.ItemsSource = _cfgToView;")
            && Regex.Matches(cfg, @"_cfgToView\?\.Refresh\(\)").Count == 0 && to == MainWindow.CfgToRowHeight.ToString() && xaml.Contains("<ScrollViewer x:Name=\"CfgCopyScroll\""), to);
        // The view of To is no longer shown by the list itself: one from a CollectionViewSource failed on Refresh (NullReferenceException)
        var refreshed = -1;
        var t2 = new Thread(() =>
        {
            var source = new System.Collections.ObjectModel.ObservableCollection<int>(Enumerable.Range(0, 1000));
            var view = new System.Windows.Data.ListCollectionView(source) { Filter = o => (int)o % 2 == 0 };
            GC.Collect(); GC.WaitForPendingFinalizers();
            view.Filter = o => (int)o % 10 == 0;
            view.Refresh();
            refreshed = view.Cast<int>().Count();
        });
        t2.SetApartmentState(ApartmentState.STA);
        t2.Start();
        t2.Join();
        check("Configs: a vista de To é uma ListCollectionView sua, que se filtra outra vez sem nenhuma lista a mostrá-la",
            cfg.Contains("_cfgToView = new System.Windows.Data.ListCollectionView(_cfgRows);") && !cfg.Contains("new System.Windows.Data.CollectionViewSource { Source = _cfgRows }") && refreshed == 100, $"{refreshed}");

        var theme = Src("Theme.xaml");
        var combos = Regex.Matches(theme, @"<ControlTemplate TargetType=""ComboBox"">[\s\S]*?</ControlTemplate>\s*</Setter.Value>").Select(m => m.Value).Where(v => v.Contains("<ItemsPresenter/>") && v.Contains("<Popup")).ToList();   // the ones that drop down (Tabs is a row of tabs)
        check("Listas que caem: as ComboBox (1 000 contas em From, Main, Compare) fazem só os itens à vista",
            // one template for every list that drops down (FieldCombo takes the base one)
            combos.Count >= 1 && combos.All(v => v.Contains("<ScrollViewer CanContentScroll=\"True\">"))
            && Regex.IsMatch(theme, @"<Style x:Key=""FieldCombo"" TargetType=""ComboBox"" BasedOn=""\{StaticResource \{x:Type ComboBox\}\}"">\s*<Setter Property=""FontSize"" Value=""12.5""/>\s*</Style>")
            && Regex.IsMatch(theme, @"<Style TargetType=""ComboBox"">[\s\S]{0,900}<Setter Property=""ItemsPanel"">\s*<Setter.Value>\s*<ItemsPanelTemplate>\s*<VirtualizingStackPanel/>"), $"{combos.Count}");

        var servers = Regex.Match(xaml, @"<ListBox x:Name=""ServerList""[^>]*>").Value;
        var title = Regex.Match(xaml, @"<DataTemplate x:Key=""ServerRow"">[\s\S]*?<TextBlock Text=""\{Binding RowTitle\}""[^>]*>").Value;
        check("Servers: um nome enorme corta-se com reticências e não alarga as linhas (as listas não deslizam para o lado; as colunas ficam debaixo dos títulos)",
            !servers.Contains("HorizontalScrollBarVisibility") && Regex.IsMatch(theme, @"<Style TargetType=""ListBox"">[\s\S]{0,400}<Setter Property=""ScrollViewer.HorizontalScrollBarVisibility"" Value=""Disabled""/>")
            && title.Contains("TextTrimming=\"CharacterEllipsis\""), "");

        var bell = Src("Views", "MainWindow.Notices.cs");
        check("Sino: a lista abre com as primeiras linhas e o resto vem logo a seguir, aos blocos (e um desenho novo pára o antigo)",
            MainWindow.NoticeRowsAtOnce is > 0 and <= 40 && bell.Contains("for (var i = 0; i < first; i++) Add(items[i]);") && bell.Contains("if (gen != _noticeGen) return;")
            && bell.Contains("System.Windows.Threading.DispatcherPriority.Background"), "");
    }

    // ---------------- A biblioteca vem do auxiliar aos blocos, e as conquistas vão aos lotes
    sealed class BibliotecaFalsa : IHelperGame
    {
        public int Lidas;
        public List<LibraryApp> Jogos = new();
        public string? Connect() => null;
        public HelperReply Hello() => new() { Ok = true, SteamId = FakeGame.FakeSteamId };
        public HelperReply Achievements() => new() { Error = "no game" };
        public HelperReply Set(List<AchievementChange> changes) => new() { Error = "no game" };
        public HelperReply Library() { Lidas++; return new() { Ok = true, SteamId = FakeGame.FakeSteamId, Games = Jogos }; }
        public string? Check() => null;
        public void Dispose() { }
    }

    static void Paginas(Action<string, bool, string> check)
    {
        // 120 000 jogos com os nomes mais pesados em JSON (200 caracteres, CJK, emoji e árabe escritos como \uXXXX)
        var falsa = new BibliotecaFalsa();
        for (var i = 0; i < 120_000; i++)
            falsa.Jogos.Add(new LibraryApp { AppId = (uint)(1_000_000 + i), Name = (i + " " + string.Concat(Enumerable.Repeat("测试游戏永遠の物語العربية", 20)))[..200], Kind = i % 7 == 0 ? "application" : "game", ForEveryone = i % 11 == 0 });
        var maior = 0;
        var pedidos = 0;
        Task<HelperReply> Ask(int from)
        {
            pedidos++;
            var req = HelperProtocol.Read<HelperRequest>(HelperProtocol.Write(new HelperRequest { Re = pedidos, Op = HelperProtocol.OpLibrary, From = from }))!;
            var line = HelperProtocol.Write(SteamHelper.Handle(falsa, req));
            maior = Math.Max(maior, Encoding.UTF8.GetByteCount(line));
            return Task.FromResult(HelperProtocol.Read<HelperReply>(line)!);
        }
        var lidos = SteamGames.ReadPages(Ask, FakeGame.FakeSteamId).GetAwaiter().GetResult();
        check("Biblioteca: 120 000 jogos vêm todos, aos blocos, cada resposta abaixo da linha máxima do auxiliar (8 MB), lida uma vez",
            lidos.Count == 120_000 && lidos.Select(g => g.AppId).Distinct().Count() == 120_000 && maior < HelperProtocol.MaxLine && falsa.Lidas == 1
            && pedidos == (120_000 + SteamLibrary.PageApps - 1) / SteamLibrary.PageApps && lidos.All(g => g.Name!.Length <= 200),
            $"{lidos.Count} jogos em {pedidos} pedidos, maior resposta {maior} bytes, lida {falsa.Lidas} vez(es)");
        var pequena = new BibliotecaFalsa { Jogos = falsa.Jogos.Take(3).ToList() };
        var uma = SteamHelper.Handle(pequena, new HelperRequest { Re = 1, Op = HelperProtocol.OpLibrary });
        check("Biblioteca: uma biblioteca pequena vem numa resposta só (Next 0)", uma.Ok && uma.Games!.Count == 3 && uma.Next == 0, "");
        check("Biblioteca: um pedido com From fora dos limites não é válido",
            !HelperProtocol.Valid(new HelperRequest { Re = 1, Op = HelperProtocol.OpLibrary, From = -1 }) && !HelperProtocol.Valid(new HelperRequest { Re = 1, Op = HelperProtocol.OpLibrary, From = SteamLibrary.MaxApps })
            && HelperProtocol.Valid(new HelperRequest { Re = 1, Op = HelperProtocol.OpLibrary, From = SteamLibrary.PageApps }), "");
        // Uma resposta que não anda (Next igual ou para trás) acaba a leitura em vez de pedir para sempre; outra conta a meio falha
        var voltas = 0;
        var parada = SteamGames.ReadPages(f => { voltas++; return Task.FromResult(new HelperReply { Ok = true, SteamId = FakeGame.FakeSteamId, Games = new() { new() { AppId = (uint)(10 + voltas), Name = "g", Kind = "game" } }, Next = f }); }, FakeGame.FakeSteamId).GetAwaiter().GetResult();
        string? outra = null;
        try { SteamGames.ReadPages(f => Task.FromResult(new HelperReply { Ok = true, SteamId = f == 0 ? FakeGame.FakeSteamId : FakeGame.OtherSteamId, Games = new(), Next = f == 0 ? 5 : 0 }), FakeGame.FakeSteamId).GetAwaiter().GetResult(); }
        catch (InvalidOperationException e) { outra = e.Message; }
        check("Biblioteca: um bloco que não avança acaba a leitura, e outra conta a meio dá erro", voltas == 1 && parada.Count == 1 && outra == "Steam switched to another account.", $"{voltas} {outra}");
        check("Biblioteca: o app pede a biblioteca aos blocos", Src("Core", "Steam", "Local", "SteamGames.cs").Contains("await ReadPages(from => c.Ask(HelperProtocol.OpLibrary, from: from), hello.SteamId)"), "");
    }

    static void Lotes(Action<string, bool, string> check)
    {
        var items = Enumerable.Range(0, 25_000).Select(i => new AchievementState { Id = "ACH_" + i, Name = "a" + i }).ToList();
        var changes = items.Select(a => new AchievementChange { Id = a.Id, On = true }).ToList();
        var partes = new List<int>();
        var vistos = new List<(int Done, int Total)>();
        var progress = new Prog(vistos);
        Task<HelperReply> Set(List<AchievementChange> part)
        {
            partes.Add(part.Count);
            var on = part.Select(c => c.Id).ToHashSet();
            foreach (var a in items.Where(a => on.Contains(a.Id))) a.Achieved = true;
            return Task.FromResult(new HelperReply { Ok = true, Items = items.Select(a => new AchievementState { Id = a.Id, Achieved = a.Achieved }).ToList(), Failed = new() { "x" } });
        }
        var (after, failed, why) = SteamGames.SetInParts(changes, Set, items, progress).GetAwaiter().GetResult();
        check("Conquistas: 25 000 mudanças vão em lotes de 10 000 até ao fim, com o progresso de cada lote",
            why == null && partes.SequenceEqual(new[] { 10_000, 10_000, 5_000 }) && after.Count(a => a.Achieved) == 25_000 && failed.Count == 3
            && vistos.SequenceEqual(new[] { (10_000, 25_000), (20_000, 25_000), (25_000, 25_000) }), string.Join(",", partes) + " | " + string.Join(",", vistos));
        // Um lote recusado pára aí: a lista depois do último lote que respondeu, e porquê
        var n = 0;
        var meio = SteamGames.SetInParts(changes, part => Task.FromResult(++n == 2 ? new HelperReply { Error = "Steam refused" } : new HelperReply { Ok = true, Items = new() { new() { Id = "lote" + n } } }), items).GetAwaiter().GetResult();
        check("Conquistas: um lote recusado pára o resto e diz porquê, com a lista do último lote que respondeu",
            n == 2 && meio.Why == "Steam refused" && meio.After is [{ Id: "lote1" }], $"{n} {meio.Why}");
        // O helper que pára ou não responde no 2.º lote: o 1.º já mudou na Steam, por isso volta com a lista dele e porquê (e o histórico
        // ganha a entrada que o desfaz), em vez de uma exceção que deixava essas mudanças sem Undo
        var k = 0;
        (List<AchievementState> After, List<string> Failed, string Why) caiu = default;
        string? lancou = null;
        try
        {
            caiu = SteamGames.SetInParts(changes, part => ++k == 2 ? throw new TimeoutException("The Steam helper didn't answer in 30 s, so it was stopped.")
                : Task.FromResult(new HelperReply { Ok = true, Items = new() { new() { Id = "ACH_0", Achieved = true } } }), items.Take(1).Select(a => new AchievementState { Id = a.Id }).ToList()).GetAwaiter().GetResult();
        }
        catch (Exception ex) { lancou = ex.Message; }
        var hCaiu = new AchievementHistory();
        var eCaiu = caiu.After == null ? null : hCaiu.Add(1, FakeGame.FakeSteamId, "g", "set", [new AchievementState { Id = "ACH_0" }], caiu.After, DateTime.UtcNow, changes.Select(c => c.Id));
        check("Conquistas: um helper que pára a meio dos lotes deixa no histórico o que os lotes anteriores mudaram",
            lancou == null && k == 2 && caiu.Why == "The Steam helper didn't answer in 30 s, so it was stopped." && eCaiu?.Changes is [{ Id: "ACH_0", On: true }],
            $"{k} {lancou ?? caiu.Why}");
        var primeiro = 0;
        string? noPrimeiro = null;
        try { SteamGames.SetInParts(changes, part => { primeiro++; throw new InvalidOperationException("The Steam helper stopped."); }, items).GetAwaiter().GetResult(); }
        catch (InvalidOperationException ex) { noPrimeiro = ex.Message; }
        check("Conquistas: um helper que pára no 1.º lote continua a dar o erro (nada mudou)", primeiro == 1 && noPrimeiro == "The Steam helper stopped.", noPrimeiro ?? "");
        var games = Src("Core", "Steam", "Local", "SteamGames.cs");
        var ach = Src("Views", "MainWindow.Achievements.cs");
        check("Conquistas: Apply e Undo aceitam até 100 000 mudanças (o teto de um pedido continua 10 000), e Lock all não pára nas primeiras 10 000",
            HelperProtocol.MaxApply == 100_000 && HelperProtocol.MaxChanges == 10_000 && games.Contains("if (changes.Count > HelperProtocol.MaxApply) throw new ArgumentException(\"Too many changes at once.\");")
            && games.Contains("await SetInParts(changes, part => c.Ask(HelperProtocol.OpSet, part, SetWait), before.Items, progress)")
            && ach.Contains("On = false }).Take(HelperProtocol.MaxApply).ToList();") && !ach.Contains("Take(HelperProtocol.MaxChanges)"), "");
        check("Conquistas: o botão Apply conta os lotes enquanto vão", ach.Contains("progress: parts);") && ach.Contains("AchApplyBtn.Content = _achProgress ?? AchApplyButton(n);")
            && MainWindow.AchApplyingText(10_000, 25_000).Contains("25"), MainWindow.AchApplyingText(10_000, 25_000));
        var hist = new AchievementHistory();
        var before = Enumerable.Range(0, 25_000).Select(i => new AchievementState { Id = "ACH_" + i }).ToList();
        var e = hist.Add(1, FakeGame.FakeSteamId, "g", "set", before, after, DateTime.UtcNow, changes.Select(c => c.Id));
        check("Conquistas: o histórico guarda as 25 000 numa entrada, e o Undo desfaz todas", e?.Changes.Count == 25_000 && AchievementHistory.Inverse(e!).Count == 25_000, $"{e?.Changes.Count}");
    }

    /// <summary>Progress that reports at once, on the same thread (Progress&lt;T&gt; posts to the thread pool).</summary>
    sealed class Prog(List<(int, int)> seen) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) v) => seen.Add(v);
    }

    // ---------------- Servers: as linhas ficavam com a largura de uma janela mais larga
    // Servers visto numa janela larga, outra página, a janela mais estreita e Servers outra vez: o VirtualizingStackPanel deixava as
    // linhas com a largura antiga (1 078 px numa lista de 858), as colunas saíam de baixo dos títulos e o Join ficava fora da vista
    // até um scroll. Abrir a página mede outra vez o painel das linhas (ServerRowsFit).
    static void LinhasDoServers(Action<string, bool, string> check)
    {
        var r = new List<(string, bool, string)>();
        var t = new Thread(() =>
        {
            try
            {
                const string ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";
                var list = (System.Windows.Controls.ListBox)System.Windows.Markup.XamlReader.Parse($@"<ListBox {ns} VirtualizingPanel.IsVirtualizing='True' VirtualizingPanel.VirtualizationMode='Recycling'
                    ScrollViewer.HorizontalScrollBarVisibility='Disabled'>
                    <ListBox.ItemContainerStyle><Style TargetType='ListBoxItem'><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
                        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'><Grid><ContentPresenter/></Grid></ControlTemplate></Setter.Value></Setter></Style></ListBox.ItemContainerStyle>
                    <ListBox.ItemTemplate><DataTemplate><Grid MinHeight='46'><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='116'/><ColumnDefinition Width='80'/></Grid.ColumnDefinitions>
                        <TextBlock Text='{{Binding}}' TextTrimming='CharacterEllipsis'/><TextBlock Grid.Column='2' Text='Join'/></Grid></DataTemplate></ListBox.ItemTemplate></ListBox>");
                list.ItemsSource = Enumerable.Range(0, 300).Select(i => Nome(i, "EU Retakes")).ToList();
                var page = new System.Windows.Controls.Grid();
                page.Children.Add(list);
                var root = new System.Windows.Controls.Grid();
                root.Children.Add(page);
                void Lay(double w) { root.Measure(new System.Windows.Size(w, 600)); root.Arrange(new System.Windows.Rect(0, 0, w, 600)); root.UpdateLayout(); }
                double Row0() => (list.ItemContainerGenerator.ContainerFromIndex(0) as System.Windows.FrameworkElement)?.ActualWidth ?? -1;
                Lay(1240);
                var wide = Row0();
                page.Visibility = System.Windows.Visibility.Collapsed; Lay(1240); Lay(900);
                page.Visibility = System.Windows.Visibility.Visible; Lay(900);
                var stale = Row0();
                Inside<System.Windows.Controls.VirtualizingStackPanel>(list)?.InvalidateMeasure(); Lay(900);
                var fit = Row0();
                r.Add(("Servers: com a página a abrir, as linhas medem-se outra vez na largura da lista", wide > 1000 && fit > 0 && fit <= list.ActualWidth + 0.5,
                    $"larga {wide}, ao voltar {stale}, depois {fit}, lista {list.ActualWidth}"));
            }
            catch (Exception e) { r.Add(("Servers: o ensaio das linhas correu", false, e.Message)); }
        });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        foreach (var (n, ok, d) in r) check(n, ok, d);
        var servers = Src("Views", "MainWindow.Servers.cs");
        check("Servers: abrir a página mede outra vez o painel das linhas",
            Src("Views", "MainWindow.Window.cs").Contains("if (id == \"Servers\") ServerRowsFit();")
            && servers.Contains("void ServerRowsFit() => Dispatcher.BeginInvoke(() => Inside<VirtualizingStackPanel>(ServerList)?.InvalidateMeasure(), DispatcherPriority.ContextIdle);"), "");
    }

    static T? Inside<T>(System.Windows.DependencyObject d) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is T found) return found;
            if (Inside<T>(c) is T deeper) return deeper;
        }
        return null;
    }

    // ---------------- Tetos que seguram a interface: sino, automações, Jump List, drops
    static void Tetos(Action<string, bool, string> check)
    {
        var drops = new WeeklyDrops();
        var utc = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var ids = Enumerable.Range(0, 1000).Select(i => (76561198000000000L + i).ToString()).ToList();
        var marked = ids.Count(id => drops.MarkClaimed(id, utc));
        check("Drops: com 1 000 contas, todas se marcam (a 501.ª dizia Couldn't mark this account)", marked == 1000 && ids.All(id => drops.Claimed(id, utc)), $"{marked}");
        check("Drops: o teto é o mesmo da cópia de segurança (uma cópia de 1 000 contas restaura)", WeeklyDrops.MaxAccounts == SettingsBackup.MaxAccounts && WeeklyDrops.MaxAccounts >= 1000, "");
        // Cheio só com horas (todas as contas com perfil público contam): a mais antiga sem marca dá lugar, a marca entra sempre
        var full = new WeeklyDrops();
        var hoursOnly = Enumerable.Range(0, WeeklyDrops.MaxAccounts).Select(i => (76561198100000000L + i).ToString()).ToList();
        for (var i = 0; i < hoursOnly.Count; i++) full.NoteHours(hoursOnly[i], 100 + i, utc.AddDays(-7 * (i % 3)));
        var newcomer = "76561198199999999";
        check("Drops: cheio de contas só com horas, marcar uma conta nova funciona e o total fica no teto",
            full.Accounts.Count == WeeklyDrops.MaxAccounts && full.MarkClaimed(newcomer, utc) && full.Claimed(newcomer, utc) && full.Accounts.Count == WeeklyDrops.MaxAccounts, $"{full.Accounts.Count}");
        var allMarked = new WeeklyDrops();
        foreach (var id in hoursOnly) allMarked.MarkClaimed(id, utc);
        check("Drops: cheio de contas marcadas, nenhuma marca é tirada (a nova não entra)", !allMarked.MarkClaimed(newcomer, utc) && hoursOnly.All(id => allMarked.Claimed(id, utc)), "");
        // Todas as contas públicas contam (NoteAllHours a cada tique): 500 e 1 000 contas marcam-se sempre, também com o ficheiro já
        // cheio de contas antigas só com horas, e o tique seguinte não tira nenhuma marca
        foreach (var count in new[] { 500, 1000 })
        {
            var week = new WeeklyDrops();
            for (var i = 0; i < WeeklyDrops.MaxAccounts; i++) week.NoteHours((76561198300000000L + i).ToString(), 10 + i, utc.AddDays(-14));
            var mine = Enumerable.Range(0, count).Select(i => ((76561198400000000L + i).ToString(), (double?)(50 + i))).ToList();
            var tick = Stopwatch.StartNew();
            var noted = week.NoteAllHours(mine, utc);
            var firstMs = tick.ElapsedMilliseconds;
            var undo = week.MarkAll(mine.Select(m => m.Item1), utc, true);
            tick.Restart();
            week.NoteAllHours(mine.Select(m => (m.Item1, (double?)(m.Item2 + 1))), utc);
            var nextMs = tick.ElapsedMilliseconds;
            check($"Drops: {count} contas públicas com o ficheiro cheio de antigas, todas se marcam e o tique seguinte não tira marcas, depressa",
                noted && undo.Count == count && mine.All(m => week.Claimed(m.Item1, utc)) && week.Accounts.Count == WeeklyDrops.MaxAccounts && firstMs < 3000 && nextMs < 50,
                $"{undo.Count} marcadas, 1.º tique {firstMs} ms, seguinte {nextMs} ms");
        }
        var bell = new NoticeCenter(null);
        for (var i = 0; i < 2000; i++) bell.Add((NoticeArea)(i % 17), (NoticeLevel)(i % 4), i % 10 == 1 ? new string('n', 5000) : Nome(i, "Notice"), AppClock.Now.AddSeconds(-i));
        check("Sino: 2 000 avisos ficam nos que ele guarda, e um texto enorme fica cortado", bell.Items.Count == NoticeCenter.Max && bell.Items.All(n => n.Text.Length <= NoticeCenter.MaxText + 1), $"{bell.Items.Count}");
        var trace = new AutoTrace();
        for (var i = 0; i < 2000; i++) trace.Add(new AutoRun { Id = "a" + (i % 50), Name = Nome(i, "Automation"), At = DateTime.Now.AddSeconds(-i), When = Nome(i, "when"), Result = "ok" });
        check("Automações: 2 000 corridas de 50 automações ficam nas 300 do histórico, 20 por automação", trace.Runs.Count <= AutoTrace.Total && trace.Runs.GroupBy(r => r.Id).All(x => x.Count() <= AutoTrace.PerAutomation), $"{trace.Runs.Count}");
        var accs = Enumerable.Range(0, 1000).Select(i => new Commands.JumpAccount((76561198000000000L + i).ToString(), Nome(i, "conta"), DateTime.Now.AddMinutes(-i), i == 3)).ToList();
        var sw = Stopwatch.StartNew();
        var jump = Commands.JumpEntries(true, false, true, accs.Count, accs, hideNames: false);
        sw.Stop();
        check("Jump List: com 1 000 contas fica nas últimas usadas, depressa", jump.Count(e => e.Category != null) <= Commands.JumpAccounts && sw.ElapsedMilliseconds < 200, $"{jump.Count} em {sw.ElapsedMilliseconds} ms");
    }
}
