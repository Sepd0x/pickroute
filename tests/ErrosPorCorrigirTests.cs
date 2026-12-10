using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Erros ainda por corrigir, um teste por erro: cada um diz o comportamento certo e falha enquanto o erro estiver no código. Só corre
// com o seu filtro; entra na corrida completa quando as correções entrarem. Primeiro o comportamento (pastas temporárias, Guard com
// broker e Firewall falsos, adb falso, Cs2ConfigStore num userdata inventado); só se lê a fonte quando o comportamento precisa da
// janela ou do Windows a sério, e cada um desses diz porquê.
static class ErrosPorCorrigirTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        if (open < 0) return "";
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    /// <summary>Um membro com corpo de expressão (=&gt;): da assinatura até ao ; que o fecha.</summary>
    static string Expr(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var end = src.IndexOf(';', i);
        return end < 0 ? src[i..] : src[i..(end + 1)];
    }

    /// <summary>O texto de <paramref name="from"/> (a primeira ou a última vez) até ao <paramref name="to"/> seguinte.</summary>
    static string Between(string src, string from, string to, bool last = false)
    {
        var i = last ? src.LastIndexOf(from, StringComparison.Ordinal) : src.IndexOf(from, StringComparison.Ordinal);
        if (i < 0) return "";
        var j = src.IndexOf(to, i + from.Length, StringComparison.Ordinal);
        return j < 0 ? src[i..] : src[i..j];
    }

    static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-erros-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static async Task Guarded(Action<string, bool, string> check, string name, Func<Task> test)
    {
        try { await test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        await Guarded(check, "1 fim de sessão", () => { FimDeSessao(check); return Task.CompletedTask; });
        await Guarded(check, "2 hotspot e métrica", () => HotspotMetrica(check));
        await Guarded(check, "3 arranque", () => { Arranque(check); return Task.CompletedTask; });
        await Guarded(check, "4 reinstalar noutro disco", () => { ReinstalarNoutroDisco(check); return Task.CompletedTask; });
        await Guarded(check, "5 PC da 1.2.1", () => { PcDa121(check); return Task.CompletedTask; });
        await Guarded(check, "12 lista da Valve", () => { ListaDaValve(check); return Task.CompletedTask; });
        await Guarded(check, "13 chaveta no nome", () => { ChavetaNoNome(check); return Task.CompletedTask; });
        await Guarded(check, "14 outros jogos ao trocar de conta", () => { OutrosJogos(check); return Task.CompletedTask; });
        await Guarded(check, "15 idle do CS2", () => { IdleDoCs2(check); return Task.CompletedTask; });
        await Guarded(check, "16 loginusers.vdf", () => { LoginUsers(check); return Task.CompletedTask; });
        await Guarded(check, "17 settings.json por ler", () => { SettingsPorLer(check); return Task.CompletedTask; });
        await Guarded(check, "18 dongle NCM", () => { DongleNcm(check); return Task.CompletedTask; });
        await Guarded(check, "19 Wi-Fi por ler", () => WifiPorLer(check));
        await Guarded(check, "20 adb sem servidor", () => AdbSemServidor(check));
        await Guarded(check, "21 hotspot com Wi-Fi", () => { HotspotComWifi(check); return Task.CompletedTask; });
    }

    // ------------------------------------------------------------ 1. Windows a desligar com Keep

    // Com Keep (ou o CS2 aberto) o kill switch e o cadeado do CS2 ficam, e com a app fechada nada vigia o IP local do telemóvel: passam a
    // bloquear de qualquer ligação, como no fecho com Keep e no crash (Guard.ClosedRules). Lido na fonte: o fim de sessão do Windows
    // só acontece com a janela aberta e o Windows a sério.
    static void FimDeSessao(Action<string, bool, string> check)
    {
        var end = Body(Src("Views", "MainWindow.Window.cs"), "void OnSessionEnding()");
        check("Fim de sessão do Windows com Keep: o kill switch e o cadeado do CS2 passam a bloquear de qualquer ligação, como no fecho com Keep e no crash",
            end.Length > 0 && (end.Contains("ClosedRules") || end.Contains("BlockEverySource")), "");
    }

    // ------------------------------------------------------------ 2. Save mobile data num hotspot, e depois de um crash

    /// <summary>O broker que só guarda as placas que o restauro pediu para repor.</summary>
    sealed class Broker : INetworkBroker
    {
        public readonly List<int> Reset = new();
        public void ApplyRule(Firewall.FwRule rule) { }
        public void RemoveRule(string name) { }
        public int BlockEverySource(string name) => 0;
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { }
        public (int Removed, int Left) RemoveLegacyRules() => (0, 0);
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> DeleteRoute(Net.Route route) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => Task.FromResult(new ProcResult(0, ""));
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes)
        {
            lock (Reset) Reset.AddRange(indexes);
            return Task.FromResult(new ProcResult(0, ""));
        }
    }

    // O Save mobile data também se aplica a um hotspot (PcOffPhoneNext aceita IsWifi). Sem owned.json, o restauro é o que lhe devolve
    // a rota por defeito: tem de pedir também a placa Wi-Fi, não só as IsPhone. E um crash não devolve a métrica como o fecho com Keep.
    static async Task HotspotMetrica(Action<string, bool, string> check)
    {
        var hotspot = new Adapter { Index = 9931, Name = "Wi-Fi test", Id = "{wifi-hotspot-test}", Up = true, IsWifi = true, LocalIp = "192.0.2.30", Gateway = "192.0.2.1", Ssid = "Hotspot test" };
        var home = new Adapter { Index = 9932, Name = "Home test", Id = "{home-erros-test}", Up = true, LocalIp = "198.51.100.20", Gateway = "198.51.100.1" };
        // O caso que o restauro tem de desfazer: num hotspot o Save mobile data aplica-se
        var applies = Guard.PcOffPhoneNext(true, "servers", "servers", hotspot, true, -1, true, 999) == Guard.PcOffPhoneStep.Apply;

        var dir = Path.Combine(Path.GetTempPath(), "pickroute-erros-guard-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        var net = new Broker();
        var g = new Guard(Path.Combine(dir, "owned.json"),
            routes: new Guard.RouteTable(() => Task.FromResult(new List<Net.Route>()), _ => Task.FromResult(new ProcResult(0, ""))),
            net: net, firewall: new Guard.FirewallView(() => null, _ => true, () => new FirewallRules()), scan: () => new List<Adapter> { hotspot, home });
        try { await g.RestoreAll(Array.Empty<string>(), keepRegions: false); }
        finally { Drop(dir); }
        check("Restauro sem owned.json: a placa Wi-Fi do hotspot também recebe de volta a rota por defeito (não só as placas IsPhone)",
            applies && net.Reset.Contains(hotspot.Index), $"aplica-se no hotspot {applies}, placas pedidas: {string.Join(",", net.Reset)}");

        // Lido na fonte: o crash só se vê com o processo a cair, e o RemoveOnCrash é estático, sem a placa a que a métrica foi aplicada
        var crash = Between(Src("App.xaml.cs"), "AppDomain.CurrentDomain.UnhandledException +=", "Telemetry.Fatal(");
        var onCrash = Body(Src("Core", "Network", "Guard.cs"), "public static bool RemoveOnCrash(");
        var both = crash + onCrash;
        check("Crash com Save mobile data ligado: a placa do telemóvel recebe de volta a rota por defeito e a métrica automática, como no fecho com Keep",
            crash.Length > 0 && (both.Contains("KeepPcOffAdapter") || both.Contains("Metric") || both.Contains("PcOffPhone")), "");
    }

    // ------------------------------------------------------------ 3. O arranque com uma sync que lança

    // Uma sync que lança no arranque (o SyncNow volta a lançar o erro) não pode deixar a app sem o tick de 5 s, sem ouvir as mudanças
    // de rede e sem o PowerModeChanged. Lido na fonte: o Startup só corre com a janela.
    static void Arranque(Action<string, bool, string> check)
    {
        var start = Body(Src("MainWindow.xaml.cs"), "async Task Startup()");
        int sync = start.IndexOf("await SyncNow(force: true)", StringComparison.Ordinal), tick = start.IndexOf("_tick.Start()", StringComparison.Ordinal),
            net = start.IndexOf("NetworkAddressChanged", StringComparison.Ordinal), power = start.IndexOf("PowerModeChanged", StringComparison.Ordinal);
        var before = sync >= 0 && tick >= 0 && net >= 0 && power >= 0 && tick < sync && net < sync && power < sync;
        var guarded = start.Contains("finally") || Regex.IsMatch(start, @"try\s*\{\s*await SyncNow\(force: true\);");
        check("Arranque: se a primeira sync lança, o tick, as mudanças de rede e o PowerModeChanged começam na mesma",
            start.Length > 0 && (before || guarded), "");
    }

    // ------------------------------------------------------------ 4. Remove com Keep noutro disco e reinstalar

    // Remove com Keep tira a entrada do registo e o exe, mas deixa D:\Program Files\Pickroute\SRT_Dados. Reinstalar: o Setup.Existing só
    // lê o registo e o Setup.Needed dá instalação nova no C:, longe dos dados guardados. A instalação tem de procurar o SRT_Dados que
    // ficou nos Program Files dos outros discos. Lido na fonte: precisa do registo da máquina (HKLM) e de discos a sério.
    static void ReinstalarNoutroDisco(Action<string, bool, string> check)
    {
        var run = Body(Src("Program.cs"), "static int RunInstall(");
        var cut = run.IndexOf("Setup.Needed(", StringComparison.Ordinal);
        var before = cut < 0 ? run : run[..cut];
        var existing = Body(Src("Core", "Setup.cs"), "public static string Existing(");
        bool LooksElsewhere(string t) => t.Contains("FixedRoots") || t.Contains("HomeOn") || t.Contains("HasData");
        check("Reinstalar depois de Remove com Keep noutro disco: a instalação encontra o SRT_Dados que ficou nesse disco em vez de instalar de novo no C:",
            run.Length > 0 && (LooksElsewhere(before) || LooksElsewhere(existing)), "");
    }

    // ------------------------------------------------------------ 5. O PC que a 1.2.1 deixou

    // A 1.2.1 deixava o exe nos Program Files e o SRT_Dados vazio, sem entrada no registo nem escolhas guardadas: reinstalar tem de
    // mostrar os passos, como numa instalação nova.
    static void PcDa121(Action<string, bool, string> check)
    {
        var tmp = Temp("setup");
        try
        {
            var from = Path.Combine(tmp, "Downloads");
            var target = Path.Combine(tmp, "Program Files", "Pickroute");
            Directory.CreateDirectory(from);
            Directory.CreateDirectory(Path.Combine(target, AppIds.DataFolder));
            File.WriteAllText(Path.Combine(target, AppIds.ExeName), "");
            check("Instalar por cima do que a 1.2.1 deixou (exe e SRT_Dados vazio, sem registo): mostra os passos de uma instalação nova",
                Setup.Needed(from, target, null, existing: null), "");
        }
        finally { Drop(tmp); }
    }

    // ------------------------------------------------------------ 12. A lista de relays da Valve

    // Um relay ou um pop com o tipo errado (um número em vez de objeto, ipv4 em número, desc em número, geo em texto) fica de fora e o
    // resto da lista lê-se, como um port_range mau. Antes deitava a lista inteira fora.
    static void ListaDaValve(Action<string, bool, string> check)
    {
        static string Sdr(string bad) =>
            "{\"revision\":7,\"pops\":{\"tst\":{\"desc\":\"Test City\",\"geo\":[-9.1,38.7],\"relays\":[{\"ipv4\":\"203.0.113.10\",\"port_range\":[27015,27060]}]},\"bad\":" + bad + "}}";
        var cases = new (string What, string Pop)[]
        {
            ("relay em número", "{\"desc\":\"Bad\",\"relays\":[5]}"),
            ("ipv4 em número", "{\"desc\":\"Bad\",\"relays\":[{\"ipv4\":3405803787,\"port_range\":[27015,27060]}]}"),
            ("desc em número", "{\"desc\":7,\"relays\":[{\"ipv4\":\"203.0.113.11\",\"port_range\":[27015,27060]}]}"),
            ("geo em texto", "{\"desc\":\"Bad\",\"geo\":[\"a\",\"b\"],\"relays\":[{\"ipv4\":\"203.0.113.12\",\"port_range\":[27015,27060]}]}"),
            ("pop em texto", "\"x\""),
        };
        var broke = new List<string>();
        foreach (var (what, pop) in cases)
        {
            try
            {
                var cfg = Regions.Parse(Sdr(pop), DateTime.UnixEpoch);
                if (!cfg.Pops.Any(p => p.Code == "tst")) broke.Add(what + ": a cidade boa saiu");
            }
            catch (Exception ex) { broke.Add(what + ": " + ex.GetType().Name); }
        }
        check("Regiões: um relay ou pop com o tipo errado fica de fora e o resto da lista da Valve lê-se", broke.Count == 0, string.Join(" | ", broke));
    }

    // ------------------------------------------------------------ 13. Uma chaveta no nome da conta

    // Um PersonaName "{" ou "}" entre aspas é texto, como o Steam o lê: as contas a seguir continuam na lista e o loginusers.vdf dá a
    // volta igual (sem isso a troca de conta recusa escrever o ficheiro).
    static void ChavetaNoNome(Action<string, bool, string> check)
    {
        static string Users(string persona) => "\"users\"\n{\n\t\"76561198000000051\"\n\t{\n\t\t\"AccountName\"\t\t\"ana\"\n\t\t\"PersonaName\"\t\t\"" + persona
            + "\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n\t\"76561198000000052\"\n\t{\n\t\t\"AccountName\"\t\t\"bia\"\n\t\t\"PersonaName\"\t\t\"b\"\n\t}\n}\n";
        string Read(string persona)
        {
            var a = Steam.ParseAccounts(Users(persona));
            var ok = a.Count == 2 && a[0].PersonaName == persona && a[1].AccountName == "bia" && VdfNode.RoundTrips(Users(persona));
            return ok ? null : $"\"{persona}\": {a.Count} conta(s), ida e volta {VdfNode.RoundTrips(Users(persona))}";
        }
        var bad = new[] { Read("{"), Read("}") }.Where(x => x != null).ToList();
        check("Contas: um PersonaName \"{\" ou \"}\" entre aspas é texto: as contas a seguir leem-se e o loginusers.vdf dá a volta igual",
            bad.Count == 0, string.Join(" | ", bad));
    }

    // ------------------------------------------------------------ 14. Outros jogos abertos ao trocar de conta

    // A troca de conta fecha o Steam (-shutdown e, passados 20 s, Kill): só perguntava com o CS2 aberto, e o Dota 2 ou o Deadlock
    // abertos morriam sem pergunta. Lido na fonte: a pergunta é da janela e os jogos são processos a sério.
    static void OutrosJogos(Action<string, bool, string> check)
    {
        var sw = Body(Src("Views", "MainWindow.Accounts.cs"), "async Task<bool> SwitchTo(AccountItem a");
        check("Trocar de conta com o Dota 2 ou o Deadlock abertos pergunta antes de fechar o Steam, como com o CS2",
            sw.Length > 0 && (sw.Contains("RegionGames") || sw.Contains("Dota") || sw.Contains("Deadlock") || sw.Contains("OtherGames")), "");
    }

    // ------------------------------------------------------------ 15. Abrir o CS2 com o idle do CS2 a correr

    // Com o idle do 730 a correr o Steam recusa abrir o CS2 ao lado do helper (SteamGames): Join e Reopen paravam esse idle antes do
    // Steam.Launch. Lido na fonte: abrir o CS2 precisa do Steam e da janela.
    static void IdleDoCs2(Action<string, bool, string> check)
    {
        var connect = Body(Src("Views", "MainWindow.Servers.cs"), "async Task<bool> Connect(ServerItem s");
        var reopen = Body(Src("Views", "MainWindow.Kick.cs"), "async Task ReopenCs2WithConsole()");
        bool StopsIdle(string t) => t.Contains("Cs2AppId") || t.Contains("_games") || t.Contains("StopIdle");
        check("Join e Reopen com o idle do CS2 a correr: o idle do 730 para antes de o Steam abrir o CS2",
            connect.Length > 0 && reopen.Length > 0 && StopsIdle(connect) && StopsIdle(reopen), $"Join {StopsIdle(connect)}, Reopen {StopsIdle(reopen)}");
    }

    // ------------------------------------------------------------ 16. Escrever o loginusers.vdf

    /// <summary>Um ficheiro aberto onde a escrita falha (disco cheio): o que já tinha sido cortado fica cortado.</summary>
    sealed class FailingWrite : FileStream
    {
        public FailingWrite(string path) : base(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read) { }
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("There is not enough space on the disk.");
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("There is not enough space on the disk.");
    }

    // O WriteAll cortava o ficheiro (SetLength(0)) e só depois escrevia: uma escrita que falha deixava o loginusers.vdf vazio. E a cópia
    // .srt-backup de antes não ia ao disco (sem Flush(true)).
    static void LoginUsers(Action<string, bool, string> check)
    {
        var dir = Temp("loginusers");
        try
        {
            var path = Path.Combine(dir, "loginusers.vdf");
            const string before = "\"users\"\n{\n\t\"76561198000000061\"\n\t{\n\t\t\"AccountName\"\t\t\"ana\"\n\t}\n}\n";
            File.WriteAllText(path, before);
            try
            {
                using var fs = new FailingWrite(path);
                Steam.WriteAll(fs, Encoding.UTF8.GetBytes(before.Replace("ana", "bia")));
            }
            catch (IOException) { }
            var now = File.ReadAllText(path);
            check("Contas: uma escrita do loginusers.vdf que falha deixa o ficheiro como estava, nunca vazio", now == before, $"{now.Length} caracteres");
        }
        finally { Drop(dir); }

        // Lido na fonte: que a cópia chegou ao disco só se vê cortando a energia a meio
        var backup = Body(Src("Core", "Steam", "SteamAccounts.cs"), "static string BackupLoginUsers(");
        check("Contas: a cópia .srt-backup do loginusers.vdf vai ao disco (Flush(true)) antes de o ficheiro ser escrito",
            backup.Length > 0 && backup.Contains("Flush(true)"), "");
    }

    // ------------------------------------------------------------ 17. Um settings.json que não se leu no arranque

    // O Store salta em silêncio as gravações de um ficheiro que não se leu no arranque: o Log diz uma vez, mas a janela não, e cada
    // mudança nas definições perde-se ao reiniciar. Lido na fonte: o aviso é da janela.
    static void SettingsPorLer(Action<string, bool, string> check)
    {
        var src = Path.Combine(SecurityTests.Repo(), "src");
        var files = Directory.GetFiles(Path.Combine(src, "Views"), "*.cs").Append(Path.Combine(src, "MainWindow.xaml.cs"))
            .Where(f => !f.EndsWith("MainWindow.Telemetry.cs", StringComparison.OrdinalIgnoreCase));
        var seen = files.Where(f => Regex.IsMatch(File.ReadAllText(f), @"Store\.(HeldSaves|Held\w*|IsHeld\w*|Unreadable\w*)")).Select(f => Path.GetFileName(f)).ToList();
        check("Definições: um settings.json que não se leu no arranque diz na janela que as mudanças não ficam guardadas (não só no Log)",
            seen.Count > 0, string.Join(", ", seen));
    }

    // ------------------------------------------------------------ 18. Um dongle Ethernet com o driver UsbNcm

    // O "UsbNcm Host Device" também é o driver de dongles Ethernet USB-C, que ficam IsPhone pelo nome. Com o endereço do telemóvel lido
    // pelo adb, a saída é a placa cujo gateway é o do telemóvel, não a primeira IsPhone da lista.
    static void DongleNcm(Action<string, bool, string> check)
    {
        var dongle = new Adapter { Index = 5, Name = "Ethernet 3", Description = "UsbNcm Host Device", Id = "{dongle-ncm-test}", Up = true, IsPhone = true, LocalIp = "198.51.100.50", Gateway = "198.51.100.1" };
        var phone = new Adapter { Index = 12, Name = "Ethernet 4", Description = "Remote NDIS based Internet Sharing Device", Id = "{rndis-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.20", Gateway = "192.0.2.129" };
        var was = Net.PhoneUsbIps.ToArray();
        Net.SetPhoneUsbIps(new[] { "192.0.2.129" });
        try
        {
            var exit = Net.PickEgress(new List<Adapter> { dongle, phone }, null, null);
            check("Ligação: com um dongle UsbNcm à frente, a saída é a placa com o gateway do telemóvel lido pelo adb",
                exit?.Index == phone.Index, "saída " + (exit?.Index.ToString() ?? "nenhuma"));
        }
        finally { Net.SetPhoneUsbIps(was); }
    }

    // ------------------------------------------------------------ 19 e 20. O adb que não responde

    // O telemóvel aparece no "adb devices" mas a leitura do Wi-Fi dá timeout: fica Ready com o Wi-Fi por ler (WifiOn false), e isso
    // contava como dados móveis confirmados. Sem rede de casa, o Wi-Fi por ler não pode confirmar nada. Comportamento pelo adb falso e
    // pelas regras públicas; o adbReady que a janela passa ao MobileUnconfirmed lê-se na fonte (MobileUnconfirmedNow), porque a
    // correção tanto pode ser no Adb como aí.
    static async Task WifiPorLer(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        PhoneInfo info;
        Adb.TestRun = a => Task.FromResult(a == "devices" ? new ProcResult(0, "List of devices attached\nR58TESTE01\tdevice\n") : new ProcResult(-2, "Timed out"));
        try { info = await Adb.Status("adb.exe"); }
        finally { Adb.TestRun = was; }
        var reads = 0;
        var steady = Adb.SteadyWifi(info, null, ref reads);
        var exit = new Adapter { Index = 9941, Name = "Phone test", Description = "Remote NDIS based Internet Sharing Device", Id = "{phone-erros-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.40", Gateway = "192.0.2.129" };
        var d = MainWindow.DistrustNow(false, PhoneLink.WifiOn(steady, exit.IsWifi), false,
            MainWindow.MobileUnconfirmed(false, exit, false, steady?.Ready == true, false));
        var window = Expr(Src("Views", "MainWindow.Protection.cs"), "bool MobileUnconfirmedNow(GuardReport rep)");
        check("Telemóvel: com o Wi-Fi por ler (timeout) e sem rede de casa, os dados móveis não contam como confirmados",
            d != Distrust.None || window.Contains("WifiUnknown"), $"Ready {steady?.Ready}, WifiUnknown {steady?.WifiUnknown}, desconfiança {d}");
    }

    // O adb sai com 1 e "cannot connect to daemon" (o servidor do adb não arrancou): não é "nenhum telemóvel", é um adb que não respondeu.
    static async Task AdbSemServidor(Action<string, bool, string> check)
    {
        var was = Adb.TestRun;
        PhoneInfo info;
        Adb.TestRun = a => Task.FromResult(new ProcResult(1, "* daemon not running; starting now at tcp:5037\nerror: cannot bind to 127.0.0.1:5037\nadb.exe: cannot connect to daemon"));
        try { info = await Adb.Status("adb.exe"); }
        finally { Adb.TestRun = was; }
        check("Telemóvel: um adb que não chega ao seu servidor (exit 1, cannot connect to daemon) não dá \"nenhum telemóvel\"",
            info?.State != "none", "estado " + (info?.State ?? "nenhum (adb sem resposta)"));
    }

    // ------------------------------------------------------------ 21. Hotspot com o Wi-Fi do telemóvel numa rede

    // No hotspot, com o adb a dizer que o Wi-Fi do próprio telemóvel está ligado a uma rede, o hotspot pode estar a partilhar essa rede
    // (partilha de Wi-Fi) e não os dados móveis. O PhoneLink.WifiOn ignorava o Wi-Fi num hotspot e o MobileUnconfirmed exige IsWifi
    // false: sem rede de casa, nada desconfiava.
    static void HotspotComWifi(Action<string, bool, string> check)
    {
        var hotspot = new Adapter { Index = 9951, Name = "Wi-Fi test", Id = "{wifi-hotspot-test2}", Up = true, IsWifi = true, LocalIp = "192.0.2.50", Gateway = "192.0.2.1", Ssid = "Phone hotspot test" };
        var phone = new PhoneInfo("R58TESTE01", "device", "Test phone", null, null, 80, WifiOn: true, WifiSsid: "Home test", WifiConnected: true);
        var d = MainWindow.DistrustNow(false, PhoneLink.WifiOn(phone, hotspot.IsWifi), false,
            MainWindow.MobileUnconfirmed(false, hotspot, false, adbReady: true, homeIpFromHome: false));
        check("Hotspot: com o Wi-Fi do telemóvel ligado a uma rede e sem rede de casa, a ligação não conta como dados móveis confirmados",
            d != Distrust.None, "desconfiança " + d);
    }

}
