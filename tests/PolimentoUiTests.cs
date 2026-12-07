using System.IO;
using System.Text.RegularExpressions;
using SRT;

// Espaçamentos e alinhamentos: o título no mesmo sítio em todas as páginas, a pesquisa da barra de cima numa janela estreita, o
// Refresh da Regions a 200 %, as palavras no fim de uma linha, o título das cópias da Configs, os passos do instalador.
static class PolimentoUiTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");

        // 1. Crosshairs, Network test, Discord, Idle, Achievements e Steam cleanup tinham o título numa grelha de 32 px ao centro e a
        // linha de baixo a 4 px: o cabeçalho descia 3 e 7 px em relação às outras páginas. Agora como Servers: o título em cima, 3 px
        foreach (var title in new[] { "Crosshairs", "Network test", "Steam cleanup" })
            check($"Polimento: o título de {title} fora de uma grelha de 32 px (descia 3 px em relação às outras)",
                !Regex.IsMatch(xaml, $"<Grid MinHeight=\"32\">(?:(?!</Grid>)[\\s\\S])*?Text=\"{title}\" FontFamily"), "");
        foreach (var name in new[] { "XhSummary", "NtSummary", "CleanSummaryText" })
            check($"Polimento: a linha de baixo do título ({name}) a 3 px, como Servers", xaml.Contains($"x:Name=\"{name}\" Margin=\"0,3,0,0\""), "");
        // o botão da direita (28 px) não pode fazer a linha mais alta do que o título (26.4): -2 em cima e em baixo
        // Discord, Idle e Achievements: o mesmo, à parte (os cabeçalhos destas três mudam noutros trabalhos ao mesmo tempo)
        check("Polimento: nenhuma página com o título numa grelha de 32 px (Discord, Idle e Achievements também)", !xaml.Contains("<Grid MinHeight=\"32\">"), "");
        check("Polimento: Discord, Idle e Achievements com a linha de baixo a 3 px",
            Regex.IsMatch(xaml, "Margin=\"0,3,0,0\">\\s*<local:StatusMark x:Name=\"DcStateMark\"") && Regex.IsMatch(xaml, "<DockPanel Margin=\"0,3,0,0\">\\s*<Button x:Name=\"AchGameBtn\"")
            && xaml.Contains("x:Name=\"IdleSummary\" Margin=\"0,3,0,0\""), "");
        foreach (var name in new[] { "XhAddBtn", "CleanGoBtn", "NtHeadRight", "IdleStartBtn", "AchChangesBox" })
            check($"Polimento: {name} não aumenta a linha do título (margem -2 em cima e em baixo)",
                Regex.IsMatch(xaml, $"x:Name=\"{name}\"[^>]*Margin=\"0,-2\""), "");

        // 2. A pesquisa da barra de cima cede largura numa janela estreita, para o sino nunca ficar por baixo do estado
        check("Polimento: a pesquisa a 250 px quando cabe", MainWindow.SearchWidth(700, 150, 34) == 250, "");
        // três estados só (inteira, só a lupa, escondida ao lado da pílula): uma pesquisa cortada a "Sea…" parecia partida
        check("Polimento: na janela mínima (1020) a pesquisa passa a só a lupa em vez de ir para baixo do estado (nunca \"Sea…\")",
            MainWindow.SearchWidth(372, 150, 34) == MainWindow.SearchMin && MainWindow.SearchWidth(458, 150, 34) == 250
            && MainWindow.SearchWidth(457, 150, 34) == MainWindow.SearchMin && MainWindow.SearchWidth(372, 150, 34) < MainWindow.SearchKeyFrom, "");
        check("Polimento: nunca menos do que a lupa (28 px)", MainWindow.SearchWidth(100, 150, 34) == 28, "");
        var top = Src("Views", "MainWindow.TopBar.cs");
        check("Polimento: a largura da pesquisa segue a barra, o nome da página e o Pickroute / (SizeChanged nos três)",
            xaml.Contains("x:Name=\"TopBarLeft\"") && xaml.Contains("x:Name=\"CrumbApp\" Text=\"Pickroute\" Foreground=\"{StaticResource Muted}\" VerticalAlignment=\"Center\" SizeChanged=\"TopBar_SizeChanged\"")
            && xaml.Contains("x:Name=\"PageTitle\" Text=\"Connection\" FontWeight=\"SemiBold\" VerticalAlignment=\"Center\" SizeChanged=\"TopBar_SizeChanged\"")
            && top.Contains("SearchKey.Visibility = width < SearchKeyFrom"), "");

        // 3. Regions a 1080p e 200 %: a linha de cima é tão larga como a página, não como as três colunas (o mínimo da roda)
        check("Polimento: Regions mede a linha de cima pela página quando a roda a faz mais larga",
            MainWindow.HeaderRoom(844, 806) == 806 && MainWindow.HeaderRoom(1086, 1086) == 1086 && MainWindow.HeaderRoom(844, 0) == 844, "");
        var reg = Src("Views", "MainWindow.Regions.cs");
        check("Polimento: Regions dá à linha de cima a largura da página e volta a medir quando os botões mudam",
            reg.Contains("RegionsHead.Width = page;") && xaml.Contains("<Grid x:Name=\"RegionsHead\" Grid.ColumnSpan=\"3\" HorizontalAlignment=\"Left\"")
            && xaml.Contains("Click=\"RegionsTest_Click\" SizeChanged=\"RegionsHead_SizeChanged\"") && xaml.Contains("Click=\"RegionsRefresh_Click\" SizeChanged=\"RegionsHead_SizeChanged\""), "");

        // 4. Uma palavra no fim de uma linha com -8 px à direita; o último botão sem os 6 px do Btn
        check("Polimento: Clear screen (Log) acaba onde acabam os botões", xaml.Contains("Click=\"LogClear_Click\" Margin=\"0,14,-8,0\""), "");
        check("Polimento: Refresh (Steam cleanup) acaba na borda da zona", xaml.Contains("Height=\"24\" MinHeight=\"24\" Margin=\"4,0,-8,0\""), "");
        check("Polimento: as palavras da direita das Automations acabam dentro da linha, como os interruptores à esquerda",
            Regex.Matches(xaml, "Margin=\"4,0,-8,0\" Click=\"AutoEdit_Click\"").Count == 5
            && Regex.IsMatch(xaml, "<StackPanel DockPanel.Dock=\"Right\" Orientation=\"Horizontal\" VerticalAlignment=\"Center\" Margin=\"0,0,-8,0\">\\s+<Button Style=\"\\{StaticResource LinkBtn\\}\" Content=\"\\{Binding TestLabel\\}\""), "");
        check("Polimento: Copy the look of an account... (Profiles) sem a margem de 6 do Btn", xaml.Contains("Content=\"Copy the look of an account…\" Margin=\"0\""), "");

        // 5. Configs: Backups and snapshots começa na margem da página, a cor por baixo do rato fica com os 8 px de fora
        check("Polimento: o título das cópias da Configs na margem da página", xaml.Contains("CornerRadius=\"6\" Padding=\"8,0\" Margin=\"-8,0\""), "");

        // 7 e 8. Instalador: as caixas do passo 2 na linha do nome e a 12 px; os rádios e caixas por escolher com o aro RouteOff
        var setup = Src("Views", "SetupWindow.cs");
        check("Polimento: no passo 2 a caixa fica na linha do nome, a 12 px, como os rádios",
            setup.Contains("cb.FontSize = 12;") && setup.Contains("holder.VerticalAlignment = VerticalAlignment.Top;"), "");
        var theme = Src("Theme.xaml");
        check("Polimento: um rádio ou caixa por escolher tem o aro RouteOff (LineStrong mal se via)",
            !Regex.IsMatch(theme, "<Border x:Name=\"box\"[^>]*BorderBrush=\"\\{StaticResource LineStrong\\}\"")
            && Regex.Matches(theme, "<Border x:Name=\"box\" CornerRadius=\"[37]\" BorderBrush=\"\\{StaticResource RouteOff\\}\" BorderThickness=\"1.5\"").Count == 3, "");
    }
}
