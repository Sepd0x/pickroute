using System.IO;
using SRT;
using SRT.Core;

// O topo da janela, a proteção e o telemóvel: o que o Status, os toasts, o Log e os botões dizem e fazem em cada estado.
static class RevisaoATests
{
    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
        check("As fontes leem-se", Src("MainWindow.xaml").Length > 0, "");

        var xaml = Src("MainWindow.xaml");
        var prot = Src("Views", "MainWindow.Protection.cs");
        var guard = Src("Core", "Network", "Guard.cs");

        // Sem telemóvel visto o CS2 não está trancado (o Guard só arma a regra depois), por isso nada promete o CS2 bloqueado
        check("À espera do primeiro telemóvel, o Status não diz que o CS2 espera", !MainWindow.WaitingSub(true, lockCs2: true).Contains("CS2 wait")
              && MainWindow.WaitingSub(true, lockCs2: true).Contains("CS2 isn't locked") && !MainWindow.WaitingSub(true, lockCs2: false).Contains("CS2 isn't locked"), "");
        check("O toast do Turn on sem telemóvel só nomeia o que está bloqueado", !prot.Contains("servers and CS2 stay blocked. Phone setup") && prot.Contains("{0} stay blocked. Phone setup") && prot.Contains("Blocked(_last, lower: true)), Tone.Warn);"), "");
        check("O Check do CS2 por armar diz que não está trancado (âmbar)", MainWindow.Cs2NotLockedYet.StartsWith("Not locked") && !prot.Contains("\"Waits for the phone\""), "");
        check("A pergunta do Turn on com o CS2 aberto só diz 'or blocks it' com o lock armado",
              MainWindow.TurnOnCs2Open(true).Contains("or blocks it") && !MainWindow.TurnOnCs2Open(false).Contains("blocks") && prot.Contains("TurnOnCs2Open(_s.LockCs2 && PhoneKnown)"), "");
        check("O leak test sem telemóvel diz que o CS2 ainda não está trancado",
              MainWindow.LeakOkText(null, "your servers", true).Contains("CS2 isn't locked") && !MainWindow.LeakOkText(null, "your servers", false).Contains("CS2")
              && MainWindow.LeakOkText("1.2.3.4", "your servers", true) == "No leaks. Servers see 1.2.3.4.", "");
        check("O tooltip de Turn on protection when the app starts não promete o CS2 bloqueado", !xaml.Contains("your servers and CS2 stay blocked until it is.")
              && xaml.Contains("your servers stay blocked until it is, and CS2 too once the app has checked a phone"), "");
        check("Um IP medido sem confiança não faz a janela achar o telemóvel conhecido (o Guard não arma o CS2)",
              prot.Contains("bool PhoneKnown => _s.PhoneSeen || _last?.Egress != null || (_demo && _history.Count > 0);"), "");

        // "can't leak" e "You're safe" só com o CS2 trancado; o Log da queda diz o que está bloqueado
        check("O toast da queda nunca promete 'can't leak'; o tráfego do CS2 bloqueado só com o CS2 trancado",
              !MainWindow.DropToast(null, true, cs2Locked: false).Contains("can't leak") && !MainWindow.DropToast(null, true, cs2Locked: true).Contains("can't leak")
              && !MainWindow.DropToast(null, true, cs2Locked: false).Contains("CS2 traffic")
              && MainWindow.DropToast(null, true, cs2Locked: true) == "The phone connection dropped. Your servers are now blocked. CS2 traffic was blocked to protect your home IP."
              && MainWindow.DropToast(null, false, true).Contains("isn't confirmed"), "");
        check("Sem o CS2 trancado o Status não diz 'You're safe'", !MainWindow.DisconnectedSafe(false).Contains("safe") && MainWindow.DisconnectedSafe(true).StartsWith("You're safe: servers and CS2"), "");
        check("O Log da queda não diz sempre 'servers and CS2 blocked'", !prot.Contains("Kill switch on: servers and CS2 blocked.\")") && prot.Contains("Kill switch on: {Blocked(rep, lower: true)} blocked."), "");

        // Nomes, não lugares (DESIGN.md)
        check("O Status não aponta o Phone setup por sítio", !prot.Contains("Phone setup below") && !prot.Contains("See Phone setup below"), "");

