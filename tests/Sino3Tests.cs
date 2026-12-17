using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// A terceira volta do sino, da cópia e dos drops (1.2.0): a secção Notifications no Settings, avisos resolvidos quando a proteção
// volta, um aviso de uma conta abre as Accounts nela, cópias automáticas com limite, somas de verificação no manifesto, e nos drops o
// filtro, marcar as mostradas de uma vez e o histórico semanal.
static class Sino3Tests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static DateTime U(int y, int mo, int d, int h, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    const string A = "76561198000000041", B = "76561198000000042", C = "76561198000000043";

    public static void Run(Action<string, bool, string> check)
    {
        Notificacoes(check);
        Resolvidos(check);
        Conta(check);
        CopiasAutomaticas(check);
        Somas(check);
        Drops(check);
    }

    // ------------------------------------------------------------ Settings > General > Notifications

    static void Notificacoes(Action<string, bool, string> check)
    {
        check("Notifications: o grupo vive em General, depois do General, e o resto das secções não mudou",
            MainWindow.SectionGroups("General").SequenceEqual(new[] { "General", "Notifications" }) && MainWindow.SectionOf("Notifications") == "General"
            && MainWindow.SectionGroups("Maintenance").SequenceEqual(new[] { "Maintenance", "Backup and restore", "Remove Pickroute" }), "");
        var xaml = Read("src", "MainWindow.xaml");
        var gen = xaml.IndexOf("Header=\"General\">", StringComparison.Ordinal);
        var not = xaml.IndexOf("Header=\"Notifications\">", StringComparison.Ordinal);
        var upd = xaml.IndexOf("Header=\"Updates\">", StringComparison.Ordinal);
        var grp = not > 0 && upd > not ? xaml[not..upd] : "";
        check("Notifications: Windows notifications e Keep notifications for, entre General e Updates",
            gen > 0 && gen < not && not < upd && grp.Contains("x:Name=\"WindowsNoticesBox\"") && grp.Contains("Click=\"WindowsNotices_Click\"")
            && grp.Contains("x:Name=\"NoticeKeepBox\"") && grp.Contains("Tag=\"7\"") && grp.Contains("Tag=\"14\"") && grp.Contains("Tag=\"30\""), "");
        check("Notifications: o texto diz que problemas e proteção aparecem sempre", grp.Contains("Problems and protection always show."), "");
        check("Notifications: no máximo 7 coisas para clicar no grupo", Regex.Matches(grp, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count <= 7, "");
        check("Notifications: Find a setting encontra-o por notification, bell, toast", MainWindow.SettingWords.TryGetValue("Notifications", out var w)
            && w.Contains("notification") && w.Contains("bell") && w.Contains("toast"), "");

        check("Notifications: os valores por defeito (ligadas, 14 dias)", new Settings().WindowsNotices && new Settings().NoticeKeepDays == 14, "");
        check("Notifications: só 7, 14 ou 30 dias; outro número lido de um ficheiro fica nos 14",
            NoticeCenter.KeepDaysOf(7) == 7 && NoticeCenter.KeepDaysOf(30) == 30 && NoticeCenter.KeepDaysOf(0) == 14 && NoticeCenter.KeepDaysOf(365) == 14 && NoticeCenter.KeepDaysOf(-3) == 14, "");

        check("Notifications: um erro e a proteção vêm sempre como notificação do Windows, desligado ou não",
            NoticeCenter.WindowsNotice(NoticeLevel.Error, null, false) && NoticeCenter.WindowsNotice(NoticeLevel.Warn, NoticeKind.Protection, false), "");
        check("Notifications: desligado, um aviso normal não vem; ligado vem; uma informação nunca teve",
            !NoticeCenter.WindowsNotice(NoticeLevel.Warn, null, false) && NoticeCenter.WindowsNotice(NoticeLevel.Warn, null, true)
            && !NoticeCenter.WindowsNotice(NoticeLevel.Info, null, true) && !NoticeCenter.WindowsNotice(NoticeLevel.Ok, null, false), "");
        var fb = Read("src", "Views", "MainWindow.Feedback.cs");
        check("Notifications: o toast pergunta ao NoticeCenter.WindowsNotice antes da notificação do Windows",
            fb.Contains("NoticeCenter.WindowsNotice(NoticeCenter.LevelOf(tone.ToString()), _noticeKind, _s?.WindowsNotices != false)"), "");
        check("Notifications: o lembrete dos drops também respeita o interruptor", Read("src", "Views", "MainWindow.Extras.cs").Contains("if (!IsVisible && _s.WindowsNotices) _tray?.Balloon("), "");

        // O pedido de estrela não é notícia: fica na lista com os botões, nunca no número do sino, e nunca vai ao Windows (não é um toast)
        var star = new NoticeCenter(null);
        var ask = StarAsk.Ask(star, new StarAskState { Days = new() { "2026-12-01", "2026-12-02", "2026-12-03" } }, cs2Running: false);
        star.Add(NoticeArea.Servers, NoticeLevel.Warn, "A warning.");
        check("Notifications: o pedido de estrela fica na lista mas não conta no sino", ask != null && !ask.Read && star.Items.Count == 2 && star.Unread == 1, star.Unread.ToString());
        check("Notifications: o pedido de estrela não passa por um toast (nem pelo Windows) e o segundo botão é Dismiss, porque não volta",
            !Read("src", "Views", "MainWindow.Star.cs").Contains("Toast(StarAsk.Text") && StarAsk.Dismiss == "Dismiss"
            && !StarAsk.Due(new StarAskState { Asked = true, Days = new() { "a", "b", "c" } }, false), "");

        // Guardar 7 dias: os mais velhos saem já
        var now = AppClock.Now;
        var c = new NoticeCenter(null, 30);
        c.Add(NoticeArea.Servers, NoticeLevel.Warn, "old", now.AddDays(-20));
        c.Add(NoticeArea.Servers, NoticeLevel.Warn, "mid", now.AddDays(-10));
        c.Add(NoticeArea.Servers, NoticeLevel.Warn, "new", now.AddDays(-1));
        check("Notifications: com 30 dias ficam os três", c.Items.Count == 3 && c.KeepDays == 30, c.Items.Count.ToString());
        var changed = 0;
        c.Changed += () => changed++;
        c.KeepDays = 7;
        check("Notifications: passar a 7 dias tira já os mais velhos (e redesenha o sino)", c.Items.Select(n => n.Text).SequenceEqual(new[] { "new" }) && changed == 1 && c.KeepDays == 7, "");
        c.KeepDays = 99;
        check("Notifications: um número fora da lista fica nos 14", c.KeepDays == 14, c.KeepDays.ToString());
        check("Notifications: o número de dias passa para o centro de avisos quando a janela o faz", Read("src", "Views", "MainWindow.Extras.cs").Contains("_s?.NoticeKeepDays ?? NoticeCenter.KeepDaysDefault"), "");
    }

    // ------------------------------------------------------------ Avisos resolvidos

    static void Resolvidos(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 5, 14, 0, 0);
        var c = new NoticeCenter(null);
        var drop = c.Add(NoticeArea.Connection, NoticeLevel.Warn, "The phone connection dropped.", now, kind: NoticeKind.Protection);
        var other = c.Add(NoticeArea.Connection, NoticeLevel.Warn, "Couldn't copy.", now);
        check("Resolvidos: o aviso da queda guarda o tipo; o resto não tem", drop.Kind == NoticeKind.Protection && other.Kind == null && c.Unread == 2, "");
        var n = c.Resolve(NoticeKind.Protection, now.AddMinutes(3));
        check("Resolvidos: a proteção de volta resolve só os da proteção, que ficam lidos e na lista", n == 1 && drop.Resolved == now.AddMinutes(3) && drop.Read
            && other.Resolved == null && !other.Read && c.Items.Count == 2, "");
        check("Resolvidos: resolver outra vez não mexe em nada", c.Resolve(NoticeKind.Protection, now.AddMinutes(5)) == 0 && drop.Resolved == now.AddMinutes(3), "");
        check("Resolvidos: sem tipo não resolve nada", c.Resolve(null) == 0 && c.Resolve("") == 0, "");
        var again = c.Add(NoticeArea.Connection, NoticeLevel.Warn, "The phone connection dropped.", now.AddMinutes(6), kind: NoticeKind.Protection);
        check("Resolvidos: a mesma queda depois de resolvida é uma linha nova, por ler (não se junta à resolvida)",
            again.Id != drop.Id && again.Resolved == null && !again.Read && drop.Times == 1 && c.Items.Count == 3, "");
        var later = c.Add(NoticeArea.Connection, NoticeLevel.Warn, "Later drop.", now.AddMinutes(30), kind: NoticeKind.Protection);
        c.Resolve(NoticeKind.Protection, now.AddMinutes(10));
        check("Resolvidos: um aviso que vem depois da volta não é resolvido por ela", again.Resolved == now.AddMinutes(10) && later.Resolved == null, "");

        var r = new Notice { Resolved = now.AddMinutes(-2) };
        var y = new Notice { Resolved = now.AddDays(-1) };
        check("Resolvidos: a linha por baixo diz Resolved e quando", NoticeCenter.ResolvedText(r, now) == "Resolved · 13:58"
            && NoticeCenter.ResolvedText(y, now) == "Resolved · yesterday 14:00" && NoticeCenter.ResolvedText(new Notice(), now) == null, NoticeCenter.ResolvedText(r, now));

        check("Resolvidos: só quando a proteção volta de verdade (não numa troca de IP nem em No phone mode)",
            MainWindow.ResolvesProtection(false, true, false, false) && !MainWindow.ResolvesProtection(true, true, false, false)
            && !MainWindow.ResolvesProtection(false, false, false, false) && !MainWindow.ResolvesProtection(false, true, true, false)
            && !MainWindow.ResolvesProtection(false, true, false, true), "");
        var prot = Read("src", "Views", "MainWindow.Protection.cs");
        check("Resolvidos: a queda e a proteção sem telemóvel entram com o tipo; a volta resolve-as",
            prot.Contains("ToastKind(NoticeKind.Protection, DropToast(") && prot.Contains("ToastKind(NoticeKind.Protection, DropCounterText(")
            && prot.Contains("ToastKind(NoticeKind.Protection, Loc.F(\"Protection is on, but the phone isn't connected yet")
            && prot.Contains("Notices.Resolve(NoticeKind.Protection)"), "");
        check("Resolvidos: a lista mostra a linha Resolved em verde por baixo", Read("src", "Views", "MainWindow.Notices.cs").Contains("NoticeCenter.ResolvedText(n, now) is string resolved"), "");

        // Guardado e lido outra vez
        var tmp = Path.Combine(Path.GetTempPath(), "srt-sino3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var file = Path.Combine(tmp, NoticeCenter.FileName);
            // Com a hora de hoje: o centro lido outra vez tira os avisos com mais de 14 dias, e uma data fixa deixava de passar com o tempo
            var hoje = AppClock.Now;
            hoje = hoje.AddTicks(-(hoje.Ticks % TimeSpan.TicksPerSecond));
            var s = new NoticeCenter(file);
            s.Add(NoticeArea.Connection, NoticeLevel.Warn, "Dropped.", hoje, kind: NoticeKind.Protection, account: A);
            s.Resolve(NoticeKind.Protection, hoje.AddMinutes(1));
            var back = new NoticeCenter(file).Items.Single();
            check("Resolvidos: o tipo, a hora da resolução e a conta ficam no notices.json", back.Kind == NoticeKind.Protection && back.Resolved == hoje.AddMinutes(1) && back.Account == A, "");
            File.WriteAllText(file, File.ReadAllText(file).Replace(A, "not-an-id"));
            check("Resolvidos: uma conta que não é um SteamID64 num ficheiro mexido não abre nada", new NoticeCenter(file).Items.Single().Account == null, "");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // ------------------------------------------------------------ Um aviso de uma conta abre as Accounts nela

    static void Conta(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 5, 14, 0, 0);
        var c = new NoticeCenter(null);
        var one = c.Add(NoticeArea.Drops, NoticeLevel.Info, "Reminder.", now, account: A);
        var bad = c.Add(NoticeArea.Drops, NoticeLevel.Info, "Reminder 2.", now, account: "123");
        check("Conta: o aviso guarda a conta só se for um SteamID64", one.Account == A && bad.Account == null, "");
        var same = c.Add(NoticeArea.Drops, NoticeLevel.Info, "Reminder.", now.AddMinutes(1), account: B);
        check("Conta: o mesmo texto de outra conta não se junta", same.Id != one.Id && one.Times == 1, "");
        var list = new[] { A, B };
        check("Conta: abrir um aviso de uma conta procura-a nas Accounts pelo SteamID",
            MainWindow.NoticeAccountSearch("Accounts", A, list) == A, "");
        check("Conta: noutra página, sem conta ou com uma conta que já não está na lista, abre a página como estava",
            MainWindow.NoticeAccountSearch("Servers", A, list) == null && MainWindow.NoticeAccountSearch("Accounts", null, list) == null
            && MainWindow.NoticeAccountSearch("Accounts", C, list) == null && MainWindow.NoticeAccountSearch("Accounts", "x", list.Append("x")) == null, "");
        var ex = Read("src", "Views", "MainWindow.Extras.cs");
        check("Conta: o lembrete dos drops com uma só conta leva essa conta", ex.Contains("_noticeAccount = due.Count == 1 ? due[0] : null;")
            && ex.Contains("finally { _noticeArea = null; _noticeAccount = null; }"), "");
    }

    // ------------------------------------------------------------ Cópias automáticas

    static void CopiasAutomaticas(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 5, 14, 32, 0);
        check("Automáticas: desligada por defeito, e a hora da última não vai numa cópia", !new Settings().AutoBackup && SettingsBackup.SettingsLeftOut.Contains("LastAutoBackupAt"), "");
        check("Automáticas: só com o interruptor; sem nenhuma ou passada uma semana; não antes",
            !SettingsBackup.AutoDue(false, null, now) && SettingsBackup.AutoDue(true, null, now) && SettingsBackup.AutoDue(true, now.AddDays(-7), now)
            && !SettingsBackup.AutoDue(true, now.AddDays(-6.9), now), "");
        check("Automáticas: um relógio que andou para trás não as pára", SettingsBackup.AutoDue(true, now.AddDays(3), now), "");
        check("Automáticas: o nome do ficheiro leva a hora", SettingsBackup.AutoName(now) == "Pickroute-auto-2026-12-05_1432.zip", "");
        check("Automáticas: a linha do interruptor diz quando, quantas e a última (a pasta fica na dica)",
            MainWindow.AutoBackupLine(false, null, now) == "Saves a backup every week. Keeps the latest 5 automatic backups."
            && MainWindow.AutoBackupLine(true, now.AddHours(-2), now) == "Saves a backup every week. Keeps the latest 5 automatic backups. Last backup: today 12:32"
            && MainWindow.AutoBackupLine(false, now.AddHours(-2), now) == "Saves a backup every week. Keeps the latest 5 automatic backups.", MainWindow.AutoBackupLine(true, now.AddHours(-2), now));

        var tmp = Path.Combine(Path.GetTempPath(), "srt-sino3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            File.WriteAllText(Path.Combine(tmp, "settings.json"), "{\"Mode\":\"servers\"}");
            File.WriteAllText(Path.Combine(tmp, "servers.json"), "[{\"Ip\":\"198.51.100.20\",\"Port\":27015}]");
            var dir = Path.Combine(tmp, SettingsBackup.AutoFolder);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mine.zip"), "not ours");
            File.WriteAllText(Path.Combine(dir, "Pickroute-backup-2026-01-01_1000.zip"), "a backup made by hand");
            string last = null;
            for (var i = 0; i < 7; i++) last = SettingsBackup.AutoBackup(tmp, now.AddDays(7 * i));
            var autos = Directory.GetFiles(dir, "Pickroute-auto-*.zip").Select(Path.GetFileName).OrderBy(f => f).ToList();
            check("Automáticas: ficam só as 5 mais novas", autos.Count == SettingsBackup.AutoKeep && autos[0] == SettingsBackup.AutoName(now.AddDays(14))
                && autos[^1] == SettingsBackup.AutoName(now.AddDays(42)), string.Join(", ", autos));
            check("Automáticas: o que não é uma cópia automática nunca sai da pasta", File.Exists(Path.Combine(dir, "mine.zip")) && File.Exists(Path.Combine(dir, "Pickroute-backup-2026-01-01_1000.zip")), "");
            check("Automáticas: cada uma é uma cópia que passa nas verificações", SettingsBackup.Inspect(last).Ok, string.Join(" | ", SettingsBackup.Inspect(last).Problems));
            check("Automáticas: limpar com menos para guardar não mexe em mais nada", SettingsBackup.AutoPrune(dir, 2).Count == 3 && Directory.GetFiles(dir).Length == 4, "");
            check("Automáticas: uma pasta que não existe não dá erro", SettingsBackup.AutoPrune(Path.Combine(tmp, "nada"), 5).Count == 0, "");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        var xaml = Read("src", "MainWindow.xaml");
        var bk = xaml[xaml.IndexOf("Header=\"Backup and restore\">", StringComparison.Ordinal)..xaml.IndexOf("Header=\"Remove Pickroute\"", StringComparison.Ordinal)];
        check("Automáticas: o interruptor está no Backup and restore, depois do Settings backup e antes do Undo last restore",
            bk.IndexOf("Text=\"Settings backup\"", StringComparison.Ordinal) < bk.IndexOf("x:Name=\"AutoBackupBox\"", StringComparison.Ordinal)
            && bk.IndexOf("x:Name=\"AutoBackupBox\"", StringComparison.Ordinal) < bk.IndexOf("x:Name=\"UndoRestoreRow\"", StringComparison.Ordinal)
            && bk.Contains("Click=\"AutoBackup_Click\"") && bk.Contains("x:Name=\"AutoBackupText\""), "");
        var code = Read("src", "Views", "MainWindow.Backup.cs");
        check("Automáticas: nunca na demo, numa cópia que não escreve, nem durante uma cópia ou um restauro; fora do fio da janela",
            code.Contains("if (_demo || Paths.ReadOnly || _backingUp || _autoBackupRunning || !SettingsBackup.AutoDue(") && code.Contains("Task.Run(() => SettingsBackup.AutoBackup(data, now))")
            && Read("src", "Views", "MainWindow.Extras.cs").Contains("WatchAutoBackup(DateTime.Now);"), "");
        check("Automáticas: uma falha espera uma hora e fica uma vez no Log", code.Contains("_autoBackupRetry = now.AddHours(1);") && code.Contains("Log.WarnOnce(\"auto-backup\""), "");
    }

    // ------------------------------------------------------------ Somas de verificação no manifesto

    static byte[] Rezip(byte[] zip, Func<string, byte[], byte[]> change, params (string Name, byte[] Data)[] add)
    {
        var entries = new List<(string, byte[])>();
        using (var z = new ZipArchive(new MemoryStream(zip)))
            foreach (var e in z.Entries)
            {
                using var s = e.Open();
                using var m = new MemoryStream();
                s.CopyTo(m);
                if (change(e.FullName, m.ToArray()) is byte[] b) entries.Add((e.FullName, b));
            }
        entries.AddRange(add);
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (n, d) in entries) { using var s = z.CreateEntry(n).Open(); s.Write(d); }
        return ms.ToArray();
    }

    static void Somas(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-sino3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            File.WriteAllText(Path.Combine(tmp, "settings.json"), "{\"Mode\":\"servers\"}");
            File.WriteAllText(Path.Combine(tmp, "servers.json"), "[{\"Ip\":\"198.51.100.20\",\"Port\":27015}]");
            var zip = SettingsBackup.Build(tmp, U(2026, 12, 5, 12), out _);
            JsonObject manifest;
            using (var z = new ZipArchive(new MemoryStream(zip)))
            using (var r = new StreamReader(z.GetEntry(SettingsBackup.Manifest)!.Open())) manifest = JsonNode.Parse(r.ReadToEnd())!.AsObject();
            var sums = manifest["Sums"] as JsonObject;
            check("Somas: o manifesto tem a data, a versão, o formato e a SHA-256 de cada ficheiro (não a dele)",
                manifest["Created"] != null && manifest["App"] != null && (int)manifest["Format"]! == SettingsBackup.Format
                && sums != null && sums.Count == 2 && sums.ContainsKey("settings.json") && sums.ContainsKey("servers.json") && !sums.ContainsKey(SettingsBackup.Manifest)
                && Regex.IsMatch((string)sums["settings.json"]!, "^[0-9a-f]{64}$"), manifest.ToJsonString());
            byte[] servers;
            using (var z = new ZipArchive(new MemoryStream(zip)))
            using (var s = z.GetEntry("servers.json")!.Open())
            using (var m = new MemoryStream()) { s.CopyTo(m); servers = m.ToArray(); }
            check("Somas: a SHA-256 é a do ficheiro", (string)sums!["servers.json"]! == SettingsBackup.Sha256(servers)
                && SettingsBackup.Sha256(Encoding.UTF8.GetBytes("abc")) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "");
            check("Somas: a cópia feita passa", SettingsBackup.Inspect(new MemoryStream(zip)).Ok, string.Join(" | ", SettingsBackup.Inspect(new MemoryStream(zip)).Problems));

            var changed = Rezip(zip, (n, d) => n == "servers.json" ? Encoding.UTF8.GetBytes("[{\"Ip\":\"198.51.100.99\",\"Port\":27015}]") : d);
            var p1 = SettingsBackup.Inspect(new MemoryStream(changed));
            check("Somas: um ficheiro mudado depois da cópia é recusado, com o nome", !p1.Ok && p1.Problems.Single().Contains("servers.json") && p1.Problems.Single().Contains("checksum"), string.Join(" | ", p1.Problems));
            var gone = Rezip(zip, (n, d) => n == "servers.json" ? null : d);
            var p2 = SettingsBackup.Inspect(new MemoryStream(gone));
            check("Somas: um ficheiro que falta é recusado", !p2.Ok && p2.Problems.Single() == "servers.json is missing from the backup.", string.Join(" | ", p2.Problems));
            var extra = Rezip(zip, (n, d) => d, ("flags.json", Encoding.UTF8.GetBytes("[]")));
            var p3 = SettingsBackup.Inspect(new MemoryStream(extra));
            check("Somas: um ficheiro acrescentado depois é recusado", !p3.Ok && p3.Problems.Single().Contains("flags.json") && p3.Problems.Single().Contains("no checksum"), string.Join(" | ", p3.Problems));
            var broken = Rezip(zip, (n, d) =>
            {
                if (n != SettingsBackup.Manifest) return d;
                var m = JsonNode.Parse(d)!.AsObject();
                m["Sums"] = "not a list";
                return Encoding.UTF8.GetBytes(m.ToJsonString());
            });
            var p4 = SettingsBackup.Inspect(new MemoryStream(broken));
            check("Somas: uma lista de somas estragada é recusada", !p4.Ok, string.Join(" | ", p4.Problems));
            var old = Rezip(zip, (n, d) =>
            {
                if (n != SettingsBackup.Manifest) return d;
                var m = JsonNode.Parse(d)!.AsObject();
                m.Remove("Sums");
                return Encoding.UTF8.GetBytes(m.ToJsonString());
            });
            check("Somas: uma cópia de antes (sem somas) lê-se como antes", SettingsBackup.Inspect(new MemoryStream(old)).Ok, string.Join(" | ", SettingsBackup.Inspect(new MemoryStream(old)).Problems));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // ------------------------------------------------------------ Drops: filtro, marcar de uma vez, histórico

    static void Drops(Action<string, bool, string> check)
    {
        var t = U(2026, 12, 5, 12);   // sábado: a semana começou na quarta 2 dez. 01:00 UTC
        var week = U(2026, 12, 2, 1);
        var d = new WeeklyDrops();
        d.MarkClaimed(A, t);
        check("Histórico: marcar guarda a semana", d.WeeksMarked(A).SequenceEqual(new[] { week }), string.Join(",", d.WeeksMarked(A)));
        d.MarkClaimed(A, t.AddHours(1));
        check("Histórico: marcar outra vez na mesma semana não a repete", d.WeeksMarked(A).Count == 1, "");
        d.MarkClaimed(A, t, false);
        check("Histórico: desmarcar tira a semana", d.WeeksMarked(A).Count == 0 && !d.Claimed(A, t), "");
        d.MarkClaimed(A, t.AddDays(-7));
        d.MarkClaimed(A, t);
        check("Histórico: semanas diferentes ficam, a mais nova primeiro", d.WeeksMarked(A).SequenceEqual(new[] { week, week.AddDays(-7) }), "");
        for (var i = 0; i < 40; i++) d.MarkClaimed(B, t.AddDays(-7 * i));
        check("Histórico: no máximo meio ano por conta", d.WeeksMarked(B).Count == WeeklyDrops.HistoryWeeks, d.WeeksMarked(B).Count.ToString());

        var e = new WeeklyDrops();
        var before = e.MarkAll(new[] { A, B, C, A }, t, true);
        check("Lote: marcar as mostradas marca cada uma uma vez e guarda como estavam", before.Count == 3 && new[] { A, B, C }.All(id => e.Claimed(id, t)) && before.Values.All(v => v == null), "");
        check("Lote: as que já estavam ficam de fora", e.MarkAll(new[] { A, B }, t, true).Count == 0, "");
        var un = e.MarkAll(new[] { A }, t, false);
        check("Lote: desmarcar de uma vez", un.Count == 1 && !e.Claimed(A, t) && e.WeeksMarked(A).Count == 0, "");
        foreach (var (id, was) in un) e.SetClaimedAt(id, was, t);
        check("Lote: o Undo põe a marca e a semana de volta", e.Claimed(A, t) && e.WeeksMarked(A).SequenceEqual(new[] { week }), "");
        var bad = e.MarkAll(new[] { "nope" }, t, true);
        check("Lote: um id que não é de uma conta não entra", bad.Count == 0 && !e.Accounts.ContainsKey("nope"), "");

        check("Filtro: todas, marcadas, não marcadas e com lembrete",
            WeeklyDrops.Passes(DropFilter.All, false, false) && WeeklyDrops.Passes(DropFilter.Marked, true, false) && !WeeklyDrops.Passes(DropFilter.Marked, false, true)
            && WeeklyDrops.Passes(DropFilter.NotMarked, false, false) && !WeeklyDrops.Passes(DropFilter.NotMarked, true, false)
            && WeeklyDrops.Passes(DropFilter.Reminder, false, true) && !WeeklyDrops.Passes(DropFilter.Reminder, true, false), "");
        check("Filtro: o link diz o que mostra", MainWindow.DropFilterText(DropFilter.All) == "Show: all accounts" && MainWindow.DropFilterText(DropFilter.NotMarked) == "Show: not marked"
            && MainWindow.DropFilterText(DropFilter.Marked) == "Show: marked" && MainWindow.DropFilterText(DropFilter.Reminder) == "Show: reminder on", "");
        check("Lote: o toast diz quantas", MainWindow.MarkedShownText(3, true) == "Weekly drop marked as claimed on 3 accounts." && MainWindow.MarkedShownText(2, false) == "Weekly drop unmarked on 2 accounts.", "");

        var h = new WeeklyDrops();
        h.MarkClaimed(A, t);
        h.MarkClaimed(B, t);
        h.MarkClaimed(A, t.AddDays(-14));
        var hist = h.History(new[] { A, B, C }, t, 3);
        check("Histórico: as últimas semanas, esta primeiro, com quem foi marcado",
            hist.Count == 3 && hist[0].Week == week && hist[0].Marked.SequenceEqual(new[] { A, B }) && hist[1].Marked.Count == 0 && hist[2].Marked.SequenceEqual(new[] { A }), "");
        // Uma marca na hora antes do reinício provável (quarta 00:30 UTC): o resumo e o histórico dizem o mesmo, antes e depois da 01:00
        var m = new WeeklyDrops();
        var margem = U(2026, 12, 9, 0).AddMinutes(30);
        var novaSemana = U(2026, 12, 9, 1);
        m.MarkClaimed(A, margem);
        bool concordam(DateTime at) => m.History(new[] { A }, at, 2)[0].Marked.Contains(A) == m.Claimed(A, at);
        check("Histórico: na hora de margem o resumo e esta semana do histórico concordam",
            concordam(margem.AddMinutes(10)) && concordam(novaSemana.AddMinutes(5)) && m.Claimed(A, novaSemana.AddMinutes(5)), "");
        var depois = m.History(new[] { A }, novaSemana.AddMinutes(5), 2);
        check("Histórico: a marca da hora de margem fica na semana nova, não na anterior",
            depois[0].Week == novaSemana && depois[0].Marked.Contains(A) && depois[1].Marked.Count == 0 && m.WeeksMarked(A).SequenceEqual(new[] { novaSemana }),
            string.Join(",", m.WeeksMarked(A)));
        m.MarkClaimed(A, novaSemana.AddMinutes(5), false);
        check("Histórico: desmarcar depois do reinício tira a marca da hora de margem", !m.Claimed(A, novaSemana.AddMinutes(5)) && m.WeeksMarked(A).Count == 0, "");
        m.SetClaimedAt(A, margem, novaSemana.AddMinutes(6));
        check("Histórico: o Undo põe-na de volta na semana nova", m.Claimed(A, novaSemana.AddMinutes(6)) && m.WeeksMarked(A).SequenceEqual(new[] { novaSemana }), "");

        check("Histórico: a linha diz a semana, quantas de quantas e os nomes",
            WeeklyDrops.HistoryLine(week, new[] { "Ana", "Rui" }, 3, true) == "This week: 2 of 3 marked (Ana, Rui)"
            && WeeklyDrops.HistoryLine(week.AddDays(-7), Array.Empty<string>(), 3, false).EndsWith(": 0 of 3 marked", StringComparison.Ordinal)
            && WeeklyDrops.HistoryLine(week.AddDays(-7), Array.Empty<string>(), 3, false).StartsWith("Week of ", StringComparison.Ordinal), WeeklyDrops.HistoryLine(week.AddDays(-7), Array.Empty<string>(), 3, false));

        // Um drops.json de antes do histórico: a última marca começa-o
        var tmp = Path.Combine(Path.GetTempPath(), "srt-sino3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var f = Path.Combine(tmp, WeeklyDrops.FileName);
            File.WriteAllText(f, "{\"Accounts\":{\"" + A + "\":{\"ClaimedAt\":\"2026-12-02T00:30:00Z\"},\"" + B + "\":{\"Remind\":true}}}");
            var l = WeeklyDrops.Load(f);
            check("Histórico: um drops.json antigo começa o histórico pela última marca (na hora antes do reinício conta para a semana nova)",
                l.WeeksMarked(A).SequenceEqual(new[] { week }) && l.WeeksMarked(B).Count == 0, string.Join(",", l.WeeksMarked(A)));
            l.Save(f);
            check("Histórico: guarda-se e lê-se", WeeklyDrops.Load(f).WeeksMarked(A).SequenceEqual(new[] { week }), "");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        var xaml = Read("src", "MainWindow.xaml");
        check("Drops: o link fica logo a seguir à linha dos drops e some com ela",
            Regex.IsMatch(xaml, "x:Name=\"AccDrops\"[^>]*ToolTip=\"Valve doesn't publish") && xaml.IndexOf("x:Name=\"AccDrops\"", StringComparison.Ordinal) < xaml.IndexOf("x:Name=\"AccDropsMore\"", StringComparison.Ordinal)
            && xaml.Contains("x:Name=\"AccDropsMore\" FontSize=\"12\" Margin=\"10,0,0,0\" Visibility=\"{Binding Visibility, ElementName=AccDrops}\"")
            && xaml.Contains("Click=\"AccDropsMenu_Click\""), "");
        var dr = Read("src", "Views", "MainWindow.Drops.cs");
        check("Drops: o menu tem SHOW com o filtro, ACTIONS com marcar e desmarcar as mostradas (com Undo) e o histórico",
            dr.Contains("m.Items.Add(Title(\"Show\"));") && dr.Contains("m.Items.Add(Title(\"Actions\"));")
            && dr.IndexOf("Title(\"Show\")", StringComparison.Ordinal) < dr.IndexOf("Title(\"Actions\")", StringComparison.Ordinal)
            && dr.Contains("Loc.F(\"Mark shown as claimed ({0})\", toMark)") && dr.Contains("Loc.F(\"Unmark shown ({0})\", toUnmark)")
            && dr.Contains("toMark > 0") && dr.Contains("toUnmark > 0")
            && dr.Contains("\"Drop history…\"") && dr.Contains("Toast(MarkedShownText(before.Count, claimed), Tone.Info, \"Undo\""), "");
        check("Drops: as ações dizem quantas contas mudam (as por marcar e as marcadas)",
            MainWindow.MarkShownCounts(new[] { true, false, false }) == (2, 1) && MainWindow.MarkShownCounts(Array.Empty<bool>()) == (0, 0), "");
        check("Drops: o filtro entra na lista das Accounts e não filtra com os drops escondidos",
            Read("src", "Views", "MainWindow.Accounts.cs").Contains("list = DropFiltered(list);") && dr.Contains("if (_dropFilter == DropFilter.All || _s?.DropsShown == false"), "");
        check("Drops: o histórico diz que uma marca não prova o drop", dr.Contains("so a mark is not proof the drop was received."), "");

        // Marcar uma conta só, o seu Undo e o lembrete voltam a aplicar o filtro, como marcar as mostradas
        string corpo(string src, string sig)
        {
            var i = src.IndexOf(sig, StringComparison.Ordinal);
            if (i < 0) return "";
            var next = src.IndexOf("\n    void ", i + sig.Length, StringComparison.Ordinal);
            return next < 0 ? src[i..] : src[i..next];
        }
        var refresh = corpo(dr, "void DropsChanged(DateTime utc)");
        check("Drops: uma mudança volta a aplicar o filtro quando ele não mostra todas",
            refresh.Contains("ShowDrops(utc);") && refresh.Contains("if (_dropFilter != DropFilter.All) ApplyAccountFilter();"), refresh);
        var um = corpo(dr, "void AccDrop_Click(");
        var lembrete = corpo(dr, "void AccDropRemind_Click(");
        var lote = corpo(dr, "void MarkShownDrops(");
        check("Drops: marcar uma conta só e o seu Undo refazem a lista filtrada",
            System.Text.RegularExpressions.Regex.Matches(um, @"DropsChanged\(").Count == 2 && !um.Contains("ShowDrops("), um);
        check("Drops: mudar o lembrete refaz a lista filtrada (Reminder on)", lembrete.Contains("DropsChanged(AppClock.UtcNow);") && !lembrete.Contains("ShowDrops("), lembrete);
        check("Drops: marcar as mostradas e o seu Undo usam a mesma mudança", System.Text.RegularExpressions.Regex.Matches(lote, @"DropsChanged\(").Count == 2, lote);

        // As horas desta semana: uma conta pública sem marca nem lembrete começa a contar na primeira leitura
        var h0 = new WeeklyDrops();
        var sab = U(2026, 12, 5, 12);
        check("Drops: a primeira leitura de uma conta nunca marcada guarda o início da semana (há que gravar)",
            h0.NoteAllHours(new (string, double?)[] { (A, 100.0), (B, null) }, sab) && h0.Accounts.ContainsKey(A) && !h0.Accounts.ContainsKey(B), "");
        check("Drops: a mesma leitura outra vez não pede para gravar", !h0.NoteAllHours(new (string, double?)[] { (A, 101.5) }, sab.AddHours(2)), "");
        check("Drops: as horas desde o reinício aparecem na leitura seguinte", h0.HoursSince(A, 101.5, sab.AddHours(2)) == 1.5, "");
        check("Drops: a semana nova recomeça e pede para gravar", h0.NoteAllHours(new (string, double?)[] { (A, 110.0) }, sab.AddDays(7)), "");
        var extras = Read("src", "Views", "MainWindow.Extras.cs");
        var watch = corpo(extras, "void WatchDrops(DateTime now)");
        check("Drops: o relógio lê as horas de todas as contas, não só das que já estão nos drops",
            watch.Contains("d.NoteAllHours(_accounts.Select(a => (a.SteamId, a.Meta.Profile?.Cs2Hours)), now)") && !watch.Contains("d.Accounts.ContainsKey"), watch);
    }
}
