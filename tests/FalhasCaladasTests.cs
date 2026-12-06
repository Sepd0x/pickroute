using System.IO;
using System.Text.Json.Nodes;
using SRT;
using SRT.Core;

// Falhas que não se viam: o Change IP de uma automação parado pelo Cancel de um comando antigo, o Change IP que ficava
// "ocupado" para sempre depois de um erro, o restauro que dizia feito sem escrever, e um programa noutro computador na cópia.
static class FalhasCaladasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string start)
    {
        var at = src.IndexOf(start, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }\n", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    public static void Run(Action<string, bool, string> check)
    {
        // ---- O Cancel de um comando acaba com ele
        var activity = Src("Views", "MainWindow.Activity.cs");
        var end = Body(activity, "void EndCommand(bool ok)");
        check("Comando: ao acabar larga o seu Cancel, para o Change IP de uma automação não o herdar",
            end.Contains("_commandCts = null;") && end.IndexOf("_commandCts = null;", StringComparison.Ordinal) < end.IndexOf("ShowCancel();", StringComparison.Ordinal), end);
        check("Comando: ao acabar já não conta esperas", end.Contains("_commandWaiting = 0;"), "");
        check("Comando: o Change IP lê o Cancel do comando que corre, ou nenhum", Src("Views", "MainWindow.Phone.cs").Contains("var ct = _commandCts?.Token ?? CancellationToken.None;"), "");

        // ---- O Change IP limpa as suas marcas mesmo quando a primeira sincronização falha
        var change = Body(Src("Views", "MainWindow.Phone.cs"), "async Task<bool> ChangeIp(bool confirm)");
        var flag = change.IndexOf("_changingIp = true;\n        ShowCancel();", StringComparison.Ordinal);
        var tryAt = change.IndexOf("try\n        {\n            _ipChangeQuiet = true;", StringComparison.Ordinal);
        var sync = change.IndexOf("await SyncNow(force: true);", StringComparison.Ordinal);
        check("Change IP: tudo o que vem depois da marca corre dentro do try que a limpa", flag > 0 && tryAt > flag && sync > tryAt
            && change.IndexOf("finally\n        {\n            _changingIp = false;", StringComparison.Ordinal) > sync, $"{flag} {tryAt} {sync}");
        check("Change IP: entre a marca e o try só fica o comentário", flag > 0 && tryAt > flag
            && change[(flag + "_changingIp = true;\n        ShowCancel();".Length)..tryAt].Split('\n').All(l => l.Trim().Length == 0 || l.TrimStart().StartsWith("//")), "");

        // ---- Um restauro que não consegue escrever diz que não, e deixa tudo como estava
        var tmp = Path.Combine(Path.GetTempPath(), "srt-falhas-" + Guid.NewGuid().ToString("N"));
        try
        {
            var src = Path.Combine(tmp, "origem");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "settings.json"), "{\"Mode\":\"all\",\"Language\":\"de\"}");
            var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src, new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc), out _)));

            var dst = Path.Combine(tmp, "aqui");
            Directory.CreateDirectory(dst);
            var settings = Path.Combine(dst, "settings.json");
            File.WriteAllText(settings, "{\"Mode\":\"all\",\"Language\":\"tr\"}");
            // Preso por outro programa ao arrancar (antivírus, sincronização): a app lê as definições por defeito e não grava por cima
            using (new FileStream(settings, FileMode.Open, FileAccess.Read, FileShare.None))
                Store.Load<JsonObject>(settings, () => new JsonObject());
            var held = Store.HeldSaves;
            Store.Save(settings, new JsonObject { ["Language"] = "es" });
            check("Restauro: um ficheiro que não abriu ao arrancar não é gravado por cima", Store.HeldSaves == held + 1 && File.ReadAllText(settings).Contains("\"tr\""), File.ReadAllText(settings));

            Exception thrown = null;
            string aside = null;
            try { aside = SettingsBackup.Restore(plan, dst, new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc)); } catch (Exception ex) { thrown = ex; }
            check("Restauro: com esse ficheiro por gravar, o restauro falha em vez de dizer feito", thrown is IOException, thrown?.Message ?? "devolveu " + aside);
            check("Restauro: e as definições ficam as de antes, no sítio", File.Exists(settings) && File.ReadAllText(settings).Contains("\"tr\""), File.Exists(settings) ? File.ReadAllText(settings) : "sem ficheiro");
            check("Restauro: sem pasta de recuperação a meio", !Directory.EnumerateDirectories(dst, "before-restore-*").Any(), string.Join(", ", Directory.EnumerateDirectories(dst).Select(Path.GetFileName)));

            // Lido outra vez sem estar preso (a app reiniciada), o restauro faz-se
            Store.Load<JsonObject>(settings, () => new JsonObject());
            thrown = null;
            try { SettingsBackup.Restore(plan, dst, new DateTime(2026, 12, 6, 11, 0, 0, DateTimeKind.Utc)); } catch (Exception ex) { thrown = ex; }
            check("Restauro: com o ficheiro lido, o restauro faz-se", thrown == null && File.ReadAllText(settings).Contains("\"de\""), thrown?.Message ?? File.ReadAllText(settings));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // ---- Um programa noutro computador nunca se abre com o CS2, nem vem numa cópia
        check("Open with CS2: um caminho de rede reconhece-se", ShellLaunch.IsNetworkPath(@"\\servidor\partilha\x.exe") && ShellLaunch.IsNetworkPath("//servidor/partilha/x.exe")
            && ShellLaunch.IsNetworkPath(@"\\?\UNC\servidor\partilha\x.exe") && ShellLaunch.IsNetworkPath(@" \\192.0.2.7\c$\x.exe"), "");
        check("Open with CS2: um caminho deste PC não é de rede", !ShellLaunch.IsNetworkPath(@"C:\Tools\x.exe") && !ShellLaunch.IsNetworkPath(@"D:\x.exe")
            && !ShellLaunch.IsNetworkPath("") && !ShellLaunch.IsNetworkPath(null) && !ShellLaunch.IsNetworkPath(@"\x.exe"), "");
        var notepad = @"\\?\" + Path.Combine(Environment.SystemDirectory, "notepad.exe");
        var launch = ShellLaunch.IsLaunchable(notepad, out var why);
        check("Open with CS2: um caminho de rede ou de dispositivo é recusado, com o motivo", !launch && why == Loc.T("a network path"), why ?? "aceite");

        var s = JsonNode.Parse("{\"openwithcs2\":[{\"Path\":\"\\\\\\\\servidor\\\\app\\\\Discord.exe\",\"Enabled\":true},{\"path\":\"//servidor/app/x.exe\"},"
            + "{\"Path\":\"D:\\\\Tools\\\\overlay.exe\",\"Enabled\":true,\"AsAdmin\":true}]}")!.AsObject();
        var tame = SettingsBackup.Tame(s);
        var left = s["openwithcs2"]!.AsArray();
        check("Cópia: os programas noutro computador não vêm", left.Count == 1 && (string)left[0]!["Path"] == @"D:\Tools\overlay.exe", s.ToJsonString());
        check("Cópia: o que fica vem desligado e sem admin, e a conta diz todos", (bool)left[0]!["Enabled"] == false && (bool)left[0]!["AsAdmin"] == false && tame.OpenWith == 3, tame.OpenWith.ToString());
    }
}
