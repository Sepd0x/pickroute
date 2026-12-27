#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 1.2.3, proteção: o Dota 2 e o Deadlock vão pelo telemóvel (Whole PC, ou o Steam pela ligação protegida, que leva os relays da Valve),
// mas só o cs2.exe tinha cadeado. Se o telemóvel caía, a partida seguia pela rede de casa, com o IP de casa. Agora cada um tem um
// cadeado como o do CS2 enquanto vai pelo telemóvel, e esse cadeado segue o do CS2 em tudo: ligar e desligar, No phone, fechar com
// Keep e com Turn off, o Windows a desligar, um crash, Undo system changes e --restore. Pelo comportamento: um Guard com uma Firewall
// em memória e o oráculo do LeakInvariantTests, que lê as regras como a Firewall do Windows as aplica.
static class Correcoes123OutrosJogosTests
{
    const string DotaExe = @"C:\test\Steam\steamapps\common\dota 2 beta\game\bin\win64\dota2.exe";
    const string DeadlockExe = @"C:\test\Steam\steamapps\common\Deadlock\game\bin\win64\deadlock.exe";
    const string Relay = "203.0.113.80";        // um relay da Valve (os jogos da Valve jogam por eles)
    const string PhoneIp = "192.0.2.10", HomeIp = "198.51.100.20";

    /// <summary>A Firewall em memória: o broker escreve nela (e grava cada pedido), o Guard lê dela.</summary>
    internal sealed class Memoria : INetworkBroker
    {
        public readonly Dictionary<string, Firewall.FwRule> Rules = new();
        public readonly List<string> Calls = new();
        public Guard.FirewallView View => new(() => null, Verify, Remaining);

        public void ApplyRule(Firewall.FwRule rule) { lock (Rules) { Calls.Add("apply " + rule.Name); Rules[rule.Name] = rule; } }
        public void RemoveRule(string name) { lock (Rules) { Calls.Add("remove " + name); Rules.Remove(name); } }
        public int BlockEverySource(string name)
        {
            lock (Rules)
            {
                Calls.Add("block-all " + name);
                if (!Rules.TryGetValue(name, out var r)) return 0;
                Rules[name] = r with { AllowLocalIp = null, LocalAddresses = "*" };
                return 1;
            }
        }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => Task.FromResult(new ProcResult(0, ""));

        bool Verify(Firewall.FwRule want)
        {
            lock (Rules)
                return Rules.TryGetValue(want.Name, out var have) && have.Program == want.Program && have.AllowLocalIp == want.AllowLocalIp
                    && have.Protocol == want.Protocol && have.LocalAddresses == want.LocalAddresses
                    && (have.RemoteIps == null ? want.RemoteIps == null : want.RemoteIps != null && have.RemoteIps.OrderBy(x => x).SequenceEqual(want.RemoteIps.OrderBy(x => x)));
        }

        FirewallRules Remaining() { lock (Rules) { var r = new FirewallRules(); r.AddRange(Rules.Keys); return r; } }
        public List<Firewall.FwRule> Snapshot() { lock (Rules) return Rules.Values.ToList(); }
        public bool Has(string name) { lock (Rules) return Rules.ContainsKey(name); }
    }

    static Adapter Phone => new() { Index = 9961, Name = "Phone test", Id = "{phone-jogos123-test}", Up = true, IsPhone = true, LocalIp = PhoneIp, Gateway = "192.0.2.1" };
    static Adapter Home => new() { Index = 9962, Name = "Home test", Id = "{home-jogos123-test}", Up = true, LocalIp = HomeIp, Gateway = "198.51.100.1" };

    static string? Games(RegionGame g) => g == RegionGames.Dota2 ? DotaExe : g == RegionGames.Deadlock ? DeadlockExe : null;

    /// <summary>O UDP do jogo para um relay, a sair deste IP local, é bloqueado pelas regras que a Firewall tem agora.</summary>
    static bool Blocks(Memoria fw, string exe, string localIp) =>
        LeakInvariantTests.Blocked(fw.Snapshot(), exe, Firewall.NET_FW_IP_PROTOCOL_UDP, Relay, localIp);

