using System.IO;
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
}
