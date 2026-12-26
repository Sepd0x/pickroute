#nullable enable
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SRT;
using SRT.Core;
using Step = SRT.Core.UpdateNotice.Step;

// O aviso de uma versão nova (UpdateNotice): com a janela escondida saía num toast que ninguém via, contava como visto e não voltava.
static class AvisoVersaoTests
{
    const string Nova = "99.0.0", Esta = "1.2.5";
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    static Settings S(string? sabida = Nova) => new() { CheckUpdates = true, UpdateLatest = sabida };

    /// <summary>O ecrã de uma pessoa: o que apareceu na janela, nas notificações do Windows, e quantas vezes contou como visto.</summary>
    sealed class Ecra
    {
        public readonly List<string> Toasts = [], Windows = [];
        public int Vistos, Gravou;
        public bool WindowsMostra = true;
        public void Passa(Settings s, bool frente = false, bool longe = false, bool ocupado = false)
        {
            if (UpdateNotice.Say(s, Esta, frente, longe, () => ocupado, Toasts.Add, t => { if (WindowsMostra) Windows.Add(t); return WindowsMostra; }, () => Vistos++)) Gravou++;
        }
        public override string ToString() => $"toasts={Toasts.Count} windows={Windows.Count} vistos={Vistos} gravou={Gravou}";
    }

    public static void Run(Action<string, bool, string> check)
    {
        void Caso(string nome, Settings s, Action<Ecra, Settings> passa, int toasts, int windows, int vistos)
        {
            var e = new Ecra();
            passa(e, s);
            check("Aviso de versão: " + nome, e.Toasts.Count == toasts && e.Windows.Count == windows && e.Vistos == vistos && e.Gravou == toasts + windows, e.ToString());
        }
        void Vezes(Action a) { for (var i = 0; i < 5; i++) a(); }

        Caso("na bandeja sai uma notificação do Windows, uma só", S(), (e, s) => Vezes(() => e.Passa(s, longe: true)), 0, 1, 1);
        Caso("e ao abrir a janela repete-se, uma vez, sem contar outra vez", S(), (e, s) => { e.Passa(s, longe: true); Vezes(() => e.Passa(s, frente: true)); e.Passa(s, longe: true); }, 1, 1, 1);
        Caso("com a janela à frente sai o toast, e escondê-la depois não traz mais nada", S(), (e, s) => { e.Passa(s, frente: true); Vezes(() => e.Passa(s, longe: true)); }, 1, 0, 1);
        Caso("com um jogo ou ecrã inteiro espera, sem contar", S(), (e, s) => Vezes(() => e.Passa(s, longe: true, ocupado: true)), 0, 0, 0);
        Caso("e sai quando o jogo fecha", S(), (e, s) => { e.Passa(s, longe: true, ocupado: true); e.Passa(s, longe: true); }, 0, 1, 1);
        Caso("com um jogo aberto, quem vem à janela vê o toast", S(), (e, s) => e.Passa(s, frente: true, ocupado: true), 1, 0, 1);
        Caso("com a janela atrás de outra espera por ela", S(), (e, s) => { Vezes(() => e.Passa(s)); e.Passa(s, frente: true); }, 1, 0, 1);
        Caso("com as notificações do Windows desligadas só a janela o diz", new Settings { CheckUpdates = true, UpdateLatest = Nova, WindowsNotices = false },
            (e, s) => { e.Passa(s, longe: true); e.Passa(s, frente: true); }, 1, 0, 1);
        Caso("uma notificação que o Windows não mostrou não conta, e tenta-se outra vez", S(), (e, s) => { e.WindowsMostra = false; e.Passa(s, longe: true); e.WindowsMostra = true; e.Passa(s, longe: true); }, 0, 1, 1);
        Caso("sem versão nova não há nada", S(null), (e, s) => { e.Passa(s, longe: true); e.Passa(s, frente: true); }, 0, 0, 0);
        Caso("a que já está instalada não se anuncia", S(Esta), (e, s) => { e.Passa(s, longe: true); e.Passa(s, frente: true); }, 0, 0, 0);
        Caso("com a procura de atualizações desligada não há nada", new Settings { CheckUpdates = false, UpdateLatest = Nova }, (e, s) => { e.Passa(s, longe: true); e.Passa(s, frente: true); }, 0, 0, 0);
        Caso("a versão seguinte volta a avisar, nos dois sítios", S(), (e, s) =>
        {
            e.Passa(s, longe: true); e.Passa(s, frente: true);
            s.UpdateLatest = "99.0.1";
            e.Passa(s, longe: true); e.Passa(s, frente: true);
        }, 2, 2, 2);
        Caso("abrir a app outra vez (as definições gravadas) não repete o que já se viu", S(), (e, s) =>
        {
            e.Passa(s, longe: true); e.Passa(s, frente: true);
            var outra = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(s))!;
            Vezes(() => { e.Passa(outra, longe: true); e.Passa(outra, frente: true); });
        }, 1, 1, 1);
        check("Aviso de versão: os processos só se olham quando ia sair uma notificação", UpdateNotice.Next(S(), Esta, true, false, () => throw new InvalidOperationException()) == Step.Toast
            && UpdateNotice.Next(S(Esta), Esta, false, true, () => throw new InvalidOperationException()) == Step.Nothing, "");

