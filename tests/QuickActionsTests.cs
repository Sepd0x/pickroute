using System.IO;
using SRT;
using SRT.Core;

// Quick actions: os três comandos com nome fixo, o menu da pílula de cima com a linha dos passos, o passo de fora riscado com o porquê,
// e o botão nunca diz "Log in to" (lia-se como entrar na Steam).
static class QuickActionsTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var acc = Src("Views", "MainWindow.Accounts.cs");
        var qa = Src("Views", "MainWindow.QuickActions.cs");
        var kick = Src("Views", "MainWindow.Kick.cs");

        // A pílula: o nome, a conta em destaque e a seta do menu com as três ações
        check("Quick actions: a pílula de cima tem a seta do menu", xaml.Contains("x:Name=\"QuickMenuBtn\"") && xaml.Contains("x:Name=\"QuickMenu\""), "");
        foreach (var n in new[] { "QaNext", "QaRejoin", "QaChange" })
            check($"Quick actions: o menu tem {n} com o nome, a linha dos passos e a tecla",
                xaml.Contains($"x:Name=\"{n}\"") && xaml.Contains($"x:Name=\"{n}Name\"") && xaml.Contains($"x:Name=\"{n}Steps\"") && xaml.Contains($"x:Name=\"{n}Key\""), "");
        check("Quick actions: os nomes do menu são os fixos", xaml.Contains("Text=\"Next account\"") && xaml.Contains("Text=\"Change IP &amp; rejoin\"") && xaml.Contains("x:Name=\"QaChangeName\" Style=\"{StaticResource QuickName}\" Text=\"Change IP\""), "");
        check("Quick actions: no fim, os passos e as teclas", xaml.Contains("Content=\"Steps of Next account…\"") && xaml.Contains("Content=\"Keys: Settings > Hotkeys and sounds\""), "");

        check("Quick actions: \"no key\" mais apagado do que uma tecla posta", qa.Contains("k.Foreground = k.Text == Loc.T(\"no key\") ? Ui.Faint : Ui.Text;"), "");

        // Nunca "Log in to" no botão (ponto dos utilizadores simulados: parecia entrar na Steam)
        check("Quick actions: o nome nunca é Log in to", !acc.Contains("\"Log in to \"") && !qa.Contains("\"Log in to") && !acc.Contains("QuickName("), "");
        check("Quick actions: o nome do comando é sempre Next account", acc.Contains("_quickName = Loc.T(\"Next account\");"), "");

        // A ação principal
        var all = new Parts(Phone: true, Accounts: true, Configs: true, Profiles: true);
        check("Quick actions: com 2 contas a principal é Next account", MainWindow.QuickMain(2, true, all) == MainWindow.QuickAction.Next, "");
        check("Quick actions: com menos de 2 contas é Change IP & rejoin", MainWindow.QuickMain(1, true, all) == MainWindow.QuickAction.Rejoin, "");
        check("Quick actions: sem o passo da conta é Change IP & rejoin", MainWindow.QuickMain(5, false, all) == MainWindow.QuickAction.Rejoin, "");
        check("Quick actions: sem telemóvel nem contas, nenhuma", MainWindow.QuickMain(1, true, all with { Phone = false }) == MainWindow.QuickAction.None, "");

        // A linha dos passos: o que corre mesmo; o passo de fora riscado, com o porquê
        var iphone = MainWindow.NextLine(true, "iPhone", true, "atlas", 4, true, true);
        check("Passo de fora: o new IP riscado e o porquê em âmbar",
            iphone.Steps[0] is { Text: "new IP", Struck: true } && !iphone.Steps.Skip(1).Any(s => s.Struck) && iphone.Warn == "new IP off: iPhone" && !iphone.Blocked, iphone.Plain);
        var noServer = MainWindow.NextLine(true, null, true, "atlas", 4, true, false);
        check("Sem servidor: a linha não promete o rejoin e diz porquê", noServer.Plain == "new IP › log in to atlas · no server to rejoin", noServer.Plain);
        var one = MainWindow.NextLine(true, null, true, null, 1, true, true);
        check("Com uma conta: a ação inteira não corre e diz o que falta", one.Blocked && one.Warn == "Needs 2 accounts" && one.Tail == "add one on Accounts" && one.Steps.Count == 0, one.Plain);
        check("Sem passos ligados: diz onde se escolhem", MainWindow.NextLine(false, null, false, null, 4, false, false).Blocked, "");

        check("Change IP & rejoin: new IP › rejoin, mesma conta", MainWindow.RejoinLine(false, true, true, null).Plain == "new IP › rejoin last server, same account", "");
        var homeRejoin = MainWindow.RejoinLine(false, true, true, "protection is off");
        check("Change IP & rejoin em casa: o IP riscado, o nome igual", homeRejoin.Steps[0].Struck && homeRejoin.Warn == "new IP off: protection is off" && MainWindow.RejoinName(false, false, true) == "Change IP & rejoin", homeRejoin.Plain);
        check("Change IP & rejoin sem servidor: precisa de um", MainWindow.RejoinLine(false, false, true, null) is { Blocked: true, Warn: "Needs a server" }, "");
        check("Change IP & rejoin sem telemóvel pronto: Phone setup, e o clique abre-o",
            MainWindow.RejoinLine(false, true, false, null) is { Blocked: true, Warn: "Needs Phone setup", Tail: "a click opens it" } && qa.Contains("await RunPhoneSetup(); return;"), "");
        check("Change IP: só o IP, ou o que falta", MainWindow.ChangeLine(false, true).Plain == "new IP only" && MainWindow.ChangeLine(false, false).Blocked && MainWindow.ChangeLine(true, true).Warn == "Off in no phone mode", "");

        // Se a troca de IP falhar, o rejoin não corre (o comando acaba antes)
        check("Change IP & rejoin: uma troca de IP que falha acaba o comando antes do rejoin",
            kick.Contains("else if (ip && !await ChangeIp(confirm: false)) return false;")
            && kick.IndexOf("else if (ip && !await ChangeIp(confirm: false)) return false;") < kick.IndexOf("return await Connect(s, openWith: steps.OpenWith);"), "");

        // A bandeja: os três, com os mesmos nomes
        var tray = MainWindow.TrayLayout("x", false, true, "atlas");
        check("Bandeja: Next account (atlas), Change IP & rejoin e Change IP",
            tray.Any(l => l.Key == "switch" && l.Text == "Next account (atlas)") && tray.Any(l => l.Key == "rejoin" && l.Text == "Change IP & rejoin") && tray.Any(l => l.Key == "changeip" && l.Text == "Change IP"), "");
        check("Bandeja: o Change IP & rejoin corre como a tecla (iPhone incluído)", Src("Views", "MainWindow.Tray.cs").Contains("case \"rejoin\": _ = RejoinFromHotkey(\"Tray\"); break;"), "");

        // Os textos novos nas 4 línguas
        foreach (var code in new[] { "pt-BR", "es", "ru", "tr" })
        {
            var t = Loc.Load(code);
            check($"Quick actions {code}: os textos da linha dos passos traduzidos",
                new[] { "Quick actions", "new IP", "new IP off: {0}", "rejoin last server", "Needs 2 accounts", "Needs Phone setup", "a click opens it", "Next account ({0})" }.All(t.ContainsKey), "");
        }
        check("Quick actions: o nome fixo em português", Loc.Load("pt-BR")["Quick actions"] == "Ações rápidas" && Loc.Load("ru")["Quick actions"] == "Быстрые действия", "");
    }
}
