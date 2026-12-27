#nullable enable
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Windows.Threading;
using SRT;
using SRT.Core;

// 1.1.2: o relatório de crash. Um erro do .NET que fecha a app fica com tipo, mensagem, pilha e erros de dentro; um crash nativo
// lê-se no arranque seguinte nos eventos do Windows (Application Error 1000, .NET Runtime 1026) do nosso exe desde o arranque
// anterior; a janela presa mais de 5 s fica anotada (onde estava); uma saída sem nenhum destes sinais diz o que o Windows registou.
// Tudo passa pela limpeza (pasta do utilizador, contas, nomes Steam, IPs, IDs, e-mails) antes de ser guardado, mostrado ou enviado.
// O envio só com Send; a telemetria leva só o resumo (tipo@sítio, com o nome da DLL em falta sem a pasta).
static class CrashReportTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");
    static string Tmp(string name) => Path.Combine(Path.GetTempPath(), $"pickroute-crash-{Environment.ProcessId}-{name}");

    public static void Run(CheckFn outer)
    {
        // O pormenor só quando falha, numa linha (os relatórios têm várias)
        CheckFn check = (n, ok, d) => outer(n, ok, ok ? "" : (d ?? "").Replace("\r", "").Replace("\n", " / ") is var s && s.Length > 900 ? s[..900] + "…" : (d ?? "").Replace("\r", "").Replace("\n", " / "));
        Limpeza(check);
        Dll(check);
        ErroDoNet(check);
        Marcador(check);
        Nativo(check);
        Presa(check);
        SemSinal(check);
        Juntar(check);
        Envio(check);
        Vigia(check);
        Fontes(check);
        ReinicioProprio(check);
        PesquisaDeDlls(check);
    }

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    // A app que se fecha a si própria para arrancar outra vez apaga o marcador antes, enquanto ainda pode: a cópia nova não pode dizer
    // que a última sessão não fechou bem. O restauro de um backup punha Paths.ReadOnly antes de apagar o marcador, o apagar falhava
    // calado e a cópia seguinte avisava de um fecho anormal e de uma app terminada de fora.
    static void ReinicioProprio(CheckFn check)
    {
        var f = Tmp("running.flag");
        try
        {
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, Environment.ProcessId, "1.2.0", null));
            Paths.ReadOnly = true;
            try { Crash.Ended(f, Environment.ProcessId); }
            finally { Paths.ReadOnly = false; }
            check("Reinício: com Paths.ReadOnly o marcador não se apaga (por isso tem de sair antes)", File.Exists(f));
            Crash.Ended(f, Environment.ProcessId);
            check("Reinício: sem Paths.ReadOnly o marcador sai", !File.Exists(f));
        }
        finally { Paths.ReadOnly = false; try { File.Delete(f); } catch { } }

        // Restaurar um backup e Undo last restore passam os dois por RestartAfterRestore
        var restart = Body(Src("Views/MainWindow.Backup.cs"), "void RestartAfterRestore()");
        int At(string body, string s) => body.IndexOf(s, StringComparison.Ordinal);
        check("Reinício do restauro: o marcador sai antes de Paths.ReadOnly e antes de arrancar a cópia nova",
            At(restart, "Crash.Ended();") is var e && e > 0 && e < At(restart, "Paths.ReadOnly = true;") && e < At(restart, "Process.Start("), restart);
        var backup = Src("Views/MainWindow.Backup.cs");
        check("Reinício do restauro: Restore e Undo last restore reiniciam pelo mesmo caminho",
            Body(backup, "void RestoreAndRestart(").Contains("RestartAfterRestore();") && backup.Contains("RestoreAndRestart(plan, \"Backup restored\");")
            && backup.Contains("RestoreAndRestart(plan, \"Last restore undone\");"), "");

        // A atualização: o marcador sai em PrepareExitForUpdate, chamado antes do Process.Start e sem Paths.ReadOnly pelo meio
        var upd = Src("Views/MainWindow.Update.cs");
        var updater = Src("Core/Updater.cs");
        updater = updater[updater.IndexOf("public static InstallSteps StepsFor(", StringComparison.Ordinal)..updater.IndexOf("public sealed record InstallSteps(", StringComparison.Ordinal)];
        check("Reinício da atualização: PrepareExitForUpdate corre antes de arrancar a cópia nova e nada põe Paths.ReadOnly antes",
            upd.Contains("Updater.Install(sha, () => Dispatcher.Invoke(() => LeaveForNew(PrepareExitForUpdate)),") && !upd.Contains("Paths.ReadOnly = true")
            && At(updater, "beforeStart?.Invoke();") is var b && b > 0 && b < At(updater, "start(AppIds.Args.ForUpdate("), updater);

        // Os reinícios do Program.Main (sem as variáveis do runtime, mudar de pasta, instalar) acontecem antes do App escrever o marcador
        var app = Src("App.xaml.cs");
        check("Reinícios do arranque: o marcador só se escreve no App, depois deles",
            !Src("Program.cs").Contains("Crash.Started") && !Src("Core/Installer.cs").Contains("Crash.Started") && !Src("Core/Relocate.cs").Contains("Crash.Started")
            && Src("Program.cs").Contains("return folderWhy != null ? RunFolderProblem(folderWhy) : RunApp();") && app.Contains("if (!AppIds.Args.IsDemo(args)) Crash.Started();"), "");
    }

    static void Limpeza(CheckFn check)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var raw = $"Could not find file '{profile}\\AppData\\Local\\x.json'.\n"
            + "   at SRT.MainWindow.Refresh_Click(Object sender)\n"
            + "Other user: C:\\Users\\Outra\\Desktop\\y.txt\n"
            + "Server 203.0.113.7 and 198.51.100.20:27015, IPv6 2001:db8::1, at 12:30:45\n"
            + "SteamID 76561198000000001, mail alguem@example.com, login steamlogin123, persona Fulano Teste\n"
            + $"PC {Environment.MachineName}, user {Environment.UserName}\n";
        var t = CrashReport.Clean(raw, new[] { "steamlogin123", "Fulano Teste" });
        check("Crash: a pasta do utilizador vira %USERPROFILE%", t.Contains("%USERPROFILE%\\AppData\\Local\\x.json") && !t.Contains(profile, StringComparison.OrdinalIgnoreCase), t);
        check("Crash: o nome de outro utilizador num caminho sai", !t.Contains("Outra"), t);
        check("Crash: os IPs (v4, com porta, v6) saem", !t.Contains("203.0.113.7") && !t.Contains("198.51.100.20") && !t.Contains("2001:db8"), t);
        check("Crash: as horas ficam (não são IPv6)", t.Contains("12:30:45"), t);
        check("Crash: SteamID e e-mail saem", !t.Contains("76561198000000001") && !t.Contains("alguem@example.com"), t);
        check("Crash: login e nome Steam saem (qualquer caixa)", !t.Contains("steamlogin123") && !t.Contains("Fulano Teste"), t);
        check("Crash: o nome do PC e do utilizador do Windows saem", !t.Contains(Environment.MachineName + ",") && !Regex(t, $@"\buser {System.Text.RegularExpressions.Regex.Escape(Environment.UserName)}\b"), t);
        check("Crash: a pilha fica legível", t.Contains("at SRT.MainWindow.Refresh_Click(Object sender)"), t);
        check("Crash: limpar duas vezes dá o mesmo", CrashReport.Clean(t, new[] { "steamlogin123" }) == t);
        check("Crash: texto vazio fica vazio", CrashReport.Clean(null) == "" && CrashReport.Clean("") == "");
    }

    static bool Regex(string s, string p) => System.Text.RegularExpressions.Regex.IsMatch(s, p);

    static void Dll(CheckFn check)
    {
        var dll = new DllNotFoundException("Unable to load DLL 'C:\\Users\\Exemplo\\x\\wpfgfx_cor3.dll' or one of its dependencies: The specified module could not be found. (0x8007007E)");
        check("Crash: o nome da DLL em falta sem a pasta", CrashReport.DllName(dll) == "wpfgfx_cor3.dll", CrashReport.DllName(dll) ?? "null");
        check("Crash: a DLL dentro de um TypeInitializationException", CrashReport.DllName(new TypeInitializationException("MS.Win32.Penimc.UnsafeNativeMethods", new DllNotFoundException("Unable to load DLL 'PenIMC_cor3.dll' or one of its dependencies"))) == "PenIMC_cor3.dll");
        check("Crash: a DLL dentro de um AggregateException", CrashReport.DllName(new AggregateException(new InvalidOperationException("x"), new DllNotFoundException("Unable to load DLL 'a.dll'"))) == "a.dll");
        check("Crash: sem DLL, nada", CrashReport.DllName(new InvalidOperationException("Unable to load DLL 'x.dll'")) == null && CrashReport.DllName(null) == null);
        var (type, at) = Telemetry.ErrorKey(dll, "Fatal_");
        check("Crash: o resumo da telemetria leva o nome da DLL sem a pasta", type == "Fatal_DllNotFoundException" && at == "unknown|wpfgfx_cor3.dll", $"{type}@{at}");
    }

    static void Lanca() => throw new InvalidOperationException("por dentro 203.0.113.9");

    static void ErroDoNet(CheckFn check)
    {
        Exception ex;
        try
        {
            try { Lanca(); }
            catch (Exception inner) { throw new ApplicationException("por fora", inner); }
            ex = null!;
        }
        catch (Exception e) { ex = e; }
        var p = CrashReport.ForException(ex, new CrashReport.Context("connection", true, false), TimeSpan.FromMinutes(75), "1.1.2", "10.0.26100, 64-bit", new DateTime(2026, 12, 4, 10, 0, 0));
        check("Crash .NET: tipo e mensagem dos dois", p.Text.Contains("System.ApplicationException: por fora") && p.Text.Contains("System.InvalidOperationException: por dentro"), p.Text);
        check("Crash .NET: a pilha completa (onde lançou)", p.Text.Contains("CrashReportTests.Lanca") && p.Text.Contains(" ---> "), p.Text);
        check("Crash .NET: o IP da mensagem sai", !p.Text.Contains("203.0.113.9"), p.Text);
        check("Crash .NET: contexto (versão, Windows, ecrã, tempo, CS2, proteção)", p.Text.Contains("App: 1.1.2") && p.Text.Contains("Windows: 10.0.26100, 64-bit") && p.Text.Contains("Screen: connection")
            && p.Text.Contains("Open for: 1 h 15 min") && p.Text.Contains("CS2 open: yes") && p.Text.Contains("Protection on: no"), p.Text);
        check("Crash .NET: resumo tipo@sítio do erro de dentro", p.Kind == "dotnet" && p.Summary == "Fatal_InvalidOperationException@CrashReportTests.Lanca"
            || p.Summary.StartsWith("Fatal_InvalidOperationException@"), p.Summary);
        check("Crash .NET: não fica composto (o arranque seguinte só o diz)", !p.Composed);
        check("Crash: durações", CrashReport.Duration(TimeSpan.FromSeconds(45)) == "45 s" && CrashReport.Duration(TimeSpan.FromSeconds(200)) == "3 min 20 s"
            && CrashReport.Duration(TimeSpan.FromHours(26)) == "1 day 2 h" && CrashReport.Duration(TimeSpan.FromSeconds(-3)) == "0 s");
        var big = CrashReport.ForException(new Exception(new string('x', 40000)), null, TimeSpan.Zero, "1.1.2", "w", DateTime.Now);
        check("Crash .NET: o texto fica dentro do limite do Worker", big.Text.Length <= CrashReport.MaxText + 40, big.Text.Length.ToString());
    }

    static void Marcador(CheckFn check)
    {
        var start = new DateTime(2026, 12, 4, 9, 30, 0, DateTimeKind.Local);
        var m = Crash.ReadMarker(Crash.MarkerText(start, 4242, "1.1.2", new CrashReport.Context("regions", true, false)));
        check("Marcador: arranque, pid, versão e estado da janela", m.Start == start && m.Pid == 4242 && m.Version == "1.1.2" && m.Context == new CrashReport.Context("regions", true, false), m.ToString());
        var old = Crash.ReadMarker(start.ToString("O"));
        check("Marcador de antes da 1.1.2 (só a hora)", old.Start == start && old.Pid == null && old.Version == null && old.Context == null, old.ToString());
        var bad = Crash.ReadMarker("lixo\n-3\n<v>\nScreen|2|x");
        check("Marcador estragado: nada inventado", bad.Start == null && bad.Pid == null && bad.Version == null && bad.Context == null, bad.ToString());
        check("Marcador sem ecrã (janela escondida)", Crash.ReadMarker(Crash.MarkerText(start, 1, "1.1.2", new CrashReport.Context(null, false, true))).Context == new CrashReport.Context(null, false, true));
    }

    static readonly string[] Exes = { "CS2IPChanger.exe", "Pickroute.exe" };
    static readonly DateTime Inicio = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Local);
    static readonly Crash.Session Ultima = new(Inicio, 4242, "1.1.2", new CrashReport.Context("connection", true, true));

    static CrashReport.WinEvent AppError(string exe, int pid, DateTime at, string module = "wpfgfx_cor3.dll", string code = "c0000005") =>
        new("Application", "Application Error", 1000, at, new object[] { exe, "1.0.0.0", "abcdef01", module, "8.0.2726.22922", "12345678", code, "000000000012dbd4", pid, 134400730493688440UL,
            @"C:\Program Files\CS2IPChanger\" + exe, @"C:\ProgramData\CS2IPChanger\net\x\" + module, "fb98d215-fe86-4f8d-b3d7-5dcf6e4ba67c", "", "" });
    static CrashReport.WinEvent Runtime(string text, DateTime at) => new("Application", ".NET Runtime", 1026, at, new object[] { text });
    static CrashReport.WinEvent Sys(string provider, int id, DateTime at) => new("System", provider, id, at, Array.Empty<object>());

    static CrashReport.Pending Explica(params CrashReport.WinEvent[] ev) =>
        CrashReport.Explain(null, null, ev, Ultima, Exes, Inicio.AddHours(3), "1.1.2", "10.0.26100, 64-bit")!;

    static void Nativo(CheckFn check)
    {
        var p = Explica(AppError("Pickroute.exe", 4242, Inicio.AddMinutes(40)));
        check("Nativo: o módulo e o código do evento 1000", p.Kind == "native" && p.Summary == "Fatal_Native_c0000005@wpfgfx_cor3.dll", p.Summary);
        check("Nativo: o texto diz módulo, versão, código e o que é", p.Text.Contains("Module: wpfgfx_cor3.dll") && p.Text.Contains("Module version: 8.0.2726.22922")
            && p.Text.Contains("Code: 0xc0000005") && p.Text.Contains("access violation") && p.Text.Contains("Offset: 0x12dbd4"), p.Text);
        check("Nativo: o contexto vem do marcador (ecrã, CS2, proteção, tempo aberta)", p.Text.Contains("Screen: connection") && p.Text.Contains("CS2 open: yes")
            && p.Text.Contains("Protection on: yes") && p.Text.Contains("Open for: 40 min 0 s"), p.Text);
        check("Nativo: sem caminhos do evento (só nomes de ficheiro)", !p.Text.Contains(@"C:\ProgramData") && !p.Text.Contains(@"C:\Program Files"), p.Text);
        check("Nativo: pede para enviar", CrashReport.Ask(p));
        var outro = Explica(AppError("Pickroute.exe", 999, Inicio.AddMinutes(40)), AppError("explorer.exe", 4242, Inicio.AddMinutes(41)), AppError("Pickroute.exe", 4242, Inicio.AddMinutes(-30)));
        check("Nativo: outro processo, outro exe ou antes do arranque não contam", outro.Kind == "unclean", outro.Summary);
        var so = Explica(Runtime("Application: CS2IPChanger.exe\nCoreCLR Version: 8.0.2726.22922\nDescription: The process was terminated due to stack overflow.\nStack:\n   at SRT.X.Y()", Inicio.AddMinutes(5)));
        check("Nativo: stack overflow pelo 1026", so.Kind == "native" && so.Summary == "Fatal_StackOverflow@unknown" && so.Text.Contains("at SRT.X.Y()"), so.Summary);
        var dll = Explica(Runtime("Application: Pickroute.exe\nDescription: The process was terminated due to an unhandled exception.\nException Info: System.DllNotFoundException: Unable to load DLL 'x.dll' from C:\\Users\\Exemplo\\a", Inicio.AddMinutes(5)));
        check("Nativo: o 1026 dá o tipo e o texto vem limpo", dll.Summary == "Fatal_DllNotFoundException@unknown" && !dll.Text.Contains("Exemplo"), dll.Text);
        check("Nativo: códigos curtos e com 0x", CrashReport.Code("0xC0000005") == "c0000005" && CrashReport.Code("e0434352") == "e0434352" && CrashReport.Code("xyz") == null);
        var ambos = Explica(AppError("CS2IPChanger.exe", 4242, Inicio.AddMinutes(9)), Runtime("Application: CS2IPChanger.exe\nDescription: The process was terminated due to stack overflow.", Inicio.AddMinutes(9)));
        check("Nativo: com 1000 e 1026, o módulo e o texto do .NET juntos", ambos.Summary.StartsWith("Fatal_Native_") && ambos.Text.Contains("stack overflow"), ambos.Text);
    }

    static void Presa(CheckFn check)
    {
        var note = new HangWatch.Note { Since = Inicio.AddMinutes(20), Seconds = 32, Screen = "accounts", Cs2 = false, Protected = true, Where = "MainWindow.Refresh_Click", LastClick = "Refresh_Click (1 s before it got stuck)", App = "1.1.2", Open = TimeSpan.FromMinutes(20) };
        var killed = CrashReport.Explain(null, note, Array.Empty<CrashReport.WinEvent>(), Ultima, Exes, Inicio.AddHours(1), "1.1.2", "w")!;
        check("Presa: morta enquanto presa", killed.Kind == "hang" && killed.Summary == "Hang_ended@accounts|MainWindow.Refresh_Click", killed.Summary);
        check("Presa: o texto diz onde, quanto tempo e o último botão", killed.Text.Contains("at least 32 s") && killed.Text.Contains("Where: MainWindow.Refresh_Click")
            && killed.Text.Contains("Last button pressed: Refresh_Click") && killed.Text.Contains("Screen: accounts"), killed.Text);
        var hung = new CrashReport.WinEvent("Application", "Application Hang", 1002, Inicio.AddMinutes(21), new object[] { "Pickroute.exe", "1.0.0.0", 4242, 1UL, 26u, @"C:\x\Pickroute.exe", "id", "", "", "Unknown" });
        var closed = CrashReport.Explain(null, note, new[] { hung }, Ultima, Exes, Inicio.AddHours(1), "1.1.2", "w")!;
        check("Presa: fechada pelo Windows (Application Hang 1002)", closed.Summary == "Hang_closed@accounts|MainWindow.Refresh_Click" && closed.Text.Contains("event 1002"), closed.Summary);
        check("Presa: o sítio para a telemetria só com nomes", HangWatch.Place(new HangWatch.Note { Screen = "settings", Where = "MainWindow.Load (async)" }) == "settings|MainWindow.Load"
            && HangWatch.Place(null) == "none|unknown");
        check("Presa: bandas 5s, 15s, 60s", HangWatch.Band(5) == "5s" && HangWatch.Band(14) == "5s" && HangWatch.Band(15) == "15s" && HangWatch.Band(59) == "15s" && HangWatch.Band(60) == "60s");
    }

    static void SemSinal(CheckFn check)
    {
        var nada = Explica();
        check("Sem sinal: nada no Windows = terminada de fora", nada.Kind == "unclean" && nada.Summary == "Unclean_Ended@windows" && nada.Title.Contains("Task Manager"), nada.Title);
        check("Sem sinal: falta de luz (Kernel-Power 41)", Explica(Sys("Microsoft-Windows-Kernel-Power", 41, Inicio.AddHours(1))).Summary == "Unclean_Power@windows");
        check("Sem sinal: desligar inesperado (6008)", Explica(Sys("EventLog", 6008, Inicio.AddHours(1))).Summary == "Unclean_Power@windows");
        check("Sem sinal: o Windows desligou ou reiniciou (1074)", Explica(Sys("User32", 1074, Inicio.AddHours(1))).Summary == "Unclean_Shutdown@windows");
        check("Sem sinal: ecrã azul (1001)", Explica(Sys("Microsoft-Windows-WER-SystemErrorReporting", 1001, Inicio.AddHours(1))).Summary == "Unclean_Bugcheck@windows");
        check("Sem sinal: o PC arrancou de novo (6005)", Explica(Sys("EventLog", 6005, Inicio.AddHours(1))).Summary == "Unclean_Restart@windows");
        check("Sem sinal: eventos de antes do arranque não contam", Explica(Sys("Microsoft-Windows-Kernel-Power", 41, Inicio.AddHours(-2))).Summary == "Unclean_Ended@windows");
        // Aberta com o Windows: o arranque (6005, e um 41 de um desligar anterior) fica segundos antes do início e não é a causa
        check("Sem sinal: o arranque segundos antes de uma sessão aberta com o Windows não conta",
            Explica(Sys("EventLog", 6005, Inicio.AddSeconds(-43)), Sys("Microsoft-Windows-Kernel-Power", 41, Inicio.AddSeconds(-50))).Summary == "Unclean_Ended@windows");
        check("Sem sinal: não pede para enviar (não há erro)", !CrashReport.Ask(nada));
        check("Sem sinal: o texto tem o estado da janela", nada.Text.Contains("Screen: connection") && nada.Text.Contains("Session started: 2026-12-04 09:00"), nada.Text);
    }

    static void Juntar(CheckFn check)
    {
        var file = Tmp("report.json");
        var hangFile = Tmp("hang.json");
        try
        {
            // Um erro do .NET escrito pela sessão anterior: o arranque seguinte não lê o Event Log
            var reads = 0;
            List<CrashReport.WinEvent> Read(DateTime _) { reads++; return new() { AppError("Pickroute.exe", 4242, Inicio.AddMinutes(1)) }; }
            CrashReport.Save(CrashReport.ForException(new InvalidOperationException("x"), null, TimeSpan.Zero, "1.1.2", "w", DateTime.Now), file);
            var a = CrashReport.Collect(true, Ultima, file, hangFile, Read);
            check("Juntar: o erro do .NET da sessão anterior é a pergunta", a?.Kind == "dotnet" && a.Composed && reads == 0, $"{a?.Kind} {reads}");
            check("Juntar: fica guardado até haver resposta", CrashReport.Load(file)?.Composed == true);
            // Sessão seguinte fechou bem, sem resposta: pergunta-se outra vez
            var b = CrashReport.Collect(false, null, file, hangFile, Read);
            check("Juntar: sem resposta, pergunta outra vez", b?.Kind == "dotnet" && reads == 0);
            // Nova saída sem fecho com um crash nativo: o mais novo ganha
            var c = CrashReport.Collect(true, Ultima, file, hangFile, Read);
            check("Juntar: crash nativo novo substitui a pergunta antiga", c?.Kind == "native" && reads == 1 && CrashReport.Load(file)?.Kind == "native", $"{c?.Kind} {reads}");
            // Nova saída sem fecho sem nada para enviar: a pergunta antiga fica
            var d = CrashReport.Collect(true, Ultima, file, hangFile, _ => new());
            check("Juntar: uma saída sem erro não apaga a pergunta por responder", d?.Kind == "native" && CrashReport.Load(file)?.Kind == "native");
            CrashReport.Forget(file);
            check("Juntar: respondida, sai do disco", CrashReport.Load(file) == null && CrashReport.Collect(false, null, file, hangFile, Read) == null);
            // A nota da janela presa de uma sessão que fechou bem: esquecida, sem pergunta
            HangWatch.SaveNote(new HangWatch.Note { Seconds = 6, Screen = "log" }, hangFile);
            check("Juntar: nota de janela presa numa sessão que fechou bem sai sem pergunta", CrashReport.Collect(false, null, file, hangFile, Read) == null && HangWatch.LoadNote(hangFile) == null);
            // Presa e morta
            HangWatch.SaveNote(new HangWatch.Note { Seconds = 15, Screen = "log", Where = "MainWindow.X" }, hangFile);
            var e = CrashReport.Collect(true, Ultima, file, hangFile, _ => new());
            check("Juntar: presa e fechada de fora é a pergunta", e?.Kind == "hang" && e.Summary == "Hang_ended@log|MainWindow.X" && HangWatch.LoadNote(hangFile) == null, e?.Summary ?? "null");
        }
        finally { CrashReport.Forget(file); HangWatch.ForgetNote(hangFile); }
    }

    static void Envio(CheckFn check)
    {
        var p = new CrashReport.Pending { Kind = "native", Summary = "Fatal_Native_c0000005@wpfgfx_cor3.dll", App = "1.1.2+dev", Text = "x" };
        using var doc = JsonDocument.Parse(CrashReport.Body(p, new string('y', 20000)));
        var names = doc.RootElement.EnumerateObject().Select(x => x.Name).OrderBy(x => x).ToArray();
        check("Envio: só v, app, kind, summary e text (sem ID nem nada mais)", names.SequenceEqual(new[] { "app", "kind", "summary", "text", "v" }), string.Join(",", names));
        check("Envio: a versão sem o +dev (o Worker só aceita versões)", doc.RootElement.GetProperty("app").GetString() == "1.1.2");
        check("Envio: o texto dentro do limite", doc.RootElement.GetProperty("text").GetString()!.Length <= CrashReport.MaxText + 40);
    }

    static void Bloqueia() => Thread.Sleep(1600);

    static void Vigia(CheckFn check)
    {
        var file = Tmp("hang-live.json");
        HangWatch.ForgetNote(file);
        Dispatcher? ui = null;
        var ready = new ManualResetEventSlim();
        var th = new Thread(() => { ui = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        ready.Wait();
        var lines = new List<string>();
        void Line(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += Line;
        HangWatch? w = null;
        try
        {
            w = new HangWatch(ui!, limitMs: 600, everyMs: 100, file: file);
            Thread.Sleep(400);
            check("Vigia: com a janela a responder não anota nada", HangWatch.LoadNote(file) == null);
            ui!.BeginInvoke(new Action(Bloqueia));
            HangWatch.Note? note = null;
            for (var i = 0; i < 30 && (note = HangWatch.LoadNote(file)) == null; i++) Thread.Sleep(50);
            check("Vigia: presa mais do limite, anota", note != null);
            check("Vigia: anota o código que corria", note?.Where?.Contains("Bloqueia") == true, note?.Where ?? "null");
            for (var i = 0; i < 60 && HangWatch.LoadNote(file) != null; i++) Thread.Sleep(50);
            check("Vigia: a responder outra vez, a nota sai", HangWatch.LoadNote(file) == null);
            bool said;
            lock (lines) said = lines.Any(l => l.StartsWith("The window didn't respond for") && l.Contains("Bloqueia"));
            check("Vigia: diz no Log quanto tempo e onde", said, string.Join(" | ", lines));
            check("Vigia: Describe de um método da app", HangWatch.Describe(new Action(CrashReport.Refresh)) == "CrashReport.Refresh");
            check("Vigia: Describe de um método do .NET marca-o", HangWatch.Describe(new Action(GC.Collect))?.EndsWith("[framework]") == true);
            check("Vigia: Describe de nada é nada", HangWatch.Describe((DispatcherOperation?)null) == null);
        }
        finally
        {
            Log.Added -= Line;
            w?.Stop();
            ui?.InvokeShutdown();
            HangWatch.ForgetNote(file);
        }
    }

    static void Fontes(CheckFn check)
    {
        var app = Src("App.xaml.cs");
        var fatal = app.IndexOf("AppDomain.CurrentDomain.UnhandledException", StringComparison.Ordinal);
        check("Fontes: o erro não apanhado escreve o relatório", fatal > 0 && app.IndexOf("CrashReport.Fatal(", fatal, StringComparison.Ordinal) is var f && f > fatal && f < app.IndexOf("Telemetry.Fatal(", fatal, StringComparison.Ordinal));
        var mw = Src("MainWindow.xaml.cs");
        check("Fontes: o relatório arranca depois da telemetria (o resumo conta)", mw.IndexOf("CrashReportHook();", StringComparison.Ordinal) > mw.IndexOf("TelemetryHook();", StringComparison.Ordinal));
        var ask = Src("Views/MainWindow.CrashReport.cs");
        var showAt = ask.IndexOf("CrashAskWindow(text).ShowAndWait()", StringComparison.Ordinal);
        var noAt = ask.IndexOf("if (!send)", StringComparison.Ordinal);
        var sendAt = ask.IndexOf("Telemetry.SendCrash(", StringComparison.Ordinal);
        check("Fontes: só envia depois do Send", showAt > 0 && noAt > showAt && sendAt > noAt);
        check("Fontes: limpo outra vez com as palavras da janela antes de mostrar", ask.IndexOf("CrashReport.Clean(p.Text, PersonalWords()", StringComparison.Ordinal) is var c && c > 0 && c < showAt);
        check("Fontes: Send e Don't send com o mesmo peso, o texto à vista", ask.Contains("even: true, moreShown: true"));
        check("Fontes: na demo não há vigia nem pergunta", ask.Contains("if (_demo) return;"));
        var tel = Src("Core/Telemetry.cs");
        check("Fontes: o envio não leva o ID da instalação", !CrashReport.Body(new CrashReport.Pending { Kind = "hang", App = "1.1.2", Text = "t" }, "t").Contains("\"id\""));
        check("Fontes: o envio é para /v1/crash", tel.Contains("Url + \"/crash\""));
    }

    // A hipótese da DLL (3 crashes DllNotFoundException na 1.0.1, sem sítio no nosso código): o LockDllSearch deixa só o System32
    // para DLLs carregadas por nome. Este teste prova que nenhuma DllImport do WPF, do .NET ou da app fica sem a sua DLL por isso:
    // cada nome está no System32, é um conjunto de API do Windows, é uma das DLLs do WPF que o single-file extrai (o .NET carrega-as
    // pelo caminho completo da pasta extraída) ou é interna do runtime. Os que sobram são de partes que a app não usa.
    static void PesquisaDeDlls(CheckFn check)
    {
        var dirs = new[] { Path.GetDirectoryName(typeof(object).Assembly.Location)!, Path.GetDirectoryName(typeof(System.Windows.Window).Assembly.Location)!, AppContext.BaseDirectory };
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PresentationNative_cor3.dll", "wpfgfx_cor3.dll", "PenIMC_cor3.dll", "vcruntime140_cor3.dll", "D3DCompiler_47_cor3.dll" };
        // hhctrl.ocx: a Ajuda em HTML (não usada); mshwgst.dll: o reconhecimento de gestos à mão (o WPF carrega-o pelo caminho do registo);
        // PresentationHost_cor3.dll: as XBAP (não existem no .NET)
        var unused = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hhctrl.ocx", "mshwgst.dll", "PresentationHost_cor3.dll" };
        var missing = new List<string>();
        var seen = 0;
        foreach (var dir in dirs.Distinct())
            foreach (var f in Directory.GetFiles(dir, "*.dll"))
            {
                try
                {
                    using var pe = new PEReader(File.OpenRead(f));
                    if (!pe.HasMetadata) continue;
                    var md = pe.GetMetadataReader();
                    for (var row = 1; row <= md.GetTableRowCount(TableIndex.ModuleRef); row++)
                    {
                        var name = md.GetString(md.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name);
                        seen++;
                        var file = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".drv", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ocx", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll";
                        if (File.Exists(Path.Combine(Environment.SystemDirectory, file)) || extracted.Contains(file) || unused.Contains(file)
                            || file.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) || file.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase)
                            || name is "QCall" or "hostpolicy" or "libSystem.Native" || name.StartsWith("System.", StringComparison.Ordinal) && name.Contains(".Native")
                            || name.StartsWith("Microsoft.", StringComparison.Ordinal) && name.Contains(".Native") || name.StartsWith("lib", StringComparison.Ordinal)) continue;
                        missing.Add($"{Path.GetFileName(f)}: {name}");
                    }
                }
                catch (BadImageFormatException) { }
            }
        check("DLLs: cada DllImport do WPF, do .NET e da app encontra a sua DLL com a pesquisa só no System32", seen > 150 && missing.Count == 0, $"{seen} vistas; sem DLL: {string.Join(", ", missing.Distinct().Take(8))}");
    }
}
