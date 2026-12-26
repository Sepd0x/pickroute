using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;
using static ChegadaAutomacoesTests;

// Depois de um crash do CS2 ou de um "No Steam logon": o que o aviso diz, a que servidor o botão volta, quanto tempo fica, e a pergunta
// antes de fechar um CS2 que entretanto já está noutra partida. A janela sem o construtor e uma console.log numa pasta temporária.
static class VoltarComSteamTests
{
    const string Aqui = "192.0.2.10:27015", Velho = "192.0.2.11:27015", Outro = "198.51.100.7:27015";
    const string Valve = "[Client] CL:  Connected to '=[A:1:801634312:53137]'";
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Inst)!;
    static object M(MainWindow w, string nome, params object[] a) => typeof(MainWindow).GetMethod(nome, Inst)!.Invoke(w, a);

    /// <summary>O CS2 aberto há 40 min no servidor <paramref name="onde"/>, com dois servidores na lista; o último da app é outro.</summary>
    static MainWindow Janela(string onde = Aqui)
    {
        var w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-40));
        F("_cs2MenuSeen").SetValue(w, true);
        F("_consoleServer").SetValue(w, onde);
        F("_joinedAt").SetValue(w, DateTime.Now.AddMinutes(-30));
        F("_consoleReadAt").SetValue(w, DateTime.Now);
        var s = (Settings)F("_s").GetValue(w)!;
        s.LastServer = Velho;
        s.LastServerAt = DateTime.Now.AddMinutes(-35);
        var lista = F("_servers").GetValue(w)!;
        foreach (var ip in new[] { "192.0.2.10", "192.0.2.11" }) lista.GetType().GetMethod("Add")!.Invoke(lista, [new ServerItem { Ip = ip, Port = 27015 }]);
        Escreve(w, DateTime.Now.AddMinutes(-30), onde != null ? Ligado(onde) : Ligado("loopback:1"));
        return w;
    }

    static ToastStack Avisos(MainWindow w) => (ToastStack)F("_toasts").GetValue(w)!;

    /// <summary>O aviso que ficou na pilha. Sem ecrã, mostrá-lo lança de dentro do PushToast: outro erro sobe.</summary>
    static ToastItem Avisa(MainWindow w, string nome, params object[] a)
    {
        try { M(w, nome, a); }
        catch (TargetInvocationException ex) when (ex.InnerException?.StackTrace?.Contains("PushToast", StringComparison.Ordinal) == true) { }
        return Avisos(w).Newest;
    }

    public static void Run(Action<string, bool, string> check)
    {
        Avisos(check);
        Pergunta(check);
        Exception erro = null;
        var sta = new Thread(() => { try { EsperaDepoisDoCrash(check); } catch (Exception ex) { erro = ex.GetBaseException(); } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        check("Entrar depois de um crash: a pergunta apareceu", erro == null, erro?.ToString() ?? "");
        Ligacao(check);
        Limpa();
    }

    /// <summary>Entrar no servidor onde o CS2 crashou há pouco: a pergunta como a janela a escreve, com a hora do crash e a hora até quando esperar.</summary>
    static void EsperaDepoisDoCrash(Action<string, bool, string> check)
    {
        string Pergunta(double minutos)
        {
            var w = Janela();
            // As peças da pergunta, sem o desenho: escrito o texto, a cor do botão lança (não há ecrã)
            foreach (var f in typeof(MainWindow).GetFields(Inst).Where(f => (f.Name.StartsWith("Dialog", StringComparison.Ordinal) || f.Name == "ToastBox") && typeof(UIElement).IsAssignableFrom(f.FieldType)))
            {
                var peca = (UIElement)Activator.CreateInstance(f.FieldType)!;
                peca.Visibility = Visibility.Collapsed;
                f.SetValue(w, peca);
            }
            F("_commandFlow").SetValue(w, new AsyncLocal<bool>());
            var bits = typeof(UIElement).Assembly.GetType("System.Windows.CoreFlags")!;
            typeof(UIElement).GetMethod("WriteFlag", Inst)!.Invoke(w, [Enum.Parse(bits, "IsVisibleCache"), true]);
            F("_cs2CrashAt").SetValue(w, DateTime.Now.AddMinutes(-minutos));
            F("_cs2CrashServer").SetValue(w, Aqui);
            var t = (Task<bool>)M(w, "WaitAfterCrash", new ServerItem { Ip = "192.0.2.10", Port = 27015 });
            var texto = ((TextBlock)F("DialogText").GetValue(w)!).Text;
            if (texto == "" && t.Exception != null) throw t.Exception;
            return texto;
        }
        var crash = DateTime.Now.AddMinutes(-2);
        var q = Pergunta(2);
        // A hora pode virar de minuto entre as duas leituras do relógio
        bool Diz(DateTime em) => q.StartsWith($"CS2 crashed at {em:HH:mm} on {Aqui}. ") && q.Contains($" until about {em.AddMinutes(5):HH:mm}.");
        check("Entrar depois de um crash: diz a que horas foi o crash e que a espera acaba 5 min depois dele, cada hora no seu sítio", Diz(crash) || Diz(crash.AddMinutes(1)), q);
        check("Entrar depois de um crash: passados os 5 min já não pergunta", Pergunta(5.1) == "", "");
    }

    static void Avisos(Action<string, bool, string> check)
    {
        const string botao = MainWindow.SteamRejoinAction;
        var expulso = Avisa(Janela(), "SayNoSteamLogon", true);
        check("Voltar com a Steam: o \"No Steam logon\" tem o botão, fica até o fechares, e não manda esperar ao lado dele",
            expulso is { Sticky: true, Tone: "Error" } && expulso.ActionText == botao && expulso.Action != null && !expulso.Text.Contains("Wait for Steam") && expulso.Text.Contains("closes and reopens CS2"), expulso?.Text);
        var fora = Avisa(Janela(Outro), "SayNoSteamLogon", true);
        check("Voltar com a Steam: expulso de um servidor fora da lista não oferece o último da app", fora != null && fora.ActionText != botao && fora.Text.Contains("Wait for Steam"), fora?.Text + " / " + fora?.ActionText);
        var valve = Janela(null);
        ((DisconnectTracker)F("_kicks").GetValue(valve)!).Feed(Valve, DateTime.Now);
        var partida = Avisa(valve, "SayNoSteamLogon", true);
        check("Voltar com a Steam: depois de uma partida da Valve também não", partida != null && partida.ActionText != botao, partida?.ActionText);

        var ate = DateTime.Now.AddMinutes(5);
        var w = Janela();
        var crash = Avisa(w, "OnCs2Crash", Aqui, ate);
        check("Voltar com a Steam: o aviso do crash, com o botão, fica até à hora que diz, também com a app escondida",
            crash is { Sticky: false } && crash.Until == ate && crash.ActionText == botao && crash.Text.Contains(ate.ToString("HH:mm")), $"{crash?.Until:HH:mm:ss} {crash?.Text}");
        check("Voltar com a Steam: e sai sozinho a essa hora", !Avisos(w).Expire(ate.AddSeconds(-1)) && Avisos(w).Expire(ate.AddSeconds(1)) && Avisos(w).Newest == null, "");

        // os dois avisos juntos: uma entrada num servidor (ou um clique num deles) tira os dois, e só esses
        w = Janela();
        Avisa(w, "SayNoSteamLogon", true);
        Avisa(w, "OnCs2Crash", Aqui, ate);
        var dois = Avisos(w).Shown.Count;
        try { M(w, "SteamRejoinOver"); } catch (TargetInvocationException) { }   // sem ecrã, redesenhar a pilha lança
        check("Voltar com a Steam: com o CS2 outra vez num servidor, os dois avisos saem", dois == 2 && Avisos(w).Shown.Count == 0, $"{dois} {Avisos(w).Shown.Count}");
        var pilha = new ToastStack();
        pilha.Push(new ToastItem { Text = "a", Tone = "Warn", Until = ate }, DateTime.Now);
        check("Voltar com a Steam: os outros avisos ficam", !pilha.Drop("steam-rejoin") && pilha.Shown.Count == 1, "");

        // um clique com a app ocupada, ou num servidor que já não está na lista
        w = Janela();
        var item = Avisa(w, "OnCs2Crash", Aqui, ate);
        var servidores = F("_servers").GetValue(w)!;
        servidores.GetType().GetMethod("Clear")!.Invoke(servidores, null);
        var ultimo = Avisa(w, "SteamRejoin", new ServerItem { Ip = "192.0.2.10", Port = 27015 });
        check("Voltar com a Steam: um servidor apagado da lista depois do aviso não se junta, e a app diz porquê",
            item != null && ultimo != item && ultimo.Text.Contains("isn't in your Servers list"), ultimo?.Text);

        foreach (var casa in new[] { true, false })
            check($"Voltar com a Steam: nenhum texto promete que reiniciar resolve ({(casa ? "em casa" : "pelo telemóvel")})",
                new[] { MainWindow.NoSteamLogonToast(casa, true, true), MainWindow.NoSteamLogonToast(casa, false, true), MainWindow.AfterCrashToast(ate) }
                    .All(t => !t.Contains("fix", StringComparison.OrdinalIgnoreCase) && !t.Contains("so the server", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Steam lost its session, so the server dropped you.")), "");
        // Com o botão diz o que o clique faz; sem servidor para onde voltar não há botão, e a frase não pode falar dele
        foreach (var casa in new[] { true, false })
            check($"Voltar com a Steam: com o botão diz que pode ajudar e que fecha o CS2, sem ele diz para esperar ({(casa ? "em casa" : "pelo telemóvel")})",
                MainWindow.NoSteamLogonToast(casa, true, true) == "Kicked with \"No Steam logon\". Restarting Steam may help. Pickroute also closes and reopens CS2."
                && MainWindow.NoSteamLogonToast(casa) is var semBotao && semBotao.Contains("Wait for Steam to reconnect") && !semBotao.Contains("Restarting Steam"), MainWindow.NoSteamLogonToast(casa));
    }

    /// <summary>O clique pode vir muito depois do aviso: antes de fechar o CS2 a app lê onde ele está nesse momento.</summary>
    static void Pergunta(Action<string, bool, string> check)
    {
        var destino = new ServerItem { Ip = "192.0.2.10", Port = 27015 };
        string Q(MainWindow w, bool aberto = true) { string q = null; ComCs2(() => q = (string)M(w, "SteamRestartQuestion", destino), aberto); return q; }
        MainWindow Depois(params string[] consola)
        {
            var w = Janela();
            F("_noSteamLogonAt").SetValue(w, DateTime.Now.AddSeconds(-3));
            Escreve(w, DateTime.Now, consola);
            return w;
        }
        check("Antes de reiniciar a Steam: expulso e no menu, o clique não pergunta nada", Q(Depois(Ligado("loopback:1"))) == null && Q(Depois()) == null, "");
        check("Antes de reiniciar a Steam: com o CS2 fechado também não", Q(Janela(), aberto: false) == null, "");
        var noutro = Q(Depois(Ligado("loopback:1"), Ligado(Outro)));
        check("Antes de reiniciar a Steam: já noutro servidor (acabado de entrar, a app ainda não o leu), pergunta e diz de qual sais e para qual vais", noutro == $"You are on {Outro}. CS2 closes, you leave it and join {destino.Title}.", noutro);
        var valve = Q(Depois(Ligado("loopback:1"), Valve));
        check("Antes de reiniciar a Steam: numa partida da Valve, pergunta e diz para onde vais", valve == $"You are in a Valve match. CS2 closes, you leave the match and join {destino.Title}.", valve);
        var volta = Q(Depois(Ligado("loopback:1"), Ligado(Aqui)));
        check("Antes de reiniciar a Steam: de volta ao mesmo servidor por ti, também pergunta, sem dizer que sais dele para outro", volta?.StartsWith("You are on ") == true && volta.EndsWith(". CS2 closes and joins it again."), volta);
        var cego = Janela(null);
        F("_cs2MenuSeen").SetValue(cego, false);
        F("_cs2Flags").SetValue(cego, false);
        F("_consoleReadAt").SetValue(cego, DateTime.Now.AddMinutes(1));
        var q = Q(cego);
        check("Antes de reiniciar a Steam: um CS2 sem consola pode estar numa partida: pergunta", q?.Contains("If you are in a match") == true, q);
        // Uma vez chega; mas sem se saber onde o CS2 está, o aviso da partida não diz que ele fecha
        int Fecha(string t) => t?.Split("CS2 closes").Length - 1 ?? 0;
        check("Antes de reiniciar a Steam: diz uma só vez que o CS2 fecha, também quando não se sabe onde ele está",
            new[] { noutro, valve, volta, q }.All(t => Fecha(t) == 1), string.Join(" | ", noutro, valve, volta, q));
    }

    /// <summary>O que só a janela desenhada, a Steam e o CS2 fazem correr lê-se na fonte: a ordem dentro do Join e o que passa à espera por vaga.</summary>
    static void Ligacao(Action<string, bool, string> check)
    {
        string Src(string f) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", f)).Replace("\r\n", "\n");
        var srv = Src("MainWindow.Servers.cs");
        var join = srv[srv.IndexOf("async Task<bool> Connect(ServerItem s", StringComparison.Ordinal)..];
        int At(string s) => join.IndexOf(s, StringComparison.Ordinal);
        int[] ordem = [At("Not joining: the phone IP is the same as your home IP."), At("JoinBlockedText("), At("LeaveBannedIp(s, ib)"), At("if (freshSteam) return !CommandCancelled && await SteamRestartAllowed(s) && await RestartSteamAndConnect("), At("if (!SteamReady &&"), At("SteamNetworkStep(")];
        check("Voltar com a Steam: o clique passa por tudo o que esconde o IP de casa, pergunta se o CS2 está numa partida, e só depois reinicia a Steam",
            ordem.All(i => i > 0) && ordem.SequenceEqual(ordem.Order()), string.Join(" ", ordem));
        check("Voltar com a Steam: o botão pede a Steam reiniciada", Src("MainWindow.SteamRejoin.cs").Contains("return Connect(now, freshSteam: true);"), "");
        check("Voltar com a Steam: escolher esperar por uma vaga não perde o reinício, nem quando a vaga abre nem com o botão Join",
            srv.Contains("await Join(s, fromSlotWait: true, freshSteam: _slotFreshSteam);") && srv.Contains("if (s != null) await Join(s, freshSteam: _slotFreshSteam);")
            && srv.Contains("Connect(s, fromSlotWait, full: full, freshSteam: freshSteam)"), "");
        check("Reiniciar a Steam e entrar: o Join anyway escolhido num servidor cheio segue pelos dois caminhos do Join",
            System.Text.RegularExpressions.Regex.Matches(join, @"RestartSteamAndConnect\(s, openWith").Count == System.Text.RegularExpressions.Regex.Matches(join, @"RestartSteamAndConnect\(s, openWith, full\)").Count, "");
        check("Voltar com a Steam: o CS2 num servidor tira os avisos", Src("MainWindow.Kick.cs").Contains("if (Cs2Console.IsJoin(line)) SteamRejoinOver();"), "");
    }
}
