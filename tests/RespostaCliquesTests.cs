using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using SRT;

// Cada clique responde: o que demora põe o botão a dizer o que faz ("Checking…"), o que muda sem se ver ganha "✓ Saved" ou
// "✓ Copied" ao lado, um atalho recusado em jogo ouve-se, e um erro que nenhum clique apanhou já não fica só no Log.
static class RespostaCliquesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Puras(check);
        Botoes(check);
        Copias(check);
        Textos(check);
    }

    static void Puras(Action<string, bool, string> check)
    {
        check("Resposta: a marca diz ✓ e o texto quando correu bem, só o texto quando não",
            MainWindow.MarkText("Saved", true) == "✓ Saved" && MainWindow.MarkText("Numbers only", false) == "Numbers only", "");
        var over = MainWindow.MarkAt(new Size(100, 28), new Size(100, 28), field: false);
        var wide = MainWindow.MarkAt(new Size(28, 28), new Size(80, 28), field: false);
        var field = MainWindow.MarkAt(new Size(80, 30), new Size(140, 20), field: true);
        check("Resposta: a marca tapa o botão inteiro, centrada (num botão pequeno sai dos dois lados por igual), e fica por baixo de uma caixa",
            over == new Point(0, 0) && wide == new Point(-26, 0) && field == new Point(2, 33), $"{over} {wide} {field}");
        check("Resposta: uma caixa de número diz Saved quando mudou e nada quando ficou igual",
            MainWindow.FieldMark("8", 8, 8, 5, 1, 60) == ("Saved", true) && MainWindow.FieldMark("5", 5, 5, 5, 1, 60) == null, "");
        check("Resposta: um número fora dos limites diz onde ficou (max ou min), e letras dizem Numbers only",
            MainWindow.FieldMark("99", 99, 60, 5, 1, 60) == ("Set to 60 (max 60)", false) && MainWindow.FieldMark("0", 0, 1, 5, 1, 60) == ("Set to 1 (min 1)", false)
            && MainWindow.FieldMark("abc", 0, 5, 5, 1, 60) == ("Numbers only", false), "");
        check("Resposta: uma recusa fica mais tempo do que um visto (lê-se), e a marca sobe menos do que um toast",
            MainWindow.MarkWarnHoldMs > MainWindow.MarkHoldMs && MainWindow.MarkHoldMs <= 1500 && MainWindow.MarkRise < Motion.Rise, "");
        check("Resposta: um atalho ou a bandeja recusados ouvem-se (Failed); o botão na app não",
            MainWindow.RefusalHeard("Hotkey Ctrl+Shift+F10") && MainWindow.RefusalHeard("Tray") && !MainWindow.RefusalHeard("Button") && !MainWindow.RefusalHeard(null), "");
        check("Resposta: um erro sem dono diz-se numa linha, com ponto final e onde ver o resto",
            MainWindow.ErrorText("Access denied") == "That didn't work: Access denied. The Log has the details."
            && MainWindow.ErrorText("a\r\nb.") == "That didn't work: a b. The Log has the details." && MainWindow.ErrorText(new string('x', 400)).Length < 220, "");
    }

    // Os cliques que ficavam calados ou demoravam sem sinal (o inventário de 6 dez.)
    static void Botoes(Action<string, bool, string> check)
    {
        var respond = Src("Views", "MainWindow.Respond.cs");
        check("Resposta: o botão a trabalhar diz o que faz, não aceita clique nem tecla e volta como estava (não fica cinzento de desligado)",
            respond.Contains("if (sender is not ButtonBase button || !_working.Add(button)) return new Undo(null);")
            && respond.Contains("button.IsHitTestVisible = false;") && respond.Contains("button.PreviewKeyDown += SwallowKey;")
            && respond.Contains("button.Content = content;") && !respond.Contains("button.IsEnabled = false") && MainWindow.BusyOpacity is >= 0.7 and < 1, "");
        check("Resposta: a marca entra e sai pelo Motion (com menos animações no Windows aparece e vai sem mexer) e diz-se ao leitor de ecrã",
            respond.Contains("Motion.FadeIn(pill, Motion.Enter, 0, MarkRise);") && respond.Contains("Motion.FadeOut(pill,") && respond.Contains("pill.Announce();")
            && respond.Contains("AutomationEvents.LiveRegionChanged"), "");
        (string File, string Has, string What)[] busy =
        [
            ("MainWindow.Protection.cs", "Busy(TurnOffBtn, \"Turning off…\")", "Turn off protection"),
            ("MainWindow.Regions.cs", "Busy(sender, \"Loading…\")", "Regions > Refresh (a lista da Valve)"),
            ("MainWindow.Phone.cs", "Working(sender, \"Turning off…\"", "Turn off phone Wi-Fi"),
            ("MainWindow.Accounts.cs", "Busy(sender, \"Opening Steam…\")", "Accounts > Add"),
            ("MainWindow.Achievements.cs", "Busy(sender, \"Undoing…\")", "Achievements > History > Undo"),
            ("MainWindow.Achievements.cs", "Working(sender, \"Opening Steam…\"", "Open Steam (Idle e Achievements)"),
            ("MainWindow.Idle.cs", "Working(sender, \"Reading…\"", "Idle > Refresh"),
            ("MainWindow.Cleanup.cs", "Busy(CleanCloseBtn, \"Closing Steam…\")", "Cleanup > Close Steam"),
            ("MainWindow.LaunchOptions.cs", "Busy(LaunchOptsBtn,", "Settings > launch options"),
            ("MainWindow.Update.cs", "Busy(sender, \"Updating…\")", "Update (barra lateral e faixa)"),
            ("MainWindow.Report.cs", "Busy(sender, \"Collecting…\")", "Log > Save bug report"),
            ("MainWindow.Checks.cs", "Busy(sender, \"Reading…\")", "Log > What the app changed"),
            ("MainWindow.About.cs", "Busy(sender, \"Undoing…\")", "Undo system changes"),
            ("MainWindow.Telemetry.cs", "Busy(sender, \"Deleting…\")", "Delete my stats"),
            ("MainWindow.Ideas.cs", "Busy(sender, \"Deleting…\")", "Delete my votes"),
            ("MainWindow.Players.cs", "Busy(sender, \"Adding…\")", "Add a flag by profile"),
            ("MainWindow.Blocked.cs", "Busy(BlockedModeBtn, \"Changing…\")", "Change mode na faixa do servidor bloqueado"),
            ("MainWindow.Tray.cs", "Busy(sender, \"Removing…\")", "Remove Pickroute"),
        ];
        foreach (var (file, has, what) in busy)
            check($"Resposta: {what} diz no botão que está a trabalhar", Src("Views", file).Contains(has), file);
        var window = Src("Views", "MainWindow.Window.cs");
        check("Resposta: fechar com Keep, com Turn off ou à espera das Profiles mostra o cursor ocupado, o X cinzento e o que falta",
            Regex.Matches(window, @"ClosingShows\(").Count == 3 && respond.Contains("CloseBtn.IsEnabled = false;") && Src("MainWindow.xaml").Contains("<Button x:Name=\"CloseBtn\""), "");
        check("Resposta: Lock CS2 e Steam through the phone dizem Applied quando as regras ficam no sítio",
            Src("Views", "MainWindow.Settings.cs").Contains("if (guardChanged) _ = SyncThenMark(sender as FrameworkElement);"), "");
        check("Resposta: as caixas de Settings (segundos, tentativas, chave da API) dizem Saved ao sair delas",
            Src("Views", "MainWindow.Settings.cs").Contains("Mark(OffSecondsBox, offMark.Text, offMark.Ok)") && Src("Views", "MainWindow.Settings.cs").Contains("Mark((FrameworkElement)sender, _s.SteamApiKey == null ? \"Removed\" : \"Saved\")"), "");
        check("Resposta: Turn on protection na bandeja e na linha de comandos é um comando (sons e barra de cima), como o botão",
            Src("Views", "MainWindow.Tray.cs").Contains("case \"on\": _ = RunCommand(Loc.T(\"Turn on protection\")") && Src("Views", "MainWindow.Commands.cs").Contains("_ = RunCommand(Loc.T(\"Turn on protection\"), Loc.T(\"turning on…\"), () => TurnProtectionOn(ask: true));"), "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        check("Resposta: os atalhos recusados (iPhone, sem servidor para voltar) tocam Failed, ouvido em jogo",
            Regex.Matches(kick, @"Sound\(Tones\.Kind\.Failed\)").Count == 3, "");
        check("Resposta: Close and reopen CS2 diz que fecha e que abre outra vez",
            kick.Contains("Toast(Loc.T(\"Closing CS2…\"), Tone.Info);") && kick.Contains("Toast(Loc.T(\"CS2 is opening again with its console log.\"), true);"), "");
        check("Resposta: presets guardados, renomeados e removidos dizem-se (o popup fechou antes da pergunta); Apply e Allow all marcam o botão",
            Src("Views", "MainWindow.RegionPresets.cs").Contains("Loc.F(\"Preset “{0}” removed.\", preset.Name)") && Src("Views", "MainWindow.RegionPresets.cs").Contains("Mark(sender as FrameworkElement, \"Applied\")")
            && Src("Views", "MainWindow.Regions.cs").Contains("Mark(sender as FrameworkElement, \"All allowed\")"), "");
        check("Resposta: um erro que nenhum clique apanhou mostra um toast, nunca um toast sobre ele próprio",
            Src("App.xaml.cs").Contains("(Current?.MainWindow as MainWindow)?.SayError(") && respond.Contains("if (_sayingError || !IsLoaded) return;"), "");
        check("Resposta: links e pastas abertos mostram o cursor de \"a abrir\" do Windows enquanto o outro programa aparece",
            Src("Views", "MainWindow.Update.cs").Contains("{ Starting(); return null; }") && Src("Views", "MainWindow.Backup.cs").Contains("else Starting();") && Src("Views", "MainWindow.Settings.cs").Contains("else Starting();"), "");
        check("Resposta: Report a problem diz quando o browser não abriu (o link ficava copiado sem aviso)",
            Src("Views", "MainWindow.Report.cs").Contains("Mode)) is string why) Toast(why, Tone.Warn);"), "");
        check("Resposta: tirar o último dia de uma automação diz porque é que o visto volta",
            Src("Views", "MainWindow.AutomationEdit.cs").Contains("Mark(box, \"Keep one day at least\", ok: false)"), "");
    }

    static void Copias(Action<string, bool, string> check)
    {
        var views = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Views"), "*.cs");
        // Clipboard.SetText fora de um try (ou do ajudante Copy) atirava para o Log e o clique ficava calado
        var bare = views.SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, l, i)))
            .Where(x => x.l.TrimStart().StartsWith("Clipboard.SetText(") && !File.ReadAllLines(x.f)[Math.Max(0, x.i - 3)..x.i].Any(p => p.Contains("try")))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        check("Resposta: nenhuma cópia sem try: um clipboard preso diz Couldn't copy", bare.Count == 0, string.Join(", ", bare));
        check("Resposta: as cópias de um botão marcam o botão (✓ Copied); de um menu, o toast de antes",
            Src("Views", "MainWindow.Respond.cs").Contains("if (sender is ButtonBase b && CanMark(b)) Mark(b, \"Copied\");")
            && new[] { "MainWindow.Window.cs", "MainWindow.Crosshairs.cs", "MainWindow.Automation.cs", "MainWindow.Idle.cs", "MainWindow.Achievements.cs", "MainWindow.Servers.cs", "MainWindow.Protection.cs" }
                .All(f => Src("Views", f).Contains("Copy(sender, ")), "");
        check("Resposta: Copy message no sino diz que copiou",
            Src("Views", "MainWindow.Notices.cs").Contains("Toast(Loc.T(\"Message copied.\"), true);"), "");
    }

    static void Textos(Action<string, bool, string> check)
    {
        string[] keys =
        [
            "Turning off…", "Closing… protection stays on.", "Closing after the current account…", "Saved", "Removed", "Applied", "Copied", "Numbers only",
            "Set to {0} (max {1})", "Set to {0} (min {1})", "Loading…", "Reading…", "Deleting…", "Undoing…", "Updating…", "Adding…", "Removing…", "Collecting…", "Opening Steam…",
            "{0} is already the account in use.", "Message copied.", "Preset “{0}” saved.", "Preset renamed to “{0}”.", "Preset “{0}” removed.", "Closing CS2…",
            "CS2 is opening again with its console log.", "Steam library read again.", "Weekly reminder on for {0}.", "Weekly reminder off for {0}.",
            "Keep one day at least", "That didn't work: {0} The Log has the details.",
        ];
        foreach (var l in new[] { "pt-BR", "es", "ru", "tr", "pl", "de" })
        {
            var raw = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", l + ".json"));
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
            var missing = keys.Where(k => !t.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
            check($"Resposta: {l} tem os textos novos, em CRLF", missing.Count == 0 && !Regex.IsMatch(raw, "[^\r]\n"), string.Join(" | ", missing));
        }
    }
}
