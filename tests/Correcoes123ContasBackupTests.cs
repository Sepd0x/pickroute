using System.IO;
using SRT;
using SRT.Core;

// Correções da 1.2.3 nas contas e nos backups: Next account sem passo de conta não conta como um sim para fechar o Dota 2 ou o Deadlock,
// Undo last restore com o CS2 aberto não baixa a proteção, e os nomes nas linhas das configs não ficam no .zip. Primeiro o comportamento; a fonte não conta como teste.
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
        Guarded(check, "Backups: Undo last restore com o Dota 2 pelo telemóvel", () => UndoComOutroJogo(check));
        Guarded(check, "Relatório: nomes nas configs", () => NomesNasConfigs(check));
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

    // O mesmo com o Dota 2 (ou o Deadlock) numa partida pelo telemóvel e o CS2 fechado: com o cadeado deles, voltar ao No phone
    // passava a partida para a rede de casa. A janela passa ao UndoPlan o Guard.GameHeldOpen, que conta esse jogo como o CS2.
    static void UndoComOutroJogo(Action<string, bool, string> check)
    {
        foreach (var (steamOnEgress, segura) in new[] { (true, true), (false, false) })
        {
            var tmp = Path.Combine(Path.GetTempPath(), "pickroute-undo-dota-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var outro = Path.Combine(tmp, "outro");
                var aqui = Path.Combine(tmp, "aqui");
                Directory.CreateDirectory(outro);
                Directory.CreateDirectory(aqui);
                File.WriteAllText(Path.Combine(aqui, "settings.json"), "{\"Mode\":\"home\",\"LockCs2\":false,\"Language\":\"tr\"}");
                File.WriteAllText(Path.Combine(outro, "settings.json"), "{\"Mode\":\"servers\",\"LockCs2\":true,\"Language\":\"de\"}");
                var t = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
                var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(outro, t, out _)));
                var aside = SettingsBackup.Restore(plan, aqui, t.AddHours(1));
                // CS2 fechado, o Dota 2 aberto, Game only; o Steam pelo telemóvel (com cadeado) ou fora dele (o Dota 2 joga de casa)
                var held = Guard.GameHeldOpen(cs2Running: false, otherGamesOpen: 1, "servers", steamOnEgress);
                var undo = SettingsBackup.UndoPlan(aqui, Path.GetFileName(aside!), t.AddHours(2), held);
                SettingsBackup.Restore(undo, aqui, t.AddHours(3));
                var s = Store.Load(Path.Combine(aqui, "settings.json"), () => new Settings());
                check(segura
                        ? "Backups: Undo last restore com o Dota 2 numa partida pelo telemóvel (CS2 fechado) deixa a proteção como está"
                        : "Backups: Undo last restore com o Dota 2 aberto a jogar de casa (sem cadeado) devolve o que tinhas",
                    held == segura && (segura ? s.Mode == "servers" && s.LockCs2 : s.Mode == "home" && !s.LockCs2) && s.Language == "tr",
                    $"held={held} Mode={s.Mode} LockCs2={s.LockCs2} Language={s.Language}");
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }

    // ------------------------------------------------------------ Nomes nas linhas das configs e das launch options

    // As linhas da Config sync e das launch options escrevem o nome da conta: uma conta que já saiu do Steam não está nas palavras
    // tapadas ao exportar, e o nome ficava no .zip. Cada linha como a app a escreve (QueuedLine e CopiedLines são as da app).
    static void NomesNasConfigs(Action<string, bool, string> check)
    {
        const string T = "2026-12-01 10:00:00 ";
        var linhas = new List<string>
        {
            T + "[Info] Config (Sync now): velhaconta already has the same config.",
            T + "[Info] Config (Sync now): velhaconta not changed: the folder is missing.",
            T + "[Warn] Config (before login): velhaconta not changed: Access is denied.",
            T + "[Info] " + MainWindow.QueuedLine("Sync now", new() { "velhaconta" }),
            T + "[Info] " + MainWindow.QueuedLine("Sync now", new() { "velhaconta", "outraconta" }),
            T + "[Info] Config sync: the main account is now velhaconta.",
            T + "[Info] Config sync: from the main account (velhaconta).",
            T + "[Info] Config sync: from the main account (velha (2)).",
            T + "[Warn] Config undo: velhaconta, outraconta stayed as they were. Restore them from Backups.",
            T + "[Ok] Config: restored the backup of velhaconta from 01/12 09:00.",
            T + "[Ok] Config: saved snapshot \"Main\" from velhaconta.",
            T + "[Info] CS2 launch options: velhaconta is new on this PC; they go in the next time Steam closes (CS2 is open).",
            T + "[Info] CS2 launch options: velhaconta is new on this PC; Steam wasn't restarted (Not now). They go in the next time Steam closes.",
            T + "[Info] CS2 launch options: velhaconta is new on this PC. Steam restarts once to add -condebug -conclearlog, as it only takes them while it is closed.",
        };
        linhas.AddRange(MainWindow.CopiedLines("Sync now", new()
        {
            ("video and binds", " from velhaconta", "outraconta"),
            ("crosshair", " from snapshot Main", "velhaconta"),
            ("game settings", " from outraconta", "c1"), ("game settings", " from outraconta", "c2"), ("game settings", " from outraconta", "c3"),
            ("game settings", " from outraconta", "c4"), ("game settings", " from outraconta", "c5"), ("game settings", " from outraconta", "c6"),
        }).Select(l => T + "[Ok] " + l));
        var c = Report.Clean(string.Join("\n", linhas), null, null);
        check("Relatório: o nome de uma conta que saiu não fica nas linhas das configs e das launch options",
            !c.Contains("velhaconta") && !c.Contains("outraconta") && !c.Contains("velha (2)") && !System.Text.RegularExpressions.Regex.IsMatch(c, @"\bc[1-6]\b"), c.Replace("\n", " | "));
        check("Relatório: o resto das linhas das configs e das launch options fica",
            c.Contains("Config (Sync now): (hidden) already has the same config.") && c.Contains("(hidden) not changed: the folder is missing.")
            && c.Contains("CS2 is open, so the copy to (hidden) waits until it closes.") && c.Contains("CS2 is open, so the copies to 2 accounts wait until it closes.")
            && c.Contains("Config: restored the backup of (hidden) from 01/12 09:00.") && c.Contains("Config: saved snapshot \"Main\" from (hidden).")
            && c.Contains("copied video and binds from (hidden) to (hidden). Backup saved.") && c.Contains("copied crosshair from snapshot Main to (hidden). Backup saved.")
            && c.Contains("copied game settings from (hidden) to 6 accounts ((hidden) and 1 more). Backups saved.")
            && c.Contains("Config undo: (hidden) stayed as they were.") && c.Contains("[Info] Config sync: from the main account ((hidden)).") && c.Contains("CS2 launch options: (hidden) is new on this PC; Steam wasn't restarted (Not now).")
            && c.Contains("CS2 launch options: (hidden) is new on this PC. Steam restarts once"), c.Replace("\n", " | "));
        check("Relatório: limpar duas vezes as linhas das configs dá o mesmo", Report.Clean(c, null, null) == c, "");
    }
}
