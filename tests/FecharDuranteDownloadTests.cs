#nullable enable
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using SRT;
using SRT.Core;

// Fechar a app com o download de um update a correr perdia-o sem dizer nada. Agora pergunta; e do que ficou a meio nada se instala.
static class FecharDuranteDownloadTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static readonly string Sha = new('b', 64);

    public static async Task Run(Action<string, bool, string> check)
    {
        void C(string nome, bool ok, string detalhe = "") => check("Fechar durante o download: " + nome, ok, detalhe);

        // Um download a sério (a cópia do Updater) de um servidor que nunca acaba
        {
            var d = new UpdateDownload();
            var (parou, perguntas) = (0, 0);
            var run = d.Run(async ct => { await Updater.CopyWithIdle(new SemFim(), Stream.Null, TimeSpan.FromSeconds(30), long.MaxValue, null, ct); return Sha; });
            var fecha = await d.MayClose(() => { perguntas++; return Task.FromResult(false); });
            C("Keep downloading deixa a app aberta e o download segue", !fecha && perguntas == 1 && parou == 0 && d.Running && !run.IsCompleted, $"{fecha} {perguntas} {parou} {d.Running}");
            fecha = await d.MayClose(() => { perguntas++; return Task.FromResult(true); });
            d.Closing(() => parou++);
            var fim = await Fim(run);
            C("Close anyway pára o download, deixa fechar, conta uma vez e nada fica para instalar", fecha && fim == "nada" && parou == 1 && !d.Running, $"{fecha} {fim} {parou}");
        }
        // Acaba debaixo da pergunta: a app nunca reinicia com ela aberta
        foreach (var fechar in new[] { false, true })
        {
            var d = new UpdateDownload();
            var (fim, resposta, parou) = (new TaskCompletionSource<string>(), new TaskCompletionSource<bool>(), 0);
            var run = d.Run(_ => fim.Task);
            var pergunta = d.MayClose(() => resposta.Task);
            fim.SetResult(Sha);
            await Task.Delay(50);
            var esperou = !run.IsCompleted && d.Running;
            C("um segundo X com a pergunta aberta não abre outra", !await d.MayClose(() => throw new InvalidOperationException("outra pergunta")));
            resposta.SetResult(fechar);
            var fecha = await pergunta;
            if (fecha) d.Closing(() => parou++);
            var sha = await run.WaitAsync(TimeSpan.FromSeconds(5));
            C($"o que acaba debaixo da pergunta espera pela resposta ({(fechar ? "fechar" : "continuar")})", esperou && fecha == fechar && sha == (fechar ? null : Sha) && parou == (fechar ? 1 : 0), $"{esperou} {fecha} {sha}");
        }
        // Close anyway, e depois Esc na pergunta seguinte do fecho (a proteção, um jogo aberto): a app ficava aberta sem o download
        {
            var d = new UpdateDownload();
            var (acaba, parou, perguntas) = (new TaskCompletionSource<string>(), 0, 0);
            var run = d.Run(async ct => { await using var _ = ct.Register(() => acaba.TrySetCanceled()); return await acaba.Task; });
            var fecha = await d.MayClose(() => { perguntas++; return Task.FromResult(true); });
            C("Close anyway não pára o download enquanto o fecho ainda pode ser desistido", fecha && d.Running && d.Leaving && !run.IsCompleted && parou == 0, $"{fecha} {d.Running} {d.Leaving}");
            acaba.TrySetResult(Sha);
            await Task.Delay(50);
            C("e se acabar nessa altura não se instala por baixo da pergunta seguinte", !run.IsCompleted && d.Running);
            d.Stays();
            var fim = await Fim(run);
            C("desistir do fecho (Esc) deixa o download seguir até ao fim, sem contar um abandono", fim == Sha && parou == 0 && !d.Leaving, $"{fim} {parou}");
            var outra = new TaskCompletionSource<string>();
            var run2 = d.Run(_ => outra.Task);
            await d.MayClose(() => { perguntas++; return Task.FromResult(false); });
            outra.SetResult(Sha);
            C("e o X seguinte volta a perguntar", perguntas == 2 && await Fim(run2) == Sha, perguntas.ToString());
        }
        // O Windows a desligar: o último envio das estatísticas e o fecho da janela contam os dois, por qualquer ordem
        {
            var (d, conta) = (new UpdateDownload(), 0);
            foreach (var primeiroOEnvio in new[] { true, false })
            {
                var run = d.Run(ct => Task.Delay(-1, ct).ContinueWith(_ => Sha));
                if (primeiroOEnvio) d.CountClosed(() => conta++);
                d.Closing(() => conta++);
                if (!primeiroOEnvio) d.CountClosed(() => conta++);
                await Fim(run);
                C($"ao desligar o Windows o abandono conta uma vez ({(primeiroOEnvio ? "o envio primeiro" : "o fecho primeiro")})", conta == 1, conta.ToString());
                conta = 0;
            }
        }
        // Falha debaixo da pergunta: já contou como falhado, e fechar não o conta outra vez
        {
            var d = new UpdateDownload();
            var (fim, resposta, parou) = (new TaskCompletionSource<string>(), new TaskCompletionSource<bool>(), 0);
            var run = d.Run(_ => fim.Task);
            var pergunta = d.MayClose(() => resposta.Task);
            fim.SetException(new IOException("sem rede"));
            Exception? erro = null;
            try { await run.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception ex) { erro = ex; }
            resposta.SetResult(true);
            var fecha = await pergunta;
            d.Closing(() => parou++);
            C("um download que falha continua a falhar como antes, e fechar depois não o conta como abandonado", erro is IOException && fecha && parou == 0 && !d.Running, $"{erro?.GetType().Name} {parou}");
        }
        // Parar a meio pode dar um erro de rede em vez de um cancelamento
        {
            var d = new UpdateDownload();
            var run = d.Run(async ct => { try { await Task.Delay(-1, ct); } catch { } throw new IOException("ligação cortada"); });
            var fecha = await d.MayClose(() => Task.FromResult(true));
            d.Closing(() => { });
            var fim = await Fim(run);
            C("o erro de um download parado pelo fecho não é um update falhado", fecha && fim == "nada", $"{fecha} {fim}");
        }
        // Uma pergunta que não se conseguiu mostrar não prende o fecho seguinte nem o download
        {
            var d = new UpdateDownload();
            var fim = new TaskCompletionSource<string>();
            var run = d.Run(_ => fim.Task);
            Exception? erro = null;
            try { await d.MayClose(() => throw new InvalidOperationException()); } catch (Exception ex) { erro = ex; }
            fim.SetResult(Sha);
            C("uma pergunta que rebenta não prende o download", erro is InvalidOperationException && await run.WaitAsync(TimeSpan.FromSeconds(5)) == Sha);
        }

        Restos(C);
        Exception? naJanela = null;
        var sta = new Thread(() => { try { NaJanela(C); } catch (Exception ex) { naJanela = ex.GetBaseException(); } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        C("os cenários da janela correram até ao fim", naJanela == null, naJanela?.ToString() ?? "");

        // O nome conta-se já com o servidor que está no ar: fora das famílias com lista fechada (contract.json, bands)
        var repo = SecurityTests.Repo();
        using var contrato = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "worker", "stats", "contract.json")));
        C("o abandono tem nome próprio, que o servidor aceita e o docs/TELEMETRY.md diz",
            !contrato.RootElement.GetProperty("bands").TryGetProperty(UpdateDownload.ClosedCount.Split('_')[0], out _)
            && File.ReadAllText(Path.Combine(repo, "docs", "TELEMETRY.md")).Contains($"`{UpdateDownload.ClosedCount}`"));
    }

    /// <summary>Como acabou um download: o SHA-256 a instalar, "nada", ou o erro que chegaria à janela como um update falhado.</summary>
    static async Task<string> Fim(Task<string> run)
    {
        try { return await run.WaitAsync(TimeSpan.FromSeconds(5)) ?? "nada"; }
        catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
    }

    /// <summary>O que um fecho a meio deixa no disco, na pasta desta cópia (a dos testes).</summary>
    static void Restos(Action<string, bool, string> check)
    {
        var novo = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, AppIds.NewExeName);
        Paths.Ensure();
        var (parte, nota) = (novo + ".part", UpdateRetry.Read());
        void Deixa() { File.WriteAllText(novo, "novo"); File.WriteAllText(parte, "meio"); }
        try
        {
            UpdateRetry.Forget();
            Deixa();
            Updater.DropDownload();
            check("ao parar, o que se descarregou sai do disco", !File.Exists(novo) && !File.Exists(parte), "");
            Deixa();
            Updater.CleanupOld().Wait();
            check("se a app foi cortada antes disso, o arranque seguinte tira-o, e nada o instala", !File.Exists(novo) && !File.Exists(parte), "");
            // O exe que o Windows bloqueou antes continua guardado: só se instala depois de voltar a passar pela assinatura e pelo SHA-256
            var agora = DateTime.UtcNow;
            UpdateRetry.Write(new("99.0.0", Sha, agora, agora, 1));
            Deixa();
            Updater.DropDownload();
            check("um exe guardado de um bloqueio do Windows fica, o meio download sai", File.Exists(novo) && !File.Exists(parte) && UpdateRetry.Read() is { Version: "99.0.0" }, "");
            check("e o guardado não passa se não for o que a release assinada diz", !Updater.KeptMatches(novo, Sha).Result, "");
        }
        finally
        {
            UpdateRetry.Forget();
            if (nota != null) UpdateRetry.Write(nota);
            File.Delete(novo);
            File.Delete(parte);
        }
    }

    /// <summary>O fecho a sério (OnClosing): com o download a correr nada do fecho começa sem a resposta; no fim de sessão do Windows, sim.</summary>
    static void NaJanela(Action<string, bool, string> check)
    {
        var antes = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Calado());
        try
        {
            (bool Cancelou, bool AFechar, bool APerguntar) Fecha(bool descarrega, string? com = null)
            {
                var w = TentarMaisTardeTests.JanelaComAvisos();
                Set(w, "_s", new Settings { CleanupOnExit = true });
                var d = new UpdateDownload();
                if (descarrega) _ = d.Run(ct => Task.Delay(-1, ct).ContinueWith(_ => Sha));
                Set(w, "_download", d);
                if (com != null) Set(w, com, true);
                var e = new CancelEventArgs();
                try { typeof(MainWindow).GetMethod("OnClosing", Inst, [typeof(object), typeof(CancelEventArgs)])!.Invoke(w, [w, e]); } catch (TargetInvocationException) { }
                return (e.Cancel, (bool)Get(w, "_closingDone")!, (bool)Get(w, "_closeAsking")!);
            }
            var r = Fecha(true);
            check("o X com o download a correr não fecha nem começa a desligar nada", r is { Cancelou: true, AFechar: false }, r.ToString());
            r = Fecha(false);
            check("sem download o X fecha como antes", r.AFechar, r.ToString());
            r = Fecha(true, "_sessionEnding");
            check("com o Windows a desligar não se pergunta nada", r is { AFechar: true, APerguntar: false }, r.ToString());
            r = Fecha(true, "_closingDone");
            check("nem quando é a própria atualização a reiniciar a app", r is { Cancelou: false, APerguntar: false }, r.ToString());
            Desiste(check);
            Troca(check);
        }
        finally { SynchronizationContext.SetSynchronizationContext(antes); }
    }

    /// <summary>Depois de Close anyway, na janela: o fecho segue sem perguntar outra vez, só um fecho certo pára o download, e um não deixa-o seguir.</summary>
    static void Desiste(Action<string, bool, string> check)
    {
        foreach (var certo in new[] { true, false })
        {
            var w = TentarMaisTardeTests.JanelaComAvisos();
            Set(w, "_s", new Settings { CleanupOnExit = true });
            Set(w, "_quitting", true);
            var d = new UpdateDownload();
            _ = d.Run(ct => Task.Delay(-1, ct).ContinueWith(_ => Sha));
            Set(w, "_download", d);
            _ = d.MayClose(() => Task.FromResult(true));
            var seguia = d.Running;
            try { Metodo(certo ? "OnClosing" : "StayOpen").Invoke(w, certo ? [w, new CancelEventArgs()] : []); } catch (TargetInvocationException) { }
            if (certo) check("depois de Close anyway o fecho certo pára o download, sem perguntar outra vez", seguia && !d.Running && (bool)Get(w, "_closingDone")!, $"{seguia} {d.Running} {Get(w, "_closingDone")}");
            else check("um não na pergunta seguinte deixa a app aberta e o download a correr", seguia && d.Running && !d.Leaving && !(bool)Get(w, "_quitting")!, $"{seguia} {d.Running} {d.Leaving}");
        }
    }

    /// <summary>Os ficheiros do update a mudar de nome: a app nunca sai a meio, e não os começa a mudar quando já vai a sair.</summary>
    static void Troca(Action<string, bool, string> check)
    {
        MainWindow Nova(params string[] com)
        {
            var w = TentarMaisTardeTests.JanelaComAvisos();
            Set(w, "_s", new Settings { CleanupOnExit = true });
            Set(w, "_download", new UpdateDownload());
            foreach (var c in com) Set(w, c, true);
            return w;
        }
        object? Chama(MainWindow w, string nome, params object[] a)
        {
            try { return Metodo(nome).Invoke(w, a); } catch (TargetInvocationException) { return null; }
        }
        bool X(MainWindow w) { var e = new CancelEventArgs(); Chama(w, "OnClosing", w, e); return e.Cancel; }
        bool Bool(MainWindow w, string nome) => (bool)Get(w, nome)!;

        var w = Nova();
        check("a troca começa com a app aberta", (bool)Chama(w, "BeginSwap")!, "");
        check("o X a meio da troca não fecha nem começa a desligar nada", X(w) && !Bool(w, "_closingDone") && Bool(w, "_closeBusy"), $"{Bool(w, "_closingDone")} {Bool(w, "_closeBusy")}");
        check("e um segundo X espera pelo primeiro", X(w) && !Bool(w, "_closingDone"), "");

        // O exe novo já está no lugar e vai arrancar: esta cópia já largou os atalhos e o trinco (_closingDone), e ainda assim espera
        w = Nova();
        Chama(w, "BeginSwap");
        Set(w, "_closingDone", true);
        check("nem quando a cópia nova está a arrancar", X(w), "");

        w = Nova();
        Chama(w, "BeginSwap");
        Chama(w, "KeepAndClose");
        check("nem a resposta a uma pergunta que já estava aberta", !Bool(w, "_closingDone"), "");

        w = Nova();
        Chama(w, "BeginSwap");
        Chama(w, "EndSwap");
        X(w);
        check("acabada a troca, o X fecha como sempre", Bool(w, "_closingDone"), "");

        w = Nova();
        Chama(w, "BeginSwap");
        Set(w, "_sessionEnding", true);
        X(w);
        check("com o Windows a desligar não se espera pela troca", Bool(w, "_closingDone"), "");

        // O Windows a terminar a sessão com a pasta sem exe: espera por ele, um segundo no máximo, e só com uma troca a correr
        TimeSpan Sessao(bool troca, int? voltaAosMs)
        {
            var dir = Directory.CreateTempSubdirectory("sessao-").FullName;
            try
            {
                var j = Nova();
                if (troca) Chama(j, "BeginSwap");
                Set(j, "_swapExe", Path.Combine(dir, "app.exe"));
                var volta = Task.Run(async () => { if (voltaAosMs is { } ms) { await Task.Delay(ms); File.WriteAllText(Path.Combine(dir, "app.exe"), "nova"); } });
                var desde = System.Diagnostics.Stopwatch.GetTimestamp();
                Metodo("OnSessionEnding").Invoke(j, []);
                var levou = System.Diagnostics.Stopwatch.GetElapsedTime(desde);
                var ha = File.Exists(Path.Combine(dir, "app.exe"));
                volta.Wait();
                return ha || voltaAosMs == null ? levou : TimeSpan.MaxValue;
            }
            finally { Directory.Delete(dir, true); }
        }
        var (espera, limite, sem) = (Sessao(true, 300), Sessao(true, null), Sessao(false, null));
        check("com o Windows a terminar a sessão a meio da troca, a app espera que haja outra vez um exe no nome dela", espera < TimeSpan.FromSeconds(1), $"{(espera == TimeSpan.MaxValue ? "não esperou" : $"{espera.TotalMilliseconds:0} ms")}");
        check("e nunca segura o Windows muito mais do que um segundo", limite > TimeSpan.FromMilliseconds(900) && limite < TimeSpan.FromSeconds(3), $"{limite.TotalMilliseconds:0} ms");
        check("sem troca a correr não espera nada", sem < TimeSpan.FromMilliseconds(500), $"{sem.TotalMilliseconds:0} ms");

        foreach (var saida in new[] { "_closingDone", "_sessionEnding" })
            check($"com a app já a sair ({saida}) a troca nem começa", Chama(Nova(saida), "BeginSwap") is false, "");
    }

    /// <summary>Há dois OnClosing: o da janela do WPF e o do evento, que é o da app.</summary>
    static MethodInfo Metodo(string nome) =>
        nome == "OnClosing" ? typeof(MainWindow).GetMethod(nome, Inst, [typeof(object), typeof(CancelEventArgs)])! : typeof(MainWindow).GetMethod(nome, Inst)!;

    static void Set(object o, string nome, object? v) => typeof(MainWindow).GetField(nome, Inst)!.SetValue(o, v);
    static object? Get(object o, string nome) => typeof(MainWindow).GetField(nome, Inst)!.GetValue(o);

    /// <summary>A janela não tem ecrã: o que se segue à decisão rebenta ao desenhar, e não interessa aqui.</summary>
    sealed class Calado : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { try { d(state); } catch { } }
        public override void Send(SendOrPostCallback d, object? state) => Post(d, state);
    }

    /// <summary>Um servidor que vai mandando, devagar, sem fim.</summary>
    sealed class SemFim : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { await Task.Delay(5, ct); return Math.Min(100, buffer.Length); }
    }
}
