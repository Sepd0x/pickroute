using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SRT;
using SRT.Core;

// Retoques às transições (a seguir às de TransicoesTests), com o relógio das animações do WPF parado e andado à mão, 60 fps:
// 1. O ×2 de um toast aparecia meio cortado nos frames em que a caixa cresce (deslize de 120 ms). Agora espera, sem se ver, até ter o
//    lugar inteiro e entra num fade curto (80 ms). Medido na caixa do toast a sério (o XAML da app), frame a frame.
// 2. Configs: na primeira leitura, a página ficava vazia debaixo do título. Agora, se a leitura passar de 250 ms, diz "Loading configs…".
// 3. Com as animações do Windows desligadas (Motion.On falso) tudo o que o Motion faz chega logo ao fim: fades, deslizes, o ×2.
// 4. Stress: cliques rápidos, páginas a mudar e toasts a chegar com animações a meio; nada fica preso, duplicado ou invisível.
static class RetoquesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Exception err = null;
        var results = new List<(string, bool, string)>();
        var before = Loc.Lang;
        var th = new Thread(() =>
        {
            try
            {
                Loc.Init("en");
                void C(string n, bool ok, string d) => results.Add((n, ok, d));
                ContadorEspera(C);
                Desligadas(C);
                Stress(C);
            }
            catch (Exception e) { err = e; }
            finally { Motion.Forced = null; Loc.Init(before); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start(); th.Join();
        foreach (var (n, ok, d) in results) check(n, ok, d);
        check("Retoques: as medidas com o relógio das animações correram até ao fim", err == null, err?.ToString() ?? "");
        Codigo(check);
        Configs(check);
        StressPilha(check);
    }

    // ---- o relógio das animações do WPF, parado e andado à mão (como o gravador de frames do Privado) ----
    // O TimeManager do WPF lê as horas de um IClock (interno); este dá as horas que o teste manda, por isso as animações correm
    // como na app (com os Completed), só que um frame é sempre 1000/60 ms, por mais carregada que a máquina esteja.
    public class HorasDoTeste : DispatchProxy
    {
        [ThreadStatic] public static double Ms;
        protected override object Invoke(MethodInfo method, object[] args) => TimeSpan.FromHours(1) + TimeSpan.FromMilliseconds(Ms);
    }

    sealed class Relogio
    {
        readonly object _tm;
        readonly MethodInfo _tick, _events;

        public Relogio()
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var mc = typeof(UIElement).Assembly.GetType("System.Windows.Media.MediaContext");
            var ctx = mc.GetMethod("From", all, null, new[] { typeof(Dispatcher) }, null).Invoke(null, new object[] { Dispatcher.CurrentDispatcher });
            _tm = mc.GetProperty("TimeManager", all).GetValue(ctx);
            var t = _tm.GetType();
            var clock = t.GetProperty("Clock", all);
            if (clock.GetValue(_tm) is not DispatchProxy)
            {
                HorasDoTeste.Ms = 0;
                clock.SetValue(_tm, DispatchProxy.Create(clock.PropertyType, typeof(HorasDoTeste)));
                t.GetMethod("Restart", all).Invoke(_tm, null);
            }
            _tick = t.GetMethod("Tick", all);
            _events = t.GetMethod("RaiseEnqueuedEvents", all);
            Ir();
        }

        void Ir()
        {
            _tick.Invoke(_tm, null);
            _events.Invoke(_tm, null);   // os Completed (na app quem os levanta é o desenho de cada frame)
            Bombear();
        }

        /// <summary>Um frame (1000/60 ms).</summary>
        public void Frame() { HorasDoTeste.Ms += 1000.0 / 60; Ir(); }

        public void Frames(int n) { for (var i = 0; i < n; i++) Frame(); }
    }

    /// <summary>Corre o que está na fila do Dispatcher (os Completed das animações).</summary>
    static void Bombear()
    {
        var f = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => f.Continue = false));
        Dispatcher.PushFrame(f);
    }

    /// <summary>A caixa do toast de MainWindow.xaml (ToastBox, sem os eventos), num Grid do tamanho da área das páginas.</summary>
    static (Grid Root, Border Box, TextBlock Text, TextBlock Count) Toast()
    {
        var xaml = Src("MainWindow.xaml");
        var at = xaml.IndexOf("<Border x:Name=\"ToastBox\"", StringComparison.Ordinal);
        var depth = 0;
        var end = -1;
        foreach (Match m in Regex.Matches(xaml[at..], @"<Border(?=[\s>])[^>]*?(/?)>|</Border>"))
        {
            if (m.Value == "</Border>") depth--;
            else if (m.Groups[1].Value != "/") depth++;
            if (depth == 0) { end = at + m.Index + m.Length; break; }
        }
        var box = xaml[at..end];
        box = Regex.Replace(box, @"<!--[\s\S]*?-->", "");
        box = Regex.Replace(box, @"\s[A-Za-z.]+=""[A-Za-z0-9]+_[A-Za-z0-9]+""", "");
        box = box.Replace("Grid.Row=\"1\"", "");
        var root = (Grid)PilulaToastTests.Parse(box);
        _ = new System.Windows.Documents.AdornerDecorator { Child = root };   // a camada de adornos, como a janela (as imagens que saem)
        var b = (Border)root.FindName("ToastBox");
        b.Visibility = Visibility.Visible;
        b.Opacity = 1;
        return (root, b, (TextBlock)root.FindName("ToastText"), (TextBlock)root.FindName("ToastCount"));
    }

    static void Layout(FrameworkElement root)
    {
        var top = root.Parent as FrameworkElement ?? root;
        top.Measure(new Size(1000, 600));
        top.Arrange(new Rect(0, 0, 1000, 600));
        top.UpdateLayout();
    }

    /// <summary>O lugar de "×99", como a app (MainWindow.CountRoom).</summary>
    static double Room(TextBlock count) => Math.Ceiling(PilulaToastTests.Natural(count, "×99"));

    /// <summary>
    /// Quanto do "×2" fica fora da caixa (px; 0 ou menos: inteiro). A caixa corta o que passa dela: o lado direito visível é a largura da
    /// caixa menos as duas bordas de 1 px e a margem de 12 px do conteúdo.
    /// </summary>
    static double Corte(Border box, TextBlock count)
    {
        var right = count.TranslatePoint(new Point(PilulaToastTests.Natural(count), 0), box).X;
        return right - (box.ActualWidth - 1 - 1 - 12);
    }

    /// <summary>
    /// O mesmo que o ShowToasts faz quando o mesmo toast conta ×2: a largura de antes, o contador visível com o seu lugar, e a caixa
    /// cresce até à largura que pede (MainWindow.GrowToast).
    /// </summary>
    static void Conta(Grid root, Border box, TextBlock count, Func<bool> still = null)
    {
        Layout(root);
        var from = box.ActualWidth;
        count.Text = "×2";
        count.Visibility = Visibility.Visible;
        count.MinWidth = Room(count);
        box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var to = box.DesiredSize.Width - box.Margin.Left - box.Margin.Right;
        Motion.MakeRoom(box, count, from, to, still);
    }

    /// <summary>1. Frame a frame: sem a espera o ×2 via-se cortado; com ela só aparece com o lugar inteiro, e acaba inteiro e a 1.</summary>
    static void ContadorEspera(Action<string, bool, string> check)
    {
        Motion.Forced = true;
        var clock = new Relogio();
        foreach (var words in new[] { "Code copied.", "Server added.", "The phone dropped: your servers are blocked until it's back." })
        {
            var (root, box, text, count) = Toast();
            text.Text = words;
            Conta(root, box, count);
            int cutBefore = 0, cutNow = 0, frames = 0, firstSeen = -1;
            for (var i = 0; i < 18; i++)
            {
                clock.Frame();
                Layout(root);
                frames++;
                var cut = Corte(box, count) > 0.5;
                if (cut) cutBefore++;   // o que se via antes: o ×2 a 1 desde o primeiro frame
                if (cut && count.Opacity > 0.01) cutNow++;
                if (firstSeen < 0 && count.Opacity > 0.01) firstSeen = i;
            }
            check($"×2 ({words.Length} letras): antes via-se cortado em frames do deslize; agora só aparece com o lugar inteiro",
                cutBefore > 0 && cutNow == 0 && firstSeen > 0, $"cortado antes em {cutBefore} de {frames}; agora {cutNow}; aparece no frame {firstSeen}");
            check($"×2 ({words.Length} letras): acaba inteiro, opaco e a caixa volta à sua largura",
                count.Opacity > 0.999 && Corte(box, count) <= 0.5 && box.ReadLocalValue(FrameworkElement.WidthProperty) == DependencyProperty.UnsetValue
                && Math.Abs(box.ActualWidth - box.DesiredSize.Width + box.Margin.Left + box.Margin.Right) < 0.5, $"opacidade {count.Opacity:0.000}, corte {Corte(box, count):0.0}");
        }
        // O fade do ×2 é curto: do fim do deslize (120 ms, 8 frames) a opaco em até 80 ms mais um frame
        {
            var (root, box, _, count) = Toast();
            ((TextBlock)root.FindName("ToastText")).Text = "Code copied.";
            Conta(root, box, count);
            int seen = -1, full = -1;
            for (var i = 0; i < 20; i++)
            {
                clock.Frame();
                if (seen < 0 && count.Opacity > 0.01) seen = i;
                if (full < 0 && count.Opacity > 0.999) full = i;
            }
            check("×2: entra depois do deslize de 120 ms num fade de 80 ms (sem mudar o deslize)",
                Motion.CountIn == 80 && Motion.Restack == 120 && seen >= 6 && seen <= 9 && full - seen <= 6, $"aparece no frame {seen}, opaco no {full}");
        }
    }

    /// <summary>3. Com as animações do Windows desligadas, tudo o que o Motion faz está no fim logo, sem andar o relógio.</summary>
    static void Desligadas(Action<string, bool, string> check)
    {
        Motion.Forced = false;
        var (root, box, text, count) = Toast();
        text.Text = "Code copied.";
        Conta(root, box, count);
        Layout(root);
        check("Sem animações: o ×2 está logo à vista e inteiro, a caixa logo na largura toda",
            count.Opacity == 1 && Corte(box, count) <= 0.5 && box.ReadLocalValue(FrameworkElement.WidthProperty) == DependencyProperty.UnsetValue && !box.HasAnimatedProperties,
            $"opacidade {count.Opacity}, corte {Corte(box, count):0.0}");
        var el = new Border { Opacity = 0.3 };
        Motion.FadeIn(el, Motion.Enter, 0, Motion.Rise);
        var faded = el.Opacity == 1 && !el.HasAnimatedProperties;
        var gone = false;
        var el2 = new Border();
        Motion.FadeOut(el2, () => gone = true);
        var slid = new Border();
        Motion.Slide(slid, 40);
        var page = new Border { Opacity = 0 };
        Motion.FadeIn(page, Motion.Page, Motion.PageFrom);
        var wide = new Border();
        var after = false;
        Motion.Widen(wide, 10, 50, then: () => after = true);
        var b = Motion.Settle(Colors.Lime, Colors.White, 1400, 600);
        var ghost = Motion.Ghost(root, box, new Rect(0, 0, 10, 10), Motion.DialogOut);
        var children = root.Children.Count;
        Motion.GhostUnder(box, Motion.Restack);
        check("Sem animações: fades, saídas, deslizes, páginas e o crescer do toast chegam logo ao fim (e sem imagens a sair)",
            faded && gone && el2.Opacity == 0 && ((TranslateTransform)slid.RenderTransform).Y == 0 && page.Opacity == 1 && after && !wide.HasAnimatedProperties
            && !b.HasAnimatedProperties && ghost == null && root.Children.Count == children,
            $"fade {faded}, saída {gone}, página {page.Opacity}, crescer {after}");
        check("Sem animações: o Motion lê a opção do Windows (Animation effects) e os tempos são zero",
            Src("Views", "Motion.cs").Contains("public static bool On => Forced ?? SystemParameters.ClientAreaAnimation;") && Motion.Time(Motion.CountIn, false) == TimeSpan.Zero, "");
        Motion.Forced = true;
    }

    /// <summary>
    /// 4. Stress no toast a sério e no Motion: toasts novos a chegar a meio do deslize do ×2, a meio da saída, a meio da entrada,
    /// páginas a abrir a cada frame. Depois de tudo parar nada fica a meio: a caixa à vista e opaca, o ×2 à vista quando conta, a caixa
    /// na sua largura, a página a 1, nenhuma imagem a sair esquecida.
    /// </summary>
    static void Stress(Action<string, bool, string> check)
    {
        Motion.Forced = true;
        var clock = new Relogio();
        var rnd = new Random(20261207);
        var problems = new List<string>();
        for (var round = 0; round < 60; round++)
        {
            var (root, box, text, count) = Toast();
            var page = new Border();
            root.Children.Add(page);
            var wait = 0;
            var leaving = false;
            var counting = false;
            text.Text = "Server added.";
            count.Visibility = Visibility.Collapsed;
            Motion.FadeIn(box, Motion.Enter, 0, Motion.Rise);
            var steps = rnd.Next(4, 14);
            for (var s = 0; s < steps; s++)
            {
                switch (rnd.Next(6))
                {
                    case 0:   // o mesmo toast outra vez: ×2, como o ShowToasts (só abre lugar a deslizar num toast já à vista; a entrar, a caixa
                              // fica logo com a largura toda); ×3 em diante só muda o número
                        var showing = box.Visibility == Visibility.Visible && box.Opacity > 0.99 && !leaving;
                        if (!counting && showing) { counting = true; var w = ++wait; Conta(root, box, count, () => w == wait); }
                        else if (!counting && !leaving) { counting = true; count.Text = "×2"; count.Visibility = Visibility.Visible; count.MinWidth = Room(count); }
                        else if (counting) count.Text = "×" + (int.Parse(count.Text.TrimStart('×')) + 1);
                        break;
                    case 1:   // um toast novo: tira o deslize e o seu contador está logo lá (CountNow), entra a partir de onde está
                        box.BeginAnimation(FrameworkElement.WidthProperty, null);
                        wait++;
                        Motion.Show(count);
                        counting = rnd.Next(2) == 0;
                        count.Visibility = counting ? Visibility.Visible : Visibility.Collapsed;
                        if (counting) { count.Text = "×3"; count.MinWidth = Room(count); }
                        text.Text = "Toast " + round + "." + s;
                        leaving = false;
                        box.Visibility = Visibility.Visible;
                        box.BeginAnimation(UIElement.OpacityProperty, null);
                        box.Opacity = 0;
                        Motion.FadeIn(box, Motion.Enter, box.Opacity, Motion.Rise);
                        break;
                    case 2:   // o toast sai (o último fecha); um que chegue a meio pára a saída
                        if (!leaving) { leaving = true; Motion.FadeOut(box, () => { if (leaving) { leaving = false; box.Visibility = Visibility.Collapsed; } }); }
                        break;
                    case 3:   // um clique numa página: entra de 0.75
                        Motion.FadeIn(page, Motion.Page, Motion.PageFrom);
                        break;
                    case 4:   // o toast de cima a descer
                        Motion.Slide(box, -46);
                        break;
                    default:   // um diálogo que fecha: a imagem dele sai
                        Layout(root);
                        Motion.Ghost(root, box, new Rect(0, 0, 40, 20), Motion.DialogOut);
                        break;
                }
                clock.Frames(rnd.Next(0, 4));
                Layout(root);
                if (counting && box.Visibility == Visibility.Visible && count.Opacity > 0.01 && Corte(box, count) > 0.5) problems.Add($"ronda {round}: ×2 cortado à vista");
            }
            if (leaving && rnd.Next(2) == 0)   // às vezes o último toast novo chega a meio da saída
            {
                leaving = false;
                box.Visibility = Visibility.Visible;
                Motion.FadeIn(box, Motion.Enter, box.Opacity, Motion.Rise);
            }
            clock.Frames(40);   // 0.66 s: tudo parado
            Layout(root);
            var shown = box.Visibility == Visibility.Visible;
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(root);
            if (shown && box.Opacity < 0.999) problems.Add($"ronda {round}: o toast ficou a {box.Opacity:0.00}");
            if (shown && counting && count.Opacity < 0.999) problems.Add($"ronda {round}: o ×{count.Text} ficou a {count.Opacity:0.00}");
            if (shown && counting && Corte(box, count) > 0.5) problems.Add($"ronda {round}: o ×2 ficou cortado");
            if (!double.IsNaN(box.Width) || shown &&Math.Abs(box.ActualWidth - (box.DesiredSize.Width - box.Margin.Left - box.Margin.Right)) > 0.5)
                problems.Add($"ronda {round}: a caixa ficou presa noutra largura ({box.ActualWidth:0.#})");
            if (box.RenderTransform is TranslateTransform tt && Math.Abs(tt.Y) > 0.01) problems.Add($"ronda {round}: o toast ficou deslocado {tt.Y:0.#} px");
            if (Math.Abs(page.Opacity - 1) > 0.001) problems.Add($"ronda {round}: a página ficou a {page.Opacity:0.00}");
            if (layer?.GetAdorners(root) is { Length: > 0 } left) problems.Add($"ronda {round}: {left.Length} imagem(ns) a sair esquecida(s)");
            if (leaving) problems.Add($"ronda {round}: a saída nunca acabou");
        }
        check("Stress: 60 rondas de toasts, ×2, saídas, páginas e diálogos a meio uns dos outros; nada preso, invisível ou cortado",
            problems.Count == 0, string.Join("; ", problems.Take(12)));
    }

    /// <summary>4. A pilha de toasts com centenas de chegadas, fechos e fins ao acaso: nunca mais de dois, nunca o mesmo duas vezes.</summary>
    static void StressPilha(Action<string, bool, string> check)
    {
        var rnd = new Random(7122026);
        var stack = new ToastStack();
        var now = new DateTime(2026, 12, 7, 12, 0, 0);
        var problems = new List<string>();
        var words = new[] { "Server added.", "Code copied.", "Saved.", "The phone dropped: your servers are blocked until it's back." };
        for (var i = 0; i < 3000; i++)
        {
            now = now.AddMilliseconds(rnd.Next(0, 900));
            switch (rnd.Next(5))
            {
                case 0: case 1:
                    var w = words[rnd.Next(words.Length)];
                    var tone = w.StartsWith("The phone", StringComparison.Ordinal) ? "Warn" : "Ok";
                    stack.Push(new ToastItem { Text = w, Tone = tone, Kind = tone == "Warn" ? "Protection" : null, Until = now + ToastStack.Life(tone, w.Length, false) }, now);
                    break;
                case 2: stack.Close(stack.Newest); break;
                case 3: stack.Close(stack.Previous); break;
                default: stack.Expire(now); break;
            }
            var shown = stack.Shown;
            if (shown.Count > ToastStack.Max) problems.Add($"{i}: {shown.Count} à vista");
            if (shown.Distinct().Count() != shown.Count || shown.Select(t => t.Text).Distinct().Count() != shown.Count) problems.Add($"{i}: o mesmo toast duas vezes");
            if (stack.Newest != (shown.Count > 0 ? shown[^1] : null) || stack.Previous != (shown.Count > 1 ? shown[^2] : null)) problems.Add($"{i}: Newest/Previous trocados");
        }
        check("Stress: 3000 chegadas, fechos e fins ao acaso na pilha de toasts; nunca mais de dois nem o mesmo duas vezes",
            problems.Count == 0, string.Join("; ", problems.Take(10)));
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var fb = Src("Views", "MainWindow.Feedback.cs");
        check("×2: o ShowToasts usa o MakeRoom e um toast novo mostra logo o seu contador (CountNow tira a espera)",
            fb.Contains("Motion.MakeRoom(ToastBox, ToastCount, from, to, () => wait == _countWait);")
            && fb.Contains("if (newest != _toastShown) { ToastBox.BeginAnimation(WidthProperty, null); CountNow(); }")
            && fb.Contains("_countWait++;\n        Motion.Show(ToastCount);"), "");
        // Achado do stress na app a sério (Privado, cena "stress"): o de baixo fechava enquanto a caixa ainda entrava; o de cima vinha
        // para a caixa a entrar de 0 e a cópia de cima saía em 140 ms: o mesmo toast duas vezes à vista durante uns frames
        check("Stress: o de cima que desce para uma caixa ainda a entrar é levado por ela de onde está (nunca duas vezes à vista)",
            MainWindow.TakesOver(true, true, 0) && MainWindow.TakesOver(true, false, 1) && MainWindow.TakesOver(true, false, 0.4)
            && !MainWindow.TakesOver(true, false, 0) && !MainWindow.TakesOver(false, true, 1) && !MainWindow.TakesOver(false, false, 1)
            && fb.Contains("if (!showing) { ToastBox.BeginAnimation(OpacityProperty, null); ToastBox.Opacity = prevSeen; Motion.FadeIn(ToastBox, Motion.Enter, prevSeen); showing = true; }")
            && fb.Contains("if (ToastPrev.Visibility == Visibility.Visible && _toastPrevShown != null && slidDown)"), "");
    }

    /// <summary>2. "Loading configs…": no XAML, escondido, discreto, fora da espera; o temporizador de 250 ms; as 6 línguas, uma vez cada.</summary>
    static void Configs(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var cfg = Src("Views", "MainWindow.Configs.cs");
        var line = Regex.Match(xaml, @"<TextBlock x:Name=""CfgLoadingText""[^>]*/>").Value;
        var title = xaml.IndexOf("<TextBlock Text=\"Configs\" FontFamily=\"{StaticResource DisplayFont}\"", StringComparison.Ordinal);
        check("Configs: \"Loading configs…\" debaixo do título, escondido até ser preciso, pequeno e apagado (Faint, 12 px)",
            line.Contains("Text=\"Loading configs…\"") && line.Contains("Visibility=\"Collapsed\"") && line.Contains("Foreground=\"{StaticResource Faint}\"") && line.Contains("FontSize=\"12\"")
            && title > 0 && xaml.IndexOf(line, StringComparison.Ordinal) > title && xaml.IndexOf(line, StringComparison.Ordinal) < xaml.IndexOf("x:Name=\"CfgSummary\"", StringComparison.Ordinal), line);
        check("Configs: só aparece se a primeira leitura passar de 250 ms, e sai quando a página entra",
            MainWindow.CfgSlowMs == 250 && cfg.Contains("Interval = TimeSpan.FromMilliseconds(CfgSlowMs)") && cfg.Contains("if (_cfgFilled) return;   // read in time: never shown")
            && cfg.Contains("_cfgSlow?.Stop();\n        CfgLoadingText.BeginAnimation(OpacityProperty, null);\n        CfgLoadingText.Visibility = Visibility.Collapsed;")
            && cfg.Contains("body.Children.Cast<UIElement>().Skip(1).Where(el => el != CfgLoadingText)"), "");
        var langs = new[] { "de", "es", "pl", "pt-BR", "ru", "tr" };
        var bad = new List<string>();
        foreach (var l in langs)
        {
            var raw = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", l + ".json"));
            var n = Regex.Matches(raw, "\"Loading configs…\":").Count;
            using var doc = JsonDocument.Parse(raw);
            var v = doc.RootElement.TryGetProperty("Loading configs…", out var p) ? p.GetString() : null;
            if (n != 1 || string.IsNullOrWhiteSpace(v) || v == "Loading configs…" || !v.EndsWith('…')) bad.Add($"{l}: {n}x \"{v}\"");
        }
        check("Configs: \"Loading configs…\" traduzido nas 6 línguas, uma chave só em cada", bad.Count == 0, string.Join("; ", bad));
    }
}
