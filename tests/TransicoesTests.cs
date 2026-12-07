using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using SRT;
using SRT.Core;

// Transições sem estados falsos nem cortes secos.
// 1. Durante uma troca de IP o resumo dos Checks dizia "All good: nothing needs you." (a linha Mobile data fica neutra) e, com o
//    telemóvel a voltar, "2 checks need you." em âmbar: a queda é de propósito. Agora diz que a troca está a correr; um vermelho conta.
// 4. Configs: na primeira vez a página mostrava a tabela vazia 2 frames antes das contas (a leitura é em fundo). Agora o que está
//    debaixo do título espera pela leitura e entra em 100 ms.
// 5. O diálogo e a lista do sino saíam num frame. Agora fecham logo (nada espera) e uma imagem deles sai em 120 e 100 ms, sem cliques.
// 6. Noutra página a pílula leva "Comando · passo": o nome do comando fica sempre inteiro, só o passo encurta.
// 7. O chip de estado muda de largura a cada fase do Change IP: o sino e a pílula já não andam de lado a meio.
// 3. e 8. O ×2 de um toast abre o seu lugar num deslize de 120 ms; um 3.º toast tira o mais antigo com uma saída de 120 ms.
static class TransicoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Checks(check);
        Configs(check);
        Saidas(check);
        Pilula(check);
        Toasts(check);
    }

    static void Checks(Action<string, bool, string> check)
    {
        check("Transições: durante a troca de IP o resumo dos Checks diz que ela corre (nem \"All good\" nem âmbar)",
            ChecksView.Summary(11, 9, 0, changing: true) == "IP change in progress: the checks update when it's done."
            && ChecksView.Summary(11, 8, 2, changing: true) == "IP change in progress: the checks update when it's done.", "");
        check("Transições: um vermelho a meio da troca continua a contar",
            ChecksView.Summary(11, 8, 1, changing: true, red: 1) == "1 check needs you.", ChecksView.Summary(11, 8, 1, changing: true, red: 1));
        check("Transições: fora da troca o resumo fica igual",
            ChecksView.Summary(11, 9, 0) == "All good: nothing needs you." && ChecksView.Summary(11, 11, 0) == "All 11 checks OK.", "");
        var checks = Src("Views", "MainWindow.Checks.cs");
        var fb = Src("Views", "MainWindow.Feedback.cs");
        check("Transições: o resumo segue o título da troca (cinzento enquanto corre) e volta a ler-se quando ele muda",
            checks.Contains("var changing = _changingTitle != null;") && checks.Contains("ChecksMark.Brush = changing && red == 0 ? Ui.Faint")
            && Regex.Matches(fb, @"RefreshChecksView\(\);").Count >= 3, "");
    }

    static void Configs(Action<string, bool, string> check)
    {
        var cfg = Src("Views", "MainWindow.Configs.cs");
        var waits = cfg.IndexOf("CfgBodyWaits();\n        var ask = ++_cfgAsk;", StringComparison.Ordinal);
        check("Configs: na primeira vez o que está debaixo do título espera pela leitura e entra em 100 ms (sem a tabela vazia)",
            waits > 0 && cfg.Contains("finally { _cfgLoading = false; CfgBodyShown(); UpdateCompare(); }")
            && cfg.Contains("Motion.FadeIn(el, Motion.Page, el.Opacity)") && cfg.Contains("if (_cfgFilled || CfgScroll.Content is not Panel body) return;"), "");
        var mostrada = cfg.IndexOf("void CfgBodyShown()", StringComparison.Ordinal);
        var fimMostrada = mostrada < 0 ? -1 : cfg.IndexOf("\n    }\n", mostrada, StringComparison.Ordinal);
        check("Configs: a comparação lê-se de novo em cada leitura (depois de copiar também), não só na primeira",
            cfg.Contains("finally { _cfgLoading = false; CfgBodyShown(); UpdateCompare(); }")
            && fimMostrada > mostrada && !cfg[mostrada..fimMostrada].Contains("UpdateCompare();"), "");
        check("Configs: uma leitura que falha mostra a página na mesma",
            Regex.Matches(cfg, @"CfgBodyShown\(\); return; \}").Count == 2, "");
    }

    static void Saidas(Action<string, bool, string> check)
    {
        check("Saídas: o diálogo em 120 ms e o sino em 100, mais curtas do que a de um toast", Motion.DialogOut == 120 && Motion.BellOut == 100 && Motion.Exit == 140, "");
        var fb = Src("Views", "MainWindow.Feedback.cs");
        var act = Src("Views", "MainWindow.Activity.cs");
        var mo = Src("Views", "Motion.cs");
        var no = Src("Views", "MainWindow.Notices.cs");
        check("Saídas: o diálogo fecha logo (o OK, o Cancel, o Esc e o Cancel de cima) e só uma imagem dele sai",
            fb.Contains("void DialogOk_Click(object sender, RoutedEventArgs e) { CloseDialog();") && fb.Contains("_dialogCancelClicked = sender == DialogCancel; CloseDialog();")
            && Regex.Matches(act, @"\{ CloseDialog\(\); _dialogTcs\?\.TrySetResult\(false\); \}").Count == 2
            && act.Contains("CloseDialog();\n            _dialogTcs?.TrySetResult(false);")   // BeginCommand: only a question that isn't yours
            && !Regex.IsMatch(fb + act, @"\{ Dialog\.Visibility = Visibility\.Collapsed;"), "");
        var ask = fb.IndexOf("Task<bool> Ask(", StringComparison.Ordinal);
        check("Saídas: um diálogo novo tira logo a imagem do anterior (nunca duas caixas)",
            ask > 0 && fb.IndexOf("_dialogGhost?.Invoke();\n        _dialogGhost = null;", ask, StringComparison.Ordinal) > ask, "");
        check("Saídas: a imagem não apanha cliques e não existe com as animações do Windows desligadas",
            mo.Contains("if (!On || root == null || what == null ||") && mo.Contains("if (!On || what == null ||") && mo.Contains("IsHitTestVisible = false;")
            && mo.Contains("IsHitTestVisible = false, Focusable = false,") && mo.Contains("layer.Remove(g);") && mo.Contains("FadeOut(img, () => panel.Children.Remove(img), ms);"), "");
        ImagemLargada(check);
        check("Saídas: o sino guarda onde a lista está enquanto ela muda e sai daí",
            no.Contains("NoticePop.Closed += (_, _) =>") && no.Contains("child.SizeChanged += (_, _) => NoteAt();") && no.Contains("Motion.Ghost(RootBorder, list, r, Motion.BellOut);")
            && no.Contains("HookNoticeFade();\n        NoticePop.IsOpen = true;"), "");
    }

    /// <summary>
    /// O _dialogGhost guarda a ação que tira a imagem até ao diálogo seguinte: depois de a imagem sair (o fim do fade chama essa ação),
    /// a ação já não a segura. Antes, a imagem do último diálogo (alguns MB a 200 %) ficava em memória até abrir outro.
    /// </summary>
    static void ImagemLargada(Action<string, bool, string> check)
    {
        var segura = new List<string>();
        var tinha = false;
        Action guardada = null;
        var saiu = false;
        var animacoes = true;
        Exception err = null;
        var t = new Thread(() =>
        {
            try
            {
                if (!Motion.On) { animacoes = false; return; }
                var root = new System.Windows.Controls.Grid();
                var deco = new System.Windows.Documents.AdornerDecorator { Child = root };
                var box = new System.Windows.Controls.Border { Width = 200, Height = 100, Background = System.Windows.Media.Brushes.Black };
                root.Children.Add(box);
                deco.Measure(new Size(400, 300));
                deco.Arrange(new Rect(0, 0, 400, 300));
                guardada = Motion.Ghost(root, box, new Rect(0, 0, 200, 100), Motion.DialogOut);
                deco.UpdateLayout();
                var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(root);
                // o que a ação guardada segura (os campos do que ela captura): antes de sair, a imagem; depois, nada dela
                List<string> Imagens() => guardada?.Target?.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    .Select(f => f.GetValue(guardada.Target)).Where(v => v is System.Windows.Documents.Adorner or System.Windows.Media.ImageSource)
                    .Select(v => v.GetType().Name).ToList() ?? new List<string>();
                tinha = Imagens().Count > 0;
                guardada?.Invoke();   // o que o fim do fade chama
                deco.UpdateLayout();
                saiu = layer?.GetAdorners(root) == null;
                segura = Imagens();
            }
            catch (Exception ex) { err = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (!animacoes) { Console.WriteLine("SALTO Saídas: a imagem do diálogo largada (as animações do Windows estão desligadas)"); return; }
        check("Saídas: depois de sair, a imagem do último diálogo não fica presa na ação guardada (até ao diálogo seguinte)",
            err == null && guardada != null && tinha && saiu && segura.Count == 0, err?.Message ?? $"{guardada != null} {tinha} {saiu} [{string.Join(", ", segura)}]");
    }

    static void Pilula(Action<string, bool, string> check)
    {
        check("Pílula: o passo só aparece depois do nome inteiro (as palavras começam pelo nome)",
            MainWindow.PillText("Turn on protection", "turning on USB tethering on the phone…", false).StartsWith("Turn on protection · ", StringComparison.Ordinal), "");
        var top = Src("Views", "MainWindow.TopBar.cs");
        check("Pílula: o mínimo dela é o nome inteiro e \" · …\" (só com o passo à frente)",
            top.Contains("return Math.Ceiling(need - W(text) + W(command + \" · …\")) + 1;") && top.Contains("!text.StartsWith(command + \" · \", StringComparison.Ordinal)) return 0;"), "");

        // Medida: a barra de cima a sério, de 560 a 1100 px de linha, noutra página com o passo comprido do Turn on protection.
        // Sem o mínimo o nome cortava ("Turn on pro…") em parte destas larguras; com ele, sempre que a pílula cabe, o nome está inteiro.
        int cutBefore = 0, cutNow = 0, fits = 0;
        Exception err = null;
        var before = Loc.Lang;
        var th = new Thread(() =>
        {
            try
            {
                Loc.Init("en");
                var bar = PilulaToastTests.TopBarXaml();
                const string name = "Turn on protection";
                var words = MainWindow.PillText(name, "turning on USB tethering on the phone…", false);
                foreach (var floor in new[] { false, true })
                {
                    var root = PilulaToastTests.Parse(bar);
                    PilulaToastTests.T(root, "PageTitle").Text = "Achievements";
                    PilulaToastTests.T(root, "SideState").Text = "Waiting for the phone";
                    PilulaToastTests.T(root, "SideQuickLabel").Text = "Next account";
                    PilulaToastTests.T(root, "SideQuickNext").Text = "atlas";
                    var dot = PilulaToastTests.El(root, "SideDot");
                    dot.Width = dot.Height = 8;
                    PilulaToastTests.El(root, "ActivityPill").Visibility = Visibility.Visible;
                    PilulaToastTests.El(root, "ActivityCancel").Visibility = Visibility.Visible;
                    PilulaToastTests.T(root, "ActivityText").Text = words;
                    for (var w = 560.0; w <= 1100; w += 4)
                    {
                        for (var i = 0; i < 3; i++)
                        {
                            PilulaToastTests.Layout(root, w);
                            MainWindow.FitTopBar(PilulaToastTests.El(root, "TopBarLeft"), PilulaToastTests.El(root, "CrumbApp"), PilulaToastTests.El(root, "CrumbSep"),
                                PilulaToastTests.El(root, "PageTitle"), PilulaToastTests.El(root, "NoticeBell"), PilulaToastTests.El(root, "SearchOpen"),
                                PilulaToastTests.El(root, "SearchKey"), PilulaToastTests.El(root, "ActivityPill"), false, true, floor ? name : null);
                        }
                        PilulaToastTests.Layout(root, w);
                        var text = PilulaToastTests.T(root, "ActivityText");
                        var row = PilulaToastTests.El(root, "TopBarLeft");
                        var pill = PilulaToastTests.El(root, "ActivityPill");
                        var right = pill.TranslatePoint(new Point(pill.ActualWidth, 0), row).X;
                        var cut = text.ActualWidth < PilulaToastTests.Natural(text, name + " · …") - 0.01;
                        if (!floor) { if (cut) cutBefore++; continue; }
                        if (right > row.ActualWidth + 0.5) continue;   // no room even for the name: the row is narrower than any window
                        fits++;
                        if (cut) cutNow++;
                    }
                }
            }
            catch (Exception e) { err = e; }
            finally { Loc.Init(before); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start(); th.Join();
        check("Pílula: noutra página o nome do comando nunca corta, só o passo (medida, 560 a 1100 px de linha)",
            err == null && cutBefore > 0 && fits > 0 && cutNow == 0, err?.Message ?? $"sem o mínimo cortava em {cutBefore}; com ele cabe em {fits}, corta em {cutNow}");
        ChipNaoEmpurra(check);
    }

    /// <summary>
    /// O chip de estado muda de largura a cada fase do Change IP ("Protected", "Reconnecting phone… attempt 1/3"): o sino e a pílula
    /// ficam no mesmo x do princípio ao fim (antes a pesquisa seguia a largura que sobrava e empurrava os dois 44 px de lado).
    /// </summary>
    static void ChipNaoEmpurra(Action<string, bool, string> check)
    {
        var moved = new List<string>();
        var cases = 0;
        Exception err = null;
        var before = Loc.Lang;
        var th = new Thread(() =>
        {
            try
            {
                Loc.Init("en");
                var bar = PilulaToastTests.TopBarXaml();
                var chips = new[] { "Protected", "Changing IP… attempt 1/3", "Reconnecting phone… attempt 1/3", "Checking new IP… attempt 1/3", "Checking new IP…", "Changing IP… attempt 2/3", "Protected" };
                foreach (var w in new[] { 1020.0, 1093.0, 1240.0, 1440.0 })
                    foreach (var list in w < 1093 ? new[] { false } : new[] { false, true })
                        foreach (var page in new[] { "Connection", "Achievements" })
                        {
                            var root = PilulaToastTests.Parse(bar);
                            PilulaToastTests.T(root, "PageTitle").Text = page;
                            PilulaToastTests.El(root, "CrumbApp").Visibility = PilulaToastTests.El(root, "CrumbSep").Visibility = list ? Visibility.Collapsed : Visibility.Visible;
                            var dot = PilulaToastTests.El(root, "SideDot");
                            dot.Width = dot.Height = 8;
                            PilulaToastTests.T(root, "SideQuickLabel").Text = "Next account";
                            PilulaToastTests.T(root, "SideQuickNext").Text = "atlas";
                            PilulaToastTests.El(root, "ActivityPill").Visibility = Visibility.Visible;
                            PilulaToastTests.El(root, "ActivityCancel").Visibility = Visibility.Visible;
                            PilulaToastTests.T(root, "ActivityText").Text = "Change IP";
                            var width = w - 2 - (list ? 200 : 104);
                            double? bell0 = null, pill0 = null;
                            foreach (var chip in chips)
                            {
                                PilulaToastTests.T(root, "SideState").Text = chip;
                                PilulaToastTests.T(root, "SideIp").Text = chip == "Protected" ? "198.51.100.23" : "";
                                for (var i = 0; i < 3; i++)
                                {
                                    PilulaToastTests.Layout(root, width);
                                    MainWindow.FitTopBar(PilulaToastTests.El(root, "TopBarLeft"), PilulaToastTests.El(root, "CrumbApp"), PilulaToastTests.El(root, "CrumbSep"),
                                        PilulaToastTests.El(root, "PageTitle"), PilulaToastTests.El(root, "NoticeBell"), PilulaToastTests.El(root, "SearchOpen"),
                                        PilulaToastTests.El(root, "SearchKey"), PilulaToastTests.El(root, "ActivityPill"), true, !list, "Change IP",
                                        MainWindow.ChipGrows(PilulaToastTests.T(root, "SideState"), PilulaToastTests.El(root, "SideIp")));
                                }
                                PilulaToastTests.Layout(root, width);
                                cases++;
                                var row = PilulaToastTests.El(root, "TopBarLeft");
                                var bell = PilulaToastTests.El(root, "NoticeBell").TranslatePoint(new Point(0, 0), row).X;
                                var pill = PilulaToastTests.El(root, "ActivityPill").TranslatePoint(new Point(0, 0), row).X;
                                bell0 ??= bell; pill0 ??= pill;
                                if (Math.Abs(bell - bell0.Value) > 0.5 || Math.Abs(pill - pill0.Value) > 0.5)
                                    moved.Add($"{w:0} px, {(list ? "lista" : "ícones")}, {page}, \"{chip}\": o sino {bell - bell0.Value:+0;-0} px, a pílula {pill - pill0.Value:+0;-0} px");
                            }
                        }
            }
            catch (Exception e) { err = e; }
            finally { Loc.Init(before); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start(); th.Join();
        check("Barra de cima: o sino e a pílula não andam de lado quando o chip muda de largura no Change IP (medida, 1020 a 1440 px)",
            err == null && cases == 98 && moved.Count == 0, err?.Message ?? $"{cases} medidas; " + string.Join("; ", moved.Take(40)));
        var top = Src("Views", "MainWindow.TopBar.cs");
        check("Barra de cima: a app conta com o chip mais largo do Change IP desde o início e o que saiu do caminho fica fora até ao fim",
            top.Contains("_changingIp || _command == Loc.T(\"Change IP\") ? ChipGrows(SideState, SideIp) : 0);")
            && top.Contains("running && crumbsWereOff") && top.Contains("running && searchWasOff"), "");
    }

    /// <summary>3. O ×2 abre o seu lugar num deslize de 120 ms (e o ×3 em diante já cabe); 8. o 3.º toast tira o mais antigo com uma saída.</summary>
    static void Toasts(Action<string, bool, string> check)
    {
        check("Toasts: o ×2 abre lugar só quando chega a um toast que já está no ecrã",
            MainWindow.CountCame(true, false, true) && !MainWindow.CountCame(true, true, true) && !MainWindow.CountCame(false, false, true) && !MainWindow.CountCame(true, false, false), "");
        object a = new(), b = new(), c = new();
        check("Toasts: o mais antigo só sai com imagem quando um 3.º o empurra (não quando o de baixo fecha nem quando volta)",
            MainWindow.PushedOut(b, b, a, false) && !MainWindow.PushedOut(b, b, a, true) && !MainWindow.PushedOut(c, b, a, false) && !MainWindow.PushedOut(b, b, null, false) && !MainWindow.PushedOut(null, b, a, false), "");
        var fb = Src("Views", "MainWindow.Feedback.cs");
        check("Toasts: o ×2 desliza em 120 ms e o lugar dele vai até ×99; o toast sem contador fica igual",
            fb.Contains("if (to - from < 0.5) return;") && fb.Contains("Motion.MakeRoom(ToastBox, ToastCount, from, to,")
            && Src("Views", "Motion.cs").Contains("public static void Widen(FrameworkElement el, double from, double to, int ms = Restack, Action then = null)")
            && Src("Views", "Motion.cs").Contains("        Widen(box, from, to, then: ")
            && fb.Contains("count.MinWidth = t.Count > 1 ? CountRoom(count) : 0;") && fb.Contains("if (newest != _toastShown) { ToastBox.BeginAnimation(WidthProperty, null); CountNow(); }"), "");
        check("Toasts: o mais antigo sai em 120 ms (uma imagem dele, a caixa a sério leva logo o que sobe)",
            fb.Contains("Motion.GhostUnder(ToastPrev, Motion.Restack);")
            && fb.IndexOf("Motion.GhostUnder(ToastPrev", StringComparison.Ordinal) < fb.IndexOf("FillToast(prev, ToastPrevStrip", StringComparison.Ordinal)
            && Src("Views", "Motion.cs").Contains("panel.Children.Insert(panel.Children.IndexOf(what), img);"), "");
    }
}
