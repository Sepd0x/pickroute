#nullable enable
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Escala: quem usa muito tem centenas de contas, milhares de jogadores marcados e centenas de servidores. Medido com dados gerados:
// 20 000 marcados e 500 servidores levavam perto de um minuto a ligar os jogadores às marcas (cada jogador contra cada marca, com
// duas regex por comparação); cada linha do Log abria o ficheiro para ler antes de escrever, e o antivírus lia o ficheiro inteiro
// outra vez (cerca de 10 ms por linha); esconder nomes fazia uma regex por conta e por linha. Ficheiros sem teto: cópias .broken,
// cópias do localconfig.vdf, históricos lidos de um ficheiro maior que o teto. Uma cópia de segurança de quem tem muito era feita e
// depois recusada. Um teste por correção.
static class EscalaTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static string Src(params string[] rel) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(rel).ToArray())).Replace("\r\n", "\n");

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string newFile, string existing, IntPtr security);

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-escala-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Marcados(check);
            EsconderNomes(check);
            LogRapido(check, tmp);
            Tetos(check, tmp);
            CopiaGrande(check, tmp);
            Avisos(check);
            Listas(check);
            EscalaListasTests.Run(check, tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    sealed class Flag
    {
        public string? Name, Persona;
        public int N;
    }

    // ---------------- Jogadores marcados: um índice por nome, com a mesma resposta que procurar marca a marca
    static void Marcados(Action<string, bool, string> check)
    {
        var rnd = new Random(42);
        string Nome() => rnd.Next(6) switch
        {
            0 => "  jogador " + rnd.Next(40) + " ",
            1 => "JOGADOR  " + rnd.Next(40),
            2 => "Jogador\t" + rnd.Next(40),
            3 => rnd.Next(3) == 0 ? "   " : "",
            _ => "nick_" + rnd.Next(40),
        };
        var flags = Enumerable.Range(0, 300).Select(i => new Flag { N = i, Name = Nome(), Persona = rnd.Next(3) == 0 ? Nome() : null }).ToList();
        var index = PlayerMatch.Index(flags, f => new[] { f.Name, f.Persona });
        var players = Enumerable.Range(0, 2000).Select(_ => Nome()).Append(null).Append("ninguém").ToList();
        var diffs = players.Where(p =>
        {
            var linear = flags.FirstOrDefault(f => PlayerMatch.SameName(p, f.Name) || PlayerMatch.SameName(p, f.Persona));
            return !ReferenceEquals(linear, PlayerMatch.Find(index, p!));
        }).Take(3).ToList();
        check("Marcados: o índice dá a mesma marca que procurar uma a uma (a primeira ganha, espaços e maiúsculas iguais)", diffs.Count == 0, string.Join(" | ", diffs));
        check("Marcados: nome vazio ou sem índice não encontra nada", PlayerMatch.Find(index, "  ") == null && PlayerMatch.Find<Flag>(null!, "x") == null, "");

        // 20 000 marcas e 500 servidores com 20 jogadores cada: antes perto de um minuto, agora uma fração de segundo
        var big = Enumerable.Range(0, 20_000).Select(i => new Flag { N = i, Name = $"jogador {i:00000}", Persona = i % 3 == 0 ? $"persona_{i}" : null }).ToList();
        var sw = Stopwatch.StartNew();
        var bigIndex = PlayerMatch.Index(big, f => new[] { f.Name, f.Persona });
        var found = 0;
        for (var i = 0; i < 10_000; i++) if (PlayerMatch.Find(bigIndex, i % 7 == 0 ? $"JOGADOR  {i:00000}" : $"anon {i}") != null) found++;
        sw.Stop();
        check("Marcados: 20 000 marcas e 10 000 jogadores em menos de 1 s", sw.ElapsedMilliseconds < 1000 && found == 1429, $"{sw.ElapsedMilliseconds} ms, {found} encontrados");

        var players2 = Src("Views", "MainWindow.Players.cs");
        check("Marcados: FlagFor usa o índice, feito de novo quando a lista muda e em cada gravação",
            players2.Contains("PlayerMatch.Find(_flagIndex, name)") && players2.Contains("_flags.CollectionChanged += (_, _) => _flagIndex = null")
            && Regex.IsMatch(players2, @"void SaveFlags\(\)\s*\{[^}]*_flagIndex = null"), "");
    }

    // ---------------- Esconder nomes: todas as contas numa só regex, com o mesmo resultado que uma a uma
    static void EsconderNomes(Action<string, bool, string> check)
    {
        var pattern = typeof(MainWindow).GetMethod("LoginsPattern", Any);
        Regex? Pattern(IEnumerable<string> l) => pattern?.Invoke(null, new object[] { l }) as Regex;
        string OneByOne(string text, IEnumerable<string> logins)
        {
            foreach (var login in logins.Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.OrdinalIgnoreCase))
                text = Regex.Replace(text, @"(?<![\w])" + Regex.Escape(login) + @"(?![\w])", "•••", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return text;
        }
        var logins = new[] { "bob", "bob_alt", "Alt2", "x", "smurf_01", "smurf_012", "", " " };
        var texts = new[] { "Logged in to bob_alt (bob).", "BOB and Bob_Alt and xbob, bob2, x.", "smurf_012 smurf_01 smurf_0123", "nothing here", "alt2-alt2_x" };
        var p = Pattern(logins);
        var bad = texts.Where(t => p == null || p.Replace(t, "•••") != OneByOne(t, logins)).ToList();
        check("Esconder nomes: uma regex com todos os logins tapa o mesmo que uma por login", pattern != null && bad.Count == 0, string.Join(" | ", bad));
        check("Esconder nomes: sem logins não há regex", pattern != null && Pattern(new[] { "", " " }) == null, "");

        var many = Enumerable.Range(0, 1000).Select(i => $"conta_alt{i:0000}").ToList();
        var sw = Stopwatch.StartNew();
        var big = Pattern(many);
        var hidden = 0;
        for (var i = 0; i < 600; i++) if (big!.Replace($"Switched to conta_alt{i:0000} on 203.0.113.{i % 250}.", "•••").Contains("•••")) hidden++;
        sw.Stop();
        check("Esconder nomes: 1 000 contas e as 600 linhas do Log em menos de 1 s", hidden == 600 && sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms, {hidden}");
        check("Esconder nomes: MaskLog usa a regex guardada, feita de novo só quando os logins mudam",
            Src("Views", "MainWindow.Window.cs").Contains("if (LoginMask() is Regex logins) text = logins.Replace(text, \"•••\");"), "");
    }

    // ---------------- Log: escrever uma linha não abre o ficheiro para ler
    static void LogRapido(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "log");
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, "registo.log");
        File.WriteAllText(f, new string('x', 1_000_000));
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 300; i++) Paths.AppendNoLink(f, $"2026-12-04 21:00:00 [Info] linha {i}\r\n", tmp);
        sw.Stop();
        var text = File.ReadAllText(f);
        check("Log: 300 linhas num ficheiro de 1 MB em menos de 1,5 s (antes ~10 ms cada com o antivírus)", sw.ElapsedMilliseconds < 1500, $"{sw.ElapsedMilliseconds} ms");
        check("Log: as linhas ficam no fim, por ordem, sem BOM", text.EndsWith("linha 299\r\n") && text.Contains("x2026-12-04 21:00:00 [Info] linha 0\r\n") && File.ReadAllBytes(f)[0] == (byte)'x', "");

        var other = Path.Combine(dir, "outro.txt");
        File.WriteAllText(other, "antes");
        var link = Path.Combine(dir, "ligado.log");
        if (CreateHardLinkW(link, other, IntPtr.Zero))
        {
            var refused = false;
            try { Paths.AppendNoLink(link, "não\r\n", tmp); } catch (IOException) { refused = true; }
            check("Log: um hard link é recusado e o outro ficheiro fica como estava", refused && File.ReadAllText(other) == "antes", File.ReadAllText(other));
        }
        else Console.WriteLine("SALTO Log: hard link (não foi possível criar)");
        Paths.ReadOnly = true;
        try
        {
            var threw = false;
            try { Paths.AppendNoLink(f, "x", tmp); } catch (IOException) { threw = true; }
            check("Log: em só leitura nada se escreve", threw, "");
        }
        finally { Paths.ReadOnly = false; }

        var util = Src("Core", "Util.cs");
        check("Log: Write escreve com AppendNoLink e só verifica o .old ao rodar", util.Contains("Paths.AppendNoLink(path, lines + Line(e));")
            && !util.Contains("System.IO.File.AppendAllText(path, lines + Line(e));") && Log.MaxBytes == 2_000_000, "");
    }

    // ---------------- Tetos: cópias .broken, cópias do localconfig.vdf, históricos maiores que o teto
    static void Tetos(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "tetos");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "servers.json");
        for (var i = 0; i < 8; i++) File.WriteAllText($"{file}{AppIds.Files.BrokenMark}2026010{i}-120000", "velho");
        File.WriteAllText(file, "{ partido");
        Store.Load(file, () => new List<int>());
        var broken = Directory.GetFiles(dir, "servers.json" + AppIds.Files.BrokenMark + "*").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        check($"Tetos: um ficheiro estragado guarda só as {Store.MaxBroken} cópias .broken mais novas", broken.Count == Store.MaxBroken
            && !broken.Any(n => n!.EndsWith("20260100-120000")) && !broken.Any(n => n!.EndsWith("20260102-120000")), string.Join(", ", broken));
        // Uma cópia que não escreve (--restore numa pasta que outros mudam): um ficheiro estragado de propósito não dá cópia nem limpeza ali
        var ro = Path.Combine(tmp, "so-leitura");
        Directory.CreateDirectory(ro);
        var roFile = Path.Combine(ro, "servers.json");
        for (var i = 0; i < 8; i++) File.WriteAllText($"{roFile}{AppIds.Files.BrokenMark}2026010{i}-120000", "velho");
        File.WriteAllText(roFile, "{ partido");
        Paths.ReadOnly = true;
        try { Store.Load(roFile, () => new List<int>()); }
        finally { Paths.ReadOnly = false; }
        check("Tetos: em só leitura, um ficheiro estragado não deixa cópia .broken nem apaga as antigas",
            Directory.GetFiles(ro, "servers.json" + AppIds.Files.BrokenMark + "*").Length == 8, Directory.GetFiles(ro).Length.ToString());

        var lo = Path.Combine(tmp, "launch-options");
        Directory.CreateDirectory(lo);
        foreach (var acc in new[] { "111", "222" })
            for (var d = 1; d <= 6; d++) File.WriteAllText(Path.Combine(lo, $"{acc}-localconfig-2026120{d}-100000.vdf"), "x");
        File.WriteAllText(Path.Combine(lo, "333-localconfig-20261201-100000.vdf"), "x");
        File.WriteAllText(Path.Combine(lo, "outra-coisa.txt"), "x");
        var removed = Cs2LaunchOptions.PruneBackups(lo);
        var left = Directory.GetFiles(lo).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var want = new[] { "111-localconfig-20261201-100000.vdf", "111-localconfig-20261205-100000.vdf", "111-localconfig-20261206-100000.vdf",
            "222-localconfig-20261201-100000.vdf", "222-localconfig-20261205-100000.vdf", "222-localconfig-20261206-100000.vdf",
            "333-localconfig-20261201-100000.vdf", "outra-coisa.txt" };
        check("Tetos: as cópias do localconfig.vdf ficam na primeira e nas 2 mais novas de cada conta", removed == 6 && left.SequenceEqual(want), string.Join(", ", left));
        check("Tetos: ApplyAll limpa as cópias depois de escrever", Src("Core", "Steam", "LaunchOptions.cs").Contains("if (results.Any(r => r.Changed)) PruneBackups(backupDir);"), "");

        var ach = Path.Combine(dir, "achievements-history.json");
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Store.Save(ach, new AchievementHistory { Entries = Enumerable.Range(0, 900).Select(i => new HistoryEntry { Id = "e" + i, Utc = start.AddMinutes(i), AppId = 730 }).ToList() });
        var h = AchievementHistory.Load(ach);
        check("Tetos: o histórico das conquistas lido de um ficheiro com 900 fica nos 500 mais novos", h.Entries.Count == AchievementHistory.Max
            && h.Entries[0].Id == "e899" && h.Entries.All(e => e.Utc >= start.AddMinutes(400)), $"{h.Entries.Count}");

        var net = Path.Combine(dir, NetworkHistory.FileName);
        Store.Save(net, new NetworkHistory { Runs = Enumerable.Range(0, 300).Select(i => new NetRun { Utc = start.AddMinutes(-i) }).ToList() });
        var nh = NetworkHistory.Load(net);
        check("Tetos: o histórico do Network test lido de um ficheiro com 300 fica nos 20 primeiros", nh.Runs.Count == NetworkHistory.Max && nh.Runs[0].Utc == start, $"{nh.Runs.Count}");

        var ips = Enumerable.Range(0, 1000).Select(i => new IpHistoryEntry { Time = start.AddMinutes(i), Ip = $"198.51.100.{i % 250}" }).Append(null!).ToList();
        var recent = IpHistoryEntry.Recent(ips);
        check("Tetos: Previous IPs com 1 000 no settings.json fica nos 30 mais novos, o mais novo primeiro", recent.Count == IpHistoryEntry.Max
            && recent[0].Time == start.AddMinutes(999) && recent[^1].Time == start.AddMinutes(970), "");
        check("Tetos: a janela corta o Previous IPs ao abrir, não só na próxima troca",
            Src("MainWindow.xaml.cs").Contains("_s.IpHistory = IpHistoryEntry.Recent(_s.IpHistory);"), "");
    }

    // ---------------- Cópia de segurança de quem tem muito: feita e restaurável
    static void CopiaGrande(Action<string, bool, string> check, string tmp)
    {
        var src = Path.Combine(tmp, "dados-grandes");
        Directory.CreateDirectory(src);
        Store.Save(Path.Combine(src, "flags.json"), Enumerable.Range(0, 20_000).Select(i => new PlayerFlag { Name = $"jogador {i:00000}", Label = "Cheater", Color = PlayerFlag.Colors[1],
            SteamId = i % 2 == 0 ? (76561198000000000L + i).ToString() : null, Added = new DateTime(2026, 12, 1) }).ToList());
        Store.Save(Path.Combine(src, "servers.json"), Enumerable.Range(0, 6_000).Select(i => new ServerItem { Ip = $"203.0.113.{i % 250 + 1}", Port = 27015 + i / 250, Label = "s" + i }).ToList());
        Store.Save(Path.Combine(src, "accounts.json"), Enumerable.Range(0, 1_500).ToDictionary(i => (76561198000000000L + i).ToString(), i => new AccountMeta { Note = "nota " + i, Tags = "alt" }));
        var zip = Path.Combine(tmp, "copia-grande.zip");
        var parts = SettingsBackup.Export(src, zip, new DateTime(2026, 12, 4, 12, 0, 0));
        var plan = SettingsBackup.Inspect(zip);
        int Count(string id) => plan.Parts.FirstOrDefault(p => p.Id == id)?.Count ?? -1;
        check("Cópia: 20 000 marcados, 6 000 servidores e 1 500 contas fazem-se e restauram-se", plan.Ok && plan.Problems.Count == 0
            && Count("flags") == 20_000 && Count("servers") == 6_000 && Count("accounts") == 1_500, string.Join(" | ", plan.Problems) + " " + string.Join(",", parts.Select(p => p.Id + "=" + p.Count)));
    }

    // ---------------- Avisos: os cooldowns que acabam no mesmo segundo dão um aviso
    static void Avisos(Action<string, bool, string> check)
    {
        var text = typeof(MainWindow).GetMethod("CooldownsEndedText", Any);
        string T(params string[] names) => text?.Invoke(null, new object[] { names }) as string ?? "";
        check("Avisos: um cooldown que acaba diz o nome da conta", T("orbit") == "The cooldown for orbit has ended.", T("orbit"));
        check("Avisos: cinco cooldowns que acabam juntos são um aviso com o número e os primeiros nomes",
            T("a", "b", "c", "d", "e") == "5 accounts are out of cooldown: a, b, c, …." && T("a", "b") == "2 accounts are out of cooldown: a, b.", T("a", "b", "c", "d", "e"));
        // Quedas em série: da 3.ª em 10 min, um aviso com contador; uma queda sem bloqueio confirmado avisa sempre
        var series = new DropSeries();
        var t0 = new DateTime(2026, 12, 4, 21, 0, 0);
        var kinds = Enumerable.Range(0, 20).Select(i => DropSeries.NoticeFor(series.Drop(t0.AddSeconds(30 * i)), true)).ToList();
        check("Avisos: 20 quedas em 10 min dão 2 alarmes, 1 contador e nada mais", kinds.Count(k => k == DropNotice.Full) == 2 && kinds.Count(k => k == DropNotice.Counter) == 1
            && kinds.Skip(3).All(k => k == DropNotice.Quiet), string.Join(",", kinds));
        check("Avisos: dentro da série não há \"Protection is back.\"; fora dela há", !DropSeries.TellBack(series.InSeries(t0.AddMinutes(10))) && DropSeries.TellBack(new DropSeries().InSeries(t0)), "");
        check("Avisos: 10 min sem quedas e a próxima volta a ser um alarme", DropSeries.NoticeFor(series.Drop(t0.AddMinutes(9.5 + 10.1)), true) == DropNotice.Full, series.Count.ToString());
        check("Avisos: uma queda sem bloqueio confirmado é sempre um alarme", DropSeries.NoticeFor(7, false) == DropNotice.Full, "");
        var counter = typeof(MainWindow).GetMethod("DropCounterText", Any)?.Invoke(null, new object[] { 3, true }) as string;
        check("Avisos: o contador diz quantas e que fica bloqueado", counter == "The phone connection keeps dropping: 3 times in 10 minutes. Servers and CS2 stay blocked while it's away.", counter ?? "");

        // Notificações do Windows: até 6 por hora, o mesmo texto no máximo 1 vez em 10 min
        var gate = new BalloonGate();
        var shown = Enumerable.Range(0, 20).Count(i => gate.Allow("texto " + i, t0.AddMinutes(i)));
        var same = new BalloonGate();
        var sameShown = new[] { 0, 2, 5, 11 }.Count(m => same.Allow("Protection is back.", t0.AddMinutes(m)));
        check("Avisos: no máximo 6 notificações do Windows por hora, e voltam depois da hora", shown == BalloonGate.PerHour && gate.Allow("depois", t0.AddMinutes(61)), shown.ToString());
        check("Avisos: o mesmo texto só uma vez em 10 min", sameShown == 2, sameShown.ToString());
        var protection = Src("Views", "MainWindow.Protection.cs");
        check("Avisos: ApplyReport decide pela série e o Toast passa pelo teto do Windows", protection.Contains("switch (DropSeries.NoticeFor(n, safe))")
            && protection.Contains("DropSeries.TellBack(_dropSeries.InSeries(DateTime.Now))") && Src("Views", "MainWindow.Feedback.cs").Contains("_balloons.Allow(text, DateTime.Now)"), "");

        // Teto de marcados: 50 000, o mesmo que a cópia de segurança restaura
        var players = Src("Views", "MainWindow.Players.cs");
        check("Marcados: teto de 50 000 com aviso, o mesmo da cópia de segurança", PlayerFlag.Max == 50_000 && PlayerFlag.Max == SettingsBackup.MaxRows
            && !PlayerFlag.Full(49_999) && PlayerFlag.Full(50_000) && PlayerFlag.FullText().StartsWith("You have 50", StringComparison.Ordinal) && PlayerFlag.FullText().Contains("player flags, the most the app keeps"), PlayerFlag.FullText());
        check("Marcados: os 4 caminhos que acrescentam uma marca perguntam antes se está cheio", Regex.Matches(players, @"FlagsFull\(\)").Count >= 5, "");

        var main = Src("MainWindow.xaml.cs");
        check("Avisos: OnSecond grava e avisa uma vez por segundo, não uma vez por conta",
            Regex.IsMatch(main, @"void OnSecond\(\)\s*\{(?:(?!\n    \}).)*if \(ended.Count == 0\) return;\s*\n(?:(?!\n    \}).)*SaveAccounts\(\);\s*\n\s*Toast\(CooldownsEndedText\(ended\), true\);", RegexOptions.Singleline), "");
    }

    // ---------------- Listas: as que já se fazem só no ecrã continuam assim (Servers e Log)
    static void Listas(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var server = Regex.Match(xaml, @"<ListBox x:Name=""ServerList""[^>]*>").Value;
        check("Listas: Servers faz só as linhas à vista (virtualização com reciclagem)", server.Contains("VirtualizingPanel.IsVirtualizing=\"True\"")
            && server.Contains("VirtualizingPanel.VirtualizationMode=\"Recycling\"") && !server.Contains("CanContentScroll=\"False\""), server);
        var log = Regex.Match(xaml, @"<ListBox x:Name=""LogList""[^>]*>").Value;
        check("Listas: o Log é uma ListBox sem desligar a virtualização", log.Length > 0 && !log.Contains("IsVirtualizing=\"False\"") && !log.Contains("CanContentScroll=\"False\""), log);
        // nenhuma das duas dentro de um ScrollViewer da página (aí faria todas as linhas)
        bool InsideScroll(string name)
        {
            var at = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
            var before = xaml[..at];
            var page = before.LastIndexOf("<Grid x:Name=\"Page", StringComparison.Ordinal);
            var chunk = before[page..];
            return Regex.Matches(chunk, "<ScrollViewer[ >]").Count > Regex.Matches(chunk, "</ScrollViewer>").Count;
        }
        check("Listas: Servers e Log não estão dentro de um ScrollViewer", !InsideScroll("ServerList") && !InsideScroll("LogList"), "");
        check("Listas: o Log em memória fica nas 600 linhas", Src("MainWindow.xaml.cs").Contains("while (_log.Count > 600) _log.RemoveAt(_log.Count - 1);"), "");
    }
}
