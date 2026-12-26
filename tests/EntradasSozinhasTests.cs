using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using SRT;
using SRT.Core;
using static ChegadaAutomacoesTests;

// A app só entra num servidor se quem a usa ainda o quiser no momento do envio: Cancel, outro Join, sair do CS2 ou fechar a app acabam
// com a espera e com a entrada a meio, em qualquer instante. A janela sem o construtor, com os controlos vazios, num fio com a sua fila
// de mensagens; o que a app mandaria à Steam fica numa lista (Steam.OpensInstead), e os processos são uma lista inventada.
static class EntradasSozinhasTests
{
    const string A = "192.0.2.11:27015", B = "192.0.2.12:27015", Fora = "198.51.100.7:27015";
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    static FieldInfo F(string nome) => typeof(MainWindow).GetField(nome, Inst) ?? throw new MissingFieldException("MainWindow", nome);

    /// <summary>Uma janela pronta para um Join: em casa de propósito (No phone), o CS2 aberto no menu, dois servidores na lista.</summary>
    sealed class Cena
    {
        public readonly MainWindow W = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        /// <summary>O que a app mandou abrir na Steam.</summary>
        public readonly List<string> Enviados = new();
        /// <summary>As pausas de RetryFull e das esperas, soltas à mão.</summary>
        public readonly List<TaskCompletionSource> Pausas = new();
        public readonly ServerItem SA = new() { Ip = "192.0.2.11", Port = 27015, Label = "Um" }, SB = new() { Ip = "192.0.2.12", Port = 27015, Label = "Dois" };

        public Settings S => (Settings)Le("_s");
        public object Le(string nome) => F(nome).GetValue(W);
        public void Poe(string nome, object v) => F(nome).SetValue(W, v);
        public object M(string nome, params object[] a)
        {
            var m = typeof(MainWindow).GetMethods(Inst).First(x => x.Name == nome && x.GetParameters().Length >= a.Length && x.GetParameters().Skip(a.Length).All(p => p.IsOptional)
                && x.GetParameters().Take(a.Length).Zip(a).All(p => p.Second == null || p.First.ParameterType.IsInstanceOfType(p.Second)));
            return m.Invoke(W, a.Concat(m.GetParameters().Skip(a.Length).Select(p => p.DefaultValue)).ToArray());
        }

        public Cena()
        {
            // só o construtor da classe Window: uma janela de verdade para o WPF, nunca mostrada, sem o arranque da app
            typeof(Window).GetConstructor(Type.EmptyTypes)!.Invoke(W, null);
            foreach (var f in typeof(MainWindow).GetFields(Inst | BindingFlags.DeclaredOnly))
            {
                if (f.GetValue(W) != null) continue;
                var t = f.FieldType;
                // os controlos do XAML, e as peças que o construtor cria (listas, vigias, AsyncLocal): as que nascem sem nada
                if (typeof(Window).IsAssignableFrom(t) || t.IsAbstract || t.IsArray || t == typeof(string) || t.IsValueType || typeof(Delegate).IsAssignableFrom(t)) continue;
                var peca = typeof(UIElement).IsAssignableFrom(t) || typeof(Transform).IsAssignableFrom(t) || t == typeof(DispatcherTimer)
                    || t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(AsyncLocal<>) || t.GetGenericTypeDefinition() == typeof(HashSet<>) || t.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                        || t.GetGenericTypeDefinition() == typeof(List<>) || t.GetGenericTypeDefinition() == typeof(ObservableCollection<>))
                    || new[] { "_kicks", "_toasts", "_appJoin", "_watchSaid", "_askBackoff", "_cs2Console", "_joinWatch", "_netReport", "_match", "_steamLog", "_slotGate", "_cs2Exits", "_cs2Watched" }.Contains(f.Name);
                if (!peca || t.GetConstructor(Type.EmptyTypes) == null) continue;
                try { f.SetValue(W, Activator.CreateInstance(t)); } catch (TargetInvocationException) { }
                if (f.GetValue(W) is DispatcherTimer relogio) relogio.Interval = TimeSpan.FromDays(1);   // nenhum bate sozinho: o teste chama o que ele faria
            }
            var r = new ResourceDictionary { Source = new Uri("pack://application:,,,/" + typeof(MainWindow).Assembly.GetName().Name + ";component/Theme.xaml") };
            W.Resources = r;
            App(r);
            Poe("_s", new Settings { Mode = "home", CommandSounds = false, SteamOnEgress = false });
            ((Grid)Le("Dialog")).Visibility = Visibility.Collapsed;
            ((UIElement)Le("ProgressPanel")).Visibility = Visibility.Collapsed;
            ((UIElement)Le("SlotBar")).Visibility = Visibility.Collapsed;
            var lista = (ObservableCollection<ServerItem>)Le("_servers");
            lista.Add(SA);
            lista.Add(SB);
            Poe("_serverView", CollectionViewSource.GetDefaultView(lista));
            Poe("_last", new GuardReport { EffectiveMode = "home", PcDefaultIndex = 1, Adapters = [new Adapter { Index = 1, LocalIp = "127.0.0.1", Up = true }] });
            Poe("_cs2", new Cs2Launch(() => DateTime.Now, () => { }, () => false));
            Poe("_syncing", true);   // o Join espera pela verificação da rede que já corre, que aqui se solta à mão
            Rede(presa: false);
            Poe("_cs2StartedAt", DateTime.Now.AddMinutes(-20));
            Poe("_cs2MenuSeen", true);
            Poe("_cs2Flags", true);
            Poe("_consoleReadAt", DateTime.Now);
            Escreve(W, DateTime.Now.AddMinutes(-19), Ligado("loopback:1"));
            typeof(Steam).GetField("OpensInstead", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, (Action<string>)Enviados.Add);
            Poe("_pause", (Func<TimeSpan, Task>)(_ => { var t = new TaskCompletionSource(); Pausas.Add(t); return t.Task; }));
        }