        // "everything is blocked" e "(no connection)" exageravam
        check("O tooltip do hotspot diz o que fica bloqueado", !prot.Contains("everything is blocked.") && prot.Contains("your servers and CS2 are blocked while protection is on"), "");
        check("O Log do kill switch distingue sem ligação de ligação por confirmar", guard.Contains("(candidate != null ? \" blocked (the phone isn't trusted yet).\" : \" blocked (no connection).\")"), "");
        check("A pergunta do hotspot diz que só bloqueia com a proteção ligada", prot.Contains("servers and CS2 get blocked while protection is on."), "");

        var phone = Src("Views", "MainWindow.Phone.cs");
        var iphoneSrc = Src("Views", "MainWindow.Iphone.cs");
        var settings = Src("Views", "MainWindow.Settings.cs");

        // Com a proteção desligada, o IP igual ao de casa não diz "blocked" nem toca o alarme
        check("Proteção desligada, IP igual ao de casa sem 'blocked'", !MainWindow.SameIpText("1.2.3.4", unprotected: true).Contains("blocked")
              && MainWindow.SameIpText("1.2.3.4", unprotected: false).Contains("blocked"), "");
        check("Proteção desligada, o som e o toast de bloqueio não saem",
              prot.Contains("if (same && unprotected) Log.Warn(SameIpText(e, unprotected: true));\n                else if (same)\n                {\n                    Log.Error(SameIpText(e, unprotected: false));\n                    if (Steam.Cs2Running) NeedsYou(Tones.Kind.Alert);"), "");
        check("Proteção desligada, sem IP de casa não diz 'blocked'", !MainWindow.NoHomeText(true).Contains("blocked") && MainWindow.NoHomeText(false).Contains("blocked"), "");
        check("Proteção desligada, o IP verificado não diz que os servidores já o veem",
              MainWindow.CheckedText("1.2.3.4", true).Contains("once protection is on") && MainWindow.CheckedText("1.2.3.4", false) == "Phone connection checked: servers see 1.2.3.4.", "");

        // Turn off com o CS2 aberto diz que o servidor onde se está vê o IP de casa
        check("Turn off com o CS2 aberto avisa do servidor onde se está", MainWindow.TurnOffAsk(true).Contains("if you are on a server, it sees your home IP from now on")
              && !MainWindow.TurnOffAsk(false).Contains("CS2 is open") && prot.Contains("TurnOffAsk(!_demo && Steam.Cs2Running)"), "");   // TurnProtectionOff

        // Proteção desligada, a caixa do IP não escreve o IP de casa nem "phone ready" sem confiança
        check("Proteção desligada, IP sem confiança não aparece nem diz 'ready'", !MainWindow.OffEgressLine("198.51.100.85", ready: false).Contains("198.51.100.85")
              && !MainWindow.OffEgressLine("198.51.100.85", ready: false).Contains("ready") && MainWindow.OffEgressLine("198.51.100.85", ready: true).Contains("phone ready: 198.51.100.85"), "");
        check("A caixa usa a mesma confiança que o Status", prot.Contains("OffEgressLine(_egressPublic, PhoneReadyOff(_last))") && prot.Contains("var phoneReady = PhoneReadyOff(rep);"), "");

        // Frases que diziam "blocked" ou "servers see it" com a proteção desligada
        check("Change IP de volta com o IP de casa, sem proteção, não diz 'blocked'", !MainWindow.HomeBackText(false).Contains("blocked") && MainWindow.HomeBackText(true).Contains("blocked"), "");
        check("Phone setup pronto, sem proteção, diz para a ligar", MainWindow.SetupReadyText(false).Contains("Turn on protection") && !MainWindow.SetupReadyText(false).Contains("then servers see it"), "");
        // O balão do ícone não fala da proteção
        check("O balão do ícone não diz 'Protection carries on'", !MainWindow.TrayHintText.Contains("Protection carries on"), "");

        // As regiões continuam bloqueadas com a proteção desligada e em No phone
        check("'nothing is blocked' só sem regiões bloqueadas", MainWindow.NothingBlocked(0, 0) == "nothing is blocked" && MainWindow.NothingBlocked(2, 0).Contains("regions")
              && !prot.Contains("and nothing is blocked. Accounts"), "");
        check("O aviso de Use the app with protection off fala das regiões", MainWindow.UseOffWarning.Contains("regions") && MainWindow.UseOffWarning.Contains("sees your home IP"), "");

