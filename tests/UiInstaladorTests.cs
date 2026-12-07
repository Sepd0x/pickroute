using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// Polimento do instalador (Views/SetupWindow.cs): a linha Custom sempre lá, a mesma altura nos passos 1 a 4, See the full list com
// cara de link, a contagem dos módulos escolhidos, "modules" como na app e o aviso das estatísticas em blocos com títulos, palavra
// por palavra.
static class UiInstaladorTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static IEnumerable<DependencyObject> Walk(DependencyObject d)
    {
        yield return d;
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            foreach (var x in Walk(c)) yield return x;
    }

    public static void Run(Action<string, bool, string> check)
    {
        var src = Read("src", "Views", "SetupWindow.cs");

        // A15: a linha Custom fica sempre na lista (cinzenta com um perfil escolhido), para as caixas não descerem debaixo do rato
        check("Instalador: Custom só está ativo quando as caixas não batem com nenhum perfil",
            !SetupWindow.CustomOn(Setup.PartsOf(SetupProfile.Player)) && !SetupWindow.CustomOn(Setup.PartsOf(SetupProfile.Everything))
            && SetupWindow.CustomOn(new Parts(true, false, true, false, false)), "");
        check("Instalador: a linha Custom nunca se esconde (o espaço fica reservado)",
            !src.Contains("_custom.Visibility") && src.Contains("_custom.IsEnabled = CustomOn(Parts);"), "");

        // A16: passos 1 a 4 com a mesma altura; só a cópia e o fim encolhem; num ecrã pequeno manda a altura útil
        var big = 1040.0;
        check("Instalador: os passos 1 a 4 têm a mesma altura e a cópia fica só com o que precisa",
            new[] { SetupWindow.Step.Language, SetupWindow.Step.Parts, SetupWindow.Step.Options, SetupWindow.Step.Where }
                .All(s => SetupWindow.StepHeight(s, big) == SetupWindow.StepBody)
            && double.IsNaN(SetupWindow.StepHeight(SetupWindow.Step.Install, big)), "");
        check("Instalador: num ecrã pequeno a altura fixa não passa da altura útil (o passo rola, os botões à vista)",
            SetupWindow.StepHeight(SetupWindow.Step.Options, 600) == SetupWindow.BodyRoom(600) && SetupWindow.BodyRoom(600) < SetupWindow.StepBody, "");
        check("Instalador: cada passo põe a altura fixa na caixa que rola",
            src.Contains("_scroll.Height = StepHeight(s, SystemParameters.WorkArea.Height);"), "");

        // A17: See the full list na cor de destaque, como os outros links de um passo (+ Add a condition)
        check("Instalador: See the full list é um LinkBtn na cor Accent",
            src.Contains("more.SetResourceReference(StyleProperty, \"LinkBtn\");") && src.Contains("more.SetResourceReference(ForegroundProperty, \"Accent\");"), "");

        // A18: a contagem real dos módulos e a nota em duas linhas
        check("Instalador: Customize modules diz quantos estão escolhidos",
            SetupWindow.CustomizeTitle(Setup.PartsOf(SetupProfile.Player)) == "Customize modules · 6 of 9 selected"
            && SetupWindow.CustomizeTitle(Setup.PartsOf(SetupProfile.Everything)) == "Customize modules · 9 of 9 selected",
            SetupWindow.CustomizeTitle(Setup.PartsOf(SetupProfile.Player)));
        check("Instalador: a nota de baixo em duas linhas, o que fica sempre e onde se muda",
            SetupWindow.PartsNote() == "Always included: Regions, Network test, Automations, Log and Settings.\nChange this anytime in Settings > Modules.", "");

        // A35: o instalador diz modules, como a app
        check("Instalador: modules em vez de features",
            SetupWindow.StepTitle(SetupWindow.Step.Parts) == "Choose your modules"
            && SetupWindow.Summary(Setup.PartsOf(SetupProfile.Player), true, false, null, true)[0] == "Modules: CS2 player"
            && SetupWindow.ProfileRows().All(r => !r.Sub.Contains("feature")) && SetupWindow.PartRows.All(r => !r.Sub.Contains("feature"))
            && !src.Contains("\"Choose your features\"") && !src.Contains("\"Customize features\"") && !src.Contains("feature selection"), "");
        check("Instalador: Achievements diz unlock or lock, como a página",
            SetupWindow.PartRows.First(r => r.Part == AppPart.Achievements).Sub == "Unlock or lock Steam achievements. Use at your own risk.", "");

        // B9: o aviso em blocos com títulos, sem uma palavra a mais nem a menos
        var blocks = SetupWindow.StatsBlocks();
        check("Instalador: o aviso das estatísticas em 4 blocos, três com título",
            blocks.Count == 4 && blocks[0].Title == null && blocks.Skip(1).All(b => !string.IsNullOrEmpty(b.Title)), string.Join(" | ", blocks.Select(b => b.Title)));
        check("Instalador: os blocos juntos são o aviso, palavra por palavra e pela mesma ordem",
            blocks[0].Text + "\n\n" + blocks[1].Text + "\n" + blocks[2].Text + "\n\n" + blocks[3].Text == Telemetry.NoticeShort, "");

        // A janela a sério, numa thread STA sem a mostrar
        Exception err = null;
        var results = new List<(string, bool, string)>();
        var th = new Thread(() =>
        {
            try
            {
                var w = new SetupWindow(Path.GetTempPath(), new[] { Installer.Target }, _ => Task.FromResult<string>(null));
                w.Go(SetupWindow.Step.Parts);
                var custom = Walk(w).OfType<RadioButton>().Where(r => r.GroupName == "profile").Last();
                var t = w.Texts();
                results.Add(("Instalador (janela): com o perfil de origem Custom está lá, cinzento e por escolher, e a contagem diz 6 of 9",
                    custom.Visibility == Visibility.Visible && !custom.IsEnabled && custom.IsChecked != true && t.Contains("Customize modules · 6 of 9 selected"), string.Join(" | ", t)));
                var configs = Walk(w).OfType<CheckBox>().First(c => c.Tag is AppPart.Configs);
                configs.IsChecked = false;
                configs.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                t = w.Texts();
                results.Add(("Instalador (janela): tirar uma caixa liga e escolhe Custom e a contagem desce para 5 of 9",
                    custom.IsEnabled && custom.IsChecked == true && custom.Visibility == Visibility.Visible && t.Contains("Customize modules · 5 of 9 selected"), string.Join(" | ", t)));
                w.Parts = Setup.PartsOf(Setup.Default);
                w.Go(SetupWindow.Step.Options);
                t = w.Texts();
                results.Add(("Instalador (janela): o passo 3 mostra os títulos e os blocos do aviso",
                    blocks.All(b => t.Contains(b.Text) && (b.Title == null || t.Contains(b.Title))), ""));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Instalador (janela): os passos constroem-se sem erro", err == null, err?.ToString() ?? "");
        foreach (var (n, ok, d) in results) check(n, ok, d);
    }
}
