#nullable enable
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;
using Step = SRT.Core.UpdateRetry.Step;

// Uma versão que a pessoa aceitou no Update e o Windows recusou: a app volta a perguntar mais tarde (UpdateRetry). A decisão é uma função
// pura: o estado guardado, o momento e o que o GitHub diz agora.
static class TentarMaisTardeTests
{
    static readonly DateTime Clique = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
    static readonly string Sha = new('a', 64);
    static readonly UpdateRetry.Kept Um = new("1.3.0", Sha, Clique, Clique, 1);
    static readonly Updater.Release Nova = new("1.3.0", "v1.3.0", "https://x/r", "https://x/e", "https://x/s", 1, "https://x/sig");

    /// <summary>A app aberta há 6 min, depois do clique, sem nada a decorrer.</summary>
    static UpdateRetry.Moment Agora(double horasDepois, bool sossegada = true) =>
        new(Clique.AddHours(horasDepois), "1.2.5", TimeSpan.FromMinutes(6), null, true, false, sossegada);

    public static void Run(Action<string, bool, string> check)
    {
        void D(string nome, UpdateRetry.Kept? k, UpdateRetry.Moment m, Step quer, string? sabida = null, Updater.Release? github = null) =>
            check("Tentar mais tarde: " + nome, UpdateRetry.Decide(k!, m, sabida!, github!) == quer, UpdateRetry.Decide(k!, m, sabida!, github!).ToString());

        // ---- Quando
        D("sem nada guardado, nada", null, Agora(1), Step.Forget);
        D("a app aberta outra vez, uns minutos depois do arranque, pergunta", Um, Agora(0.5), Step.Ask);
        D("nunca durante o arranque", Um, Agora(0.5) with { Open = TimeSpan.FromMinutes(4) }, Step.Wait);
        D("na mesma sessão do clique espera 12 h", Um, Agora(11.9) with { SinceTry = TimeSpan.FromHours(11.9) }, Step.Wait);
        D("e pergunta às 12 h", Um, Agora(12) with { SinceTry = TimeSpan.FromHours(12) }, Step.Ask);
        var dois = Um with { Last = Clique.AddHours(1), Tries = 2 };
        D("depois da segunda, abrir a app outra vez não pergunta antes das 12 h", dois, Agora(6), Step.Wait);
        D("e pergunta passadas 12 h", dois, Agora(13), Step.Ask);
        D("ao fim de 7 dias ainda pergunta", dois, Agora(7 * 24), Step.Ask);
        D("depois dos 7 dias desiste e di-lo", dois, Agora(7 * 24 + 0.1), Step.GiveUp);
        D("mas não por cima de um jogo", dois, Agora(7 * 24 + 0.1) with { GameOpen = true }, Step.Wait);
        D("nem durante o arranque", dois, Agora(7 * 24 + 0.1) with { Open = TimeSpan.FromMinutes(1) }, Step.Wait);
        D("se já há uma mais nova não há nada para dizer", dois, Agora(7 * 24 + 0.1), Step.Forget, sabida: "1.3.1");
        D("dois meses depois já não vale a pena dizer", dois, Agora(61 * 24), Step.Forget);
        D("com um jogo aberto não pergunta (o Windows mostraria um aviso por cima)", Um, Agora(1) with { GameOpen = true }, Step.Wait);
        D("com a procura de atualizações desligada não fala com o GitHub", Um, Agora(1) with { CheckUpdates = false }, Step.Wait);
        D("com a app ocupada pergunta na mesma (só não instala)", Um, Agora(1, sossegada: false), Step.Ask);

        // ---- O relógio errado: só pode acabar com as tentativas, nunca fazer mais
        D("relógio atrasado: o clique fica no futuro, esquece", Um, Agora(-24), Step.Forget);
        D("uns minutos de acerto do relógio não contam", Um, Agora(-0.1), Step.Ask);
        D("relógio adiantado anos, esquece", Um, Agora(24 * 3650), Step.Forget);
        D("relógio que salta 13 h na mesma sessão não faz perguntar mais cedo", dois, Agora(14) with { SinceTry = TimeSpan.FromMinutes(20) }, Step.Wait);
        D("a última tentativa no futuro, esquece", Um with { Last = Clique.AddDays(3), Tries = 2 }, Agora(1), Step.Forget);
        D("a última antes da primeira, esquece", Um with { Last = Clique.AddDays(-1), Tries = 2 }, Agora(1), Step.Forget);

        // ---- Que versão
        D("já instalada, esquece", Um, Agora(1) with { Current = "1.3.0" }, Step.Forget);
        D("uma mais velha do que esta nunca", Um with { Version = "1.2.4" }, Agora(1), Step.Forget);
        D("já se sabe de uma mais nova, esquece", Um, Agora(1), Step.Forget, sabida: "1.3.1");
        D("a sabida é a mesma, segue", Um, Agora(1), Step.Ask, sabida: "1.3.0");
        D("o GitHub ainda a tem como a última, segue", Um, Agora(1), Step.Ask, github: Nova);
        D("o GitHub já tem outra, esquece", Um, Agora(1), Step.Forget, github: Nova with { Version = "1.3.1" });
        D("foi retirada (a última é mais velha), esquece", Um, Agora(1), Step.Forget, github: Nova with { Version = "1.2.5" });
        D("ficou sem assinatura, esquece", Um, Agora(1), Step.Forget, github: Nova with { SigUrl = null });

        // ---- O Windows aceitou
        D("aceite e sem nada a decorrer, instala", Um, Agora(1) with { Accepted = true }, Step.Install);
        D("aceite com alguma coisa a decorrer, fica o botão", Um, Agora(1, sossegada: false) with { Accepted = true }, Step.KeepButton);
        D("aceite mas um jogo abriu entretanto, fica o botão", Um, Agora(1) with { Accepted = true, GameOpen = true }, Step.KeepButton);
        D("aceite mas já há uma mais nova, não instala", Um, Agora(1) with { Accepted = true }, Step.Forget, sabida: "1.4.0");

        // ---- O que está a decorrer: cada coisa, sozinha, chega para não reiniciar (uma propriedade nova entra aqui sem se mexer no teste)
        check("Tentar mais tarde: sem nada a decorrer a app pode reiniciar", UpdateRetry.Quiet(new()), "");
        var coisas = typeof(UpdateRetry.Doing).GetProperties().Where(p => p.PropertyType == typeof(bool)).ToList();
        foreach (var c in coisas)
        {
            var d = new UpdateRetry.Doing();
            c.SetValue(d, true);
            check($"Tentar mais tarde: com {c.Name} a decorrer não reinicia", !UpdateRetry.Quiet(d), "");
        }
        check("Tentar mais tarde: o Profiles, um passo com a Steam fechada, a limpeza, os achievements e o teste de rede contam",
            new[] { "Profiles", "SteamStep", "Cleanup", "Achievements", "NetworkTest" }.All(n => coisas.Any(c => c.Name == n)), "");

        Exception? naJanela = null;
        var sta = new Thread(() => { try { LigacaoAJanela(check); AvisosDaFalha(check); AvisosNoSino(check); DepoisDaDespedida(check); MexidaDepoisDeDescarregada(check); } catch (Exception ex) { naJanela = ex.GetBaseException(); } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        check("Tentar mais tarde: os cenários da janela correram até ao fim", naJanela == null, naJanela?.ToString() ?? "");

        // ---- Que recusas
        check("Tentar mais tarde: as do Smart App Control sim", Updater.WindowsBlockCodes.Where(c => c != 1260).All(c => UpdateRetry.MayChangeItsMind(new Win32Exception(c))), "");
        check("Tentar mais tarde: a política de grupo (1260) e outros erros não", !UpdateRetry.MayChangeItsMind(new Win32Exception(1260)) && !UpdateRetry.MayChangeItsMind(new Win32Exception(5)) && !UpdateRetry.MayChangeItsMind(new IOException("x")), "");

        // ---- O exe guardado
        check("Tentar mais tarde: o arranque só deixa o exe da versão ainda guardada", UpdateRetry.KeepsExe(Um, "1.2.5", Clique.AddHours(1)) && !UpdateRetry.KeepsExe(null!, "1.2.5", Clique)
            && !UpdateRetry.KeepsExe(Um, "1.3.0", Clique.AddHours(1)) && !UpdateRetry.KeepsExe(Um, "1.2.5", Clique.AddDays(8)), "");

        var dir = Directory.CreateTempSubdirectory("mais-tarde-").FullName;
        try
        {
            var f = Path.Combine(dir, "update-retry.json");
            check("Tentar mais tarde: sem ficheiro não há nada", UpdateRetry.Read(f) == null, "");
            check("Tentar mais tarde: escreve e lê igual", UpdateRetry.Write(dois, f) && UpdateRetry.Read(f) == dois, UpdateRetry.Read(f)?.ToString() ?? "null");
            // O Windows já aceita mas a app está ocupada: diz uma vez por versão, e guarda que já disse
            var ditos = new List<string>();
            UpdateRetry.TellAccepted(UpdateRetry.Read(f), gameOpen: true, ditos.Add, f);
            check("Tentar mais tarde: por cima de um jogo não diz, e fica para a próxima", ditos.Count == 0 && UpdateRetry.Read(f) is { Told: false }, "");
            for (var i = 0; i < 3; i++) UpdateRetry.TellAccepted(UpdateRetry.Read(f)! with { Last = Clique.AddHours(12 * i + 2), Tries = i + 3 }, gameOpen: false, ditos.Add, f);
            check("Tentar mais tarde: que o Windows já aceita diz-se uma só vez por versão", ditos.Count == 1 && ditos[0] == "Windows now allows Pickroute 1.3.0. Click Update to install it." && UpdateRetry.Read(f) is { Told: true }, string.Join(" | ", ditos));
            UpdateRetry.TellAccepted(dois, gameOpen: false, ditos.Add, Path.Combine(dir, "update-retry.json", "impossivel.json"));
            check("Tentar mais tarde: sem conseguir guardar que disse, não diz (voltaria de 12 em 12 h)", ditos.Count == 1, string.Join(" | ", ditos));
            check("Tentar mais tarde: ao desistir, o texto diz que parou e o que fazer", UpdateRetry.GaveUpSays("1.3.0") is var parou && parou.Contains("1.3.0") && parou.Contains("stopped trying by itself") && parou.Contains("Click Update"), "");
            check("Tentar mais tarde: ao desistir o exe sai no arranque e a nota fica até se dizer", !UpdateRetry.KeepsExe(dois, "1.2.5", Clique.AddDays(8)) && UpdateRetry.AtStart(dois, "1.2.5", Clique.AddDays(8)) == Step.GiveUp, "");

            foreach (var (nome, texto) in new[]
            {
                ("estragado", "{ não é json"), ("vazio", ""), ("de outra coisa", "[1,2]"), ("null", "null"), ("enorme", new string(' ', 5000) + "{}"),
                ("com um SHA que não é", "{\"Version\":\"1.3.0\",\"Sha256\":\"..\\\\x\",\"First\":\"2026-12-20T10:00:00Z\",\"Last\":\"2026-12-20T10:00:00Z\",\"Tries\":1}"),
                ("com uma versão que não é", "{\"Version\":\"../1\",\"Sha256\":\"" + Sha + "\",\"First\":\"2026-12-20T10:00:00Z\",\"Last\":\"2026-12-20T10:00:00Z\",\"Tries\":1}"),
                ("com tentativas negativas", "{\"Version\":\"1.3.0\",\"Sha256\":\"" + Sha + "\",\"First\":\"2026-12-20T10:00:00Z\",\"Last\":\"2026-12-20T10:00:00Z\",\"Tries\":-4}"),
            })
            {
                File.WriteAllText(f, texto);
                check($"Tentar mais tarde: um ficheiro {nome} conta como nenhum", UpdateRetry.Read(f) == null, "");
            }
            File.WriteAllText(f, "{\"Version\":\"1.3.0\",\"Sha256\":\"" + Sha + "\",\"Tries\":1}");
            check("Tentar mais tarde: um ficheiro sem datas é esquecido", UpdateRetry.Decide(UpdateRetry.Read(f), Agora(1)) == Step.Forget, "");
            UpdateRetry.Forget(f);
            check("Tentar mais tarde: esquecer tira o ficheiro, e outra vez não rebenta", !File.Exists(f) && Erro(() => UpdateRetry.Forget(f)) == null, "");
            // Um clique novo no Update: sem rede, a versão guardada fica para a tentativa sozinha; com o ficheiro cá, sai
            File.WriteAllText(f, "{}");
            var semRede = Erro(() => UpdateRetry.TakeOver(() => Task.FromException<string>(new IOException("sem rede")), f).GetAwaiter().GetResult());
            var ficou = File.Exists(f);
            var sha = UpdateRetry.TakeOver(() => Task.FromResult(Sha), f).GetAwaiter().GetResult();
            check("Tentar mais tarde: um clique que falha por falta de rede não perde a versão guardada, um que descarrega tira-a",
                semRede is IOException && ficou && sha == Sha && !File.Exists(f), $"{semRede?.GetType().Name} {ficou} {File.Exists(f)}");
            check("Tentar mais tarde: uma janela minimizada não conta como em uso, mesmo que o Windows a dê como ativa",
                UpdateRetry.InFront(true, true, false) && !UpdateRetry.InFront(true, true, true) && !UpdateRetry.InFront(true, false, false) && !UpdateRetry.InFront(false, true, false), "");

            // O ficheiro guardado compara-se com o SHA-256 que vem outra vez do GitHub, nunca com o que estava escrito
            var exe = Path.Combine(dir, "novo.exe");
            File.WriteAllText(exe, "versão nova");
            var certo = Updater.Sha256Of(exe);
            var bate = Updater.KeptMatches(exe, certo).Result;
            File.AppendAllText(exe, "!");
            check("Tentar mais tarde: um exe mudado ou em falta não passa", bate && !Updater.KeptMatches(exe, certo).Result && !Updater.KeptMatches(exe + "x", certo).Result, "");

            // ---- O Install desta tentativa: aceite, mas a app está ocupada
            string app = Path.Combine(dir, "app.exe"), neu = Path.Combine(dir, "app.new.exe");
            File.WriteAllText(app, "velha"); File.WriteAllText(neu, "nova");
            var ordem = new List<string>();
            Updater.InstallSteps Passos(int resposta, bool segue) => new(_ => { ordem.Add("pergunta"); return resposta; }, [], _ => ordem.Add("espera"), (_, _) => { },
                () => ordem.Add("arranca"), (_, _) => { ordem.Add("troca"); return true; }, () => { ordem.Add("sossegada?"); return segue; });
            Updater.InstallAt(app, neu, app + ".old", Updater.Sha256Of(neu), Passos(0, false));
            check("Tentar mais tarde: aceite com a app ocupada, os ficheiros ficam iguais", ordem.SequenceEqual(new[] { "pergunta", "sossegada?" })
                && File.ReadAllText(app) == "velha" && File.ReadAllText(neu) == "nova" && !File.Exists(app + ".old"), string.Join(",", ordem));
            ordem.Clear();
            var recusa = Erro(() => Updater.InstallAt(app, neu, app + ".old", Updater.Sha256Of(neu), Passos(4551, true)));
            check("Tentar mais tarde: recusado, pergunta uma só vez e não mexe em nada", Updater.BlockedByWindows(recusa) && ordem.SequenceEqual(new[] { "pergunta" })
                && File.ReadAllText(app) == "velha" && File.ReadAllText(neu) == "nova", string.Join(",", ordem));
            ordem.Clear();
            Updater.InstallAt(app, neu, app + ".old", Updater.Sha256Of(neu), Passos(0, true));
            check("Tentar mais tarde: aceite e sossegada, troca e arranca", ordem.SequenceEqual(new[] { "pergunta", "sossegada?", "troca", "arranca" }) && File.ReadAllText(app) == "nova", string.Join(",", ordem));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // ---- O que se diz
        var tarde = MainWindow.UpdateFailureSays(new Win32Exception(4551), "1.2.5", later: true, next: "1.3.0");
        check("Tentar mais tarde: o texto diz a versão que o Windows bloqueia, a que fica e que a app tenta outra vez sozinha",
            tarde == "Windows is blocking Pickroute 1.3.0 for now. Pickroute will try again by itself. You're still on 1.2.5.", tarde);
        check("Tentar mais tarde: não manda buscar o mesmo ficheiro à mão, nem desligar nada", !tarde.Contains("website") && !tarde.Contains("release page") && !tarde.Contains("turn off", StringComparison.OrdinalIgnoreCase), tarde);
        var nao = MainWindow.UpdateFailureSays(new Win32Exception(1260), "1.2.5");
        check("Tentar mais tarde: quando não vai tentar, não o diz nem dá uma causa, e diz para clicar em Update", !nao.Contains("by itself") && !nao.Contains("Smart App") && !nao.Contains("because") && nao.Contains("Click Update"), nao);
    }

    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static void Poe(object o, string nome, object? v) => o.GetType().GetField(nome, Inst)!.SetValue(o, v);
    static object? Chama(object o, string nome, params object?[] a) => o.GetType().GetMethod(nome, Inst)!.Invoke(o, a);

    // A janela sem o construtor (que arrancaria o adb, a rede e a Firewall deste PC), como nos outros testes da janela
    internal static MainWindow Janela()
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        Poe(w, "_s", new Settings());
        Poe(w, "_download", new UpdateDownload());   // o fecho pergunta-lhe se há um download a correr
        foreach (var p in new[] { "SetupPane", "IdeasPane", "FeedbackPane", "SafePane", "StartPane", "Dialog", "TourPane" }) Poe(w, p, new Grid { Visibility = Visibility.Collapsed });
        Poe(w, "PagePanel", new Border { Visibility = Visibility.Collapsed });
        return w;
    }

    /// <summary>
    /// A janela à vista, com os toasts e o sino em memória: os avisos correm como na app até ao desenho, que não há (lança, ver
    /// <see cref="Avisa"/>). Uma janela minimizada também conta como à vista (IsVisible), como no WPF.
    /// </summary>
    internal static MainWindow JanelaComAvisos()
    {
        var w = Janela();
        Poe(w, "_toasts", new ToastStack());
        Poe(w, "_notices", new NoticeCenter(null));
        Poe(w, "_autoJoinFlow", new AsyncLocal<bool>());
        var bits = typeof(UIElement).Assembly.GetType("System.Windows.CoreFlags")!;
        typeof(UIElement).GetMethod("WriteFlag", Inst)!.Invoke(w, [Enum.Parse(bits, "IsVisibleCache"), true]);
        return w;
    }

    /// <summary>Corre o que avisa e devolve o toast mais novo. Sem ecrã, só o desenho do toast lança, depois de ele e a linha do sino existirem.</summary>
    internal static ToastItem? Avisa(MainWindow w, Action corre)
    {
        try { corre(); }
        catch (Exception ex) when (ex is TargetInvocationException or AggregateException && ex.GetBaseException() is NullReferenceException e && e.StackTrace!.Contains("ShowToasts")) { }
        return ((ToastStack)w.GetType().GetField("_toasts", Inst)!.GetValue(w)!).Newest;
    }

    /// <summary>O botão que o toast mostra: o seu, o Report a problem de um erro sem botão, ou nenhum.</summary>
    static string Botao(ToastItem? t) => t?.ActionText ?? (MainWindow.ReportsErrors(t!.Tone, t.Action != null, t.NoButton) ? "Report a problem" : "nenhum");

    /// <summary>O Update que falhou, como a janela o mostra.</summary>
    static void AvisosDaFalha(Action<string, bool, string> check)
    {
        ToastItem? Falhou(Exception ex, bool tentaSozinha)
        {
            var w = JanelaComAvisos();
            return Avisa(w, () => Chama(w, "SayUpdateFailed", ex, tentaSozinha, Nova));
        }
        // Enquanto instalava a 1.3.0, uma procura encontrou outra versão, ou a pessoa desligou as versões de teste (não fica nenhuma)
        foreach (var conhecida in new[] { Nova with { Version = "1.3.1" }, null })
            foreach (var sozinho in new[] { false, true })
            {
                var w = JanelaComAvisos();
                Poe(w, "_update", conhecida);
                var t = Avisa(w, () => Chama(w, "SayUpdateFailed", new Win32Exception(4551), sozinho, Nova));
                check($"Aviso do Update: diz a versão que o Windows bloqueou, não a que a app conhece agora ({conhecida?.Version ?? "nenhuma"}, {(sozinho ? "tenta sozinha" : "não tenta")})",
                    t?.Text.StartsWith("Windows is blocking Pickroute 1.3.0") == true && !t.Text.Contains("1.3.1"), t?.Text ?? "nenhum");
            }
        string Ver(ToastItem? t) => $"{t?.Tone} fica={t?.Sticky} botão={(t == null ? "" : Botao(t))}: {t?.Text}";
        var sozinha = Falhou(new Win32Exception(4551), true);
        check("Aviso do Update: bloqueado e a app tenta sozinha: um aviso que sai sozinho, sem botão",
            sozinha is { Tone: "Warn", Sticky: false } && Botao(sozinha) == "nenhum" && sozinha.Text.Contains("try again by itself"), Ver(sozinha));
        // O Open GitHub leva o endereço consigo: não se carrega nele aqui (abria o browser), vê-se o que o clique leva
        foreach (var (nome, instalava, quer) in new[] { ("a versão que falhou", Nova, "https://x/r"), ("sem versão nenhuma, a última", null, null) })
        {
            var w = JanelaComAvisos();
            Poe(w, "_update", Nova with { Version = "1.3.1", PageUrl = "https://x/outra" });
            var t = Avisa(w, () => Chama(w, "SayUpdateFailed", new TimeoutException(), false, instalava));
            var leva = t?.Action?.Target?.GetType().GetFields(Inst).FirstOrDefault(f => f.FieldType == typeof(string));
            check($"Aviso do Update: o Open GitHub abre a página de {nome}", leva != null && (string?)leva.GetValue(t!.Action!.Target) == quer, $"{t?.ActionText}: {leva?.GetValue(t!.Action!.Target) ?? "nenhum"}");
        }
        // A procura do clique falha e, entretanto, a pessoa desligou as versões de teste: segue com a que a app conhecia ao clicar
        {
            var w = Janela();
            var conhecida = Nova with { Version = "99.0.0" };
            Poe(w, "_update", conhecida);
            Func<CancellationToken, Task<Updater.Release>> semRede = async _ => { Poe(w, "_update", null); await Task.Yield(); throw new IOException("sem rede"); };
            Updater.Release? veio = null;
            var erro = Erro(() => veio = Task.Run(() => (Task<Updater.Release>)Chama(w, "LatestForClick", semRede)!).GetAwaiter().GetResult());
            check("Update: sem rede segue com a versão que a app conhecia ao clicar, mesmo que ela mude a meio", erro == null && veio == conhecida, erro?.GetType().Name ?? veio?.Version ?? "nenhuma");
        }
        foreach (var codigo in new[] { 1260, 4551 })
        {
            var naoTenta = Falhou(new Win32Exception(codigo), false);
            check($"Aviso do Update: bloqueado ({codigo}) e a app não vai tentar: um erro que fica até se fechar, sem botão (nem Report a problem)",
                naoTenta is { Tone: "Error", Sticky: true } && Botao(naoTenta) == "nenhum" && naoTenta.Text.Contains("Click Update to try again"), Ver(naoTenta));
        }
        foreach (var ex in new Exception[] { new TimeoutException(), new IOException("x"), new Updater.RollbackFailedException(@"C:\a\app.exe", @"C:\a\app.exe.old", new Win32Exception(4551)) })
        {
            var outra = Falhou(ex, false);
            check($"Aviso do Update: {ex.GetType().Name} continua um erro com o Open GitHub", outra is { Tone: "Error", Sticky: true, Action: not null } && Botao(outra) == Loc.T("Open GitHub"), Ver(outra));
        }
    }

    /// <summary>"Windows accepts…" é uma nota, mas fica por ler no sino com a janela à vista ou minimizada; as outras notas entram lidas, como antes.</summary>
    static void AvisosNoSino(Action<string, bool, string> check)
    {
        var w = JanelaComAvisos();
        var sino = (NoticeCenter)w.GetType().GetField("_notices", Inst)!.GetValue(w)!;
        string Ver() => string.Join(" | ", sino.Items.Select(n => $"{n.Level} lido={n.Read}: {n.Text}"));
        var toast = Avisa(w, () => Chama(w, "SayAccepted", "Windows now allows Pickroute 1.3.0. Click Update to install it."));
        check("Aviso do Update: o Windows já aceita, com a janela à vista ou minimizada: uma nota (Info), não um aviso, por ler no sino",
            w.IsVisible && toast is { Tone: "Info", Sticky: false } && sino.Unread == 1 && sino.Items is [{ Level: NoticeLevel.Info, Read: false }], Ver());
        var info = Enum.Parse(typeof(MainWindow).GetNestedType("Tone", BindingFlags.NonPublic)!, "Info");
        Avisa(w, () => typeof(MainWindow).GetMethod("Toast", Inst, [typeof(string), info.GetType()])!.Invoke(w, ["Another note.", info]));
        check("Aviso do Update: a nota seguinte entra lida, como as outras", sino.Unread == 1 && sino.Items.Any(n => n is { Text: "Another note.", Read: true }), Ver());
    }

    /// <summary>
    /// A cópia nova já sabe que a proteção está desligada: nada a liga nesta, ou ela tirava as regras. Vale para todos os caminhos (os
    /// botões, a bandeja, os atalhos, as automações, a linha de comandos e o entrar num servidor), porque só há um sítio que a liga.
    /// </summary>
    static void DepoisDaDespedida(Action<string, bool, string> check)
    {
        foreach (var pergunta in new[] { false, true })
        {
            var w = JanelaComAvisos();
            Poe(w, "_demo", true);   // sem rede nem Firewall
            bool Ligada() => (bool)w.GetType().GetField("_protOn", Inst)!.GetValue(w)!;
            ToastItem? Liga() => Avisa(w, () => ((Task<bool>)Chama(w, "TurnProtectionOn", pergunta)!).Wait(TimeSpan.FromSeconds(5)));
            Poe(w, "_closingDone", true);
            var toast = Liga();
            check($"Update: depois da despedida a proteção não se liga, e diz-se porquê (ask={pergunta})", !Ligada() && toast is { Tone: "Warn" } && toast.Text == Loc.T("The app is closing."), $"{Ligada()} {toast?.Text}");
            // A nova não arrancou e esta continua: volta a ligar-se. O desenho da página não existe aqui e pode lançar, já com ela ligada
            Poe(w, "_closingDone", false);
            try { Liga(); } catch (Exception ex) when (ex is AggregateException or TargetInvocationException) { }
            check($"Update: se esta cópia fica, a proteção volta a ligar-se (ask={pergunta})", Ligada(), "");
        }
        var src = Path.Combine(SecurityTests.Repo(), "src");
        var liga = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Select(f => (f, Rel: Path.GetRelativePath(src, f).Replace('\\', '/')))
            .Where(x => x.Rel.StartsWith("Views/", StringComparison.Ordinal) || !x.Rel.Contains('/'))
            .SelectMany(x => File.ReadLines(x.f).Where(l => l.Contains("_protOn = true")).Select(l => x.Rel + ": " + l.Trim())).ToList();
        check("Update: a proteção liga-se num só sítio com a app aberta (o outro é o arranque da demo)", liga.Count == 2 && liga.Any(l => l.StartsWith("Views/MainWindow.Protection.cs:", StringComparison.Ordinal))
            && liga.Any(l => l.Contains("if (_demo) { _protOn = true; LoadDemo(); }")), string.Join(" | ", liga));
    }

    /// <summary>
    /// A versão automática já está descarregada e alguém edita as notas dela no GitHub: as 24 h recomeçam, e a app não volta a perguntar em
    /// cada volta de 5 minutos. A volta é a verdadeira, com um GitHub e uma internet de casa de teste.
    /// </summary>
    static void MexidaDepoisDeDescarregada(Action<string, bool, string> check)
    {
        var agora = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        Updater.Release Ha(double horas) => Nova with { Since = agora.AddHours(-horas), AnsweredAt = agora };
        foreach (var (nome, r, quer) in new[]
        {
            ("mexida há 2 h, daqui a uma hora", Ha(2), TimeSpan.FromHours(1)), ("a 20 minutos das 24 h, nessa altura", Ha(24 - 20 / 60.0), TimeSpan.FromMinutes(21)),
            ("já com 24 h, nada a segura", Ha(24), TimeSpan.Zero), ("sem as datas, daqui a uma hora", Nova, TimeSpan.FromHours(1)),
            ("marcada como de teste, daqui a uma hora", Ha(48) with { Test = true }, TimeSpan.FromHours(1)),
        })
            check("Mexida no GitHub: " + nome, (UpdateAuto.AskAgain(r) - quer).Duration() < TimeSpan.FromSeconds(1), UpdateAuto.AskAgain(r).ToString());
        check("Mexida no GitHub: falte o que faltar, nunca mais de uma hora sem perguntar nem menos de um minuto",
            Enumerable.Range(1, 24 * 60 - 1).All(m => UpdateAuto.AskAgain(Ha(m / 60.0)) is var e && e > TimeSpan.FromMinutes(1) - TimeSpan.FromSeconds(1) && e <= TimeSpan.FromHours(1)), "");

        var (olha, frente, ro, ask, way) = (RegionGame.Look, FullScreen.Front, Paths.ReadOnly, HomeNet.Ask, HomeNet.Way);
        var antes = SynchronizationContext.Current;
        var este = Environment.CurrentManagedThreadId;
        var ditas = new List<string>();
        void Linha(LogEntry e) { if (Environment.CurrentManagedThreadId == este) ditas.Add(e.Text); }
        var saiu = agora.AddDays(-5);
        var github = new AtualizarSozinhaTests.Lista("[" + AtualizarSozinhaTests.Release("99.1.0", saiu, mexida: agora.AddHours(-2)) + "]", agora);
        try
        {
            // As continuações voltam a este fio, como na app: a janela só se lê nele
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            RegionGame.Look = _ => false;
            FullScreen.Front = () => IntPtr.Zero;
            HomeNet.Ask = _ => Task.FromResult(true);
            HomeNet.Way = () => github;
            Paths.ReadOnly = false;
            Paths.Ensure();
            var kept = new UpdateRetry.Kept("99.1.0", Sha, DateTime.UtcNow, DateTime.UtcNow, 0, Auto: true);
            var guardou = UpdateRetry.Write(kept);
            Paths.ReadOnly = true;   // o Log passa cada linha tal como veio
            var w = Janela();
            Poe(w, "_s", new Settings { UpdateInstall = UpdateInstall.Automatic, CheckUpdates = true });
            Poe(w, "_demo", true);
            Poe(w, "UpdateBtn", new Button());
            Log.Added += Linha;
            void Volta()
            {
                var t = (Task)Chama(w, "RetryBlockedUpdate", Environment.TickCount64 - (long)TimeSpan.FromHours(1).TotalMilliseconds)!;
                var f = new System.Windows.Threading.DispatcherFrame();
                _ = t.ContinueWith(_ => f.Continue = false, TaskScheduler.Default);
                _ = Task.Delay(20000).ContinueWith(_ => f.Continue = false);   // presa, o teste falha em vez de ficar à espera
                if (!t.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(f);
                if (!t.IsCompleted) throw new TimeoutException("a volta não acabou");
                t.GetAwaiter().GetResult();
            }
            const string Razao = "Update 99.1.0: downloaded, not installed yet: it was last changed on GitHub less than 24 hours ago.";
            Volta();
            Volta();
            check("Mexida no GitHub: duas voltas seguidas, um só pedido", guardou && github.Pedidos.Count == 1, $"{guardou} {github.Pedidos.Count}");
            check("Mexida no GitHub: o Log diz a razão, uma vez", ditas.SequenceEqual(new[] { Razao }), string.Join(" | ", ditas));
            Poe(w, "_retryNotBefore", 0L);   // uma hora depois
            Volta();
            check("Mexida no GitHub: uma hora depois pergunta outra vez, sem repetir a linha", github.Pedidos.Count == 2 && ditas.Count == 1, $"{github.Pedidos.Count} {string.Join(" | ", ditas)}");
            check("Mexida no GitHub: a versão continua guardada, sem contar como tentativa", UpdateRetry.Read() is { Version: "99.1.0", Tries: 0, Stopped: false }, UpdateRetry.Read()?.ToString() ?? "nada");
        }
        finally
        {
            Log.Added -= Linha;
            SynchronizationContext.SetSynchronizationContext(antes);
            (RegionGame.Look, FullScreen.Front, HomeNet.Ask, HomeNet.Way) = (olha, frente, ask, way);
            Paths.ReadOnly = false;
            UpdateRetry.Forget();
            Paths.ReadOnly = ro;
        }
    }

    /// <summary>O corpo de RetryMoment: a janela que está à frente neste PC não se controla daqui, por isso a ligação prova-se pelo código.</summary>
    static string ReadMoment()
    {
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.UpdateRetry.cs"));
        var a = src.IndexOf("UpdateRetry.Moment RetryMoment(", StringComparison.Ordinal);
        return src[a..src.IndexOf(';', a)];
    }

    /// <summary>O que a janela sabe chega à decisão: com qualquer destes estados não instala, e sem nenhum instala.</summary>
    static void LigacaoAJanela(Action<string, bool, string> check)
    {
        Step Decide(MainWindow w)
        {
            var m = (UpdateRetry.Moment)Chama(w, "RetryMoment", Environment.TickCount64 - (long)TimeSpan.FromMinutes(6).TotalMilliseconds, true)!;
            return UpdateRetry.Decide(Um, m with { NowUtc = Clique.AddHours(1), Current = "1.2.5", GameOpen = false });
        }
        void Ocupada(string nome, Action<MainWindow> mexe)
        {
            var w = Janela();
            mexe(w);
            check("Tentar mais tarde: a janela com " + nome + " não deixa instalar", Decide(w) == Step.KeepButton, Decide(w).ToString());
        }
        check("Tentar mais tarde: a janela sem nada a decorrer deixa instalar", Decide(Janela()) == Step.Install, Chama(Janela(), "DoingNow")!.ToString()!);
        foreach (var campo in new[] { "_protOn", "_closingDone", "_closeBusy", "_removing", "_changingIp", "_switching", "_rejoining", "_checkingUpdate", "_doorsDue", "_backingUp", "_autoBackupRunning",
            "_autoServerBusy", "_autoProfilesBusy", "_idleStarting", "_profBusy", "_cleanBusy", "_achBusy", "_ntRunning", "_playInBusy", "_fbBusy", "_iphoneReconnecting", "_undoing" })
            Ocupada(campo, w => Poe(w, campo, true));
        Ocupada("um pedido de partilha USB", w => Poe(w, "_tetherRuns", 1));
        Ocupada("um comando", w => Poe(w, "_command", "Change IP"));
        Ocupada("a espera por um lugar", w => Poe(w, "_fullServer", "198.51.100.7:27015"));
        void Vaga(MainWindow w, bool conta) { Poe(w, "_slotServer", new ServerItem()); Poe(w, "_slotTimer", new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1), IsEnabled = conta }); }
        Ocupada("a espera por vaga pedida em Servers", w => Vaga(w, true));
        var abriu = Janela();
        Vaga(abriu, false);
        check("Tentar mais tarde: uma vaga que já abriu e só foi avisada não prende", Decide(abriu) == Step.Install, "");
        Ocupada("um passo com a Steam fechada", w => Poe(w, "_steamSwitch", new TaskCompletionSource().Task));
        Ocupada("uma pergunta aberta", w => ((Grid)w.GetType().GetField("Dialog", Inst)!.GetValue(w)!).Visibility = Visibility.Visible);
        Ocupada("um painel aberto", w => ((Border)w.GetType().GetField("PagePanel", Inst)!.GetValue(w)!).Visibility = Visibility.Visible);
        // Foi ao browser copiar alguma coisa para um campo da app: ainda a está a usar
        Ocupada("a pessoa a sair dela agora mesmo", w => Chama(w, "OnDeactivated", EventArgs.Empty));
        Ocupada("a pessoa fora dela há 7 minutos", w => Poe(w, "_leftAt", Environment.TickCount64 - (long)TimeSpan.FromMinutes(7).TotalMilliseconds));
        Ocupada("a app minimizada agora, sem outra janela que lhe tome o lugar", w => Chama(w, "LeftByMinimizing", true, true));
        var abertaMinimizada = Janela();
        Chama(abertaMinimizada, "LeftByMinimizing", true, false);
        Chama(abertaMinimizada, "LeftByMinimizing", false, true);
        check("Tentar mais tarde: abrir já minimizada, ou voltar ao tamanho normal, não conta como sair", Decide(abertaMinimizada) == Step.Install, "");
        var saiu = Janela();
        Poe(saiu, "_leftAt", Environment.TickCount64 - (long)TimeSpan.FromMinutes(9).TotalMilliseconds);
        check("Tentar mais tarde: ao fim de 9 minutos noutra janela, a app já pode instalar", Decide(saiu) == Step.Install, Chama(saiu, "DoingNow")!.ToString()!);
        check("Tentar mais tarde: quem acabou de sair da janela só adia o pedido ao Windows; à frente, ou fora há 8 minutos, pergunta-se",
            UpdateRetry.JustLeft(false, TimeSpan.FromMinutes(1)) && !UpdateRetry.JustLeft(true, TimeSpan.FromMinutes(1)) && !UpdateRetry.JustLeft(false, UpdateRetry.LeftFor) && !UpdateRetry.JustLeft(false, null), "");
        var acabou = Janela();
        Poe(acabou, "_steamSwitch", Task.CompletedTask);
        check("Tentar mais tarde: um passo da Steam que já acabou não prende", Decide(acabou) == Step.Install, "");

        // A cópia nova abre como esta estava: na bandeja, minimizada ou à vista
        check("Tentar mais tarde: escondida volta escondida, minimizada volta minimizada, à vista volta à vista",
            AppIds.Args.ForUpdate("--off", visible: false, minimized: true) == "--updated --off --tray" && AppIds.Args.ForUpdate("--off", visible: true, minimized: true) == "--updated --off --minimized"
            && AppIds.Args.ForUpdate("--off", visible: true, minimized: false) == "--updated --off", "");
        check("Tentar mais tarde: com --minimized a janela abre minimizada na barra de tarefas; com --tray só na bandeja; sem nenhum, à vista",
            MainWindow.OutOfSight(["--updated", "--off", "--minimized"]) == (true, true) && MainWindow.OutOfSight(["--tray", "--minimized"]) == (true, false) && MainWindow.OutOfSight(["--updated", "--off"]) == (false, false), "");

        // Uma janela em ecrã inteiro à frente, seja qual for o jogo
        var ecra = new FullScreen.Box(0, 0, 1920, 1080);
        check("Ecrã inteiro: um jogo que tapa o ecrã conta, também num segundo ecrã e com a janela maior do que ele",
            FullScreen.Covers(ecra, ecra, "SDL_app") && FullScreen.Covers(new(1920, 0, 4480, 1440), new(1920, 0, 4480, 1440), "UnityWndClass") && FullScreen.Covers(new(-8, -8, 1928, 1088), ecra, "x"), "");
        check("Ecrã inteiro: uma janela maximizada (deixa a barra de tarefas), uma normal e o ambiente de trabalho não contam",
            !FullScreen.Covers(new(-8, -8, 1928, 1040), ecra, "Chrome_WidgetWin_1") && !FullScreen.Covers(new(100, 100, 900, 700), ecra, "x")
            && !FullScreen.Covers(ecra, ecra, "Progman") && !FullScreen.Covers(ecra, ecra, "WorkerW") && !FullScreen.Covers(ecra, default, "x"), "");
        check("Ecrã inteiro: o momento da decisão pergunta por ele", ReadMoment().Contains("|| FullScreen.InFront()"), "");
        // Pelo código, como a de cima: a tentativa de mais tarde diz que o Windows já aceita pelo SayAccepted (visto pelo que faz em AvisosNoSino) e que desistiu com um Warn
        check("Tentar mais tarde: a janela diz que o Windows já aceita pelo SayAccepted, e que desistiu com um aviso",
            File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.UpdateRetry.cs")) is var retry && retry.Contains("UpdateRetry.TellAccepted(kept, RetryMoment(opened).GameOpen, SayAccepted);")
            && retry.Contains("Toast(UpdateRetry.GaveUpSays(kept.Version), Tone.Warn);"), "");

        // Depois do clique: só guarda o que o Windows pode aceitar mais tarde, e com a procura de atualizações ligada
        bool Guarda(int codigo, string? sha, bool procura = true) => GuardaCom(Nova, codigo, sha, procura);
        bool GuardaCom(Updater.Release? conhecida, int codigo, string? sha, bool procura = true)
        {
            var w = Janela();
            Poe(w, "_s", new Settings { CheckUpdates = procura });
            Poe(w, "_update", conhecida);
            return (bool)Chama(w, "KeepForLater", new Win32Exception(codigo), sha, Nova.Version)!;
        }
        try
        {
            // A app ficou a conhecer outra versão a meio (ou nenhuma): a tentativa seguinte ia esquecer esta calada, por isso não se guarda nem se promete
            foreach (var conhecida in new[] { Nova with { Version = "1.3.1" }, null })
            {
                UpdateRetry.Forget();
                check($"Tentar mais tarde: a que já não é a versão a instalar não se guarda, e a app não diz que tenta sozinha ({conhecida?.Version ?? "nenhuma"})",
                    !GuardaCom(conhecida, 4551, Sha) && UpdateRetry.Read() == null, UpdateRetry.Read()?.ToString() ?? "null");
            }
            UpdateRetry.Forget();
            check("Tentar mais tarde: uma falha que não serve não fica guardada", !Guarda(5, Sha) && !Guarda(1260, Sha) && !Guarda(4551, null) && !Guarda(4551, Sha, procura: false) && UpdateRetry.Read() == null, "");
            check("Tentar mais tarde: a recusa do Smart App Control fica guardada, com a versão e o SHA-256", Guarda(4551, Sha) && UpdateRetry.Read() is { Version: "1.3.0", Tries: 1 } k && k.Sha256 == Sha, UpdateRetry.Read()?.ToString() ?? "null");
            // 4559: o serviço de reputação não respondeu, a recusa que mais depressa passa sozinha
            foreach (var codigo in new[] { 4556, 4557, 4558, 4559 })
            {
                UpdateRetry.Forget();
                check($"Tentar mais tarde: a recusa {codigo} também fica guardada, e pergunta-se outra vez no arranque seguinte",
                    Guarda(codigo, Sha) && UpdateRetry.Read() is { Version: "1.3.0", Tries: 1 } g && g.Sha256 == Sha
                    && UpdateRetry.Decide(g, new(DateTime.UtcNow.AddMinutes(10), "1.2.5", TimeSpan.FromMinutes(6), null, true, false, true)) == Step.Ask, UpdateRetry.Read()?.ToString() ?? "null");
            }
        }
        finally { UpdateRetry.Forget(); }
    }

    static Exception? Erro(Action a) { try { a(); return null; } catch (Exception ex) { return ex; } }
}
