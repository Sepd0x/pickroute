using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Os ecrãs da 1.2 do que já tinha núcleo: o sino do centro de avisos na barra de cima (Views/MainWindow.Notices.cs), Backup em
// Settings > Maintenance (Views/MainWindow.Backup.cs, o restauro reinicia a app) e os drops semanais nas Accounts (Views/MainWindow.Drops.cs).
static class SinoCopiaDropsTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static DateTime U(int y, int mo, int d, int h, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    const string A = "76561198000000031", B = "76561198000000032";

    public static void Run(Action<string, bool, string> check)
    {
        Sino(check);
        Copia(check);
        Drops(check);
    }

    // ------------------------------------------------------------ Sino

    static void Sino(Action<string, bool, string> check)
    {
        var c = new NoticeCenter(null);
        var now = new DateTime(2026, 12, 5, 14, 2, 0);
        var ok = c.Add(NoticeArea.Configs, NoticeLevel.Ok, "Config copied.", now, read: true);
        check("Sino: um aviso visto ao chegar entra lido e não conta no sino", ok.Read && c.Unread == 0, "");
        c.Add(NoticeArea.Configs, NoticeLevel.Ok, "Config copied.", now.AddMinutes(1));
        check("Sino: o mesmo aviso outra vez, não visto, volta a contar (e junta na mesma linha)", c.Items.Count == 1 && c.Unread == 1 && c.Items[0].Times == 2, "");
        c.Add(NoticeArea.Configs, NoticeLevel.Ok, "Config copied.", now.AddMinutes(2), read: true);
        check("Sino: e visto outra vez fica lido", c.Unread == 0 && c.Items[0].Times == 3, "");

        check("Sino: um OK ou uma informação com a janela aberta entram lidos",
            NoticeCenter.SeenAsItCame(NoticeLevel.Ok, true, false) && NoticeCenter.SeenAsItCame(NoticeLevel.Info, true, false), "");
        check("Sino: um aviso ou erro (o toast some em segundos), a janela escondida e o lembrete dos drops ficam por ler",
            !NoticeCenter.SeenAsItCame(NoticeLevel.Warn, true, false) && !NoticeCenter.SeenAsItCame(NoticeLevel.Error, true, false)
            && !NoticeCenter.SeenAsItCame(NoticeLevel.Ok, false, false) && !NoticeCenter.SeenAsItCame(NoticeLevel.Info, true, true), "");

        check("Sino: cada linha abre a sua página (drops nas Accounts, atualização no Settings, a app em geral nenhuma)",
            NoticeCenter.PageOf(NoticeArea.Connection) == "Connection" && NoticeCenter.PageOf(NoticeArea.Drops) == "Accounts"
            && NoticeCenter.PageOf(NoticeArea.Update) == "Settings" && NoticeCenter.PageOf(NoticeArea.App) == null
            && Enum.GetValues<NoticeArea>().Where(a => a is not (NoticeArea.App or NoticeArea.Drops or NoticeArea.Update)).All(a => PageRegistry.Find(NoticeCenter.PageOf(a)) != null), "");
        check("Sino: abrir as Accounts marca como lidos os avisos dela e os dos drops",
            // 1.2.4: o Log passou a ter a sua área, Replies (a resposta do programador a um relatório, RespostasTests.cs)
            NoticeCenter.AreasOfPage("Accounts").OrderBy(a => a).SequenceEqual(new[] { NoticeArea.Accounts, NoticeArea.Drops }) && NoticeCenter.AreasOfPage("Log").SequenceEqual(new[] { NoticeArea.Replies }), "");
        var m = new NoticeCenter(null);
        m.Add(NoticeArea.Accounts, NoticeLevel.Warn, "a", now);
        m.Add(NoticeArea.Drops, NoticeLevel.Info, "b", now);
        m.Add(NoticeArea.Servers, NoticeLevel.Warn, "c", now);
        foreach (var a in NoticeCenter.AreasOfPage("Accounts")) m.MarkAllRead(a);
        check("Sino: só os da página aberta ficam lidos", m.Unread == 1 && m.Items.Single(n => !n.Read).Area == NoticeArea.Servers, "");

        var n1 = new Notice { Area = NoticeArea.Connection, At = now.AddMinutes(-5), Times = 1 };
        var n2 = new Notice { Area = NoticeArea.Drops, At = now.AddDays(-1), Times = 3 };
        check("Sino: por baixo de cada aviso, onde e quando (\"Connection · 13:57\"), \"yesterday\" e \"×3\"",
            NoticeCenter.WhereText(n1, now) == "Connection · 13:57" && NoticeCenter.WhereText(n2, now) == "Weekly drops · yesterday 14:02 · ×3",
            NoticeCenter.WhereText(n1, now) + " | " + NoticeCenter.WhereText(n2, now));
        check("Sino: o número no sino (nada a 0, 99+ depois de 99) e o nome para o leitor de ecrã",
            MainWindow.BellCount(0) == "" && MainWindow.BellCount(7) == "7" && MainWindow.BellCount(140) == "99+"
            && MainWindow.BellTip(0) == "Notifications: nothing new" && MainWindow.BellTip(1) == "Notifications: 1 new" && MainWindow.BellTip(4) == "Notifications: 4 new", "");
        check("Sino: o que veio com a janela escondida diz Pickroute, não App",
            NoticeCenter.WhereText(new Notice { Area = NoticeArea.App, At = now, Times = 1 }, now) == "Pickroute · 14:02", "");

        var o = new NoticeCenter(null);
        var late = o.Add(NoticeArea.Servers, NoticeLevel.Warn, "late", now);
        var early = o.Add(NoticeArea.Servers, NoticeLevel.Warn, "early", now.AddHours(-3));
        check("Sino: a lista vem pela hora, a mais nova primeiro, mesmo que uma mais velha entre depois", o.Items[0].Id == late.Id && o.Items[1].Id == early.Id, "");
        o.MarkRead(late.Id);
        o.MarkUnread(late.Id);
        check("Sino: botão direito > Mark as unread volta a contar no sino", o.Unread == 2, "");
        check("Sino: Dismiss tira só essa linha", o.Remove(early.Id) && !o.Remove(early.Id) && o.Items.Count == 1 && o.Items[0].Id == late.Id, "");

        var xaml = Read("src", "MainWindow.xaml");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Sino: na barra de cima, logo a seguir à procura (Ctrl+K) e antes da pílula da atividade",
            At("x:Name=\"SearchPop\"") < At("x:Name=\"NoticeBell\"") && At("x:Name=\"NoticeBell\"") < At("x:Name=\"ActivityPill\"") && At("x:Name=\"NoticeBell\"") > 0, "");
        check("Sino: a lista abre por cima da página (Popup de 432) com Mark all as read e Clear all; vazia diz No notifications.; o teclado mexe nela",
            Regex.IsMatch(xaml, "x:Name=\"NoticePop\"[^>]*PlacementTarget=\"\\{Binding ElementName=NoticeBell\\}\"[^>]*PreviewKeyDown=\"NoticePop_Key\"")
            && xaml[At("x:Name=\"NoticePop\"")..At("x:Name=\"ActivityPill\"")].Contains("Width=\"432\"")
            && xaml.Contains("Content=\"Mark all as read\" Click=\"NoticeReadAll_Click\"") && xaml.Contains("Content=\"Clear all\" Click=\"NoticeClear_Click\"")
            && xaml.Contains("Text=\"NOTIFICATIONS\"") && xaml.Contains("x:Name=\"NoticeNone\" Text=\"No notifications.\""), "");
        var nt = Read("src", "Views", "MainWindow.Notices.cs");
        check("Sino: cada linha tem botão direito (Mark as read/unread, Dismiss, Copy message), Esc fecha e as setas andam",
            nt.Contains("b.ContextMenu = NoticeMenu(n);") && nt.Contains("\"Mark as unread\"") && nt.Contains("\"Dismiss\"") && nt.Contains("\"Copy message\"")
            && nt.Contains("if (e.Key == Key.Escape) { NoticePop.IsOpen = false;") && nt.Contains("e.Key is not (Key.Down or Key.Up)"), "");
        var win = Read("src", "Views", "MainWindow.Window.cs");
        check("Sino: abrir uma página marca os avisos dela como lidos", win.Contains("if (IsVisible) NoticesSeen(id);"), "");

        // Esc fecha a lista mesmo com o teclado no sino (o clique deixa-o lá, fora da lista); e fecha ao mudar de página por qualquer via
        check("Sino: Esc fecha a lista aberta, e só a aberta; outra tecla não",
            MainWindow.NoticePopEsc(true, System.Windows.Input.Key.Escape) && !MainWindow.NoticePopEsc(false, System.Windows.Input.Key.Escape)
            && !MainWindow.NoticePopEsc(true, System.Windows.Input.Key.Enter), "");
        var fb = Read("src", "Views", "MainWindow.Feedback.cs");
        var keys = fb[fb.IndexOf("protected override void OnPreviewKeyDown", StringComparison.Ordinal)..];
        check("Sino: a janela pergunta pelo Esc da lista antes de tudo (Ctrl+K, painéis, perguntas) e devolve o teclado ao sino",
            keys.IndexOf("if (NoticePopEsc(NoticePop.IsOpen, e.Key))", StringComparison.Ordinal) is var esc and > 0
            && esc < keys.IndexOf("e.Key == Key.K", StringComparison.Ordinal) && esc < keys.IndexOf("LayerKey(e)", StringComparison.Ordinal)
            && keys[esc..keys.IndexOf("e.Key == Key.K", StringComparison.Ordinal)].Contains("NoticeBell.Focus();"), "");
        var show = win[win.IndexOf("void ShowPage(string id)", StringComparison.Ordinal)..];
        var search = Read("src", "Views", "MainWindow.Search.cs");
        check("Sino: mudar de página (barra, Ctrl+K, atalhos, um aviso) e abrir a procura fecham a lista",
            show[..show.IndexOf("MarkNav();", StringComparison.Ordinal)].Contains("CloseNoticePop();")
            && search[search.IndexOf("void OpenSearch()", StringComparison.Ordinal)..search.IndexOf("SearchPop.IsOpen = true;", StringComparison.Ordinal)].Contains("CloseNoticePop();")
            && nt.Contains("if (NoticePop != null) NoticePop.IsOpen = false;"), "");
        var ext = Read("src", "Views", "MainWindow.Extras.cs");
        check("Sino: cada toast entra no centro, lido quando foi visto (SeenAsItCame), e o sino redesenha-se a cada mudança",
            ext.Contains("read: !_noticeUnread && NoticeCenter.SeenAsItCame(level, IsVisible, _noticeArea != null)") && ext.Contains("n.Changed += () => Dispatcher.BeginInvoke(ShowNoticeBell);"), "");
    }

    // ------------------------------------------------------------ Cópia e restauro

    static void Copia(Action<string, bool, string> check)
    {
        check("Backup: um grupo na secção Maintenance, entre a Maintenance e o Remove Pickroute (o vermelho fica no fim)",
            MainWindow.SectionOf("Backup and restore") == "Maintenance" && MainWindow.SectionGroups("Maintenance").SequenceEqual(new[] { "Maintenance", "Backup and restore", "Remove Pickroute" }), "");
        var xaml = Read("src", "MainWindow.xaml");
        var maint = xaml[xaml.IndexOf("Header=\"Maintenance\">", StringComparison.Ordinal)..xaml.IndexOf("Header=\"About\"", StringComparison.Ordinal)];
        check("Backup: Settings backup com Back up settings… e Restore from backup…, o que leva e o que fica de fora, a última cópia com Show in folder e Undo last restore",
            maint.IndexOf("Header=\"Backup and restore\"", StringComparison.Ordinal) < maint.IndexOf("Header=\"Remove Pickroute\"", StringComparison.Ordinal)
            && maint.Contains("Content=\"Back up settings…\" Click=\"Backup_Click\"") && maint.Contains("Content=\"Restore from backup…\" Click=\"RestoreBackup_Click\"")
            && maint.Contains("Text=\"Settings backup\"") && maint.Contains("Steam credentials and API keys are excluded.")
            && maint.Contains("x:Name=\"BackupLast\"") && maint.Contains("Click=\"BackupShowFolder_Click\"")
            && maint.Contains("x:Name=\"UndoRestoreRow\"") && maint.Contains("Click=\"UndoRestore_Click\""), "");
        check("Backup: a secção Maintenance fica com no máximo 7 coisas para clicar", Regex.Matches(maint, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count <= 7,
            Regex.Matches(maint, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count.ToString());
        check("Backup: Find a setting e Ctrl+K encontram-no por backup, restore, export, undo", MainWindow.SettingWords.TryGetValue("Backup and restore", out var w) && w.Contains("restore") && w.Contains("export") && w.Contains("undo"), "");
        check("Backup: o nome do ficheiro leva a hora (duas cópias no mesmo dia não se pisam)", SettingsBackup.SuggestedName(new DateTime(2026, 12, 5, 14, 32, 0)) == "Pickroute-backup-2026-12-05_1432.zip", "");
        check("Backup: a última cópia e onde ficou são deste PC e nunca vão numa cópia", SettingsBackup.SettingsLeftOut.Contains("LastBackupAt") && SettingsBackup.SettingsLeftOut.Contains("LastBackupFile"), "");
        var day = new DateTime(2026, 12, 5, 16, 0, 0);
        check("Backup: Last backup: today, yesterday ou a data",
            MainWindow.LastBackupText(day.AddHours(-1.5), day) == "Last backup: today 14:30" && MainWindow.LastBackupText(day.AddDays(-1), day) == "Last backup: yesterday 16:00"
            && MainWindow.LastBackupText(day.AddDays(-5), day).StartsWith("Last backup: 30 Nov", StringComparison.Ordinal), MainWindow.LastBackupText(day.AddDays(-5), day));

        var plan = new BackupPlan { Created = U(2026, 12, 4, 18), App = "Pickroute 1.2.0" };
        plan.Parts.Add(new BackupPart("settings", "Settings", 1));
        plan.Parts.Add(new BackupPart("servers", "Servers", 12));
        plan.ComesBackOff.Add("Open with CS2: Discord.exe");
        var q = MainWindow.RestoreQuestion(plan, "Pickroute-backup-2026-12-04_1800.zip");
        check("Restauro: a pergunta diz o ficheiro, quando e com que versão foi feita, o que vem, que as credenciais não vêm, o que volta desligado, a cópia de recuperação e que reinicia",
            q.StartsWith("Pickroute-backup-2026-12-04_1800.zip\n", StringComparison.Ordinal) && q.Contains(" · Pickroute 1.2.0") && q.Contains("• Settings\n") && q.Contains("• Servers: 12")
            && q.Contains("• Steam credentials and API keys: not included") && q.Contains("Comes back off, for you to turn on again:")
            && q.Contains("• Open with CS2: Discord.exe") && q.Contains("A recovery copy is saved in the settings folder first, then Pickroute restarts."), q);
        check("Restauro: com o CS2 aberto e a proteção ligada, a pergunta diz que a proteção fica durante o reinício",
            MainWindow.RestartCs2Note(true, true).Contains("protection stays on") && MainWindow.RestartCs2Note(false, true) == "" && MainWindow.RestartCs2Note(true, false) == "", "");
        check("Cópia: o toast diz o ficheiro e que a chave não vai", MainWindow.BackupSavedText("Pickroute-backup-2026-12-05_1432.zip") == "Backup saved: Pickroute-backup-2026-12-05_1432.zip. Your Steam Web API key isn't in it.", "");

        check("Restauro: a cópia nova arranca como depois de uma atualização (espera o trinco e mantém a proteção) e com --restored",
            AppIds.Args.ForRestore(AppIds.Args.On) == "--updated --on --restored" && AppIds.Args.ForRestore(AppIds.Args.Off) == "--updated --off --restored", "");
        var bk = Read("src", "Views", "MainWindow.Backup.cs");
        int Pos(string s, int from = 0) => bk.IndexOf(s, from, StringComparison.Ordinal);
        check("Restauro: escreve, depois reinicia; a cópia velha deixa de escrever (Paths.ReadOnly) antes de largar o trinco e fechar",
            Pos("SettingsBackup.Restore(plan, Paths.Data") < Pos("RestartAfterRestore();") && Pos("Paths.ReadOnly = true;") > 0
            && Pos("Paths.ReadOnly = true;") < Pos("PrepareExitForUpdate();") && Pos("PrepareExitForUpdate();") < Pos("AppIds.Args.ForRestore(")
            && Pos("AppIds.Args.ForRestore(") < Pos("Application.Current.Shutdown();"), "");
        check("Restauro: só depois de ler e verificar tudo e da pergunta; um ficheiro com problemas não escreve nada",
            Pos("SettingsBackup.Inspect(dlg.FileName)") < Pos("if (!plan.Ok)") && Pos("if (!plan.Ok)") < Pos("await Ask(Loc.T(\"Restore settings\")")
            && Pos("await Ask(Loc.T(\"Restore settings\")") < Pos("SettingsBackup.Restore(plan"), "");
        check("Undo last restore: a cópia de recuperação lê-se e verifica-se como um backup, pergunta-se e volta pelo mesmo caminho (com cópia própria)",
            Pos("plan = SettingsBackup.UndoPlan(Paths.Data, name, DateTime.Now, Guard.GameHeldOpen(") is int b0 and > 0 && b0 < Pos("if (!plan.Ok)", b0)
            && Pos("if (!plan.Ok)", b0) < Pos("await Ask(Loc.T(\"Undo last restore\")")
            && Pos("await Ask(Loc.T(\"Undo last restore\")") < Pos("RestoreAndRestart(plan, \"Last restore undone\");"), "");
        check("Cópia e restauro: na demo não escrevem nada", Regex.Matches(bk, "if \\(_demo\\) \\{ Toast\\(").Count == 3, "");
        check("Cópia: guarda quando e onde, e o toast tem Show in folder (o Explorer abre como a pessoa, nunca como admin)",
            bk.Contains("_s.LastBackupAt = DateTime.Now;") && bk.Contains("\"Show in folder\", () => { ShowInFolder(file);") && bk.Contains("ShellLaunch.OpenAsUser("), "");
        var upd = Read("src", "Views", "MainWindow.Update.cs");
        check("Restauro: a cópia nova diz Backup restored, não Updated to (nem conta upd_done)",
            upd.IndexOf("if (_startArgs.Contains(AppIds.Args.Restored)) { AfterRestoreStart(); return; }", StringComparison.Ordinal) is int r and > 0
            && r < upd.IndexOf("Telemetry.Count(\"upd_done\");", StringComparison.Ordinal), "");

        var tmp = Path.Combine(Path.GetTempPath(), "srt-sino-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            check("Restauro: sem pasta before-restore não há nome", MainWindow.LatestAside(tmp) == null, "");
            Directory.CreateDirectory(Path.Combine(tmp, "before-restore-20261204-101500"));
            Directory.CreateDirectory(Path.Combine(tmp, "before-restore-20261205-090000"));
            Directory.CreateDirectory(Path.Combine(tmp, "profiles"));
            check("Restauro: o aviso depois do reinício nomeia a pasta before-restore mais nova", MainWindow.LatestAside(tmp) == "before-restore-20261205-090000", MainWindow.LatestAside(tmp));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // ------------------------------------------------------------ Drops

    static void Drops(Action<string, bool, string> check)
    {
        var fri = U(2026, 12, 4, 12);
        var d = new WeeklyDrops();
        check("Drops: sem leitura nesta semana não há horas desde o reinício", d.HoursSince(A, 100, fri) == null, "");
        d.NoteHours(A, 100, U(2026, 12, 2, 9));
        var before = d.Accounts[A].HoursAtWeekStart;
        check("Drops: as horas desde o reinício leem-se sem mexer no drops.json (o cartão só lê)",
            d.HoursSince(A, 102.5, fri) == 2.5 && d.Accounts[A].HoursAtWeekStart == before && d.HoursSince(A, 99, fri) == null && d.HoursSince(B, 50, fri) == null, "");
        check("Drops: a semana a seguir já não conta as horas da anterior", d.HoursSince(A, 110, U(2026, 12, 9, 12)) == null, "");
        check("Drops: a linha do cartão", WeeklyDrops.HoursText(2.5) == "2.5 h played this week" && WeeklyDrops.HoursText(null) == null, WeeklyDrops.HoursText(2.5));
        check("Drops: a linha por baixo do título diz quantas estão marcadas e o reinício \"about\"",
            WeeklyDrops.SummaryText(2, 8, fri) == "Weekly drops · 2 of 8 marked · reset in about 4 d 13 h"
            && WeeklyDrops.SummaryText(0, 3, U(2026, 12, 9, 1, 20)).EndsWith("resetting about now", StringComparison.Ordinal), WeeklyDrops.SummaryText(2, 8, fri));
        check("Drops: o lembrete diz \"provavelmente\" e \"marcado\" (a app não vê a Steam)",
            WeeklyDrops.ReminderText(new[] { "orbit" }) == "CS2's weekly drops have probably reset. Not marked as claimed yet: orbit.", WeeklyDrops.ReminderText(new[] { "orbit" }));
        check("Drops: o toast de um clique no presente diz o que fez", MainWindow.DropMarkedText("orbit", true) == "orbit: weekly drop marked as claimed."
            && MainWindow.DropMarkedText("orbit", false) == "orbit: weekly drop unmarked.", "");

        var xaml = Read("src", "MainWindow.xaml");
        check("Drops: a linha própria debaixo do título das Accounts, com a dica do \"cerca de\" (a Valve não publica a hora)",
            Regex.IsMatch(xaml, "x:Name=\"AccDrops\"[^>]*ToolTip=\"Valve doesn't publish the reset time: the app counts to Wednesday 01:00 UTC, give or take an hour\\.")
            && Read("src", "Views", "MainWindow.Drops.cs").Contains("WeeklyDrops.SummaryText(") && xaml.IndexOf("x:Name=\"AccGone\"", StringComparison.Ordinal) < xaml.IndexOf("x:Name=\"AccDrops\"", StringComparison.Ordinal), "");
        check("Drops: um presente em cada conta (cartão e linha), com visto quando marcado (não só a cor), o ponto do lembrete, e nada com a função desligada",
            Regex.Matches(xaml, "<Button Style=\"\\{StaticResource AccDrop\\}\" Click=\"AccDrop_Click\" Visibility=\"\\{Binding DropsShown, Converter=\\{StaticResource Vis\\}\\}\"/>").Count == 2
            && Regex.Matches(xaml, "Visibility=\"\\{Binding DropRemind, Converter=\\{StaticResource Vis\\}\\}\"").Count == 2
            && xaml.Contains("<DataTemplate x:Key=\"DropMark\">") && xaml.Contains("Visibility=\"{Binding DropClaimed, Converter={StaticResource Vis}}\""), "");
        check("Drops: o menu de cada conta marca o drop e liga o lembrete (e some com a função desligada)",
            xaml.Contains("<MenuItem Header=\"{Binding DropMenuText}\" Tag=\"&#xE73E;\" Click=\"AccDrop_Click\" Visibility=\"{Binding DropsShown, Converter={StaticResource Vis}}\"/>")
            && xaml.Contains("<MenuItem Header=\"{Binding DropRemindMenuText}\" Tag=\"&#xEA8F;\" Click=\"AccDropRemind_Click\" Visibility=\"{Binding DropsShown, Converter={StaticResource Vis}}\"/>"), "");
        check("Drops: os interruptores vivem no painel Page settings das Accounts (Weekly drops): mostrar (ligado de origem) e lembretes (desligado)",
            MainWindow.PageSettingsGroups["accounts"].Contains("Weekly drops") && xaml.Contains("x:Name=\"DropRemindersBox\" Style=\"{StaticResource Switch}\" Click=\"DropReminders_Click\"")
            && xaml.Contains("x:Name=\"DropsShownBox\" Style=\"{StaticResource Switch}\" Click=\"DropsShown_Click\"")
            && !new Settings().DropReminders && new Settings().DropsShown && Read("src", "Views", "MainWindow.Settings.cs").Contains("DropRemindersBox.IsChecked = _s.DropReminders;"), "");
        check("Drops: com a função desligada não vem lembrete", Read("src", "Views", "MainWindow.Extras.cs").Contains("d.Due(_s.DropReminders && _s.DropsShown,"), "");

        var meta = new AccountMeta();
        var item = new AccountItem(new LocalAccount(A, "login_a", "a", false, 0), meta);
        check("Drops: a dica do presente diz que é a pessoa que marca, e onde está o lembrete",
            item.DropTip.Contains("The app can't check Steam") && item.DropTip.Contains("Right-click") && item.DropMenuText == "Mark weekly drop as claimed" && item.DropRemindMenuText == "Remind me each week", item.DropTip);
        item.DropClaimed = true; item.DropRemind = true; item.DropHours = "2.5 h played this week";
        check("Drops: marcado, com lembrete e horas",
            item.DropTip.Contains("marked as claimed. Click to undo.") && item.DropTip.Contains("2.5 h played") && item.DropTip.Contains("Weekly reminder on.")
            && item.DropMenuText == "Unmark weekly drop" && item.DropRemindMenuText == "Turn off weekly drop reminder" && item.HasDropHours, item.DropTip);
        var dr = Read("src", "Views", "MainWindow.Drops.cs");
        check("Drops: o primeiro lembrete de uma conta liga também os lembretes e diz onde se desligam; a demo não grava; um clique tem Undo",
            dr.Contains("if (on && !_s.DropReminders)") && dr.Contains("Accounts > Page settings") && dr.Contains("if (_demo || Paths.ReadOnly) return;")
            && dr.Contains("Toast(DropMarkedText(a.Name, claimed), Tone.Info, \"Undo\""), "");
    }
}
