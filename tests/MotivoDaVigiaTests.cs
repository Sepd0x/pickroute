#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// 1.2.4: "a automation parou do nada". O CS2 abriu sem a consola (conta nova, Not now no Restart Steam?) e o servidor onde se está
// só vem da consola, por isso as automations de servidor não corriam. O motivo ia ao Log uma vez por sessão da app: dito de manhã,
// num CS2 com consola que estava no menu, ficou calado à tarde, no CS2 sem consola. Agora volta a ser dito em cada sessão do CS2, e o
// aviso do CS2 sem consola diz que as automations de servidor ficam paradas. A janela usa-se sem o construtor.
static class MotivoDaVigiaTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Inst)!;
    static object? Call(object o, string name, params object?[] a) => typeof(MainWindow).GetMethod(name, Inst)!.Invoke(o, a);

    public static void Run(Action<string, bool, string> check)
    {
        MotivoEmCadaSessao(check);
        AvisoSemConsola(check);
    }

    // O aviso do CS2 sem consola: com uma automation de servidor ligada diz que ela fica parada, no Log e no aviso da app
    static void AvisoSemConsola(Action<string, bool, string> check)
    {
        var autos = MainWindow.NoConsoleAutosText;
        AutoSetup Servidor(bool on = true, bool paused = false) => new()
        {
            Id = "s1", On = on, Paused = paused, Trigger = AutoTrigger.PlayerJoined, Steps = [new() { Action = AutoCatalog.Notify }],
        };
        var kick = new AutoSetup { Id = "k1", On = true, Trigger = AutoTrigger.Kicked, AnyKick = true, Steps = [new() { Action = AutoCatalog.Notify }] };
        check("Aviso sem consola: conta como automation de servidor só a ligada, não pausada, que lê o servidor (um jogador marcado entra)",
            MainWindow.ServerAutosOn([Servidor()]) && !MainWindow.ServerAutosOn([Servidor(on: false)]) && !MainWindow.ServerAutosOn([Servidor(paused: true)])
            && !MainWindow.ServerAutosOn([kick]) && !MainWindow.ServerAutosOn([]) && !MainWindow.ServerAutosOn(null!), "");

        check("Aviso sem consola: a linha do Log diz que as automations de servidor ficam paradas quando há uma ligada, e só então",
            MainWindow.NoConsoleLogLine(true, serverAutos: true).EndsWith(" " + autos) && MainWindow.NoConsoleLogLine(false, serverAutos: true).EndsWith(" " + autos)
            && !MainWindow.NoConsoleLogLine(true).Contains("Server automations") && MainWindow.NoConsoleLogLine(true) == MainWindow.NoConsoleLogLine(true, false), "");

        var soAutos = new Parts(false, false, false, false);
        check("Aviso sem consola: só com uma automation de servidor (sem Phone, Accounts nem regiões) o aviso aparece e diz que param",
            MainWindow.NoConsoleToastFor(soAutos, false, false, false, serverAutos: true) == MainWindow.NoConsoleToast + " " + autos
            && MainWindow.NoConsoleToastFor(soAutos, false, false, false) == null, MainWindow.NoConsoleToastFor(soAutos, false, false, false, true) ?? "null");
        check("Aviso sem consola: com Phone ou só regiões, o aviso de antes ganha a frase das automations no fim",
            MainWindow.NoConsoleToastFor(new Parts(true, false, false, false), false, false, false, true) == MainWindow.NoConsoleToast + " " + autos
            && MainWindow.NoConsoleToastFor(soAutos, false, false, true, true) == MainWindow.NoConsoleRegionsToast + " " + autos
            && MainWindow.NoConsoleToastFor(new Parts(true, false, false, false), false, false, false) == MainWindow.NoConsoleToast, "");

        // Nas línguas da app a frase vem traduzida
        var falta = new List<string>();
        var th = new Thread(() =>
        {
            var before = Loc.Lang;
            try
            {
                foreach (var lang in new[] { "de", "es", "pl", "pt-BR", "ru", "tr" })
                {
                    Loc.Init(lang);
                    var toast = MainWindow.NoConsoleToastFor(soAutos, false, false, false, true) ?? "";
                    if (toast.Contains(autos) || Loc.T(autos) == autos || !toast.EndsWith(Loc.T(autos))) falta.Add(lang);
                }
            }
            catch (Exception ex) { falta.Add(ex.Message); }
            finally { Loc.Init(before); }
        });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        check("Aviso sem consola: a frase das automations está traduzida nas 6 línguas", falta.Count == 0, string.Join(", ", falta));
    }

    // O CS2 fechado para a vigia da consola: uma lista de processos partilhada (SessionProcesses.Reuse) sem nenhum cs2
    static void SemCs2(Action run)
    {
        var t = typeof(SessionProcesses);
        using (SessionProcesses.Reuse())
        {
            t.GetField("_seen", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, new List<(string, int)>());
            t.GetField("_seenAt", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, Environment.TickCount64 + 600_000);   // não passa do prazo (ReuseMs) com o PC cheio: iria ver os processos a sério
            run();
        }
    }

    static void MotivoEmCadaSessao(Action<string, bool, string> check)
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        F("_s").SetValue(w, new Settings());
        foreach (var name in new[] { "_watchSaid", "_cs2Console", "_joinWatch", "_kicks", "_netReport" })
            F(name).SetValue(w, Activator.CreateInstance(F(name).FieldType));
        var why = MainWindow.WatchBlock(false, null, true, true);
        var linha = "Automations: " + why + ".";
        var tag = Guid.NewGuid().ToString("N")[..8];
        var ditas = new List<string>();
        void On(LogEntry e) { lock (ditas) if (e.Text == linha) ditas.Add(e.Text); }
        Log.Added += On;
        try
        {
            // Primeira sessão do CS2: dito uma vez, não a cada volta da vigia
            Call(w, "WatchSay", "-", why);
            Call(w, "WatchSay", "-", why);
            Log.Info("separador 1 " + tag);
            int primeira;
            lock (ditas) primeira = ditas.Count;
            check("Motivo da vigia: numa sessão do CS2 o motivo vai ao Log uma vez", primeira == 1, primeira.ToString());

            // O CS2 fecha (a vigia da consola vê-o) e abre outra vez, ainda sem consola
            SemCs2(() => Call(w, "WatchCs2Console"));
            Call(w, "WatchSay", "-", why);
            Log.Info("separador 2 " + tag);
            int segunda;
            lock (ditas) segunda = ditas.Count;
            check("Motivo da vigia: na sessão seguinte do CS2 o mesmo motivo volta ao Log (antes ficava calado até a app fechar)", segunda == 2, segunda.ToString());
        }
        finally { Log.Added -= On; }
    }
}