        foreach (var lingua in Loc.Codes)
        {
            var antes = Loc.Lang;
            try
            {
                Loc.Init(lingua);
                var (est, teste) = (UpdateNotice.WindowsText("1.2.10", false), UpdateNotice.WindowsText("1.3.0-beta.12", true));
                check($"Aviso de versão: a notificação cabe no que o Windows mostra e diz a versão ({lingua})", est.Length <= 200 && teste.Length <= 200 && est.Contains("1.2.10") && teste.Contains("1.3.0-beta.12"), est + " | " + teste);
            }
            finally { Loc.Init(antes); }
        }

        Exception? erro = null;
        var sta = new Thread(() => { try { NaJanela(check); } catch (Exception ex) { erro = ex.GetBaseException(); } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        check("Aviso de versão: os cenários da janela correram até ao fim", erro == null, erro?.ToString() ?? "");
    }

    static void Poe(object o, string nome, object? v) => typeof(MainWindow).GetField(nome, Inst)!.SetValue(o, v);

    static void AVista(MainWindow w, bool sim)
    {
        var bits = typeof(UIElement).Assembly.GetType("System.Windows.CoreFlags")!;
        typeof(UIElement).GetMethod("WriteFlag", Inst)!.Invoke(w, [Enum.Parse(bits, "IsVisibleCache"), sim]);
        w.SetValue((DependencyPropertyKey)typeof(Window).GetField("IsActivePropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!, sim);
    }

    const int Portas = 20;

    /// <summary>Um servidor local numa porta que <paramref name="porta"/> escolhe (o HttpListener não aceita a 0). Ocupada por outro programa, tenta outra, até <see cref="Portas"/>.</summary>
    static (HttpListener Servidor, string Url) Ouve(Func<int> porta)
    {
        for (var i = 1; ; i++)
        {
            var url = $"http://localhost:{porta()}/";
            var servidor = new HttpListener();
            servidor.Prefixes.Add(url);
            try { servidor.Start(); return (servidor, url); }
            // 32: a porta é de outro programa; 183: outro servidor HTTP já a registou; 5: reservada pelo Windows
            catch (HttpListenerException ex) when (ex.ErrorCode is 32 or 183 or 5 && i < Portas) { ((IDisposable)servidor).Dispose(); }
        }
    }

    /// <summary>O próprio servidor dos testes: com a porta ocupada passa à seguinte, e não fica a tentar para sempre.</summary>
    static void PortaOcupada(Action<string, bool, string> check)
    {
        var ocupa = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        ocupa.Start();
        try
        {
            var presa = ((IPEndPoint)ocupa.LocalEndpoint).Port;
            var vezes = 0;
            var (servidor, url) = Ouve(() => ++vezes <= 2 ? presa : Random.Shared.Next(20000, 60000));
            var ouve = servidor.IsListening;
            ((IDisposable)servidor).Dispose();
            check("Aviso de versão: com a porta ocupada por outro programa, o servidor do teste passa a outra", ouve && vezes >= 3 && !url.Contains($":{presa}/"), $"{vezes} portas");
            vezes = 0;
            var erro = 0;
            try { ((IDisposable)Ouve(() => { vezes++; return presa; }).Servidor).Dispose(); } catch (HttpListenerException ex) { erro = ex.ErrorCode; }
            check("Aviso de versão: e com todas ocupadas desiste e diz o erro", vezes == Portas && erro == 32, $"{vezes} portas, erro {erro}");
        }
        finally { ocupa.Stop(); }
    }

    /// <summary>A procura de atualizações da janela, com um servidor local a dizer que há uma versão nova: escondida, aberta, e outra vez.</summary>
    static void NaJanela(Action<string, bool, string> check)
    {
        Paths.Ensure();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        PortaOcupada(check);
        var (ouve, url) = Ouve(() => Random.Shared.Next(20000, 60000));
        using var servidor = ouve;
        _ = Task.Run(async () =>
        {
            while (servidor.IsListening)
            {
                HttpListenerContext c;
                try { c = await servidor.GetContextAsync(); } catch { return; }
                c.Response.ContentType = "application/json";
                c.Response.Close(Encoding.UTF8.GetBytes("{\"stable\":\"v" + Nova + "\",\"test\":null}"), true);
            }
        });
        var (envAntes, ficheiro) = (Environment.GetEnvironmentVariable("SRT_UPDATE_URL"), Paths.File(AppIds.Files.Settings));
        var tinha = File.Exists(ficheiro) ? File.ReadAllBytes(ficheiro) : null;
        try
        {
            Environment.SetEnvironmentVariable("SRT_UPDATE_URL", url);
            var s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = DateTime.Now.AddDays(-1) };

            var w = Abre(s);
            AVista(w, false);
            Procura(w, s);
            check("Aviso de versão: a procura encontrou a versão nova", s.UpdateLatest == Nova, s.UpdateLatest ?? "null");
            check("Aviso de versão: com a janela escondida não se gasta num toast que ninguém vê", Toast(w) == null, Toast(w) ?? "");

            // Os toasts saem sozinhos em segundos: quem abre a janela mais tarde só vê o que vier de novo
            Poe(w, "_toasts", new ToastStack());
            AVista(w, true);
            Procura(w, s);
            check("Aviso de versão: ao abrir a janela o aviso aparece", Toast(w) == MainWindow.UpdateToast(Nova, false), Toast(w) ?? "nenhum");

            Poe(w, "_toasts", new ToastStack());
            Procura(w, s);
            check("Aviso de versão: e a procura seguinte não insiste", Toast(w) == null, Toast(w) ?? "");

            var outra = Abre(s);
            AVista(outra, true);
            Procura(outra, s);
            check("Aviso de versão: nem o arranque seguinte", Toast(outra) == null, Toast(outra) ?? "");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SRT_UPDATE_URL", envAntes);
            servidor.Stop();
            Store.Save(ficheiro, new Settings());   // depois das gravações em fundo, que assim já não escrevem por cima
            if (tinha == null) File.Delete(ficheiro); else File.WriteAllBytes(ficheiro, tinha);
        }
    }

    static string? Toast(MainWindow w) => ((ToastStack)typeof(MainWindow).GetField("_toasts", Inst)!.GetValue(w)!).Newest?.Text;

    static MainWindow Abre(Settings s)
    {
        var w = TentarMaisTardeTests.JanelaComAvisos();
        // O que o construtor do WPF liga: sem isto a janela não aceita que se lhe mude uma propriedade
        typeof(DependencyObject).GetProperty("CanModifyEffectiveValues", Inst)!.SetValue(w, true);
        Poe(w, "_s", s);
        Poe(w, "_waits", new MainWindow.CheckWaits());
        Poe(w, "UpdateBtn", new Button());
        Poe(w, "SideBar", Activator.CreateInstance(typeof(MainWindow).GetField("SideBar", Inst)!.FieldType));
        return w;
    }

    /// <summary>Uma procura diária inteira, pela janela. Sem ecrã só o desenho do toast lança, depois de ele existir.</summary>
    static void Procura(MainWindow w, Settings s)
    {
        s.LastUpdateCheck = s.LastDailyCheck = DateTime.Now.AddDays(-2);
        var t = (Task)typeof(MainWindow).GetMethod("CheckForUpdates", Inst)!.Invoke(w, [false, false])!;
        var f = new DispatcherFrame();
        t.ContinueWith(_ => f.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(f);
        if (t.Exception?.GetBaseException() is { } ex && !(ex is NullReferenceException && ex.StackTrace!.Contains("ShowToasts"))) throw ex;
    }
}
