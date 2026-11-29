using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SRT.Core;

// 29 nov. (o dono, depois da 1.1.0): "na dashboard a zona de calor marca no sítio errado porque a app cresce, tipo com contas e isso
// nas settings". A célula da página é a altura no conteúdo, e a captura da dashboard é a página do demo: com mais contas, uma lista
// maior nas Settings ou uma janela mais estreita, o ponto descia para outra coisa. Da 1.1.1 em diante um clique num botão conta
// pelo botão (o nome do Click e qual deles), e ao lado dos botões de uma linha de lista conta pelo primeiro botão dessa linha.
// Tudo pelo HeatClick e por reflexão, para este ficheiro compilar em f9fbcda e cada verificação falhar lá.
static class MapaCalorTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Janela(check);
        Celula(check);
        Contrato(check);
    }

    // Os nomes dos métodos são o que a app manda (como na lista dos botões): nomes a sério, não lambdas
    static void AccFav_Click(object s, RoutedEventArgs e) { }
    static void AccSwitch_Click(object s, RoutedEventArgs e) { }
    static void SrvConnect_Click(object s, RoutedEventArgs e) { }
    static void SettingChanged_Click(object s, RoutedEventArgs e) { }

    static string Call(string name, params object[] args) =>
        typeof(Telemetry).GetMethod(name, BindingFlags.Public | BindingFlags.Static)?.Invoke(null, args) as string;

    sealed class Page
    {
        public Window W; public Border Root; public ScrollViewer Sv; public List<(Border Card, Button Fav, Button Switch, Border Body)> Cards = new();
        public Border Text; public Button Side;
    }

    /// <summary>
    /// Uma página como a de Accounts com <paramref name="cards"/> cartões (Fav e Log in em cada um) e, por cima, <paramref name="above"/>
    /// px de outras coisas (uma lista maior, texto que quebra). Por baixo, interruptores como os das Settings. A barra lateral de 104.
    /// </summary>
    static Page Make(int cards, double above, double zoom = 1)
    {
        var p = new Page();
        var list = new StackPanel();
        list.Children.Add(new Border { Height = 140 + above });
        p.Text = new Border { Height = 30, Background = System.Windows.Media.Brushes.Transparent };
        list.Children.Add(p.Text);
        var ic = new ItemsControl();
        for (var i = 0; i < cards; i++) ic.Items.Add(i);
        list.Children.Add(ic);
        for (var i = 0; i < 6; i++)
        {
            var t = new System.Windows.Controls.Primitives.ToggleButton { Height = 58 };
            t.Click += SettingChanged_Click;
            list.Children.Add(t);
        }
        p.Sv = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var side = new Button { Width = 104, HorizontalAlignment = HorizontalAlignment.Left };
        side.Click += AccFav_Click;
        p.Side = side;
        var content = new Grid { Margin = new Thickness(104, 0, 0, 0) };
        content.Children.Add(p.Sv);
        var inner = new Grid();
        inner.Children.Add(content); inner.Children.Add(side);
        if (zoom != 1) inner.LayoutTransform = new System.Windows.Media.ScaleTransform(zoom, zoom);
        // the window's content is a Border with the zoomed grid inside, as MainWindow (Telemetry.ZoomOf)
        p.Root = new Border { Child = inner };
        p.W = new Window { Content = p.Root, Width = 1240 * zoom, Height = 800 * zoom };
        p.Root.Measure(new Size(1240 * zoom, 800 * zoom)); p.Root.Arrange(new Rect(0, 0, 1240 * zoom, 800 * zoom));
        p.Root.UpdateLayout();
        // the cards as the ItemsControl makes them: a ContentPresenter each, with the card inside
        for (var i = 0; i < cards; i++)
        {
            var cp = (ContentPresenter)ic.ItemContainerGenerator.ContainerFromIndex(i);
            var fav = new Button { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            fav.Click += AccFav_Click;
            var sw = new Button { Width = 60, Height = 28, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            sw.Click += AccSwitch_Click;
            var body = new Border { Height = 80, Background = System.Windows.Media.Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            var g = new Grid { Height = 236 };
            g.Children.Add(body); g.Children.Add(fav); g.Children.Add(sw);
            var card = new Border { Child = g, Width = 250, HorizontalAlignment = HorizontalAlignment.Left };
            cp.Content = card;
            p.Cards.Add((card, fav, sw, body));
        }
        p.Root.UpdateLayout();
        return p;
    }

    static Point At(Page p, FrameworkElement e, double dx, double dy) => e.TransformToAncestor(p.Root).Transform(new Point(dx, dy));

    static void Janela(Action<string, bool, string> check)
    {
        string onBtn = null, onBtnTall = null, onBtnNarrow = null, body = null, bodyTall = null, toggle = null, toggleTall = null,
            text = null, side = null, zoomed = null, zoomBody = null, virt = null;
        Exception err = null;
        var t = new Thread(() =>
        {
            try
            {
                var later = DateTime.UtcNow.AddSeconds(2);
                string Click(Page p, FrameworkElement e, double dx, double dy)
                {
                    Telemetry.HeatFrom(p.W, () => false);
                    Telemetry.Activated();
                    return Telemetry.HeatClick(p.W, e, At(p, e, dx, dy), true, later);
                }
                // 12 cartões como o demo, e 30 com 900 px a mais por cima (a página do dono): o Log in do cartão 11 é o mesmo botão
                var demo = Make(12, 0);
                var big = Make(30, 900);
                onBtn = Click(demo, demo.Cards[11].Switch, 20, 10);
                onBtnTall = Click(big, big.Cards[11].Switch, 20, 10);
                // o cartão 25 não existe na captura: vai como o 25.º, a dashboard põe-no no primeiro
                onBtnNarrow = Click(big, big.Cards[25].Switch, 5, 5);
                // ao lado dos botões, no corpo do cartão: pelo primeiro botão da linha (o Fav) e a distância a ele
                body = Click(demo, demo.Cards[3].Body, 100, 40);
                bodyTall = Click(big, big.Cards[3].Body, 100, 40);
                // os interruptores por baixo da lista (Settings): o mesmo, com 18 cartões a mais por cima
                toggle = Click(demo, (FrameworkElement)((StackPanel)demo.Sv.Content).Children[^2], 300, 20);
                toggleTall = Click(big, (FrameworkElement)((StackPanel)big.Sv.Content).Children[^2], 300, 20);
                // fora dos botões e de uma lista: a célula da página, como antes
                text = Click(demo, demo.Text, 400, 10);
                // um botão na barra lateral não conta, como antes
                side = Click(demo, demo.Side, 50, 300);
                // com a janela grande (zoom 1,5) o mesmo botão e a mesma distância, nas unidades do layout
                var z = Make(12, 0, 1.5);
                zoomed = Click(z, z.Cards[11].Switch, 20, 10);
                zoomBody = Click(z, z.Cards[3].Body, 100, 40);
                // uma lista que faz as linhas ao rolar (Servers): o lugar da linha na lista, não entre as linhas feitas
                var lb = new ListBox { Height = 300 };
                VirtualizingPanel.SetIsVirtualizing(lb, true);
                var lbFactory = new FrameworkElementFactory(typeof(Button));
                lbFactory.SetValue(FrameworkElement.HeightProperty, 30.0);
                lb.ItemTemplate = new DataTemplate { VisualTree = lbFactory };
                for (var i = 0; i < 200; i++) lb.Items.Add(i);
                var vg = new Grid { Margin = new Thickness(104, 0, 0, 0) }; vg.Children.Add(lb);
                var vroot = new Grid(); vroot.Children.Add(vg);
                var vw = new Window { Content = vroot, Width = 1240, Height = 800 };
                vroot.Measure(new Size(1240, 800)); vroot.Arrange(new Rect(0, 0, 1240, 800)); vroot.UpdateLayout();
                lb.ScrollIntoView(lb.Items[30]); vroot.UpdateLayout();
                var row = (ListBoxItem)lb.ItemContainerGenerator.ContainerFromIndex(30);
                var bRow = row == null ? null : FindButton(row);
                if (bRow != null)
                {
                    bRow.Click += SrvConnect_Click;   // in the app the XAML template puts the handler on the button itself (--mapa finds it there)
                    Telemetry.HeatFrom(vw, () => false); Telemetry.Activated();
                    virt = Telemetry.HeatClick(vw, bRow, bRow.TransformToAncestor(vroot).Transform(new Point(5, 5)), true, later);
                }
                Telemetry.HeatFrom(null, null);
            }
            catch (Exception e) { err = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        check("Mapa 1.1.1: um clique no Log in conta pelo botão (o nome do Click e qual deles)", err == null && onBtn == "bAccSwitch.11", $"{onBtn} {err?.Message}");
        check("Mapa 1.1.1: com mais contas e mais coisas por cima o mesmo botão dá a mesma célula", err == null && onBtnTall == onBtn, $"{onBtnTall} {onBtn}");
        check("Mapa 1.1.1: um cartão que a captura não tem vai com o seu número (a dashboard põe-no no primeiro)", err == null && onBtnNarrow == "bAccSwitch.25", onBtnNarrow ?? "");
        check("Mapa 1.1.1: no corpo do cartão conta pelo primeiro botão da linha e a distância a ele, em passos de 8 px",
            err == null && body != null && body.StartsWith("bAccFav.3@", StringComparison.Ordinal) && bodyTall == body, $"{body} {bodyTall}");
        check("Mapa 1.1.1: um interruptor por baixo de uma lista maior (Settings) dá a mesma célula", err == null && toggle == "bSettingChanged.4" && toggleTall == toggle, $"{toggle} {toggleTall}");
        check("Mapa 1.1.1: fora dos botões e das listas fica a célula da página, num botão não",
            err == null && text != null && text.StartsWith("s", StringComparison.Ordinal) && onBtn == "bAccSwitch.11", $"{text} {onBtn}");
        check("Mapa 1.1.1: um botão na barra lateral continua a não contar, um na página conta pelo botão", err == null && side == null && onBtn == "bAccSwitch.11", side ?? "");
        check("Mapa 1.1.1: com zoom o mesmo botão e a mesma distância", err == null && zoomed == "bAccSwitch.11" && zoomBody == body && body != null && body.StartsWith("b", StringComparison.Ordinal), $"{zoomed} {zoomBody}");
        check("Mapa 1.1.1: numa lista que faz as linhas ao rolar (Servers) conta o lugar da linha na lista", err == null && virt == "bSrvConnect.30", virt ?? "sem linha");
    }

    static Button FindButton(DependencyObject d)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is Button b) return b;
            if (FindButton(c) is Button f) return f;
        }
        return null;
    }

    static void Celula(Action<string, bool, string> check)
    {
        string Cell(string h, int k, (int, int)? s = null) => Call("ButtonCell", h, k, s);
        check("Mapa 1.1.1: a célula do botão tira o _Click e nada mais", Cell("ChangeIp_Click", 0) == "bChangeIp.0" && Cell("StartWithWindows", 2) == "bStartWithWindows.2", Cell("ChangeIp_Click", 0) ?? "");
        check("Mapa 1.1.1: o número nunca passa de 47", Cell("AccSwitch_Click", 400) == "bAccSwitch.47", Cell("AccSwitch_Click", 400) ?? "");
        check("Mapa 1.1.1: a distância vai com sinal e longe demais não vai", Cell("AccFav_Click", 3, (-20, 9)) == "bAccFav.3@-20,9" && Cell("AccFav_Click", 3, (64, 0)) == null, Cell("AccFav_Click", 3, (-20, 9)) ?? "");
        check("Mapa 1.1.1: um nome que não é do código não vai", typeof(Telemetry).GetMethod("ButtonCell") != null && Cell("<Run>b__0_1", 0) == null && Cell(null, 0) == null, "");
    }

    static void Contrato(Action<string, bool, string> check)
    {
        var a = TelemetryTests.Contract().TryGetProperty("anchor", out var x) ? x : default;
        int F(string n) => typeof(Telemetry).GetField(n, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is int v ? v : -1;
        check("Mapa 1.1.1: o contrato tem o máximo, o passo e a distância da app",
            a.ValueKind == System.Text.Json.JsonValueKind.Object && a.GetProperty("maxIndex").GetInt32() == F("AnchorMaxIndex")
            && a.GetProperty("stepPx").GetInt32() == F("AnchorStepPx") && a.GetProperty("maxStep").GetInt32() == F("AnchorMaxStep"), "");
        var doc = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "TELEMETRY.md"));
        var row = doc.Split('\n').FirstOrDefault(l => l.StartsWith("| `heat` |", StringComparison.Ordinal)) ?? "";
        check("Mapa 1.1.1: docs/TELEMETRY.md diz a célula do botão, com exemplo", row.Contains("\"bAccSwitch.3\"") && row.Contains("47") && row.Contains("8 pixels"), "");
        var map = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "worker", "stats", "dashboard", "ui-map.js"));
        check("Mapa 1.1.1: o ui-map.js tem o passo do contrato", a.ValueKind == System.Text.Json.JsonValueKind.Object && map.Contains($"STEPPX: {a.GetProperty("stepPx").GetInt32()}"), "");
    }
}
