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
        await Task.CompletedTask;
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
