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
        WeakDrop(check);
    }

    /// <summary>
    /// O modo largado por ligação fraca só volta sozinho quando foi largado nesta execução da app e a ligação esteve boa a sério com a
    /// proteção ligada. Um WholePcBeforeWeak guardado por outra execução, ou de antes de um modo escolhido à mão, nunca muda o modo.
    /// </summary>
    static void WeakDrop(CheckFn check)
    {
        var q = Src("Views/MainWindow.Quality.cs");
        var start = Src("MainWindow.xaml.cs");
        const QualityLevel Good = QualityLevel.Good, Fair = QualityLevel.Fair, Bad = QualityLevel.Bad, Unknown = QualityLevel.Unknown;

        // 1. Ao arrancar, o valor de outra execução esquece-se e o modo fica o que se vê
        var s = S("servers", game: false, weak: "game");
        check("Queda: ao arrancar, um modo largado noutra execução é esquecido e o Game only fica",
            MainWindow.ForgetOldWeakDrop(s) && s.WholePcBeforeWeak == null && s.Mode == "servers" && !s.GameMode);
        check("Queda: ao arrancar sem nada largado não há nada a esquecer", !MainWindow.ForgetOldWeakDrop(S("servers", weak: null)));
        var load = start.IndexOf("Store.Load(Paths.File(AppIds.Files.Settings)", StringComparison.Ordinal);
        var forget = start.IndexOf("if (ForgetOldWeakDrop(_s)) Log.Info(", StringComparison.Ordinal);
        var firstSync = start.IndexOf("SyncNow(", StringComparison.Ordinal);
        check("Queda: o arranque esquece-o logo depois de ler o settings.json, antes de qualquer sync",
            load > 0 && forget > load && (firstSync < 0 || forget < firstSync), $"{load},{forget},{firstSync}");

        // 2. O caso visto: settings.json com "game" de outra execução, sem telemóvel, o CS2 fecha
        check("Queda: um valor que não foi largado nesta execução não volta ao fechar o CS2",
            !MainWindow.BackOnCs2Closed(MainWindow.MayRestore("game", droppedHere: false, fineSinceDrop: false, protOn: false, phoneOn: false), Unknown)
            && !MainWindow.BackOnCs2Closed(MainWindow.MayRestore("game", droppedHere: false, fineSinceDrop: true, protOn: true, phoneOn: true), Good));

        // 3. Largado nesta execução: volta só com uma medida boa com a proteção ligada
        check("Queda: sem medida boa desde a queda não volta", !MainWindow.MayRestore("all", true, fineSinceDrop: false, true, true));
        check("Queda: uma medida boa com a proteção desligada não conta",
            !MainWindow.FineSinceDrop(false, droppedHere: true, Good, protOn: false) && !MainWindow.FineSinceDrop(false, true, Fair, protOn: false));
        check("Queda: uma medida boa ou razoável com a proteção ligada conta e fica a contar",
            MainWindow.FineSinceDrop(false, true, Good, true) && MainWindow.FineSinceDrop(false, true, Fair, true) && MainWindow.FineSinceDrop(true, true, Bad, false));
        check("Queda: medidas fracas ou por saber não contam", !MainWindow.FineSinceDrop(false, true, Bad, true) && !MainWindow.FineSinceDrop(false, true, Unknown, true));
        check("Queda: sem queda nesta execução nenhuma medida conta", !MainWindow.FineSinceDrop(true, droppedHere: false, Good, true));
        check("Queda: com a proteção desligada agora não volta", !MainWindow.MayRestore("game", true, true, protOn: false, true));
        check("Queda: sem o telemóvel ligado não volta", !MainWindow.MayRestore("game", true, true, true, phoneOn: false));
        check("Queda: largado aqui, bom com a proteção ligada e o telemóvel ligado, volta", MainWindow.MayRestore("game", true, true, true, true) && MainWindow.MayRestore("all", true, true, true, true));

        // 4. Ao fechar o CS2 a ligação tem de estar medida e boa: por saber (sem telemóvel, ou logo depois de um Change IP) não chega
        check("Queda: ao fechar o CS2 com a ligação por saber não volta", !MainWindow.BackOnCs2Closed(true, Unknown));
        check("Queda: ao fechar o CS2 com a ligação fraca não volta", !MainWindow.BackOnCs2Closed(true, Bad));
        check("Queda: ao fechar o CS2 com a ligação boa ou razoável volta", MainWindow.BackOnCs2Closed(true, Good) && MainWindow.BackOnCs2Closed(true, Fair));

        // 5. Escolher um modo à mão depois da queda: o valor vai-se e nada volta
        s = S("servers", game: false, weak: "game");
        MainWindow.ApplyMode(s, true, "all", game: false);
        check("Queda: um modo escolhido à mão depois da queda apaga o modo largado e nada o repõe",
            s.WholePcBeforeWeak == null && s.Mode == "all" && !MainWindow.MayRestore(s.WholePcBeforeWeak, true, true, true, true));

        // 6. Um backup ou um restauro nunca traz o valor
        check("Queda: o backup deixa o modo largado de fora e o restauro mantém o deste PC", SettingsBackup.SettingsLeftOut.Contains("WholePcBeforeWeak"));

        // 7. O código liga as peças: a queda marca esta execução, a medida conta antes de reagir, e os três caminhos de volta usam a regra
        var drop = Body(q, "bool TryDropWholePc(LinkQuality q)");
        check("Queda: o TryDropWholePc marca a queda desta execução e começa sem medida boa",
            drop.IndexOf("_droppedHere = true;", StringComparison.Ordinal) > drop.IndexOf("_s.WholePcBeforeWeak = _s.Mode", StringComparison.Ordinal)
            && drop.Contains("_fineSinceDrop = false;"));
        var watch = Body(q, "async Task WatchQuality()");
        var fine = watch.IndexOf("_fineSinceDrop = FineSinceDrop(_fineSinceDrop, _droppedHere, _qualityLevel, _protOn);", StringComparison.Ordinal);
        check("Queda: a medida conta depois de assentar o nível e antes de reagir à mudança",
            fine > watch.IndexOf("_qualityLevel = Quality.Settled(", StringComparison.Ordinal) && fine < watch.IndexOf("OnQualityChanged(before, q)", StringComparison.Ordinal));
        var changed = Body(q, "void OnQualityChanged(QualityLevel before, LinkQuality q)");
        check("Queda: a volta da ligação fraca e a primeira medida depois de um recomeço usam a regra",
            changed.Contains("if (MayRestoreWholePc) RestoreWholePc();") && changed.Contains("WholePcBack(before, _qualityLevel, MayRestoreWholePc)")
            && !changed.Contains("_s.WholePcBeforeWeak != null"));
        check("Queda: fechar o CS2 usa a regra e a ligação medida",
            Body(q, "void QualityOnCs2Closed()").Contains("if (BackOnCs2Closed(MayRestoreWholePc, _qualityLevel)) RestoreWholePc();")
            && q.Contains("MayRestore(_s.WholePcBeforeWeak, _droppedHere, _fineSinceDrop, _protOn, _last?.Egress != null)"));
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
            // 1.2.4: a pergunta passou para AskTurnOnAfterNoPhone (espera pela que abriu enquanto as regras mudavam), com as mesmas palavras
            && set.Contains("if (await AskTurnOnAfterNoPhone())")
            && Body(prot, "async Task<bool> AskTurnOnAfterNoPhone()").Contains("await Ask(Loc.T(\"Turn on protection now?\"), LeaveNoPhoneAsk(Steam.Cs2Running, _s.LockCs2 && PhoneKnown), Loc.T(\"Turn on\"), Loc.T(\"Not now\"))"));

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
