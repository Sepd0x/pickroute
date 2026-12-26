#nullable enable
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT;
using SRT.Core;

// A percentagem do download de um update vê-se em qualquer página: no lugar da versão, por baixo do botão Update, e a versão volta no fim.
static class PercentagemDownloadTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static void Set(object o, string nome, object? v) => typeof(MainWindow).GetField(nome, Inst)!.SetValue(o, v);
    static void Chama(object o, string nome, params object[] a) => typeof(MainWindow).GetMethod(nome, Inst)!.Invoke(o, a);

    public static void Run(Action<string, bool, string> check)
    {
        Exception? erro = null;
        var sta = new Thread(() => { try { NaJanela(check); } catch (Exception ex) { erro = ex.GetBaseException(); } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        check("Percentagem do download: os cenários da janela correram até ao fim", erro == null, erro?.ToString() ?? "");
    }

    static void NaJanela(Action<string, bool, string> check)
    {
        var w = TentarMaisTardeTests.JanelaComAvisos();
        var cinza = new SolidColorBrush(Colors.Gray);
        var versao = new TextBlock { Text = "v1.2.6", Foreground = cinza };
        Set(w, "VersionText", versao);
        var d = new UpdateDownload();
        Set(w, "_download", d);

        Chama(w, "ShowDownloadPercent", 12);
        check("Percentagem do download: sem download fica a versão", versao.Text == "v1.2.6", versao.Text);
        var fim = new TaskCompletionSource<string>();
        var run = d.Run(_ => fim.Task);
        Chama(w, "ShowDownloadPercent", 12);
        Chama(w, "ShowDownloadPercent", 43);
        check("Percentagem do download: com o download a correr vê-se quanto já veio", versao.Text == "43%" && versao.Foreground != cinza, versao.Text);
        fim.SetResult("x");
        run.Wait();
        Chama(w, "HideDownloadPercent");
        Chama(w, "ShowDownloadPercent", 99);
        check("Percentagem do download: no fim a versão volta como estava, e um aviso atrasado não a tira", versao.Text == "v1.2.6" && versao.Foreground == cinza, versao.Text);

        // Escrita como a app já escreve as outras percentagens de cada língua (o plano de dados do telemóvel)
        var antes = Loc.Lang;
        try
        {
            foreach (var lingua in Loc.Codes)
            {
                Loc.Init(lingua);
                var plano = Loc.F("Mobile data: {0} of {1} GB of your monthly plan used on this PC ({2}%).", 1, 2, 43);
                check($"Percentagem do download: escrita como as outras da app ({lingua})", plano.Contains("(" + Loc.F("{0}%", 43) + ")") && Loc.F("Downloading the update… {0}%", 43).EndsWith(" " + Loc.F("{0}%", 43)), $"{Loc.F("{0}%", 43)} | {plano}");
            }
        }
        finally { Loc.Init(antes); }

        Botao(check);
    }

    /// <summary>
    /// O botão Update da barra lateral, com o estilo da app, enquanto descarrega: o texto cabe em todas as línguas e lê-se. Medido depois de
    /// a app o pôr nesse estado, com a letra, o recheio e a opacidade que ficam mesmo no ecrã.
    /// </summary>
    static void Botao(Action<string, bool, string> check)
    {
        var tema = (ResourceDictionary)Application.LoadComponent(new Uri("/Pickroute;component/Theme.xaml", UriKind.Relative));
        SolidColorBrush Cor(string token) => (SolidColorBrush)tema[token];
        (MainWindow W, Button B, FrameworkElement Barra) Cena(double coluna)
        {
            var w = TentarMaisTardeTests.JanelaComAvisos();
            typeof(DependencyObject).GetProperty("CanModifyEffectiveValues", Inst)!.SetValue(w, true);
            Set(w, "_working", Activator.CreateInstance(typeof(MainWindow).GetField("_working", Inst)!.FieldType));
            // Como na barra lateral: a coluna (104 em quadros, 200 em lista) com a linha de 1 px à direita
            var b = new Button { Style = (Style)tema["RowPrimary"], Content = Loc.T("Update"), Padding = new(10, 0, 10, 0), Margin = new(0, 0, 0, 8), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
            var barra = new Border { Resources = tema, Background = Cor("Side"), BorderThickness = new(0, 0, 1, 0), Width = coluna, Child = b };
            TextBlock.SetFontFamily(barra, (FontFamily)tema["UiFont"]);
            Set(w, "UpdateBtn", b);
            Desenha(barra);
            return (w, b, barra);
        }
        void Desenha(FrameworkElement e) { e.Measure(new(e.Width, 200)); e.Arrange(new(0, 0, e.Width, 200)); e.UpdateLayout(); }
        // A largura que o botão pede sem limite nenhum
        double Pede(Button b) { DeNovo(b); b.Measure(new(double.PositiveInfinity, 200)); return b.DesiredSize.Width; }

        var antes = Loc.Lang;
        try
        {
            foreach (var lingua in Loc.Codes)
            {
                Loc.Init(lingua);
                foreach (var coluna in new double[] { 104, 200 })
                {
                    var (w, b, barra) = Cena(coluna);
                    var parado = Pede(b);
                    Desenha(barra);
                    Chama(w, "Busy", b, "Updating…");
                    Chama(w, "HoldUpdateButton", true);
                    var pede = Pede(b);
                    // 2 px livres de cada lado, para o botão não tocar nas bordas da barra
                    check($"Botão Update: \"{b.Content}\" cabe inteiro na barra de {coluna} px ({lingua})", (string)b.Content == Loc.T("Updating…") && pede <= coluna - 1 - 4 && parado <= coluna - 1 - 4, $"parado {parado:0.0}, a descarregar {pede:0.0}");
                }
            }
        }
        finally { Loc.Init(antes); }

        var (janela, botao, lado) = Cena(104);
        var (texto, fundo) = (botao.Foreground, botao.Background);
        // O contraste (WCAG) do texto contra o fundo do botão, com as opacidades por que os dois passam até à barra
        double Contraste()
        {
            Desenha(lado);
            var letra = Dentro<TextBlock>(botao);
            var opaco = 1.0;
            for (DependencyObject o = letra; o != lado; o = VisualTreeHelper.GetParent(o)) opaco *= ((UIElement)o).Opacity;
            var caixa = (Border)Dentro<ContentPresenter>(botao).Parent;
            Color Sobre(Color c) { var (a, s) = (opaco * c.A / 255, Cor("Side").Color); byte M(byte x, byte y) => (byte)Math.Round(x * a + y * (1 - a)); return Color.FromRgb(M(c.R, s.R), M(c.G, s.G), M(c.B, s.B)); }
            var (l1, l2) = (Luz(Sobre(((SolidColorBrush)letra.Foreground).Color)), Luz(Sobre(((SolidColorBrush)caixa.Background).Color)));
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }
        var ocupado = (IDisposable)typeof(MainWindow).GetMethod("Busy", Inst)!.Invoke(janela, [botao, "Updating…"])!;
        Chama(janela, "HoldUpdateButton", true);
        var c = Contraste();
        check("Botão Update: \"Updating…\" lê-se (4,5:1 no mínimo contra o fundo do botão) e não aceita cliques", c >= 4.5 && !botao.IsHitTestVisible, $"{c:0.00}:1");
        Chama(janela, "FreeUpdateButton");
        ocupado.Dispose();
        Desenha(lado);
        check("Botão Update: no fim volta como estava", (string)botao.Content == "Update" && botao is { IsEnabled: true, IsHitTestVisible: true, Opacity: 1 } && botao.Foreground == texto && botao.Background == fundo, $"{botao.Foreground} {botao.Background} {botao.Opacity}");
        // Carregado no da faixa: o da barra lateral não diz nada e fica desligado, como os outros botões
        Chama(janela, "HoldUpdateButton", false);
        check("Botão Update: quando se carrega no da faixa, o da barra fica desligado como qualquer outro", !botao.IsEnabled && Contraste() < 4.5, $"{Contraste():0.00}:1");
    }

    /// <summary>Sem ecrã ninguém pede outra medida quando o texto muda: sem isto media-se o texto de antes.</summary>
    static void DeNovo(DependencyObject o)
    {
        (o as UIElement)?.InvalidateMeasure();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) DeNovo(VisualTreeHelper.GetChild(o, i));
    }

    static T Dentro<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var f = VisualTreeHelper.GetChild(o, i);
            if ((f as T ?? Dentro<T>(f)) is { } achado) return achado;
        }
        return null!;
    }

    static double Luz(Color c)
    {
        double L(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }
}