    /// <summary>Os dois jogos bloqueados deste IP local.</summary>
    static bool BothBlocked(Memoria fw, string localIp) => Blocks(fw, DotaExe, localIp) && Blocks(fw, DeadlockExe, localIp);

    static string Seen(Memoria fw) => string.Join(" | ", fw.Snapshot().Select(r => $"{r.Name} [{r.Program}] allow={r.AllowLocalIp} local={r.LocalAddresses}"));

    internal sealed class Pc
    {
        public readonly Memoria Fw = new();
        public readonly string File = Correcoes123RedeTests.OwnedFile();
        public List<Adapter> Adapters = new() { Phone, Home };
        public Settings S = new() { Mode = "servers", LockCs2 = true, SteamOnEgress = true, KeepPcOffPhone = false, LegacyCleaned = true, RulesRenamed = true, PhoneSeen = true,
            Cs2Path = @"C:\test\nothing-here\cs2.exe" };
        public readonly Guard G;
        public Pc(Func<RegionGame, string?>? find = null) =>
            G = new Guard(File, routes: Correcoes123RedeTests.NoRoutes, net: Fw, firewall: Fw.View, scan: () => Adapters.ToList(), findGame: find ?? Games);

        public Task<GuardReport> Sync(bool on = true, Distrust distrust = Distrust.None, bool force = false) => G.Sync(S, new SyncRequest(new[] { "203.0.113.5" })
        {
            On = on, Force = force, Distrust = distrust, VerifiedKey = Adapters.FirstOrDefault(a => a.IsPhone) is { } p ? Guard.KeyOf(p) : null,
        });
        public void Drop() => Correcoes123RedeTests.Drop(File);
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        await NaQueda(check);
        await QuandoVaoPeloTelemovel(check);
        await LigarEDesligar(check);
        await FecharEDesligarOWindows(check);
        await DesfazerERestaurar(check);
        Crash(check);
        Nomes(check);
    }

    // ------------------------------------------------------------ O telemóvel cai a meio da partida

    static async Task NaQueda(Action<string, bool, string> check)
    {
        // Como até aqui: o Guard não sabia dos outros jogos, e o dota2.exe saía pela rede de casa
        var before = new Pc(_ => null);
        try
        {
            await before.Sync();
            before.Adapters = new() { Home };
            await before.Sync();
            check("Sem os outros jogos (como antes): o dota2.exe sai pela rede de casa quando o telemóvel cai (o erro que se corrige aqui)",
                !Blocks(before.Fw, DotaExe, HomeIp), Seen(before.Fw));
        }
        finally { before.Drop(); }

        var pc = new Pc();
        try
        {
            await pc.Sync();
            check("Proteção ligada, Game only com o Steam pelo telemóvel: o Dota 2 e o Deadlock só saem pelo IP local do telemóvel",
                BothBlocked(pc.Fw, HomeIp) && !Blocks(pc.Fw, DotaExe, PhoneIp) && !Blocks(pc.Fw, DeadlockExe, PhoneIp), Seen(pc.Fw));
            check("O cadeado dos outros jogos é só o UDP do jogo (como o do CS2): o TCP do dota2.exe fica livre",
                !LeakInvariantTests.Blocked(pc.Fw.Snapshot(), DotaExe, Firewall.NET_FW_IP_PROTOCOL_TCP, Relay, HomeIp), Seen(pc.Fw));

            // O cabo sai: a placa do telemóvel desaparece, e o Guard não tem ligação de confiança
            pc.Adapters = new() { Home };
            var rep = await pc.Sync();
            check("O telemóvel cai (cabo fora): o Dota 2 e o Deadlock ficam bloqueados, não seguem pela rede de casa",
                rep.Egress == null && BothBlocked(pc.Fw, HomeIp), Seen(pc.Fw));

            // Volta, mas o IP medido é o de casa (o telemóvel passou para o Wi-Fi de casa com o mesmo IP local)
            pc.Adapters = new() { Phone, Home };
            await pc.Sync(distrust: Distrust.SameIp);
            check("O telemóvel volta com o IP de casa: o Dota 2 e o Deadlock ficam bloqueados de todas as placas, o telemóvel também",
                BothBlocked(pc.Fw, HomeIp) && BothBlocked(pc.Fw, PhoneIp), Seen(pc.Fw));

            await pc.Sync();
            check("Medido outra vez em dados móveis: voltam a sair pelo telemóvel, só por ele",
                BothBlocked(pc.Fw, HomeIp) && !Blocks(pc.Fw, DotaExe, PhoneIp) && !Blocks(pc.Fw, DeadlockExe, PhoneIp), Seen(pc.Fw));
        }
        finally { pc.Drop(); }
    }

