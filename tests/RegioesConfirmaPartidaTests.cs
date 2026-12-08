#nullable enable
using System.IO;
using SRT.Core;

// A Regions bloqueia relays, mas a prova de que a partida ficou nas regiões escolhidas está no console do CS2: a linha
// "Selecting mad#73 (ip:porta) as primary. (Ping = 35 = 35+0+0 (front+interior+remote)" diz o relay e quanto falta dele ao servidor.
// Com 0 atrás, o servidor está no próprio relay; com mais, a tabela de ping do CS2 diz que pop fica a essa distância por esse relay
// (Estocolmo por Madrid, "Ping = 64 = 16+48"). O Log diz sempre onde ficou a partida; com regiões desligadas, uma partida numa delas,
// ou um relay bloqueado que o CS2 alcançou (a regra não pega), também aparece no ecrã.
static class RegioesConfirmaPartidaTests
{
    static RegionInfo R(string id, string city, string code, params string[] ips) =>
        new(id, city, null, "X", "Europe", new[] { code }, ips);

    static readonly RegionInfo[] Lista =
    {
        R("madrid-spain", "Madrid", "mad", "203.0.113.39", "203.0.113.40"),
        R("stockholm-sweden", "Stockholm", "sto", "198.51.100.10"),
        R("frankfurt-germany", "Frankfurt", "fra", "198.51.100.20"),
        R("vienna-austria", "Vienna", "vie", "198.51.100.30"),
    };

    static Cs2PingTable? Tabela() => MaxPing.ReadTable(new[]
    {
        "12/07 14:36:30 Measured RTT to 35 POPs.  mm_dedicated_search_maxping=150",
        "12/07 14:36:30   mad: 16ms via direct route",
        "12/07 14:36:30   fra: 41ms via mad (front=16ms, back=25ms)",
        "12/07 14:36:30   vie: 43ms via mad (front=16ms, back=27ms)",
        "12/07 14:36:30   sto: 64ms via mad (front=16ms, back=48ms)",
    });

    const string Real = "12/07 14:36:36 [SteamNetSockets] [#831706730 SDR server steamid:90299078791474178 vport 0] Selecting mad#73 (203.0.113.39:27041) as primary.  (Ping = 35 = 35+0+0 (front+interior+remote).  Rank=1 Score=38)";
    const string Longe = "12/07 14:50:02 [SteamNetSockets] [#5550001 SDR server steamid:90299078791474178 vport 0 'server'] Selecting mad#12 (203.0.113.40:27041) as primary.  (Ping = 64 = 16+48 (front+back).  Rank=1 Score=70)";

    static bool Try(Func<bool> f) { try { return f(); } catch { return false; } }

