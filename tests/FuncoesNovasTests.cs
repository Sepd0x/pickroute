using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Os extras da 1.2 antes das páginas (src/Models.Extras.cs): drops semanais (Core/WeeklyDrops.cs), cópia e restauro (Core/SettingsBackup.cs),
// Discord Rich Presence (Core/DiscordPresence.cs) e o centro de avisos (Core/Notices.cs), com o interruptor escondido e as ligações
// na janela (Views/MainWindow.Extras.cs). Pastas temporárias com uma SRT_Dados inventada; o Discord é um pipe falso do próprio teste.
static class FuncoesNovasTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static DateTime U(int y, int mo, int d, int h, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    const string A = "76561198000000021", B = "76561198000000022", C = "76561198000000023";

    public static void Run(Action<string, bool, string> check)
    {
        Interruptor(check);
        Drops(check);
        Avisos(check);
        var tmp = Path.Combine(Path.GetTempPath(), "srt-extras-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Copia(check, tmp);
            Rejeitadas(check);
            AvisosNoDisco(check, tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        Discord(check).GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------ Interruptor

    static void Interruptor(Action<string, bool, string> check)
    {
        var s = new Settings();
        check("Extras: tudo desligado de origem (Discord, estado da proteção no Discord, lembrete dos drops)",
            !s.DiscordPresence && !s.DiscordShowProtection && !s.DropReminders, "");
        var json = JsonSerializer.Serialize(s);
        check("Extras: o interruptor escondido ExtrasPreview saiu (as páginas existem) e um settings.json antigo com ele ainda se lê",
            !json.Contains("ExtrasPreview") && !json.Contains("ExtrasOn") && typeof(Settings).GetProperty("ExtrasPreview") == null
            && Store.TryParse<Settings>("{\"ExtrasPreview\":true,\"DropReminders\":true}", out var old) && old.DropReminders, "");
        var model = Read("src", "Models.Extras.cs");
        check("Extras: nada de #if DEBUG a ligar os extras (correm na build publicada como no Debug)", !model.Contains("#if DEBUG") && !model.Contains("ExtrasOn"), "");
        var ext = Read("src", "Views", "MainWindow.Extras.cs");
        check("Extras: avisos e drops correm sempre; a demo guarda-os só em memória e não corre os drops no tick",
            !ext.Contains("ExtrasRun") && ext.Contains("new NoticeCenter(_demo || Paths.ReadOnly ? null : Paths.File(NoticeCenter.FileName), ")
            && ext.Contains("_demo ? new WeeklyDrops() : WeeklyDrops.Load(") && ext.Contains("if (_demo) return;\n        WatchDrops(now);"), "");
        check("Extras: o Discord tem a sua página e corre fora dos extras, nunca na demo", ext.Contains("if (_demo) StopDiscord(); else WatchDiscord(now);"), "");
        check("Extras: cada aviso (Toast) entra no centro de avisos", Read("src", "Views", "MainWindow.Feedback.cs").Contains("NoteNotice(text, tone.ToString());"), "");
        check("Extras: o tick corre os extras e o fecho fecha o Discord", Read("src", "MainWindow.xaml.cs").Contains("WatchExtras();")
            && Read("src", "Views", "MainWindow.Window.cs").Contains("StopDiscord();"), "");
        check("Extras: o Discord só liga com DiscordPresence e um ID de aplicação válido (o da Pickroute ou o da pessoa)",
            ext.Contains("var id = DiscordText.AppIdFor(look);") && ext.Contains("if (!DiscordSends(_s.DiscordPresence, _s.Parts) || !DiscordPresence.IsId(id)) { StopDiscord(); return; }"), "");
    }

    // ------------------------------------------------------------ Drops semanais

    static void Drops(Action<string, bool, string> check)
    {
        // Sexta 4 dez. 2026: o último reinício provável foi quarta 2 dez. às 01:00 UTC, o próximo é a 9
        var fri = U(2026, 12, 4, 12);
        check("Drops: o último reinício é a quarta às 01:00 UTC", DropReset.Last(fri) == U(2026, 12, 2, 1), DropReset.Last(fri).ToString("u"));
        check("Drops: o próximo é sete dias depois", DropReset.Next(fri) == U(2026, 12, 9, 1), DropReset.Next(fri).ToString("u"));
        check("Drops: quarta às 00:59 ainda é a semana anterior", DropReset.Last(U(2026, 12, 9, 0, 59)) == U(2026, 12, 2, 1), "");
        check("Drops: quarta às 01:00 já é a semana nova", DropReset.Last(U(2026, 12, 9, 1)) == U(2026, 12, 9, 1), "");
        check("Drops: terça à noite conta para a semana que acaba na quarta", DropReset.Last(U(2026, 12, 8, 23)) == U(2026, 12, 2, 1), "");
        check("Drops: falta 4 d 13 h na sexta ao meio-dia", DropReset.Left(fri) == TimeSpan.FromHours(4 * 24 + 13), DropReset.Left(fri).ToString());
        var local = DateTime.SpecifyKind(fri, DateTimeKind.Utc).ToLocalTime();
        check("Drops: uma hora local dá o mesmo reinício", DropReset.Last(local) == U(2026, 12, 2, 1), "");
        check("Drops: certo depois das 02:00 UTC, nunca antes das 00:00", DropReset.SureAfter(U(2026, 12, 9, 1)) == U(2026, 12, 9, 2) && DropReset.Earliest(U(2026, 12, 9, 1)) == U(2026, 12, 9, 0), "");
        check("Drops: 'por agora' na hora de cada lado do reinício", DropReset.Near(U(2026, 12, 9, 0, 30)) && DropReset.Near(U(2026, 12, 9, 1, 30))
            && !DropReset.Near(U(2026, 12, 9, 2, 30)) && !DropReset.Near(U(2026, 12, 8, 23, 30)), "");
        check("Drops: o contador diz 'cerca de'", DropReset.CountdownText(fri).Contains("about") || Loc.Lang != "en", DropReset.CountdownText(fri));

        check("Drops: marcado na quinta conta na segunda", DropReset.StillCounts(U(2026, 12, 3, 20), U(2026, 12, 7, 20)), "");
        check("Drops: marcado na terça à noite já não conta depois do reinício provável", !DropReset.StillCounts(U(2026, 12, 8, 20), U(2026, 12, 9, 1, 5)), "");
        check("Drops: marcado na hora antes do reinício conta para a semana nova", DropReset.StillCounts(U(2026, 12, 9, 0, 30), U(2026, 12, 9, 5)), "");
        check("Drops: uma marca no futuro não conta", !DropReset.StillCounts(U(2026, 12, 9, 10), U(2026, 12, 9, 5)), "");

        var d = new WeeklyDrops();
        check("Drops: um ID que não é conta não se marca", !d.MarkClaimed("123", fri) && !d.SetRemind("abc", true) && d.Accounts.Count == 0, "");
        d.SetRemind(A, true); d.SetRemind(B, true); d.SetRemind(C, false);
        d.MarkClaimed(A, U(2026, 12, 3, 18));
        check("Drops: A levou esta semana, B não", d.Claimed(A, fri) && !d.Claimed(B, fri), "");
        var ids = new[] { A, B, C };
        check("Drops: sem o lembrete ligado não há lembrete", d.Due(false, ids, U(2026, 12, 9, 3)).Count == 0, "");
        check("Drops: antes das 02:00 UTC de quarta não lembra", d.Due(true, ids, U(2026, 12, 9, 1, 30)).Count == 0, "");
        var due = d.Due(true, ids, U(2026, 12, 9, 2, 1));
        check("Drops: às 02:01 lembra A e B (C sem lembrete)", due.Count == 2 && due.Contains(A) && due.Contains(B), string.Join(",", due));
        d.Reminded(U(2026, 12, 9, 2, 1));
        check("Drops: uma vez por semana", d.Due(true, ids, U(2026, 12, 10, 12)).Count == 0, "");
        d.MarkClaimed(B, U(2026, 12, 10, 12));
        var next = d.Due(true, ids, U(2026, 12, 16, 3));
        check("Drops: na semana seguinte lembra outra vez (B marcado na anterior não conta)", next.Count == 2, string.Join(",", next));
        d.MarkClaimed(B, U(2026, 12, 16, 4), claimed: false);
        check("Drops: desmarcar tira a marca", !d.Claimed(B, U(2026, 12, 16, 5)), "");

        check("Drops: a primeira leitura das horas da semana guarda o início", d.NoteHours(A, 100.0, U(2026, 12, 9, 3)) == null, "");
        check("Drops: horas desde o reinício", d.NoteHours(A, 102.5, U(2026, 12, 11, 3)) == 2.5, "");
        check("Drops: horas que descem não dizem nada", d.NoteHours(A, 99, U(2026, 12, 11, 4)) == null, "");
        check("Drops: semana nova, início novo", d.NoteHours(A, 110, U(2026, 12, 16, 3)) == null && d.NoteHours(A, 111, U(2026, 12, 16, 9)) == 1, "");
        check("Drops: sem horas (perfil privado) nada muda", d.NoteHours(A, null, U(2026, 12, 16, 9)) == null, "");

        check("Drops: o lembrete diz o nome", WeeklyDrops.ReminderText(new[] { "Main" }).Contains("Main"), "");
        var many = WeeklyDrops.ReminderText(Enumerable.Range(1, 7).Select(i => "Acc" + i).ToList());
        check("Drops: com muitas contas diz quantas e corta a lista", many.Contains("7") && many.Contains("Acc5") && !many.Contains("Acc6") && many.Contains("…"), many);

        var tmp = Path.Combine(Path.GetTempPath(), "srt-drops-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        try
        {
            File.WriteAllText(tmp, "{\"Accounts\":{\"" + A + "\":{\"Remind\":true},\"nope\":{\"Remind\":true},\"" + B + "\":null}}");
            var l = WeeklyDrops.Load(tmp);
            check("Drops: ao ler, chaves que não são contas e linhas vazias saem", l.Accounts.Count == 1 && l.Reminds(A), string.Join(",", l.Accounts.Keys));
            l.MarkClaimed(A, fri);
            l.Save(tmp);
            check("Drops: ida e volta no drops.json", WeeklyDrops.Load(tmp).Claimed(A, fri), "");
        }
        finally { foreach (var f in new[] { tmp, tmp + ".prev", tmp + ".tmp" }) try { File.Delete(f); } catch { } }
    }

    // ------------------------------------------------------------ Centro de avisos

    static void Avisos(Action<string, bool, string> check)
    {
        var t0 = DateTime.Now;
        var c = new NoticeCenter(null);
        var changes = 0;
        c.Changed += () => changes++;
        var a = c.Add(NoticeArea.Connection, NoticeLevel.Warn, "The phone is gone.", t0);
        check("Avisos: um aviso entra por ler", c.Items.Count == 1 && c.Unread == 1 && a.Id == 1 && changes == 1, "");
        c.Add(NoticeArea.Connection, NoticeLevel.Warn, "The phone is gone.", t0.AddMinutes(3));
        check("Avisos: o mesmo aviso em 10 min conta na mesma linha", c.Items.Count == 1 && c.Items[0].Times == 2, "");
        c.MarkRead(a.Id);
        check("Avisos: marcar como lido", c.Unread == 0 && c.Items[0].Read, "");
        c.Add(NoticeArea.Connection, NoticeLevel.Warn, "The phone is gone.", t0.AddMinutes(5));
        check("Avisos: repetido depois de lido volta a estar por ler", c.Unread == 1 && c.Items[0].Times == 3, "");
        c.Add(NoticeArea.Connection, NoticeLevel.Warn, "The phone is gone.", t0.AddMinutes(30));
        check("Avisos: passados 10 min é uma linha nova", c.Items.Count == 2, "");
        c.Add(NoticeArea.Accounts, NoticeLevel.Ok, "Logged in.", t0.AddMinutes(31));
        check("Avisos: o mais novo primeiro", c.Items[0].Area == NoticeArea.Accounts && c.Items.Select(n => n.Id).Distinct().Count() == 3, "");
        c.MarkAllRead(NoticeArea.Connection);
        check("Avisos: lidos só os de uma página", c.Unread == 1 && !c.Items[0].Read, "");
        c.MarkAllRead();
        check("Avisos: todos lidos", c.Unread == 0, "");
        check("Avisos: texto vazio não entra", c.Add(NoticeArea.App, NoticeLevel.Info, "  \n ") == null && c.Items.Count == 3, "");
        check("Avisos: uma linha só, sem caracteres de controlo", NoticeCenter.Clean("a\nb\t\tc\u0001") == "a b c", NoticeCenter.Clean("a\nb\t\tc\u0001"));
        // Um nome de outra pessoa (cópia de definições, snapshot) com a marca que inverte o texto: "gpj.exe" aparecia como "exe.jpg"
        var bidi = NoticeCenter.Clean("foto" + (char)0x202E + "gpj.exe" + (char)0x2028 + "x" + (char)0x200B + "y" + (char)0xFEFF);
        check("Avisos: sem marcas bidi nem invisíveis, separadores de linha viram espaço", bidi == "fotogpj.exe xy", bidi);
        var longText = NoticeCenter.Clean(new string('x', 900));
        check("Avisos: texto comprido cortado", longText.Length == NoticeCenter.MaxText && longText.EndsWith("…"), longText.Length.ToString());
        // Acima de U+FFFF: as marcas de etiqueta (U+E0001, U+E0041) são Format mas vêm em dois chars, que um a um parecem Surrogate;
        // meio carácter sozinho sai; um emoji fica e nunca é cortado ao meio
        var tag = char.ConvertFromUtf32(0xE0001) + char.ConvertFromUtf32(0xE0041);
        var acima = NoticeCenter.Clean("a" + tag + "b" + (char)0xD800 + "c" + char.ConvertFromUtf32(0x1F600));
        check("Avisos: marcas acima de U+FFFF e meio carácter saem, o emoji fica", acima == "abc" + char.ConvertFromUtf32(0x1F600), acima);
        var emojis = NoticeCenter.Clean(new string('x', NoticeCenter.MaxText - 2) + string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1F600), 5)));
        check("Avisos: o corte nunca parte um emoji", emojis.EndsWith("…") && emojis.Count(char.IsHighSurrogate) == emojis.Count(char.IsLowSurrogate)
            && !char.IsHighSurrogate(emojis[^2]), emojis.Length.ToString());
        check("Texto de fora: Cut nunca deixa meio carácter", PlainText.Cut("ab" + char.ConvertFromUtf32(0x1F600), 3) == "ab" && PlainText.Cut("abc", 5) == "abc" && PlainText.Cut(null, 3) == null, "");
        for (var i = 0; i < 250; i++) c.Add(NoticeArea.App, NoticeLevel.Info, "n" + i, t0.AddHours(1).AddSeconds(i));
        check("Avisos: no máximo 200", c.Items.Count == NoticeCenter.Max && c.Items[0].Text == "n249", "");
        c.Add(NoticeArea.App, NoticeLevel.Info, "later", t0.AddDays(15));
        check("Avisos: mais de 14 dias saem", c.Items.Count == 1, c.Items.Count.ToString());
        c.Clear();
        check("Avisos: limpar", c.Items.Count == 0, "");

        check("Avisos: os tons do Toast", NoticeCenter.LevelOf("Ok") == NoticeLevel.Ok && NoticeCenter.LevelOf("Error") == NoticeLevel.Error
            && NoticeCenter.LevelOf("Info") == NoticeLevel.Info && NoticeCenter.LevelOf("Warn") == NoticeLevel.Warn, "");
        check("Avisos: a página aberta dá a área", NoticeCenter.AreaOf("Connection") == NoticeArea.Connection && NoticeCenter.AreaOf("Profiles") == NoticeArea.Profiles
            && NoticeCenter.AreaOf("Log") == NoticeArea.App && NoticeCenter.AreaOf("Drops") == NoticeArea.App && NoticeCenter.AreaOf(null) == NoticeArea.App, "");
        // Cada página do registo (o que PageNow lê) tem a sua área, menos o Log
        var pages = PageRegistry.All.Select(p => p.Id).Where(id => id != "Log").ToList();
        check("Avisos: cada página que a janela diz tem uma área", pages.Count >= 14 && pages.All(p => NoticeCenter.AreaOf(p) != NoticeArea.App)
            && Read("src", "Views", "MainWindow.Extras.cs").Contains("return PageRegistry.All.FirstOrDefault(p => PageOf(p.Id) is FrameworkElement el && el.Visibility == Visibility.Visible)?.Id ?? \"App\";"),
            string.Join(",", pages.Where(p => NoticeCenter.AreaOf(p) == NoticeArea.App)));
    }

    static void AvisosNoDisco(Action<string, bool, string> check, string tmp)
    {
        var path = Path.Combine(tmp, NoticeCenter.FileName);
        var c = new NoticeCenter(path);
        c.Add(NoticeArea.Regions, NoticeLevel.Error, "Couldn't block the region.");
        c.Add(NoticeArea.Update, NoticeLevel.Info, "A new version is out.");
        c.MarkRead(1);
        var again = new NoticeCenter(path);
        check("Avisos: guardados no notices.json com lidos e por ler", again.Items.Count == 2 && again.Unread == 1 && again.Items[1].Read && again.Items[0].Area == NoticeArea.Update, "");
        File.WriteAllText(path, "[null,{\"Text\":\"\"},{\"Id\":5,\"Text\":\"ok\",\"At\":\"" + DateTime.Now.ToString("o") + "\"}]");
        check("Avisos: linhas vazias no ficheiro saem", new NoticeCenter(path).Items.Count == 1, "");
        check("Avisos: nunca no relatório de bug", !Read("src", "Core", "Report.cs").Contains("notices"), "");
    }

    // ------------------------------------------------------------ Cópia e restauro

    const string Xh = "CSGO-Cn37R-YE7vo-pLCAL-aURmZ-z6zkG";
    const string KeysCfg = "\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"w\"\t\t\"+forward\"\n\t}\n}\n";
    static readonly byte[] Jpg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 0xFF, 0xD9 };

    static void Write(string dir, string rel, string text)
    {
        var p = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static string Data(string tmp, string name, string key, string homeIp)
    {
        var d = Path.Combine(tmp, name);
        Directory.CreateDirectory(d);
        Write(d, "settings.json", JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Mode"] = "all", ["SteamApiKeySealed"] = key, ["LastHomeIp"] = homeIp, ["LastServer"] = homeIp + ":27015",
            ["IpHistory"] = new[] { new { Ip = homeIp, Isp = "Some Carrier" } }, ["StatsAccepted"] = true,
            ["RegionPresets"] = new[] { new { Id = Guid.NewGuid(), Name = "Near me " + name, Keep = new[] { "mad" } } },
            ["OpenWithCs2"] = new[] { new { Path = @"D:\Tools\overlay.exe", Enabled = true, AsAdmin = true } },
            ["ProfileAutoTemplateId"] = "t1",
        }));
        return d;
    }

    static void Copia(Action<string, bool, string> check, string tmp)
    {
        var src = Data(tmp, "a", "SEALED-SECRET-ONE", "203.0.113.9");
        Write(src, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"Retakes\"},{\"Ip\":\"198.51.100.21\",\"Port\":27016}]");
        Write(src, "flags.json", "[{\"Name\":\"cheater\",\"Label\":\"wall\",\"SteamId\":\"" + C + "\"}]");
        Write(src, "accounts.json", "{\"" + A + "\":{\"Note\":\"main\",\"Tags\":\"prime\",\"AvatarPath\":\"C:\\\\x\\\\a.jpg\",\"Profile\":{\"Persona\":\"Someone\"}}}");
        Write(src, "drops.json", "{\"Accounts\":{\"" + A + "\":{\"Remind\":true}}}");
        Write(src, "configs/crosshairs.json", "[{\"Name\":\"Main\",\"Code\":\"" + Xh + "\",\"From\":\"main account\"}]");
        Write(src, "configs/snapshots/Aim/snapshot.json", "{\"Name\":\"Aim\",\"From\":\"main account\",\"Parts\":[\"Keys\"]}");
        Write(src, "configs/snapshots/Aim/keys.vcfg", KeysCfg);
        Write(src, "configs/state.json", "{}");
        Write(src, "configs/backups/x/backup.json", "{}");
        Write(src, "profiles/templates.json", "[{\"Id\":\"t1\",\"Title\":\"Team\",\"Name\":\"{name} | T\",\"Avatar\":\"t1-20261201120000.jpg\"}]");
        File.WriteAllBytes(Path.Combine(src, "profiles", "avatars", "t1-20261201120000.jpg").Also(p => Directory.CreateDirectory(Path.GetDirectoryName(p)!)), Jpg);
        // Um token com a forma de um JWT, feito aqui (não é nenhum verdadeiro): três partes base64url, a primeira a começar como um JSON
        var fakeToken = string.Join(".", "ey" + "J" + new string('a', 12), "ey" + "J" + new string('b', 12), new string('c', 16));
        Write(src, "profiles/sessions/" + A + ".json", "{\"token\":\"" + fakeToken + "\"}");
        Write(src, "registo.log", "203.0.113.9 something");
        Write(src, "notices.json", "[]");

        var zipBytes = SettingsBackup.Build(src, U(2026, 12, 4, 12), out var parts);
        var raw = Encoding.UTF8.GetString(zipBytes);
        using var zip = new ZipArchive(new MemoryStream(zipBytes));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        var all = string.Join("\n", zip.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        check("Cópia: tem as definições, servidores, marcas, contas, drops, miras, snapshots e modelos",
            new[] { "settings.json", "servers.json", "flags.json", "accounts.json", "drops.json", "configs/crosshairs.json", "configs/snapshots/1/snapshot.json",
                "configs/snapshots/1/keys.vcfg", "profiles/templates.json", "profiles/avatars/t1-20261201120000.jpg", SettingsBackup.Manifest }.All(names.Contains)
            && parts.Count == 8, string.Join(", ", names));
        check("Cópia: nunca a chave da Steam Web API", !all.Contains("SEALED-SECRET-ONE") && !all.Contains("SteamApiKey"), "");
        check("Cópia: nunca sessões da Steam nem tokens", !names.Any(n => n.Contains("sessions")) && !all.Contains("eyJ"), "");
        check("Cópia: nunca o IP de casa, o histórico nem a operadora", !all.Contains("203.0.113.9") && !all.Contains("Some Carrier") && !all.Contains("IpHistory"), "");
        check("Cópia: nunca o registo, os avisos, o estado da sincronização nem as cópias automáticas das configs",
            !names.Any(n => n.Contains("registo") || n.Contains("notices") || n.Contains("state.json") || n.Contains("backups")), "");
        check("Cópia: a resposta às estatísticas fica neste PC", !all.Contains("StatsAccepted"), "");
        check("Cópia: a conta de onde veio uma mira ou um snapshot fica neste PC", !all.Contains("main account"), "");
        check("Cópia: o caminho da foto e o perfil público das contas ficam de fora", !all.Contains("AvatarPath") && !all.Contains("Someone"), "");

        var plan = SettingsBackup.Inspect(new MemoryStream(zipBytes));
        check("Restauro: a cópia feita passa nas verificações", plan.Ok && plan.Parts.Count == 8, string.Join(" | ", plan.Problems));
        check("Restauro: diz o que vem desligado (programas com o CS2, modelo automático)", plan.ComesBackOff.Count == 2, string.Join(" | ", plan.ComesBackOff));
        check("Restauro: conta o que vai substituir", plan.Parts.Single(p => p.Id == "servers").Count == 2 && plan.Parts.Single(p => p.Id == "snapshots").Count == 1, "");

        // Restaurar noutro PC: a chave e o IP de casa de lá ficam; o resto vem da cópia; o que havia vai para before-restore
        var dst = Data(tmp, "b", "SEALED-SECRET-TWO", "198.51.100.7");
        Write(dst, "servers.json", "[{\"Ip\":\"192.0.2.50\",\"Port\":27015}]");
        Write(dst, "configs/snapshots/Old/snapshot.json", "{\"Name\":\"Old\",\"Parts\":[\"Keys\"]}");
        Write(dst, "configs/snapshots/Old/keys.vcfg", KeysCfg);
        Write(dst, "profiles/sessions/" + B + ".json", "{}");
        var aside = SettingsBackup.Restore(plan, dst, U(2026, 12, 4, 13));
        var s = JsonNode.Parse(File.ReadAllText(Path.Combine(dst, "settings.json")))!.AsObject();
        check("Restauro: a chave deste PC fica", (string)s["SteamApiKeySealed"]! == "SEALED-SECRET-TWO", "");
        check("Restauro: o IP de casa deste PC fica", (string)s["LastHomeIp"]! == "198.51.100.7", "");
        check("Restauro: os presets das regiões vêm da cópia", s["RegionPresets"]!.ToJsonString().Contains("Near me a"), "");
        var ow = s["OpenWithCs2"]!.AsArray()[0]!;
        check("Restauro: programas com o CS2 voltam desligados e nunca como admin", (bool)ow["Enabled"]! == false && (bool)ow["AsAdmin"]! == false, ow.ToJsonString());
        check("Restauro: o modelo automático volta desligado", !s.ContainsKey("ProfileAutoTemplateId"), "");
        check("Restauro: as definições restauradas leem-se", Store.TryParse<Settings>(s.ToJsonString(), out var st) && st.Mode == "all" && st.RegionPresets.Count == 1, "");
        check("Restauro: os servidores vêm da cópia", File.ReadAllText(Path.Combine(dst, "servers.json")).Contains("198.51.100.21"), "");
        check("Restauro: o que havia foi posto de lado, nada apagado", aside != null && File.ReadAllText(Path.Combine(aside, "servers.json")).Contains("192.0.2.50")
            && File.Exists(Path.Combine(aside, "configs", "snapshots", "Old", "keys.vcfg")) && File.ReadAllText(Path.Combine(aside, "settings.json")).Contains("SEALED-SECRET-TWO"), aside ?? "");
        check("Restauro: o snapshot vem com o nome e a config", File.ReadAllText(Path.Combine(dst, "configs", "snapshots", "Aim", "snapshot.json")).Contains("\"Aim\"")
            && File.ReadAllText(Path.Combine(dst, "configs", "snapshots", "Aim", "keys.vcfg")).Contains("+forward"), "");
        check("Restauro: a foto do modelo vem com ele", File.ReadAllBytes(Path.Combine(dst, "profiles", "avatars", "t1-20261201120000.jpg")).SequenceEqual(Jpg), "");
        check("Restauro: as sessões da Steam deste PC não se mexem", File.Exists(Path.Combine(dst, "profiles", "sessions", B + ".json")), "");
        check("Restauro: a biblioteca de miras lê-se", new CrosshairLibrary(Path.Combine(dst, "configs")).Items.Count == 1, "");
        check("Restauro: as contas leem-se sem a foto nem o perfil", Store.Load(Path.Combine(dst, "accounts.json"), () => new Dictionary<string, AccountMeta>())[A] is { Note: "main", AvatarPath: null, Profile: null }, "");

        // Uma cópia sem definições não mexe nas definições
        var only = Zip(("pickroute-backup.json", Manifest()), ("servers.json", "[{\"Ip\":\"198.51.100.30\",\"Port\":1}]"));
        var p2 = SettingsBackup.Inspect(new MemoryStream(only));
        var before = File.ReadAllText(Path.Combine(dst, "settings.json"));
        SettingsBackup.Restore(p2, dst, U(2026, 12, 4, 14));
        check("Restauro: o que a cópia não tem fica como está", p2.Ok && File.ReadAllText(Path.Combine(dst, "settings.json")) == before
            && File.ReadAllText(Path.Combine(dst, "servers.json")).Contains("198.51.100.30"), string.Join(" | ", p2.Problems));
        check("Restauro: uma cópia com problemas não se restaura", Throws(() => SettingsBackup.Restore(SettingsBackup.Inspect(new MemoryStream(new byte[] { 1, 2, 3 })), dst, DateTime.Now)), "");

        // Escrever a cópia para um ficheiro e lê-la por handle
        var file = Path.Combine(tmp, SettingsBackup.SuggestedName(U(2026, 12, 4, 12)));
        SettingsBackup.Export(src, file, U(2026, 12, 4, 12));
        check("Cópia: o nome sugerido e ler do ficheiro", Path.GetFileName(file) == "Pickroute-backup-2026-12-04_1200.zip" && SettingsBackup.Inspect(file).Ok, "");

        // Todas as definições que falam de chave, token, segredo, password, sessão ou IP ficam de fora (as que não são sim/não)
        var risky = new Regex("(Key|Token|Secret|Password|Session|Ip)(?![a-z])");
        var missing = typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() == null && p.PropertyType != typeof(bool))
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name)
            .Where(n => risky.IsMatch(n) && !SettingsBackup.SettingsLeftOut.Contains(n)).ToList();
        check("Cópia: cada definição com chave, token, segredo, password, sessão ou IP no nome fica de fora", missing.Count == 0, string.Join(", ", missing));

        // O nome do hotspot é o par do adaptador (que já ficava de fora) e traz muitas vezes o nome de quem é o telemóvel. Antes ia na
        // cópia, e restaurado noutro PC fazia o Wi-Fi deste recusar o hotspot dele ("não é o hotspot X")
        var hs = Data(tmp, "hs", "SEALED-SECRET-5", "198.51.100.10");
        var hsSet = File.ReadAllText(Path.Combine(hs, "settings.json"));
        Write(hs, "settings.json", hsSet.Insert(hsSet.LastIndexOf('}'), ",\"EgressSsid\":\"Phone of Someone\",\"EgressAdapterId\":\"{ADAPTER-A}\""));
        string hsZip;
        using (var zh = new ZipArchive(new MemoryStream(SettingsBackup.Build(hs, U(2026, 12, 6, 3), out _))))
            hsZip = string.Join("\n", zh.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        var hsPlan = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()),
            ("settings.json", "{\"EgressSsid\":\"Phone of Someone\",\"Language\":\"es\"}"))));
        var hsAqui = Data(tmp, "hs2", "SEALED-SECRET-6", "198.51.100.11");
        var hsAquiSet = File.ReadAllText(Path.Combine(hsAqui, "settings.json"));
        Write(hsAqui, "settings.json", hsAquiSet.Insert(hsAquiSet.LastIndexOf('}'), ",\"EgressSsid\":\"Home PC hotspot\""));
        SettingsBackup.Restore(hsPlan, hsAqui, U(2026, 12, 6, 4));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(hsAqui, "settings.json")), out var shs);
        check("Cópia: sem o nome do hotspot, e o restauro deixa o deste PC",
            !hsZip.Contains("Phone of Someone") && !hsZip.Contains("ADAPTER-A") && hsPlan.Ok && shs.EgressSsid == "Home PC hotspot" && shs.Language == "es",
            shs.EgressSsid);

        // Ataque: uma cópia partilhada (ou uma antiga tua) com a proteção em baixo. Antes vinha tudo: sem telemóvel, o CS2 fora da ligação
        // protegida, e o IP de casa à vista no jogo seguinte. Agora esses valores ficam como estão neste PC; o resto vem
        var fraca = Zip(("pickroute-backup.json", Manifest()), ("settings.json",
            "{\"Mode\":\"home\",\"LockCs2\":false,\"SteamOnEgress\":false,\"PartPhone\":false,\"UseWithProtectionOff\":true,\"Language\":\"es\"}"));
        var pf = SettingsBackup.Inspect(new MemoryStream(fraca));
        var aqui = Data(tmp, "c", "SEALED-SECRET-3", "198.51.100.8");
        SettingsBackup.Restore(pf, aqui, U(2026, 12, 5, 20));
        var ok = Store.TryParse<Settings>(File.ReadAllText(Path.Combine(aqui, "settings.json")), out var sf);
        check("Restauro: uma cópia não baixa a proteção (sem telemóvel, CS2 e Steam fora da ligação, parte do telemóvel, usar desligada)",
            pf.Ok && ok && sf.Mode == "all" && sf.LockCs2 && sf.SteamOnEgress && sf.PartPhone && !sf.UseWithProtectionOff && pf.KeptHere.Count == 5,
            string.Join(", ", pf.KeptHere) + " " + sf?.Mode);
        check("Restauro: o resto das definições vem da cópia e a pergunta diz o que fica", sf.Language == "es" && pf.ComesBackOff.Any(c => c.StartsWith("Protection settings") || Loc.Lang != "en"),
            string.Join(" | ", pf.ComesBackOff));
        // Quem não tem telemóvel e restaura a sua: fica sem telemóvel (o valor deste PC), não passa a bloquear o CS2
        var semTel = Path.Combine(tmp, "d");
        Write(semTel, "settings.json", "{\"Mode\":\"home\",\"LockCs2\":false}");
        SettingsBackup.Restore(SettingsBackup.Inspect(new MemoryStream(fraca)), semTel, U(2026, 12, 5, 21));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(semTel, "settings.json")), out var sn);
        check("Restauro: sem telemóvel neste PC, continua sem telemóvel", sn.Mode == "home" && !sn.LockCs2, sn.Mode);
        // Uma cópia que protege mais vem como está
        var forte = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json", "{\"Mode\":\"servers\",\"LockCs2\":true}"))));
        var ali = Path.Combine(tmp, "e");
        Write(ali, "settings.json", "{\"Mode\":\"home\",\"LockCs2\":false}");
        SettingsBackup.Restore(forte, ali, U(2026, 12, 5, 22));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(ali, "settings.json")), out var sv);
        check("Restauro: o que protege igual ou mais vem da cópia", forte.Ok && forte.KeptHere.Count == 0 && sv.Mode == "servers" && sv.LockCs2, sv.Mode);

        // Ataque: os programas "Abrir com o CS2" com outra grafia na chave. As definições leem-se sem maiúsculas, por isso "openWithCs2"
        // é a mesma lista; antes nada se desligava e voltavam ligados e como admin (um .exe de quem partilhou, até \\servidor\x.exe)
        var grafia = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json",
            "{\"openWithCs2\":[{\"Path\":\"D:\\\\Tools\\\\x.exe\",\"enabled\":true,\"asAdmin\":true},{\"Path\":\"\\\\\\\\servidor\\\\x.exe\",\"enabled\":true,\"asAdmin\":true}]}"))));
        var outro = Path.Combine(tmp, "f");
        Write(outro, "settings.json", "{\"Mode\":\"servers\"}");
        SettingsBackup.Restore(grafia, outro, U(2026, 12, 5, 23));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(outro, "settings.json")), out var so);
        check("Restauro: \"openWithCs2\" noutra grafia também volta desligado e nunca como admin",
            grafia.Ok && so.OpenWithCs2.Count == 1 && so.OpenWithCs2[0].Path == @"D:\Tools\x.exe" && !so.OpenWithCs2[0].Enabled && !so.OpenWithCs2[0].AsAdmin && grafia.ComesBackOff.Count(c => c.Contains("CS2") || Loc.Lang != "en") >= 1,
            File.ReadAllText(Path.Combine(outro, "settings.json")));
        // Uma chave repetida (na mesma grafia ou noutra): a leitura tipada fica com a última, as verificações com a primeira.
        // Antes dava ArgumentException fora do TryJson (erro da app sem mensagem); agora é uma cópia estragada, sem exceção
        bool Estragada(byte[] zip, out string why)
        {
            try { var p = SettingsBackup.Inspect(new MemoryStream(zip)); why = string.Join(" | ", p.Problems); return !p.Ok && p.Problems.Count > 0; }
            catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; return false; }
        }
        check("Restauro recusa: Enabled e enabled no mesmo programa", Estragada(Zip(("pickroute-backup.json", Manifest()), ("settings.json",
            "{\"OpenWithCs2\":[{\"Path\":\"C:\\\\x.exe\",\"Enabled\":false,\"enabled\":true}]}")), out var w1), w1);
        check("Restauro recusa: a mesma chave duas vezes, sem exceção", Estragada(Zip(("pickroute-backup.json", Manifest()), ("settings.json", "{\"Mode\":\"all\",\"Mode\":\"home\"}")), out var w2), w2);
        check("Restauro recusa: o manifesto com Kind duas vezes, sem exceção",
            Estragada(Zip(("pickroute-backup.json", "{\"Kind\":\"pickroute-backup\",\"kind\":\"x\",\"Format\":1}"), ("servers.json", "[]")), out var w3), w3);
        check("Restauro recusa: uma chave repetida dentro de uma lista", Estragada(Zip(("pickroute-backup.json", Manifest()), ("servers.json",
            "[{\"Ip\":\"198.51.100.30\",\"ip\":\"203.0.113.5\",\"Port\":1}]")), out var w4), w4);

        // SystemUndone (estado deste PC) não vem; ProtectOnStart desligado não tira a proteção ao arrancar a quem a tinha
        var undone = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json",
            "{\"SystemUndone\":true,\"ProtectOnStart\":false,\"Language\":\"tr\"}"))));
        var arranca = Path.Combine(tmp, "g");
        Write(arranca, "settings.json", "{\"ProtectOnStart\":true}");
        SettingsBackup.Restore(undone, arranca, U(2026, 12, 6, 0));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(arranca, "settings.json")), out var su);
        check("Restauro: SystemUndone fica o deste PC e ProtectOnStart ligado continua ligado",
            undone.Ok && !su.SystemUndone && su.ProtectOnStart && su.Language == "tr" && SettingsBackup.SettingsLeftOut.Contains("SystemUndone"), File.ReadAllText(Path.Combine(arranca, "settings.json")));
        check("Restauro: só o ProtectOnStart (desligado em quase todas as cópias) não junta a linha da proteção à pergunta",
            !undone.ComesBackOff.Any(c => c.StartsWith("Protection settings")), string.Join(" | ", undone.ComesBackOff));

        // Ataque: o telemóvel e a janela deste PC. PhoneSeen falso tirava a regra do CS2 sem telemóvel ligado; CleanupOnExit (com
        // CloseAsked) tirava a proteção ao fechar, sem pergunta; o hotspot ia sem o seu adaptador. E uma definição de proteção que a
        // cópia nem tem (ProtectOnStart) voltava ao valor por omissão, desligado, em vez do deste PC
        var semChaves = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json",
            "{\"PhoneSeen\":false,\"CleanupOnExit\":true,\"CloseAsked\":true,\"EgressSsid\":\"Hotspot de outro\",\"Language\":\"pl\"}"))));
        var esteTel = Path.Combine(tmp, "j");
        Write(esteTel, "settings.json", "{\"PhoneSeen\":true,\"ProtectOnStart\":true,\"CleanupOnExit\":false,\"CloseAsked\":false,\"EgressSsid\":\"O meu hotspot\"}");
        SettingsBackup.Restore(semChaves, esteTel, U(2026, 12, 6, 3));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(esteTel, "settings.json")), out var st2);
        check("Restauro: PhoneSeen, CleanupOnExit, CloseAsked e o hotspot ficam os deste PC; a proteção que a cópia não traz também",
            semChaves.Ok && st2.PhoneSeen && !st2.CleanupOnExit && !st2.CloseAsked && st2.EgressSsid == "O meu hotspot" && st2.ProtectOnStart && st2.Language == "pl",
            File.ReadAllText(Path.Combine(esteTel, "settings.json")));
        check("Cópia: nunca o nome do hotspot nem o estado do telemóvel deste PC",
            new[] { "PhoneSeen", "CloseAsked", "CleanupOnExit", "EgressSsid" }.All(SettingsBackup.SettingsLeftOut.Contains), "");

        // Ataque: uma cópia em "só servidores" (ou sem o PC inteiro com o CS2 aberto) tirava as rotas gerais e o DNS de quem tem o PC inteiro
        var menos = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json", "{\"Mode\":\"servers\",\"GameMode\":false,\"Language\":\"tr\"}"))));
        var todoPc = Path.Combine(tmp, "k");
        Write(todoPc, "settings.json", "{\"Mode\":\"all\",\"GameMode\":true}");
        SettingsBackup.Restore(menos, todoPc, U(2026, 12, 6, 4));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(todoPc, "settings.json")), out var st3);
        check("Restauro: o modo nunca desce de PC inteiro para só servidores, e o PC inteiro com o CS2 aberto fica ligado",
            menos.Ok && st3.Mode == "all" && st3.GameMode && st3.Language == "tr", File.ReadAllText(Path.Combine(todoPc, "settings.json")));
        var mais = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json", "{\"Mode\":\"all\",\"GameMode\":true}"))));
        var soServ = Path.Combine(tmp, "l");
        Write(soServ, "settings.json", "{\"Mode\":\"servers\",\"GameMode\":false}");
        SettingsBackup.Restore(mais, soServ, U(2026, 12, 6, 5));
        Store.TryParse<Settings>(File.ReadAllText(Path.Combine(soServ, "settings.json")), out var st4);
        check("Restauro: subir a cobertura (só servidores para PC inteiro) vem da cópia", st4.Mode == "all" && st4.GameMode, File.ReadAllText(Path.Combine(soServ, "settings.json")));
        check("Modo: ordem da cobertura (casa, servidores, PC inteiro) e o GameMode nas proteções",
            SettingsBackup.ModeCover("home") < SettingsBackup.ModeCover("servers") && SettingsBackup.ModeCover("servers") < SettingsBackup.ModeCover("all")
            && SettingsBackup.ModeCover(null) == SettingsBackup.ModeCover("servers") && SettingsBackup.ProtectionSettings.Contains("GameMode"), "");

        // Ataque: o id de um modelo de perfil dá nome à foto que a app (admin) grava; com "..\" ia para outra pasta
        check("Restauro recusa: um modelo com um id que a app não faz (..\\)", Estragada(Zip(("pickroute-backup.json", Manifest()), ("profiles/templates.json",
            "[{\"Id\":\"..\\\\..\\\\..\\\\Windows\\\\x\",\"Title\":\"T\"}]")), out var w5), w5);
        check("Modelos: o id só com letras, dígitos, - e _ (um GUID e os antigos t1 passam)", ProfileTemplate.GoodId(Guid.NewGuid().ToString("N")) && ProfileTemplate.GoodId("t1")
            && !ProfileTemplate.GoodId(@"..\x") && !ProfileTemplate.GoodId("a/b") && !ProfileTemplate.GoodId("") && !ProfileTemplate.GoodId(new string('a', 65)), "");
        var perfis = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Profiles.cs"));
        check("Modelos: a foto só se grava dentro da pasta dos avatares, com um id bom",
            perfis.Contains("if (!ProfileTemplate.GoodId(t.Id)) t.Id = Guid.NewGuid().ToString(\"N\");") && perfis.Contains("the picture's name points outside the avatars folder"), "");

        // Os IPs por conta (o que cada servidor viu num ban) e o último servidor de cada conta são deste PC e desta ligação
        var contas = Data(tmp, "h", "SEALED-SECRET-4", "198.51.100.9");
        Write(contas, "accounts.json", "{\"" + A + "\":{\"Note\":\"n\",\"LastServer\":\"198.51.100.44:27015\",\"LastServerName\":\"Retakes\",\"LastServerAt\":\"2026-12-01T10:00:00Z\","
            + "\"ServerBans\":{\"198.51.100.44:27015\":{\"At\":\"2026-12-01T10:00:00Z\",\"Name\":\"Retakes\",\"Ip\":\"203.0.113.77\"}}}}");
        var zipContas = SettingsBackup.Build(contas, U(2026, 12, 6, 1), out _);
        string tudo;
        using (var zc = new ZipArchive(new MemoryStream(zipContas)))
            tudo = string.Join("\n", zc.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        check("Cópia: sem o IP visto em cada ban nem o último servidor da conta (o ban em si vai)",
            !tudo.Contains("203.0.113.77") && !tudo.Contains("LastServerName\": \"Retakes") && tudo.Contains("ServerBans") && tudo.Contains("\"Note\": \"n\""), "");
        var antiga = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("accounts.json",
            "{\"" + A + "\":{\"Note\":\"x\",\"LastServer\":\"198.51.100.44:27015\",\"ServerBans\":{\"198.51.100.44:27015\":{\"Ip\":\"203.0.113.78\"}}}}"))));
        var destino = Path.Combine(tmp, "i");
        Directory.CreateDirectory(destino);
        SettingsBackup.Restore(antiga, destino, U(2026, 12, 6, 2));
        var contaRestaurada = File.ReadAllText(Path.Combine(destino, "accounts.json"));
        check("Restauro: uma cópia antiga com esses IPs chega sem eles", antiga.Ok && !contaRestaurada.Contains("203.0.113.78") && !contaRestaurada.Contains("198.51.100.44:27015\","), contaRestaurada);
    }

    static bool Throws(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } }

    static string Manifest(int format = 1, string kind = "pickroute-backup") => "{\"Kind\":\"" + kind + "\",\"Format\":" + format + ",\"App\":\"Pickroute 1.2.0\"}";

    static byte[] Zip(params (string Name, string Text)[] files) => ZipBytes(files.Select(f => (f.Name, Encoding.UTF8.GetBytes(f.Text))).ToArray());

    static byte[] ZipBytes(params (string Name, byte[] Data)[] files)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (n, d) in files) { using var s = z.CreateEntry(n).Open(); s.Write(d); }
        return ms.ToArray();
    }

    static void Rejeitadas(Action<string, bool, string> check)
    {
        bool No(byte[] zip, string what, out string why)
        {
            var p = SettingsBackup.Inspect(new MemoryStream(zip));
            why = string.Join(" | ", p.Problems);
            return !p.Ok && p.Problems.Count > 0 && (what == null || why.Contains(what));
        }
        string why;
        check("Restauro recusa: um ficheiro que não é .zip", No(new byte[] { 1, 2, 3, 4 }, "isn't a Pickroute backup", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: um .zip sem o manifesto (um snapshot exportado, por exemplo)", No(Zip(("snapshot.json", "{}"), ("keys.vcfg", KeysCfg)), null, out why), why);
        check("Restauro recusa: outro tipo de ficheiro", No(Zip(("pickroute-backup.json", Manifest(kind: "other"))), null, out why), why);
        check("Restauro recusa: feita por uma versão mais nova", No(Zip(("pickroute-backup.json", Manifest(format: 2)), ("servers.json", "[]")), "newer", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: um ficheiro que uma cópia nunca tem", No(Zip(("pickroute-backup.json", Manifest()), ("run.exe", "MZ")), "never has", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: um caminho com ..", No(Zip(("pickroute-backup.json", Manifest()), ("../settings.json", "{}")), null, out why), why);
        check("Restauro recusa: um caminho com barra para trás", No(Zip(("pickroute-backup.json", Manifest()), ("configs\\crosshairs.json", "[]")), null, out why), why);
        check("Restauro recusa: o mesmo ficheiro duas vezes", No(Zip(("pickroute-backup.json", Manifest()), ("servers.json", "[]"), ("servers.json", "[]")), "twice", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: um JSON estragado", No(Zip(("pickroute-backup.json", Manifest()), ("servers.json", "[{\"Ip\":")), "damaged", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: um servidor sem IP", No(Zip(("pickroute-backup.json", Manifest()), ("servers.json", "[{\"Port\":1}]")), "damaged", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: uma mira que não se lê", No(Zip(("pickroute-backup.json", Manifest()), ("configs/crosshairs.json", "[{\"Name\":\"x\",\"Code\":\"nope\"}]")), null, out why), why);
        // Ataque: o nome de uma mira de outra pessoa com a marca que inverte o texto (mostra um nome e guarda outro)
        var miras = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("configs/crosshairs.json",
            "[{\"Name\":\"awp\\u202Eexe.gpj\",\"Code\":\"" + Xh + "\"},{\"Name\":\"ak\\uDB40\\uDC41 \",\"Code\":\"" + Xh + "\"}]"))));
        var pastaMiras = Path.Combine(Path.GetTempPath(), "srt-miras-" + Guid.NewGuid().ToString("N")[..8]);
        Write(pastaMiras, "settings.json", "{}");
        var nomes = new List<string>();
        if (miras.Ok)
        {
            SettingsBackup.Restore(miras, pastaMiras, U(2026, 12, 6, 6));
            Store.TryParse<List<SavedCrosshair>>(File.ReadAllText(Path.Combine(pastaMiras, "configs", "crosshairs.json")), out var lidas);
            nomes = lidas?.Select(m => m.Name).ToList() ?? new();
        }
        check("Restauro: os nomes das miras chegam sem marcas bidi nem escondidas", nomes.SequenceEqual(new[] { "awpexe.gpj", "ak" }), string.Join(" | ", nomes));
        check("Restauro recusa: uma mira cujo nome é só marcas escondidas", No(Zip(("pickroute-backup.json", Manifest()), ("configs/crosshairs.json",
            "[{\"Name\":\"\\u202E\\u200B\",\"Code\":\"" + Xh + "\"}]")), null, out why), why);
        check("Restauro recusa: uma conta que não é um SteamID", No(Zip(("pickroute-backup.json", Manifest()), ("accounts.json", "{\"123\":{\"Note\":\"x\"}}")), null, out why), why);
        check("Restauro recusa: uma config que não é config", No(Zip(("pickroute-backup.json", Manifest()), ("configs/snapshots/1/snapshot.json", "{\"Name\":\"A\"}"),
            ("configs/snapshots/1/keys.vcfg", string.Concat(Enumerable.Repeat("\"a\" {", 40)) + string.Concat(Enumerable.Repeat("}", 40)))), null, out why), why);
        check("Restauro recusa: uma config vazia", No(Zip(("pickroute-backup.json", Manifest()), ("configs/snapshots/1/snapshot.json", "{\"Name\":\"A\"}"),
            ("configs/snapshots/1/keys.vcfg", "// nothing here\n")), null, out why), why);
        check("Restauro recusa: um snapshot sem nome", No(Zip(("pickroute-backup.json", Manifest()), ("configs/snapshots/1/snapshot.json", "{}"), ("configs/snapshots/1/keys.vcfg", KeysCfg)), null, out why), why);
        check("Restauro recusa: uma foto que não é JPEG", No(ZipBytes(("pickroute-backup.json", Encoding.UTF8.GetBytes(Manifest())), ("profiles/avatars/a.jpg", new byte[] { 0x4D, 0x5A, 0, 0, 0 })), null, out why), why);
        check("Restauro recusa: um modelo que aponta para uma foto que não vem", No(Zip(("pickroute-backup.json", Manifest()), ("profiles/templates.json", "[{\"Id\":\"t\",\"Avatar\":\"x.jpg\"}]")), null, out why), why);
        check("Restauro recusa: uma cópia vazia", No(Zip(("pickroute-backup.json", Manifest())), "empty", out why) || Loc.Lang != "en", why);
        // Um ficheiro que se diz pequeno e descomprime em muito: lido só até ao limite
        // (20 MB: o limite por ficheiro passou de 4 para 16 MB a 4 dez., para as cópias de quem tem muitos marcados)
        var bomb = ZipBytes(("pickroute-backup.json", Encoding.UTF8.GetBytes(Manifest())), ("servers.json", new byte[20 * 1024 * 1024]));
        check("Restauro recusa: um ficheiro que descomprime grande demais (lê só até ao limite)", bomb.Length < 200_000 && No(bomb, "too big", out why) || Loc.Lang != "en", why);
        check("Restauro recusa: definições que não se leem", No(Zip(("pickroute-backup.json", Manifest()), ("settings.json", "{\"Mode\":{\"x\":1}}")), null, out why), why);
        var withKey = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", Manifest()), ("settings.json", "{\"SteamApiKey\":\"PLAINKEY123\",\"Mode\":\"servers\"}"))));
        check("Restauro: uma chave posta à mão na cópia é deitada fora", withKey.Ok && withKey.Parts.Count == 1, string.Join(" | ", withKey.Problems));
        check("Restauro: um ficheiro que não existe diz porquê", !SettingsBackup.Inspect(Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid() + ".zip")).Ok, "");
    }

    // ------------------------------------------------------------ Discord

    static async Task Discord(Action<string, bool, string> check)
    {
        check("Discord: o estado só tem sim/não, horas, onde, o mapa, o nome do servidor e quantos lá estão, o resultado, a ronda, o modo, a fase e se está escondido (nenhum campo para IP, operadora, região ou conta)",
            typeof(PresenceState).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal)
                .SequenceEqual(new[] { "Cs2Running", "Cs2Since", "GameMode", "Hidden", "Map", "MatchSince", "Phase", "Players", "Protected", "Round", "Score", "Server", "Where" }), "");
        check("Discord: CS2 fechado, nada a mostrar", DiscordPresence.Activity(new PresenceState(false, null, true)) == null, "");
        var plain = DiscordPresence.Activity(new PresenceState(true, null, true))!;
        check("Discord: de origem não diz se está protegido", plain.ContainsKey("details") && !plain.ToJsonString().Contains("rotected"), plain.ToJsonString());
        var withProt = DiscordPresence.Activity(new PresenceState(true, U(2026, 12, 4, 20), true), new DiscordLook { State = "{protected}" })!;
        check("Discord: com {protected} diz-o, e desde quando", (string)withProt["state"]! == "Protected" && (long)withProt["timestamps"]!["start"]! == new DateTimeOffset(U(2026, 12, 4, 20)).ToUnixTimeSeconds(), withProt.ToJsonString());
        check("Discord: sem proteção, {protected} fica vazio (nunca diz a todos quando o IP de casa está à vista)",
            !DiscordPresence.Activity(new PresenceState(true, null, false), new DiscordLook { State = "{protected}" })!.ContainsKey("state"), "");
        check("Discord: só type, details, state, timestamps, assets e buttons", withProt.Select(kv => kv.Key).All(k => k is "type" or "details" or "state" or "timestamps" or "assets" or "buttons"), "");
        var cmd = JsonNode.Parse(DiscordPresence.SetActivity(plain, 42, "n1"))!;
        check("Discord: SET_ACTIVITY com o pid e o nonce", (string)cmd["cmd"]! == "SET_ACTIVITY" && (int)cmd["args"]!["pid"]! == 42 && (string)cmd["nonce"]! == "n1", cmd.ToJsonString());
        check("Discord: limpar é uma atividade nula", DiscordPresence.SetActivity(null, 1, "n").Contains("\"activity\":null"), "");

        var f = DiscordPresence.Frame(DiscordPresence.Op.Frame, "{\"a\":1}");
        var (op, json) = await DiscordPresence.ReadFrame(new MemoryStream(f), CancellationToken.None);
        check("Discord: uma trama vai e volta", f.Length == 8 + 7 && op == DiscordPresence.Op.Frame && json == "{\"a\":1}", "");
        var big = new byte[8]; big[4] = 0xFF; big[5] = 0xFF; big[6] = 0x01;
        check("Discord: uma trama grande demais é recusada", await ThrowsAsync(() => DiscordPresence.ReadFrame(new MemoryStream(big), CancellationToken.None)), "");
        check("Discord: uma trama cortada é recusada", await ThrowsAsync(() => DiscordPresence.ReadFrame(new MemoryStream(f[..10]), CancellationToken.None)), "");
        check("Discord: o evento da resposta", DiscordPresence.EventOf("{\"evt\":\"READY\",\"data\":{\"user\":{\"username\":\"x\"}}}") == "READY"
            && DiscordPresence.EventOf("{\"evt\":5}") == null && DiscordPresence.EventOf("nope") == null && DiscordPresence.EventOf("[1]") == null, "");
        check("Discord: o ID da aplicação é só números", DiscordPresence.IsId("1234567890123456789") && !DiscordPresence.IsId("abc") && !DiscordPresence.IsId(""), "");
        check("Discord: sem o ID da aplicação fica desligado", DiscordPresence.Available == DiscordPresence.IsId(DiscordPresence.ApplicationId), "");
        check("Discord: a aplicação Pickroute tem o seu ID, por isso a presença pode ser ligada", DiscordPresence.IsId(DiscordPresence.ApplicationId) && DiscordPresence.Available, DiscordPresence.ApplicationId);
        check("Discord: mesmo com o ID, a presença vem desligada de origem", !new Settings().DiscordPresence, "");
        var src = Read("src", "Core", "DiscordPresence.cs");
        check("Discord: o pipe abre-se com identidade anónima e o outro lado tem de ser o Discord", src.Contains("TokenImpersonationLevel.Anonymous") && src.Contains("GetNamedPipeServerProcessId"), "");

        // Um Discord falso num pipe do próprio teste
        var prefix = "pickroute-test-ipc-" + Guid.NewGuid().ToString("N")[..8] + "-";
        var seen = new List<string>();
        using var server = new NamedPipeServerStream(prefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await server.WaitForConnectionAsync(cts.Token);
            var (hop, hello) = await DiscordPresence.ReadFrame(server, cts.Token);
            seen.Add(hop + " " + hello);
            await server.WriteAsync(DiscordPresence.Frame(DiscordPresence.Op.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\"}"), cts.Token);
            for (var i = 0; i < 2; i++)
            {
                var (o, body) = await DiscordPresence.ReadFrame(server, cts.Token);
                seen.Add(o + " " + body);
                await server.WriteAsync(DiscordPresence.Frame(DiscordPresence.Op.Frame, "{\"cmd\":\"SET_ACTIVITY\",\"evt\":null}"), cts.Token);
            }
        });
        // Outro pipe, de um programa que não é o Discord: a app liga-se, vê de quem é e larga-o sem mandar nada
        var otherPrefix = prefix + "x-";
        using (var other = new NamedPipeServerStream(otherPrefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var got = Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var buf = new byte[1];
                // The app may let go before WaitForConnection returns ("the pipe is being closed"): that is still nothing sent
                try { await other.WaitForConnectionAsync(cts.Token); return await other.ReadAsync(buf, cts.Token); } catch (IOException) { return 0; }
            });
            var refused = new DiscordPresence("1234567890123456789", otherPrefix, _ => false);
            await refused.Update(true, new PresenceState(true, null, true), U(2026, 12, 4, 20));
            check("Discord: um pipe que não é do Discord fica de lado, sem lhe mandar nada", !refused.Connected && await got.WaitAsync(TimeSpan.FromSeconds(20)) == 0, "");
            refused.Dispose();
        }

        using var dp = new DiscordPresence("1234567890123456789", prefix, _ => true);
        var t = U(2026, 12, 4, 20, 30);
        var showProt = new DiscordLook { State = "{protected}", ShareServer = true, ShareMap = true };
        await dp.Update(true, new PresenceState(true, null, true, PlayWhere.Community, "de_dust2", "198.51.100.7:27015 Retake"), t, showProt);
        check("Discord: liga, aperta a mão com o ID e mostra", dp.Connected && seen.Count == 2 && seen[0].Contains("\"client_id\":\"1234567890123456789\"") && seen[1].Contains("SET_ACTIVITY"), string.Join(" || ", seen));
        await dp.Update(true, new PresenceState(true, null, false, PlayWhere.Community, "de_dust2", "198.51.100.7:27015 Retake"), t.AddSeconds(5), showProt);
        check("Discord: uma mudança em menos de 15 s espera", seen.Count == 2, "");
        await dp.Update(true, new PresenceState(true, null, true, PlayWhere.Community, "de_dust2", "198.51.100.7:27015 Retake"), t.AddSeconds(30), showProt);
        check("Discord: o mesmo estado não se manda outra vez", seen.Count == 2, "");
        await dp.Update(false, default, t.AddSeconds(60));
        await serverTask.WaitAsync(TimeSpan.FromSeconds(20));
        check("Discord: desligar limpa a atividade e fecha o pipe", seen.Count == 3 && seen[2].Contains("\"activity\":null") && !dp.Connected, string.Join(" || ", seen));
        check("Discord: nada do que vai para o Discord tem um IP", !seen.Any(x => Regex.IsMatch(x, @"\d+\.\d+\.\d+\.\d+")), "");
    }

    static async Task<bool> ThrowsAsync(Func<Task> a)
    {
        try { await a(); return false; }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
    }

    static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
