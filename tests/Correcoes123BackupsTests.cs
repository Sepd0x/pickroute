using System.IO;
using SRT;
using SRT.Core;

// Correções da 1.2.3 nos backups e no relatório: Undo last restore devolve o que tinhas (a cópia de recuperação é desta máquina, não
// de outra pessoa), uma gravação que falha no backup automático não deixa o Restore e o Undo presos, e os nomes de contas que já
// saíram do Steam (e o jogador seguido) não ficam no .zip. Primeiro o comportamento; só se lê a fonte quando ele precisa da janela.
static class Correcoes123BackupsTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        if (open < 0) return "";
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-backups-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static void Guarded(Action<string, bool, string> check, string name, Action test)
    {
        try { test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static void Run(Action<string, bool, string> check)
    {
        Guarded(check, "Backups: Undo last restore", () => UndoComoDeFora(check));
        Guarded(check, "Backups: backup automático preso", () => BackupPreso(check));
        Guarded(check, "Relatório: nomes que saíram", () => NomesQueSairam(check));
    }

    // ------------------------------------------------------------ Undo last restore trata a cópia de recuperação como de outra pessoa

    // O UndoPlan lia a pasta de recuperação (desta máquina, na pasta de dados só de admin) pelo mesmo caminho de um ficheiro de fora: o
    // modo No phone e a peça do telemóvel desligada não voltavam, as automações voltavam Off e sem o teu sim, o Discord desligado e sem
    // os botões e o Application ID, os programas de Abrir com o CS2 desligados. Restauras por engano o backup de outra pessoa, carregas
    // em Undo last restore e não voltavas ao que tinhas.
    static void UndoComoDeFora(Action<string, bool, string> check)
    {
        var tmp = Temp("undo");
        try
        {
            var amigo = Path.Combine(tmp, "amigo");
            var aqui = Path.Combine(tmp, "aqui");
            Directory.CreateDirectory(amigo);
            Directory.CreateDirectory(aqui);
            File.WriteAllText(Path.Combine(amigo, "settings.json"), "{\"Mode\":\"servers\",\"PartPhone\":true,\"Language\":\"de\"}");
            File.WriteAllText(Path.Combine(aqui, "settings.json"), "{\"Mode\":\"home\",\"PartPhone\":false,\"DiscordPresence\":true,\"Language\":\"tr\","
                + "\"DiscordLook\":{\"OwnAppId\":\"123456789012345678\",\"Buttons\":[{\"Label\":\"Site\",\"Url\":\"https://example.com\"}]},"
                + "\"Automations\":[{\"Template\":\"kick-rejoin\",\"On\":true,\"Agreed\":true}],"
                + "\"OpenWithCs2\":[{\"Path\":\"C:\\\\Tools\\\\a.exe\",\"Enabled\":true}]}");
            var t = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
            var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(amigo, t, out _)));
            var aside = SettingsBackup.Restore(plan, aqui, t.AddHours(1));
            var undo = SettingsBackup.UndoPlan(aqui, Path.GetFileName(aside!), t.AddHours(2));
            check("Backups: Undo last restore não diz que o que tinhas volta desligado", undo.Ok && undo.ComesBackOff.Count == 0 && undo.KeptHere.Count == 0,
                string.Join(" | ", undo.ComesBackOff.Concat(undo.KeptHere)));
            SettingsBackup.Restore(undo, aqui, t.AddHours(3));
            var s = Store.Load(Path.Combine(aqui, "settings.json"), () => new Settings());
            check("Backups: Undo last restore devolve o modo No phone, a peça do telemóvel desligada e o Discord ligado, como estavam",
                s.Mode == "home" && !s.PartPhone && s.DiscordPresence && s.Language == "tr", $"Mode={s.Mode} PartPhone={s.PartPhone} Discord={s.DiscordPresence} Language={s.Language}");
            check("Backups: Undo last restore devolve os botões e o Application ID do Discord, as automações ligadas e aceites e Abrir com o CS2",
                s.DiscordLook?.OwnAppId == "123456789012345678" && s.DiscordLook.Buttons.Count == 1 && s.Automations.Count == 1 && s.Automations[0].On && s.Automations[0].Agreed
                && s.OpenWithCs2.Count == 1 && s.OpenWithCs2[0].Enabled,
                $"AppId={s.DiscordLook?.OwnAppId} Buttons={s.DiscordLook?.Buttons.Count} Auto={s.Automations.FirstOrDefault()?.On}/{s.Automations.FirstOrDefault()?.Agreed} OpenWith={s.OpenWithCs2.FirstOrDefault()?.Enabled}");

            // O backup de fora continua com as defesas: o mesmo settings.json num .zip não liga nada nem baixa a proteção
            var fora = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(aqui, t.AddHours(4), out _)));
            check("Backups: um backup de fora continua a vir com o Discord, as automações e Abrir com o CS2 desligados e a proteção desta máquina",
                fora.Ok && fora.ComesBackOff.Count >= 4 && fora.KeptHere.Contains("Mode") && fora.KeptHere.Contains("PartPhone"), string.Join(" | ", fora.ComesBackOff.Concat(fora.KeptHere)));
        }
        finally { Drop(tmp); }
    }

    // ------------------------------------------------------------ Backup automático preso depois de uma gravação que falha

    // O WatchAutoBackup punha _autoBackupRunning = true e só depois gravava as definições, fora de try: com o disco cheio (ou um
    // settings.json só de leitura) a exceção saía, o ContinueWith que o repõe nunca corria, e o Restore e o Undo diziam para sempre "an
    // automatic backup is still being saved" até reiniciar. Lido na fonte: precisa da janela.
    static void BackupPreso(Action<string, bool, string> check)
    {
        var w = Body(Src("Views", "MainWindow.Backup.cs"), "void WatchAutoBackup(");
        var flag = w.IndexOf("_autoBackupRunning = true;", StringComparison.Ordinal);
        var save = w.IndexOf("SaveSettings();", StringComparison.Ordinal);
        var guarded = flag >= 0 && save >= 0 && (save < flag || w[flag..save].Contains("try"));
        check("Backups: uma gravação que falha no backup automático não deixa o Restore e o Undo presos até reiniciar",
            w.Length > 0 && guarded, "");
        // E não tenta a cada segundo: uma falha espera uma hora, como a do próprio backup
        var fail = flag > 0 ? w[..flag] : "";
        check("Backups: a gravação que falha espera uma hora antes de tentar outra vez, sem mensagem a cada tick",
            fail.Contains("catch") && fail.Contains("_autoBackupRetry = now.AddHours(1);") && fail.Contains("Log.WarnOnce(\"auto-backup\""), "");
    }

    // ------------------------------------------------------------ Nomes de contas que já saíram ficam no .zip do relatório

    // As palavras pessoais só conhecem as contas e as marcas de agora; para as que saíram, o relatório só cobria cinco frases do Log.
    // "Account switch to X stopped", "Profiles: signed in to X.", "X marked as banned on" e "following X to" ficavam no .zip que vai
    // para o servidor, e o login aparece quando a conta não tem nome Steam. Cada linha da app que escreve um nome de conta ou de jogador.
    static void NomesQueSairam(Action<string, bool, string> check)
    {
        const string T = "2026-12-01 10:00:00 ";
        var linhas = new[]
        {
            T + "[Info] Account switch to velhaconta stopped: the app is closing.",
            T + "[Ok] Profiles: signed in to velhaconta.",
            T + "[Warn] velhaconta marked as banned on 198.51.100.7:27015",
            T + "[Warn] velhaconta marked as banned on 198.51.100.7:27015 and 2 other servers of the same community",
            T + "[Info] Auto-join: following jogadorx to 198.51.100.7:27015.",
            T + "[Info] Auto-join: following jogador x to y to 198.51.100.7:27015.",
            T + "[Info] Steam came up on another account instead of velhaconta: trying once more.",
            T + "[Warn] velhaconta: 1 VAC, 2 game bans.",
            T + "[Warn] velhaconta: 0 VAC, 1 game ban.",
            T + "[Warn] Couldn't refresh velhaconta's profile: The operation has timed out.",
            T + "[Info] Hotkey: velhaconta is already the account in use.",
            T + "[Info] Tray: log in to velha.conta.",
            T + "[Info] Kick: new IP, log in to velhaconta, rejoin 198.51.100.7:27015.",
            T + "[Info] Config sync: from the main account (velhaconta).",
            T + "[Warn] CS2 says velhaconta has a competitive cooldown. A new IP won't help. Console: x",
            T + "[Info] The ban on 198.51.100.7:27015 is marked on velhaconta.",
            T + "[Info] Rejoin: velhaconta is banned on 198.51.100.7:27015, so the rejoin also switches account.",
            T + "[Info] Profiles: signed out of velhaconta (sign-in deleted).",
            T + "[Info] Profiles: copied velhaconta's look (public profile).",
            T + "[Info] Profiles: velhaconta is new; the auto template was skipped.",
        };
        var c = Report.Clean(string.Join("\n", linhas), null, null);
        check("Relatório: o nome ou o login de uma conta que já saiu do Steam (e um jogador seguido) não fica no .zip",
            !c.Contains("velhaconta") && !c.Contains("velha.conta") && !c.Contains("jogador"), c.Replace("\n", " | "));
        // O resto da linha fica: o que aconteceu e onde
        check("Relatório: o que aconteceu e o servidor ficam nas linhas dos nomes",
            c.Contains("[Info] Account switch to (hidden) stopped: the app is closing.") && c.Contains("[Warn] (hidden) marked as banned on 198.51.100.7:27015 and 2 other servers")
            && c.Contains("Auto-join: following (hidden) to 198.51.100.7:27015.") && c.Contains("[Warn] (hidden): 1 VAC, 2 game bans.")
            && c.Contains("Couldn't refresh (hidden)'s profile: The operation has timed out.") && c.Contains("Kick: new IP, log in to (hidden), rejoin 198.51.100.7:27015.")
            && c.Contains("Rejoin: (hidden) is banned on 198.51.100.7:27015, so the rejoin"), c.Replace("\n", " | "));
        check("Relatório: limpar duas vezes dá o mesmo", Report.Clean(c, null, null) == c, "");
        var outras = T + "[Info] Phone connection: phone over USB (automatic).\n" + T + "[Warn] Steam profiles: The operation has timed out.";
        check("Relatório: as linhas sem nomes ficam como estão", Report.Clean(outras, null, null) == outras, Report.Clean(outras, null, null));
        check("Contas: o erro do Refresh escreve o nome entre palavras fixas",
            Src("Views", "MainWindow.Accounts.cs").Contains("Log.Warn($\"Couldn't refresh {a.Name}'s profile: {ex.Message}\");"), "");
    }
}
