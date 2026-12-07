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
        // ---- a Firewall recusa as regras: a proteção não diz que ligou, volta a desligar e diz o que fazer
        var prot = Src("Views", "MainWindow.Protection.cs");
        var on = Body(prot, "async Task<bool> TurnProtectionOn(bool ask)");
        check("Firewall recusada: \"Protection turned on\" só depois de a Firewall aceitar as regras",
            on.IndexOf("if (await ProtectionRefused()) return false;") is var refused && refused > on.IndexOf("await SyncNow(force: true);")
            && on.IndexOf("Log.Ok(\"Protection turned on.\");\n        _ = RefreshPublicIps();") > refused, "");
        var refusedBody = Body(prot, "async Task<bool> ProtectionRefused()");
        check("Firewall recusada: a proteção fica desligada no estado antes da sync, com erro no Log e no toast",
            refusedBody.Contains("_guard.FirewallWriteError is not string why") && refusedBody.IndexOf("_protOn = false;") < refusedBody.IndexOf("await SyncNow(force: true);")
            && refusedBody.Contains("Log.Error(") && refusedBody.Contains("Toast(ProtectionRefusedText(why), Tone.Error);"), "");
        check("Firewall recusada: o Guard diz o erro da última escrita", Src("Core", "Network", "Guard.cs").Contains("public string FirewallWriteError => _fwErrors;"), "");
        var refusedText = MainWindow.ProtectionRefusedText("Access is denied");
        check("Firewall recusada: o texto diz porquê e o que fazer, sem \"blocked\"",
            refusedText.Contains("Access is denied") && refusedText.Contains("Windows Defender Firewall service") && !refusedText.Contains("blocked"), refusedText);
        check("Firewall recusada: o Log não diz \"Servers blocked\" sem regras",
            Guard.BlockedLine("The phone connection's public IP hasn't been checked yet. Servers blocked.", true) == "The phone connection's public IP hasn't been checked yet. Nothing is blocked: Windows Firewall refused the app's rules."
            && Guard.BlockedLine("X. Servers blocked.", false) == "X. Servers blocked.", "");
        var guardSrc = Src("Core", "Network", "Guard.cs");
        check("Firewall recusada: a linha dos servidores bloqueados sai depois de escrever as regras",
            guardSrc.IndexOf("if (blockedLine != null) Log.Warn(BlockedLine(blockedLine, _fwErrors != null));") > guardSrc.IndexOf("FirewallErrorLine(errors, ref _fwErrors) is string line")
            && !guardSrc.Contains("is string blocked) Log.Warn(blocked);"), "");
        var start = Src("MainWindow.xaml.cs");
        check("Ao abrir: a proteção ligada sozinha passa pela mesma verificação, e a Firewall desligada é avisada",
            start.Contains("if (_protOn && !leftOn && !_justUpdated) await ProtectionRefused();") && start.Contains("if (_last?.FirewallProblem is string fwOff) FirewallOffAtStart(fwOff);")
            && start.IndexOf("FirewallOffAtStart(fwOff)") > start.IndexOf("await SyncNow(force: true);"), "");

        // ---- o progresso e o Log dizem o mesmo: o texto do reset só depois de o TetherForChangeIp decidir
        var said = new List<string>();
        var asked = new List<(int, int)>();
        var calls = 0;
        await IpChangeRun.Run(new IpChangeRun.Options(Adb.Method.MobileData, 2, 1, false, "198.51.100.1", new List<string>(), false, false, StaleTether: true),
            new IpChangeRun.Ops
            {
                Cycle = (how, _) => Task.FromResult<(string, Adb.Method)>((null, how)),
                WaitIp = (_, _) => Task.FromResult<string>(++calls > 2 ? "198.51.100.2" : null),
                Tether = (_, _) => throw new InvalidOperationException("Tether sem tentativa"),
                TetherAt = (_, a, of, _) => { asked.Add((a, of)); return Task.FromResult(true); },
                Measure = (_, _, _, _) => Task.FromResult<LinkQuality>(null),
                Progress = said.Add,
            }, CancellationToken.None);
        check("Progresso: com TetherAt o Run não escreve o \"turning it off and on\" por ele", !said.Any(t => t.Contains("turning it off and on")), string.Join(" | ", said));
        check("Progresso: o TetherAt recebe a tentativa e o total (o início, depois a tentativa 1)", asked.SequenceEqual(new[] { (1, 2), (1, 2) }), string.Join(" ", asked));
        var tetherFor = Body(phone, "async Task<bool> TetherForChangeIp(");
        check("Progresso: o TetherForChangeIp escreve o reset só quando o faz",
            tetherFor.Contains("if (reset) ShowProgress(Loc.F(\"Attempt {0}/{1}: nothing comes through the phone's USB tethering: turning it off and on again…\", attempt, of));")
            && tetherFor.IndexOf("if (reset) ShowProgress") > tetherFor.IndexOf("var reset = TetherResetHelps("), "");

        // ---- o Cancel da barra de cima por teclado e leitor de ecrã, com o mesmo aspeto
        var xaml = Src("MainWindow.xaml");
        var cancel = xaml[xaml.IndexOf("x:Name=\"ActivityCancel\"")..];
        cancel = cancel[..cancel.IndexOf("/>")];
        check("Cancel da pílula: chega-se por Tab, com o anel de foco e o nome para o leitor de ecrã",
            cancel.Contains("Focusable=\"True\"") && cancel.Contains("KeyboardNavigation.IsTabStop=\"True\"") && cancel.Contains("FocusVisualStyle=\"{StaticResource FocusRing}\"")
            && cancel.Contains("KeyDown=\"ActivityCancel_Key\"") && cancel.Contains("AutomationProperties.Name=\"Cancel\"") && cancel.Contains("MouseLeftButtonUp=\"ActivityCancel_Click\""), "");
        var act = Src("Views", "MainWindow.Activity.cs");
        check("Cancel da pílula: Enter e Espaço fazem o mesmo que o clique",
            Body(act, "void ActivityCancel_Key(").Contains("if (e.Key is not (Key.Enter or Key.Space)) return;") && Body(act, "void ActivityCancel_Key(").Contains("CancelFromPill();")
            && Body(act, "void ActivityCancel_Click(").Contains("CancelFromPill();"), "");

        // ---- reticências sem ponto a mais no Log
        check("Log: o passo sem o \"…\" antes do ponto", MainWindow.StepForLog("attempt 3/3: waiting for the mobile network…") == "attempt 3/3: waiting for the mobile network"
            && MainWindow.StepForLog(null) == "waiting" && MainWindow.StepForLog("…") == "waiting", MainWindow.StepForLog("attempt 3/3: waiting for the mobile network…"));
        check("Log: nenhuma linha de Cancel usa o passo cru", !act.Contains("{Loc.En(_commandStep) ?? "), "");

        // ---- o toast do adb sem a saída crua, e corrigido quando o "on" passa
        var raw = MainWindow.CycleErrorText("Turned data off but could not turn it back on: * daemon not running; starting now at tcp:5037\nadb.exe: write failure (turn it on manually on the phone)");
        check("Toast: sem a saída do adb, diz que a app volta a ligar", !raw.Contains("daemon") && !raw.Contains("adb") && raw == Loc.T(MainWindow.DataStillOffText), raw);
        check("Toast: quando o telemóvel volta diz o que ficou ligado",
            MainWindow.PhoneBackText("cmd connectivity airplane-mode disable") == Loc.T("The phone answers again: airplane mode is off.")
            && MainWindow.PhoneBackText("svc data enable") == Loc.T("The phone answers again: its mobile data is on.")
            && core.Contains("Toast(PhoneBackText(pending.On), true);"), "");
        var novos = new[] { "Protection stays off: Windows Firewall didn't take the app's rules ({0}). Check that the Windows Defender Firewall service is running and isn't managed by your work or school, then turn protection on again.",
            MainWindow.DataStillOffText, "The phone answers again: airplane mode is off.", "The phone answers again: its mobile data is on." };
        check("Os textos novos estão nas 6 línguas", LocTests.Translated.All(c => Loc.Load(c) is var l && novos.All(l.ContainsKey)), "");
        check("O texto já está traduzido", LocTests.Translated.All(c => Loc.Load(c) is var l && l.ContainsKey("Still busy with {0}. {1} didn't start.") && l.ContainsKey("USB tethering")), "");
    }
}
