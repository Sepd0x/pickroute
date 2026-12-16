#nullable enable
using System.IO;
using SRT.Core;

// Dois enganos da dica do ping máximo na Regions, vistos numa prova real.
// 1. Sem a volta na tabela do CS2, a dica usava o ping direto da app à região desligada como se fosse o ping "via": só com Frankfurt,
//    dizia Madrid "a cerca de 56 ms", e o CS2 media Madrid a 98 por Frankfurt (69 + 29); com Paris, "mad: 72ms via par" e a app 56.
//    Agora o número só sai da tabela do CS2; sem ela, ou com uma tabela de antes do bloqueio, a dica não inventa e manda reiniciar o CS2.
// 2. Com 65 posto no CS2, a dica dizia 150. O CS2 guarda o ping máximo no cs2_machine_convars, e a app lia o cs2_user_convars, que
//    não tem a linha (dava o 150 por omissão). Agora lê os dois, e a tabela do console conta pela hora da própria linha.
static class RegioesPingViaTests
{
    static RegionPing R(string city, bool on, int ms, params string[] codes) => new(city, codes, on, ms);
    static bool Try(Func<bool> f) { try { return f(); } catch { return false; } }

    // A tabela real de 7 dez., 16:01:46, só com Frankfurt ligada (cortada)
    static readonly string[] SoFrankfurt =
    {
        "12/07 16:01:46 Measured RTT to 31 POPs.  mm_dedicated_search_maxping=65",
        "12/07 16:01:46 (This list may include POPs without any gameservers)",
        "12/07 16:01:46   -- below this line ping exceeds mm_dedicated_search_maxping --",
        "12/07 16:01:46   dfra: 69ms via fra (front=69ms, back=0ms)",
        "12/07 16:01:46   fra: 69ms via direct route",
        "12/07 16:01:46   ams: 74ms via fra (front=69ms, back=5ms)",
        "12/07 16:01:46   par: 78ms via fra (front=69ms, back=9ms)",
        "12/07 16:01:46   mad: 98ms via fra (front=69ms, back=29ms)",
        "12/07 16:01:46 Obtained direct RTT measurements to relays in 1 POPs.  Closest 1 are:",
    };

