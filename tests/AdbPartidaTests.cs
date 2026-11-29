#nullable enable
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// 29 nov. (ideia 2 da pesquisa de concorrentes): com o CS2 aberto, o relógio de 1 s chamava o RefreshPhone de
// 2 em 2 s com ou sem telemóvel. Sem telemóvel, cada volta fazia "adb devices" e duas procuras por USB (a do iPhone e a do driver);
// com telemóvel, "adb devices" e o shell com 5 getprop e o dumpsys battery. Agora a volta de 2 s só corre com um telemóvel visto pronto
// e só lê o Wi-Fi (um shell leve); o resto vem da leitura completa de 10 s do tique. Os 10 minutos de jogo simulam-se com os
// relógios da janela (o tique de 5 s e o de 1 s), as regras que a janela usa (JobsAt, PhoneInMatch, WifiOnlyRead) e o Adb de verdade,
// com um adb falso a responder (Adb.TestRun). O "antes" usa a regra do PhoneInMatch e o Adb.Status como estavam. O que é novo lê-se
// por reflexão, para o ficheiro compilar no main de antes (e falhar lá).
static class AdbPartidaTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const string Serial = "R58TESTE01";
    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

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

    /// <summary>O telemóvel falso: o que o adb lhe pergunta, contado por tipo.</summary>
    sealed class Fake
    {
        public bool Plugged, WifiOn;
        public int Battery = 80, Devices, Full, Light, Other;
        public double Now;
        public List<double> FullAt = new();
        public int Adb => Devices + Full + Light + Other;

        public ProcResult Answer(string args)
        {
            var wifi = WifiOn ? "1\nWifi is connected to \"Casa\"" : "0";
            if (args == "devices") { Devices++; return new(0, "List of devices attached\n" + (Plugged ? Serial + "\tdevice\n" : "") + "\n"); }
            if (args.Contains("getprop ro.product.model")) { Full++; FullAt.Add(Now); }
            else if (args.Contains("echo ---")) Light++;
            else { Other++; return new(0, ""); }
            if (!Plugged) return new(1, $"error: device '{Serial}' not found");
            return args.Contains("getprop ro.product.model")
                ? new(0, $"SM-TESTE\nOperadora\nLTE\nsamsung\n14\n  level: {Battery}\n---\n{wifi}\n")
                : new(0, $"---\n{wifi}\n");
        }
    }

    sealed record Result(int Adb, int Devices, int Full, int Light, int Usb, int Skipped, double MaxFullGap, double? WifiSeenAfter, double? BatterySeenAfter, int AdbAfterUnplug, PhoneInfo? Last)
    {
        public override string ToString() => $"adb.exe {Adb} (devices {Devices}, shell completo {Full}, shell do Wi-Fi {Light}), procuras por USB {Usb}, voltas saltadas {Skipped}";
    }

    static readonly MethodInfo? InMatch7 = typeof(MainWindow).GetMethod("PhoneInMatch", Any, new[] { typeof(Parts), typeof(bool), typeof(bool), typeof(bool), typeof(int), typeof(bool), typeof(bool) });
    static readonly MethodInfo? WifiOnlyRead = typeof(MainWindow).GetMethod("WifiOnlyRead", Any);
    static readonly MethodInfo? Read = typeof(Adb).GetMethod("Read", Any);
    static readonly PropertyInfo? TestRun = typeof(Adb).GetProperty("TestRun", Any);

    /// <summary>A regra do relógio de 1 s antes desta correção, copiada como estava (sem telemóvel visto).</summary>
    static bool OldInMatch(int second) => second % 2 == 0;

    /// <summary>
    /// 10 minutos com o CS2 aberto. O arranque lê o telemóvel uma vez (Startup); o tique de 5 s (a partir de tickAt) lê-o de 10 em
    /// 10 s (JobsAt); o relógio de 1 s (a partir de secAt) lê-o quando PhoneInMatch diz. Cada adb.exe demora callSecs; uma leitura
    /// que chega com outra a correr salta-se, como no RefreshPhone (_phoneBusy). Com um telemóvel pronto não há procura por USB
    /// (IphoneState); sem dispositivo no adb há outra (o driver).
    /// </summary>
    static Result Simulate(bool after, bool phone, double tickAt, double secAt, double callSecs,
        double wifiOnAt = -1, double batteryAt = -1, double unplugAt = -1)
    {
        var p = new Fake { Plugged = phone };
        var was = TestRun!.GetValue(null);
        TestRun.SetValue(null, (Func<string, Task<ProcResult>>)(a => Task.FromResult(p.Answer(a))));
        try
        {
            var evs = new List<(double T, int Kind)> { (0, 0) };   // 0 arranque, 1 tique, 2 relógio de 1 s
            for (var t = tickAt + 5; t < 600; t += 5) evs.Add((t, 1));   // o tique arranca no fim do Startup: a 1.ª volta 5 s depois
            for (var t = secAt; t < 600; t += 1) evs.Add((t, 2));
            evs = evs.OrderBy(e => e.T).ThenBy(e => e.Kind).ToList();
            PhoneInfo? cur = null;
            int reads = 0, usb = 0, skipped = 0, adbAtUnplug = -1;
            double busyUntil = -1, fullAt = -1e9;
            double? wifiSeen = null, batterySeen = null;
            foreach (var (t, kind) in evs)
            {
                p.Now = t;
                if (wifiOnAt >= 0 && t >= wifiOnAt) p.WifiOn = true;
                if (batteryAt >= 0 && t >= batteryAt) p.Battery = 79;
                if (unplugAt >= 0 && t >= unplugAt && p.Plugged) { p.Plugged = false; adbAtUnplug = p.Adb; }
                var second = (int)Math.Floor(t) % 60;
                var ready = cur?.Ready == true;
                var want = kind == 0
                    || kind == 1 && MainWindow.JobsAt(Parts.All, false, 0, 0, true, second).Phone
                    || kind == 2 && (after ? (bool)InMatch7!.Invoke(null, new object[] { Parts.All, false, false, true, second, true, ready })! : OldInMatch(second));
                if (!want) continue;
                if (t < busyUntil) { skipped++; continue; }
                var before = p.Adb;
                if (!ready) usb++;
                PhoneInfo? read;
                if (after)
                {
                    var light = (bool)WifiOnlyRead!.Invoke(null, new object[] { kind == 2, ready, t - fullAt })!;
                    var task = (Task)Read!.Invoke(null, new object?[] { "adb-falso.exe", cur, light })!;
                    var r = ((dynamic)task).Result;
                    read = r.Item1;
                    if ((bool)r.Item2) fullAt = t;
                }
                else { read = Adb.Status("adb-falso.exe").GetAwaiter().GetResult(); fullAt = t; }
                if (read?.State == "none") usb++;
                cur = Adb.SteadyWifi(read, cur, ref reads);
                busyUntil = t + callSecs * (p.Adb - before);
                if (wifiOnAt >= 0 && wifiSeen == null && cur?.WifiOn == true) wifiSeen = t - wifiOnAt;
                if (batteryAt >= 0 && batterySeen == null && cur?.Battery == 79) batterySeen = t - batteryAt;
            }
            var gaps = p.FullAt.Zip(p.FullAt.Skip(1), (a, b) => b - a).Where(_ => unplugAt < 0);
            return new(p.Adb, p.Devices, p.Full, p.Light, usb, skipped, gaps.DefaultIfEmpty(0).Max(), wifiSeen, batterySeen,
                adbAtUnplug < 0 ? -1 : p.Adb - adbAtUnplug, cur);
        }
        finally { TestRun.SetValue(null, was); }
    }

    public static void Run(Action<string, bool, string> check)
    {
        var src = Src("MainWindow.xaml.cs");
        var phoneSrc = Src(Path.Combine("Views", "MainWindow.Phone.cs"));
        var ready = InMatch7 != null && WifiOnlyRead != null && Read != null && TestRun != null;
        check("Adb partida: há a regra com o telemóvel visto (PhoneInMatch), a leitura só do Wi-Fi (WifiOnlyRead, Adb.Read) e o adb falso dos testes",
            ready, $"PhoneInMatch/7 {InMatch7 != null}, WifiOnlyRead {WifiOnlyRead != null}, Adb.Read {Read != null}, Adb.TestRun {TestRun != null}");

        if (ready)
        {
            // A regra: sem telemóvel visto nunca; com ele, a de antes (2 em 2 s, CS2 aberto, adb encontrado, sem Change IP nem demo)
            int cases = 0, none = 0, same = 0;
            foreach (var demo in new[] { false, true })
            foreach (var changing in new[] { false, true })
            foreach (var adb in new[] { false, true })
            foreach (var cs2 in new[] { false, true })
            for (var second = 0; second < 60; second++)
            {
                cases++;
                if (!(bool)InMatch7!.Invoke(null, new object[] { Parts.All, demo, changing, adb, second, cs2, false })!) none++;
                if ((bool)InMatch7!.Invoke(null, new object[] { Parts.All, demo, changing, adb, second, cs2, true })! == (!demo && !changing && adb && second % 2 == 0 && cs2)) same++;
            }
            check("Adb partida: sem um telemóvel visto pronto a volta de 2 s não corre (fica o tique de 10 s)", none == cases, $"{none}/{cases}");
            check("Adb partida: com o telemóvel visto pronto a volta de 2 s corre como antes", same == cases, $"{same}/{cases}");
            check("Adb partida: só o Wi-Fi na volta de 2 s com uma leitura completa há menos de 15 s; o resto lê tudo",
                (bool)WifiOnlyRead!.Invoke(null, new object[] { true, true, 9.9 })! && !(bool)WifiOnlyRead.Invoke(null, new object[] { true, true, 15.0 })!
                && !(bool)WifiOnlyRead.Invoke(null, new object[] { false, true, 1.0 })! && !(bool)WifiOnlyRead.Invoke(null, new object[] { true, false, 1.0 })!, "");

            // 10 minutos com o CS2 aberto: o tique a 0,3 s de cada 5 s, o relógio a 0,7 s, cada adb.exe 50 ms
            var noBefore = Simulate(false, false, 0.3, 0.7, 0.05);
            var noAfter = Simulate(true, false, 0.3, 0.7, 0.05);
            var yesBefore = Simulate(false, true, 0.3, 0.7, 0.05);
            var yesAfter = Simulate(true, true, 0.3, 0.7, 0.05);
            check("Adb partida: sem telemóvel, 10 min de jogo antes", true, noBefore.ToString());
            check("Adb partida: sem telemóvel, 10 min de jogo depois: só o tique de 10 s (60 adb devices, 2 procuras por USB cada)",
                noAfter.Adb == 60 && noAfter.Devices == 60 && noAfter.Usb == 120 && noAfter.Adb < noBefore.Adb, noAfter.ToString());
            check("Adb partida: com telemóvel, 10 min de jogo antes", true, yesBefore.ToString());
            check("Adb partida: com telemóvel, 10 min depois: o shell completo (getprop, dumpsys battery) só na leitura de 10 s, a de 2 s só lê o Wi-Fi",
                yesAfter.Full <= 60 && yesAfter.Light > 250 && yesAfter.Devices == yesAfter.Full && yesAfter.Adb < yesBefore.Adb && yesAfter.Usb == 1, yesAfter.ToString());
            check("Adb partida: com telemóvel, a leitura completa continua de 10 em 10 s", yesAfter.MaxFullGap <= 11, $"{yesAfter.MaxFullGap:0.#} s");
            check("Adb partida: o que a app mostra continua (modelo, operadora, rede, bateria)",
                yesAfter.Last is { Model: "SM-TESTE", Carrier: "Operadora", NetType: "4G", Battery: 80, Brand: "samsung", Android: "14" }, yesAfter.Last?.Summary ?? "");

            // O Wi-Fi do telemóvel a voltar e a bateria a mudar a meio do jogo
            var wifiBefore = Simulate(false, true, 0.3, 0.7, 0.05, wifiOnAt: 300.2);
            var wifiAfter = Simulate(true, true, 0.3, 0.7, 0.05, wifiOnAt: 300.2, batteryAt: 200.2);
            check("Adb partida: o Wi-Fi do telemóvel a ligar vê-se tão depressa como antes (duas leituras de 2 s)",
                wifiAfter.WifiSeenAfter is double w && wifiBefore.WifiSeenAfter is double wb && w <= wb + 0.01 && w <= 4.5, $"antes {wifiBefore.WifiSeenAfter:0.#} s, depois {wifiAfter.WifiSeenAfter:0.#} s");
            check("Adb partida: a bateria nova aparece na leitura completa seguinte", wifiAfter.BatterySeenAfter is <= 16, $"{wifiAfter.BatterySeenAfter:0.#} s");

            // O cabo sai a meio: a leitura do Wi-Fi não responde, a completa vê que não há telemóvel e a volta de 2 s para
            var unplug = Simulate(true, true, 0.3, 0.7, 0.05, unplugAt: 300.5);
            check("Adb partida: o cabo sai a meio: volta o ciclo de 10 s (um adb devices por tique), sem telemóvel no fim",
                unplug.Last?.State == "none" && unplug.AdbAfterUnplug <= 2 + 30, $"{unplug.AdbAfterUnplug} adb.exe nos 5 min a seguir");

            // O relógio de 1 s mesmo antes do tique: a leitura de 2 s está a correr quando o tique chega, e o tique salta-se
            var clash = Simulate(true, true, 0.3, 0.25, 0.1);
            check("Adb partida: com o tique sempre saltado (a volta de 2 s a correr), a leitura completa vem na mesma até 17 s (15 s mais uma volta de 2 s)",
                clash.Skipped > 0 && clash.MaxFullGap <= 17 && clash.Full >= 30, $"{clash}, maior espera {clash.MaxFullGap:0.#} s");

            // O adb mais lento que 2 s (3 s cada): nada se sobrepõe, as voltas a meio saltam-se, a completa continua a vir
            var slow = Simulate(true, true, 0.3, 0.7, 3);
            check("Adb partida: adb a demorar 3 s: as voltas a meio saltam-se, nenhuma se junta a outra, a leitura completa continua",
                slow.Skipped > 0 && slow.MaxFullGap <= 25 && slow.Adb <= 600 / 3 + 1, $"{slow}, maior espera {slow.MaxFullGap:0.#} s");

            // A leitura só do Wi-Fi: o que lê, e quando passa à completa
            var p = new Fake { Plugged = true, WifiOn = true };
            var was = TestRun!.GetValue(null);
            TestRun.SetValue(null, (Func<string, Task<ProcResult>>)(a => Task.FromResult(p.Answer(a))));
            try
            {
                var seen = new PhoneInfo(Serial, "device", "SM-TESTE", "Operadora", "4G", 80, Brand: "samsung", Android: "14");
                dynamic light = ((dynamic)Read!.Invoke(null, new object?[] { "adb-falso.exe", seen, true })!).Result;
                PhoneInfo li = light.Item1;
                check("Adb partida: a leitura só do Wi-Fi é um adb.exe com um shell leve e guarda o modelo, a operadora, a rede e a bateria",
                    p.Adb == 1 && p.Light == 1 && !(bool)light.Item2 && li.WifiOn && li.WifiSsid == "Casa" && li.WifiConnected == true && li.Battery == 80 && li.Carrier == "Operadora", $"{p.Adb} adb, {li}");
                p.Plugged = false;
                dynamic gone = ((dynamic)Read!.Invoke(null, new object?[] { "adb-falso.exe", seen, true })!).Result;
                check("Adb partida: sem resposta à leitura do Wi-Fi (o cabo saiu) passa logo à completa, que diz que não há telemóvel",
                    (bool)gone.Item2 && ((PhoneInfo)gone.Item1).State == "none", "");
                p.Plugged = true;
                var n = p.Adb;
                dynamic noPhone = ((dynamic)Read!.Invoke(null, new object?[] { "adb-falso.exe", null, true })!).Result;
                check("Adb partida: sem telemóvel visto, a leitura é a completa de sempre", (bool)noPhone.Item2 && p.Adb - n == 2, $"{p.Adb - n} adb");
            }
            finally { TestRun.SetValue(null, was); }
        }

        // A janela: o relógio de 1 s passa o telemóvel visto e pede só o Wi-Fi; o RefreshPhoneCore lê pelo Adb.Read
        check("Adb partida: o relógio de 1 s só corre com o telemóvel visto pronto e pede só o Wi-Fi",
            Body(src, "_secondTimer.Tick += (_, _) =>").Contains("Steam.Cs2Running, _phone?.Ready == true)) _ = RefreshPhone(wifiOnly: true);"), "");
        var core = Body(phoneSrc, "async Task RefreshPhoneCore(");
        check("Adb partida: o RefreshPhoneCore lê pelo Adb.Read com a regra WifiOnlyRead e marca quando foi a completa",
            core.Contains("await Adb.Read(_adb, _phone, WifiOnlyRead(wifiOnly, _phone?.Ready == true, (DateTime.UtcNow - _phoneFullAt).TotalSeconds))")
            && core.Contains("if (full) _phoneFullAt = DateTime.UtcNow;") && !core.Contains("Adb.Status(_adb)"), "");

        // Duas voltas não se juntam: o RefreshPhone marca-se ocupado antes do primeiro await e uma volta que chega a meio sai logo
        var refresh = Body(phoneSrc, "async Task RefreshPhone(");
        var busyAt = refresh.IndexOf("_phoneBusy = true;", StringComparison.Ordinal);
        check("Adb partida: o RefreshPhone marca-se ocupado antes de esperar pelo adb, e só no fim volta a ficar livre",
            busyAt > 0 && busyAt < refresh.IndexOf("await", StringComparison.Ordinal) && refresh.Contains("finally { _phoneBusy = false; }")
            && refresh.Contains("if (_demo || _phoneBusy || !_s.PartPhone) return;"), "");
        Exception? error = null;
        var asked = 0;
        var done = false;
        var th = new Thread(() =>
        {
            var pwas = PhoneWork.Probe;
            try
            {
                PhoneWork.Probe = what => { Interlocked.Increment(ref asked); return false; };
                var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                void Set(string name, object? value) => typeof(MainWindow).GetField(name, Any)!.SetValue(window, value);
                Set("_s", new Settings());
                Set("_adb", "adb-falso.exe");
                Set("_phone", new PhoneInfo(Serial, "device", "SM-TESTE", null, null, 80));
                Set("_phoneBusy", true);
                var m = typeof(MainWindow).GetMethod("RefreshPhone", Any)!;
                var task = (Task)m.Invoke(window, m.GetParameters().Length == 1 ? new object[] { true } : Array.Empty<object>())!;
                done = task.IsCompleted;
            }
            catch (Exception ex) { error = ex.GetBaseException(); }
            finally { PhoneWork.Probe = pwas; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Adb partida: com uma leitura a correr, a volta seguinte sai logo sem arrancar o adb nem procurar por USB",
            error == null && done && asked == 0, error?.Message ?? $"{asked} pedidos");
    }
}
