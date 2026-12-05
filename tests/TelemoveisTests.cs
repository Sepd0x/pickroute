#nullable enable
using System.IO;
using System.Text.Json;
using SRT;
using SRT.Core;

// 1.2.0. "Did it work with your phone?": uma linha com Yes e No no fim do Phone setup (pronto, ou parado num passo) e na Connection,
// só com as estatísticas ligadas, uma vez por telemóvel e forma de ligar, sem nada pessoal (nem IP, operadora, IMEI, série ou nome
// do telemóvel), para o POST /v1/phone sem ID. E a ajuda do Phone setup onde mais falha: USB tethering, o driver RNDIS e o Confiar
// do iPhone.
static class TelemoveisTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static List<string> Fields(string json) => JsonDocument.Parse(json).RootElement.EnumerateObject().Select(p => p.Name).ToList();

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-tm-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try { Factos(check); Corpo(check); Envio(check, tmp); Contrato(check); Ajuda(check); Linguas(check); Codigo(check); }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null!, null!, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // Um Android com tudo o que o ADB lê, operadora e Wi-Fi incluídos: só a marca, o modelo e a versão podem sair
    static readonly PhoneInfo Galaxy = new("R5CT1234ABC", "device", "SM-S918B", "Vodafone PT", "5G", 81, true, "Casa Silva", true, false, "samsung", "14.0.1");

    static void Factos(Action<string, bool, string> check)
    {
        var f = PhoneAsk.Facts(false, false, Galaxy, "Samsung");
        check("Telemóveis: Android por USB com ADB dá marca, modelo, Android 14 e usb",
            f == new PhoneFacts("samsung", "SM-S918B", "android", "14", "usb"), f?.ToString() ?? "null");
        check("Telemóveis: o mesmo pelo hotspot dá hotspot", PhoneAsk.Facts(false, true, Galaxy, null)?.Link == "hotspot", "");
        check("Telemóveis: iPhone é só \"iPhone\", sem versão (a app não a lê)",
            PhoneAsk.Facts(true, false, null, "Apple") == new PhoneFacts("apple", "iPhone", "ios", null, "iphone_usb")
            && PhoneAsk.Facts(true, true, null, null)!.Link == "hotspot", "");
        var noAdb = PhoneAsk.Facts(false, false, new PhoneInfo(null, "none", null, null, null, null), "Samsung");
        check("Telemóveis: sem ADB só o fabricante que o Windows vê no USB, sem modelo nem versão",
            noAdb == new PhoneFacts("samsung", null, "android", null, "usb"), noAdb?.ToString() ?? "null");
        check("Telemóveis: sem nada que diga o que é o telemóvel não pergunta",
            PhoneAsk.Facts(false, true, null, null) == null && PhoneAsk.Facts(false, false, null, "Android") == null, "");
        check("Telemóveis: um modelo com caracteres estranhos ou comprido demais não sai",
            PhoneAsk.ModelOf("<b>x</b>") == null && PhoneAsk.ModelOf(new string('A', 41)) == null && PhoneAsk.ModelOf("Pixel 8 Pro") == "Pixel 8 Pro"
            && PhoneAsk.ModelOf("Ana's phone") == null && PhoneAsk.BrandOf("Redmi") == "redmi" && PhoneAsk.BrandOf("") == null, "");
        check("Telemóveis: a chave de \"uma vez\" é o telemóvel e a forma de ligar",
            f!.Key == "samsung|SM-S918B|usb" && PhoneAsk.Facts(false, true, Galaxy, null)!.Key != f.Key, "");
        check("Telemóveis: o nome na linha (Samsung SM-S918B, Google Pixel 8, iPhone, sem modelo)",
            PhoneAsk.PhoneName(f) == "Samsung SM-S918B" && PhoneAsk.PhoneName(new("google", "Pixel 8", "android", "15", "usb")) == "Google Pixel 8"
            && PhoneAsk.PhoneName(new("apple", "iPhone", "ios", null, "iphone_usb")) == "iPhone" && PhoneAsk.PhoneName(noAdb!) == "A Samsung phone", "");
    }

    static void Corpo(Action<string, bool, string> check)
    {
        var f = PhoneAsk.Facts(false, false, Galaxy, null)!;
        var yes = PhoneAsk.Body(f, true, "tetheroff", false);
        var no = PhoneAsk.Body(f, false, "tetheroff", true);
        check("Telemóveis: o envio leva só estes campos",
            Fields(no).SequenceEqual(new[] { "v", "app", "brand", "model", "os", "osv", "link", "ok", "step", "dev" }), string.Join(",", Fields(no)));
        var lower = (yes + no).ToLowerInvariant();
        check("Telemóveis: nada pessoal no envio (número de série, operadora, Wi-Fi, bateria, ID)",
            !lower.Contains("r5ct1234abc") && !lower.Contains("vodafone") && !lower.Contains("casa silva") && !lower.Contains("\"id\"") && !lower.Contains("81")
            && !lower.Contains("imei") && !lower.Contains("serial"), no);
        using var y = JsonDocument.Parse(yes);
        using var n = JsonDocument.Parse(no);
        check("Telemóveis: Yes nunca leva passo; No leva o passo onde estava",
            y.RootElement.GetProperty("step").ValueKind == JsonValueKind.Null && n.RootElement.GetProperty("step").GetString() == "tetheroff"
            && n.RootElement.GetProperty("ok").GetBoolean() == false && n.RootElement.GetProperty("dev").GetBoolean(), "");
        check("Telemóveis: um passo que não é da lista não sai", PhoneAsk.StepOf(false, "C:\\Users\\x") == null && PhoneAsk.StepOf(false, "done") == "done", "");
        var ver = Updater.Clean(AppInfo.Version.Split('+')[0]);
        check("Telemóveis: a linha mostra antes o que vai (com a versão da app), com o passo no caso do No",
            PhoneAsk.Preview(f, "USB tethering").Contains($"Samsung SM-S918B, Android 14, USB tethering, Pickroute {ver}") && PhoneAsk.Preview(f, "USB tethering").Contains("that setup stopped at USB tethering. No ID or IP.")
            && PhoneAsk.Preview(f, null).Contains("and your answer.") && PhoneAsk.Preview(f, null).StartsWith(Texts.AskWhy + " Optional report:", StringComparison.Ordinal), PhoneAsk.Preview(f, null));
        check("Telemóveis: quando aparece (estatísticas, já perguntado, a funcionar, parado 90 s)",
            !PhoneAsk.Due(false, f, null, true, 999) && !PhoneAsk.Due(true, null, null, true, 999) && !PhoneAsk.Due(true, f, new[] { f.Key }, true, 999)
            && PhoneAsk.Due(true, f, new[] { "outro|x|usb" }, true, 0) && !PhoneAsk.Due(true, f, null, false, PhoneAsk.StuckSeconds - 1) && PhoneAsk.Due(true, f, null, false, PhoneAsk.StuckSeconds), "");
        check("Telemóveis: depois de um No volta a perguntar só quando passa a funcionar",
            PhoneAsk.AskedKey(f, false) == f.Key + "|no" && PhoneAsk.AskedKey(f, true) == f.Key && PhoneAsk.AskedKey(f, null) == f.Key
            && PhoneAsk.Due(true, f, new[] { f.Key + "|no" }, true, 0) && !PhoneAsk.Due(true, f, new[] { f.Key + "|no" }, false, 999)
            && !PhoneAsk.Due(true, f, new[] { f.Key + "|no", f.Key }, true, 0), "");
    }

    static void Envio(Action<string, bool, string> check, string tmp)
    {
        var f = PhoneAsk.Facts(false, false, Galaxy, null)!;
        var sent = new List<(string Url, string Body)>();
        Telemetry.TestSend = (url, body) => { lock (sent) sent.Add((url, body)); return Task.FromResult(true); };

        // desligadas: nada sai, e a linha nunca aparece (a lista do que já foi perguntado fica vazia)
        var off = Path.Combine(tmp, "off.json");
        Telemetry.Start(false, () => ("game", "usb", new()), false, off);
        var r0 = Telemetry.SendPhone(f, true, null).Result;
        Telemetry.PhoneAskedFor(f);
        check("Telemóveis: com as estatísticas desligadas nada sai", !r0 && sent.Count == 0 && Telemetry.PhonesAsked().Count == 0, string.Join(" ", sent.Select(s => s.Url)));

        var on = Path.Combine(tmp, "on.json");
        Telemetry.Start(false, () => ("game", "usb", new()), true, on);
        Telemetry.EnsureId(on);
        var id = JsonDocument.Parse(File.ReadAllText(on)).RootElement.TryGetProperty("Id", out var v) ? v.GetString() ?? "" : "";
        var r1 = Telemetry.SendPhone(f, false, "wifion").Result;
        (string Url, string Body) one;
        lock (sent) one = sent.LastOrDefault();
        check("Telemóveis: ligadas, vai para /v1/phone", r1 && one.Url != null && one.Url.EndsWith("/v1/phone", StringComparison.Ordinal), one.Url ?? "nada");
        check("Telemóveis: o envio não leva o ID da instalação", id.Length == 32 && one.Body != null && !one.Body.Contains(id) && !Fields(one.Body).Contains("id"), one.Body ?? "");
        Telemetry.PhoneAskedFor(f, false);
        check("Telemóveis: um No fica guardado à parte", Telemetry.PhonesAsked().Contains(f.Key + "|no") && !Telemetry.PhonesAsked().Contains(f.Key), "");
        Telemetry.PhoneAskedFor(f, true);
        Telemetry.PhoneAskedFor(f);
        check("Telemóveis: perguntado uma vez por telemóvel e forma de ligar (guardado no PC)",
            Telemetry.PhonesAsked().Count(k => k == f.Key) == 1 && File.ReadAllText(on).Contains("samsung|SM-S918B|usb"), "");
        for (var i = 0; i < 30; i++) Telemetry.PhoneAskedFor(new PhoneFacts("brand" + i, "M" + i, "android", null, "usb"));
        check("Telemóveis: no máximo 20 guardados", Telemetry.PhonesAsked().Count == 20, Telemetry.PhonesAsked().Count.ToString());
        Telemetry.SetOff(true);
        lock (sent) sent.Clear();
        var r2 = Telemetry.SendPhone(f, true, null).Result;
        check("Telemóveis: desligadas a meio, nada mais sai", !r2 && sent.Count == 0, "");
    }

    static void Contrato(Action<string, bool, string> check)
    {
        var c = TelemetryTests.Contract();
        if (!c.TryGetProperty("phone", out var p)) { check("Telemóveis: o contract.json tem o bloco phone", false, ""); return; }
        List<string> L(string k) => p.GetProperty(k).EnumerateArray().Select(x => x.GetString()!).ToList();
        check("Telemóveis: as formas de ligar são as mesmas na app e no Worker", L("links").SequenceEqual(PhoneAsk.Links), string.Join(",", L("links")));
        check("Telemóveis: os passos são os mesmos na app e no Worker", L("steps").SequenceEqual(PhoneAsk.Steps), string.Join(",", L("steps")));
        var setup = c.GetProperty("setup").EnumerateArray().Select(x => x.GetString()!).ToList();
        check("Telemóveis: cada passo do Phone setup (e o hotspot) pode ser o passo do No",
            setup.All(PhoneAsk.Steps.Contains) && PhoneAsk.Steps.Contains(PhoneSetup.HotspotKey), "");
        check("Telemóveis: os sistemas são android e ios, e o público só com 3 relatos",
            L("os").SequenceEqual(new[] { "android", "ios" }) && p.GetProperty("minReports").GetInt32() == 3, "");
        var f = new PhoneFacts("samsung", "SM-S918B", "android", "14", "usb");
        check("Telemóveis: o envio cabe no teto do Worker", System.Text.Encoding.UTF8.GetByteCount(PhoneAsk.Body(f, false, "usbdrivererror", false)) < p.GetProperty("bodyBytes").GetInt32(), "");
    }

    static void Ajuda(Action<string, bool, string> check)
    {
        var tether = PhoneSetup.Steps(new PhoneSetupState { AdbTool = true, AdbState = "device", Tethered = false, Usb = new PhoneUsbState(true, null, "Samsung") })
            .First(i => i.Step == PhoneStep.TetherOff);
        var a = PhoneSetup.LiveDetail(tether, Texts.TetherHelpAfterSeconds - 1);
        var b = PhoneSetup.LiveDetail(tether, Texts.TetherHelpAfterSeconds);
        var c = PhoneSetup.LiveDetail(tether, 2 * Texts.TetherHelpAfterSeconds);
        check("Ajuda: USB tethering parado diz o que mais falha (cinzento, depois o driver RNDIS)",
            a == tether.Detail && b.Contains(Texts.TetherGreyedOut) && !b.Contains("RNDIS") && c.Contains(Texts.TetherNoDriver), "");
        var hot = PhoneSetup.Steps(new PhoneSetupState { AdbTool = true, AdbState = "none", HotspotAsked = true, PcWifi = true }).First(i => i.Step == PhoneStep.TetherOff);
        check("Ajuda: a linha do hotspot não leva a ajuda do cabo", !PhoneSetup.LiveDetail(hot, 999).Contains(Texts.TetherGreyedOut), "");
        var trust = PhoneSetup.Steps(new PhoneSetupState { Iphone = true, Usb = new PhoneUsbState(true, null, "Apple") }).First(i => i.Step == PhoneStep.Unauthorized);
        var t = PhoneSetup.LiveDetail(trust, Texts.AllowHelpAfterSeconds, iphone: true);
        check("Ajuda: o Confiar do iPhone diz como voltar a ter a pergunta, e nunca fala de USB debugging",
            t.Contains(Texts.IphoneTrustReset) && !t.Contains(Texts.AllowNoQuestion) && PhoneSetup.LiveDetail(trust, 5, iphone: true) == trust.Detail, "");
        var allow = PhoneSetup.Steps(new PhoneSetupState { AdbTool = true, AdbState = "unauthorized", Usb = new PhoneUsbState(true, null, "Google") }).First(i => i.Step == PhoneStep.Unauthorized);
        check("Ajuda: o Allow do Android fica como estava", PhoneSetup.LiveDetail(allow, Texts.AllowHelpAfterSeconds).Contains(Texts.AllowNoQuestion), "");
        check("Ajuda: o código 28 (sem driver) diz como pôr o RNDIS da Microsoft; o 10 não",
            PhoneSetup.Advice(PhoneStep.UsbDriverError, 28).Contains(Texts.RndisFix) && !PhoneSetup.Advice(PhoneStep.UsbDriverError, 10).Contains("RNDIS"), "");
        check("Ajuda: o painel passa o iPhone ao texto ao vivo", Read("src", "Views", "MainWindow.Phone.cs").Contains("PhoneSetup.LiveDetail(i, seconds, st.Iphone)"), "");
    }

    static readonly string[] Novos =
    {
        Texts.AskQuestion, Texts.AskWhy, Texts.AskThanks, Texts.AskNotSent, Texts.TetherGreyedOut, Texts.TetherNoDriver, Texts.RndisFix, Texts.IphoneTrustReset,
        "An Android phone", "A {0} phone", "Hotspot over Wi-Fi", "iPhone over USB", "No", "Yes", "Not now",
        "Optional report: {0}, {1}, {2}, {3} and your answer. No ID or IP.",
        "Optional report: {0}, {1}, {2}, {3}, your answer, and that setup stopped at {4}. No ID or IP.",
    };

    static void Linguas(Action<string, bool, string> check)
    {
        foreach (var code in new[] { "pt-BR", "es", "ru", "tr" })
        {
            var raw = File.ReadAllText(Path.Combine(Repo, "src", "Lang", code + ".json"));
            using var d = JsonDocument.Parse(raw);
            var faltam = Novos.Where(k => !d.RootElement.TryGetProperty(k, out var v) || string.IsNullOrWhiteSpace(v.GetString())).ToList();
            check($"Telemóveis: os textos novos em {code}", faltam.Count == 0, string.Join(" | ", faltam));
            var mal = Novos.Where(k => d.RootElement.TryGetProperty(k, out var v) && (v.GetString()!.Contains('—') || v.GetString()!.Count(ch => ch == '{') != k.Count(ch => ch == '{'))).ToList();
            check($"Telemóveis: em {code} sem travessões e com os mesmos {{0}}", mal.Count == 0, string.Join(" | ", mal));
            check($"Telemóveis: {code}.json com CRLF", !raw.Replace("\r\n", "").Contains('\n'), "");
        }
        check("Telemóveis: textos em inglês sem travessões", Novos.All(k => !k.Contains('—')), "");
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var ask = Read("src", "Views", "MainWindow.PhoneAsk.cs");
        var xaml = Read("src", "MainWindow.xaml");
        check("Telemóveis: uma linha na página, nunca uma janela (sem Ask, MessageBox nem Toast)",
            !System.Text.RegularExpressions.Regex.IsMatch(ask, @"(?<![\w.])Ask\(") && !ask.Contains("MessageBox") && !ask.Contains("Toast(") && !ask.Contains("new Window"), "");
        check("Telemóveis: as duas linhas existem escondidas (Phone setup e Connection)",
            xaml.Contains("<ContentControl x:Name=\"SetupAsk\" DockPanel.Dock=\"Bottom\" Margin=\"0,12,0,0\" Focusable=\"False\" Visibility=\"Collapsed\"/>")
            && xaml.Contains("<ContentControl x:Name=\"NetAsk\" Margin=\"0,12,0,0\" Focusable=\"False\" Visibility=\"Collapsed\"/>"), "");
        check("Telemóveis: só com as estatísticas ligadas, nos dois sítios",
            ask.Split("var statsOn = Telemetry.Running && !_demo;").Length == 3 && ask.Split("PhoneAsk.Due(statsOn,").Length == 3, "");
        check("Telemóveis: nada sai antes de Yes ou No", ask.Split("Telemetry.SendPhone(").Length == 2 && ask.Contains("yes.Click += (_, _) => Answer(true);") && ask.Contains("no.Click += (_, _) => Answer(false);"), "");
        check("Telemóveis: o Phone setup e a Connection chamam a linha",
            Read("src", "Views", "MainWindow.Phone.cs").Contains("ShowSetupAsk(st, steps, now, seconds);") && Read("src", "Views", "MainWindow.Phone.cs").Contains("UpdateNetAsk();"), "");
        var tel = Read("docs", "TELEMETRY.md");
        check("Telemóveis: o TELEMETRY.md tem a secção do pedido e diz o que nunca sai",
            tel.Contains("\n## Did Pickroute work on this phone?\n") && tel.Contains("`POST /v1/phone`") && tel.Contains("IMEI"), "");
        var priv = Read("docs", "PRIVACY-AND-SECURITY.md");
        check("Telemóveis: a PRIVACY fala da pergunta", priv.Contains("Did Pickroute work on this phone?"), "");
        var log = Read("CHANGELOG.md");
        var unreleased = log[..log.IndexOf("\n## [", log.IndexOf("## [Unreleased]", StringComparison.Ordinal) + 5, StringComparison.Ordinal)];
        check("Telemóveis: o CHANGELOG em [Unreleased]", unreleased.Contains("Did Pickroute work on this phone?") && unreleased.Contains("RNDIS"), "");
        check("Telemóveis: tudo verde só conta depois de a app ver a ligação do telemóvel", ask.Contains("var worked = now == null && !_s.NoPhone && _last?.Egress != null;"), "");
    }
}
