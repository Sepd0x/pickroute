#nullable enable
using System.IO;
using System.Reflection;
using SRT;
using SRT.Core;

// A instalação sem clique pára no último momento (abriu-se um jogo, ligou-se a proteção) e outro programa prende o exe: a app não consegue voltar
// ao seu nome. Ninguém tentou arrancar a versão nova, por isso a app não pode dizer que ela não arrancou nem mandar apagá-la.
static class ParouNoLugarTests
{
    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static void Run(Action<string, bool, string> check)
    {
        NosFicheiros(check);
        NaJanela(check);
    }

    /// <summary>Instala em ficheiros de teste, com outro programa a prender um deles no instante em que a instalação pára.</summary>
    static (Exception? Erro, string NoLugar, string Antiga, List<string> Log) Para(Func<string, string, string> qual)
    {
        var dir = Directory.CreateTempSubdirectory("parou-").FullName;
        var (exe, novo, velho) = (Path.Combine(dir, "app.exe"), Path.Combine(dir, "app.new.exe"), Path.Combine(dir, "app.exe.old"));
        var ditas = new List<string>();
        void Linha(LogEntry l) { lock (ditas) ditas.Add(l.Text); }
        FileStream? preso = null;
        Log.Added += Linha;
        try
        {
            File.WriteAllText(exe, "velha");
            File.WriteAllText(novo, "nova");
            Exception? erro = null;
            bool Ainda() { preso = new FileStream(qual(exe, velho), FileMode.Open, FileAccess.Read, FileShare.Read); return false; }
            var passos = new Updater.InstallSteps(_ => 0, [], _ => { }, (_, _) => { }, () => throw new InvalidOperationException("arrancou"), (_, _) => true, Still: Ainda);
            try { Updater.InstallAt(exe, novo, velho, Updater.Sha256Of(novo), passos); }
            catch (Exception ex) { erro = ex; }
            string Le(string f) => File.Exists(f) ? File.ReadAllText(f) : "";
            lock (ditas) return (erro, Le(exe), Le(velho), [.. ditas]);
        }
        finally
        {
            Log.Added -= Linha;
            preso?.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    static void NosFicheiros(Action<string, bool, string> check)
    {
        var (erro, noLugar, antiga, log) = Para((exe, _) => exe);
        var diz = erro == null ? "" : MainWindow.UpdateFailureSays(erro, "1.2.6", next: "1.2.7");
        check("Parou no lugar: a nova fica no nome de sempre, e a app sabe que ninguém a tentou arrancar",
            noLugar == "nova" && antiga == "velha" && erro is Updater.RollbackFailedException { NewInPlace: true, Tried: false, OpensNextTime: true }, $"{noLugar} {antiga} {erro?.GetType().Name}");
        check("Parou no lugar: diz que abre na próxima vez, sem mandar apagar nada", diz == "Pickroute 1.2.7 is installed. It opens the next time you open the app.", diz);
        check("Parou no lugar: o Log também não manda apagar a nova nem diz que ela não arrancou", !log.Any(l => l.Contains("delete the first") || l.Contains("didn't start")), string.Join(" | ", log));
        check("Parou no lugar: a app não desiste desta versão", erro != null && !UpdateAuto.GivesUp(erro, 1) && !UpdateAuto.GivesUp(erro, 50), "");

        (erro, noLugar, antiga, _) = Para((_, velho) => velho);
        diz = erro == null ? "" : MainWindow.UpdateFailureSays(erro, "1.2.6", next: "1.2.7");
        check("Parou a meio e não ficou app no nome de sempre: diz como a pôr lá, sem dizer que a nova não arrancou",
            noLugar == "" && antiga == "velha" && erro is Updater.RollbackFailedException { NewInPlace: false, Tried: false, OpensNextTime: false }
            && diz.StartsWith("The update stopped halfway") && diz.Contains("app.exe.old to app.exe") && !diz.Contains("didn't start") && !diz.Contains("delete"), $"{noLugar} {antiga} {diz}");

        var tentada = new Updater.RollbackFailedException(@"C:\a\app.exe", @"C:\a\app.exe.old", new IOException("x"), newInPlace: true);
        check("Parou no lugar: uma versão que se tentou arrancar e não arrancou continua a dizer-se como antes",
            tentada.Tried && !tentada.OpensNextTime && UpdateAuto.GivesUp(tentada, 1) && MainWindow.UpdateFailureSays(tentada, "1.2.6").StartsWith("The new version didn't start, and it is still in the app's place."), "");
    }

    /// <summary>A janela: diz-se uma vez, a nota sai, e até a app fechar nada se descarrega nem se tenta.</summary>
    static void NaJanela(Action<string, bool, string> check)
    {
        Exception? erro = null;
        var resultados = new List<(string, bool, string)>();
        var (olha, frente) = (RegionGame.Look, FullScreen.Front);
        var th = new Thread(() =>
        {
            try
            {
                RegionGame.Look = _ => false;
                FullScreen.Front = () => IntPtr.Zero;
                static object? Chama(object o, string nome, params object?[] a) => o.GetType().GetMethod(nome, Inst)!.Invoke(o, a);
                var w = TentarMaisTardeTests.JanelaComAvisos();
                void Poe(string nome, object? v) => w.GetType().GetField(nome, Inst)!.SetValue(w, v);
                Poe("_s", new Settings { UpdateInstall = UpdateInstall.Automatic, CheckUpdates = true });
                Poe("_demo", true);
                var agora = DateTime.UtcNow;
                var nota = new UpdateRetry.Kept("99.1.0", new string('a', 64), agora, agora, 1, Auto: true);
                var guardou = UpdateRetry.Write(nota);
                var antes = (bool)Chama(w, "FetchFits")!;
                var ex = new Updater.RollbackFailedException(@"C:\a\app.exe", @"C:\a\app.exe.old", new OperationCanceledException("x"), newInPlace: true, tried: false);
                var toast = TentarMaisTardeTests.Avisa(w, () => Chama(w, "KeepInPlace", ex, "99.1.0"));
                resultados.Add(("Parou no lugar: a janela di-lo sem ser um erro, e a versão deixa de estar por instalar",
                    guardou && toast is { Tone: "Info", Action: null } && toast.Text == "Pickroute 99.1.0 is installed. It opens the next time you open the app." && UpdateRetry.Read() == null, $"{toast?.Tone} {toast?.Text}"));
                resultados.Add(("Parou no lugar: até a app fechar não descarrega outra vez", antes && !(bool)Chama(w, "FetchFits")!, antes.ToString()));
                // A nota que não se conseguiu apagar: nenhuma volta desiste da versão nem diz mais nada
                UpdateRetry.Write(nota);
                var sino = (NoticeCenter)w.GetType().GetField("_notices", Inst)!.GetValue(w)!;
                var ditos = sino.Items.Count;
                ((Task)Chama(w, "RetryBlockedUpdate", Environment.TickCount64 - (long)TimeSpan.FromHours(1).TotalMilliseconds)!).Wait(TimeSpan.FromSeconds(5));
                resultados.Add(("Parou no lugar: as voltas seguintes não tentam nem dizem nada", UpdateRetry.Read() == nota && sino.Items.Count == ditos, $"{ditos} {sino.Items.Count}"));
            }
            catch (Exception ex) { erro = ex; }
            finally { UpdateRetry.Forget(); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        (RegionGame.Look, FullScreen.Front) = (olha, frente);
        check("Parou no lugar: o cenário da janela correu até ao fim", erro == null, erro?.ToString() ?? "");
        foreach (var (n, ok, d) in resultados) check(n, ok, d);
    }
}
