using System.IO;
using SRT;
using SRT.Core;

// Correções da 1.2.3 nas contas e nos backups: Next account sem passo de conta não conta como um sim para fechar o Dota 2 ou o Deadlock.
// Primeiro o comportamento; a fonte não conta como teste.
static class Correcoes123ContasBackupTests
{
    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static void Guarded(Action<string, bool, string> check, string name, Action test)
    {
        try { test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static void Run(Action<string, bool, string> check)
    {
        Guarded(check, "Outros jogos: Next account sem passo de conta", () => NextSemConta(check));
    }

    // ------------------------------------------------------------ Next account sem passo de conta

    // Com Next account só com New IP e Rejoin (ou o módulo Accounts desligado) nada perguntava pelo Dota 2 ou pelo Deadlock, mas os jogos
    // abertos ficavam guardados como aceites: o Restart Steam do rejoin (e o "Steam is on another network" do Connect) via-os como um
    // sim e fechava o Steam com o jogo aberto, sem perguntar.
    static void NextSemConta(Action<string, bool, string> check)
    {
        var open = new List<string> { "Dota 2", "Deadlock" };
        var joined = string.Join(",", open);
        var semPergunta = MainWindow.OtherGamesAccepted(false, false, open);
        check("Outros jogos: Next account sem passo de conta não perguntou, por isso nada fica aceite e o Restart Steam pergunta",
            semPergunta == null && semPergunta != joined && MainWindow.OtherGamesWhen(open.Count, false) == MainWindow.OtherGamesStep.Ask, semPergunta ?? "null");
        check("Outros jogos: com o passo de conta e o teu sim, os jogos abertos ficam aceites (a troca lá dentro não pergunta outra vez)",
            MainWindow.OtherGamesAccepted(true, false, open) == joined, MainWindow.OtherGamesAccepted(true, false, open) ?? "null");
        check("Outros jogos: numa automação nada fica aceite, com ou sem passo de conta",
            MainWindow.OtherGamesAccepted(true, true, open) == null && MainWindow.OtherGamesAccepted(false, true, open) == null, "");
    }
}
