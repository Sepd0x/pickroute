#nullable enable
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// A janela abre onde ficou (tamanho, sítio e maximizada), e volta ao centro quando o ecrã onde estava já não existe; os textos que
// mandam para o Settings dizem a secção onde a coisa está; o tour diz o que o Next account faz e mostra as Automations.
static class JanelaLugarTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static WindowPlace P(int l, int t, int r, int b, bool max = false) => new() { Left = l, Top = t, Right = r, Bottom = b, Maximized = max };

    public static void Run(Action<string, bool, string> check)
    {
        Lugar(check);
        Caminhos(check);
        Tour(check);
    }

    static void Lugar(Action<string, bool, string> check)
    {
        // Dois ecrãs: o principal 2560x1440 (barra de 48 em baixo) e um 1920x1080 à esquerda, mais abaixo
        var two = new List<MainWindow.PxRect> { new(0, 0, 2560, 1392), new(-1920, 434, 0, 1466) };
        var one = new List<MainWindow.PxRect> { new(0, 0, 2560, 1392) };
        check("Lugar: no ecrã principal abre onde estava", MainWindow.PlaceFits(P(600, 200, 1840, 1000), two), "");
        check("Lugar: no 2.º ecrã abre lá enquanto o ecrã existe", MainWindow.PlaceFits(P(-1800, 500, -560, 1300), two), "");
        check("Lugar: com o 2.º ecrã desligado volta ao centro", !MainWindow.PlaceFits(P(-1800, 500, -560, 1300), one), "");
        check("Lugar: num sítio que nenhum ecrã tem (-6000) volta ao centro", !MainWindow.PlaceFits(P(-6000, 40, -4760, 840), two), "");
        check("Lugar: 170 px da barra de título à vista chegam para a agarrar", MainWindow.PlaceFits(P(-2990, 500, -1750, 1300), two), "");
        check("Lugar: só 100 px à vista não chegam", !MainWindow.PlaceFits(P(-3060, 500, -1820, 1300), two), "");
        check("Lugar: a barra de título acima do ecrã não abre lá", !MainWindow.PlaceFits(P(600, -300, 1840, 500), one), "");
        check("Lugar: a barra de título debaixo da barra de tarefas não abre lá", !MainWindow.PlaceFits(P(600, 1380, 1840, 2180), one), "");
        check("Lugar: um tamanho partido (pequeno, enorme ou ao contrário) não abre", !MainWindow.PlaceFits(P(100, 100, 300, 200), one)
            && !MainWindow.PlaceFits(P(0, 0, 40000, 900), one) && !MainWindow.PlaceFits(P(900, 900, 100, 100), one), "");
        check("Lugar: nada guardado ou sem ecrãs abre como sempre", !MainWindow.PlaceFits(null!, one) && !MainWindow.PlaceFits(P(600, 200, 1840, 1000), new List<MainWindow.PxRect>()), "");
        // Barra de tarefas em cima (48 px): GetWindowPlacement dá o sítio a partir da área de trabalho, o ecrã está 48 abaixo
        var topBar = new List<MainWindow.PxRect> { new(0, 48, 1920, 1080) };
        check("Lugar: com a barra de tarefas em cima conta a diferença da área de trabalho", MainWindow.PlaceFits(P(100, 0, 1340, 800), topBar, 0, 48)
            && !MainWindow.PlaceFits(P(100, -40, 1340, 760), topBar, 0, 48), "");

        // Maximizada: SW_SHOWMAXIMIZED, ou minimizada a partir de maximizada (WPF_RESTORETOMAXIMIZED)
        check("Lugar: maximizada fica maximizada, também minimizada a partir de maximizada", MainWindow.PlaceOf(0, 0, 10, 10, 3, 0).Maximized
            && MainWindow.PlaceOf(0, 0, 10, 10, 2, 2).Maximized && !MainWindow.PlaceOf(0, 0, 10, 10, 2, 0).Maximized && !MainWindow.PlaceOf(0, 0, 10, 10, 1, 0).Maximized, "");
        check("Lugar: o mesmo sítio não conta como mudança", MainWindow.SamePlace(P(1, 2, 3, 4, true), P(1, 2, 3, 4, true)) && !MainWindow.SamePlace(P(1, 2, 3, 4), P(1, 2, 3, 5))
            && !MainWindow.SamePlace(P(1, 2, 3, 4), P(1, 2, 3, 4, true)) && !MainWindow.SamePlace(null!, P(1, 2, 3, 4)), "");

        // Guardado no settings.json (uma propriedade pública com get e set) e lido outra vez; um settings.json de antes não a tem
        var prop = typeof(Settings).GetProperty(nameof(Settings.LastWindow));
        var saved = P(-1800, 500, -560, 1300, true);
        var back = JsonSerializer.Deserialize<WindowPlace>(JsonSerializer.Serialize(saved));
        check("Lugar: o sítio vai e volta do settings.json", prop?.CanRead == true && prop.CanWrite && prop.PropertyType == typeof(WindowPlace)
            && back != null && MainWindow.SamePlace(back, saved), "");
        check("Lugar: um settings.json de antes abre ao centro", new Settings().LastWindow == null, "");

        // Ligado nos sítios certos
        var ctor = Src("MainWindow.xaml.cs");
        var win = Src("Views", "MainWindow.Window.cs");
        var tray = Src("Views", "MainWindow.Tray.cs");
        var place = Src("Views", "MainWindow.Place.cs");
        check("Lugar: lido logo depois das definições, antes de a janela aparecer",
            Regex.IsMatch(ctor, @"_s = _demo \? new Settings\(\) : [^\n]+\n\s*ApplyPartsAtStart\(\);[^\n]*\n\s*PlaceAtStart\(\);"), "");
        check("Lugar: aplicado com a janela ainda escondida, antes do return do demo",
            Regex.IsMatch(win, @"base\.OnSourceInitialized\(e\);\n\s*PlaceWithHandle\([^\n]+\n\s*if \(_demo\) return;"), "");
        check("Lugar: guardado ao fechar quando mudou, nunca depois do Remove",
            win.Contains("if (!_demo && (_s.DataMonthBytes > 0 || (_placeMoved && !_removing)))"), "");
        check("Lugar: com um sítio guardado a bandeja não centra a janela",
            Regex.IsMatch(tray, @"if \(_placeAtStart == null\)\s*\{\s*if \(hidden\) _centerOnShow = true;\s*else \(Left, Top\) = CenterIn"), "");
        check("Lugar: o demo só usa um sítio pedido e nunca guarda",
            place.Contains("var p = _demo ? _placeWanted : _s?.LastWindow;") && place.Contains("if (_demo || _s == null || SamePlace(now, _s.LastWindow)) return;"), "");
        check("Lugar: começar escondido na bandeja não abre maximizada", place.Contains("if (p.Maximized && !_startHidden) WindowState = WindowState.Maximized;"), "");
    }

    // Os caminhos "Settings > X" que se leem na app: X é uma secção do Settings ou uma página com definições, e o que vem a seguir
    // existe nessa secção. Os do Windows, da Steam, do CS2 e do telemóvel são deles.
    static void Caminhos(Action<string, bool, string> check)
    {
        var sections = MainWindow.SettingsSections.Select(s => s.Name).Append("Modules").ToArray();
        var root = SecurityTests.Repo();
        var bad = new List<string>();
        var lit = new Regex(@"""(?:[^""\\\n]|\\.)*""");
        var texts = new List<(string File, string Text)>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|Privado)[\\/]")))
            foreach (var line in File.ReadAllLines(f))
            {
                var t = line.TrimStart();
                if (t.StartsWith("//") || !(t.Contains("Loc.T(") || t.Contains("Loc.F(") || t.Contains("Loc.Key("))) continue;
                foreach (Match m in lit.Matches(line)) texts.Add((Path.GetFileName(f), m.Value));
            }
        foreach (Match m in Regex.Matches(Src("MainWindow.xaml"), @"\b(?:Text|Content|ToolTip|Header)=""([^""]*)"""))
            texts.Add(("MainWindow.xaml", m.Groups[1].Value));
        foreach (var (file, text) in texts)
            foreach (Match m in Regex.Matches(text, @"(?<before>\S*\s?)Settings > (?<rest>[A-Z][A-Za-z0-9 ]*)"))
            {
                var before = m.Groups["before"].Value;
                // Windows Settings, Steam > Settings, CS2's own Settings > Game, the phone's Settings > About phone ...
                if (Regex.IsMatch(before, @"(Windows|Steam|>|phone's|phone|Android|iPhone|CS2's)\s?$")) continue;
                var rest = m.Groups["rest"].Value;
                if (Regex.IsMatch(rest, @"^(Game|Network|Connections|Security|About phone|System|Additional settings|Developer options|Apps|Installed apps|Mobile Hotspot)\b")) continue;
                if (!sections.Any(s => rest == s || rest.StartsWith(s + " ") || rest.StartsWith(s + "\n"))) bad.Add(file + ": " + text[..Math.Min(100, text.Length)]);
            }
        check("Caminhos: cada \"Settings > X\" da app começa por uma secção que o Settings tem", bad.Count == 0, string.Join(" | ", bad.Distinct().Take(8)));
        check("Caminhos: o Next account, o Open with CS2, a chave da Steam, o Remove e o Backup dizem a secção",
            MainWindow.NothingText(false, false).Contains("Settings > Quick actions and keys > Next account")
            && Src("Core", "Network", "SteamStatus.cs").Contains("Settings > Steam and CS2 to also see CS2 matchmaking")
            && Src("Views", "MainWindow.Automation.cs").Contains("\"No programs in Settings > Steam and CS2 > Open with CS2.\"")
            && Src("MainWindow.xaml").Contains("Settings > Maintenance > Remove Pickroute deletes the task.")
            && Src("Views", "MainWindow.Backup.cs").Contains("Settings > Maintenance > Backup and restore > Undo last restore."), "");
        // Nas 6 línguas, cada chave nova está traduzida e nenhuma velha ficou
        var olds = new[] { "Settings > Next account", "in Settings > Steam to", "Settings > Open with CS2", "Settings > Remove Pickroute", "Settings > Backup and restore > Undo", "does both at once" };
        var news = new[] { "Pick the steps in Settings > Quick actions and keys > Next account. Shortcut anywhere, even in game: {0}.",
            "Next account has nothing to do: turn on at least one step in Settings > Quick actions and keys > Next account.", "pick them in Settings > Quick actions and keys",
            "No programs in Settings > Steam and CS2 > Open with CS2.", "Settings > Steam and CS2 > Open with CS2", "Settings > Quick actions and keys > Next account: which steps it runs",
            "Add a Steam Web API key in Settings > Steam and CS2 to also see CS2 matchmaking.", Texts.Tour[3].Text, Texts.Tour[4].Text, Texts.TourAgainTip };
        foreach (var code in new[] { "de", "es", "pl", "pt-BR", "ru", "tr" })
        {
            var json = Src("Lang", code + ".json");
            var left = olds.Where(o => json.Contains("\"" + o) || json.Contains(" " + o)).ToList();
            var missing = news.Where(k => !json.Contains("\"" + k.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\": \"")).ToList();
            check($"Caminhos: {code} tem as chaves novas e nenhuma velha", left.Count == 0 && missing.Count == 0, string.Join(" | ", left.Concat(missing)));
        }
    }

    static void Tour(Action<string, bool, string> check)
    {
        var acc = Texts.Tour.First(s => s.Target == "NavAccounts").Text;
        check("Tour: o Accounts diz o que o Next account faz (IP, conta seguinte, voltar ao servidor)",
            acc.Contains("changes the IP") && acc.Contains("logs in to the next account") && acc.Contains("rejoins") && !acc.Contains("both"), acc);
        var i = Array.FindIndex(Texts.Tour, s => s.Target == "NavAutomations");
        check("Tour: uma paragem das Automations, antes do Phone setup que fecha o tour", i >= 0 && i == Texts.Tour.Length - 2 && Texts.Tour[i].Title == "Automations"
            && Texts.Tour[i].Text.Contains("Test"), i.ToString());
        check("Tour: a dica do Show the tour again diz as paragens todas", Texts.TourAgainTip.Contains("Accounts, Automations and Phone setup"), Texts.TourAgainTip);
    }
}
