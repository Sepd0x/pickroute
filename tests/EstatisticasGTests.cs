#nullable enable
using System.IO;
using System.Text.Json;
using SRT;
using SRT.Core;

// 28 nov., pacote G do plano de 28 nov. (as estatísticas). G1: o aviso com dois botões do mesmo peso, "Send stats" e "Don't send",
// nenhum azul, nenhum com o Enter; o Esc e fechar continuam a ser não enviar. Os outros avisos ficam com o botão azul. O que é enviado
// não muda com os botões, por isso o NoticeVersion fica no 5 e quem já respondeu não volta a ver o aviso.
static class EstatisticasGTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Aviso(check);
    }

    static void Aviso(Action<string, bool, string> check)
    {
        check("G1: dois botões iguais são o Btn cinzento e nenhum é do Enter", NoticeWindow.OkLook(danger: false, even: true) == ("Btn", false), "");
        check("G1: os outros avisos ficam com o azul (Primary do XAML) e o Enter", NoticeWindow.OkLook(false, false) == (null, true), "");
        check("G1: apagar continua vermelho, com o Enter", NoticeWindow.OkLook(true, false) == ("DangerStrong", true), "");

        var app = Read("src", "App.xaml.cs");
        check("G1: o aviso das estatísticas diz Send stats e Don't send, com os dois iguais",
            app.Contains("Loc.T(\"Send stats\"), Loc.T(\"Don't send\"), more: Telemetry.NoticeList, even: true)") && !app.Contains("Loc.T(\"Accept\")"), "");
        var srcs = Directory.GetFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("even: true")).Select(Path.GetFileName).ToList();
        check("G1: só o aviso das estatísticas tem os dois botões iguais", srcs.SequenceEqual(new[] { "App.xaml.cs" }), string.Join(", ", srcs));

        var cs = Read("src", "Views", "NoticeWindow.xaml.cs");
        var xaml = Read("src", "Views", "NoticeWindow.xaml");
        check("G1: a janela aplica o OkLook ao botão principal (estilo e Enter)",
            cs.Contains("var (style, isDefault) = OkLook(danger, Even);") && cs.Contains("OkBtn.IsDefault = isDefault;") && cs.Contains("Even = even && other != null;"), "");
        check("G1: Esc e fechar continuam a ser Don't send (o outro botão é o Cancel, e só o principal diz que sim)",
            xaml.Contains("x:Name=\"OtherBtn\" Content=\"Close\" Click=\"Other_Click\" IsCancel=\"True\"")
            && cs.Contains("void Other_Click(object sender, RoutedEventArgs e) { Accepted = false; Close(); }")
            && cs.Contains("Accepted = true;") && cs.IndexOf("Accepted = true;", StringComparison.Ordinal) > cs.IndexOf("async void Ok_Click", StringComparison.Ordinal), "");
        check("G1: o Esc conta como não enviar no portão", App.StatsGate(Array.Empty<string>(), () => false, Path.Combine(Path.GetTempPath(), "pickroute-g1-" + Guid.NewGuid().ToString("N") + ".json"))
            is { Go: true, JustAccepted: true, Off: true }, "");

        // os botões não mudam o que é enviado: quem respondeu ao aviso 5 não volta a ver
        check("G1: o NoticeVersion fica no 5 (os botões não mudam o que é enviado)", Telemetry.NoticeVersion == 5, Telemetry.NoticeVersion.ToString());
        check("G1: as frases do aviso citam o botão novo", Telemetry.NoticeShort.Contains("Don't send means nothing is sent, and the app works the same.")
            && Telemetry.NoticeChangedFor(4).Contains("(Don't send)") && Telemetry.NoticeChangedFor(1).Contains("(Don't send)")
            && !Telemetry.NoticeShort.Contains("Turn off") && !Telemetry.NoticeChangedFor(1).Contains("Turn off"), "");

        // as 4 línguas têm os dois botões, e o "Don't send" não é a palavra do "Turn off" (em turco "Kapat" é também "Close")
        foreach (var lang in new[] { "pt-BR", "es", "ru", "tr" })
        {
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Lang", lang + ".json"))!;
            check($"G1: {lang} tem Send stats e Don't send, diferentes do Turn off e um do outro",
                t.TryGetValue("Send stats", out var s) && t.TryGetValue("Don't send", out var d) && s != "" && d != "" && s != d && d != t["Turn off"]
                && !t.ContainsKey("Turn off sends nothing, and the app works the same.") && !t.ContainsKey("Accept"), lang);
            check($"G1: {lang} cita o Don't send nas frases do aviso",
                t.TryGetValue("Don't send means nothing is sent, and the app works the same.", out var m) && m.Contains(t["Don't send"].Trim('"'))
                && t.TryGetValue("Changed since you last accepted: the stats are no longer required. Turn them off here (Don't send) or any time in Settings > Send usage stats.", out var c)
                && c.Contains(t["Don't send"]), lang);
        }

        // nenhum texto para pessoas ficou com os botões de antes (o CHANGELOG e as notas das versões contam a história)
        var velhos = new[] { "Accept and Turn off", "Accept or Turn off", "counts as Turn off", "(Turn off)", "Turn off sends nothing" };
        var textos = new[] { "README.md", "site/llms.txt", "site/index.html", "site/is-it-safe/index.html", "docs/PRIVACY-AND-SECURITY.md", "docs/SMOKE.md", "tools/site-pages.mjs" }
            .Concat(new[] { "es", "pt-br", "ru", "tr" }.SelectMany(l => new[] { $"tools/i18n/{l}.json", $"site/{l}/index.html", $"site/{l}/is-it-safe/index.html" }));
        var ficaram = textos.Where(f => velhos.Any(Read(f.Split('/')).Contains)).ToList();
        check("G1: nenhum texto cita Accept e Turn off nas estatísticas", ficaram.Count == 0, string.Join(", ", ficaram));
        check("G1: o README, o llms.txt e a guia is-it-safe dizem os botões novos",
            new[] { "README.md", "site/llms.txt", "site/is-it-safe/index.html" }.All(f => Read(f.Split('/')).Contains("with Send stats and Don't send, before anything is sent")), "");
    }
}
