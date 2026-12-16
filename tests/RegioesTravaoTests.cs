#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// Uma partida em Estocolmo com Estocolmo bloqueada, pelo relay de Frankfurt. A regra bloqueia os relays de Estocolmo, mas o CS2 mede
// Estocolmo por Frankfurt e a rede da Valve leva o jogo até lá: só o ping máximo do próprio CS2 o trava.
// 1. O pop "dsto" (Datapacket Estocolmo) não tem relays e a lista deitava-o fora: a partida "via fra" a 21-23 ms cabia em dsto, sto e
//    sto2, e por dsto não ter região não se dizia nada. Agora conta em Estocolmo, sem IPs e sem linhas novas.
// 2. O aviso de CS2 sem consola (fecha e reabre) também para quem só bloqueia regiões.
// 3. O .zip do Report a problem leva a tabela de pings do CS2.
// 4. O travão: a Regions escreve o ping máximo certo no CS2, como a app escreve as configs (cópia, fila com o CS2 aberto, Undo).
static class RegioesTravaoTests
{
    const string A = "76561198000000021", B = "76561198000000022", C = "76561198000000023";

    // A tabela real de 7 dez. (só Frankfurt ligada), sem os IPs
    static readonly string[] TabelaFra =
    {
        "12/07 16:01:46 SDR ping location: fra=69+6,dfra=/69+6,ams=/74+6,par=/78+6,lhr=/79+6,vie=/81+6,dlhr=/82+6,dvie=/84+6,waw=/86+6,sto=/91+6,sto2=/92+6,iad=/155+6",
        "12/07 16:01:46 Measured RTT to 31 POPs.  mm_dedicated_search_maxping=65",
        "12/07 16:01:46   dfra: 69ms via fra (front=69ms, back=0ms)",
        "12/07 16:01:46   fra: 69ms via direct route",
        "12/07 16:01:46   ams: 74ms via fra (front=69ms, back=5ms)",
        "12/07 16:01:46   fsn: 74ms via fra (front=69ms, back=5ms)",
        "12/07 16:01:46   par: 78ms via fra (front=69ms, back=9ms)",
        "12/07 16:01:46   waw: 86ms via fra (front=69ms, back=17ms)",
        "12/07 16:01:46   dsto: 90ms via fra (front=69ms, back=21ms)",
        "12/07 16:01:46   sto: 91ms via fra (front=69ms, back=22ms)",
        "12/07 16:01:46   sto2: 92ms via fra (front=69ms, back=23ms)",
        "12/07 16:01:46   hel: 97ms via fra (front=69ms, back=28ms)",
        "12/07 16:01:46   mad: 98ms via fra (front=69ms, back=29ms)",
        "12/07 16:01:47 Confirmed best official datacenter ping: 70 ms",
    };

    const string PartidaSto = "12/13 14:34:41 [SteamNetSockets] [#77001 SDR server steamid:90299078791474178 vport 0] Selecting fra#1876 (198.51.100.20:27126) as primary.  (Ping = 91 = 69+22 (front+back).  Rank=1 Score=95)";

