#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// Correções da ligação do telemóvel: a placa escolhida é a do telemóvel que o adb lê (um adaptador Ethernet USB-C com o driver NCM
// ou um segundo telemóvel não passam por ele), o adb só confirma os dados móveis com o Wi-Fi lido e o servidor de confiança, um erro
// do adb não é "sem telemóvel", e no hotspot o Wi-Fi do telemóvel numa rede conta. Um teste por correção, pelo comportamento.
static class Correcoes123TelemovelTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static async Task Run(Action<string, bool, string> check)
    {
        DongleNcm(check);
        await WifiPorLer(check);
        AdbNaoConfiavel(check);
        await AdbSemServidor(check);
        HotspotComWifi(check);
        GameOnlyPorIp(check);
        IphoneACarregar(check);
        IpDeCasaComIdade(check);
    }

    // ------------------------------------------------------------ Um iPhone a carregar ao lado do Android que faz a ligação

    // Sem rede de casa e sem adb, um Android em USB tethering pode partilhar o Wi-Fi de casa: "Mobile data not confirmed". Com um iPhone
    // também no cabo (só a carregar), o resultado era false para qualquer saída, mesmo a do Android: verde com o IP de casa.
    static void IphoneACarregar(Action<string, bool, string> check)
    {
        var android = new Adapter { Index = 9941, Name = "Ethernet test", IsPhone = true, Up = true, Description = "Remote NDIS based Internet Sharing Device", LocalIp = "192.0.2.42", Gateway = "192.0.2.129" };
        var iphone = new Adapter { Index = 9942, Name = "Ethernet iPhone test", IsPhone = true, Up = true, Description = "Apple Mobile Device Ethernet", LocalIp = "192.0.2.52", Gateway = "192.0.2.1" };
        var comIphone = MainWindow.MobileUnconfirmed(false, android, iphone: true, adbReady: false, homeIpFromHome: false);
        var saidaIphone = MainWindow.MobileUnconfirmed(false, iphone, iphone: true, adbReady: false, homeIpFromHome: false);
        check("Ligação: um iPhone no cabo a carregar não confirma os dados móveis de um Android sem adb (a saída do iPhone continua confirmada)",
            comIphone && !saidaIphone, $"android={comIphone} iphone={saidaIphone}");
        var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_s", Instance)!.SetValue(window, new Settings());
        typeof(MainWindow).GetField("_appleOnUsb", Instance)!.SetValue(window, true);
        var report = new GuardReport { HasHome = false, Candidate = android, Adapters = new List<Adapter> { android, iphone } };
        check("Ligação: o mesmo pela janela, com o iPhone no cabo",
            (bool)typeof(MainWindow).GetMethod("MobileUnconfirmedNow", Instance)!.Invoke(window, new object[] { report })!, "");
    }

    // ------------------------------------------------------------ O IP de casa medido uma vez, sem rede de casa

    // Sem rede de casa e sem adb, um IP de casa medido "once" valia para sempre: o router reinicia, o IP de casa muda, o Android volta
    // ao Wi-Fi de casa e a comparação com o IP velho dá "diferente": verde com o IP de casa novo. Agora tem data e um prazo.
    static void IpDeCasaComIdade(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);
        check("IP de casa: medido há pouco serve, há 3 dias ou sem data não serve",
            MainWindow.HomeIpFresh(now.AddMinutes(-30), now) && !MainWindow.HomeIpFresh(now.AddDays(-3), now) && !MainWindow.HomeIpFresh(null, now)
            && !MainWindow.HomeIpFresh(now.AddDays(2), now), "");
        check("IP de casa: a data grava-se na primeira medição e depois de 10 minutos, não a cada medição",
            MainWindow.HomeIpStampDue(null, now) && !MainWindow.HomeIpStampDue(now.AddMinutes(-2), now) && MainWindow.HomeIpStampDue(now.AddMinutes(-11), now), "");

        // (bloqueia, deixa de dizer Protected) pela janela, sem rede de casa e sem adb
        (bool Blocks, bool NotProtected) Window(DateTime? at)
        {
            var android = new Adapter { Index = 9943, Name = "Ethernet test", IsPhone = true, Up = true, Description = "Remote NDIS based Internet Sharing Device", LocalIp = "192.0.2.43", Gateway = "192.0.2.129" };
            var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
            typeof(MainWindow).GetField("_s", Instance)!.SetValue(window, new Settings { LastHomeIp = "203.0.113.77", LastHomeIpFromHome = true, LastHomeIpAt = at });
            var report = new GuardReport { HasHome = false, Candidate = android, Adapters = new List<Adapter> { android } };
            bool Call(string name) => (bool)typeof(MainWindow).GetMethod(name, Instance)!.Invoke(window, new object[] { report })!;
            var blocks = MainWindow.DistrustNow(false, false, false, Call("MobileUnconfirmedNow")) != Distrust.None;
            return (blocks, blocks || Call("MobileUnprovenNow"));
        }
        var old = Window(DateTime.UtcNow.AddDays(-3));
        var noDate = Window(null);
        var recent = Window(DateTime.UtcNow.AddMinutes(-5));
        check("IP de casa: passado o prazo (ou sem data), sem rede de casa e sem adb, deixa de dizer Protected mas não bloqueia servidores nem o CS2",
            old is { Blocks: false, NotProtected: true } && noDate is { Blocks: false, NotProtected: true }, $"velho {old}, sem data {noDate}");
        check("IP de casa: medido há pouco, confirma como antes (Protected, sem bloqueio)", recent is { Blocks: false, NotProtected: false }, recent.ToString());
        check("IP de casa: com o IP do telemóvel igual ao de casa guardado, bloqueia como antes, seja qual for a idade",
            MainWindow.DistrustNow(MainWindow.SameAsHome("203.0.113.77", "203.0.113.77", hasHome: false, homeIpFromHome: true), false, false) == Distrust.SameIp, "");
    }

    // ------------------------------------------------------------ Game only: o aviso de bloqueado compara por IP

    // O Firewall e as rotas trabalham por IP (/32): outra porta de um IP da lista entra pelo telemóvel, e a app dizia "Game only blocked".
    static void GameOnlyPorIp(Action<string, bool, string> check)
    {
        var listed = new[] { "203.0.113.44:60001" };
        check("Game only: outra porta de um IP da lista entra pelo telemóvel e não se diz bloqueada",
            !MainWindow.BlockedByGameOnly("203.0.113.44:60020", listed, "servers", false, false, true, true), "");
        check("Game only: um IP fora da lista continua bloqueado",
            MainWindow.BlockedByGameOnly("198.51.100.44:60001", listed, "servers", false, false, true, true), "");
    }

    static Adapter Dongle() => new() { Index = 5, Name = "Ethernet 3", Description = "UsbNcm Host Device", Id = "{dongle-ncm-test}", Up = true, IsPhone = true, LocalIp = "198.51.100.50", Gateway = "198.51.100.1" };
    static Adapter Rndis() => new() { Index = 12, Name = "Ethernet 4", Description = "Remote NDIS based Internet Sharing Device", Id = "{rndis-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.20", Gateway = "192.0.2.129" };
    static PhoneInfo Ready(bool wifiUnknown = false) => new("R58TESTE01", "device", "Test phone", null, null, 80, WifiUnknown: wifiUnknown);

    /// <summary>A decisão da janela (MobileUnconfirmedNow) sem WPF, timers nem aparelhos.</summary>
    static bool UnconfirmedInWindow(PhoneInfo? phone, bool trusted, bool? tetherOn, params Adapter[] adapters)
    {
        var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_s", Instance)!.SetValue(window, new Settings());
        typeof(MainWindow).GetField("_phone", Instance)!.SetValue(window, phone);
        typeof(MainWindow).GetField("_adbTrusted", Instance)!.SetValue(window, trusted);
        typeof(MainWindow).GetField("_phoneTetherOn", Instance)!.SetValue(window, tetherOn);
        var exit = Net.PickEgress(adapters.ToList(), null, null);
        var report = new GuardReport { HasHome = false, Candidate = exit, Adapters = adapters.ToList() };
        return (bool)typeof(MainWindow).GetMethod("MobileUnconfirmedNow", Instance)!.Invoke(window, new object[] { report })!;
    }

    static T WithUsbIps<T>(string[] ips, Func<T> run)
    {
        var was = Net.PhoneUsbIps.ToArray();
        Net.SetPhoneUsbIps(ips);
        try { return run(); }
        finally { Net.SetPhoneUsbIps(was); }
    }

    // ------------------------------------------------------------ Um dongle Ethernet com o driver UsbNcm, ou um segundo telemóvel

    // O "UsbNcm Host Device" também é o driver de dongles Ethernet USB-C, que ficam IsPhone pelo nome. Com o endereço do telemóvel lido
    // pelo adb, a saída é a placa cujo gateway é o do telemóvel, não a primeira IsPhone da lista; e o adb só confirma os dados móveis
    // da placa que é a dele.
    static void DongleNcm(Action<string, bool, string> check)
    {
        var dongle = Dongle();
        var phone = Rndis();
        var exit = WithUsbIps(new[] { "192.0.2.129" }, () => Net.PickEgress(new List<Adapter> { dongle, phone }, null, null));
        check("Ligação: com um dongle UsbNcm à frente, a saída é a placa com o gateway do telemóvel lido pelo adb",
            exit?.Index == phone.Index, "saída " + (exit?.Index.ToString() ?? "nenhuma"));
        var first = WithUsbIps(Array.Empty<string>(), () => Net.PickEgress(new List<Adapter> { dongle, phone }, null, null));
        check("Ligação: sem os endereços do telemóvel, a primeira placa de telemóvel, como antes", first?.Index == dongle.Index, "saída " + (first?.Index.ToString() ?? "nenhuma"));

        check("Ligação: com o dongle e o telemóvel a partilhar por USB, a saída é o telemóvel e o adb confirma-a",
            WithUsbIps(new[] { "192.0.2.129" }, () => !UnconfirmedInWindow(Ready(), true, true, dongle, phone)), "");
        check("Ligação: com o dongle e o telemóvel sem partilha USB, o dongle não fica confirmado pelo adb (nunca Protected com o IP de casa)",
            WithUsbIps(Array.Empty<string>(), () => UnconfirmedInWindow(Ready(), true, false, dongle)), "");
        var second = new Adapter { Index = 14, Name = "Ethernet 6", Description = "Remote NDIS based Internet Sharing Device #2", Id = "{rndis-2-test}", Up = true, IsPhone = true, LocalIp = "203.0.113.20", Gateway = "203.0.113.129" };
        check("Ligação: com dois Android, o que o adb não lê não fica confirmado por ele",
            WithUsbIps(new[] { "192.0.2.129" }, () => PhoneLink.AdbPhoneIsExit(second, Net.PhoneUsbIps, true, 2) == false
                && PhoneLink.AdbPhoneIsExit(Rndis(), Net.PhoneUsbIps, true, 2)), "");
        check("Ligação: dois telemóveis e nenhum endereço lido: nenhum confirmado pelo adb", !PhoneLink.AdbPhoneIsExit(Rndis(), Array.Empty<string>(), true, 2), "");
        check("Ligação: um só telemóvel com um nome de interface que a app não conhece, com a partilha USB ligada, continua confirmado",
            WithUsbIps(Array.Empty<string>(), () => !UnconfirmedInWindow(Ready(), true, true, Rndis())), "");
    }

    // ------------------------------------------------------------ O Wi-Fi por ler (timeout)

    // O telemóvel aparece no "adb devices" mas a leitura do Wi-Fi dá timeout: fica Ready com o Wi-Fi por ler (WifiUnknown), e isso
    // contava como dados móveis confirmados. Sem rede de casa, o Wi-Fi por ler não pode confirmar nada.
    static async Task WifiPorLer(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        PhoneInfo info;
        Adb.TestRun = a => Task.FromResult(a == "devices" ? new ProcResult(0, "List of devices attached\nR58TESTE01\tdevice\n") : new ProcResult(-2, "Timed out"));
        try { info = await Adb.Status("adb.exe"); }
        finally { Adb.TestRun = was; }
        var reads = 0;
        var steady = Adb.SteadyWifi(info, null, ref reads);
        var exit = Rndis();
        var d = MainWindow.DistrustNow(false, PhoneLink.WifiOn(steady, exit.IsWifi), false,
            MainWindow.MobileUnconfirmed(false, exit, false, PhoneLink.AdbConfirms(steady, true) && PhoneLink.AdbPhoneIsExit(exit, new[] { "192.0.2.129" }, true, 1), false));
        check("Telemóvel: com o Wi-Fi por ler (timeout) e sem rede de casa, os dados móveis não contam como confirmados",
            d != Distrust.None, $"Ready {steady?.Ready}, WifiUnknown {steady?.WifiUnknown}, desconfiança {d}");
        check("Telemóvel: o mesmo pela janela",
            WithUsbIps(new[] { "192.0.2.129" }, () => UnconfirmedInWindow(steady, true, true, exit)), "");

        // Uma leitura certa antes: o timeout mantém-na (SteadyWifi), e ela continua a valer
        reads = 0;
        var known = Adb.SteadyWifi(Ready() with { WifiUnknown = true }, Ready(), ref reads);
        check("Telemóvel: um timeout depois de uma leitura certa mantém-na conhecida (não bloqueia por uma resposta perdida)",
            known is { WifiUnknown: false, WifiOn: false } && PhoneLink.AdbConfirms(known, true), "");
    }

    // ------------------------------------------------------------ Um adb que não é o da app na porta 5037

    // Um programa sem admin à escuta em 127.0.0.1:5037 responde "device" com wifi_on 0, e o "Mobile data not confirmed" desaparecia.
    static void AdbNaoConfiavel(Action<string, bool, string> check)
    {
        check("Telemóvel: as respostas de um adb que não é de confiança não confirmam os dados móveis",
            !PhoneLink.AdbConfirms(Ready(), serverTrusted: false) && PhoneLink.AdbConfirms(Ready(), serverTrusted: true), "");
        check("Telemóvel: pela janela, sem rede de casa, um adb não confiável deixa os dados móveis por confirmar",
            WithUsbIps(new[] { "192.0.2.129" }, () => UnconfirmedInWindow(Ready(), false, true, Rndis()) && !UnconfirmedInWindow(Ready(), true, true, Rndis())), "");
    }

    // ------------------------------------------------------------ O adb que não chega ao seu servidor

    // O adb sai com 1 e "cannot connect to daemon" (outro programa tem a porta 5037): não é "nenhum telemóvel", é um adb que não
    // respondeu; o Phone setup não manda ligar a depuração USB, que já está ligada.
    static async Task AdbSemServidor(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        PhoneInfo? info, kept;
        var before = new PhoneInfo("R58TESTE01", "device", "Test phone", null, null, 80, WifiOn: true, WifiSsid: "Home test", WifiConnected: true);
        Adb.TestRun = a => Task.FromResult(new ProcResult(1, "* daemon not running; starting now at tcp:5037\nerror: cannot bind to 127.0.0.1:5037\nadb.exe: cannot connect to daemon"));
        try { info = await Adb.Status("adb.exe"); kept = await Adb.Status("adb.exe", before); }
        finally { Adb.TestRun = was; }
        check("Telemóvel: um adb que não chega ao seu servidor (exit 1, cannot connect to daemon) não dá \"nenhum telemóvel\"",
            info?.State != "none", "estado " + (info?.State ?? "nenhum (adb sem resposta)"));
        check("Telemóvel: com uma leitura antes, o erro do adb mantém-na (o Wi-Fi ligado continua a bloquear)", ReferenceEquals(kept, before), "");
        var step = PhoneSetup.Next(new PhoneSetupState { AdbTool = true, AdbState = info?.State, Usb = new PhoneUsbState(true, null, "Samsung") });
        check("Phone setup: com o adb sem servidor, o passo é o da ferramenta do telemóvel, não ligar a depuração USB",
            step == PhoneStep.AdbFailed, "passo " + step);
    }

    // ------------------------------------------------------------ Hotspot com o Wi-Fi do telemóvel numa rede

    // No hotspot, com o adb a dizer que o Wi-Fi do próprio telemóvel está ligado a uma rede, o hotspot pode estar a partilhar essa rede
    // (partilha de Wi-Fi) e não os dados móveis.
    static void HotspotComWifi(Action<string, bool, string> check)
    {
        var hotspot = new Adapter { Index = 9951, Name = "Wi-Fi test", Id = "{wifi-hotspot-test2}", Up = true, IsWifi = true, LocalIp = "192.0.2.50", Gateway = "192.0.2.1", Ssid = "Phone hotspot test" };
        var phone = new PhoneInfo("R58TESTE01", "device", "Test phone", null, null, 80, WifiOn: true, WifiSsid: "Home test", WifiConnected: true);
        var d = MainWindow.DistrustNow(false, PhoneLink.WifiOn(phone, hotspot.IsWifi), false,
            MainWindow.MobileUnconfirmed(false, hotspot, false, adbReady: true, homeIpFromHome: false));
        check("Hotspot: com o Wi-Fi do telemóvel ligado a uma rede e sem rede de casa, a ligação não conta como dados móveis confirmados",
            d != Distrust.None, "desconfiança " + d);
        check("Hotspot: Wi-Fi do telemóvel ligado mas em nenhuma rede, ou sem dizer qual, não bloqueia",
            !PhoneLink.WifiOn(phone with { WifiConnected = false, WifiSsid = null }, true) && !PhoneLink.WifiOn(phone with { WifiConnected = null, WifiSsid = null }, true), "");
    }
}
