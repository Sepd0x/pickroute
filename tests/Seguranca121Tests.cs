using System.Diagnostics;
using System.IO;
using SRT;
using SRT.Core;

// Segurança da 1.2.1, a pensar como quem quer mal: linhas forjadas no console.log do CS2, outro programa na porta do adb, a pasta
// .android trocada por uma ligação, uma tarefa de arranque feita sem admin, uma cópia de definições partilhada e nomes de outros
// jogadores no Log. Sem admin, Steam, telemóvel nem rede. Um bloco por correção.
static class Seguranca121Tests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    const string T = "12/07 21:00:00 ";

    static bool Mklink(string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c mklink " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit(10000);
        return p.ExitCode == 0;
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        // Um programa sem admin escreve no console.log "Connected to '192.168.1.1:53'" e um ban: a app não pode bloquear o DNS do PC
        check("Console: uma ligação forjada ao router (192.168.1.1:53) não é um servidor", Cs2Console.ConnectedServer(T + "[Client] CL:  Connected to '192.168.1.1:53'") == null, "");
        check("Console: uma ligação a um servidor a sério continua a contar", Cs2Console.ConnectedServer(T + "[Client] CL:  Connected to '203.0.113.20:27015'") == "203.0.113.20:27015", "");
        var regras = Firewall.BannedIpRules(["192.168.1.1:27015", "8.8.8.8:53", "1.1.1.1:443", "10.0.0.2:27015", "203.0.113.5:27015"]);
        check("Firewall: o bloqueio de um ban só leva servidores de jogo (IP público, porta a partir de 1024)",
            regras.Count == 1 && regras[0].RemoteIps.SequenceEqual(["203.0.113.5"]) && regras[0].RemotePorts == "27015", string.Join(" | ", regras.Select(r => string.Join(",", r.RemoteIps) + ":" + r.RemotePorts)));
        // O mapa no chat (ou de um plugin) não dispara "Map loaded"
        check("Console: \"[Client] Map:\" escrito no chat não é um mapa", Cs2Console.MapOf(T + "[ALL] Bob: [Client] Map: \"de_nuke\"") == null
            && Cs2Console.MapOf(T + "[VIP] Bob: [Client] Map: \"de_nuke\"") == null && Cs2Console.MapOf(T + "[Client] Map: \"de_nuke\" and more") == null, "");
        check("Console: a linha do motor continua a dar o mapa", Cs2Console.MapOf(T + "[Client] Map: \"de_nuke\"") == "de_nuke" && Cs2Console.MapOf("[Client] Map: \"de_nuke\"") == "de_nuke", "");

        // As amostras de desligar no Log não levam nomes, países nem IPs de outros jogadores (o Log vai nos relatórios)
        foreach (var l in new[] { "[Connect] JoaoSilva (STEAM_1:0:123) disconnected from Portugal", " Bob disconnected (198.51.100.7)", "[SimpleAdmin] Admin Carlos kicked Bob - disconnected", "[Server] Disconnect client 'FriendName' from server: x" })
        {
            var s = Report.ConsoleSample(T + l, 220);
            check("Log: amostra sem o texto de um plugin: " + l[..16], !s.Contains("JoaoSilva") && !s.Contains("Portugal") && !s.Contains("Carlos") && !s.Contains("FriendName") && !s.Contains("198.51.100.7"), s);
        }
        var motor = T + "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED";
        check("Log: a amostra de uma linha do motor fica inteira", Report.ConsoleSample(motor, 220) == motor, "");
        check("Log: o Kick.cs escreve a amostra pelo ConsoleSample", Src("Views", "MainWindow.Kick.cs").Contains("Log.Info(\"CS2 console: \" + Report.ConsoleSample("), "");

        // Nomes que a app já não conhece (uma flag tirada, uma conta que saiu) saem tapados no .zip
        var log = string.Join("\n", "[21:00:00] Switched to oldlogin (CS2 opening).", "[21:00:01] Switched to mr.smith. CS2 wasn't opened: Steam is closed.",
            "[21:00:02] Steam is now logged in to oldlogin2.", "[21:00:03] Followed player Zed is on 203.0.113.5:27015 (Retakes), by name.",
            "[21:00:04] Flagged player Old Name is now called New Name.", "[21:00:05] Flag removed from Gone Guy.", "[21:00:06] Switched to x.");
        var limpo = Report.Clean(log, [], []);
        check("Relatório: nomes de contas e jogadores nas linhas da app saem tapados",
            !limpo.Contains("oldlogin") && !limpo.Contains("smith") && !limpo.Contains("Zed") && !limpo.Contains("Old Name") && !limpo.Contains("New Name") && !limpo.Contains("Gone Guy")
            && limpo.Contains("Switched to (hidden) (CS2 opening).") && limpo.Contains("is on 203.0.113.5:27015") && limpo.Contains("CS2 wasn't opened: Steam is closed."), limpo);
        check("Relatório: um SSID com ')' sai tapado inteiro", Report.HideSsids("Phone Wi-Fi on (connected to Casa) Rua 5)") == "Phone Wi-Fi on (connected to (hidden))", Report.HideSsids("Phone Wi-Fi on (connected to Casa) Rua 5)"));
        var forget = Src("Core", "Telemetry.cs");
        check("Estatísticas: Delete my stats esquece a idade da instalação (nada liga o ID novo ao antigo)", forget.Contains("_st.FirstRun = null; _st.RegionTimed = true;"), "");

        // Uma tarefa "Pickroute" feita por um programa sem admin não passa por da app (refazê-la ligava o arranque elevado)
        var exe = @"C:\Program Files\Pickroute\Pickroute.exe";
        var sid = "S-1-5-21-1-2-3-1001";
        var antiga = Autostart.OlderTaskXml(exe, sid);
        var semAdmin = antiga.Replace("<RunLevel>HighestAvailable</RunLevel>", "<RunLevel>LeastPrivilege</RunLevel>");
        check("Arranque: as tarefas da app correm com os direitos mais altos", Autostart.MadeByAdmin(antiga) && Autostart.MadeByAdmin(Autostart.TaskXml(exe, sid)), "");
        check("Arranque: uma tarefa sem eles não é da app", !Autostart.MadeByAdmin(semAdmin) && !Autostart.MadeByAdmin(antiga.Replace("<RunLevel>HighestAvailable</RunLevel>", "")), "");
        var feitas = 0;
        var antes = Autostart.Schtasks;
        try
        {
            Autostart.Schtasks = (args, _) =>
            {
                if (args.StartsWith("/Create", StringComparison.Ordinal)) feitas++;
                return Task.FromResult(args.StartsWith("/Query", StringComparison.Ordinal) ? new ProcResult(0, semAdmin) : new ProcResult(0, ""));
            };
            var up = await Autostart.Upgrade(exe);
            check("Arranque: o Upgrade não refaz como SYSTEM uma tarefa feita sem admin", !up.Done && up.Problem == null && feitas == 0, up.Problem ?? "");
        }
        finally { Autostart.Schtasks = antes; }
        check("Arranque: o Relocate também só muda uma tarefa feita com admin", Src("Core", "Relocate.cs").Contains("if (!Autostart.MadeByAdmin(q.Output))"), "");

        // Uma cópia de definições partilhada não traz atalhos globais nem desliga as atualizações
        check("Cópias: atalhos, Check for updates, Data updates e Get test versions ficam os deste PC",
            new[] { "HotkeySwitch", "HotkeyRejoin", "CheckUpdates", "DataUpdates", "TestVersions" }.All(SettingsBackup.SettingsLeftOut.Contains), "");

        // A porta do adb: só a nossa cópia ou um adb da Google contam (outro programa nomeava o router de casa como o telemóvel)
        var nosso = @"C:\ProgramData\Pickroute\adb\adb.exe";
        check("ADB: sem ninguém na porta, não se confia", !AdbPort.Trusted(null, nosso, _ => true), "");
        check("ADB: a nossa cópia na porta conta", AdbPort.Trusted(@"c:\programdata\pickroute\ADB\adb.exe", nosso, _ => false), "");
        check("ADB: outro programa na porta não conta", !AdbPort.Trusted(@"C:\Users\x\AppData\Local\Temp\adb.exe", nosso, _ => false) && !AdbPort.Trusted(@"C:\x\evil.exe", nosso, _ => true), "");
        check("ADB: o adb do Android Studio (assinado pela Google) conta", AdbPort.Trusted(@"C:\Android\platform-tools\adb.exe", nosso, _ => true), "");
        string ouve = null;
        var leu = Throws(() => ouve = AdbPort.Owner()) == false;
        check("ADB: ler quem ouve na porta não parte nada", leu, ouve ?? "(ninguém)");
        check("ADB: só respostas de um adb de confiança marcam a placa do telemóvel", Src("Views", "MainWindow.Phone.cs").Contains("if (usb.Count > 0 && !await Task.Run(AdbServerTrusted)) usb.Clear();"), "");

        // Saída sem fim de um programa (um servidor adb falso): pára no teto, não enche a memória
        var tmp = Path.Combine(Path.GetTempPath(), "srt-seg121-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var grande = Path.Combine(tmp, "grande.txt");
            using (var w = new StreamWriter(grande))
                for (var i = 0; i < 120_000; i++) w.WriteLine(new string('x', 60));   // ~7 MB, acima dos 4 MB
            var r = await Proc.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c type \"" + grande + "\"", 30000);
            check("Processos: saída acima do teto pára e diz porquê", r.Code == -3 && r.Output.Length < 200, r.Code + " " + r.Output.Length);
            var pequeno = await Proc.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c echo ola", 15000);
            check("Processos: saída normal fica igual", pequeno.Code == 0 && pequeno.Output == "ola", pequeno.Output);

            // A pasta .android do adb: real, segura fechada enquanto o adb corre; uma ligação para uma pasta só de admins é recusada
            var casa = Path.Combine(tmp, "perfil", ".android");
            using (var h = Adb.HoldHome(casa, out var porque))
            {
                check("ADB: .android em falta é feita e segura", h != null && porque == null && Directory.Exists(casa), porque ?? "");
                var mudou = !Throws(() => Directory.Move(casa, casa + "2"));
                check("ADB: enquanto o adb corre ninguém muda o nome da .android", !mudou, "");
                File.WriteAllText(Path.Combine(casa, "adbkey"), "k");
                check("ADB: o adb ainda pode criar a chave lá dentro", File.Exists(Path.Combine(casa, "adbkey")), "");
            }
            var ligada = Path.Combine(tmp, "perfil2", ".android");
            Directory.CreateDirectory(Path.GetDirectoryName(ligada)!);
            if (Mklink($"/J \"{ligada}\" \"{Environment.SystemDirectory}\""))
            {
                using var h = Adb.HoldHome(ligada, out var porque);
                check("ADB: .android ligada a uma pasta só de admins é recusada", h == null && porque != null, porque ?? "");
            }
            else check("ADB: junção de teste (mklink /J) feita", false, "");
            var tua = Path.Combine(tmp, "outra-pasta");
            Directory.CreateDirectory(tua);
            var ligada2 = Path.Combine(tmp, "perfil3", ".android");
            Directory.CreateDirectory(Path.GetDirectoryName(ligada2)!);
            if (Mklink($"/J \"{ligada2}\" \"{tua}\""))
            {
                using var h = Adb.HoldHome(ligada2, out var porque);
                check("ADB: .android ligada a outra pasta tua continua a funcionar", h != null && porque == null, porque ?? "");
            }
            check("ADB: cada adb como admin passa pela .android segura", Src("Core", "Phone", "Adb.cs").Contains("using var home = Elevated ? HoldHome(AndroidHome(), out homeProblem) : null;"), "");
        }
        finally
        {
            foreach (var j in new[] { Path.Combine(tmp, "perfil2", ".android"), Path.Combine(tmp, "perfil3", ".android") })
                try { if (Directory.Exists(j)) Directory.Delete(j); } catch { }
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch { return true; }
    }
}
