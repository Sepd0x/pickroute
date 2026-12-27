#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using SRT;
using SRT.Core;
using Step = SRT.Core.UpdateRetry.Step;

// Uma versão que se instala sem clique (UpdateAuto): as travas, uma a uma. Na dúvida nunca instala.
static class AtualizarSozinhaTests
{
    public static void Run(Action<string, bool, string> check)
    {
        VinteEQuatroHoras(check);
        RedeDeCasa(check);
        Links(check);
        Decisao(check);
        NaJanela(check);
        Desiste(check);
        ParouNoLugarTests.Run(check);
        Retirada(check);
        SoEstaveis(check);
        Regioes(check);
        NaoGravaPorCima(check);
        UmaDeCadaVez(check);
        DizDepois(check);
        NumeroDeTeste(check);
        NaoVemDeFora(check);
        FicheiroEmUso(check);
    }

    // ------------------------------------------------------------ O número assinado manda mais do que a marca do GitHub

    static void NumeroDeTeste(Action<string, bool, string> check)
    {
        var disfarcada = Release("99.3.0-beta.2", Saiu);   // uma de teste a que alguém tirou a marca, sem a chave de assinar
        var estavel = Release("99.1.0", Saiu);
        check("Número de teste: uma versão com \"-\" sem a marca de teste não é escolhida, e a estável continua a ser", Responde(disfarcada, estavel) is { Version: "99.1.0" } && Responde(disfarcada) == null, Responde(disfarcada, estavel)?.Version ?? "nada");
        var r = NoGitHub with { Version = "99.3.0-beta.2" };
        check("Número de teste: não se descarrega", !UpdateAuto.MayDownload(r, "1.2.6") && UpdateAuto.MayDownload(NoGitHub, "1.2.6"), "");
        var k = Guardada with { Version = "99.3.0-beta.2" };
        check("Número de teste: guardada à força, não se instala", UpdateRetry.Decide(k, Bom with { Accepted = true }, null, r) == Step.Forget && UpdateRetry.Decide(k, Bom) == Step.Forget, UpdateRetry.Decide(k, Bom with { Accepted = true }, null, r).ToString());
        check("Número de teste: sabida pela procura diária, não faz esquecer a estável guardada nem conta como versão nova",
            UpdateAuto.KnownStable("99.3.0-beta.2", false) == null && UpdateAuto.KnownStable("99.3.0", true) == null && UpdateAuto.KnownStable("99.3.0", false) == "99.3.0" && !UpdateAuto.WorthAsking("99.3.0-beta.2", false, false, "1.2.6"), "");
        check("Número de teste: o clique com Get test versions continua a receber as de teste, como antes", Updater.PickLatest("[" + Release("99.3.0-beta.2", Saiu, teste: true) + "," + estavel + "]", test: true)?.Version == "99.3.0-beta.2", "");
    }

    // ------------------------------------------------------------ A escolha nunca vem de fora

