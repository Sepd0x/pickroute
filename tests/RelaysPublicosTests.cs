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
        Log.Again("regions-nonpublic");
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
    }

    static Exception Throws(Action a)
    {
        try { a(); return null; }
        catch (Exception ex) { return ex; }
    }
}
