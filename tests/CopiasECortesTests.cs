#nullable enable
using System.Globalization;
using System.IO;
using SRT;
using SRT.Core;

// Cópias datadas e cortes a meio.
// 1. O nome de uma cópia levava a data no formato regional do Windows: em tailandês o ano é 2569, em árabe 1448, em persa 1405.
//    As limpezas ordenavam pelo nome, por isso depois de uma mudança de formato (ou de um relógio adiantado) guardavam as cópias
//    velhas e apagavam as novas: as automáticas, as das configs do CS2 (a acabada de fazer), as do loginusers.vdf e as .broken;
//    o Undo last restore escolhia a pasta before-restore errada. Agora o nome é sempre gregoriano e a ordem é a de quando foram feitas.
// 2. Um crash da app nos segundos em que o Change IP tem os dados (ou o modo de avião) do telemóvel desligados devolve-os, como o fecho normal.
// 3. A escrita segura (configs do CS2, localconfig.vdf) põe os dados no disco antes de trocar o ficheiro: numa falha de luz o Windows
//    guarda a troca do nome e não os dados, e o ficheiro ficava com zeros.
static class CopiasECortesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Nomes(check);
        var tmp = Path.Combine(Path.GetTempPath(), "srt-copias-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Automaticas(check, tmp);
            Broken(check, tmp);
            LoginUsers(check, tmp);
            Restauro(check, tmp);
            RelogioAcertado(check, tmp);
            RelogioAtrasado(check, tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        Codigo(check);
        AviaoPeloCaminhoDoOn(check);
    }

    static void Nomes(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 6, 22, 30, 5);
        var was = CultureInfo.CurrentCulture;
        try
        {
            foreach (var c in new[] { "th-TH", "ar-SA", "fa-IR", "pt-PT" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(c);
                check($"Cópias ({c}): o nome da automática leva 2026", SettingsBackup.AutoName(now) == "Pickroute-auto-2026-12-06_2230.zip", SettingsBackup.AutoName(now));
                check($"Cópias ({c}): o nome sugerido leva 2026", SettingsBackup.SuggestedName(now) == "Pickroute-backup-2026-12-06_2230.zip", SettingsBackup.SuggestedName(now));
                check($"Cópias ({c}): a cópia do loginusers.vdf leva 2026", Steam.BackupName("loginusers.vdf", now).StartsWith("loginusers.vdf.srt-backup-20261206-223005-", StringComparison.Ordinal), Steam.BackupName("loginusers.vdf", now));
                check($"Cópias ({c}): Paths.Stamp é gregoriano", Paths.Stamp(now, "yyyyMMdd-HHmmss-fff") == "20261206-223005-000", Paths.Stamp(now, "yyyyMMdd-HHmmss-fff"));
            }
        }
        finally { CultureInfo.CurrentCulture = was; }
    }

    /// <summary>Faz os ficheiros por ordem, com a hora de criação de cada um posta à mão (a do sistema anda aos saltos de ms).</summary>
    static void Make(string dir, IEnumerable<string> names, DateTime first)
    {
        var at = first;
        foreach (var n in names)
        {
            var p = Path.Combine(dir, n);
            File.WriteAllText(p, "x");
            File.SetCreationTimeUtc(p, at);
            at = at.AddMinutes(1);
        }
    }

    static void Automaticas(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "auto");
        Directory.CreateDirectory(dir);
        // Cinco feitas com o Windows em tailandês, depois três em português
        var velhas = Enumerable.Range(1, 5).Select(d => $"Pickroute-auto-2569-11-0{d}_1200.zip").ToList();
        var novas = Enumerable.Range(1, 3).Select(d => $"Pickroute-auto-2026-12-0{d}_1200.zip").ToList();
        Make(dir, velhas.Concat(novas), new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc));
        var gone = SettingsBackup.AutoPrune(dir, SettingsBackup.AutoKeep);
        var left = Directory.GetFiles(dir).Select(Path.GetFileName).ToHashSet();
        check("Cópias automáticas: depois de mudar o formato regional ficam as 3 novas", novas.All(left.Contains), string.Join(", ", left));
        check("Cópias automáticas: saem as 3 mais velhas", gone.Count == 3 && velhas.Take(3).All(gone.Contains), string.Join(", ", gone));
    }

    static void Broken(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "broken");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "accounts.json");
        var velhas = Enumerable.Range(1, 5).Select(i => $"accounts.json.broken-2569120{i}-120000").ToList();
        var novas = Enumerable.Range(1, 2).Select(i => $"accounts.json.broken-2026120{i}-120000").ToList();
        Make(dir, velhas.Concat(novas), new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc));
        Store.PruneBroken(file);
        var left = Directory.GetFiles(dir).Select(Path.GetFileName).ToHashSet();
        check("Cópias .broken: ficam as mais novas, não as de nome maior", left.Count == Store.MaxBroken && novas.All(left.Contains) && !left.Contains(velhas[0]) && !left.Contains(velhas[1]), string.Join(", ", left));
    }

    static void LoginUsers(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "config");
        Directory.CreateDirectory(dir);
        var velhas = Enumerable.Range(10, 10).Select(i => $"loginusers.vdf.srt-backup-256912{i}-120000-aaaaaaaa").ToList();
        var novas = Enumerable.Range(1, 3).Select(i => $"loginusers.vdf.srt-backup-2026120{i}-120000-bbbbbbbb").ToList();
        Make(dir, velhas.Concat(novas), new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc));
        using (var folder = new Steam.PinnedFolder(dir)) Steam.TidyBackups(folder, "loginusers.vdf");
        var left = Directory.GetFiles(dir).Select(Path.GetFileName).ToHashSet();
        check("Cópias do loginusers.vdf: ficam as 10 mais novas pela data em que foram feitas", left.Count == 10 && novas.All(left.Contains) && velhas.Take(3).All(v => !left.Contains(v)), string.Join(", ", left));
    }

    static void Restauro(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "dados");
        Directory.CreateDirectory(dir);
        var velha = Path.Combine(dir, "before-restore-25691205-090000");
        var nova = Path.Combine(dir, "before-restore-20261206-100000");
        Directory.CreateDirectory(velha);
        Directory.SetCreationTimeUtc(velha, new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(nova);
        Directory.SetCreationTimeUtc(nova, new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc));
        check("Undo last restore: escolhe a pasta before-restore feita por último", MainWindow.LatestAside(dir) == Path.GetFileName(nova), MainWindow.LatestAside(dir) ?? "nenhuma");
        // Mesma hora de criação: decide o nome, como antes
        var a = Path.Combine(dir, "before-restore-20261207-100000");
        var b = Path.Combine(dir, "before-restore-20261207-110000");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        var same = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Directory.SetCreationTimeUtc(a, same); Directory.SetCreationTimeUtc(b, same);
        check("Undo last restore: com a mesma hora decide o nome", MainWindow.LatestAside(dir) == Path.GetFileName(b), MainWindow.LatestAside(dir) ?? "nenhuma");
    }

    /// <summary>Feitas com o relógio adiantado (um ano à frente) e depois com o relógio certo: as de agora são as mais novas.</summary>
    static void RelogioAcertado(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "relogio");
        Directory.CreateDirectory(dir);
        var now = DateTime.UtcNow;
        var adiantadas = Enumerable.Range(1, 5).Select(d => $"Pickroute-auto-2027-12-0{d}_1200.zip").ToList();
        var certas = Enumerable.Range(1, 3).Select(d => $"Pickroute-auto-2026-12-0{d}_1200.zip").ToList();
        Make(dir, adiantadas, now.AddYears(1));
        Make(dir, certas, now.AddMinutes(-10));
        var gone = SettingsBackup.AutoPrune(dir, SettingsBackup.AutoKeep);
        var left = Directory.GetFiles(dir).Select(Path.GetFileName).ToHashSet();
        check("Cópias automáticas: depois de acertar um relógio adiantado ficam as feitas agora", certas.All(left.Contains) && gone.Count == 3 && gone.All(adiantadas.Contains), string.Join(", ", left));
        var first = Paths.NewestFirst(Directory.GetFiles(dir), now).Select(Path.GetFileName).First();
        check("Cópias: uma feita no futuro conta como a mais velha", first == certas[^1], first ?? "");
    }

    /// <summary>
    /// O relógio recuou 2 horas (menos de um dia, por isso a regra do futuro não vale): a cópia acabada de gravar fica com a hora mais
    /// velha de todas. A limpeza que vem logo a seguir nunca a apaga.
    /// </summary>
    static void RelogioAtrasado(Action<string, bool, string> check, string tmp)
    {
        var now = DateTime.UtcNow;
        // Automáticas: 5 feitas há minutos, a nova com a hora de 2 h atrás
        var dir = Path.Combine(tmp, "atrasado-auto");
        Directory.CreateDirectory(dir);
        var antes = Enumerable.Range(1, 5).Select(d => $"Pickroute-auto-2026-12-0{d}_1200.zip").ToList();
        Make(dir, antes, now.AddMinutes(-30));
        var nova = Path.Combine(dir, "Pickroute-auto-2026-12-07_1000.zip");
        Make(dir, [Path.GetFileName(nova)], now.AddHours(-2));
        check("Cópias: sem dizer qual é a nova, um recuo de 2 h põe-na atrás (o caso que a limpeza apagava)",
            Paths.NewestFirst(Directory.GetFiles(dir), now).Last() == nova, "");
        check("Cópias: a acabada de gravar vem primeiro, diga o relógio o que disser",
            Paths.NewestFirst(Directory.GetFiles(dir), now, justMade: nova).First() == nova, "");
        var gone = SettingsBackup.AutoPrune(dir, SettingsBackup.AutoKeep, nova);
        check("Cópias automáticas: com o relógio 2 h atrás a nova fica e sai a mais velha das outras",
            File.Exists(nova) && gone.Count == 1 && gone[0] == antes[0], string.Join(", ", gone));

        // loginusers.vdf: 10 de antes, a nova com a hora de 2 h atrás
        var cfg = Path.Combine(tmp, "atrasado-config");
        Directory.CreateDirectory(cfg);
        var velhas = Enumerable.Range(10, 10).Select(i => $"loginusers.vdf.srt-backup-202612{i}-120000-aaaaaaaa").ToList();
        Make(cfg, velhas, now.AddMinutes(-30));
        var copia = "loginusers.vdf.srt-backup-20261207-100000-bbbbbbbb";
        Make(cfg, [copia], now.AddHours(-2));
        using (var folder = new Steam.PinnedFolder(cfg)) Steam.TidyBackups(folder, "loginusers.vdf", copia);
        var left = Directory.GetFiles(cfg).Select(Path.GetFileName).ToHashSet();
        check("Cópias do loginusers.vdf: com o relógio 2 h atrás a nova fica", left.Count == 10 && left.Contains(copia) && !left.Contains(velhas[0]), string.Join(", ", left));

        // .broken: 5 de antes, a nova com a hora de 2 h atrás
        var bdir = Path.Combine(tmp, "atrasado-broken");
        Directory.CreateDirectory(bdir);
        var file = Path.Combine(bdir, "accounts.json");
        Make(bdir, Enumerable.Range(1, 5).Select(i => $"accounts.json.broken-2026120{i}-120000"), now.AddMinutes(-30));
        var partida = file + ".broken-20261207-100000";
        Make(bdir, [Path.GetFileName(partida)], now.AddHours(-2));
        Store.PruneBroken(file, partida);
        check("Cópias .broken: com o relógio 2 h atrás a nova fica", File.Exists(partida) && Directory.GetFiles(bdir).Length == Store.MaxBroken, "");

        // Cada limpeza recebe a cópia que acabou de gravar
        var util = Src("Core", "Util.cs");
        var backup = Src("Core", "SettingsBackup.cs");
        var steam = Src("Core", "Steam", "SteamAccounts.cs");
        check("Cópias: cada limpeza sabe qual é a cópia que acabou de gravar",
            util.Contains("PruneBroken(path, copy);", StringComparison.Ordinal) && backup.Contains("AutoPrune(dir, AutoKeep, path);", StringComparison.Ordinal)
            && steam.Contains("var copy = BackupLoginUsers(folder, name, bytes);", StringComparison.Ordinal) && steam.Contains("TidyBackups(folder, name, copy);", StringComparison.Ordinal), "");
    }

    /// <summary>"svc data" em falta: o recurso ao modo de avião manda o "on" pelo mesmo caminho que o primeiro (o que vai também com o Phone desligado).</summary>
    static void AviaoPeloCaminhoDoOn(Action<string, bool, string> check)
    {
        var normal = new List<string>();
        var on = new List<string>();
        var (err, used) = Adb.Cycle("adb", "R58TESTE01", Adb.Method.MobileData, 0,
            shell: c => { normal.Add(c); return Task.FromResult(c.StartsWith("svc data", StringComparison.Ordinal) ? new ProcResult(0, "svc: not found") : new ProcResult(0, "")); },
            shellOn: c => { on.Add(c); return Task.FromResult(new ProcResult(0, "")); }).GetAwaiter().GetResult();
        check("Change IP: o recurso ao modo de avião tira-o pelo caminho do \"on\" (também com o Phone desligado a meio)",
            err == null && used == Adb.Method.Airplane && on.SequenceEqual(new[] { "cmd connectivity airplane-mode disable" })
            && normal.SequenceEqual(new[] { "svc data disable", "cmd connectivity airplane-mode enable" }),
            $"normal=[{string.Join(" | ", normal)}] on=[{string.Join(" | ", on)}]");
    }

    static void Codigo(Action<string, bool, string> check)
    {
        // 4. Change IP com números de um settings.json editado à mão ou de uma cópia: ficam nos limites de Page settings ao ler
        var raw = "{\"OffSeconds\": -5, \"MaxAttempts\": 2000000000}";
        var s = Store.TryParse<Settings>(raw, out var read) ? read.ChangeIpInRange() : null;
        check("Settings: OffSeconds e MaxAttempts de fora do intervalo ficam em 1 e 10 ao ler", s is { OffSeconds: 1, MaxAttempts: 10 }, $"{s?.OffSeconds} {s?.MaxAttempts}");
        var big = new Settings { OffSeconds = 5_000_000, MaxAttempts = 0 }.ChangeIpInRange();
        check("Settings: 5 000 000 s fica em 60 e 0 tentativas em 1", big is { OffSeconds: 60, MaxAttempts: 1 }, $"{big.OffSeconds} {big.MaxAttempts}");
        var ok = new Settings { OffSeconds = 7, MaxAttempts = 4 }.ChangeIpInRange();
        check("Settings: valores normais ficam como estão", ok is { OffSeconds: 7, MaxAttempts: 4 }, $"{ok.OffSeconds} {ok.MaxAttempts}");
        // 5. Disco cheio ou servers.json só de leitura (ou uma pasta com esse nome): a gravação da lista ao fazer a janela lançava e a app
        //    não abria ("Pickroute couldn't open"). Visto na build Debug com os ficheiros de SRT_Dados só de leitura.
        var srv = Src("Views", "MainWindow.Servers.cs");
        var load = srv.IndexOf("void LoadServers()", StringComparison.Ordinal);
        var loadEnd = load < 0 ? -1 : srv.IndexOf("\n    }\n", load, StringComparison.Ordinal);
        check("Servers: a lista gravada ao abrir a janela não impede a app de abrir quando não se pode escrever",
            loadEnd > load && srv[load..loadEnd].Contains("try { SaveServers(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)", StringComparison.Ordinal)
            && !System.Text.RegularExpressions.Regex.IsMatch(srv[load..loadEnd], @"\)\s*SaveServers\(\);"), "");
        check("Settings: a janela limita-os quando lê o settings.json", Src("MainWindow.xaml.cs").Contains("Settings.NewInstall)).ChangeIpInRange().PinnedKnown();", StringComparison.Ordinal), "");

        // 6. Pinned com nomes inventados (um ficheiro editado à mão ou uma cópia): ficam as páginas da app e as que podem ser de um módulo
        var lixo = new List<string> { "Connection", "Connection", "", "   ", "example.weekly-drop", ".x", "a b.c", new string('x', 101) + ".y" };
        lixo.AddRange(Enumerable.Range(1, 3000).Select(i => "Pagina" + i));
        var pinned = new Settings { PinnedPages = lixo }.PinnedKnown().PinnedPages;
        check("Pinned: 3000 páginas inventadas, vazias e repetidas saem; a página da app e a de um módulo ficam",
            pinned.SequenceEqual(new[] { "Connection", "example.weekly-drop" }), string.Join(", ", pinned.Take(10)));
        check("Pinned: sem lista continua sem lista (as fixadas de origem)", new Settings { PinnedPages = null }.PinnedKnown().PinnedPages == null, "");
        var modulos = new Settings { PinnedPages = Enumerable.Range(1, 200).Select(i => $"maker{i}.page").ToList() }.PinnedKnown().PinnedPages;
        check($"Pinned: no máximo {Settings.MaxPinned}", modulos.Count == Settings.MaxPinned && modulos[0] == "maker1.page", modulos.Count.ToString());

        // 7. crash.txt enorme (de outro programa ou de uma cópia antiga): cortado ao arrancar, do fim, a começar numa linha inteira
        var cdir = Path.Combine(Path.GetTempPath(), "srt-crash-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(cdir);
        try
        {
            var crash = Path.Combine(cdir, "crash.txt");
            File.WriteAllText(crash, string.Concat(Enumerable.Range(1, 40_000).Select(i => $"linha {i} çã\n")) + "a última\n");
            var cut = Crash.TrimAtStart(crash);
            var text = File.ReadAllText(crash);
            check("crash.txt: um de 600 KB é cortado ao arrancar para as linhas mais novas", cut && text.Length <= Crash.MaxText && text.EndsWith("a última\n", StringComparison.Ordinal) && text.StartsWith("linha ", StringComparison.Ordinal), $"{cut} {text.Length} {text[..Math.Min(20, text.Length)]}");
            File.WriteAllText(crash, "pequeno\n");
            check("crash.txt: um pequeno fica como está", !Crash.TrimAtStart(crash) && File.ReadAllText(crash) == "pequeno\n", "");
            check("crash.txt: o corte corre no arranque", Src("Core", "Util.cs").Contains("public static void Started()\n    {\n        TrimAtStart(Paths.File(\"crash.txt\"));", StringComparison.Ordinal), "");

            // 8. Uma gravação que falha (ficheiro só de leitura, como um disco cheio) não deixa o .tmp ao lado
            var file = Path.Combine(cdir, "servers.json");
            Store.Save(file, new List<int> { 1 });
            File.SetAttributes(file, FileAttributes.ReadOnly);
            var threw = false;
            try { Store.Save(file, new List<int> { 2 }); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { threw = true; }
            File.SetAttributes(file, FileAttributes.Normal);
            check("Store: uma gravação recusada diz que falhou, deixa o ficheiro como estava e não deixa o .tmp",
                threw && File.ReadAllText(file).Contains('1') && !File.Exists(file + AppIds.Files.TmpSuffix), $"{threw} {File.Exists(file + AppIds.Files.TmpSuffix)}");
            File.WriteAllText(file + AppIds.Files.TmpSuffix, "[3]");
            File.Delete(file);
            Store.DropTmp(file, file + AppIds.Files.TmpSuffix);
            check("Store: sem o ficheiro, o .tmp fica (pode ser a cópia mais nova)", File.Exists(file + AppIds.Files.TmpSuffix), "");
        }
        finally { try { Directory.Delete(cdir, true); } catch { } }

        var cfg = Src("Core", "Steam", "Cs2Configs.cs");
        check("Cópias das configs do CS2: nome gregoriano e limpeza pela data em que foram feitas",
            cfg.Contains("Paths.Stamp(b.At, \"yyyyMMdd-HHmmss-fff\")", StringComparison.Ordinal)
            && cfg.Contains("Paths.NewestFirst(Directory.GetDirectories(Path.GetDirectoryName(bdir)!), justMade: bdir)", StringComparison.Ordinal)
            && !cfg.Contains("{b.At:yyyyMMdd", StringComparison.Ordinal), "");
        var util = Src("Core", "Util.cs");
        check("Cópias .broken: nome gregoriano", util.Contains("BrokenMark}{Paths.Stamp(DateTime.UtcNow, \"yyyyMMdd-HHmmss\")}", StringComparison.Ordinal), "");
        var backup = Src("Core", "SettingsBackup.cs");
        check("Restauro: a pasta before-restore com nome gregoriano", backup.Contains("AsideFolder + Paths.Stamp(now, \"yyyyMMdd-HHmmss\")", StringComparison.Ordinal) && !backup.Contains("{now:yyyy", StringComparison.Ordinal), "");

        var app = Src("App.xaml.cs");
        var fatal = app.IndexOf("AppDomain.CurrentDomain.UnhandledException", StringComparison.Ordinal);
        var end = fatal < 0 ? -1 : app.IndexOf("};", fatal, StringComparison.Ordinal);
        check("Crash da app a meio do Change IP: o handler fatal devolve os dados ou tira o modo de avião ao telemóvel",
            fatal >= 0 && end > fatal && app[fatal..end].Contains("Adb.SendPendingOn();", StringComparison.Ordinal), "");

        var safe = Src("Core", "SafeFile.cs");
        int w = safe.IndexOf("RandomAccess.Write(h, data, 0);", StringComparison.Ordinal), f = safe.IndexOf("RandomAccess.FlushToDisk(h);", StringComparison.Ordinal),
            r = safe.IndexOf("Rename(h, path);", StringComparison.Ordinal);
        check("Escrita segura: os dados vão para o disco antes de trocar o ficheiro", w > 0 && f > w && r > f, $"{w} {f} {r}");
        var dir = Path.Combine(Path.GetTempPath(), "srt-safe-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var p = Path.Combine(dir, "cs2_user_convars_0_slot0.vcfg");
            SafeFile.Write(p, "\"a\" \"1\""u8.ToArray());
            SafeFile.Write(p, "\"a\" \"2\""u8.ToArray());
            check("Escrita segura: continua a escrever e a substituir", File.ReadAllText(p) == "\"a\" \"2\"" && !File.Exists(p + ".srt-tmp"), File.ReadAllText(p));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
