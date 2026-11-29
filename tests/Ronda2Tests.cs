using System.IO;
using SRT;
using SRT.Core;

// O aviso vermelho sem proteção, o nome do botão com o rejoin, Show/Hide hidden, nomes do Steam com caracteres invisíveis, frases
// do Log que assumiam a proteção ligada e o 429 das estatísticas. Cada um falhava antes da correção.
static class Ronda2Tests
{
    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

        // Use the app with protection off: um aviso vermelho fixo no topo e no Status
        check("Sem proteção: com a opção ligada, o topo fica vermelho", MainWindow.OffHeroKind(true) == "bad" && MainWindow.OffHeroTitle(true) == "Home IP: servers see it", "");
        check("Sem proteção: sem a opção, Protection off a cinzento como antes", MainWindow.OffHeroKind(false) == "idle" && MainWindow.OffHeroTitle(false) == "Protection off", "");
        var prot = Src("Views", "MainWindow.Protection.cs");
        check("Sem proteção: o Status usa o título e a cor da opção", prot.Contains("SetHero(OffHeroKind(_s.UseWithProtectionOff), OffHeroTitle(_s.UseWithProtectionOff),"), "");
        check("Sem proteção: mudar a opção atualiza logo o topo", Src("Views", "MainWindow.Settings.cs").Contains("UpdateQuickInfo();\n        UpdateStatusUi();   // the red \"Home IP\""), "");

