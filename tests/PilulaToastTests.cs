using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT;
using SRT.Core;

// A pílula do comando na barra de cima e a pilha de toasts.
// 1. Na janela de 1240 px a pílula ficava com 74 px durante o Change IP e lia "Cha… Cancel" (só "Cancel" na fase do telemóvel);
//    a 1366x768 a 125 % (1093 px) não se via de todo: a pesquisa levava sempre os seus 250 px. Agora, durante a troca, a pílula diz
//    só o nome do comando (o chip ao lado diz a fase) e a pesquisa encolhe para a pílula caber inteira. Medido na barra de cima a
//    sério (o XAML da app), nas duas larguras, com os ícones e com a lista na barra lateral.
// 2. Ao fechar o toast de baixo com dois à vista, o de cima descia e ficava também uma cópia dele a desvanecer no sítio antigo:
//    o mesmo aviso duas vezes durante 130 ms. Agora a cópia de cima sai logo.
static class PilulaToastTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Texto(check);
        Codigo(check);
        Medida(check);
    }

    static void Texto(Action<string, bool, string> check)
    {
        check("Pílula: durante a troca de IP diz só o nome do comando",
            MainWindow.PillText("Change IP", "attempt 1/3: waiting for the mobile network…", true) == "Change IP"
            && MainWindow.PillText("Join", "joining EU 1v1 Arenas…", false) == "Join · joining EU 1v1 Arenas…"
            && MainWindow.PillText("Join", "", false) == "Join", "");
        check("Barras: a linha da barra de cima só corre quando a página não mostra a sua (nunca duas ao mesmo tempo)",
            MainWindow.TopLineShown(true, false) && !MainWindow.TopLineShown(true, true) && !MainWindow.TopLineShown(false, false), "");
        check("Pílula: a pesquisa cede a largura que a pílula pede, nunca abaixo da lupa",
            MainWindow.SearchWidth(588, 142, 40, 158) == MainWindow.SearchMin && MainWindow.SearchWidth(588, 142, 40) == 250
            && MainWindow.SearchWidth(300, 142, 40, 158) == MainWindow.SearchMin, "");
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var act = Src("Views", "MainWindow.Activity.cs");
        var phone = Src("Views", "MainWindow.Phone.cs");
        var top = Src("Views", "MainWindow.TopBar.cs");
        var fb = Src("Views", "MainWindow.Feedback.cs");
        check("Pílula: o passo e o fim passam pela regra e voltam a medir a pesquisa",
            act.Contains("ActivityText.Text = PillText(_command, text, _changingIp || _changingTitle != null || pageShows);")
            && act.Contains("var pageShows = ProgressPanel.IsVisible;")
            && act.Contains("ActivityLine.Visibility = TopLineShown(true, pageShows) ? Visibility.Visible : Visibility.Collapsed;")
            && act.Contains("ProgressPanel.IsVisibleChanged += (_, _) => { if (_command != null) Step(_commandStep ?? \"\"); };")
            && !act.Contains("ActivityPill.Visibility = ActivityLine.Visibility = Visibility.Visible;")
            && Regex.Matches(act, @"FitSearch\(\);").Count >= 5 && !act.Contains("ActivityText.Text = $\"{_command} · {text}\";"), "");
        check("Pílula: a troca a sério passa a dizer só o nome logo que começa",
            phone.Contains("            _ipChangeQuiet = true;   // until the new IP is checked and synced (finally): the drop is on purpose\n            if (_command != null) Step(_commandStep ?? \"\");")
            && phone.IndexOf("_changingIp = true;\n        ShowCancel();", StringComparison.Ordinal) < phone.IndexOf("if (_command != null) Step(_commandStep ?? \"\");", StringComparison.Ordinal), "");
        check("Pílula: a barra de cima reserva a pílula e dá-lhe essa largura mínima",
            top.Contains("var need = pill.Visibility == Visibility.Visible ? PillNeed(pill) : 0;") && top.Contains("pill.MinWidth = Math.Max(0, Math.Max(PillFloor(pill, command, need), Math.Min(need,")
            && top.Contains("FitTopBar(TopBarLeft, CrumbApp, CrumbSep, PageTitle, NoticeBell, SearchOpen, SearchKey, ActivityPill, _command != null, !_listNow, _command,"), "");
        check("Toasts: o de cima que desce não deixa uma cópia a desvanecer no sítio antigo",
            fb.Contains("if (TakesOver(cameDown, showing, prevSeen))") && fb.Contains("                Motion.Slide(ToastBox, -_prevLift);\n                slidDown = true;")
            && MainWindow.TakesOver(true, true, 0)
            && fb.Contains("if (ToastPrev.Visibility == Visibility.Visible && _toastPrevShown != null && slidDown)")
            && fb.IndexOf("ToastPrev.Visibility = Visibility.Collapsed;\n            }", StringComparison.Ordinal) > 0, "");
    }

    /// <summary>
    /// A barra de cima da app (o XAML a sério, sem os popups nem os eventos) a 1240 e a 1093 px (1366x768 a 125 %), com os ícones
    /// na barra lateral (104 px, com "Pickroute /") e com a lista (200 px, sem ele), em cada fase de um Change IP e no fim:
    /// a pílula lê-se inteira e não passa para baixo do chip de estado.
    /// </summary>
    static void Medida(Action<string, bool, string> check)
    {
        var problems = new List<string>();
        var cases = 0;
        Exception err = null;
        var before = Loc.Lang;
        var t = new Thread(() =>
        {
            try
            {
                Loc.Init("en");
                var bar = TopBarXaml();
                foreach (var w in new[] { 1020.0, 1093.0, 1240.0, 1440.0 })
                    // the list comes by itself from 1336 px; under that only when Settings > Appearance > Sidebar asks for it (1020 px
                    // with the list asked for is left out: the row is 96 px shorter and the pill still trims there)
                    foreach (var list in w < 1093 ? new[] { false } : new[] { false, true })
                        foreach (var page in new[] { "Connection", "Achievements", "Steam cleanup" })
                        {
                            var root = Parse(bar);
                            T(root, "PageTitle").Text = page;
                            El(root, "CrumbApp").Visibility = El(root, "CrumbSep").Visibility = list ? Visibility.Collapsed : Visibility.Visible;
                            var dot = (FrameworkElement)root.FindName("SideDot");
                            dot.Width = dot.Height = 8;
                            T(root, "SideQuickLabel").Text = "Next account";
                            T(root, "SideQuickNext").Text = "atlas";
                            El(root, "NoticeBadge").Visibility = Visibility.Visible;
                            T(root, "NoticeBadgeText").Text = "3";
                            El(root, "ActivityPill").Visibility = Visibility.Visible;
                            var phases = new (string Chip, string Ip, string Pill, bool Running)[]
                            {
                                ("Protected", "198.51.100.23", MainWindow.PillText("Change IP", "", true), true),
                                ("Changing IP… attempt 1/3", "", MainWindow.PillText("Change IP", "attempt 1/3: phone data off for 4 s…", true), true),
                                ("Reconnecting phone… attempt 1/3", "", MainWindow.PillText("Change IP", "attempt 1/3: waiting for the mobile network…", true), true),
                                ("Checking new IP… attempt 1/3", "", MainWindow.PillText("Change IP", "attempt 1/3: checking the connection on 198.51.100.91…", true), true),
                                ("Checking new IP…", "", MainWindow.PillText("Change IP", "checking the new IP through the phone…", true), true),
                                ("Protected", "198.51.100.91", "Change IP · done", false),
                                // Connection shows the step in its own progress line: Leak test and Turn on protection say only their name
                                ("Protected", "198.51.100.91", MainWindow.PillText("Leak test", "testing: firewall, protection, routes and public IP…", true), true),
                                ("Protection off", "", MainWindow.PillText("Turn on protection", "connecting the phone: turning on USB tethering…", true), true),
                                // noutra página a pílula leva o passo: o nome fica sempre inteiro, só o passo encurta
                                ("Waiting for the phone", "", MainWindow.PillText("Turn on protection", "turning on USB tethering on the phone…", false), true),
                                ("Protected", "198.51.100.91", MainWindow.PillText("Leak test", "testing: firewall, protection, routes and public IP…", false), true),
                                ("Protected", "198.51.100.91", MainWindow.PillText("Join", "opening CS2. It joins EU 1v1 Arenas when the main menu is ready…", false), true),
                            };
                            var width = w - 2 - (list ? 200 : 104);
                            foreach (var (chip, ip, pill, running) in phases)
                            {
                                T(root, "SideState").Text = chip;
                                T(root, "SideIp").Text = ip;
                                T(root, "ActivityText").Text = pill;
                                El(root, "ActivityCancel").Visibility = running ? Visibility.Visible : Visibility.Collapsed;
                                for (var i = 0; i < 3; i++)   // the app fits again on each SizeChanged of the row
                                {
                                    Layout(root, width);
                                    MainWindow.FitTopBar(El(root, "TopBarLeft"), El(root, "CrumbApp"), El(root, "CrumbSep"), El(root, "PageTitle"), El(root, "NoticeBell"),
                                        El(root, "SearchOpen"), El(root, "SearchKey"), El(root, "ActivityPill"), running, crumbsWanted: !list, command: Cmd(pill));
                                }
                                Layout(root, width);
                                cases++;
                                var text = T(root, "ActivityText");
                                var withStep = pill.Contains(" · ");
                                // com o passo, basta o nome inteiro e " · …" (o passo encurta); sem ele, as palavras todas
                                var need = withStep ? Natural(text, Cmd(pill) + " · …") : Natural(text);
                                var row = El(root, "TopBarLeft");
                                var pillEl = El(root, "ActivityPill");
                                var right = pillEl.TranslatePoint(new Point(pillEl.ActualWidth, 0), row).X;
                                var what = $"{w:0} px, {(list ? "lista" : "ícones")}, {page}, \"{chip}\"";
                                // a TextBlock trims as soon as it has less than its words: 58 px for 58.13 is already "Change…"
                                if (text.ActualWidth < need - 0.01) problems.Add($"{what}: \"{pill}\" cortada ({text.ActualWidth:0.##} de {need:0.##} px)");
                                if (right > row.ActualWidth + 0.5) problems.Add($"{what}: a pílula passa {right - row.ActualWidth:0.#} px para baixo do chip");
                                // a pesquisa só em três estados: inteira (250), só a lupa (28) ou escondida; nunca "Sea…"
                                var search = El(root, "SearchOpen");
                                if (search.Visibility == Visibility.Visible && search.Width != MainWindow.SearchMax && search.Width != MainWindow.SearchMin)
                                    problems.Add($"{what}: a pesquisa com {search.Width:0.#} px (nem inteira nem só a lupa)");
                            }
                        }
            }
            catch (Exception e) { err = e; }
            finally { Loc.Init(before); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        check("Pílula: inteira na barra de cima da janela mínima a 1440 px (e a 1366x768 a 125 %), em cada fase do Change IP, no Leak test e no Turn on protection; noutra página o nome inteiro e só o passo encurta; a pesquisa inteira, só a lupa ou escondida (medida)",
            err == null && cases == 231 && problems.Count == 0, err?.Message ?? $"{cases} medidas; " + string.Join("; ", problems));
    }

    static string Cmd(string pill) => pill.Split(" · ")[0];

    internal static FrameworkElement El(FrameworkElement root, string name) => (FrameworkElement)root.FindName(name);
    internal static TextBlock T(FrameworkElement root, string name) => (TextBlock)root.FindName(name);

    internal static double Natural(TextBlock t, string words = null) => new FormattedText(words ?? t.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.White, 1.0).WidthIncludingTrailingWhitespace;

    internal static void Layout(FrameworkElement root, double w)
    {
        root.Measure(new Size(w, 40));
        root.Arrange(new Rect(0, 0, w, 40));
        root.UpdateLayout();
    }

    /// <summary>The top bar's Grid from MainWindow.xaml, without its popups and event handlers.</summary>
    internal static string TopBarXaml()
    {
        var xaml = Src("MainWindow.xaml");
        var at = xaml.IndexOf("<Grid>", xaml.IndexOf("<!-- top bar:", StringComparison.Ordinal), StringComparison.Ordinal);
        var depth = 0;
        var end = -1;
        foreach (Match m in Regex.Matches(xaml[at..], @"<Grid(?=[\s>])[^>]*?(/?)>|</Grid>"))
        {
            if (m.Value == "</Grid>") depth--;
            else if (m.Groups[1].Value != "/") depth++;
            if (depth == 0) { end = at + m.Index + m.Length; break; }
        }
        var bar = xaml[at..end];
        bar = Regex.Replace(bar, @"<Popup\b[\s\S]*?</Popup>", "");
        bar = Regex.Replace(bar, @"<!--[\s\S]*?-->", "");
        return Regex.Replace(bar, @"\s[A-Za-z.]+=""[A-Za-z0-9]+_[A-Za-z0-9]+""", "");
    }

    internal static FrameworkElement Parse(string bar)
    {
        var asm = typeof(MainWindow).Assembly.GetName().Name;
        _ = Application.Current;   // registers pack:// (the theme is read from the app's resources)
        return (FrameworkElement)System.Windows.Markup.XamlReader.Parse(
            "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:local=\"clr-namespace:SRT;assembly=" + asm + "\""
            + " TextElement.FontFamily=\"{DynamicResource UiFont}\" TextElement.FontSize=\"12\" TextOptions.TextFormattingMode=\"Ideal\" UseLayoutRounding=\"True\" SnapsToDevicePixels=\"True\">"
            + "<Grid.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"pack://application:,,,/" + asm + ";component/Theme.xaml\"/>"
            + "</ResourceDictionary.MergedDictionaries><BooleanToVisibilityConverter x:Key=\"Vis\"/></ResourceDictionary></Grid.Resources>"
            + bar + "</Grid>");
    }
}
