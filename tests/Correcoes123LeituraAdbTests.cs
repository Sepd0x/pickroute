#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// Os endereços do telemóvel lidos pelo adb: uma leitura que falhou (erro do adb, timeout) não diz nada. Os endereços USB do telemóvel
// (Net.PhoneUsbIps) e a partilha USB ficam como estavam, como o Wi-Fi faz (Adb.SteadyWifi); só uma resposta lida os muda. Pela janela,
// com um adb de mentira (Adb.TestRun).
static class Correcoes123LeituraAdbTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Serial = "R58TESTE01";

    public static async Task Run(Action<string, bool, string> check)
    {
        await LeituraFalhada(check);
    }

    static Adapter Dongle() => new() { Index = 5, Name = "Ethernet 3", Description = "UsbNcm Host Device", Id = "{dongle-ncm-test}", Up = true, IsPhone = true, LocalIp = "198.51.100.50", Gateway = "198.51.100.1" };
    static Adapter Rndis() => new() { Index = 12, Name = "Ethernet 4", Description = "Remote NDIS based Internet Sharing Device", Id = "{rndis-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.20", Gateway = "192.0.2.129" };

    static MainWindow Window(bool tetherOn)
    {
        var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_s", Instance)!.SetValue(window, new Settings());
        typeof(MainWindow).GetField("_adb", Instance)!.SetValue(window, "adb.exe");
        typeof(MainWindow).GetField("_phone", Instance)!.SetValue(window, new PhoneInfo(Serial, "device", "Test phone", null, null, 80));
        typeof(MainWindow).GetField("_adbTrusted", Instance)!.SetValue(window, true);
        typeof(MainWindow).GetField("_phoneTetherOn", Instance)!.SetValue(window, (bool?)tetherOn);
        return window;
    }

    /// <summary>Uma leitura dos endereços pela janela (ReadPhoneAddresses), com o adb a responder por <paramref name="adb"/>.</summary>
    static async Task Read(MainWindow window, Func<string, ProcResult> adb)
    {
        typeof(MainWindow).GetField("_phoneAddrsAt", Instance)!.SetValue(window, DateTime.MinValue);   // sem a espera de 5 s entre leituras
        var was = Adb.TestRun;
        Adb.TestRun = a => Task.FromResult(adb(a));
        try { await (Task)typeof(MainWindow).GetMethod("ReadPhoneAddresses", Instance)!.Invoke(window, new object[] { Serial })!; }
        finally { Adb.TestRun = was; }
    }

    static bool? Tether(MainWindow window) => (bool?)typeof(MainWindow).GetField("_phoneTetherOn", Instance)!.GetValue(window);

    static bool Unconfirmed(MainWindow window, params Adapter[] adapters)
    {
        var report = new GuardReport { HasHome = false, Candidate = Net.PickEgress(adapters.ToList(), null, null), Adapters = adapters.ToList() };
        return (bool)typeof(MainWindow).GetMethod("MobileUnconfirmedNow", Instance)!.Invoke(window, new object[] { report })!;
    }

    static ProcResult Fails(string args) => new(-2, "Timed out");
    static ProcResult NoUsbAddress(string args) => args.Contains("ip -4 -o addr show")
        ? new ProcResult(0, "1: lo    inet 127.0.0.1/8 scope host lo\n14: rmnet_data0    inet 198.51.100.7/30 scope global rmnet_data0\n")
        : new ProcResult(0, "mtp,adb\n");

    // A meio de uma partida, um "ip -4 -o addr show" que demora mais de 6 s (timeout) limpava os endereços do telemóvel e punha a
    // partilha a desligada: com um dongle UsbNcm também no PC, a saída voltava à primeira placa e ficava "Mobile data not confirmed",
    // o CS2 bloqueado até à leitura seguinte.
    static async Task LeituraFalhada(Action<string, bool, string> check)
    {
        var was = Net.PhoneUsbIps.ToArray();
        try
        {
            // Dongle e telemóvel, o endereço do telemóvel lido antes
            Net.SetPhoneUsbIps(new[] { "192.0.2.129" });
            var window = Window(tetherOn: true);
            var before = Unconfirmed(window, Dongle(), Rndis());
            await Read(window, Fails);
            var after = Unconfirmed(window, Dongle(), Rndis());
            check("Telemóvel: uma leitura dos endereços que falhou (timeout) não limpa os endereços do telemóvel nem desliga a partilha",
                Net.PhoneUsbIps.SequenceEqual(new[] { "192.0.2.129" }) && Tether(window) == true, $"endereços [{string.Join(", ", Net.PhoneUsbIps)}], partilha {Tether(window)}");
            check("Telemóvel: com um dongle no PC, os dados móveis continuam confirmados depois da leitura falhada",
                !before && !after, $"antes {before}, depois {after}");

            // Um erro do adb (exit 1) é o mesmo que um timeout
            await Read(window, a => new ProcResult(1, "error: device offline"));
            check("Telemóvel: um erro do adb nos endereços também não muda nada", Net.PhoneUsbIps.SequenceEqual(new[] { "192.0.2.129" }) && Tether(window) == true, "");

            // Uma resposta lida sem endereço USB e com a partilha desligada muda-os
            await Read(window, NoUsbAddress);
            check("Telemóvel: uma resposta lida sem endereço USB e com a partilha desligada muda-os",
                Net.PhoneUsbIps.Count == 0 && Tether(window) == false, $"endereços [{string.Join(", ", Net.PhoneUsbIps)}], partilha {Tether(window)}");
            check("Telemóvel: e aí os dados móveis deixam de estar confirmados", Unconfirmed(window, Dongle(), Rndis()), "");

            // Um só telemóvel, que a app conhece pela partilha ligada: os endereços respondem, a partilha (getprop) dá timeout
            Net.SetPhoneUsbIps(Array.Empty<string>());
            var single = Window(tetherOn: true);
            var singleBefore = Unconfirmed(single, Rndis());
            await Read(single, a => a.Contains("getprop") ? Fails(a) : NoUsbAddress(a));
            check("Telemóvel: a partilha por ler (timeout no getprop) fica como estava e os dados móveis continuam confirmados",
                Tether(single) == true && !singleBefore && !Unconfirmed(single, Rndis()), $"partilha {Tether(single)}");
            await Read(single, NoUsbAddress);
            check("Telemóvel: a partilha lida como desligada muda-a", Tether(single) == false && Unconfirmed(single, Rndis()), $"partilha {Tether(single)}");
        }
        finally { Net.SetPhoneUsbIps(was); }

        // A peça do adb: falhou é null, uma resposta vazia é uma lista vazia
        var keep = Adb.TestRun;
        try
        {
            Adb.TestRun = a => Task.FromResult(Fails(a));
            var failed = await Adb.SharingAddresses("adb.exe", Serial);
            var tetherFailed = await Adb.TetherState("adb.exe", Serial);
            Adb.TestRun = a => Task.FromResult(NoUsbAddress(a));
            var empty = await Adb.SharingAddresses("adb.exe", Serial);
            var tetherOff = await Adb.TetherState("adb.exe", Serial);
            check("Adb: a leitura falhada dos endereços e da partilha distingue-se de uma resposta vazia",
                failed == null && tetherFailed == null && empty is { Count: 0 } && tetherOff == false, $"{failed?.Count} {tetherFailed} {empty?.Count} {tetherOff}");
        }
        finally { Adb.TestRun = keep; }
    }
}