        // O nome do botão diz cada passo, também o rejoin
        check("Nome do botão: New IP + conta + rejoin", MainWindow.QuickName(true, "atlas", true) == ("New IP + ", " + rejoin"), "");
        check("Nome do botão: Log in + rejoin (proteção desligada com a opção)", MainWindow.QuickName(false, "Acc2", true) == ("Log in to ", " + rejoin"), "");
        check("Nome do botão: sem rejoin, o nome fica como era", MainWindow.QuickName(true, "atlas", false) == ("New IP + ", "") && MainWindow.QuickName(false, "Acc2", false) == ("Log in to ", ""), "");
        check("Nome do botão: só o rejoin chama-se Rejoin", MainWindow.QuickName(false, null, true) == ("Rejoin", ""), "");
        check("Nome do botão: só o IP com rejoin", MainWindow.QuickName(true, null, true) == ("New IP", " + rejoin"), "");
        var acc = Src("Views", "MainWindow.Accounts.cs");
        check("Nome do botão: o rejoin só entra no nome com um último servidor na lista", acc.Contains("var rejoin = c.Rejoin && _s.LastServer != null && _servers.Any(x => x.Key == _s.LastServer);"), "");
        check("Nome do botão: o topo e Accounts mostram o fim do nome", acc.Contains("SideQuickTail.Text = tail;") && acc.Contains("+ tail;"), "");
        var servers = Src("Views", "MainWindow.Servers.cs");
        check("Nome do botão: o nome atualiza quando o último servidor muda ou sai da lista",
            servers.Contains("UpdateRejoinBtn();\n        UpdateQuickInfo();") && servers.Contains("UpdateQuickInfo();   // the last server may be gone"), "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        check("Nome do botão: o Log não diz que só muda a conta quando também volta ao servidor", !kick.Contains("only the account changes") && !kick.Contains("Switching the account only"), "");

        // Show hidden alterna com Hide hidden
        check("Contas escondidas: Show hidden e Hide hidden", MainWindow.HiddenBtnText(false) == "Show hidden" && MainWindow.HiddenBtnText(true) == "Hide hidden", "");
        check("Contas escondidas: o botão alterna, não devolve as contas para sempre", acc.Contains("_showHidden = !_showHidden && _accHidden > 0;") && !acc.Contains("void UnhideAll_Click"), "");
        var meta = new Dictionary<string, AccountMeta> { ["1"] = new AccountMeta(), ["2"] = new AccountMeta { Hidden = true } };
        var locals = new[] { new LocalAccount("1", "a", "A", false, 0), new LocalAccount("2", "b", "B", false, 0) };
        var hiddenItems = new List<AccountItem>();
        var items = MainWindow.AccountItems(locals, meta, null, false, out var hidden, hiddenItems);
        check("Contas escondidas: as escondidas ficam à parte (fora da rotação, de Configs e de Profiles)", items.Count == 1 && hidden == 1 && hiddenItems.Count == 1 && hiddenItems[0].SteamId == "2", "");
        check("Contas escondidas: uma escondida mostra-se a meio tom e o menu devolve-a", hiddenItems[0].ListOpacity < 1 && hiddenItems[0].HideMenuText == "Show in list" && items[0].HideMenuText == "Hide from list" && items[0].ListOpacity == 1, "");
        check("Contas escondidas: a lista junta as escondidas só com Show hidden", acc.Contains("IEnumerable<AccountItem> list = _showHidden ? _accounts.Concat(_accHiddenItems) : _accounts;"), "");
        check("Contas escondidas: uma escondida à vista não aparece In rotation", !hiddenItems[0].InRotation && hiddenItems[0].QuickTip.StartsWith("Hidden:") && items[0].InRotation, "");
        check("Contas escondidas: na largura mínima os filtros de Accounts passam a duas linhas (o Refresh e o Show hidden ficavam fora)",
            // Refresh e Show hidden encostados à direita da DockPanel, os filtros numa WrapPanel na cápsula, que é o
            // último filho e fica com o resto; o "8 of 8" passou para debaixo do título
            System.Text.RegularExpressions.Regex.IsMatch(Src("MainWindow.xaml"),
                @"<DockPanel Grid\.Row=""1""[^>]*LastChildFill=""True"">[\s\S]*?<StackPanel DockPanel\.Dock=""Right""[\s\S]*?x:Name=""AccRefreshBtn""[\s\S]*?x:Name=""AccUnhideBtn""[\s\S]*?</StackPanel>\s*<Border[^>]*>\s*<WrapPanel Orientation=""Horizontal"">\s*<RadioButton x:Name=""FAll""")
            && Src("MainWindow.xaml").Contains("<TextBlock x:Name=\"AccCount\"/>"), "");
        check("Contas escondidas: as escondidas à vista não contam no \"7 of 7\"", acc.Contains("Loc.F(\"{0} of {1}\", _accShown.Count(a => !a.Meta.Hidden), _accounts.Count)"), "");
        var xaml = Src("MainWindow.xaml");
        check("Contas escondidas: o menu e o cartão seguem a conta escondida", xaml.Contains("Header=\"{Binding HideMenuText}\"") && xaml.Contains("Opacity=\"{Binding ListOpacity}\""), "");

        // Nomes do Steam com caracteres invisíveis (tags Unicode, isoladores de direção)
        var raw = "\U000E0073⁧⁧ atlas";
        check("Nomes do Steam: o nome do Steam sai sem caracteres invisíveis", Steam.ShownName(raw) == "atlas", Steam.ShownName(raw) ?? "null");
        check("Nomes do Steam: o zero-width joiner dos emoji fica", Steam.Visible("a‍b") == "a‍b", "");
        check("Nomes do Steam: um nome só de invisíveis não se mostra", Steam.ShownName("⁧​") == null, "");
        check("Nomes do Steam: um nome normal fica igual", Steam.ShownName("Acc2") == "Acc2" && Steam.ShownName("José ★") == "José ★", "");

        // Frases do Log que assumiam a proteção ligada
        check("Log: Wi-Fi do telemóvel com a proteção ligada bloqueia", MainWindow.PhoneWifiOnText("casa", true, false).EndsWith("Servers and CS2 blocked until it's off."), "");
        check("Log: Wi-Fi do telemóvel com a proteção desligada não diz blocked", MainWindow.PhoneWifiOnText(null, false, false) is string t && !t.Contains("blocked") && t.Contains("before you turn on protection"), "");
        check("Log: em No phone o Wi-Fi do telemóvel não vai ao Log", MainWindow.PhoneWifiOnText("casa", true, true) == null, "");
        check("Log: o CS2 só passa pelo telemóvel com a proteção ligada", prot.Contains("if (_s.GameMode && !_s.NoPhone && _protOn) Log.Info("), "");

        // 429 das estatísticas: o servidor diz "ainda não" (a app aberta duas vezes em 10 minutos); não é um aviso no Log
        check("Estatísticas: 429 é \"ainda não\", outros códigos continuam a avisar", Telemetry.NotYet(429) && !Telemetry.NotYet(500) && !Telemetry.NotYet(403), "");
        check("Estatísticas: um 429 não escreve Warn no Log", Src("Core", "Telemetry.cs").Contains("if (!NotYet((int)resp.StatusCode)) NotSent(url,"), "");
    }
}
