using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Orçamento de desempenho (1.2.0). Quem joga não quer uma app pesada ao lado do CS2: o tempo até à janela, a memória e o CPU em
// repouso (com a janela aberta e escondida na bandeja) têm uma referência em docs/perf-budget.json, a mediana de 3 arranques da
// build Release com o demo.
//  - "--orcamento [exe] [--guardar]": mede outra vez (3 arranques; sem exe, publica a Release sem pedir admin em publish/orcamento/exe)
//    e compara com a referência; --guardar escreve os números novos na referência. Precisa da build de desenvolvimento (o demo e o
//    modo de medida não fazem parte do código público). A medida fica em publish/orcamento/ultima.json.
//  - Na suite: a regra da folga, a referência, a última medida local (se houver), a procura do CS2 do relógio de 1 s, o que a janela
//    deixa de fazer na bandeja e a lista do Idle que só faz as linhas à vista.
// A folga: o CPU é o tempo de processador do próprio processo (pouco muda com a máquina ocupada); o tempo até à janela é relógio de
// parede e muda muito com outras coisas a correr, por isso a folga cresce com a carga da máquina medida no arranque.
static class OrcamentoDesempenhoTests
{
    /// <summary>Uma medida (mediana dos arranques) ou a referência.</summary>
    public sealed record Medida(double JanelaMs, double MemJanelaMb, double MemBandejaMb, double CpuJanela, double CpuBandeja, double CargaPct);

    /// <summary>O que passa da referência, já com a folga: vazio quando cabe.</summary>
    public static List<string> Fora(Medida r, Medida m)
    {
        var fora = new List<string>();
        // o arranque: 1,5x com a máquina calma, 2,5x com ela ocupada (mais de metade do processador em uso), mais 300 ms
        var janela = r.JanelaMs * (m.CargaPct >= 50 ? 2.5 : 1.5) + 300;
        if (m.JanelaMs > janela) fora.Add($"janela {m.JanelaMs:0} ms > {janela:0} ms (carga {m.CargaPct:0} %)");
        // a memória: 20 % e 15 MB
        double Mem(double v) => v * 1.2 + 15;
        if (m.MemJanelaMb > Mem(r.MemJanelaMb)) fora.Add($"memória com a janela {m.MemJanelaMb:0} MB > {Mem(r.MemJanelaMb):0} MB");
        if (m.MemBandejaMb > Mem(r.MemBandejaMb)) fora.Add($"memória na bandeja {m.MemBandejaMb:0} MB > {Mem(r.MemBandejaMb):0} MB");
        // o CPU em repouso: o dobro, e nunca menos de 150 ms por minuto a mais (uma referência quase a zero não falha por ruído)
        double Cpu(double v) => Math.Max(v * 2, v + 150);
        if (m.CpuJanela > Cpu(r.CpuJanela)) fora.Add($"CPU com a janela {m.CpuJanela:0} ms/min > {Cpu(r.CpuJanela):0}");
        if (m.CpuBandeja > Cpu(r.CpuBandeja)) fora.Add($"CPU na bandeja {m.CpuBandeja:0} ms/min > {Cpu(r.CpuBandeja):0}");
        return fora;
    }

    static string Ref() => Path.Combine(SecurityTests.Repo(), "docs", "perf-budget.json");
    static string Ultima() => Path.Combine(SecurityTests.Repo(), "publish", "orcamento", "ultima.json");

    static Medida Ler(JsonNode n) => n == null ? null : new(
        (double)n["window_ms"], (double)n["window_memory_mb"], (double)n["tray_memory_mb"],
        (double)n["window_cpu_ms_per_min"], (double)n["tray_cpu_ms_per_min"], (double?)n["machine_load_pct"] ?? 0);

    public static void Run(Action<string, bool, string> check)
    {
        Regra(check);
        Referencia(check);
        RelogioDeUmSegundo(check);
        Bandeja(check);
        IdleSoAVista(check);
        AjudanteSegueASteam(check);
    }

