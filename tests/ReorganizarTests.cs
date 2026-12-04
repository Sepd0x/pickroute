using System.IO;
using System.Text.RegularExpressions;
using SRT;

// Settings e páginas reorganizados sem tirar nada: cada opção muda de sítio mas continua lá.
static class ReorganizarTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    // the body of a Settings group, from its header to the next group
    static string Group(string xaml, string header)
    {
        var i = xaml.IndexOf($"Header=\"{header}\"");
        if (i < 0) return "";
        var j = xaml.IndexOf("<HeaderedContentControl Style=\"{StaticResource Group}\"", i + 1);
        return j < 0 ? xaml[i..] : xaml[i..j];
    }

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var set = Src("Views", "MainWindow.Settings.cs");

        // Steam through the phone says what goes through the phone, so it sits with the modes, not under Protection
        check("Reorganizar: Steam through the phone saiu do grupo Protection e está em Mobile data, uma só vez no Settings",
            !Group(xaml, "Protection").Contains("x:Name=\"SteamEgressBox\"") && Group(xaml, "Mobile data").Contains("x:Name=\"SteamEgressBox\"")
            && Regex.Matches(xaml, "x:Name=\"SteamEgressBox\"").Count == 1, "");
        var modeHome = xaml.IndexOf("x:Name=\"ModeHome\"");
        var conn = modeHome < 0 ? -1 : xaml.IndexOf("x:Name=\"SteamEgressConn\"", modeHome);
        check("Reorganizar: a Connection tem Steam through the phone por baixo dos modos",
            conn > modeHome && conn - modeHome < 2000 && xaml.Contains("Click=\"SteamEgressConn_Click\""), "");
        check("Reorganizar: as duas caixas do Steam são a mesma definição (ler, gravar e a da Connection empurra a do Settings)",
            set.Contains("SteamEgressBox.IsChecked = SteamEgressConn.IsChecked = _s.SteamOnEgress;")
            && set.Contains("SteamEgressConn.IsChecked = _s.SteamOnEgress;")
            && Regex.IsMatch(set, @"void SteamEgressConn_Click[\s\S]*?SteamEgressBox\.IsChecked = SteamEgressConn\.IsChecked == true;[\s\S]*?SettingChanged\(sender, e\);"), "");

        // Accounts: rows by themselves from 8 accounts; the button's pick stays; the "Many accounts?" offer is gone
        var acc = Src("Views", "MainWindow.Accounts.cs");
        check("Reorganizar: Accounts em linhas sozinhas a partir de 8 contas, cartões abaixo, enquanto ninguém escolheu",
            MainWindow.RowsFrom == 8 && MainWindow.ShowRows(8, null) && MainWindow.ShowRows(21, null) && !MainWindow.ShowRows(7, null) && !MainWindow.ShowRows(0, null), "");
        check("Reorganizar: a escolha do botão ganha sempre e fica guardada (cartões com 40 contas, linhas com 2)",
            !MainWindow.ShowRows(40, "cards") && MainWindow.ShowRows(2, "rows")
            && acc.Contains("_s.AccountsView = (sender as FrameworkElement)?.Tag as string ?? (ShowRows(_accounts.Count, _s.AccountsView) ? \"cards\" : \"rows\");")
            && Regex.IsMatch(acc, @"void AccView_Click[\s\S]*?SaveSettings\(\);"), "");
        check("Reorganizar: o aviso \"Many accounts?\" saiu (o modo sozinho faz o que ele propunha) e a vista segue o número de contas",
            !xaml.Contains("x:Name=\"AccRowsHint\"") && !xaml.Contains("Many accounts? Rows put each account on one line")
            && acc.Contains("if (_s.AccountsView == null) ApplyAccountView();"), "");
    }
}
