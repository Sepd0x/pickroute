using System.IO;
using SRT.Core;

// Relays da lista da Valve (Regions.Parse): os endereços vão para a regra da Firewall e para os pings, e a lista vem de fora.
// Só ficam os que estão na internet; os de documentação (192.0.2.x, 198.51.100.x, 203.0.113.x) contam como públicos.
static class RelaysPublicosTests
{
    static string Lista(params string[] ips) =>
        "{\"response\":{\"revision\":7,\"pops\":{" + string.Join(",", ips.Select((ip, i) =>
            $"\"p{i}\":{{\"desc\":\"Pop {i}\",\"geo\":[8.6,50.1],\"relays\":[{{\"ipv4\":\"{ip}\",\"port_range\":[27015,27060]}}]}}")) + "}}}";

    public static void Run(Action<string, bool, string> check)
    {
        string[] publicos = { "192.0.2.10", "198.51.100.20", "203.0.113.30" };
        string[] maus =
        {
            "10.0.0.1", "172.16.5.4", "172.31.255.254", "192.168.1.1",   // privados
            "127.0.0.1", "169.254.10.10", "100.64.0.1", "100.127.255.254",   // loopback, link-local, CGNAT
            "224.0.0.251", "239.255.255.250", "255.255.255.255",   // multicast e broadcast
            "0.0.0.0", "0.1.2.3", "240.0.0.1", "198.18.0.1",   // "esta rede", reservados, testes de rede
        };
        var misturada = Lista(maus.Take(8).Concat(publicos.Take(2)).Concat(maus.Skip(8)).Concat(publicos.Skip(2)).ToArray());

        var lines = new List<string>();
        void Line(LogEntry e) { if (e.Text.StartsWith("The relay list has")) lines.Add(e.Text); }
        Log.Again(Regions.IgnoredLogKey(null));
        Log.Added += Line;
        try
        {
            var cfg = Regions.Parse(misturada, DateTime.Now);
            var ips = cfg.Pops.SelectMany(p => p.Relays).Select(r => r.Ip).ToList();
            check("Relays: só os públicos passam", ips.OrderBy(x => x).SequenceEqual(publicos.OrderBy(x => x)), string.Join(",", ips));
            check("Relays: a contagem dos ignorados bate", cfg.IgnoredRelays == maus.Length, cfg.IgnoredRelays.ToString());
            check("Relays: pops só com maus ficam de fora", cfg.Pops.Count == publicos.Length, cfg.Pops.Count.ToString());
            Regions.Parse(misturada, DateTime.Now);
            check("Relays: o Log diz uma vez quantos, sem os listar", lines.Count == 1 && lines[0].Contains(maus.Length.ToString()) && !maus.Any(m => lines[0].Contains(m)), string.Join(" | ", lines));
        }
        finally { Log.Added -= Line; }

        foreach (var m in maus)
            check($"Relays: {m} não é público", !PublicHosts.IsPublic(System.Net.IPAddress.Parse(m)), "");

        // Só maus: como uma lista sem relays (recusada), sem rebentar no Load
        var soMaus = Lista(maus);
        check("Relays: lista só com maus recusada como lista sem relays",
            Throws(() => Regions.Parse(soMaus, DateTime.Now)) is InvalidDataException && Throws(() => Regions.Parse(Lista(), DateTime.Now)) is InvalidDataException, "");
        var cache = Path.Combine(Path.GetTempPath(), $"pickroute-relays-{Guid.NewGuid():N}.json");
        try
        {
            var none = Regions.Load(cache, () => Task.FromResult(soMaus)).GetAwaiter().GetResult();
            check("Relays: só maus e sem cópia dá nada, sem rebentar", none == null && !File.Exists(cache), "");
            var good = Regions.Load(cache, () => Task.FromResult(misturada)).GetAwaiter().GetResult();
            var after = Regions.Load(cache, () => Task.FromResult(soMaus)).GetAwaiter().GetResult();
            check("Relays: só maus não estraga a cópia guardada", good is { FromCache: false } && after is { FromCache: true } && after.Pops.Count == publicos.Length, after?.Pops.Count.ToString() ?? "null");
        }
        finally { try { File.Delete(cache); } catch { } }

        Portas(check);
    }

