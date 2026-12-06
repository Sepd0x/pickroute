#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// Fechar a app (X, Quit da bandeja) a meio de um Log in noutra conta nunca deixa a Steam fechada: o fecho espera que a troca
// ponha a conta e abra a Steam (30 s no máximo; depois disso abre-a a app), e uma troca não fecha a Steam com a app a fechar.
// Com o Windows a terminar a sessão nada espera: fica uma linha no Log. O mesmo para Restart Steam, Add account, a limpeza da
// Steam e as opções de arranque do CS2, que também fecham a Steam e a voltam a abrir.
static class FecharDuranteTrocaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        // Que passo da troca o fecho espera
        var pending = new TaskCompletionSource();
        check("Fecho a meio da troca: espera pelo passo da Steam que ainda corre", MainWindow.WaitsForSwitch(pending.Task, false) == pending.Task, "");
        check("Fecho a meio da troca: sem passo, ou com ele acabado, não espera",
            MainWindow.WaitsForSwitch(null!, false) == null && MainWindow.WaitsForSwitch(Task.CompletedTask, false) == null, "");
        check("Fecho a meio da troca: com o Windows a terminar a sessão não espera", MainWindow.WaitsForSwitch(pending.Task, true) == null, "");

        // Uma troca não fecha a Steam com a app a fechar
        check("Troca com a app a fechar ou o Windows a sair não começa",
            MainWindow.ClosingStopsSwitch(true, false) && MainWindow.ClosingStopsSwitch(false, true) && !MainWindow.ClosingStopsSwitch(false, false), "");

        // A espera: acaba quando o passo acaba, bem ou mal, e tem teto
        var late = new TaskCompletionSource();
        _ = Task.Delay(50).ContinueWith(_ => late.SetResult());
        check("A espera acaba quando a troca abre a Steam", await MainWindow.SwitchFinished(late.Task, TimeSpan.FromSeconds(5)), "");
        var never = new TaskCompletionSource();
        check("A espera tem teto: uma troca presa não segura o fecho", !await MainWindow.SwitchFinished(never.Task, TimeSpan.FromMilliseconds(100)), "");
        bool threw = false, faultedDone = false;
        try { faultedDone = await MainWindow.SwitchFinished(Task.FromException(new InvalidOperationException("x")), TimeSpan.FromSeconds(1)); }
        catch { threw = true; }
        check("Uma troca que falhou conta como acabada e não lança (ela própria já reabriu a Steam)", faultedDone && !threw, "");
        check("Sem troca não há espera", await MainWindow.SwitchFinished(null!, TimeSpan.FromMilliseconds(1)), "");
        check("O teto é curto", MainWindow.SwitchCloseLimit > TimeSpan.Zero && MainWindow.SwitchCloseLimit <= TimeSpan.FromSeconds(30), MainWindow.SwitchCloseLimit.ToString());

        // Passado o teto com a Steam fechada, a app abre-a antes de sair
        check("Passado o teto com a Steam fechada a app abre-a; nos outros casos não mexe",
            MainWindow.OpensSteamAfterCut(false, true) && !MainWindow.OpensSteamAfterCut(false, false) && !MainWindow.OpensSteamAfterCut(true, true) && !MainWindow.OpensSteamAfterCut(true, false), "");

        // Onde está ligado
        var win = Src("Views", "MainWindow.Window.cs");
        var closing = Body(win, "async void OnClosing(");
        var wait = closing.IndexOf("WaitsForSwitch(_steamSwitch, _sessionEnding) is Task steamStep", StringComparison.Ordinal);
        check("O OnClosing espera pela troca depois da bandeja e antes de tudo o que fecha",
            wait > closing.IndexOf("GoesToTray(", StringComparison.Ordinal) && closing.IndexOf("GoesToTray(", StringComparison.Ordinal) > 0
            && wait < closing.IndexOf("if (_profBusy", StringComparison.Ordinal) && wait < closing.IndexOf("if (_closingDone || _demo) return;", StringComparison.Ordinal)
            && wait < closing.IndexOf("_closingDone = true;", StringComparison.Ordinal), "");
        check("E cancela o fecho enquanto espera",
            closing.Contains("e.Cancel = true;\n            await FinishSwitchThenClose(steamStep, _steamStepWhat);\n            return;"), "");
        var finish = Body(win, "async Task FinishSwitchThenClose(");
        var forget = finish.IndexOf("if (_steamSwitch == steamStep) { _steamSwitch = null; _steamStepWhat = null; }", StringComparison.Ordinal);
        check("Depois de esperar uma vez, um passo ainda preso não segura o Close() seguinte (antes esperava outra vez, sem fim)",
            forget > finish.IndexOf("await SwitchFinished(", StringComparison.Ordinal) && forget < finish.IndexOf("_closeBusy = false;\n        Close();", StringComparison.Ordinal), "");
        check("A mensagem diz o que se espera: a troca de conta, ou a Steam a abrir outra vez nos outros passos",
            finish.Contains("var text = what == null ? Loc.T(\"Finishing the account switch before closing…\") : Loc.T(\"Opening Steam again before closing…\");")
            && finish.Contains("ShowProgress(text);") && finish.Contains("Toast(text, true);"), "");
        check("A espera segura um segundo X, diz-se no Log e volta a fechar no fim",
            finish.IndexOf("_closeBusy = true;", StringComparison.Ordinal) is var b && b > 0 && b < finish.IndexOf("await SwitchFinished(", StringComparison.Ordinal)
            && finish.Contains("Log.Info(") && finish.Contains("_closeBusy = false;\n        Close();"), "");
        check("Passado o teto com a Steam fechada a app abre a Steam",
            finish.Contains("if (OpensSteamAfterCut(finished, Steam.Closed))") && finish.Contains("Steam.Launch(\"\")") && finish.Contains("Log.Warn("), "");
        var ending = Body(win, "void OnSessionEnding()");
        check("No fim de sessão do Windows nada espera pela troca: só uma linha no Log",
            ending.Contains("_steamSwitch is { IsCompleted: false }") && !ending.Contains("await") && !ending.Contains("SwitchFinished"), "");

        var acc = Body(Src("Views", "MainWindow.Accounts.cs"), "async Task<bool> SwitchTo(AccountItem a");
        var stop = acc.IndexOf("if (ClosingStopsSwitch(_closingDone, _sessionEnding))", StringComparison.Ordinal);
        var call = acc.IndexOf("Steam.SwitchTo(", StringComparison.Ordinal);
        check("A troca vê se a app está a fechar antes de cada vez que fecha a Steam", stop > 0 && stop < call, "");
        check("O passo da Steam fica à vista do fecho enquanto corre e sai no fim, mesmo a falhar",
            acc.IndexOf("_steamSwitch = steamStep;", StringComparison.Ordinal) is var s && s > call && s < acc.IndexOf("await steamStep", StringComparison.Ordinal)
            && acc.Contains("finally { if (_steamSwitch == steamStep) _steamSwitch = null; }"), "");

        var noGame = acc.IndexOf("if (cs2 && ClosingStopsSwitch(_closingDone, _sessionEnding)) { cs2 = false;", StringComparison.Ordinal);
        check("Com a app a fechar, a troca que acabou não abre o CS2",
            noGame > acc.IndexOf("Steam.WaitForLogin(", StringComparison.Ordinal) && noGame < acc.IndexOf("if (cs2) Steam.Launch(Cs2Launch.SteamArgs);", StringComparison.Ordinal), "");

        // Os outros passos que fecham a Steam e a voltam a abrir usam a mesma espera
        var begins = Body(win, "TaskCompletionSource SteamStepBegins(string what)");
        check("Um passo da Steam não começa com a app a fechar, e fica à vista do fecho enquanto corre",
            begins.IndexOf("if (AppClosing) {", StringComparison.Ordinal) is var ac && ac > 0 && ac < begins.IndexOf("_steamSwitch = held.Task;", StringComparison.Ordinal)
            && begins.Contains("_steamStepWhat = what;"), "");
        var ends = Body(win, "void SteamStepEnds(TaskCompletionSource held)");
        check("No fim o passo sai (só ele, não outro que entrou depois)",
            ends.Contains("held.TrySetResult();") && ends.Contains("if (_steamSwitch == held.Task) { _steamSwitch = null; _steamStepWhat = null; }"), "");
        check("A app conta como a fechar também enquanto espera por um passo da Steam",
            win.Contains("bool AppClosing => ClosingStopsSwitch(_closingDone || _closeBusy, _sessionEnding);"), "");
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = MainWindow.WaitsForSwitch(held.Task, false) == held.Task;
        held.TrySetResult();
        check("Um passo marcado faz o fecho esperar até a Steam abrir outra vez, e depois já não", waits && MainWindow.WaitsForSwitch(held.Task, false) == null
            && await MainWindow.SwitchFinished(held.Task, TimeSpan.FromSeconds(1)), "");

        // Restart Steam (Servers e o rejoin): a Steam abre sem o CS2 se a app já estiver a fechar
        check("Restart Steam com a app a fechar abre só a Steam", MainWindow.RestartArgs(true, true) == "-silent" && MainWindow.RestartArgs(true, false) == ""
            && MainWindow.RestartArgs(false, true) == Cs2Launch.SteamRestartArgs(true) && MainWindow.RestartArgs(false, false) == Cs2Launch.SteamRestartArgs(false), MainWindow.RestartArgs(false, false));
        var restart = Body(Src("Views", "MainWindow.Servers.cs"), "async Task<bool> RestartSteamAndConnect(");
        var rb = restart.IndexOf("if (SteamStepBegins(\"Restart Steam\") is not { } held) return false;", StringComparison.Ordinal);
        var rcall = restart.IndexOf("try { await Steam.Restart(() => RestartArgs(AppClosing, _s.SteamSilent), WhileSteamClosed); }\n            finally { SteamStepEnds(held); }", StringComparison.Ordinal);
        check("Restart Steam marca o passo antes de fechar o CS2 e a Steam, e larga-o quando a Steam abre",
            rb > 0 && rb < restart.IndexOf("_cs2.Close(", StringComparison.Ordinal) && rcall > rb && restart.Contains("finally { SteamStepEnds(held); HideProgress(); }"), "");
        check("Restart Steam com a app a fechar não abre o CS2 nem entra no servidor",
            restart.IndexOf("if (AppClosing) {", StringComparison.Ordinal) is var rc && rc > rcall && rc < restart.IndexOf("OpenWithCs2();", StringComparison.Ordinal), "");
        var steamSrc = Src("Core", "Steam", "SteamAccounts.cs");
        var restartCore = Body(steamSrc, "public static async Task Restart(Func<string> args");
        check("Os argumentos do Restart só se leem com a Steam já fechada",
            restartCore.IndexOf("Launch(args());", StringComparison.Ordinal) > restartCore.IndexOf("await CloseSteam(whileClosed);", StringComparison.Ordinal)
            && restartCore.IndexOf("await CloseSteam(whileClosed);", StringComparison.Ordinal) > 0, "");

        var accSrc = Src("Views", "MainWindow.Accounts.cs");
        var add = Body(accSrc, "async void AccAdd_Click(");
        var ab = add.IndexOf("if (SteamStepBegins(\"Add account\") is not { } held) return;", StringComparison.Ordinal);
        check("Add account marca o passo antes de fechar a Steam e larga-o no fim",
            ab > 0 && ab < add.IndexOf("Steam.AddNew(", StringComparison.Ordinal) && add.Contains("finally { SteamStepEnds(held); }"), "");
        check("Uma troca de conta limpa o nome de outro passo", acc.Contains("_steamSwitch = steamStep;\n                _steamStepWhat = null;"), "");

        var clean = Body(Src("Views", "MainWindow.Cleanup.cs"), "async Task CleanGo(bool closeOnly)");
        var cb = clean.IndexOf("if (!closeOnly && (held = SteamStepBegins(\"Steam cleanup\")) == null) { closed = false; return; }", StringComparison.Ordinal);
        var cl = clean.IndexOf("Steam.Launch(_s.SteamSilent", StringComparison.Ordinal);
        check("Limpar a Steam marca o passo antes de a fechar e larga-o depois de a abrir (Close Steam sozinho deixa-a fechada, como pedido)",
            cb > 0 && cb < clean.IndexOf("await Steam.Close(", StringComparison.Ordinal) && clean.IndexOf("SteamStepEnds(held);", StringComparison.Ordinal) > cl && cl > 0, "");

        var opts = Body(Src("Views", "MainWindow.LaunchOptions.cs"), "async void LaunchOpts_Click(");
        var ob = opts.IndexOf("if ((held = SteamStepBegins(\"the launch options change\")) == null) { reopen = false; return; }", StringComparison.Ordinal);
        var ol = opts.IndexOf("if (reopen) try { Steam.Launch(", StringComparison.Ordinal);
        check("As opções de arranque marcam o passo antes de fechar a Steam e largam-no depois de a abrir",
            ob > 0 && ob < opts.IndexOf("await Steam.Close(", StringComparison.Ordinal) && opts.IndexOf("SteamStepEnds(held);", StringComparison.Ordinal) > ol && ol > 0, "");

        // Todos os sítios que fecham a Steam estão cobertos: SwitchTo, Restart, AddNew e Close só se chamam de onde há passo marcado
        var views = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Views"), "*.cs").Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)));
        var closers = views.SelectMany(v => new[] { "Steam.SwitchTo(", "Steam.Restart(", "Steam.AddNew(", "Steam.Close(" }.Where(c => v.Text.Contains(c)).Select(c => v.Name + " " + c)).OrderBy(x => x).ToList();
        var known = new[] { "MainWindow.Accounts.cs Steam.AddNew(", "MainWindow.Accounts.cs Steam.SwitchTo(", "MainWindow.Cleanup.cs Steam.Close(", "MainWindow.LaunchOptions.cs Steam.Close(", "MainWindow.Servers.cs Steam.Restart(" };
        check("Só estes sítios fecham a Steam (um novo tem de passar pela mesma espera)", closers.SequenceEqual(known), string.Join(", ", closers));

        // O Quit da bandeja passa pelo mesmo OnClosing
        check("O Quit da bandeja fecha pelo Close(), o mesmo caminho do X",
            Src("Views", "MainWindow.Tray.cs").Contains("case \"quit\": _quitting = true; Close(); break;"), "");

        // A linha nova em todas as línguas
        const string key = "\"Finishing the account switch before closing…\":";
        var langs = new[] { "de", "es", "pl", "pt-BR", "ru", "tr" };
        var missing = langs.Where(l => !File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", l + ".json")).Contains(key)).ToList();
        check("A frase do fecho a meio da troca está nas seis línguas", missing.Count == 0, string.Join(", ", missing));
        const string key2 = "\"Opening Steam again before closing…\":";
        missing = langs.Where(l => !File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", l + ".json")).Contains(key2)).ToList();
        check("A frase do fecho a meio dos outros passos da Steam está nas seis línguas", missing.Count == 0, string.Join(", ", missing));
    }
}