    static string? Fixture()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "tests", "fixtures", "sdrconfig.json");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    static string Machine(params (string K, string V)[] kv) =>
        "\"config\"\n{\n\t\"convars\"\n\t{\n" + string.Concat(kv.Select(x => $"\t\t\"{x.K}\"\t\t\"{x.V}\"\n")) + "\t}\n}\n";

    static void Put(string ud, string id, string rel, string text)
    {
        var p = Path.Combine(ud, Cs2Config.Id32(id)!, "730", rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static string? Get(string ud, string id, string rel)
    {
        var p = Path.Combine(ud, Cs2Config.Id32(id)!, "730", rel);
        return File.Exists(p) ? File.ReadAllText(p) : null;
    }

    static int? Saved(string ud, string id) => MaxPing.ReadSaved(Get(ud, id, Cs2Config.PathsOf(CfgPart.Machine).Local), null);

    public static void Run(Action<string, bool, string> check)
    {
        PopsSemRelays(check);
        AvisoSemConsola(check);
        Zip(check);
        Travao(check);
        Pagina(check);
        Auditoria(check);
        LinhasFalsas(check);
        PlayInBack(check);
    }

    // ---------------- Play in: Back to how it was repõe o ping máximo de antes do 1.º Play in, nos ficheiros
    static void PlayInBack(Action<string, bool, string> check)
    {
        PlayPlan Plano(int ms) => new(new PlayPlace("city:x", "X", PlayKind.City, new[] { "x" }), new[] { "x" }, Array.Empty<string>(), ms, 30, 30, null, -1, null, false, PlayFail.None);
        var mRel = Cs2Config.PathsOf(CfgPart.Machine).Local;

        // B2: 150 -> Play in 67 -> outro Play in 228 -> Back: volta ao 150 (e o 39 da outra conta), não ao 67 da escrita do meio
        var root = Path.Combine(Path.GetTempPath(), "srt-playin-b2-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var ud = Path.Combine(root, "userdata");
            Put(ud, A, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150")));
            Put(ud, B, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "39")));
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => false };
            var s = new Settings { BlockedRegions = new() { "y" } };
            MainWindow.PlayInPrepare(s, Plano(67), new() { [A] = 150, [B] = 39 }, DateTime.Now);
            store.ApplyMaxPing(67, new[] { A, B }, "p1", "y");
            MainWindow.PlayInPrepare(s, Plano(228), null, DateTime.Now);
            store.ApplyMaxPing(228, new[] { A, B }, "p2", "y");
            var (_, _, antes) = MainWindow.PlayInBackTo(s);
            var r = MainWindow.PlayInMaxPingBack(store, 228, antes, () => "b2");
            check("Play in, Back (B2): dois Play in seguidos e Back voltam ao de antes do primeiro (150 e 39), não ao do meio",
                Saved(ud, A) == 150 && Saved(ud, B) == 39 && r is { Back: 2, Failed: 0 }, $"{Saved(ud, A)} {Saved(ud, B)} {r}");
        }
        finally { try { Directory.Delete(root, true); } catch { } }

        // B1: 228 já escrito, Back com o CS2 aberto: o 150 entra na fila, fica lá quando a página confere a fila, e é escrito quando o
        // CS2 fecha (antes saía da fila logo a seguir, por não ter as regiões, e ficava o 228)
        var root1 = Path.Combine(Path.GetTempPath(), "srt-playin-b1-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var ud = Path.Combine(root1, "userdata");
            Put(ud, A, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150")));
            var running = false;
            var store = new Cs2ConfigStore(ud, Path.Combine(root1, "store")) { Cs2Running = () => running };
            var s = new Settings { BlockedRegions = new() { "y" } };
            MainWindow.PlayInPrepare(s, Plano(228), new() { [A] = 150 }, DateTime.Now);
            store.ApplyMaxPing(228, new[] { A }, "p1", "y");
            running = true;
            var (_, _, antes) = MainWindow.PlayInBackTo(s);
            var r = MainWindow.PlayInMaxPingBack(store, 228, antes, () => "b1");
            var job = store.State.Pending.SingleOrDefault(j => j.MaxPing != null);
            // A página confere a fila com as regiões de agora e um intervalo onde 150 não é seguro (como o SetBlocked do Back faz)
            var verdict = MainWindow.MaxPingQueueVerdict(job!, "", new MaxPingRange("Frankfurt", 25, "Stockholm", 46));
            running = false;
            store.FlushPending("f1", null, j => j.MaxPing != null);
            check("Play in, Back (B1): com o CS2 aberto, o 150 fica na fila mesmo com outras regiões e é escrito quando o CS2 fecha",
                r is { Queued: 1, Failed: 0 } && job?.MaxPing == 150 && verdict == null && Saved(ud, A) == 150, $"{r} {job?.MaxPing} {verdict ?? "fica"} {Saved(ud, A)}");
        }
        finally { try { Directory.Delete(root1, true); } catch { } }

        // O aviso do Back só diz "Back to how it was" quando é verdade
        check("Play in, Back: o aviso diz o que aconteceu (tudo, à espera do CS2, ou o que falhou)",
            MainWindow.PlayInBackText(true, (2, 0, 0)) == ("Back to how it was.", true)
            && MainWindow.PlayInBackText(true, (0, 0, 0)) == ("Back to how it was.", true)
            && MainWindow.PlayInBackText(true, (0, 0, 1)) == ("Regions are back. CS2's max ping goes back when CS2 closes.", true)
            && MainWindow.PlayInBackText(true, (1, 1, 0)) == ("Regions are back, but CS2's max ping couldn't go back on 1 account. The Log says why.", false)
            && MainWindow.PlayInBackText(false, (2, 0, 0)) == ("The regions couldn't go back. The Log says why.", false), "");
    }

    // ---------------- 7. Linhas que imitam o CS2 (auditoria de atacante da 1.2.4, S-D2)
    // O console.log também tem o chat e o que os servidores comunitários escrevem. Uma linha "Measured RTT to ..." ou "Selecting
    // ... as primary" a meio de outra (depois do nome de quem fala) não é do CS2: não começa uma tabela, não parte a verdadeira
    // e não diz onde foi a partida.
    static void LinhasFalsas(Action<string, bool, string> check)
    {
        var real = new[]
        {
            "12/14 14:24:05 Measured RTT to 3 POPs.  mm_dedicated_search_maxping=228",
            "12/14 14:24:05   gru: 213ms via direct route",
            "12/14 14:24:05   eze: 241ms via gru (front=213ms, back=28ms)",
            "12/14 14:24:06 [ALL] someone: Measured RTT to 1 POPs.  mm_dedicated_search_maxping=350",
            "12/14 14:24:06   eze: 5ms via gru (front=213ms, back=1ms)",
        };
        var t = MaxPing.ReadTable(real);
        check("Linhas falsas: um \"Measured RTT\" no chat não começa outra tabela; fica a do CS2 (228, eze a 241)",
            t is { MaxPing: 228 } && t.Pops["eze"].Ms == 241, $"{t?.MaxPing} {(t?.Pops.TryGetValue("eze", out var e) == true ? e.Ms : -1)}");
        var soFalsa = MaxPing.ReadTable(new[] { "12/14 14:30:00 [ALL] someone: Measured RTT to 1 POPs.  mm_dedicated_search_maxping=350", "12/14 14:30:00   fra: 5ms via direct route" });
        check("Linhas falsas: só com a linha do chat não há tabela", soFalsa == null, $"{soFalsa?.MaxPing}");
        var chat = "12/14 14:31:00 [ALL] someone: [#1 SDR server steamid:1 vport 0] Selecting sto#1 (203.0.113.9:27015) as primary.  (Ping = 30 = 20+10 (front+back).";
        check("Linhas falsas: um \"Selecting ... as primary\" no chat não diz onde foi a partida", MatchRegion.Primary(chat) == null, "");
        check("Linhas falsas: a linha verdadeira continua a ler-se",
            MatchRegion.Primary("12/07 14:36:36 [SteamNetSockets] [#831706730 SDR server steamid:90299078791474178 vport 0] Selecting mad#73 (203.0.113.39:27041) as primary.  (Ping = 35 = 35+0+0 (front+interior+remote).  Rank=1 Score=38)") is { Pop: "mad", Ping: 35 }, "");
    }

    // ---------------- 6. A auditoria da 1.2.4 (D1 a D5)
    static void Auditoria(Action<string, bool, string> check)
    {
        var cabe = new MaxPingRange("Frankfurt", 25, "Stockholm", 46);   // parte segura 30..40, o meio 35
        // D1: pings de outro caminho não dão botão; o botão diz por onde foram medidos
        var velho = MainWindow.MaxPingFixView(true, 35, null, true, " without the phone", null, false, cabe);
        check("Auditoria D1: com os pings medidos noutra ligação, sem botão e a nota manda medir outra vez",
            !velho.Button && velho.Note == "The ping on the page was measured on another connection. Press Refresh to measure it on the one the game uses now.", velho.Note ?? "null");
        var novo = MainWindow.MaxPingFixView(true, 35, null, false, " through the phone", null, false, cabe);
        check("Auditoria D1: com os pings desta ligação, botão e nota a dizer por onde foram medidos",
            novo.Button && novo.Note == "From pings measured through the phone. On another connection, measure and set it again.", novo.Note ?? "null");
        // 16 dez. (revisão de desenho): com o intervalo apertado, a dica já diz que região desligar; a nota por baixo repetia a mesma frase
        var apertadoNota = MainWindow.MaxPingFixView(true, null, null, false, " through the phone", null, false, new MaxPingRange("Frankfurt", 47, "Amsterdam", 54));
        check("Ping máximo: com o intervalo apertado, sem botão e sem repetir na nota o que a dica já diz",
            !apertadoNota.Button && apertadoNota.Note == null
            && MaxPing.Advice(new MaxPingRange("Frankfurt", 47, "Amsterdam", 54), 63)!.Detail.Contains("Too close to set safely"), apertadoNota.Note ?? "null");
        var naFila = MainWindow.MaxPingFixView(false, null, 35, true, "", null, false, null);
        check("Auditoria D1: a fila mostra-se com o Undo mesmo fora da dica e com pings velhos", !naFila.Button && naFila.Undo && naFila.Note == "CS2 is open: 35 goes in when it closes.", naFila.Note ?? "null");

        // D2: a dica nunca dá como seguro um número que a regra do botão recusa
        var apertado = new MaxPingRange("Paris", 40, "Stockholm", 46);
        var baixo = new MaxPingRange("Frankfurt", 4, "Stockholm", 25, false, "Frankfurt");
        var meio = new MaxPingRange("Frankfurt", 6, "Stockholm", 36, false, "Frankfurt");
        foreach (var (nome, r) in new[] { ("apertado", apertado), ("baixo", baixo), ("meio", meio), ("por saber", cabe with { Unsure = true }) })
        {
            var a = MaxPing.Advice(r, 150)!;
            var safe = MaxPing.SafeValue(r);
            var picks = System.Text.RegularExpressions.Regex.Matches(a.Detail, @"(\d+) is a safe pick").Select(m => int.Parse(m.Groups[1].Value)).ToList();
            check($"Auditoria D2 ({nome}): a dica só dá como seguro o valor do botão ({safe?.ToString() ?? "nenhum"})",
                safe is int s ? picks.SequenceEqual(new[] { s }) && a.Detail.Contains($"mm_dedicated_search_maxping {s}") : picks.Count == 0 && a.Head.StartsWith("No safe max ping"),
                a.Head + " | " + a.Detail);
        }
        check("Auditoria D2: com folga pequena e o CS2 no intervalo (41), não diz que está certo",
            MaxPing.Advice(apertado, 41) is { } x41 && !x41.Head.Contains("right for these regions") && x41.Head.StartsWith("No safe max ping"), MaxPing.Advice(apertado, 41)?.Head ?? "null");
        var borda = MaxPing.Advice(cabe, 44)!;
        check("Auditoria D2: no intervalo mas a menos de 5 ms da ponta (44 com teto 45) é aviso, com o valor do botão, e há botão",
            borda.Alert && borda.Head == "CS2's Max Acceptable Matchmaking Ping is 44, too close to the edge of the range. Set it to 35." && MaxPing.FixValue(cabe, 44) == 35, borda.Head);
        check("Auditoria D2: no meio da parte segura (35) diz que está certo e não há botão",
            MaxPing.Advice(cabe, 35) is { Alert: false } a35 && a35.Head.Contains("right for these regions") && MaxPing.FixValue(cabe, 35) == null, "");

        // D4: tirar da fila diz-se no ecrã
        var job = new CfgJob { MaxPing = 35, MaxPingFor = "stockholm-sweden" };
        check("Auditoria D4: com as mesmas regiões e o mesmo intervalo, fica e não diz nada", MainWindow.MaxPingQueueVerdict(job, "stockholm-sweden", cabe) == null, "");
        var subiu = MainWindow.MaxPingQueueVerdict(job, "stockholm-sweden", cabe with { Low = 31 });
        check("Auditoria D4: a permitida mais lenta 6 ms acima tira-a da fila e diz-o no ecrã, com o valor",
            subiu == "CS2's max ping won't change to 35: the regions you blocked or their ping changed since. Open Regions to set it again.", subiu ?? "null");
        check("Auditoria D4: outras regiões bloqueadas também", MainWindow.MaxPingQueueVerdict(job, "", null) != null, "");

        // D5: a linha duas vezes no ficheiro (mexido à mão): todas mudam
        var duas = Machine(("mm_dedicated_search_maxping", "150"), ("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150"));
        var posto = Cs2Config.SetMaxPing(duas, 35);
        check("Auditoria D5: com a linha duas vezes, as duas passam a 35 e a leitura dá 35",
            posto != null && System.Text.RegularExpressions.Regex.Matches(posto, "\"mm_dedicated_search_maxping\"\\s+\"35\"").Count == 2 && !posto.Contains("\"150\"")
            && MaxPing.ReadSaved(posto, null) == 35, posto ?? "null");

        // D-1: a linha duas vezes com valores diferentes, pelo botão (Push). A página lê a primeira (150) e oferece 35;
        // a comparação via só a última (35), dava Same, não escrevia, e o botão voltava sempre
        var rootD1 = Path.Combine(Path.GetTempPath(), "srt-travao-dd1-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var udD1 = Path.Combine(rootD1, "userdata");
            var mRelD1 = Cs2Config.PathsOf(CfgPart.Machine).Local;
            Put(udD1, A, mRelD1, Machine(("mm_dedicated_search_maxping", "150"), ("adsp_debug", "0"), ("mm_dedicated_search_maxping", "35")));
            var storeD1 = new Cs2ConfigStore(udD1, Path.Combine(rootD1, "store")) { Cs2Running = () => false };
            var rD1 = storeD1.ApplyMaxPing(35, new[] { A }, "dd1");
            var fileD1 = Get(udD1, A, mRelD1) ?? "";
            check("Auditoria D-1: com 150 e 35 no ficheiro, o botão a 35 escreve, as duas linhas ficam 35 e a página lê 35 (o botão não volta)",
                rD1.Single().Outcome == CfgOutcome.Copied && Saved(udD1, A) == 35
                && System.Text.RegularExpressions.Regex.Matches(fileD1, "\"mm_dedicated_search_maxping\"\\s+\"35\"").Count == 2 && !fileD1.Contains("\"150\""),
                rD1.Single().Outcome + " " + Saved(udD1, A));
            check("Auditoria D-1: com as duas linhas já iguais, continua a não escrever nada",
                storeD1.ApplyMaxPing(35, new[] { A }, "dd2").Single().Outcome == CfgOutcome.Same, "");
        }
        finally { try { Directory.Delete(rootD1, true); } catch { } }

        // D3: mudado à mão no CS2 depois do clique: fica o do jogador
        var root = Path.Combine(Path.GetTempPath(), "srt-travao-d3-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        var mRel = Cs2Config.PathsOf(CfgPart.Machine).Local;
        try
        {
            Put(ud, A, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150")));
            Put(ud, B, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150")));
            var running = true;
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => running };
            store.ApplyMaxPing(35, new[] { A, B }, "d1", "stockholm-sweden");
            check("Auditoria D3: a fila guarda o valor que cada conta tinha ao clicar (150)", store.State.Pending.All(j => j.MaxPingWas == 150), "");
            Put(ud, A, mRel, Machine(("adsp_debug", "1"), ("mm_dedicated_search_maxping", "80")));    // mudado no CS2 durante a partida
            Put(ud, B, mRel, Machine(("adsp_debug", "1"), ("mm_dedicated_search_maxping", "150")));   // só o resto mudou
            running = false;
            var r = store.FlushPending("d2", null, j => j.MaxPing != null);
            var ra = r.FirstOrDefault(x => x.Target == A);
            check("Auditoria D3: o 80 posto à mão depois do clique fica, com a razão; a outra conta recebe o 35",
                ra is { Outcome: CfgOutcome.Skipped } && ra.Detail.Contains("was changed in CS2 to 80") && Saved(ud, A) == 80
                && r.FirstOrDefault(x => x.Target == B)?.Outcome == CfgOutcome.Copied && Saved(ud, B) == 35,
                string.Join(" | ", r.Select(x => x.Target[^2..] + " " + x.Outcome + " " + x.Detail)));
        }
        finally { try { Directory.Delete(root, true); } catch { } }

        // S-D3 (atacante): a fila só escreve o que o botão escreveria, 25 a 350. Um state.json mexido com 999 ou 3 não chega às contas
        var root2 = Path.Combine(Path.GetTempPath(), "srt-travao-sd3-" + Guid.NewGuid().ToString("N")[..8]);
        var ud2 = Path.Combine(root2, "userdata");
        try
        {
            Put(ud2, A, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150")));
            Put(ud2, B, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150")));
            var store = new Cs2ConfigStore(ud2, Path.Combine(root2, "store")) { Cs2Running = () => false };
            store.State.Pending.Add(new CfgJob { Target = A, MaxPing = 999, MaxPingFor = "stockholm-sweden", Categories = new() { "hud" }, Reason = CfgTrigger.MaxPing, At = AppClock.Now });
            store.State.Pending.Add(new CfgJob { Target = B, MaxPing = 3, MaxPingFor = "stockholm-sweden", Categories = new() { "hud" }, Reason = CfgTrigger.MaxPing, At = AppClock.Now });
            var r = store.FlushPending("sd3", null, j => j.MaxPing != null);
            check("Auditoria S-D3: um 999 ou um 3 na fila não é escrito em conta nenhuma (fica o 150), e diz porquê",
                Saved(ud2, A) == 150 && Saved(ud2, B) == 150 && r.Count == 2 && r.All(x => x.Outcome == CfgOutcome.Failed && x.Detail.Contains("25 to 350")),
                string.Join(" | ", r.Select(x => x.Outcome + " " + x.Detail)));
            var direct = store.ApplyMaxPing(999, new[] { A }, "sd3b");
            check("Auditoria S-D3: escrever 999 diretamente também é recusado", Saved(ud2, A) == 150 && direct.All(x => x.Outcome == CfgOutcome.Failed), "");
            check("Auditoria S-D3: o ficheiro com 351 ou 24 não se faz; 25 e 350 sim",
                Cs2Config.SetMaxPing(Machine(("mm_dedicated_search_maxping", "150")), 351) == null && Cs2Config.SetMaxPing(Machine(("mm_dedicated_search_maxping", "150")), 24) == null
                && Cs2Config.SetMaxPing(Machine(("mm_dedicated_search_maxping", "150")), 25) != null && Cs2Config.SetMaxPing(Machine(("mm_dedicated_search_maxping", "150")), 350) != null, "");
            var bad = new CfgJob { Target = A, MaxPing = 999, MaxPingFor = "stockholm-sweden" };
            check("Auditoria S-D3: um 999 na fila não fica como válido, mesmo sem intervalo conhecido",
                !MainWindow.QueuedStillHolds(bad, "stockholm-sweden", null), "");
        }
        finally { try { Directory.Delete(root2, true); } catch { } }
    }

    // ---------------- 1. Pops sem relays contam na sua cidade
    static void PopsSemRelays(Action<string, bool, string> check)
    {
        var path = Fixture();
        check("Travão: fixture da lista da Valve encontrada", path != null, path ?? "");
        if (path == null) return;
        var cfg = Regions.Parse(File.ReadAllText(path), DateTime.Now);
        var semRelays = cfg.Unrelayed.Select(p => p.Code).ToHashSet();
        check("Travão: os pops sem relays (dsto, hel, fsn) ficam guardados à parte, e os com relays são os mesmos 45",
            semRelays.SetEquals(new[] { "ctu", "eat", "fsn", "hel", "pek", "pvg", "tgd", "dsto" }) && cfg.Pops.Count == 45 && cfg.Unrelayed.All(p => p.Relays.Count == 0),
            string.Join(",", semRelays) + " " + cfg.Pops.Count);
        var antes = Regions.Group(new SdrConfig { Revision = cfg.Revision, Pops = cfg.Pops, FetchedAt = cfg.FetchedAt });
        var agora = Regions.Group(cfg);
        var sto = agora.FirstOrDefault(r => r.Id == "stockholm-sweden");
        var stoAntes = antes.FirstOrDefault(r => r.Id == "stockholm-sweden");
        check("Travão: dsto conta em Estocolmo, sem IPs novos",
            sto != null && sto.Codes.Contains("dsto") && sto.Codes.Contains("sto") && sto.RelayIps.SequenceEqual(stoAntes!.RelayIps), string.Join(",", sto?.Codes ?? Array.Empty<string>()));
        check("Travão: sem linhas novas (Helsinki e Falkenstein não têm relays para bloquear) e o resto igual",
            agora.Count == antes.Count && agora.Select(r => r.Id).SequenceEqual(antes.Select(r => r.Id)) && agora.All(r => r.Id != "helsinki-finland" && r.Id != "falkenstein-germany")
            && agora.Zip(antes).All(p => p.First.RelayIps.SequenceEqual(p.Second.RelayIps)), $"{agora.Count} {antes.Count}");
        var off = agora.Where(r => r.Id != "frankfurt-germany").Select(r => r.Id).ToList();
        var codigosAgora = agora.ToDictionary(r => r.Id, Telemetry.RegionCode);
        var mudados = antes.Where(r => Telemetry.RegionCode(r) != codigosAgora[r.Id]).Select(r => $"{r.Id}: {Telemetry.RegionCode(r)} -> {codigosAgora[r.Id]}").ToList();
        check("Travão: a estatística conta cada região pelo mesmo código de antes (os pops sem relays não entram: pvgm não passa a pvg)",
            mudados.Count == 0 && Telemetry.RegionCodes(agora, off).SequenceEqual(Telemetry.RegionCodes(antes, off)) && agora.Any(r => r.Unrelayed?.Count > 0),
            string.Join(" | ", mudados));
        check("Travão: a regra da Firewall é a mesma (os pops sem relays não lhe juntam nada)",
            Regions.BlockedIps(agora, off).SequenceEqual(Regions.BlockedIps(antes, off)) && Regions.AllowedIps(agora, off).SequenceEqual(Regions.AllowedIps(antes, off)), "");

        // O caso real: só Frankfurt (e vizinhas) ligadas, partida 22 ms atrás do relay de Frankfurt
        var tabela = MaxPing.ReadTable(TabelaFra);
        var rota = MatchRegion.Primary(PartidaSto)!;
        var bloqueadas = new[] { "stockholm-sweden", "warsaw-poland", "madrid-spain" };
        var aqui = MatchRegion.Place(rota, tabela, agora, bloqueadas);
        check("Travão: 22 ms atrás de Frankfurt (dsto 21, sto 22, sto2 23) é Estocolmo, bloqueada, e avisa",
            aqui.InOff == true && aqui.Cities.SequenceEqual(new[] { "Stockholm" }) && MatchRegion.Notice(aqui, true) != null && MatchRegion.PageLine(aqui, true) != null,
            string.Join(",", aqui.Cities) + " " + aqui.InOff);
        var semDsto = MatchRegion.Place(rota, tabela, antes, bloqueadas);
        check("Travão: sem dsto na região (a 1.2.3) não se sabia e não se avisava", semDsto.InOff == null && MatchRegion.Notice(semDsto, true) == null, $"{semDsto.InOff}");

        // O ping máximo conta dsto, o mais perto (21 atrás de Frankfurt)
        RegionPing Row(string id, bool allowed, int ms) { var r = agora.First(x => x.Id == id); return new RegionPing(r.City, r.Codes, allowed, ms); }
        var rows = new[] { Row("frankfurt-germany", true, 25), Row("stockholm-sweden", false, 60) };
        var range = MaxPing.Range(rows, tabela);
        check("Travão: o intervalo do ping máximo conta dsto (25 + 21 = 46, não 47)", range is { NearestOff: "Stockholm", NearestOffMs: 46, Low: 25 }, $"{range?.NearestOff} {range?.NearestOffMs}");
    }

    // ---------------- 2. O aviso de CS2 sem consola
    static void AvisoSemConsola(Action<string, bool, string> check)
    {
        var soRegioes = new Parts(false, false, false, false);
        check("Travão: CS2 sem consola avisa quem só bloqueia regiões, com o porquê das regiões",
            MainWindow.NoConsoleToastFor(soRegioes, false, false, true) == MainWindow.NoConsoleRegionsToast
            && MainWindow.NoConsoleRegionsToast.Contains("max ping") && MainWindow.NoConsoleRegionsToast.Contains("Close and reopen CS2"), "");
        check("Travão: sem regiões bloqueadas nem Phone nem Accounts, só o Log (como antes)", MainWindow.NoConsoleToastFor(soRegioes, false, false, false) == null, "");
        check("Travão: com Phone ou Accounts o aviso é o de sempre (kicks e bans)",
            MainWindow.NoConsoleToastFor(new Parts(true, false, false, false), false, false, true) == MainWindow.NoConsoleToast
            && MainWindow.NoConsoleToastFor(soRegioes, false, true, false) == MainWindow.NoConsoleToast, "");
    }

    // ---------------- 3. O .zip leva a tabela de pings
    static void Zip(Action<string, bool, string> check)
    {
        var console = string.Join("\r\n", TabelaFra.Concat(new[]
        {
            "12/07 16:01:50 -- below this line ping exceeds mm_dedicated_search_maxping --",
            "12/07 16:02:00  [ALL] OutroJogador: sto: 91ms via fra (front=69ms, back=22ms)",
            "OutroJogador: 12ms via direct route lol",
            "12/07 16:02:01 [Client] CL:  Connected to '203.0.113.20:27015'",
            "",
        }));
        var only = Report.ConsoleNetworkOnly(console);
        check("Travão: o .zip guarda a localização de ping, a tabela, a linha do ping máximo e o melhor ping",
            only.Contains("SDR ping location: fra=69+6,") && only.Contains("Measured RTT to 31 POPs.  mm_dedicated_search_maxping=65")
            && only.Contains("dsto: 90ms via fra (front=69ms, back=21ms)") && only.Contains("fra: 69ms via direct route")
            && only.Contains("-- below this line ping exceeds mm_dedicated_search_maxping --") && only.Contains("Confirmed best official datacenter ping: 70 ms")
            && only.Contains("[Client] CL:  Connected to"), only);
        check("Travão: o chat que imita uma linha da tabela fica de fora", !only.Contains("OutroJogador") && !only.Contains("lol"), only);
    }

    // ---------------- 4. O travão: escrever o ping máximo no CS2
    static void Travao(Action<string, bool, string> check)
    {
        // O valor: o meio do intervalo, só quando o do CS2 está fora
        var cabe = new MaxPingRange("Frankfurt", 25, "Stockholm", 46);
        check("Travão: o botão põe o meio do intervalo (25 a 45: 35) quando o CS2 tem 150 ou não se sabe",
            MaxPing.FixValue(cabe, 150) == 35 && MaxPing.FixValue(cabe, null) == 35 && MaxPing.FixValue(cabe, 20) == 35, "");
        // O caso #4: Estocolmo chega por Frankfurt a 22 ms DEPOIS de Frankfurt (frente + 22), por isso Frankfurt a 24 dá Estocolmo a 46.
        // A perna de trás separa-as; o que pode não separar é uma região permitida mais lenta (Madrid a 50 com Estocolmo a 46).
        var tabela = MaxPing.ReadTable(TabelaFra);
        RegionPing P(string city, bool allowed, int ms, params string[] codes) => new(city, codes, allowed, ms);
        // 16 dez.: a segunda região ligada era Paris, que é só relay e já não conta como a permitida mais lenta; Londres, com o mesmo ping
        var caso4 = MaxPing.Range(new[] { P("Frankfurt", true, 24, "fra", "dfra"), P("London", true, 33, "lhr"), P("Stockholm", false, 70, "sto", "sto2", "dsto") }, tabela);
        check("Travão (#4): Frankfurt a 24, Estocolmo por Frankfurt a 24 + 21 = 45: botão com folga dos dois lados",
            caso4 is { NearestOffMs: 45, Low: 33 } && MaxPing.FixValue(caso4, 150) is int v4 && v4 - caso4.Low >= MaxPing.Margin && caso4.NearestOffMs - v4 > MaxPing.Margin,
            $"{caso4?.Low}..{caso4?.High} {MaxPing.FixValue(caso4!, 150)}");
        var madrid = MaxPing.Range(new[] { P("Frankfurt", true, 24, "fra"), P("Madrid", true, 50, "mad"), P("Stockholm", false, 70, "sto", "sto2", "dsto") }, tabela);
        var conselho = MaxPing.Advice(madrid, 150);
        check("Travão: uma bloqueada que chega abaixo de uma permitida (Estocolmo 45, Madrid 50): sem botão, e diz que nenhum ping máximo serve e o que desligar",
            madrid is { Fits: false } && MaxPing.FixValue(madrid, 150) == null && MatchRegion.NoticePing(madrid) == null
            && conselho!.Alert && conselho.Head.Contains("No max ping keeps CS2 out of Stockholm") && conselho.Detail.Contains("turn Madrid off too"), conselho?.Head ?? "null");
        var apertado = new MaxPingRange("Paris", 40, "Stockholm", 46);
        check("Travão: folga menor que a variação do ping (40 a 45): sem botão nem número no aviso da partida, e diz o que desligar",
            MaxPing.Tight(apertado) && MaxPing.FixValue(apertado, 150) == null && MatchRegion.NoticePing(apertado) == null
            && MaxPing.TightText(apertado) == "Too close to set safely: Paris is only 6 ms under Stockholm, and the ping moves a few ms. To stay out of Stockholm, turn Paris off too.",
            MaxPing.TightText(apertado) ?? "null");
        var justo = new MaxPingRange("Paris", 40, "Stockholm", 51);
        check("Travão: com 5 ms de folga de cada lado (40 a 50) há botão, no meio (45)", !MaxPing.Tight(justo) && MaxPing.FixValue(justo, 150) == 45 && MaxPing.TightText(justo) == null, "");
        // Abaixo de 25: não está provado que o CS2 aceite um ping máximo assim (o seu próprio deslizador começa aí)
        var baixo = MaxPing.Range(new[] { P("Frankfurt", true, 4, "fra"), P("Stockholm", false, 70, "sto", "sto2", "dsto") }, tabela);
        check("Travão: intervalo todo abaixo de 25 (Frankfurt 4, Estocolmo por Frankfurt 25): sem botão nem número no aviso, e diz que região desligar",
            baixo is { Low: 4, NearestOffMs: 25, NearestVia: "Frankfurt" } && MaxPing.FixValue(baixo, 150) == null && MatchRegion.NoticePing(baixo) == null
            && MaxPing.TightText(baixo) == null
            && MaxPing.LowText(baixo) == "Stockholm is only 25 ms away through Frankfurt, and CS2's max ping may not go that low. To stay out of Stockholm, turn Frankfurt off too.",
            $"{baixo?.Low}..{baixo?.High} via {baixo?.NearestVia} fix {MaxPing.FixValue(baixo!, 150)} {MaxPing.LowText(baixo!)}");
        var meio = new MaxPingRange("Frankfurt", 6, "Stockholm", 36, false, "Frankfurt");
        check("Travão: o meio (21) abaixo de 25 com o teto mais acima (35): escreve 25, nunca menos",
            MaxPing.FixValue(meio, 150) == 25 && MatchRegion.NoticePing(meio) == 25 && MaxPing.LowText(meio) == null, $"{MaxPing.FixValue(meio, 150)}");
        var rente = new MaxPingRange("Frankfurt", 6, "Stockholm", 30, false, "Frankfurt");
        check("Travão: 25 sem 5 ms até ao teto (29): sem botão e diz que região desligar",
            MaxPing.FixValue(rente, 150) == null && MaxPing.LowText(rente) != null && MaxPing.TightText(rente) == null, $"{MaxPing.FixValue(rente, 150)}");
        // Uma regra só: dentro de 25..350 e com 5 ms de folga; e nunca com uma bloqueada medida antes de ser bloqueada (Unsure)
        check("Travão: com uma região bloqueada que o CS2 ainda não mediu bloqueada (Unsure), sem botão nem número no aviso",
            MaxPing.FixValue(cabe with { Unsure = true }, 150) == null && MatchRegion.NoticePing(cabe with { Unsure = true }) == null, "");
        check("Travão: nunca acima de 350 (o meio 620 passa a 350 só se ficar 5 ms acima da permitida mais lenta)",
            MaxPing.FixValue(new MaxPingRange("Sydney", 340, "Tokyo", 900), null) == 350 && MaxPing.FixValue(new MaxPingRange("Sydney", 346, "Tokyo", 900), null) == null, "");
        check("Travão: um valor na fila continua bom em qualquer ponto da parte segura, não só no meio",
            MaxPing.StillSafe(cabe, 31) && MaxPing.StillSafe(cabe, 40) && !MaxPing.StillSafe(cabe, 41) && !MaxPing.StillSafe(cabe, 29)
            && !MaxPing.StillSafe(cabe with { Unsure = true }, 35) && !MaxPing.StillSafe(new MaxPingRange("Frankfurt", 4, "Stockholm", 25), 20), "");
        check("Travão: sem botão quando o CS2 já está no intervalo, quando não há intervalo, ou sem teto conhecido",
            MaxPing.FixValue(cabe, 40) == null && MaxPing.FixValue(new MaxPingRange("Paris", 50, "Lisbon", 40), 150) == null
            && MaxPing.FixValue(new MaxPingRange("Paris", 50, null, -1, true), 150) == null && MaxPing.FixValue(null!, 150) == null, "");

        // Só a linha do ping máximo muda; sem a linha, junta-a
        var real = Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "150"), ("snd_menumusic_volume", "0.3"));
        var posto = Cs2Config.SetMaxPing(real, 35);
        var antes = Cs2Config.Flatten(real, CfgPart.Machine);
        var depois = posto == null ? null : Cs2Config.Flatten(posto, CfgPart.Machine);
        check("Travão: no machine_convars só muda o ping máximo (150 para 35), o resto fica",
            depois != null && depois["mm_dedicated_search_maxping"] == "35" && depois.Count == antes.Count
            && antes.Where(kv => kv.Key != "mm_dedicated_search_maxping").All(kv => depois[kv.Key] == kv.Value) && MaxPing.ReadSaved(posto, null) == 35, posto ?? "null");
        var semLinha = Cs2Config.SetMaxPing(Machine(("adsp_debug", "0")), 35);
        check("Travão: sem a linha no ficheiro, junta-a", semLinha != null && MaxPing.ReadSaved(semLinha, null) == 35, semLinha ?? "null");
        check("Travão: ficheiro estranho ou valor fora do que o CS2 aceita: não escreve",
            Cs2Config.SetMaxPing("isto não é um vcfg {", 35) == null && Cs2Config.SetMaxPing(real, 0) == null && Cs2Config.SetMaxPing(null!, 35) == null, "");

        var root = Path.Combine(Path.GetTempPath(), "srt-travao-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        var mRel = Cs2Config.PathsOf(CfgPart.Machine).Local;
        var cRel = Cs2Config.PathsOf(CfgPart.Convars).Local;
        try
        {
            Put(ud, A, mRel, real);
            Put(ud, B, mRel, Machine(("adsp_debug", "0"), ("mm_dedicated_search_maxping", "39")));
            Put(ud, C, cRel, Machine(("sensitivity", "2")));   // conta sem machine_convars (o CS2 ainda não correu nela)
            var running = false;
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => running };

            var r = store.ApplyMaxPing(35, new[] { A, B, C }, "m1");
            check("Travão: com o CS2 fechado, escreve nas contas com ficheiro e diz porquê na que não tem",
                r.Count == 3 && r[0].Outcome == CfgOutcome.Copied && r[1].Outcome == CfgOutcome.Copied && r[2].Outcome == CfgOutcome.Skipped
                && r[2].Detail.Contains("no machine settings file") && Saved(ud, A) == 35 && Saved(ud, B) == 35 && Get(ud, C, mRel) == null,
                string.Join(" | ", r.Select(x => x.Outcome + " " + x.Detail)));
            check("Travão: o resto do ficheiro fica (só a linha do ping máximo mudou)",
                Cs2Config.Flatten(Get(ud, A, mRel)!, CfgPart.Machine) is var a && a["snd_menumusic_volume"] == "0.3" && a["adsp_debug"] == "0", "");
            var bks = store.Backups().Where(b => b.SyncId == "m1").ToList();
            check("Travão: cópia de segurança antes, com a razão e o valor", bks.Count == 2 && bks.All(b => b.Reason == CfgTrigger.MaxPing && b.From == "max ping 35"),
                string.Join(" ", bks.Select(b => b.Reason + "/" + b.From)));
            check("Travão: pôr de novo o mesmo valor não muda nada", store.ApplyMaxPing(35, new[] { A }, "m2").Single().Outcome == CfgOutcome.Same, "");
            check("Travão: Undo volta ao que cada conta tinha (150 e 39)",
                store.UndoLast("u1") == 2 && Saved(ud, A) == 150 && Saved(ud, B) == 39 && Cs2Config.SameText(Get(ud, A, mRel), real), $"{Saved(ud, A)} {Saved(ud, B)}");

            // Com o CS2 aberto: fila; o CS2 grava ao fechar e a app escreve a seguir, só a linha dela
            running = true;
            var q = store.ApplyMaxPing(35, new[] { A, B }, "m3");
            check("Travão: com o CS2 aberto fica na fila e não toca no ficheiro",
                q.All(x => x.Outcome == CfgOutcome.Queued) && store.QueuedMaxPing == 35 && Saved(ud, A) == 150, string.Join(" ", q.Select(x => x.Outcome)));
            check("Travão: desligar a sincronização das configs não tira o ping máximo da fila", store.DropQueued(_ => true) == 0 && store.State.Pending.Count == 2, "");
            store.State.Pending.Add(new CfgJob { Target = B, SourceId = A, Categories = new() { "hud" }, Reason = CfgTrigger.Manual, At = AppClock.Now });
            Put(ud, A, mRel, Machine(("adsp_debug", "1"), ("mm_dedicated_search_maxping", "150"), ("snd_menumusic_volume", "0.3")));   // o CS2 gravou ao fechar
            File.SetLastWriteTime(Path.Combine(ud, Cs2Config.Id32(A)!, "730", mRel), DateTime.Now.AddMinutes(5));
            running = false;
            var f = store.FlushPending("m4", null, j => j.MaxPing != null);
            check("Travão: ao fechar o CS2 entra o ping máximo, com o que o CS2 gravou ao fechar, e as cópias das Configs esperam",
                f.Count == 2 && f.All(x => x.Outcome == CfgOutcome.Copied) && Saved(ud, A) == 35 && Cs2Config.Flatten(Get(ud, A, mRel)!, CfgPart.Machine)["adsp_debug"] == "1"
                && store.State.Pending.Count == 1 && store.State.Pending[0].MaxPing == null && store.QueuedMaxPing == null,
                string.Join(" | ", f.Select(x => x.Outcome + " " + x.Detail)) + $" pend {store.State.Pending.Count}");
            store.State.Pending.Clear();

            // Undo antes de o CS2 fechar: sai da fila e nada muda
            running = true;
            store.ApplyMaxPing(40, new[] { A }, "m5");
            var dropped = store.DropQueuedMaxPing();
            running = false;
            check("Travão: o Undo com o CS2 aberto tira o ping máximo da fila e o ficheiro fica", dropped == 1 && store.QueuedMaxPing == null
                && store.FlushPending("m6").Count == 0 && Saved(ud, A) == 35, "");

            // A fila de uma execução anterior da app também entra (o CS2 reescreve sempre este ficheiro ao fechar)
            running = true;
            store.ApplyMaxPing(42, new[] { A }, "m7");
            store.State.Pending[0].At = DateTime.Now.AddHours(-1);
            store.SaveState();
            var outra = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => false };
            var prev = outra.FlushPending("m8", null, j => j.MaxPing != null);
            check("Travão: um ping máximo na fila de antes de a app reabrir entra na mesma", prev.SingleOrDefault()?.Outcome == CfgOutcome.Copied && Saved(ud, A) == 42,
                string.Join(" | ", prev.Select(x => x.Outcome + " " + x.Detail)));

            // A fila caduca: outro conjunto de regiões bloqueadas, ou um intervalo que já não dá esse valor, tira-o antes de escrever
            var sto = MainWindow.MaxPingFor(new[] { "stockholm-sweden", "madrid-spain" });
            check("Travão: a chave das regiões não depende da ordem", sto == MainWindow.MaxPingFor(new[] { "madrid-spain", "stockholm-sweden", "madrid-spain" }) && MainWindow.MaxPingFor(null!) == "", sto);
            running = true;
            outra.Cs2Running = () => true;
            outra.ApplyMaxPing(35, new[] { A, B }, "m9", sto);
            var cabeAgora = new MaxPingRange("Frankfurt", 25, "Stockholm", 46);
            check("Travão: o ping máximo na fila guarda as regiões para que foi feito e continua com as mesmas e o intervalo",
                outra.State.Pending.All(j => j.MaxPingFor == sto) && outra.State.Pending.All(j => MainWindow.QueuedStillHolds(j, sto, cabeAgora))
                && outra.State.Pending.All(j => MainWindow.QueuedStillHolds(j, sto, null)), "");
            check("Travão: com outras regiões bloqueadas (Allow all, outra predefinição) ou sem regiões registadas, a fila fica velha",
                outra.State.Pending.All(j => !MainWindow.QueuedStillHolds(j, "", null) && !MainWindow.QueuedStillHolds(j, "madrid-spain", null))
                && !MainWindow.QueuedStillHolds(new CfgJob { MaxPing = 35 }, sto, null), "");
            check("Travão: um intervalo que mudou (a região bloqueada mais perto, 38) ou por saber (Unsure) deixa a fila velha",
                outra.State.Pending.All(j => !MainWindow.QueuedStillHolds(j, sto, new MaxPingRange("Frankfurt", 25, "Stockholm", 38))
                    && !MainWindow.QueuedStillHolds(j, sto, cabeAgora with { Unsure = true })), "");
            var tirados = outra.DropQueuedMaxPing(j => !MainWindow.QueuedStillHolds(j, "", null));
            outra.Cs2Running = () => false;
            check("Travão: a fila velha sai e o CS2 a fechar já não escreve nada", tirados == 2 && outra.QueuedMaxPing == null
                && outra.FlushPending("m10", null, j => j.MaxPing != null).Count == 0 && Saved(ud, A) == 42 && Saved(ud, B) == 35, $"{tirados}");
            running = false;

            // Fora do que o CS2 aceita: diz isso, não "conteúdo que esta versão não muda"
            var fora = store.ApplyMaxPing(0, new[] { A }, "m11").Single();
            check("Travão: um valor fora de 1-999 falha com a razão certa e não toca no ficheiro", fora.Outcome == CfgOutcome.Failed && fora.Detail.Contains("outside what CS2 takes") && Saved(ud, A) == 42, fora.Detail);

            // A ordem ao fechar o CS2: o "Latest change wins" das Configs vê a conta mudada no jogo pelos ficheiros; um ping máximo
            // escrito antes marca o ficheiro como da app (Written) e esconde essa mudança
            Put(ud, A, mRel, Machine(("adsp_debug", "2"), ("mm_dedicated_search_maxping", "42")));
            File.SetLastWriteTime(Path.Combine(ud, Cs2Config.Id32(A)!, "730", mRel), DateTime.Now.AddMinutes(10));
            File.SetLastWriteTime(Path.Combine(ud, Cs2Config.Id32(B)!, "730", mRel), DateTime.Now.AddMinutes(-10));
            var antesDaApp = store.PickLatest(new[] { A, B });
            store.ApplyMaxPing(44, new[] { A }, "m12");
            File.SetLastWriteTime(Path.Combine(ud, Cs2Config.Id32(A)!, "730", mRel), DateTime.Now.AddMinutes(10));
            var depoisDaApp = store.PickLatest(new[] { A, B });
            check("Travão: o ping máximo escrito antes das Configs esconde a conta mudada no jogo (por isso as Configs correm primeiro)",
                antesDaApp == A && depoisDaApp != A, $"{antesDaApp} {depoisDaApp}");
            var watch = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.SteamWatch.cs"));
            var cfgAt = watch.IndexOf("ConfigsCs2Closed();", StringComparison.Ordinal);
            var maxAt = watch.IndexOf("FlushMaxPingQueue();", StringComparison.Ordinal);
            check("Travão: ao fechar o CS2, as Configs correm antes do ping máximo", cfgAt > 0 && maxAt > cfgAt, $"{cfgAt} {maxAt}");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ---------------- 5. A página
    static void Pagina(Action<string, bool, string> check)
    {
        check("Travão: a nota do botão diz o que espera pelo CS2 e o que ficou posto",
            MainWindow.MaxPingFixNote(35, null) == "CS2 is open: 35 goes in when it closes." && MainWindow.MaxPingFixNote(null, (35, 2)) == "Set to 35 in CS2 for 2 accounts. A backup was saved."
            && MainWindow.MaxPingFixNote(null, null) == null, MainWindow.MaxPingFixNote(null, (35, 2)) ?? "null");
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        var tip = xaml.IndexOf("x:Name=\"RegionsTipFold\"", StringComparison.Ordinal);
        var end = tip < 0 ? -1 : xaml.IndexOf("</Expander>", tip, StringComparison.Ordinal);
        var fold = tip < 0 || end < 0 ? "" : xaml[tip..end];
        check("Travão: o botão, a nota, o Undo e o porquê estão na dica do ping máximo da Regions",
            fold.Contains("Click=\"RegionsMaxPingFix_Click\"") && fold.Contains("Click=\"RegionsMaxPingUndo_Click\"") && fold.Contains("x:Name=\"RegionsMaxPingFixNote\"")
            && fold.Contains("CS2's own max ping keeps it out only when it is slower than every region you left on; Ping under above doesn't change it."), "");
        check("Travão: o Ping under diz que não muda o ping máximo do CS2", xaml.Contains("It doesn't change CS2's own max ping."), "");
    }
}
