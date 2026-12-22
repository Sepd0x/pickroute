#nullable enable
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// O reset automático da partilha USB (30 s sem resposta do IP do telemóvel depois de o cabo cair e voltar) não marcava a partilha
// como ocupada: um Change IP da bandeja ou de uma automação entrava a meio, pedia a partilha outra vez, o ADB caía e aparecia
// "the cable dropped". Irmão da correção do tethering depois do cabo (TetherOnAfterCable), que já a marcava.
// A janela usa-se sem o construtor, com um adb de mentira (Adb.TestRun) que fica parado no pedido da partilha: nada sai para um
// telemóvel. O passo USB tethering do Phone setup e o próprio reset (sem outro pedido de partilha a meio) são os irmãos.
static class PartilhaUsbResetTests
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

    public static void Run(Action<string, bool, string> check)
    {
        Exception? error = null;
        var t = new Thread(() => { try { Janela(check); Contagem(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Partilha USB a meio: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
        Irmaos(check);
    }

    static void Janela(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        var phoneWas = PhoneWork.On;
        var usbWas = Net.PhoneUsbIps.ToArray();
        Net.SetPhoneUsbIps(new[] { "192.168.42.129" });   // o telemóvel do adb é o da ligação
        var sent = new List<string>();
        var reached = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<ProcResult>(TaskCreationOptions.RunContinuationsAsynchronously);   // o pedido da partilha fica a meio
        try
        {
            PhoneWork.Set(true);
            Adb.TestRun = a =>
            {
                lock (sent) sent.Add(a);
                if (a.Contains("mobile_data", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(0, "1"));   // dados móveis ligados
                reached.TrySetResult(a);
                return never.Task;
            };
            var phone = new Adapter { Index = 31, Name = "Ethernet 9", Id = "{rndis-reset-test}", Up = true, IsPhone = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" };
            var w = Window(new Settings());
            Set(w, "_adb", "adb-falso.exe");
            Set(w, "_phone", new PhoneInfo("R58TESTE02", "device", "SM-TESTE", null, null, 80));
            Set(w, "_droppedSinceAnswer", true);   // o cabo caiu e voltou, e o IP do telemóvel não responde há 30 s
            Set(w, "_last", new GuardReport { Candidate = phone, EffectiveMode = "game" });

            var reset = (Task)Call(w, "PhoneDataOnWhenNoAnswer")!;
            var got = reached.Task.Wait(TimeSpan.FromSeconds(30));
            check("Partilha USB a meio: o reset sem resposta chega ao pedido da partilha ao telemóvel", got && !reset.IsCompleted,
                got ? reached.Task.Result : "não chegou: " + string.Join(" | ", sent));
            if (!got) return;
            check("Partilha USB a meio: com o reset a correr, a partilha conta como a ser ligada", (int)Get(w, "_tetherRuns")! == 1, "");

            // O botão Turn on USB tethering a meio do reset: não pede a partilha outra vez (o 2.º pedido reiniciava o USB do telemóvel)
            int sentBefore;
            lock (sent) sentBefore = sent.Count;
            var click = (Task)Call(w, "TetherClicked")!;
            try { click.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }   // o toast sem ecrã lança
            List<string> clickSent;
            lock (sent) clickSent = sent.Skip(sentBefore).ToList();
            check("Partilha USB a meio: o botão Turn on USB tethering não pede a partilha outra vez e diz que está ocupado",
                clickSent.Count == 0 && (int)Get(w, "_tetherRuns")! == 1 && click.IsFaulted && (click.Exception?.ToString().Contains("PushToast", StringComparison.Ordinal) ?? false),
                string.Join(" | ", clickSent) + " " + click.Status);

            // A partilha depois do cabo, lançada depois da leitura do adb, com o reset a correr entretanto: não pede outra vez
            DepoisDoCabo(check, w, sent, "com o reset da partilha a correr");
            // O mesmo com um Change IP (a bandeja, uma automação) que começou durante essa leitura
            var changing = Window(new Settings());
            Set(changing, "_adb", "adb-falso.exe");
            Set(changing, "_phone", new PhoneInfo("R58TESTE02", "device", "SM-TESTE", null, null, 80));
            Set(changing, "_changingIp", true);
            DepoisDoCabo(check, changing, sent, "com um Change IP a correr");
            check("Partilha depois do cabo com um Change IP a correr: não fica por pedir (o Change IP pede-a)", !(bool)Get(changing, "_phoneLeftAdb")!, "");
            // Um Join ou um Log in não pede a partilha: não se pede a meio, mas fica por pedir para a leitura seguinte
            var joining = Window(new Settings());
            Set(joining, "_adb", "adb-falso.exe");
            Set(joining, "_phone", new PhoneInfo("R58TESTE02", "device", "SM-TESTE", null, null, 80));
            Set(joining, "_command", "Join");
            DepoisDoCabo(check, joining, sent, "com um Join a correr");
            check("Partilha depois do cabo com um Join a correr: fica por pedir, para a leitura seguinte", (bool)Get(joining, "_phoneLeftAdb")!, "");

            // Um Change IP (a bandeja, uma automação) a meio: não arranca, nada de dados desligados no telemóvel
            var change = (Task)Call(w, "ChangeIp", false)!;
            try { change.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }   // o toast sem ecrã lança
            List<string> after;
            lock (sent) after = sent.ToList();
            check("Partilha USB a meio: o Change IP não arranca enquanto o reset liga a partilha",
                Get(w, "_ipChangeStartAt") == null && !(bool)Get(w, "_changingIp")! && !after.Any(a => a.Contains("svc data", StringComparison.Ordinal) || a.Contains("airplane", StringComparison.Ordinal)),
                $"início {Get(w, "_ipChangeStartAt")}, comandos: " + string.Join(" | ", after));
            check("Partilha USB a meio: o Change IP diz que espera pela partilha USB", change.IsFaulted && (change.Exception?.ToString().Contains("Toast", StringComparison.Ordinal) ?? false),
                change.Status.ToString());

            // O reset não pede a partilha outra vez enquanto outro pedido dela corre, nem logo a seguir a um Change IP (IP por verificar)
            var other = Window(new Settings());
            Set(other, "_adb", "adb-falso.exe");
            Set(other, "_phone", new PhoneInfo("R58TESTE02", "device", "SM-TESTE", null, null, 80));
            Set(other, "_droppedSinceAnswer", true);
            Set(other, "_last", new GuardReport { Candidate = phone, EffectiveMode = "game" });
            Set(other, "_tetherRuns", 1);
            int before;
            lock (sent) before = sent.Count;
            var second = (Task)Call(other, "PhoneDataOnWhenNoAnswer")!;
            second.Wait(TimeSpan.FromSeconds(10));
            List<string> extra;
            lock (sent) extra = sent.Skip(before).ToList();
            check("Partilha USB a meio: com a partilha já a ser ligada, o reset sem resposta não a pede outra vez",
                second.IsCompleted && !extra.Any(a => a.Contains("setFunctions", StringComparison.Ordinal) || a.Contains("sys.usb.state", StringComparison.Ordinal))
                && (bool)Get(other, "_droppedSinceAnswer")!, string.Join(" | ", extra));

            // Turn on protection sem o telemóvel ligado, com a partilha já a ser ligada: não lê o telemóvel nem pede a partilha outra vez
            var prot = Window(new Settings());
            Set(prot, "_adb", "adb-falso.exe");
            Set(prot, "_phone", new PhoneInfo("R58TESTE02", "device", "SM-TESTE", null, null, 80));
            Set(prot, "_phoneBusy", true);   // a leitura do telemóvel (RefreshPhone) não corre neste teste
            Set(prot, "_protOn", true);
            Set(prot, "_last", new GuardReport { EffectiveMode = "game" });
            Set(prot, "_tetherRuns", 1);
            var lines = new List<string>();
            void Line(LogEntry e) { lock (lines) lines.Add(e.Text); }
            Log.Added += Line;
            int protBefore;
            lock (sent) protBefore = sent.Count;
            try
            {
                var on = (Task)Call(prot, "ConnectPhoneAfterTurnOn", false)!;
                on.Wait(TimeSpan.FromSeconds(10));
                List<string> protSent, protLines;
                lock (sent) protSent = sent.Skip(protBefore).ToList();
                lock (lines) protLines = lines.ToList();
                check("Turn on protection com a partilha já a ser ligada: não pede a partilha outra vez nem diz que está a ligar o telemóvel",
                    on.IsCompletedSuccessfully && protSent.Count == 0 && !protLines.Any(l => l.Contains("Connecting the phone", StringComparison.Ordinal) || l.Contains("Protection is on", StringComparison.Ordinal)),
                    string.Join(" | ", protSent.Concat(protLines)));
            }
            finally { Log.Added -= Line; }
        }
        finally { Adb.TestRun = was; PhoneWork.Set(phoneWas); Net.SetPhoneUsbIps(usbWas); }
    }

    /// <summary>
    /// A partilha depois do cabo (TetherOnAfterCable) arranca depois de o adb dizer que a partilha está desligada: se outro pedido
    /// começou durante essa leitura, não pede a partilha, não escreve que a está a ligar e não mexe na contagem.
    /// </summary>
    static void DepoisDoCabo(Action<string, bool, string> check, MainWindow w, List<string> sent, string when)
    {
        Set(w, "TetherBtn", new System.Windows.Controls.Button());
        var runs = (int)Get(w, "_tetherRuns")!;
        var lines = new List<string>();
        void Line(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += Line;
        int before;
        lock (sent) before = sent.Count;
        try
        {
            var task = (Task)Call(w, "TetherOnAfterCable")!;
            try { task.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
            List<string> got, said;
            lock (sent) got = sent.Skip(before).ToList();
            lock (lines) said = lines.ToList();
            check($"Partilha depois do cabo {when}: não pede a partilha outra vez",
                task.IsCompletedSuccessfully && got.Count == 0 && (int)Get(w, "_tetherRuns")! == runs
                && !said.Any(l => l.Contains("back on the cable", StringComparison.Ordinal)),
                $"{task.Status}, contagem {Get(w, "_tetherRuns")}, " + string.Join(" | ", got.Concat(said)));
        }
        finally { Log.Added -= Line; }
    }

    /// <summary>Dois pedidos da partilha ao mesmo tempo: o primeiro a acabar não deixa o outro por marcar (o Change IP espera pelos dois).</summary>
    static void Contagem(Action<string, bool, string> check)
    {
        var w = Window(new Settings());
        Set(w, "_phone", new PhoneInfo("R58TESTE03", "device", "SM-TESTE", null, null, 80));
        var tethering = typeof(MainWindow).GetMethod("Tethering", Inst)!.MakeGenericMethod(typeof(int));
        var a = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var b = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = (Task<int>)tethering.Invoke(w, new object[] { (Func<Task<int>>)(() => a.Task) })!;
        var second = (Task<int>)tethering.Invoke(w, new object[] { (Func<Task<int>>)(() => b.Task) })!;
        check("Partilha USB: dois pedidos ao mesmo tempo contam os dois", (int)Get(w, "_tetherRuns")! == 2, "");
        a.SetResult(1);
        first.Wait(TimeSpan.FromSeconds(5));
        var change = (Task)Call(w, "ChangeIp", false)!;
        try { change.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
        check("Partilha USB: acabado o primeiro pedido, com o outro a correr, o Change IP ainda espera",
            (int)Get(w, "_tetherRuns")! == 1 && Get(w, "_ipChangeStartAt") == null && change.IsFaulted && (change.Exception?.ToString().Contains("PushToast", StringComparison.Ordinal) ?? false),
            change.Status.ToString());
        b.SetException(new InvalidOperationException("o adb caiu"));
        try { second.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
        check("Partilha USB: o pedido que falha também deixa de contar", (int)Get(w, "_tetherRuns")! == 0, "");
    }

    static void Irmaos(Action<string, bool, string> check)
    {
        check("Reset sem resposta: depois de uma queda, fora do hotspot e sem nada a correr, desliga e liga a partilha", MainWindow.TetherAgainWhenNoAnswer(true, false, false), "");
        var prot = Body(Src("Views", "MainWindow.Protection.cs"), "async Task PhoneDataOnWhenNoAnswer()");
        check("Reset sem resposta: espera pelo fim do Change IP inteiro (IP por verificar incluído) e por outro pedido da partilha",
            prot.Contains("IpChanging || _command != null || TetherBusy") && prot.Contains("await Tethering(() => TurnOnTethering(null, nothingThrough: true))"), "");
        var phone = Src("Views", "MainWindow.Phone.cs");
        var setup = phone.IndexOf("case PhoneStep.TetherOff:\n", StringComparison.Ordinal);
        var ask = phone.IndexOf("await Tethering(() => TurnOnTethering(t => Busy(t)));", setup, StringComparison.Ordinal);
        check("Phone setup: o passo USB tethering conta o pedido (o Change IP espera por ele)",
            setup > 0 && ask > setup && ask < phone.IndexOf("case PhoneStep.WifiOn", setup, StringComparison.Ordinal), "");
        var refused = phone.IndexOf("case PhoneStep.TetherOff when TetherBusy:", StringComparison.Ordinal);
        check("Phone setup: com outro pedido da partilha a correr, o passo USB tethering não pede outra vez", refused > 0 && refused < setup, "");
        check("Partilha depois do cabo: não arranca com outro pedido da partilha a correr", phone.Contains("IpChanging || TetherBusy || _command != null || _setupBusy != null"), "");
        var turnOn = Body(Src("Views", "MainWindow.Protection.cs"), "async Task ConnectPhoneAfterTurnOn(");
        check("Turn on protection: conta o pedido da partilha, com o Wi-Fi do telemóvel a desligar incluído",
            turnOn.Contains("await Tethering(async () =>") && turnOn.IndexOf("await Tethering(", StringComparison.Ordinal) < turnOn.IndexOf("await TurnPhoneWifiOff();", StringComparison.Ordinal), "");
    }
}