        TaskCompletionSource _rede;
        /// <summary>A verificação da rede antes do Join: presa (o Join espera por ela) ou já feita.</summary>
        public void Rede(bool presa)
        {
            _rede = new TaskCompletionSource();
            if (!presa) _rede.SetResult();
            Poe("_syncRerun", _rede);
        }
        public void SoltaRede() => _rede.TrySetResult();

        /// <summary>Solta a pausa mais antiga que ainda espera (os 15 s passaram).</summary>
        public void Passa()
        {
            if (Pausas.FirstOrDefault(p => !p.Task.IsCompleted) is { } p) p.SetResult();
            Corre();
        }

        /// <summary>O Join de um clique, até ao fim ou até ficar à espera de alguma coisa.</summary>
        public Task Join(ServerItem s) { var t = (Task)M("Join", s); Corre(); return t; }

        /// <summary>O CS2 disse "o servidor está cheio" ao Join que a app acabou de mandar.</summary>
        public void Cheio(ServerItem s)
        {
            S.LastServer = s.Key;
            S.LastServerAt = DateTime.Now;
            Poe("_lastKickAt", DateTime.MinValue);
            try { M("OnKicked", new Disconnect(KickKind.Full, "NETWORK_DISCONNECT_REJECT_SERVERFULL", s.Key, "the server is full")); }
            catch (TargetInvocationException ex) { throw new InvalidOperationException("OnKicked: " + ex.InnerException, ex); }
            Corre();
        }

