using System.IO;
using SRT;
using SRT.Core;

// A ligação fraca com o PC inteiro e o CS2 num sítio que a app não vê; e o aviso de proteção resolvido só com a regra do CS2 confirmada.
static class QuebraEProtecaoTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        LigacaoFraca(check);
        ProtecaoDeVolta(check);
    }

    // Ligação fraca: o PC inteiro passa a Game only só quando o CS2 está fechado, num servidor da lista, na Valve com a Steam pelo
    // telemóvel, ou no menu (como o GSI diz); onde a app não sabe onde o CS2 está, fica no PC inteiro
    static void LigacaoFraca(Action<string, bool, string> check)
    {
        const string Fora = "192.0.2.10:27015";
        check("Fraca: CS2 fechado, passa a Game only", MainWindow.KeepWholePcWhenWeak(false, null, false, false, true, false) == MainWindow.WeakKeep.Drop, "");
        check("Fraca: num servidor da lista, passa a Game only", MainWindow.KeepWholePcWhenWeak(true, Fora, true, false, true, false) == MainWindow.WeakKeep.Drop, "");
        check("Fraca: num servidor fora da lista, fica no PC inteiro", MainWindow.KeepWholePcWhenWeak(true, Fora, false, false, true, false) == MainWindow.WeakKeep.Outside, "");
        check("Fraca: numa partida que a consola não vê (sem console.log), fica no PC inteiro",
            MainWindow.KeepWholePcWhenWeak(true, null, false, false, true, gsiMenu: false) == MainWindow.WeakKeep.Unknown, "");
        check("Fraca: no menu, como o GSI diz, passa a Game only", MainWindow.KeepWholePcWhenWeak(true, null, false, false, true, gsiMenu: true) == MainWindow.WeakKeep.Drop, "");
        check("Fraca: na Valve com a Steam pelo telemóvel (os relays seguem por ele), passa a Game only",
            MainWindow.KeepWholePcWhenWeak(true, null, false, true, steamOnPhone: true, false) == MainWindow.WeakKeep.Drop, "");
        check("Fraca: na Valve com a Steam por casa, fica no PC inteiro",
            MainWindow.KeepWholePcWhenWeak(true, null, false, true, steamOnPhone: false, false) == MainWindow.WeakKeep.Outside, "");
        var q = Src("Views", "MainWindow.Quality.cs");
        var drop = q[q.IndexOf("bool TryDropWholePc(LinkQuality q)", StringComparison.Ordinal)..];
        check("Fraca: o TryDropWholePc decide pela regra antes de mudar o modo, com o menu do GSI e a Steam pelo telemóvel",
            drop.Contains("KeepWholePcWhenWeak(Steam.Cs2Running, _consoleServer, _servers.Any(x => x.Key == _consoleServer), _kicks.OnValve, _s.SteamOnEgress,")
            && drop.Contains("_match.Last is { InMenu: true }")
            && drop.IndexOf("case WeakKeep.Unknown:", StringComparison.Ordinal) < drop.IndexOf("_s.Mode = \"servers\";", StringComparison.Ordinal), "");
    }

    // O sino e o "Protection is back" esperam pela regra do CS2 quando o bloqueio do CS2 está ligado, como o painel
    static void ProtecaoDeVolta(Action<string, bool, string> check)
    {
        // Uma sequência de verificações: (ligação protegida, regra do CS2 por confirmar); devolve em que verificação resolve
        static List<int> Resolve(params (bool Prot, bool Cs2Waits)[] ticks)
        {
            var was = true; var waited = false; var o = new List<int>();
            for (var i = 0; i < ticks.Length; i++)
            {
                var (prot, cs2) = ticks[i];
                if (MainWindow.ResolvesProtection(was, prot, false, false, cs2, waited)) o.Add(i);
                waited = MainWindow.BackWaitsCs2(was, waited, prot, false, false, cs2);
                was = prot;
            }
            return o;
        }
        check("Volta: a ligação volta com a regra do CS2 confirmada, resolve logo", Resolve((false, false), (true, false), (true, false)).SequenceEqual(new[] { 1 }), "");
        check("Volta: a ligação volta com a regra do CS2 por confirmar, só resolve quando ela confirma",
            Resolve((false, false), (true, true), (true, true), (true, false), (true, false)).SequenceEqual(new[] { 3 }), string.Join(",", Resolve((false, false), (true, true), (true, true), (true, false))));
        check("Volta: cai outra vez antes da regra confirmar, a espera recomeça na volta seguinte",
            Resolve((false, false), (true, true), (false, false), (true, false)).SequenceEqual(new[] { 3 }), "");
        check("Volta: sem bloqueio do CS2 pedido (nada por confirmar), igual a antes",
            MainWindow.ResolvesProtection(false, true, false, false) && !MainWindow.ResolvesProtection(true, true, false, false), "");
        check("Volta: numa troca de IP a espera pela regra mantém-se; em No phone mode acaba",
            MainWindow.BackWaitsCs2(true, true, false, quiet: true, home: false, cs2Waits: true) && !MainWindow.BackWaitsCs2(true, true, true, false, home: true, cs2Waits: true), "");
        var p = Src("Views", "MainWindow.Protection.cs");
        check("Volta: o toast e o sino usam a regra com o bloqueio do CS2",
            p.Contains("var cs2WaitsNow = _s.LockCs2 && rep.Cs2LockOk == false;")
            && p.Contains("else if (ResolvesProtection(_wasProtected, protectedNow, quiet, home, cs2WaitsNow, _backWaitsCs2) && _lastEgressKey != null")
            && p.Contains("if (ResolvesProtection(_wasProtected, protectedNow, quiet, home, cs2WaitsNow, _backWaitsCs2))\n            try { ResolveToasts(NoticeKind.Protection); Notices.Resolve(NoticeKind.Protection); }")
            && p.IndexOf("_backWaitsCs2 = BackWaitsCs2(", StringComparison.Ordinal) < p.IndexOf("if (!quiet) _wasProtected = protectedNow;", StringComparison.Ordinal), "");
    }
}
