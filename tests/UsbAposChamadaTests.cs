#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// O telemóvel Android sai do USB a meio do jogo (uma chamada, ou o telemóvel a mudar o modo USB) e o cabo continua ligado.
// Sem telemóvel: o adb é falso (Adb.TestRun) ou o shell é falso (o parâmetro do Cycle), como nos outros testes do Cycle.
static class UsbAposChamadaTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    /// <summary>Como o adb lê a linha de comandos: o valor de -s é a palavra seguinte, o comando é a que vem depois.</summary>
    static (string Serial, string Command) AdbReads(string args)
    {
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return w.Length >= 3 && w[0] == "-s" ? (w[1], w[2]) : ("", w.FirstOrDefault() ?? "");
    }

    public static void Run(CheckFn check)
    {
        SemSerial(check);
        Recuperar(check);
        PhoneSetupDepois(check);
    }

    // O erro do registo: "The phone refused the command: adb.exe: unknown command cmd". O Change IP leu o serial de um telemóvel que já
    // tinha saído (PhoneInfo(null, "none")) e mandou "-s  shell svc data disable": o adb leu "shell" como o serial e "svc" como o comando,
    // falhou, o Cycle tentou o modo avião e o adb respondeu "unknown command cmd".
    static void SemSerial(CheckFn check)
    {
        string? serial = null;
        var old = $"-s {serial} shell cmd connectivity airplane-mode enable";
        var (s, c) = AdbReads(old);
        check("USB após chamada: antes, sem serial o adb lia \"shell\" como o serial e \"cmd\" como o comando (o erro do registo)", s == "shell" && c == "cmd", $"{s} {c}");
        check("USB após chamada: essa linha passa a ser apanhada antes de correr", Adb.NoSerialIn(old) && Adb.NoSerialIn("-s  shell svc data disable") && Adb.NoSerialIn("-s ;x shell id"));
        check("USB após chamada: um serial a sério e os comandos sem -s passam", !Adb.NoSerialIn("-s R58TESTE01 shell svc data disable") && !Adb.NoSerialIn("devices")
            && !Adb.NoSerialIn("kill-server") && !Adb.NoSerialIn("-s 192.0.2.10:5555 shell id"));

        // O Cycle sem serial: não manda nada ao telemóvel e diz que ele não está ligado (antes: "The phone refused the command")
        foreach (var none in new[] { null, "", "  " })
        {
            var calls = new List<string>();
            var (err, used) = Adb.Cycle("adb.exe", none!, Adb.Method.MobileData, 0, shell: cmd => { calls.Add(cmd); return Task.FromResult(new ProcResult(1, "adb.exe: unknown command " + cmd.Split(' ')[0])); })
                .GetAwaiter().GetResult();
            check($"USB após chamada: Cycle com o serial \"{none ?? "null"}\" não manda nada e diz que o telemóvel saiu", calls.Count == 0 && err == Adb.Gone && used == Adb.Method.MobileData,
                $"{calls.Count} {err}");
        }

        // E pelo adb (sem shell falso): nenhum comando com -s e sem serial chega a correr
        var was = Adb.TestRun;
        var ran = new List<string>();
        Adb.TestRun = a => { ran.Add(a); return Task.FromResult(new ProcResult(1, "adb.exe: unknown command svc")); };
        try
        {
            var (err, _) = Adb.Cycle("adb.exe", null!, Adb.Method.Airplane, 0).GetAwaiter().GetResult();
            var tether = Adb.TetheringOn("adb.exe", null!).GetAwaiter().GetResult();
            var wifi = Adb.DisableWifi("adb.exe", null!).GetAwaiter().GetResult();
            var usb = Adb.EnableUsbTether("adb.exe", "").GetAwaiter().GetResult();
            check("USB após chamada: Cycle, tethering, Wi-Fi e modo USB sem serial não correm o adb", ran.Count == 0 && err == Adb.Gone && !tether, string.Join(" | ", ran));
            check("USB após chamada: a resposta sem serial lê-se como telemóvel que saiu, não como recusa", Adb.IsGone(wifi.Output) && Adb.IsGone(usb.Output) && !wifi.Ok
                && !wifi.Output.Contains("refused") && wifi.Output == Adb.NoSerial);
            Adb.Cycle("adb.exe", "R58TESTE01", Adb.Method.MobileData, 0).GetAwaiter().GetResult();
            check("USB após chamada: com serial o Cycle continua a mandar o comando", ran.Count > 0 && ran[0] == "-s R58TESTE01 shell svc data disable", ran.FirstOrDefault() ?? "");
        }
        finally { Adb.TestRun = was; }

        var phone = Src("Views/MainWindow.Phone.cs");
        check("USB após chamada: o Change IP lê o serial sem rebentar quando o telemóvel saiu a meio", !phone.Contains("Adb.Cycle(_adb, _phone.Serial") && phone.Contains("Adb.Cycle(_adb, _phone?.Serial"));
        check("USB após chamada: o tethering não espera 30 s por um telemóvel que já saiu", phone.Contains("if (!Adb.ValidSerial(_phone?.Serial)) return (null, Loc.T(Adb.Gone));"));
        check("USB após chamada: desligar o Wi-Fi do telemóvel que saiu não diz \"o telemóvel recusou\"", phone.Contains("else if (Adb.IsGone(r.Output)) { Log.Warn(\"Turning off the phone Wi-Fi: \" + Adb.Gone); Toast(Loc.T(Adb.Gone), false); return; }"));
    }

    // O adb deixa de ver o telemóvel depois de ele mudar de modo USB, com o cabo ligado: o servidor do adb recomeça uma vez.
    static void Recuperar(CheckFn check)
    {
        check("Recuperar: sem nada no adb, com o cabo e o telemóvel visto antes, recomeça o servidor", Adb.RestartWorth("none", cableSeen: true, seenBefore: true, tried: false));
        check("Recuperar: só uma vez por queda", !Adb.RestartWorth("none", true, true, tried: true) && !Adb.RestartWorth("offline", true, true, tried: true));
        check("Recuperar: offline recomeça mesmo sem o ter visto antes", Adb.RestartWorth("offline", false, false, false));
        check("Recuperar: sem cabo, nunca visto, por autorizar ou pronto não recomeça",
            !Adb.RestartWorth("none", false, true, false) && !Adb.RestartWorth("none", true, false, false)
            && !Adb.RestartWorth("unauthorized", true, true, false) && !Adb.RestartWorth("device", true, true, false) && !Adb.RestartWorth(null, true, true, false));
        check("Recuperar: nunca a meio do Change IP", !Adb.RestartWorth("offline", true, true, false, busy: true) && !Adb.RestartWorth("none", true, true, false, busy: true));

        var was = Adb.TestRun;
        var calls = new List<string>();
        var restarted = false;
        Adb.TestRun = a =>
        {
            calls.Add(a);
            if (a == "kill-server") restarted = true;
            if (a == "devices") return Task.FromResult(new ProcResult(0, "List of devices attached\n" + (restarted ? "R58TESTE01\tdevice\n" : "")));
            if (a.StartsWith("-s R58TESTE01 shell", StringComparison.Ordinal)) return Task.FromResult(new ProcResult(0, "SM-TESTE\nRede\nLTE\nsamsung\n14\nlevel: 50\n---\n0\n"));
            return Task.FromResult(new ProcResult(0, ""));
        };
        try
        {
            var lost = Adb.Status("adb.exe").GetAwaiter().GetResult();
            check("Recuperar: o adb a não ver o telemóvel depois de mudar o modo USB dá \"none\"", lost?.State == "none" && lost.Serial == null);
            var back = Adb.RestartServer("adb.exe", lost).GetAwaiter().GetResult();
            check("Recuperar: kill-server, start-server e a lista outra vez, por esta ordem", calls.SkipWhile(c => c != "kill-server").Take(3).SequenceEqual(new[] { "kill-server", "start-server", "devices" }), string.Join(" | ", calls));
            check("Recuperar: depois de recomeçar o telemóvel volta pronto", back?.Ready == true && back.Serial == "R58TESTE01" && back.NetType == "4G", back?.State ?? "null");
        }
        finally { Adb.TestRun = was; }

        var phone = Src("Views/MainWindow.Phone.cs");
        check("Recuperar: a leitura de 10 s e a do Phone setup passam pelo RecoverAdb", phone.Contains("read = await RecoverAdb(read);") && phone.Contains("await RecoverAdb(await Adb.Status(_adb, _phone))"));
        check("Recuperar: marca uma vez por queda e volta a poder quando o telemóvel fica pronto", phone.Contains("if (info?.Ready == true) { _phoneSeenReady = true; _adbRestarted = false; return info; }")
            && phone.Contains("_adbRestarted = true;") && phone.Contains("Adb.RestartWorth(info.State, cable, _phoneSeenReady, _adbRestarted, _changingIp)"));
    }

    // O Phone setup a abrir e fechar em "nousb": o cabo estava ligado e a linha dizia para ligar um cabo de dados. Agora diz o que fazer.
    static void PhoneSetupDepois(CheckFn check)
    {
        var dropped = new PhoneSetupState { AdbTool = true, AdbState = "none", SeenBefore = true };
        var steps = PhoneSetup.Steps(dropped);
        var now = PhoneSetup.Current(steps);
        check("Phone setup: o telemóvel visto antes e fora do USB mostra primeiro os passos para o trazer de volta", now?.Step == PhoneStep.NoUsb && now.Detail.StartsWith(Loc.T(Texts.PhoneDropped), StringComparison.Ordinal), now?.Detail ?? "null");
        // Nada do que já existia sai: o botão Use the hotspot e a sua linha, e a linha viva por baixo dos 4 passos
        check("Phone setup: depois de uma queda o botão Use the hotspot e a sua linha ficam por baixo dos passos",
            now?.Action == Loc.T(Texts.HotspotUse) && now.Quiet && now.Detail == Loc.T(Texts.PhoneDropped) + "\n" + Loc.T(Texts.CableHotspot), now?.Action ?? "null");
        var live = PhoneSetup.LiveDetail(now, 25);
        check("Phone setup: depois de uma queda a linha viva continua (a app continua à procura) e o que tentar a seguir",
            live.StartsWith(now!.Detail, StringComparison.Ordinal) && live.Contains(Texts.CableLive(25)) && live.EndsWith(Loc.T(Texts.CableStillNothing), StringComparison.Ordinal), live);
        var noWifi = PhoneSetup.Current(PhoneSetup.Steps(dropped with { PcWifi = false }));
        check("Phone setup: sem Wi-Fi no PC, os passos e a linha de sem Wi-Fi, como antes", noWifi?.Detail == Loc.T(Texts.PhoneDropped) + "\n" + Loc.T(Texts.CableNoWifi) && noWifi.Action == null);
        check("Phone setup: os passos vão do mais rápido ao reinício do telemóvel", Texts.PhoneDropped.Contains("1. Unplug") && Texts.PhoneDropped.Contains("USB tethering")
            && Texts.PhoneDropped.Contains("USB debugging off and on") && Texts.PhoneDropped.Contains("4. Still nothing? Restart the phone."));
        var first = PhoneSetup.Current(PhoneSetup.Steps(dropped with { SeenBefore = false }));
        check("Phone setup: quem nunca o ligou continua com o passo do cabo de dados", first?.Detail.StartsWith(Loc.T(Texts.CableTodo), StringComparison.Ordinal) == true);

        var usbOnly = PhoneSetup.Current(PhoneSetup.Steps(dropped with { Usb = new PhoneUsbState(true, null, "Samsung") }));
        check("Phone setup: visto no USB mas fora do adb, a depuração USB mostra os mesmos passos (não o Build number 7 vezes)", usbOnly?.Step == PhoneStep.NoUsbDebugging && usbOnly.Detail == Loc.T(Texts.PhoneDropped));
        var phone = Src("Views/MainWindow.Phone.cs");
        check("Phone setup: o guia de ativar a depuração USB não aparece para quem já a tinha", phone.Contains("_setupBusy == null && !st.SeenBefore ? st : null") && phone.Contains("SeenBefore = _phoneSeenReady,"));

        foreach (var lang in new[] { "pt-BR", "es", "ru", "tr" })
        {
            var json = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", lang + ".json"));
            var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json.TrimStart((char)0xFEFF))!;
            check($"Phone setup: os passos estão traduzidos ({lang})", map.TryGetValue(Texts.PhoneDropped, out var t) && t.Split('\n').Length == 5 && t.Contains("4."));
        }
    }
}