        // Com o PC todo pelo telemóvel e a proteção desligada, os servidores veem o IP do telemóvel
        var phoneAdapter = new Adapter { Index = 7, Name = "Ethernet 2", IsPhone = true, Up = true };
        var onPhoneRep = new GuardReport { EffectiveMode = "off", Adapters = new() { phoneAdapter }, PcDefaultIndex = 7, PcDefaultName = "Ethernet 2", PhoneIndex = 7 };
        var homeRep = new GuardReport { EffectiveMode = "off", Adapters = new() { new Adapter { Index = 3, Name = "Wi-Fi", Up = true }, phoneAdapter }, PcDefaultIndex = 3, PcDefaultName = "Wi-Fi", PhoneIndex = 7 };
        check("O PC pelo telemóvel reconhece-se", MainWindow.PcOnPhone(onPhoneRep) && !MainWindow.PcOnPhone(homeRep), "");
        check("Com o PC pelo telemóvel o Status não diz que veem o IP de casa", !MainWindow.OffSeen(true, 0, 0).Contains("every server see your home IP") && MainWindow.OffSeen(true, 0, 0).Contains("see its IP")
              && MainWindow.OffSeen(false, 0, 0) == "CS2 and every server see your home IP, and nothing is blocked.", "");

        // Mobile data: com a proteção desligada fica cinzento e não conta como "needs you"; vermelho e âmbar só com ela ligada
        check("Proteção desligada, Mobile data cinzento e fora do resumo", MainWindow.DataRow(true, false, unprotected: true) == (null, false)
              && MainWindow.DataRow(false, false, unprotected: true) == (null, false)
              && MainWindow.DataRow(true, false, false) == (false, false) && MainWindow.DataRow(true, true, false) == (null, true) && MainWindow.DataRow(false, false, false) == (true, false), "");
        check("Proteção desligada, Mobile data diz que não está em uso", MainWindow.DataDetailOff("Phone Wi-Fi is on").EndsWith("not in use: protection is off")
              && Src("Views", "MainWindow.Phone.cs").Contains("_last?.Unprotected == true ? DataDetailOff("), "");

        // Conta servidores, não IPs
        check("'Off: N servers' conta servidores", MainWindow.RoutesOffText(1) == "Off: 1 server sees your home IP" && MainWindow.RoutesOffText(3) == "Off: 3 servers see your home IP"
              && prot.Contains("RoutesOffText(_servers.Count)"), "");

        // A pergunta do fecho segue Turn on protection when the app starts
        check("Com Turn on at start a pergunta do fecho diz que começa ligada", !MainWindow.CloseKeepText("Your servers", true).Contains("starts with protection off")
              && MainWindow.CloseKeepText("Your servers", true).Contains("starts with protection on") && MainWindow.CloseKeepText("Your servers", false).Contains("starts with protection off"), "");

        // A linha VPN app sem proteção não diz que vai pelo telemóvel, e muda com o estado
        check("VPN app sem proteção não diz 'through the phone'", !ChecksView.VpnHelpFor(true).Contains("through the phone") && ChecksView.VpnHelpFor(false) == ChecksView.VpnHelp, "");
        check("A ajuda da linha VPN atualiza-se em cada relatório", Src("Views", "MainWindow.Checks.cs").Contains("_cVpn.Help = ChecksView.VpnHelpFor(rep.Unprotected);"), "");

        // Com a proteção desligada (e o CS2 por casa) trocar o IP não deita ninguém abaixo
        check("Trocar o IP só derruba com a proteção ligada ou o PC pelo telemóvel", MainWindow.ChangeDrops(true, false) && MainWindow.ChangeDrops(false, true) && !MainWindow.ChangeDrops(false, false), "");
        check("Sem derrubar, o Status da troca não diz 'you will drop'", !MainWindow.ChangingSub(false).Contains("drop") && MainWindow.ChangingSub(true).Contains("you will drop"), "");
        check("A pergunta 'CS2 is open' do Change IP só quando derruba", phone.Contains("if (confirm && Steam.Cs2Running && IpChangeDrops && !await Ask(Loc.T(\"CS2 is open\"),")
              && phone.Contains("var drop = IpChangeDrops ?") && iphoneSrc.Contains("(IpChangeDrops ? Loc.T(\"If you are on a server, you will drop.\")"), "");

