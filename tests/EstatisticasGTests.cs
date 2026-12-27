#nullable enable
using System.IO;
using System.Reflection;
using System.Text.Json;
using SRT;
using SRT.Core;

// As estatísticas. O aviso com dois botões do mesmo peso, "Send stats" e "Don't send",
// nenhum azul, nenhum com o Enter; o Esc e fechar continuam a ser não enviar. Os outros avisos ficam com o botão azul. O que é enviado
// não muda com os botões, por isso o NoticeVersion fica no 5 e quem já respondeu não volta a ver o aviso.
// Settings > Privacy > See what is sent, o próximo envio tal como sai, do mesmo código. O docs/TELEMETRY.md, campo a campo,
// verificado contra o código (cada campo e contador tem a sua linha, nenhuma linha órfã).
// O tr_, o tempo do 1.º arranque à 1.ª regra das regiões, em faixas como o tp_, uma vez por instalação. Também não volta a
// perguntar: os contadores novos do mesmo tipo de um item já nomeado (o tp_ na beta.9, o join, o tour_door_) entraram sempre sem
// aviso novo, e o aviso já diz "how long ... the start takes" e "a few counters ... in rough bands".
static class EstatisticasGTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static readonly BindingFlags Priv = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static void Call(string name)
    {
        var m = typeof(Telemetry).GetMethods(Priv).FirstOrDefault(x => x.Name == name) ?? throw new Exception("sem " + name);
        var args = m.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        if (m.Invoke(null, args) is Task t) t.Wait(TimeSpan.FromSeconds(10));
    }

    public static void Run(Action<string, bool, string> check)
    {
        Aviso(check);
        Lista(check);
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-g-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try { Regiao(check, tmp); Ver(check, tmp); }
        finally
        {
            // como o Estatisticas1_0Tests: desligadas e "por responder", para o resto da suite
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.SettingsFrom(null!); Telemetry.RegionsFrom(null!); Telemetry.LiveFrom(null!);
            Telemetry.Start(false, () => (null!, null!, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static DateTime? FirstRunIn(string file) =>
        JsonDocument.Parse(File.ReadAllText(file)).RootElement.TryGetProperty("FirstRun", out var v) && v.ValueKind == JsonValueKind.String ? v.GetDateTime().ToUniversalTime() : null;

    // tr_<faixa>, uma vez, só numa instalação cujo 1.º arranque foi com as estatísticas ligadas
    static void Regiao(Action<string, bool, string> check, string tmp)
    {
        check("tr_: as faixas do tr_ (0-2, 2-10, 10-30, 30-120 min, mais)",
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
        check("tr_: o 1.º arranque com as estatísticas ligadas guarda a hora no telemetry.json", first != null, File.ReadAllText(nova).Length.ToString());
        var band = first is DateTime f ? Telemetry.RegionRule(f.AddMinutes(5)) : null;
        var again = first is DateTime g ? Telemetry.RegionRule(g.AddMinutes(50)) : "x";
        check("tr_: a 1.ª regra das regiões conta tr_ com os minutos desde o 1.º arranque, e só uma vez", band == "2_10" && again == null, $"{band} {again}");
        Telemetry.FirstRunNow();
        check("tr_: um arranque seguinte não mexe na hora do 1.º", FirstRunIn(nova) == first, "");
        Call("Send");
        string one; lock (sent) one = string.Join("\n", sent);
        check("tr_: o tr_ sai no relatório, como os outros contadores", one.Contains("\"tr_2_10\":1"), one.Length > 300 ? one[..300] : one);
        lock (sent) sent.Clear();
        Telemetry.Count("probe_g4");
        Set("LastSent", DateTime.MinValue);
        Call("Send");
        string two; lock (sent) two = string.Join("\n", sent);
        check("tr_: e não volta a sair (fica marcado no telemetry.json)", two.Contains("probe_g4") && !two.Contains("tr_") && File.ReadAllText(nova).Contains("\"RegionTimed\": true"), two.Length > 300 ? two[..300] : two);
        Telemetry.SetOff(true);

        // uma instalação de antes da 1.1.0 (sem a hora do 1.º arranque): nunca manda tr_
        var antiga = Path.Combine(tmp, "antiga.json");
        File.WriteAllText(antiga, "{ \"Id\": \"0123456789abcdef0123456789abcdef\", \"Install\": true, \"FirstDay\": \"2026-11-01\" }");
        Telemetry.Start(false, Now, true, antiga);
        check("tr_: uma instalação de antes da 1.1.0 não manda tr_", Telemetry.RegionRule(DateTime.UtcNow) == null && FirstRunIn(antiga) == null, "");
        Telemetry.SetOff(true);

        // desligadas antes da 1ª regra: o tempo já não se sabe, por isso nunca sai
        var off = Path.Combine(tmp, "desligou.json");
        Telemetry.Start(false, Now, true, off);
        Telemetry.FirstRunNow();
        Telemetry.SetOff(true);
        Telemetry.SetOff(false);
        check("tr_: desligadas antes da 1.ª regra, o tr_ nunca sai", Telemetry.RegionRule(DateTime.UtcNow) == null, "");
        Telemetry.SetOff(true);

        // Don't send no 1.º arranque: nada guardado, nada contado
        var nunca = Path.Combine(tmp, "nunca.json");
        Telemetry.Start(false, Now, true, nunca, off: true);
        Telemetry.FirstRunNow();
        check("tr_: com Don't send no 1.º arranque nada é guardado nem contado", Telemetry.RegionRule(DateTime.UtcNow) == null && !File.Exists(nunca), "");

        // a janela: a hora com o first_start, a regra depois de escrita e verificada (qualquer jogo, nunca no demo)
        var win = Read("src", "MainWindow.xaml.cs");
        var reg = Read("src", "Views", "MainWindow.Regions.cs");
        check("tr_: a janela marca o 1.º arranque onde conta o first_start", win.Contains("if (stats.FirstStart && !_demo) { Telemetry.Count(\"first_start\"); Telemetry.FirstRunNow(); }"), "");
        var at = reg.IndexOf("if (rule != null && !_demo) Telemetry.RegionRule();", StringComparison.Ordinal);
        check("tr_: a regra conta depois de escrita e lida de volta sem erro", at > reg.IndexOf("if (err == null)\n            {", StringComparison.Ordinal) && reg.IndexOf("Regions.WriteRule(rule, game,", StringComparison.Ordinal) is var escreve and > 0 && at > escreve, "");

        // o contrato do Worker tem as mesmas faixas
        var c = JsonDocument.Parse(Read("worker", "stats", "contract.json")).RootElement.GetProperty("bands").GetProperty("tr").EnumerateArray().Select(x => x.GetString()).ToList();
        check("tr_: o contrato do Worker tem as cinco faixas do tr_", c.SequenceEqual(new[] { "lt2", "2_10", "10_30", "30_120", "gt120" }), string.Join(",", c));
    }

    // Settings > Privacy > See what is sent: o próximo envio tal como vai sair, do mesmo código, e nada muda por o ver
    static void Ver(Action<string, bool, string> check, string tmp)
    {
        var sent = new List<(string Url, string Body)>();
        Telemetry.TestSend = (url, body) => { lock (sent) sent.Add((url, body)); return Task.FromResult(true); };
        (string, string, Dictionary<string, int>) Now() => ("cs2open", "usb", new() { ["servers"] = 7, ["regions_blocked"] = 2 });
        Telemetry.SettingsFrom(() => new List<string> { "CloseToTray" });
        Telemetry.RegionsFrom(() => new[] { "fra", "mad" });
        Telemetry.LiveFrom(() => ("settings", false, true, false));

        check("See what is sent: antes de responder ao aviso não há nada para mostrar", Run0(() => { Telemetry.Start(false, Now, false, Path.Combine(tmp, "sem.json")); return Telemetry.NextSends() == null; }), "");

        var file = Path.Combine(tmp, "ver.json");
        Telemetry.Start(false, Now, true, file);
        Telemetry.Count("probe_ver");
        Telemetry.Click("ChangeIp_Click");
        Call("Send");   // o primeiro relatório do dia (leva os extras); o seguinte é o que se compara
        Telemetry.Count("probe_ver2");
        Set("LastSent", new DateTime(2026, 11, 28, 13, 5, 0, DateTimeKind.Utc));
        Call("Save");
        var before = File.ReadAllText(file);
        lock (sent) sent.Clear();
        var p = Telemetry.NextSends();
        check("See what is sent: ver não envia, não grava e não conta nada", p != null && sent.Count == 0 && File.ReadAllText(file) == before, "");
        check("See what is sent: ligado, diz que está ligado e a hora do último envio", p!.On && p.LastSent == new DateTime(2026, 11, 28, 13, 5, 0, DateTimeKind.Utc)
            && MainWindow.StatsPreviewHeadText(p, DateTime.UtcNow).StartsWith("Usage stats are on.") && MainWindow.StatsPreviewHeadText(p, DateTime.UtcNow).Contains("Last report sent: "), "");
        Call("Send");
        string report; lock (sent) report = sent.Where(x => x.Url.EndsWith("/v1", StringComparison.Ordinal)).Select(x => x.Body).FirstOrDefault() ?? "";
        check("See what is sent: o relatório mostrado é o que sai a seguir, byte a byte", report != "" && report == p.Report && p.Report.Contains("probe_ver2"), report.Length > 200 ? report[..200] : report);
        lock (sent) sent.Clear();
        Call("SendLive");
        string live; lock (sent) live = sent.Where(x => x.Url.EndsWith("/live", StringComparison.Ordinal)).Select(x => x.Body).FirstOrDefault() ?? "";
        check("See what is sent: o sinal de 15 minutos mostrado é o que sai", live != "" && live == Telemetry.NextSends()!.Live, live);
        var env = Telemetry.NextSends()!.Env;
        check("See what is sent: o relatório de configuração mostrado não tem ID nem país", env.Contains("\"v\":1") && !env.Contains("\"id\"") && !env.Contains("country"), env);

        // desligadas: diz que nada sai e mostra o que sairia, sem enviar
        Telemetry.SetOff(true);
        lock (sent) sent.Clear();
        var off = Telemetry.NextSends();
        check("See what is sent: desligadas, diz que nada sai e mostra o que sairia", off != null && !off.On && sent.Count == 0 && off.Report.Contains("\"id\":")
            && MainWindow.StatsPreviewHeadText(off, DateTime.UtcNow).StartsWith("Usage stats are off: no usage stats are sent (or counted). This is what would go out if you turned them on."), "");
        check("See what is sent: sem nenhum envio ainda, diz isso", MainWindow.StatsPreviewHeadText(off with { LastSent = null }, DateTime.UtcNow).EndsWith("No report sent yet."), "");

        // o texto da caixa: os três corpos com o seu nome, indentados mas com os mesmos campos e valores
        var body = MainWindow.StatsPreviewBody(p);
        var blocks = body.Split("\n\n");
        bool Same(string a, string b) => System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(a), System.Text.Json.Nodes.JsonNode.Parse(b));
        check("See what is sent: a caixa tem os três envios com o seu nome, e cada JSON é o que sai",
            blocks.Length == 3 && blocks[0].StartsWith("Report (") && blocks[1].StartsWith("15-minute signal") && blocks[2].StartsWith("Setup report")
            && Same(blocks[0][(blocks[0].IndexOf('\n') + 1)..], p.Report) && Same(blocks[1][(blocks[1].IndexOf('\n') + 1)..], p.Live) && Same(blocks[2][(blocks[2].IndexOf('\n') + 1)..], p.Env), "");

        // o mesmo código: o relatório, o sinal e o apagar passam pelas funções que a pré-visualização usa
        var t = Read("src", "Core", "Telemetry.cs");
        check("See what is sent: o envio e a pré-visualização usam o mesmo Compose, LiveBody e EnvBody",
            t.Contains("return Compose(_st, input, exit, _st.Minutes, _st.Screens, DateTime.UtcNow);") && t.Contains("var report = Compose(st, input, false, minutes, screens, now, ActiveWith(st.Active, now)).Body;")
            && t.Contains("await Post(LiveBody(id, mode, link, screen, cs2, prot, tray, Dev || _st.Mine)") && t.Contains("var liveBody = LiveBody(")
            && t.Contains("if (!await Post(ForgetBody(id),") && t.Contains("var body = EnvBody(") && t.Contains("var env = EnvBody("), "");
        var x = Read("src", "MainWindow.xaml");
        var privacy = x[x.IndexOf("Header=\"Privacy\"", StringComparison.Ordinal)..x.IndexOf("Header=\"Pages\"", StringComparison.Ordinal)];
        check("See what is sent: Settings > Privacy tem See what is sent e a caixa só de leitura",
            privacy.Contains("x:Name=\"StatsSeeBtn\" Click=\"StatsSee_Click\"") && privacy.Contains("Content=\"See what is sent\"")
            && privacy.Contains("x:Name=\"StatsPreviewText\" IsReadOnly=\"True\"") && privacy.Contains("x:Name=\"StatsPreview\" Margin=\"0,0,0,12\" Visibility=\"Collapsed\""), "");
        var w = Read("src", "Views", "MainWindow.Telemetry.cs");
        check("See what is sent: o interruptor atualiza o que está aberto, e o demo mostra um exemplo pelo mesmo código",
            w.Contains("if (StatsPreview.Visibility == Visibility.Visible) ShowStatsPreview();") && w.Contains("var p = _demo ? Telemetry.DemoSends(TelemetryNow) : Telemetry.NextSends();"), "");
        var demo = Telemetry.DemoSends(Now);
        check("See what is sent: o exemplo do demo tem um ID de exemplo e o que a janela do demo diz", demo.Report.Contains("\"id\":\"0123456789abcdef0123456789abcdef\"") && demo.Report.Contains("\"mode\":\"cs2open\""), "");
    }

    static bool Run0(Func<bool> f) { try { return f(); } catch { return false; } }

    // docs/TELEMETRY.md, a lista pública campo a campo, como o DesignSyncTests faz com os tokens: cada campo que a app envia tem
    // a sua linha na secção do seu pedido, cada contador do código tem a sua, e nenhuma linha fala de um que já não existe.
    static void Lista(Action<string, bool, string> check)
    {
        var doc = Read("docs", "TELEMETRY.md");
        var secs = doc.Split("\n## ").Skip(1).ToDictionary(s => s[..s.IndexOf('\n')].Trim(), s => s);
        static List<string> Rows(string sec) => System.Text.RegularExpressions.Regex.Matches(sec, @"^\| `([^`|]+)`", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();
        static List<string> Fields(string json) => JsonDocument.Parse(json).RootElement.EnumerateObject().Select(p => p.Name).ToList();

        // os corpos, com todos os campos preenchidos, saídos das funções que os enviam
        var full = new Telemetry.Report
        {
            Id = new string('a', 32), App = "1.1.0", Os = "10.0.26100.0", Mode = "game", Link = "usb", Age = "2-3", Data = "lt250m", Minutes = 5, Dev = false,
            Exit = true, Install = true, Active7 = 3, Clicks = new() { ["ChangeIp_Click"] = 1 }, Counts = new() { ["app_start"] = 1 },
            Heat = new() { ["regions|c|s1,1"] = 1 }, Screens = new() { ["regions"] = 2 }, Paths = new() { ["connection>regions"] = 1 },
            Errors = new() { new Telemetry.ErrorItem { Type = "E", At = "A.B", N = 1 } }, Settings = new() { "Mode" }, Regions = new() { "fra" },
        };
        var bodies = new (string Section, List<string> Sent)[]
        {
            ("The report", Fields(Telemetry.Body(full))),
            ("The 15-minute signal", Fields(Telemetry.LiveBody(new string('a', 32), "game", "usb", "regions", true, true, false, false))),
            ("The setup report", Fields(Telemetry.EnvBody("pt", 1240, 1.25, 26100, null, false))),
            ("Delete my stats", Fields(Telemetry.ForgetBody(new string('a', 32)))),
            ("Did Pickroute work on this phone?", Fields(PhoneAsk.Body(new PhoneFacts("samsung", "SM-S918B", "android", "14", "usb"), false, "tetheroff", false))),
        };
        foreach (var (section, sent) in bodies)
        {
            var rows = secs.TryGetValue(section, out var sec) ? Rows(sec) : new();
            var missing = sent.Except(rows).ToList();
            var gone = rows.Except(sent).ToList();
            check($"TELEMETRY.md: {section}: cada campo enviado tem a sua linha no docs/TELEMETRY.md", rows.Count > 0 && missing.Count == 0, string.Join(", ", missing));
            check($"TELEMETRY.md: {section}: nenhuma linha fala de um campo que já não é enviado", gone.Count == 0, string.Join(", ", gone));
        }

        // os contadores: os nomes que o código conta (as chamadas a Count, as listas que lhes dão os nomes e os tamanhos das listas)
        var counted = CountersInCode();
        var c = JsonDocument.Parse(Read("worker", "stats", "contract.json")).RootElement.GetProperty("bands");
        var families = c.EnumerateObject().Select(p => p.Name + "_").ToList();
        var table = secs.TryGetValue("Counters", out var cs) ? cs[..cs.IndexOf("\n\nThe server keeps", StringComparison.Ordinal)] : "";
        var tokens = table.Split('\n').Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .SelectMany(l => System.Text.RegularExpressions.Regex.Matches(l.Split('|')[1], "`([^`]+)`").Select(m => m.Groups[1].Value)).ToList();
        var bases = tokens.Select(t => System.Text.RegularExpressions.Regex.Replace(t, @"<[^>]*>.*$", "")).ToList();
        bool Listed(string name) => name.EndsWith('_') ? bases.Any(b => b.StartsWith(name, StringComparison.Ordinal)) : bases.Any(b => b == name || (b.EndsWith('_') && name.StartsWith(b, StringComparison.Ordinal)));
        var semLinha = counted.Concat(families).Distinct().Where(n => !Listed(n)).OrderBy(n => n).ToList();
        check("TELEMETRY.md: os contadores do código estão todos no docs/TELEMETRY.md", counted.Count > 60 && semLinha.Count == 0, string.Join(", ", semLinha));
        var orfas = bases.Where(b => !counted.Contains(b) && !families.Contains(b) && !counted.Any(n => n.EndsWith('_') && b.StartsWith(n, StringComparison.Ordinal))).ToList();
        check("TELEMETRY.md: nenhuma linha dos contadores fala de um que o código já não conta", tokens.Count > 60 && orfas.Count == 0, string.Join(", ", orfas));
        check("TELEMETRY.md: o tr_ novo está na lista, com as suas faixas", table.Contains("| `tr_<band>` |") && table.Contains("`lt2`, `2_10`, `10_30`, `30_120`, `gt120`"), "");

        // ligada do README, da guia is-it-safe (7 línguas) e da Settings > Privacy; cada língua traduz o nome da ligação, o inglês fica
        check("TELEMETRY.md: o README liga a lista", Read("README.md").Contains("[docs/TELEMETRY.md](docs/TELEMETRY.md)"), "");
        foreach (var l in new[] { "", "pt-br/", "es/", "ru/", "tr/", "de/", "pl/" })
            check($"TELEMETRY.md: a guia is-it-safe {(l == "" ? "en" : l.TrimEnd('/'))} liga a lista", Read(("site/" + l + "is-it-safe/index.html").Split('/')) is var safe
                && (l != "" ? safe.Contains("/blob/main/docs/TELEMETRY.md\">") : safe.Contains("/blob/main/docs/TELEMETRY.md\">What the usage stats send</a>")), "");
        check("TELEMETRY.md: a Settings > Privacy diz onde está a lista", Read("src", "MainWindow.xaml").Contains("docs/TELEMETRY.md lists every field."), "");
    }

    /// <summary>
    /// Os nomes de contadores no código: o que vai a Count(...) (até ao ";"), as linhas do Telemetry.cs que fazem listas de nomes
    /// (list.Add, new List&lt;string&gt;, Counts["…"], "chk_"), as funções que dão nomes à janela (IphoneChangeCounts, ClosedCounts,
    /// TourCounts, DoorCount, SetUpPhoneCount) e as chaves dos tamanhos das listas (TelemetryNow). Um nome a acabar em "_" é uma família.
    /// </summary>
    static HashSet<string> CountersInCode()
    {
        var lit = new System.Text.RegularExpressions.Regex("\\$?\"([a-z][a-z0-9]*(?:_[a-z0-9]*)*)");
        var set = new HashSet<string>();
        void Take(string text) { foreach (System.Text.RegularExpressions.Match m in lit.Matches(text)) set.Add(m.Groups[1].Value); }
        static string Code(string line) { var i = line.IndexOf("//", StringComparison.Ordinal); return i < 0 ? line : line[..i]; }
        static string Body(string src, string from) { var at = src.IndexOf(from, StringComparison.Ordinal); if (at < 0) return ""; var end = src.IndexOf("\n\n", at, StringComparison.Ordinal); return end < 0 ? src[at..] : src[at..end]; }
        var root = Path.Combine(Repo, "src");
        foreach (var f in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, f);
            if (rel.StartsWith("Privado", StringComparison.Ordinal) || rel.StartsWith("obj", StringComparison.Ordinal) || rel.StartsWith("bin", StringComparison.Ordinal)) continue;
            var src = File.ReadAllText(f).Replace("\r\n", "\n");
            var tele = rel == Path.Combine("Core", "Telemetry.cs");
            foreach (var raw in src.Split('\n'))
            {
                var line = Code(raw);
                foreach (var at in new[] { "Telemetry.Count(" }.Concat(tele ? new[] { " Count(", "(Count(" } : Array.Empty<string>()))
                    for (var i = line.IndexOf(at, StringComparison.Ordinal); i >= 0; i = line.IndexOf(at, i + 1, StringComparison.Ordinal))
                    {
                        var end = line.IndexOf(';', i);
                        Take(end < 0 ? line[i..] : line[i..end]);
                    }
                if (tele && (line.Contains("list.Add(") || line.Contains("new List<string> {") || line.Contains("Counts[\"") || line.Contains("\"chk_\""))) Take(line);
            }
            foreach (var fn in new[] { "public static List<string> IphoneChangeCounts(", "public static string[] ClosedCounts(", "public static string[] TourCounts(", "public static string DoorCount(", "public const string SetUpPhoneCount", "public const string ClosedCount", "public static string SetupCount(" })
                Take(string.Join("\n", Body(src, fn).Split('\n').Select(Code)));
            var now = Body(src, "(string, string, Dictionary<string, int>) TelemetryNow()");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(now, "\\[\"([a-z_]+)\"\\]")) set.Add(m.Groups[1].Value);
        }
        return set;
    }

    static void Set(string field, object value)
    {
        var st = typeof(Telemetry).GetField("_st", Priv)!.GetValue(null)!;
        st.GetType().GetProperty(field)!.SetValue(st, value);
    }

    static void Aviso(Action<string, bool, string> check)
    {
        check("Aviso das estatísticas: dois botões iguais são o Btn cinzento e nenhum é do Enter", NoticeWindow.OkLook(danger: false, even: true) == ("Btn", false), "");
        check("Aviso das estatísticas: os outros avisos ficam com o azul (Primary do XAML) e o Enter", NoticeWindow.OkLook(false, false) == (null, true), "");
        check("Aviso das estatísticas: apagar continua vermelho, com o Enter", NoticeWindow.OkLook(true, false) == ("DangerStrong", true), "");

        var app = Read("src", "App.xaml.cs");
        check("Aviso das estatísticas: o aviso das estatísticas diz Send stats e Don't send, com os dois iguais",
            app.Contains("Loc.T(\"Send stats\"), Loc.T(\"Don't send\"), more: Telemetry.NoticeList, even: true)") && !app.Contains("Loc.T(\"Accept\")"), "");
        var srcs = Directory.GetFiles(Path.Combine(Repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("even: true")).Select(Path.GetFileName).ToList();
        // 1.1.2: a pergunta do relatório de crash também é um envio que a pessoa autoriza, com Send e Don't send do mesmo peso
        check("Aviso das estatísticas: só o aviso das estatísticas e a pergunta do relatório de crash têm os dois botões iguais", srcs.OrderBy(x => x).SequenceEqual(new[] { "App.xaml.cs", "MainWindow.CrashReport.cs" }), string.Join(", ", srcs));

        var cs = Read("src", "Views", "NoticeWindow.xaml.cs");
        var xaml = Read("src", "Views", "NoticeWindow.xaml");
        check("Aviso das estatísticas: a janela aplica o OkLook ao botão principal (estilo e Enter)",
            cs.Contains("var (style, isDefault) = OkLook(danger, Even);") && cs.Contains("OkBtn.IsDefault = isDefault;") && cs.Contains("Even = even && other != null;"), "");
        check("Aviso das estatísticas: Esc e fechar continuam a ser Don't send (o outro botão é o Cancel, e só o principal diz que sim)",
            xaml.Contains("x:Name=\"OtherBtn\" Content=\"Close\" Click=\"Other_Click\" IsCancel=\"True\"")
            && cs.Contains("void Other_Click(object sender, RoutedEventArgs e) { Accepted = false; Close(); }")
            && cs.Contains("Accepted = true;") && cs.IndexOf("Accepted = true;", StringComparison.Ordinal) > cs.IndexOf("async void Ok_Click", StringComparison.Ordinal), "");
        check("Aviso das estatísticas: o Esc conta como não enviar no portão", App.StatsGate(Array.Empty<string>(), () => false, Path.Combine(Path.GetTempPath(), "pickroute-g1-" + Guid.NewGuid().ToString("N") + ".json"))
            is { Go: true, JustAccepted: true, Off: true }, "");

        // os botões não mudam o que é enviado: quem respondeu ao aviso 5 não volta a ver
        check("Aviso das estatísticas: o NoticeVersion fica no 5 (os botões não mudam o que é enviado)", Telemetry.NoticeVersion == 5, Telemetry.NoticeVersion.ToString());
        check("Aviso das estatísticas: as frases do aviso citam o botão novo", Telemetry.NoticeShort.Contains(Telemetry.NoticeDontSend)
            && Telemetry.NoticeChangedFor(4).Contains("(Don't send)") && Telemetry.NoticeChangedFor(1).Contains("(Don't send)")
            && !Telemetry.NoticeShort.Contains("Turn off") && !Telemetry.NoticeChangedFor(1).Contains("Turn off"), "");

        // as 4 línguas têm os dois botões, e o "Don't send" não é a palavra do "Turn off" (em turco "Kapat" é também "Close")
        foreach (var lang in LocTests.Translated)
        {
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Lang", lang + ".json"))!;
            check($"Aviso das estatísticas: {lang} tem Send stats e Don't send, diferentes do Turn off e um do outro",
                t.TryGetValue("Send stats", out var s) && t.TryGetValue("Don't send", out var d) && s != "" && d != "" && s != d && d != t["Turn off"]
                && !t.ContainsKey("Turn off sends nothing, and the app works the same.") && !t.ContainsKey("Accept"), lang);
            check($"Aviso das estatísticas: {lang} cita o Don't send nas frases do aviso",
                t.TryGetValue(Telemetry.NoticeDontSend, out var m) && m.Contains(t["Don't send"].Trim('"'))
                && t.TryGetValue("Changed since you last accepted: the stats are no longer required. Turn them off here (Don't send) or any time in Settings > Privacy > Send usage stats.", out var c)
                && c.Contains(t["Don't send"]), lang);
        }

        // nenhum texto para pessoas ficou com os botões de antes (o CHANGELOG e as notas das versões contam a história)
        var velhos = new[] { "Accept and Turn off", "Accept or Turn off", "counts as Turn off", "(Turn off)", "Turn off sends nothing" };
        var textos = new[] { "README.md", "site/llms.txt", "site/index.html", "site/is-it-safe/index.html", "docs/PRIVACY-AND-SECURITY.md", "docs/SMOKE.md", "tools/site-pages.mjs" }
            .Concat(new[] { "es", "pt-br", "ru", "tr", "de", "pl" }.SelectMany(l => new[] { $"tools/i18n/{l}.json", $"site/{l}/index.html", $"site/{l}/is-it-safe/index.html" }));
        var ficaram = textos.Where(f => velhos.Any(Read(f.Split('/')).Contains)).ToList();
        check("Aviso das estatísticas: nenhum texto cita Accept e Turn off nas estatísticas", ficaram.Count == 0, string.Join(", ", ficaram));
        check("Aviso das estatísticas: o README, o llms.txt e a guia is-it-safe dizem os botões novos",
            new[] { "README.md", "site/llms.txt", "site/is-it-safe/index.html" }.All(f => Read(f.Split('/')).Contains("with Send stats and Don't send, before any usage stats are sent")), "");
    }
}
