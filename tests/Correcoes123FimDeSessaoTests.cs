#nullable enable
using SRT;
using SRT.Core;
using Gravador = Correcoes123RedeTests.Gravador;

// 1.2.3, rede: o Windows a desligar ou a reiniciar com o CS2 aberto. O Windows fecha o CS2 também, por isso o kill switch e o cadeado do
// CS2 passam a bloquear de qualquer ligação (como com o CS2 fechado), com Keep e com Turn off protection when closing: o encerramento
// ainda pode ser cancelado, e o kill switch nunca sai com o CS2 a correr. O fecho normal com Keep e o CS2 aberto não muda: a partida
// ainda corre. Pelo comportamento, com o broker que grava do Correcoes123RedeTests.
static class Correcoes123FimDeSessaoTests
{
    static bool Closes(string c) => c.StartsWith("block-all ", StringComparison.Ordinal);

    public static async Task Run(Action<string, bool, string> check)
    {
        var file = Correcoes123RedeTests.OwnedFile();
        try
        {
            // Keep (sem Turn off when closing) e o CS2 aberto
            var rec = new Gravador();
            var ok = new Guard(file, net: rec, routes: Correcoes123RedeTests.NoRoutes).SessionEnding(cleanAll: false, cs2Running: true, TimeSpan.FromSeconds(2));
            var calls = rec.Seen();
            var closed = calls.Where(Closes).Select(c => c[10..]).ToHashSet();
            var firstRemove = calls.FindIndex(c => c.StartsWith("remove ", StringComparison.Ordinal));
            check("Fim de sessão com Keep e o CS2 aberto: o kill switch e o cadeado do CS2 passam a bloquear de qualquer ligação, antes de tirar as do PC inteiro",
                ok && closed.SetEquals(new[] { Firewall.RuleName, Firewall.Cs2RuleName }.Concat(Firewall.GameLockNames)) && firstRemove > calls.FindLastIndex(Closes)
                && Firewall.WholePcRules.All(n => calls.Contains("remove " + n)), string.Join(" | ", calls));

            // Turn off protection when closing e o CS2 aberto: o encerramento ainda pode ser cancelado, por isso o kill switch nunca sai com o
            // CS2 a correr; fecha-se a todas as origens como com Keep
            var all = MainWindow.CleanAtSessionEnd(cleanupOnExit: true, protOn: true, cs2Running: true);
            var rec2 = new Gravador();
            new Guard(file, net: rec2, routes: Correcoes123RedeTests.NoRoutes).SessionEnding(all, cs2Running: true, TimeSpan.FromSeconds(2));
            var calls2 = rec2.Seen();
            check("Fim de sessão com Turn off when closing e o CS2 aberto: o kill switch e o cadeado do CS2 ficam e passam a bloquear de qualquer ligação",
                !all && calls2.Where(Closes).Select(c => c[10..]).ToHashSet().SetEquals(new[] { Firewall.RuleName, Firewall.Cs2RuleName }.Concat(Firewall.GameLockNames))
                && !calls2.Contains("remove " + Firewall.RuleName) && !calls2.Contains("remove " + Firewall.Cs2RuleName), string.Join(" | ", calls2));

            // Com o CS2 fechado fica como estava: Turn off when closing tira tudo
            var rec4 = new Gravador();
            new Guard(file, net: rec4, routes: Correcoes123RedeTests.NoRoutes)
                .SessionEnding(MainWindow.CleanAtSessionEnd(true, true, cs2Running: false), cs2Running: false, TimeSpan.FromSeconds(2));
            check("Fim de sessão com Turn off when closing e o CS2 fechado: sai a proteção toda, como antes",
                Firewall.RulesToRemove(keepRegions: true).All(n => rec4.Seen().Contains("remove " + n)) && !rec4.Seen().Any(Closes), string.Join(" | ", rec4.Seen()));

            // O fecho normal com Keep e o CS2 aberto fica como estava: a partida corre pelo telemóvel
            var rec3 = new Gravador();
            foreach (var n in Firewall.WholePcRules.Append(Firewall.RuleName).Append(Firewall.Cs2RuleName)) rec3.Rules.Add(n);
            var g = new Guard(file, routes: Correcoes123RedeTests.NoRoutes, net: rec3, firewall: rec3.View, scan: () => new List<Adapter>());
            await g.KeepOnClose(cs2Running: true);
            check("Fechar com Keep e o CS2 aberto (sem o Windows a desligar): o kill switch e o cadeado ficam como estão",
                // os cadeados do Dota 2 e do Deadlock, fechados, passam a bloquear tudo (1.2.3); o kill switch e o do CS2 não
                !rec3.Seen().Contains("block-all " + Firewall.RuleName) && !rec3.Seen().Contains("block-all " + Firewall.Cs2RuleName) && Firewall.WholePcRules.All(n => rec3.Seen().Contains("remove " + n)), string.Join(" | ", rec3.Seen()));
        }
        finally { Correcoes123RedeTests.Drop(file); }
    }
}
