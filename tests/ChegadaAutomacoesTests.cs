using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// As automations dizem o que o CS2 fez mesmo. Três casos vistos num PC a sério: a consola do CS2 dada como avariada com o CS2 no menu;
// o limite de mudanças gasto por um passo que não encontrou servidor, e a automation parada sem dizer porquê; e a mudança de servidor
// dada por feita com o CS2 no mesmo sítio. O motor com um mundo falso e um relógio virtual, a janela sem o construtor.
static class ChegadaAutomacoesTests
{
    const string Aqui = "192.0.2.10:27015", Outro = "192.0.2.11:27015";
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Inst)!;

    public static async Task Run(Action<string, bool, string> check)
    {
        ConsolaEMenu(check);
        await LimiteDeMudancas(check);
        await RazoesDaEspera(check);
    }

    // ------------------------------------------------------------ O limite de mudanças e o porquê de uma automation parada

    /// <summary>A app como o motor a vê: a resposta de cada passo escolhe-se, e cada passo corrido fica em Feitos.</summary>
    sealed class Mundo(Func<AutoStep, AutoDone> faz) : IAutoWorld
    {
        public readonly List<string> Feitos = new();
        public bool InMatch => false;
        public bool WindowShown => true;
        public string Busy => null;
        public Task Pause(TimeSpan t) => Task.CompletedTask;
        public Task<bool> AskOnScreen(string title, string text) => Task.FromResult(true);
        public bool? Confirms(AutoEvent e) => true;
        public bool JoinedSince(DateTime at) => false;
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => (true, c);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => new(true, step.Action);
        public Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            var d = faz(step);
            Feitos.Add(d.Text);
            return Task.FromResult(d);
        }
    }

    /// <summary>"Staff entra": o próximo servidor com 6 jogadores no mínimo; se nenhum serve, o próximo com quantos tiver.</summary>
    static AutoSetup Staff() => new()
    {
        Id = "staff1", On = true, Agreed = true, Trigger = AutoTrigger.PlayerJoined, Labels = ["Staff"], PerHour = 20,
        Steps = [new() { Action = AutoCatalog.NextServer, Chain = [Outro], MinPlayers = 6 }, new() { Action = AutoCatalog.NextServer, Chain = [Outro] }],
    };

    static AutoEvent Leitura(DateTime at, int servidor) =>
        new(AutoTrigger.PlayerJoined, at) { Server = $"192.0.2.10:{27000 + servidor}", Present = [new SeenPlayer("Bob", "Staff")], Players = 8 };

    static async Task LimiteDeMudancas(Action<string, bool, string> check)
    {
        var t = new DateTime(2026, 12, 14, 20, 4, 0);
        var w = new Mundo(x => x.MinPlayers == 6 ? new AutoDone(true, "nenhum") { Else = true } : new AutoDone(true, "mudou") { Finish = true });
        var m = new AutoEngine(w, () => t);
        var s = Staff();
        var runs = new List<AutoRun>();
        for (var i = 1; i <= 5; i++) { runs.AddRange(await m.Raise(Leitura(t, i), [s])); t = t.AddSeconds(70); }
        var mudou = w.Feitos.Count(x => x == "mudou");
        check("Limite: um passo que não encontra servidor não gasta uma das 4 mudanças em 10 min (as 4 fazem-se, a 5.ª não)",
            mudou == AutoEngine.ServerBudget && runs.Take(4).All(r => r.End == RunEnd.Done) && runs[^1].Result.Contains("moved you 4 times"),
            $"{mudou} mudanças; " + string.Join(" | ", runs.Select(r => r.Result)));

        // uma entrada que falhou, ou o servidor onde já se está, também não é uma mudança; uma que não se sabe conta
        foreach (var (nome, feito, conta) in new[]
        {
            ("que falhou", new AutoDone(false, "x"), false), ("para onde já estavas", new AutoDone(true, "x") { Finish = true, Moved = false }, false),
            ("que parou depois de o CS2 sair", new AutoDone(false, "x") { Stop = true, Moved = true }, true),
        })
        {
            t = new DateTime(2026, 12, 14, 21, 0, 0);
            var w2 = new Mundo(_ => feito);
            var m2 = new AutoEngine(w2, () => t);
            // duas automations, para as falhas seguidas de uma não a pararem antes do limite
            var a = Staff(); a.Steps.RemoveAt(1);
            var b = Staff(); b.Steps.RemoveAt(1); b.Id = "staff2";
            for (var i = 1; i <= 5; i++) { await m2.Raise(Leitura(t, i), [i % 2 == 0 ? a : b]); t = t.AddSeconds(70); }
            check($"Limite: uma mudança {nome} {(conta ? "conta" : "não conta")}", w2.Feitos.Count == (conta ? AutoEngine.ServerBudget : 5), w2.Feitos.Count.ToString());
        }
    }

    static async Task RazoesDaEspera(Action<string, bool, string> check)
    {
        // quatro mudanças seguidas; no servidor a que chega está outro staff, lido de 5 em 5 s durante 6 min
        var t = new DateTime(2026, 12, 14, 20, 4, 0);
        var w = new Mundo(_ => new AutoDone(true, "mudou") { Finish = true });
        var m = new AutoEngine(w, () => t);
        var s = Staff();
        for (var i = 1; i <= 4; i++) { await m.Raise(Leitura(t, i), [s]); t = t.AddSeconds(61); }
        t = t.AddSeconds(-21);   // 40 s depois da última
        var ditas = new List<string>();
        for (var i = 0; i < 72; i++) { ditas.AddRange((await m.Raise(Leitura(t, 5), [s])).Select(r => r.Result)); t = t.AddSeconds(5); }
        check("Espera: a 2.ª razão (já te mudou 4 vezes) também se diz, e cada uma só uma vez",
            ditas.Count == 2 && ditas[0].Contains("between runs") && ditas[1].Contains("moved you 4 times"), string.Join(" | ", ditas));
        // passados os 10 min da primeira mudança, corre
        for (var i = 0; i < 60 && w.Feitos.Count == 4; i++) { await m.Raise(Leitura(t, 5), [s]); t = t.AddSeconds(5); }
        check("Espera: com o staff ainda lá, corre assim que o limite deixa", w.Feitos.Count == 5, w.Feitos.Count.ToString());
    }

    // ------------------------------------------------------------ O CS2 no menu não é um CS2 sem consola

    /// <summary>A janela sem o construtor, com o que a vigia do servidor lê; uma automation de servidor ligada.</summary>
    static MainWindow JanelaDaVigia()
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        F("_s").SetValue(w, new Settings
        {
            Automations = [new AutoSetup { Id = "s1", On = true, Trigger = AutoTrigger.PlayerJoined, Steps = [new() { Action = AutoCatalog.Notify }] }],
        });
        foreach (var name in new[] { "_watchSaid", "_kicks", "_askBackoff", "_servers" })
            F(name).SetValue(w, Activator.CreateInstance(F(name).FieldType));
        return w;
    }

    /// <summary>Uma volta da vigia com o CS2 aberto (uma lista de processos partilhada que só tem o cs2).</summary>
    static void Vigia(MainWindow w)
    {
        F("_autoWatchLookedAt").SetValue(w, default(DateTime));
        var t = typeof(SessionProcesses);
        using (SessionProcesses.Reuse())
        {
            t.GetField("_seen", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, new List<(string, int)> { ("cs2", SessionProcesses.Current) });
            t.GetField("_seenAt", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, Environment.TickCount64);
            ((Task)typeof(MainWindow).GetMethod("AutoWatchServer", Inst)!.Invoke(w, null)!).GetAwaiter().GetResult();
        }
    }

    static List<string> Ditas(Action run)
    {
        var ditas = new List<string>();
        void On(LogEntry e) { lock (ditas) if (e.Text.Contains("console", StringComparison.OrdinalIgnoreCase)) ditas.Add(e.Text); }
        Log.Added += On;
        try { run(); }
        finally { Log.Added -= On; }
        lock (ditas) return ditas.ToList();
    }

    static void ConsolaEMenu(Action<string, bool, string> check)
    {
        // o CS2 aberto há 20 min, com a consola lida (ligou-se ao menu ou a um servidor): sem servidor, está no menu
        var w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
        F("_cs2Flags").SetValue(w, true);
        F("_cs2MenuSeen").SetValue(w, true);
        var menu = Ditas(() => { Vigia(w); Vigia(w); });
        check("Consola: com a consola a funcionar e o CS2 no menu, a vigia não diz nada", menu.Count == 0, string.Join(" | ", menu));

        // a carregar: abriu há 20 s e a consola ainda não disse nada
        w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddSeconds(-20));
        F("_cs2Flags").SetValue(w, true);
        var carrega = Ditas(() => Vigia(w));
        check("Consola: com o CS2 ainda a carregar, a vigia não diz nada", carrega.Count == 0, string.Join(" | ", carrega));

        // sem -condebug, com a automation ligada só depois do aviso: a vigia diz o motivo, uma vez
        w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
        F("_cs2Flags").SetValue(w, false);
        var sem = Ditas(() => { Vigia(w); Vigia(w); });
        check("Consola: um CS2 sem -condebug continua a ser dito, uma vez", sem.Count == 1 && sem[0].Contains("-condebug"), string.Join(" | ", sem));

        // sem -condebug e com a automation já ligada: o aviso do CS2 sem consola já diz que as automations param, e a vigia não repete
        w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
        F("_cs2Flags").SetValue(w, false);
        var um = Ditas(() =>
        {
            // o aviso no ecrã precisa da janela desenhada; a linha do Log sai antes dele
            try { typeof(MainWindow).GetMethod("OnCs2WithoutConsole", Inst)!.Invoke(w, null); } catch (TargetInvocationException) { }
            Vigia(w);
        });
        check("Consola: um CS2 sem consola dá uma linha só, a que diz que as automations de servidor param",
            um.Count == 1 && um[0].Contains(MainWindow.NoConsoleAutosText), string.Join(" | ", um));

        ConsoleState E(bool placed, bool? writes, bool morta, int? seg) => MainWindow.ConsoleStateOf(placed, writes, morta, seg is int x ? TimeSpan.FromSeconds(x) : null);
        check("Consola: cada caso tem o seu estado (sem ela, ficheiro que não cresce, a carregar, a funcionar, calada desde que a app abriu)",
            E(false, false, true, 600) == ConsoleState.Off && E(false, null, true, 600) == ConsoleState.Off && E(false, true, true, 600) == ConsoleState.Unread
            && E(false, true, false, 10) == ConsoleState.Loading && E(false, null, false, null) == ConsoleState.Loading
            && E(true, true, true, 600) == ConsoleState.Placed && E(false, true, false, 600) == ConsoleState.Quiet, "");
        check("Consola: a app aberta a meio de uma partida, sem a consola ter dito o servidor, diz que é na próxima entrada e não pede para reiniciar",
            MainWindow.NoServerWhy(ConsoleState.Quiet).Contains("next join") && !MainWindow.NoServerWhy(ConsoleState.Quiet).Contains("restart"), "");
    }
}
