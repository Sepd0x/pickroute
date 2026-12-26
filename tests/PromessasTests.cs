using System.IO;
using SRT;
using SRT.Core;

// O que se promete ao público é o que o código faz. A trava é só do cs2.exe, o Change IP tem um número de tentativas, um servidor que baniu o
// IP continua bloqueado sem proteção, e a lista do que o projeto pode desligar sai da lista fechada do RemoteConfig.
static class PromessasTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>Como as frases públicas dizem cada parte que o projeto pode desligar. As automações do servidor são automações.</summary>
    static string Dito(ProjectSwitch s) => s switch
    {
        ProjectSwitch.CrashReports => "crash reports",
        ProjectSwitch.Crosshairs => "applying crosshairs",
        ProjectSwitch.GameState => "CS2 match info",
        ProjectSwitch.ServerAutomations => "Automations",
        _ => RemoteConfig.NameOf(s),
    };

    /// <summary>As partes que faltam numa frase que começa em <paramref name="inicio"/> e acaba em <paramref name="fim"/>.</summary>
    static string Faltam(string texto, string inicio, string fim)
    {
        var i = texto.IndexOf(inicio, StringComparison.Ordinal);
        var f = i < 0 ? -1 : texto.IndexOf(fim, i, StringComparison.Ordinal);
        if (f < 0) return "a frase não está lá";
        var frase = texto[i..f];
        return string.Join(", ", Enum.GetValues<ProjectSwitch>().Select(Dito).Distinct().Where(p => !frase.Contains(p)));
    }

    public static void Run(Action<string, bool, string> check)
    {
        App(check);
    }

    static void App(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        var faltam = Faltam(xaml, "If a part breaks for everyone", "and show a notice");
        check("Promessas: o About diz todas as partes que o projeto pode desligar (a lista do RemoteConfig)", faltam == "", faltam);

        check("Promessas: a ajuda do CS2 only through the phone e a faixa do servidor bloqueado falam só do CS2 (a trava é do cs2.exe)",
            Read("src", "MainWindow.xaml.cs").Contains("Servers you haven't added never see your home IP in CS2.")
            && Read("src", "Views", "MainWindow.Blocked.cs").Contains("so they never see your home IP in CS2.") && xaml.Contains("so they never see your home IP in CS2."), "");
        check("Promessas: o Turn on protection e a rota dizem o que os servidores veem, sem \"never\"",
            MainWindow.TurnOnTip.Contains("Servers see the phone's IP, not your home IP.") && !MainWindow.TurnOnTip.Contains("never")
            && MainWindow.RouteServers("good", true).Never == Loc.T("not your home IP"), MainWindow.TurnOnTip);
        check("Promessas: o Change IP não diz que só para com um IP novo (há um número de tentativas)",
            new Settings().MaxAttempts == 3 && !MainWindow.ChangingSub(true).Contains("until") && !xaml.Contains("until the carrier gives a new IP") && !xaml.Contains("until a new IP comes"),
            MainWindow.ChangingSub(true));
        check("Promessas: com a proteção desligada não se diz que nada está bloqueado (quem baniu o IP continua)", !xaml.Contains("nothing is blocked, so servers"), "");
    }
}
