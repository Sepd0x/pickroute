#nullable enable
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using SRT;
using SRT.Core;

// O que o teste num Windows limpo (tools/sandbox) encontrou, um teste por correção:
// - as secções das Settings mudam também quando o botão é escolhido por UI Automation (Select), não só com o clique;
// - a procura de atualizações não corre nada na thread da janela: o pedido, a resposta e o JSON vão para fora dela.
static class PcLimpoTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { Sections(check); Names(check); Avatar(check); OffTheWindow(check); }
            catch (Exception ex) { error = ex.GetBaseException(); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("PC limpo: os cenários com a thread da janela correram até ao fim", error == null, error?.ToString() ?? "");

        var settings = Src("Views", "MainWindow.Settings.cs");
        check("PC limpo: a página Settings liga as secções ao Checked, uma vez", settings.Contains("if (!_sectionFollows) { _sectionFollows = true; FollowChecked(SetNav, () => _section, ShowSection); }"), "");
        // ShowSection põe a secção nova antes de marcar os botões: o Checked que isso levanta vê-a já aberta e não volta a chamar
        var show = settings[settings.IndexOf("void ShowSection(string name)", StringComparison.Ordinal)..];
        check("PC limpo: ShowSection guarda a secção antes de marcar os botões",
            show.IndexOf("_section = name;", StringComparison.Ordinal) is var a && a > 0 && a < show.IndexOf("r.IsChecked = r.Tag as string == name;", StringComparison.Ordinal), "");
        BackgroundSave(check);
        var upd = Src("Views", "MainWindow.Update.cs");
        var after = upd[upd.IndexOf("if (!TakeCheck(_s, test, res, DateTime.Now))", StringComparison.Ordinal)..];
        after = after[..after.IndexOf("finally", StringComparison.Ordinal)];
        check("PC limpo: depois da procura as definições gravam-se fora da thread da janela (o flush levou 4 s num disco ocupado)",
            after.Contains("Store.SaveInBackground(Paths.File(AppIds.Files.Settings), _s)") && !after.Contains("SaveSettings();"), "");
        var tick = upd[upd.IndexOf("void OpenSignalTick()", StringComparison.Ordinal)..];
        check("PC limpo: o sinal de app aberta também sai da thread da janela", tick.Contains("return Task.Run(() => Updater.SignalOpen(worker, test, handler));"), "");   // o envio passou para MainWindow.OpenSignal
        // O ui-smoke viu o mesmo aviso de 6 s na procura dos IPs públicos depois de a procura de atualizações sair da janela
        var prot = Src("Views", "MainWindow.Protection.cs");
        var ips = prot[prot.IndexOf("async Task RefreshPublicIpsCore()", StringComparison.Ordinal)..];
        ips = ips[..ips.IndexOf("try { e = await tE; }", StringComparison.Ordinal)];
        check("PC limpo: os IPs públicos procuram-se fora da thread da janela",
            ips.Contains("var tE = Task.Run(() => Net.EgressPublicIp(candidate));") && ips.Contains("var tH = Task.Run(() => Net.HomePublicIp(homeIf));"), "");
    }

    // ---------------- Gravar em segundo plano: o que se grava é o de agora, e uma cópia mais velha nunca passa por cima de uma nova
    sealed class Box { public int V { get; set; } public List<int> L { get; set; } = new(); }

    static void BackgroundSave(Action<string, bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-pclimpo-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "settings.json");
        var box = new Box { V = 1 };
        var t = Store.SaveInBackground(file, box);
        box.V = 2; box.L.Add(9);   // muda logo a seguir, na thread de quem gravou: a cópia que vai para o disco é a de antes
        t.Wait();
        var got = Store.Peek<Box>(file);
        check("PC limpo: gravar em segundo plano grava o que havia na altura", got?.V == 1 && got.L.Count == 0, $"{got?.V}");
        // Uma gravação mais nova que chega primeiro ganha: a mais velha, em segundo plano, não a desfaz
        // Com a porta das gravações fechada por esta thread (o lock entra outra vez na mesma thread): a escrita em segundo plano fica
        // à espera, e a gravação normal, mais nova, passa à frente
        var saveLock = typeof(Store).GetField("SaveLock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        Task slow;
        bool waiting;
        lock (saveLock)
        {
            slow = Store.SaveInBackground(file, new Box { V = 10 });
            Thread.Sleep(150);
            waiting = !slow.IsCompleted;   // na thread de quem grava já teria acabado
            Store.Save(file, new Box { V = 11 });
        }
        slow.Wait();
        got = Store.Peek<Box>(file);
        check("PC limpo: a escrita não corre na thread de quem grava", waiting, "");
        check("PC limpo: uma gravação velha em segundo plano não passa por cima de uma mais nova", got?.V == 11, $"{got?.V}");
    }

    // ---------------- As secções das Settings por UI Automation
    static void Sections(Action<string, bool, string> check)
    {
        var nav = new StackPanel();
        foreach (var n in new[] { "General", "Updates", "Maintenance" }) nav.Children.Add(new RadioButton { Tag = n, GroupName = "sec", IsChecked = n == "General" });
        var current = "General";
        var shown = new List<string>();
        // Como o ShowSection da janela: guarda a secção, depois marca os botões
        void Show(string name)
        {
            shown.Add(name);
            current = name;
            foreach (var r in nav.Children.OfType<RadioButton>()) r.IsChecked = r.Tag as string == name;
        }
        MainWindow.FollowChecked(nav, () => current, Show);
        var maintenance = (RadioButton)nav.Children[2];
        // O que o Voice Access, um leitor de ecrã ou o ui-smoke fazem: Select no botão, sem Click
        ((ISelectionItemProvider)new RadioButtonAutomationPeer(maintenance)).Select();
        check("PC limpo: Select por UI Automation abre a secção (antes ficava marcada sobre a General)", current == "Maintenance" && shown.SequenceEqual(new[] { "Maintenance" }), string.Join(",", shown));
        // A própria janela a mudar de secção (Find a setting, um link): marca o botão e o Checked não a chama outra vez
        shown.Clear();
        Show("Updates");
        check("PC limpo: a secção aberta pela janela não se abre duas vezes", shown.SequenceEqual(new[] { "Updates" }) && ((RadioButton)nav.Children[1]).IsChecked == true, string.Join(",", shown));
        // Um botão marcado por código para a secção que já está aberta não chama nada
        shown.Clear();
        current = "General";
        ((RadioButton)nav.Children[0]).IsChecked = true;
        check("PC limpo: marcar o botão da secção já aberta não a abre outra vez", shown.Count == 0, string.Join(",", shown));
    }

    // ---------------- Nomes para o Narrador: as caixas e os botões com linhas por conteúdo (o ui-smoke via-os sem nome)
    static void Names(Action<string, bool, string> check)
    {
        var name = new TextBlock { Text = "Share the map" };
        var sw = new CheckBox { Content = new StackPanel { Children = { name, new TextBlock { Text = "Everyone who sees your profile sees it." } } } };
        IconNames.Name(sw);
        var first = System.Windows.Automation.AutomationProperties.GetName(sw);
        name.Text = "Partilhar o mapa";   // a tradução muda a linha depois
        check("PC limpo: uma caixa com linhas tem o nome da primeira, e segue a tradução",
            first == "Share the map" && System.Windows.Automation.AutomationProperties.GetName(sw) == "Partilhar o mapa", first);
        // A ligação a uma página nas Settings: o ícone à direita vem primeiro no painel e não conta
        var link = new Button { Content = new DockPanel { Children = { new TextBlock { Text = ((char)0xE8A7).ToString() },
            new StackPanel { Children = { new TextBlock { Text = "Connection" }, new TextBlock { Text = "Protection · Mobile data · Change IP" } } } } } };
        IconNames.Name(link);
        check("PC limpo: um botão com ícone e linhas tem o nome da primeira linha, não o do ícone", System.Windows.Automation.AutomationProperties.GetName(link) == "Connection",
            System.Windows.Automation.AutomationProperties.GetName(link));
        var named = new CheckBox { Content = new StackPanel { Children = { new TextBlock { Text = "Linha" } } } };
        System.Windows.Automation.AutomationProperties.SetName(named, "Nome do XAML");
        var empty = new CheckBox { Content = new StackPanel() };
        IconNames.Name(named); IconNames.Name(empty);
        check("PC limpo: um nome posto no XAML fica, e um painel sem linhas não ganha nome",
            System.Windows.Automation.AutomationProperties.GetName(named) == "Nome do XAML" && System.Windows.Automation.AutomationProperties.GetName(empty) == "", "");
        var xaml = Src("MainWindow.xaml");
        var ids = new[] { "DcMapBox", "DcScoreBox", "DcServerBox", "DcTimeBox", "GameStateBox", "LockCs2Conn", "ProjectNewsBox" };
        check("PC limpo: as 7 caixas que o ui-smoke via sem nome têm linhas por conteúdo (o nome vem daí)",
            ids.All(id => System.Text.RegularExpressions.Regex.IsMatch(xaml, "<CheckBox x:Name=\"" + id + "\"[^>]*>\\s*<StackPanel>\\s*<TextBlock Text=\"[^\"]+\"")), "");
        var known = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tools", "ui-smoke-known.txt"));
        check("PC limpo: a lista do ui-smoke já não as tem como sem nome, nem o texto cortado das Settings nem o binding Avatar",
            !ids.Any(id => known.Contains("name|main|CheckBox|" + id + "\t")) && !known.Contains("name|Settings|Button|-") && !known.Contains("Protection · Mobile data · Change IP")
            && !known.Contains("binding|Cannot find governing"), "");
        // As legendas da lista de páginas nas Settings partem a linha em vez de cortar (o polaco e o russo são mais compridos)
        check("PC limpo: as legendas das páginas nas Settings partem a linha, não cortam",
            xaml.Contains("Text=\"Protection · Mobile data · Change IP\" FontSize=\"11.5\" Foreground=\"{StaticResource Muted}\" TextWrapping=\"Wrap\"/>")
            && System.Text.RegularExpressions.Regex.Matches(xaml, "FontSize=\"11.5\" Foreground=\"\\{StaticResource Muted\\}\" TextWrapping=\"Wrap\"/></StackPanel>").Count == 4
            && !xaml.Contains("FontSize=\"11.5\" Foreground=\"{StaticResource Muted}\" TextTrimming=\"CharacterEllipsis\"/></StackPanel>"), "");
    }

    // ---------------- A foto da conta: o pincel ligado na própria Border (antes, dentro dela, perdia a linha)
    static void Avatar(Action<string, bool, string> check)
    {
        var img = System.Windows.Media.Imaging.BitmapSource.Create(2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[16], 8);
        var b = new AvatarBrush().Convert(img, typeof(System.Windows.Media.Brush), null, System.Globalization.CultureInfo.InvariantCulture) as System.Windows.Media.ImageBrush;
        check("PC limpo: a foto da conta é um pincel que enche a borda, como antes", b != null && b.ImageSource == img && b.Stretch == System.Windows.Media.Stretch.UniformToFill, "");
        check("PC limpo: sem foto não há pincel", new AvatarBrush().Convert(null, typeof(System.Windows.Media.Brush), null, System.Globalization.CultureInfo.InvariantCulture) == null, "");
        var xaml = Src("MainWindow.xaml");
        check("PC limpo: nenhuma foto de conta fica num ImageBrush ligado dentro de Border.Background",
            !xaml.Contains("<ImageBrush ImageSource=\"{Binding") && System.Text.RegularExpressions.Regex.Matches(xaml, "Converter=\\{StaticResource AvatarBrush\\}").Count == 6, "");
    }

    // ---------------- A procura de atualizações fora da thread da janela
    sealed class SlowHandler(Action seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            seen();
            Thread.Sleep(1200);   // o que demorava no Windows: a procura do proxy, feita antes do primeiro await
            throw new HttpRequestException("sem servidor");
        }
    }

    static void OffTheWindow(Action<string, bool, string> check)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var ui = Environment.CurrentManagedThreadId;
        var now = DateTime.Now;

        // À mão: pergunta ao GitHub. A parte síncrona dele (ler e analisar 50 versões) demora 1,2 s
        int githubThread = 0, workerThread = 0;
        Task<Updater.Release> Github(bool test, CancellationToken ct)
        {
            githubThread = Environment.CurrentManagedThreadId;
            Thread.Sleep(1200);
            return Task.FromResult(Updater.FromTag("v98.0.0"));
        }
        var s = new Settings { CheckUpdates = true };
        var sw = Stopwatch.StartNew();
        var task = MainWindow.RunCheck(s, manual: true, now, "https://worker.invalid", github: Github);
        var started = sw.ElapsedMilliseconds;
        long answered = -1;
        dispatcher.BeginInvoke(() => answered = sw.ElapsedMilliseconds);
        Wait(dispatcher, task);
        check("PC limpo: a procura pelo GitHub não corre na thread da janela", githubThread != 0 && githubThread != ui, $"{githubThread} (janela {ui})");
        check("PC limpo: a janela responde enquanto a procura corre", started < 400 && answered >= 0 && answered < 600, $"chamada {started} ms, janela {answered} ms");
        check("PC limpo: a resposta e a data do GitHub chegam como antes", task.Result?.Release?.Version == "98.0.0" && s.LastGithubCheck == now, "");

        // Automática, com a contagem ligada e o GitHub perguntado há pouco: pergunta ao Worker, que não responde e cai no GitHub
        s = new Settings { CheckUpdates = true, CountUpdateCheck = true, LastGithubCheck = now.AddDays(-1) };
        using var handler = new SlowHandler(() => workerThread = Environment.CurrentManagedThreadId);
        githubThread = 0;
        sw.Restart();
        task = MainWindow.RunCheck(s, manual: false, now, "https://worker.invalid", handler, Github);
        started = sw.ElapsedMilliseconds;
        answered = -1;
        dispatcher.BeginInvoke(() => answered = sw.ElapsedMilliseconds);
        Wait(dispatcher, task);
        check("PC limpo: o pedido ao Worker não corre na thread da janela", workerThread != 0 && workerThread != ui && githubThread != ui, $"{workerThread}, {githubThread} (janela {ui})");
        check("PC limpo: a janela responde enquanto o Worker demora", started < 400 && answered >= 0 && answered < 600, $"chamada {started} ms, janela {answered} ms");
    }

    // Corre a fila da janela até a tarefa acabar (no máximo 20 s)
    static void Wait(Dispatcher dispatcher, Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        using var limit = new System.Threading.Timer(_ => frame.Continue = false, null, 20000, Timeout.Infinite);
        Dispatcher.PushFrame(frame);
    }
}
