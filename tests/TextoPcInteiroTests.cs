#nullable enable
using SRT;
using SRT.Core;

// Whole PC com o IP do telemóvel por verificar: o que o Status e a linha de "What goes through the phone" dizem em cada estado, em inglês e
// alemão. Dizia que tudo saía pelo telemóvel com o PC na rede de casa.
static class TextoPcInteiroTests
{
    static readonly Adapter Phone = new() { Index = 9971, Name = "Phone test", Id = "{phone-texto-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.10", Gateway = "192.0.2.1" };
    static readonly Adapter Home = new() { Index = 9972, Name = "Home test", Id = "{home-texto-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
    static readonly Adapter Vpn = new() { Index = 9973, Name = "VPN test", Id = "{vpn-texto-test}", Up = true, IsVpn = true, LocalIp = "192.0.2.90", Gateway = "192.0.2.89" };

    static GuardReport Rep(bool home = true, Adapter? pc = null, bool kill = true, string mode = "all", string[]? games = null, Adapter? egress = null, bool held = false, bool vpn = false)
    {
        pc ??= held || !home || egress != null ? Phone : Home;
        return new()
        {
            Adapters = new[] { Phone, home ? Home : null, vpn ? Vpn : null }.OfType<Adapter>().ToList(), Candidate = Phone, Egress = egress, Distrust = egress == null ? Distrust.Unchecked : Distrust.None,
            EffectiveMode = mode, KillSwitchOk = kill, HasHome = home, WholePcHeld = held, GamesLocked = games ?? Array.Empty<string>(), PcDefaultIndex = pc.Index, PcDefaultName = pc.Name ?? "—",
        };
    }

    static T In<T>(string lang, Func<T> f)
    {
        var before = Loc.Lang;
        try { Loc.Init(lang); return f(); }
        finally { Loc.Init(before); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        Offline(check);
        AtHome(check);
        Untouched(check);
        Route(check);
        await Locks(check);
    }

    // Depois de um Update, à espera e com o telemóvel sem responder: o PC inteiro está sem rede, e só aí se dizem os 2 minutos
    static void Offline(Action<string, bool, string> check)
    {
        void Is(string name, GuardReport rep, string en, string de)
        {
            var (t, s) = In("en", () => MainWindow.UncheckedStatus(rep, noAnswer: true, 2, cs2Locked: true));
            check("Texto do PC inteiro: " + name, t == "The phone has no internet" && s == en, t + " | " + s);
            (t, s) = In("de", () => MainWindow.UncheckedStatus(rep, noAnswer: true, 2, cs2Locked: true));
            check("Texto do PC inteiro (de): " + name, t == "Das Handy hat kein Internet" && s == de, t + " | " + s);
        }
        Is("à espera depois de um Update, sem internet no telemóvel, diz que o PC inteiro está sem rede e até quando", Rep(held: true),
            "The whole PC is offline until the phone has internet. Turn on its mobile data. After 2 minutes, the rest of the PC goes back to your home network.",
            "Der ganze PC ist offline, bis das Handy Internet hat. Schalte die mobilen Daten des Handys ein. Nach 2 Minuten geht der Rest des PCs zurück in dein Heimnetz.");
        Is("o mesmo sem rede de casa: não promete voltar a ela", Rep(held: true, home: false),
            "The whole PC is offline until the phone has internet. Turn on its mobile data.",
            "Der ganze PC ist offline, bis das Handy Internet hat. Schalte die mobilen Daten des Handys ein.");
        Is("o mesmo com uma VPN ligada: passados os 2 minutos o PC pode sair por ela, e não promete a rede de casa", Rep(held: true, vpn: true),
            "The whole PC is offline until the phone has internet. Turn on its mobile data.",
            "Der ganze PC ist offline, bis das Handy Internet hat. Schalte die mobilen Daten des Handys ein.");
        check("Texto do PC inteiro: os 2 minutos da frase são os da espera", Guard.HoldAfterUpdate == TimeSpan.FromMinutes(2), Guard.HoldAfterUpdate.ToString());
        foreach (var held in new[] { false, true })
            foreach (var home in new[] { false, true })
                foreach (var noAnswer in new[] { false, true })
                {
                    var s = In("en", () => MainWindow.UncheckedStatus(Rep(held: held, home: home), noAnswer, 2, true)).Sub;
                    check($"Texto do PC inteiro: os 2 minutos só se dizem à espera, com rede de casa e sem resposta ({held}, {home}, {noAnswer})", s.Contains("2 minutes") == (held && home && noAnswer), s);
                }
        var line = In("en", () => MainWindow.PcRouteLine(Rep(held: true), always: true));
        check("Linha do PC inteiro: à espera depois de um Update, tudo sai pelo telemóvel", line == "Everything, including Steam, goes out through the phone.", line);
        var first = In("en", () => MainWindow.UncheckedStatus(Rep(held: true), noAnswer: false, 2, true));
        check("Texto de antes: os primeiros segundos depois de um Update", first == In("en", () => MainWindow.UncheckedHero(false, "Servers and CS2")), first.Sub);
    }

    // O resto do PC está em casa, e só fica bloqueado o que tem regra
    static void AtHome(Action<string, bool, string> check)
    {
        // Sem resposta do telemóvel há 30 s a frase acaba a dizer o que fazer; enquanto só se verifica o IP, acaba na verificação
        const string check1 = "until the phone's IP is checked.", check1De = "bis die IP des Handys geprüft ist.";
        const string todo = "until the phone has internet. Turn on its mobile data.", todoDe = "bis das Handy Internet hat. Schalte die mobilen Daten des Handys ein.";
        void Is(string name, GuardReport rep, int servers, bool cs2Locked, string en, string de)
        {
            foreach (var noAnswer in new[] { false, true })
            {
                var s = In("en", () => MainWindow.UncheckedStatus(rep, noAnswer, servers, cs2Locked)).Sub;
                check($"Texto do PC em casa: {name}" + (noAnswer ? ", sem resposta" : ""), s == en + (noAnswer ? todo : check1), s);
                s = In("de", () => MainWindow.UncheckedStatus(rep, noAnswer, servers, cs2Locked)).Sub;
                check($"Texto do PC em casa (de): {name}" + (noAnswer ? ", sem resposta" : ""), s == de + (noAnswer ? todoDe : check1De), s);
            }
        }
        const string rest = "The rest of the PC is on your home network ", restDe = "Der Rest des PCs ist in deinem Heimnetz, ";
        Is("servidores e CS2 com trava", Rep(), 2, true, "CS2 and your servers stay blocked. " + rest, "CS2 und deine Server bleiben gesperrt. " + restDe);
        Is("com o Dota 2 e o Deadlock também com trava, pelo nome", Rep(games: new[] { "Dota 2", "Deadlock" }), 2, true,
            "CS2, Dota 2, Deadlock and your servers stay blocked. " + rest, "CS2, Dota 2, Deadlock und deine Server bleiben gesperrt. " + restDe);
        Is("sem a trava do CS2, o CS2 está em casa", Rep(), 2, false, "Your servers stay blocked. CS2 and the rest of the PC are on your home network ",
            "Deine Server bleiben gesperrt. CS2 und der Rest des PCs sind in deinem Heimnetz, ");
        Is("sem servidores na lista, com trava", Rep(), 0, true, "CS2 can't go online yet. " + rest, "Für CS2 ist die Verbindung noch gesperrt. " + restDe);
        Is("sem servidores na lista, com os três jogos com trava", Rep(games: new[] { "Dota 2", "Deadlock" }), 0, true,
            "CS2, Dota 2, Deadlock can't go online yet. " + rest, "Für CS2, Dota 2, Deadlock ist die Verbindung noch gesperrt. " + restDe);
        Is("sem servidores e sem trava, nada se diz bloqueado", Rep(), 0, false, "CS2 and the rest of the PC are on your home network ", "CS2 und der Rest des PCs sind in deinem Heimnetz, ");
        check("Texto do PC em casa: uma medição que responde, também com o IP de casa, nunca conta como sem resposta",
            MainWindow.NoAnswerSince("198.51.100.20", "k", DateTime.Now.AddMinutes(-5), DateTime.Now) == null && MainWindow.NoAnswerSince(null, "k", null, DateTime.Now) != null, "");
        var bad = In("en", () => MainWindow.UncheckedStatus(Rep(kill: false), false, 2, true)).Sub;
        check("Texto do PC em casa: com o bloqueio por confirmar não diz que os servidores estão bloqueados", bad.Contains("isn't confirmed") && !bad.Contains("stay blocked"), bad);
    }

    // Os estados em que as frases novas não seriam verdade ficam como estavam
    static void Untouched(Action<string, bool, string> check)
    {
        void Same(string name, GuardReport rep, bool noAnswer)
        {
            var now = In("en", () => MainWindow.UncheckedStatus(rep, noAnswer, 2, true));
            var was = In("en", () => MainWindow.UncheckedHero(noAnswer, "Servers and CS2"));
            check("Texto de antes: " + name, now == was, now.Sub);
        }
        Same("Game only", Rep(mode: "servers"), true);
        Same("só o telemóvel, sem rede de casa", Rep(home: false), true);
        Same("o resto do PC por uma VPN", Rep(pc: Vpn, vpn: true), true);
        Same("sem ligação nenhuma", Rep(pc: new Adapter { Index = -1 }), true);
    }

    static void Route(Action<string, bool, string> check)
    {
        string Line(GuardReport rep, bool always = true, string lang = "en") => In(lang, () => MainWindow.PcRouteLine(rep, always));
        const string all = "Everything, including Steam, goes out through the phone.";
        check("Linha do PC inteiro: com o telemóvel por verificar e o PC em casa, diz a rede de casa", Line(Rep()) == "Home network: Home test" && Line(Rep(), always: false) == "Home network: Home test", Line(Rep()));
        check("Linha do PC inteiro (de): o mesmo", Line(Rep(), lang: "de") == "Heimnetz: Home test", Line(Rep(), lang: "de"));
        check("Linha do PC inteiro: com o telemóvel de confiança tudo sai por ele",
            Line(Rep(egress: Phone)) == all && Line(Rep(egress: Phone), always: false) == "While CS2 is open, the whole PC goes out through the phone.", Line(Rep(egress: Phone)));
        check("Linha do PC inteiro: só com o telemóvel, o Windows manda tudo por ele e a linha di-lo", Line(Rep(home: false)).Contains("Phone test"), Line(Rep(home: false)));
    }

    // Quem fica mesmo com trava, dito pelo Guard: é daqui que a frase tira os nomes
    static async Task Locks(Action<string, bool, string> check)
    {
        async Task<string> Locked(bool lockCs2, bool phoneSeen, bool installed, string mode = "all", bool steam = true)
        {
            var pc = installed ? new Correcoes123OutrosJogosTests.Pc() : new Correcoes123OutrosJogosTests.Pc(_ => null);
            try
            {
                (pc.S.LockCs2, pc.S.PhoneSeen, pc.S.Mode, pc.S.SteamOnEgress) = (lockCs2, phoneSeen, mode, steam);
                return string.Join(", ", (await pc.G.Sync(pc.S, new SyncRequest(new[] { "203.0.113.5" }))).GamesLocked);
            }
            finally { pc.Drop(); }
        }
        var both = await Locked(true, true, true);
        check("Trava, Whole PC por verificar: o Dota 2 e o Deadlock instalados ficam bloqueados", both == "Dota 2, Deadlock", both);
        check("Trava, Whole PC por verificar: com a Steam fora do telemóvel também", await Locked(true, true, true, steam: false) == "Dota 2, Deadlock", "");
        check("Trava: com CS2 only through the phone desligado, nenhum", await Locked(false, true, true) == "", "");
        check("Trava: sem nunca ter visto um telemóvel, nenhum", await Locked(true, false, true) == "", "");
        check("Trava: sem os jogos instalados, nenhum", await Locked(true, true, false) == "", "");
        check("Trava, Game only com a Steam em casa: nenhum", await Locked(true, true, true, "servers", steam: false) == "", "");
    }
}
