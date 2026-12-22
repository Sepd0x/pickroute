using SRT;
using SRT.Core;

// O telemóvel a sair enquanto a proteção se desliga: o Windows já tirou a placa e o que a app lhe tinha posto, e a app dizia que não
// conseguiu tirar. O Guard corre com um broker e placas de mentira; nada mexe na rede deste PC.
static class TelemovelSaiuTests
{
    static readonly Adapter Casa = new() { Index = 9942, Name = "Home test", Id = "{home-saiu-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
    static readonly Adapter Telemovel = new() { Index = 9941, Name = "Phone test", Id = "{phone-saiu-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.40", Gateway = "192.0.2.33" };

    /// <summary>Turn off protection com o Save mobile data posto na placa do telemóvel, que o Windows recusa devolver.</summary>
    static async Task<(string Left, int MetricIf, List<string> Erros, HashSet<string> Regras)> Desliga(Func<bool, List<Adapter>> placas)
    {
        var pediu = false;
        var file = Correcoes123RedeTests.OwnedFile(Telemovel.Index);
        var rec = new Correcoes123RedeTests.Gravador { Metric = () => { pediu = true; return new ProcResult(1, "No matching MSFT_NetIPInterface objects found"); } };
        rec.Rules.Add(Firewall.RuleName);
        var erros = new List<string>();
        void Line(LogEntry e) { if (e.Level == LogLevel.Error) lock (erros) erros.Add(e.Text); }
        Log.Added += Line;
        try
        {
            var g = new Guard(file, routes: Correcoes123RedeTests.NoRoutes, net: rec, firewall: rec.View, scan: () => placas(pediu));
            var left = await g.RestoreAll(Array.Empty<string>(), keepRegions: true);
            return (left, g.Owned().MetricIf, erros, rec.Rules);
        }
        finally { Log.Added -= Line; Correcoes123RedeTests.Drop(file); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        var r = await Desliga(pediu => pediu ? new() { Casa } : new() { Telemovel, Casa });
        check("Desligar: o telemóvel sai a meio, acaba sem erro e sem nada por arrumar", r.Left == null && r.MetricIf == -1 && !r.Erros.Any(e => e.Contains("metric")), $"{r.Left} | {string.Join(" | ", r.Erros)}");
        check("Desligar: as regras da app saem na mesma", r.Regras.Count == 0, string.Join(" | ", r.Regras));
        r = await Desliga(_ => new() { Telemovel, Casa });
        check("Desligar: com a placa ainda lá, o que o Windows recusou continua a ser dito e fica marcado", r.Left?.Contains("the metric of adapter 9941") == true && r.MetricIf == 9941, r.Left);
        r = await Desliga(pediu => pediu ? new() : new() { Telemovel, Casa });
        check("Desligar: uma lista de placas vazia (não se conseguiu ler) não conta como o telemóvel ter saído", r.MetricIf == 9941, r.Left);
    }
}