    public static void Run(Action<string, bool, string> check)
    {
        // ---------------- 1. O ping "via" só da tabela do CS2
        var fraOnly = new[] { R("Frankfurt", true, 69, "fra", "dfra"), R("Madrid", false, 56, "mad"), R("Amsterdam", false, 60, "ams"), R("Paris", false, 58, "par") };
        var table = MaxPing.ReadTable(SoFrankfurt);
        check("Ping via: só com Frankfurt, Madrid fica a 98 como o CS2 a mede (69 + 29 por fra), não os 56 diretos da app",
            Try(() => MaxPing.Reach(fraOnly[1], fraOnly, table!) == 98), "");
        var range = MaxPing.Range(fraOnly, table);
        check("Ping via: a mais perto é Amsterdão a 74 pela tabela (69 + 5), não Paris a 58 nem Madrid a 56 da app",
            range is { NearestOff: "Amsterdam", NearestOffMs: 74, High: 73, Low: 69, Unsure: false }, $"{range?.NearestOff} {range?.NearestOffMs} {range?.Unsure}");

        // 16 dez.: estes casos usavam Paris como a região ligada; Paris é só relay (sem servidores do CS2) e sozinho já não dá intervalo.
        // Londres faz o mesmo papel, com os mesmos números
        var parOnly = new[] { R("London", true, 53, "lhr"), R("Madrid", false, 56, "mad") };
        var parTable = MaxPing.ReadTable(new[] { "Measured RTT to 2 POPs.  mm_dedicated_search_maxping=150", "  lhr: 53ms via direct route", "  mad: 72ms via lhr (front=53ms, back=19ms)" });
        check("Ping via: com Londres, Madrid a 72 (53 + 19 por lhr), como o CS2 disse, e não 56",
            Try(() => MaxPing.Reach(parOnly[1], parOnly, parTable!) == 72), "");
        var parNoPing = new[] { R("London", true, -1, "lhr"), R("Madrid", false, 56, "mad") };
        check("Ping via: sem ping da app ao relay permitido, conta o total do próprio CS2",
            Try(() => MaxPing.Reach(parNoPing[1], parNoPing, parTable!) == 72), "");

        // Sem tabela: nenhum número inventado
        var none = MaxPing.Range(parOnly, null);
        check("Ping via: sem a tabela do CS2 não há número para a desligada, e fica por saber",
            Try(() => MaxPing.Reach(parOnly[1], parOnly, null!) == -1) && none is { HasTop: false, Unsure: true, Low: 53 }, $"{none?.HasTop} {none?.Unsure}");
        var adv = MaxPing.Advice(none, 150);
        check("Ping via: sem tabela, a dica dá só o mínimo e manda reiniciar o CS2, sem números da desligada, e não é aviso",
            adv is { Alert: false } && adv.Head == "In CS2, set Max Acceptable Matchmaking Ping to 53 or a little more, then restart CS2."
            && adv.Detail.Contains("Restart CS2 after changing regions") && !adv.Detail.Contains("56") && !adv.Detail.Contains("Madrid"), adv?.Head ?? "");
        var low = MaxPing.Advice(none, 40);
        check("Ping via: sem tabela e abaixo da permitida mais lenta continua a ser aviso",
            low is { Alert: true } && low.Head == "CS2's Max Acceptable Matchmaking Ping is 40, so it won't use London. Set it to 53.", low?.Head ?? "");
        var diag = Diagnosis.MaxPingLine(none, 150, 1);
        check("Ping via: no Network test, sem saber o de cima, a linha não diz que o ping máximo está certo",
            diag.Level == DiagLevel.Skipped && diag.Detail == adv!.Head, $"{diag.Level} {diag.Detail}");

        // Tabela de antes do bloqueio: Madrid estava direta
        var old = MaxPing.ReadTable(new[] { "Measured RTT to 3 POPs.  mm_dedicated_search_maxping=150", "  mad: 35ms via direct route", "  lhr: 53ms via direct route", "  ams: 60ms via lhr (front=53ms, back=7ms)" });
        var oldRows = new[] { R("London", true, 53, "lhr"), R("Madrid", false, 56, "mad"), R("Amsterdam", false, 70, "ams") };
        var oldRange = MaxPing.Range(oldRows, old);
        check("Ping via: uma tabela de antes do bloqueio (Madrid direta) não dá número a Madrid; Amsterdão por Londres conta (60)",
            Try(() => MaxPing.Reach(oldRows[1], oldRows, old!) == -1) && oldRange is { NearestOff: "Amsterdam", NearestOffMs: 60, Unsure: true },
            $"{oldRange?.NearestOff} {oldRange?.NearestOffMs} {oldRange?.Unsure}");
        check("Ping via: com uma parte por saber, o texto aberto diz para reiniciar o CS2",
            MaxPing.Advice(oldRange, 55)?.Detail.Contains("restart CS2 so the range counts them too") == true, "");

        // Uma região que o CS2 não alcança (fora da tabela) não põe teto
        var far = new[] { R("Frankfurt", true, 69, "fra", "dfra"), R("Dubai", false, 140, "dxb") };
        check("Ping via: uma região desligada fora da tabela do CS2 não se alcança e não limita o ping máximo",
            Try(() => MaxPing.Reach(far[1], far, table!) == MaxPing.Unreachable) && MaxPing.Range(far, table) is { HasTop: false, Unsure: false }
            && MaxPing.Advice(MaxPing.Range(far, table), null)?.Head == "In CS2, set Max Acceptable Matchmaking Ping to 69 or more.", "");

        // ---------------- 2. O ping máximo que o CS2 tem agora
        const string machine65 = "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"mm_dedicated_search_maxping\"\t\t\"65\"\n\t}\n}";
        const string userNoLine = "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"cl_buymenu_ct_nextround_high\"\t\t\"5000\"\n\t}\n}";
        check("Ping máximo gravado: lê o cs2_machine_convars, onde o CS2 o guarda (65), e não o 150 por omissão do user_convars",
            MaxPing.ReadSaved(machine65, userNoLine) == 65 && MaxPing.ReadConvars(userNoLine) == 150, "");
        check("Ping máximo gravado: sem a linha no machine, a do user; sem nenhuma, 150; sem ficheiros, nada",
            MaxPing.ReadSaved(userNoLine, "\t\t\"mm_dedicated_search_maxping\"\t\t\"35\"\n") == 35 && MaxPing.ReadSaved(null!, userNoLine) == 150
            && MaxPing.ReadSaved(null!, null!) == null, "");
        check("Ping máximo da tabela: guarda a hora da própria linha (12/07 16:01:46)",
            table?.MaxPing == 65 && table.At is { Month: 12, Day: 7, Hour: 16, Minute: 1, Second: 46 }, $"{table?.At}");
        var newYear = new DateTime(2027, 1, 1, 0, 5, 0);
        check("Ping máximo da tabela: uma linha de 31 dez. lida a 1 jan. é do ano anterior; sem hora, nada",
            MaxPing.LineTime("12/31 23:59:00 Measured RTT to 3 POPs.", newYear) == new DateTime(2026, 12, 31, 23, 59, 0)
            && MaxPing.LineTime("Measured RTT to 3 POPs.", newYear) == null && MaxPing.LineTime("13/40 99:00:00 x", newYear) == null, "");
        var saved = new DateTime(2026, 12, 7, 16, 1, 53);
        var tableAt = new DateTime(2026, 12, 7, 16, 1, 46);
        check("Ping máximo agora: o caso da prova (65 gravado às 16:01:53, tabela com 65 às 16:01:46) dá 65",
            MaxPing.Current(MaxPing.ReadSaved(machine65, userNoLine), saved, 65, tableAt) == 65, "");
        check("Ping máximo agora: mudado no jogo depois de gravado, a tabela mais nova ganha pela hora da linha",
            MaxPing.Current(150, tableAt.AddMinutes(-30), 65, tableAt) == 65 && MaxPing.Current(65, saved, 150, tableAt) == 65, "");

        // ---------------- A página
        var page = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Regions.cs"));
        check("Ping máximo agora: a Regions lê o machine_convars e conta a tabela pela hora da linha",
            page.Contains("MaxPing.ReadSaved(set.Get(CfgPart.Machine), set.Get(CfgPart.Convars))") && page.Contains("logAt = table?.At ?? File.GetLastWriteTime(log);"), "");
    }
}