    /// <summary>Each Steam helper asks every 2 s whether Steam runs: by the handle of the Steam it found, not a listing each time.</summary>
    static void AjudanteSegueASteam(Action<string, bool, string> check)
    {
        // a process that keeps running (this one) and one that has already ended
        using var me = Process.GetCurrentProcess();
        using var ended = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true });
        ended.WaitForExit();
        Microsoft.Win32.SafeHandles.SafeProcessHandle H(Process p) => new(p.Handle, ownsHandle: false);

        var finds = 0;
        using (var alive = new ProcessAlive(() => { finds++; return (true, new() { H(me) }); }))
        {
            var answers = Enumerable.Range(0, 5).Select(_ => alive.Now()).ToList();
            check("Ajudante: com a Steam a correr, cinco perguntas, uma só procura (o resto pelo processo guardado)", answers.All(x => x) && finds == 1 && alive.Looks == 1, $"procuras {finds}");
        }

        // the Steam it held ended: it looks again, and the answer is that look's (Steam restarted, or closed)
        var round = 0;
        using (var gone = new ProcessAlive(() => ++round == 1 ? (true, new() { H(ended) }) : (false, new())))
        {
            var first = gone.Now();
            var second = gone.Now();
            var third = gone.Now();
            check("Ajudante: a Steam que fechou faz procurar outra vez, e sem nenhuma a resposta é não (sempre a procurar até voltar)",
                first && !second && !third && round == 3, $"{first} {second} {third} procuras {round}");
        }

        // found but not opened (no rights): yes now, and the next question looks again
        var looked = 0;
        using (var noHandle = new ProcessAlive(() => { looked++; return (true, new()); }))
        {
            var ok = noHandle.Now() && noHandle.Now();
            check("Ajudante: uma Steam que não se deixou abrir conta como aberta e volta a ser procurada", ok && looked == 2, $"procuras {looked}");
        }

        // the real one: this process, by name, held after the first look
        using (var real = new ProcessAlive(me.ProcessName))
        {
            var ok = real.Now() && real.Now() && real.Now();
            check("Ajudante: pelo nome, este processo, uma procura e depois o processo guardado", ok && real.Looks == 1, $"procuras {real.Looks}");
        }
        using (var none = new ProcessAlive("nao-existe-de-certeza-123"))
            check("Ajudante: um nome que não corre diz que não", !none.Now() && !none.Now() && none.Looks == 2, "");

        // Idle's page asks Steam open, CS2 open and the account in use on each letter of the search: one look for the three
        var l0 = SessionProcesses.Looks;
        bool s1, c1; string a1;
        using (SessionProcesses.Reuse()) { s1 = Steam.IsRunning; c1 = Steam.Cs2Running; a1 = Steam.InUseSteamId(); }
        var inside = SessionProcesses.Looks - l0;
        var s2 = Steam.IsRunning; var c2 = Steam.Cs2Running; var a2 = Steam.InUseSteamId();
        check("Idle: Steam, CS2 e a conta em uso numa só vista dos processos, com as mesmas respostas de fora",
            inside == 1 && s1 == s2 && c1 == c2 && a1 == a2, $"vistas {inside}");
        var idlePage = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Idle.cs")).Replace("\r\n", "\n");
        check("Idle: a página lê o estado da Steam dentro do Reuse (a pesquisa e os filtros desenham a cada letra)",
            Regex.IsMatch(idlePage, @"IdleNow ReadIdleNow\(\)\n    \{\n        if \(_idleDemo != null\) return _idleDemo;\n(        //.*\n)*        using \(SessionProcesses\.Reuse\(\)\) return new IdleNow\(Steam\.IsRunning, Steam\.Cs2Running, AchAccountNow\(\),"), "");

        var helper = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Steam", "Local", "SteamHelper.cs")).Replace("\r\n", "\n");
        check("Ajudante: o jogo e a biblioteca perguntam pela Steam pelo processo guardado (nunca Steam.IsRunning a cada 2 s)",
            !helper.Contains("Steam.IsRunning") && Regex.Matches(helper, @"readonly ProcessAlive _steam = new\(Steam\.ProcessName\);").Count == 2
            && Regex.Matches(helper, @"if \(!_steam\.Now\(\)\) return ""Steam was closed\."";").Count == 2
            && Regex.Matches(helper, @"public void Dispose\(\) \{ _c\.Dispose\(\); _steam\.Dispose\(\); \}").Count == 2, "");
    }

    static void Regra(Action<string, bool, string> check)
    {
        var r = new Medida(1500, 180, 170, 100, 40, 20);
        check("Orçamento: a própria referência cabe", Fora(r, r).Count == 0, "");
        check("Orçamento: o arranque 2x mais lento com a máquina calma passa do orçamento", Fora(r, r with { JanelaMs = 3000 }).Count == 1, "");
        check("Orçamento: o mesmo arranque com a máquina ocupada (80 %) cabe", Fora(r, r with { JanelaMs = 3000, CargaPct = 80 }).Count == 0, "");
        check("Orçamento: 4x mais lento nem com a máquina ocupada", Fora(r, r with { JanelaMs = 6000, CargaPct = 95 }).Count == 1, "");
        check("Orçamento: memória 50 % acima passa do orçamento (janela e bandeja)", Fora(r, r with { MemJanelaMb = 270, MemBandejaMb = 255 }).Count == 2, "");
        check("Orçamento: CPU quase a zero aguenta ruído (20 para 160 ms/min) e não o triplo de uma referência alta",
            Fora(r with { CpuBandeja = 20 }, r with { CpuBandeja = 160 }).Count == 0 && Fora(r, r with { CpuJanela = 300 }).Count == 1, "");
    }

    static void Referencia(Action<string, bool, string> check)
    {
        JsonNode j = null;
        try { j = JsonNode.Parse(File.ReadAllText(Ref())); } catch { }
        var r = j == null ? null : Ler(j);
        check("Orçamento: docs/perf-budget.json tem a referência (tempo até à janela, memória e CPU, com a janela e na bandeja)",
            r is { JanelaMs: > 0, MemJanelaMb: > 0, MemBandejaMb: > 0, CpuJanela: >= 0, CpuBandeja: >= 0 } && j["runs"]?.GetValue<int>() >= 3, "");
        var antes = j?["before"] is JsonNode b ? Ler(b) : null;
        check("Orçamento: a referência guarda o antes, e o CPU em repouso desceu", antes != null && r != null && r.CpuJanela < antes.CpuJanela && r.CpuBandeja < antes.CpuBandeja,
            antes == null || r == null ? "" : $"janela {antes.CpuJanela} para {r.CpuJanela}, bandeja {antes.CpuBandeja} para {r.CpuBandeja} ms/min");
        // a última medida deste PC (fora do git): compara se existir
        if (r != null && File.Exists(Ultima()))
        {
            var m = Ler(JsonNode.Parse(File.ReadAllText(Ultima())));
            var fora = Fora(r, m);
            check("Orçamento: a última medida (publish/orcamento/ultima.json) cabe na referência", fora.Count == 0, string.Join("; ", fora));
        }
    }

    // ---------------- o relógio de 1 s não procura o CS2 sem razão

    static void RelogioDeUmSegundo(Action<string, bool, string> check)
    {
        var looks = 0;
        bool Cs2() { looks++; return true; }
        var no = new[]
        {
            MainWindow.PhoneInMatch(Parts.All, false, false, false, 0, Cs2, true),   // sem adb
            MainWindow.PhoneInMatch(Parts.All, false, false, true, 1, Cs2, true),    // segundo ímpar
            MainWindow.PhoneInMatch(Parts.All, true, false, true, 0, Cs2, true),     // demo
            MainWindow.PhoneInMatch(Parts.All, false, false, true, 0, Cs2, false),   // telemóvel não visto
        };
        check("Orçamento: o relógio de 1 s só procura o cs2.exe quando o resto já diz que sim", no.All(x => !x) && looks == 0, $"procuras {looks}");
        var yes = MainWindow.PhoneInMatch(Parts.All, false, false, true, 0, Cs2, true);
        var notRunning = MainWindow.PhoneInMatch(Parts.All, false, false, true, 0, () => false, true);
        check("Orçamento: com tudo a dizer que sim, procura uma vez e a resposta é a mesma de antes",
            yes && looks == 1 && !notRunning && yes == MainWindow.PhoneInMatch(Parts.All, false, false, true, 0, true, true), "");
        var main = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml.cs")).Replace("\r\n", "\n");
        check("Orçamento: o relógio de 1 s passa a procura, não a resposta", main.Contains("DateTime.Now.Second, () => Steam.Cs2Running, _phone?.Ready == true)"), "");

        // ---------------- uma vista dos processos por momento do tique de 5 s
        var me = Process.GetCurrentProcess().ProcessName;
        var outside = SessionProcesses.Any(me) && !SessionProcesses.Any("nao-existe-de-certeza-123");
        var before = SessionProcesses.Looks;
        bool a, b, c, d;
        using (SessionProcesses.Reuse())
        {
            a = SessionProcesses.Any(me);
            b = SessionProcesses.Any(me.ToUpperInvariant());   // como o Windows, sem olhar a maiúsculas
            c = SessionProcesses.Any("nao-existe-de-certeza-123");
            d = Cs2Launch.Running == SessionProcesses.Any(Cs2Launch.ProcessName);
            _ = Streaming.AppOpenNow();
        }
        var inside = SessionProcesses.Looks - before;
        check("Processos: dentro do Reuse, cinco perguntas, uma só vista e as mesmas respostas de fora", outside && a && b && !c && d && inside == 1, $"vistas {inside}");
        before = SessionProcesses.Looks;
        SessionProcesses.Any(me); SessionProcesses.Any(me);
        check("Processos: fora do Reuse cada pergunta olha outra vez (nada fica guardado)", SessionProcesses.Looks - before == 2, "");
        before = SessionProcesses.Looks;
        using (SessionProcesses.Reuse())
        {
            SessionProcesses.Any(me);
            Thread.Sleep(SessionProcesses.ReuseMs + 100);
            SessionProcesses.Any(me);
        }
        check("Processos: uma vista partilhada com mais de 250 ms já não conta (olha outra vez)", SessionProcesses.Looks - before == 2, "");
        var other = 0;
        using (SessionProcesses.Reuse())
        {
            SessionProcesses.Any(me);
            var t = new Thread(() => { var l0 = SessionProcesses.Looks; SessionProcesses.Any(me); other = SessionProcesses.Looks - l0; });
            t.Start(); t.Join();
        }
        check("Processos: outra thread não usa a vista da janela", other == 1, "");
        var tick = Regex.Match(main, @"async Task OnTick\(\)\n    \{\n([\s\S]*?)\n    \}\n").Groups[1].Value;
        check("Processos: o tique de 5 s pergunta dentro do Reuse, antes e depois da espera da sincronização, e nunca o atravessa",
            Regex.IsMatch(tick, @"using \(SessionProcesses\.Reuse\(\)\)\s*\{[^}]*WatchSteamLog\(\);[^}]*sync = SyncNow\(\);[^}]*\}\s*await sync;\s*using var look = SessionProcesses\.Reuse\(\);")
            && Regex.Matches(tick, "await ").Count == 1, "");
    }

    // ---------------- na bandeja

    static void Bandeja(Action<string, bool, string> check)
    {
        var src = Path.Combine(SecurityTests.Repo(), "src");
        var main = File.ReadAllText(Path.Combine(src, "MainWindow.xaml.cs")).Replace("\r\n", "\n");
        var tray = File.ReadAllText(Path.Combine(src, "Views", "MainWindow.Tray.cs")).Replace("\r\n", "\n");
        check("Bandeja: as contagens dos cooldowns só se refazem com a janela à vista (o fim conta sempre)",
            Regex.IsMatch(main, @"if \(IsVisible\) a\.TickCooldown\(\);") && main.Contains("if (a.Meta.CooldownUntil <= AppClock.Now)"), "");
        check("Bandeja: o \"há x min\" dos servidores só se refaz com a janela à vista",
            main.Contains("if (IsVisible) foreach (var srv in _servers.Where(x => x.IsLast)) srv.Raise(nameof(ServerItem.LastText));"), "");
        check("Bandeja: ao voltar, os textos ficam em dia logo", tray.Contains("void WindowBack()") && main.Contains("IsVisibleChanged += (_, _) => { if (IsVisible) WindowBack(); else WindowAway(); };"), "");
        check("Bandeja: a memória que a janela usava sai da RAM ao fim de uns segundos na bandeja (uma vez por ida)",
            tray.Contains("SetProcessWorkingSetSize") && Regex.IsMatch(tray, @"void WindowAway\(\)[\s\S]{0,900}await Task\.Delay\(TimeSpan\.FromSeconds\(TrimAfterSeconds\)\)[\s\S]{0,300}if \(IsVisible"), "");
        check("Bandeja: os relógios das páginas param quando a página sai de vista (Idle, limpeza, Phone setup)",
            File.ReadAllText(Path.Combine(src, "Views", "MainWindow.Idle.cs")).Contains("var want = PageIdle.IsVisible && ")
            && File.ReadAllText(Path.Combine(src, "Views", "MainWindow.Cleanup.cs")).Contains("var want = PageCleanup.IsVisible && ")
            && File.ReadAllText(Path.Combine(src, "Views", "MainWindow.Phone.cs")).Contains("SetupPane.IsVisibleChanged += (_, _) => _setupTimer.IsEnabled = SetupPane.IsVisible;"), "");
    }

    // ---------------- Idle: só as linhas à vista

    static void IdleSoAVista(Action<string, bool, string> check)
    {
        const double H = MainWindow.IdleRowHeight;
        const int B = MainWindow.IdleRowBlock;
        var top = MainWindow.IdleRowWindow(0, 800, 1000);
        check("Idle: no topo, com 1 000 jogos, fazem-se as linhas de um ecrã e meio bloco a mais", top.First == 0 && top.Last >= 800 / H && top.Last <= 800 / H + 2 * B, $"{top}");
        var mid = MainWindow.IdleRowWindow(20000, 20800, 1000);
        check("Idle: a meio, as linhas à volta da vista (a vista inteira lá dentro)",
            mid.First <= 20000 / H && mid.Last >= 20800 / H && mid.Last - mid.First <= 800 / H + 3 * B && mid.First % B == 0, $"{mid}");
        var end = MainWindow.IdleRowWindow(39500, 40300, 1000);
        check("Idle: no fim, até à última linha e nunca depois", end.Last == 1000 && end.First < 39500 / H, $"{end}");
        var few = MainWindow.IdleRowWindow(0, 800, 7);
        check("Idle: poucos jogos, todos", few == (0, 7), $"{few}");
        check("Idle: nada para mostrar, nada feito", MainWindow.IdleRowWindow(0, 800, 0) == (0, 0), "");
        var above = MainWindow.IdleRowWindow(-600, -100, 300);   // a lista ainda abaixo da vista (Running now comprido)
        check("Idle: com a lista abaixo da vista, só o primeiro bloco", above.First == 0 && above.Last <= B, $"{above}");
        var small = MainWindow.IdleRowWindow(400, 420, 1000);
        var small2 = MainWindow.IdleRowWindow(400 + H, 420 + H, 1000);
        check("Idle: descer uma linha não muda as linhas feitas (só de bloco em bloco)", small == small2, $"{small} {small2}");

        var idle = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Idle.cs")).Replace("\r\n", "\n");
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        var row = Regex.Match(xaml, @"<ItemsControl x:Name=""IdleList""[^>]*>[\s\S]*?<Border Style=""\{StaticResource IdleRowBox\}"" Height=""(\d+)""");
        check("Idle: a altura usada nas contas é a da linha do desenho (40)", row.Success && row.Groups[1].Value == H.ToString(), row.Groups[1].Value);
        check("Idle: a lista continua no scroll da página, sem painel nem scroll próprios (o desenho de hoje)",
            Regex.IsMatch(xaml, @"<ScrollViewer x:Name=""IdleScroll""[\s\S]*?<ItemsControl x:Name=""IdleList""[^>]*>\s*<ItemsControl.ItemTemplate>") && !Regex.IsMatch(xaml, @"x:Name=""IdleList""[^>]*(MaxHeight|VirtualizingPanel)"), "");
        check("Idle: as linhas acima e abaixo são espaço da mesma altura, e a lista segue o scroll da página",
            idle.Contains("IdleList.Padding = new Thickness(0, first * IdleRowHeight, 0, (n - last) * IdleRowHeight);")
            && idle.Contains("IdleScroll.ScrollChanged += (_, e) => { if (e.OriginalSource == IdleScroll) IdleRowsFit(); };")
            && idle.Contains("IdleScroll.TransformToDescendant(IdleList)"), "");
        check("Idle: ao descer, as linhas que ficam não se refazem (só entram e saem as das pontas)",
            idle.Contains("_idleLibShown.RemoveAt(0);") && idle.Contains("_idleLibShown.Insert(0, _idleLib[--_idleFirst]);"), "");
    }

    // ---------------- a medida (fora da suite)

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    static (long Idle, long Busy) Sys() { GetSystemTimes(out var i, out var k, out var u); return (i, k + u - i); }

    static double Median(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }

    /// <summary>"--orcamento [exe] [--guardar]": 3 arranques, a mediana, a comparação. 0 quando cabe.</summary>
    public static int Medir(string[] args)
    {
        var repo = SecurityTests.Repo();
        var dir = Path.Combine(repo, "publish", "orcamento");
        Directory.CreateDirectory(dir);
        var exe = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (exe == null)
        {
            // a Release, como sai, mas com o manifesto da build de testes (sem pedir admin): o demo não mexe na rede
            exe = Path.Combine(dir, "exe", "Pickroute.exe");
            // in folders of its own: a publish on top of a normal Release build keeps that build's admin manifest
            var pub = Process.Start(new ProcessStartInfo("dotnet", $"publish \"{Path.Combine(repo, "src", "ServerRouteTool.csproj")}\" -c Release -p:ApplicationManifest=app.debug.manifest "
                + $"\"-p:IntermediateOutputPath=obj\\orcamento\\\\\" \"-p:OutputPath=bin\\orcamento\\\\\" -o \"{Path.GetDirectoryName(exe)}\"")
            { RedirectStandardOutput = true, UseShellExecute = false });
            pub.StandardOutput.ReadToEnd();
            pub.WaitForExit();
            if (pub.ExitCode != 0) { Console.WriteLine("FALHA a publicar a Release"); return 1; }
        }
        var runs = new List<JsonNode>();
        var loads = new List<double>();
        for (int i = 1, lost = 0; i <= 3; i++)
        {
            // a janela de instalação (Install Pickroute) não tem o trinco: só as cópias abertas contam
            for (var waited = 0; AppIds.ProcessNames(AppIds.Name).SelectMany(Process.GetProcessesByName).Any(p => !p.MainWindowTitle.StartsWith("Install ", StringComparison.Ordinal)); waited += 10)
            {
                if (waited >= 900) { Console.WriteLine("FALHA: outra cópia da app aberta há 15 min (só pode haver uma)"); return 1; }
                Thread.Sleep(10_000);
            }
            var file = Path.Combine(dir, $"arranque-{i}.json");
            if (File.Exists(file)) File.Delete(file);
            var s0 = Sys();
            // never through the shell: an exe that asks for admin fails here instead of showing UAC on the screen
            Process started;
            try { started = Process.Start(new ProcessStartInfo(exe, $"--demo --orcamento \"{file}\"") { UseShellExecute = false }); }
            catch (System.ComponentModel.Win32Exception ex) { Console.WriteLine($"FALHA: não abre sem admin ({ex.Message}). Publique com o manifesto da build de testes."); return 1; }
            using var p = started;
            var s1 = (Idle: 0L, Busy: 0L);
            // a carga da máquina enquanto a janela abre (os primeiros 4 s)
            Thread.Sleep(4000);
            s1 = Sys();
            if (!p.WaitForExit(240_000)) { p.Kill(); Console.WriteLine($"FALHA: o arranque {i} não acabou em 4 min"); return 1; }
            if (!File.Exists(file) && p.ExitTime - p.StartTime < TimeSpan.FromSeconds(10) && ++lost <= 3)
            {
                // outra cópia abriu entre a espera e este arranque: este só a chamou e saiu (o trinco único); outra vez
                Console.WriteLine($"arranque {i}: outra cópia tinha o trinco, outra vez");
                i--;
                continue;
            }
            if (!File.Exists(file)) { Console.WriteLine("FALHA: sem medida. Esta build não tem o modo de medida (só a de desenvolvimento o tem)."); return 1; }
            var n = JsonNode.Parse(File.ReadAllText(file));
            var all = (s1.Busy - s0.Busy) + (s1.Idle - s0.Idle);
            var load = all > 0 ? Math.Round((s1.Busy - s0.Busy) * 100.0 / all, 1) : 0;
            loads.Add(load);
            runs.Add(n);
            Console.WriteLine($"arranque {i}: janela {n["janela_ms"]} ms, carga {load} %, CPU janela {n["cpu_janela"]?["cpu_ms_por_min"]} e bandeja {n["cpu_bandeja"]?["cpu_ms_por_min"]} ms/min, " +
                $"memória {n["mem_janela"]?["tm_mb"]} e {n["mem_bandeja"]?["tm_mb"]} MB");
        }
        double M(Func<JsonNode, JsonNode> f) => Median(runs.Select(r => (double?)f(r) ?? 0));
        // a memória é a do Gestor de Tarefas (o conjunto de trabalho privado); a reservada (private bytes) fica ao lado, para ler
        var m = new Medida(M(r => r["janela_ms"]), M(r => r["mem_janela"]?["tm_mb"]), M(r => r["mem_bandeja"]?["tm_mb"]),
            M(r => r["cpu_janela"]?["cpu_ms_por_min"]), M(r => r["cpu_bandeja"]?["cpu_ms_por_min"]), Median(loads));
        var o = new JsonObject
        {
            ["measured"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["runs"] = runs.Count, ["cores"] = Environment.ProcessorCount,
            ["window_ms"] = m.JanelaMs, ["ready_ms"] = M(r => r["pronto_ms"]), ["window_memory_mb"] = m.MemJanelaMb, ["tray_memory_mb"] = m.MemBandejaMb,
            ["window_private_bytes_mb"] = M(r => r["mem_janela"]?["priv_mb"]), ["tray_private_bytes_mb"] = M(r => r["mem_bandeja"]?["priv_mb"]),
            ["window_working_set_mb"] = M(r => r["mem_janela"]?["ws_mb"]), ["tray_working_set_mb"] = M(r => r["mem_bandeja"]?["ws_mb"]),
            ["window_cpu_ms_per_min"] = m.CpuJanela, ["tray_cpu_ms_per_min"] = m.CpuBandeja, ["machine_load_pct"] = m.CargaPct,
        };
        File.WriteAllText(Ultima(), o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"mediana: janela {m.JanelaMs} ms (carga {m.CargaPct} %), memória {m.MemJanelaMb} / {m.MemBandejaMb} MB, CPU {m.CpuJanela} / {m.CpuBandeja} ms/min");
        if (args.Contains("--guardar-antes"))
        {
            // a medida de uma build mais velha: fica como o "antes" da referência
            var cur = File.Exists(Ref()) ? JsonNode.Parse(File.ReadAllText(Ref())).AsObject() : new JsonObject();
            cur["before"] = o;
            File.WriteAllText(Ref(), cur.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            Console.WriteLine("o antes guardado em docs/perf-budget.json");
            return 0;
        }
        if (args.Contains("--guardar"))
        {
            var old = File.Exists(Ref()) ? JsonNode.Parse(File.ReadAllText(Ref())) : null;
            var keep = new JsonObject { ["about"] = old?["about"]?.DeepClone() };
            foreach (var kv in o) keep[kv.Key] = kv.Value?.DeepClone();
            if (old?["before"] is JsonNode b) keep["before"] = b.DeepClone();
            File.WriteAllText(Ref(), keep.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            Console.WriteLine("referência guardada em docs/perf-budget.json");
            return 0;
        }
        var r = File.Exists(Ref()) ? Ler(JsonNode.Parse(File.ReadAllText(Ref()))) : null;
        if (r == null) { Console.WriteLine("FALHA: sem docs/perf-budget.json"); return 1; }
        var fora = Fora(r, m);
        Console.WriteLine(fora.Count == 0 ? "OK   dentro do orçamento" : "FALHA " + string.Join("; ", fora));
        return fora.Count == 0 ? 0 : 1;
    }
}
