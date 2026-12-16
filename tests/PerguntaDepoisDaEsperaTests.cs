#nullable enable
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// 1.2.4: perguntas que vêm depois de uma espera (a conta nova seguinte dos Perfis, o Update depois do GitHub, sair de No phone, o
// hotspot do Phone setup) fechavam a que abriu entretanto (o Restart Steam? de uma conta nova, uma oferta) e respondiam "não" por ela.
// Agora esperam por ela. A janela usa-se sem o construtor; a pergunta é a verdadeira até ao ponto em que, com a janela escondida e
// a correr como um join de automation, diz no Log que não foi feita e responde que não (sem desenhar nada). É essa linha que diz
// se e quando a pergunta veio.
static class PerguntaDepoisDaEsperaTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    public static void Set(object o, string name, object? v) => typeof(MainWindow).GetField(name, Inst)!.SetValue(o, v);
    public static object? Call(object o, string name, params object?[] a) => typeof(MainWindow).GetMethod(name, Inst)!.Invoke(o, a);

    /// <summary>O contexto de um async void e das continuações: corre logo, e guarda o primeiro erro em vez de deitar o processo abaixo.</summary>
    public sealed class Apanha : SynchronizationContext
    {
        public Exception? Erro;
        public override void Post(SendOrPostCallback d, object? state) { try { d(state); } catch (Exception ex) { Erro ??= ex; } }
        public override void Send(SendOrPostCallback d, object? state) => Post(d, state);
    }

    /// <summary>Corre num fio STA com o contexto acima; o erro que escapar vai para a verificação final.</summary>
    public static void NoFio(string nome, Action<string, bool, string> check, Action<Apanha> corpo)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            var ctx = new Apanha();
            SynchronizationContext.SetSynchronizationContext(ctx);
            try { corpo(ctx); } catch (Exception ex) { error = ex.GetBaseException(); }
            error ??= ctx.Erro;
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check(nome + ": o cenário correu até ao fim", error == null, error?.ToString() ?? "");
    }

    /// <summary>A janela sem construtor, com a caixa da pergunta fechada.</summary>
    public static MainWindow Janela(Settings? s = null)
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        Set(w, "_s", s ?? new Settings());
        Set(w, "Dialog", new Grid { Visibility = Visibility.Collapsed });
        Set(w, "DialogBox", new Grid());
        Set(w, "DialogImageBox", new Border());
        Set(w, "DialogImage", new Image());
        Set(w, "_commandFlow", new AsyncLocal<bool>());
        Set(w, "_autoJoinFlow", new AsyncLocal<bool> { Value = true });   // a pergunta só escreve no Log e responde que não
        return w;
    }

    static Grid Dialog(MainWindow w) => (Grid)typeof(MainWindow).GetField("Dialog", Inst)!.GetValue(w)!;

    /// <summary>Outra pergunta abre no ecrã (o Restart Steam? de uma conta nova, uma oferta) e fica à espera da resposta.</summary>
    public static TaskCompletionSource<bool> AbreOutra(MainWindow w)
    {
        Dialog(w).Visibility = Visibility.Visible;
        var tcs = new TaskCompletionSource<bool>();
        Set(w, "_dialogTcs", tcs);
        return tcs;
    }

    /// <summary>Responde-lhe como um clique: a caixa fecha, depois a resposta.</summary>
    public static void Responde(MainWindow w, TaskCompletionSource<bool> tcs)
    {
        Dialog(w).Visibility = Visibility.Collapsed;
        tcs.SetResult(false);
    }

    /// <summary>Quantas vezes a pergunta com este título chegou a abrir (a linha do Log da pergunta).</summary>
    public static Func<int> Conta(string titulo, out Action parar)
    {
        var n = 0;
        var linha = $"Automation join: \"{titulo}\" wasn't asked";
        void On(LogEntry e) { if (e.Text.StartsWith(linha, StringComparison.Ordinal)) Interlocked.Increment(ref n); }
        Log.Added += On;
        parar = () => Log.Added -= On;
        return () => Volatile.Read(ref n);
    }

    /// <summary>Uma pergunta depois de uma espera, chamada com outra aberta: espera por ela, não a fecha, e vem quando ela é respondida.</summary>
    public static void EsperaPelaAberta(string nome, string titulo, Action<string, bool, string> check, Func<MainWindow, Task<bool>> pergunta)
    {
        NoFio(nome, check, _ =>
        {
            var w = Janela();
            var veio = Conta(titulo, out var parar);
            try
            {
                var aberta = AbreOutra(w);
                var t = pergunta(w);
                check(nome + ": com outra pergunta aberta, esta espera e não a fecha", !t.IsCompleted && !aberta.Task.IsCompleted && veio() == 0, $"veio {veio()}");
                Responde(w, aberta);
                check(nome + ": respondida a outra, esta vem a seguir", t.IsCompleted && veio() == 1, $"veio {veio()}");
            }
            finally { parar(); }
        });
    }

    public static void Run(Action<string, bool, string> check)
    {
        PerfisDuasContas(check);
        PerfisFechadaPorOutra(check);
    }

    const string IdA = "76561198000000011", IdB = "76561198000000012";

    /// <summary>Os Perfis com contas novas e o template automático, prontos a perguntar.</summary>
    static MainWindow Perfis(params string[] ids)
    {
        var tpl = new ProfileTemplate { Title = "Look" };
        var w = Janela(new Settings { ProfileAutoTemplateId = tpl.Id });
        var contas = ids.Select(id => new AccountItem(new LocalAccount(id, "conta-" + id[^1], "conta-" + id[^1], false, 0), new AccountMeta())).ToList();
        Set(w, "_accounts", contas);
        Set(w, "_steamIds", ids.ToList());
        Set(w, "_profKnown", new List<string>());   // não é a primeira vez: estas são novas
        Set(w, "_templates", new ObservableCollection<TemplateItem> { new(tpl) });
        Set(w, "_profRows", new ObservableCollection<ProfileRow>(contas.Select(a => new ProfileRow(a))));
        return w;
    }

    /// <summary>As contas conhecidas gravadas (o ficheiro dos testes é posto como estava no fim).</summary>
    static List<string> Gravadas() => Store.Load(ProfilePaths.Known, () => new List<string>());

    static void ComFicheiroDeConhecidas(Action corpo)
    {
        var f = ProfilePaths.Known;
        var antes = File.Exists(f) ? File.ReadAllText(f) : null;
        try { corpo(); }
        finally
        {
            if (antes != null) File.WriteAllText(f, antes);
            else if (File.Exists(f)) File.Delete(f);   // o ficheiro que este teste fez na pasta dos testes
        }
    }

    // Duas contas novas na mesma volta: enquanto a primeira entrava e mudava de perfil, abriu outra pergunta (o Restart Steam? dela,
    // uma oferta). A pergunta da segunda fechava-a. E as duas ficavam gravadas como conhecidas antes de perguntar.
    static void PerfisDuasContas(Action<string, bool, string> check)
    {
        NoFio("Perfis com duas contas novas", check, ctx => ComFicheiroDeConhecidas(() =>
        {
            var w = Perfis(IdA, IdB);
            var veio = Conta("New account", out var parar);
            TaskCompletionSource<bool>? aberta = null;
            void Abre(LogEntry e) { if (aberta == null && e.Text == "Profiles: conta-1 is new; the auto template was skipped.") aberta = AbreOutra(w); }
            Log.Added += Abre;
            try
            {
                Call(w, "WatchNewAccounts");
                var gravadas = Gravadas();
                check("Perfis com duas contas novas: a segunda espera pela pergunta que abriu depois da primeira, e não a fecha",
                    aberta != null && !aberta.Task.IsCompleted && veio() == 1, $"perguntas {veio()}");
                check("Perfis com duas contas novas: a respondida fica gravada como conhecida, a que espera ainda não",
                    gravadas.Contains(IdA) && !gravadas.Contains(IdB), string.Join(",", gravadas));
                if (aberta != null) Responde(w, aberta);
                gravadas = Gravadas();
                check("Perfis com duas contas novas: respondida a outra, a segunda vem e fica gravada depois da resposta",
                    veio() == 2 && gravadas.Contains(IdA) && gravadas.Contains(IdB), $"perguntas {veio()}; " + string.Join(",", gravadas));
            }
            finally { Log.Added -= Abre; parar(); }
        }));
    }

    // A pergunta de uma conta nova fechada por outra (que ficou no ecrã) não conta como resposta: a conta não fica gravada como
    // conhecida e volta a ser oferecida (antes ficava perdida de vez)
    static void PerfisFechadaPorOutra(Action<string, bool, string> check)
    {
        NoFio("Perfis com a pergunta fechada por outra", check, ctx => ComFicheiroDeConhecidas(() =>
        {
            var w = Perfis(IdA);
            var outra = false;
            void Toma(LogEntry e) { if (!outra && e.Text.StartsWith("Automation join: \"New account\" wasn't asked", StringComparison.Ordinal)) { outra = true; AbreOutra(w); } }
            Log.Added += Toma;
            try
            {
                Call(w, "WatchNewAccounts");
                var gravadas = Gravadas();
                check("Perfis com a pergunta fechada por outra: a conta não fica gravada como conhecida, volta a ser oferecida",
                    outra && !gravadas.Contains(IdA), string.Join(",", gravadas));
            }
            finally { Log.Added -= Toma; }
        }));
    }
}
