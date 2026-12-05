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
            NoticeCenter.AreasOfPage("Accounts").OrderBy(a => a).SequenceEqual(new[] { NoticeArea.Accounts, NoticeArea.Drops }) && NoticeCenter.AreasOfPage("Log").Length == 0, "");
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
            && MainWindow.BellTip(0) == "Notices: nothing new" && MainWindow.BellTip(1) == "Notices: 1 new" && MainWindow.BellTip(4) == "Notices: 4 new", "");

        var xaml = Read("src", "MainWindow.xaml");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Sino: na barra de cima, logo a seguir à procura (Ctrl+K) e antes da pílula da atividade",
            At("x:Name=\"SearchPop\"") < At("x:Name=\"NoticeBell\"") && At("x:Name=\"NoticeBell\"") < At("x:Name=\"ActivityPill\"") && At("x:Name=\"NoticeBell\"") > 0, "");
        check("Sino: a lista abre por cima da página (Popup, 420 de largura como a procura) com Mark all read e Clear; vazia diz Nothing new.",
            Regex.IsMatch(xaml, "x:Name=\"NoticePop\"[^>]*PlacementTarget=\"\\{Binding ElementName=NoticeBell\\}\"")
            && xaml[At("x:Name=\"NoticePop\"")..At("x:Name=\"ActivityPill\"")].Contains("Width=\"420\"")
            && xaml.Contains("Content=\"Mark all read\" Click=\"NoticeReadAll_Click\"") && xaml.Contains("Content=\"Clear\" Click=\"NoticeClear_Click\"")
            && xaml.Contains("x:Name=\"NoticeNone\" Text=\"Nothing new.\""), "");
        var win = Read("src", "Views", "MainWindow.Window.cs");
        check("Sino: abrir uma página marca os avisos dela como lidos", win.Contains("if (IsVisible) NoticesSeen(id);"), "");
        var ext = Read("src", "Views", "MainWindow.Extras.cs");
        check("Sino: cada toast entra no centro, lido quando foi visto (SeenAsItCame), e o sino redesenha-se a cada mudança",
            ext.Contains("read: NoticeCenter.SeenAsItCame(level, IsVisible, _noticeArea != null)") && ext.Contains("n.Changed += () => Dispatcher.BeginInvoke(ShowNoticeBell);"), "");
    }

    // ------------------------------------------------------------ Cópia e restauro

    static void Copia(Action<string, bool, string> check)
    {
        check("Backup: um grupo na secção Maintenance, entre a Maintenance e o Remove Pickroute (o vermelho fica no fim)",
            MainWindow.SectionOf("Backup") == "Maintenance" && MainWindow.SectionGroups("Maintenance").SequenceEqual(new[] { "Maintenance", "Backup", "Remove Pickroute" }), "");
        var xaml = Read("src", "MainWindow.xaml");
        var maint = xaml[xaml.IndexOf("Header=\"Maintenance\">", StringComparison.Ordinal)..xaml.IndexOf("Header=\"About\"", StringComparison.Ordinal)];
        check("Backup: Back up settings… e Restore from backup… com a linha do que leva e do que nunca leva",
            maint.IndexOf("Header=\"Backup\"", StringComparison.Ordinal) < maint.IndexOf("Header=\"Remove Pickroute\"", StringComparison.Ordinal)
            && maint.Contains("Content=\"Back up settings…\" Click=\"Backup_Click\"") && maint.Contains("Content=\"Restore from backup…\" Click=\"RestoreBackup_Click\"")
            && maint.Contains("Never your Steam Web API key or Steam sign-ins."), "");
        check("Backup: a secção Maintenance fica com no máximo 7 coisas para clicar", Regex.Matches(maint, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count <= 7,
            Regex.Matches(maint, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count.ToString());
        check("Backup: Find a setting e Ctrl+K encontram-no por backup, restore, export", MainWindow.SettingWords.TryGetValue("Backup", out var w) && w.Contains("restore") && w.Contains("export"), "");

        var plan = new BackupPlan { Created = U(2026, 12, 4, 18) };
        plan.Parts.Add(new BackupPart("settings", "Settings", 1));
        plan.Parts.Add(new BackupPart("servers", "Servers", 12));
        plan.ComesBackOff.Add("Open with CS2: Discord.exe");
        var q = MainWindow.RestoreQuestion(plan);
        check("Restauro: a pergunta diz quando foi feita, o que vem (com contagens), o que volta desligado, onde fica o de agora e que reinicia",
            q.Contains("Made ") && q.Contains("• Settings\n") && q.Contains("• Servers: 12") && q.Contains("Comes back off, for you to turn on again:")
            && q.Contains("• Open with CS2: Discord.exe") && q.Contains("before-restore-") && q.Contains("The app restarts.") && q.Contains("Steam Web API key"), q);
        check("Cópia: o toast diz o ficheiro e que a chave não vai", MainWindow.BackupSavedText("Pickroute backup 2026-12-05.zip") == "Backup saved: Pickroute backup 2026-12-05.zip. Your Steam Web API key isn't in it.", "");

        check("Restauro: a cópia nova arranca como depois de uma atualização (espera o trinco e mantém a proteção) e com --restored",
            AppIds.Args.ForRestore(AppIds.Args.On) == "--updated --on --restored" && AppIds.Args.ForRestore(AppIds.Args.Off) == "--updated --off --restored", "");
        var bk = Read("src", "Views", "MainWindow.Backup.cs");
        int Pos(string s) => bk.IndexOf(s, StringComparison.Ordinal);
        check("Restauro: escreve, depois reinicia; a cópia velha deixa de escrever (Paths.ReadOnly) antes de largar o trinco e fechar",
            Pos("SettingsBackup.Restore(plan, Paths.Data") < Pos("RestartAfterRestore();") && Pos("Paths.ReadOnly = true;") > 0
            && Pos("Paths.ReadOnly = true;") < Pos("PrepareExitForUpdate();") && Pos("PrepareExitForUpdate();") < Pos("AppIds.Args.ForRestore(")
            && Pos("AppIds.Args.ForRestore(") < Pos("Application.Current.Shutdown();"), "");
        check("Restauro: só depois de ler e verificar tudo e da pergunta; um ficheiro com problemas não escreve nada",
            Pos("SettingsBackup.Inspect(dlg.FileName)") < Pos("if (!plan.Ok)") && Pos("if (!plan.Ok)") < Pos("await Ask(Loc.T(\"Replace with this backup?\")")
            && Pos("await Ask(Loc.T(\"Replace with this backup?\")") < Pos("SettingsBackup.Restore(plan"), "");
        check("Cópia e restauro: na demo não escrevem nada", Regex.Matches(bk, "if \\(_demo\\) \\{ Toast\\(").Count == 2, "");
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
        check("Drops: a linha do cartão", WeeklyDrops.HoursText(2.5) == "2.5 h played since the reset" && WeeklyDrops.HoursText(null) == null, WeeklyDrops.HoursText(2.5));

        var xaml = Read("src", "MainWindow.xaml");
        check("Drops: o contador no fim da linha do título das Accounts, com a dica do \"cerca de\" (a Valve não publica a hora)",
            Regex.IsMatch(xaml, "x:Name=\"AccDrops\"[^>]*ToolTip=\"Valve doesn't publish the reset time: the app counts to Wednesday 01:00 UTC, give or take an hour\\.")
            && Read("src", "Views", "MainWindow.Drops.cs").Contains("DropReset.CountdownText(utc)")
            && DropReset.CountdownText(fri).Contains("about"), DropReset.CountdownText(fri));
        check("Drops: uma marca em cada conta, no cartão e na linha, ao lado da estrela, e o ponto do lembrete",
            Regex.Matches(xaml, "<Button Style=\"\\{StaticResource AccDrop\\}\" Click=\"AccDrop_Click\"/>").Count == 2
            && Regex.Matches(xaml, "Visibility=\"\\{Binding DropRemind, Converter=\\{StaticResource Vis\\}\\}\"").Count == 2, "");
        check("Drops: o menu de cada conta marca o drop e liga o lembrete",
            xaml.Contains("<MenuItem Header=\"{Binding DropMenuText}\" Tag=\"&#xE7B8;\" Click=\"AccDrop_Click\"/>")
            && xaml.Contains("<MenuItem Header=\"{Binding DropRemindMenuText}\" Tag=\"&#xEA8F;\" Click=\"AccDropRemind_Click\"/>"), "");
        check("Drops: o interruptor dos lembretes vive no painel Page settings das Accounts (grupo Weekly drops), desligado de origem",
            MainWindow.PageSettingsGroups["accounts"].Contains("Weekly drops") && xaml.Contains("x:Name=\"DropRemindersBox\" Style=\"{StaticResource Switch}\" Click=\"DropReminders_Click\"")
            && !new Settings().DropReminders && Read("src", "Views", "MainWindow.Settings.cs").Contains("DropRemindersBox.IsChecked = _s.DropReminders;"), "");

        var meta = new AccountMeta();
        var item = new AccountItem(new LocalAccount(A, "login_a", "a", false, 0), meta);
        check("Drops: a dica da marca diz se está marcado, as horas e o lembrete",
            item.DropTip.Contains("not marked yet") && item.DropMenuText == "Drop claimed this week" && item.DropRemindMenuText == "Remind me when drops reset", item.DropTip);
        item.DropClaimed = true; item.DropRemind = true; item.DropHours = "2.5 h played since the reset";
        check("Drops: marcado, com lembrete e horas",
            item.DropTip.Contains("Drop claimed this week") && item.DropTip.Contains("2.5 h played") && item.DropTip.Contains("Reminder on")
            && item.DropMenuText == "Unmark this week's drop" && item.DropRemindMenuText == "Stop the drop reminder" && item.HasDropHours, item.DropTip);
        var dr = Read("src", "Views", "MainWindow.Drops.cs");
        check("Drops: o primeiro lembrete de uma conta liga também os lembretes e diz onde se desligam; a demo não grava",
            dr.Contains("if (on && !_s.DropReminders)") && dr.Contains("Accounts > Page settings") && dr.Contains("if (_demo || Paths.ReadOnly) return;"), "");
    }
}