        // Cada Change IP com a proteção ligada dizia "dropped", tocava o alarme e depois "Protection is back"
        check("Uma troca de IP não dá o alarme de queda", !MainWindow.DropAlarm(true, false, changingIp: true) && MainWindow.DropAlarm(true, false, changingIp: false) && !MainWindow.DropAlarm(true, true, false), "");
        check("Durante a troca o Log e o alarme calam-se e _wasProtected fica como estava",
              prot.Contains("var quiet = _changingIp || _ipChangeQuiet;") && prot.Contains("if (egressChanged && _lastEgressKey != null && !home && !quiet)")
              && prot.Contains("else if (quiet) { }") && prot.Contains("if (!quiet) _wasProtected = protectedNow;"), "");
        check("O silêncio da troca acaba só depois do IP novo verificado e sincronizado (Android)",
              phone.IndexOf("_ipChangeQuiet = true;") > 0 && phone.IndexOf("_ipChangeQuiet = true;") < phone.IndexOf("_verifiedKey = null;\n            await SyncNow(force: true);")
              && phone.IndexOf("await RefreshPublicIps();\n                await SyncNow();") < phone.IndexOf("finally\n            {\n                _ipChangeQuiet = false;")
              && phone.IndexOf("finally\n            {\n                _ipChangeQuiet = false;") > 0, "");
        check("O Change IP guiado do iPhone também não dá o alarme", iphoneSrc.Contains("_ipChangeQuiet = true;") && iphoneSrc.Contains("finally { _ipChangeQuiet = false; }"), "");

        // No iPhone o IP novo ficava "at startup", sem o verde nem a contagem
        var t0 = new DateTime(2026, 11, 6, 22, 0, 0);
        var seenNow = new List<IpHistoryEntry> { new() { Time = t0.AddSeconds(30), Ip = "5.5.5.5", Reason = "detetado" } };
        check("O IP visto pela verificação durante a troca passa a ser a troca", MainWindow.SeenSinceChange(seenNow, "5.5.5.5", "trocado", t0), "");
        check("Um IP de antes da troca, outro IP ou sem troca não muda",
              !MainWindow.SeenSinceChange(seenNow, "5.5.5.5", "trocado", t0.AddMinutes(1)) && !MainWindow.SeenSinceChange(seenNow, "6.6.6.6", "trocado", t0)
              && !MainWindow.SeenSinceChange(seenNow, "5.5.5.5", "detetado", t0) && !MainWindow.SeenSinceChange(seenNow, "5.5.5.5", "trocado", null)
              && !MainWindow.SeenSinceChange(new List<IpHistoryEntry>(), "5.5.5.5", "trocado", t0), "");
        check("As duas trocas dizem quando começaram", iphoneSrc.Contains("AddHistory(now, _egressInfo, \"trocado\", since);") && phone.Contains("AddHistory(got, _egressInfo, \"trocado\", _ipChangedAt);")
              && !phone.Contains("AddHistory(got, _egressInfo, \"trocado\");"), "");

        // Três trocas no iPhone davam o aviso do cabo; desconfiança não é queda
        check("Desconfiança (ligação ainda lá) não é queda", !MainWindow.IsDrop(true, false, exitNow: true, false), "");
        check("Uma troca de IP não é queda", !MainWindow.IsDrop(true, false, false, changingIp: true), "");
        check("O adaptador a desaparecer é queda", MainWindow.IsDrop(true, false, false, false) && !MainWindow.IsDrop(false, false, false, false), "");
        check("O contador de quedas conta a troca do iPhone como troca", Src("Views", "MainWindow.Telemetry.cs").Contains("IsDrop(_egressUp, up, PhoneLink.Exit(rep) != null, _changingIp || _ipChangeQuiet)"), "");

