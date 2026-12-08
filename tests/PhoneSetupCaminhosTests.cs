using System.IO;
using SRT;
using SRT.Core;

// O primeiro ecrã do Phone setup com três maneiras (1.2.1): controlo automático (ADB, recomendado), USB tethering à mão e hotspot.
// O ADB só se descarrega com o telemóvel identificado, cada passo do ADB tem a saída sem controlo automático, os bloqueios sem ADB
// têm o seu texto, o ADB é oferecido no máximo 3 vezes e o hotspot avisa antes quando o PC só tem um Wi-Fi.
static class PhoneSetupCaminhosTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Caminho(check);
        Automatico(check);
        UsbAMao(check);
        Hotspot(check);
        UmWifi(check);
        Oferta(check);
        Textos(check);
        Ecra(check);
    }

    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    static readonly PhoneSetupState Nada = new() { AdbTool = false, AdbState = "none" };

    static void Caminho(Action<string, bool, string> check)
    {
        check("Três maneiras: sem nada feito, o primeiro ecrã", PhoneSetup.PathFor(Nada, null, false) == null, "");
        check("Três maneiras: o telemóvel pronto no ADB é o automático, mesmo com USB guardado",
            PhoneSetup.PathFor(Nada with { AdbTool = true, AdbState = "device" }, SetupPath.Usb, false) == SetupPath.Auto, "");
        check("Três maneiras: a maneira guardada volta", PhoneSetup.PathFor(Nada, SetupPath.Hotspot, false) == SetupPath.Hotspot
            && PhoneSetup.PathFor(Nada, SetupPath.Usb, false) == SetupPath.Usb, "");
        check("Três maneiras: quem já tinha o ADB, o hotspot ou o tethering não vê o primeiro ecrã",
            PhoneSetup.PathFor(Nada with { AdbTool = true }, null, false) == SetupPath.Auto
            && PhoneSetup.PathFor(Nada with { Hotspot = true }, null, false) == SetupPath.Hotspot
            && PhoneSetup.PathFor(Nada with { Tethered = true }, null, false) == SetupPath.Usb, "");
        check("Três maneiras: Choose another way volta ao primeiro ecrã", PhoneSetup.PathFor(Nada with { AdbTool = true, AdbState = "device" }, SetupPath.Auto, true) == null, "");
        // Continue without automatic control com o telemóvel a pedir Allow: fica no USB (não volta ao automático em ciclo)
        check("Três maneiras: Allow por responder não prende no automático quem escolheu USB",
            PhoneSetup.PathFor(Nada with { AdbTool = true, AdbState = "unauthorized" }, SetupPath.Usb, false) == SetupPath.Usb, "");
        check("Três maneiras: o nome guardado ida e volta", PhoneSetup.ParsePath(PhoneSetup.PathKey(SetupPath.Hotspot)) == SetupPath.Hotspot
            && PhoneSetup.ParsePath("usb") == SetupPath.Usb && PhoneSetup.ParsePath("auto") == SetupPath.Auto && PhoneSetup.ParsePath("x") == null && PhoneSetup.ParsePath(null) == null, "");
        check("Três maneiras: sem maneira, os passos são os do automático (como antes)",
            PhoneSetup.Steps(Nada).Any(i => i.Step == PhoneStep.NoUsbDebugging), "");
    }

    static void Automatico(Action<string, bool, string> check)
    {
        var auto = Nada with { Path = SetupPath.Auto };
        var steps = PhoneSetup.Steps(auto);
        check("Automático: o cabo primeiro, o ADB depois", steps[0].Step == PhoneStep.NoUsb && steps[1].Step == PhoneStep.NoAdbTool, string.Join(",", steps.Select(i => i.Step)));
        check("Automático: sem telemóvel, o ADB espera e não descarrega", steps[1].State == PhoneSetup.StepState.Waiting && steps[1].Detail == Texts.AdbAfterPhone
            && PhoneSetup.Current(steps)?.Step == PhoneStep.NoUsb, steps[1].Detail);
        var android = auto with { Usb = new PhoneUsbState(true, null, "Samsung") };
        check("Automático: com o Android no cabo, o ADB é o passo e descarrega", PhoneSetup.PhoneKnown(android) && PhoneSetup.Current(PhoneSetup.Steps(android))?.Step == PhoneStep.NoAdbTool
            && MainWindow.AutoInstallAdb(false, false, false, false, PhoneSetup.PhoneKnown(android)), "");
        check("Automático: um iPhone nunca é o telemóvel para o ADB", !PhoneSetup.PhoneKnown(auto with { Usb = new PhoneUsbState(true, null, "Apple"), Iphone = true }), "");
        check("Automático: o tethering ligado conta como telemóvel no cabo", PhoneSetup.PhoneKnown(auto with { Tethered = true }), "");

        var debug = PhoneSetup.Steps(auto with { AdbTool = true, Usb = new PhoneUsbState(true, null, "Google") }).First(i => i.Step == PhoneStep.NoUsbDebugging);
        check("Automático: a depuração USB tem Continue without automatic control", debug.State == PhoneSetup.StepState.Todo && debug.Second == Texts.ContinueWithoutAuto, debug.Second);
        var fail = PhoneSetup.Steps(android with { AdbFailed = "it took too long" }).First(i => i.Step == PhoneStep.NoAdbTool);
        check("Automático: o download falhado tem Try again e Continue without automatic control", fail.Action == Texts.AdbTryAgain && fail.Second == Texts.ContinueWithoutAuto, "");
        var start = PhoneSetup.Steps(android with { AdbTool = true, AdbState = null }).First(i => i.Step == PhoneStep.AdbFailed);
        check("Automático: o ADB que não arranca tem Try again e Continue without automatic control", start.Action == Texts.AdbTryAgain && start.Second == Texts.ContinueWithoutAuto, "");
        var offline = PhoneSetup.Steps(android with { AdbTool = true, AdbState = "offline" }).First(i => i.Step == PhoneStep.Offline);
        check("Automático: o telemóvel offline tem Try again e Continue without automatic control", offline.Action == Texts.AdbTryAgain && offline.Second == Texts.ContinueWithoutAuto, "");
        var allow = PhoneSetup.Steps(android with { AdbTool = true, AdbState = "unauthorized" }).First(i => i.Step == PhoneStep.Unauthorized);
        check("Automático: o Allow tem Continue without automatic control", allow.Second == Texts.ContinueWithoutAuto, "");
        var onHotspot = PhoneSetup.Steps(Nada with { Hotspot = true, Path = SetupPath.Auto });
        check("Automático: no hotspot o ADB só espera pelo Change IP, sem a saída", onHotspot.All(i => i.Second == null), "");

        // O cabo sem ADB fica pronto (tour, 2.ª ronda) fora do automático; no automático escolhido a depuração continua a ser o passo
        var tetheredNoAdb = android with { AdbTool = true, Tethered = true };
        check("Automático: escolhido, com o tethering à mão a depuração USB continua a ser o passo, com a saída",
            !PhoneSetup.CableWithoutAdb(tetheredNoAdb) && PhoneSetup.Current(PhoneSetup.Steps(tetheredNoAdb)) is { Step: PhoneStep.NoUsbDebugging, Second: not null }, "");
        check("Automático: sem caminho escolhido, o cabo sem ADB fica pronto como na tour", PhoneSetup.CableWithoutAdb(tetheredNoAdb with { Path = null }), "");
        var tether = PhoneSetup.Steps(android with { AdbTool = true, AdbState = "device", TetherFailed = true }).First(i => i.Step == PhoneStep.TetherOff);
        check("Automático: o telemóvel que recusa o tethering diz para o ligar nas definições, com Try again",
            tether.Detail.StartsWith(Texts.TetherAutoFailed) && tether.Detail.Contains("Mobile Hotspot and Tethering") && tether.Action == Texts.AdbTryAgain, tether.Detail);

        var phone = Src("Views", "MainWindow.Phone.cs");
        var open = phone[phone.IndexOf("async Task RunPhoneSetup()", StringComparison.Ordinal)..phone.IndexOf("async Task AutoInstallIfKnown", StringComparison.Ordinal)];
        check("Automático: abrir o Phone setup já não descarrega o ADB", !open.Contains("SetupInstallAdb"), "");
        check("Automático: o download sai da leitura de 2 s, só no automático e com o telemóvel conhecido",
            phone.Contains("st?.Path != SetupPath.Auto") && phone.Contains("PhoneSetup.PhoneKnown(st)") && phone.Contains("await AutoInstallIfKnown(st);"), "");
        check("Automático: Continue without automatic control passa ao USB", phone.Contains("async void SetupSecond_Click") && phone.Contains("await PickSetupPath(SetupPath.Usb);"), "");
        check("Automático: Turn on falhado fica marcado para a linha", phone.Contains("_tetherFailed = adapter == null"), "");
    }

    static void UsbAMao(Action<string, bool, string> check)
    {
        var usb = Nada with { Path = SetupPath.Usb, Usb = new PhoneUsbState(true, null, "Samsung") };
        var steps = PhoneSetup.Steps(usb, samsung: true);
        check("USB à mão: nenhum passo do ADB", steps.All(i => i.Step is not (PhoneStep.NoAdbTool or PhoneStep.AdbFailed or PhoneStep.NoUsbDebugging or PhoneStep.Unauthorized or PhoneStep.Offline or PhoneStep.WifiOn)),
            string.Join(",", steps.Select(i => i.Step)));
        var tether = steps.First(i => i.Step == PhoneStep.TetherOff);
        check("USB à mão: o tethering diz o menu da marca e para manter os dados móveis", tether.State == PhoneSetup.StepState.Todo && tether.Detail.Contains("Mobile Hotspot and Tethering")
            && tether.Detail.Contains(Texts.UsbKeepData) && tether.Action == Texts.HotspotUse && tether.Quiet, tether.Detail);
        var later = PhoneSetup.LiveDetail(tether, 2 * Texts.TetherHelpAfterSeconds);
        check("USB à mão: o cinzento e o RNDIS ao fim de um tempo", later.Contains(Texts.TetherGreyedOut) && later.Contains(Texts.TetherNoDriver), later);
        var noCable = PhoneSetup.Steps(Nada with { Path = SetupPath.Usb });
        check("USB à mão: sem cabo, o cabo é o passo e o hotspot fica como segunda via", PhoneSetup.Current(noCable)?.Step == PhoneStep.NoUsb && noCable[0].Quiet
            && noCable[0].Detail.Contains(Texts.CableHotspotByHand), noCable[0].Detail);
        var driver = PhoneSetup.Steps(usb with { Usb = new PhoneUsbState(true, 28, "Samsung") }, samsung: true)[0];
        check("USB à mão: o erro real do driver (código) e, só no 28, o RNDIS", driver.Detail.Contains("code 28") && driver.Detail.Contains("Remote NDIS"), driver.Detail);
        var ok = PhoneSetup.Steps(usb with { Tethered = true });
        check("USB à mão: ligado é pronto sem ADB", PhoneSetup.Current(ok) == null && ok.All(i => i.State == PhoneSetup.StepState.Ok), "");
        var iphone = PhoneSetup.Steps(Nada with { Path = SetupPath.Usb, Usb = new PhoneUsbState(true, null, "Apple"), Iphone = true });
        check("USB à mão: um iPhone tem os passos do iPhone (Trust, driver da Apple)", iphone.Any(i => i.Title == "Trust this computer") && iphone.Any(i => i.Title == "Apple driver"), "");
    }

    static void Hotspot(Action<string, bool, string> check)
    {
        var hs = Nada with { Path = SetupPath.Hotspot };
        var steps = PhoneSetup.Steps(hs);
        check("Hotspot: só a ligação, nada de cabo nem ADB", steps.Count == 1 && steps[0].Title == "Connection" && steps[0].Action == Texts.HotspotWifiList, string.Join(",", steps.Select(i => i.Title)));
        check("Hotspot: com um cabo só a carregar, a confirmação continua a ser do hotspot",
            PhoneSetup.JoiningHotspot(hs with { HotspotAsked = true, Usb = new PhoneUsbState(true, null, "Google") }) && !PhoneSetup.HotspotPending(hs with { HotspotAsked = true, Usb = new PhoneUsbState(true, null, "Google") }), "");
        check("Hotspot: conta como hotspot no funil", PhoneSetup.CountKey(PhoneStep.TetherOff, hs) == PhoneSetup.HotspotKey, "");
        var away = hs with { Hotspot = true, HotspotProblem = "x", HotspotElsewhere = true };
        check("Hotspot: o PC voltou ao Wi-Fi de casa", PhoneSetup.HotspotAwayText(away) == "x\n" + Texts.HotspotSwitchedAway, PhoneSetup.HotspotAwayText(away));
        check("Hotspot: o hotspot desligou-se sozinho", PhoneSetup.HotspotAwayText(away with { HotspotElsewhere = false }) == "x\n" + Texts.HotspotGone, "");
        check("Hotspot: com o nome escondido pelo Windows fica o como entrar", PhoneSetup.HotspotAwayText(away with { HotspotProblem = Net.SsidLocationText }).EndsWith(Texts.HotspotTodo), "");
        check("Hotspot: a linha vermelha usa o texto do caso", PhoneSetup.Steps(away)[0].Detail == PhoneSetup.HotspotAwayText(away), "");
        check("Hotspot: sem Wi-Fi no PC diz que não dá", PhoneSetup.Steps(hs with { PcWifi = false })[0].Detail == Texts.ChooseHotspotNoWifi, "");
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("Hotspot: Wi-Fi list antes de pedir abre a lista e fica à espera da rede", phone.Contains("case PhoneStep.TetherOff when _setupState?.Path == SetupPath.Hotspot:"), "");
        check("Hotspot: sem casa, diz que o Game only não separa e não muda o modo sozinho",
            phone.Contains("now == null && st.Hotspot && st.HomeLost ?") && phone.Contains("\"\\n\" + Loc.T(Texts.HotspotNoHome)") && Texts.HotspotNoHome.Contains("Game only") && Texts.HotspotNoHome.Contains("USB tethering"), "");
    }

    static Adapter A(string name, bool wifi, bool up = true, string gw = "192.0.2.1", string desc = null, bool phone = false, bool vpn = false) =>
        new() { Name = name, Description = desc ?? name, IsWifi = wifi, Up = up, Gateway = up ? gw : null, LocalIp = up ? "192.0.2.10" : null, IsPhone = phone, IsVpn = vpn };

    static void UmWifi(Action<string, bool, string> check)
    {
        check("Um Wi-Fi: só Wi-Fi em casa, avisa", PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true) }), "");
        check("Um Wi-Fi: o Wi-Fi Direct não conta como segundo", PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true), A("Local Area Connection* 1", true, up: false, desc: "Microsoft Wi-Fi Direct Virtual Adapter") }), "");
        check("Um Wi-Fi: com cabo de rede ao router, não avisa", !PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true), A("Ethernet", false) }), "");
        check("Um Wi-Fi: com dois Wi-Fi, não avisa", !PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true), A("Wi-Fi 2", true, up: false, desc: "TP-Link Wireless USB Adapter") }), "");
        check("Um Wi-Fi: Wi-Fi desligado, não avisa (não há casa a perder)", !PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true, up: false) }), "");
        check("Um Wi-Fi: uma VPN não é ligação de casa", PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true), A("wg0", false, vpn: true) }), "");
        check("Um Wi-Fi: o tethering do telemóvel não é ligação de casa", PhoneSetup.HotspotDropsHome(new[] { A("Wi-Fi", true), A("Ethernet 2", false, phone: true, desc: "Remote NDIS based Internet Sharing Device") }), "");
        check("Um Wi-Fi: o aviso a âmbar, o hotspot continua a dar", MainWindow.ChooserHotspotNote(true, true) == (Texts.ChooseHotspotOneWifi, false), "");
        check("Um Wi-Fi: sem Wi-Fi nenhum, o único caso a cinzento", MainWindow.ChooserHotspotNote(false, false) == (Texts.ChooseHotspotNoWifi, true)
            && MainWindow.ChooserHotspotNote(false, true) == (null, false), "");
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("Um Wi-Fi: lido das placas no Phone setup", phone.Contains("HotspotDropsHome = PhoneSetup.HotspotDropsHome(adapters)") && phone.Contains("ChooseHotspotWarn.Foreground = noWifi ? Ui.Faint : Ui.Warn"), "");
    }

    static void Oferta(Action<string, bool, string> check)
    {
        check("Oferta do ADB: a um Android à mão", PhoneSetup.OfferAdb(false, false, 0, false), "");
        check("Oferta do ADB: no máximo 3 vezes", PhoneSetup.OfferAdb(false, false, 2, false) && !PhoneSetup.OfferAdb(false, false, 3, false) && PhoneSetup.AdbOffersMax == 3, "");
        check("Oferta do ADB: No thanks é para sempre", !PhoneSetup.OfferAdb(false, false, 0, true), "");
        check("Oferta do ADB: nunca a um iPhone nem a quem já tem o ADB", !PhoneSetup.OfferAdb(true, false, 0, false) && !PhoneSetup.OfferAdb(false, true, 0, false), "");
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("Oferta do ADB: conta uma vez por Phone setup e guarda", phone.Contains("_adbOfferShown = true;") && phone.Contains("_s.AdbOffers++; SaveSettings();"), "");
        check("Oferta do ADB: No thanks guarda", phone.Contains("_s.AdbNoThanks = true; SaveSettings();"), "");
        check("Oferta do ADB: as definições existem", typeof(Settings).GetProperty(nameof(Settings.AdbOffers)) != null && typeof(Settings).GetProperty(nameof(Settings.AdbNoThanks)) != null
            && typeof(Settings).GetProperty(nameof(Settings.PhoneSetupPath)) != null, "");
    }

    static void Textos(Action<string, bool, string> check)
    {
        check("Textos: a depuração USB diz que a permissão é larga", Texts.DebugSafe.Contains("more access") && Texts.DebugSafe.Contains("trust"), Texts.DebugSafe);
        check("Textos: e como a tirar, com o tethering à mão a funcionar", Texts.DebugUndo.Contains("Revoke USB debugging authorizations") && Texts.DebugUndo.Contains("Tethering by hand keeps working"), "");
        check("Textos: o guia da marca mostra as duas frases", Src("Views", "PhoneGuide.cs").Contains("Loc.T(Texts.DebugSafe) + \"\\n\" + Loc.T(Texts.DebugUndo)"), "");
        check("Textos: o RNDIS já não manda instalar o driver genérico a toda a gente", !Texts.TetherNoDriver.Contains("Remote NDIS Compatible Device") && Texts.TetherNoDriver.Contains("Device Manager"), "");
        check("Textos: o cartão automático pede um novo IP (a operadora pode dar o mesmo) e não promete 4 s",
            Texts.ChooseAutoText.Contains("request a new IP") && !Texts.ChooseAutoText.Contains("4 s") && !Texts.ChooseAutoText.Contains("seconds"), "");
        check("Textos: o aviso do hotspot é o da ronda", Texts.ChooseHotspotOneWifi.StartsWith("Your PC uses Wi-Fi for its home connection."), "");
        check("Textos: o README diz que o ADB espera pelo Android", File.ReadAllText(Path.Combine(SecurityTests.Repo(), "README.md")).Contains("once your Android phone is plugged in"), "");
    }

    static void Ecra(Action<string, bool, string> check)
    {
        var x = Src("MainWindow.xaml");
        var choose = x[x.IndexOf("x:Name=\"SetupChoose\"", StringComparison.Ordinal)..x.IndexOf("Texts.ChooseSmallPrint", StringComparison.Ordinal)];
        check("Ecrã: três cartões com os seus botões", choose.Contains("ChooseAuto_Click") && choose.Contains("ChooseUsb_Click") && choose.Contains("ChooseHotspot_Click"), "");
        check("Ecrã: só o automático é azul cheio de origem", System.Text.RegularExpressions.Regex.Matches(choose, "Style=\"\\{StaticResource Primary\\}\"").Count == 1
            && choose.Contains("x:Name=\"ChooseAutoBtn\" DockPanel.Dock=\"Right\" Style=\"{StaticResource Primary}\""), "");
        check("Ecrã: Recommended e Android only no automático", choose.Contains("Texts.ChooseRecommended") && choose.Contains("Texts.ChooseAndroidOnly"), "");
        check("Ecrã: o aviso do hotspot existe e não desliga o botão por um só Wi-Fi", choose.Contains("x:Name=\"ChooseHotspotWarn\""), "");
        check("Ecrã: Choose another way e a oferta do ADB", x.Contains("Click=\"SetupChooseAnother_Click\"") && x.Contains("x:Name=\"SetupOffer\"") && x.Contains("Click=\"AdbOfferNo_Click\""), "");
        check("Ecrã: a saída sem controlo automático na linha", x.Contains("Click=\"SetupSecond_Click\""), "");
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("Ecrã: com um iPhone o USB passa a recomendado", phone.Contains("ChooseUsbBtn.Style = (Style)FindResource(iphone ? \"Primary\" : \"Btn\");")
            && phone.Contains("ChooseAutoBtn.Style = (Style)FindResource(iphone ? \"Btn\" : \"Primary\");"), "");
    }
}
