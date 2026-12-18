#nullable enable
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SRT.Core;

// Idle e Achievements (Core/Steam/Local): o que dá para provar sem a Steam. As regras (CS2, 32 jogos, janela de reembolso,
// paragem ao trocar de conta), o formato do schema da Steam, o protocolo do pipe, o histórico com desfazer e a lista de jogos
// testam-se sem processos. O ciclo de vida testa-se com processos a sério: o próprio runner dos testes arranca como helper
// (--steam-app ... --fake <modo>), sem a Steam, e prova-se que pára ao fechar o pipe, ao parar tudo, ao fechar o Job, que não
// tenta outra vez e que não fala com um pipe de outro processo. O que precisa da Steam aberta está no guião do relatório.
static class IdleConquistasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static async Task Run(Action<string, bool, string> check, Action<string, bool, string> env)
    {
        Argumentos(check);
        Protocolo(check);
        await Linhas(check);
        await NivelDoPipe(check);
        Schema(check);
        SchemasDestePc(env);
        Plano(check);
        Regras(check);
        Historico(check);
        Jogos(check);
        Biblioteca(check);
        ContaEmUso(check);
        BibliotecaDestePc(env);
        Lancador(check);
        Assinatura(check, env);
        Codigo(check);
        // Os helpers a sério são este runner arrancado sem mais nada (CreateProcess): de um processo admin (o runner do GitHub) nascem
        // admin e recusam correr, como devem (provado acima sem processos). Um helper sem admin só nasce daqui quando o runner não é admin;
        // o caminho da app como admin (o token do Explorer) prova-se com --admin.
        if (ComoAdmin.Agora)
        {
            ComoAdmin.Salto("Processos: os helpers a sério (vários jogos, Job, pipe, sem repetir, biblioteca)");
            ComoAdmin.Salto("Idle como admin: os helpers a sério dentro de um Job do Windows e de um da app");
            return;
        }
        await Processos(check, env);
        await ProcessosBiblioteca(check);
        await JobsComoAdmin(check);
    }

    // ------------------------------------------------------------ Sem processos

    static void Argumentos(Action<string, bool, string> check)
    {
        var pipe = SteamHelper.NewPipeName();
        var o = SteamHelper.Parse(SteamHelper.Args(730, pipe));
        check("Idle: os argumentos do helper vão e voltam (jogo e pipe)", o is { AppId: 730, Fake: null } && o.Pipe == pipe, $"{o}");
        var f = SteamHelper.Parse(SteamHelper.Args(480, pipe, "ok"));
        check("Idle: o modo de teste só vem com --fake e o modo", f is { AppId: 480, Fake: "ok" }, $"{f}");
        var maus = new[]
        {
            new[] { SteamHelper.Arg, "0", pipe }, new[] { SteamHelper.Arg, "-5", pipe }, new[] { SteamHelper.Arg, "abc", pipe },
            new[] { SteamHelper.Arg, "730", "outro-pipe" }, new[] { SteamHelper.Arg, "730", @"..\pickroute-steam-" + new string('a', 32) },
            new[] { SteamHelper.Arg, "730", pipe, "--extra" }, new[] { SteamHelper.Arg, "730", pipe, "--outro", "ok" }, new[] { SteamHelper.Arg, "730" },
        };
        check("Idle: argumentos que a app não faz são recusados (jogo 0, pipe de outro nome, argumentos a mais)",
            maus.All(a => SteamHelper.Parse(a) == null), string.Join(" | ", maus.Where(a => SteamHelper.Parse(a) != null).Select(a => string.Join(" ", a))));
        check("Idle: o helper recusa correr como admin, antes de abrir o pipe", SteamHelper.Run(SteamHelper.Args(730, pipe, "ok"), elevated: true) == SteamHelper.ExitElevated, "");
        check("Idle: argumentos maus saem com o código próprio", SteamHelper.Run(new[] { SteamHelper.Arg, "0", pipe }, elevated: false) == SteamHelper.ExitArgs, "");
        var lib = SteamHelper.Parse(SteamHelper.Args(0, pipe));
        var libFake = SteamHelper.Parse(SteamHelper.Args(0, pipe, "other"));
        check("Biblioteca: o helper da biblioteca arranca com a palavra library em vez do jogo (o jogo 0 continua recusado)",
            SteamHelper.Args(0, pipe)[1] == "library" && lib is { AppId: 0, Library: true, Fake: null } && libFake is { Library: true, Fake: "other" }
            && SteamHelper.Parse(new[] { SteamHelper.Arg, "Library", pipe }) == null && o is { Library: false }, $"{lib} {libFake}");
        check("Idle: só a primeira palavra --steam-app faz do processo um helper", SteamHelper.IsHelper(new[] { "--steam-app" }) && !SteamHelper.IsHelper(new[] { "--tray", "--steam-app" }) && !SteamHelper.IsHelper(Array.Empty<string>()), "");
    }

    static void Protocolo(Action<string, bool, string> check)
    {
        var req = new HelperRequest { Re = 7, Op = HelperProtocol.OpSet, Changes = new() { new() { Id = "ACH_1", On = true } } };
        var back = HelperProtocol.Read<HelperRequest>(HelperProtocol.Write(req));
        check("Achievements: um pedido vai e volta pelo JSON", back is { Re: 7, Op: "set" } && back.Changes![0].Id == "ACH_1" && back.Changes[0].On, HelperProtocol.Write(req));
        check("Achievements: o JSON não leva quebras de linha (uma mensagem por linha)", !HelperProtocol.Write(new HelperReply { Error = "a\nb" }).Contains('\n'), "");
        bool V(HelperRequest r) => HelperProtocol.Valid(r);
        check("Achievements: pedidos conhecidos são válidos", V(new() { Re = 1, Op = "hello" }) && V(new() { Re = 1, Op = "achievements" }) && V(new() { Re = 1, Op = "quit" }) && V(req), "");
        var games = HelperProtocol.Read<HelperReply>(HelperProtocol.Write(new HelperReply { Ok = true, Games = new() { new() { AppId = 70, Name = "Half-Life", Kind = "game", ForEveryone = true } } }));
        check("Biblioteca: o pedido library é válido e a lista de jogos vai e volta pelo JSON",
            V(new() { Re = 1, Op = HelperProtocol.OpLibrary }) && games?.Games is [{ AppId: 70, Name: "Half-Life", Kind: "game", ForEveryone: true }], "");
        var invalidos = new (string, HelperRequest?)[]
        {
            ("op desconhecido", new() { Re = 1, Op = "reset-all-stats" }), ("sem número", new() { Op = "hello" }), ("set vazio", new() { Re = 1, Op = "set", Changes = new() }),
            ("set sem lista", new() { Re = 1, Op = "set" }), ("id vazio", new() { Re = 1, Op = "set", Changes = new() { new() { Id = "" } } }),
            ("id enorme", new() { Re = 1, Op = "set", Changes = new() { new() { Id = new string('x', 600) } } }),
            ("demasiados", new() { Re = 1, Op = "set", Changes = Enumerable.Range(0, HelperProtocol.MaxChanges + 1).Select(i => new AchievementChange { Id = "A" + i }).ToList() }),
            ("nulo", null),
        };
        check("Achievements: pedidos fora do protocolo são recusados", invalidos.All(x => !V(x.Item2!)), string.Join(", ", invalidos.Where(x => V(x.Item2!)).Select(x => x.Item1)));
        check("Achievements: texto que não é JSON, JSON de outra forma e linhas enormes leem-se como nada",
            HelperProtocol.Read<HelperReply>("não é json") == null && HelperProtocol.Read<HelperReply>("[1,2]") == null && HelperProtocol.Read<HelperReply>("") == null
            && HelperProtocol.Read<HelperReply>("{\"ok\":true,\"x\":\"" + new string('a', HelperProtocol.MaxLine) + "\"}") == null, "");
        var deep = new string('[', 50) + new string(']', 50);
        check("Achievements: JSON muito fundo não passa", HelperProtocol.Read<HelperReply>("{\"items\":" + deep + "}") == null, "");
    }

    // O auxiliar só pode saber quem ligou ao pipe; com o nível por omissão (Impersonation) podia agir como a conta admin da app
    static async Task NivelDoPipe(Action<string, bool, string> check)
    {
        var name = SteamHelper.NewPipeName();
        System.Security.Principal.TokenImpersonationLevel? nivel = null;
        var why = "";
        var passo = "ligar";
        var prova = Task.Run(async () =>
        {
            using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var ligado = server.WaitForConnectionAsync();
            using var client = HelperConnection.Client(name);
            await client.ConnectAsync(5000);
            await ligado;
            // Sem buffer, a escrita só acaba quando o outro lado lê: a leitura começa primeiro
            passo = "escrever";
            var lido = server.ReadExactlyAsync(new byte[1]).AsTask();
            await client.WriteAsync(new byte[] { 1 });
            passo = "ler";
            await lido;
            passo = "personificar";
            server.RunAsClient(() =>
            {
                try
                {
                    using var id = System.Security.Principal.WindowsIdentity.GetCurrent(System.Security.Principal.TokenAccessLevels.Query);
                    nivel = id.ImpersonationLevel;
                }
                catch (Exception ex) { why = ex.Message; }
            });
            passo = "fim";
        });
        try { await prova.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (Exception ex) { why = $"{passo}: {ex.GetType().Name} {ex.Message}"; }
        check("Pipe do auxiliar: o outro lado só sabe quem ligou (Identification), não age como a app",
            nivel == System.Security.Principal.TokenImpersonationLevel.Identification, nivel?.ToString() ?? why);
    }

    static async Task Linhas(Action<string, bool, string> check)
    {
        var bytes = Encoding.UTF8.GetBytes("um\r\ndois\n\ntrês");
        var r = new LineReader(new MemoryStream(bytes));
        var lines = new List<string?>();
        for (var i = 0; i < 5; i++) lines.Add(await r.Next(CancellationToken.None));
        check("Achievements: as linhas leem-se com \\r\\n, vazias e a última sem \\n", lines.SequenceEqual(new[] { "um", "dois", "", "três", null }), string.Join("|", lines));
        // Uma linha maior que o limite acaba a conversa
        var big = new LineReader(new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 5000) + "\n")), max: 1000);
        var threw = false;
        try { await big.Next(CancellationToken.None); } catch (InvalidDataException) { threw = true; }
        check("Achievements: uma linha acima do limite dá erro em vez de crescer sem fim", threw, "");
        // Linhas partidas em vários pedaços (o pipe entrega aos bocados)
        var slow = new LineReader(new TrickleStream(Encoding.UTF8.GetBytes("{\"ok\":true}\n{\"re\":2}\n")));
        check("Achievements: linhas que chegam aos bocados juntam-se", await slow.Next(default) == "{\"ok\":true}" && await slow.Next(default) == "{\"re\":2}" && await slow.Next(default) == null, "");
    }

    /// <summary>Entrega um byte de cada vez, como um pipe lento.</summary>
    sealed class TrickleStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], ct);
    }

    // ------------------------------------------------------------ O schema da Steam (KeyValues binário)

    /// <summary>Escreve KeyValues binário como a Steam o guarda (tipo, nome, valor; 8 fecha uma secção).</summary>
    sealed class Kv
    {
        readonly MemoryStream _m = new();
        void Name(byte type, string n) { _m.WriteByte(type); var b = Encoding.UTF8.GetBytes(n); _m.Write(b); _m.WriteByte(0); }
        public Kv Open(string n) { Name(0, n); return this; }
        public Kv Close() { _m.WriteByte(8); return this; }
        public Kv Str(string n, string v) { Name(1, n); var b = Encoding.UTF8.GetBytes(v); _m.Write(b); _m.WriteByte(0); return this; }
        public Kv Int(string n, int v) { Name(2, n); _m.Write(BitConverter.GetBytes(v)); return this; }
        public byte[] Bytes() => _m.ToArray();
    }

    static byte[] SchemaDeExemplo(uint app = 480)
    {
        var k = new Kv().Open(app.ToString()).Str("gamename", "Exemplo").Int("version", 3).Open("stats");
        // Formato novo: "type" por nome
        k.Open("1").Str("type", "ACHIEVEMENTS").Int("id", 1).Open("bits");
        k.Open("0").Str("name", "ACH_WIN").Int("permission", 0).Open("display")
            .Open("name").Str("english", "Winner").Str("portuguese", "Vencedor").Close()
            .Open("desc").Str("english", "Win one game").Close()
            .Str("icon", "win.jpg").Str("icon_gray", "win_g.jpg").Int("hidden", 0).Close().Close();
        k.Open("1").Str("name", "ACH_SECRET").Open("display")
            .Open("name").Str("english", "Secret").Close().Str("icon", "s.jpg").Int("hidden", 1).Close().Close();
        k.Open("2").Str("name", "ACH_SERVER").Int("permission", 2).Open("display").Open("name").Str("english", "#ACH_SERVER_NAME").Close().Close().Close();
        k.Close().Close();
        // Formato antigo: type_int 4, e uma estatística normal pelo meio (não é achievement)
        k.Open("2").Int("type_int", 1).Str("name", "kills").Close();
        k.Open("3").Int("type_int", 4).Open("bits").Open("0").Str("name", "ACH_OLD").Open("display").Str("name", "Old style").Close().Close().Close().Close();
        // Repetido: fica o primeiro
        k.Open("4").Str("type", "ACHIEVEMENTS").Open("bits").Open("0").Str("name", "ACH_WIN").Close().Close().Close();
        k.Close().Close().Close();
        return k.Bytes();
    }

    static void Schema(Action<string, bool, string> check)
    {
        var bytes = SchemaDeExemplo();
        var pt = StatsSchema.Achievements(bytes, 480, "portuguese", out var why);
        check("Achievements: o schema lê-se, só os achievements, pela ordem, sem repetidos",
            pt != null && pt.Select(a => a.Id).SequenceEqual(new[] { "ACH_WIN", "ACH_SECRET", "ACH_SERVER", "ACH_OLD" }), why ?? string.Join(",", pt?.Select(a => a.Id) ?? []));
        if (pt == null) return;
        check("Achievements: o nome vem na língua da Steam, e em inglês quando falta", pt[0].Name == "Vencedor" && pt[1].Name == "Secret" && pt[0].Description == "Win one game", $"{pt[0].Name} {pt[1].Name}");
        check("Achievements: um nome por traduzir (#TOKEN) mostra o id, como o SAM", pt[2].Name == "ACH_SERVER", pt[2].Name);
        check("Achievements: o formato antigo (nome direto e type_int) também lê", pt[3].Name == "Old style", pt[3].Name);
        check("Achievements: escondido, protegido e ícones", pt[1].Hidden && !pt[0].Hidden && pt[2].Protected && !pt[0].Protected && pt[0].IconGray == "win_g.jpg" && pt[1].IconGray == "s.jpg", "");
        check("Achievements: o schema de outro jogo não dá achievements deste", StatsSchema.Achievements(bytes, 730, "english", out var w2) == null && w2 != null, w2 ?? "");
        // Ficheiros estragados: uma razão, nunca uma exceção nem leitura para lá do fim
        var cortado = bytes[..(bytes.Length / 2)];
        var lixoNoFim = bytes.Concat(new byte[] { 1, 2, 3 }).ToArray();
        var tipoMau = (byte[])bytes.Clone(); tipoMau[0] = 42;
        var semNul = new byte[] { 1 }.Concat(Encoding.ASCII.GetBytes(new string('a', BinaryKv.MaxString + 10))).ToArray();
        var fundo = new Kv(); for (var i = 0; i < BinaryKv.MaxDepth + 5; i++) fundo.Open("x"); for (var i = 0; i < BinaryKv.MaxDepth + 5; i++) fundo.Close(); fundo.Close();
        var maus = new (string, byte[])[] { ("vazio", Array.Empty<byte>()), ("cortado", cortado), ("lixo no fim", lixoNoFim), ("tipo desconhecido", tipoMau), ("texto sem fim", semNul), ("fundo demais", fundo.Bytes()) };
        var falhas = maus.Where(m => { try { return BinaryKv.Parse(m.Item2, out var r) != null || r == null; } catch { return true; } }).Select(m => m.Item1).ToList();
        check("Achievements: schemas estragados dão uma razão (vazio, cortado, lixo no fim, tipo mau, texto sem fim, fundo demais)", falhas.Count == 0, string.Join(", ", falhas));
        check("Achievements: o schema fica em appcache\\stats da Steam", StatsSchema.FilePath(@"C:\Steam", 480).EndsWith(@"appcache\stats\UserGameStatsSchema_480.bin"), StatsSchema.FilePath(@"C:\Steam", 480));
    }

    /// <summary>Neste PC (salta no CI): todos os schemas que a Steam já descarregou leem-se com este leitor.</summary>
    static void SchemasDestePc(Action<string, bool, string> env)
    {
        var dir = Steam.InstallDir() is string d ? Path.Combine(d, "appcache", "stats") : null;
        var files = dir != null && Directory.Exists(dir) ? Directory.GetFiles(dir, "UserGameStatsSchema_*.bin") : Array.Empty<string>();
        var maus = new List<string>();
        var total = 0;
        foreach (var f in files)
        {
            var id = uint.TryParse(Path.GetFileNameWithoutExtension(f).Split('_').Last(), out var x) ? x : 0;
            var bytes = File.ReadAllBytes(f);
            if (BinaryKv.Parse(bytes, out var why) == null) { maus.Add($"{id}: {why}"); continue; }
            var list = StatsSchema.Achievements(bytes, id, "english", out _);
            total += list?.Count ?? 0;
        }
        env("Achievements: os schemas que a Steam deste PC já tem leem-se todos", files.Length > 0 && maus.Count == 0, $"{files.Length} ficheiros, {total} achievements; {string.Join(" | ", maus.Take(5))}");
    }

    static void Plano(Action<string, bool, string> check)
    {
        var now = new List<AchievementState>
        {
            new() { Id = "A", Achieved = false }, new() { Id = "B", Achieved = true }, new() { Id = "P", Protected = true },
        };
        var (apply, refused) = SteamHelper.Plan(now, new[]
        {
            new AchievementChange { Id = "A", On = true }, new AchievementChange { Id = "A", On = false }, new AchievementChange { Id = "B", On = true },
            new AchievementChange { Id = "P", On = true }, new AchievementChange { Id = "Z", On = true },
        });
        check("Achievements: só muda o que está noutro estado, uma vez por id", apply.Count == 1 && apply[0].Id == "A" && apply[0].On, string.Join(",", apply.Select(a => a.Id + a.On)));
        check("Achievements: protegidos e ids que não existem são recusados com o porquê",
            refused.Count == 2 && refused.Any(r => r.StartsWith("P:") && r.Contains("protected")) && refused.Any(r => r.StartsWith("Z:")), string.Join(" | ", refused));
        var all = SteamGames.UnlockAll(new[] { new AchievementState { Id = "A" }, new AchievementState { Id = "B", Achieved = true }, new AchievementState { Id = "P", Protected = true } });
        check("Achievements: desbloquear tudo deixa de fora os protegidos e os que já estão", all.Count == 1 && all[0].Id == "A" && all[0].On, string.Join(",", all.Select(a => a.Id)));
    }

    static void Regras(Action<string, bool, string> check)
    {
        check("Idle: o CS2 aberto não deixa começar o idle do CS2", SteamGames.StartProblem(730, cs2Running: true, live: 0, alreadyLive: false) != null, "");
        check("Idle: com o CS2 fechado o CS2 pode fazer idle", SteamGames.StartProblem(730, cs2Running: false, live: 0, alreadyLive: false) == null, "");
        check("Idle: outros jogos com o CS2 aberto podem", SteamGames.StartProblem(440, cs2Running: true, live: 0, alreadyLive: false) == null, "");
        check("Idle: no máximo 32 jogos ao mesmo tempo", SteamGames.StartProblem(440, false, 32, false) != null && SteamGames.StartProblem(440, false, 31, false) == null, "");
        check("Idle: um jogo que já corre não conta para o limite", SteamGames.StartProblem(440, false, 32, alreadyLive: true) == null, "");
        check("Idle: o jogo 0 não é jogo", SteamGames.StartProblem(0, false, 0, false) != null, "");
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        uint Ago(double days) => (uint)new DateTimeOffset(now.AddDays(-days)).ToUnixTimeSeconds();
        check("Idle: comprado há 3 dias está na janela de reembolso; há 20 não; sem data não avisa",
            SteamGames.InRefundWindow(Ago(3), now) && !SteamGames.InRefundWindow(Ago(20), now) && !SteamGames.InRefundWindow(0, now), "");
        check("Idle: um jogo grátis adicionado hoje não pede o sim do reembolso; um pago comprado hoje pede",
            !SteamGames.AsksForRefund(Ago(0.1), free: true, now) && SteamGames.AsksForRefund(Ago(0.1), free: false, now) && !SteamGames.AsksForRefund(Ago(20), free: false, now), "");
        check("Achievements: os do CS2 nunca mudam", SteamGames.AchievementsBlocked(730) && !SteamGames.AchievementsBlocked(440), "");
        var live = new List<(uint, string)> { (730, "S1"), (440, "S1"), (570, "S1") };
        var fechada = SteamGames.ToStop(live, cs2Running: false, activeSteamId: null, steamRunning: false);
        check("Idle: a Steam fechada para todos os jogos", fechada.Count == 3 && fechada.All(s => s.Why.Contains("closed")), "");
        var outra = SteamGames.ToStop(live, cs2Running: false, activeSteamId: "S2", steamRunning: true);
        check("Idle: a Steam noutra conta para todos os jogos da conta antiga", outra.Count == 3 && outra.All(s => s.Why.Contains("another account")), "");
        var cs2 = SteamGames.ToStop(live, cs2Running: true, activeSteamId: "S1", steamRunning: true);
        check("Idle: o CS2 aberto para só o idle do CS2", cs2.Count == 1 && cs2[0].AppId == 730, string.Join(",", cs2.Select(c => c.AppId)));
        check("Idle: tudo normal não para nada", SteamGames.ToStop(live, false, "S1", true).Count == 0 && SteamGames.ToStop(live, false, null, true).Count == 0, "");

        var sujo = "um\r\ndois\nOK   linha falsa\u0085três\u2028quatro\u202Ecinco\t " + new string('x', 8 * 1024 * 1024);
        var limpo = SteamGames.OneLine(sujo);
        check("Idle: o texto do auxiliar fica numa linha, sem caracteres de controlo, e curto",
            limpo.StartsWith("um dois OK linha falsa três quatro cinco x") && limpo.Length <= SteamGames.MaxWhy
            && !limpo.Any(c => char.IsControl(c) || c is '\u2028' or '\u202E'), limpo[..Math.Min(60, limpo.Length)]);
        check("Achievements: desfazer só na conta Steam do histórico",
            SteamGames.UndoAccountProblem("S1", "S1") == null && SteamGames.UndoAccountProblem("S1", "S2") != null
            && SteamGames.UndoAccountProblem(null, "S1") != null && SteamGames.UndoAccountProblem("", "S1") != null && SteamGames.UndoAccountProblem("S1", null) != null, "");
        check("Idle: texto vazio do auxiliar não conta como razão", SteamGames.OneLine(null) == null && SteamGames.OneLine(" \r\n ") == null
            && SteamGames.OneLine("Steam was closed.") == "Steam was closed.", "");

        // A Steam que recusa o jogo diz porquê: com uma conta ligada nunca diz "não ligada"; só a Steam ainda a entrar merece esperar
        var naoTem = SteamClientNative.Refused(signedIn: true, owns: false);
        var temMas = SteamClientNative.Refused(signedIn: true, owns: true);
        var semSaber = SteamClientNative.Refused(signedIn: true, owns: null);
        var aEntrar = SteamClientNative.Refused(signedIn: false, owns: null);
        check("Idle: com a Steam ligada, um jogo que a conta não tem diz isso, e não que a Steam não está ligada",
            naoTem.Why.Contains("doesn't own the game") && !naoTem.NotReady && new[] { naoTem, temMas, semSaber }.All(r => !r.Why.Contains("signed in") && !r.NotReady), naoTem.Why);
        check("Idle: um jogo que a conta tem mas a Steam recusa fala da Família Steam; sem saber, diz as duas hipóteses",
            temMas.Why.Contains("this account has it") && temMas.Why.Contains("Family Sharing") && semSaber.Why.Contains("may not own it") && semSaber.Why.Contains("Family Sharing"), $"{temMas.Why} | {semSaber.Why}");
        check("Idle: a Steam sem conta ligada diz isso e é a única recusa que espera", aEntrar.Why == "Steam isn't signed in to an account yet." && aEntrar.NotReady, aEntrar.Why);

        // Esperar pela Steam a entrar: de segundo a segundo até ao limite; o resto responde logo
        var relogio = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        int tentativas = 0, sonos = 0;
        string Tenta(Func<int, (string, bool)> resposta, TimeSpan max)
        {
            tentativas = sonos = 0;
            var t = relogio;
            return SteamHelper.ConnectWaiting(() => resposta(++tentativas), max, d => { sonos++; t += d; }, () => t);
        }
        var depoisDeTres = Tenta(n => n <= 3 ? aEntrar : (null!, false), SteamHelper.SignInWait);
        check("Idle: a Steam que acaba de entrar é esperada e o jogo começa", depoisDeTres == null && tentativas == 4 && sonos == 3, $"{tentativas} tentativas, {sonos} esperas");
        var nunca = Tenta(_ => aEntrar, SteamHelper.SignInWait);
        check("Idle: a Steam que nunca entra falha ao fim de 10 s, com a razão", nunca == aEntrar.Why && sonos == 10 && tentativas == 11, $"{tentativas} tentativas, {sonos} esperas");
        var logo = Tenta(_ => naoTem, SteamHelper.SignInWait);
        check("Idle: um jogo que a conta não tem falha logo, sem esperar", logo == naoTem.Why && tentativas == 1 && sonos == 0, $"{tentativas} tentativas");
        var ok = Tenta(_ => (null!, false), SteamHelper.SignInWait);
        check("Idle: ligado à primeira não espera nada", ok == null && tentativas == 1 && sonos == 0, "");
        check("Idle: a espera pela Steam a entrar é curta (10 s, dentro dos 30 s que a app dá ao helper)",
            SteamHelper.SignInWait == TimeSpan.FromSeconds(10) && SteamHelper.SignInWait < HelperConnection.AskWait, "");

        // Biblioteca: um jogo que nunca arrancou diz que não começou, mesmo depois de lhe tirar o visto
        check("Biblioteca: uma tentativa falhada diz Didn't start, com ou sem visto; um jogo que correu e parou diz Stopped",
            SRT.MainWindow.IdleRowStatus(failedNow: true, null) == SRT.IdleStatus.Failed
            && SRT.MainWindow.IdleRowStatus(failedNow: false, GameRunState.Failed) == SRT.IdleStatus.Failed
            && SRT.MainWindow.IdleRowStatus(failedNow: false, GameRunState.Stopped) == SRT.IdleStatus.Stopped
            && SRT.MainWindow.IdleRowStatus(failedNow: false, null) == SRT.IdleStatus.None, "");
    }

    static void Historico(Action<string, bool, string> check)
    {
        var before = new List<AchievementState> { new() { Id = "A" }, new() { Id = "B", Achieved = true }, new() { Id = "C" } };
        var after = new List<AchievementState> { new() { Id = "A", Achieved = true }, new() { Id = "B" }, new() { Id = "C" } };
        var h = new AchievementHistory();
        var e = h.Add(480, "S1", "Spacewar", "set", before, after, DateTime.UtcNow);
        check("Histórico: guarda só o que mudou mesmo, com o estado depois", e != null && e.Changes.Count == 2 && e.Changes.Any(c => c.Id == "A" && c.On) && e.Changes.Any(c => c.Id == "B" && !c.On), "");
        check("Histórico: sem mudanças não há entrada", h.Add(480, "S1", null, "set", before, before, DateTime.UtcNow) == null && h.Entries.Count == 1, "");
        var inv = AchievementHistory.Inverse(e!);
        check("Histórico: desfazer é o contrário de cada mudança", inv.Count == 2 && inv.Any(c => c.Id == "A" && !c.On) && inv.Any(c => c.Id == "B" && c.On), "");
        h.MarkUndone(e!);
        check("Histórico: uma entrada desfeita não se desfaz duas vezes", AchievementHistory.Inverse(e!).Count == 0, "");
        for (var i = 0; i < AchievementHistory.Max + 20; i++) h.Add(1, "S", null, "set", before, after, DateTime.UtcNow);
        check("Histórico: no máximo 500 entradas, as mais novas primeiro", h.Entries.Count == AchievementHistory.Max && h.Entries[0].AppId == 1, h.Entries.Count.ToString());
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-historico-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, AchievementHistory.FileName);
        var h2 = new AchievementHistory();
        var e2 = h2.Add(480, "S1", "Spacewar", "unlock-all", before, after, DateTime.UtcNow);
        h2.Save(file);
        var lido = AchievementHistory.Load(file);
        check("Histórico: guarda-se e lê-se do ficheiro igual", lido.Entries.Count == 1 && lido.Entries[0].Id == e2!.Id && lido.Entries[0].Changes.Count == 2 && lido.Entries[0].Game == "Spacewar"
            && lido.For(480).Count == 1 && lido.For(1).Count == 0, File.ReadAllText(file).Length.ToString());
        check("Histórico: sem ficheiro começa vazio", AchievementHistory.Load(Path.Combine(dir, "nao-existe.json")).Entries.Count == 0, "");

        // O histórico é escrito como admin com o que o auxiliar diz: só os ids pedidos, com limite, e itens vazios não rebentam
        var muitos = Enumerable.Range(0, HelperProtocol.MaxApply + 50).Select(i => $"X{i}").ToList();
        var antes = new List<AchievementState> { null!, new() { Id = null! }, new() { Id = "A" }, new() { Id = "B" } };
        antes.AddRange(muitos.Select(id => new AchievementState { Id = id }));
        var depois = new List<AchievementState> { null!, new() { Id = null!, Achieved = true }, new() { Id = "A", Achieved = true }, new() { Id = "A", Achieved = true }, new() { Id = "B", Achieved = true } };
        depois.AddRange(muitos.Select(id => new AchievementState { Id = id, Achieved = true }));
        List<AchievementChange>? pedidos = null, todos = null;
        string erro = "";
        try
        {
            pedidos = AchievementHistory.Diff(antes, depois, new[] { "A", null! });
            todos = AchievementHistory.Diff(antes, depois);
        }
        catch (Exception ex) { erro = ex.GetType().Name; }
        check("Histórico: só guarda os ids que a app pediu, uma vez cada, e itens vazios não rebentam",
            pedidos is { Count: 1 } && pedidos[0].Id == "A" && pedidos[0].On, erro);
        check("Histórico: nunca guarda mais do que o limite de mudanças de um Apply (enviado aos lotes)", todos?.Count == HelperProtocol.MaxApply, todos?.Count.ToString() ?? erro);
        check("Histórico: listas que não chegaram não rebentam", AchievementHistory.Diff(null!, null!).Count == 0, "");
        var hp = new AchievementHistory();
        var ep = hp.Add(480, "S1", "Spacewar", "set", before, after, DateTime.UtcNow, new[] { "A" });
        check("Histórico: a entrada só leva o que foi pedido", ep != null && ep.Changes.Count == 1 && ep.Changes[0].Id == "A", "");
    }

    static void Jogos(Action<string, bool, string> check)
    {
        var api = "{\"response\":{\"game_count\":3,\"games\":[{\"appid\":440,\"name\":\"Team Fortress 2\",\"playtime_forever\":125,\"rtime_last_played\":1700000000},"
            + "{\"appid\":480,\"name\":\"Spacewar\u2067\",\"playtime_forever\":0},{\"appid\":0,\"name\":\"x\"},{\"name\":\"sem id\"},{\"appid\":228980,\"name\":\"Steamworks Common Redistributables\"}]}}";
        var g = OwnedGames.ParseApi(api);
        check("Jogos: a resposta da Web API lê-se (nome, minutos, último jogo), sem ids maus", g != null && g.Count == 3 && g[0] is { AppId: 440, Name: "Team Fortress 2", Minutes: 125, LastPlayed: 1700000000 },
            string.Join(",", g?.Select(x => x.AppId) ?? []));
        check("Jogos: caracteres invisíveis saem do nome", g?[1].Name == "Spacewar", g?[1].Name ?? "");
        check("Jogos: perfil privado (response vazio) é lista vazia; lixo é nulo", OwnedGames.ParseApi("{\"response\":{}}")?.Count == 0 && OwnedGames.ParseApi("<html>") == null && OwnedGames.ParseApi("{}") == null, "");
        var url = OwnedGames.ApiUrl(" AB&CD ", "76561197960265729");
        check("Jogos: o endereço da API leva a chave escapada e o SteamID", url.Contains("key=AB%26CD&steamid=76561197960265729") && url.StartsWith("https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/"), url);
        var acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"570\"\n\t\"name\"\t\t\"Dota 2\"\n}\n";
        check("Jogos: um appmanifest dá o jogo instalado", OwnedGames.ParseManifest(acf) is { AppId: 570, Name: "Dota 2", Installed: true }, "");
        check("Jogos: um appmanifest estragado não dá nada", OwnedGames.ParseManifest("lixo") == null && OwnedGames.ParseManifest("\"AppState\"{\"appid\"\"0\"}") == null && OwnedGames.ParseManifest(null!) == null, "");
        var lc = "\"UserLocalConfigStore\"\n{\n\"Software\"\n{\n\"Valve\"\n{\n\"Steam\"\n{\n\"apps\"\n{\n\"730\"\n{\n\"LastPlayed\"\t\"1700000500\"\n\"Playtime\"\t\"9000\"\n}\n\"440\"\n{\n\"Playtime\"\t\"30\"\n}\n\"abc\"\n{\n}\n}\n}\n}\n}\n}\n";
        var local = OwnedGames.ParseLocalConfig(lc);
        check("Jogos: o localconfig.vdf dá os jogos corridos neste PC com minutos", local.Count == 2 && local.Any(x => x is { AppId: 730, Minutes: 9000, LastPlayed: 1700000500 }), string.Join(",", local.Select(x => x.AppId)));
        // A Steam escreve LastPlayed ao instalar um jogo: sem minutos jogados, nunca jogado
        var instaladoHoje = OwnedGames.ParseLocalConfig(lc.Replace("\"440\"\n{\n\"Playtime\"\t\"30\"\n}", "\"440\"\n{\n\"Playtime\"\t\"30\"\n}\n\"346900\"\n{\n\"LastPlayed\"\t\"1796571000\"\n}\n\"363970\"\n{\n\"LastPlayed\"\t\"1796571000\"\n\"Playtime\"\t\"0\"\n}"));
        var nuncaJogados = instaladoHoje.Where(x => x.AppId is 346900 or 363970).ToList();
        check("Jogos: um jogo com LastPlayed mas sem minutos (só instalado) fica como nunca jogado",
            nuncaJogados.Count == 2 && nuncaJogados.All(x => x.LastPlayed == 0 && SRT.MainWindow.IdleNeverPlayed(x))
            && SRT.MainWindow.IdleLastPlayed(nuncaJogados[0].LastPlayed, DateTime.UtcNow) == "Never" && instaladoHoje.Single(x => x.AppId == 730).LastPlayed == 1700000500,
            string.Join(",", nuncaJogados.Select(x => $"{x.AppId}={x.LastPlayed}")));
        var libs = OwnedGames.Libraries(@"C:\Steam", "\"libraryfolders\"\n{\n\"0\"\n{\n\"path\"\t\"C:\\\\Steam\"\n}\n\"1\"\n{\n\"path\"\t\"D:\\\\Jogos\"\n}\n}\n");
        check("Jogos: as bibliotecas da Steam, a da Steam primeiro e sem repetir", libs.SequenceEqual(new[] { @"C:\Steam", @"D:\Jogos" }), string.Join(" | ", libs));
        var merged = OwnedGames.Merge(g!, new[] { OwnedGames.ParseManifest(acf)! }, local);
        check("Jogos: juntar dá um por jogo, o nome da API, os minutos maiores, instalado se algum diz",
            merged.Count == 4 && merged.First(x => x.AppId == 440) is { Name: "Team Fortress 2", Minutes: 125 } && merged.First(x => x.AppId == 570).Installed
            && merged.First(x => x.AppId == 730).Name == null && merged.Last().AppId == 730, string.Join(",", merged.Select(x => x.AppId)));
        check("Jogos: as ferramentas da Steam ficam de fora", !merged.Any(x => x.AppId == 228980), "");
        check("Jogos: sem nome mostra App e o número", OwnedGames.Shown(new OwnedGame { AppId = 12345 }) == "App 12345", "");
        check("Jogos: sem chave ou com um SteamID mau não pergunta à API", OwnedGames.FromApi("", "76561197960265729", new System.Net.Http.HttpClient()).Result == null
            && OwnedGames.FromApi("k", "123", new System.Net.Http.HttpClient()).Result == null, "");
    }

    // ------------------------------------------------------------ A biblioteca da conta (appcache da Steam, feito aqui à mão)

    static void Str(BinaryWriter w, string s) { w.Write(Encoding.UTF8.GetBytes(s)); w.Write((byte)0); }

    /// <summary>Um packageinfo.vdf: versão 28 (com token) ou 27, cada pacote com as suas apps.</summary>
    static byte[] PackageInfo(bool v28, params (uint Id, uint[] Apps)[] pkgs) => PackageInfoPago(v28, pkgs.Select(p => (p.Id, (int?)10, p.Apps)).ToArray());

    /// <summary>Um packageinfo.vdf com o tipo de cobrança de cada pacote (null: o pacote não o diz).</summary>
    static byte[] PackageInfoPago(bool v28, params (uint Id, int? Billing, uint[] Apps)[] pkgs)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(v28 ? SteamLibrary.PackageMagic28 : SteamLibrary.PackageMagic27); w.Write(1u);
        foreach (var (id, billing, apps) in pkgs)
        {
            w.Write(id); w.Write(new byte[20]); w.Write(7u); if (v28) w.Write(0UL);
            w.Write((byte)0); Str(w, id.ToString());
            w.Write((byte)2); Str(w, "packageid"); w.Write((int)id);
            if (billing is int b) { w.Write((byte)2); Str(w, "billingtype"); w.Write(b); }
            w.Write((byte)0); Str(w, "appids");
            for (var i = 0; i < apps.Length; i++) { w.Write((byte)2); Str(w, i.ToString()); w.Write((int)apps[i]); }
            w.Write((byte)8);
            w.Write((byte)0); Str(w, "extended"); w.Write((byte)1); Str(w, "freeondemand"); Str(w, "1"); w.Write((byte)8);
            w.Write((byte)8);
            w.Write((byte)8);
        }
        w.Write(0xFFFFFFFFu);
        return m.ToArray();
    }

    /// <summary>
    /// Um appinfo.vdf: versão 29 (nomes das chaves numa tabela no fim) ou 28 (chaves no texto). Cada app com o common (nome e tipo) e
    /// coisas que se saltam (um número de 64 bits, um texto largo, um objeto). <paramref name="lixo"/>: uma app com o conteúdo estragado.
    /// </summary>
    static byte[] AppInfo(bool v29, (uint Id, string Name, string Type)[] apps, uint lixo = 0)
    {
        var keys = new List<string>();
        int K(string k) { var i = keys.IndexOf(k); if (i < 0) { keys.Add(k); i = keys.Count - 1; } return i; }
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        void Key(BinaryWriter b, string k) { if (v29) b.Write(K(k)); else Str(b, k); }
        w.Write(v29 ? SteamLibrary.AppMagic29 : SteamLibrary.AppMagic28); w.Write(1u);
        var tablePos = m.Position;
        if (v29) w.Write(0L);
        foreach (var (id, name, type) in new[] { (lixo, "", "") }.Concat(apps).Where(a => a.Item1 != 0))
        {
            using var e = new MemoryStream();
            using var b = new BinaryWriter(e);
            b.Write(new byte[60]);
            if (id == lixo) b.Write(new byte[] { 0x09, 1, 2, 3, 4, 5 });
            else
            {
                b.Write((byte)0); Key(b, "appinfo");
                b.Write((byte)2); Key(b, "appid"); b.Write((int)id);
                b.Write((byte)0); Key(b, "common");
                b.Write((byte)7); Key(b, "gameid"); b.Write((ulong)id);
                b.Write((byte)5); Key(b, "wide"); b.Write(Encoding.Unicode.GetBytes("ab")); b.Write((short)0);
                b.Write((byte)0); Key(b, "small_capsule"); b.Write((byte)1); Key(b, "english"); Str(b, "x.jpg"); b.Write((byte)8);
                b.Write((byte)1); Key(b, "name"); Str(b, name);
                b.Write((byte)1); Key(b, "type"); Str(b, type);
                b.Write((byte)8);
                b.Write((byte)0); Key(b, "config"); b.Write((byte)1); Key(b, "name"); Str(b, "not this one"); b.Write((byte)8);
                b.Write((byte)8);
                b.Write((byte)8);
            }
            w.Write(id); w.Write((uint)e.Length); w.Write(e.ToArray());
        }
        w.Write(0u);
        if (v29)
        {
            var at = m.Position;
            w.Write((uint)keys.Count);
            foreach (var k in keys) Str(w, k);
            m.Position = tablePos; w.Write(at);
        }
        return m.ToArray();
    }

    /// <summary>
    /// Um appcache/appinfo/appinfo_XX.vdf da Steam de dezembro de 2026: cabeçalho (magic 0x0756442A, universo, número do ficheiro, 256,
    /// nº de apps, bytes do índice, nº e bytes das chaves, bytes dos dados, 8 bytes), índice (id, posição, tamanho, metadados com o
    /// comprimento dito; o da 2.ª app com 68 bytes), tabela de chaves do ficheiro e dados (SHA-1 e o VDF binário).
    /// <paramref name="lixo"/>: uma app com o conteúdo estragado.
    /// </summary>
    static byte[] AppInfoDividido(uint numero, (uint Id, string Name, string Type)[] apps, uint lixo = 0)
    {
        var keys = new List<string>();
        int K(string k) { var i = keys.IndexOf(k); if (i < 0) { keys.Add(k); i = keys.Count - 1; } return i; }
        using var dados = new MemoryStream();
        using var indice = new MemoryStream();
        using var wi = new BinaryWriter(indice);
        var lista = new[] { (lixo, "", "") }.Concat(apps).Where(a => a.Item1 != 0).ToArray();
        for (var n = 0; n < lista.Length; n++)
        {
            var (id, name, type) = lista[n];
            using var e = new MemoryStream();
            using var b = new BinaryWriter(e);
            if (id == lixo) b.Write(new byte[] { 0x09, 1, 2, 3, 4, 5 });
            else
            {
                b.Write((byte)0); b.Write(K("appinfo"));
                b.Write((byte)2); b.Write(K("appid")); b.Write((int)id);
                b.Write((byte)0); b.Write(K("common"));
                b.Write((byte)5); b.Write(K("wide")); b.Write(Encoding.Unicode.GetBytes("ab")); b.Write((short)0);
                b.Write((byte)1); b.Write(K("name")); Str(b, name);
                b.Write((byte)1); b.Write(K("type")); Str(b, type);
                b.Write((byte)8);
                b.Write((byte)0); b.Write(K("config")); b.Write((byte)1); b.Write(K("name")); Str(b, "not this one"); b.Write((byte)8);
                b.Write((byte)8);
                b.Write((byte)8);
            }
            var vdf = e.ToArray();
            var blob = System.Security.Cryptography.SHA1.HashData(vdf).Concat(vdf).ToArray();
            var meta = n == 1 ? 68 : 64;
            wi.Write(id); wi.Write((uint)dados.Length); wi.Write((uint)blob.Length); wi.Write((uint)meta); wi.Write(new byte[meta]);
            dados.Write(blob);
        }
        using var tabela = new MemoryStream();
        using (var wt = new BinaryWriter(tabela, Encoding.UTF8, true)) foreach (var k in keys) Str(wt, k);
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(SteamLibrary.AppMagicSplit); w.Write(1u); w.Write(numero); w.Write(256u);
        w.Write((uint)lista.Length); w.Write((uint)indice.Length); w.Write((uint)keys.Count); w.Write((uint)tabela.Length); w.Write((uint)dados.Length); w.Write(0UL);
        w.Write(indice.ToArray()); w.Write(tabela.ToArray()); w.Write(dados.ToArray());
        return m.ToArray();
    }

    /// <summary>Uma pasta da Steam a fingir, com os ficheiros dados (caminho relativo ao appcache), lida pelo ReadCandidates; apagada no fim.</summary>
    static List<LibraryApp> CandidatosDaPasta(byte[] packages, params (string Nome, byte[] Dados)[] ficheiros)
    {
        var steam = Path.Combine(Path.GetTempPath(), "pickroute-appinfo-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(steam, "appcache"));
            File.WriteAllBytes(Path.Combine(steam, "appcache", "packageinfo.vdf"), packages);
            foreach (var (nome, dados) in ficheiros)
            {
                var p = Path.Combine(steam, "appcache", nome);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllBytes(p, dados);
            }
            return SteamLibrary.ReadCandidates(steam, out _);
        }
        finally { try { Directory.Delete(steam, true); } catch { } }
    }

    static void AppInfoNovo(Action<string, bool, string> check)
    {
        var a = new (uint, string, string)[] { (70, "Half-Life", "Game"), (731, "CS2 Dedicated Server", "Tool"), (480, "Spacewar", "Game") };
        var b = new (uint, string, string)[] { (730, "Counter-Strike 2", "Game"), (4000, "Garry's Mod" + (char)0x2067, "game"), (431960, "Wallpaper Engine", "Application") };
        var fa = AppInfoDividido(0x00, a, lixo: 999);
        var fb = AppInfoDividido(0xab, b);
        var info = SteamLibrary.AppInfo(fa);
        check("Biblioteca: um appinfo_XX.vdf da Steam nova (tabela de chaves própria, índice com metadados de tamanho variável) dá o nome e o tipo",
            info.Count == 3 && info[70] == ("Half-Life", "game") && info[731].Kind == "tool" && info[480] == ("Spacewar", "game") && !info.ContainsKey(999),
            string.Join(",", info.Select(x => $"{x.Key}={x.Value}")));

        var pk = PackageInfo(true, (0, new uint[] { 480 }), (1, new uint[] { 70, 730, 731, 4000, 431960 }));
        var ids = (List<LibraryApp>? c) => c == null ? "null" : string.Join(",", c.Select(x => x.AppId));
        var novo = CandidatosDaPasta(pk, ("appinfo/appinfo_00.vdf", fa), ("appinfo/appinfo_ab.vdf", fb));
        check("Biblioteca: com a Steam nova (appcache/appinfo/appinfo_00 a ff, sem appinfo.vdf) os candidatos vêm de todos os ficheiros",
            ids(novo) == "70,480,730,4000,431960" && novo!.Single(x => x.AppId == 4000).Name == "Garry's Mod", ids(novo));

        var velho = AppInfo(true, new (uint, string, string)[] { (70, "Half-Life velho", "Game"), (730, "Counter-Strike 2", "Game") });
        var soVelho = CandidatosDaPasta(pk, ("appinfo.vdf", velho));
        check("Biblioteca: com a Steam antiga (só appinfo.vdf) os candidatos continuam a vir dele", ids(soVelho) == "70,730", ids(soVelho));
        var osDois = CandidatosDaPasta(pk, ("appinfo.vdf", velho), ("appinfo/appinfo_00.vdf", fa), ("appinfo/appinfo_ab.vdf", fb));
        check("Biblioteca: com appinfo.vdf e appinfo/ ao mesmo tempo ganha o novo",
            ids(osDois) == "70,480,730,4000,431960" && osDois!.Single(x => x.AppId == 70).Name == "Half-Life", ids(osDois));

        // Partidos: cada um salta-se e os outros leem-se; nada rebenta
        var cabecalho = (byte[])fb.Clone(); cabecalho[0] = 0x29;
        var tamanho = (byte[])fb.Clone(); BitConverter.GetBytes(0xFFFFFFF0u).CopyTo(tamanho, 0x20);
        var tabela = (byte[])fb.Clone(); BitConverter.GetBytes((uint)fb.Length).CopyTo(tabela, 0x1C);
        var chaves = (byte[])fb.Clone(); BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(chaves, 0x18);
        var contagem = (byte[])fb.Clone(); BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(contagem, 0x10);
        var cortado = fb[..(fb.Length - 30)];
        var fora = (byte[])fa.Clone(); BitConverter.GetBytes(0x7FFFFFF0u).CopyTo(fora, 0x2C + 4);   // 1.ª app (o lixo) aponta para fora dos dados
        var partidos = new[] { cabecalho, tamanho, tabela, chaves, cortado, fb[..0x20], Array.Empty<byte>() };
        check("Biblioteca: um appinfo_XX.vdf de cabeçalho errado, tamanhos ou tabela de chaves fora do ficheiro ou cortado a meio não dá nada",
            partidos.All(p => SteamLibrary.AppInfo(p).Count == 0), string.Join(",", partidos.Select(p => SteamLibrary.AppInfo(p).Count)));
        check("Biblioteca: uma app do appinfo_XX.vdf fora dos dados salta-se e as outras leem-se; uma contagem enorme lê só o índice",
            SteamLibrary.AppInfo(fora).Count == 3 && SteamLibrary.AppInfo(contagem).Count == 3, $"{SteamLibrary.AppInfo(fora).Count} {SteamLibrary.AppInfo(contagem).Count}");
        // A 3.ª app aponta para os dados da 2.ª (entradas de 80 e 84 bytes: metadados de 64 e 68): salta-se, não se lê outra vez
        var sobreposto = (byte[])fb.Clone();
        Array.Copy(fb, 0x2C + 80 + 4, sobreposto, 0x2C + 80 + 84 + 4, 8);
        var lidoSobreposto = SteamLibrary.AppInfo(sobreposto);
        check("Biblioteca: uma app do appinfo_XX.vdf que aponta para os dados de outra (ou para trás) salta-se e as de antes leem-se",
            lidoSobreposto.Count == 2 && lidoSobreposto.ContainsKey(730) && lidoSobreposto.ContainsKey(4000) && !lidoSobreposto.ContainsKey(431960),
            string.Join(",", lidoSobreposto.Select(x => $"{x.Key}={x.Value}")));
        var comPartido = CandidatosDaPasta(pk, ("appinfo/appinfo_00.vdf", fa), ("appinfo/appinfo_ab.vdf", cortado), ("appinfo/appinfo_ac.vdf", tamanho),
            ("appinfo/appinfo_100.vdf", fb), ("appinfo/outro.vdf", fb));
        check("Biblioteca: um appinfo_XX.vdf cortado (a Steam a escrevê-lo) salta-se e os outros leem-se; outros nomes na pasta não se leem",
            ids(comPartido) == "70,480", ids(comPartido));
        var tudoPartido = CandidatosDaPasta(pk, ("appinfo.vdf", velho), ("appinfo/appinfo_00.vdf", cortado));
        check("Biblioteca: se a pasta appinfo/ não dá nenhuma app, lê-se o appinfo.vdf", ids(tudoPartido) == "70,730", ids(tudoPartido));

        // Ficheiro aberto pela Steam para escrita: lê-se na mesma
        var steam = Path.Combine(Path.GetTempPath(), "pickroute-appinfo-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(steam, "appcache", "appinfo"));
            File.WriteAllBytes(Path.Combine(steam, "appcache", "appinfo", "appinfo_00.vdf"), fa);
            using var aberto = new FileStream(Path.Combine(steam, "appcache", "appinfo", "appinfo_00.vdf"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            var lido = SteamLibrary.ReadSplitAppInfo(steam);
            check("Biblioteca: um appinfo_XX.vdf aberto para escrita pela Steam lê-se na mesma", lido?.Count == 3, $"{lido?.Count}");
        }
        finally { try { Directory.Delete(steam, true); } catch { } }
    }

    static void Biblioteca(Action<string, bool, string> check)
    {
        AppInfoNovo(check);
        // packageinfo.vdf: as apps de cada pacote; o pacote 0 (o de todas as contas) à parte
        var pk = PackageInfo(true, (0, new uint[] { 480, 440 }), (965364, new uint[] { 70 }), (54029, new uint[] { 730, 731 }), (8538, new uint[] { 440 }));
        var (lic, todos) = SteamLibrary.PackageApps(pk);
        check("Biblioteca: o packageinfo.vdf dá as apps de cada pacote, e as do pacote 0 à parte",
            lic.SetEquals(new uint[] { 70, 730, 731, 440 }) && todos.SetEquals(new uint[] { 480, 440 }), $"{string.Join(",", lic)} | {string.Join(",", todos)}");
        check("Biblioteca: o packageinfo.vdf da versão 27 (sem token) também se lê",
            SteamLibrary.PackageApps(PackageInfo(false, (965364, new uint[] { 70 }))).Licensed.SetEquals(new uint[] { 70 }), "");
        var cortado = SteamLibrary.PackageApps(pk[..(pk.Length - 40)]);
        check("Biblioteca: um packageinfo.vdf cortado guarda o que leu antes; outro ficheiro não dá nada e nada rebenta",
            cortado.Licensed.Contains(70) && SteamLibrary.PackageApps(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }).Licensed.Count == 0
            && SteamLibrary.PackageApps(null!).Licensed.Count == 0 && SteamLibrary.PackageApps(Encoding.UTF8.GetBytes("\"lixo\"{}")).Everyone.Count == 0, "");

        // Jogos grátis: só pacotes grátis (FreeOnDemand 12, NoCost 0, o pacote 0) os têm. Um jogo também num pacote pago, ou num que
        // não diz o tipo, não conta como grátis (a conta pode tê-lo comprado aí)
        var gratis = SteamLibrary.FreeApps(PackageInfoPago(true, (0, 10, new uint[] { 480 }), (65491, 12, new uint[] { 363970 }), (59607, 12, new uint[] { 346900 }),
            (54029, 1, new uint[] { 730 }), (303386, 12, new uint[] { 730 }), (7, 0, new uint[] { 1840 }), (8, null, new uint[] { 70 }), (9, 12, new uint[] { 70 })));
        check("Idle: um jogo que só pacotes grátis têm é grátis; um que também está num pacote pago ou sem tipo não é",
            gratis.SetEquals(new uint[] { 480, 363970, 346900, 1840 }), string.Join(",", gratis.OrderBy(x => x)));
        check("Idle: sem packageinfo.vdf (ou estragado) nenhum jogo conta como grátis",
            SteamLibrary.FreeApps(null!).Count == 0 && SteamLibrary.FreeApps(new byte[16]).Count == 0 && !SteamLibrary.FreeGame(null!, 363970)
            && !SteamLibrary.FreeGame(Path.Combine(Path.GetTempPath(), "pickroute-sem-steam-" + Guid.NewGuid().ToString("N")), 363970), "");
        var steamGratis = Path.Combine(Path.GetTempPath(), "pickroute-gratis-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(steamGratis, "appcache"));
            File.WriteAllBytes(Path.Combine(steamGratis, "appcache", "packageinfo.vdf"), PackageInfoPago(true, (65491, 12, new uint[] { 363970 }), (54029, 1, new uint[] { 730 })));
            check("Idle: o helper lê o packageinfo.vdf da pasta da Steam: o jogo grátis é grátis, o pago não",
                SteamLibrary.FreeGame(steamGratis, 363970) && !SteamLibrary.FreeGame(steamGratis, 730) && !SteamLibrary.FreeGame(steamGratis, 0), "");
        }
        finally { try { Directory.Delete(steamGratis, true); } catch { } }

        // appinfo.vdf: nome e tipo de cada app, versões 29 (tabela de chaves) e 28
        var apps = new (uint, string, string)[]
        {
            (70, "Half-Life", "Game"), (730, "Counter-Strike 2", "Game"), (731, "CS2 Dedicated Server", "Tool"), (480, "Spacewar", "Game"),
            (440, "Team Fortress 2", "Game"), (4000, "Garry's Mod" + (char)0x2067, "game"), (5368860, "Grilluminati Demo", "Demo"), (431960, "Wallpaper Engine", "Application"),
        };
        var info29 = SteamLibrary.AppInfo(AppInfo(true, apps, lixo: 999));
        var info28 = SteamLibrary.AppInfo(AppInfo(false, apps));
        check("Biblioteca: o appinfo.vdf (versão 29) dá o nome e o tipo de cada app, sem o nome de outras partes da app",
            info29.Count == 8 && info29[70] == ("Half-Life", "game") && info29[731].Kind == "tool" && info29[5368860] == ("Grilluminati Demo", "demo"),
            string.Join(",", info29.Select(x => $"{x.Key}={x.Value}")));
        check("Biblioteca: o appinfo.vdf da versão 28 (chaves no texto) também se lê", info28.Count == 8 && info28[431960] == ("Wallpaper Engine", "application"), "");
        check("Biblioteca: caracteres invisíveis saem dos nomes do appinfo", info29[4000].Name == "Garry's Mod", info29[4000].Name);
        check("Biblioteca: uma app estragada no appinfo.vdf salta-se pelo tamanho e as outras leem-se", !info29.ContainsKey(999) && info29.ContainsKey(431960), "");
        var ai = AppInfo(true, apps);
        check("Biblioteca: um appinfo.vdf cortado, de outro formato ou vazio não rebenta",
            SteamLibrary.AppInfo(ai[..100]).Count == 0 && SteamLibrary.AppInfo(new byte[16]).Count == 0 && SteamLibrary.AppInfo(null!).Count == 0
            && SteamLibrary.AppInfo(PackageInfo(true, (1, new uint[] { 70 }))).Count == 0, "");

        // Os candidatos: só jogos, demos e software, com nome; o pacote 0 marcado
        var cand = SteamLibrary.Candidates((lic, todos), info29);
        check("Biblioteca: candidatos são os jogos, demos e software dos pacotes (sem ferramentas nem apps sem appinfo), e os do pacote 0 vão marcados",
            cand.Select(c => c.AppId).SequenceEqual(new uint[] { 70, 440, 480, 730 }) && cand.Single(c => c.AppId == 480).ForEveryone
            && cand.Single(c => c.AppId == 440).ForEveryone && !cand.Single(c => c.AppId == 70).ForEveryone, string.Join(",", cand.Select(c => c.AppId)));
        var tem = new HashSet<uint> { 480, 440, 730 };
        check("Biblioteca: ficam os candidatos que a Steam diz que a conta tem (BIsSubscribedApp)",
            SteamLibrary.Owned(cand, tem.Contains).Select(c => c.AppId).SequenceEqual(new uint[] { 440, 480, 730 }), "");

        // A resposta do helper como a app a guarda
        var limpo = SteamLibrary.Clean(new List<LibraryApp>
        {
            new() { AppId = 70, Name = "Half-Life" + (char)0x202E, Kind = "game" }, new() { AppId = 70, Name = "outra vez", Kind = "game" }, new() { AppId = 0, Name = "zero", Kind = "game" },
            new() { AppId = 731, Name = "Servidor", Kind = "tool" }, null!, new() { AppId = 9, Name = new string('n', 500) + "\nfim", Kind = "demo" },
        });
        check("Biblioteca: a resposta do helper lê-se como um ficheiro: um por jogo, sem zero nem tipos fora, nomes limpos e curtos",
            limpo.Count == 2 && limpo[0].Name == "Half-Life" && limpo[1].Name!.Length <= 200 && !limpo[1].Name!.Contains('\n'), string.Join(",", limpo.Select(x => x.AppId)));

        // A lista da conta: a biblioteca, com as horas e o instalado deste PC; nada só por estar instalado ou no localconfig
        const string eu = "76561197960265729", outro = "76561197960265730";
        var biblioteca = new List<LibraryApp>
        {
            new() { AppId = 70, Name = "Half-Life", Kind = "game" }, new() { AppId = 4000, Name = "Garry's Mod", Kind = "game" },
            new() { AppId = 440, Name = "Team Fortress 2", Kind = "game", ForEveryone = true }, new() { AppId = 480, Name = "Spacewar", Kind = "game", ForEveryone = true },
            new() { AppId = 1840, Name = "Source Filmmaker", Kind = "application", ForEveryone = true },
        };
        var corridos = new List<OwnedGame> { new() { AppId = 70, Minutes = 125, LastPlayed = 1_700_000_000 }, new() { AppId = 480, Minutes = 3 }, new() { AppId = 12345, Minutes = 50 } };
        var instalados = new List<OwnedGame>
        {
            new() { AppId = 4000, Name = "Garry's Mod", Installed = true, InstalledBy = outro }, new() { AppId = 1840, Name = "SFM", Installed = true, InstalledBy = eu },
            new() { AppId = 5368860, Name = "Grilluminati Demo", Installed = true, InstalledBy = outro },
        };
        var conta = OwnedGames.ForAccount(biblioteca, eu, corridos, instalados);
        string Ids(IEnumerable<OwnedGame> l) => string.Join(",", l.Select(x => x.AppId));
        check("Biblioteca: a lista é a da conta: jogos que tem e não estão instalados entram, os instalados por outra conta que ela não tem não",
            conta.Any(x => x is { AppId: 70, Installed: false, Minutes: 125, LastPlayed: 1_700_000_000 }) && conta.Any(x => x is { AppId: 4000, Installed: true })
            && !conta.Any(x => x.AppId is 5368860 or 12345), Ids(conta));
        check("Biblioteca: um jogo do pacote 0 (que a Steam diz que todas as contas têm) só entra se a conta o correu ou o instalou ela",
            !conta.Any(x => x.AppId == 440) && conta.Any(x => x.AppId == 480) && conta.Any(x => x.AppId == 1840), Ids(conta));
        check("Biblioteca: o nome vem da Steam e a lista fica por nome", conta.Single(x => x.AppId == 1840).Name == "Source Filmmaker" && conta.First().Name == "Garry's Mod", Ids(conta));
        check("Biblioteca: sem biblioteca a lista é vazia (nunca os instalados deste PC)", OwnedGames.ForAccount(null!, eu, corridos, instalados).Count == 0, "");

        // Sem a palavra da Steam: só os ficheiros da conta (o localconfig e o que ela instalou)
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-biblioteca-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "steamapps"));
            File.WriteAllText(Path.Combine(dir, "steamapps", "appmanifest_70.acf"), "\"AppState\"\n{\n\"appid\"\t\"70\"\n\"name\"\t\"Half-Life\"\n\"LastOwner\"\t\"" + outro + "\"\n}\n");
            File.WriteAllText(Path.Combine(dir, "steamapps", "appmanifest_220.acf"), "\"AppState\"\n{\n\"appid\"\t\"220\"\n\"name\"\t\"Half-Life 2\"\n\"LastOwner\"\t\"" + eu + "\"\n}\n");
            File.WriteAllText(Path.Combine(dir, "steamapps", "appmanifest_10.acf"), "\"AppState\"\n{\n\"appid\"\t\"10\"\n\"name\"\t\"Counter-Strike\"\n\"LastOwner\"\t\"0\"\n}\n");
            var cfg = Path.Combine(dir, "userdata", SteamIds.Id32(eu)!, "config");
            Directory.CreateDirectory(cfg);
            File.WriteAllText(Path.Combine(cfg, "localconfig.vdf"), "\"UserLocalConfigStore\"\n{\n\"Software\"\n{\n\"Valve\"\n{\n\"Steam\"\n{\n\"apps\"\n{\n\"730\"\n{\n\"Playtime\"\t\"90\"\n}\n}\n}\n}\n}\n}\n");
            var local = OwnedGames.FromLocal(dir, eu);
            check("Biblioteca: sem a Steam, só os jogos da conta neste PC (o localconfig dela e o que ela instalou), nunca os de outra conta",
                Ids(local) == "220,730" && OwnedGames.FromLocal(dir, null!).Count == 0, Ids(local));
            check("Biblioteca: o appmanifest diz quem o instalou (LastOwner, só se for um SteamID)",
                OwnedGames.Installed(dir).Single(x => x.AppId == 220).InstalledBy == eu && OwnedGames.Installed(dir).Single(x => x.AppId == 10).InstalledBy == null, "");
            var comFicheiros = OwnedGames.ForAccount(biblioteca, dir, eu);
            check("Biblioteca: com os ficheiros deste PC, o instalado por outra conta conta como instalado para quem o tem", comFicheiros.Single(x => x.AppId == 70).Installed, Ids(comFicheiros));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // Trocar de conta: a lista velha deixa de servir e lê-se outra vez
        var t0 = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        check("Biblioteca: a lista lida para uma conta não serve para outra; sem saber a conta, fica a que há",
            SteamLibrary.StillFor(eu, eu) && !SteamLibrary.StillFor(eu, outro) && SteamLibrary.StillFor(eu, null) && !SteamLibrary.StillFor(null, eu), "");
        check("Biblioteca: lê-se outra vez com Refresh, outra conta, a última leitura falhada ou passados 30 s; não a cada visita",
            !SteamLibrary.ReadAgain(false, false, eu, eu, t0, t0.AddSeconds(10)) && SteamLibrary.ReadAgain(true, false, eu, eu, t0, t0.AddSeconds(1))
            && SteamLibrary.ReadAgain(false, false, eu, outro, t0, t0.AddSeconds(1)) && SteamLibrary.ReadAgain(false, true, eu, eu, t0, t0.AddSeconds(1))
            && SteamLibrary.ReadAgain(false, false, eu, eu, t0, t0.AddSeconds(31)) && SteamLibrary.ReadAgain(false, false, null, null, t0, t0), "");
        var marcados = new HashSet<uint> { 70, 220, 440 };
        SRT.MainWindow.IdleKeepOwned(marcados, new[] { new OwnedGame { AppId = 220 }, new OwnedGame { AppId = 440 } });
        var semLista = new HashSet<uint> { 70 };
        SRT.MainWindow.IdleKeepOwned(semLista, null!);
        check("Biblioteca: com a lista de outra conta, os vistos de jogos que ela não tem saem (nunca arrancam na conta nova)",
            marcados.SetEquals(new uint[] { 220, 440 }) && semLista.Contains(70), string.Join(",", marcados));
        check("Biblioteca: a linha sem jogos diz que está a ler, porque não leu, ou que a conta não tem jogos",
            SRT.MainWindow.IdleNoGamesText(false, true, null) == "Reading this Steam account's games…"
            && SRT.MainWindow.IdleNoGamesText(false, false, "Steam isn't running.") == "Steam isn't running."
            && SRT.MainWindow.IdleNoGamesText(true, false, null) == "No games of this Steam account were found."
            && SRT.MainWindow.IdleNoGamesText(false, true, "Steam isn't running.") == "Reading this Steam account's games…", "");
    }

    /// <summary>
    /// A conta em uso com a Steam de hoje, que deixa o ActiveUser a 0: o loginusers.vdf diz quem entrou por último, e com isso os jogos
    /// param ao trocar de conta e as páginas dizem "Steam: nome". O Idle e as Achievements já não leem o ActiveSteamId sozinho.
    /// </summary>
    static void ContaEmUso(Action<string, bool, string> check)
    {
        const string a = "76561197960265729", b = "76561197960265730";
        var contas = new[] { new LocalAccount(a, "acc-a", "A", false, 100), new LocalAccount(b, "acc-b", "B", true, 200) };
        var emUso = Steam.InUse(null, steamRunning: true, contas);
        var parar = SteamGames.ToStop(new[] { (440u, a) }, cs2Running: false, emUso, steamRunning: true);
        check("Conta em uso: com o ActiveUser a 0, a conta que entrou por último na Steam para os jogos da outra",
            emUso == b && parar is [(440, "Steam switched to another account.")] && SteamGames.ToStop(new[] { (440u, b) }, false, emUso, true).Count == 0
            && SteamGames.ToStop(new[] { (440u, a) }, false, null, true).Count == 0, $"{emUso} {parar.Count}");
        var ficheiros = new[] { Src("Views", "MainWindow.Idle.cs"), Src("Views", "MainWindow.Achievements.cs"), Src("Views", "MainWindow.SteamGames.cs") };
        check("Conta em uso: o Idle e as Achievements (paragem ao trocar de conta, \"Steam: nome\", Apply, Undo) usam a conta em uso, não o ActiveSteamId",
            ficheiros.All(f => !f.Contains("Steam.ActiveSteamId()")) && ficheiros[2].Contains("_games.Tick(Steam.Cs2Running, Steam.InUseSteamId(), Steam.IsRunning)")
            && ficheiros[1].Contains("string AchAccountNow() => Steam.InUseSteamId() is string id"), "");
    }

    /// <summary>Os ficheiros da Steam deste PC leem-se (sem a Steam: só a leitura do appcache).</summary>
    static void BibliotecaDestePc(Action<string, bool, string> env)
    {
        var dir = Steam.InstallDir();
        var t = Stopwatch.StartNew();
        var cand = dir == null ? null : SteamLibrary.ReadCandidates(dir, out _);
        env("Biblioteca: o appcache da Steam deste PC dá os jogos candidatos", cand is { Count: > 0 },
            $"{cand?.Count ?? 0} candidatos, {cand?.Count(c => c.ForEveryone) ?? 0} do pacote 0, {t.ElapsedMilliseconds} ms");
    }

    static void Lancador(Action<string, bool, string> check)
    {
        var casos = new[] { "simples", "com espaço", "aspas\"dentro", @"C:\Program Files\x\", @"fim\\", "", "a\\\"b" };
        var cmd = HelperLauncher.CommandLine(@"C:\Program Files\App\app.exe", casos);
        var argv = Argv(cmd);
        check("Lançador: a linha de comando volta igual pelo CommandLineToArgvW", argv.Skip(1).SequenceEqual(casos) && argv[0] == @"C:\Program Files\App\app.exe", string.Join(" | ", argv));
        var atual = new System.Collections.Hashtable
        {
            ["PATH"] = @"C:\Windows", ["DOTNET_STARTUP_HOOKS"] = "x.dll", ["CORECLR_PROFILER"] = "{1}", ["COR_ENABLE_PROFILING"] = "1", ["COMPlus_X"] = "1",
            ["SteamAppId"] = "999", ["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = @"C:\ProgramData\x",
        };
        var env = HelperLauncher.EnvFor(atual, new Dictionary<string, string> { ["__COMPAT_LAYER"] = "RunAsInvoker" });
        check("Lançador: o helper não herda variáveis que metem código no .NET nem o SteamAppId da app",
            env.ContainsKey("PATH") && !env.Keys.Any(k => k.StartsWith("COR", StringComparison.OrdinalIgnoreCase) || k.StartsWith("COMPlus", StringComparison.OrdinalIgnoreCase) || k == "DOTNET_STARTUP_HOOKS")
            && !env.ContainsKey("SteamAppId") && env["__COMPAT_LAYER"] == "RunAsInvoker" && env.ContainsKey("DOTNET_BUNDLE_EXTRACT_BASE_DIR"), string.Join(",", env.Keys));
        var block = HelperLauncher.Block(new Dictionary<string, string> { ["b"] = "2", ["A"] = "1", ["mau=nome"] = "x", ["c"] = "tem\0nul" });
        check("Lançador: o bloco de ambiente vai ordenado, acaba em dois NUL e deixa de fora nomes e valores maus", block == "A=1\0b=2\0\0", block.Replace("\0", "\\0"));
        var src = Src("Core", "Steam", "Local", "HelperLauncher.cs");
        check("Lançador: como admin usa o token do Explorer e recusa um token elevado (nunca corre o helper como admin)",
            src.Contains("CreateProcessWithTokenW(token") && src.Contains("GetShellWindow()") && src.Contains("if (Elevated(t)) throw"), "");
        check("Lançador: cada helper nasce suspenso, entra no Job e só depois corre; sem Job não corre",
            src.Contains("CreateSuspended") && src.IndexOf("AssignProcessToJobObject(job, proc)") < src.IndexOf("ResumeThread(thread)") && src.Contains("KillOnJobClose"), "");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CommandLineToArgvW(string cmd, out int n);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr p);

    static List<string> Argv(string cmd)
    {
        var p = CommandLineToArgvW(cmd, out var n);
        try { return Enumerable.Range(0, n).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * IntPtr.Size))!).ToList(); }
        finally { LocalFree(p); }
    }

    static void Assinatura(Action<string, bool, string> check, Action<string, bool, string> env)
    {
        bool S(string dn, string org) => Adb.IsSubject(new X500DistinguishedName(dn), org, "US");
        check("Steam: o assinante tem de ser Valve Corp. dos EUA, campo a campo",
            S("CN=Valve Corp., O=Valve Corp., L=Bellevue, S=Washington, C=US", "Valve Corp.") && !S("CN=x, O=Valve Corp. Fake, C=US", "Valve Corp.")
            && !S("CN=x, OU=\"O=Valve Corp.\", O=Outra, C=US", "Valve Corp.") && !S("O=Valve Corp., C=RU", "Valve Corp."), "");
        check("Steam: a verificação da Google continua igual", Adb.IsGoogleSubject(new X500DistinguishedName("CN=Google LLC, O=Google LLC, C=US")) && !Adb.IsGoogleSubject(new X500DistinguishedName("O=Valve Corp., C=US")), "");
        var dll = SteamClientNative.DllPath(Steam.InstallDir());
        env("Steam: o steamclient64.dll deste PC está assinado pela Valve", dll != null && File.Exists(dll) && Adb.IsValveSigned(dll), dll ?? "sem Steam");
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-falso-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        File.WriteAllBytes(Path.Combine(tmp, SteamClientNative.DllName), new byte[] { 0x4D, 0x5A, 0, 0 });
        var why = SteamClientNative.Load(tmp);
        check("Steam: um steamclient64.dll que não é da Valve não é carregado", why != null && why.Contains("signed"), why ?? "carregou");
        check("Steam: sem Steam instalada diz porquê", SteamClientNative.Load(Path.Combine(tmp, "nada")) is string w && w.Contains("isn't installed"), "");
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var program = Src("Program.cs");
        var at = program.IndexOf("SteamHelper.IsHelper(args)", StringComparison.Ordinal);
        check("Idle: o helper despacha logo a seguir a fechar a pesquisa de DLLs, antes do WPF e das pastas",
            at > program.IndexOf("LockDllSearch();", StringComparison.Ordinal) && at < program.IndexOf("Loc.Hook();", StringComparison.Ordinal) && at < program.IndexOf("FolderProblem(", StringComparison.Ordinal), "");
        var helper = Src("Core", "Steam", "Local", "SteamHelper.cs") + Src("Core", "Steam", "Local", "SteamClientNative.cs");
        check("Idle: o helper não escreve ficheiros nem o Log", !helper.Contains("File.Write") && !helper.Contains("Log.") && !helper.Contains("Store.Save"), "");
        check("Idle: o código do SAM leva o aviso zlib e diz que foi alterado",
            new[] { "SteamClientNative.cs", "StatsSchema.cs" }.All(f => Src("Core", "Steam", "Local", f) is var s && s.Contains("Copyright (c) 2024 Rick") && s.Contains("This notice may not be removed") && s.Contains("ALTERED SOURCE VERSION")), "");
        var notices = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "THIRD-PARTY-NOTICES"));
        check("Idle: o SAM está nos avisos de terceiros com a licença zlib", notices.Contains("Steam Achievement Manager") && notices.Contains("zlib"), "");
        var sa = Src("Core", "Steam", "SteamAccounts.cs");
        check("Idle: fechar a Steam pela app para os jogos primeiro", sa.IndexOf("await StopBeforeClose();", StringComparison.Ordinal) is var i && i > 0 && i < sa.IndexOf("if (SteamClosedNow()) { await WhileClosed", StringComparison.Ordinal), "");
        var win = Src("Views", "MainWindow.Window.cs");
        check("Idle: fechar a app para os jogos", win.Contains("StopSteamGames();"), "");
        // 1.2: o motor corre com o Idle ou as Achievements (partes separadas, InstaladorTests.cs)
        check("Idle: desligado por defeito, também para quem já tem definições (a parte Idle, e as Achievements)", !new SRT.Settings().PartSteamGames && !SRT.Core.Parts.All.SteamGames
            && !SRT.Core.Parts.All.Achievements && Src("Views", "MainWindow.SteamGames.cs").Contains("_s?.Parts.GamesEngine != true"), "");
        var nativo = Src("Core", "Steam", "Local", "SteamClientNative.cs");
        var semJogo = nativo.IndexOf("bool SignedInWithoutGame(", StringComparison.Ordinal);
        var corpo = semJogo < 0 ? "" : nativo[semJogo..nativo.IndexOf("public bool LoggedOn", semJogo, StringComparison.Ordinal)];
        check("Idle: a Steam que recusa o jogo é vista outra vez sem jogo (SteamAppId apagado), e tudo o que se abre é largado",
            !nativo.Contains("Steam isn't signed in, or the game is locked by Family Sharing") && nativo.Contains("Refused(SignedInWithoutGame(appId, out var owns), owns)")
            && corpo.Contains("SetEnvironmentVariable(\"SteamAppId\", null)") && corpo.Contains("ClientReleaseUser") && corpo.Split("ClientReleaseSteamPipe").Length == 3
            && corpo.Contains("UserLoggedOn") && corpo.Contains("AppsIsSubscribedApp"), "");
        var semJogoLib = nativo.IndexOf("public string ConnectWithoutGame(", StringComparison.Ordinal);
        var lig = semJogoLib < 0 ? "" : nativo[semJogoLib..nativo.IndexOf("bool SignedInWithoutGame(", semJogoLib, StringComparison.Ordinal)];
        var helperSrc = Src("Core", "Steam", "Local", "SteamHelper.cs");
        var libClass = helperSrc[helperSrc.IndexOf("public sealed class RealLibrary", StringComparison.Ordinal)..helperSrc.IndexOf("public sealed class RealGame", StringComparison.Ordinal)];
        check("Biblioteca: o helper da biblioteca liga à Steam sem jogo (SteamAppId apagado, sem stats) e não muda nada",
            lig.Contains("SetEnvironmentVariable(\"SteamAppId\", null)") && !lig.Contains("ClientGetISteamUserStats") && !lig.Contains("UtilsGetAppID")
            && libClass.Contains("_c.ConnectWithoutGame(") && !libClass.Contains("SetAchievement") && !libClass.Contains("StoreStats") && !libClass.Contains("RequestUserStats"), "");
        var paginas = Src("Views", "MainWindow.Idle.cs") + Src("Views", "MainWindow.Achievements.cs");
        var motor = Src("Views", "MainWindow.SteamGames.cs");
        check("Biblioteca: o Idle e as Achievements mostram a biblioteca da conta, não os jogos instalados no PC",
            !paginas.Contains("OwnedGames.FromLocal(") && paginas.Contains("LibraryNow()") && motor.Contains("games.ReadLibrary()")
            && motor.Contains("OwnedGames.ForAccount(apps, dir, id)") && Src("MainWindow.xaml.cs").Contains("WatchLibrary();"), "");
        check("Biblioteca: uma leitura que acaba logo (a Steam fechada) não deixa a página presa a ler para sempre",
            motor.Contains("_libraryRead = read.IsCompleted ? null : read;") && motor.Contains("_libraryRead = null;"), "");
        check("Idle: o helper a sério espera pela Steam a entrar e liga de novo do zero em cada tentativa",
            Src("Core", "Steam", "Local", "SteamHelper.cs") is var sh && sh.Contains("SteamHelper.ConnectWaiting(() =>") && sh.Contains("if (why != null) _c.Dispose();"), "");
        check("Idle: nada no helper nem no gestor volta a tentar sozinho",!Src("Core", "Steam", "Local", "SteamGames.cs").Contains("retry", StringComparison.OrdinalIgnoreCase)
            && !Src("Core", "Steam", "Local", "HelperConnection.cs").Contains("retry", StringComparison.OrdinalIgnoreCase), "");
    }

    // ------------------------------------------------------------ Processos a sério (o runner como helper, sem Steam)

    /// <summary>Conta os arranques, para provar que nada tenta outra vez.</summary>
    sealed class Contador(IHelperStarter inner) : IHelperStarter
    {
        public int Starts;
        public readonly List<int> Pids = new();
        public HelperProcess Start(IReadOnlyList<string> args) { Starts++; var p = inner.Start(args); lock (Pids) Pids.Add(p.Pid); return p; }
    }

    static bool Vivo(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch { return false; }
    }

    static async Task<bool> Ate(Func<bool> cond, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (cond()) return true; await Task.Delay(100); }
        return cond();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool IsProcessInJob(SafeProcessHandle process, IntPtr job, out bool result);

    static bool NoJob(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return IsProcessInJob(p.SafeHandle, IntPtr.Zero, out var r) && r; } catch { return false; }
    }

    /// <summary>
    /// O exe Release da app (manifesto requireAdministrator), se já foi compilado (salta no CI): arrancado sem admin por
    /// CreateProcess falha com 740 (pede elevação); pelo lançador, com o __COMPAT_LAYER, arranca sem admin e responde como helper.
    /// </summary>
    /// <summary>O exe da build Release (dotnet build -c Release), na pasta do TargetFramework do csproj.</summary>
    public static string ReleaseExe()
    {
        var tfm = System.Text.RegularExpressions.Regex.Match(Src("ServerRouteTool.csproj"), "<TargetFramework>([^<]+)</TargetFramework>").Groups[1].Value;
        return Path.Combine(SecurityTests.Repo(), "src", "bin", "Release", tfm, "win-x64", AppIds.ExeName);
    }

    static async Task ExeDaApp(Action<string, bool, string> env)
    {
        var exe = ReleaseExe();
        if (!File.Exists(exe)) { env("Processos: o exe Release da app arranca como helper sem admin", false, "sem a build Release"); return; }
        var semCompat = 0;
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in SteamHelper.Args(440, SteamHelper.NewPipeName(), "ok")) psi.ArgumentList.Add(a);
            psi.Environment.Remove("__COMPAT_LAYER");
            using var p = Process.Start(psi);
            p?.Kill();
        }
        catch (System.ComponentModel.Win32Exception ex) { semCompat = ex.NativeErrorCode; }
        using var launcher = new HelperLauncher(exe, () => false);
        string? why = null;
        var ok = false;
        try
        {
            using var c = await HelperConnection.Open(launcher, 440, "ok");
            ok = (await c.Ask(HelperProtocol.OpHello)).Ok;
            await c.Stop("teste");
        }
        catch (Exception ex) { why = ex.Message; }
        env("Processos: o exe da app pede admin (740) e o lançador arranca-o sem admin como helper", semCompat == 740 && ok, $"sem compat: {semCompat}; {why}");
    }

    static async Task Processos(Action<string, bool, string> check, Action<string, bool, string> env)
    {
        var exe = Environment.ProcessPath!;
        // 1. Vários jogos ao mesmo tempo, achievements, histórico e desfazer, parar tudo
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var starter = new Contador(launcher);
            using var games = new SteamGames(starter, fake: "ok");
            var r = await Task.WhenAll(new uint[] { 440, 480, 730 }.Select(id => games.StartIdle(id, cs2Running: false)));
            check("Processos: três jogos começam ao mesmo tempo, um helper cada", r.All(x => x.Result == StartResult.Started) && starter.Starts == 3 && starter.Pids.All(Vivo),
                string.Join(" | ", r.Select(x => $"{x.Result} {x.Why}")));
            check("Processos: cada helper está dentro de um Job", starter.Pids.All(NoJob), "");
            check("Processos: começar outra vez um jogo que já corre não abre outro helper", (await games.StartIdle(440, false)).Result == StartResult.AlreadyRunning && starter.Starts == 3, "");
            check("Processos: os jogos que correm ficam com a conta do helper", games.Sessions.All(s => s.SteamId == FakeGame.FakeSteamId) && games.Idling.Count == 3, "");

            var list = await games.Achievements(480, false);
            check("Processos: a lista de achievements chega pelo pipe", list.Count == 5 && list.Count(a => a.Achieved) == 1 && list.Single(a => a.Id == "ACH_5").Protected, list.Count.ToString());
            var hist = new AchievementHistory();
            var (items, failed, entry) = await games.SetAchievements(480, false, new[] { new AchievementChange { Id = "ACH_2", On = true }, new AchievementChange { Id = "ACH_5", On = true } }, hist, "Spacewar");
            check("Processos: desbloquear muda o que pode e diz o que recusou (protegido)", items.Single(a => a.Id == "ACH_2").Achieved && !items.Single(a => a.Id == "ACH_5").Achieved && failed.Any(f => f.StartsWith("ACH_5")),
                string.Join(" | ", failed));
            check("Processos: o histórico guarda só o que mudou", entry != null && entry.Changes.Count == 1 && entry.Changes[0].Id == "ACH_2" && hist.Entries.Count == 1, "");
            var (desfeito, _) = await games.Undo(entry!, false, hist);
            check("Processos: desfazer volta ao estado de antes e marca a entrada", !desfeito.Single(a => a.Id == "ACH_2").Achieved && entry!.Undone && hist.Entries.Count == 2 && hist.Entries[0].Action == "undo", "");
            var undoAgain = false;
            try { await games.Undo(entry!, false, hist); } catch (InvalidOperationException) { undoAgain = true; }
            check("Processos: desfazer duas vezes é recusado", undoAgain, "");
            var tudo = SteamGames.UnlockAll(desfeito);
            var (depoisTudo, _, eTudo) = await games.SetAchievements(480, false, tudo, hist, "Spacewar", "unlock-all");
            check("Processos: desbloquear tudo desbloqueia tudo menos o protegido", depoisTudo.Count(a => a.Achieved) == 4 && !depoisTudo.Single(a => a.Id == "ACH_5").Achieved && eTudo?.Changes.Count == 3, "");

            // Desfazer só na conta Steam em que a mudança foi feita: com outra conta (ou sem conta) nada muda
            var naOutra = new HistoryEntry { Id = "outra", AppId = 480, SteamId = "76561197960265730", Action = "unlock-all", Changes = eTudo!.Changes };
            var semConta = new HistoryEntry { Id = "sem", AppId = 480, SteamId = null, Action = "unlock-all", Changes = eTudo.Changes };
            var recusas = new List<string>();
            foreach (var e in new[] { naOutra, semConta })
                try { await games.Undo(e, false, hist); } catch (InvalidOperationException ex) { recusas.Add(ex.Message); }
            var ficou = await games.Achievements(480, false);
            check("Processos: desfazer numa conta Steam que não é a do histórico é recusado e não muda nada",
                recusas.Count == 2 && recusas[0].Contains("another Steam account") && !naOutra.Undone && !semConta.Undone
                && ficou.Count(a => a.Achieved) == 4 && hist.Entries[0] == eTudo, string.Join(" | ", recusas));

            // Desfazer em parte: o ACH_3 volta a bloquear, o ACH_5 (protegido) a Steam recusa. A entrada não fica desfeita e guarda só o ACH_5
            var emParte = new HistoryEntry { Id = "parte", AppId = 480, SteamId = FakeGame.FakeSteamId, Action = "set",
                Changes = [new AchievementChange { Id = "ACH_3", On = true }, new AchievementChange { Id = "ACH_5", On = false }] };
            var (depoisParte, recusadoParte) = await games.Undo(emParte, false, hist);
            check("Processos: desfazer em parte marca só o que voltou mesmo",
                !depoisParte.Single(a => a.Id == "ACH_3").Achieved && recusadoParte.Any(f => f.StartsWith("ACH_5")) && !emParte.Undone
                && emParte.Changes is [{ Id: "ACH_5", On: false }], string.Join(",", emParte.Changes.Select(c => c.Id)));

            var cs2Bloqueado = false;
            var antes = starter.Starts;
            try { await games.SetAchievements(730, false, new[] { new AchievementChange { Id = "X", On = true } }, hist); } catch (InvalidOperationException) { cs2Bloqueado = true; }
            check("Processos: mudar achievements do CS2 é recusado sem tocar na Steam", cs2Bloqueado && starter.Starts == antes, "");

            await games.Tick(cs2Running: true, activeSteamId: FakeGame.FakeSteamId, steamRunning: true);
            check("Processos: o CS2 a abrir para o idle do CS2 e deixa os outros", games.Get(730)!.State == GameRunState.Stopped && games.Get(730)!.Why!.Contains("CS2 opened")
                && games.Get(440)!.State == GameRunState.Running, games.Get(730)?.Why ?? "");
            check("Processos: com o CS2 aberto o idle do CS2 não começa", (await games.StartIdle(730, cs2Running: true)).Result == StartResult.Refused && starter.Starts == antes, "");

            await games.Tick(cs2Running: false, activeSteamId: "76561197960265730", steamRunning: true);
            check("Processos: a Steam noutra conta para todos os jogos", games.Sessions.All(s => s.State == GameRunState.Stopped) && games.Get(440)!.Why!.Contains("another account"), games.Get(440)?.Why ?? "");
            check("Processos: parados, os helpers saem em 5 s", await Ate(() => !starter.Pids.Any(Vivo), 5000), string.Join(",", starter.Pids.Where(Vivo)));
        }

        // 2. O helper que acaba sozinho (a Steam fechou) diz porquê e ninguém tenta outra vez
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var starter = new Contador(launcher);
            using var games = new SteamGames(starter, fake: "end");
            var r = await games.StartIdle(440, false);
            var parou = await Ate(() => games.Get(440)?.State == GameRunState.Stopped, 9000);
            check("Processos: o helper que perde a Steam acaba e diz porquê", r.Result == StartResult.Started && parou && games.Get(440)!.Why == "Steam was closed.", games.Get(440)?.Why ?? "");
            await Task.Delay(2500);
            check("Processos: depois de acabar não volta a arrancar sozinho", starter.Starts == 1 && games.Get(440)!.State == GameRunState.Stopped && !starter.Pids.Any(Vivo), $"{starter.Starts} arranques");
        }

        // 3. Sem Steam: falha uma vez com a razão
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var starter = new Contador(launcher);
            using var games = new SteamGames(starter, fake: "nosteam");
            var r = await games.StartIdle(440, false);
            check("Processos: sem a Steam falha uma vez, com a razão", r.Result == StartResult.Failed && r.Why == "Steam isn't running." && starter.Starts == 1 && games.Get(440)!.State == GameRunState.Failed, $"{r.Result} {r.Why}");
            check("Processos: o helper que falhou saiu", await Ate(() => !starter.Pids.Any(Vivo), 5000), "");
        }

        // 4. Comprado há 2 dias: pergunta antes; com o sim, corre. Jogo que a conta não tem: falha.
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            using var games = new SteamGames(launcher, fake: "new");
            var r = await games.StartIdle(440, false);
            check("Processos: um jogo na janela de reembolso pede o sim antes do idle", r.Result == StartResult.NeedsRefundOk && games.Get(440)!.State == GameRunState.Stopped, $"{r.Result} {r.Why}");
            // a página Idle diz há quantos dias foi comprado (Needs your OK)
            var comprado = games.Get(440)!.Purchased;
            check("Processos: o jogo guarda quando foi comprado, e a página diz há 2 dias", comprado > 0 && SRT.MainWindow.IdleBought(comprado, DateTime.UtcNow) == "Bought 2 days ago:",
                $"{comprado} {SRT.MainWindow.IdleBought(comprado, DateTime.UtcNow)}");
            var ok = await games.StartIdle(440, false, refundOk: true);
            check("Processos: com o sim o idle começa", ok.Result == StartResult.Started, $"{ok.Result} {ok.Why}");
            await games.StopAll("fim");
        }
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            using var games = new SteamGames(launcher, fake: "newfree");
            var r = await games.StartIdle(440, false);
            check("Processos: um jogo grátis adicionado há 2 dias começa sem pedir o sim do reembolso", r.Result == StartResult.Started && games.Get(440)!.State == GameRunState.Running,
                $"{r.Result} {r.Why}");
            await games.StopAll("fim");
        }
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            using var games = new SteamGames(launcher, fake: "notowned");
            var r = await games.StartIdle(440, false);
            check("Processos: um jogo que a conta não tem não faz idle", r.Result == StartResult.Failed && r.Why!.Contains("doesn't own"), $"{r.Result} {r.Why}");
            // A sessão recusada fica na lista com o motivo (a página Idle mostra-o), mas o passo Idle de uma automação não a conta como a correr
            var outro = await games.StartIdle(440, false);
            check("Processos: o passo Idle de uma automação falha quando a Steam recusa o jogo",
                games.Sessions.Count == 1 && games.Get(440)!.State == GameRunState.Failed && SteamGames.Running(games.Sessions) == 0
                && !SteamGames.IdleStepRan(new uint[] { 440 }, 0, games.Sessions), $"{outro.Result} {games.Sessions.Count}");
        }
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            using var games = new SteamGames(launcher, fake: "ok");
            var antes = SteamGames.Running(games.Sessions);
            await games.StartIdle(440, false);
            check("Processos: o passo Idle de uma automação conta o jogo que começou, e um que já corria",
                SteamGames.IdleStepRan(new uint[] { 440 }, antes, games.Sessions) && SteamGames.IdleStepRan(new uint[] { 440 }, 1, games.Sessions)
                && SteamGames.Running(games.Sessions) == 1, "");
            await games.StopAll("fim");
        }
        var auto = Src("Views", "MainWindow.Automation.cs");
        check("Processos: o passo Idle de uma automação decide pelos jogos que correm, não pelas sessões todas",
            auto.Contains("SteamGames.IdleStepRan(games, before, w.Games?.Sessions)") && !auto.Contains("w.Games?.Sessions?.Count"), "");
        // A Steam ligada recusa um jogo que a conta não tem: falha logo, uma vez, a dizer isso (e não que a Steam não está ligada)
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var starter = new Contador(launcher);
            using var games = new SteamGames(starter, fake: "refused");
            var t = Stopwatch.StartNew();
            var r = await games.StartIdle(70, false);
            var g = games.Get(70);
            check("Processos: a Steam ligada recusa um jogo que a conta não tem: falha logo com essa razão, e a linha diz Didn't start",
                r.Result == StartResult.Failed && r.Why == SteamClientNative.Refused(true, false).Why && starter.Starts == 1 && t.Elapsed < TimeSpan.FromSeconds(8)
                && g?.State == GameRunState.Failed && SRT.MainWindow.IdleRowStatus(false, g.State) == SRT.IdleStatus.Failed, $"{r.Result} {r.Why} {t.Elapsed.TotalSeconds:0.0} s");
        }
        // A Steam ainda a entrar (acabou de reiniciar na troca de conta): o helper espera e o jogo começa
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var starter = new Contador(launcher);
            using var games = new SteamGames(starter, fake: "signing");
            var r = await games.StartIdle(440, false);
            check("Processos: com a Steam ainda a entrar o helper espera e o jogo começa, sem outro arranque",
                r.Result == StartResult.Started && starter.Starts == 1 && games.Get(440)?.State == GameRunState.Running, $"{r.Result} {r.Why}");
            await games.StopAll("fim");
        }
        // O erro do auxiliar vai para o Log e para o ecrã: numa linha só e curto, venha como vier
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            using var games = new SteamGames(launcher, fake: "noisy");
            var r = await games.StartIdle(440, false);
            var why = games.Get(440)?.Why ?? "";
            check("Processos: o erro do auxiliar fica numa linha e curto, no resultado e no jogo",
                r.Result == StartResult.Failed && why.StartsWith("Steam said no.") && r.Why == why
                && why.Length <= SteamGames.MaxWhy && !why.Any(c => c is '\r' or '\n'), $"{r.Result} {why.Length}");
        }

        // 5. A app a fechar ou a rebentar: fechar o Job acaba com todos os helpers
        {
            var launcher = new HelperLauncher(exe, () => false);
            var starter = new Contador(launcher);
            var games = new SteamGames(starter, fake: "ok");
            await Task.WhenAll(games.StartIdle(440, false), games.StartIdle(570, false));
            var vivos = starter.Pids.All(Vivo);
            launcher.Dispose();   // o handle do Job fecha, como quando o processo da app morre
            check("Processos: fechar o Job (a app a morrer) acaba com todos os helpers", vivos && await Ate(() => !starter.Pids.Any(Vivo), 5000), string.Join(",", starter.Pids.Where(Vivo)));
            games.Dispose();
        }
        {
            using var launcher = new HelperLauncher(exe, () => false);
            var starter = new Contador(launcher);
            using var games = new SteamGames(starter, fake: "ok");
            await games.StartIdle(440, false);
            launcher.KillAll();
            check("Processos: KillAll acaba com os helpers e o jogo fica parado com a razão",
                await Ate(() => !starter.Pids.Any(Vivo), 5000) && await Ate(() => games.Get(440)?.State == GameRunState.Stopped, 5000), games.Get(440)?.Why ?? "");
        }

        // 6. O helper sem ninguém a ligar sai sozinho; o pipe a fechar faz o helper sair
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            using var p = launcher.Start(SteamHelper.Args(440, SteamHelper.NewPipeName(), "ok"));
            check("Processos: um helper a quem a app nunca liga sai sozinho", p.WaitExit(8000) && p.ExitCode == SteamHelper.ExitNoApp, p.ExitCode?.ToString() ?? "ainda vivo");
            var c = await HelperConnection.Open(launcher, 440, "ok");
            var pid = c.Pid;
            var hello = await c.Ask(HelperProtocol.OpHello);
            c.Dispose();
            check("Processos: fechar o pipe faz o helper sair", hello.Ok && await Ate(() => !Vivo(pid), 5000), "");
            var c2 = await HelperConnection.Open(launcher, 440, "ok");
            var pid2 = c2.Pid;
            await c2.Stop("teste");
            check("Processos: quit faz o helper sair com 0", await Ate(() => !Vivo(pid2), 5000), "");
            c2.Dispose();
        }

        // 6b. O exe da app pede admin no manifesto: sem admin só arranca com o __COMPAT_LAYER=RunAsInvoker que o lançador põe
        await ExeDaApp(env);

        // 7. Um pipe com o mesmo nome feito por outro processo não é usado
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var impostor = new Impostor(launcher);
            var recusado = false;
            string why = "";
            try { using var c = await HelperConnection.Open(impostor, 440, "ok"); }
            catch (Exception ex) { recusado = ex.Message.Contains("Another program"); why = ex.Message; }
            check("Processos: um pipe de outro processo com o nome do helper é recusado", recusado, why);
            impostor.Server?.Dispose();
            check("Processos: o processo que não respondeu foi parado", impostor.Pid is int ip && await Ate(() => !Vivo(ip), 5000), "");
        }

        // 8. Um helper lento demais é parado
        using (var launcher = new HelperLauncher(exe, () => false))
        {
            var c = await HelperConnection.Open(launcher, 440, "slow");
            var parado = false;
            try { await c.Ask(HelperProtocol.OpHello, wait: TimeSpan.FromMilliseconds(300)); } catch (TimeoutException) { parado = true; }
            check("Processos: um helper que não responde a tempo é parado", parado && await Ate(() => !Vivo(c.Pid), 5000) && c.EndedWhy!.Contains("didn't answer"), c.EndedWhy ?? "");
            c.Dispose();
        }
    }

    /// <summary>
    /// Como admin (a app instalada) o helper arranca pelo CreateProcessWithTokenW, e o Secondary Logon do Windows põe cada processo
    /// num Job seu antes de a app o ter. Simula-se isso sem admin: cada processo novo entra num Job próprio antes do da app. Com um
    /// Job só para todos, o primeiro helper prendia esse Job ao Job do Windows e o segundo era recusado (erro 5): a biblioteca lia-se
    /// e o Idle do jogo a seguir falhava com "Couldn't keep the Steam helper under the app's control".
    /// </summary>
    static async Task JobsComoAdmin(Action<string, bool, string> check)
    {
        var exe = Environment.ProcessPath!;
        var doWindows = new List<SafeFileHandle>();
        void Proprio(SafeProcessHandle p)
        {
            var j = CreateJobObjectW(IntPtr.Zero, null);
            lock (doWindows) doWindows.Add(j);
            if (!AssignProcessToJobObject(j, p)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "o Job do Windows");
        }
        try
        {
            using (var launcher = new HelperLauncher(exe, () => false, Proprio))
            {
                var starter = new Contador(launcher);
                using var games = new SteamGames(starter, fake: "ok");
                string? why = null;
                string? id = null;
                try { (id, _) = await games.ReadLibrary(); } catch (Exception ex) { why = ex.Message; }
                // O helper da biblioteca sai a seguir. Espera-se também que o Windows o tire da conta do Job: com a máquina carregada o
                // processo já tinha saído e o Job ainda o contava, o arranque seguinte não o fechava e ficavam 3 Jobs
                await Ate(() => !starter.Pids.Any(Vivo) && launcher.EmptyJobs == launcher.OpenJobs, 5000);
                var r = await Task.WhenAll(new uint[] { 440, 730 }.Select(a => games.StartIdle(a, cs2Running: false)));
                var vivos = starter.Pids.Skip(1).ToList();
                check("Idle como admin: com cada helper já num Job do Windows, a biblioteca e depois dois jogos arrancam, cada um dentro de um Job da app",
                    id == FakeGame.FakeSteamId && r.All(x => x.Result == StartResult.Started) && starter.Starts == 3 && vivos.All(Vivo) && vivos.All(NoJob),
                    why ?? string.Join(" | ", r.Select(x => $"{x.Result} {x.Why}")));
                check("Idle como admin: os Jobs dos helpers que já saíram fecham-se no arranque seguinte (não se acumulam)",
                    launcher.OpenJobs == 2, $"{launcher.OpenJobs} Jobs");
                launcher.KillAll();
                check("Idle como admin: KillAll acaba com todos os helpers", await Ate(() => !starter.Pids.Any(Vivo), 5000), string.Join(",", starter.Pids.Where(Vivo)));
            }
            {
                var launcher = new HelperLauncher(exe, () => false, Proprio);
                var starter = new Contador(launcher);
                var games = new SteamGames(starter, fake: "ok");
                await Task.WhenAll(games.StartIdle(440, false), games.StartIdle(570, false));
                var vivos = starter.Pids.Count == 2 && starter.Pids.All(Vivo);
                launcher.Dispose();   // a app a fechar ou a rebentar
                check("Idle como admin: fechar a app acaba com todos os helpers", vivos && await Ate(() => !starter.Pids.Any(Vivo), 5000), string.Join(",", starter.Pids.Where(Vivo)));
                games.Dispose();
            }
        }
        finally { lock (doWindows) foreach (var j in doWindows) j.Dispose(); }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateJobObjectW(IntPtr sa, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    /// <summary>A biblioteca pelo helper a sério (o runner com --fake): a conta e os jogos dela, outra conta, a Steam fechada.</summary>
    static async Task ProcessosBiblioteca(Action<string, bool, string> check)
    {
        var exe = Environment.ProcessPath!;
        using var launcher = new HelperLauncher(exe, () => false);
        var starter = new Contador(launcher);
        using (var games = new SteamGames(starter, fake: "ok"))
        {
            var (id, list) = await games.ReadLibrary();
            check("Processos: a biblioteca vem pelo helper da biblioteca, com a conta e os jogos dela (instalados ou não), e o helper sai a seguir",
                id == FakeGame.FakeSteamId && list.Select(g => g.AppId).SequenceEqual(new uint[] { 70, 4000, 440 }) && list.Single(g => g.AppId == 440).ForEveryone
                && starter.Starts == 1 && await Ate(() => !starter.Pids.Any(Vivo), 5000), $"{id} {string.Join(",", list.Select(g => g.AppId))}");
            check("Processos: ler a biblioteca não põe nenhum jogo a correr", games.Sessions.Count == 0 && games.Idling.Count == 0, "");
        }
        using (var games = new SteamGames(starter, fake: "other"))
        {
            var (id, list) = await games.ReadLibrary();
            check("Processos: com outra conta na Steam, a biblioteca é a dessa conta", id == FakeGame.OtherSteamId && list is [{ AppId: 220 }], $"{id} {list.Count}");
        }
        using (var games = new SteamGames(starter, fake: "nosteam"))
        {
            string? why = null;
            try { await games.ReadLibrary(); } catch (Exception ex) { why = ex.Message; }
            check("Processos: com a Steam fechada a biblioteca não vem e diz porquê", why == "Steam isn't running.", why ?? "veio");
        }
        {
            using var c = await HelperConnection.Open(launcher, 440, "ok");
            var r = await c.Ask(HelperProtocol.OpLibrary);
            check("Processos: o helper de um jogo não dá a biblioteca", !r.Ok && r.Games == null && r.Error!.Contains("not the library"), r.Error ?? "");
            await c.Stop("teste");
        }
    }

    /// <summary>
    /// "--steam-local ...": o motor com a Steam a sério deste PC, sem janela (o guião manual). Corre sem admin, como os testes.
    /// games | idle &lt;jogo&gt;[,&lt;jogo&gt;...] [segundos] | ach &lt;jogo&gt; | set &lt;jogo&gt; &lt;id&gt; on|off | undo. O histórico fica na pasta temporária.
    /// </summary>
    public static async Task<int> Cli(string[] args)
    {
        var steamDir = Steam.InstallDir();
        var me = Steam.InUseSteamId();
        Console.WriteLine($"Steam: {steamDir ?? "não instalada"} · a correr: {Steam.IsRunning} · conta: {me ?? "nenhuma"} · CS2 aberto: {Steam.Cs2Running}");
        using var launcher = new HelperLauncher(Environment.ProcessPath!);
        using var games = new SteamGames(launcher);
        games.Changed += g => Console.WriteLine($"  [{DateTime.Now:HH:mm:ss}] {g.AppId}: {g.State}{(g.Why != null ? " · " + g.Why : "")}");
        var histFile = Path.Combine(Path.GetTempPath(), "pickroute-steam-local-" + AchievementHistory.FileName);
        var hist = AchievementHistory.Load(histFile);
        uint App(string s) => uint.Parse(s);
        try
        {
            switch (args.Skip(1).FirstOrDefault())
            {
                case "games":
                    foreach (var g in OwnedGames.FromLocal(steamDir!, me!)) Console.WriteLine($"  {g.AppId,8}  {OwnedGames.Shown(g)}  {(g.Minutes is int m ? m + " min" : "")}  {(g.Installed ? "instalado" : "")}");
                    return 0;
                case "library":
                    // a biblioteca da conta com sessão iniciada, pelo helper da biblioteca (sem jogo: ninguém fica "em jogo"); só leitura
                    var relogio = Stopwatch.StartNew();
                    var (conta, apps) = await games.ReadLibrary();
                    var lib = OwnedGames.ForAccount(apps, steamDir!, conta);
                    Console.WriteLine($"  conta da Steam: {(conta == me ? "a mesma que a app vê" : "outra (" + conta + ")")} · {lib.Count} jogos · {lib.Count(g => g.Installed)} instalados · {relogio.ElapsedMilliseconds} ms");
                    foreach (var w in args.Skip(2).Select(App)) Console.WriteLine($"  {w}: {(lib.Any(g => g.AppId == w) ? "na lista" : "fora da lista")}");
                    foreach (var g in lib) Console.WriteLine($"  {g.AppId,8}  {OwnedGames.Shown(g)}  {(g.Installed ? "instalado" : "não instalado")}  {(g.Minutes is int m2 ? m2 + " min" : "")}");
                    return 0;
                case "idle":
                    var ids = args[2].Split(',').Select(App).ToList();
                    var secs = args.Length > 3 ? int.Parse(args[3]) : 60;
                    foreach (var r in await Task.WhenAll(ids.Select(id => games.StartIdle(id, Steam.Cs2Running))))
                        Console.WriteLine($"  início: {r.Result} {r.Why}");
                    for (var t = 0; t < secs; t += 5)
                    {
                        await Task.Delay(5000);
                        await games.Tick(Steam.Cs2Running, Steam.InUseSteamId(), Steam.IsRunning);
                        Console.WriteLine($"  {t + 5}s: a correr {string.Join(",", games.Idling)}");
                        if (games.Idling.Count == 0) break;
                    }
                    await games.StopAll("Fim do guião.");
                    return 0;
                case "ach":
                    foreach (var a in await games.Achievements(App(args[2]), Steam.Cs2Running))
                        Console.WriteLine($"  {(a.Achieved ? "[x]" : "[ ]")} {a.Id} · {a.Name}{(a.Protected ? " · protegido" : "")}{(a.Hidden ? " · escondido" : "")}");
                    return 0;
                case "set":
                    var (items, failed, e) = await games.SetAchievements(App(args[2]), Steam.Cs2Running, new[] { new AchievementChange { Id = args[3], On = args[4] == "on" } }, hist);
                    hist.Save(histFile);
                    Console.WriteLine($"  mudou: {e?.Changes.Count ?? 0} · recusados: {string.Join(" | ", failed)} · agora: {items.FirstOrDefault(a => a.Id == args[3])?.Achieved}");
                    return 0;
                case "undo":
                    var last = hist.Entries.FirstOrDefault(x => !x.Undone && x.Action != "undo");
                    if (last == null) { Console.WriteLine("  nada para desfazer"); return 1; }
                    var (after, f2) = await games.Undo(last, Steam.Cs2Running, hist);
                    hist.Save(histFile);
                    Console.WriteLine($"  desfeito: {last.AppId} {string.Join(",", last.Changes.Select(c => c.Id))} · recusados: {string.Join(" | ", f2)}");
                    return 0;
                default:
                    Console.WriteLine("games | library [jogo ...] | idle <jogo>[,<jogo>] [segundos] | ach <jogo> | set <jogo> <id> on|off | undo");
                    return 2;
            }
        }
        catch (Exception ex) { Console.WriteLine("  erro: " + ex.Message); return 1; }
    }

    /// <summary>
    /// Faz o pipe com o nome que a app vai procurar, neste processo, e devolve um helper verdadeiro de outro jogo que não liga a ele:
    /// a app tem de ver que o pipe não é do processo que arrancou.
    /// </summary>
    sealed class Impostor(IHelperStarter inner) : IHelperStarter
    {
        public NamedPipeServerStream? Server;
        public int? Pid;
        public HelperProcess Start(IReadOnlyList<string> args)
        {
            Server = new NamedPipeServerStream(args[2], PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _ = Server.WaitForConnectionAsync();
            var p = inner.Start(SteamHelper.Args(999, SteamHelper.NewPipeName(), "ok"));
            Pid = p.Pid;
            return p;
        }
    }
}
