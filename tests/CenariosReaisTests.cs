using System.IO;
using SRT;
using SRT.Core;

// Erros achados a simular o que quem usa a app faz de verdade (ordem diferente, o hotspot depois do cabo, uma conta escondida,
// um ficheiro que um crash deixou vazio, instalar por cima de uma cópia antiga). Um teste por erro, pelo que a app faz, com
// telemóveis, pastas e definições de mentira: nada sai deste PC.
static class CenariosReaisTests
{
    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static async Task Guarded(Action<string, bool, string> check, string name, Func<Task> test)
    {
        try { await test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        await Guarded(check, "Cenário: Change IP no hotspot com o método Airplane mode escolhido", () => AviaoNoHotspot(check));
        await Guarded(check, "Cenário: conta escondida e a sync ao entrar", () => { ContaEscondidaAoEntrar(check); return Task.CompletedTask; });
        await Guarded(check, "Cenário: ficheiro de config vazio na origem", () => { OrigemVazia(check); return Task.CompletedTask; });
        await Guarded(check, "Cenário: instalar por cima de uma cópia antiga com dados", () => { InstalarCopiaAntiga(check); return Task.CompletedTask; });
    }

    // Quem usou o cabo escolheu "Airplane mode" nas definições; depois passou para o hotspot do telemóvel (o cabo só para o ADB) e
    // carregou em Change IP. O modo avião desliga o Wi-Fi do telemóvel e o hotspot com ele: o PC ficava sem ligação a cada tentativa
    // e o Android não volta a ligar o hotspot sozinho.
    static async Task AviaoNoHotspot(Action<string, bool, string> check)
    {
        var ciclos = new List<Adb.Method>();
        var textos = new List<string>();
        string recusa = null;   // o erro do ciclo de dados (null: correu bem)
        IpChangeRun.Ops Ops() => new()
        {
            Cycle = (m, _) => { ciclos.Add(m); return Task.FromResult((m == Adb.Method.MobileData ? recusa : null, m)); },
            WaitIp = (_, _) => Task.FromResult("198.51.100.77"),
            Tether = (_, _) => Task.FromResult(true),
            Measure = (_, _, _, _) => Task.FromResult<LinkQuality>(null),
            Progress = textos.Add,
        };
        var r = await IpChangeRun.Run(new(Adb.Method.Airplane, 3, 1, Hotspot: true, "203.0.113.10", [], false, false), Ops(), CancellationToken.None);
        check("Cenário: no hotspot o Change IP nunca usa o modo avião, também com Airplane mode escolhido nas definições",
            ciclos.Count > 0 && !ciclos.Contains(Adb.Method.Airplane) && r.Got == "198.51.100.77", $"ciclos: {string.Join(" ", ciclos)}, IP {r.Got}");
        check("Cenário: e o progresso não diz \"airplane mode\" numa tentativa que desliga os dados",
            textos.Count > 0 && !textos.Any(t => t.Contains("airplane", StringComparison.OrdinalIgnoreCase)), string.Join(" | ", textos));

        // O telemóvel recusa os dados: no hotspot não tenta outra vez em modo avião (o escolhido nas definições)
        ciclos.Clear();
        recusa = Adb.Refused + "svc: not found";
        r = await IpChangeRun.Run(new(Adb.Method.Airplane, 3, 1, Hotspot: true, "203.0.113.10", [], false, false), Ops(), CancellationToken.None);
        check("Cenário: no hotspot, dados recusados não voltam a tentar em modo avião",
            !ciclos.Contains(Adb.Method.Airplane) && r.Error != null, $"ciclos: {string.Join(" ", ciclos)}, erro {r.Error}");

        // No cabo o escolhido continua a valer
        ciclos.Clear();
        recusa = null;
        await IpChangeRun.Run(new(Adb.Method.Airplane, 3, 1, Hotspot: false, "203.0.113.10", [], false, false), Ops(), CancellationToken.None);
        check("Cenário: no cabo, Airplane mode escolhido continua a ir em modo avião", ciclos.SequenceEqual([Adb.Method.Airplane]), string.Join(" ", ciclos));

        // E o próprio Adb.Cycle: com o modo avião proibido (o hotspot) nada de "airplane-mode" chega ao telemóvel
        var enviados = new List<string>();
        Task<ProcResult> Shell(string cmd) { enviados.Add(cmd); return Task.FromResult(new ProcResult(0, "")); }
        var (erro, usado) = await Adb.Cycle("adb", "R58M12345AB", Adb.Method.Airplane, 0, allowAirplane: false, shell: Shell);
        check("Cenário: Adb.Cycle com o modo avião proibido (hotspot) desliga e liga os dados em vez do modo avião",
            erro == null && usado == Adb.Method.MobileData && enviados.SequenceEqual(["svc data disable", "svc data enable"]), string.Join(" | ", enviados));
    }

    // Sync "From a main account" com "on login": a pessoa esconde uma conta (muitas vezes de outra pessoa no mesmo PC) e depois entra
    // nela pelo Show hidden. Uma conta escondida "never" entra nas Configs, mas a entrada copiava-lhe a config da main.
    static void ContaEscondidaAoEntrar(Action<string, bool, string> check)
    {
        const string M = "76561198000000101", A = "76561198000000102", H = "76561198000000103";
        var visiveis = new[] { M, A };
        var escondida = Cs2Config.Plan(CfgMode.Main, M, null, null, CfgTrigger.Login, H, visiveis, new List<string>(), new[] { "crosshair" });
        var normal = Cs2Config.Plan(CfgMode.Main, M, null, null, CfgTrigger.Login, A, visiveis, new List<string>(), new[] { "crosshair" });
        var anterior = Cs2Config.Plan(CfgMode.Previous, null, A, null, CfgTrigger.Login, H, visiveis, new List<string>(), new[] { "binds" });
        check("Cenário: entrar numa conta escondida não lhe copia a config (main ou a anterior), e uma conta da lista continua a receber",
            escondida.Count == 0 && anterior.Count == 0 && normal.Count == 1 && normal[0].Target == A, $"escondida {escondida.Count}+{anterior.Count} trabalho(s), visível {normal.Count}");
    }

    // O CS2 crasha ou falta a luz e um ficheiro de config fica com 0 bytes (ou só zeros). Esse ficheiro passa a ser "a última mudança"
    // e a cópia levava-o inteiro para as outras contas: binds, vídeo ou HUD voltavam aos de origem do CS2.
    static void OrigemVazia(Action<string, bool, string> check)
    {
        const string A = "76561198000000111", B = "76561198000000112";
        var root = Path.Combine(Path.GetTempPath(), "pickroute-cenarios-cfg-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var ud = Path.Combine(root, "userdata");
            var keys = Cs2Config.PathsOf(CfgPart.Keys).Local;
            var video = Cs2Config.PathsOf(CfgPart.Video).Local;
            var convars = Cs2Config.PathsOf(CfgPart.Convars).Local;
            string Ficheiro(string id, string rel) => Path.Combine(ud, Cs2Config.Id32(id), "730", rel);
            void Escreve(string id, string rel, string text) { Directory.CreateDirectory(Path.GetDirectoryName(Ficheiro(id, rel))!); File.WriteAllText(Ficheiro(id, rel), text); }
            var binds = Cs2Config.Crlf("\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"+jump\"\n\t}\n}\n");
            var ecra = Cs2Config.Crlf("\"video.cfg\"\n{\n\t\"setting.defaultres\"\t\t\"1920\"\n\t\"setting.defaultresheight\"\t\t\"1080\"\n}\n");
            var mira = Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"cl_crosshairsize\"\t\t\"2\"\n\t\t\"sensitivity\"\t\t\"1.2\"\n\t}\n}\n");
            Escreve(A, keys, "");               // o ficheiro que o crash deixou vazio
            Escreve(A, convars, "\0\0\0\0");    // e um só com zeros (falta de luz)
            Escreve(A, video, ecra);            // o resto da conta está bom
            Escreve(B, keys, binds);
            Escreve(B, convars, mira);
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "configs")) { Cs2Running = () => false };
            var r = store.Push(new CfgJob { SourceId = A, Target = B, Categories = new() { "binds" }, Reason = CfgTrigger.Copy }, "cenario-vazio");
            var depois = File.ReadAllText(Ficheiro(B, keys));
            check("Cenário: um ficheiro de config vazio na origem não apaga os binds da outra conta",
                r.Outcome == CfgOutcome.Skipped && depois == binds, $"{r.Outcome} {r.Detail}, binds de B com {depois.Length} caracteres");
            r = store.Push(new CfgJob { SourceId = A, Target = B, Categories = new() { "crosshair", "game" }, Reason = CfgTrigger.Copy }, "cenario-zeros");
            check("Cenário: um ficheiro só com zeros na origem não apaga a mira nem a sensibilidade da outra conta",
                r.Outcome == CfgOutcome.Skipped && File.ReadAllText(Ficheiro(B, convars)) == mira, $"{r.Outcome} {r.Detail}");
            // O que a origem tem bom continua a passar, ao lado da parte vazia (que fica de fora)
            r = store.Push(new CfgJob { SourceId = A, Target = B, Categories = new() { "binds", "video" }, Reason = CfgTrigger.Copy }, "cenario-misto");
            check("Cenário: a parte boa da origem passa e a vazia fica de fora",
                r.Outcome == CfgOutcome.Copied && File.ReadAllText(Ficheiro(B, keys)) == binds && File.Exists(Ficheiro(B, video)), $"{r.Outcome} {r.Detail}");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // Quem usava a app numa pasta sua (Downloads, Desktop) abre o exe novo ali e carrega em Install: o SRT_Dados vai junto e o aviso
    // das estatísticas é perguntado outra vez (de propósito). Mas a app tratava-o como 1.ª abertura de sempre: contava uma instalação
    // nova no /v1/first, recomeçava o relógio da retenção e marcava o What's new como visto.
    static void InstalarCopiaAntiga(Action<string, bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-cenarios-inst-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "settings.json");
            File.WriteAllText(f, "{\"StatsAccepted\":true,\"StatsNotice\":" + Telemetry.NoticeVersion + ",\"StatsOff\":true,\"Language\":\"pt-PT\"}");
            SettingsBackup.TameFile(f);   // o que o Install faz ao settings.json que traz da pasta antiga
            var perguntou = false;
            var c = App.StatsGate([], () => { perguntou = true; return true; }, f);
            check("Cenário: instalar por cima de uma cópia antiga com dados pergunta outra vez, mas não conta como 1.ª abertura",
                c.Go && perguntou && c.JustAccepted && !c.FirstStart, $"perguntou {perguntou}, JustAccepted {c.JustAccepted}, AskedAgain {c.AskedAgain}");

            // Uma instalação nova de verdade (sem definições) continua a ser a 1.ª abertura
            var novo = Path.Combine(dir, "novo.json");
            c = App.StatsGate([], () => true, novo);
            check("Cenário: sem definições nenhumas continua a ser a 1.ª abertura", c.FirstStart, "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