    // ------------------------------------------------------------ Só enquanto vão pelo telemóvel, e com a opção do cadeado

    static async Task QuandoVaoPeloTelemovel(Action<string, bool, string> check)
    {
        var pc = new Pc();
        try
        {
            pc.S.Mode = "all";
            pc.S.SteamOnEgress = false;
            await pc.Sync();
            check("Whole PC (sem o Steam pelo telemóvel): o Dota 2 e o Deadlock também têm o cadeado", BothBlocked(pc.Fw, HomeIp), Seen(pc.Fw));

            // Game only sem o Steam pelo telemóvel: os jogos usam a rede de casa, e um cadeado cortava-os sem razão
            pc.S.Mode = "servers";
            await pc.Sync();
            check("Game only sem o Steam pelo telemóvel: os outros jogos vão por casa, o cadeado sai (não ficam cortados)",
                !Firewall.GameLockNames.Any(pc.Fw.Has) && !Blocks(pc.Fw, DotaExe, HomeIp), Seen(pc.Fw));

            pc.S.SteamOnEgress = true;
            pc.S.LockCs2 = false;
            await pc.Sync();
            check("Com o cadeado desligado nas definições: nem o do CS2 nem o dos outros jogos", !Firewall.GameLockNames.Any(pc.Fw.Has), Seen(pc.Fw));

            pc.S.LockCs2 = true;
            pc.S.PhoneSeen = false;
            pc.Adapters = new() { Home };
            await pc.Sync();
            check("Sem nunca ter visto um telemóvel: o cadeado espera por ele, como o do CS2", !Firewall.GameLockNames.Any(pc.Fw.Has), Seen(pc.Fw));
        }
        finally { pc.Drop(); }

        // Só o jogo instalado: um que não está no PC não ganha regra
        var one = new Pc(g => g == RegionGames.Dota2 ? DotaExe : null);
        try
        {
            await one.Sync();
            check("Só o Deadlock instalado não: só o Dota 2 ganha cadeado", one.Fw.Has(Firewall.DotaLockRuleName) && !one.Fw.Has(Firewall.DeadlockLockRuleName), Seen(one.Fw));
        }
        finally { one.Drop(); }

        // Procurar o jogo a lançar não parte a sync
        var bad = new Pc(_ => throw new IOException("test"));
        try
        {
            var rep = await bad.Sync();
            check("Uma procura do jogo que falha: a sync segue, o kill switch fica escrito", rep.Error == null && bad.Fw.Has(Firewall.RuleName), rep.Error ?? Seen(bad.Fw));
        }
        finally { bad.Drop(); }
    }

    // ------------------------------------------------------------ Ligar e desligar a proteção, No phone

    static async Task LigarEDesligar(Action<string, bool, string> check)
    {
        var pc = new Pc();
        try
        {
            await pc.Sync();
            var on = Firewall.GameLockNames.All(pc.Fw.Has);
            await pc.Sync(on: false);
            check("Desligar a proteção tira o cadeado dos outros jogos (e o Dota 2 volta a sair por casa)",
                on && !Firewall.GameLockNames.Any(pc.Fw.Has) && !Blocks(pc.Fw, DotaExe, HomeIp), Seen(pc.Fw));
            await pc.Sync();
            check("Ligar outra vez põe-no de volta", Firewall.GameLockNames.All(pc.Fw.Has) && BothBlocked(pc.Fw, HomeIp), Seen(pc.Fw));
            pc.S.Mode = "home";
            await pc.Sync();
            check("No phone tira-o como tira o do CS2", !Firewall.GameLockNames.Any(pc.Fw.Has), Seen(pc.Fw));
        }
        finally { pc.Drop(); }
        check("Um cadeado dos outros jogos que sobrou conta como proteção ainda posta (arranque, No phone tenta outra vez)",
            Firewall.GameLockNames.All(n => Firewall.BlockLeft(new[] { n })), "");
    }

