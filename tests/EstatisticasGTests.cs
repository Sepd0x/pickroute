#nullable enable
using System.IO;
using System.Reflection;
using System.Text.Json;
using SRT;
using SRT.Core;

// 28 nov., pacote G do plano de 28 nov. (as estatísticas). G1: o aviso com dois botões do mesmo peso, "Send stats" e "Don't send",
// nenhum azul, nenhum com o Enter; o Esc e fechar continuam a ser não enviar. Os outros avisos ficam com o botão azul. O que é enviado
// não muda com os botões, por isso o NoticeVersion fica no 5 e quem já respondeu não volta a ver o aviso.
// G4: o tr_, o tempo do 1.º arranque à 1.ª regra das regiões, em faixas como o tp_, uma vez por instalação. Também não volta a
// perguntar: os contadores novos do mesmo tipo de um item já nomeado (o tp_ na beta.9, o join, o tour_door_) entraram sempre sem
// aviso novo, e o aviso já diz "how long ... the start takes" e "a few counters ... in rough bands".
static class EstatisticasGTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static readonly BindingFlags Priv = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static void Call(string name)
    {
        var m = typeof(Telemetry).GetMethod(name, Priv, Type.EmptyTypes) ?? throw new Exception("sem " + name);
        if (m.Invoke(null, null) is Task t) t.Wait(TimeSpan.FromSeconds(10));
    }

    public static void Run(Action<string, bool, string> check)
    {
        Aviso(check);
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-g-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try { Regiao(check, tmp); }
        finally
        {
            // como o Estatisticas1_0Tests: desligadas e "por responder", para o resto da suite
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null!, null!, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static DateTime? FirstRunIn(string file) =>
        JsonDocument.Parse(File.ReadAllText(file)).RootElement.TryGetProperty("FirstRun", out var v) && v.ValueKind == JsonValueKind.String ? v.GetDateTime().ToUniversalTime() : null;

    // G4: tr_<faixa>, uma vez, só numa instalação cujo 1.º arranque foi com as estatísticas ligadas
    static void Regiao(Action<string, bool, string> check, string tmp)
    {
        check("G4: as faixas do tr_ (0-2, 2-10, 10-30, 30-120 min, mais)",
            new[] { 0, 1.9, 2, 9.9, 10, 29.9, 30, 119.9, 120, 6000 }.Select(m => Telemetry.RegionBand(TimeSpan.FromMinutes(m))).SequenceEqual(
                new[] { "lt2", "lt2", "2_10", "2_10", "10_30", "10_30", "30_120", "30_120", "gt120", "gt120" }), "");

        var sent = new List<string>();
        Telemetry.TestSend = (url, body) => { lock (sent) if (url.EndsWith("/v1", StringComparison.Ordinal)) sent.Add(body); return Task.FromResult(true); };
        (string, string, Dictionary<string, int>) Now() => ("game", "none", new());

        // uma instalação nova: o 1.º arranque guarda a hora, a 1.ª regra conta a faixa uma vez e sai no relatório seguinte
        var nova = Path.Combine(tmp, "nova.json");
        Telemetry.Start(false, Now, true, nova);
        Telemetry.FirstRunNow();
        var first = FirstRunIn(nova);
        check("G4: o 1.º arranque com as estatísticas ligadas guarda a hora no telemetry.json", first != null, File.ReadAllText(nova).Length.ToString());
        var band = first is DateTime f ? Telemetry.RegionRule(f.AddMinutes(5)) : null;
        var again = first is DateTime g ? Telemetry.RegionRule(g.AddMinutes(50)) : "x";
        check("G4: a 1.ª regra das regiões conta tr_ com os minutos desde o 1.º arranque, e só uma vez", band == "2_10" && again == null, $"{band} {again}");
        Telemetry.FirstRunNow();
        check("G4: um arranque seguinte não mexe na hora do 1.º", FirstRunIn(nova) == first, "");
        Call("Send");
        string one; lock (sent) one = string.Join("\n", sent);
        check("G4: o tr_ sai no relatório, como os outros contadores", one.Contains("\"tr_2_10\":1"), one.Length > 300 ? one[..300] : one);
        lock (sent) sent.Clear();
        Telemetry.Count("probe_g4");
        Set("LastSent", DateTime.MinValue);
        Call("Send");
        string two; lock (sent) two = string.Join("\n", sent);
        check("G4: e não volta a sair (fica marcado no telemetry.json)", two.Contains("probe_g4") && !two.Contains("tr_") && File.ReadAllText(nova).Contains("\"RegionTimed\": true"), two.Length > 300 ? two[..300] : two);
        Telemetry.SetOff(true);

        // uma instalação de antes da 1.1.0 (sem a hora do 1.º arranque): nunca manda tr_
        var antiga = Path.Combine(tmp, "antiga.json");
        File.WriteAllText(antiga, "{ \"Id\": \"0123456789abcdef0123456789abcdef\", \"Install\": true, \"FirstDay\": \"2026-11-01\" }");
        Telemetry.Start(false, Now, true, antiga);
        check("G4: uma instalação de antes da 1.1.0 não manda tr_", Telemetry.RegionRule(DateTime.UtcNow) == null && FirstRunIn(antiga) == null, "");
        Telemetry.SetOff(true);

        // desligadas antes da 1ª regra: o tempo já não se sabe, por isso nunca sai
        var off = Path.Combine(tmp, "desligou.json");
        Telemetry.Start(false, Now, true, off);
        Telemetry.FirstRunNow();
        Telemetry.SetOff(true);
        Telemetry.SetOff(false);
        check("G4: desligadas antes da 1.ª regra, o tr_ nunca sai", Telemetry.RegionRule(DateTime.UtcNow) == null, "");
        Telemetry.SetOff(true);

        // Don't send no 1.º arranque: nada guardado, nada contado
        var nunca = Path.Combine(tmp, "nunca.json");
        Telemetry.Start(false, Now, true, nunca, off: true);
        Telemetry.FirstRunNow();
        check("G4: com Don't send no 1.º arranque nada é guardado nem contado", Telemetry.RegionRule(DateTime.UtcNow) == null && !File.Exists(nunca), "");

        // a janela: a hora com o first_start, a regra depois de escrita e verificada (qualquer jogo, nunca no demo)
        var win = Read("src", "MainWindow.xaml.cs");
        var reg = Read("src", "Views", "MainWindow.Regions.cs");
        check("G4: a janela marca o 1.º arranque onde conta o first_start", win.Contains("if (stats.FirstStart && !_demo) { Telemetry.Count(\"first_start\"); Telemetry.FirstRunNow(); }"), "");
        var at = reg.IndexOf("if (rule != null && !_demo) Telemetry.RegionRule();", StringComparison.Ordinal);
        check("G4: a regra conta depois de escrita e lida de volta sem erro", at > reg.IndexOf("if (err == null)\n            {", StringComparison.Ordinal) && at > reg.IndexOf("Firewall.Verify(rule)", StringComparison.Ordinal) && at > 0, "");

        // o contrato do Worker tem as mesmas faixas
        var c = JsonDocument.Parse(Read("worker", "stats", "contract.json")).RootElement.GetProperty("bands").GetProperty("tr").EnumerateArray().Select(x => x.GetString()).ToList();
        check("G4: o contrato do Worker tem as cinco faixas do tr_", c.SequenceEqual(new[] { "lt2", "2_10", "10_30", "30_120", "gt120" }), string.Join(",", c));
    }

    static void Set(string field, object value)
    {
        var st = typeof(Telemetry).GetField("_st", Priv)!.GetValue(null)!;
        st.GetType().GetProperty(field)!.SetValue(st, value);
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
