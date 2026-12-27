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
        /// <summary>Quantas vezes a app quis fechar o CS2. Pára aí: nunca chega à Steam deste PC.</summary>
        public int Fechou;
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
                    || new[] { "_kicks", "_toasts", "_appJoin", "_watchSaid", "_askBackoff", "_cs2Console", "_joinWatch", "_netReport", "_match", "_steamLog", "_slotGate", "_cs2Exits", "_cs2Watched", "_download" }.Contains(f.Name);
                if (!peca || t.GetConstructor(Type.EmptyTypes) == null) continue;
                try { f.SetValue(W, Activator.CreateInstance(t)); } catch (TargetInvocationException) { }
                if (f.GetValue(W) is DispatcherTimer relogio) relogio.Interval = TimeSpan.FromDays(1);   // nenhum bate sozinho: o teste chama o que ele faria
            }
            var r = new ResourceDictionary { Source = new Uri("pack://application:,,,/" + typeof(MainWindow).Assembly.GetName().Name + ";component/Theme.xaml") };
            W.Resources = r;
            App(r);
            Poe("_s", new Settings { Mode = "home", CommandSounds = false, SteamOnEgress = false, PartConfigs = false });   // nunca chega às configs das contas deste PC
            ((Grid)Le("Dialog")).Visibility = Visibility.Collapsed;
            ((UIElement)Le("ProgressPanel")).Visibility = Visibility.Collapsed;
            ((UIElement)Le("SlotBar")).Visibility = Visibility.Collapsed;
            ((UIElement)Le("ActivityCancel")).Visibility = Visibility.Collapsed;
            var lista = (ObservableCollection<ServerItem>)Le("_servers");
            lista.Add(SA);
            lista.Add(SB);
            Poe("_serverView", CollectionViewSource.GetDefaultView(lista));
            Poe("_last", new GuardReport { EffectiveMode = "home", PcDefaultIndex = 1, Adapters = [new Adapter { Index = 1, LocalIp = "127.0.0.1", Up = true }] });
            Poe("_cs2", new Cs2Launch(() => DateTime.Now, () => { Fechou++; throw new InvalidOperationException("o teste não fecha o CS2 nem a Steam deste PC"); }, () => false));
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

    /// <summary>As cores que a app lê em Application.Current (Ui), enquanto dura um cenário: null repõe o que havia.</summary>
    static object _appAntes;
    static void App(ResourceDictionary r)
    {
        const BindingFlags f = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var app = r == null ? null : RuntimeHelpers.GetUninitializedObject(typeof(Application));
        if (app != null) typeof(Application).GetField("_resources", f)!.SetValue(app, r);
        var campo = typeof(Application).GetField("_appInstance", f)!;
        if (r != null) { _appAntes = campo.GetValue(null); campo.SetValue(null, app); }
        else campo.SetValue(null, _appAntes);
    }

    static void Processos(params string[] abertos) =>
        typeof(SessionProcesses).GetField("_seen", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, abertos.Select(n => (n, SessionProcesses.Current)).ToList());

    /// <summary>Um cenário no seu fio, com o CS2 aberto (só ele). Um erro conta como falha, e os outros correm na mesma.</summary>
    static readonly List<string> Diz = new();
    static List<string> Ditas(int ultimas) { lock (Diz) return Diz.TakeLast(ultimas).ToList(); }
    static void Cenario(Action<string, bool, string> check, string nome, Action<Cena> corre)
    {
        Exception erro = null;
        lock (Diz) Diz.Clear();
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
            check("Entradas: um Join de um clique chega ao CS2, uma vez", c.Enviados.Count == 1 && c.Enviados[0].EndsWith(A), string.Join(" | ", c.Enviados) + " " + string.Join(" / ", Ditas(6)));
        });
        Regra(check);
        ServidorCheio(check);
        AMeio(check);
        Vaga(check);
        Automacoes(check);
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
            c.M("LeftCs2", true);
            Processos("cs2");
        });
        Caso("o CS2 já está nesse servidor: não entra outra vez por cima", false, c =>
        {
            c.Poe("_consoleServer", A);
            c.Poe("_joinedAt", DateTime.Now.AddSeconds(1));
        });
        Caso("a app a fechar: já não entra", false, c => c.Poe("_closeBusy", true));
        Caso("a pergunta de fechar a app no ecrã, e a pessoa fica: a app volta a tentar", true, c =>
        {
            c.Poe("_closeAsking", true);
            ((UIElement)c.Le("Dialog")).Visibility = Visibility.Visible;
            c.Passa();
            c.Passa();
            c.Poe("_closeAsking", false);
            ((UIElement)c.Le("Dialog")).Visibility = Visibility.Collapsed;
        });
        Caso("o PC adormeceu: já não entra", false, c => c.M("OnPowerModeChanged", null, new Microsoft.Win32.PowerModeChangedEventArgs(Microsoft.Win32.PowerModes.Suspend)));
        Caso("duas recusas seguidas (a pessoa carregou outra vez): uma só tentativa", true, c =>
        {
            c.Join(c.SA);
            Ate(() => c.Enviados.Count > 1 && c.Comando == null);
            c.Enviados.RemoveAt(0);
            c.Cheio(c.SA);
        });
    }

    // ------------------------------------------------------------ A regra, sozinha

    static void Regra(Action<string, bool, string> check)
    {
        const string x = A;
        JoinOver Porque(Action<JoinIntents> antes, Action<JoinIntents> depois, JoinNow agora = default, bool sozinho = false, bool casa = true, string onde = null, AutoSetup auto = null, bool abre = false, long ha = 60_000)
        {
            var j = new JoinIntents();
            antes?.Invoke(j);
            var pedido = new JoinIntent(x, onde, casa) { ByItself = sozinho, Auto = auto, OpensCs2 = abre, AskedMs = Environment.TickCount64 - ha };
            depois?.Invoke(j);
            return j.WhyNot(pedido, agora);
        }
        check("Intenção: um crash não acaba com um Join de um clique, só com o que a app mandaria sozinha",
            Porque(null, j => j.End(JoinOver.Crashed)) == JoinOver.None && Porque(null, j => j.End(JoinOver.Crashed), sozinho: true) == JoinOver.Crashed, "");
        var acabam = new[] { JoinOver.Cancelled, JoinOver.Slept, JoinOver.OtherJoin, JoinOver.LeftGame };
        check("Intenção: Cancel, sono, outro Join e fechar o CS2 acabam com o que foi pedido antes, nunca com o que se pede depois",
            acabam.All(r => Porque(null, j => j.End(r)) == r && Porque(j => j.End(r), null) == JoinOver.None), "");
        check("Intenção: um CS2 que fecha nos 10 s a seguir a um clique já estava a fechar; o que a app manda sozinha não tem essa folga",
            Porque(null, j => j.End(JoinOver.LeftGame), ha: 3000) == JoinOver.None && Porque(null, j => j.End(JoinOver.LeftGame), ha: 3000, sozinho: true) == JoinOver.LeftGame, "");
        check("Intenção: um CS2 que a própria app fecha ou abre para entrar não conta como sair do jogo", Porque(null, j => j.End(JoinOver.LeftGame), abre: true) == JoinOver.None, "");
        check("Intenção: pedida pelo telemóvel nunca sai pela rede de casa; pedida em casa sai",
            Porque(null, null, new(Home: true), casa: false) == JoinOver.Protection && Porque(null, null, new(Home: true)) == JoinOver.None && Porque(null, null, new(PhoneLost: true), casa: false) == JoinOver.Protection, "");
        check("Intenção: do sítio onde se pediu, do menu ou já no servidor entra; de outro sítio não",
            Porque(null, null, new(Place: B), onde: B) == JoinOver.None && Porque(null, null, new(Place: null), onde: B) == JoinOver.None && Porque(null, null, new(Place: x), onde: B) == JoinOver.None
            && Porque(null, null, new(Place: Fora), onde: B) == JoinOver.Elsewhere && Porque(null, null, new(Place: JoinLook.Valve)) == JoinOver.Elsewhere && Porque(null, null, new(Place: JoinLook.Valve), onde: JoinLook.Valve) == JoinOver.None, "");
        check("Intenção: a app a fechar ou o comando cancelado param tudo, e uma automation desligada a dela",
            Porque(null, null, new(Closing: true)) == JoinOver.Closing && Porque(null, null, new(Cancelled: true)) == JoinOver.Cancelled
            && Porque(null, null, auto: new AutoSetup { On = false }) == JoinOver.TurnedOff && Porque(null, null, auto: new AutoSetup { On = true }) == JoinOver.None, "");
        check("Intenção: o que a pessoa fez na app não precisa de aviso; o resto diz o que aconteceu",
            new[] { JoinOver.Cancelled, JoinOver.OtherJoin, JoinOver.Closing, JoinOver.TurnedOff, JoinOver.None }.All(r => MainWindow.JoinOverText("Um", r) == null)
            && new[] { JoinOver.LeftGame, JoinOver.Elsewhere, JoinOver.Slept, JoinOver.Protection }.All(r => MainWindow.JoinOverText("Um", r)?.Contains("Um") == true), "");
    }

    // ------------------------------------------------------------ Um Join já a correr: cancelar, ou mudar de ideias, em cada instante

    static void AMeio(Action<string, bool, string> check)
    {
        // Cada um pára o Join à espera da rede, muda uma coisa, e solta-o
        void Caso(string nome, bool entra, Action<Cena> meio) => Cenario(check, nome, c =>
        {
            c.Rede(presa: true);
            var t = c.Join(c.SA);
            meio(c);
            c.SoltaRede();
            Ate(() => c.Comando == null);
            var foi = c.Enviados.Count(x => x.Contains(A));
            check("Entradas: a meio, " + nome, foi == (entra ? 1 : 0) && c.Comando == null, $"{string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(5))}");
        });
        void Consola(Cena c, string onde) => Escreve(c.W, DateTime.Now.AddSeconds(1), Ligado(onde));

        Caso("ninguém disse nada: entra", true, _ => { });
        Caso("o CS2 muda de mapa no servidor pedido ou volta ao menu: entra", true, c => Consola(c, "loopback:1"));
        Cenario(check, "Cancel na verificação da rede", c =>
        {
            c.Rede(presa: true);
            c.Join(c.SA);
            var tinha = c.TemCancel;
            c.Cancela();
            var acabou = Ate(() => c.Comando == null, 500);
            c.SoltaRede();
            Corre(200);
            check("Entradas: a meio, o Cancel vê-se logo e acaba o Join na hora, sem esperar pela rede", tinha && acabou && c.Enviados.Count == 0, $"Cancel {tinha}, acabou {acabou}, {string.Join(" | ", c.Enviados)}");
        });
        Cenario(check, "outro Join por cima", c =>
        {
            c.Rede(presa: true);
            c.Join(c.SA);
            c.Join(c.SB);
            Ate(() => (c.Le("_commandStep") as string)?.Contains("Dois") == true, 1500);
            c.SoltaRede();
            Ate(() => c.Enviados.Count > 0 && c.Comando == null);
            check("Entradas: a meio, um Join noutro servidor fica com o lugar do primeiro", c.Enviados.Count == 1 && c.Enviados[0].EndsWith(B), string.Join(" | ", c.Enviados));
        });
        Cenario(check, "Cancel com o servidor a responder", c =>
        {
            using var mudo = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));   // recebe e nunca responde
            var s = new ServerItem { Ip = "127.0.0.1", Port = ((System.Net.IPEndPoint)mudo.Client.LocalEndPoint).Port, Label = "Mudo" };
            c.Join(s);
            var tinha = Ate(() => mudo.Available > 0, 1000) && c.TemCancel;
            c.Cancela();
            Ate(() => c.Comando == null);
            check("Entradas: a meio, Cancel enquanto o servidor é perguntado", tinha && c.Enviados.Count == 0, $"Cancel {tinha}, {string.Join(" | ", c.Enviados)}");
        });
        Caso("o CS2 foi para outro servidor: não o tira de lá", false, c => Consola(c, Fora));
        Caso("o CS2 foi para um jogo da Valve: não o tira de lá", false, c => Escreve(c.W, DateTime.Now.AddSeconds(1), "[Client] CL:  Connected to '=[A:1:801634312:53137]'"));
        Caso("o CS2 entrou nesse servidor por si: o Join segue", true, c => Consola(c, A));
        Caso("Quit carregado: já não entra", false, c => c.Poe("_quitting", true));
        Cenario(check, "a pergunta de fecho", c =>
        {
            // "Turn off protection when closing", com o CS2 aberto: o X pergunta antes de desligar a proteção
            Protegido(c);
            c.S.CleanupOnExit = true;
            c.Rede(presa: true);
            c.Join(c.SA);
            var x = new System.ComponentModel.CancelEventArgs();
            c.M("OnClosing", null, x);
            var pergunta = Ate(() => ((UIElement)c.Le("Dialog")).Visibility == Visibility.Visible, 1500);
            c.SoltaRede();
            Ate(() => c.Comando == null);
            check("Entradas: a meio, com a pergunta de fechar a app no ecrã: já não entra", pergunta && x.Cancel && c.Enviados.Count == 0, $"pergunta {pergunta}, {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(4))}");
        });
        Caso("a app a desligar a proteção para fechar: já não entra", false, c => c.Poe("_restored", true));
        Caso("o PC adormeceu: já não entra", false, c => c.M("OnPowerModeChanged", null, new Microsoft.Win32.PowerModeChangedEventArgs(Microsoft.Win32.PowerModes.Suspend)));
        Caso("o CS2 estava a fechar no clique: o Join segue", true, c => c.M("LeftCs2", true));
        Cenario(check, "proteção desligada a meio", c =>
        {
            Protegido(c);
            c.Rede(presa: true);
            c.Join(c.SA);
            c.Poe("_protOn", false);   // com "Use the app with protection off", a app passa a contar como em casa de propósito
            c.SoltaRede();
            Ate(() => c.Comando == null);
            check("Entradas: a meio, a proteção desligada: o Join pedido pelo telemóvel não sai com o IP de casa", c.Enviados.Count == 0, string.Join(" | ", c.Enviados));
        });
        Cenario(check, "protegido", c =>
        {
            Protegido(c);
            c.Join(c.SA);
            Ate(() => c.Enviados.Count > 0);
            check("Entradas: a meio, com a proteção ligada o Join sai pelo telemóvel como sempre", c.Enviados.Count == 1, string.Join(" | ", Ditas(5)));
        });
        Cenario(check, "A e logo B", c =>
        {
            c.Join(c.SA);
            Ate(() => c.Enviados.Count > 0 && c.Comando == null);
            c.Rede(presa: true);
            c.Join(c.SB);
            Consola(c, A);   // o CS2 ainda ia a caminho do primeiro
            c.SoltaRede();
            Ate(() => c.Comando == null);
            check("Entradas: a meio, Join num servidor e logo noutro: chegar ao primeiro não anula o segundo", c.Enviados.Count == 2 && c.Enviados[1].EndsWith(B), string.Join(" | ", c.Enviados));
        });
        Cenario(check, "voltar ao primeiro depois de sair dele", c =>
        {
            c.Join(c.SA);
            Ate(() => c.Enviados.Count > 0 && c.Comando == null);
            c.Poe("_joinedAt", DateTime.Now.AddSeconds(1));   // chegou lá, e voltou ao menu
            c.Rede(presa: true);
            c.Join(c.SB);
            Consola(c, A);
            c.SoltaRede();
            Ate(() => c.Comando == null);
            check("Entradas: a meio, voltar por ti ao servidor de onde já tinhas saído conta como a escolha mais nova", c.Enviados.Count == 1, string.Join(" | ", c.Enviados));
        });
        Cenario(check, "reinício da Steam", c =>
        {
            _ = (Task)c.M("RunCommand", "Join", "x", (Func<Task<bool>>)(() =>
            {
                c.Poe("_wanted", new JoinIntent(A, null, home: true));
                Consola(c, Fora);
                return (Task<bool>)c.M("RestartSteamAndConnect", c.SA);
            }));
            Ate(() => c.Comando == null);
            check("Entradas: a meio, reiniciar a Steam não fecha o CS2 se entretanto foste para outro jogo", c.Fechou == 0 && c.Enviados.Count == 0, $"fechou {c.Fechou}");
        });
        Cenario(check, "crash e sim", c =>
        {
            // o CS2 crasha com a pergunta do crash por responder, e a resposta é que sim
            Processos("nada");
            c.Poe("_cs2CrashAt", DateTime.Now.AddMinutes(-5).AddSeconds(3));
            c.Poe("_cs2CrashServer", A);
            c.Join(c.SA);
            var pergunta = Ate(() => ((UIElement)c.Le("Dialog")).Visibility == Visibility.Visible);
            c.M("LeftCs2", true);
            typeof(JoinIntent).GetField("<AskedMs>k__BackingField", Inst).SetValue(c.Le("_wanted"), Environment.TickCount64 - 60_000);
            c.M("DialogOk_Click", null, null);
            Processos("cs2");
            Ate(() => c.Enviados.Count > 0 || c.Comando == null, 6000);
            check("Entradas: a meio, \"Wait and join\" depois de um crash entra: o sim é mais novo do que o CS2 ter fechado", pergunta && c.Enviados.Count == 1, $"pergunta {pergunta}, {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(4))}");
        });
        Cenario(check, "envio acaba a espera", c =>
        {
            c.M("StartSlotWait", c.SA);
            c.M("NoteJoinSent", c.SB);
            check("Entradas: qualquer entrada enviada acaba a espera por vaga, também a que vem depois de reiniciar a Steam", c.Espera == null, "");
        });
        Caso("o CS2 fechado entretanto e a app a fechar: nem o CS2 se abre", false, c => { Processos("nada"); c.Poe("_quitting", true); });
        Cenario(check, "o CS2 aberto só depois do Cancel", c =>
        {
            Processos("nada");
            c.Rede(presa: true);
            c.Join(c.SA);
            c.Cancela();
            c.SoltaRede();
            Corre(200);
            check("Entradas: a meio, com o CS2 fechado o Cancel não deixa a app abri-lo", c.Enviados.Count == 0, string.Join(" | ", c.Enviados));
        });
        // O Cancel da barra da vaga é o da espera: não leva atrás o que a pessoa pediu para outro servidor, que tem o seu Cancel no topo
        void Barra(string nome, bool entra, Func<Cena, ServerItem> espera) => Cenario(check, "Cancel na barra da vaga", c =>
        {
            c.M("StartSlotWait", espera(c));
            c.Rede(presa: true);
            c.Join(c.SA);
            c.M("SlotCancel_Click", null, null);
            c.SoltaRede();
            Ate(() => c.Comando == null);
            check("Entradas: a meio, " + nome, c.Espera == null && c.Enviados.Count == (entra ? 1 : 0), $"{string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(4))}");
        });
        Barra("Cancel na barra da vaga de outro servidor: o teu Join segue", true, c => c.SB);
        Barra("Cancel na barra da vaga do mesmo servidor: não entra", false, c => c.SA);
        Troca(check);
        Menu(check);
    }

    /// <summary>Change IP &amp; rejoin e Next account, com o RunSwitch de verdade: em casa de propósito, onde o passo do IP fica de fora.</summary>
    static void Troca(Action<string, bool, string> check)
    {
        void Caso(string nome, bool entra, Action<Cena> meio, bool automation = false, Action<Cena> inicio = null) => Cenario(check, nome, c =>
        {
            inicio?.Invoke(c);
            Protegido(c);
            c.Poe("_protOn", false);
            c.S.LastServer = A;
            c.S.LastServerAt = DateTime.Now.AddMinutes(-1);
            c.Rede(presa: true);
            AutoDone fim = null;
            Task t = automation ? Passo(c, new AutoStep(AutoCatalog.ChangeIpRejoin, AutoLevel.CutsConnection), new AutoSetup { Id = "t", On = true }, new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = A, Kick = KickKind.Vpn })
                : (Task)c.M("ChangeIpAndRejoin", "Button");
            Corre();
            var comecou = c.Comando != null && c.Le("_wanted") != null;
            meio(c);
            c.SoltaRede();
            Ate(() => c.Comando == null && t.IsCompleted);
            if (t is Task<AutoDone> { IsCompleted: true } passo) fim = passo.Result;
            var foi = c.Enviados.Count(x => x.Contains(A));
            check("Entradas: Change IP & rejoin, " + nome, comecou && foi == (entra ? 1 : 0) && (!automation || entra || fim is { Ok: false, Stop: true }), $"começou {comecou}, {fim}, {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(6))}");
        });
        // Next account: "meio" é com o comando já a correr (o instante do passo do IP), antes de a troca fechar o CS2
        void Conta(string nome, bool troca, bool entra, Action<Cena> meio, bool automation = true, Action<Cena> inicio = null) => Cenario(check, nome, c =>
        {
            Protegido(c);
            c.Poe("_protOn", false);
            c.S.LastServer = A;
            c.S.LastServerAt = DateTime.Now.AddMinutes(-1);
            c.Poe("_bannedIpSig", "");   // nenhum servidor baniu este IP: nada a escrever na Firewall
            c.S.SwitchIp = false;
            c.S.SwitchAccount = c.S.SwitchRejoin = true;
            var contas = (List<AccountItem>)c.Le("_accounts");
            contas.Add(new AccountItem(new LocalAccount("76561198000000901", "um", "um", false, 0), new AccountMeta()) { Active = true });
            contas.Add(new AccountItem(new LocalAccount("76561198000000902", "dois", "dois", false, 0), new AccountMeta()));
            var trocas = 0;
            c.Poe("_logIn", (Func<AccountItem, Task<bool>>)(_ =>
            {
                // o que o SwitchTo faz ao CS2: fecha-o, e a app sabe que foi ela
                trocas++;
                Processos("nada");
                return Task.FromResult(true);
            }));
            inicio?.Invoke(c);
            // o botão do rejoin apaga-se quando o comando começa: é aí que a pessoa se mexe
            var feito = false;
            ((UIElement)c.Le("RejoinBtn")).IsEnabledChanged += (_, e) => { if (feito || (bool)e.NewValue) return; feito = true; meio(c); };
            AutoDone fim = null;
            Task t = automation ? Passo(c, new AutoStep(AutoCatalog.NextAccount, AutoLevel.CutsConnection), new AutoSetup { Id = "t", On = true }, new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = A, Kick = KickKind.Ban })
                : (Task)c.M("QuickSwitch", "Button");
            Ate(() => c.Enviados.Count > 0 || c.Comando == null && t.IsCompleted, 3000);
            c.Cancela();
            Ate(() => c.Comando == null && t.IsCompleted);
            if (t is Task<AutoDone> { IsCompleted: true } passo) fim = passo.Result;
            check("Entradas: Next account, " + nome, feito && trocas == (troca ? 1 : 0) && c.Enviados.Count > 0 == entra && (!automation || entra || fim is { Ok: false, Stop: true }),
                $"meio {feito}, trocas {trocas}, {fim}, {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(6))}");
        });
        void Consola(Cena c, string onde) => Escreve(c.W, DateTime.Now.AddSeconds(1), Ligado(onde));
        void Fecha(Cena c, int ha)
        {
            typeof(JoinIntent).GetField("<AskedMs>k__BackingField", Inst).SetValue(c.Le("_wanted"), Environment.TickCount64 - ha);
            c.M("LeftCs2", true);
        }
        Caso("ninguém disse nada: volta ao servidor", true, _ => { });
        Caso("Cancel na barra de uma vaga noutro servidor: volta na mesma", true, c => { c.M("StartSlotWait", c.SB); c.M("SlotCancel_Click", null, null); });
        Caso("Cancel no topo: não volta", false, c => c.Cancela());
        Caso("a pessoa fechou o CS2 entretanto: não o abre", false, c => Fecha(c, 60_000));
        Caso("a pessoa foi para outro servidor: não a tira de lá", false, c => Consola(c, Fora));
        Caso("de uma automation, ninguém disse nada: volta ao servidor", true, _ => { }, automation: true);
        Caso("de uma automation, a pessoa foi para outro servidor: não a tira de lá, e não conta como falha", false, c => Consola(c, Fora), automation: true);
        Caso("de uma automation, a pessoa está num jogo da Valve: não a tira de lá, e não conta como falha", false, c => Escreve(c.W, DateTime.Now.AddSeconds(1), "[Client] CL:  Connected to '=[A:1:801634312:53137]'"), automation: true);
        const string valve = "[Client] CL:  Connected to '=[A:1:801634312:53137]'";
        Conta("de uma automation, ninguém disse nada: troca e volta ao servidor", true, true, _ => { });
        Conta("de uma automation, a pessoa foi para outro servidor: não lhe fecha o CS2", false, false, c => Consola(c, Fora));
        Conta("de uma automation, a pessoa entrou num jogo da Valve: não lhe fecha o CS2", false, false, c => Escreve(c.W, DateTime.Now.AddSeconds(1), valve));
        Conta("de uma automation, já num jogo da Valve que a app ainda não leu: não lhe fecha o CS2", false, false, _ => { }, inicio: c => Escreve(c.W, DateTime.Now.AddSeconds(1), valve));
        Conta("de uma automation, a pessoa fechou o CS2 antes da troca: troca, mas não o abre para entrar", true, false, c => { Processos("nada"); c.M("LeftCs2", true); });
        Conta("de um clique, ninguém disse nada: troca e volta ao servidor", true, true, _ => { }, automation: false);
        Conta("de um clique, a pessoa fechou o CS2, que a troca fecha na mesma: troca e entra", true, true, c => { Processos("nada"); c.M("LeftCs2", true); }, automation: false);
        Conta("de um clique, a pessoa foi para outro servidor entretanto: não lhe fecha o CS2", false, false, c => Consola(c, Fora), automation: false);
        Caso("de uma automation, já num jogo da Valve que a app ainda não leu: não a tira de lá, e não conta como falha", false, _ => { }, automation: true, inicio: c => Escreve(c.W, DateTime.Now.AddSeconds(1), valve));
        Caso("de uma automation, a pessoa fechou o CS2: não o abre, e não conta como falha", false, c => { Processos("nada"); c.M("LeftCs2", true); }, automation: true);
    }

    /// <summary>A jogar pelo telemóvel: proteção ligada, a rota do servidor confirmada, e a opção de usar a app com ela desligada.</summary>
    static void Protegido(Cena c)
    {
        c.S.Mode = "servers";
        c.S.UseWithProtectionOff = true;
        c.Poe("_protOn", true);
        c.Poe("_cDiff", new CheckItem { Title = "x" });
        c.SA.Protected = true;
        var tel = new Adapter { Index = 2, LocalIp = "127.0.0.1", Up = true, IsPhone = true };
        c.Poe("_last", new GuardReport { EffectiveMode = "servers", PcDefaultIndex = 1, Egress = tel, Adapters = [new Adapter { Index = 1, LocalIp = "127.0.0.1", Up = true }, tel] });
    }

    /// <summary>A espera pelo menu do CS2 que a app abriu (ou que ainda carrega): o Join só sai se o CS2 ainda é o dessa espera.</summary>
    static void Menu(Action<string, bool, string> check)
    {
        void Caso(string nome, bool entra, bool jaAberto, Action<Cena> meio) => Cenario(check, nome, c =>
        {
            Processos(jaAberto ? "cs2" : "nada");
            c.Poe("_cs2MenuSeen", false);
            var log = Cs2Console.LogPath(c.S.Cs2Path);
            var cauda = new ConsoleTail();
            cauda.StartAt(log);
            _ = (Task)c.M("RunCommand", "Join", "x", (Func<Task<bool>>)(() =>
            {
                c.Poe("_wanted", new JoinIntent(A, null, home: true) { OpensCs2 = !jaAberto });
                return (Task<bool>)c.M("ConnectWhenMenuReady", c.SA, log, cauda, false, jaAberto);
            }));
            Corre();
            meio(c);
            Ate(() => c.Comando == null, 12000);
            check("Entradas: à espera do menu, " + nome, c.Enviados.Count == (entra ? 1 : 0) && c.Comando == null, $"{string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(3))}");
        });
        void NoMenu(Cena c) { Escreve(c.W, DateTime.Now, Ligado("loopback:1")); }

        Caso("o CS2 abre e chega ao menu: entra", true, false, c => { Processos("cs2"); NoMenu(c); });
        Caso("fechado por quem joga e aberto outra vez: não entra", false, false, c =>
        {
            Processos("cs2");
            Corre(1300);
            Processos("nada");
            Ate(() => c.Comando == null, 7000);
            Processos("cs2");
            NoMenu(c);
            Corre(300);
        });
        Caso("Cancel já com o menu à vista: não entra", false, false, c => { Processos("cs2"); NoMenu(c); Corre(1600); c.Cancela(); });
        Caso("o CS2 a carregar foi parar a outro servidor: não o tira de lá", false, true, c =>
        {
            Escreve(c.W, DateTime.Now, Ligado(Fora));
            c.Poe("_cs2MenuSeen", true);
        });
    }

    // ------------------------------------------------------------ Wait for a slot, na página Servers

    /// <summary>Um servidor de mentira neste PC: responde com os jogadores que lhe dizem, e pode calar-se.</summary>
    sealed class Servidor : IDisposable
    {
        readonly System.Net.Sockets.UdpClient _u = new(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        public volatile int Jogadores = 10;
        /// <summary>Enquanto não é null, a pergunta espera por ele.</summary>
        public volatile ManualResetEventSlim Prende;
        public int Perguntas;
        public ServerItem Item { get; }

        public Servidor()
        {
            Item = new ServerItem { Ip = "127.0.0.1", Port = ((System.Net.IPEndPoint)_u.Client.LocalEndPoint).Port, Label = "Um" };
            _ = Task.Run(async () =>
            {
                byte[] Texto(string t) => System.Text.Encoding.UTF8.GetBytes(t + "\0");
                byte[] ff = [0xFF, 0xFF, 0xFF, 0xFF];
                try
                {
                    while (true)
                    {
                        var r = await _u.ReceiveAsync();
                        Interlocked.Increment(ref Perguntas);
                        Prende?.Wait(5000);
                        byte[] resposta = r.Buffer[4] == 0x54
                            ? [.. ff, 0x49, 17, .. Texto("Um"), .. Texto("de_mirage"), .. Texto("csgo"), .. Texto("CS2"), 0xDA, 0x02, (byte)Jogadores, 10, 0]
                            : [.. ff, 0x44, 0];
                        await _u.SendAsync(resposta, r.RemoteEndPoint);
                    }
                }
                catch (Exception e) when (e is ObjectDisposedException or System.Net.Sockets.SocketException) { }
            });
        }
        public void Dispose() => _u.Dispose();
    }

    static void Vaga(Action<string, bool, string> check)
    {
        // A espera começa com o servidor cheio, muda uma coisa, abre uma vaga, e a app volta a perguntar-lhe
        void Caso(string nome, bool entra, bool continua, Action<Cena, Servidor> meio, Action<Cena> inicio = null) => Cenario(check, nome, c =>
        {
            using var srv = new Servidor();
            ((ObservableCollection<ServerItem>)c.Le("_servers")).Add(srv.Item);
            inicio?.Invoke(c);
            c.M("StartSlotWait", srv.Item);
            ((CheckBox)c.Le("SlotAutoBox")).IsChecked = true;
            Volta(c);
            var cheio = c.Enviados.Count == 0 && c.Espera == srv.Item;
            meio(c, srv);
            srv.Jogadores = 9;
            Volta(c);
            Ate(() => c.Enviados.Count > 0 && c.Comando == null, entra ? 4000 : 250);
            var barra = ((UIElement)c.Le("SlotBar")).Visibility == Visibility.Visible;
            if (entra) check("Entradas: vaga, " + nome + " direto ao CS2, sem ficar guardada na janela Game Info da Steam",
                c.Enviados.All(x => x.StartsWith("steam://rungame/730/")) && !Ditas(200).Any(x => x.Contains("Game Info")), string.Join(" | ", c.Enviados));
            check("Entradas: vaga, " + nome, cheio && c.Enviados.Count == (entra ? 1 : 0) && (c.Espera != null) == continua && barra == continua,
                $"cheio {cheio}, espera {c.Espera != null}, barra {barra}, {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(5))}");
        });
        void Volta(Cena c) { var t = (Task)c.M("SlotCheck"); Ate(() => t.IsCompleted, 6000); Corre(); }
        void Antiga(Cena c) => typeof(JoinIntent).GetField("<AskedMs>k__BackingField", Inst).SetValue(c.Le("_slotWanted"), Environment.TickCount64 - 60_000);

        Caso("a vaga abre: entra", true, false, (_, _) => { });
        Caso("Cancel: não entra", false, false, (c, _) => c.M("SlotCancel_Click", null, null));
        Caso("Cancel enquanto o servidor responde: não entra", false, false, (c, srv) =>
        {
            srv.Jogadores = 9;
            using var prende = new ManualResetEventSlim();
            srv.Prende = prende;
            var antes = srv.Perguntas;
            var t = (Task)c.M("SlotCheck");
            Ate(() => srv.Perguntas > antes, 1000);
            c.M("SlotCancel_Click", null, null);
            srv.Prende = null;
            prende.Set();
            Ate(() => t.IsCompleted);
        });
        Caso("Cancel no topo, já com o Join da vaga a correr: não entra", false, false, (c, srv) =>
        {
            srv.Jogadores = 9;
            c.Rede(presa: true);
            var t = (Task)c.M("SlotCheck");
            Ate(() => c.Comando != null);
            c.Cancela();
            c.SoltaRede();
            Ate(() => t.IsCompleted);
        });
        Caso("Cancel no topo de um Join noutro servidor: também acaba a espera", false, false, (c, _) => { c.Rede(presa: true); c.Join(c.SB); c.Cancela(); c.SoltaRede(); Ate(() => c.Comando == null); });
        Caso("a pessoa fecha o CS2: a espera acaba", false, false, (c, _) => { Antiga(c); c.M("LeftCs2", true); });
        Caso("o CS2 fechou logo a seguir ao clique (já podia estar a fechar): a espera fica, mas só avisa da vaga", false, true, (c, _) => c.M("LeftCs2", true));
        Caso("o CS2 crashou logo a seguir ao clique: a espera fica, mas só avisa da vaga", false, true, (c, _) => c.M("LeftCs2", false));
        Caso("o CS2 crasha: avisa da vaga, não abre o jogo sozinha", false, true, (c, _) => { Antiga(c); c.M("LeftCs2", false); });
        Caso("o PC adormeceu: avisa da vaga, não entra sozinha", false, true, (c, _) => c.M("OnPowerModeChanged", null, new Microsoft.Win32.PowerModeChangedEventArgs(Microsoft.Win32.PowerModes.Suspend)));
        Caso("a conta mudou: avisa da vaga, não entra sozinha com outra", false, true, (c, _) => c.M("SlotTells", "another account is logged in now"));
        Caso("pedida pelo telemóvel e agora em casa: avisa, não mostra o IP de casa", false, true, (c, _) => c.Poe("_slotWanted", new JoinIntent("x", null, home: false) { ByItself = true }));
        Caso("Quit carregado: não entra", false, true, (c, _) => c.Poe("_quitting", true));
        Caso("sem consola do CS2 e uma partida começada depois: avisa, não o tira dela", false, true, (c, _) => Partida(c), c => { c.Poe("_cs2MenuSeen", false); c.Poe("_cs2Flags", false); });
        Caso("sem consola do CS2, na partida onde a espera começou: entra, como pedido", true, false, (_, _) => { }, c => { c.Poe("_cs2MenuSeen", false); c.Poe("_cs2Flags", false); Partida(c); });
    }

    static void Partida(Cena c) => typeof(MatchTracker).GetProperty("InMatch")!.SetValue(c.Le("_match"), true);

    // ------------------------------------------------------------ Automations: um passo que esperou não entra depois de a pessoa dizer outra coisa

    static Task<AutoDone> Passo(Cena c, AutoStep passo, AutoSetup s, AutoEvent e)
    {
        var mundo = (IAutoWorld)Activator.CreateInstance(typeof(MainWindow).GetNestedType("AutoWorld", BindingFlags.NonPublic)!, c.W);
        return mundo.Run(passo, s, e);
    }

    static void Automacoes(Action<string, bool, string> check)
    {
        // O acontecimento, uma coisa que a pessoa faz (durante o "Wait 1 min"), e só depois o passo que entra
        void Caso(string nome, bool entra, AutoTrigger porque, Action<Cena, AutoSetup> meio) => Cenario(check, nome, c =>
        {
            var s = new AutoSetup { Id = "t", On = true };
            var e = new AutoEvent(porque, DateTime.Now) { Server = A, Kick = KickKind.Kick };
            meio(c, s);
            c.Enviados.RemoveAll(x => x.Contains(B));
            var t = Passo(c, new AutoStep(AutoCatalog.Rejoin, AutoLevel.MovesServer), s, e);
            Ate(() => c.Enviados.Count > 0 || t.IsCompleted, 3000);
            if (entra) { c.Cancela(); }
            Ate(() => t.IsCompleted, 3000);
            var fim = t.IsCompleted ? t.Result : null;
            check("Entradas: automation, " + nome, c.Enviados.Count == (entra ? 1 : 0) && fim is { } f && (entra || !f.Ok && f.Stop && f.Moved != true), $"{fim} {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(4))}");
        });

        Caso("ninguém disse nada: volta ao servidor", true, AutoTrigger.Kicked, (_, _) => { });
        Caso("a pessoa carregou noutro Join entretanto", false, AutoTrigger.Kicked, (c, _) => { c.Join(c.SB); Ate(() => c.Enviados.Count > 0 && c.Comando == null); });
        Caso("a pessoa cancelou uma espera entretanto", false, AutoTrigger.Kicked, (c, _) => { c.M("StartSlotWait", c.SA); c.M("SlotCancel_Click", null, null); });
        Caso("a pessoa fechou o CS2: não o abre outra vez", false, AutoTrigger.Kicked, (c, _) => { Processos("nada"); c.M("LeftCs2", true); });
        Caso("o PC adormeceu durante o Wait", false, AutoTrigger.ConnectionLost, (c, _) => c.M("OnPowerModeChanged", null, new Microsoft.Win32.PowerModeChangedEventArgs(Microsoft.Win32.PowerModes.Suspend)));
        Cenario(check, "um Join da automation não conta como outro Join da pessoa", c =>
        {
            var e = new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = A };
            var s = new AutoSetup { Id = "t", On = true };
            var um = Passo(c, new AutoStep(AutoCatalog.Rejoin, AutoLevel.MovesServer), s, e);
            Ate(() => c.Enviados.Count > 0);
            check("Entradas: automation, a própria entrada não acaba com os passos seguintes dela", ((JoinIntents)c.Le("_joins")).EndedSince(e.Asked) == JoinOver.None, "");
            c.Cancela();
            Ate(() => um.IsCompleted);
        });
        Cenario(check, "desligada a meio", c =>
        {
            var s = new AutoSetup { Id = "t", On = true };
            c.Rede(presa: true);
            var t = Passo(c, new AutoStep(AutoCatalog.Rejoin, AutoLevel.MovesServer), s, new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = A });
            Corre();
            s.On = false;
            c.SoltaRede();
            Ate(() => t.IsCompleted);
            check("Entradas: automation, desligada enquanto o Join verificava a rede: não entra", c.Enviados.Count == 0 && t.IsCompleted && t.Result.Stop, $"{(t.IsCompleted ? t.Result : null)} {string.Join(" | ", c.Enviados)}");
        });

        Cenario(check, "não tira o lugar ao Join da pessoa", c =>
        {
            c.Rede(presa: true);
            c.Join(c.SB);
            // dentro de um passo de uma automation, como o motor o corre
            _ = Passo(c, new AutoStep(AutoCatalog.Rejoin, AutoLevel.MovesServer), new AutoSetup { Id = "t", On = true }, new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = A });
            Corre(100);
            c.SoltaRede();
            Ate(() => c.Enviados.Count > 0 && c.Comando == null);
            check("Entradas: automation, não tira o lugar a um Join teu que ainda verifica a rede", c.Enviados.Count == 1 && c.Enviados[0].EndsWith(B), string.Join(" | ", c.Enviados));
        });
        Cenario(check, "CS2 opens", c =>
        {
            // Join com o CS2 fechado: o CS2 abre depois do clique, e a automation "CS2 opens" espera pela vez dela
            c.Rede(presa: true);
            c.Join(c.SA);
            var abriu = new AutoEvent(AutoTrigger.Cs2Opened, DateTime.Now) { Server = B };
            c.SoltaRede();
            Ate(() => c.Enviados.Count > 0 && c.Comando == null);
            var t = Passo(c, new AutoStep(AutoCatalog.Rejoin, AutoLevel.MovesServer), new AutoSetup { Id = "t", On = true }, abriu);
            Ate(() => t.IsCompleted, 2000);
            check("Entradas: automation, \"CS2 opens\" não te tira do servidor do Join que abriu o CS2", c.Enviados.Count == 1 && c.Enviados[0].EndsWith(A), string.Join(" | ", c.Enviados));
        });
        Cenario(check, "Next account cancelado", c =>
        {
            var e = new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = A, Kick = KickKind.Ban };
            ((JoinIntents)c.M("get_Joins")).End(JoinOver.Cancelled);
            var t = Passo(c, new AutoStep(AutoCatalog.NextAccount, AutoLevel.CutsConnection), new AutoSetup { Id = "t", On = true }, e);
            Ate(() => t.IsCompleted, 1500);
            check("Entradas: automation, Next account depois de um Cancel não muda de conta nem de IP", t.IsCompleted && t.Result is { Ok: false, Stop: true }, $"{(t.IsCompleted ? t.Result : null)}");
        });

        // Wait for a free slot and join: cheio, a pessoa diz outra coisa, abre a vaga
        void Vez(string nome, bool entra, Action<Cena, Servidor> meio) => Cenario(check, nome, c =>
        {
            using var srv = new Servidor();
            ((ObservableCollection<ServerItem>)c.Le("_servers")).Add(srv.Item);
            var s = new AutoSetup { Id = "t", On = true };
            var t = Passo(c, new AutoStep(AutoCatalog.WaitSlot, AutoLevel.MovesServer) { Minutes = 5 }, s, new AutoEvent(AutoTrigger.Kicked, DateTime.Now) { Server = srv.Item.Key, Kick = KickKind.Full });
            Ate(() => c.Pausas.Count > 0);
            meio(c, srv);
            srv.Jogadores = 9;
            c.Passa();
            Ate(() => c.Enviados.Count > 0 || t.IsCompleted, 3000);
            if (entra) c.Cancela();
            Ate(() => t.IsCompleted, 3000);
            check("Entradas: automation à espera de vaga, " + nome, c.Enviados.Count == (entra ? 1 : 0) && t.IsCompleted && (entra || t.Result.Stop), $"{(t.IsCompleted ? t.Result : null)} {string.Join(" | ", c.Enviados)} / {string.Join(" / ", Ditas(3))}");
        });
        Vez("a vaga abre: entra", true, (_, _) => { });
        Vez("a vaga abre com um comando teu a correr: espera por outra volta e entra", true, (c, s) =>
        {
            s.Jogadores = 9;
            c.Poe("_changingIp", true);
            c.Passa();
            Ate(() => c.Pausas.Count > 1, 1500);
            c.Poe("_changingIp", false);
        });
        Vez("Cancel na espera da página, pelo mesmo servidor: acaba a dela também", false, (c, s) => { c.M("StartSlotWait", s.Item); c.M("SlotCancel_Click", null, null); });
        Vez("a pessoa fecha o CS2: não o abre para entrar", false, (c, _) => { Processos("nada"); c.M("LeftCs2", true); });
        // "CS2 crashes: join my last server again" abre o CS2 e entra: só depois de um erro que o Windows disse
        bool Fecho(string ideia, int? codigo) => AutoCatalog.Matches(AutoCatalog.Of(AutoCatalog.Ideas.Single(i => i.Name == ideia)), new AutoEvent(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = MainWindow.Cs2ExitOf(false, codigo) });
        const string volta = "CS2 crashes: join my last server again";
        check("Entradas: automation, o CS2 crashou: volta ao servidor", Fecho(volta, unchecked((int)0xC0000005)), "");
        check("Entradas: automation, o CS2 fechou sem erro: não volta", !Fecho(volta, 0), "");
        check("Entradas: automation, o CS2 fechou e o Windows não disse como: não é um crash, não volta", !Fecho(volta, null) && !Fecho("CS2 crashes: warn me", null), "");
        check("Entradas: automation, sem código o Idle também não arranca, e \"CS2 closes\" conta na mesma",
            !AutoCatalog.Matches(AutoCatalog.Find("idle"), new AutoEvent(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = MainWindow.Cs2ExitOf(false, null) })
            && AutoCatalog.Matches(AutoCatalog.Of(new AutoSetup { Id = "t", Name = "t", Trigger = AutoTrigger.Cs2Closed, Closes = CloseKind.Any, Conditions = [], Steps = [new() { Action = AutoCatalog.Notify }] }),
                new AutoEvent(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = MainWindow.Cs2ExitOf(false, null) }), "");
        // A lista de nomes guarda-se até 2 min quando o servidor responde sem ela: quem já saiu não conta como acabado de chegar
        List<SeenPlayer> Nomes(int listaHa, int respostaHa)
        {
            var agora = DateTime.Now;
            var srv = new ServerItem { Ip = "192.0.2.11", Port = 27015, Answered = true, AnsweredAt = agora.AddSeconds(-respostaHa), PlayersAt = agora.AddSeconds(-listaHa) };
            srv.Players = [new PlayerRow { Name = "x", Flag = new PlayerFlag { Name = "x", Label = "Staff" } }];
            return (List<SeenPlayer>)typeof(MainWindow).GetMethod("FlaggedNow", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [srv, TimeSpan.FromSeconds(15), agora]);
        }
        check("Entradas: automation, um nome da lista que o servidor acabou de dar conta", Nomes(1, 1)?.Count == 1, "");
        check("Entradas: automation, um nome de uma lista antiga não conta como estando no servidor agora", Nomes(100, 1) == null && Nomes(100, 100) == null, "");
        Vez("o PC adormeceu: ao acordar não entra", false, (c, _) => c.M("OnPowerModeChanged", null, new Microsoft.Win32.PowerModeChangedEventArgs(Microsoft.Win32.PowerModes.Suspend)));
    }
}