    // ------------------------------------------------------------ Fechar a app e o Windows a desligar

    static async Task FecharEDesligarOWindows(Action<string, bool, string> check)
    {
        // Fechar com Keep e o CS2 fechado: nada vigia o IP local do telemóvel, o cadeado passa a bloquear de todas as origens
        var pc = new Pc();
        try
        {
            await pc.Sync();
            await pc.G.KeepOnClose(cs2Running: false);
            check("Fechar com Keep e o CS2 fechado: o Dota 2 e o Deadlock ficam bloqueados de todas as placas, o telemóvel também",
                BothBlocked(pc.Fw, PhoneIp) && BothBlocked(pc.Fw, HomeIp), Seen(pc.Fw));
        }
        finally { pc.Drop(); }

        // Cada cadeado segue o seu jogo: o do jogo aberto fica como está (a partida segue pelo telemóvel), os dos fechados bloqueiam tudo
        static HashSet<string> Closed(Memoria fw) => fw.Calls.Where(c => c.StartsWith("block-all ", StringComparison.Ordinal)).Select(c => c[10..]).ToHashSet();
        var dota = new Pc();
        try
        {
            await dota.Sync();
            await dota.G.KeepOnClose(cs2Running: false, gamesOpen: [RegionGames.Dota2]);
            check("Fechar com Keep a meio de uma partida de Dota 2 (CS2 fechado): o cadeado do Dota 2 fica como está, a partida não cai",
                !Closed(dota.Fw).Contains(Firewall.DotaLockRuleName) && !Blocks(dota.Fw, DotaExe, PhoneIp) && Blocks(dota.Fw, DotaExe, HomeIp), Seen(dota.Fw));
            check("... e o kill switch, o cadeado do CS2 e o do Deadlock (fechados) passam a bloquear tudo",
                Closed(dota.Fw).SetEquals(new[] { Firewall.RuleName, Firewall.Cs2RuleName, Firewall.DeadlockLockRuleName }) && Blocks(dota.Fw, DeadlockExe, PhoneIp),
                string.Join(", ", Closed(dota.Fw)));
        }
        finally { dota.Drop(); }

        var open = new Pc();
        try
        {
            await open.Sync();
            await open.G.KeepOnClose(cs2Running: true);
            check("Fechar com Keep e só o CS2 aberto: o kill switch e o do CS2 ficam, os do Dota 2 e do Deadlock (fechados) bloqueiam tudo",
                Closed(open.Fw).SetEquals(Firewall.GameLockNames) && BothBlocked(open.Fw, PhoneIp) && BothBlocked(open.Fw, HomeIp), Seen(open.Fw));
        }
        finally { open.Drop(); }

        var none = new Pc();
        try
        {
            await none.Sync();
            await none.G.KeepOnClose(cs2Running: false, gamesOpen: []);
            check("Fechar com Keep e os jogos todos fechados: os quatro passam a bloquear tudo",
                Closed(none.Fw).SetEquals(new[] { Firewall.RuleName, Firewall.Cs2RuleName }.Concat(Firewall.GameLockNames)), string.Join(", ", Closed(none.Fw)));
        }
        finally { none.Drop(); }

        // A pergunta do fecho nomeia o jogo aberto (o texto do CS2 com o nome dele)
        var asked = MainWindow.CloseKeepText("Your servers", false, cs2Open: false, others: [RegionGames.Dota2.Name]);
        var warn = MainWindow.KeepWarning(MainWindow.OpenGameNames(false, [RegionGames.Dota2.Name]));
        check("A pergunta do fecho com o Dota 2 aberto nomeia o Dota 2, não o CS2",
            asked.Contains(warn) && warn.StartsWith("Dota 2 is still open", StringComparison.Ordinal) && !warn.Contains("CS2")
            && MainWindow.ForGames("CS2 is still open", MainWindow.OpenGameNames(false, [RegionGames.Deadlock.Name])) == "Deadlock is still open", warn);
        check("Com o CS2 e o Dota 2 abertos nomeia os dois; só com o CS2 o texto fica como era",
            MainWindow.KeepWarning(MainWindow.OpenGameNames(true, [RegionGames.Dota2.Name])).StartsWith("CS2, Dota 2 is still open", StringComparison.Ordinal)
            && MainWindow.KeepWarning(MainWindow.OpenGameNames(true, null)) == MainWindow.Cs2KeepWarning
            && !MainWindow.CloseKeepText("Your servers", false).Contains(MainWindow.KeepWarning(MainWindow.OpenGameNames(false, [RegionGames.Dota2.Name]))), "");

        // Lido na fonte: a janela passa ao Guard os jogos abertos no fecho, e no fim de sessão um jogo aberto conta como o CS2 aberto
        var win = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Window.cs")).Replace("\r\n", "\n");
        check("Fecho com Keep e fim de sessão: a janela lê o Dota 2 e o Deadlock abertos",
            win.Contains("await _guard.KeepOnClose(Steam.Cs2Running, Guard.OtherGamesOpen());")
            && win.Contains("var cs2 = Guard.GameHeldOpen(Steam.Cs2Running, Guard.OtherGamesOpen().Count, _last?.EffectiveMode ?? _s.Mode, _s.SteamOnEgress);")
            && win.Contains("var open = OpenGameNames(Steam.Cs2Running, OtherGamesOnPhone());") && win.Contains("var inMatch = OpenGameNames(Steam.Cs2Running, OtherGamesOnPhone());"), "");

        // Fim de sessão com Turn off when closing: o Dota 2 só segura a limpeza quando vai pelo telemóvel (com cadeado)
        check("Fim de sessão: o Dota 2 aberto em Game only com o Steam fora do telemóvel não impede o Turn off when closing",
            !Guard.GameHeldOpen(cs2Running: false, otherGamesOpen: 1, "servers", steamOnEgress: false)
            && MainWindow.CleanAtSessionEnd(cleanupOnExit: true, protOn: true, Guard.GameHeldOpen(false, 1, "servers", false)), "");
        check("Fim de sessão: o Dota 2 aberto pelo telemóvel (Steam pelo telemóvel ou Whole PC) conta como o CS2 aberto; o CS2 conta sempre",
            Guard.GameHeldOpen(false, 1, "servers", steamOnEgress: true) && Guard.GameHeldOpen(false, 1, "all", false)
            && Guard.GameHeldOpen(true, 0, "servers", false) && !Guard.GameHeldOpen(false, 0, "all", true), "");

        // Arranque (regra 3): o bloqueio deixado com o Dota 2 numa partida mantém a proteção, como com o CS2
        check("Arranque com o bloqueio deixado, o CS2 fechado e o Dota 2 aberto: a proteção fica ligada",
            Guard.OnAtStart(false, Array.Empty<string>(), false, leftOn: true, cs2Running: false, noPhone: false, otherGamesOpen: 1), "");
        check("Arranque com o bloqueio deixado e tudo fechado: desligada; sem bloqueio deixado, o Dota 2 aberto não a liga; No phone nunca",
            !Guard.OnAtStart(false, Array.Empty<string>(), false, leftOn: true, cs2Running: false, noPhone: false, otherGamesOpen: 0)
            && !Guard.OnAtStart(false, Array.Empty<string>(), false, leftOn: false, cs2Running: false, noPhone: false, otherGamesOpen: 1)
            && !Guard.OnAtStart(false, Array.Empty<string>(), false, leftOn: true, cs2Running: false, noPhone: true, otherGamesOpen: 1), "");

        // O Windows a desligar com Keep: fecha a todas as origens, com o CS2 aberto ou fechado
        foreach (var cs2 in new[] { false, true })
        {
            var end = new Pc();
            try
            {
                await end.Sync();
                var ok = end.G.SessionEnding(cleanAll: false, cs2Running: cs2, TimeSpan.FromSeconds(2));
                check($"Fim de sessão com Keep e o CS2 {(cs2 ? "aberto" : "fechado")}: o Dota 2 e o Deadlock ficam bloqueados de todas as placas",
                    ok && BothBlocked(end.Fw, PhoneIp) && BothBlocked(end.Fw, HomeIp), Seen(end.Fw));
            }
            finally { end.Drop(); }
        }

        // Turn off when closing: sai tudo, os cadeados dos outros jogos também (nada fica órfão)
        var all = new Pc();
        try
        {
            await all.Sync();
            all.G.SessionEnding(cleanAll: true, cs2Running: false, TimeSpan.FromSeconds(2));
            check("Fim de sessão com Turn off when closing: os cadeados dos outros jogos saem", !Firewall.GameLockNames.Any(all.Fw.Has), Seen(all.Fw));
        }
        finally { all.Drop(); }
    }

