using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Segunda passagem de usabilidade (ponto 4): o que um jogador lê pela primeira vez, no tamanho por defeito da janela.
// Nomes internos fora dos textos (a pasta é "the settings folder"), um nome para o teste e um para a proteção,
// caminhos de Settings como o ecrã os mostra, e o resto dos textos pequenos da lista.
static class Usabilidade2Tests
{
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>Every string literal of the app's C# (not Privado, bin or obj) and every attribute value of MainWindow.xaml.</summary>
    static List<(string File, string Text)> Visible()
    {
        var root = SecurityTests.Repo();
        var list = new List<(string, string)>();
        var lit = new Regex(@"""(?:[^""\\\n]|\\.)*""");
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|Privado)[\\/]")))
            foreach (var line in File.ReadAllLines(f))
            {
                // what goes on screen goes through Loc; log lines, comments and search words are for the log reader and the search
                var t = line.TrimStart();
                if (t.StartsWith("//") || !(t.Contains("Loc.T(") || t.Contains("Loc.F("))) continue;
                foreach (Match m in lit.Matches(line)) list.Add((Path.GetFileName(f), m.Value));
            }
        foreach (Match m in Regex.Matches(Repo("src", "MainWindow.xaml"), @"\b(?:Text|Content|ToolTip|Header)=""([^""]*)"""))
            list.Add(("MainWindow.xaml", m.Groups[1].Value));
        return list;
    }

    // Toasts empilhados: até 2 à vista, os mesmos juntam-se (×2), OK 3 s, avisos 6 s, erros até fechados ou resolvidos, e um OK
    // nunca tapa um aviso de proteção por resolver
    static void Toasts(Action<string, bool, string> check)
    {
        var t0 = new DateTime(2026, 12, 6, 20, 0, 0);
        ToastItem T(string text, string tone, string kind = null) =>
            new() { Text = text, Tone = tone, Kind = kind, Sticky = tone == "Error", Until = t0 + ToastStack.Life(tone, text.Length, false) };
        check("Toasts: OK fica 3 s, aviso 6 s, com botão 12 s; um texto longo um pouco mais",
            ToastStack.Life("Ok", 20, false) == TimeSpan.FromSeconds(3) && ToastStack.Life("Warn", 20, false) == TimeSpan.FromSeconds(6)
            && ToastStack.Life("Ok", 20, true) == TimeSpan.FromSeconds(12) && ToastStack.Life("Ok", 70, false) == TimeSpan.FromSeconds(5)
            && ToastStack.Life("Info", 900, false) == TimeSpan.FromSeconds(6), "");

        var s = new ToastStack();
        s.Push(T("Saved.", "Ok"), t0);
        s.Push(T("Server added.", "Ok"), t0);
        check("Toasts: dois à vista, o mais novo em baixo", s.Shown.Count == 2 && s.Newest.Text == "Server added." && s.Previous.Text == "Saved.", "");
        s.Push(T("Copied.", "Ok"), t0);
        check("Toasts: um terceiro tira o mais antigo", s.Shown.Count == 2 && s.Previous.Text == "Server added." && s.Newest.Text == "Copied.", "");
        var again = s.Push(T("Server added.", "Ok"), t0.AddSeconds(1));
        check("Toasts: as mesmas palavras outra vez só contam (×2) e voltam para baixo", s.Shown.Count == 2 && again.Count == 2 && s.Newest == again, "");
        check("Toasts: o OK sai sozinho", s.Expire(t0.AddSeconds(10)) && s.Shown.Count == 0, "");

        var p = new ToastStack();
        p.Push(T("The phone dropped: servers are blocked.", "Warn", NoticeKind.Protection), t0);
        p.Push(T("Saved.", "Ok"), t0);
        p.Push(T("Copied.", "Ok"), t0);
        check("Toasts: um OK nunca tapa um aviso de proteção por resolver", p.Shown.Count == 2 && p.Previous.Kind == NoticeKind.Protection && p.Newest.Text == "Copied.", "");
        var p2 = new ToastStack();
        p2.Push(T("The phone dropped.", "Warn", NoticeKind.Protection), t0);
        p2.Push(T("Phone still not back.", "Error", NoticeKind.Protection), t0);
        check("Toasts: com dois avisos de proteção, o OK não entra", p2.Push(T("Saved.", "Ok"), t0) == null && p2.Shown.All(i => i.Kind == NoticeKind.Protection), "");
        check("Toasts: o erro fica até ser resolvido", !p2.Expire(t0.AddMinutes(5)) || p2.Shown.Any(i => i.Tone == "Error"), "");
        check("Toasts: proteção de volta tira os avisos dela", p2.Resolve(NoticeKind.Protection) && p2.Shown.Count == 0, "");
        var e = new ToastStack();
        var err = e.Push(T("Couldn't open the settings folder: denied", "Error"), t0);
        check("Toasts: um erro fica até ser fechado (X)", !e.Expire(t0.AddHours(1)) && e.Close(err) && e.Shown.Count == 0 && e.NextEnd == null, "");

        var fb = Repo("src", "Views", "MainWindow.Feedback.cs");
        var xaml = Repo("src", "MainWindow.xaml");
        check("Toasts: a janela tem o de cima (ToastPrev), o número e o X, e o de cima fica 8 px acima do mais novo",
            xaml.Contains("x:Name=\"ToastPrev\"") && xaml.Contains("x:Name=\"ToastCount\"") && xaml.Contains("x:Name=\"ToastClose\"") && xaml.Contains("x:Name=\"ToastPrevClose\"")
            && fb.Contains("var lift = ToastBox.ActualHeight + 8;") && fb.Contains("close.Visibility = t.Sticky ? Visibility.Visible : Visibility.Collapsed;"), "");
        check("Toasts: mudam de sítio em 120 ms pelo Motion, com a curva de entrada",
            Motion.Restack == 120 && fb.Contains("Motion.Slide(ToastPrev, _prevLift)") && fb.Contains("Motion.Slide(ToastBox, -_prevLift)")
            && Repo("src", "Views", "Motion.cs").Contains("new DoubleAnimation(fromY, 0, t) { EasingFunction = Out }"), "");
        check("Toasts: a proteção de volta tira os avisos dela do ecrã, e o contador de quedas acerta o seu número onde estiver",
            Repo("src", "Views", "MainWindow.Protection.cs").Contains("ResolveToasts(NoticeKind.Protection); Notices.Resolve(NoticeKind.Protection);")
            && Repo("src", "Views", "MainWindow.Protection.cs").Contains("if (RetextToast(_dropCounterShown, counter)) _dropCounterShown = counter;"), "");
    }

    // A troca de IP diz o que acontece agora (Changing IP…, Reconnecting phone…, Checking new IP…) e o IP novo só fica verde
    // depois de confirmado pelo telemóvel; o mesmo IP e a falha dizem-se à parte
    static void TrocaIp(Action<string, bool, string> check)
    {
        check("Troca de IP: cada passo tem a sua fase",
            MainWindow.PhaseOf("phone data off for 5 s…") == MainWindow.IpPhase.Changing
            && MainWindow.PhaseOf("airplane mode for 5 s, so the phone looks for another cell…") == MainWindow.IpPhase.Changing
            && MainWindow.PhaseOf("waiting for the mobile network…") == MainWindow.IpPhase.Reconnecting
            && MainWindow.PhaseOf("nothing comes through the phone's USB tethering: turning it off and on again…") == MainWindow.IpPhase.Reconnecting
            && MainWindow.PhaseOf("checking the connection on 198.51.100.7…") == MainWindow.IpPhase.Checking, "");
        check("Troca de IP: o título diz a fase e a tentativa",
            MainWindow.PhaseTitle(MainWindow.IpPhase.Changing, "1", "3") == "Changing IP… attempt 1/3"
            && MainWindow.PhaseTitle(MainWindow.IpPhase.Reconnecting, "2", "3") == "Reconnecting phone… attempt 2/3"
            && MainWindow.PhaseTitle(MainWindow.IpPhase.Checking, "1", "3") == "Checking new IP… attempt 1/3", "");
        check("Troca de IP: o aviso diz verificado só quando o telemóvel o confirmou",
            MainWindow.NewIpText("198.51.100.7", true, true) == "New IP verified: 198.51.100.7."
            && MainWindow.NewIpText("198.51.100.7", false, true).Contains("not confirmed through the phone yet")
            && MainWindow.NewIpText("198.51.100.7", false, false).Contains("Protection is off"), "");
        var phone = Repo("src", "Views", "MainWindow.Phone.cs");
        var fb = Repo("src", "Views", "MainWindow.Feedback.cs");
        var prot = Repo("src", "Views", "MainWindow.Protection.cs");
        check("Troca de IP: depois da troca, Checking new IP… até à verificação, e o verde só com o IP confirmado",
            phone.Contains("if (newIp != null) ShowIpCheck();") && phone.Contains("var verified = VerifiedPhoneIp() == ip;\n                    if (verified) FlashNewIp();")
            && phone.IndexOf("await RefreshPublicIps();", phone.IndexOf("if (newIp != null) ShowIpCheck();")) < phone.IndexOf("var verified = VerifiedPhoneIp() == ip;")
            && !phone.Contains("Toast(Loc.F(\"New IP: {0}.\", got)"), "");
        check("Troca de IP: a verificar, a linha por baixo diz que o IP novo é visto pelo telemóvel antes de os servidores o usarem",
            prot.Contains("_changingTitle == Loc.T(\"Checking new IP…\") ? CheckingSub : ChangingSub(IpChangeDrops)")
            && MainWindow.CheckingSub == "The new IP is checked through the phone before your servers use it.", "");
        check("Troca de IP: a meio da troca o histórico não pinta o IP de verde",
            prot.Contains("if (reason == \"trocado\") { Telemetry.Count(\"ip_changed\"); if (!_changingIp) FlashNewIp(); WentWell(\"firstip\"); }"), "");
        check("Troca de IP: o passo lê-se em inglês, por isso o título segue em todas as línguas",
            fb.Contains("var m = AttemptLine.Match(Loc.En(text ?? \"\"));"), "");
    }

    // Os grandes, só a acrescentar: cabeçalho em Accounts, Show junto ao nome do grupo em Configs, Apply… em cada linha das
    // Crosshairs, a pílula que se lê a 1240 e o See the full list com cara de link
    static void Grandes(Action<string, bool, string> check)
    {
        var xaml = Repo("src", "MainWindow.xaml");
        var row = xaml[xaml.IndexOf("<DataTemplate x:Key=\"AccountRow\">", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</DataTemplate>", StringComparison.Ordinal)];
        check("A1: a tabela de Accounts tem cabeçalho Drop e Rotation sobre as colunas das linhas (as mesmas, partilhadas)",
            xaml.Contains("x:Name=\"AccHead\"") && xaml.Contains("x:Name=\"AccHeadDrop\" Grid.Column=\"1\" Text=\"Drop\"") && xaml.Contains("Grid.Column=\"2\" Text=\"Rotation\"")
            && row.Contains("SharedSizeGroup=\"AccMarks\"") && row.Contains("SharedSizeGroup=\"AccRot\"") && xaml.Contains("Grid.Row=\"2\" Margin=\"0,16,0,0\" Grid.IsSharedSizeScope=\"True\""), "");
        check("A1: o cabeçalho só na tabela com contas, e o Drop só com os drops à vista",
            MainWindow.AccHeadShows(true, 5, true) == (true, true) && MainWindow.AccHeadShows(true, 5, false) == (true, false)
            && MainWindow.AccHeadShows(false, 5, true) == (false, false) && MainWindow.AccHeadShows(true, 0, true) == (false, false), "");

        var grp = xaml[xaml.IndexOf("<DataTemplate DataType=\"{x:Type local:CfgGroupRow}\">", StringComparison.Ordinal)..];
        grp = grp[..grp.IndexOf("</DataTemplate>", StringComparison.Ordinal)];
        check("Cf2: o Show do grupo está logo a seguir ao nome, não debaixo do Auto-sync",
            grp.Contains("<DockPanel HorizontalAlignment=\"Left\">") && grp.IndexOf("Click=\"CfgGroupToggle_Click\"") < grp.IndexOf("Text=\"{Binding Title}\"")
            && !grp.Contains("Grid.Column=\"10\" Grid.ColumnSpan=\"3\" Style=\"{StaticResource LinkBtn}\""), "");

        var xh = xaml[xaml.IndexOf("<ItemsControl x:Name=\"XhList\">", StringComparison.Ordinal)..];
        xh = xh[..xh.IndexOf("</ItemsControl>", StringComparison.Ordinal)];
        check("X1: cada linha das Crosshairs tem Apply…, e o clique na linha continua a abrir",
            xh.Contains("Content=\"Apply…\" Padding=\"14,0\" Click=\"XhRowApply_Click\"") && xh.Contains("MouseLeftButtonUp=\"XhRow_Click\"")
            && xh.Contains("SharedSizeGroup=\"XhApply\"") && xaml.Contains("<ColumnDefinition Width=\"Auto\" SharedSizeGroup=\"XhApply\"/>")
            && Repo("src", "Views", "MainWindow.Crosshairs.cs").Contains("if (d is ButtonBase) return;"), "");

        check("E1: com uma pergunta aberta a pílula diz \"asking you\" e o seu Cancel sai (a pergunta tem X e Cancel)",
            Repo("src", "Views", "MainWindow.Feedback.cs").Contains("Step(Loc.T(\"asking you\"))")
            && MainWindow.PillCancelShown(MainWindow.CancelKind.Now, true) == false && MainWindow.PillCancelShown(MainWindow.CancelKind.Now, false)
            && !MainWindow.PillCancelShown(MainWindow.CancelKind.None, false), "");

        check("E4: See the full list é um link (LinkBtn) no aviso e no passo 3 do instalador",
            Repo("src", "Views", "NoticeWindow.xaml").Contains("x:Name=\"MoreBtn\" DockPanel.Dock=\"Left\" Style=\"{StaticResource LinkBtn}\"")
            && Repo("src", "Views", "SetupWindow.cs").Contains("more.SetResourceReference(StyleProperty, \"LinkBtn\");"), "");
    }

    // G1: Servers fixo por defeito, só numa instalação nova; quem já tem a app fica com o Pinned que tinha
    static void Fixadas(Action<string, bool, string> check)
    {
        var fresh = Settings.NewInstall();
        check("G1: uma instalação nova fixa Connection, Servers, Regions e Accounts",
            fresh.PinnedPages != null && fresh.PinnedPages.SequenceEqual(new[] { "Connection", "Servers", "Regions", "Accounts" })
            && PageRegistry.NewInstallPinned.All(id => PageRegistry.Find(id) != null), string.Join(",", fresh.PinnedPages ?? new()));
        var old = JsonSerializer.Deserialize<Settings>("{ \"AutoBackup\": false }")!;
        check("G1: um ficheiro de antes, sem lista, continua com as de origem (Connection, Regions, Accounts)",
            old.PinnedPages == null && PageRegistry.DefaultPinned.SequenceEqual(new[] { "Connection", "Regions", "Accounts" })
            && PageRegistry.PinnedShown(old.PinnedPages, _ => true).Select(p => p.Id).SequenceEqual(PageRegistry.DefaultPinned), "");
        check("G1: a lista nova é outra instância (mexer nela não muda a de origem)",
            !ReferenceEquals(Settings.NewInstall().PinnedPages, Settings.NewInstall().PinnedPages), "");
    }

    public static void Run(Action<string, bool, string> check)
    {
        Fixadas(check);
        Toasts(check);
        TrocaIp(check);
        Grandes(check);
        var vis = Visible();
        IEnumerable<string> Hits(Func<string, bool> bad) => vis.Where(v => bad(v.Text)).Select(v => v.File + ": " + v.Text[..Math.Min(90, v.Text.Length)]).Distinct();

        // G3: SRT_Dados só aparece junto de "settings folder" (onde a pessoa tem de a encontrar), registo.log nunca
        var dados = Hits(t => t.Contains("SRT_Dados") && !t.Contains("settings folder") && !t.Contains("Settings folder") && !t.StartsWith("\"SRT_Dados\"")).ToList();
        check("G3: o nome interno SRT_Dados só aparece ao lado de \"settings folder\"", dados.Count == 0, string.Join(" | ", dados.Take(6)));
        var registo = Hits(t => t.Contains("registo.log") && t.Contains(' ') && !t.Contains("app/registo")).ToList();
        check("G3: registo.log não aparece em textos", registo.Count == 0, string.Join(" | ", registo));
        var xaml = Repo("src", "MainWindow.xaml");
        check("G3: o botão diz Open settings folder e a dica diz o que lá está",
            xaml.Contains("Content=\"Open settings folder\" ToolTip=\"Opens the settings folder (SRT_Dados) next to the app, with your settings, backups and logs.\""), "");
        check("G3: Remove Pickroute diz \"Your settings folder goes too\"", Uninstall.Choices("C:\\x", true)[1].Contains("Your settings folder goes too: settings, servers"), "");

        // G4: um nome para o teste (Network test); o da Regions diz o que testa
        var diag = Hits(t => t.Contains("Run diagnosis") || t.Contains("Run the diagnosis")).ToList();
        check("G4: nada diz Run diagnosis: o link da Connection é Network test e o botão do vazio Run test", diag.Count == 0
            && Regex.IsMatch(xaml, @"x:Name=""RunDiagnosisBtn"" Style=""\{StaticResource LinkBtn\}"" Content=""Network test""")
            && xaml.Contains("x:Name=\"NtEmptyRunBtn\" Style=\"{StaticResource PrimaryFill}\" Content=\"Run test\""), string.Join(" | ", diag));
        check("G4: o botão da Regions diz Test each region, não Test the connection",
            MainWindow.TestButtonText(false) == "Test each region" && xaml.Contains("Content=\"Test each region\"") && !Hits(t => t.Contains("Test the connection")).Any(), "");

        // G5: a proteção tem um nome; kill switch, CS2 lock e "the block" saem do que se lê (o kill switch de uma VPN fica: é dela)
        var jargon = Hits(t => (t.Contains("kill switch") && !t.Contains("VPN") && !t.Contains(" - kill switch") && !t.Contains("v9 - kill"))
            || t.Contains("CS2 lock") || t.Contains("removing the block") || t.Contains("Removes the block") || t.Contains("the block stays on")).ToList();
        check("G5: nenhum texto fala de kill switch, CS2 lock ou \"the block\" para a proteção", jargon.Count == 0, string.Join(" | ", jargon.Take(6)));
        check("G5: Turn off protection diz o que deixa de fazer, em palavras simples",
            MainWindow.TurnOffAsk(false).StartsWith("Stops sending your servers and CS2 through the phone, and stops blocking them if it drops. Until you click Turn on protection (on Connection, or in the tray icon)")
            && MainWindow.TurnOnTip.StartsWith("Sends your servers and CS2 through the phone, and blocks them if the phone drops"), MainWindow.TurnOffAsk(false));

        // G6: caminhos de Settings como a lista os mostra
        var paths = Hits(t => t.Contains("Settings > Hotkeys and sounds") || t.Contains("Settings > Delete my stats") || t.Contains("Settings > Count my daily")
            || t.Contains("Settings > Send usage stats")).ToList();
        check("G6: os caminhos de Settings levam a secção (Quick actions and keys, Privacy, Updates)", paths.Count == 0
            && xaml.Contains("Content=\"Keys: Settings > Quick actions and keys\"") && Telemetry.NoticeDontSend.EndsWith("Settings > Updates > Count my daily update check.")
            && Telemetry.NoticeShort.Contains("Settings > Privacy > Delete my stats"), string.Join(" | ", paths));

        // X2: o Undo last sync está na página Configs
        check("X2: as Crosshairs dizem onde está o Undo last sync",
            MainWindow.XhApplyHint(2, false).Tail == " A backup is made first: Configs > Undo last sync takes it back."
            && MainWindow.XhAppliedText("drift", 2, 0, 0) == "drift is on 2 accounts. Configs > Undo last sync takes it back.", MainWindow.XhApplyHint(2, false).Tail);

        // N2: sem linguagem de DNS na linha (o "(DNS)" fica no título, para quem sabe)
        var dnsWords = Hits(t => t.Contains("names resolve") || t.Contains("names don't resolve")).ToList();
        check("N2: a linha diz que os endereços da Steam carregam, não que os nomes resolvem", dnsWords.Count == 0
            && Diagnosis.Dns(new[] { new DnsProbe("a", true, 40, false) }).Detail == "Steam's addresses load (40 ms)."
            && Diagnosis.Dns(new[] { new DnsProbe("a", false, 0, false) }).Detail.StartsWith("Steam's addresses don't load"), string.Join(" | ", dnsWords));

        // St1, St2, St3: o porquê primeiro
        check("St1: Count my daily update check diz o que é (um sinal anónimo sem ID) e o que faz desligado",
            xaml.Contains("Text=\"An anonymous signal with no ID. Off: the check asks GitHub instead.\""), "");
        check("St2: What the project can turn off em frase simples",
            xaml.Contains("Text=\"If a part breaks for everyone, the project can turn it off (Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info, Automations or Steam cleanup) and show a notice. It can't turn anything on, and never touches protection, routes or the firewall.\""), "");
        check("St3: o -condebug começa pelo porquê",
            xaml.Contains("Text=\"To spot kicks and bans, the app reads CS2's console. It adds -condebug to CS2's launch options while Steam is closed, and keeps what you have there.\""), "");

        // E5: o que sai com o Remove
        check("E5: Remove Pickroute diz \"region blocks too\"", Uninstall.Text().Contains("routes the app made (region blocks too)"), Uninstall.Text());

        // as 6 línguas têm cada texto novo (CRLF, como as outras)
        var keys = new[] { "Open settings folder", "Run test", "Test each region", "Block missing", "Addresses (DNS)", "Steam's addresses load ({0} ms).",
            "An anonymous signal with no ID. Off: the check asks GitHub instead.",
            "Your settings folder goes too: settings, servers, accounts list, saved Steam sign-ins, config backups and logs.",
            "A backup is made first: Configs > Undo last sync takes it back.", Telemetry.NoticeDontSend, MainWindow.TurnOnTip,
            "Reconnecting phone… attempt {0}/{1}", "Checking new IP… attempt {0}/{1}", "Checking new IP…", "Checking the new IP through the phone…", "New IP verified: {0}.",
            "New IP {0}, not confirmed through the phone yet: your servers stay blocked until it is.",
            "asking you", "Apply…", "Apply {0} to accounts", "Drop", "Rotation", MainWindow.CheckingSub };
        foreach (var lang in LocTests.Translated)
        {
            var raw = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", lang + ".json"));
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(raw)!;
            var miss = keys.Where(k => !t.TryGetValue(k, out var v) || v.Length == 0).ToList();
            check($"Usabilidade 2: {lang} tem os textos novos, em CRLF", miss.Count == 0 && raw.Contains("\r\n") && !Regex.IsMatch(raw, "(?<!\r)\n"), string.Join(" | ", miss));
        }
    }
}
