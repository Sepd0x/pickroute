#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using SRT;
using SRT.Core;

// 28 nov. à noite, a janela maximizada (publish/plano-28nov/MAX-critica.md, "O que entra hoje"): o Rafael num 2560x1440 a 100 % achou a
// app "bué pequena". Um teste por mudança: o zoom por degraus em cada tamanho, o recurso nas dicas e menus (e não nos Popup, que já o
// herdam), o mapa de cliques dividido pelo zoom, a lista da Regions mais larga e os tetos de Configs e Profiles.
static class JanelaGrandeTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var theme = Src("Theme.xaml");
        Zoom(check, xaml, theme);
        Mapa(check);
        Regioes(check);
        // as grelhas dos tetos são WPF: numa thread STA, e um erro conta como falha em vez de parar a suite
        string? err = null;
        var th = new Thread(() => { try { Tetos(check, xaml); } catch (Exception e) { err = e.Message; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start(); th.Join();
        check("Janela grande: os tetos de Configs e Profiles correram sem erro", err == null, err ?? "");
    }

    static void Zoom(Action<string, bool, string> check, string xaml, string theme)
    {
        var sizes = new (double W, double H, double Z)[]
        {
            (1240, 800, 1), (1366, 768, 1), (1600, 900, 1), (1240, 1600, 1), (1240, 4200, 1), (1020, 660, 1),
            (1920, 1032, 1.125), (1936, 1048, 1.125), (2560, 1392, 1.25), (2576, 1408, 1.25), (2560, 1400, 1.25), (3840, 2100, 1.25),
        };
        var bad = sizes.Where(s => MainWindow.ZoomFor(s.W, s.H) != s.Z).Select(s => $"{s.W}x{s.H}={MainWindow.ZoomFor(s.W, s.H)}").ToList();
        check("Janela grande: o zoom é 1 a 1240x800, nos portáteis e nas capturas altas do mapa; 1,125 a 1920x1080 maximizada; 1,25 a 2560x1440",
            bad.Count == 0 && MainWindow.ZoomFor(0, 0) == 1, string.Join(", ", bad));

        // degraus de 0,125: ao arrastar a borda só salta em duas linhas (1550x1000 e 1860x1200), nunca a cada pixel, e nunca passa 1,25
        var steps = new List<double>();
        var stepsOk = true;
        for (var w = 1000.0; w <= 4000; w += 7)
        {
            var z = MainWindow.ZoomFor(w, w * 800 / 1240);
            if (Math.Abs(z / MainWindow.ZoomStep - Math.Round(z / MainWindow.ZoomStep)) > 1e-9 || z < 1 || z > MainWindow.ZoomMax) stepsOk = false;
            if (steps.Count == 0 || steps[^1] != z) steps.Add(z);
        }
        check("Janela grande: o zoom anda em degraus de 0,125 (1, 1,125, 1,25), só sobe, e salta a 1550x1000 e a 1860x1200",
            stepsOk && steps.SequenceEqual(new[] { 1, 1.125, 1.25 }) && MainWindow.ZoomFor(1549, 1000) == 1 && MainWindow.ZoomFor(1550, 1000) == 1.125
            && MainWindow.ZoomFor(1859, 1200) == 1.125 && MainWindow.ZoomFor(1860, 1200) == 1.25 && MainWindow.ZoomMax == 1.25,
            string.Join(" ", steps));

        var t1 = MainWindow.ZoomTransform(1);
        var t2 = MainWindow.ZoomTransform(1.25);
        check("Janela grande: a 1 o recurso é o Transform.Identity (o mesmo do Theme), a 1,25 uma ScaleTransform congelada",
            ReferenceEquals(t1, Transform.Identity) && t2 is ScaleTransform { ScaleX: 1.25, ScaleY: 1.25, IsFrozen: true }, "");

        var win = Src("Views", "MainWindow.Window.cs");
        var apply = win[win.IndexOf("void ApplyZoom(double z)", StringComparison.Ordinal)..];
        apply = apply[..apply.IndexOf("\n    }", StringComparison.Ordinal)];
        var ctor = Src("MainWindow.xaml.cs");
        check("Janela grande: o SizeChanged da janela troca o recurso Zoom só quando o degrau muda, e a barra de arrastar acompanha os 40 px de cima",
            ctor.Contains("SizeChanged += (_, e) => ApplyZoom(ZoomFor(e.NewSize.Width, e.NewSize.Height));")
            && apply.Contains("if (z == _zoom) return;") && apply.Contains("Resources[\"Zoom\"] = ZoomTransform(z);") && apply.Contains("chrome.CaptionHeight = 40 * z;"), "");

        check("Janela grande: o zoom está no Grid logo dentro do RootBorder, e o Theme tem o Zoom a 1",
            Regex.IsMatch(xaml, @"<Border x:Name=""RootBorder""[^>]*>\n(\s*<!--[^\n]*-->\n)?\s*<Grid LayoutTransform=""\{DynamicResource Zoom\}"">")
            && theme.Contains("<x:Static x:Key=\"Zoom\" Member=\"Transform.Identity\"/>"), "");

        // as dicas e os menus de botão direito são janelas à parte que não herdam o zoom; os Popup (a lista da ComboBox, o Preset, o Add,
        // o Sync) herdam-no de quem os abre, e com o recurso ficavam a 1,56
        static string StyleOf(string src, string type)
        {
            var at = src.IndexOf($"<Style TargetType=\"{type}\">", StringComparison.Ordinal);
            return at < 0 ? "" : src[at..src.IndexOf("</Style>", at, StringComparison.Ordinal)];
        }
        var popups = Regex.Matches(xaml + theme, @"<Popup\b[^>]*>").Select(m => m.Value).ToList();
        check("Janela grande: as dicas e os menus de botão direito levam o zoom; nenhum Popup o leva outra vez",
            StyleOf(theme, "ToolTip").Contains("<Setter Property=\"LayoutTransform\" Value=\"{DynamicResource Zoom}\"/>")
            && StyleOf(theme, "ContextMenu").Contains("<Setter Property=\"LayoutTransform\" Value=\"{DynamicResource Zoom}\"/>")
            && popups.Count >= 6 && popups.All(p => !p.Contains("LayoutTransform")) && !Regex.IsMatch(xaml + theme, @"<Popup\.LayoutTransform|<ToolTip\.LayoutTransform"),
            $"{popups.Count} popups");
        // o menu feito em código (Profiles > Copy the look of an account…) não é de nenhum elemento: leva o zoom da janela à mão
        var codeMenus = Regex.Matches(string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Views"), "*.cs").Select(File.ReadAllText)), @"new ContextMenu\b[^;]*;")
            .Select(m => m.Value).ToList();
        check("Janela grande: os menus feitos em código levam o zoom da janela",
            codeMenus.Count >= 1 && codeMenus.All(m => m.Contains("LayoutTransform = ZoomTransform(_zoom)")), string.Join(" | ", codeMenus));

        // numa janela WPF a sério: o recurso da janela chega às dicas e menus (que não estão na árvore dela) e um Popup herda a escala
        string? err = null;
        double tipZoom = 0, menuZoom = 0;
        var th = new Thread(() =>
        {
            try
            {
                var tip = new ToolTip { Content = "x" };
                tip.SetResourceReference(FrameworkElement.LayoutTransformProperty, "Zoom");
                var menu = new ContextMenu();
                menu.SetResourceReference(FrameworkElement.LayoutTransformProperty, "Zoom");
                var b = new Button { ToolTip = tip, ContextMenu = menu };
                var w = new Window { Content = new Grid { Children = { b } }, Width = 400, Height = 300, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -10000 };
                w.Resources["Zoom"] = MainWindow.ZoomTransform(1.25);
                w.Show();
                tip.PlacementTarget = b; tip.IsOpen = true;
                menu.PlacementTarget = b; menu.IsOpen = true;
                w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                tipZoom = tip.LayoutTransform.Value.M11;
                menuZoom = menu.LayoutTransform.Value.M11;
                tip.IsOpen = false; menu.IsOpen = false;
                w.Close();
            }
            catch (Exception e) { err = e.Message; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start(); th.Join();
        check("Janela grande: uma dica e um menu abertos numa janela com Zoom 1,25 tomam o zoom dela",
            err == null && tipZoom == 1.25 && menuZoom == 1.25, err ?? $"{tipZoom} {menuZoom}");
    }

    // o mapa de cliques: as linhas de 40 px, a barra de 104 e o scroll são do layout; o clique e a largura dividem-se pelo zoom
    static void Mapa(Action<string, bool, string> check)
    {
        string? at1 = null, at125 = null, edge1 = null, edge125 = null, err = null;
        double z1 = 0, z125 = 0;
        var th = new Thread(() =>
        {
            try
            {
                string? Click(double z, Point p)
                {
                    var target = new Border { Height = 40 };
                    var rows = new StackPanel();
                    rows.Children.Add(new Border { Height = 900 }); rows.Children.Add(target); rows.Children.Add(new Border { Height = 1500 });
                    var sv = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    var grid = new Grid { LayoutTransform = MainWindow.ZoomTransform(z) };
                    grid.Children.Add(sv);
                    var root = new Border { Child = grid };
                    var w = new Window { Content = root };
                    var size = new Size(1240 * z, 800 * z);
                    root.Measure(size); root.Arrange(new Rect(size));
                    sv.ScrollToVerticalOffset(700); root.UpdateLayout();
                    if (z == 1) z1 = Telemetry.ZoomOf(root); else z125 = Telemetry.ZoomOf(root);
                    Telemetry.HeatFrom(w, () => false);
                    Telemetry.Activated();
                    var cell = Telemetry.HeatClick(w, target, new Point(p.X * z, p.Y * z), true, DateTime.UtcNow.AddSeconds(2));
                    Telemetry.HeatFrom(null, null);
                    return cell;
                }
                at1 = Click(1, new Point(400, 230));
                at125 = Click(1.25, new Point(400, 230));
                edge1 = Click(1, new Point(1230, 230));
                edge125 = Click(1.25, new Point(1230, 230));
            }
            catch (Exception e) { err = e.Message; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start(); th.Join();
        check("Janela grande: o mesmo clique com o zoom a 1,25 cai na mesma célula do mapa que a 1 (scroll somado, barra de 104 px)",
            err == null && at1 == "s6,23" && at125 == at1 && edge1 == "s23,23" && edge125 == edge1 && z1 == 1 && z125 == 1.25,
            err ?? $"{at1} {at125} {edge1} {edge125} {z1} {z125}");
    }

    static void Regioes(Action<string, bool, string> check)
    {
        check("Janela grande: a lista da Regions fica em 420 até uma página de 1100 px (a 1240x800 tem ~1086), cresce 0,3 por pixel, 600 no máximo",
            MainWindow.RegionListWidth(1086) == 420 && MainWindow.RegionListWidth(1100) == 420 && MainWindow.RegionListWidth(1500) == 540
            && MainWindow.RegionListWidth(1700) == 600 && MainWindow.RegionListWidth(1900) == 600 && MainWindow.RegionListWidth(0) == 420, "");
        var reg = Src("Views", "MainWindow.Regions.cs");
        var body = reg[reg.IndexOf("void RegionDialRoom_SizeChanged(", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("\n    }", StringComparison.Ordinal)];
        check("Janela grande: a coluna da lista segue a página e a roda conta com o que sobra (página - lista - 28), não com a coluna por medir",
            body.Contains("var list = RegionListWidth(page);") && body.Contains("col.Width = new GridLength(list);")
            && body.Contains("DialLeft(Math.Max(0, page - list - 28),") && !body.Contains("ColumnDefinitions[2].ActualWidth"), "");
        // a 1240x800 a roda fica onde estava: com a lista a 420, página - 448 é a coluna 2 de antes
        check("Janela grande: a 1240x800 a roda tem o mesmo espaço de antes (1086 - 420 - 28 = 638)",
            1086 - MainWindow.RegionListWidth(1086) - 28 == 638 && MainWindow.DialLeft(638, 576) == 0, "");
    }

    // os tetos: com espaço a mais as colunas ficam ao lado do nome, não a 1400 px dele; na janela normal têm menos do que o teto
    static void Tetos(Action<string, bool, string> check, string xaml)
    {
        static Grid Cols(string block) => (Grid)XamlReader.Parse($"<Grid {Ns}><Grid.ColumnDefinitions>{block}</Grid.ColumnDefinitions></Grid>");
        static double[] Lay(Grid g, double width)
        {
            g.Measure(new Size(width, 30)); g.Arrange(new Rect(0, 0, width, 30)); g.UpdateLayout();
            return g.ColumnDefinitions.Select(c => c.ActualWidth).ToArray();
        }
        static string Block(string src, string has)
        {
            var at = src.IndexOf(has, StringComparison.Ordinal);
            var from = src.LastIndexOf("<Grid.ColumnDefinitions>", at, StringComparison.Ordinal) + "<Grid.ColumnDefinitions>".Length;
            return src[from..src.IndexOf("</Grid.ColumnDefinitions>", at, StringComparison.Ordinal)];
        }

        var acc = "<ColumnDefinition Width=\"326*\" MinWidth=\"110\" MaxWidth=\"600\"/>";
        var cfg = Cols(Block(xaml, acc));
        var cfgNoCap = Cols(Block(xaml, acc).Replace(" MaxWidth=\"600\"", ""));
        var cfgWide = Lay(cfg, 2000);
        check("Janela grande: Configs, a coluna Account tem teto de 600 nas 3 grelhas; larga, Last change e Sync status ficam ao lado do nome",
            Regex.Matches(xaml, Regex.Escape(acc)).Count == 3 && !xaml.Contains("<ColumnDefinition Width=\"326*\" MinWidth=\"110\"/>")
            && Math.Abs(cfgWide[4] - 600) < 0.5 && cfgWide[6] == 180 && cfgWide[8] == 200,
            string.Join(",", cfgWide.Select(v => v.ToString("0"))));
        check("Janela grande: Configs na janela normal (até 1000 px) fica igual, a Account abaixo do teto",
            Lay(cfg, 1000).SequenceEqual(Lay(cfgNoCap, 1000)) && Lay(cfg, 1000)[4] < 600, Lay(cfg, 1000)[4].ToString("0"));

        var look = "<ColumnDefinition Width=\"*\" MinWidth=\"260\" MaxWidth=\"640\"/>";
        var lk = Cols(Block(xaml, look));
        var lkNoCap = Cols(Block(xaml, look).Replace(" MaxWidth=\"640\"", ""));
        var lkWide = Lay(lk, 1900);
        check("Janela grande: Profiles, os campos do The look têm teto de 640 e a Picture e a Privacy encostam-se a eles",
            xaml.Contains(look) && Math.Abs(lkWide[0] - 640) < 0.5 && lkWide[2] == 150 && lkWide[4] == 270, string.Join(",", lkWide.Select(v => v.ToString("0"))));
        check("Janela grande: o The look na janela normal (até 1000 px) fica igual",
            Lay(lk, 1000).SequenceEqual(Lay(lkNoCap, 1000)) && Lay(lk, 1000)[0] < 640, Lay(lk, 1000)[0].ToString("0"));

        var after = "<ColumnDefinition Width=\"400*\" MaxWidth=\"640\"/>";
        var rv = Cols(Block(xaml, after));
        var rvNoCap = Cols(Block(xaml, after).Replace(" MaxWidth=\"640\"", ""));
        var rvWide = Lay(rv, 1900);
        check("Janela grande: Profiles, em Review o After tem teto de 640 no cabeçalho e nas linhas, e o Status fica ao lado",
            Regex.Matches(xaml, Regex.Escape(after)).Count == 2 && !xaml.Contains("<ColumnDefinition Width=\"400*\"/>")
            && Math.Abs(rvWide[4] - 640) < 0.5 && rvWide[6] == 200, string.Join(",", rvWide.Select(v => v.ToString("0"))));
        check("Janela grande: o Review na janela normal (até 1000 px) fica igual",
            Lay(rv, 1000).SequenceEqual(Lay(rvNoCap, 1000)) && Lay(rv, 1000)[4] < 640, Lay(rv, 1000)[4].ToString("0"));
    }
}
