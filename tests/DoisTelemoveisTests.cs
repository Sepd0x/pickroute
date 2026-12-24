#nullable enable
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// Dois telemóveis no PC: um com a depuração USB autorizada só a carregar, outro a partilhar a ligação por USB sem ADB. O Change IP
// desligava e ligava os dados do que carrega (o IP da ligação ficava igual) e o Turn off phone Wi-Fi desligava-lhe o Wi-Fi. Agora a app
// recusa e diz que o telemóvel do ADB não é o da ligação; nada é mandado ao telemóvel que carrega.
// A janela usa-se sem o construtor, com um adb de mentira (Adb.TestRun): nada sai para um telemóvel.
static class DoisTelemoveisTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static MainWindow Window(Settings s) { var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); Set(w, "_s", s); return w; }
    static void Set(object o, string name, object? v) => o.GetType().GetField(name, Inst)!.SetValue(o, v);
    static object? Get(object o, string name) => o.GetType().GetField(name, Inst)!.GetValue(o);
    static object? Call(object o, string name, params object?[] a) => o.GetType().GetMethod(name, Inst)!.Invoke(o, a);

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }\n", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    /// <summary>O telemóvel que partilha a ligação, sem ADB: a placa do Windows com o gateway dele.</summary>
    static readonly Adapter Sharing = new() { Index = 41, Name = "Ethernet 5", Description = "Remote NDIS based Internet Sharing Device", Id = "{rndis-dois-test}", Up = true, IsPhone = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" };

    public static void Run(Action<string, bool, string> check)
    {
        Exception? error = null;
        var t = new Thread(() => { try { Janela(check); Corrida(check); JaALigar(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Dois telemóveis: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
        Regra(check);
        Irmaos(check);
    }

    /// <summary>
    /// Um Change IP com o telemóvel do adb a responder <paramref name="addr"/> ao "ip addr" e <paramref name="usbState"/> ao sys.usb.state:
    /// se a troca começou, os comandos mandados ao telemóvel e as linhas do Log.
    /// </summary>
    static (bool Started, List<string> Sent, List<string> Lines) Change(string addr, string usbState, bool? tetherOn, string[] usbIps, Adapter? windowsSees = null)
    {
        var was = Adb.TestRun;
        var phoneWas = PhoneWork.On;
        var usbWas = Net.PhoneUsbIps.ToArray();
        var sent = new List<string>();
        var lines = new List<string>();
        void Line(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += Line;
        try
        {
            PhoneWork.Set(true);
            Net.SetPhoneUsbIps(usbIps);
            Adb.TestRun = a =>
            {
                lock (sent) sent.Add(a);
                // addr null: a leitura falha (o adb deste PC não é de confiança para os endereços; uma leitura falhada não muda nada)
                if (a.Contains("ip -4 -o addr show", StringComparison.Ordinal)) return Task.FromResult(addr == null ? new ProcResult(1, "") : new ProcResult(0, addr));
                if (a.Contains("sys.usb.state", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(0, usbState));
                return Task.FromResult(new ProcResult(0, ""));
            };
            var w = Window(new Settings());
            Set(w, "_adb", "adb-falso.exe");
            Set(w, "_phone", new PhoneInfo("R58CARREGA1", "device", "SM-CARREGA", "Operadora", "LTE", 64, WifiOn: true, WifiConnected: true));
            Set(w, "_phoneTetherOn", tetherOn);
            Set(w, "_last", new GuardReport { Egress = Sharing, Candidate = Sharing, EffectiveMode = "game", Adapters = new() { Sharing } });
            // as placas que o Windows vê agora (por omissão as do último relatório), não as deste PC
            Set(w, "_scanNow", (Func<List<Adapter>>)(() => new() { windowsSees ?? Sharing }));
            var task = (Task)Call(w, "ChangeIp", false)!;
            try { task.Wait(TimeSpan.FromSeconds(10)); } catch (AggregateException) { }   // sem ecrã, o toast e o resto da troca lançam
            List<string> s, l;
            lock (sent) s = sent.ToList();
            lock (lines) l = lines.ToList();
            return (Get(w, "_ipChangeStartAt") != null, s, l);
        }
        finally { Log.Added -= Line; Adb.TestRun = was; PhoneWork.Set(phoneWas); Net.SetPhoneUsbIps(usbWas); }
    }

    static bool Acts(List<string> sent) => sent.Any(a => a.Contains("svc data", StringComparison.Ordinal) || a.Contains("airplane", StringComparison.Ordinal) || a.Contains("svc wifi", StringComparison.Ordinal));

    static void Janela(Action<string, bool, string> check)
    {
        // O que carrega não partilha: não tem endereços de partilha USB e diz que a partilha USB está desligada
        var (started, sent, lines) = Change("1: lo    inet 127.0.0.1/8 scope host lo\n", "mtp,adb", false, Array.Empty<string>());
        check("Dois telemóveis: o Change IP não arranca com o telemóvel do adb só a carregar", !started && !Acts(sent), string.Join(" | ", sent));
        check("Dois telemóveis: o Log diz que o telemóvel do adb não é o que partilha a ligação",
            lines.Any(l => l.StartsWith("Change IP didn't start: the phone on ADB isn't the one sharing", StringComparison.Ordinal)), string.Join(" | ", lines));
        check("Dois telemóveis: antes de recusar, lê outra vez os endereços do telemóvel", sent.Any(a => a.Contains("ip -4 -o addr show", StringComparison.Ordinal)), string.Join(" | ", sent));

        // (O do adb a partilhar por outra placa depende de o adb deste PC ser de confiança para os endereços: fica na Regra.)
        // Um telemóvel só, o da ligação: a troca começa como antes
        var (same, _, _) = Change("12: rndis0    inet 192.168.42.129/24 brd 192.168.42.255 scope global rndis0\n", "rndis,adb", true, new[] { "192.168.42.129" });
        check("Um telemóvel só (o do adb partilha a ligação): o Change IP começa como antes", same, "");
        // A leitura antiga dizia "desligada", mas o telemóvel acabou de ligar a partilha: a leitura nova vale
        var (fresh, _, _) = Change("12: rndis0    inet 192.168.42.129/24 brd 192.168.42.255 scope global rndis0\n", "rndis,adb", false, Array.Empty<string>());
        check("Um telemóvel só que acabou de ligar a partilha: lê outra vez e o Change IP começa", fresh, "");
        // Sem nada lido ainda: não se recusa
        var (unread, _, _) = Change("", "", null, Array.Empty<string>());
        check("Um telemóvel sem os endereços lidos ainda: o Change IP começa como antes", unread, "");

        // Um telemóvel só cuja partilha voltou noutra sub-rede (Android 11 ou mais recente, ao acordar o PC ou voltar o cabo): o
        // gateway do último relatório ainda é o antigo, o Windows já vê o novo. Não é "outro telemóvel". O telemóvel já listava a
        // sub-rede nova; a leitura nova falha e não muda nada, por isso só as placas do Windows lidas de novo decidem
        var (moved, movedSent, _) = Change(null!, "rndis,adb", true, new[] { "192.168.77.129" }, Moved);
        check("Um telemóvel só com a partilha noutra sub-rede (gateway do relatório antigo): o Change IP começa", moved, string.Join(" | ", movedSent));
        // Dois telemóveis de verdade: o Windows continua a ver o gateway do outro, a recusa fica
        var (still, _, _) = Change(null!, "rndis,adb", true, new[] { "192.168.77.129" });
        check("Dois telemóveis com o Windows ainda no gateway do outro: o Change IP continua a recusar", !still, "");
        ResetLido(check);
    }

    /// <summary>A placa da partilha depois de voltar noutra sub-rede.</summary>
    static readonly Adapter Moved = new() { Index = 43, Name = "Ethernet 6", Description = "Remote NDIS based Internet Sharing Device", Id = "{rndis-dois-novo}", Up = true, IsPhone = true, LocalIp = "192.168.77.47", Gateway = "192.168.77.129" };

    /// <summary>O reset automático da partilha (30 s sem resposta depois de o cabo voltar) com o gateway do relatório antigo: corre.</summary>
    static void ResetLido(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        var phoneWas = PhoneWork.On;
        var usbWas = Net.PhoneUsbIps.ToArray();
        var sent = new List<string>();
        var reached = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<ProcResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            PhoneWork.Set(true);
            Net.SetPhoneUsbIps(new[] { "192.168.77.129" });   // o telemóvel já lista a sub-rede nova; o relatório ainda tem a antiga
            Adb.TestRun = a =>
            {
                lock (sent) sent.Add(a);
                if (a.Contains("mobile_data", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(0, "1"));
                if (a.Contains("ip -4 -o addr show", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(1, ""));   // falha: fica a leitura de antes
                if (a.Contains("sys.usb.state", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(0, "rndis,adb"));
                reached.TrySetResult(a);   // o pedido da partilha: fica a meio, nada sai para um telemóvel
                return never.Task;
            };
            var w = Window(new Settings());
            Set(w, "_adb", "adb-falso.exe");
            Set(w, "_phone", new PhoneInfo("R58RESET01", "device", "SM-RESET", null, null, 80));
            Set(w, "_phoneTetherOn", true);
            Set(w, "_droppedSinceAnswer", true);
            Set(w, "_last", new GuardReport { Egress = Sharing, Candidate = Sharing, EffectiveMode = "game", Adapters = new() { Sharing } });
            Set(w, "_scanNow", (Func<List<Adapter>>)(() => new() { Moved }));
            _ = (Task)Call(w, "PhoneDataOnWhenNoAnswer")!;
            var got = reached.Task.Wait(TimeSpan.FromSeconds(30));
            List<string> s;
            lock (sent) s = sent.ToList();
            check("Reset sem resposta com a partilha noutra sub-rede (gateway do relatório antigo): lê de novo e pede a partilha",
                got && !(bool)Get(w, "_droppedSinceAnswer")!, string.Join(" | ", s));
        }
        finally { Adb.TestRun = was; PhoneWork.Set(phoneWas); Net.SetPhoneUsbIps(usbWas); }
    }

    /// <summary>
    /// A leitura dos endereços antes de recusar espera pelo telemóvel; entretanto começa outra coisa (<paramref name="meanwhile"/>: outro
    /// Change IP, ou um pedido da partilha USB). O Change IP deste clique: começou ou não, e os comandos mandados ao telemóvel.
    /// </summary>
    static (bool Started, List<string> Sent) Race(Action<MainWindow> meanwhile)
    {
        var was = Adb.TestRun;
        var phoneWas = PhoneWork.On;
        var usbWas = Net.PhoneUsbIps.ToArray();
        var sent = new List<string>();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<ProcResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            PhoneWork.Set(true);
            Net.SetPhoneUsbIps(Array.Empty<string>());   // a última leitura dizia "outro telemóvel"
            Adb.TestRun = a =>
            {
                lock (sent) sent.Add(a);
                if (a.Contains("ip -4 -o addr show", StringComparison.Ordinal)) { reached.TrySetResult(); return release.Task; }
                if (a.Contains("sys.usb.state", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(0, "rndis,adb"));
                return Task.FromResult(new ProcResult(0, ""));
            };
            var w = Window(new Settings());
            Set(w, "_adb", "adb-falso.exe");
            Set(w, "_phone", new PhoneInfo("R58CORRIDA1", "device", "SM-CORRIDA", "Operadora", "LTE", 64));
            Set(w, "_phoneTetherOn", false);
            Set(w, "_last", new GuardReport { Egress = Sharing, Candidate = Sharing, EffectiveMode = "game", Adapters = new() { Sharing } });
            var task = (Task)Call(w, "ChangeIp", false)!;
            if (!reached.Task.Wait(TimeSpan.FromSeconds(10))) return (false, new() { "não chegou à leitura dos endereços" });
            meanwhile(w);
            // a leitura nova diz que é este o telemóvel da ligação
            release.TrySetResult(new ProcResult(0, "12: rndis0    inet 192.168.42.129/24 brd 192.168.42.255 scope global rndis0\n"));
            try { task.Wait(TimeSpan.FromSeconds(10)); } catch (AggregateException) { }   // sem ecrã, o toast e o resto da troca lançam
            List<string> s;
            lock (sent) s = sent.ToList();
            return (Get(w, "_ipChangeStartAt") != null, s);
        }
        finally { Adb.TestRun = was; PhoneWork.Set(phoneWas); Net.SetPhoneUsbIps(usbWas); }
    }

    static void Corrida(Action<string, bool, string> check)
    {
        var (other, otherSent) = Race(w => Set(w, "_ipChangeQuiet", true));
        check("Corrida: outro Change IP começa enquanto este relê os endereços: este não começa por cima", !other && !Acts(otherSent), string.Join(" | ", otherSent));
        var (tether, tetherSent) = Race(w => Set(w, "_tetherRuns", 1));
        check("Corrida: a partilha USB começa a ser ligada enquanto o Change IP relê os endereços: o Change IP espera", !tether && !Acts(tetherSent), string.Join(" | ", tetherSent));
        var (alone, _) = Race(_ => { });
        check("Corrida: sem nada a meio, o Change IP começa depois da leitura nova", alone, "");
    }

    /// <summary>Turn on USB tethering com um pedido já a correr: uma nota (Info), que nada falhou, e nada sai para o telemóvel.</summary>
    static void JaALigar(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        var sent = new List<string>();
        try
        {
            Adb.TestRun = a => { lock (sent) sent.Add(a); return Task.FromResult(new ProcResult(0, "")); };
            var w = TentarMaisTardeTests.JanelaComAvisos();
            Set(w, "_phone", new PhoneInfo("R58LIGAR01", "device", "SM-LIGAR", null, null, 80));
            Set(w, "_tetherRuns", 1);
            var toast = TentarMaisTardeTests.Avisa(w, () => ((Task)Call(w, "TetherClicked")!).Wait(TimeSpan.FromSeconds(10)));
            check("Partilha USB já a ligar: diz para esperar um momento, como nota e não como aviso, e não pede outra vez",
                toast is { Tone: "Info", Sticky: false } && toast.Text == MainWindow.TetherAgainText && sent.Count == 0, $"{toast?.Tone}: {toast?.Text} {string.Join(" | ", sent)}");
        }
        finally { Adb.TestRun = was; }
    }

    static void Regra(Action<string, bool, string> check)
    {
        var none = Array.Empty<string>();
        check("Regra: o do adb lista endereços de partilha e nenhum é o gateway da ligação: é outro", PhoneLink.AdbPhoneElsewhere(Sharing, new[] { "192.0.2.129" }, true), "");
        check("Regra: o do adb lista o gateway da ligação: é ele", !PhoneLink.AdbPhoneElsewhere(Sharing, new[] { "192.168.42.129" }, true), "");
        check("Regra: o do adb sem endereços e com a partilha desligada: é outro", PhoneLink.AdbPhoneElsewhere(Sharing, none, false), "");
        check("Regra: sem endereços e com a partilha ligada (nome de interface desconhecido): conta como ele", !PhoneLink.AdbPhoneElsewhere(Sharing, none, true), "");
        check("Regra: nada lido ainda não conta", !PhoneLink.AdbPhoneElsewhere(Sharing, none, null) && !PhoneLink.AdbPhoneElsewhere(Sharing, null!, null), "");
        var wifi = new Adapter { Index = 42, Name = "Wi-Fi", Id = "{wifi-dois-test}", Up = true, IsWifi = true, LocalIp = "192.0.2.20", Gateway = "192.0.2.1" };
        check("Regra: no hotspot (Wi-Fi) não se decide por isto", !PhoneLink.AdbPhoneElsewhere(wifi, new[] { "192.0.2.129" }, false), "");
        check("Regra: sem ligação nenhuma não se decide", !PhoneLink.AdbPhoneElsewhere(null!, new[] { "192.0.2.129" }, false), "");
        // O telemóvel do adb não partilha: partilhar resolve. Se já partilha e o PC usa outra ligação, "partilha e tenta outra vez" não resolvia nada
        var parado = MainWindow.AdbPhoneElsewhereText("Change IP", shares: false);
        check("Texto: sem partilha, diz que esse telemóvel não a dá ao PC e que é partilhar e tentar outra vez", parado.StartsWith("Couldn't change IP:", StringComparison.Ordinal)
            && parado.Contains("isn't sharing its internet with this PC", StringComparison.Ordinal) && parado.Contains("Turn on its USB tethering or hotspot, then try again", StringComparison.Ordinal) && !parado.Contains("another", StringComparison.Ordinal), parado);
        var text = MainWindow.AdbPhoneElsewhereText("Change IP", shares: true);
        check("Texto: com os dois a partilhar, nunca manda partilhar o que já está partilhado", !text.Contains("Turn on", StringComparison.Ordinal) && !text.Contains("isn't sharing", StringComparison.Ordinal), text);
        check("Texto: o botão do Wi-Fi não diz que era o Change IP", new[] { true, false }.All(p => MainWindow.AdbPhoneElsewhereText("Turn off phone Wi-Fi", p).StartsWith("Couldn't turn off the phone's Wi-Fi: ", StringComparison.Ordinal)), "");
        check("Texto: diz o que não começou, porquê e o que fazer", text.StartsWith("Couldn't change IP:", StringComparison.Ordinal) && text.Contains("Use one phone for both", StringComparison.Ordinal), text);
        // A ligação pode vir de um modem 4G USB ou de um adaptador escolhido à mão: nunca diz que vem de outro telemóvel
        check("Texto: não diz de onde vem a ligação, só que não é do telemóvel do adb", text.Contains("isn't the one giving this PC internet", StringComparison.Ordinal) && !text.Contains("another", StringComparison.Ordinal), text);
        // Os dois textos nas línguas da app: traduzidos (não o inglês) e com o nome do botão no sítio
        const string elsewhere = "{0}: the phone with USB debugging isn't the one giving this PC internet. Use one phone for both.";
        var again = MainWindow.TetherAgainText;
        var bad = LocTests.Translated.Where(c => Loc.Load(c) is var l
            && !(l.TryGetValue(elsewhere, out var e) && e != elsewhere && e.Contains("{0}", StringComparison.Ordinal)
                 && l.TryGetValue(again, out var a) && a != again)).ToList();
        check("Texto: o dos dois telemóveis e o da partilha já a ligar existem em todas as línguas", bad.Count == 0, string.Join(", ", bad));
    }

    static void Irmaos(Action<string, bool, string> check)
    {
        var phone = Src("Views", "MainWindow.Phone.cs");
        var wifiOff = Body(phone, "async void WifiOff_Click(");
        check("Irmão: Turn off phone Wi-Fi recusa com o telemóvel do adb que não é o da ligação, antes de mandar alguma coisa",
            wifiOff.Contains("if (await AdbPhoneNotTheConnection(") && wifiOff.IndexOf("AdbPhoneNotTheConnection(", StringComparison.Ordinal) < wifiOff.IndexOf("TurnPhoneWifiOff()", StringComparison.Ordinal), "");
        var step = phone.IndexOf("case PhoneStep.WifiOn:\n", StringComparison.Ordinal);
        check("Irmão: o passo do Wi-Fi do Phone setup também recusa",
            step > 0 && phone.IndexOf("AdbPhoneNotTheConnection(", step, StringComparison.Ordinal) is var at && at > step && at < phone.IndexOf("await TurnPhoneWifiOff();", step, StringComparison.Ordinal), "");
        var reset = Body(Src("Views", "MainWindow.Protection.cs"), "async Task PhoneDataOnWhenNoAnswer()");
        check("Irmão: o reset automático da partilha não mexe no USB do telemóvel do adb que não é o da ligação",
            reset.Contains("if (await AdbPhoneNotTheConnection(hotspot: false)) return;")
            && reset.IndexOf("if (await AdbPhoneNotTheConnection(hotspot: false)) return;", StringComparison.Ordinal) < reset.IndexOf("TurnOnTethering(", StringComparison.Ordinal), "");
    }
}
