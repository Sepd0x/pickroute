using System.IO;
using SRT;
using SRT.Core;

// Os textos fixos da UI: o que a proteção e o Leak test prometem, os nomes dos botões e páginas, as contas escondidas e os tooltips que mudam.
static class RevisaoHTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
        var xaml = Src("MainWindow.xaml");
        check("Textos da UI: as fontes leem-se", xaml.Length > 0, "");
        Protection(check, Src, xaml);
        Names(check, Src, xaml, repo);
        Accounts(check, Src, xaml);
        Toggles(check, Src, xaml);
    }

    static void Protection(Action<string, bool, string> check, Func<string[], string> src, string xaml)
    {
        string Src(params string[] p) => src(p);

        // Game only não promete que só entras nos teus servidores sem o CS2 lock
        check("Game only não diz 'You can only join those' sem falar do CS2 lock",
            !xaml.Contains("You can only join those.") && xaml.Contains("Other servers are blocked while Settings > Protection > CS2 only through the phone is on."), "");
        check("A opção do CS2 lock diz o que acontece desligada", xaml.Contains("Off: servers not on your Servers page can see your home IP."), "");
        var noLock = MainWindow.LeakResult(new List<string>(), lockCs2: false, weak: false, okText: "No leaks. Servers see 198.51.100.7.");
        check("Sem o CS2 lock o Leak test não diz No leaks", !noLock.Ok && !noLock.Text.Contains("No leaks") && noLock.Text.Contains("CS2 only through the phone is off"), noLock.Text);
        var fine = MainWindow.LeakResult(new List<string>(), lockCs2: true, weak: false, okText: "No leaks. Servers see 198.51.100.7.");
        check("Com o lock e nada a vermelho continua No leaks", fine.Ok && fine.Text == "No leaks. Servers see 198.51.100.7.", fine.Text);

        // Só as fugas falham o Leak test
        CheckItem C(string t) => new() { Title = t, Ok = false };
        check("Uma ligação fraca não é fuga", MainWindow.LeakFailures(new[] { C("Connection quality") }, wholePc: false).Count == 0, "");
        check("As regiões desligadas não são fuga", MainWindow.LeakFailures(new[] { C("Matchmaking regions") }, wholePc: true).Count == 0, "");
        check("Em Game only, Other apps a vermelho não é fuga", MainWindow.LeakFailures(new[] { C("Other apps") }, wholePc: false).Count == 0, "");
        check("Em Whole PC, Other apps a vermelho continua a falhar", MainWindow.LeakFailures(new[] { C("Other apps") }, wholePc: true).SequenceEqual(new[] { "Other apps" }), "");
        check("Uma fuga a sério continua a falhar", MainWindow.LeakFailures(new[] { C("Windows Firewall"), C("Connection quality"), new CheckItem { Title = "Phone connection", Ok = true } }, false).SequenceEqual(new[] { "Windows Firewall" }), "");
        var weak = MainWindow.LeakResult(new List<string>(), true, weak: true, okText: "No leaks. Servers see 198.51.100.7.");
        check("A ligação fraca vai numa frase à parte", weak.Ok && weak.Text == "No leaks. Servers see 198.51.100.7. The connection is weak: see Checks.", weak.Text);
        var red = MainWindow.LeakResult(new List<string> { "Windows Firewall" }, true, false, "No leaks.");
        check("Com uma fuga diz qual", !red.Ok && red.Text == "Warning: Windows Firewall. See Checks.", red.Text);
        var cs = Src("MainWindow.xaml.cs");
        check("Os títulos que o Leak test deixa de fora são os de Checks",
            cs.Contains("Title = Loc.T(\"Connection quality\")") && cs.Contains("Title = Loc.T(\"Other apps\")") && cs.Contains("Title = Loc.T(\"Matchmaking regions\")"), "");
        var prot = Src("Views", "MainWindow.Protection.cs");
        check("O Leak test usa as duas regras", prot.Contains("LeakFailures(_checks, _last?.EffectiveMode == \"all\")") && prot.Contains("LeakResult(bad, _s.LockCs2,")
            && !prot.Contains("var bad = _checks.Where(c => c.Ok == false)"), "");

        // O tooltip das estatísticas vem do aviso
        check("O tooltip das estatísticas não é uma lista à parte do aviso", !xaml.Contains("Sent: the app and Windows versions, your country as two letters, the mode") && xaml.Contains("x:Name=\"StatsLine\""), "");
        check("O tooltip vem do aviso", Src("Views", "MainWindow.Settings.cs").Contains("StatsLine.ToolTip = Loc.T(Telemetry.NoticeSent) + \" \" + Loc.T(\"Details in the README, under Telemetry.\");"), "");
        check("O aviso continua igual, com a mesma frase Sent", Telemetry.NoticeShort.Contains(".\n\n" + Telemetry.NoticeSent + "\nNever sent:") && Telemetry.NoticeSent.StartsWith("Sent: a random ID"), "");
    }

    static void Names(Action<string, bool, string> check, Func<string[], string> src, string xaml, string repo)
    {
        string Src(params string[] p) => src(p);

        // Nomes que não existem ou que dizem outra coisa
        check("Sem 'under Steps'", !xaml.Contains("under Steps") && xaml.Contains("The steps ticked in this group, in order."), "");
        check("O rejoin só muda o IP quando pode", xaml.Contains("it changes the IP when it can and rejoins"), "");
        check("Sem o nome antigo Remove everything nos textos", !xaml.Contains("Remove everything") && xaml.Contains("Turning this off or Settings > Remove the app deletes the task.")   /* sem --restore */, "");
        check("Sem 'Wait for a slot on the Servers page'", !Src("Views", "MainWindow.Kick.cs").Contains("Wait for a slot on the Servers page"), "");
        check("O atalho do rejoin funciona em qualquer lado", !xaml.Contains("Works while CS2 is in front") && xaml.Contains("Works anywhere, also in game."), "");

        // O Show da chave aponta para Settings > Privacy
        check("O Show da chave aponta para Settings > Privacy", MainWindow.ApiKeyShowTip(hide: true, optOn: true, show: false) == "Hide usernames is on (Settings > Privacy): the key stays hidden.", "");
        check("Só com o OBS aberto diz isso", MainWindow.ApiKeyShowTip(true, false, false) == "OBS or Streamlabs is open (Settings > Privacy): the key stays hidden.", "");
        check("Sem esconder fica o Show e o Hide", MainWindow.ApiKeyShowTip(false, false, true) == "Hides the key" && MainWindow.ApiKeyShowTip(false, true, false) == "Shows the key", "");
        check("O (Accounts) saiu", !Src("Views", "MainWindow.Settings.cs").Contains("(Accounts): the key stays hidden"), "");

        // A opção dos jogadores seguidos pergunta sempre
        check("O nome da opção não promete entrar sozinho", !xaml.Contains("Join automatically when a followed player moves") && xaml.Contains("Ask to join when a followed player moves"), "");
        check("O FEATURES diz o mesmo", !File.ReadAllText(Path.Combine(repo, "docs", "FEATURES.md")).Contains("Joining them automatically"), "");

        // Os nomes do ecrã, iguais em todo o lado
        foreach (var (f, t) in new[] { ("MainWindow.xaml", "Allow all on Regions"), ("Views/MainWindow.Settings.cs", "Allow all on Regions"), ("MainWindow.xaml.cs", "(Allow all)."),
                     ("MainWindow.xaml", "same network"), ("Views/MainWindow.Kick.cs", "of the same network"), ("Views/MainWindow.Servers.cs", "on the same network as"),
                     ("Views/MainWindow.Servers.cs", "Networks usually share"), ("Views/MainWindow.Accounts.cs", "this server's network"), ("MainWindow.xaml", "Colour:") })
            check($"Sem \"{t}\" em {f}", !Src(f.Split('/')).Contains(t), "");
        check("O Allow all tem o nome do botão", xaml.Contains("Regions > Allow all (block off) lifts them") && Src("Views", "MainWindow.Settings.cs").Contains("(Regions > Allow all (block off) lifts them)"), "");
        check("O mesmo IP sugere o modo avião só quando ajuda", MainWindow.SameIpToast(airplane: false, hotspot: false).Contains("Try Airplane mode in Settings > Change IP > Method"), MainWindow.SameIpToast(false, false));
        check("Já em modo avião, ou no hotspot, não o sugere", !MainWindow.SameIpToast(true, false).Contains("irplane") && !MainWindow.SameIpToast(false, true).Contains("irplane"), MainWindow.SameIpToast(true, false));
        check("O toast do mesmo IP usa a regra", Src("Views", "MainWindow.Phone.cs").Contains("Toast(SameIpToast(method == Adb.Method.Airplane, hotspot), false);"), "");

        // Frases pequenas que dizem o que o código faz
        check("Os backups guardam também o Original", xaml.Contains("The 20 newest per account are kept, and the first one (Original) for good."), "");
        check("A imagem pode ter qualquer forma", !xaml.Contains("Square, 184 px or more.") && xaml.Contains("184×184 px or more. It's cropped square."), "");
        check("All e None dizem o que marcam", xaml.Contains("ToolTip=\"Ticks every account shown, except the one you copy from\"") && xaml.Contains("ToolTip=\"Unticks every account, also the ones the search hides\""), "");
        check("O Import diz os mesmos tipos nos dois sítios", !xaml.Contains(".txt or .cfg file") && !xaml.Contains(".txt, .csv or .cfg file") && xaml.Split(".txt, .csv, .cfg or .log").Length == 3, "");
        check("Open CS2 diz quando o comando abre o CS2", !xaml.Contains("New IP + next account always opens it.") && xaml.Contains("New IP + next account opens CS2 whatever this is set to, when it logs in to another account or rejoins."), "");

        // O README não diz "banned or not"
        check("O README não diz 'banned or not'", !File.ReadAllText(Path.Combine(repo, "README.md")).Contains("banned or not"), "");
    }

    static void Accounts(Action<string, bool, string> check, Func<string[], string> src, string xaml)
    {
        string Src(params string[] p) => src(p);

        // Uma conta escondida não é Ready
        var hid = new AccountItem(new LocalAccount("76561198000000009", "l9", "n9", false, 0), new AccountMeta { Hidden = true });
        var ok = new AccountItem(new LocalAccount("76561198000000010", "l10", "n10", false, 0), new AccountMeta());
        check("Uma conta escondida não está Ready", !hid.Usable && ok.Usable, "");
        check("Ready first põe-na com as que não estão em rotação", MainWindow.ReadyRank(hid) == 2 && MainWindow.ReadyRank(ok) == 0, "");
        check("Com Show hidden, Not in rotation mostra as escondidas", Src("Views", "MainWindow.Accounts.cs").Contains("if (FOut.IsChecked == true) list = list.Where(a => !a.InRotation);"), "");
    }

    static void Toggles(Action<string, bool, string> check, Func<string[], string> src, string xaml)
    {
        string Src(params string[] p) => src(p);

        // O tooltip muda com o nome do botão
        check("Show all e Show less têm o seu tooltip", ChecksView.ToggleTip(false) == "Every check, also the ones that are fine" && ChecksView.ToggleTip(true) == "Only the checks that need you", "");
        check("O tooltip de Checks segue o botão", Src("Views", "MainWindow.Checks.cs").Contains("ChecksToggle.ToolTip = ChecksView.ToggleTip(all);"), "");
        check("O Show e o Hide de um grupo de configs têm o seu tooltip",
            new CfgGroupRow { Open = true }.ToggleTip == "Back to one line for this group" && new CfgGroupRow().ToggleTip == "Show each account of this group (Sync on or off one by one)"
            && xaml.Contains("Content=\"{Binding ToggleText}\" Click=\"CfgGroupToggle_Click\"") && xaml.Contains("ToolTip=\"{Binding ToggleTip}\""), "");
        var act = Src("Views", "MainWindow.Activity.cs");
        check("O Cancel da pílula tem tooltip também a meio de uma espera",
            !act.Contains("then nothing else starts.\" : null;") && act.Contains("Stops what the app is waiting for. Nothing that already happened is undone."), "");
    }
}