        public void Cancela() { M("CancelFromPill"); Corre(); }
        public bool TemCancel => ((UIElement)Le("ActivityCancel")).Visibility == Visibility.Visible;
        public string Comando => (string)Le("_command");
        public ServerItem Espera => (ServerItem)Le("_slotServer");
    }

    /// <summary>Deixa correr o que está na fila do fio (as continuações dos await), sem esperar por nada.</summary>
    static void Corre(int ms = 60)
    {
        var frame = new DispatcherFrame();
        var fim = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(ms) };
        fim.Tick += (_, _) => { fim.Stop(); frame.Continue = false; };
        fim.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Corre até <paramref name="pronto"/> ou ao fim do tempo.</summary>
    static bool Ate(Func<bool> pronto, int ms = 4000)
    {
        for (var t = Environment.TickCount64; Environment.TickCount64 - t < ms;) { if (pronto()) return true; Corre(20); }
        return pronto();
    }

    /// <summary>As cores que a app lê em Application.Current (Ui), enquanto dura um cenário: null volta a não haver app nenhuma.</summary>
    static void App(ResourceDictionary r)
    {
        const BindingFlags f = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var app = r == null ? null : RuntimeHelpers.GetUninitializedObject(typeof(Application));
        if (app != null) typeof(Application).GetField("_resources", f)!.SetValue(app, r);
        typeof(Application).GetField("_appInstance", f)!.SetValue(null, app);
    }

    static void Processos(params string[] abertos) =>
        typeof(SessionProcesses).GetField("_seen", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, abertos.Select(n => (n, SessionProcesses.Current)).ToList());

    /// <summary>Um cenário no seu fio, com o CS2 aberto (só ele). Um erro conta como falha, e os outros correm na mesma.</summary>
    static readonly List<string> Diz = new();
    static void Cenario(Action<string, bool, string> check, string nome, Action<Cena> corre)
    {
        Exception erro = null;
        Diz.Clear();
        void Nota(LogEntry e) { lock (Diz) Diz.Add(e.Text); }
        Log.Added += Nota;
        var fio = new Thread(() =>
        {
            var ro = Paths.ReadOnly;
            Paths.ReadOnly = true;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                using (SessionProcesses.Reuse())
                {
                    typeof(SessionProcesses).GetField("_seenAt", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, Environment.TickCount64 + 600_000);
                    Processos("cs2");
                    corre(new Cena());
                }
            }
            catch (Exception ex) { erro = ex; }
            finally
            {
                typeof(Steam).GetField("OpensInstead", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
                App(null);
                Paths.ReadOnly = ro;
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        fio.SetApartmentState(ApartmentState.STA);
        fio.Start();
        fio.Join();
        Log.Added -= Nota;
        if (erro != null) check("Entradas: " + nome, false, string.Join(" ", erro.ToString().Split('\n').Where(l => !l.Contains("System.Windows") && !l.Contains("MS.Internal") && !l.Contains("RuntimeMethod")).Take(9).Select(l => l.Trim())));
    }

    public static void Run(Action<string, bool, string> check)
    {
        _ = Application.Current;
        Cenario(check, "um Join normal", c =>
        {
            var t = c.Join(c.SA);
            Ate(() => c.Enviados.Count > 0);
            check("Entradas: um Join de um clique chega ao CS2, uma vez", c.Enviados.Count == 1 && c.Enviados[0].EndsWith(A), string.Join(" | ", c.Enviados) + " " + string.Join(" / ", Diz.TakeLast(6)));
        });
        ServidorCheio(check);
        Limpa();
    }

    // ------------------------------------------------------------ "The server is full": a app volta a tentar sozinha de 15 em 15 s

    static void ServidorCheio(Action<string, bool, string> check)
    {
        void Caso(string nome, bool entra, Action<Cena> meio) => Cenario(check, nome, c =>
        {
            c.Join(c.SA);
            Ate(() => c.Enviados.Count > 0 && c.Comando == null);
            c.Cheio(c.SA);
            var antes = c.Enviados.Count(x => x.Contains(A));
            meio(c);
            for (var i = 0; i < 10; i++) c.Passa();
            Ate(() => c.Enviados.Count(x => x.Contains(A)) > antes, entra ? 4000 : 150);
            var depois = c.Enviados.Count(x => x.Contains(A)) - antes;
            check("Entradas: cheio, " + nome, depois == (entra ? 1 : 0), $"mais {depois}: {string.Join(" | ", c.Enviados)}");
        });

        Caso("ninguém disse nada: a app volta a tentar", true, _ => { });
        Caso("Join noutro servidor antes dos 15 s: já não volta ao primeiro", false, c => { c.Join(c.SB); Ate(() => c.Enviados.Any(x => x.Contains(B)) && c.Comando == null); });
        Caso("Join noutro servidor, cancelado a meio: também não", false, c => { c.Rede(presa: true); c.Join(c.SB); c.Cancela(); c.SoltaRede(); Corre(); });
        Caso("a espera por vaga começada depois e cancelada: já não entra", false, c => { c.M("StartSlotWait", c.SA); c.M("SlotCancel_Click", null, null); });
        Caso("o CS2 fechou e abriu outra vez: já não entra", false, c =>
        {
            Processos("nada");
            c.M("LeftCs2");
            Processos("cs2");
        });
        Caso("o CS2 já está nesse servidor: não entra outra vez por cima", false, c =>
        {
            c.Poe("_consoleServer", A);
            c.Poe("_joinedAt", DateTime.Now.AddSeconds(1));
        });
        Caso("a app a fechar: já não entra", false, c => c.Poe("_closeBusy", true));
        Caso("o PC adormeceu: já não entra", false, c => c.M("OnPowerModeChanged", null, new Microsoft.Win32.PowerModeChangedEventArgs(Microsoft.Win32.PowerModes.Suspend)));
        Caso("duas recusas seguidas (a pessoa carregou outra vez): uma só tentativa", true, c =>
        {
            c.Join(c.SA);
            Ate(() => c.Enviados.Count > 1 && c.Comando == null);
            c.Enviados.RemoveAt(0);
            c.Cheio(c.SA);
        });
    }
}
