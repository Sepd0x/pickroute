using System.IO;
using SRT;
using SRT.Core;

// Change IP ao mesmo tempo que outras coisas: o cabo fora nos segundos sem dados, o Quit a meio do reset do tethering, uma automação
// que troca o IP, a verificação do IP novo e o botão do tethering. Comandos do telemóvel inventados: nada sai para um telemóvel.
static class TrocaIpConflitosTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string start)
    {
        var i = src.IndexOf(start);
        if (i < 0) return "";
        var end = src.IndexOf("\n    }\n", i);
        return end < 0 ? src[i..] : src[i..end];
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        // ---- o cabo sai nos segundos em que o modo de avião está ligado: o "on" fica pendente até o telemóvel voltar
        var sent = new List<string>();
        var (err, used) = await Adb.Cycle("adb.exe", "SER9", Adb.Method.Airplane, 0,
            shell: c => { sent.Add(c); return Task.FromResult(new ProcResult(0, "")); },
            shellOn: c => { sent.Add(c); return Task.FromResult(new ProcResult(1, "error: device 'SER9' not found")); });
        check("Cabo fora no modo de avião: a troca diz que não voltou a ligar", err != null && used == Adb.Method.Airplane, err ?? "null");
        check("E o comando que desliga o modo de avião fica pendente (antes saía do finally e ninguém o mandava)",
            Adb.PendingOn is { Serial: "SER9", On: "cmd connectivity airplane-mode disable" }, Adb.PendingOn?.ToString() ?? "null");
        check("Outro telemóvel não o recebe", !await Adb.ResendPendingOn("OUTRO", c => Task.FromResult(new ProcResult(0, ""))) && Adb.PendingOn != null, "");
        check("Com o telemóvel ainda sem responder fica pendente", !await Adb.ResendPendingOn("SER9", c => Task.FromResult(new ProcResult(1, "error: device offline"))) && Adb.PendingOn != null, "");
        var back = new List<string>();
        check("O telemóvel volta: o modo de avião é desligado e nada fica pendente",
            await Adb.ResendPendingOn("SER9", c => { back.Add(c); return Task.FromResult(new ProcResult(0, "")); })
            && back.SequenceEqual(new[] { "cmd connectivity airplane-mode disable" }) && Adb.PendingOn == null, string.Join(", ", back));
        var (ok, _) = await Adb.Cycle("adb.exe", "SER9", Adb.Method.MobileData, 0, shell: c => Task.FromResult(new ProcResult(0, "")));
        check("Uma troca que voltou a ligar os dados não deixa nada pendente", ok == null && Adb.PendingOn == null, "");

        var phone = Src("Views", "MainWindow.Phone.cs");
        var core = Body(phone, "async Task RefreshPhoneCore(");
        check("A leitura do telemóvel manda o pendente quando ele volta, fora de uma troca",
            core.Contains("info?.Ready == true && !_changingIp && Adb.PendingOn?.Serial == info.Serial") && core.Contains("await Adb.ResendPendingOn(info.Serial)")
            && core.IndexOf("ResendPendingOn") > core.IndexOf("_phone = info;"), "");

        // ---- Quit a meio do reset do tethering: o rndis fica pendente e o Exit manda-o
        var steps = new List<string>();
        Adb.PendingCommand mid = null;
        var r = await Adb.ResetUsbTether("adb.exe", "SER9", c => { steps.Add(c); if (c.EndsWith("rndis")) mid = Adb.PendingTether; return Task.FromResult(new ProcResult(0, "")); }, _ => Task.CompletedTask);
        check("Reset do tethering: entre o só carregar e o rndis fica o rndis pendente",
            r.Ok && mid is { Serial: "SER9", On: "svc usb setFunctions rndis" } && Adb.PendingTether == null, mid?.ToString() ?? "null");
        await Adb.ResetUsbTether("adb.exe", "SER9", c => Task.FromResult(c.EndsWith("rndis") ? new ProcResult(1, "error: device offline") : new ProcResult(0, "")), _ => Task.CompletedTask);
        check("Com o rndis sem passar continua pendente para o Exit", Adb.PendingTether is { On: "svc usb setFunctions rndis" }, "");
        await Adb.ResetUsbTether("adb.exe", "SER9", c => Task.FromResult(new ProcResult(0, "")), _ => Task.CompletedTask);
        check("E um reset que passou limpa-o", Adb.PendingTether == null, "");
        var pendingOn = Body(Src("Core", "Phone", "Adb.cs"), "public static void SendPendingOn()");
        check("O Exit manda os dados primeiro e depois o tethering", pendingOn.Contains("new[] { _pendingOn, _pendingTether }"), "");

        // ---- a troca só acaba depois de o IP novo ser verificado: nem automações, nem comandos, nem o botão antes disso
        var servers = Src("Views", "MainWindow.Servers.cs");
        check("IpChanging junta a troca e a verificação do IP novo", servers.Contains("bool IpChanging => _changingIp || _ipChangeQuiet;")
            && servers.Contains("bool CommandBusy => _command != null || IpChanging || _switching || _rejoining;"), "");
        var auto = Src("Views", "MainWindow.Automation.cs");
        check("As automações esperam também pela verificação", auto.Contains("public string Busy => w._command ?? (w.IpChanging ? Loc.T(\"Change IP\")"), "");
        check("O Change IP de uma automação corre como comando (Cancel e pílula, como o Next account)",
            auto.Contains("await w.RunCommand(Loc.T(\"Change IP\"), Loc.T(\"starting…\"), () => w.ChangeIp(confirm: false))"), "");
        var begin = Body(Src("Views", "MainWindow.Activity.cs"), "bool BeginCommand(");
        check("Um comando durante a verificação diz \"still busy\"", begin.Contains("if (_command != null || IpChanging || _switching || _rejoining)"), "");
        var change = Body(phone, "async Task<bool> ChangeIp(bool confirm)");
        check("Uma segunda troca durante a verificação não começa", change.Contains("if (IpChanging) return false;"), "");
        check("O botão só volta depois da verificação", phone.Contains("ChangeIpBtn.IsEnabled = !IpChanging && ChangeIpReady;")
            && change.IndexOf("UpdatePhoneCheck();   // the button comes back once the new IP is checked") > change.IndexOf("_ipChangeQuiet = false;"), "");
        check("Sem telemóvel depois das esperas a troca não rebenta no Wi-Fi", change.Contains("if (_phone?.WifiOn == true && !hotspot)") && !change.Contains("if (_phone.WifiOn"), "");

        // ---- o botão do tethering e a linha do Phone setup não pedem outro tethering a meio da troca
        check("Turn on USB tethering a meio da troca: still busy", Body(phone, "async void Tether_Click(").Contains("if (IpChanging) { Toast(TetherBusyText, Tone.Warn); return; }"), "");
        check("A linha do Phone setup também", phone.Contains("case PhoneStep.TetherOff when IpChanging:\n                    why = TetherBusyText;"), "");
        // ---- "Turn off protection?" do tray ou do --cmd a meio de um Change IP: o Cancel dela não cala o fim da troca
        var off = Body(Src("Views", "MainWindow.Protection.cs"), "async Task<bool> TurnProtectionOff(bool ask)");
        check("O Cancel do Turn off protection repõe o _commandDeclined do comando que corre",
            off.Contains("var declined = _commandDeclined;") && off.Contains("_commandDeclined = declined;\n            return false;")
            && off.IndexOf("var declined = _commandDeclined;") < off.IndexOf("await Ask(Loc.T(\"Turn off protection?\")"), "");
        check("O texto já está traduzido", LocTests.Translated.All(c => Loc.Load(c) is var l && l.ContainsKey("Still busy with {0}. {1} didn't start.") && l.ContainsKey("USB tethering")), "");
    }
}
