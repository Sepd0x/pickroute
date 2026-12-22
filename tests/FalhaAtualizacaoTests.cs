#nullable enable
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using SRT;
using SRT.Core;

// Uma atualização que falha diz porquê (UpdateFailure). Dantes mostrava o erro do .NET como vinha ("A task was canceled." quando o
// GitHub demorava mais de 20 s) e o Log não dizia mais nada.
static class FalhaAtualizacaoTests
{
    static IOException Ficheiro(int code) => new("The process cannot access the file.", unchecked((int)0x80070000) | code);

    static readonly Updater.Release Nova = new("9.9.9", "v9.9.9", "https://github.com/Sepd0x/pickroute/releases/tag/v9.9.9", "https://x/e", "https://x/s", 1, "https://x/sig");

    public static void Run(Action<string, bool, string> check)
    {
        void E(string nome, Exception ex, UpdateStep passo, UpdateFailKind quer) =>
            check("Falha do Update: " + nome, UpdateFailure.Of(ex, passo) == quer, UpdateFailure.Of(ex, passo).ToString());

        // ---- O tipo de falha
        E("a procura que passa dos 20 s é o GitHub que não respondeu", new TaskCanceledException(), UpdateStep.Search, UpdateFailKind.Unreachable);
        E("e também cancelada de outra forma", new OperationCanceledException(), UpdateStep.Search, UpdateFailKind.Unreachable);
        E("sem rede (o nome não resolve)", new HttpRequestException("x", new SocketException(11001)), UpdateStep.Search, UpdateFailKind.Unreachable);
        E("o Latest embrulha o prazo da API", new HttpRequestException("x", new TaskCanceledException("t", new TimeoutException())), UpdateStep.Search, UpdateFailKind.Unreachable);
        E("a API recusa (403) é uma resposta do GitHub, não falta de rede", new HttpRequestException("x", new HttpRequestException("403", null, HttpStatusCode.Forbidden)), UpdateStep.Search, UpdateFailKind.GithubAnswer);
        E("uma resposta que não é JSON também", new HttpRequestException("x", new JsonException("y")), UpdateStep.Search, UpdateFailKind.GithubAnswer);
        E("um 404 no download", new HttpRequestException("404", null, HttpStatusCode.NotFound), UpdateStep.Download, UpdateFailKind.GithubAnswer);
        E("sem ligação ao começar o download", new HttpRequestException("x", new SocketException(10061)), UpdateStep.Download, UpdateFailKind.Unreachable);
        E("30 s sem receber nada a meio", new TimeoutException(), UpdateStep.Download, UpdateFailKind.DownloadStopped);
        E("a ligação cai a meio", new HttpIOException(HttpRequestError.ResponseEnded), UpdateStep.Download, UpdateFailKind.DownloadStopped);
        E("a ligação é cortada a meio", new IOException("x", new SocketException(10054)), UpdateStep.Download, UpdateFailKind.DownloadStopped);
        E("o disco cheio durante o download", Ficheiro(112), UpdateStep.Download, UpdateFailKind.DiskFull);
        E("o disco cheio (o outro código)", Ficheiro(39), UpdateStep.Check, UpdateFailKind.DiskFull);
        E("ficheiro preso por outro programa", Ficheiro(32), UpdateStep.Swap, UpdateFailKind.FileBlocked);
        E("acesso negado", new UnauthorizedAccessException(), UpdateStep.Download, UpdateFailKind.FileBlocked);
        E("acesso negado ao arrancar", new Win32Exception(5), UpdateStep.Start, UpdateFailKind.FileBlocked);
        E("assinatura ou SHA-256 que não batem", new InvalidDataException("x"), UpdateStep.Check, UpdateFailKind.NotVerified);
        E("o Windows recusa", new Win32Exception(4551), UpdateStep.Start, UpdateFailKind.WindowsRefused);
        E("o rollback falhado ganha à recusa que o causou", new Updater.RollbackFailedException("a", "b", new Win32Exception(4551)), UpdateStep.Start, UpdateFailKind.RollbackFailed);
        // Nunca uma causa que não se sabe
        E("um cancelamento ao arrancar não é culpa do GitHub", new TaskCanceledException(), UpdateStep.Start, UpdateFailKind.Other);
        E("dados estranhos fora da verificação não são uma assinatura errada", new InvalidDataException("the file is too big"), UpdateStep.Download, UpdateFailKind.Other);
        E("um vírus apontado pelo Windows (225) fica com as palavras do Windows", new Win32Exception(225), UpdateStep.Start, UpdateFailKind.Other);
        E("um ficheiro que desapareceu", new FileNotFoundException("x"), UpdateStep.Check, UpdateFailKind.Other);
        E("sem passo, a rede não se adivinha", new TaskCanceledException(), UpdateStep.Unknown, UpdateFailKind.Other);

        // ---- O passo vai escrito no erro, que passa igual
        var marcado = new IOException("x");
        Exception? veio = null;
        try { UpdateFailure.At(UpdateStep.Swap, () => UpdateFailure.At(UpdateStep.Check, () => throw marcado)); } catch (Exception ex) { veio = ex; }
        check("Falha do Update: o erro passa igual e fica com o passo de dentro", ReferenceEquals(veio, marcado) && UpdateFailure.StepOf(marcado) == UpdateStep.Check, "");
        check("Falha do Update: o passo lê-se também do erro de dentro", UpdateFailure.StepOf(new Exception("fora", marcado)) == UpdateStep.Check, "");
        check("Falha do Update: uma release sem assinatura cai no passo da verificação, sem tocar na rede",
            Falha(() => Updater.Download(Nova with { SigUrl = null }, null).GetAwaiter().GetResult()) is { } semSig && UpdateFailure.Of(semSig) == UpdateFailKind.NotVerified, "");

        ForaDaJanela(check);

        // ---- O que se diz
        string Diz(Exception ex, UpdateStep passo) => MainWindow.UpdateFailureSays(UpdateFailure.Mark(ex, passo), "1.2.5");
        var textos = new Dictionary<UpdateFailKind, string>
        {
            [UpdateFailKind.Unreachable] = Diz(new TaskCanceledException(), UpdateStep.Search),
            [UpdateFailKind.GithubAnswer] = Diz(new HttpRequestException("403", null, HttpStatusCode.Forbidden), UpdateStep.Search),
            [UpdateFailKind.DownloadStopped] = Diz(new TimeoutException(), UpdateStep.Download),
            [UpdateFailKind.DiskFull] = Diz(Ficheiro(112), UpdateStep.Download),
            [UpdateFailKind.FileBlocked] = Diz(Ficheiro(32), UpdateStep.Swap),
            [UpdateFailKind.NotVerified] = Diz(new InvalidDataException("x"), UpdateStep.Check),
            [UpdateFailKind.WindowsRefused] = Diz(new Win32Exception(4551), UpdateStep.Start),
            [UpdateFailKind.RollbackFailed] = Diz(new Updater.RollbackFailedException(@"C:\a\app.exe", @"C:\a\app.exe.old", new Win32Exception(4551)), UpdateStep.Start),
            [UpdateFailKind.Other] = Diz(new InvalidOperationException("Something odd happened"), UpdateStep.Swap),
        };
        check("Falha do Update: cada tipo tem o seu texto", textos.Count == Enum.GetValues<UpdateFailKind>().Length && textos.Values.Distinct().Count() == textos.Count, "");
        foreach (var (k, t) in textos)
        {
            check($"Falha do Update: {k} não mostra o erro do .NET", !t.Contains("canceled", StringComparison.OrdinalIgnoreCase) && !t.Contains("Exception"), t);
            if (k != UpdateFailKind.RollbackFailed) check($"Falha do Update: {k} diz que esta versão continua a funcionar", t.Contains(k == UpdateFailKind.WindowsRefused ? "and it works" : "keeps working"), t);
            check($"Falha do Update: {k} não manda desligar nem contornar a proteção do Windows", !t.Contains("turn off", StringComparison.OrdinalIgnoreCase) && !t.Contains("bypass", StringComparison.OrdinalIgnoreCase) && !t.Contains("disable", StringComparison.OrdinalIgnoreCase), t);
        }
        check("Falha do Update: o resto fica com a mensagem original", textos[UpdateFailKind.Other].Contains("Something odd happened."), textos[UpdateFailKind.Other]);
        check("Falha do Update: uma verificação falhada diz que nada foi instalado e não manda buscar o mesmo ficheiro à mão",
            textos[UpdateFailKind.NotVerified].Contains("nothing was installed") && !textos[UpdateFailKind.NotVerified].Contains("release page"), "");
        check("Falha do Update: um erro sem mensagem nunca sai em branco", Diz(new FileNotFoundException("", "X, Version=1.0"), UpdateStep.Swap).Contains("FileNotFoundException: X."), "");

        // ---- O Log
        var log = UpdateFailure.LogLine(UpdateFailure.Mark(new HttpRequestException("API said no", new HttpRequestException("inner", null, HttpStatusCode.Forbidden)), UpdateStep.Search), "v1.3.0", "1.2.5");
        check("Falha do Update: o Log diz o passo, o tipo, o HTTP e as versões", log.Contains("asking GitHub") && log.Contains("HttpRequestException") && log.Contains("HTTP 403") && log.Contains("1.3.0") && log.Contains("1.2.5") && log.Contains("API said no"), log);
        log = UpdateFailure.LogLine(UpdateFailure.Mark(new Win32Exception(4551, "blocked"), UpdateStep.Start), "1.3.0", "1.2.5");
        check("Falha do Update: o Log diz o código do Windows e o Smart App Control (o aviso no ecrã já não diz)", log.Contains("starting the new version") && log.Contains("Win32Exception") && log.Contains("Windows error 4551")
            && log.Contains("blocked. Windows (Smart App Control) blocked it. The app stays on 1.2.5."), log);
        log = UpdateFailure.LogLine(UpdateFailure.Mark(new Win32Exception(1260, "group policy"), UpdateStep.Start), "1.3.0", "1.2.5");
        check("Falha do Update: uma política de grupo (1260) não é dada no Log como Smart App Control", log.Contains("Windows error 1260") && !log.Contains("Smart App Control"), log);
        log = UpdateFailure.LogLine(UpdateFailure.Mark(new InvalidOperationException("fora", new IOException(@"C:\Users\Exemplo\x.dll")), UpdateStep.Swap), null!, "1.2.5");
        check("Falha do Update: o Log não ganha caminhos que vinham só no erro de dentro", !log.Contains("Exemplo") && log.Contains("IOException"), log);

        // ---- A procura falha mas já se sabia de uma versão nova
        var avisos = new List<Exception>();
        Updater.Release? Procura(Func<CancellationToken, Task<Updater.Release>> busca, Updater.Release? sabida, int ms = 5000) =>
            Updater.LatestOrKnown(busca, sabida!, "1.2.5", TimeSpan.FromMilliseconds(ms), avisos.Add).GetAwaiter().GetResult();
        static Task<Updater.Release> Cai() => Task.FromException<Updater.Release>(new HttpRequestException("x"));
        check("Procura do Update: respondeu, vale a resposta", Procura(_ => Task.FromResult(Nova with { Version = "9.9.10" }), Nova)?.Version == "9.9.10" && avisos.Count == 0, "");
        check("Procura do Update: sem resposta útil fica a que já se sabia", Procura(_ => Task.FromResult<Updater.Release>(null!), Nova) == Nova && avisos.Count == 0, "");
        check("Procura do Update: falhou e já se sabia de uma mais nova, segue com ela e diz ao Log", Procura(_ => Cai(), Nova) == Nova && avisos.Count == 1 && UpdateFailure.StepOf(avisos[0]) == UpdateStep.Search, "");
        check("Procura do Update: o prazo esgotado também", Procura(async ct => { await Task.Delay(Timeout.Infinite, ct); return null!; }, Nova, 50) == Nova && avisos.Count == 2, "");
        foreach (var (nome, sabida) in new (string, Updater.Release?)[] { ("nada sabido", null), ("a sabida não é mais nova", Nova with { Version = "1.2.5" }), ("a sabida não tem assinatura", Nova with { SigUrl = null }) })
            check($"Procura do Update: falhou e {nome}, dá o erro com o passo", Falha(() => Procura(_ => Cai(), sabida)) is HttpRequestException f && UpdateFailure.Of(f) == UpdateFailKind.Unreachable, "");
    }

