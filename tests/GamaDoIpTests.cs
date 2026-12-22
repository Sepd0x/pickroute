using SRT;
using SRT.Core;

// "Keep changing until the IP is in a new range": o IP novo comparava-se com os últimos 30 IPs. Uma operadora com três gamas já as
// tinha todas nessa lista, e cada Change IP gastava as tentativas todas para acabar em "Same range". Agora conta a gama de antes da
// troca e as gamas onde houve um ban (IpRangeRule), que são as que um servidor ainda pode recusar.
static class GamaDoIpTests
{
    const string Antes = "203.0.113.10";
    // Três gamas, como uma operadora pequena, e 12 IPs já usados nelas
    static readonly string[] Vistos = Enumerable.Range(1, 4).SelectMany(i => new[] { $"203.0.113.{i}", $"198.51.100.{i}", $"192.0.2.{i}" }).ToArray();

    static async Task<(IpChangeRun.Result R, int Ciclos)> Corre(string[] ips, string[] vistos, string[] bans)
    {
        var fila = new Queue<string>(ips);
        var ciclos = 0;
        var r = await IpChangeRun.Run(new(Adb.Method.MobileData, 3, 0, false, Antes, vistos, true, false, Banned: bans), new IpChangeRun.Ops
        {
            Cycle = (m, _) => { ciclos++; return Task.FromResult(((string)null, m)); },
            WaitIp = (_, _) => Task.FromResult(fila.Count > 0 ? fila.Dequeue() : null),
            Tether = (_, _) => Task.FromResult(true),
            Measure = (_, _, _, _) => Task.FromResult<LinkQuality>(null),
        }, CancellationToken.None);
        return (r, ciclos);
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        var (r, n) = await Corre(["198.51.100.77", "192.0.2.77", "198.51.100.78"], Vistos, []);
        check("Gama: um IP de outra gama já usada antes, sem ban, serve à primeira", n == 1 && r.Got == "198.51.100.77", $"{n} {r.Got}");
        (r, n) = await Corre(["203.0.113.77", "192.0.2.77"], Vistos, []);
        check("Gama: a gama de antes da troca continua a tentar outra vez", n == 2 && r.Got == "192.0.2.77", $"{n} {r.Got}");
        (r, n) = await Corre(["198.51.100.77", "192.0.2.77"], Vistos, ["198.51.100.3"]);
        check("Gama: uma gama com um ban tenta outra vez e fica com a que não tem", n == 2 && r.Got == "192.0.2.77", $"{n} {r.Got}");
        (r, n) = await Corre(["198.51.100.77", "192.0.2.77"], Vistos, ["198.51.100.3", "192.0.2.4"]);
        check("Gama: com um ban em todas as outras gamas da operadora, para à primeira em vez de gastar as tentativas", n == 1 && r.Got == "198.51.100.77", $"{n} {r.Got}");
        (r, n) = await Corre(["198.51.100.77", "192.0.2.77"], ["203.0.113.1", "198.51.100.3"], ["198.51.100.3"]);
        check("Gama: com poucos IPs vistos ainda pode vir uma gama nova, e continua a tentar", n == 2 && r.Got == "192.0.2.77", $"{n} {r.Got}");

        // Os bans que contam
        var t = new DateTime(2030, 1, 10, 20, 0, 0);
        var historia = new[] { new IpHistoryEntry { Time = t, Ip = "192.0.2.9" }, new IpHistoryEntry { Time = t.AddHours(-5), Ip = "198.51.100.9" } };
        var ips = IpRangeRule.BannedIps([new ServerBan { At = t.AddHours(-9), Ip = "203.0.113.9" }, new ServerBan { At = t.AddHours(-1) }, new ServerBan { At = t.AddDays(-9) },
            new ServerBan { At = t.AddHours(1), Until = new DateTime(2001, 1, 1) }], historia);
        check("Gama: um ban conta com o IP que o servidor viu; marcado à mão, com o IP que o telemóvel tinha nessa hora; um que acabou não conta",
            ips.SequenceEqual(["203.0.113.9", "198.51.100.9"]), string.Join(" ", ips));

        // O que se diz no fim
        string Nota(string ip, string[] bans, out bool aviso) => MainWindow.RangeNote(ip, Antes, IpRangeRule.Of(ip, Antes, bans, Vistos), true, out aviso);
        check("Gama: outra gama já usada diz-se nova, sem aviso", Nota("198.51.100.77", [], out var a1) == "New range (198.51.x.x)." && !a1, "");
        check("Gama: a mesma de antes diz de que IP, com aviso", Nota("203.0.113.77", [], out var a2).StartsWith("Same range (203.0.x.x) as 203.0.113.10.", StringComparison.Ordinal) && a2, "");
        var ban = Nota("198.51.100.77", ["198.51.100.3"], out var a3);
        check("Gama: outra gama com um ban di-lo, com aviso", ban.Contains("banned on an IP in it") && a3, ban);
        const string texto = "Another range ({0}.x.x), but one of your accounts was banned on an IP in it. If a server refuses it, change again.";
        check("Gama: o texto novo está em todas as línguas", Loc.Codes.Where(c => c != "en").All(l => Loc.Load(l).ContainsKey(texto)), "");
    }
}