    public static void Run(Action<string, bool, string> check)
    {
        var p = MatchRegion.Primary(Real);
        check("Confirma partida: lê o relay que o CS2 escolheu, o seu IP e as pernas do ping (três partes)",
            p is { Connection: "831706730", Pop: "mad", RelayIp: "203.0.113.39", Ping: 35, Front: 35, Back: 0 }, p?.ToString() ?? "null");
        var l = MatchRegion.Primary(Longe);
        check("Confirma partida: duas partes (front+back) e o nome 'server' na ligação também contam",
            l is { Connection: "5550001", Pop: "mad", Front: 16, Back: 48 }, l?.ToString() ?? "null");
        check("Confirma partida: outras linhas do SDR não contam (Requesting session, connected, ping location)",
            MatchRegion.Primary("[SteamNetSockets] [#1 SDR server steamid:9 vport 0] Requesting session from mad#73 (203.0.113.39:27041).  Ping = 35 = 35+0 (front+back).  Rank=1 Score=51") == null
            && MatchRegion.Primary("[SteamNetSockets] [#1 SDR server steamid:9 vport 0] connected") == null
            && MatchRegion.Primary("SDR ping location: mad=35+3,par=/54+3") == null && MatchRegion.Primary(null!) == null, "");

        // Só Madrid ligada: servidor no próprio relay
        var soMadrid = new[] { "stockholm-sweden", "frankfurt-germany", "vienna-austria" };
        var aqui = MatchRegion.Place(p!, Tabela(), Lista, soMadrid);
        check("Confirma partida: 0 ms atrás do relay é o pop do relay, numa região ligada",
            aqui.InOff == false && !aqui.RelayOff && aqui.Cities.SequenceEqual(new[] { "Madrid" }), string.Join(",", aqui.Cities) + " " + aqui.InOff);
        check("Confirma partida: partida na região escolhida não diz nada no ecrã e o Log diz que é uma região ligada",
            MatchRegion.Notice(aqui, true) == null && MatchRegion.LogLine(p!, aqui, true).Contains("Madrid") && MatchRegion.LogLine(p!, aqui, true).Contains("A region you left on"),
            MatchRegion.LogLine(p!, aqui, true));

        // Estocolmo por Madrid: o caso que a regra sozinha não evita
        var sto = MatchRegion.Place(l!, Tabela(), Lista, soMadrid);
        check("Confirma partida: 48 ms atrás do relay de Madrid é Estocolmo pela tabela do CS2, e está desligada",
            sto.InOff == true && !sto.RelayOff && sto.Cities.SequenceEqual(new[] { "Stockholm" }) && sto.RelayCity == "Madrid",
            string.Join(",", sto.Cities) + " " + sto.InOff);
        var aviso = MatchRegion.Notice(sto, true, 52);
        check("Confirma partida: partida numa região bloqueada avisa com a cidade e o número do ping máximo, para a próxima fila",
            aviso == "This match is in Stockholm, a region you blocked. Before your next queue, set Max Acceptable Matchmaking Ping to 52 in CS2.", aviso ?? "null");
        var semNumero = MatchRegion.Notice(sto, true);
        check("Confirma partida: sem número conhecido manda à página Regions, nunca a sair da partida",
            semNumero != null && semNumero.Contains("Stockholm") && semNumero.Contains("Regions") && !semNumero.Contains("queue again") && !semNumero.Contains("turned off"), semNumero ?? "null");
        check("Confirma partida: o Log dessa partida é um aviso que diz para baixar o ping máximo",
            MatchRegion.LogLine(l!, sto, true).Contains("That region is off"), MatchRegion.LogLine(l!, sto, true));

        // Sem tabela (CS2 sem -condebug há mais de 12 h, ou outra ligação): não se adivinha
        var semTabela = MatchRegion.Place(l!, null, Lista, soMadrid);
        check("Confirma partida: sem a tabela do CS2 e com ms atrás do relay, não se sabe e não se avisa",
            semTabela.InOff == null && MatchRegion.Notice(semTabela, true) == null && MatchRegion.LogLine(l!, semTabela, true).Contains("can't be told"),
            MatchRegion.LogLine(l!, semTabela, true));

        // Duas pops à mesma distância, uma ligada e outra não: não se sabe
        var duas = MatchRegion.Place(l! with { Back = 26 }, Tabela(), Lista, new[] { "frankfurt-germany", "stockholm-sweden" });
        check("Confirma partida: pernas que servem a uma região ligada e a uma desligada não decidem",
            duas.InOff == null && duas.Cities.Count == 2 && MatchRegion.Notice(duas, true) == null, string.Join(",", duas.Cities) + " " + duas.InOff);

        // O relay usado é de uma região bloqueada: a regra da Firewall não está a parar o cs2.exe
        var furou = MatchRegion.Place(p!, Tabela(), Lista, new[] { "madrid-spain", "stockholm-sweden" });
        var furouAviso = MatchRegion.Notice(furou, true);
        check("Confirma partida: um relay de uma região desligada quer dizer que a regra não pega, e diz-se no ecrã",
            furou.RelayOff && furouAviso == "CS2 reached Madrid, a region you blocked: the block isn't working. Open Regions to see why."
            && MatchRegion.LogLine(p!, furou, true).Contains("isn't stopping cs2.exe"), furouAviso ?? "null");

        // Nada desligado: só a linha do Log, sem juízo
        var livre = MatchRegion.Place(l!, Tabela(), Lista, Array.Empty<string>());
        check("Confirma partida: sem regiões desligadas, o Log diz onde ficou e o ecrã nada",
            MatchRegion.Notice(livre, false) == null && MatchRegion.LogLine(l!, livre, false).EndsWith("behind it)."), MatchRegion.LogLine(l!, livre, false));

        // Ligado ao console: cada linha do console.log passa por aqui
        var kick = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Kick.cs"));
        var regions = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Regions.cs"));
        check("Confirma partida: o leitor do console do CS2 passa cada linha ao confirmador, uma vez por ligação",
            kick.Contains("MatchRegion.Primary(line) is SdrPrimary route) CheckMatchRegion(route)") && regions.Contains("_matchPlaced.Add(route.Connection)"), "");
        check("Confirma partida: o confirmador usa a última tabela do console.log, não a cópia de 10 s da página",
            Try(() => regions.Contains("table = MaxPing.ReadTableFile(log, DateTime.Now, TimeSpan.FromHours(12))")), "");
    }
}
