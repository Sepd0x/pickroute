using System.IO;
using SRT;

// Change IP & rejoin numa partida da Valve levava o jogador para o último servidor comunitário (de outro jogo). Agora um rejoin nunca
// vai para um servidor diferente daquele em que o CS2 está: na Valve só muda o IP e diz porquê; noutro servidor não volta ao antigo.
static class RejoinOndeEstasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        const string last = "203.0.113.7:27019", other = "198.51.100.4:27015";

        check("Rejoin onde estás: numa partida da Valve não volta ao último servidor",
            MainWindow.RejoinElsewhere(last, null, onValve: true, cs2Running: true) == MainWindow.NoRejoin.Valve, "");
        check("Rejoin onde estás: na Valve também sem último servidor",
            MainWindow.RejoinElsewhere(null, null, onValve: true, cs2Running: true) == MainWindow.NoRejoin.Valve, "");
        check("Rejoin onde estás: a consola noutro servidor não puxa para o antigo",
            MainWindow.RejoinElsewhere(last, other, onValve: false, cs2Running: true) == MainWindow.NoRejoin.OtherServer, "");
        check("Rejoin onde estás: no mesmo servidor o rejoin segue",
            MainWindow.RejoinElsewhere(last, last, onValve: false, cs2Running: true) == MainWindow.NoRejoin.None, "");
        check("Rejoin onde estás: no menu (consola sem servidor) o último servidor é onde estavas",
            MainWindow.RejoinElsewhere(last, null, onValve: false, cs2Running: true) == MainWindow.NoRejoin.None, "");
        check("Rejoin onde estás: com o CS2 fechado nada do que a consola disse antes conta",
            MainWindow.RejoinElsewhere(last, other, onValve: true, cs2Running: false) == MainWindow.NoRejoin.None, "");

        var valve = MainWindow.NoRejoinText(MainWindow.NoRejoin.Valve, null);
        check("Rejoin onde estás: o toast da Valve diz que não se volta por endereço e que o CS2 oferece Reconnect",
            valve.Contains("Valve") && valve.Contains("by address") && valve.Contains("Reconnect"), valve);
        // Teste real: no Deathmatch (e nos outros casuais da Valve) não há Reconnect, e o toast prometia-o sempre
        check("Rejoin onde estás: sem o modo, a frase vale para todos (Reconnect só nas competitivas)",
            valve.Contains("Competitive, Premier and Wingman offer Reconnect") && valve.Contains("Deathmatch and Casual don't") && !valve.Contains("by itself"), valve);
        var dm = MainWindow.NoRejoinText(MainWindow.NoRejoin.Valve, null, "deathmatch");
        var casual = MainWindow.NoRejoinText(MainWindow.NoRejoin.Valve, null, "casual");
        check("Rejoin onde estás: no Deathmatch e no Casual não promete Reconnect e diz para procurar outra partida",
            dm.Contains("Deathmatch has no Reconnect") && casual.Contains("Casual has no Reconnect") && !dm.Contains("offers") && dm.Contains("find a new match") && dm.Contains("by address"), dm);
        var comp = new[] { "competitive", "premier", "scrimcomp2v2" }.Select(m => MainWindow.NoRejoinText(MainWindow.NoRejoin.Valve, null, m)).ToList();
        check("Rejoin onde estás: em Competitive, Premier e Wingman diz que o CS2 oferece Reconnect",
            comp[0].Contains("In Competitive, CS2 offers Reconnect") && comp[1].Contains("In Premier,") && comp[2].Contains("In Wingman,")
            && new[] { "competitive", "premier", "scrimcomp2v2" }.All(MainWindow.ValveReconnects)
            && !new[] { "deathmatch", "casual", "gungameprogressive", null }.Any(MainWindow.ValveReconnects), string.Join(" | ", comp));
        check("Rejoin onde estás: um modo ilegível conta como desconhecido",
            MainWindow.NoRejoinText(MainWindow.NoRejoin.Valve, null, "Dm!") == valve && MainWindow.NoRejoinText(MainWindow.NoRejoin.Valve, null, "") == valve, "");
        check("Rejoin onde estás: o toast lê o modo do GSI de agora",
            Src("Views", "MainWindow.Kick.cs").Contains("NoRejoinText(away, _consoleServer, GameModeNow)"), "");
        const string velha = "No rejoin: CS2 is on a Valve server, and Valve matches can't be rejoined by address. CS2 offers Reconnect by itself.";
        foreach (var lang in new[] { "de", "es", "pl", "pt-BR", "ru", "tr" })
        {
            var tr = Loc.Load(lang);
            var novas = new[] { "In {0}, CS2 offers Reconnect by itself.", "{0} has no Reconnect: find a new match from the menu.", "Competitive, Premier and Wingman offer Reconnect; Deathmatch and Casual don't." }
                .Select(s => "No rejoin: CS2 is on a Valve server, and Valve matches can't be rejoined by address. " + s).ToList();
            check($"Rejoin onde estás: {lang} tem as três frases novas e já não a que prometia sempre o Reconnect",
                novas.All(k => tr.TryGetValue(k, out var v) && v.Length > 0 && v.Contains("{0}") == k.Contains("{0}")) && !tr.ContainsKey(velha), lang);
        }

        var away = MainWindow.NoRejoinText(MainWindow.NoRejoin.OtherServer, other);
        check("Rejoin onde estás: noutro servidor o toast diz onde o CS2 está", away.Contains(other) && away.StartsWith("No rejoin"), away);

        // O fluxo: o RunSwitch larga o rejoin antes de procurar o último servidor; Change IP & rejoin passa por lá sem o teste de ban
        var kick = Src("Views", "MainWindow.Kick.cs");
        var auto = Src("Views", "MainWindow.Automation.cs");
        check("Rejoin onde estás: a regra lê a Valve e o servidor da consola",
            kick.Contains("RejoinElsewhere(_s.LastServer, _consoleServer, _kicks.OnValve, Steam.Cs2Running)"), "");
        check("Rejoin onde estás: o RunSwitch tira o rejoin, diz porquê e os outros passos seguem",
            kick.Contains("if (steps.Rejoin && RejoinElsewhereNow is var away && away != NoRejoin.None)")
            && kick.Contains("steps = steps with { Rejoin = false };")
            && kick.IndexOf("RejoinElsewhereNow is var away", StringComparison.Ordinal) < kick.IndexOf("if (steps.Rejoin && (s = _servers", StringComparison.Ordinal), "");
        check("Rejoin onde estás: Change IP & rejoin na Valve ou noutro servidor só muda o IP, sem a troca de conta do ban no antigo",
            kick.Contains("if (RejoinElsewhereNow != NoRejoin.None || !BannedOnLast()) return RunCommand("), "");
        check("Rejoin onde estás: a automação diz que não há rejoin e não pensa em ban do servidor antigo",
            auto.Contains("var banned = away == NoRejoin.None && BannedOnLast();") && auto.Contains("\"new IP, no rejoin (CS2 is on a Valve server)\""), "");
    }
}