    // ------------------------------------------------------------ Turn off, Undo system changes e --restore

    static async Task DesfazerERestaurar(Action<string, bool, string> check)
    {
        foreach (var keepRegions in new[] { true, false })
        {
            var pc = new Pc();
            try
            {
                await pc.Sync();
                // Depois de um fecho com Keep: os cadeados estão fechados a todas as origens, e o restauro tem de os tirar na mesma
                await pc.G.KeepOnClose(cs2Running: false);
                var left = await pc.G.RestoreAll(new[] { "203.0.113.5" }, keepRegions);
                check(keepRegions ? "Turn off protection (fechar com Turn off): os cadeados dos outros jogos saem e nada fica por tirar"
                        : "Undo system changes, --restore e o Remove: os cadeados dos outros jogos saem e nada fica por tirar",
                    left == null && !Firewall.GameLockNames.Any(pc.Fw.Has) && !Blocks(pc.Fw, DotaExe, HomeIp), (left ?? "") + " " + Seen(pc.Fw));
            }
            finally { pc.Drop(); }
        }
    }

    // ------------------------------------------------------------ Crash

    static void Crash(Action<string, bool, string> check)
    {
        var closed = new List<string>();
        var ok = Guard.RemoveOnCrash(TimeSpan.FromSeconds(2), _ => { }, n => { lock (closed) closed.Add(n); });
        check("Crash: os cadeados dos outros jogos passam a bloquear de todas as origens, com o do CS2 e o kill switch",
            ok && Firewall.GameLockNames.All(closed.Contains) && closed.Contains(Firewall.RuleName) && closed.Contains(Firewall.Cs2RuleName), string.Join(", ", closed));
        check("ClosedRules: com o CS2 fechado (Keep, fim de sessão) e num crash, os cadeados dos outros jogos fecham com o do CS2",
            Firewall.GameLockNames.All(Guard.ClosedRules(cs2Running: false).Contains) && Firewall.GameLockNames.All(Guard.ClosedRules(true, crash: true).Contains)
            && Guard.ClosedRules(cs2Running: true, gamesOpen: [RegionGames.Dota2, RegionGames.Deadlock]).Length == 0, "");
    }

