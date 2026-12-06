#nullable enable
using System.IO;
using SRT;

// Fechar a app (X, Quit da bandeja) a meio de um Log in noutra conta nunca deixa a Steam fechada: o fecho espera que a troca
// ponha a conta e abra a Steam (30 s no máximo; depois disso abre-a a app), e uma troca não fecha a Steam com a app a fechar.
// Com o Windows a terminar a sessão nada espera: fica uma linha no Log.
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
            closing.Contains("e.Cancel = true;\n            await FinishSwitchThenClose(steamStep);\n            return;"), "");
        var finish = Body(win, "async Task FinishSwitchThenClose(");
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

        // O Quit da bandeja passa pelo mesmo OnClosing
        check("O Quit da bandeja fecha pelo Close(), o mesmo caminho do X",
            Src("Views", "MainWindow.Tray.cs").Contains("case \"quit\": _quitting = true; Close(); break;"), "");

        // A linha nova em todas as línguas
        const string key = "\"Finishing the account switch before closing…\":";
        var langs = new[] { "de", "es", "pl", "pt-BR", "ru", "tr" };
        var missing = langs.Where(l => !File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", l + ".json")).Contains(key)).ToList();
        check("A frase do fecho a meio da troca está nas seis línguas", missing.Count == 0, string.Join(", ", missing));
    }
}
