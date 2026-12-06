using System.IO;
using SRT;
using SRT.Core;

// Contagens com o singular e o plural certos: "1 game", não "1 games", no Log e nos textos que se veem.
static class PluraisTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        check("Plurais: o ajudante do Log diz 1 game e 3 games", Fmt.CountEn(1, "game") == "1 game" && Fmt.CountEn(3, "game") == "3 games" && Fmt.CountEn(1, "try", "tries") == "1 try", "");

        // Log (sempre em inglês)
        check("Plurais: a linha do Idle e Achievements conta os jogos com o ajudante",
            Src("Views", "MainWindow.SteamGames.cs").Contains("Log.Info($\"Idle and Achievements: {Fmt.CountEn(list.Count, \"game\")} of the Steam account signed in.\");"), "");
        check("Plurais: as regras velhas removidas", Src("Core", "Network", "Guard.cs").Contains("Log.Ok($\"Removed {Fmt.CountEn(n, \"rule\")} of older versions of the app.\");"), "");
        check("Plurais: as tentativas do IP do telemóvel", Src("Views", "MainWindow.Protection.cs").Contains("({Fmt.CountEn(_egressFails, \"try\", \"tries\")}: "), "");
        check("Plurais: as regiões desligadas na linha das Regions", Src("Views", "MainWindow.Regions.cs").Contains("({Fmt.CountEn(state.Rows.Count(r => !r.Allowed), \"region\")} off)."), "");
        var all = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)).Select(f => File.ReadAllText(f)));
        check("Plurais: nenhuma linha antiga com a contagem sem ajudante",
            !all.Contains("{list.Count} games of the Steam account") && !all.Contains("Removed {n} rules") && !all.Contains("({_egressFails} tries")
            && !all.Contains("{state.Rows.Count(r => !r.Allowed)} regions off"), "");

        // Textos que se veem
        check("Plurais: jogos escolhidos na automação do Idle", AutoCatalog.GamesPicked(1) == "1 game picked" && AutoCatalog.GamesPicked(4) == "4 games picked", AutoCatalog.GamesPicked(1));
        check("Plurais: o passo do Idle antes de correr", AutoCatalog.IdleOn(1) == "start Idle on 1 game" && AutoCatalog.IdleOn(2) == "start Idle on 2 games", AutoCatalog.IdleOn(1));
        check("Plurais: o passo do Idle depois de correr", AutoCatalog.IdleRunning(1) == "Started Idle (1 game running)" && AutoCatalog.IdleRunning(3) == "Started Idle (3 games running)", AutoCatalog.IdleRunning(1));
        var idle = AutoCatalog.Templates.First(t => t.Id == "idle");
        var one = AutoCatalog.Sentence(idle, new AutoSetup(), null, 1);
        check("Plurais: a frase da automação do Idle com um jogo", one.EndsWith("Idle starts your game.") && !one.Contains("1 games"), one);
        check("Plurais: com vários jogos fica como era", AutoCatalog.Sentence(idle, new AutoSetup(), null, 5).Contains("Idle starts your 5 games."), "");
        var auto = Src("Views", "MainWindow.Automation.cs");
        check("Plurais: a página das automações usa os ajudantes",
            auto.Contains("AutoCatalog.GamesPicked(s.Games.Count)") && auto.Contains("AutoCatalog.IdleOn(StepGames(step, s).Count)") && auto.Contains("AutoCatalog.IdleRunning(now)"), "");
        check("Plurais: drop semanal marcado numa conta",
            MainWindow.MarkedShownText(1, true) == "Weekly drop marked as claimed on 1 account." && MainWindow.MarkedShownText(1, false) == "Weekly drop unmarked on 1 account."
            && MainWindow.MarkedShownText(3, true) == "Weekly drop marked as claimed on 3 accounts.", MainWindow.MarkedShownText(1, true));
    }
}