    // ------------------------------------------------------------ Os nomes: com o prefixo da app, conhecidos por esta versão

    static void Nomes(Action<string, bool, string> check)
    {
        check("Os cadeados dos outros jogos têm o prefixo da app (a limpeza por prefixo e o restore.cmd apanham-nos)",
            Firewall.GameLockNames.All(n => n.StartsWith(AppIds.RulePrefix + " - ", StringComparison.Ordinal) && Firewall.IsAppRule(n)), string.Join(" | ", Firewall.GameLockNames));
        check("São regras desta versão (não de uma mais nova) e da proteção: Turn off, No phone, Undo e --restore tiram-nas",
            Firewall.GameLockNames.All(n => Firewall.IsOwnRule(n) && !Firewall.IsLaterRule(n) && Firewall.ProtectionRuleNames.Contains(n)
                && Firewall.RulesToRemove(true).Contains(n) && Firewall.RulesToRemove(false).Contains(n)), "");
        check("Log > What the app changed diz para que servem, com o nome do jogo",
            Firewall.Meaning(Firewall.DotaLockRuleName).Contains("Dota 2") && Firewall.Meaning(Firewall.DeadlockLockRuleName).Contains("Deadlock")
            && Firewall.GameLockNames.All(n => Firewall.Meaning(n) != "From an older version"), Firewall.Meaning(Firewall.DotaLockRuleName));
    }
}
