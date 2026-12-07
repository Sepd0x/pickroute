#nullable enable
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using SRT;
using SRT.Core;

// Sem avisos de crash falsos. O "closed by itself last time" e os Unclean_* só quando a sessão anterior acabou mesmo sem fechar:
// nunca quando o Windows desliga, reinicia ou termina a sessão com a app aberta, quando uma atualização ou um restauro a passam a
// outra cópia, quando o Start with Windows a abre, quando uma segunda cópia abre e sai. A janela presa não conta o PC a dormir, o
// próprio vigia atrasado, uma janela minimizada, um diálogo modal (do WPF ou do Windows) nem a máquina ocupada por pouco tempo.
static class FechoLimpoTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");
    static string Tmp(string name) => Path.Combine(Path.GetTempPath(), $"pickroute-fecho-{Environment.ProcessId}-{name}");

    public static void Run(CheckFn check)
    {
        Desligar(check);
        AindaAFechar(check);
        MarcadorPreso(check);
        Arranques(check);
        ArranqueSeguinte(check);
        VigiaComRelogio(check);
        VigiaNaJanela(check);
        Fios(check);
        Ficheiros(check);
    }

    // Os sítios fora do fio da janela onde um erro fecharia a app: o vigia da janela presa, as tarefas por observar e o próprio
    // tratamento dos erros da janela
    static void Fios(CheckFn check)
    {
        var (ui, _) = Fio();
        var lines = new List<string>();
        void Line(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += Line;
        HangWatch? w = null;
        try
        {
            var calls = 0;
            w = new HangWatch(ui, limitMs: 600, everyMs: 30, file: Tmp("hang-fio.json"), clock: () => Interlocked.Increment(ref calls) > 3 ? throw new InvalidOperationException("relógio estragado") : 0);
            Thread.Sleep(400);
            bool said;
            lock (lines) said = lines.Any(l => l.StartsWith("The stuck-window check stopped: relógio estragado", StringComparison.Ordinal));
            check("Vigia: um erro no seu fio pára o vigia e fica no Log, sem fechar a app", said, string.Join(" | ", lines));
        }
        finally { Log.Added -= Line; w?.Stop(); ui.InvokeShutdown(); }
        var app = Src("App.xaml.cs");
        var task = app[At(app, "TaskScheduler.UnobservedTaskException +=")..];
        check("Tarefas por observar: observadas antes de tudo, e o resto não lança (fio do finalizador)",
            At(task, "a.SetObserved();") is var o && o > 0 && o < At(task, "Log.Error(") && task[..At(task, "};")].Contains("catch { }"), "");
        var ui2 = app[At(app, "static void OnUiError(")..];
        check("Erros da janela: tratados antes de os escrever, e escrever não lança",
            At(ui2, "e.Handled = true;") is var h && h > 0 && h < At(ui2, "Log.Error(") && ui2.Contains("catch { }"), "");
        var smoke = Src("Views/UiSmoke.cs");
        check("O crash de propósito (para a prova a sério) só existe na build Debug e só com SRT_UI_SMOKE",
            smoke.StartsWith("#if DEBUG") && smoke.Contains("SRT_UI_SMOKE_FATAL") && At(smoke, "if (string.IsNullOrEmpty(_file)) return;") < At(smoke, "SRT_UI_SMOKE_FATAL"), "");
        check("Erro fatal: o relatório grava-se logo a seguir ao crash.txt, antes das regras e do telemóvel",
            app[At(app, "AppDomain.CurrentDomain.UnhandledException +=")..] is var f && At(f, "Crash.Write(") < At(f, "CrashReport.Fatal(") && At(f, "CrashReport.Fatal(") < At(f, "Guard.RemoveOnCrash(")
            && At(f, "CrashReport.Fatal(") < At(f, "Adb.SendPendingOn();"), "");
    }

    // Os ficheiros de dados no arranque: vazios, cortados por uma falta de luz, a zeros, não JSON, enormes, presos por outro programa,
    // e um crash a meio de uma gravação. Nunca impedem a app de abrir, nunca perdem a última cópia boa, e um que não se lê nunca é
    // gravado por cima com os valores de fábrica.
    static void Ficheiros(CheckFn check)
    {
        var dir = Tmp("dados");
        Directory.CreateDirectory(dir);
        try
        {
            var bom = new Settings();
            bom.Automations.Add(new AutoSetup());
            var nomes = new (string Name, Func<string, object?> Load, Action<string> SaveGood)[]
            {
                ("settings.json", p => Store.Load(p, () => new Settings()), p => Store.Save(p, bom)),
                ("servers.json", p => Store.Load(p, () => new List<ServerItem>()), p => Store.Save(p, new List<ServerItem> { new() { Ip = "203.0.113.5" } })),
                ("flags.json", p => Store.Load(p, () => new List<PlayerFlag>()), p => Store.Save(p, new List<PlayerFlag> { new() { Name = "x" } })),
                ("accounts.json", p => Store.Load(p, () => new Dictionary<string, AccountMeta>()), p => Store.Save(p, new Dictionary<string, AccountMeta> { ["1"] = new() })),
                ("templates.json", p => Store.Load(p, () => new List<ProfileTemplate>()), p => Store.Save(p, new List<ProfileTemplate> { new() })),
                ("configs.json", p => Store.Load(p, () => new CfgState()), p => Store.Save(p, new CfgState())),
            };
            var maus = new (string Como, byte[] Bytes)[]
            {
                ("vazio", Array.Empty<byte>()),
                ("a zeros (falta de luz)", new byte[4096]),
                ("cortado a meio", System.Text.Encoding.UTF8.GetBytes("{\"Language\":\"pt\",\"Automations\":[{\"Na")),
                ("não JSON", System.Text.Encoding.UTF8.GetBytes("isto não é json")),
                ("null", System.Text.Encoding.UTF8.GetBytes("null")),
                ("do tipo errado", System.Text.Encoding.UTF8.GetBytes("123")),
            };
            foreach (var (name, load, saveGood) in nomes)
                foreach (var (como, bytes) in maus)
                {
                    var p = Path.Combine(dir, name);
                    foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                    saveGood(p);
                    saveGood(p);   // a segunda gravação deixa a primeira como .prev
                    File.WriteAllBytes(p, bytes);
                    object? v = null;
                    Exception? erro = null;
                    try { v = load(p); } catch (Exception ex) { erro = ex; }
                    var copia = Directory.GetFiles(dir, name + AppIds.Files.BrokenMark + "*").Length == 1;
                    check($"Arranque com {name} {como}: abre com a cópia anterior e guarda o estragado à parte", erro == null && v != null && copia
                        && (name != "settings.json" || ((Settings)v!).Automations.Count == 1), erro?.Message ?? $"copia={copia}");
                }
            // Lido, mas com contas a null ou listas a null (editado à mão): a página das contas não falha por elas
            {
                var p = Path.Combine(dir, "accounts.json");
                File.WriteAllText(p, "{\"1\": null, \"2\": {\"Tags\": null, \"Note\": \"fica\"}}");
                var m = MainWindow.WithoutEmpty(Store.Load(p, () => new Dictionary<string, AccountMeta>()));
                check("accounts.json com uma conta a null: sai, as outras ficam", !m.ContainsKey("1") && m["2"].Note == "fica", string.Join(",", m.Keys));
                check("accounts.json nulo: um vazio", MainWindow.WithoutEmpty(null).Count == 0);
                check("Contas: a leitura do accounts.json passa por WithoutEmpty",
                    Src("Views/MainWindow.Accounts.cs").Contains("_accMeta ??= WithoutEmpty(Store.Load(Paths.File(\"accounts.json\")"), "");
            }
            // Um crash a meio de uma gravação: o .tmp cortado e o ficheiro ainda não trocado; a app lê o que estava
            {
                var p = Path.Combine(dir, "settings.json");
                foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                Store.Save(p, bom);
                File.WriteAllText(p + AppIds.Files.TmpSuffix, "{\"Language\":\"p");
                check("Crash a meio de gravar: o ficheiro fica inteiro", Store.Load(p, () => new Settings()).Automations.Count == 1);
                // E já trocado para .prev sem o novo no sítio (cortado entre os dois passos): o .tmp bom, depois o .prev
                File.Move(p, p + ".prev", true);
                File.WriteAllText(p + AppIds.Files.TmpSuffix, "{\"Language\":\"p");
                check("Crash entre os dois passos: o .prev quando o .tmp está cortado", Store.Load(p, () => new Settings()).Automations.Count == 1);
            }
            // Enorme: 40 MB que não são JSON (um disco estragado, outro programa) não prendem nem fecham a app
            {
                var p = Path.Combine(dir, "servers.json");
                foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                Store.Save(p, new List<ServerItem> { new() { Ip = "203.0.113.5" } });
                Store.Save(p, new List<ServerItem> { new() { Ip = "203.0.113.5" } });
                using (var fs = new FileStream(p, FileMode.Create)) { var b = new byte[1 << 20]; Array.Fill(b, (byte)'['); for (var i = 0; i < 40; i++) fs.Write(b); }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                List<ServerItem>? l = null; Exception? erro = null;
                try { l = Store.Load(p, () => new List<ServerItem>()); } catch (Exception ex) { erro = ex; }
                check("Arranque com servers.json de 40 MB estragado: a cópia anterior, sem erro", erro == null && l?.Count == 1, $"{erro?.GetType().Name} {erro?.Message} {sw.ElapsedMilliseconds} ms");
                // E enorme mas bom: 100 000 servidores
                var muitos = Enumerable.Range(0, 100_000).Select(i => new ServerItem { Ip = $"198.51.100.{i % 250 + 1}", Port = 27015 + i % 1000 }).ToList();
                Store.Save(p, muitos);
                check("Arranque com 100 000 servidores: lê-os todos", Store.Load(p, () => new List<ServerItem>()).Count == 100_000);
            }
            // Preso por outro programa (um antivírus, o OneDrive) todo o arranque: os valores de fábrica, e nunca gravados por cima
            {
                var p = Path.Combine(dir, "flags.json");
                foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                Store.Save(p, new List<PlayerFlag> { new() { Name = "fica" } });
                var antes = File.ReadAllBytes(p);
                List<PlayerFlag>? l;
                using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None))
                    l = Store.Load(p, () => new List<PlayerFlag>());
                check("Arranque com flags.json preso: abre com uma lista vazia", l != null && l.Count == 0);
                Store.Save(p, new List<PlayerFlag>());
                check("Preso no arranque: a app não grava por cima com a lista vazia", File.ReadAllBytes(p).SequenceEqual(antes));
                check("Preso no arranque: no arranque seguinte lê o que lá estava", Store.Load(p, () => new List<PlayerFlag>()).SingleOrDefault()?.Name == "fica");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static int At(string s, string what) => s.IndexOf(what, StringComparison.Ordinal);

    // O Windows a desligar, reiniciar ou terminar a sessão: o WPF fecha a app depois do SessionEnding, mas o Windows pode acabar o
    // processo antes do Exit (que apagava o marcador). O marcador sai no próprio SessionEnding, antes do da janela (2 s para as regras).
    static void Desligar(CheckFn check)
    {
        var app = Src("App.xaml.cs");
        var started = At(app, "if (!AppIds.Args.IsDemo(args)) Crash.Started();");
        var ending = At(app, "SessionEnding += (_, _) => Crash.Ended();");
        check("Desligar: o marcador sai no SessionEnding do Windows", ending > 0, "");
        check("Desligar: registado depois de escrito e antes da janela (o da janela corre a seguir)", started > 0 && ending > started && ending < At(app, "w = new MainWindow(args, stats);"), $"{started} {ending}");
        check("Desligar: a janela regista o seu SessionEnding só quando já existe (depois do da app)",
            Src("Views/MainWindow.Window.cs").Contains("if (Application.Current != null) Application.Current.SessionEnding += (_, _) => OnSessionEnding();"), "");
        // O que o handler faz: apaga o marcador desta cópia e nada o escreve outra vez enquanto a app fecha
        var f = Tmp("running-desligar.flag");
        try
        {
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, Environment.ProcessId, "1.2.0", null));
            Crash.Ended(f, Environment.ProcessId);
            check("Desligar: o marcador desta cópia sai", !File.Exists(f));
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, Environment.ProcessId + 1, "1.2.0", null));
            Crash.Ended(f, Environment.ProcessId);
            check("Desligar: o marcador de outra cópia (a nova de uma atualização) fica", File.Exists(f));
        }
        finally { try { File.Delete(f); } catch { } }
    }

    // A cópia que passou a vez (atualização, restauro) ainda a fechar com o marcador: não é uma sessão que acabou sem fechar
    static void AindaAFechar(CheckFn check)
    {
        var start = new DateTime(2026, 12, 7, 10, 0, 0);
        var last = new Crash.Session(start, 4242, "1.2.0", null);
        check("Ainda a fechar: a mesma app, arrancada antes do marcador", Crash.StillOpen(last, _ => ("Pickroute", start.AddSeconds(-3))));
        check("Ainda a fechar: o nome antigo também conta", Crash.StillOpen(last, _ => ("CS2IPChanger", start.AddSeconds(-1))));
        check("Ainda a fechar: o ID reaproveitado por outro programa não conta", !Crash.StillOpen(last, _ => ("notepad", start.AddSeconds(-3))));
        check("Ainda a fechar: uma cópia arrancada depois do marcador (depois de reiniciar o PC) não conta", !Crash.StillOpen(last, _ => ("Pickroute", start.AddMinutes(5))));
        check("Ainda a fechar: processo que já não existe não conta", !Crash.StillOpen(last, _ => null));
        check("Ainda a fechar: o próprio ID (reaproveitado por esta cópia) não conta",
            !Crash.StillOpen(last with { Pid = Environment.ProcessId }, _ => ("Pickroute", start.AddSeconds(-3))));
        check("Ainda a fechar: um marcador sem ID ou sem hora (anterior à 1.1.2) não conta",
            !Crash.StillOpen(last with { Pid = null }, _ => ("Pickroute", start)) && !Crash.StillOpen(last with { Start = null }, _ => ("Pickroute", start)));
        check("Ainda a fechar: um ID que não existe, pelo Windows", !Crash.StillOpen(last with { Pid = int.MaxValue - 7 }));
        var util = Src("Core/Util.cs");
        check("Ainda a fechar: o arranque não conta como saída sem fecho", util.Contains("if (StillOpen(Last)) { LastUnclean = false; Last = null; }"), "");
    }

    // Um antivírus a ler o marcador no instante em que a app fecha: o apagar tenta outra vez em vez de o deixar
    static void MarcadorPreso(CheckFn check)
    {
        var f = Tmp("running-preso.flag");
        try
        {
            File.WriteAllText(f, Crash.MarkerText(DateTime.Now, Environment.ProcessId, "1.2.0", null));
            var held = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);   // sem partilha de apagar
            var free = Task.Run(async () => { await Task.Delay(250); held.Dispose(); });
            Crash.Ended(f, Environment.ProcessId);
            free.Wait();
            check("Marcador preso por um instante: sai na mesma", !File.Exists(f));
        }
        finally { try { File.Delete(f); } catch { } }
    }

    // Os arranques que saem sem abrir a janela nunca tocam no marcador da cópia que corre
    static void Arranques(CheckFn check)
    {
        var app = Src("App.xaml.cs");
        var started = At(app, "Crash.Started();");
        check("Segunda cópia: sai antes de escrever o marcador e sem o Exit que o apaga",
            At(app, "if (!first)") is var nf && nf > 0 && nf < started && At(app, "Exit += (_, _) => { Crash.Ended();") > started, "");
        check("--tray com a app aberta (o Start with Windows) sai antes do marcador", At(app, "if (args.Contains(AppIds.Args.Tray)) { Shutdown(); return; }") is var t && t > 0 && t < started, "");
        check("--restore e --uninstall saem antes do marcador",
            At(app, "RestoreAndExit(); return; }") is var r && r > 0 && r < started && At(app, "if (uninstall) { UninstallAndExit(); return; }") is var u && u > 0 && u < started, "");
        var program = Src("Program.cs");
        check("--logon-start (a tarefa do Windows, como SYSTEM) acaba antes do App",
            At(program, "if (LogonStart.Is(args)) return LogonStart.Run(args);") is var l && l > 0 && !Src("Core/LogonStart.cs").Contains("Crash."), "");
        check("--cmd acaba antes do App", program.Contains("if (Commands.IsCommand(args))") && !program.Contains("Crash.Started"), "");
        // Remove: fecha pelo Close normal (Exit apaga o marcador), também quando pára a meio
        var tray = Src("Views/MainWindow.Tray.cs");
        var remove = tray[At(tray, "async void RemoveAll_Click(")..At(tray, "async void ListenForUninstall()")];
        check("Remove: as duas saídas fecham a janela (o Exit apaga o marcador)", remove.Split("Close();").Length - 1 == 2 && !remove.Contains("Environment.Exit") && !remove.Contains("Kill("), "");
        // Nada da app se mata a si própria
        var all = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)).Select(File.ReadAllText);
        check("Ninguém fecha a app sem o Exit (Environment.Exit, FailFast)", all.All(s => !s.Contains("Environment.Exit(") && !s.Contains("Environment.FailFast(")), "");
    }

    // A sessão anterior fechou bem (marcador apagado): nem a pergunta, nem o Event Log, nem a nota da janela presa
    static void ArranqueSeguinte(CheckFn check)
    {
        var file = Tmp("report.json");
        var hangFile = Tmp("hang.json");
        try
        {
            var reads = 0;
            List<CrashReport.WinEvent> Read(DateTime _) { reads++; return new(); }
            HangWatch.SaveNote(new HangWatch.Note { Seconds = 7, Screen = "regions", Where = "MainWindow.OnSessionEnding" }, hangFile);
            var p = CrashReport.Collect(false, null, file, hangFile, Read);
            check("Fechou bem: sem pergunta, sem Event Log, a nota da janela presa sai", p == null && reads == 0 && HangWatch.LoadNote(hangFile) == null && CrashReport.Load(file) == null, $"{p?.Kind} {reads}");
            // Sem nada para enviar (desligar à força, falta de luz): fica no Log e nas estatísticas, nunca pergunta
            var sys = new CrashReport.WinEvent("System", "User32", 1074, DateTime.Now.AddMinutes(-1), new object[] { "x" });
            var u = CrashReport.Collect(true, new Crash.Session(DateTime.Now.AddMinutes(-30), 4242, "1.2.0", null), file, hangFile, _ => new() { sys });
            check("Desligado sem fechar: não pergunta (nada para enviar)", u == null && CrashReport.Load(file) == null, u?.Kind ?? "");
        }
        finally { CrashReport.Forget(file); HangWatch.ForgetNote(hangFile); }

        // Um marcador estragado (cortado a meio por uma falta de luz) não diz quando nem que processo: um crash de outra cópia da app
        // ou um já perguntado, nos últimos dois dias, não é desta sessão. Visto a sério: um crash de teste de outra pasta, uma hora antes,
        // virou a pergunta "closed by itself" numa cópia que só tinha o marcador estragado.
        var agora = new DateTime(2026, 12, 7, 12, 0, 0);
        var velho = new CrashReport.WinEvent("Application", "Application Error", 1000, agora.AddHours(-1), new object[] { "Pickroute.exe", "1.2.0", "abcdef01", "KERNELBASE.dll", "10.0", "12345678", "e0434352", "0000000000012dbd", 31337, 1UL, "", "", "", "", "" });
        var estragado = new Crash.Session(null, null, null, null);
        var r = CrashReport.Explain(null, null, new[] { velho }, estragado, new[] { "Pickroute.exe" }, agora, "1.2.0", "w");
        check("Marcador estragado: um crash da app de antes não vira a pergunta", r != null && r.Kind == "unclean" && !CrashReport.Ask(r), $"{r?.Kind} {r?.Summary}");
        var nota = CrashReport.Explain(null, new HangWatch.Note { Seconds = 9, Screen = "log", Where = "MainWindow.X" }, new[] { velho }, estragado, new[] { "Pickroute.exe" }, agora, "1.2.0", "w");
        check("Marcador estragado: a nota da janela presa dessa sessão ainda conta", nota?.Kind == "hang", nota?.Kind ?? "");
        var antigo = CrashReport.Explain(null, null, new[] { velho }, new Crash.Session(agora.AddHours(-2), null, null, null), new[] { "Pickroute.exe" }, agora, "1.2.0", "w");
        check("Marcador de antes da 1.1.2 (só a hora): o crash depois dela conta como antes", antigo?.Kind == "native", antigo?.Kind ?? "");
        // E escreve-se inteiro ou nada
        var m = Tmp("running-inteiro.flag");
        try
        {
            Crash.WriteMarker(m, Crash.MarkerText(agora, 4242, "1.2.0", new CrashReport.Context("log", false, true)));
            var lido = Crash.ReadMarker(File.ReadAllText(m));
            check("Marcador: escrito inteiro (por um .tmp que já não fica)", lido.Pid == 4242 && lido.Context?.Screen == "log" && !File.Exists(m + AppIds.Files.TmpSuffix));
            check("Marcador: todas as escritas passam pelo WriteMarker", !Src("Core/Util.cs").Contains("WriteAllText(Paths.NoLink(Marker)"), "");
        }
        finally { try { File.Delete(m); } catch { } }
    }

    sealed class Relogio
    {
        long _ms;
        public long Agora() => Interlocked.Read(ref _ms);
        public void Avanca(long ms) => Interlocked.Add(ref _ms, ms);
    }

    static (Dispatcher Ui, Thread Th) Fio()
    {
        Dispatcher? ui = null;
        var ready = new ManualResetEventSlim();
        var th = new Thread(() => { ui = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        ready.Wait();
        return (ui!, th);
    }

    // Com um relógio de teste: o PC a dormir (o tempo salta com a janela parada) e o vigia preso ele próprio não contam
    static void VigiaComRelogio(CheckFn check)
    {
        var file = Tmp("hang-relogio.json");
        HangWatch.ForgetNote(file);
        var (ui, _) = Fio();
        var lines = new List<string>();
        void Line(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += Line;
        var clock = new Relogio();
        HangWatch? w = null;
        var parada = new ManualResetEventSlim();
        try
        {
            w = new HangWatch(ui, limitMs: 5000, everyMs: 40, file: file, clock: clock.Agora);
            // A janela pára (a máquina vai dormir com um pedido do vigia por responder)
            ui.BeginInvoke(new Action(() => parada.Wait(10000)));
            Thread.Sleep(200);
            // Dorme uma hora: o tempo do relógio salta de uma vez
            clock.Avanca(3_600_000);
            Thread.Sleep(300);
            // Acordou: a janela demora 4 s de relógio a voltar (abaixo do limite)
            for (var i = 0; i < 8; i++) { clock.Avanca(500); Thread.Sleep(60); }
            check("PC a dormir: o salto do relógio não é janela presa", HangWatch.LoadNote(file) == null);
            parada.Set();
            Thread.Sleep(300);
            // O vigia ele próprio preso 4 s (a máquina muito ocupada): recomeça a contar
            parada.Reset();
            ui.BeginInvoke(new Action(() => parada.Wait(10000)));
            Thread.Sleep(150);
            clock.Avanca(4000);   // de uma vez: o fio do vigia não correu
            Thread.Sleep(200);
            for (var i = 0; i < 6; i++) { clock.Avanca(500); Thread.Sleep(60); }
            check("Vigia atrasado: o tempo em que ele não correu não conta", HangWatch.LoadNote(file) == null);
            parada.Set();
            Thread.Sleep(300);
            // E a sério: a janela parada mais de 5 s de relógio, com o vigia a correr, conta
            parada.Reset();
            ui.BeginInvoke(new Action(() => parada.Wait(10000)));
            Thread.Sleep(150);
            for (var i = 0; i < 14 && HangWatch.LoadNote(file) == null; i++) { clock.Avanca(500); Thread.Sleep(60); }
            check("Presa a sério: mais de 5 s com o vigia a correr, anota", HangWatch.LoadNote(file) != null);
            parada.Set();
            for (var i = 0; i < 40 && HangWatch.LoadNote(file) != null; i++) Thread.Sleep(50);
            check("Presa a sério: a responder outra vez, a nota sai", HangWatch.LoadNote(file) == null);
            bool falsos;
            lock (lines) falsos = lines.Count(l => l.StartsWith("The window didn't respond for", StringComparison.Ordinal)) != 1;
            check("Só a presa a sério fica no Log", !falsos, string.Join(" | ", lines));
        }
        finally
        {
            parada.Set();
            Log.Added -= Line;
            w?.Stop();
            ui.InvokeShutdown();
            HangWatch.ForgetNote(file);
        }
        check("O vigia da app usa 5 s e pergunta de 1 em 1 s", Src("Core/HangWatch.cs").Contains("public HangWatch(Dispatcher ui, int limitMs = 5000, int everyMs = 1000,")
            && Src("Core/HangWatch.cs").Contains("public static void Start(Dispatcher ui) { if (App == null) App = new HangWatch(ui); }"), "");
    }

    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG msg);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    // Um ciclo de mensagens do Windows (MessageBox, escolher um ficheiro, arrastar a janela): o ciclo continua a tratar das mensagens
    static void BombaDoWindows(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end)
        {
            while (PeekMessageW(out var m, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref m); DispatchMessageW(ref m); }
            Thread.Sleep(10);
        }
    }

    // Com o relógio a sério e o limite curto (600 ms): diálogos, janela minimizada e um pico curto de trabalho
    static void VigiaNaJanela(CheckFn check)
    {
        var file = Tmp("hang-janela.json");
        HangWatch.ForgetNote(file);
        var (ui, _) = Fio();
        HangWatch? w = null;
        bool Anotou(int ms) { var end = Environment.TickCount64 + ms; while (Environment.TickCount64 < end) { if (HangWatch.LoadNote(file) != null) return true; Thread.Sleep(30); } return false; }
        try
        {
            w = new HangWatch(ui, limitMs: 600, everyMs: 100, file: file);
            // Um diálogo do WPF (ShowDialog empurra um ciclo dentro do clique) aberto 1,6 s
            ui.BeginInvoke(new Action(() =>
            {
                var frame = new DispatcherFrame();
                var t = new DispatcherTimer(TimeSpan.FromMilliseconds(1600), DispatcherPriority.Normal, (s, _) => { ((DispatcherTimer)s!).Stop(); frame.Continue = false; }, Dispatcher.CurrentDispatcher);
                Dispatcher.PushFrame(frame);
            }));
            check("Diálogo do WPF aberto: não é janela presa", !Anotou(2000));
            // Um diálogo do Windows (o seu próprio ciclo de mensagens) aberto 1,6 s
            ui.BeginInvoke(new Action(() => BombaDoWindows(1600)));
            check("Diálogo do Windows aberto: não é janela presa", !Anotou(2000));
            // Uma janela minimizada a fazer o seu trabalho
            Window? win = null;
            ui.Invoke(() =>
            {
                win = new Window { Width = 200, Height = 120, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.ToolWindow };
                win.Show();
                win.WindowState = WindowState.Minimized;
            });
            check("Janela minimizada: não é janela presa", !Anotou(1500));
            ui.Invoke(() => win?.Close());
            // Um pico de trabalho abaixo do limite
            ui.BeginInvoke(new Action(() => Thread.Sleep(350)));
            check("Pico curto de trabalho (abaixo do limite): não é janela presa", !Anotou(1200));
        }
        finally
        {
            w?.Stop();
            ui.InvokeShutdown();
            HangWatch.ForgetNote(file);
        }
    }
}