        // O Change IP do iPhone com a proteção desligada (sem Egress) e o NullReference do IsWifi
        check("O Change IP do iPhone mede pela ligação do telemóvel, não só pela protegida",
              iphoneSrc[iphoneSrc.IndexOf("async Task<bool> IphoneChangeIp()")..] is var ich && !ich.Contains("_last?.Egress") && !ich.Contains("_last.Egress") && iphoneSrc.Contains("PhoneLink.Exit(_last) is not { } exit") && iphoneSrc.Contains("var connected = PhoneLink.Exit(_last) != null;"), "");
        // No phone desliga a proteção à vista; sair não a liga sozinha, pergunta
        check("No phone desliga a proteção, os outros modos deixam-na como está", !MainWindow.ProtOnAfterMode(true, "home") && MainWindow.ProtOnAfterMode(true, "servers")
              && MainWindow.ProtOnAfterMode(true, "all") && !MainWindow.ProtOnAfterMode(false, "servers"), "");
        // SetMode: o ApplyMode lê o modo anterior e põe _protOn a false antes de mudar o modo
        check("Escolher No phone põe _protOn a false antes de mudar o modo", prot.Contains("(_protOn, var wasHome) = ApplyMode(_s, _protOn, mode, game);")
            && prot.IndexOf("protOn = ProtOnAfterMode(protOn, mode);") is var p7 && p7 > 0 && p7 < prot.IndexOf("s.Mode = mode;", p7), "");
        check("A pergunta de No phone não promete que voltar protege", !MainWindow.NoPhoneAsk(false).Contains("to protect again.\"") && MainWindow.NoPhoneAsk(false).Contains("then turn protection on")
              && !prot.Contains("Pick another option here to protect again.") && !prot.Contains("under What goes through the phone to protect again."), "");
        check("No phone com o CS2 pelo telemóvel diz que o servidor passa a ver o IP de casa", MainWindow.NoPhoneAsk(true).Contains(MainWindow.Cs2OpenHomeNow) && !MainWindow.NoPhoneAsk(false).Contains("CS2 is open"), "");
        check("Sair de No phone pergunta Turn on / Not now, e com o CS2 aberto é a pergunta do Turn on",
              prot.Contains("await Ask(Loc.T(\"Turn on protection now?\"), LeaveNoPhoneAsk(Steam.Cs2Running, _s.LockCs2 && PhoneKnown), Loc.T(\"Turn on\"), Loc.T(\"Not now\"))")
              && MainWindow.LeaveNoPhoneAsk(true, true) == MainWindow.TurnOnCs2Open(true) && MainWindow.LeaveNoPhoneAsk(false, true).Contains("Protection is off"), "");
        check("Fechar em No phone com o CS2 aberto não pergunta pelo tráfego que já vai por casa",
              Src("Views", "MainWindow.Window.cs").Contains("if (inMatch.Count > 0 && !_restored && _protOn && _last?.Unprotected != true)"), "");   // 1.2.3: inMatch = o CS2 e os outros jogos pelo telemóvel

        // Com a proteção desligada a linha Phone connection fica cinzenta e diz o estado
        check("Proteção desligada, Phone connection diz que não está em uso", MainWindow.OffPhoneRow(null, null, false, Distrust.None) == "Not in use: protection is off"
              && MainWindow.OffPhoneRow("USB", "192.0.2.5", true, Distrust.None).StartsWith("Ready (USB · 192.0.2.5)")
              && MainWindow.OffPhoneRow("USB", "192.0.2.5", false, Distrust.SameIp).StartsWith("Not in use: protection is off."), "");
        check("Proteção desligada, Phone connection e o IP igual nunca a vermelho",
              prot.Contains("_cEgress.Ok = null;\n            _cEgress.Waiting = false;\n            _cEgress.Detail = OffPhoneRow(")
              && prot.Contains("_cDiff.Ok = _egressPublic == null || _homePublic == null || same ? null : true;"), "");

