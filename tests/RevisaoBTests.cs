using System.IO;
using System.Windows.Input;
using SRT;
using SRT.Core;

// Os comandos e as contas: switch, rejoin, hotkeys, Log in, toasts do ban e o nome dos botões em cada estado.
static class RevisaoBTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
        check("As fontes leem-se", Src("MainWindow.xaml").Length > 0, "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        var acc = Src("Views", "MainWindow.Accounts.cs");
        var xaml = Src("MainWindow.xaml");

        // No phone sem o passo da conta: o clique já não tenta trocar o IP (o botão diz "Rejoin" e o clique fazia só um erro de IP)
        var ipRejoin = new MainWindow.SwitchSteps(true, false, true, true);
        check("Em No phone, sem conta, o switch não tenta trocar o IP", !MainWindow.QuickSteps(ipRejoin, noPhone: true, iphoneByHand: false).Ip, "");
        check("Em No phone, com conta, também não", !MainWindow.QuickSteps(new(true, true, true, true), true, false).Ip, "");
        check("Com o telemóvel, o IP fica", MainWindow.QuickSteps(ipRejoin, false, false).Ip && MainWindow.QuickSteps(new(true, true, true, true), false, false).Ip, "");
        check("Os outros passos ficam como estão", MainWindow.QuickSteps(new(true, true, true, false), true, false) == new MainWindow.SwitchSteps(false, true, true, false), "");
        check("O nome e o clique usam os mesmos passos", acc.Contains("var c = QuickChoice;") && acc.Contains("var steps = QuickChoice;")
            && acc.Contains("RunSwitch(steps, from, ipLeftOut: SwitchChoice.Ip && !steps.Ip ? IpLeftOutWhy : null, recentOnly: true)") && !acc.Contains("RunSwitch(SwitchChoice, from)"), "");
        // O Android fora do ADB sem o passo da conta também salta o IP (como diz Settings) e o Log diz porquê
        check("Android fora do ADB, sem conta, o switch salta o IP", !MainWindow.QuickSteps(ipRejoin, noPhone: false, iphoneByHand: false, adbReady: false).Ip, "");
        check("Android fora do ADB, com conta, também", !MainWindow.QuickSteps(new(true, true, true, true), false, false, adbReady: false).Ip, "");
        check("Android pronto, o IP fica", MainWindow.QuickSteps(ipRejoin, false, false, adbReady: true).Ip, "");
        check("iPhone sem conta mantém o Change IP guiado", MainWindow.QuickSteps(ipRejoin, false, iphoneByHand: true, adbReady: false).Ip, "");
        check("O switch lê o ADB e o Log diz porquê", kick.Contains("QuickSteps(SwitchChoice, _s.NoPhone, IphoneByHand && (_demo || ChangeIpReady), _demo || _adb != null && _phone?.Ready == true)")
            && kick.Contains("\"the phone isn't ready on ADB\"") && kick.Contains("if (ipLeftOut != null) Log.Info($\"{from}: {ipLeftOut}, so the IP stays the same.\");"), "");
        check("Só com o IP e o telemóvel fora do ADB, diz porquê nada corre",
            MainWindow.NothingText(true, false, "the phone isn't ready on ADB") == "Nothing to do now: the IP stays the same (the phone isn't ready on ADB).", MainWindow.NothingText(true, false, "the phone isn't ready on ADB"));
        check("O rejoin do botão Status em No phone continua desligado de propósito",
            MainWindow.RejoinTip(true, "1.2.3.4:27015", true, false, false, "F10") == "Off in the no phone mode: there is no IP to change."
            && !MainWindow.RejoinEnabled(false, true, true, true, true), "");

        // iPhone: o nome do switch tira o IP com a conta (o clique só troca a conta) e o rejoin fica ativo pelo clique
        check("iPhone com a conta, o nome não promete New IP", !MainWindow.QuickSteps(new(true, true, true, true), false, iphoneByHand: true).Ip, "");
        check("iPhone sem a conta, o IP fica (Change IP guiado)", MainWindow.QuickSteps(ipRejoin, false, iphoneByHand: true).Ip, "");
        check("O toast do iPhone diz para usar Change IP", kick.Contains("\"The IP stays the same. The iPhone changes its IP by hand: use Change IP.\""), "");
        // O iPhone ligado vem do ChangeIpReady (a regra do botão Change IP, com o iPhone também com a proteção desligada)
        check("O rejoin fica ativo com o iPhone ligado", kick.Contains("RejoinEnabled(_changingIp || _rejoining, lastInList, _s.NoPhone, ChangeIpReady,")
            && MainWindow.CanChangeIp(noPhone: false, adbReady: false, iphone: true, iphoneUp: true)
            && MainWindow.RejoinEnabled(busy: false, lastInList: true, noPhone: false, canChangeIp: true, homeNoBan: false), "");
        // No iPhone a hotkey do rejoin recusa (o pedido do Airplane Mode não se vê no jogo); nada fica à espera
        check("iPhone, a hotkey do rejoin recusa", MainWindow.RejoinHotkeyRefused(iphoneByHand: true, noPhone: false, protOn: true, useWithOff: false, bannedOnLast: false), "");
        check("Sem iPhone, a hotkey corre", !MainWindow.RejoinHotkeyRefused(false, false, true, false, false), "");
        check("iPhone em casa (sem IP) ou depois de um ban (o IP fica), a hotkey corre",
            !MainWindow.RejoinHotkeyRefused(true, false, protOn: false, useWithOff: true, false) && !MainWindow.RejoinHotkeyRefused(true, false, true, false, bannedOnLast: true), "");
        check("O toast diz que no iPhone se faz na app", MainWindow.IphoneHotkeyText == "On an iPhone, Change IP is done in the app: its Airplane Mode steps can't be seen in game.", "");
        // A hotkey do switch no iPhone faz o mesmo, quando o clique mudaria o IP
        check("iPhone, a hotkey do switch sem conta recusa (o clique mudaria o IP)",
            MainWindow.SwitchHotkeyRefused(iphoneByHand: true, MainWindow.QuickSteps(ipRejoin, false, true, adbReady: false), protOn: true, useWithOff: false), "");
        check("iPhone, com a conta o IP já fica, a hotkey do switch corre",
            !MainWindow.SwitchHotkeyRefused(true, MainWindow.QuickSteps(new(true, true, true, true), false, true, adbReady: false), true, false), "");
        check("iPhone em casa com a opção (sem IP), a hotkey do switch corre; sem iPhone também",
            !MainWindow.SwitchHotkeyRefused(true, ipRejoin, protOn: false, useWithOff: true) && !MainWindow.SwitchHotkeyRefused(false, ipRejoin, true, false), "");
        check("A hotkey do switch passa pela recusa e o botão não", Src("Views", "MainWindow.Window.cs").Contains("_ = SwitchFromHotkey($\"Hotkey {_s.HotkeySwitch}\");")
            && acc.Contains("async void Quick_Click(object sender, RoutedEventArgs e) => await QuickSwitch(\"Next account\");"), "");
        check("A hotkey passa pela recusa e o botão não", Src("Views", "MainWindow.Window.cs").Contains("_ = RejoinFromHotkey($\"Hotkey {_s.HotkeyRejoin}\");")
            && kick.Contains("async void Rejoin_Click(object sender, RoutedEventArgs e) => await ChangeIpAndRejoin(\"Button\");"), "");

        // O nome do comando no topo e no Log é o do botão; o rejoin sem IP chama-se Rejoin
        check("O switch corre com o nome do botão", acc.Contains("return RunCommand(_quickName, Loc.T(\"starting…\")") && !acc.Contains("RunCommand(\"Next account\""), "");
        check("O nome é sempre Next account", acc.Contains("_quickName = Loc.T(\"Next account\");") && !acc.Contains("_quickName = head"), "");
        check("Rejoin pela ligação de casa também se chama Change IP & rejoin", MainWindow.RejoinName(noPhone: false, protOn: false, useWithOff: true) == "Change IP & rejoin", "");
        check("Com a proteção ligada é Change IP & rejoin", MainWindow.RejoinName(false, true, true) == "Change IP & rejoin" && MainWindow.RejoinName(false, false, false) == "Change IP & rejoin", "");
        check("O Change IP & rejoin usa esse nome", kick.Contains("RunCommand(Loc.T(RejoinName(_s.NoPhone, _protOn, _s.UseWithProtectionOff)), Loc.T(\"starting…\")") && !kick.Contains("RunCommand(\"Change IP & rejoin\""), "");
        check("Com menos de 2 contas, o aviso não fala do New IP", acc.Contains("\"Switching account needs at least 2 saved accounts. Add one on Accounts.\"")
            && !acc.Contains("\"Next account needs at least 2"), "");

        // Proteção desligada com a opção: o rejoin está ativo sem telemóvel e o tooltip não se contradiz
        check("Pela ligação de casa, ativo sem telemóvel", MainWindow.RejoinEnabled(false, true, false, canChangeIp: false, homeNoBan: true), "");
        check("Sem telemóvel e sem casa, desligado como antes", !MainWindow.RejoinEnabled(false, true, false, false, false), "");
        var homeTip = MainWindow.RejoinTip(false, "1.2.3.4:27015", true, protOn: false, useWithOff: true, "F10");
        check("O tooltip em casa não diz que muda o IP", homeTip.StartsWith("Joins 1.2.3.4:27015 again on your home connection") && !homeTip.Contains("Changes the IP"), homeTip);
        check("Com a proteção ligada, o tooltip de sempre", MainWindow.RejoinTip(false, "1.2.3.4:27015", true, true, true, "F10").StartsWith("Changes the IP, then joins 1.2.3.4:27015 again"), "");
        check("Depois de um ban em casa, o botão segue as regras do clique", kick.Contains("OnHome && !BannedOnLast()"), "");
        // O botão da Connection tem um nome só, também em casa (o passo do IP sai riscado na linha das Quick actions)
        check("Em casa com a opção, o botão continua Change IP & rejoin", MainWindow.RejoinBtnText(noPhone: false, protOn: false, useWithOff: true, bannedOnLast: false) == "Change IP & rejoin", "");
        check("Com a proteção ligada, ou depois de um ban, Change IP & rejoin",
            MainWindow.RejoinBtnText(false, true, true, false) == "Change IP & rejoin" && MainWindow.RejoinBtnText(false, false, true, bannedOnLast: true) == "Change IP & rejoin"
            && MainWindow.RejoinBtnText(false, false, false, false) == "Change IP & rejoin" && MainWindow.RejoinBtnText(true, false, false, false) == "Change IP & rejoin", "");
        check("O botão muda de nome com o estado", kick.Contains("RejoinBtn.Content = RejoinBtnText(_s.NoPhone, _protOn, _s.UseWithProtectionOff, OnHome && BannedOnLast());"), "");

        // Último servidor fora da lista: o rejoin pára antes de mudar o IP (o switch com o IP continua a mudá-lo)
        check("O rejoin desliga-se sem o servidor na lista", !MainWindow.RejoinEnabled(false, lastInList: false, false, true, true), "");
        var gone = MainWindow.RejoinTip(false, "1.2.3.4:27015", false, true, false, "F10");
        check("O tooltip diz que o servidor saiu da lista", gone.StartsWith("1.2.3.4:27015 is no longer in your list") && !gone.Contains("Changes the IP"), gone);
        var cir = kick[kick.IndexOf("Task<bool> ChangeIpAndRejoin(string from)")..];
        check("Change IP & rejoin procura o servidor antes de começar",
            cir.IndexOf("if (!_servers.Any(x => x.Key == _s.LastServer))") is var i5 && i5 > 0 && i5 < cir.IndexOf("RunCommand("), "");
        check("O switch com o IP e sem servidor continua a trocar o IP", kick.Contains("if (!steps.Ip && !steps.Account) { Toast(why, false); return false; }"), "");
        check("O tooltip do switch só promete o rejoin com servidor", MainWindow.NextLine(true, null, true, "a", 4, true, false).Steps.All(s => !s.Text.Contains("rejoin"))
            && acc.Contains("var line = NextLine(SwitchChoice.Ip && _s.Parts.Phone, ipOff, c.Account, who, _accounts.Count, c.Rejoin, rejoin);"), "");
        check("O porquê do rejoin que não há", MainWindow.NoRejoinWhy(null).StartsWith("No last server yet") && MainWindow.NoRejoinWhy("x:1") == "The last server (x:1) is no longer in your list.", "");

        // Log in com o CS2: com a proteção desligada (sem a opção) não abre, esteja o CS2 lock ligado ou não
        check("Proteção desligada, CS2 lock ligado: não abre", !MainWindow.OpensCs2OnLogin(protOn: false, lockCs2: true, onHome: false, egress: false, distrust: false), "");
        check("Proteção desligada, CS2 lock desligado: não abre", !MainWindow.OpensCs2OnLogin(false, false, false, false, false), "");
        check("Em casa de propósito, abre", MainWindow.OpensCs2OnLogin(false, true, true, false, false) && MainWindow.OpensCs2OnLogin(false, false, true, false, false), "");
        check("Proteção ligada com o lock, abre; sem lock, só com o telemóvel de confiança",
            MainWindow.OpensCs2OnLogin(true, true, false, false, false) && MainWindow.OpensCs2OnLogin(true, false, false, true, false)
            && !MainWindow.OpensCs2OnLogin(true, false, false, false, false) && !MainWindow.OpensCs2OnLogin(true, false, false, true, true), "");
        check("O aviso sai depois do login, não antes",
            acc.IndexOf("if (noCs2 != null) Toast(") > acc.IndexOf("if (state != Steam.LoginState.Target)") && !acc.Contains("Switched account but did not open CS2"), "");

        // A conta em uso escondida: o ban marca-se nela e um kick não recarrega a lista
        var metaB7 = new Dictionary<string, AccountMeta> { ["1"] = new AccountMeta(), ["2"] = new AccountMeta { Hidden = true } };
        var localsB7 = new[] { new LocalAccount("1", "a", "A", false, 0), new LocalAccount("2", "b", "B", false, 0) };
        var hiddenB7 = new List<AccountItem>();
        var shownB7 = MainWindow.AccountItems(localsB7, metaB7, "2", false, out _, hiddenB7);
        check("A escondida em uso é a conta ativa", MainWindow.ActiveIn("2", shownB7, hiddenB7)?.SteamId == "2", "");
        check("Steam numa conta que não está em lado nenhum: nenhuma", MainWindow.ActiveIn("3", shownB7, hiddenB7) == null, "");
        check("Sem id, a marcada em uso", MainWindow.ActiveIn(null, shownB7, hiddenB7)?.SteamId == "2", "");
        check("ActiveAccount procura também nas escondidas", kick.Contains("ActiveIn(_demo ? null : Steam.InUseSteamId(), _accounts, _accHiddenItems)"), "");
        check("As escondidas continuam fora da rotação", acc.Contains("return _accounts.Where(a => a.Usable && a.SteamId != active"), "");

        // O toast do ban só promete o que a tecla faz agora
        check("O toast de sempre fica igual", MainWindow.BanToast(" for 30 min", "F10", "atlas") == "Banned for 30 min. Press F10 to rejoin with a new IP as atlas.", "");
        var unmarked = MainWindow.BanToast(" for 30 min", "F10", "atlas", marked: false, ipChanges: true, asksProtection: false);
        check("Sem marca, não diz que volta como outra conta", !unmarked.Contains("as atlas") && unmarked.Contains("would rejoin with it"), unmarked);
        var sameIp = MainWindow.BanToast("", "F10", "atlas", marked: true, ipChanges: false);
        check("Sem IP novo (No phone), não promete IP novo", !sameIp.Contains("new IP") && sameIp.Contains("as atlas"), sameIp);
        var asks = MainWindow.BanToast("", "F10", "atlas", marked: true, ipChanges: true, asksProtection: true);
        check("Proteção desligada, diz para a ligar primeiro", asks.StartsWith("Banned. Turn on protection in the app, then press F10"), asks);
        check("O toast usa a marca, o IP e a proteção de agora",
            kick.Contains("marked: acc != null, ipChanges: SwitchChangesIp,") && kick.Contains("asksProtection: SwitchChangesIp && IpStep(_protOn, _s.UseWithProtectionOff, afterBan: true) != IpWhenOff.Change"), "");
        var askNp = MainWindow.BanQuestion(false, "x:1", false, "", "atlas", home: true, ipChanges: false);
        check("A pergunta em No phone não fala de IP novo", askNp.EndsWith("Log in to atlas and rejoin?") && !askNp.Contains("Get a new IP"), askNp);
        check("A pergunta com o telemóvel fica igual", MainWindow.BanQuestion(false, "x:1", false, " for 1 h", "atlas", false, true)
            == "CS2 says you were banned from x:1 for 1 h. The ban is on your IP and on the account, so a new IP alone is not enough.\n\nGet a new IP, log in to atlas and rejoin?", "");
        check("Uma só regra para o IP no switch com conta", kick.Contains("if (ip && steps.Account && !SwitchChangesIp)")
            && kick.Contains("bool SwitchChangesIp => _demo || !_s.NoPhone && _adb != null && _phone?.Ready == true;"), "");

        // Em casa de propósito (No phone, ou proteção desligada com a opção), os textos não falam do telemóvel
        check("No Steam logon em casa", !MainWindow.NoSteamLogonToast(true).Contains("phone") && MainWindow.NoSteamLogonToast(false).Contains("through the phone"), "");
        check("Timeout em casa", !MainWindow.TimeoutToast(never: false, home: true).Contains("phone") && MainWindow.TimeoutToast(false, true).EndsWith("check your internet.")
            && MainWindow.TimeoutToast(false, false).Contains("phone's signal"), "");
        check("Bloqueio de VPN em casa fala do IP de casa", MainWindow.VpnToast(true, false).StartsWith("The server blocked your home IP") && !MainWindow.VpnToast(true, true).Contains("New IP")
            && MainWindow.VpnToast(true, true).Contains("Game only") && MainWindow.VpnToast(false, false).Contains("the phone's IP"), "");
        check("A pergunta da VPN em casa", MainWindow.BanQuestion(true, "x:1", false, "", "atlas", home: true, ipChanges: true).StartsWith("x:1 took your home IP for a VPN"), "");
        check("Servidor novo em casa não promete o telemóvel", !MainWindow.AddJoinedText("1.2.3.4:27015", home: true).Contains("phone")
            && MainWindow.AddJoinedText("1.2.3.4:27015").Contains("through the phone"), "");
        check("O Join banido em casa não diz que muda o IP", !MainWindow.BanJoinTip("F9", true).Contains("changes the IP") && MainWindow.BanJoinTip("F9", false).Contains("changes the IP"), "");
        check("Os textos usam OnHome", Src("Views", "MainWindow.SteamRejoin.cs").Contains("NoSteamLogonToast(OnHome, said, back != null)") && kick.Contains("Toast(TimeoutToast(never, OnHome)") && kick.Contains("VpnToast(OnHome, _s.NoPhone)")
            && Src("Views", "MainWindow.Servers.cs").Contains("BanJoinTip(_s.HotkeySwitch, OnHome)"), "");
        check("Settings já não diz que o rejoin só entra com a proteção confirmada", !xaml.Contains("Text=\"Only joins when protection is confirmed.")
            && xaml.Contains("on your home connection in No phone or with Use the app with protection off"), "");
        check("Settings já não diz que só a conta muda", !xaml.Contains("only the account changes") && xaml.Contains("If the IP can't change, the other steps still run."), "");

        // A troca de conta pergunta ao Steam antes de fechar o CS2 ou mudar o IP
        check("Log in vê o Steam antes de fechar o CS2", acc.IndexOf("if (SwitchProblem(a) is string cant)") is var i10 && i10 > 0 && i10 < acc.IndexOf("await _cs2.Close(\"the account switch\")"), "");
        check("O switch vê o Steam antes do IP", kick.IndexOf("SwitchProblem(next) is string cant") is var j10 && j10 > 0 && j10 < kick.IndexOf("ChangeIp(confirm: false)"), "");
        var core = Src("Core", "Steam", "SteamAccounts.cs");
        check("Uma só verificação no Core, usada também pelo SwitchTo", core.Contains("public static string SwitchProblem(string steamId)")
            && core.Contains("if (SwitchProblem(steamId) is string why) throw why == Linked ? new IOException(Loc.T(why)) : new InvalidOperationException(Loc.T(why));"), "");

        // Nada para fazer: diz o que tirou cada passo, em vez de mandar ligar passos já ligados
        var nothing = MainWindow.NothingText(ipSkipped: true, serverMissing: true);
        check("Com os passos ligados não manda ligar passos", !nothing.Contains("turn on at least one step") && nothing.Contains("the IP stays the same") && nothing.Contains("isn't in your list"), nothing);
        check("Com tudo desligado, manda escolher os passos", MainWindow.NothingText(false, false).Contains("turn on at least one step"), "");

        // O retry do servidor cheio só depois de um Join da app
        var now = new DateTime(2026, 11, 6, 21, 0, 0);
        check("Um servidor cheio que não foi o último Join da app não tenta outra vez", !MainWindow.JoinedByApp("b:1", "a:1", now.AddSeconds(-30), now), "");
        check("Logo depois do Join da app, tenta", MainWindow.JoinedByApp("a:1", "a:1", now.AddSeconds(-30), now) && !MainWindow.JoinedByApp("a:1", "a:1", now.AddMinutes(-4), now), "");
        check("Decide antes de mudar o último servidor", kick.IndexOf("var byApp = JoinedByApp(") is var i12 && i12 > 0 && i12 < kick.IndexOf("_s.LastServer = server;")
            && kick.Contains("if (inList != null && byApp && d.Why != KickReason.ReservedSlot)"), "");
        check("A marca \"last\" segue o servidor do CS2", kick.Contains("SaveSettings();\n            ShowLastServer();"), "");

        // O nome do botão fica certo: a conta em uso vem do Steam, e o fim do cooldown atualiza
        check("NextQuick usa a conta em uso do Steam", acc.Contains("var active = ActiveAccount()?.SteamId ?? _accounts.FirstOrDefault(a => a.Active)?.SteamId;"), "");
        // (4 dez.: os cooldowns que acabam no mesmo segundo dão um só aviso, EscalaTests.cs)
        check("O fim do cooldown atualiza o botão", Src("MainWindow.xaml.cs").Contains("Toast(CooldownsEndedText(ended), true);\n        UpdateQuickInfo();"), "");

        // Hotkeys que o Windows usa
        check("Alt+F4 recusada", Hotkey.Problem(ModifierKeys.Alt, Key.F4) is string p14 && p14 == "Windows uses Alt+F4 itself. Pick another combination.", Hotkey.Problem(ModifierKeys.Alt, Key.F4) ?? "null");
        check("Alt+Space, Alt+Tab e Alt+Esc recusadas", Hotkey.Problem(ModifierKeys.Alt, Key.Space) != null && Hotkey.Problem(ModifierKeys.Alt, Key.Tab) != null && Hotkey.Problem(ModifierKeys.Alt, Key.Escape) != null, "");
        check("Alt+F9 e Ctrl+Shift+F4 continuam a servir", Hotkey.Problem(ModifierKeys.Alt, Key.F9) == null && Hotkey.Problem(ModifierKeys.Control | ModifierKeys.Shift, Key.F4) == null
            && !Hotkey.TryParse("Alt+F4", out _, out _) && Hotkey.TryParse("Ctrl+Shift+F9", out _, out _), "");

        // O nome curto não parte um emoji
        var cut = MainWindow.ShortName("abcdefgh😀xyz");
        check("O nome curto não acaba em meio emoji", !char.IsSurrogate(cut[^2]) || char.IsSurrogatePair(cut[^3], cut[^2]), cut);
        check("Corta por letras que se veem", cut == "abcdefgh😀…" && MainWindow.ShortName("abcdefghij") == "abcdefghij" && MainWindow.ShortName("abcdefghijk") == "abcdefghi…", cut);
        check("O botão usa o nome curto", acc.Contains("QuickBtn.Content = Loc.T(\"Next account\") + (who == null ? \"\" : \" · \" + ShortName(who));"), "");

        // O menu do ícone: o mesmo nome, com a conta entre parênteses
        var tray = MainWindow.TrayLayout("x", false, false, "atlas");
        check("O menu do ícone diz Next account (atlas)", tray.Any(l => l.Key == "switch" && l.Text == "Next account (atlas)" && l.Enabled), "");
        check("Sem conta, só o nome", MainWindow.TrayLayout("x", false, false).Any(l => l.Key == "switch" && l.Text == "Next account"), "");
        check("O menu lê a conta de agora", Src("Views", "MainWindow.Tray.cs").Contains("return TrayItems(SideState.Text, _protOn && !_s.NoPhone, !_s.NoPhone, TrayCommand, _quickWho, PhoneKnown"), "");
    }
}
