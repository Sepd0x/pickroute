#nullable enable
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SRT;
using SRT.Core;

// Atualizar sozinha ou com clique (Core/UpdateChoice.cs, Views/MainWindow.UpdateChoice.cs): a escolha que se grava, a do instalador, a
// pergunta única a quem já tinha a app, o que o Settings mostra e o que se diz depois de uma versão instalada sem clique.
static class AtualizacaoAutomaticaTests
{
    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    static void Poe(object o, string nome, object? v) => o.GetType().GetField(nome, Inst)!.SetValue(o, v);
    static T Le<T>(object o, string nome) => (T)o.GetType().GetField(nome, Inst)!.GetValue(o)!;
    static object? Chama(object o, string nome, params object?[] a) =>
        o.GetType().GetMethods(Inst).First(m => m.Name == nome && m.GetParameters().Length == a.Length).Invoke(o, a);

    static bool Sozinha(Settings s) => UpdateChoice.Automatic(s.UpdateInstall, s.CheckUpdates, true);

    public static void Run(Action<string, bool, string> check)
    {
        Gravada(check);
        NoInstalador(check);
        Pergunta(check);
        NaJanela(check);
        Textos(check);
    }

    // ------------------------------------------------------------ Nas definições

    static void Gravada(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("srt-autoupd-").FullName;
        try
        {
            Settings Ler(string json)
            {
                var f = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(f, json);
                return Store.FillLists(Store.Load(f, Settings.NewInstall));
            }
            check("Atualizar sozinha: por defeito é com clique, numa instalação nova também", !Sozinha(new Settings()) && !Sozinha(Settings.NewInstall()), "");
            check("Atualizar sozinha: um ficheiro antigo, sem o campo, é com clique", !Sozinha(Ler("{\"CheckUpdates\":true,\"TestVersions\":true}")), "");
            foreach (var estranho in new[] { "-1", "3", "99", "null", "true", "\"Automatic\"", "\"sim\"", "2.5", "{}", "[2]" })
            {
                var s = Ler("{\"CheckUpdates\":true,\"UpdateInstall\":" + estranho + "}");
                check($"Atualizar sozinha: um valor estranho ({estranho}) é com clique", !Sozinha(s) && Enum.IsDefined(s.UpdateInstall), s.UpdateInstall.ToString());
            }
            foreach (var v in Enum.GetValues<UpdateInstall>())
            {
                var f = Path.Combine(dir, v + ".json");
                Store.Save(f, new Settings { UpdateInstall = v });
                var lido = Store.FillLists(Store.Load(f, Settings.NewInstall));
                check($"Atualizar sozinha: {v} grava-se e lê-se", lido.UpdateInstall == v && Sozinha(lido) == (v == UpdateInstall.Automatic), lido.UpdateInstall.ToString());
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        check("Atualizar sozinha: com a procura desligada, ou numa cópia que não se substitui, nunca",
            !UpdateChoice.Automatic(UpdateInstall.Automatic, false, true) && !UpdateChoice.Automatic(UpdateInstall.Automatic, true, false), "");
        check("Atualizar sozinha: uma cópia de segurança de outra pessoa não a liga (fica a deste PC)", SettingsBackup.SettingsLeftOut.Contains("UpdateInstall"), "");
    }

    // ------------------------------------------------------------ No instalador

    static IEnumerable<DependencyObject> Dentro(DependencyObject d)
    {
        yield return d;
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            foreach (var x in Dentro(c)) yield return x;
    }

    static T ComTexto<T>(DependencyObject d, string texto) where T : ContentControl =>
        Dentro(d).OfType<T>().First(c => Dentro(c).OfType<TextBlock>().Any(t => t.Text == texto));

    static void NoInstalador(Action<string, bool, string> check)
    {
        var todas = Setup.PartsOf(Setup.Default);
        foreach (bool? auto in new bool?[] { true, false, null })
        {
            var c = new Setup.Choices("auto", todas, false, true, true, auto);
            var s = Settings.NewInstall();
            Setup.ApplyNew(s, Setup.Parse(Setup.ToText(c)), false, "1.2.6");
            var quer = auto switch { true => UpdateInstall.Automatic, false => UpdateInstall.AskFirst, _ => UpdateInstall.NotAsked };
            check($"Instalador: a escolha ({auto?.ToString() ?? "nenhuma"}) chega às definições da cópia instalada", s.UpdateInstall == quer, s.UpdateInstall.ToString());
        }
        var estranha = Settings.NewInstall();
        Setup.ApplyNew(estranha, Setup.Parse("lang=auto;parts=phone;install=sempre"), false, "1.2.6");
        check("Instalador: um valor estranho na linha é com clique", !Sozinha(estranha), estranha.UpdateInstall.ToString());

        var resultados = new List<(string, bool, string)>();
        Exception? erro = null;
        NumaJanela(() =>
        {
            var w = new SetupWindow(@"C:\x", [Installer.Target], _ => Task.FromResult<string>(null!)) { Stats = false };
            w.Go(SetupWindow.Step.Options);
            var (auto, ask) = (ComTexto<RadioButton>(w, "Install updates automatically"), ComTexto<RadioButton>(w, "Ask me first"));
            TextBlock Falta() => Dentro(w).OfType<TextBlock>().First(t => t.Text == "Pick one to continue. You can change it later in Settings > Updates.");
            resultados.Add(("Instalador: a escolha está nas opções sem nenhuma marcada, e o Next espera por ela mesmo com as estatísticas respondidas",
                ask.IsChecked == false && auto.IsChecked == false && w.Choices.Auto == null && !w.NextEnabled && Falta().Visibility == Visibility.Visible, $"{auto.IsChecked} {ask.IsChecked} {w.Choices.Auto} {w.NextEnabled}"));
            var textos = w.Texts();
            resultados.Add(("Instalador: a automática vem primeiro e diz Recommended, a outra não",
                textos.IndexOf(UpdateChoice.AutoTitle) is >= 0 and var a && a < textos.IndexOf(UpdateChoice.AskTitle) && textos.Contains("Recommended. " + UpdateChoice.AutoSub) && textos.Contains(UpdateChoice.AskSub), string.Join(" | ", textos)));
            void Clica(CheckBox c, bool liga) { c.IsChecked = liga; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            var ver = ComTexto<CheckBox>(w, "Check for updates");
            Clica(ver, false);
            var semProcura = w.NextEnabled && Falta().Visibility == Visibility.Collapsed && w.Texts().Contains(UpdateChoice.OffSub) && !w.Texts().Any(t => t.Contains(UpdateChoice.AutoSub));
            Clica(ver, true);
            resultados.Add(("Instalador: com a procura desligada o Next não espera pela escolha e a linha diz o que ligar; ligada outra vez, espera",
                semProcura && !w.NextEnabled && Falta().Visibility == Visibility.Visible && w.Texts().Contains("Recommended. " + UpdateChoice.AutoSub), $"{semProcura} {w.NextEnabled}"));
            ask.IsChecked = true;
            resultados.Add(("Instalador: Ask me first deixa seguir e fica escolhida", w.NextEnabled && w.Choices.Auto == false && Falta().Visibility == Visibility.Collapsed, ""));
            var semStats = new SetupWindow(@"C:\x", [Installer.Target], _ => Task.FromResult<string>(null!)) { AutoUpdates = true };
            semStats.Go(SetupWindow.Step.Options);
            resultados.Add(("Instalador: só a escolha das atualizações não chega, falta a das estatísticas", !semStats.NextEnabled, ""));
            auto.IsChecked = true;
            w.Go(SetupWindow.Step.Where);
            var resumo = w.Texts();
            resultados.Add(("Instalador: escolhida, vai no resumo e para a cópia instalada", w.Choices.Auto == true && resumo.Contains("Updates: Install updates automatically"), string.Join(" | ", resumo)));
            w.Go(SetupWindow.Step.Options);
            auto = ComTexto<RadioButton>(w, "Install updates automatically");
            resultados.Add(("Instalador: voltar atrás mostra o que foi escolhido", auto.IsChecked == true, ""));
            var procura = ComTexto<CheckBox>(w, "Check for updates");
            procura.IsChecked = false;
            procura.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            resultados.Add(("Instalador: sem procura de atualizações não há escolha nem linha no resumo",
                !auto.IsEnabled && !ComTexto<RadioButton>(w, "Ask me first").IsEnabled
                && !SetupWindow.Summary(w.Parts, true, false, false, true, w.CheckUpdates, w.AutoUpdates).Any(l => l.StartsWith("Updates:")), ""));
            // As respostas das duas perguntas e os botões vêem-se sem rolar em dois ecrãs pequenos, nas 7 línguas, com o tema da app. Quando
            // falha, diz a língua e quantos píxeis passam: é uma frase desse passo que tem de encurtar
            var antes = Loc.Lang;
            foreach (var (ecra, util) in new[] { ("1080p a 150 %", 672.0), ("1366x768", 720.0) })
            foreach (var lingua in Loc.Codes)
                try
                {
                    Loc.Init(lingua);
                    var pequena = new SetupWindow(@"C:\x", [Installer.Target], _ => Task.FromResult<string>(null!));
                    pequena.Resources = ((FrameworkElement)PilulaToastTests.Parse("<Border/>")).Resources;
                    pequena.Go(SetupWindow.Step.Options);
                    var rola = Le<ScrollViewer>(pequena, "_scroll");
                    rola.MaxHeight = SetupWindow.BodyRoom(util);   // com a barra, que estreita o texto
                    var tudo = (FrameworkElement)pequena.Content;
                    tudo.Measure(new Size(pequena.Width, double.PositiveInfinity));
                    tudo.Arrange(new Rect(tudo.DesiredSize));
                    tudo.UpdateLayout();
                    double Fundo(FrameworkElement e, UIElement em) => e.TranslatePoint(new Point(0, e.ActualHeight), em).Y;
                    string Passa(double fundo, double limite) => fundo <= limite ? $"cabe, sobram {limite - fundo:0} px" : $"PASSA {Math.Ceiling(fundo - limite):0} px";
                    var corpo = (FrameworkElement)rola.Content;
                    var respostas = Dentro(corpo).OfType<RadioButton>().GroupBy(r => r.GroupName).ToDictionary(g => g.Key, g => g.Select(r => Fundo(r, corpo)).ToList());
                    var limite = rola.ActualHeight;   // o ViewportHeight só se enche com a janela no ecrã
                    // Sem altura, ou com o texto mais comprido do que cabe e sem a barra a estreitá-lo, não se mediu o que a pessoa vê
                    var barra = corpo.ActualHeight <= limite || corpo.ActualWidth < rola.ActualWidth;
                    var medidas = respostas.Count == 2 && respostas.Values.All(v => v.Count == 2 && v.Min() > 40) && limite > 200 && barra;
                    var (atualizacoes, estatisticas) = medidas ? (respostas["updateinstall"].Max(), respostas["stats"].Max()) : (0, 0);
                    resultados.Add(($"Instalador ({lingua}, {ecra}): as respostas às duas perguntas vêem-se sem rolar", medidas && atualizacoes <= limite && estatisticas <= limite,
                        medidas ? $"{lingua}: atualizações {Passa(atualizacoes, limite)}; estatísticas {Passa(estatisticas, limite)}" : $"{lingua}: não se mediu ({respostas.Count} perguntas, altura {limite:0}, texto {corpo.ActualWidth:0}x{corpo.ActualHeight:0} em {rola.ActualWidth:0})"));
                    var botoes = new[] { "_back", "_cancel", "_next" }.Select(n => Le<Button>(pequena, n)).ToList();
                    var fundo = botoes.Max(b => Fundo(b, tudo));
                    resultados.Add(($"Instalador ({lingua}, {ecra}): os botões e a janela inteira cabem no ecrã", botoes.All(b => b.ActualHeight > 0) && fundo > 0 && tudo.ActualHeight <= util,
                        $"{lingua}: botões até {fundo:0}, janela {tudo.ActualHeight:0} de {util:0}, {Passa(tudo.ActualHeight, util)}"));
                }
                finally { Loc.Init(antes); }
        }, ex => erro = ex);
        check("Instalador: o passo das opções constrói-se com a escolha", erro == null, erro?.ToString() ?? "");
        foreach (var (n, ok, d) in resultados) check(n, ok, d);
    }

    static void NumaJanela(Action corre, Action<Exception> falhou)
    {
        var th = new Thread(() => { try { corre(); } catch (Exception ex) { falhou(ex); } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
    }

    // ------------------------------------------------------------ A pergunta única

    static void Pergunta(Action<string, bool, string> check)
    {
        check("Pergunta das atualizações: quem já tinha a app e nunca respondeu vê-a", UpdateChoice.AskDue(UpdateInstall.NotAsked, false, true, true), "");
        check("Pergunta das atualizações: quem escolheu com clique nunca mais a vê", !UpdateChoice.AskDue(UpdateInstall.AskFirst, false, true, true), "");
        check("Pergunta das atualizações: quem escolheu sozinha também não", !UpdateChoice.AskDue(UpdateInstall.Automatic, false, true, true), "");
        check("Pergunta das atualizações: uma instalação nova não a vê", !UpdateChoice.AskDue(UpdateInstall.NotAsked, true, true, true), "");
        check("Pergunta das atualizações: sem procura, ou numa cópia que não se substitui, não há o que perguntar",
            !UpdateChoice.AskDue(UpdateInstall.NotAsked, false, false, true) && !UpdateChoice.AskDue(UpdateInstall.NotAsked, false, true, false), "");
    }

    // ------------------------------------------------------------ Na janela

    /// <summary>A janela sem o construtor, em demo (nada se grava), com as peças que a escolha usa.</summary>
    static MainWindow Janela(Settings s, bool faixa)
    {
        var w = TentarMaisTardeTests.JanelaComAvisos();
        Poe(w, "_s", s);
        Poe(w, "_demo", true);
        Poe(w, "AutoUpdateRadio", new RadioButton());
        Poe(w, "AskUpdateRadio", new RadioButton());
        Poe(w, "AutoUpdateSub", new TextBlock());
        Poe(w, "AskUpdateSub", new TextBlock());
        if (faixa) Poe(w, "_updateAsk", new Border { Visibility = Visibility.Collapsed });
        return w;
    }

    static void NaJanela(Action<string, bool, string> check)
    {
        var resultados = new List<(string, bool, string)>();
        Exception? erro = null;
        NumaJanela(() =>
        {
            var s = new Settings();
            var w = Janela(s, true);
            bool Faixa() => Le<Border>(w, "_updateAsk").Visibility == Visibility.Visible;
            Chama(w, "AskUpdateChoice");
            resultados.Add(("Pergunta das atualizações: aparece, e nesse momento já fica com clique: ignorada, não volta e nada instala sozinho",
                Faixa() && s.UpdateInstall == UpdateInstall.AskFirst && !UpdateChoice.AskDue(s.UpdateInstall, false, true, true), s.UpdateInstall.ToString()));
            // Ninguém respondeu e a app abre outra vez, com o que ficou gravado: a faixa não aparece
            var gravado = Path.Combine(Path.GetTempPath(), "srt-pergunta-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Store.Save(gravado, s);
                var outra = Janela(Store.FillLists(Store.Load(gravado, Settings.NewInstall)), true);
                for (var i = 0; i < 3; i++) Chama(outra, "UpdateAskTick");
                resultados.Add(("Pergunta das atualizações: ignorada, no arranque seguinte não aparece",
                    Le<Border>(outra, "_updateAsk").Visibility == Visibility.Collapsed && Le<Settings>(outra, "_s").UpdateInstall == UpdateInstall.AskFirst, Le<Settings>(outra, "_s").UpdateInstall.ToString()));
            }
            finally { try { File.Delete(gravado); } catch { } }
            var toast = TentarMaisTardeTests.Avisa(w, () => Chama(w, "AnswerUpdateAsk", true));
            resultados.Add(("Pergunta das atualizações: Install updates automatically grava-se, a faixa sai e diz onde se muda",
                s.UpdateInstall == UpdateInstall.Automatic && !Faixa() && toast?.Text.Contains("Settings > Updates") == true, toast?.Text ?? ""));

            s = new Settings();
            w = Janela(s, true);
            Chama(w, "AskUpdateChoice");
            TentarMaisTardeTests.Avisa(w, () => Chama(w, "AnswerUpdateAsk", false));
            resultados.Add(("Pergunta das atualizações: Ask me first grava-se e a faixa sai", s.UpdateInstall == UpdateInstall.AskFirst && !Faixa(), s.UpdateInstall.ToString()));

            Chama(w, "AskUpdateChoice");
            Le<RadioButton>(w, "AutoUpdateRadio").IsChecked = true;
            Chama(w, "UpdateChoice_Click", null, null);
            resultados.Add(("Pergunta das atualizações: respondida em Settings, a faixa também sai", s.UpdateInstall == UpdateInstall.Automatic && !Faixa(), s.UpdateInstall.ToString()));

            string Ver() => $"auto {Le<RadioButton>(w, "AutoUpdateRadio").IsChecked}/{Le<RadioButton>(w, "AutoUpdateRadio").IsEnabled} ask {Le<RadioButton>(w, "AskUpdateRadio").IsChecked}/{Le<RadioButton>(w, "AskUpdateRadio").IsEnabled}";
            foreach (var v in Enum.GetValues<UpdateInstall>())
            {
                s = new Settings { UpdateInstall = v };
                w = Janela(s, false);
                Chama(w, "ShowUpdateChoice", true);
                resultados.Add(($"Settings > Updates: {v} mostra {(v == UpdateInstall.Automatic ? "Install updates automatically" : "Ask me first")}",
                    Ver() == (v == UpdateInstall.Automatic ? "auto True/True ask False/True" : "auto False/True ask True/True"), Ver()));
            }
            s = new Settings { UpdateInstall = UpdateInstall.Automatic };
            w = Janela(s, false);
            Chama(w, "ShowUpdateChoice", false);
            var linhas = Le<TextBlock>(w, "AutoUpdateSub").Text + " | " + Le<TextBlock>(w, "AskUpdateSub").Text;
            resultados.Add(("Settings > Updates: numa cópia que não se substitui, a automática não se escolhe e as linhas não prometem instalar",
                Ver() == "auto False/False ask True/True" && linhas == UpdateChoice.CantAutoSub + " | " + UpdateChoice.CantAskSub, Ver() + " " + linhas));
            s = new Settings { CheckUpdates = false, UpdateInstall = UpdateInstall.Automatic };
            w = Janela(s, false);
            Chama(w, "ShowUpdateChoice", true);
            resultados.Add(("Settings > Updates: com a procura desligada a escolha fica à vista, sem se poder mudar, e a linha diz o que ligar",
                Ver() == "auto True/False ask False/False" && Le<TextBlock>(w, "AutoUpdateSub").Text == "Turn on Check for updates to choose.", Ver() + " " + Le<TextBlock>(w, "AutoUpdateSub").Text));

            // Uma opção apagada com a linha que diz porquê (Tag "note", como as duas no Settings e no instalador): a linha lê-se como as outras
            (double Opacidade, Color Linha, Color Normal) Apagada(string? tag)
            {
                var g = (Grid)PilulaToastTests.Parse("<StackPanel/>");
                var linha = new TextBlock { Text = "x", Style = (Style)g.FindResource("OptSub") };
                var r = new RadioButton { Style = (Style)g.FindResource("Choice"), Content = linha, Tag = tag, IsEnabled = false };
                ((StackPanel)g.Children[0]).Children.Add(r);
                g.Measure(new Size(400, 400));
                g.Arrange(new Rect(0, 0, 400, 400));
                return (r.Opacity, ((SolidColorBrush)linha.Foreground).Color, ((SolidColorBrush)g.FindResource("Faint")).Color);
            }
            var (nota, sem) = (Apagada("note"), Apagada(null));
            resultados.Add(("Escolha apagada: a linha que diz porquê fica na cor normal das descrições; as outras escolhas apagam-se como antes",
                nota.Opacidade == 1 && nota.Linha == nota.Normal && sem.Opacidade == 0.45, $"{nota} {sem}"));
            var tema = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
            resultados.Add(("Settings > Updates: as duas escolhas são das que ficam legíveis apagadas",
                new[] { "AutoUpdateRadio", "AskUpdateRadio" }.All(n => System.Text.RegularExpressions.Regex.IsMatch(tema, $"x:Name=\"{n}\"[^>]*Tag=\"note\"")), ""));

            w = Janela(new Settings(), false);
            var feito = TentarMaisTardeTests.Avisa(w, () => Chama(w, "ToastUpdatedByItself", "1.2.6"));
            resultados.Add(("Atualizada sozinha: diz a versão e o que mudou, com o botão para as notas",
                feito is { Tone: "Ok", ActionText: "What changed", Action: not null } && feito.Text == "Updated to 1.2.6. " + WhatsNew.ShortFor("1.2.6"), feito?.Text ?? ""));
        }, ex => erro = ex);
        check("Atualizações na janela: sem erro", erro == null, erro?.ToString() ?? "");
        foreach (var (n, ok, d) in resultados) check(n, ok, d);
        check("Atualizada sozinha: uma versão sem linha diz só a versão", UpdateChoice.UpdatedSays("9.9.9") == "Updated to 9.9.9.", UpdateChoice.UpdatedSays("9.9.9"));
    }

    // ------------------------------------------------------------ Os textos

    static void Textos(Action<string, bool, string> check)
    {
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        check("Atualizações: o Settings e o instalador dizem o mesmo da procura e das duas escolhas",
            new[] { SetupWindow.CheckUpdatesSub, UpdateChoice.AutoTitle, UpdateChoice.AutoSub, UpdateChoice.AskTitle, UpdateChoice.AskSub }.All(t => xaml.Contains($"Text=\"{t}\"")), "");
        // "Nothing installs until you click Update." só é verdade em Ask me first: fora dessa escolha não se promete
        check("Atualizações: nenhuma linha geral promete que nada instala sem clique",
            !SetupWindow.CheckUpdatesSub.Contains("click") && !xaml.Contains("Nothing installs without your OK") && System.Text.RegularExpressions.Regex.Matches(xaml, "until you click Update").Count == 1, "");
        var de = Loc.Load("de");
        var novos = new[] { SetupWindow.CheckUpdatesSub, UpdateChoice.AutoTitle, UpdateChoice.AutoSub, UpdateChoice.AskTitle, UpdateChoice.AskSub, UpdateChoice.CantAutoSub, UpdateChoice.CantAskSub, UpdateChoice.OffSub, UpdateChoice.Question };
        check("Atualizações: a escolha e a pergunta estão em alemão", novos.All(k => de.TryGetValue(k, out var v) && v != k), string.Join(" | ", novos.Where(k => !de.ContainsKey(k))));
    }
}
