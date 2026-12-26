using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// O caminho de um jogador novo (7 dez.): a visita começa pelo que serve sem telemóvel (Regions, Accounts) e acaba no bloco do
// telemóvel (Status, Change IP, Automations, Phone setup); uma página desligada não tem paragem; no instalador, "Pick one to go on"
// sai quando se escolhe uma resposta; em alemão "Show me around" deixa de prometer "tudo".
static class TourPrimeiroCaminhoTests
{
    static string Repo => SecurityTests.Repo();

    public static void Run(Action<string, bool, string> check)
    {
        Ordem(check);
        Paginas(check);
        Instalador(check);
        Textos(check);
    }

    static void Ordem(Action<string, bool, string> check)
    {
        var order = string.Join(",", Texts.Tour.Select(s => s.Title));
        check("Tour 7 dez.: Regions e Accounts primeiro, o bloco do telemóvel no fim, a acabar no Phone setup",
            order == "Regions,Accounts,Connection,Change IP,Automations,Phone setup", order);
        var tip = Texts.TourAgainTip;
        var at = Texts.Tour.Select(s => tip.IndexOf(s.Title, StringComparison.Ordinal)).ToList();
        check("Tour 7 dez.: a dica do Show the tour again diz as paragens pela ordem da visita",
            at.All(i => i >= 0) && at.Zip(at.Skip(1)).All(p => p.First < p.Second), tip);
        check("Tour 7 dez.: o primeiro passo não tem Back e o último abre o Phone setup",
            !MainWindow.TourViewAt(0).Back && MainWindow.TourViewAt(Texts.Tour.Length - 1).Next == Texts.TourOpenSetup, "");
    }

    static void Paginas(Action<string, bool, string> check)
    {
        int Of(string title) => Array.FindIndex(Texts.Tour, s => s.Title == title);
        var all = Setup.PartsOf(SetupProfile.Everything);
        check("Tour 7 dez.: com tudo ligado, as 6 paragens", MainWindow.TourStops(all).Length == Texts.Tour.Length, string.Join(",", MainWindow.TourStops(all)));
        check("Tour 7 dez.: a página de cada paragem (barra lateral: a sua; o resto: Connection)",
            MainWindow.TourPage(Texts.Tour[Of("Regions")]) == "Regions" && MainWindow.TourPage(Texts.Tour[Of("Accounts")]) == "Accounts"
            && MainWindow.TourPage(Texts.Tour[Of("Connection")]) == "Connection" && MainWindow.TourPage(Texts.Tour[Of("Phone setup")]) == "Connection",
            string.Join(",", Texts.Tour.Select(MainWindow.TourPage)));
        var noAcc = MainWindow.TourStops(all.With(AppPart.Accounts, false));
        check("Tour 7 dez.: Accounts desligado não tem paragem (o anel caía no Status com o texto das contas)",
            !noAcc.Contains(Of("Accounts")) && noAcc.Length == Texts.Tour.Length - 1, string.Join(",", noAcc));
        var v = MainWindow.TourViewAt(Of("Connection"), noAcc);
        check("Tour 7 dez.: a contagem é a do sítio entre as paragens mostradas", v.Count == Texts.TourCount(2, noAcc.Length) && v.Back, v.Count);
        var noPhone = MainWindow.TourStops(all.With(AppPart.Phone, false));
        check("Tour 7 dez.: sem a Connection, nem Status, nem Change IP, nem Phone setup",
            !noPhone.Contains(Of("Connection")) && !noPhone.Contains(Of("Change IP")) && !noPhone.Contains(Of("Phone setup")) && noPhone.Contains(Of("Regions")),
            string.Join(",", noPhone));
        var end = MainWindow.TourViewAt(noPhone[^1], noPhone);
        check("Tour 7 dez.: sem a Connection a visita acaba com Done e não abre o Phone setup",
            end.Hint && end.Next == Texts.TourDone && end.Skip == Texts.TourLater, end.Next);
        var src = File.ReadAllText(Path.Combine(Repo, "src", "Views", "MainWindow.Tour.cs"));
        check("Tour 7 dez.: abre na primeira paragem mostrada e anda só pelas mostradas (Next, Back, setas)",
            src.Contains("_tourStops = TourStops(_s.Parts);") && src.Contains("ShowTourStop(_tourStops[0]);") && src.Contains("TourStep(1) is var next and >= 0")
            && src.Contains("TourStep(-1) is var back and >= 0") && !src.Contains("_tourAt + 1") && !src.Contains("_tourAt - 1"), "");
    }

    static void Instalador(Action<string, bool, string> check)
    {
        string err = null;
        bool before = false, after = false, next = false;
        var th = new Thread(() =>
        {
            try
            {
                var w = new SetupWindow(Path.Combine(Path.GetTempPath(), "Downloads"), new[] { Installer.Target }, _ => Task.FromResult<string>(null));
                w.AutoUpdates = false;   // a outra pergunta do passo já respondida (a dela está em AtualizacaoAutomaticaTests.cs)
                w.Go(SetupWindow.Step.Options);
                var all = Walk(w).ToList();
                var pick = all.OfType<TextBlock>().First(t => t.Text.StartsWith("Pick one to go on. Settings > Privacy", StringComparison.Ordinal));
                before = pick.Visibility == Visibility.Visible;
                var dont = all.OfType<RadioButton>().First(r => r.GroupName == "stats" && Walk(r).OfType<TextBlock>().Any(t => t.Text == "Don't send usage stats"));
                dont.IsChecked = true;
                after = pick.Visibility == Visibility.Collapsed;
                next = w.NextEnabled && w.Stats == false;
                w.Close();
            }
            catch (Exception ex) { err = ex.ToString(); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Instalador 7 dez.: \"Pick one to go on\" está lá até escolher e sai quando se escolhe, com Next livre", err == null && before && after && next, err ?? $"{before} {after} {next}");
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject d)
    {
        yield return d;
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            foreach (var x in Walk(c)) yield return x;
    }

    static void Textos(Action<string, bool, string> check)
    {
        var de = File.ReadAllText(Path.Combine(Repo, "src", "Lang", "de.json"));
        check("Tour 7 dez.: em alemão a porta da visita diz o que é (Kurze Tour), não \"Zeige mir alles\"",
            de.Contains("\"Show me around\": \"Kurze Tour\"") && !de.Contains("Zeige mir alles"), "");
        foreach (var code in LocTests.Translated)
        {
            var json = File.ReadAllText(Path.Combine(Repo, "src", "Lang", code + ".json"));
            check($"Tour 7 dez.: {code} tem a dica nova do Show the tour again e não a velha",
                json.Contains("\"" + Texts.TourAgainTip + "\": \"") && !json.Contains("first start: Status, Change IP, Regions"), "");
        }
    }
}