    static void NaoVemDeFora(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("de-fora-").FullName;
        try
        {
            foreach (var chave in new[] { "UpdateInstall", "updateinstall", "UPDATEINSTALL" })
            {
                var f = Path.Combine(dir, "settings.json");
                File.WriteAllText(f, $"{{\"CheckUpdates\":true,\"{chave}\":2,\"Language\":\"de\"}}");
                var antes = Store.Load(f, () => new Settings()).UpdateInstall;
                SettingsBackup.TameFile(f);
                var s = Store.FillLists(Store.Load(f, () => new Settings()));
                check($"De fora: um settings.json ao lado do exe com {chave} automático instala-se sem a escolha, e a app pergunta",
                    antes == UpdateInstall.Automatic && s.UpdateInstall == UpdateInstall.NotAsked && UpdateChoice.AskDue(s.UpdateInstall, false, s.CheckUpdates, true) && s.Language == "de", $"{antes} {s.UpdateInstall} {s.Language}");
            }
            foreach (var chave in new[] { "UpdateTold", "updatetold", "UpdateToldByWindows", "UPDATETOLDBYWINDOWS" })
            {
                var f = Path.Combine(dir, "settings.json");
                File.WriteAllText(f, $"{{\"{chave}\":\"99.9.9\",\"Language\":\"de\"}}");
                var antes = Store.Load(f, () => new Settings());
                SettingsBackup.TameFile(f);
                var s = Store.Load(f, () => new Settings());
                check($"De fora: um settings.json ao lado do exe com {chave} não cala o aviso de uma versão nova",
                    (antes.UpdateTold ?? antes.UpdateToldByWindows) == "99.9.9" && s.UpdateTold == null && s.UpdateToldByWindows == null && s.Language == "de", $"{s.UpdateTold} {s.UpdateToldByWindows}");
            }
            check("De fora: um backup nunca a leva nem a traz", SettingsBackup.SettingsLeftOut.Contains("UpdateInstall"), "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ Um ficheiro em uso só adia

    static void FicheiroEmUso(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("em-uso-").FullName;
        string app = Path.Combine(dir, "Pickroute.exe"), novo = Path.Combine(dir, "Pickroute.new.exe"), velho = app + ".old";
        try
        {
            File.WriteAllText(app, "a versão antiga");
            File.WriteAllText(novo, "a versão nova");
            var sha = Updater.Sha256Of(novo);
            Exception? e;
            // Um programa qualquer prende o ficheiro: lê-se, mas não se muda de nome
            using (new FileStream(novo, FileMode.Open, FileAccess.Read, FileShare.Read))
                e = Erro(() => Updater.InstallAt(app, novo, velho, sha, new(_ => 0, [], _ => { }, (_, _) => { }, () => { }, (_, _) => true)));
            check("Em uso: um programa que prende o ficheiro só adia, por mais vezes que o faça", UpdateAuto.FileInUse(e!) && !UpdateAuto.GivesUp(e!, 1) && !UpdateAuto.GivesUp(e!, 50), $"{e?.Message} {UpdateFailure.WindowsCode(e!)}");
            check("Em uso: a app antiga fica no seu nome e o ficheiro serve para a vez seguinte", File.ReadAllText(app) == "a versão antiga" && !File.Exists(velho) && Updater.KeptMatches(novo, sha).GetAwaiter().GetResult(), string.Join(", ", Directory.GetFiles(dir).Select(Path.GetFileName)));
            check("Em uso: sem acesso (5), que não passa sozinho, continua a contar; e uma volta atrás falhada nunca é só um adiamento",
                UpdateAuto.GivesUp(new IOException("x", unchecked((int)0x80070005)), UpdateAuto.TriesFor) && !UpdateAuto.FileInUse(new Updater.RollbackFailedException("a", "b", e!)) && UpdateAuto.GivesUp(new Updater.RollbackFailedException("a", "b", e!), 1), "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        var espera = Guardada with { Got = Agora };
        check("Em uso: ao fim de 3 dias à espera diz-se uma vez, nunca por cima de um jogo", !UpdateAuto.SaysItWaits(espera, Agora.AddHours(71), false) && UpdateAuto.SaysItWaits(espera, Agora.AddHours(72), false)
            && !UpdateAuto.SaysItWaits(espera, Agora.AddHours(72), true) && !UpdateAuto.SaysItWaits(espera with { Told = true }, Agora.AddDays(9), false) && !UpdateAuto.SaysItWaits(espera with { Stopped = true }, Agora.AddDays(9), false)
            && !UpdateAuto.SaysItWaits(espera with { Auto = false }, Agora.AddDays(9), false), "");
        Exception? erro = null;
        var resultados = new List<(string, bool, string)>();
        var th = new Thread(() =>
        {
            try
            {
                var w = TentarMaisTardeTests.JanelaComAvisos();
                Poe(w, "_s", new Settings { UpdateInstall = UpdateInstall.Automatic });
                Poe(w, "_demo", true);
                var ha4Dias = Guardada with { Got = DateTime.UtcNow.AddDays(-4), First = DateTime.UtcNow.AddDays(-4), Last = DateTime.UtcNow.AddDays(-4) };
                var toast = TentarMaisTardeTests.Avisa(w, () => Chama<UpdateRetry.Kept>(w, "SayItWaits", ha4Dias, false));
                var nota = UpdateRetry.Read();
                resultados.Add(("Em uso: a janela di-lo com a frase que já existe e o botão Update, e escreve que disse",
                    toast?.Text == MainWindow.UpdateToast("99.1.0", false) && toast.ActionText == "Update" && toast.Action != null && nota is { Told: true, Version: "99.1.0" } && nota.Got == ha4Dias.Got, $"{toast?.Text} {nota}"));
                var sino = (NoticeCenter)w.GetType().GetField("_notices", Inst)!.GetValue(w)!;
                resultados.Add(("Em uso: fica por ler no sino", sino.Unread == 1, sino.Unread.ToString()));
                Chama<UpdateRetry.Kept>(w, "SayItWaits", nota!, false);
                resultados.Add(("Em uso: e não volta a dizer", sino.Items.Count == 1, sino.Items.Count.ToString()));
            }
            catch (Exception ex) { erro = ex; }
            finally { UpdateRetry.Forget(); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Em uso: o cenário da janela correu até ao fim", erro == null, erro?.ToString() ?? "");
        foreach (var (n, ok, d) in resultados) check(n, ok, d);
    }

    // ------------------------------------------------------------ Depois de se instalar sozinha: diz-se uma vez, mesmo que a app feche antes

    static void DizDepois(Action<string, bool, string> check)
    {
        check("Diz depois: a cópia nova sabe que ninguém clicou, e abre como a antiga estava", AppIds.Args.ForUpdate("--off", visible: false, minimized: false, byItself: true) == "--updated --off --tray --by-itself"
            && AppIds.Args.ForUpdate("--on", visible: true, minimized: true, byItself: true) == "--updated --on --minimized --by-itself" && !AppIds.Args.ForUpdate("--on", true, false).Contains("by-itself"), "");
        Exception? erro = null;
        var resultados = new List<(string, bool, string)>();
        var th = new Thread(() =>
        {
            try
            {
                MainWindow Nova(Settings s) { var w = TentarMaisTardeTests.JanelaComAvisos(); Poe(w, "_s", s); Poe(w, "_demo", true); return w; }
                var guardado = new Settings();
                var fechada = Nova(guardado);
                Poe(fechada, "_closingDone", true);   // fecha-se antes de alguém olhar
                var nada = TentarMaisTardeTests.Avisa(fechada, () => Chama<Task>(fechada, "SayUpdatedByItself", AppInfo.Version).Wait());
                resultados.Add(("Diz depois: fechada antes de alguém ver, não disse nada e ficou escrito", nada == null && guardado.UpdatedToSay == AppInfo.Version, guardado.UpdatedToSay ?? "null"));

                bool VaiDizer(MainWindow w, params string[] args) => Chama<bool>(w, "HasUpdatedToSay", (object)args);
                var seguinte = Nova(guardado);
                resultados.Add(("Diz depois: o arranque seguinte vai dizê-lo; o da própria atualização diz o seu, não os dois", VaiDizer(seguinte) && !VaiDizer(Nova(guardado), AppIds.Args.ByItself), ""));
                var disse = TentarMaisTardeTests.Avisa(seguinte, () => Chama<object>(seguinte, "SayUpdatedNow", AppInfo.Version));
                resultados.Add(("Diz depois: di-lo com o botão do que mudou, e a nota sai", disse?.Text.Contains(AppInfo.Version) == true && disse.ActionText == "What changed" && guardado.UpdatedToSay == null, $"{disse?.Text} {guardado.UpdatedToSay}"));
                resultados.Add(("Diz depois: e não volta a dizer", !VaiDizer(Nova(guardado)), ""));

                var velho = new Settings { UpdatedToSay = "0.0.1" };
                resultados.Add(("Diz depois: já noutra versão, a nota antiga sai calada", !VaiDizer(Nova(velho)) && velho.UpdatedToSay == null, velho.UpdatedToSay ?? "null"));
            }
            catch (Exception ex) { erro = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Diz depois: os cenários da janela correram até ao fim", erro == null, erro?.ToString() ?? "");
        foreach (var (n, ok, d) in resultados) check(n, ok, d);
    }

    // ------------------------------------------------------------ As regiões ficam bloqueadas durante a troca

    static void Regioes(Action<string, bool, string> check)
    {
        var antes = NetworkBroker.Current;
        var firewall = new Correcoes123RedeTests.Gravador();
        Exception? erro = null;
        bool cancelado = true, intacta = false;
        var pedidos = new List<string>();
        var th = new Thread(() =>
        {
            try
            {
                NetworkBroker.Current = firewall;
                firewall.Rules.UnionWith(RegionGames.All.Select(g => g.RuleName));
                var w = TentarMaisTardeTests.Janela();
                Poe(w, "_s", new Settings { CleanupOnExit = true });
                Chama<object>(w, "PrepareExitForUpdate");   // o que a app faz antes de a cópia nova arrancar: é ele que marca o fecho
                var e = new System.ComponentModel.CancelEventArgs();
                Chama<object>(w, "OnClosing", w, e);
                cancelado = e.Cancel;
                pedidos = firewall.Seen();
                intacta = RegionGames.All.All(g => firewall.Rules.Contains(g.RuleName));
            }
            catch (Exception ex) { erro = ex; }
            finally { NetworkBroker.Current = antes; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Regiões: a cópia antiga fecha para a troca sem tirar nenhuma regra, mesmo com Turn off when closing", erro == null && !cancelado && pedidos.Count == 0 && intacta, erro?.ToString() ?? string.Join(", ", pedidos));
        check("Regiões: a cópia nova encontra a regra pelo mesmo nome, e desligar a proteção não a tira",
            RegionGames.All.All(g => Firewall.IsRegionRule(g.RuleName, g) && !Firewall.RulesToRemove(keepRegions: true).Contains(g.RuleName)), "");
    }

    // ------------------------------------------------------------ A cópia antiga não grava por cima da nova

    static void NaoGravaPorCima(Action<string, bool, string> check)
    {
        var ficheiro = Paths.File(AppIds.Files.Settings);
        var havia = File.Exists(ficheiro) ? File.ReadAllBytes(ficheiro) : null;
        var ro = Paths.ReadOnly;
        Exception? erro = null;
        string antes = "", depois = "", voltou = "";
        var th = new Thread(() =>
        {
            try
            {
                Paths.ReadOnly = false;
                Paths.Ensure();
                string Lido() => Store.Load(ficheiro, () => new Settings()).Language ?? "";
                void Grava(MainWindow w) { try { Chama<object>(w, "SaveSettings"); } catch (TargetInvocationException) { } }
                var antiga = TentarMaisTardeTests.Janela();
                var s = new Settings { DataMonthBytes = 5, Language = "de" };
                Poe(antiga, "_s", s);
                Chama<object>(antiga, "HandOver");
                antes = Lido();   // o que só estava em memória já lá está quando a nova lê
                File.WriteAllText(ficheiro, "{\"Language\":\"pl\"}");   // a nova grava as suas
                s.Language = "tr";
                Grava(antiga);
                depois = Lido();
                Chama<object>(antiga, "TakeBack");   // a nova não arrancou: a antiga volta a gravar
                Grava(antiga);
                voltou = Lido();
            }
            catch (Exception ex) { erro = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Paths.ReadOnly = ro;
        try { if (havia == null) File.Delete(ficheiro); else File.WriteAllBytes(ficheiro, havia); } catch { }
        check("Passagem: a antiga grava o que tem antes de a nova arrancar", erro == null && antes == "de", erro?.ToString() ?? antes);
        check("Passagem: depois disso não grava nada por cima do que a nova gravou", depois == "pl", depois);
        check("Passagem: se a nova não arrancar, a antiga volta a gravar", voltou == "tr", voltou);
        JogadoresMarcados(check);
        // Pelo código: esta linha só corre com um exe que o Windows recusou e com o GitHub a responder
        var tenta = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.UpdateRetry.cs"));
        check("Passagem: é por aí que a app passa antes de arrancar uma versão sem clique", tenta.Contains("{ state = LeaveForNew(HandOver); return true; }") && tenta.Contains("Updater.Install(sha, () => state, null,") && !tenta.Contains("PrepareExitForUpdate)"), "");
    }

    /// <summary>O «visto pela última vez» dos jogadores marcados fica até 10 minutos por gravar: vai para o disco antes de a nova o ler.</summary>
    static void JogadoresMarcados(Action<string, bool, string> check)
    {
        var ficheiro = Paths.File("flags.json");
        var havia = File.Exists(ficheiro) ? File.ReadAllBytes(ficheiro) : null;
        var ro = Paths.ReadOnly;
        Exception? erro = null;
        bool antes = false, depois = false;
        var th = new Thread(() =>
        {
            try
            {
                Paths.ReadOnly = false;
                Paths.Ensure();
                File.WriteAllText(ficheiro, "[]");
                var antiga = TentarMaisTardeTests.Janela();
                Poe(antiga, "_flags", new System.Collections.ObjectModel.ObservableCollection<PlayerFlag> { new() { Name = "por gravar" } });
                Poe(antiga, "_seenDirty", true);
                Chama<object>(antiga, "HandOver");
                antes = File.ReadAllText(ficheiro).Contains("por gravar");
                File.WriteAllText(ficheiro, "[]");   // a nova grava a sua lista
                Poe(antiga, "_seenDirty", true);
                try { Chama<object>(antiga, "SaveSeenOnClose"); } catch (TargetInvocationException) { }   // o que o fecho da janela faz
                depois = File.ReadAllText(ficheiro) == "[]";
            }
            catch (Exception ex) { erro = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Paths.ReadOnly = ro;
        try { if (havia == null) File.Delete(ficheiro); else File.WriteAllBytes(ficheiro, havia); } catch { }
        check("Passagem: os jogadores marcados por gravar vão para o disco antes de a nova arrancar", erro == null && antes, erro?.ToString() ?? "");
        check("Passagem: e ao fechar a antiga já não os grava por cima dos da nova", depois, "");
    }

    // ------------------------------------------------------------ Uma descarga de cada vez: o clique manda

    static void UmaDeCadaVez(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("uma-vez-").FullName;
        var novo = Path.Combine(dir, "Pickroute.new.exe");
        try
        {
            Lento.Bytes = 0;
            var sozinha = Updater.Download(Sha256ErradoTests.Certa, null, default, new Lento(), novo, byItself: true);
            for (var i = 0; i < 500 && Lento.Bytes == 0; i++) Thread.Sleep(10);
            var outra = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Lento(), novo, byItself: true).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
            check("Uma de cada vez: a app não começa outra descarga por cima da dela", outra is OperationCanceledException && !sozinha.IsCompleted, outra?.GetType().Name ?? "começou");
            var clique = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Sha256ErradoTests.GitHub("um exe trocado"), novo).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult());
            var parou = Erro(() => sozinha.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult());
            check("Uma de cada vez: um clique em Update pára a da app e segue com a sua, até à verificação", clique is InvalidDataException && clique.Message.Contains("SHA-256") && parou is OperationCanceledException,
                $"clique {clique?.GetType().Name} {clique?.Message}, da app {parou?.GetType().Name}");
            var seguinte = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Sha256ErradoTests.GitHub("um exe trocado"), novo, byItself: true).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult());
            check("Uma de cada vez: depois de acabarem, a seguinte começa", seguinte is InvalidDataException && Directory.GetFiles(dir).Length == 0, seguinte?.Message ?? "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ Entre a descarga e a instalação, o GitHub já diz outra coisa

    /// <summary>O que o GitHub responde na hora de instalar, com estas releases.</summary>
    static Updater.Release Responde(params string[] releases) => UpdateAuto.Find(new Lista("[" + string.Join(",", releases) + "]", Saiu.AddDays(9))).GetAwaiter().GetResult();

    static void Retirada(Action<string, bool, string> check)
    {
        void R(string nome, Step quer, Updater.Release github)
        {
            var pergunta = UpdateRetry.Decide(Guardada, Bom, null, github);
            var instala = UpdateRetry.Decide(Guardada, Bom with { Accepted = true }, null, github);
            check("Retirada: " + nome, pergunta == quer && instala == (quer == Step.Ask ? Step.Install : quer), $"{pergunta} {instala} {github?.Version}");
        }
        var nova = Release("99.1.0", Saiu);
        var velha = Release("1.2.6", Saiu.AddDays(-5));
        R("ainda lá está, instala-se", Step.Ask, Responde(nova, velha));
        R("foi apagada, já não se instala", Step.Forget, Responde(velha));
        R("passou a rascunho, já não se instala", Step.Forget, Responde(nova.Replace("\"draft\":false", "\"draft\":true"), velha));
        R("voltou a ser de teste, já não se instala", Step.Forget, Responde(Release("99.1.0", Saiu, teste: true), velha));
        R("ficou sem a assinatura, já não se instala", Step.Forget, Responde(nova.Replace("Pickroute.exe.sha256.sig\",\"browser", "outra.sig\",\"browser"), velha));
        R("saiu outra por cima, essa é que se instala depois", Step.Forget, Responde(Release("99.1.1", Saiu.AddDays(1)), nova));
        R("o exe foi trocado há duas horas, espera outra vez as 24 h", Step.Wait, Responde(Release("99.1.0", Saiu, exe: Saiu.AddDays(9).AddHours(-2)), velha));
        check("Retirada: sem nenhuma release, não há o que instalar", Responde() == null, "");

        // Outra versão com a assinatura verdadeira da 1.2.5: a assinatura leva o número da versão, por isso não passa
        var dir = Directory.CreateTempSubdirectory("retirada-").FullName;
        try
        {
            var novo = Path.Combine(dir, "Pickroute.new.exe");
            var disfarcada = Sha256ErradoTests.Certa with { Version = "99.1.0" };
            var e = Erro(() => Updater.Download(disfarcada, null, default, new Sha256ErradoTests.GitHub("x"), novo).GetAwaiter().GetResult());
            var e2 = Erro(() => Updater.CheckKept(disfarcada, default, new Sha256ErradoTests.GitHub("x"), novo).GetAwaiter().GetResult());
            check("Retirada: uma versão antiga com um número novo não passa a assinatura, nem na descarga nem antes de instalar",
                UpdateFailure.Of(e!) == UpdateFailKind.NotVerified && UpdateFailure.Of(e2!) == UpdateFailKind.NotVerified && Directory.GetFiles(dir).Length == 0 && UpdateAuto.GivesUp(e!, 1), $"{e?.Message} | {e2?.Message}");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ Só versões estáveis, também com Get test versions

    static void SoEstaveis(Action<string, bool, string> check)
    {
        var teste = Release("99.2.0-beta.1", Saiu, teste: true);
        var estavel = Release("99.1.0", Saiu);
        check("Só estáveis: com uma de teste mais nova no GitHub, a automática escolhe a estável", Responde(teste, estavel) is { Version: "99.1.0", Test: false }, Responde(teste, estavel)?.Version ?? "nada");
        check("Só estáveis: só com versões de teste, nada", Responde(teste) == null, "");
        check("Só estáveis: uma marcada como de teste com número de estável também não", Responde(Release("99.3.0", Saiu, teste: true)) == null, "");
        check("Só estáveis: a de teste sabida pela procura diária não faz esquecer nem trava a estável guardada",
            UpdateRetry.Decide(Guardada, Bom, null, Responde(teste, estavel)) == Step.Ask, "");
    }

    // ------------------------------------------------------------ Falhou: a app desiste dessa versão, di-lo uma vez e não anda às voltas

    static void Desiste(Action<string, bool, string> check)
    {
        var parada = UpdateAuto.Stop("99.1.0", Agora);
        D("uma versão de que a app desistiu não se tenta, com tudo a favor", Step.Wait, parada, Bom);
        D("nem com o sim do Windows na mão", Step.Wait, parada, Bom with { Accepted = true }, NoGitHub);
        D("nem meses depois, nem com o relógio atrasado", Step.Wait, parada, Bom with { NowUtc = Agora.AddDays(300) });
        D("nem com o relógio atrasado anos", Step.Wait, parada, Bom with { NowUtc = Agora.AddYears(-2) });
        D("uma mais nova limpa a nota, e segue o caminho dela", Step.Forget, parada, Bom, sabida: "99.2.0");
        D("instalada à mão, a nota sai", Step.Forget, parada, Bom with { Current = "99.1.0" });
        void D(string nome, Step quer, UpdateRetry.Kept k, UpdateRetry.Moment m, Updater.Release? github = null, string? sabida = null) =>
            check("Desiste: " + nome, UpdateRetry.Decide(k, m, sabida!, github!) == quer, UpdateRetry.Decide(k, m, sabida!, github!).ToString());
        check("Desiste: o exe dela não fica guardado", !UpdateRetry.KeepsExe(parada, "1.2.6", Agora) && UpdateRetry.AtStart(parada, "1.2.6", Agora) == Step.Wait, "");

        static Exception Em(UpdateStep passo, Exception ex) => UpdateFailure.Mark(ex, passo);
        foreach (var (nome, ex, vezes) in new[]
        {
            ("não passou a verificação", Em(UpdateStep.Check, new InvalidDataException("x")), 1),
            ("a versão antiga não voltou ao seu nome", new Updater.RollbackFailedException("a", "b", new IOException("x")), 1),
            ("uma política de grupo bloqueia", Em(UpdateStep.Start, new System.ComponentModel.Win32Exception(1260)), 1),
            ("o Windows negou o acesso", Em(UpdateStep.Swap, new IOException("x", unchecked((int)0x80070005))), UpdateAuto.TriesFor),
            ("um erro qualquer", Em(UpdateStep.Swap, new Exception("x")), UpdateAuto.TriesFor),
        })
            check($"Desiste: {nome}: à {vezes}.ª vez, não antes", UpdateAuto.GivesUp(ex, vezes) && (vezes == 1 || !UpdateAuto.GivesUp(ex, vezes - 1)), UpdateFailure.Of(ex).ToString());
        check("Desiste: uma recusa que o Windows pode retirar não conta aqui: tem os 7 dias", !UpdateAuto.GivesUp(Em(UpdateStep.Start, new System.ComponentModel.Win32Exception(4551)), 14), "");
        check("Desiste: uma descarga que falha volta em 1 h, e à terceira seguida só em 12 h", UpdateAuto.AfterFailure(1) == TimeSpan.FromHours(1) && UpdateAuto.AfterFailure(2) == TimeSpan.FromHours(1)
            && UpdateAuto.AfterFailure(3) == TimeSpan.FromHours(12) && UpdateAuto.AfterFailure(9) == TimeSpan.FromHours(12), "");

        // Na janela: diz-se uma vez, e as voltas seguintes não dizem nem tentam nada
        Exception? erro = null;
        var resultados = new List<(string, bool, string)>();
        var th = new Thread(() =>
        {
            try
            {
                var w = TentarMaisTardeTests.JanelaComAvisos();
                Poe(w, "_s", new Settings { UpdateInstall = UpdateInstall.Automatic });
                Poe(w, "_demo", true);
                UpdateRetry.Forget();
                var toast = TentarMaisTardeTests.Avisa(w, () => Chama<object>(w, "StopAuto", "99.1.0", "teste", true));
                var nota = UpdateRetry.Read();
                resultados.Add(("Desiste: a janela di-lo com um aviso, e diz o que fazer", toast is { Tone: "Warn" } && toast.Text == UpdateRetry.GaveUpSays("99.1.0") && nota is { Stopped: true, Version: "99.1.0" }, toast?.Text ?? ""));
                var sino = (NoticeCenter)w.GetType().GetField("_notices", Inst)!.GetValue(w)!;
                var antes = sino.Items.Count;
                var aberta = Environment.TickCount64 - (long)TimeSpan.FromHours(1).TotalMilliseconds;
                for (var i = 0; i < 3; i++) Chama<Task>(w, "RetryBlockedUpdate", aberta).Wait(TimeSpan.FromSeconds(5));
                resultados.Add(("Desiste: as voltas seguintes não dizem nem mexem em nada", sino.Items.Count == antes && UpdateRetry.Read() == nota, $"{antes} {sino.Items.Count}"));
            }
            catch (Exception ex) { erro = ex; }
            finally { UpdateRetry.Forget(); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Desiste: o cenário da janela correu até ao fim", erro == null, erro?.ToString() ?? "");
        foreach (var (n, ok, d) in resultados) check(n, ok, d);
    }

    // ------------------------------------------------------------ A escolha manda, e tudo o que tem de estar certo ao mesmo tempo

    // Antes do NoGitHub: os campos estáticos ganham valor pela ordem em que estão escritos, e depois dele a data seria a do ano 1
    static readonly DateTimeOffset Saiu = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    static readonly DateTime Agora = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
    static readonly UpdateRetry.Kept Guardada = new("99.1.0", new string('a', 64), Agora.AddHours(-3), Agora.AddHours(-3), 0, Auto: true);
    static readonly Updater.Release NoGitHub = Updater.FromTag("v99.1.0") with { Since = Saiu, AnsweredAt = Saiu.AddDays(2) };
    /// <summary>Tudo a favor: a app aberta há 6 min sem nada a decorrer, em casa, com a automática escolhida.</summary>
    static readonly UpdateRetry.Moment Bom = new(Agora, "1.2.6", TimeSpan.FromMinutes(6), null, true, false, true, Automatic: true, OnHomeNet: true);

    static void Decisao(Action<string, bool, string> check)
    {
        void D(string nome, Step quer, UpdateRetry.Moment m, Updater.Release? github = null, string? sabida = null, UpdateRetry.Kept? k = null)
        {
            var deu = UpdateRetry.Decide(k ?? Guardada, m, sabida!, github!);
            check("Sozinha: " + nome, deu == quer, deu.ToString());
        }
        check("Sozinha: a versão do teste saiu há dois dias", NoGitHub.Since == Saiu && UpdateAuto.Wait(NoGitHub) == TimeSpan.FromHours(-24), $"{NoGitHub.Since:u}");
        D("com tudo certo, pergunta ao GitHub e ao Windows", Step.Ask, Bom);
        D("com o GitHub a confirmar, segue", Step.Ask, Bom, NoGitHub);
        D("e com o sim do Windows, instala", Step.Install, Bom with { Accepted = true }, NoGitHub);
        D("com o sim do Windows mas sem a resposta do GitHub desta vez, não", Step.Wait, Bom with { Accepted = true });
        // Cada condição que falha, sozinha, chega; antes de perguntar e com o sim do Windows na mão
        foreach (var (nome, m, quer) in new (string, UpdateRetry.Moment, Step)[]
        {
            ("a escolha voltou para Ask me first", Bom with { Automatic = false }, Step.Forget),
            ("a procura de atualizações foi desligada", Bom with { CheckUpdates = false }, Step.Forget),
            ("com um jogo aberto ou uma janela em ecrã inteiro", Bom with { GameOpen = true }, Step.Wait),
            ("com a app em uso ou alguma coisa a decorrer", Bom with { Quiet = false }, Step.Wait),
            ("fora da internet de casa", Bom with { OnHomeNet = false }, Step.Wait),
            ("a app acabou de abrir", Bom with { Open = TimeSpan.FromMinutes(4) }, Step.Wait),
        })
        {
            D(nome + ", não pergunta", quer, m);
            D(nome + ", com o sim do Windows, não instala", quer, m with { Accepted = true }, NoGitHub);
        }
        foreach (var (nome, r) in new[]
        {
            ("saiu há menos de 24 h", NoGitHub with { AnsweredAt = Saiu.AddHours(23) }), ("o GitHub não disse quando saiu", NoGitHub with { Since = null }),
            ("o GitHub não disse que horas são", NoGitHub with { AnsweredAt = null }), ("é uma versão de teste", NoGitHub with { Test = true }),
        })
        {
            D(nome + ", espera", Step.Wait, Bom, r);
            D(nome + ", com o sim do Windows, não instala", Step.Wait, Bom with { Accepted = true }, r);
        }
        D("o Moment por preencher não instala nada (as duas condições novas são não por omissão)", Step.Forget, new(Agora, "1.2.6", TimeSpan.FromHours(1), null, true, false, true, Accepted: true), NoGitHub);
        D("com a proteção sempre ligada fica guardada, mesmo ao fim de semanas", Step.Wait, Bom with { NowUtc = Agora.AddDays(30), Quiet = false });
        D("e ainda tenta quando deixar de estar", Step.Ask, Bom with { NowUtc = Agora.AddDays(30) });
        var tentada = Guardada with { First = Agora.AddHours(-1), Last = Agora.AddHours(-1), Tries = 1 };
        D("recusada pelo Windows há uma hora, espera as 12 h", Step.Wait, Bom, k: tentada);
        D("e pergunta às 12 h", Step.Ask, Bom with { NowUtc = Agora.AddHours(11) }, k: tentada);
        D("recusada durante 7 dias, desiste", Step.GiveUp, Bom with { NowUtc = Agora.AddDays(8) }, k: tentada);
        D("uma aceite com clique não precisa da escolha nem das 24 h, como antes", Step.Install, new(Agora, "1.2.6", TimeSpan.FromMinutes(6), null, true, false, true, Accepted: true),
            NoGitHub with { Since = null }, k: Guardada with { Auto = false, Tries = 1 });
        check("Sozinha: o exe fica cá no arranque seguinte, à espera do momento certo", UpdateRetry.KeepsExe(Guardada, "1.2.6", Agora) && !UpdateRetry.KeepsExe(Guardada, "99.1.0", Agora), "");

        var f = Path.Combine(Path.GetTempPath(), "sozinha-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            check("Sozinha: guarda-se e lê-se ainda sem tentativas; uma aceite com clique sem tentativas continua a não valer",
                UpdateRetry.Write(Guardada, f) && UpdateRetry.Read(f) == Guardada && UpdateRetry.Write(Guardada with { Auto = false }, f) && UpdateRetry.Read(f) == null, "");
        }
        finally { try { File.Delete(f); } catch { } }

        // O que se pode descarregar, e quando se volta a ver
        check("Sozinha: só se descarrega uma estável, mais nova, com os três ficheiros e com 24 h", UpdateAuto.MayDownload(NoGitHub, "1.2.6") && !UpdateAuto.MayDownload(NoGitHub, "99.1.0")
            && !UpdateAuto.MayDownload(NoGitHub, "99.2.0") && !UpdateAuto.MayDownload(NoGitHub with { Test = true }, "1.2.6") && !UpdateAuto.MayDownload(NoGitHub with { SigUrl = null }, "1.2.6")
            && !UpdateAuto.MayDownload(NoGitHub with { ShaUrl = null }, "1.2.6") && !UpdateAuto.MayDownload(NoGitHub with { AnsweredAt = Saiu.AddHours(5) }, "1.2.6") && !UpdateAuto.MayDownload(null!, "1.2.6"), "");
        check("Sozinha: sem uma versão nova sabida não se pergunta ao GitHub; uma de teste sabida não conta", UpdateAuto.WorthAsking("99.1.0", false, false, "1.2.6")
            && !UpdateAuto.WorthAsking(null!, false, false, "1.2.6") && !UpdateAuto.WorthAsking("1.2.6", false, false, "1.2.6") && !UpdateAuto.WorthAsking("99.1.0", true, false, "1.2.6") && UpdateAuto.WorthAsking("99.1.0", true, true, "1.2.6"), "");
        check("Sozinha: a uma versão de há 20 h volta-se daqui a 4 h; nos outros casos, em 12 h", UpdateAuto.LookAgain(NoGitHub with { AnsweredAt = Saiu.AddHours(20) }, "1.2.6") == TimeSpan.FromMinutes(241)
            && UpdateAuto.LookAgain(NoGitHub with { AnsweredAt = Saiu.AddHours(1) }, "1.2.6") == UpdateAuto.NothingFor && UpdateAuto.LookAgain(null!, "1.2.6") == UpdateAuto.NothingFor
            && UpdateAuto.LookAgain(NoGitHub with { Since = null }, "1.2.6") == UpdateAuto.NothingFor, "");
    }

    // ------------------------------------------------------------ Na janela: nunca durante um jogo, também entre a decisão e a troca

    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static void Poe(object o, string nome, object? v) => o.GetType().GetField(nome, Inst)!.SetValue(o, v);
    static T Chama<T>(object o, string nome, params object?[] a) => (T)o.GetType().GetMethods(Inst).Single(m => m.Name == nome && m.GetParameters().Length == a.Length).Invoke(o, a)!;

    static void NaJanela(Action<string, bool, string> check)
    {
        Exception? erro = null;
        var th = new Thread(() => { try { Jogos(check); } catch (Exception ex) { erro = ex; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Sozinha: os cenários da janela correram até ao fim", erro == null, erro?.ToString() ?? "");
    }

    static void Jogos(Action<string, bool, string> check)
    {
        // Uma janela escondida, em demo (nada se grava nem se abre), com a automática escolhida e em casa
        var w = TentarMaisTardeTests.Janela();
        var s = new Settings { UpdateInstall = UpdateInstall.Automatic, CheckUpdates = true };
        Poe(w, "_s", s);
        Poe(w, "_demo", true);
        Poe(w, "_onHomeNet", true);
        var aberta = Environment.TickCount64 - (long)TimeSpan.FromMinutes(6).TotalMilliseconds;
        var agora = DateTime.UtcNow;
        var guardada = Guardada with { First = agora, Last = agora, Tries = 1 };
        bool Pode(UpdateRetry.Kept? k = null) => Chama<bool>(w, "MayInstall", k ?? guardada, aberta, NoGitHub);

        var dir = Directory.CreateTempSubdirectory("jogos-").FullName;
        string app = Path.Combine(dir, "Pickroute.exe"), novo = Path.Combine(dir, "Pickroute.new.exe"), velho = app + ".old";
        var (jogos, frente) = (RegionGame.Look, FullScreen.Front);
        // Uma janela do tamanho do ecrã que nunca se mostra: só serve de "a que está à frente"
        using var inteira = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("ecrã inteiro de teste")
        {
            WindowStyle = unchecked((int)0x80000000), PositionX = 0, PositionY = 0,
            Width = GetSystemMetrics(0), Height = GetSystemMetrics(1),
        });
        try
        {
            string? aberto = null;
            RegionGame.Look = n => n == aberto;
            FullScreen.Front = () => IntPtr.Zero;
            check("Sozinha: sem nenhum jogo, a janela deixa instalar", Pode(), "");
            check("Sozinha: a janela de teste conta como ecrã inteiro", FullScreen.Is(inteira.Handle), "");

            var casos = RegionGames.All.Select(g => (Nome: g.Name, Abre: (Action)(() => aberto = Path.GetFileNameWithoutExtension(g.Exe))))
                .Append((Nome: "outra janela em ecrã inteiro", Abre: () => FullScreen.Front = () => inteira.Handle)).ToList();
            check("Sozinha: os três jogos estão nos casos", new[] { "CS2", "Dota 2", "Deadlock" }.All(n => casos.Any(c => c.Nome == n)), string.Join(", ", casos.Select(c => c.Nome)));
            void Fecha() { aberto = null; FullScreen.Front = () => IntPtr.Zero; }

            foreach (var auto in new[] { true, false })
            foreach (var (nome, abre) in casos)
            {
                var k = guardada with { Auto = auto };
                var qual = auto ? "" : " (uma aceite com clique que o Windows tinha recusado)";
                Fecha();
                abre();
                check($"Nunca durante um jogo: com {nome} não se instala" + qual, !Pode(k), "");

                // Abre em cada momento entre a decisão e a troca
                foreach (var quando in new[] { "enquanto se pergunta ao Windows", "logo depois da decisão, com a troca a começar" })
                {
                    Fecha();
                    foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                    File.WriteAllText(app, "a versão antiga");
                    File.WriteAllText(novo, "a versão nova");
                    var sha = Updater.Sha256Of(novo);
                    var (arranques, decidiu) = (0, false);
                    Updater.InstallAt(app, novo, velho, sha, new(
                        _ => { if (quando[0] == 'e') abre(); return 0; }, [], _ => { }, (_, _) => { }, () => arranques++,
                        (_, _) => { abre(); return true; }, () => decidiu = Pode(k), () => Pode(k)));
                    check($"Nunca durante um jogo: {nome} abre {quando}: a app antiga fica e nada arranca" + qual,
                        decidiu == (quando[0] == 'l') && arranques == 0 && File.ReadAllText(app) == "a versão antiga" && !File.Exists(velho) && Updater.KeptMatches(novo, sha).GetAwaiter().GetResult(),
                        $"decidiu {decidiu}, arranques {arranques}, {string.Join(", ", Directory.GetFiles(dir).Select(f => Path.GetFileName(f) + "=" + File.ReadAllText(f)))}");
                }
            }
            Fecha();
            {
                foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                File.WriteAllText(app, "a versão antiga");
                File.WriteAllText(novo, "a versão nova");
                var arranques = 0;
                Updater.InstallAt(app, novo, velho, Updater.Sha256Of(novo), new(_ => 0, [], _ => { }, (_, _) => { }, () => arranques++, (_, _) => true, () => Pode(), () => Pode()));
                check("Nunca durante um jogo: sem jogo nenhum, o mesmo caminho instala e arranca", arranques == 1 && File.ReadAllText(app) == "a versão nova", "");
            }

            // A janela lê a escolha na hora
            s.UpdateInstall = UpdateInstall.AskFirst;
            check("Sozinha: mudar para Ask me first a meio impede logo a instalação", !Pode(), "");
            s.UpdateInstall = UpdateInstall.Automatic;
            s.CheckUpdates = false;
            check("Sozinha: desligar a procura a meio também", !Pode(), "");
            s.CheckUpdates = true;
            Poe(w, "_protOn", true);
            check("Sozinha: com a proteção ligada não", !Pode(), "");
            Poe(w, "_protOn", false);
            Poe(w, "_onHomeNet", false);
            check("Sozinha: fora de casa não, na janela também", !Pode(), "");
            Poe(w, "_onHomeNet", true);
            (s.UpdateLatest, s.UpdateLatestTest) = ("99.2.0-beta.1", true);
            check("Sozinha: uma versão de teste mais nova não trava a estável", Pode(), "");
            (s.UpdateLatest, s.UpdateLatestTest) = ("99.2.0", false);
            check("Sozinha: uma estável mais nova trava, essa vem a seguir", !Pode(), "");
            (s.UpdateLatest, s.UpdateLatestTest) = (null!, false);

            // A descarga
            bool Cabe() => Chama<bool>(w, "FetchFits");
            check("Sozinha: a descarga cabe com a app sossegada, e também com a proteção ligada", Cabe() && Com("_protOn", Cabe), "");
            foreach (var campo in new[] { "_updating", "_removing", "_closingDone", "_closeBusy", "_ntRunning", "_changingIp" })
                check($"Sozinha: com {campo} não se descarrega, e uma descarga a meio pára", !Com(campo, Cabe), "");
            foreach (var (nome, abre) in casos)
            {
                Fecha();
                abre();
                check($"Nunca durante um jogo: com {nome} também não se descarrega", !Cabe(), "");
            }
            bool Com(string campo, Func<bool> f) { Poe(w, campo, true); try { return f(); } finally { Poe(w, campo, false); } }
        }
        finally
        {
            (RegionGame.Look, FullScreen.Front) = (jogos, frente);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetSystemMetrics(int i);

    // ------------------------------------------------------------ Um link no lugar do exe

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, byte[] dentro, int nDentro, IntPtr fora, int nFora, out int n, IntPtr o);

    /// <summary>
    /// Faz do ficheiro um ponto de desvio, o que um link simbólico é para o Windows. Criar um link simbólico pede admin ou o modo de
    /// programador; um ponto de desvio com uma etiqueta própria não, e para a app é o mesmo (FileAttributes.ReparsePoint).
    /// </summary>
    static void FazLink(string f)
    {
        if (!File.Exists(f)) File.WriteAllText(f, "");
        using var h = File.OpenHandle(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[8 + 16 + 4];
        BitConverter.GetBytes(0x00000777u).CopyTo(b, 0);   // uma etiqueta que não é da Microsoft
        BitConverter.GetBytes((ushort)4).CopyTo(b, 4);     // 4 bytes de dados, depois do GUID
        new Guid("5b2f0a7e-6c1d-4d0e-9a35-0d6f3f1c7a21").ToByteArray().CopyTo(b, 8);
        if (!DeviceIoControl(h, 0x000900A4, b, b.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))   // FSCTL_SET_REPARSE_POINT
            throw new System.ComponentModel.Win32Exception();
    }

    static void Links(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("links-").FullName;
        string app = Path.Combine(dir, "Pickroute.exe"), novo = Path.Combine(dir, "Pickroute.new.exe"), velho = app + ".old", parte = novo + ".part";
        var arranques = 0;
        Updater.InstallSteps Passos(Action? aMeio = null) => new(_ => 0, [], _ => { }, (_, _) => { }, () => arranques++, (_, _) => { aMeio?.Invoke(); return true; });
        void Comeca() { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); File.WriteAllText(app, "a versão antiga"); arranques = 0; }
        bool Intacta() => !Paths.IsLink(app) && File.ReadAllText(app) == "a versão antiga" && arranques == 0;
        try
        {
            Comeca();
            FazLink(novo);
            check("Links: o do teste é um para a app", Paths.IsLink(novo) && !Paths.IsLink(app), "");
            check("Links: um link no lugar do exe guardado não passa, e não rebenta", Erro(() => { if (Updater.KeptMatches(novo, "x").GetAwaiter().GetResult()) throw new Exception("passou"); }) == null, "");
            var e = Erro(() => Updater.InstallAt(app, novo, velho, new string('a', 64), Passos()));
            check("Links: um link no lugar do exe descarregado não se instala, e conta como não verificado", UpdateFailure.Of(e!) == UpdateFailKind.NotVerified && Intacta(), e?.ToString() ?? "sem erro");

            Comeca();
            File.WriteAllText(novo, "a versão nova");
            var sha = Updater.Sha256Of(novo);
            e = Erro(() => Updater.InstallAt(app, novo, velho, sha, Passos(() => { File.Delete(novo); FazLink(novo); })));
            check("Links: posto lá depois da verificação, com a troca a começar, também não, e a app antiga volta", UpdateFailure.Of(e!) == UpdateFailKind.NotVerified && Intacta(), e?.ToString() ?? "sem erro");

            // Na descarga: o link sai e escreve-se um ficheiro novo, nunca através dele
            Comeca();
            FazLink(parte);
            var alvo = Path.Combine(dir, "alvo.txt");
            File.WriteAllText(alvo, "não mexer");
            e = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Sha256ErradoTests.GitHub("um exe trocado"), novo).GetAwaiter().GetResult());
            check("Links: um link à espera da descarga é tirado e a descarga segue num ficheiro novo (aqui recusada só pelo SHA-256)",
                e is InvalidDataException && e.Message.Contains("SHA-256") && !File.Exists(parte) && !File.Exists(novo) && File.ReadAllText(alvo) == "não mexer", e?.ToString() ?? "sem erro");
            // E com um link simbólico a sério, onde este Windows deixa fazer um: o alvo fica como estava
            if (Erro(() => File.CreateSymbolicLink(parte, alvo)) == null)
            {
                e = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Sha256ErradoTests.GitHub("um exe trocado"), novo).GetAwaiter().GetResult());
                check("Links: a descarga não escreve no alvo de um link simbólico", e is InvalidDataException && File.ReadAllText(alvo) == "não mexer", File.ReadAllText(alvo));
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ Só pela internet de casa, sem limite

    static Adapter Placa(int i, bool telemovel = false, bool vpn = false, bool wifi = false) => new() { Index = i, Name = "placa " + i, Up = true, LocalIp = "192.0.2." + i, Gateway = "192.0.2.1", IsPhone = telemovel, IsVpn = vpn, IsWifi = wifi };

    static GuardReport Rede(int saida, int telemovel = -1, bool tudoPeloTelemovel = false, params Adapter[] placas) =>
        new() { Adapters = placas.ToList(), PcDefaultIndex = saida, PhoneIndex = telemovel, PcDefaultIsEgress = tudoPeloTelemovel };

    static void RedeDeCasa(Action<string, bool, string> check)
    {
        void R(string nome, bool quer, GuardReport? rep, int agora, uint? custo) =>
            check("Rede de casa: " + nome, HomeNet.Ok(rep!, agora, custo) == quer, $"{agora} custo {custo?.ToString("x") ?? "?"}");
        var casa = Placa(5);
        var tel = Placa(9, telemovel: true);
        R("o cabo de casa, sem limite, sim", true, Rede(5, placas: casa), 5, 1);
        R("com o telemóvel ligado para os jogos, o PC continua por casa, sim", true, Rede(5, 9, placas: [casa, tel]), 5, 1);
        // Tudo o que o Windows pode dizer além de "sem limite" (NLM_CONNECTION_COST), e não saber
        foreach (var c in new uint?[] { null, 0, 2, 4, 0x10001, 0x20001, 0x40001, 0x80001, 0x10002, 3 })
            R($"custo {c?.ToString("x") ?? "desconhecido"}, não", false, Rede(5, placas: casa), 5, c);
        R("o PC sai pelo telemóvel por USB (o Windows não o dá como limitado), não", false, Rede(9, 9, placas: [casa, tel]), 9, 1);
        R("nem se a app ainda não o escolheu", false, Rede(9, placas: tel), 9, 1);
        R("o PC inteiro pelo telemóvel (Whole PC), não", false, Rede(5, -1, true, casa), 5, 1);
        R("pelo hotspot do telemóvel escolhido na app (um Wi-Fi), não", false, Rede(7, 7, placas: Placa(7, wifi: true)), 7, 1);
        R("a rede mudou desde a última verificação, não", false, Rede(5, 9, placas: [casa, tel]), 9, 1);
        R("sem verificação nenhuma, não", false, null, 5, 1);
        R("sem saída para a internet, não", false, Rede(-1, placas: casa), -1, 1);
        R("por uma placa que a app não conhece, não", false, Rede(12, placas: casa), 12, 1);
        R("por uma VPN, sem telemóvel, sim", true, Rede(3, placas: [Placa(3, vpn: true), casa]), 3, 1);
        R("por uma VPN com um telemóvel ligado (não se sabe por onde sai), não", false, Rede(3, placas: [Placa(3, vpn: true), casa, tel]), 3, 1);
        R("por uma VPN com o hotspot do telemóvel escolhido, não", false, Rede(3, 7, placas: [Placa(3, vpn: true), Placa(7, wifi: true)]), 3, 1);

        // O que o Windows responde neste PC: só se lê; não se sabe o quê, mas nunca rebenta
        check("Rede de casa: a pergunta ao Windows responde ou diz que não sabe", Erro(() => HomeNet.Cost()) == null, (HomeNet.Cost()?.ToString("x") ?? "não sabe"));

        // A meio da descarga
        var tique = TimeSpan.FromMilliseconds(5);
        var perguntas = 0;
        var parado = false;
        Task<int> SemFim(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith(t => { parado = t.IsCanceled; ct.ThrowIfCancellationRequested(); return 1; }, TaskScheduler.Default);
        var saiu = Erro(() => HomeNet.While(() => Task.FromResult(++perguntas < 3), tique, SemFim).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult());
        check("Rede de casa: a descarga pára a meio quando a rede deixa de servir", saiu is OperationCanceledException && parado && perguntas == 3, $"{saiu?.GetType().Name} {perguntas}");
        var comecou = false;
        saiu = Erro(() => HomeNet.While(() => Task.FromResult(false), tique, ct => { comecou = true; return Task.FromResult(1); }).GetAwaiter().GetResult());
        check("Rede de casa: se já não serve, nem começa", saiu is OperationCanceledException && !comecou, "");
        saiu = Erro(() => HomeNet.While(() => throw new InvalidOperationException("x"), tique, ct => { comecou = true; return Task.FromResult(1); }).GetAwaiter().GetResult());
        check("Rede de casa: sem conseguir perguntar, também não", saiu is OperationCanceledException && !comecou, "");
        var n = 0;
        saiu = Erro(() => HomeNet.While(() => Task.FromResult(++n == 1), tique, ct => Task.FromResult(1)).GetAwaiter().GetResult());
        check("Rede de casa: mudou mesmo no fim, o que chegou não conta", saiu is OperationCanceledException, "");
        check("Rede de casa: sempre em casa, a descarga chega ao fim", HomeNet.While(() => Task.FromResult(true), tique, async ct => { await Task.Delay(30, ct); return 7; }).GetAwaiter().GetResult() == 7, "");

        // A descarga verdadeira, parada a meio: não fica cá o que já tinha chegado
        var dir = Directory.CreateTempSubdirectory("rede-casa-").FullName;
        try
        {
            var novo = Path.Combine(dir, "Pickroute.new.exe");
            var vezes = 0;
            saiu = Erro(() => HomeNet.While(() => Task.FromResult(++vezes < 6), TimeSpan.FromMilliseconds(100), ct => Updater.Download(Sha256ErradoTests.Certa, null, ct, new Lento(), novo))
                .WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult());
            check("Rede de casa: uma descarga parada a meio não deixa nada na pasta", saiu is OperationCanceledException && Lento.Bytes > 0 && Directory.GetFiles(dir).Length == 0,
                $"{saiu?.GetType().Name} {Lento.Bytes} bytes, {string.Join(", ", Directory.GetFiles(dir))}");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Os ficheiros verdadeiros da 1.2.5, com um exe que nunca mais acaba de chegar.</summary>
    sealed class Lento : HttpMessageHandler
    {
        public static int Bytes;
        sealed class Pinga : Stream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { await Task.Delay(10, ct); b.Span[0] = 1; Bytes++; return 1; }
            public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = req,
            Content = Sha256ErradoTests.Pequeno(req.RequestUri!.AbsoluteUri) is { } p ? new ByteArrayContent(p) : new StreamContent(new Pinga()),
        });
    }

    static Exception? Erro(Action a) { try { a(); return null; } catch (Exception ex) { return ex; } }

    // ------------------------------------------------------------ 24 horas depois de sair, pela hora do GitHub

    /// <summary>O GitHub com uma resposta da lista de releases e a hora dele.</summary>
    internal sealed class Lista(string json, DateTimeOffset? hora) : HttpMessageHandler
    {
        public readonly List<string> Pedidos = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Pedidos.Add(req.RequestUri!.AbsoluteUri);
            var r = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = req, Content = new StringContent(json, Encoding.UTF8, "application/json") };
            r.Headers.Date = hora;
            return Task.FromResult(r);
        }
    }

    /// <summary>Uma release como a API a dá. As datas a null ficam de fora.</summary>
    internal static string Release(string versao, DateTimeOffset? publicada, DateTimeOffset? mexida = null, DateTimeOffset? exe = null, DateTimeOffset? sha = null, DateTimeOffset? sig = null, bool teste = false)
    {
        static string D(string campo, DateTimeOffset? t) => t is { } v ? $",\"{campo}\":\"{v.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}\"" : "";
        string F(string nome, DateTimeOffset? t) => $"{{\"name\":\"{nome}\",\"browser_download_url\":\"https://github.com/{Updater.Repo}/releases/download/v{versao}/{nome}\",\"size\":10{D("updated_at", t)}}}";
        return $"{{\"tag_name\":\"v{versao}\",\"draft\":false,\"prerelease\":{(teste ? "true" : "false")}{D("published_at", publicada)}{D("updated_at", mexida)},"
            + $"\"assets\":[{F("Pickroute.exe", exe ?? publicada)},{F("Pickroute.exe.sha256", sha ?? publicada)},{F("Pickroute.exe.sha256.sig", sig ?? publicada)}]}}";
    }

    static void VinteEQuatroHoras(Action<string, bool, string> check)
    {
        void V(string nome, bool quer, string release, DateTimeOffset? hora)
        {
            var r = Updater.LatestFromApi(false, new Lista("[" + release + "]", hora)).GetAwaiter().GetResult();
            check("24 h: " + nome, r != null && UpdateAuto.OldEnough(r) == quer, $"desde {r?.Since:u}, agora {r?.AnsweredAt:u}");
        }
        V("23 h 59 depois de sair, não", false, Release("1.3.0", Saiu), Saiu.AddHours(24).AddMinutes(-1));
        V("24 h depois, sim", true, Release("1.3.0", Saiu), Saiu.AddHours(24));
        V("dias depois, sim", true, Release("1.3.0", Saiu), Saiu.AddDays(9));
        V("a hora do GitHub antes de ter saído (não faz sentido), não", false, Release("1.3.0", Saiu), Saiu.AddDays(-3));
        V("sem a hora do GitHub, não", false, Release("1.3.0", Saiu), null);
        V("sem a data em que saiu, não", false, Release("1.3.0", null, exe: Saiu, sha: Saiu, sig: Saiu), Saiu.AddDays(9));
        V("com a data vazia, que vem como o ano 1, não", false, Release("1.3.0", default(DateTimeOffset), exe: default(DateTimeOffset), sha: default(DateTimeOffset), sig: default(DateTimeOffset)), Saiu.AddDays(9));
        V("com a hora do GitHub no ano 1, não", false, Release("1.3.0", default(DateTimeOffset), exe: default(DateTimeOffset), sha: default(DateTimeOffset), sig: default(DateTimeOffset)), default(DateTimeOffset).AddDays(9));
        V("com a data no futuro, não", false, Release("1.3.0", Saiu.AddYears(1)), Saiu.AddDays(9));
        V("passou de teste a estável há uma hora, não, mesmo publicada há dias", false, Release("1.3.0", Saiu, mexida: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("e um dia depois disso, sim", true, Release("1.3.0", Saiu, mexida: Saiu.AddDays(5)), Saiu.AddDays(6));
        V("com o exe trocado há uma hora, não", false, Release("1.3.0", Saiu, mexida: Saiu, exe: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("com o .sha256 trocado há uma hora, não", false, Release("1.3.0", Saiu, mexida: Saiu, sha: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("com a assinatura trocada há uma hora, não", false, Release("1.3.0", Saiu, mexida: Saiu, sig: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("um ficheiro sem data, não", false, Release("1.3.0", Saiu).Replace($"\"size\":10,\"updated_at\":\"{Saiu.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}\"}}]", "\"size\":10}]"), Saiu.AddDays(9));
        check("24 h: só com o nome da versão (o redirect e o nosso servidor não dão datas), não", !UpdateAuto.OldEnough(Updater.FromTag("v9.9.9")) && !UpdateAuto.OldEnough(null!), "");
        // A hora do PC não entra: a mesma resposta, lida hoje, dá o mesmo daqui a um ano
        var cedo = new Lista("[" + Release("1.3.0", Saiu) + "]", Saiu.AddHours(2));
        var r2 = Updater.LatestFromApi(false, cedo).GetAwaiter().GetResult();
        check("24 h: diz quanto falta, para não voltar a perguntar antes", UpdateAuto.Wait(r2) == TimeSpan.FromHours(22) && cedo.Pedidos.Count == 1, $"{UpdateAuto.Wait(r2)}");
    }
}