        // Uma só regra para o telemóvel poder trocar o IP
        check("O Change IP fica ativo com um iPhone ligado, também com a proteção desligada", MainWindow.CanChangeIp(noPhone: false, adbReady: false, iphone: true, iphoneUp: true)
              && !MainWindow.CanChangeIp(false, false, true, iphoneUp: false) && MainWindow.CanChangeIp(false, adbReady: true, false, false) && !MainWindow.CanChangeIp(noPhone: true, true, true, true), "");
        check("O botão Change IP usa a regra, não o Egress", phone.Contains("ChangeIpBtn.IsEnabled = !IpChanging && ChangeIpReady;") && !phone.Contains("iphone && _last?.Egress != null"), "");
        check("Change IP and rejoin ativo com o iPhone e em Use the app with protection off sem telemóvel",
              MainWindow.RejoinEnabled(false, true, false, canChangeIp: true, false) && MainWindow.RejoinEnabled(false, true, false, false, homeNoBan: true)
              && !MainWindow.RejoinEnabled(false, lastInList: false, false, true, true) && !MainWindow.RejoinEnabled(false, true, noPhone: true, true, true) && !MainWindow.RejoinEnabled(false, true, false, false, false), "");
        // A mesma regra (ChangeIpReady) também no RejoinBtn e no IP do switch no iPhone
        var kick = Src("Views", "MainWindow.Kick.cs");
        check("O botão do rejoin usa a regra do Change IP (o iPhone também com a proteção desligada)",
              kick.Contains("RejoinEnabled(_changingIp || _rejoining, lastInList, _s.NoPhone, ChangeIpReady, OnHome && !BannedOnLast())") && !kick.Contains("IphoneByHand && _last?.Egress != null"), "");
        check("ChangeIpReady é a única regra (sem cópias em Phone.cs)", phone.Contains("bool ChangeIpReady => CanChangeIp(_s.NoPhone, _phone?.Ready == true, IphoneByHand, PhoneLink.Exit(_last) != null);")
              && !phone.Contains("static bool RejoinEnabled") && !phone.Contains("static bool SwitchChangesIp"), "");
        var sw = new MainWindow.SwitchSteps(true, true, true, false);
        check("O nome do switch tira o New IP com o Android fora do ADB", !MainWindow.QuickSteps(sw, false, false, adbReady: false).Ip && MainWindow.QuickSteps(sw, false, false, adbReady: true).Ip, "");
        check("Um iPhone desligado também não troca o IP no switch (sem o passo da conta)",
              !MainWindow.QuickSteps(sw with { Account = false }, false, iphoneByHand: false, adbReady: false).Ip && MainWindow.QuickSteps(sw with { Account = false }, false, iphoneByHand: true, adbReady: false).Ip
              && kick.Contains("QuickSteps(SwitchChoice, _s.NoPhone, IphoneByHand && (_demo || ChangeIpReady), _demo || _adb != null && _phone?.Ready == true)"), "");

        // No phone com iPhone
        check("No phone com iPhone diz que não está em uso", phone.IndexOf("if (_s.NoPhone) SetPhone(Ui.Faint, Loc.T(\"iPhone not in use\"), Loc.T(\"No phone mode is on\"));") is var p10 && p10 > 0
              && p10 < phone.IndexOf("else if (tethered) SetPhone(Ui.Good, Loc.T(\"iPhone connected\")"), "");

        // No hotspot o botão Turn off phone Wi-Fi não aparece
        check("O Turn off phone Wi-Fi segue a regra do bloqueio (escondido no hotspot)", phone.Contains("WifiOffBtn.Visibility = info?.Ready == true && PhoneWifiOn && !PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi) ?") && !phone.Contains("WifiOffBtn.Visibility = info?.Ready == true && info.WifiOn"), "");

        // O tooltip do tethering diz o tempo que a app espera
        check("O tooltip do Turn on USB tethering diz o tempo de espera certo", xaml.Contains($"waits up to {MainWindow.TetherWait.TotalSeconds:0} s for Windows to see it"), "");

        // Telemóvel perdido com a proteção ligada, o Phone setup é o botão azul
        check("Telemóvel perdido, Phone setup é o principal", MainWindow.SetupPrimary(false, phoneLost: true, phoneWifiOn: false) && !MainWindow.SetupPrimary(false, true, phoneWifiOn: true)
              && MainWindow.SetupPrimary(firstRun: true, false, false) && !MainWindow.SetupPrimary(false, false, false), "");
        check("O estilo do Phone setup usa a regra", phone.Contains("PhoneSetupBtn.Style = (Style)FindResource(SetupPrimary(first, lost, PhoneWifiOn) ?"), "");

        check("O IP novo do iPhone só conta verificado (nunca o de casa)", iphoneSrc.Contains("_verifiedKey != null && _verifiedKey == _last?.CandidateKey ? _egressPublic : null"), "");
    }
}
