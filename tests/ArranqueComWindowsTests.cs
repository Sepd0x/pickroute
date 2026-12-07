using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using SRT;
using SRT.Core;

// Start with Windows sem herdar o ambiente do utilizador. A tarefa corria como o utilizador, com o ambiente dele: variáveis que
// qualquer programa dele põe lá (CORECLR_PROFILER, DOTNET_*) carregam código no .NET antes de a app começar, como admin e sem UAC.
// Agora a tarefa corre como SYSTEM e esse arranque só abre a app na sessão do utilizador, com o ambiente dele sem essas variáveis.
static class ArranqueComWindowsTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static async Task Run(Action<string, bool, string> check)
    {
        const string sid = "S-1-5-21-1-2-3-1001", outro = "S-1-5-21-1-2-3-1002";
        var exe = Path.Combine(Installer.Target, AppIds.ExeName);

        // ------------------------------------------------------------ A tarefa
        var xml = Autostart.TaskXml(exe, sid);
        var principal = xml[xml.IndexOf("<Principals>", StringComparison.Ordinal)..xml.IndexOf("</Principals>", StringComparison.Ordinal)];
        var gatilho = xml[xml.IndexOf("<LogonTrigger>", StringComparison.Ordinal)..xml.IndexOf("</LogonTrigger>", StringComparison.Ordinal)];
        check("Arranque: a tarefa corre como SYSTEM, não como o utilizador (o ambiente do utilizador não entra)",
            principal.Contains("<UserId>S-1-5-18</UserId>") && !principal.Contains(sid) && !xml.Contains("InteractiveToken"), principal);
        check("Arranque: o gatilho continua a ser o início de sessão desse utilizador", gatilho.Contains("<UserId>" + sid + "</UserId>") && gatilho.Contains("<Delay>PT15S</Delay>"), gatilho);
        check("Arranque: a tarefa passa só --logon-start e o SID, para o exe pelo caminho inteiro",
            Autostart.ArgumentsIn(xml) == "--logon-start " + sid && Autostart.CommandIn(xml) == exe && !xml.Contains('%')
            && xml.Contains("<AllowStartOnDemand>false</AllowStartOnDemand>"), Autostart.ArgumentsIn(xml));
        check("Arranque: a tarefa nova conta como ligada para o utilizador dela e só para ele",
            Autostart.IsOnFor(xml, exe, sid, @"PC\Ana") && !Autostart.IsOnFor(xml, exe, outro, @"PC\Rui") && !Autostart.IsOlder(xml, exe), "");
        check("Arranque: uma tarefa SYSTEM com o SID de outro nos argumentos não conta",
            !Autostart.IsOnFor(xml.Replace("--logon-start " + sid, "--logon-start " + outro), exe, sid, @"PC\Ana"), "");
        var antiga = Autostart.OlderTaskXml(exe, sid);
        check("Arranque: a tarefa das versões antigas (como o utilizador, --tray) reconhece-se e é para refazer",
            antiga.Contains("<LogonType>InteractiveToken</LogonType>") && Autostart.ArgumentsIn(antiga) == "--tray" && Autostart.IsOlder(antiga, exe)
            && Autostart.IsOnFor(antiga, exe, sid, @"PC\Ana") && !Autostart.IsOlder(antiga, @"C:\Outro\outro.exe"), "");

        // O Upgrade só refaz a antiga deste exe e deste utilizador; com a nova, sem tarefa ou com a de outro exe não cria nada
        var schtasks = Autostart.Schtasks;
        try
        {
            var pedidos = new List<string>();
            string resposta = xml;
            var codigo = 0;
            Autostart.Schtasks = (a, _) => { pedidos.Add(a); return Task.FromResult(new ProcResult(codigo, resposta)); };
            var nova = await Autostart.Upgrade(exe);
            codigo = 1;
            var nenhuma = await Autostart.Upgrade(exe);
            codigo = 0;
            resposta = Autostart.OlderTaskXml(@"C:\Outro\outro.exe", sid);
            var deOutro = await Autostart.Upgrade(exe);
            resposta = Autostart.OlderTaskXml(exe, outro);
            var deOutraConta = await Autostart.Upgrade(exe);
            check("Arranque: com a tarefa nova, sem tarefa, de outro exe ou de outra conta, nada é refeito",
                nova == (false, null) && nenhuma == (false, null) && deOutro == (false, null) && deOutraConta == (false, null)
                && pedidos.Count == 4 && pedidos.All(p => p.StartsWith("/Query", StringComparison.Ordinal)), string.Join(" | ", pedidos));
            pedidos.Clear();
            var fora = await Autostart.Upgrade(Path.Combine(Path.GetTempPath(), AppIds.ExeName));
            check("Arranque: uma cópia fora da pasta de instalação nem pergunta pela tarefa", fora == (false, null) && pedidos.Count == 0, "");
        }
        finally { Autostart.Schtasks = schtasks; }
        var tray = Src("Views", "MainWindow.Tray.cs");
        check("Arranque: a janela refaz a tarefa antiga ao abrir, antes de mostrar o interruptor",
            Src("MainWindow.xaml.cs").Contains("_ = AutostartAtStart();") && tray.Contains("await Autostart.Upgrade(Environment.ProcessPath);")
            && tray.IndexOf("await Autostart.Upgrade(", StringComparison.Ordinal) < tray.IndexOf("await ShowAutostart();\n    }\n\n    async Task ShowAutostart()", StringComparison.Ordinal), "");

        // ------------------------------------------------------------ O ambiente que a app recebe
        var sujo = new List<KeyValuePair<string, string>>
        {
            new("CORECLR_ENABLE_PROFILING", "1"), new("CORECLR_PROFILER", "{11111111-1111-1111-1111-111111111111}"), new("CORECLR_PROFILER_PATH_64", @"C:\Users\Public\x.dll"),
            new("COR_ENABLE_PROFILING", "1"), new("COR_PROFILER", "{x}"), new("DOTNET_STARTUP_HOOKS", @"C:\Users\Public\h.dll"), new("dotnet_gcname", "x.dll"),
            new("COMPlus_GCName", "x.dll"), new("DOTNET_ROOT", @"C:\Users\Public"), new("DOTNET_BUNDLE_EXTRACT_BASE_DIR", @"C:\Users\Public\net"),
            new("FICA", "sim"), new("Path", @"C:\Windows\System32"), new("CORSAIR", "fica"), new("DOTNETX", "fica"),
        };
        var limpo = LogonStart.CleanEnv(sujo, @"C:\ProgramData\Pickroute\net");
        check("Arranque: COR_*, CORECLR_*, COMPlus_* e DOTNET_* saem do ambiente, com qualquer grafia",
            !limpo.Keys.Any(k => k.StartsWith("CORECLR_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("COR_", StringComparison.OrdinalIgnoreCase)
                || k.StartsWith("COMPlus_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase) && k != SRT.Program.ExtractBaseVar),
            string.Join(", ", limpo.Keys));
        check("Arranque: o resto do ambiente fica (também nomes parecidos que não são do .NET)",
            limpo["FICA"] == "sim" && limpo.ContainsKey("Path") && limpo["CORSAIR"] == "fica" && limpo["DOTNETX"] == "fica", "");
        check("Arranque: a pasta onde o .NET desempacota é a de admin, nunca a que vinha no ambiente",
            limpo[SRT.Program.ExtractBaseVar] == @"C:\ProgramData\Pickroute\net" && !LogonStart.CleanEnv(sujo, null).ContainsKey(SRT.Program.ExtractBaseVar), "");
        var bloco = LogonStart.FromBlock("A=1\0CORECLR_PROFILER={x}\0=C:=C:\\\0semigual\0B=x=y\0\0lixo=1\0");
        check("Arranque: o bloco de ambiente do Windows lê-se par a par, até à linha vazia",
            bloco.Count == 4 && bloco[0].Key == "A" && bloco[1].Key == "CORECLR_PROFILER" && bloco[2].Key == "=C:" && bloco[3].Key == "B" && bloco[3].Value == "x=y", string.Join(", ", bloco.Select(p => p.Key)));

        // ------------------------------------------------------------ Quem pode usar --logon-start
        check("Arranque: só --logon-start e um SID de conta contam (nada de caminhos, nomes ou linhas a mais)",
            LogonStart.SidIn(["--logon-start", sid]) == sid && LogonStart.SidIn(["--logon-start"]) == null && LogonStart.SidIn(["--logon-start", sid, "x"]) == null
            && LogonStart.SidIn(["--logon-start", "S-1-5-18"]) == null && LogonStart.SidIn(["--logon-start", sid + "\n"]) == null
            && LogonStart.SidIn(["--logon-start", @"PC\Ana"]) == null && LogonStart.SidIn(["--LOGON-START", sid]) == null, "");
        check("Arranque: fora da conta SYSTEM o arranque não faz nada", LogonStart.Run(["--logon-start", sid], system: false, exe, Path.GetTempPath()) == LogonStart.ExitNotSystem
            && LogonStart.Run(["--logon-start", "x"], system: true, exe, Path.GetTempPath()) == LogonStart.ExitArgs, "");
        check("Arranque: como SYSTEM, um exe fora da pasta de instalação não é arrancado",
            LogonStart.Run(["--logon-start", sid], system: true, Path.Combine(Path.GetTempPath(), AppIds.ExeName), Path.GetTempPath()) == LogonStart.ExitFailed
            && LogonStart.Run(["--logon-start", sid], system: true, Environment.ProcessPath, Path.GetTempPath()) == LogonStart.ExitFailed, "");
        // A mesma regra de SID no TurnOn, no XML e no arranque: contas locais, Microsoft e de domínio (S-1-5-21) e Entra ID (S-1-12-1)
        const string entra = "S-1-12-1-1234567890-1234567890-1234567890-4294967295";
        check("Arranque (SID): uma conta Entra ID (S-1-12-1) é aceite como as locais e de domínio, e o arranque lê-a da tarefa",
            LogonStart.AcceptedSid(sid) && LogonStart.AcceptedSid(entra) && LogonStart.SidIn(["--logon-start", entra]) == entra
            && LogonStart.SidIn(Autostart.ArgumentsIn(Autostart.TaskXml(exe, entra))!.Split(' ')) == entra
            && Autostart.IsOnFor(Autostart.TaskXml(exe, entra), exe, entra, @"AzureAD\Ana") && Relocate.SidIn(Autostart.TaskXml(exe, entra)) == entra, "");
        check("Arranque (SID): contas de serviço, SYSTEM, grupos e formas partidas não são aceites",
            new[] { "S-1-5-18", "S-1-5-80-1-2-3-4-5", "S-1-12-2-1-2-3-4", "S-1-12-1-1-2-3", "S-1-12-1-1-2-3-4-5", "S-1-5-32-544", "s-1-12-1-1-2-3-4", "S-1-12-1-1-2-3-12345678901", "", null }
                .All(s => !LogonStart.AcceptedSid(s) && LogonStart.SidIn(["--logon-start", s]) == null), "");
        var xmlRecusado = false;
        try { Autostart.TaskXml(exe, "S-1-5-18"); } catch (ArgumentException) { xmlRecusado = true; }
        check("Arranque (SID): o XML da tarefa recusa um SID que o arranque não aceitaria", xmlRecusado, "");
        check("Arranque (SID): uma tarefa SYSTEM com um SID que o arranque recusa não conta como ligada",
            !Autostart.IsOnFor(xml.Replace(sid, "S-1-5-80-1-2-3-4-5"), exe, "S-1-5-80-1-2-3-4-5", @"NT SERVICE\x"), "");
        var schtasksSid = Autostart.Schtasks;
        try
        {
            var chamadas = 0;
            Autostart.Schtasks = (_, _) => { chamadas++; return Task.FromResult(new ProcResult(0, "")); };
            var porque = await Autostart.Make(exe, "S-1-5-80-1-2-3-4-5");
            check("Arranque (SID): com um SID não aceite o Make diz porquê e não grava tarefa nenhuma",
                porque == Autostart.SidNotAccepted() && porque.Contains("work or school") && chamadas == 0, porque ?? "null");
        }
        finally { Autostart.Schtasks = schtasksSid; }
        var autostartSrc = Src("Core", "Autostart.cs");
        check("Arranque (SID): o TurnOn passa pelo Make, que verifica o SID antes de escrever o XML",
            autostartSrc.Contains("if (await Make(exe, sid) is string why) return why;")
            && autostartSrc.IndexOf("if (!LogonStart.AcceptedSid(sid)) return SidNotAccepted();", StringComparison.Ordinal) < autostartSrc.IndexOf("File.WriteAllText(file, TaskXml(exe, sid)", StringComparison.Ordinal)
            && autostartSrc.Contains("if (!LogonStart.AcceptedSid(sid)) return SidNotAccepted();"), "");

        // A sessão: só a ativa desse SID (uma desligada do mesmo utilizador não serve), e o token tem de ser desse SID
        check("Arranque (sessão): só as sessões ativas contam; uma desligada do mesmo utilizador fica de fora",
            LogonStart.Sessions([(1, 4), (2, 0), (3, 1), (5, 0)]).SequenceEqual(new[] { 2, 5 }) && LogonStart.Sessions([(1, 4), (7, 4)]).Count == 0
            && LogonStart.Sessions(null).Count == 0, string.Join(",", LogonStart.Sessions([(1, 4), (2, 0), (3, 1), (5, 0)])));
        check("Arranque (sessão): o token da sessão tem de ser do SID da tarefa, e esse SID tem de ser aceite",
            LogonStart.SameUser(sid, sid) && LogonStart.SameUser(entra.ToLowerInvariant(), entra) && !LogonStart.SameUser(outro, sid)
            && !LogonStart.SameUser(null, sid) && !LogonStart.SameUser("S-1-5-18", "S-1-5-18"), "");
        var logonSrc = Src("Core", "LogonStart.cs");
        check("Arranque (sessão): o lançador procura só nas sessões ativas e compara o token com o SID",
            logonSrc.Contains("var sessions = Sessions(") && logonSrc.Contains("if (SameUser(id.User?.Value, sid)) return token;")
            && !logonSrc.Contains("OrderBy(s => s.State == WtsActive"), "");

        // A pasta de desempacotar: se não der para a fazer só de admins, nada arranca (antes arrancava sem ela)
        var feitas = new List<string>();
        var baseNet = @"C:\ProgramData\Pickroute\net";
        check("Arranque (pasta): com as duas pastas feitas só de admins, a de desempacotar é a da ProgramData",
            LogonStart.UnpackDir(baseNet, feitas.Add) == baseNet && feitas.SequenceEqual(new[] { @"C:\ProgramData\Pickroute", baseNet }), string.Join(" | ", feitas));
        check("Arranque (pasta): se uma delas falhar (ou não houver pasta), não há pasta de desempacotar",
            LogonStart.UnpackDir(baseNet, d => throw new UnauthorizedAccessException(d)) == null
            && LogonStart.UnpackDir(baseNet, d => { if (d == baseNet) throw new IOException(d); }) == null
            && LogonStart.UnpackDir(null, _ => { }) == null && LogonStart.UnpackDir("", _ => { }) == null, "");
        check("Arranque (pasta): sem pasta de desempacotar o lançador sai com falha antes de arrancar a app",
            logonSrc.Contains("if (UnpackDir(unpackBase) is not string unpack) return ExitFailed;")
            && logonSrc.IndexOf("if (UnpackDir(unpackBase) is not string unpack) return ExitFailed;", StringComparison.Ordinal) < logonSrc.IndexOf("Start(admin, exe,", StringComparison.Ordinal)
            && !logonSrc.Contains("the app checks the folder itself and moves there when it must"), "");

        // O caminho em que a tarefa SYSTEM confia: o exe, a pasta e a de cima, com as permissões de cada um
        PermissoesDoCaminho(check, exe);

        var main = Src("Program.cs");
        check("Arranque: o Main trata o --logon-start antes de carregar o WPF e de ler ou escrever o que quer que seja",
            main.Contains("if (LogonStart.Is(args)) return LogonStart.Run(args);")
            && main.IndexOf("LogonStart.Is(args)", StringComparison.Ordinal) > main.IndexOf("var locked = LockDllSearch();", StringComparison.Ordinal)
            && main.IndexOf("LogonStart.Is(args)", StringComparison.Ordinal) < main.IndexOf("Loc.Hook();", StringComparison.Ordinal), "");

        // ------------------------------------------------------------ Um processo arrancado com o ambiente limpo não vê as variáveis
        // O filho (cmd, sem janela própria) sai com 7, 8 ou 9 se vir uma variável do .NET, 10 se não vir o que devia ficar, 0 se está certo.
        try
        {
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var env = LogonStart.CleanEnv(sujo.Append(new("SystemRoot", Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows")), null);
            string[] teste = ["/d", "/c", "if", "defined", "CORECLR_PROFILER", "exit", "7", "&", "if", "defined", "DOTNET_STARTUP_HOOKS", "exit", "8", "&",
                "if", "defined", "COMPlus_GCName", "exit", "9", "&", "if", "not", "defined", "FICA", "exit", "10", "&", "exit", "0"];
            using var eu = WindowsIdentity.GetCurrent();
            int Sai(string block)
            {
                using var p = LogonStart.Start(eu.AccessToken, cmd, teste, block, null);
                return p.WaitExit(15000) ? p.ExitCode ?? -1 : -2;
            }
            var comLimpo = Sai(HelperLauncher.Block(env));
            var comSujo = Sai(HelperLauncher.Block(new SortedDictionary<string, string>(sujo.Append(new("SystemRoot", Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows"))
                .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value), StringComparer.OrdinalIgnoreCase)));
            check("Arranque: o processo arrancado recebe só o ambiente limpo (nenhuma variável do .NET lá chega)", comLimpo == 0, "saiu com " + comLimpo);
            check("Arranque: o mesmo teste apanha as variáveis quando o ambiente não é limpo", comSujo == 7, "saiu com " + comSujo);
        }
        catch (Exception ex) { check("Arranque: o processo arrancado recebe só o ambiente limpo (nenhuma variável do .NET lá chega)", false, ex.Message); }
    }

    // A tarefa corre o exe como SYSTEM: o exe com permissões próprias, a pasta, e a pasta de cima (que pode renomear a da app e pôr
    // outra no lugar) contam todos. Antes só a pasta contava.
    static void PermissoesDoCaminho(Action<string, bool, string> check, string exe)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var creator = new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null);
        var ana = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        const InheritanceFlags tudo = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        FileSecurity Ficheiro(SecurityIdentifier dono, params FileSystemAccessRule[] mais)
        {
            var s = new FileSecurity();
            s.SetOwner(dono);
            s.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            foreach (var r in mais) s.AddAccessRule(r);
            return s;
        }
        DirectorySecurity Pasta(params FileSystemAccessRule[] mais)
        {
            var s = new DirectorySecurity();
            s.SetOwner(admins);
            s.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, tudo, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, tudo, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, tudo, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(creator, FileSystemRights.FullControl, tudo, PropagationFlags.InheritOnly, AccessControlType.Allow));
            foreach (var r in mais) s.AddAccessRule(r);
            return s;
        }
        FileSystemAccessRule Regra(SecurityIdentifier quem, FileSystemRights o) => new(quem, o, AccessControlType.Allow);
        check("Arranque (caminho): um exe só de admins, com Users a ler e correr, não pode ser mudado sem admin",
            !Adb.UntrustedWriter(Ficheiro(admins)) && !Adb.UntrustedWriter(Ficheiro(system)), "");
        check("Arranque (caminho): uma permissão própria do exe para escrever, apagar ou mudar permissões a outro conta",
            Adb.UntrustedWriter(Ficheiro(admins, Regra(users, FileSystemRights.Write))) && Adb.UntrustedWriter(Ficheiro(admins, Regra(users, FileSystemRights.Delete)))
            && Adb.UntrustedWriter(Ficheiro(admins, Regra(ana, FileSystemRights.Modify))) && Adb.UntrustedWriter(Ficheiro(admins, Regra(users, FileSystemRights.ChangePermissions)))
            && Adb.UntrustedWriter(Ficheiro(users)), "");
        check("Arranque (caminho): a pasta de cima só de admins (CREATOR OWNER só para o que nasce lá) passa",
            !Adb.UntrustedWriter(Pasta()), "");
        check("Arranque (caminho): apagar ou criar pastas na pasta de cima (renomear a da app e pôr outra) conta como mudar",
            Adb.UntrustedWriter(Pasta(Regra(users, FileSystemRights.DeleteSubdirectoriesAndFiles))) && Adb.UntrustedWriter(Pasta(Regra(users, FileSystemRights.CreateDirectories)))
            && Adb.UntrustedWriter(Pasta(Regra(ana, FileSystemRights.CreateFiles))) && Adb.UntrustedWriter(Pasta(Regra(users, FileSystemRights.Delete))), "");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-caminho-" + Guid.NewGuid().ToString("N"), AppIds.ExeName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
            File.WriteAllBytes(tmp, [0]);
            check("Arranque (caminho): o cmd.exe do Windows (TrustedInstaller, System32, Windows) passa no Swappable",
                !Autostart.Swappable(cmd) && !Adb.UsersCanWriteFile(cmd), "");
            check("Arranque (caminho): um exe numa pasta temporária do utilizador, ou um que não existe, não passa",
                Autostart.Swappable(tmp) && Adb.UsersCanWriteFile(tmp) && Adb.UsersCanWriteFile(tmp + ".nao-existe") && Autostart.Swappable(null), "");
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(tmp)!, true); } catch { } }
        check("Arranque (caminho): como SYSTEM o lançador recusa um exe que se pode mudar ou trocar, e o TurnOn não liga",
            Src("Core", "LogonStart.cs").Contains("|| !Autostart.Allowed(exe) || Autostart.Swappable(exe)) return ExitFailed;")
            && Src("Core", "Autostart.cs").Contains("if (Swappable(exe)) return Loc.F(\"{0} can be changed by programs without admin rights\", exe);")
            && LogonStart.Run(["--logon-start", "S-1-5-21-1-2-3-1001"], system: true, tmp, Path.GetTempPath()) == LogonStart.ExitFailed, "");
        var inst = Src("Core", "Installer.cs");
        check("Arranque (caminho): instalar por cima também vê a pasta de cima e o exe que lá está",
            inst.Contains("if (parent == null || Paths.IsLink(parent) || Adb.UsersCanWrite(parent))") && inst.Contains("File.Exists(exe) && Adb.UsersCanWriteFile(exe)"), "");

        // Como admin (o runner do GitHub): pastas só de admins como numa instalação a sério, e o exe ou a pasta de cima abertos depois
        if (!ComoAdmin.Agora)
        {
            Console.WriteLine("SALTO Arranque (caminho, admin): o exe ou a pasta de cima com uma permissão para Users recusa o Swappable e o TargetProblem (só como admin; este processo não é admin)");
            return;
        }
        var raiz = Path.Combine(Path.GetTempPath(), "pickroute-caminho-admin-" + Guid.NewGuid().ToString("N"));
        var pf = Path.Combine(raiz, "Program Files");
        var dir = Path.Combine(pf, AppIds.InstallFolder);
        var f = Path.Combine(dir, AppIds.ExeName);
        try
        {
            ComoAdmin.Pasta(pf);
            ComoAdmin.Pasta(dir);
            File.WriteAllBytes(f, [0]);
            var fs = new FileInfo(f).GetAccessControl();
            fs.SetOwner(admins);
            new FileInfo(f).SetAccessControl(fs);
            var fechado = !Autostart.Swappable(f) && Installer.TargetProblem(dir) == null;
            fs = new FileInfo(f).GetAccessControl();
            fs.AddAccessRule(Regra(users, FileSystemRights.Write));
            new FileInfo(f).SetAccessControl(fs);
            var exeAberto = Autostart.Swappable(f) && Installer.TargetProblem(dir) != null && !Adb.UsersCanWrite(dir);
            fs = new FileInfo(f).GetAccessControl();
            fs.PurgeAccessRules(users);
            new FileInfo(f).SetAccessControl(fs);
            var outraVez = !Autostart.Swappable(f);
            var ps = new DirectoryInfo(pf).GetAccessControl();
            ps.AddAccessRule(Regra(users, FileSystemRights.DeleteSubdirectoriesAndFiles));
            new DirectoryInfo(pf).SetAccessControl(ps);
            var paiAberto = Autostart.Swappable(f) && Installer.TargetProblem(dir) != null;
            check("Arranque (caminho, admin): o exe ou a pasta de cima com uma permissão para Users recusa o Swappable e o TargetProblem",
                fechado && exeAberto && outraVez && paiAberto, $"{fechado} {exeAberto} {outraVez} {paiAberto} {Installer.TargetProblem(dir)}");
        }
        catch (Exception ex) { check("Arranque (caminho, admin): o exe ou a pasta de cima com uma permissão para Users recusa o Swappable e o TargetProblem", false, ex.Message); }
        finally { try { Directory.Delete(raiz, true); } catch { } }
    }
}
