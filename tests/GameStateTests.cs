#nullable enable
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SRT;
using SRT.Core;

// 1.2: o Game State Integration do CS2. A app escreve o gamestate_integration_pickroute.cfg na pasta cfg do CS2 (só pastas temporárias
// aqui: nunca a pasta do CS2 deste PC) e recebe os POSTs num servidor só em 127.0.0.1, com o token desta instalação. Um teste por regra
// do servidor e do JSON, o seguimento da partida (começa, muda, acaba), o Discord ({score} desligado de origem), o Idle que para, o
// Remove e o --restore que tiram o cfg, e um ataque a partir de outro processo (o curl do Windows): sem token, corpo enorme, JSON
// partido, GET, um browser.
static class GameStateTests
{
    // Tokens de teste feitos de um padrão (64 hex), nunca um a sério
    static readonly string Token = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));
    static readonly string OtherToken = string.Concat(Enumerable.Repeat("fedcba9876543210", 4));

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), rel)).Replace("\r\n", "\n");

    /// <summary>Um POST como o CS2 o manda, com o mapa e a ronda (a forma documentada pela Valve para o CS:GO e o CS2).</summary>
    const string Own = "(the install's own)";

    static string Body(string token = Own, string map = "de_dust2", string mode = "competitive", string phase = "live", int round = 7, int ct = 4, int t = 3,
        string roundPhase = "live", string? win = null)
    {
        if (token == Own) token = Token;
        var parts = new List<string> { "\"provider\":{\"name\":\"Counter-Strike: Global Offensive\",\"appid\":730,\"version\":14000,\"timestamp\":1764870000}" };
        if (map != null)
            parts.Add($"\"map\":{{\"mode\":\"{mode}\",\"name\":\"{map}\",\"phase\":\"{phase}\",\"round\":{round}," +
                $"\"team_ct\":{{\"score\":{ct},\"consecutive_round_losses\":0,\"timeouts_remaining\":1,\"matches_won_this_series\":0}}," +
                $"\"team_t\":{{\"score\":{t},\"consecutive_round_losses\":1,\"timeouts_remaining\":1,\"matches_won_this_series\":0}}," +
                "\"num_matches_to_win_series\":0}");
        parts.Add($"\"round\":{{\"phase\":\"{roundPhase}\"" + (win == null ? "" : $",\"win_team\":\"{win}\"") + "}");
        if (token != null) parts.Add($"\"auth\":{{\"token\":\"{token}\"}}");
        return "{" + string.Join(",", parts) + "}";
    }

    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    public static async Task Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-gsi-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Cfg(check, tmp);
            Json(check);
            Partida(check);
            Cabecalho(check);
            await Servidor(check);
            await Ataque(check, tmp);
            Discord(check);
            Ligacoes(check, tmp);
            Recusas(check);
        }
        finally { try { SRT.Program.DeleteTree(tmp); } catch { } }
    }

    // O CS2 aberto com o cfg de antes: o Log diz para reiniciar o CS2, e as repetições que se seguem não enchem o Log
    static void Recusas(Action<string, bool, string> check)
    {
        var linha = GsiServer.RefusedLine("wrong token", true);
        check("GSI recusas: token errado diz para reiniciar o CS2", linha.Contains("Restart CS2") && !linha.Contains("127.0.0.1"), linha);
        check("GSI recusas: 'too many requests' depois de um token errado não se diz", GsiServer.RefusedLine("too many requests", true) == null, "");
        check("GSI recusas: sem token errado antes, diz-se como dantes", GsiServer.RefusedLine("too many requests", false) == "Game State Integration refused a request on 127.0.0.1: too many requests."
            && GsiServer.RefusedLine("no token", false).EndsWith("no token."), "");
    }

    // ---------------------------------------------------------------- O cfg

    static void Cfg(Action<string, bool, string> check, string tmp)
    {
        var text = Cs2GameState.CfgText(33733, Token);
        check("GSI cfg: manda para 127.0.0.1 na porta da app, com o token", text.Contains("\"uri\"\t\"http://127.0.0.1:33733/\"") && text.Contains("\"token\"\t\"" + Token + "\""), "");
        check("GSI cfg: só pede o mapa e a ronda (nem jogador, nem Steam ID, nem os outros)",
            text.Contains("\"map\"\t\"1\"") && text.Contains("\"round\"\t\"1\"")
            && !new[] { "player", "provider", "allplayers", "bomb", "grenades", "phase_countdowns" }.Any(k => text.Contains("\"" + k)), "");
        check("GSI cfg: nunca localhost nem outro sítio", !text.Contains("localhost") && text.Split("http://").Length == 2, "");
        var badToken = false;
        try { Cs2GameState.CfgText(33733, "x\"\n}\"uri\" \"http://evil/\""); } catch (ArgumentException) { badToken = true; }
        var badPort = false;
        try { Cs2GameState.CfgText(70000, Token); } catch (ArgumentOutOfRangeException) { badPort = true; }
        check("GSI cfg: um token que não é hex ou uma porta fora não chega ao ficheiro (nada sai das aspas)", badToken && badPort, "");
        check("GSI token: 32 bytes aleatórios em hex, um diferente de cada vez",
            GameStateJson.IsToken(GameStateJson.NewToken()) && GameStateJson.NewToken() != GameStateJson.NewToken() && !GameStateJson.IsToken(Token.ToUpperInvariant()) && !GameStateJson.IsToken(Token[..63]), "");

        var exe = Path.Combine(tmp, "Counter-Strike Global Offensive", "game", "bin", "win64", "cs2.exe");
        var cfgDir = Path.Combine(tmp, "Counter-Strike Global Offensive", "game", "csgo", "cfg");
        check("GSI cfg: a pasta vem do cs2.exe (game\\bin\\win64 dá game\\csgo\\cfg)", string.Equals(Cs2GameState.CfgDir(exe), cfgDir, StringComparison.OrdinalIgnoreCase), Cs2GameState.CfgDir(exe) ?? "null");
        check("GSI cfg: outro caminho não dá pasta", Cs2GameState.CfgDir(Path.Combine(tmp, "cs2.exe")) == null && Cs2GameState.CfgDir(Path.Combine(tmp, "game", "bin", "win64", "other.exe")) == null && Cs2GameState.CfgDir(null) == null, "");

        // Sem a pasta do CS2, nada é criado
        var w0 = Cs2GameState.WriteCfg(cfgDir, text, out _);
        check("GSI cfg: sem a pasta cfg do CS2, a app não a cria", w0 == Cs2GameState.Wrote.NoFolder && !Directory.Exists(cfgDir), w0.ToString());
        Directory.CreateDirectory(cfgDir);
        var w1 = Cs2GameState.WriteCfg(cfgDir, text, out var e1);
        var path = Path.Combine(cfgDir, Cs2GameState.CfgName);
        check("GSI cfg: escrito na pasta cfg do CS2", w1 == Cs2GameState.Wrote.Written && File.ReadAllText(path) == text, w1 + " " + e1);
        check("GSI cfg: o mesmo texto não se escreve outra vez", Cs2GameState.WriteCfg(cfgDir, text, out _) == Cs2GameState.Wrote.Same, "");
        var text2 = Cs2GameState.CfgText(40000, Token);
        check("GSI cfg: uma porta nova reescreve", Cs2GameState.WriteCfg(cfgDir, text2, out _) == Cs2GameState.Wrote.Written && File.ReadAllText(path) == text2, "");

        // Uma pasta cfg que é uma junção: recusada (a app é admin e as pastas da Steam são de todos)
        var real = Path.Combine(tmp, "elsewhere");
        Directory.CreateDirectory(real);
        var jgame = Path.Combine(tmp, "J", "game", "csgo");
        Directory.CreateDirectory(jgame);
        var jcfg = Path.Combine(jgame, "cfg");
        if (Mklink($"/J \"{jcfg}\" \"{real}\"", jcfg))
        {
            var wj = Cs2GameState.WriteCfg(jcfg, text, out _);
            check("GSI cfg: uma pasta cfg que é uma junção é recusada e nada se escreve do outro lado", wj == Cs2GameState.Wrote.Linked && Directory.GetFiles(real).Length == 0, wj.ToString());
        }
        else check("GSI cfg: junção de teste criada (mklink /J)", false, "");

        // Uma junção mais acima (a biblioteca ou a pasta game trocada por uma junção): a pasta cfg é real do outro lado, mas o caminho
        // passa por um link. Antes só se via a pasta cfg e o ficheiro, e a app escrevia (e apagava) do outro lado
        var alvo = Path.Combine(tmp, "alvo-acima", "csgo", "cfg");
        Directory.CreateDirectory(alvo);
        var jUp = Path.Combine(tmp, "JUp", "game");
        Directory.CreateDirectory(Path.GetDirectoryName(jUp)!);
        if (Mklink($"/J \"{jUp}\" \"{Path.Combine(tmp, "alvo-acima")}\"", jUp))
        {
            var viaUp = Path.Combine(jUp, "csgo", "cfg");
            var wu = Cs2GameState.WriteCfg(viaUp, text, out _);
            File.WriteAllText(Path.Combine(alvo, Cs2GameState.CfgName), "posto do outro lado");
            var removed = Cs2GameState.RemoveCfg(viaUp, out _);
            check("GSI cfg: uma junção numa pasta de cima também recusa, a escrever e a apagar", wu == Cs2GameState.Wrote.Linked && !removed
                && File.ReadAllText(Path.Combine(alvo, Cs2GameState.CfgName)) == "posto do outro lado", wu.ToString());
        }
        else check("GSI cfg: junção de teste criada (mklink /J)", false, "");

        // game-state.json: só pastas csgo\cfg; Remove tira de cada uma
        check("GSI Remove: só apaga em pastas ...\\csgo\\cfg", Cs2GameState.IsOurCfgDir(cfgDir) && !Cs2GameState.IsOurCfgDir(Environment.SystemDirectory)
            && !Cs2GameState.IsOurCfgDir(@"\\server\share\csgo\cfg") && !Cs2GameState.IsOurCfgDir("csgo\\cfg") && !Cs2GameState.IsOurCfgDir(null), "");
        var other = Path.Combine(tmp, "lib2", "game", "csgo", "cfg");
        Directory.CreateDirectory(other);
        Cs2GameState.WriteCfg(other, text, out _);
        // Um ficheiro com o mesmo nome fora de uma pasta csgo\cfg (game-state.json mexido) fica onde está
        var trap = Path.Combine(tmp, "trap");
        Directory.CreateDirectory(trap);
        File.WriteAllText(Path.Combine(trap, Cs2GameState.CfgName), "not ours");
        var file = Path.Combine(tmp, Cs2GameState.FileName);
        File.WriteAllText(file, "{\"Token\":\"" + Token + "\",\"Port\":33733,\"Cfgs\":[" + string.Join(",", new[] { other, trap }.Select(d => "\"" + d.Replace("\\", "\\\\") + "\"")) + "]}");
        var loaded = Cs2GameState.Load(file);
        check("GSI game-state.json: guarda token, porta e as pastas csgo\\cfg (as outras caem)", loaded.Token == Token && loaded.Port == 33733 && loaded.Cfgs.Count == 1 && loaded.Cfgs[0] == other, string.Join("|", loaded.Cfgs));
        var left = Cs2GameState.RemoveAll(file, exe);
        check("GSI Remove: tira o cfg de todas as pastas onde foi escrito e da do CS2", left == null && !File.Exists(path) && !File.Exists(Path.Combine(other, Cs2GameState.CfgName)), left ?? "");
        check("GSI Remove: um ficheiro com o mesmo nome fora do CS2 fica", File.Exists(Path.Combine(trap, Cs2GameState.CfgName)), "");
        check("GSI Remove: sem nada para tirar, está feito", Cs2GameState.RemoveAll(Path.Combine(tmp, "none.json"), null) == null, "");

        File.WriteAllText(file, "{\"Token\":\"short\",\"Port\":80}");
        var fixedUp = Cs2GameState.Load(file);
        check("GSI game-state.json: um token mau dá um novo e uma porta má dá a fixa", GameStateJson.IsToken(fixedUp.Token) && fixedUp.Token != "short" && fixedUp.Port == Cs2GameState.DefaultPort, fixedUp.Port.ToString());
        check("GSI game-state.json: sem ficheiro, token novo e porta fixa", Cs2GameState.Load(Path.Combine(tmp, "missing.json")) is { Port: Cs2GameState.DefaultPort } m && GameStateJson.IsToken(m.Token), "");
    }

    static bool Mklink(string args, string check)
    {
        var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c mklink " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit(10000);
        return p.ExitCode == 0 && Directory.Exists(check);
    }

    // ---------------------------------------------------------------- O JSON

    static void Json(Action<string, bool, string> check)
    {
        var v = GameStateJson.Read(B(Body()), Token, out var s);
        check("GSI JSON: um POST do CS2 lê-se (mapa, modo, fase, ronda, resultado)", v == GsiVerdict.Ok && s is { Map: "de_dust2", Mode: "competitive", Phase: MatchPhase.Live, Round: 7, ScoreCt: 4, ScoreT: 3, RoundPhase: RoundPhase.Live }, v + " " + s);
        GameStateJson.Read(B(Body(roundPhase: "over", win: "CT")), Token, out var won);
        check("GSI JSON: a equipa que ganhou a ronda", won?.RoundWinner == "CT" && won.RoundPhase == RoundPhase.Over, won?.RoundWinner ?? "null");
        GameStateJson.Read(B(Body(map: null!)), Token, out var menu);
        check("GSI JSON: sem mapa é o menu", menu?.Map == null && menu?.Phase == MatchPhase.None, "");

        check("GSI JSON: sem auth não se lê nada", GameStateJson.Read(B(Body(token: null!)), Token, out var n1) == GsiVerdict.NoToken && n1 == null, "");
        check("GSI JSON: token errado não se lê nada", GameStateJson.Read(B(Body(OtherToken)), Token, out var n2) == GsiVerdict.WrongToken && n2 == null, "");
        check("GSI JSON: token curto, vazio ou com o certo lá dentro é errado",
            GameStateJson.Read(B(Body(Token[..32])), Token, out _) == GsiVerdict.WrongToken && GameStateJson.Read(B(Body("")), Token, out _) == GsiVerdict.WrongToken
            && GameStateJson.Read(B(Body(Token + "00")), Token, out _) == GsiVerdict.WrongToken, "");
        check("GSI JSON: token que não é texto é recusado", GameStateJson.Read(B("{\"auth\":{\"token\":12345}}"), Token, out _) == GsiVerdict.NoToken
            && GameStateJson.Read(B("{\"auth\":\"" + Token + "\"}"), Token, out _) == GsiVerdict.NoToken, "");
        check("GSI JSON: dois auth ou dois token são recusados (dois leitores podiam discordar)",
            GameStateJson.Read(B("{\"auth\":{\"token\":\"" + OtherToken + "\"},\"auth\":{\"token\":\"" + Token + "\"}}"), Token, out _) == GsiVerdict.NoToken
            && GameStateJson.Read(B("{\"auth\":{\"token\":\"" + Token + "\",\"token\":\"" + OtherToken + "\"}}"), Token, out _) == GsiVerdict.NoToken, "");
        check("GSI JSON: sem token próprio bom, a app não aceita nada (falha fechada)", GameStateJson.Read(B(Body()), null!, out var n3) == GsiVerdict.WrongToken && n3 == null
            && GameStateJson.Read(B(Body("")), "", out _) == GsiVerdict.WrongToken, "");

        check("GSI JSON: JSON partido é recusado", GameStateJson.Read(B("{\"auth\":{\"token\":\"" + Token + "\""), Token, out _) == GsiVerdict.BadJson
            && GameStateJson.Read(B("not json"), Token, out _) == GsiVerdict.BadJson && GameStateJson.Read(Array.Empty<byte>(), Token, out _) == GsiVerdict.BadJson, "");
        check("GSI JSON: uma lista ou um texto em vez de um objeto é recusado", GameStateJson.Read(B("[1,2]"), Token, out _) == GsiVerdict.BadJson && GameStateJson.Read(B("\"x\""), Token, out _) == GsiVerdict.BadJson, "");
        var deep = new string('[', 40) + new string(']', 40);
        check("GSI JSON: fundo demais é recusado", GameStateJson.Read(B("{\"auth\":{\"token\":\"" + Token + "\"},\"x\":" + deep + "}"), Token, out _) == GsiVerdict.BadJson, "");
        check("GSI JSON: comentários e vírgulas a mais são recusados", GameStateJson.Read(B("{/*c*/\"auth\":{\"token\":\"" + Token + "\"}}"), Token, out _) == GsiVerdict.BadJson
            && GameStateJson.Read(B("{\"auth\":{\"token\":\"" + Token + "\"},}"), Token, out _) == GsiVerdict.BadJson, "");
        check("GSI JSON: bytes que não são UTF-8 são recusados", GameStateJson.Read(new byte[] { 0x7b, 0xff, 0xfe, 0x7d }, Token, out _) == GsiVerdict.BadJson, "");

        GameStateJson.Read(B(Body(map: "..\\\\..\\\\Windows\\\\win")), Token, out var path);
        check("GSI JSON: um mapa com caminho (.. ou \\) não é mapa", path?.Map == null, path?.Map ?? "null");
        GameStateJson.Read(B(Body(map: "workshop/123456789/de_ancient_night")), Token, out var ws);
        check("GSI JSON: um mapa da Workshop lê-se", ws?.Map == "workshop/123456789/de_ancient_night", ws?.Map ?? "null");
        GameStateJson.Read(B(Body(map: new string('a', 65))), Token, out var longMap);
        check("GSI JSON: um nome de mapa comprido demais cai", longMap?.Map == null, "");
        GameStateJson.Read(B(Body(mode: "Competitive<script>", phase: "boom", round: 999, ct: -1, t: 500, roundPhase: "x", win: "Bots")), Token, out var junk);
        check("GSI JSON: modo, fase, ronda, resultado e vencedor fora do conhecido ficam vazios (nunca adivinhados)",
            junk is { Map: "de_dust2", Mode: null, Phase: MatchPhase.None, Round: null, ScoreCt: null, ScoreT: null, RoundPhase: RoundPhase.None, RoundWinner: null }, junk?.ToString() ?? "null");
        GameStateJson.Read(B("{\"auth\":{\"token\":\"" + Token + "\"},\"map\":{\"name\":\"de_nuke\",\"round\":\"7\",\"team_ct\":\"x\",\"team_t\":{\"score\":2.5}}}"), Token, out var types);
        check("GSI JSON: tipos errados ficam vazios", types is { Map: "de_nuke", Round: null, ScoreCt: null, ScoreT: null }, types?.ToString() ?? "null");
    }

    // ---------------------------------------------------------------- A partida

    static GameSnapshot S(string? map = "de_mirage", MatchPhase phase = MatchPhase.Live, int round = 1, int ct = 0, int t = 0) =>
        new(map, "competitive", phase, round, ct, t, RoundPhase.Live, null);

    static void Partida(Action<string, bool, string> check)
    {
        var k = new MatchTracker();
        var at = new DateTime(2026, 12, 4, 21, 0, 0, DateTimeKind.Utc);
        check("GSI partida: o menu não começa nada", k.Feed(GameSnapshot.Menu, at).Count == 0 && !k.InMatch, "");
        var e1 = k.Feed(S(phase: MatchPhase.Warmup), at);
        check("GSI partida: o aquecimento começa a partida", e1.Count == 1 && e1[0].Kind == MatchEventKind.Started && k.InMatch, string.Join(",", e1.Select(e => e.Kind)));
        check("GSI partida: o mesmo outra vez não diz nada", k.Feed(S(phase: MatchPhase.Warmup), at.AddSeconds(1)).Count == 0, "");
        var e2 = k.Feed(S(round: 2, ct: 1), at.AddSeconds(30));
        check("GSI partida: ronda e resultado novos dizem que mudou", e2.Count == 1 && e2[0].Kind == MatchEventKind.Changed && e2[0].State.ScoreCt == 1, "");
        var e3 = k.Feed(S(phase: MatchPhase.GameOver, round: 24, ct: 13, t: 11), at.AddMinutes(40));
        check("GSI partida: o fim do jogo acaba a partida", e3.Count == 1 && e3[0].Kind == MatchEventKind.Ended && e3[0].Why == "game over" && !k.InMatch, "");
        check("GSI partida: o fim não se diz duas vezes", k.Feed(S(phase: MatchPhase.GameOver, round: 24, ct: 13, t: 11), at.AddMinutes(40).AddSeconds(5)).Count == 0, "");
        var e4 = k.Feed(S(phase: MatchPhase.Warmup), at.AddMinutes(42));
        check("GSI partida: outra partida no mesmo mapa começa outra vez", e4.Count == 1 && e4[0].Kind == MatchEventKind.Started, "");
        var e5 = k.Feed(S(map: "de_inferno", phase: MatchPhase.Warmup), at.AddMinutes(43));
        check("GSI partida: outro mapa acaba uma e começa outra", e5.Select(e => e.Kind).SequenceEqual(new[] { MatchEventKind.Ended, MatchEventKind.Started }) && e5[0].State.Map == "de_mirage" && e5[1].State.Map == "de_inferno", "");
        var e6 = k.Feed(GameSnapshot.Menu, at.AddMinutes(44));
        check("GSI partida: voltar ao menu acaba", e6.Count == 1 && e6[0].Kind == MatchEventKind.Ended && e6[0].Why == "back in the menu", "");

        // Um mapa que a app não lê a meio da partida (nome comprido ou com outro carácter) não é o menu: a partida continua
        var u = new MatchTracker();
        u.Feed(S(), at);
        var ilegivel = GameSnapshot.Menu with { RoundPhase = RoundPhase.Live, MapUnreadable = true };
        var e9 = u.Feed(ilegivel, at.AddSeconds(30));
        check("GSI partida: um mapa ilegível a meio da partida não a acaba", e9.Count == 0 && u.InMatch && u.Last?.Map == "de_mirage", string.Join(",", e9.Select(e => e.Why)));
        var e10 = u.Feed(S(round: 2, ct: 1), at.AddSeconds(60));
        check("GSI partida: o mesmo mapa legível a seguir é a mesma partida (muda, não acaba e começa)",
            e10.Count == 1 && e10[0].Kind == MatchEventKind.Changed && u.InMatch, string.Join(",", e10.Select(e => e.Kind)));
        u.Feed(ilegivel, at.AddSeconds(150));
        check("GSI partida: um mapa ilegível conta como o CS2 a falar (não acaba por calado)", u.Tick(at.AddSeconds(200), true).Count == 0 && u.InMatch, "");
        check("GSI partida: o menu a seguir ao mapa ilegível acaba", u.Feed(GameSnapshot.Menu, at.AddSeconds(210)) is [{ Kind: MatchEventKind.Ended, Why: "back in the menu" }], "");
        var fora = new MatchTracker();
        check("GSI partida: um mapa ilegível fora de partida não começa nada", fora.Feed(ilegivel, at).Count == 0 && !fora.InMatch && fora.Last == ilegivel, "");

        var q = new MatchTracker();
        q.Feed(S(), at);
        check("GSI partida: calado menos de 90 s continua", q.Tick(at.AddSeconds(80), true).Count == 0 && q.InMatch, "");
        var e7 = q.Tick(at.AddSeconds(95), true);
        check("GSI partida: calado mais de 90 s acaba", e7.Count == 1 && e7[0].Why == "CS2 stopped sending" && !q.InMatch && q.Last == null, "");
        var c = new MatchTracker();
        c.Feed(S(), at);
        var e8 = c.Tick(at.AddSeconds(1), false);
        check("GSI partida: o CS2 fechado acaba", e8.Count == 1 && e8[0].Why == "CS2 closed", "");
        var r = new MatchTracker();
        r.Feed(S(), at);
        check("GSI partida: desligar acaba e esquece", r.Reset("off") is { Count: 1 } && !r.InMatch && r.Last == null && r.Reset("off").Count == 0, "");
        var g = new MatchTracker();
        check("GSI partida: entrar já no fim do jogo não começa nada", g.Feed(S(phase: MatchPhase.GameOver), at).Count == 0 && !g.InMatch, "");

        check("GSI resultado: \"CT 13 : 11 T\" (o cfg não pede o jogador, por isso não diz qual é a tua)", Cs2GameState.ScoreText(S(ct: 13, t: 11)) == "CT 13 : 11 T" && Cs2GameState.ScoreText(GameSnapshot.Menu) == null, "");
        check("GSI modo: nomes que se leem", Cs2GameState.ModeName("scrimcomp2v2") == "Wingman" && Cs2GameState.ModeName("competitive") == "Competitive" && Cs2GameState.ModeName("new_mode") == "New mode" && Cs2GameState.ModeName("Bad Mode") == null, "");
        var line = Cs2GameState.LogLine(new MatchEvent(MatchEventKind.Ended, S(ct: 13, t: 11), "game over"));
        check("GSI Log: a linha diz o mapa, o modo e o resultado", line == "CS2 match ended (game over): Mirage, Competitive, CT 13 : 11 T.", line);

        // O evento para as automações: um handler que falha não para os outros
        var seen = 0;
        Action<MatchEvent> bad = _ => throw new InvalidOperationException();
        Action<MatchEvent> good = _ => seen++;
        Cs2GameState.Match += bad;
        Cs2GameState.Match += good;
        try { Cs2GameState.Raise(new MatchEvent(MatchEventKind.Started, S())); }
        finally { Cs2GameState.Match -= bad; Cs2GameState.Match -= good; }
        check("GSI evento: as automações ouvem a partida e um handler que falha não para os outros", seen == 1, seen.ToString());

        // O Idle para quando uma partida começa: só os jogos em Idle, não os que só leem conquistas
        var stop = Cs2GameState.IdleToStop(new (uint, bool, GameRunState)[] { (440, true, GameRunState.Running), (570, false, GameRunState.Running), (620, true, GameRunState.Stopped), (730, true, GameRunState.Starting) });
        check("GSI Idle: uma partida que começa para os jogos em Idle (não as conquistas, não os parados)", stop.SequenceEqual(new uint[] { 440, 730 }), string.Join(",", stop));
        var win = Src("src/Views/MainWindow.GameState.cs");
        check("GSI Idle: a janela para o Idle no começo da partida", win.Contains("case MatchEventKind.Started:") && win.Contains("StopIdleForMatch();") && win.Contains("_games.Stop(app, Cs2GameState.IdleStopWhy)"), "");
    }

    // ---------------------------------------------------------------- As regras do cabeçalho, uma a uma

    const string Ok = "POST / HTTP/1.1\r\nHost: 127.0.0.1:33733\r\nContent-Type: application/json\r\nContent-Length: 10";

    static void Cabecalho(Action<string, bool, string> check)
    {
        check("GSI HTTP: um POST do CS2 passa", GsiServer.CheckHead(Ok) is (200, 10, false, null), GsiServer.CheckHead(Ok).ToString());
        check("GSI HTTP: só POST (GET, PUT, OPTIONS e post em minúsculas: 405)",
            new[] { "GET", "PUT", "OPTIONS", "post", "DELETE" }.All(m => GsiServer.CheckHead(Ok.Replace("POST", m)).Status == 405), "");
        check("GSI HTTP: só o caminho / (404)", GsiServer.CheckHead(Ok.Replace("POST /", "POST /x")).Status == 404 && GsiServer.CheckHead(Ok.Replace("POST /", "POST http://127.0.0.1/")).Status == 404
            && GsiServer.CheckHead(Ok.Replace("POST /", "POST /?a=1")).Status == 404, "");
        check("GSI HTTP: só HTTP/1.x e uma linha de pedido certa", GsiServer.CheckHead(Ok.Replace("HTTP/1.1", "HTTP/2")).Status == 400 && GsiServer.CheckHead(Ok.Replace("POST / HTTP/1.1", "POST  / HTTP/1.1")).Status == 400, "");
        check("GSI HTTP: sem Content-Length, 411", GsiServer.CheckHead("POST / HTTP/1.1\r\nHost: 127.0.0.1").Status == 411, "");
        var chunkedHead = Ok.Replace("Content-Length: 10", "Transfer-Encoding: chunked");
        check("GSI HTTP: Transfer-Encoding: chunked passa (o corpo lê-se aos pedaços)", GsiServer.CheckHead(chunkedHead) is (200, GsiServer.Chunked, false, null)
            && GsiServer.CheckHead(chunkedHead.Replace("chunked", "Chunked")).Status == 200, GsiServer.CheckHead(chunkedHead).ToString());
        check("GSI HTTP: outra codificação (gzip, lista) dá 501", GsiServer.CheckHead(chunkedHead.Replace("chunked", "gzip")).Status == 501
            && GsiServer.CheckHead(chunkedHead.Replace("chunked", "gzip, chunked")).Status == 501 && GsiServer.CheckHead(chunkedHead.Replace("chunked", "chunked, gzip")).Status == 501, "");
        check("GSI HTTP: Content-Length e chunked juntos (smuggling), 400", GsiServer.CheckHead(Ok + "\r\nTransfer-Encoding: chunked").Status == 400
            && GsiServer.CheckHead(chunkedHead + "\r\nContent-Length: 10").Status == 400, "");
        check("GSI HTTP: dois Transfer-Encoding ou chunked em HTTP/1.0, 400", GsiServer.CheckHead(chunkedHead + "\r\nTransfer-Encoding: chunked").Status == 400
            && GsiServer.CheckHead(chunkedHead.Replace("HTTP/1.1", "HTTP/1.0")).Status == 400, "");
        check("GSI HTTP: corpo acima do limite, 413", GsiServer.CheckHead(Ok.Replace("Content-Length: 10", "Content-Length: " + (GsiServer.MaxBody + 1))).Status == 413
            && GsiServer.CheckHead(Ok.Replace("Content-Length: 10", "Content-Length: " + GsiServer.MaxBody)).Status == 200, "");
        check("GSI HTTP: Content-Length que não é número, negativo, enorme ou repetido, 400",
            new[] { "-1", "1e3", "0x10", "99999999999", "", "10 10" }.All(x => GsiServer.CheckHead(Ok.Replace("Content-Length: 10", "Content-Length: " + x)).Status == 400)
            && GsiServer.CheckHead(Ok + "\r\nContent-Length: 10").Status == 400, "");
        check("GSI HTTP: um browser não entra (Origin, Referer, Sec-Fetch-*: 403)",
            GsiServer.CheckHead(Ok + "\r\nOrigin: https://evil.example").Status == 403 && GsiServer.CheckHead(Ok + "\r\nOrigin: null").Status == 403
            && GsiServer.CheckHead(Ok + "\r\nReferer: https://evil.example/").Status == 403 && GsiServer.CheckHead(Ok + "\r\nSec-Fetch-Site: cross-site").Status == 403, "");
        check("GSI HTTP: um Host que não é este PC é recusado (DNS rebinding), 403",
            GsiServer.CheckHead(Ok.Replace("127.0.0.1:33733", "evil.example:33733")).Status == 403 && GsiServer.CheckHead(Ok.Replace("127.0.0.1:33733", "127.0.0.1.evil.example")).Status == 403
            && GsiServer.CheckHead(Ok.Replace("127.0.0.1:33733", "192.0.2.10:33733")).Status == 403 && GsiServer.CheckHead(Ok + "\r\nHost: 127.0.0.1").Status == 400, "");
        check("GSI HTTP: Host deste PC passa (127.0.0.1, localhost, [::1], com ou sem porta)",
            new[] { "127.0.0.1", "127.0.0.1:33733", "localhost", "LOCALHOST:1", "[::1]", "[::1]:33733" }.All(GsiServer.IsLocalHost)
            && !new[] { "127.0.0.1:", "127.0.0.1:abc", "127.0.0.2", "[::1]:x", "0.0.0.0", "", "127.0.0.1:123456" }.Any(GsiServer.IsLocalHost), "");
        check("GSI HTTP: cabeçalhos a mais, 431", GsiServer.CheckHead(Ok + string.Concat(Enumerable.Range(0, GsiServer.MaxHeaders).Select(i => $"\r\nX-{i}: 1"))).Status == 431, "");
        check("GSI HTTP: uma linha que não é cabeçalho (sem dois pontos, com espaço no nome, dobrada), 400",
            GsiServer.CheckHead(Ok + "\r\nnot a header").Status == 400 && GsiServer.CheckHead(Ok + "\r\nX Y: 1").Status == 400 && GsiServer.CheckHead(Ok + "\r\n folded: 1").Status == 400, "");
        check("GSI HTTP: um caractere de controlo num cabeçalho, 400", GsiServer.CheckHead(Ok + "\r\nX-A: a\u0001b").Status == 400, "");
        check("GSI HTTP: Expect só 100-continue", GsiServer.CheckHead(Ok + "\r\nExpect: 100-continue") is (200, 10, true, null) && GsiServer.CheckHead(Ok + "\r\nExpect: other").Status == 417, "");
    }

    // ---------------------------------------------------------------- O servidor a sério, neste processo

    static async Task<(int Status, string Raw)> Send(int port, string raw, byte[]? extra = null, int waitMs = 3000)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        var ns = c.GetStream();
        try
        {
            await ns.WriteAsync(Encoding.Latin1.GetBytes(raw));
            if (extra != null) await ns.WriteAsync(extra);
        }
        catch (IOException) { }
        using var cts = new CancellationTokenSource(waitMs);
        var buf = new byte[1024];
        var sb = new StringBuilder();
        try
        {
            while (true)
            {
                var n = await ns.ReadAsync(buf, cts.Token);
                if (n == 0) break;
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
            }
        }
        catch (Exception) { }
        var text = sb.ToString();
        var status = text.StartsWith("HTTP/1.1 ") && int.TryParse(text.AsSpan(9, 3), out var st) ? st : 0;
        return (status, text);
    }

    static string Post(string body, int port, string extraHeaders = "") =>
        $"POST / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n{extraHeaders}\r\n{body}";

    static async Task Servidor(Action<string, bool, string> check)
    {
        var got = new List<GameSnapshot>();
        var refused = new List<string>();
        using var srv = GsiServer.Start(0, Token, s => { lock (got) got.Add(s); }, w => { lock (refused) refused.Add(w); });
        var port = srv.Port;
        check("GSI servidor: só em 127.0.0.1", port > 0 && Ipv4Listeners().Contains(("127.0.0.1", port)) && !Ipv4Listeners().Contains(("0.0.0.0", port)), port.ToString());

        // A porta é só desta app: outro socket não a apanha, nem com SO_REUSEADDR
        var stolen = false;
        try
        {
            using var thief = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            thief.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            thief.Bind(new IPEndPoint(IPAddress.Loopback, port));
            thief.Listen();
            stolen = true;
        }
        catch (SocketException) { }
        check("GSI servidor: a porta fica só para a app (outro programa não a apanha, nem com SO_REUSEADDR)", !stolen, "");
        var taken = false;
        try { using var second = GsiServer.Start(port, Token, _ => { }); }
        catch (SocketException) { taken = true; }
        check("GSI servidor: com a porta ocupada, Start falha (e a janela pede outra ao sistema)", taken, "");
        var bad = false;
        try { GsiServer.Start(0, "not-a-token", _ => { }); } catch (ArgumentException) { bad = true; }
        check("GSI servidor: sem token bom, nem arranca (falha fechada)", bad, "");

        var r1 = await Send(port, Post(Body(), port));
        check("GSI servidor: um POST do CS2 com o token dá 200 e chega à app", r1.Status == 200 && got.Count == 1 && got[0].Map == "de_dust2", r1.Raw);
        check("GSI servidor: a resposta é vazia e fecha, sem mais cabeçalhos (nada de CORS)", r1.Raw == "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", r1.Raw);
        var r2 = await Send(port, Post(Body(OtherToken), port));
        check("GSI servidor: token errado, 401, e nada chega", r2.Status == 401 && got.Count == 1, r2.Status.ToString());
        var r3 = await Send(port, $"GET / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n\r\n");
        check("GSI servidor: GET, 405", r3.Status == 405 && got.Count == 1, r3.Status.ToString());
        var r4 = await Send(port, Post(Body(), port, "Origin: https://evil.example\r\n"));
        check("GSI servidor: com Origin (um browser), 403 mesmo com o token certo", r4.Status == 403 && got.Count == 1, r4.Status.ToString());
        // O corpo em dois bocados e o 100-continue
        var body = Body(map: "de_ancient");
        using (var c = new TcpClient())
        {
            await c.ConnectAsync(IPAddress.Loopback, port);
            var ns = c.GetStream();
            var head = $"POST / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nExpect: 100-continue\r\nContent-Length: {body.Length}\r\n\r\n";
            await ns.WriteAsync(Encoding.ASCII.GetBytes(head));
            var buf = new byte[256];
            var n = await ns.ReadAsync(buf);
            var cont = Encoding.ASCII.GetString(buf, 0, n);
            await ns.WriteAsync(Encoding.UTF8.GetBytes(body[..20]));
            await Task.Delay(50);
            await ns.WriteAsync(Encoding.UTF8.GetBytes(body[20..]));
            n = await ns.ReadAsync(buf);
            check("GSI servidor: 100-continue e um corpo em dois bocados lê-se", cont.StartsWith("HTTP/1.1 100") && Encoding.ASCII.GetString(buf, 0, n).StartsWith("HTTP/1.1 200") && got.Count == 2 && got[1].Map == "de_ancient", cont);
        }
        var r5 = await Send(port, $"POST / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 5\r\n\r\n0123456789");
        check("GSI servidor: mais bytes do que o Content-Length (outro pedido colado), 400", r5.Status == 400 && got.Count == 2, r5.Status.ToString());
        check("GSI servidor: os recusados contam-se e dizem porquê (nunca o que vinha)", srv.Refused >= 4 && refused.Contains("wrong token") && refused.Contains("not POST") && refused.Contains("sent by a browser"), string.Join("|", refused));

        // O corpo chunked, de cada forma
        static string Chunks(string body, params int[] cuts)
        {
            var sb = new StringBuilder();
            var at = 0;
            foreach (var n in cuts.Append(body.Length - cuts.Sum()))
            {
                if (n <= 0) continue;
                sb.Append(n.ToString("x")).Append("\r\n").Append(body, at, n).Append("\r\n");
                at += n;
            }
            return sb.Append("0\r\n\r\n").ToString();
        }
        string ChunkedHead(string extra = "") => $"POST / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n{extra}\r\n";
        var cBody = Body(map: "de_overpass");
        await Task.Delay(1100);   // os pedidos de cima não contam para o limite por segundo
        var b0 = got.Count;
        var c1 = await Send(port, ChunkedHead() + Chunks(cBody, 10, 200));
        check("GSI servidor: um POST chunked com o token dá 200 e chega à app (o mesmo que com Content-Length)", c1.Status == 200 && got.Count == b0 + 1 && got[^1].Map == "de_overpass", c1.Raw);
        var c2 = await Send(port, ChunkedHead() + $"{Encoding.UTF8.GetByteCount(cBody):x};ext=1\r\n{cBody}\r\n0\r\nX-Trailer: 1\r\n\r\n");
        check("GSI servidor: chunked com uma linha de trailer e extensão de tamanho lê-se", c2.Status == 200 && got.Count == b0 + 2, c2.Raw);
        using (var c = new TcpClient())
        {
            await c.ConnectAsync(IPAddress.Loopback, port);
            var ns = c.GetStream();
            var parts = (ChunkedHead() + Chunks(cBody, 7, 50)).Chunk(37).Select(x => new string(x)).ToList();
            foreach (var p in parts) { await ns.WriteAsync(Encoding.Latin1.GetBytes(p)); await Task.Delay(5); }
            var buf = new byte[256];
            var n = await ns.ReadAsync(buf);
            check("GSI servidor: chunked em muitos bocados pequenos (tamanho partido a meio) lê-se", Encoding.ASCII.GetString(buf, 0, n).StartsWith("HTTP/1.1 200") && got.Count == b0 + 3, Encoding.ASCII.GetString(buf, 0, n));
        }
        // Acima do teto o servidor responde 413 e fecha sem ler o resto (o Windows pode então cortar a ligação antes de a resposta
        // chegar ao cliente: conta também o porquê que o servidor deu)
        int TooBig() { lock (refused) return refused.Count(w => w == "body too big"); }
        var tb = TooBig();
        var big = await Send(port, ChunkedHead() + (GsiServer.MaxBody + 1).ToString("x") + "\r\n" + new string('x', 1000));
        check("GSI servidor: um pedaço acima do teto dá 413 sem ser lido", big.Status is 413 or 0 && TooBig() == tb + 1 && got.Count == b0 + 3, big.Status.ToString());
        var many = new StringBuilder();
        for (var i = 0; i < GsiServer.MaxBody / 4096 + 1; i++) many.Append("1000\r\n").Append('x', 4096).Append("\r\n");
        var sum = await Send(port, ChunkedHead() + many + "0\r\n\r\n");
        check("GSI servidor: pedaços pequenos que juntos passam o teto dão 413", sum.Status is 413 or 0 && TooBig() == tb + 2 && got.Count == b0 + 3, sum.Status.ToString());
        var exact = new StringBuilder();
        for (var i = 0; i < GsiServer.MaxBody / 4096; i++) exact.Append("1000\r\n").Append('x', 4096).Append("\r\n");
        var atCap = await Send(port, ChunkedHead() + exact + "0\r\n\r\n");
        check("GSI servidor: chunked com o teto certo é lido (e o JSON que não é recusado, 400)", atCap.Status == 400 && TooBig() == tb + 2 && got.Count == b0 + 3, atCap.Status.ToString());
        var bads = new[]
        {
            ("tamanho que não é hex", ChunkedHead() + "zz\r\n" + cBody + "\r\n0\r\n\r\n"),
            ("tamanho com sinal", ChunkedHead() + "-5\r\nabcde\r\n0\r\n\r\n"),
            ("tamanho comprido demais", ChunkedHead() + "000000001\r\nx\r\n0\r\n\r\n"),
            ("pedaço sem o CRLF", ChunkedHead() + Chunks(cBody).Replace("}\r\n0\r\n", "}XX0\r\n")),
            ("só LF", ChunkedHead() + Chunks(cBody).Replace("\r\n", "\n")),
            ("bytes depois do fim", ChunkedHead() + Chunks(cBody) + "POST / HTTP/1.1\r\n\r\n"),
            ("trailers a mais", ChunkedHead() + Chunks(cBody).Replace("0\r\n\r\n", "0\r\n" + string.Concat(Enumerable.Range(0, 12).Select(i => $"X-{i}: 1\r\n")) + "\r\n")),
        };
        foreach (var (what, raw) in bads)
        {
            var r = await Send(port, raw);
            check("GSI servidor: chunked partido (" + what + ") é recusado e nada chega", r.Status is 400 or 431 && got.Count == b0 + 3, r.Status.ToString());
        }
        var cw = await Send(port, ChunkedHead() + Chunks(Body(OtherToken)));
        check("GSI servidor: chunked com o token errado, 401", cw.Status == 401 && got.Count == b0 + 3, cw.Status.ToString());
        var ce = await Send(port, ChunkedHead("Expect: 100-continue\r\n") + Chunks(cBody));
        check("GSI servidor: chunked com 100-continue lê-se", ce.Raw.Contains("HTTP/1.1 200 OK") && got.Count == b0 + 4, ce.Raw);
        await Task.Delay(1100);   // os pedidos de cima não contam para o limite por segundo do que vem a seguir

        // Cabeçalhos que nunca acabam: 431 sem ler mais
        using (var ms = new MemoryStream(Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\n" + new string('a', GsiServer.MaxHead + 10))))
        {
            var (st, _, _) = await GsiServer.ReadRequest(ms, CancellationToken.None);
            check("GSI servidor: cabeçalhos maiores que o limite, 431", st == 431, st.ToString());
        }
        // Lento demais (slowloris): o prazo corta
        using (var never = new BlockingStream())
        {
            var slow = false;
            using var cts = new CancellationTokenSource(200);
            try { await GsiServer.ReadRequest(never, cts.Token); } catch (OperationCanceledException) { slow = true; }
            check("GSI servidor: um pedido lento demais é cortado pelo prazo", slow && GsiServer.Deadline <= TimeSpan.FromSeconds(10), "");
        }

        // Ligações abertas a mais: a quinta fecha logo
        var idle = new List<TcpClient>();
        try
        {
            for (var i = 0; i < GsiServer.MaxOpen; i++)
            {
                var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, port);
                await c.GetStream().WriteAsync("POST"u8.ToArray());
                idle.Add(c);
            }
            await Task.Delay(300);
            var before = got.Count;
            var r6 = await Send(port, Post(Body(), port), waitMs: 1500);
            check("GSI servidor: com " + GsiServer.MaxOpen + " ligações abertas, a seguinte fecha sem ser lida", r6.Status == 0 && got.Count == before, r6.Raw);
        }
        finally { foreach (var c in idle) c.Dispose(); }
        await Task.Delay(300);
        var r7 = await Send(port, Post(Body(), port));
        check("GSI servidor: fechadas essas, volta a responder", r7.Status == 200, r7.Status.ToString());

        // Muitos pedidos por segundo: 429
        using var srv2 = GsiServer.Start(0, Token, _ => { });
        // On a busy PC the 25 requests can take more than a second, and then the limit rightly lets them through: try again, up to 3 times
        var codes = new List<int>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await Task.Delay(1100);
            codes.Clear();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < GsiServer.MaxPerSecond + 5; i++) codes.Add((await Send(srv2.Port, Post(Body(), srv2.Port))).Status);
            if (codes.Contains(429) || sw.ElapsedMilliseconds < 900) break;
        }
        check("GSI servidor: mais de " + GsiServer.MaxPerSecond + " pedidos num segundo dão 429", codes.Contains(429) && codes.Count(x => x == 200) <= GsiServer.MaxPerSecond, string.Join(",", codes.Distinct()));

        srv.Dispose();
        var closed = false;
        try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, port); }
        catch (SocketException) { closed = true; }
        check("GSI servidor: depois de parar, a porta fecha", closed, "");
    }

    static HashSet<(string, int)> Ipv4Listeners() =>
        System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => (e.Address.ToString(), e.Port)).ToHashSet();

    /// <summary>Um stream que nunca dá nada: um cliente que abre e não manda.</summary>
    sealed class BlockingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { await Task.Delay(Timeout.Infinite, ct); return 0; }
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }
    }

    // ---------------------------------------------------------------- Ataque a partir de outro processo

    static async Task<string> Curl(params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "curl.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-s", "-o", "NUL", "-w", "%{http_code}", "--noproxy", "*", "--max-time", "8" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var outText = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return outText.Trim();
    }

    static async Task Ataque(Action<string, bool, string> check, string tmp)
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "curl.exe"))) { check("GSI ataque: o curl do Windows existe", false, ""); return; }
        var got = 0;
        using var srv = GsiServer.Start(0, Token, _ => Interlocked.Increment(ref got));
        var url = $"http://127.0.0.1:{srv.Port}/";
        var noToken = Path.Combine(tmp, "no-token.json");
        File.WriteAllText(noToken, Body(token: null!));
        var wrong = Path.Combine(tmp, "wrong.json");
        File.WriteAllText(wrong, Body(OtherToken));
        var broken = Path.Combine(tmp, "broken.json");
        File.WriteAllText(broken, "{\"auth\":{\"token\":\"" + Token + "\"},\"map\":{\"name\":");
        var huge = Path.Combine(tmp, "huge.json");
        File.WriteAllText(huge, "{\"auth\":{\"token\":\"" + Token + "\"},\"pad\":\"" + new string('x', 2 * 1024 * 1024) + "\"}");
        var good = Path.Combine(tmp, "good.json");
        File.WriteAllText(good, Body());
        var json = new[] { "-H", "Content-Type: application/json" };

        var a1 = await Curl([.. json, "--data-binary", "@" + noToken, url]);
        var a2 = await Curl([.. json, "--data-binary", "@" + wrong, url]);
        var a3 = await Curl([.. json, "--data-binary", "@" + broken, url]);
        var a4 = await Curl([.. json, "--data-binary", "@" + huge, url]);
        var a5 = await Curl([url]);
        var a6 = await Curl([.. json, "-H", "Origin: https://evil.example", "--data-binary", "@" + good, url]);
        // "Expect:" off: with 100-continue curl reports 100 when the server cuts the connection after it (a cut, as wanted; seen once under load)
        var a7 = await Curl([.. json, "-H", "Transfer-Encoding: chunked", "-H", "Expect:", "--data-binary", "@" + huge, url]);
        var a8 = await Curl([.. json, "-X", "PUT", "--data-binary", "@" + good, url]);
        var a9 = await Curl([.. json, "-H", "Transfer-Encoding: chunked", "--data-binary", "@" + noToken, url]);
        var a10 = await Curl([.. json, "-H", "Transfer-Encoding: gzip", "--data-binary", "@" + good, url]);
        check("GSI ataque (outro processo): sem token, 401", a1 == "401", a1);
        check("GSI ataque (outro processo): token errado, 401", a2 == "401", a2);
        check("GSI ataque (outro processo): JSON partido com o token certo, 400", a3 == "400", a3);
        check("GSI ataque (outro processo): corpo de 2 MB recusado sem ser lido (413 ou ligação cortada)", a4 is "413" or "000", a4);
        check("GSI ataque (outro processo): GET, 405", a5 == "405", a5);
        check("GSI ataque (outro processo): como um browser (Origin), 403", a6 == "403", a6);
        check("GSI ataque (outro processo): 2 MB em chunked recusado no teto (413 ou ligação cortada)", a7 is "413" or "000", a7);
        check("GSI ataque (outro processo): PUT, 405", a8 == "405", a8);
        check("GSI ataque (outro processo): chunked sem token, 401", a9 == "401", a9);
        check("GSI ataque (outro processo): outra codificação (gzip), 501", a10 == "501", a10);
        check("GSI ataque (outro processo): nada disto chegou à app", Volatile.Read(ref got) == 0, got.ToString());
        await Task.Delay(1100);   // o limite por segundo não conta para o pedido bom
        var ok = await Curl([.. json, "--data-binary", "@" + good, url]);
        check("GSI ataque (outro processo): depois disso, o CS2 ainda é ouvido", ok == "200" && Volatile.Read(ref got) == 1, ok);
        var okChunked = await Curl([.. json, "-H", "Transfer-Encoding: chunked", "--data-binary", "@" + good, url]);
        check("GSI (outro processo): um POST chunked bom de um cliente HTTP a sério dá 200 e chega", okChunked == "200" && Volatile.Read(ref got) == 2, okChunked);
        // Um processo de fora a escutar na porta: o servidor da app não está em 0.0.0.0, por isso nada de outra máquina lá chega
        var lan = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(i => i.GetIPProperties().UnicastAddresses).Select(u => u.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan != null)
        {
            var viaLan = await Curl([.. json, "--connect-timeout", "2", "--data-binary", "@" + good, $"http://{lan}:{srv.Port}/"]);
            check("GSI ataque: pelo IP da placa de rede (como viria de outra máquina) não liga", viaLan == "000" && Volatile.Read(ref got) == 2, viaLan);
        }
    }

    // ---------------------------------------------------------------- Discord

    static void Discord(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 4, 21, 0, 0, DateTimeKind.Utc);
        var s = new PresenceState(true, now.AddMinutes(-30), true, PlayWhere.Matchmaking, "de_mirage", null, Score: "CT 8 : 5 T");
        check("GSI Discord: {score} vem desligado de origem (vazio)", new DiscordLook().ShareScore == false && DiscordText.Fill("{mode} · {score}", s, new DiscordLook(), now) == "Matchmaking", DiscordText.Fill("{mode} · {score}", s, new DiscordLook(), now) ?? "null");
        check("GSI Discord: {score} com o interruptor ligado mostra o resultado", DiscordText.Fill("{map} {score}", s, new DiscordLook { ShareScore = true, ShareMap = true }, now) == "Mirage CT 8 : 5 T", DiscordText.Fill("{map} {score}", s, new DiscordLook { ShareScore = true, ShareMap = true }, now) ?? "null");
        check("GSI Discord: {score} só passa no formato do resultado (nunca um texto qualquer)", DiscordText.ScoreOf("CT 8 : 5 T") != null && DiscordText.ScoreOf("192.0.2.1") == null && DiscordText.ScoreOf("CT 8 : 5 T https://x.example") == null, "");
        check("GSI Discord: {score} é um marcador e ligar o interruptor já não é o de origem", DiscordText.Markers.Contains("{score}") && !new DiscordLook { ShareScore = true }.IsDefault && new DiscordLook().IsDefault, "");
        var backup = Src("src/Core/SettingsBackup.cs");
        check("GSI Discord: restaurar uma cópia não liga o {score} de outra pessoa", backup.Contains("\"ShareMap\", \"ShareServer\", \"ShareScore\",") && backup.Contains("foreach (var k in DiscordNotRestored) RemoveKey(l, k)"), "");
        var extras = Src("src/Views/MainWindow.Extras.cs");
        check("GSI Discord: o resultado e o mapa do GSI chegam ao Discord", extras.Contains("_cs2Map ?? gsiMap ?? srv?.Map, name, HideLogins, Cs2GameState.ScoreForDiscord(GameScore, HideLogins),") && Src("src/Views/MainWindow.GameState.cs").Contains("_cs2Map = DiscordText.MapAfterJoin(e.State.Map)"), "");
        check("GSI Discord: com Hide usernames (ou modo streamer) o resultado não vai", Cs2GameState.ScoreForDiscord("CT 8 : 5 T", true) == null && Cs2GameState.ScoreForDiscord("CT 8 : 5 T", false) == "CT 8 : 5 T", "");
        var xaml = Src("src/MainWindow.xaml");
        var page = Src("src/Views/MainWindow.Discord.cs");
        check("GSI Discord: Share the score na página, logo abaixo do Share the map, com o seu marcador",
            xaml.IndexOf("x:Name=\"DcMapBox\"", StringComparison.Ordinal) is var mapAt && xaml.IndexOf("x:Name=\"DcScoreBox\"", StringComparison.Ordinal) is var scoreAt
            && scoreAt > mapAt && scoreAt < xaml.IndexOf("x:Name=\"DcServerBox\"", StringComparison.Ordinal) && xaml.Contains("Tag=\"{}{score}\""), "");
        check("GSI Discord: a caixa lê e grava o ShareScore, e o {score} fica esbatido com ela desligada",
            page.Contains("DcScoreBox.IsChecked = l.ShareScore;") && page.Contains("l.ShareScore = DcScoreBox.IsChecked == true;") && page.Contains("m is \"{score}\" or \"{round}\" && !l.ShareScore ? 0.45"), "");
    }

    // ---------------------------------------------------------------- Ligações na app

    static void Ligacoes(Action<string, bool, string> check, string tmp)
    {
        check("GSI definições: ligado de origem, desligável", new Settings().GameStateOn, "");
        check("GSI config do projeto: o GSI pode ser desligado de longe (game-state)", RemoteConfig.Names.TryGetValue("game-state", out var sw) && sw == ProjectSwitch.GameState, "");
        var win = Src("src/Views/MainWindow.GameState.cs");
        check("GSI janela: desligado (por ti ou pelo projeto), a porta fecha e o cfg sai", win.Contains("if (ProjectSwitches.Off(ProjectSwitch.GameState) != null) { if (!_gsiOffDone) StopGameState(removeCfg: true); return; }") && win.Contains("StopGameState(removeCfg: !_demo && !Paths.ReadOnly)")
            && win.Contains("Cs2GameState.RemoveAll(file"), "");
        check("GSI janela: o demo e uma cópia que não escreve no SRT_Dados não abrem a porta", win.Contains("!_demo && !Paths.ReadOnly && _s?.GameStateOn == true;"), "");
        check("GSI janela: o cfg escreve-se fora da thread da janela, uma vez por arranque do CS2", win.Contains("Task.Run(() =>") && win.Contains("if (cs2 && !_gsiCs2Was) { _gsiCfgFor = null; _gsiNeedsRestart = false; }"), "");
        var main = Src("src/MainWindow.xaml.cs");
        check("GSI janela: o tick segue a partida depois da consola (a consola continua a dar o servidor e os kicks)", main.Contains("WatchCs2Console();\n        WatchGameState();"), "");
        check("GSI janela: fechar a app fecha a porta", Src("src/Views/MainWindow.Window.cs").Contains("StopGameState(removeCfg: false);"), "");

        var un = Src("src/Core/Uninstall.cs");
        check("GSI Remove: o Remove everything tira o cfg nas duas escolhas, antes do SRT_Dados", un.IndexOf("var gameState = RemoveGameState(cs2Saved);", StringComparison.Ordinal) is var i && i > 0
            && i < un.IndexOf("if (KeepsApp(network))", StringComparison.Ordinal) && i < un.IndexOf("var files = RemoveFiles(", StringComparison.Ordinal), "");
        check("GSI Remove: a janela e o desinstalar do Windows passam o cs2.exe guardado", Src("src/Views/MainWindow.Tray.cs").Contains("keepRegions: false), _s.Cs2Path)")
            && Src("src/App.xaml.cs").Contains("Store.Peek<Settings>(Paths.File(AppIds.Files.Settings))?.Cs2Path);"), "");
        var app = Src("src/App.xaml.cs");
        var restore = app[app.IndexOf("void RestoreAndExit()", StringComparison.Ordinal)..app.IndexOf("void UninstallAndExit()", StringComparison.Ordinal)];
        check("GSI --restore: tira o cfg do CS2", restore.Contains("Uninstall.RemoveGameState("), "");
        var line = Uninstall.LogLine(new Uninstall.Outcome(null, null, null, new Uninstall.Files(false, false, false, new Uninstall.Leftovers()), true, false, "in use"));
        check("GSI Remove: o Log diz quando o cfg ficou", line.Contains(Cs2GameState.CfgName + " stayed: in use"), line);
        var plain = Uninstall.LogLine(new Uninstall.Outcome(null, null, null, new Uninstall.Files(false, false, false, new Uninstall.Leftovers()), true, false));
        check("GSI Remove: tirado, o Log não fala nele", !plain.Contains(Cs2GameState.CfgName), plain);

        // O que entra no corpo nunca vira caminho nem comando: o código do servidor e do JSON não abre ficheiros nem processos
        var core = Src("src/Core/Steam/GsiServer.cs") + Src("src/Core/Steam/Cs2GameState.cs")[..Src("src/Core/Steam/Cs2GameState.cs").IndexOf("public static class Cs2GameState", StringComparison.Ordinal)];
        check("GSI: o servidor e o leitor do JSON não abrem ficheiros, processos nem ligações para fora",
            !new[] { "Process", "File.", "Directory.", "HttpClient", "WebClient", "Path.", "Registry" }.Any(core.Contains), "");
        check("GSI: o servidor escuta só no loopback, com a porta exclusiva", Src("src/Core/Steam/GsiServer.cs").Contains("new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true }")
            && !Src("src/Core/Steam/GsiServer.cs").Contains("IPAddress.Any"), "");
    }
}
