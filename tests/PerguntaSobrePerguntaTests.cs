#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// 1.2.4: ao criar uma conta nova, o "Restart Steam?" das opções do CS2 abriu por cima do "New account" dos Perfis, fechou-o e
// respondeu "não" por ele (o Log dizia "the auto template was skipped" sem clique). Uma pergunta que a app abre sozinha espera
// enquanto outra está aberta ou um comando corre (o comando faria a sua pergunta por cima dela). A janela usa-se sem o construtor,
// como nos outros testes da janela.
static class PerguntaSobrePerguntaTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static void Set(object o, string name, object? v) => typeof(MainWindow).GetField(name, Inst)!.SetValue(o, v);
    static object? Call(object o, string name) => typeof(MainWindow).GetMethod(name, Inst, Type.EmptyTypes)!.Invoke(o, null);

    public static void Run(Action<string, bool, string> check)
    {
        Exception? error = null;
        var t = new Thread(() => { try { NovaContaEspera(check); PerfisEsperam(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Pergunta sobre pergunta: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
    }

    static void NovaContaEspera(Action<string, bool, string> check)
    {
        const string id = "76561198000000001";
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        Set(w, "_s", new Settings { Cs2LaunchOptions = true, Cs2LaunchOptionsNewAccount = true });
        Set(w, "_accounts", new List<AccountItem>());
        // Visto há 11 min: sem a guarda a vigia desiste dela logo (com a Steam aberta ou fechada), por isso fica claro se olhou
        var novas = new Dictionary<string, DateTime> { [id] = DateTime.UtcNow - TimeSpan.FromMinutes(11) };
        Set(w, "_launchOptsNew", novas);
        var dialog = new Grid { Visibility = Visibility.Visible };
        Set(w, "Dialog", dialog);
        var aberta = new TaskCompletionSource<bool>();
        Set(w, "_dialogTcs", aberta);

        Call(w, "WatchNewAccountLaunchOptions");
        check("Pergunta sobre pergunta: com a pergunta dos Perfis aberta, a conta nova das opções do CS2 espera (nem pergunta nem desiste)",
            novas.ContainsKey(id) && !aberta.Task.IsCompleted, novas.ContainsKey(id) ? "" : "a vigia olhou para a conta com a pergunta aberta");

        dialog.Visibility = Visibility.Collapsed;
        Set(w, "_command", "Join");
        Call(w, "WatchNewAccountLaunchOptions");
        check("Pergunta sobre pergunta: com um comando a correr (a pergunta dele fecharia a do Restart Steam), também espera",
            novas.ContainsKey(id), "");

        Set(w, "_command", null);
        Call(w, "WatchNewAccountLaunchOptions");
        check("Pergunta sobre pergunta: sem pergunta aberta nem comando, a vigia segue (aqui desiste, passaram 11 min, e diz porquê)",
            !novas.ContainsKey(id), "");
    }

    // O contexto de um async void: o erro de uma volta fica aqui em vez de deitar o processo abaixo
    sealed class Apanha : SynchronizationContext
    {
        public Exception? Erro;
        public override void Post(SendOrPostCallback d, object? state) { try { d(state); } catch (Exception ex) { Erro ??= ex; } }
        public override void Send(SendOrPostCallback d, object? state) => Post(d, state);
    }

    // O irmão nos Perfis: o "New account" já esperava pela pergunta aberta, mas abria a meio de um comando (um Join, um Next account),
    // e a pergunta seguinte do comando fechava-o e respondia "não" por ele. Agora espera também pelo fim do comando.
    static void PerfisEsperam(Action<string, bool, string> check)
    {
        const string id = "76561198000000002";
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        Set(w, "_s", new Settings());
        Set(w, "_accounts", new List<AccountItem> { new(new LocalAccount(id, "nova", "nova", true, 0), new AccountMeta()) });
        Set(w, "_steamIds", new List<string> { id });
        var conhecidas = new List<string>();   // não é a primeira vez: a conta acima é nova
        Set(w, "_profKnown", conhecidas);
        Set(w, "_templates", new System.Collections.ObjectModel.ObservableCollection<TemplateItem>());
        Set(w, "Dialog", new Grid { Visibility = Visibility.Collapsed });
        Set(w, "_command", "Join");
        var antes = SynchronizationContext.Current;
        var ctx = new Apanha();
        var ro = Paths.ReadOnly;
        Paths.ReadOnly = true;   // a lista de contas conhecidas não se grava na pasta dos testes
        try
        {
            SynchronizationContext.SetSynchronizationContext(ctx);
            Call(w, "WatchNewAccounts");
            check("Pergunta sobre pergunta: com um comando a correr, o New account dos Perfis espera (a conta nova nem é vista ainda)",
                conhecidas.Count == 0 && ctx.Erro == null, ctx.Erro?.Message ?? string.Join(",", conhecidas));
            Set(w, "_command", null);
            Call(w, "WatchNewAccounts");
            check("Pergunta sobre pergunta: acabado o comando, os Perfis veem a conta nova", conhecidas.Contains(id) && ctx.Erro == null, ctx.Erro?.Message ?? "");
        }
        finally
        {
            Paths.ReadOnly = ro;
            SynchronizationContext.SetSynchronizationContext(antes);
        }
    }
}