    /// <summary>
    /// A procura, o download e a verificação trabalham fora da thread que os chama (a da janela): cada um falha logo à partida, sem rede,
    /// e o que conta é em que thread o erro nasceu.
    /// </summary>
    static void ForaDaJanela(Action<string, bool, string> check)
    {
        void F(string nome, Func<Task> corre)
        {
            var minha = 0;
            var nasceu = new List<int>();
            void Ouve(object? _, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) { if (e.Exception is InvalidDataException or OperationCanceledException) lock (nasceu) nasceu.Add(Environment.CurrentManagedThreadId); }
            Exception? erro = null;
            var t = new Thread(() =>
            {
                minha = Environment.CurrentManagedThreadId;
                try { corre().GetAwaiter().GetResult(); } catch (Exception ex) { erro = ex; }
            });
            AppDomain.CurrentDomain.FirstChanceException += Ouve;
            try { t.Start(); t.Join(20000); } finally { AppDomain.CurrentDomain.FirstChanceException -= Ouve; }
            // o GetResult volta a lançar o mesmo erro na thread que chamou: vale a primeira vez
            check($"Update fora da janela: {nome}", erro != null && nasceu.Count > 0 && nasceu[0] != minha, $"{erro?.GetType().Name} {minha} {string.Join(",", nasceu)}");
        }
        F("o download", () => Updater.Download(Nova with { SigUrl = null }, null));
        F("a verificação do exe guardado", () => Updater.CheckKept(Nova with { SigUrl = null }));
        F("a procura", () => Updater.Latest(false, new CancellationToken(true)));
    }

    static Exception? Falha(Action a) { try { a(); return null; } catch (Exception ex) { return ex; } }
}
