using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Instalar e atualizar com o CS2 aberto: em ecrã inteiro o jogo tapa o UAC, a janela Install e a app a reiniciar. Com o cs2.exe
// aberto, a janela Install pergunta primeiro (Continue segue, Cancel não instala nada) e a pergunta do Update avisa. A atualização
// arranca a versão nova sem segundo UAC (a app já é admin). Idle e Achievements dizem que usam a Steam já aberta, sem password.
static class InstalarComJogoAbertoTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string start)
    {
        var i = src.IndexOf(start, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        int depth = 0, j = open;
        for (; j < src.Length; j++) { if (src[j] == '{') depth++; else if (src[j] == '}' && --depth == 0) break; }
        return src[i..Math.Min(src.Length, j + 1)];
    }

    const string InstallKey = "CS2 is open. In full screen it can hide the Install window and Windows' own messages. Close the game, then click Continue. Continue also works with CS2 open.";
    const string UpdateKey = "CS2 is open. Close the game before you update: in full screen it can hide the app while it restarts. Update also works with CS2 open.";
    const string TrustKey = "It uses the Steam already open on this PC: no password or token asked.";

    public static void Run(Action<string, bool, string> check)
    {
        Instalar(check);
        InstalarComAppAberta(check);
        Atualizar(check);
        SemSegundoUac(check);
        Confianca(check);
        Textos(check);
    }

    static void Instalar(Action<string, bool, string> check)
    {
        var asked = 0;
        string title = null, text = null, ok = null, other = null;
        bool Ask(string t, string x, string o, string n, bool answer) { asked++; (title, text, ok, other) = (t, x, o, n); return answer; }

        check("Instalar: sem o CS2 aberto segue sem perguntar", SRT.Program.Cs2OpenGoOn(false, (t, x, o, n) => Ask(t, x, o, n, false)) && asked == 0, asked.ToString());
        var go = SRT.Program.Cs2OpenGoOn(true, (t, x, o, n) => Ask(t, x, o, n, true));
        check("Instalar: com o CS2 aberto pergunta uma vez, Close CS2 first com Continue e Cancel, e Continue segue",
            go && asked == 1 && title == Loc.T("Close CS2 first") && ok == Loc.T("Continue") && other == Loc.T("Cancel") && text == SRT.Program.Cs2OpenInstallText(),
            $"{asked} {title} {ok} {other}");
        check("Instalar: Cancel com o CS2 aberto não instala", !SRT.Program.Cs2OpenGoOn(true, (t, x, o, n) => Ask(t, x, o, n, false)) && asked == 2, asked.ToString());
        check("Instalar: o texto pede para fechar o jogo e diz que Continue também serve com ele aberto",
            Loc.Lang != "en" || SRT.Program.Cs2OpenInstallText() == InstallKey, SRT.Program.Cs2OpenInstallText());

        // A pergunta vem antes de tudo o que a janela Install faz: os passos de uma instalação nova e a confirmação de uma atualização
        var run = Body(Read("src", "Program.cs"), "static int RunInstall(string from)");
        var at = run.IndexOf("Cs2OpenGoOn(Cs2Launch.Running", StringComparison.Ordinal);
        check("Instalar: RunInstall pergunta pelo CS2 antes dos passos e da janela Install, e sai sem instalar com Cancel",
            at > 0 && at < run.IndexOf("Setup.Needed(", StringComparison.Ordinal) && at < run.IndexOf("InstallWindow(from, target)", StringComparison.Ordinal)
            && Regex.IsMatch(run, @"if \(!Cs2OpenGoOn\(Cs2Launch\.Running, [^;]+\)\) return 1;"), run.Length.ToString());
    }

    const string AppOpenKey = "Pickroute is already open, maybe only as an icon in the notification area. Right-click that icon, pick Quit, then click Continue.";

    // Instalar com uma cópia da app aberta (a 1.1.1 na bandeja, que arranca com o Windows): a cópia instalada só mostrava a janela
    // dessa, e o Uninstall da entrada nova ia para ela. O Install pede para a fechar primeiro e volta a ver depois de cada Continue.
    static void InstalarComAppAberta(Action<string, bool, string> check)
    {
        var asked = 0;
        string title = null, text = null, ok = null, other = null;
        bool Ask(string t, string x, string o, string n, bool answer) { asked++; (title, text, ok, other) = (t, x, o, n); return answer; }

        check("Instalar com a app aberta: sem cópia aberta segue sem perguntar", SRT.Program.AppOpenGoOn(() => false, (t, x, o, n) => Ask(t, x, o, n, false)) && asked == 0, asked.ToString());
        var open = 2;   // aberta na 1.ª e na 2.ª vez que se vê, fechada à 3.ª
        var go = SRT.Program.AppOpenGoOn(() => open-- > 0, (t, x, o, n) => Ask(t, x, o, n, true));
        check("Instalar com a app aberta: pergunta Close Pickroute first com Continue e Cancel até ela fechar, e depois segue",
            go && asked == 2 && title == Loc.T("Close Pickroute first") && ok == Loc.T("Continue") && other == Loc.T("Cancel") && text == SRT.Program.AppOpenInstallText(),
            $"{asked} {title} {ok} {other}");
        check("Instalar com a app aberta: Cancel não instala", !SRT.Program.AppOpenGoOn(() => true, (t, x, o, n) => Ask(t, x, o, n, false)) && asked == 3, asked.ToString());
        check("Instalar com a app aberta: o texto diz onde ela está e como a fechar (botão direito, Quit)",
            Loc.Lang != "en" || SRT.Program.AppOpenInstallText() == AppOpenKey, SRT.Program.AppOpenInstallText());

        var run = Body(Read("src", "Program.cs"), "static int RunInstall(string from)");
        var at = run.IndexOf("AppOpenGoOn(() => InstanceLock.Held(AppIds.InstanceLock)", StringComparison.Ordinal);
        check("Instalar com a app aberta: RunInstall pergunta pelo trinco da app antes dos passos e da janela Install, e sai com Cancel",
            at > run.IndexOf("Cs2OpenGoOn(", StringComparison.Ordinal) && at < run.IndexOf("Setup.Needed(", StringComparison.Ordinal)
            && at < run.IndexOf("InstallWindow(from, target)", StringComparison.Ordinal)
            && Regex.IsMatch(run, @"if \(!AppOpenGoOn\(\(\) => InstanceLock\.Held\(AppIds\.InstanceLock\), [^;]+\)\) return 1;"), run.Length.ToString());

        // O trinco: livre sem ninguém, ocupado enquanto outro fio (outra cópia) o tem, livre outra vez quando o larga
        var name = @"Local\srt-test-lock-" + Guid.NewGuid().ToString("N")[..8];
        var free = !InstanceLock.Held(name);
        using var taken = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var owner = new Thread(() => { using var m = new Mutex(true, name); taken.Set(); release.Wait(5000); m.ReleaseMutex(); });
        owner.Start();
        taken.Wait(5000);
        var held = InstanceLock.Held(name);
        release.Set();
        owner.Join(5000);
        check("Instalar com a app aberta: o trinco conta como ocupado só enquanto outra cópia o tem", free && held && !InstanceLock.Held(name), $"{free} {held}");
    }

    static void Atualizar(Action<string, bool, string> check)
    {
        check("Atualizar: sem o CS2 aberto a pergunta do Update fica igual", MainWindow.UpdateCs2Note(false) == "", MainWindow.UpdateCs2Note(false));
        var note = MainWindow.UpdateCs2Note(true);
        check("Atualizar: com o CS2 aberto a pergunta do Update pede para fechar o jogo, numa linha à parte",
            note.StartsWith("\n\n", StringComparison.Ordinal) && note.Trim() == Loc.T(UpdateKey), note);
        var click = Body(Read("src", "Views", "MainWindow.Update.cs"), "async void Update_Click(");
        // 1.2.4: a pergunta passou para AskUpdate (espera pela que abriu enquanto o GitHub respondia); o CS2 é visto quando ela abre
        check("Atualizar: o Update junta o aviso à pergunta, com o CS2 visto na hora do clique",
            click.Contains("if (!await AskUpdate(r, size))")
            && Body(Read("src", "Views", "MainWindow.Update.cs"), "async Task<bool> AskUpdate(").Contains("UpdateQuestion(r.Version, r.Test, size, MobileDataNote(), _protOn) + UpdateCs2Note(Steam.Cs2Running)"), "");
    }

    static void SemSegundoUac(Action<string, bool, string> check)
    {
        // A app corre como admin: o processo que ela arranca herda o mesmo token. Só um ShellExecute (ou "runas") pediria outro UAC.
        var updater = Read("src", "Core", "Updater.cs");
        var install = Body(updater, "public static void Install(string sha, Action beforeStart");
        check("Atualizar sem segundo UAC: a versão nova arranca sem ShellExecute nem runas",
            Regex.IsMatch(install, @"Process\.Start\(new ProcessStartInfo\(exe, AppIds\.Args\.ForUpdate\(state\) \+ \(hidden \? "" "" \+ AppIds\.Args\.Tray : """"\)\) \{ UseShellExecute = false")
            && !install.Contains("UseShellExecute = true") && !updater.Contains("runas") && !install.Contains("Verb"), "");
        var installer = Read("src", "Core", "Installer.cs");
        check("Instalar sem segundo UAC: a cópia instalada arranca sem ShellExecute nem runas",
            // pelo StartAgainIfBlocked (tenta outra vez uma recusa do Windows), com o mesmo ProcessStartInfo
            installer.Contains("StartAgainIfBlocked(new ProcessStartInfo(exe) { UseShellExecute = false") && !installer.Contains("runas") && !installer.Contains("Verb"), "");
        var program = Read("src", "Program.cs");
        var stage = Body(program, "static int StageInstall(bool singleFile, string why)");
        check("Instalar sem segundo UAC: a cópia das Transferências abre a janela Install sem ShellExecute nem runas",
            stage.Contains("UseShellExecute = false") && !program.Contains("runas"), "");
    }

    static void Confianca(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        string Notice(string name)
        {
            var i = At($"<DockPanel x:Name=\"{name}\"");
            return i < 0 ? "" : xaml[i..xaml.IndexOf("</DockPanel>", i, StringComparison.Ordinal)];
        }
        foreach (var (page, name) in new[] { ("Idle", "IdleNotice"), ("Achievements", "AchNotice") })
        {
            var n = Notice(name);
            check($"Confiança: a linha cinzenta de {page} diz que usa a Steam já aberta, sem password nem token, antes do risco",
                n.Contains($"Text=\"{TrustKey}\"") && n.Contains("<Run Text=\" \"/>")
                && n.IndexOf(TrustKey, StringComparison.Ordinal) < n.IndexOf("Text=\"You use these at your own risk; Pickroute isn't responsible.\"", StringComparison.Ordinal), name);
            check($"Confiança: a linha de {page} fica com a mesma medida (12 px Faint, quebra de linha) e o Got it",
                Regex.IsMatch(n, @"<TextBlock FontSize=""12"" Foreground=""\{StaticResource Faint\}"" VerticalAlignment=""Center"" TextWrapping=""Wrap""><Run")
                && n.Contains("Content=\"Got it\""), name);
        }
        // O que a frase promete: Idle e Achievements não pedem password nem chave (a Steam aberta é que liga; nada de entrar na Steam)
        var steamGames = new[] { Read("src", "Views", "MainWindow.Idle.cs"), Read("src", "Views", "MainWindow.Achievements.cs") }
            .Concat(Directory.EnumerateFiles(Path.Combine(Repo, "src", "Core", "Steam", "Local"), "*.cs").Select(f => File.ReadAllText(f)));
        check("Confiança: Idle e Achievements nunca abrem o início de sessão da Steam nem pedem password",
            steamGames.All(s => !s.Contains("SteamLoginWindow") && !s.Contains("PasswordBox") && !Regex.IsMatch(s, @"\bPassword\b")), "");
        var callers = Directory.EnumerateFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.Combine("src", "obj")) && !f.Contains(Path.Combine("src", "bin")) && !f.Contains(Path.Combine("src", "Privado")))
            .Count(f => Regex.IsMatch(File.ReadAllText(f), @"OwnedGames\.FromApi\("));
        check("Confiança: a lista de jogos do Idle não usa a chave da Web API (lida dos ficheiros da Steam neste PC)", callers == 0, callers.ToString());
    }

    static void Textos(Action<string, bool, string> check)
    {
        foreach (var code in LocTests.Translated)
        {
            var t = Loc.Load(code);
            var missing = new[] { InstallKey, UpdateKey, TrustKey, "Close CS2 first", "Continue", "Cancel", AppOpenKey, "Close Pickroute first" }.Where(k => !t.ContainsKey(k) || string.IsNullOrWhiteSpace(t[k])).ToList();
            check($"Textos {code}: o aviso de instalar e atualizar com o CS2 aberto e a frase do Idle traduzidos", missing.Count == 0, string.Join(" | ", missing));
        }
        check("Textos: o README diz para fechar o CS2 antes de instalar ou atualizar", Read("README.md").Contains("Close CS2 before installing or updating"), "");
        var log = Read("CHANGELOG.md");
        var unreleased = log[..Math.Max(0, log.IndexOf("## [1.1.1]", StringComparison.Ordinal))];
        check("Textos: o CHANGELOG diz o mesmo em [Unreleased]", unreleased.Contains("Close CS2 before installing or updating"), "");
    }
}
