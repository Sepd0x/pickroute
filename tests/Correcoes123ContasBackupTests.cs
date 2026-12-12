using System.IO;
using SRT;
using SRT.Core;

// Correções da 1.2.3 nas contas e nos backups: Next account sem passo de conta não conta como um sim para fechar o Dota 2 ou o Deadlock,
// e Undo last restore com o CS2 aberto não baixa a proteção. Primeiro o comportamento; a fonte não conta como teste.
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
        Guarded(check, "Backups: Undo last restore com o CS2 aberto", () => UndoComCs2(check));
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

    // ------------------------------------------------------------ Undo last restore com o CS2 aberto

    // A cópia de recuperação punha as 7 definições de proteção como eram, sem olhar para o que cobrem agora: com o CS2 aberto, um Undo
    // podia voltar a No phone (ou Whole PC a Game only, CS2 sem trinco, Steam fora do telemóvel), a pergunta dizia que a proteção ficava
    // ligada e o jogo passava ao IP de casa a meio da partida. Com o CS2 aberto ficam como estão (e a pergunta diz); fechado, voltam.
    static void UndoComCs2(Action<string, bool, string> check)
    {
        foreach (var cs2 in new[] { true, false })
        {
            var tmp = Path.Combine(Path.GetTempPath(), "pickroute-undo-cs2-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var outro = Path.Combine(tmp, "outro");
                var aqui = Path.Combine(tmp, "aqui");
                Directory.CreateDirectory(outro);
                Directory.CreateDirectory(aqui);
                // Antes do restauro: No phone. O backup restaurado trouxe Game only, a proteção de agora.
                File.WriteAllText(Path.Combine(aqui, "settings.json"), "{\"Mode\":\"home\",\"LockCs2\":false,\"Language\":\"tr\"}");
                File.WriteAllText(Path.Combine(outro, "settings.json"), "{\"Mode\":\"servers\",\"LockCs2\":true,\"Language\":\"de\"}");
                var t = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
                var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(outro, t, out _)));
                var aside = SettingsBackup.Restore(plan, aqui, t.AddHours(1));
                var undo = SettingsBackup.UndoPlan(aqui, Path.GetFileName(aside!), t.AddHours(2), cs2);
                var pergunta = MainWindow.RestoreQuestion(undo, null);
                SettingsBackup.Restore(undo, aqui, t.AddHours(3));
                var s = Store.Load(Path.Combine(aqui, "settings.json"), () => new Settings());
                if (cs2)
                {
                    check("Backups: Undo last restore com o CS2 aberto deixa a proteção como está (Game only, CS2 com trinco); o resto volta",
                        s.Mode == "servers" && s.LockCs2 && s.Language == "tr", $"Mode={s.Mode} LockCs2={s.LockCs2} Language={s.Language}");
                    check("Backups: a pergunta do Undo com o CS2 aberto diz que a proteção fica como está",
                        undo.Ok && pergunta.Contains(Loc.T("Protection settings: they stay as they are on this PC")) && undo.KeptHere.Contains("Mode") && undo.KeptHere.Contains("LockCs2"),
                        pergunta.Replace("\n", " | "));
                }
                else
                {
                    check("Backups: Undo last restore com o CS2 fechado devolve o que tinhas (No phone, CS2 sem trinco)",
                        s.Mode == "home" && !s.LockCs2 && s.Language == "tr", $"Mode={s.Mode} LockCs2={s.LockCs2} Language={s.Language}");
                    check("Backups: a pergunta do Undo com o CS2 fechado não diz que nada fica desligado",
                        undo.Ok && undo.ComesBackOff.Count == 0 && undo.KeptHere.Count == 0, pergunta.Replace("\n", " | "));
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }

}
