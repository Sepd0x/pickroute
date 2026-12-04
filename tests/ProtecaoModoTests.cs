#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// Desligar a proteção e mudar o modo sem um clique: TurnProtectionOff e SetMode saíram dos handlers (Restore_Click, Mode_Checked)
// com o mesmo comportamento, para as automações os chamarem. As decisões são funções static (TurnOffStep, ModeChangeStep, ApplyMode,
// AskTurnOnAfterMode) testadas aqui; o resto (a pergunta, o Guard, a sync) lê-se no código, porque precisa da janela.
static class ProtecaoModoTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    public static void Run(CheckFn check)
    {
        TurnOff(check);
        Mode(check);
    }

    static void TurnOff(CheckFn check)
    {
        var prot = Src("Views/MainWindow.Protection.cs");
        var off = Body(prot, "async Task<bool> TurnProtectionOff(bool ask)");
        var click = Src("Views/MainWindow.Settings.cs");

        // 1. Com ask: pergunta com perigo; "não" deixa tudo igual
        check("Desligar: com ask pergunta primeiro", MainWindow.TurnOffStep(protOn: true, turningOff: false, ask: true) == MainWindow.OffStep.Ask);
        var askAt = off.IndexOf("Ask(Loc.T(\"Turn off protection?\"), TurnOffAsk(!_demo && Steam.Cs2Running), Loc.T(\"Turn off protection\"), danger: true)", StringComparison.Ordinal);
        check("Desligar: a pergunta é a de sempre, com perigo, e um não sai antes de mudar o que quer que seja",
            askAt > 0 && off.IndexOf("return false;", askAt, StringComparison.Ordinal) is var no && no > askAt && no < off.IndexOf("_protOn = false;", StringComparison.Ordinal));
        check("Desligar: o botão e a bandeja passam pela pergunta", click.Contains("async void Restore_Click(object sender, RoutedEventArgs e) => await TurnProtectionOff(ask: true);")
            && Src("Views/MainWindow.Tray.cs").Contains("case \"off\": ShowFromTray(); Restore_Click(this, new RoutedEventArgs()); break;"));

        // 2. Sem ask não pergunta e desliga com o mesmo restauro
        check("Desligar: sem ask vai direto", MainWindow.TurnOffStep(true, false, ask: false) == MainWindow.OffStep.Go);
        check("Desligar: o mesmo restauro (as regiões ficam), a sync e o _turningOff à volta",
            off.Contains("_protOn = false;") && off.Contains("_turningOff = true;") && off.Contains("left = await _guard.RestoreAll(_servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: true);")
            && off.Contains("await SyncNow(force: true);") && off.Contains("finally { _turningOff = false; }"));
        check("Desligar: o demo fica igual", off.Contains("if (_demo) { DemoProtection(false); return true; }"));

        // 3. Já desligada ou a desligar: nada, e devolve falso
        check("Desligar: já desligada não faz nada", MainWindow.TurnOffStep(protOn: false, turningOff: false, ask: false) == MainWindow.OffStep.Nothing
            && MainWindow.TurnOffStep(false, false, true) == MainWindow.OffStep.Nothing);
        check("Desligar: a meio de desligar também não", MainWindow.TurnOffStep(true, turningOff: true, ask: false) == MainWindow.OffStep.Nothing
            && MainWindow.TurnOffStep(true, true, true) == MainWindow.OffStep.Nothing);
        check("Desligar: nada a fazer devolve falso", off.Contains("if (step == OffStep.Nothing) return false;"));

        // 4. O bloqueio dos servidores que baniram o IP lê-se outra vez
        var sig = off.IndexOf("_bannedIpSig = \"?\";", StringComparison.Ordinal);
        check("Desligar: o bloqueio dos IPs banidos é lido outra vez depois do restauro",
            sig > off.IndexOf("RestoreAll", StringComparison.Ordinal) && off.IndexOf("ApplyBannedIpBlock();", StringComparison.Ordinal) > sig && off.Contains("ShowRegionsStatus();"));
        check("Desligar: os toasts são os de antes", off.Contains("Protection is off and checked. Turn on protection (Connection or the tray icon) brings it back.")
            && off.Contains("Couldn't remove: {0}. Restart the PC to clear the routes, or run the app with --restore."));
        check("Desligar: fica ao lado do TurnProtectionOn", prot.IndexOf("async Task<bool> TurnProtectionOff(bool ask)", StringComparison.Ordinal) > prot.IndexOf("async Task<bool> TurnProtectionOn(bool ask)", StringComparison.Ordinal));
    }

    static Settings S(string mode, bool game = false, string? weak = "all") => new() { Mode = mode, GameMode = game, WholePcBeforeWeak = weak };

    static void Mode(CheckFn check)
    {
        var prot = Src("Views/MainWindow.Protection.cs");
        var set = Body(prot, "async Task<bool> SetMode(string mode, bool game, bool ask)");
        var click = Body(prot, "async void Mode_Checked(object sender, RoutedEventArgs e)");

        // 5. Cada modo deixa as definições e a proteção como o clique
        var s = S("servers");
        var (on, wasHome) = MainWindow.ApplyMode(s, protOn: true, "all", game: false);
        check("Modo: Whole PC deixa a proteção, guarda o modo e esquece o modo largado pela ligação fraca", on && !wasHome && s.Mode == "all" && s.GameMode == false && s.WholePcBeforeWeak == null);
        s = S("all");
        (on, wasHome) = MainWindow.ApplyMode(s, true, "servers", game: true);
        check("Modo: Game only com Whole PC enquanto o CS2 está aberto", on && s.Mode == "servers" && s.GameMode && s.WholePcBeforeWeak == null);
        s = S("servers", game: true);
        (on, _) = MainWindow.ApplyMode(s, true, "servers", game: false);
        check("Modo: Game only sem o CS2 a mudar tira o Whole PC do jogo", on && s.Mode == "servers" && !s.GameMode);
        s = S("servers", game: true);
        (on, wasHome) = MainWindow.ApplyMode(s, true, "home", game: false);
        check("Modo: No phone desliga a proteção e guarda a escolha do Whole PC para quando voltar", !on && !wasHome && s.Mode == "home" && s.GameMode && s.WholePcBeforeWeak == null);
        (on, _) = MainWindow.ApplyMode(S("servers"), false, "all", false);
        check("Modo: mudar de modo nunca liga a proteção", !on);

        // 6. No phone sem ask é recusado e não muda nada
        check("Modo: No phone sem ask é recusado", MainWindow.ModeChangeStep("home", false, "servers", false, ask: false, demo: false) == MainWindow.ModeStep.Refuse
            && MainWindow.ModeChangeStep("home", false, "all", false, ask: false, demo: true) == MainWindow.ModeStep.Refuse);
        var refuse = set.IndexOf("case ModeStep.Refuse:", StringComparison.Ordinal);
        check("Modo: a recusa diz porquê no Log e sai antes de mexer nas definições",
            refuse > 0 && set.IndexOf("Log.Warn(", refuse, StringComparison.Ordinal) is var w && w > refuse && set.IndexOf("return false;", w, StringComparison.Ordinal) < set.IndexOf("ApplyMode(", StringComparison.Ordinal));
        check("Modo: com ask, No phone pergunta (menos no demo)", MainWindow.ModeChangeStep("home", false, "servers", false, true, false) == MainWindow.ModeStep.AskNoPhone
            && MainWindow.ModeChangeStep("home", false, "servers", false, true, demo: true) == MainWindow.ModeStep.Go
            && set.Contains("Ask(Loc.T(\"No phone\"), NoPhoneAsk(Steam.Cs2Running && _protOn), Loc.T(\"Use my home connection\"))"));
        check("Modo: os outros modos sem ask vão direto", MainWindow.ModeChangeStep("all", false, "servers", false, false, false) == MainWindow.ModeStep.Go
            && MainWindow.ModeChangeStep("servers", true, "servers", false, false, false) == MainWindow.ModeStep.Go);

        // 7. Sair de No phone limpa a confiança e só pergunta pela proteção com ask
        (on, wasHome) = MainWindow.ApplyMode(S("home"), false, "servers", false);
        check("Modo: sair de No phone diz que vinha de lá", wasHome && !on);
        check("Modo: sair de No phone limpa a confiança", set.Contains("if (wasHome) { _verifiedKey = null; _distrust = false; }"));
        check("Modo: e pergunta pela proteção só com ask, fora do demo e com ela desligada",
            MainWindow.AskTurnOnAfterMode(wasHome: true, noPhoneNow: false, protOn: false, demo: false, ask: true)
            && !MainWindow.AskTurnOnAfterMode(true, false, false, false, ask: false)
            && !MainWindow.AskTurnOnAfterMode(true, false, false, demo: true, ask: true)
            && !MainWindow.AskTurnOnAfterMode(true, false, protOn: true, false, true)
            && !MainWindow.AskTurnOnAfterMode(wasHome: false, false, false, false, true)
            && !MainWindow.AskTurnOnAfterMode(true, noPhoneNow: true, false, false, true));
        check("Modo: a pergunta de ligar é a de antes", set.Contains("if (AskTurnOnAfterMode(wasHome, _s.NoPhone, _protOn, _demo, ask))")
            && set.Contains("await Ask(Loc.T(\"Turn on protection now?\"), LeaveNoPhoneAsk(Steam.Cs2Running, _s.LockCs2 && PhoneKnown), Loc.T(\"Turn on\"), Loc.T(\"Not now\"))"));

        // 8. O mesmo modo outra vez não faz nada
        check("Modo: o mesmo modo não faz nada", MainWindow.ModeChangeStep("all", false, "all", true, true, false) == MainWindow.ModeStep.Same
            && MainWindow.ModeChangeStep("home", false, "home", false, false, false) == MainWindow.ModeStep.Same
            && MainWindow.ModeChangeStep("servers", true, "servers", true, true, false) == MainWindow.ModeStep.Same
            && MainWindow.ModeChangeStep("servers", false, "servers", true, true, false) != MainWindow.ModeStep.Same);
        check("Modo: e devolve falso", set.Contains("case ModeStep.Same: return false;"));

        // O resto do SetMode é o que o clique fazia, pela mesma ordem
        string[] order = { "ApplyMode(_s, _protOn, mode, game)", "Log.Info(\"Protection is off: No phone mode.\")", "SaveSettings();", "if (wasHome) { _verifiedKey = null; _distrust = false; }",
            "UpdatePhoneCheck();", "await SyncNow(force: true);", "_ = RefreshPublicIps();", "_ = RefreshPhone();", "ShowRegionsStatus();", "AskTurnOnAfterMode(" };
        var at = order.Select(o => set.IndexOf(o, StringComparison.Ordinal)).ToList();
        check("Modo: o SetMode faz o que o clique fazia, pela mesma ordem", at.All(i => i > 0) && at.SequenceEqual(at.OrderBy(i => i)), string.Join(",", at));
        check("Modo: o clique lê os botões, chama o SetMode com ask e repõe os botões num não",
            click.Contains("ModeChangeStep(mode, game, _s.Mode, _s.GameMode, ask: true, _demo) == ModeStep.Same) return;")
            && click.Contains("if (!await SetMode(mode, game, ask: true)) ApplySettingsToUi();"));
        check("Modo: o TryDropWholePc e o RestoreWholePc não mudaram", !Src("Views/MainWindow.Quality.cs").Contains("SetMode("));
    }
}
