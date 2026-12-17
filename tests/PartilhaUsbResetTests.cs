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
        var t = new Thread(() => { try { Janela(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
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
            check("Partilha USB a meio: com o reset a correr, a partilha conta como a ser ligada", (bool)Get(w, "_tetherBusy")!, "");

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
            Set(other, "_tetherBusy", true);
            int before;
            lock (sent) before = sent.Count;
            var second = (Task)Call(other, "PhoneDataOnWhenNoAnswer")!;
            second.Wait(TimeSpan.FromSeconds(10));
            List<string> extra;
            lock (sent) extra = sent.Skip(before).ToList();
            check("Partilha USB a meio: com a partilha já a ser ligada, o reset sem resposta não a pede outra vez",
                second.IsCompleted && !extra.Any(a => a.Contains("setFunctions", StringComparison.Ordinal) || a.Contains("sys.usb.state", StringComparison.Ordinal))
                && (bool)Get(other, "_droppedSinceAnswer")!, string.Join(" | ", extra));
        }
        finally { Adb.TestRun = was; PhoneWork.Set(phoneWas); Net.SetPhoneUsbIps(usbWas); }
    }

    static void Irmaos(Action<string, bool, string> check)
    {
        check("Reset sem resposta: depois de uma queda, fora do hotspot e sem nada a correr, desliga e liga a partilha", MainWindow.TetherAgainWhenNoAnswer(true, false, false), "");
        var prot = Body(Src("Views", "MainWindow.Protection.cs"), "async Task PhoneDataOnWhenNoAnswer()");
        check("Reset sem resposta: espera pelo fim do Change IP inteiro (IP por verificar incluído) e por outro pedido da partilha",
            prot.Contains("IpChanging || _command != null || _tetherBusy"), "");
        var phone = Src("Views", "MainWindow.Phone.cs");
        var setup = phone.IndexOf("case PhoneStep.TetherOff:\n", StringComparison.Ordinal);
        var busy = phone.IndexOf("_tetherBusy = true;", setup, StringComparison.Ordinal);
        var ask = phone.IndexOf("await TurnOnTethering(t => Busy(t));", setup, StringComparison.Ordinal);
        check("Phone setup: o passo USB tethering marca a partilha como a ser ligada (o Change IP espera por ela)",
            setup > 0 && busy > setup && ask > busy && phone.IndexOf("finally { _tetherBusy = false; }", ask, StringComparison.Ordinal) > ask
            && phone.IndexOf("finally { _tetherBusy = false; }", ask, StringComparison.Ordinal) < phone.IndexOf("case PhoneStep.WifiOn", setup, StringComparison.Ordinal), "");
    }
}