    // port_range estragado: só esse relay fica de fora (conta como ignorado), a lista não rebenta
    static void Portas(Action<string, bool, string> check)
    {
        (string Ip, string Range)[] relays =
        {
            ("192.0.2.1", "[27015,27060]"), ("192.0.2.2", "[0,27060]"), ("192.0.2.3", "[27015,70000]"), ("192.0.2.4", "[27060,27015]"),
            ("192.0.2.5", "[\"27015\",\"27060\"]"), ("192.0.2.6", "[27015.5,27060]"), ("192.0.2.7", "[27015]"), ("192.0.2.8", "\"27015-27060\""),
            ("192.0.2.9", "[-1,27060]"), ("192.0.2.10", "[1,65535]"), ("192.0.2.11", "[27015,27015]"), ("192.0.2.12", "[null,27060]"),
        };
        string[] bons = { "192.0.2.1", "192.0.2.10", "192.0.2.11" };
        var json = "{\"revision\":3,\"pops\":{\"fra\":{\"desc\":\"Frankfurt (Germany)\",\"geo\":[8.6,50.1],\"relays\":["
            + string.Join(",", relays.Select(r => $"{{\"ipv4\":\"{r.Ip}\",\"port_range\":{r.Range}}}")) + "]}}}";
        SdrConfig cfg = null;
        Exception erro = null;
        try { cfg = Regions.Parse(json, DateTime.Now); } catch (Exception ex) { erro = ex; }
        var ips = cfg?.Pops.SelectMany(p => p.Relays).Select(r => r.Ip).ToList() ?? new List<string>();
        check("Relays: um port_range estragado não rebenta a lista", erro == null && cfg != null, erro?.Message ?? "");
        check("Relays: portas 0, 70000, ao contrário ou em texto ficam de fora; só os bons passam", ips.OrderBy(x => x).SequenceEqual(bons.OrderBy(x => x)), string.Join(",", ips));
        check("Relays: port_range estragado conta como ignorado", cfg?.IgnoredRelays == relays.Length - bons.Length, cfg?.IgnoredRelays.ToString() ?? "null");
        var r1 = cfg?.Pops.SelectMany(p => p.Relays).FirstOrDefault(r => r.Ip == "192.0.2.1");
        check("Relays: as portas boas ficam como vieram", r1 is { PortLo: 27015, PortHi: 27060 }, r1?.ToString() ?? "null");
        var semPortas = Regions.Parse("{\"pops\":{\"fra\":{\"desc\":\"Frankfurt (Germany)\",\"relays\":[{\"ipv4\":\"198.51.100.5\"}]}}}", DateTime.Now);
        check("Relays: um relay sem port_range continua a passar", semPortas.Pops.Count == 1 && semPortas.IgnoredRelays == 0, "");

        // O aviso do Log é um por jogo: o CS2 e o Dota 2 avisam cada um uma vez
        var dota = RegionGames.All.FirstOrDefault(g => g.AppId != RegionGames.Cs2.AppId);
        check("Relays: a chave do aviso leva o jogo", dota != null && Regions.IgnoredLogKey(null) == Regions.IgnoredLogKey(RegionGames.Cs2)
            && Regions.IgnoredLogKey(dota) != Regions.IgnoredLogKey(RegionGames.Cs2) && Regions.IgnoredLogKey(dota).Contains(dota.AppId.ToString()), "");
        var lines = new List<string>();
        void Line(LogEntry e) { if (e.Text.StartsWith("The relay list has")) lines.Add(e.Text); }
        Log.Again(Regions.IgnoredLogKey(null));
        if (dota != null) Log.Again(Regions.IgnoredLogKey(dota));
        Log.Added += Line;
        try
        {
            Regions.Parse(json, DateTime.Now);
            Regions.Parse(json, DateTime.Now);
            if (dota != null) { Regions.Parse(json, DateTime.Now, game: dota); Regions.Parse(json, DateTime.Now, game: dota); }
            check("Relays: cada jogo avisa uma vez", lines.Count == 2, string.Join(" | ", lines));
        }
        finally { Log.Added -= Line; }
    }

    static Exception Throws(Action a)
    {
        try { a(); return null; }
        catch (Exception ex) { return ex; }
    }
}
