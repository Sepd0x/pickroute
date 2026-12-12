using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Instalação e definições: reinstalar depois de Remove com Keep noutro disco volta ao SRT_Dados desse disco; o que uma instalação
// partida a meio deixou (exe e SRT_Dados vazio, sem registo) mostra os passos; um settings.json que não se leu no arranque diz na
// janela que as mudanças não ficam guardadas; e a lista de relays da Valve com um relay ou pop do tipo errado lê o resto.
static class Correcoes123InstalacaoTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        if (open < 0) return "";
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-123-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    public static void Run(Action<string, bool, string> check)
    {
        ReinstalarNoutroDisco(check);
        PcDa121(check);
        SettingsPorLer(check);
        ListaDaValve(check);
        SmartAppControl(check);
    }

    // ------------------------------------------------------------ A cópia de instalação recusada à primeira pelo Windows

    // O Smart App Control recusa à primeira um ficheiro novo (4580/4581) e deixa-o arrancar segundos depois. O Update já tentava outra
    // vez; a cópia de instalação fazia um só Process.Start e a caixa mandava copiar à mão para Program Files. O Process.Start e a
    // espera vão por delegados: a recusa é uma Win32Exception com o código do Windows.
    static void SmartAppControl(Action<string, bool, string> check)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Path.GetTempPath(), AppIds.ExeName));
        var lines = new List<string>();
        void Note(LogEntry e) { lock (lines) lines.Add(e.Text); }
        Log.Added += Note;
        try
        {
            // Recusado duas vezes, à terceira arranca
            int calls = 0;
            var waits = new List<TimeSpan>();
            Installer.StartAgainIfBlocked(psi, "Install", _ => ++calls <= 2 ? throw new System.ComponentModel.Win32Exception(4581) : (System.Diagnostics.Process)null, waits.Add);
            var tried = lines.Where(l => l.StartsWith("Install: Windows didn't let", StringComparison.Ordinal)).ToList();
            check("Instalação: a cópia recusada pelo Windows à primeira tenta outra vez como o Update, e o Log diz cada recusa, o código e a nova tentativa",
                calls == 3 && waits.SequenceEqual(Updater.BlockedWaits.Take(2)) && tried.Count == 2 && tried.All(l => l.Contains("4581") && l.Contains("Trying again")),
                $"{calls} tentativas, esperas {string.Join(",", waits.Select(w => w.TotalSeconds))} | {string.Join(" | ", tried)}");

            // Outro erro não espera nem tenta outra vez; recusado sempre, lança a última recusa depois de todas as tentativas
            int other = 0, always = 0;
            Exception otherEx = null, alwaysEx = null;
            try { Installer.StartAgainIfBlocked(psi, "Install", _ => { other++; throw new System.ComponentModel.Win32Exception(2); }, _ => { }); }
            catch (Exception ex) { otherEx = ex; }
            lines.Clear();
            try { Installer.StartAgainIfBlocked(psi, "Install", _ => { always++; throw new System.ComponentModel.Win32Exception(4580); }, _ => { }); }
            catch (Exception ex) { alwaysEx = ex; }
            check("Instalação: outro erro não tenta outra vez; uma recusa que fica lança depois de todas as tentativas, com uma linha no Log",
                other == 1 && otherEx != null && !Updater.BlockedByWindows(otherEx) && always == Updater.BlockedWaits.Length + 1 && Updater.BlockedByWindows(alwaysEx)
                && lines.Any(l => l.Contains("also after")), $"{other} {always}");
        }
        finally { Log.Added -= Note; }

        // Lido na fonte: a cópia dos Downloads e o arranque da cópia instalada só correm como admin e com o Windows a sério
        var stage = Body(Src("Program.cs"), "static int StageInstall(");
        var start = Src("Core", "Installer.cs");
        var setup = Src("Views", "SetupWindow.cs");
        var prog = Src("Program.cs");
        check("Instalação: a cópia dos Downloads arranca a de instalação pelo StartAgainIfBlocked, e a caixa de uma recusa que fica não manda copiar à mão",
            stage.Contains("Installer.StartAgainIfBlocked(psi, \"Install\");") && !stage.Contains("Process.Start(psi)")
            && stage.Contains("Updater.BlockedByWindows(ex) ? StageBlockedText(") && !SRT.Program.StageBlockedText(4581).Contains("copy"), "");
        check("Instalação: a cópia instalada arranca pelo mesmo StartAgainIfBlocked, fora da linha da janela nos dois sítios",
            start.Contains("public static void Start(string exe) =>\n        StartAgainIfBlocked(") && setup.Contains("await Task.Run(() => Installer.Start(Exe));")
            && prog.Contains("await Task.Run(() => Installer.Start(r.Exe));") && !prog.Contains("try { Installer.Start(r.Exe); }"), "");
    }

    // ------------------------------------------------------------ Remove com Keep noutro disco e reinstalar

    // Remove com Keep tira a entrada do registo e o exe, mas deixa D:\Program Files\Pickroute\SRT_Dados. Reinstalar ia para o C:, uma
    // instalação nova longe das definições guardadas. Agora o Setup.Existing, sem entrada no registo, procura o SRT_Dados que ficou nos
    // Program Files dos discos fixos. Os discos a sério e o HKLM não se usam aqui: as pastas são temporárias e o "é um sítio de
    // instalação" é dado.
    static void ReinstalarNoutroDisco(Action<string, bool, string> check)
    {
        var tmp = Temp("kept");
        try
        {
            string Home(string disk) => Path.Combine(tmp, disk, "Program Files", AppIds.InstallFolder);
            Directory.CreateDirectory(Path.Combine(Home("C"), AppIds.DataFolder));   // vazio: nada para trazer
            Directory.CreateDirectory(Path.Combine(Home("D"), AppIds.DataFolder));
            File.WriteAllText(Path.Combine(Home("D"), AppIds.DataFolder, AppIds.Files.Settings), "{}");
            Directory.CreateDirectory(Path.Combine(tmp, "E", "Program Files"));   // sem a pasta da app
            var homes = new[] { Home("C"), Home("D"), Path.Combine(tmp, "E", "Program Files", AppIds.InstallFolder) };
            // As pastas temporárias são do utilizador que corre os testes: a verificação de quem pode mudar a pasta (TargetProblem)
            // é dada como boa, tal como o "é um sítio de instalação"
            var found = Setup.Kept(homes, _ => true, _ => null);
            var notHome = Setup.Kept(homes, _ => false);
            var none = Setup.Kept(new[] { Home("C") }, _ => true);
            var from = Path.Combine(tmp, "Downloads");
            Directory.CreateDirectory(from);
            check("Reinstalar depois de Remove com Keep noutro disco: encontra o SRT_Dados que ficou nesse disco (não um vazio, só num sítio de instalação) e só confirma",
                found != null && Installer.SameDir(found, Home("D")) && notHome == null && none == null && !Setup.Needed(from, Home("C"), null, existing: found),
                $"{found} | {notHome} | {none}");
        }
        finally { Drop(tmp); }

        // Lido na fonte: o caminho real precisa do registo da máquina (HKLM) e de discos a sério
        var existing = Body(Src("Core", "Setup.cs"), "public static string Existing(");
        var run = Body(Src("Program.cs"), "static int RunInstall(");
        check("Reinstalar: sem entrada no registo, o Setup.Existing procura o SRT_Dados nos Program Files do sistema e de cada disco fixo, e o RunInstall usa-o",
            existing.Contains("Kept(") && existing.Contains("FixedRoots()") && existing.Contains("Installer.Target") && run.Contains("var existing = Setup.Existing();")
            && run.Contains("var target = existing ?? Installer.Target;"), "");
    }

    // ------------------------------------------------------------ O PC que a 1.2.1 deixou

    // A 1.2.1 deixava o exe nos Program Files e o SRT_Dados vazio, sem entrada no registo nem escolhas guardadas: reinstalar mostra os
    // passos, como numa instalação nova. Com alguma coisa no SRT_Dados continua a ser uma atualização, que só confirma.
    static void PcDa121(Action<string, bool, string> check)
    {
        var tmp = Temp("setup");
        try
        {
            var from = Path.Combine(tmp, "Downloads");
            var target = Path.Combine(tmp, "Program Files", "Pickroute");
            Directory.CreateDirectory(from);
            Directory.CreateDirectory(Path.Combine(target, AppIds.DataFolder));
            File.WriteAllText(Path.Combine(target, AppIds.ExeName), "");
            var broken = Setup.Needed(from, target, null, existing: null);
            var onlyData = Directory.Exists(target) && Setup.Needed(from, target, null) && Setup.EmptyData(target);
            File.WriteAllText(Path.Combine(target, AppIds.DataFolder, AppIds.Files.Settings), "{}");
            var used = Setup.Needed(from, target, null);
            check("Instalar por cima do que a 1.2.1 deixou (exe e SRT_Dados vazio, sem registo): mostra os passos de uma instalação nova; com definições lá só confirma",
                broken && onlyData && !used && Setup.Keeps(target) && !Setup.EmptyData(target), $"{broken} {onlyData} {used}");
        }
        finally { Drop(tmp); }
    }

    // ------------------------------------------------------------ Um settings.json que não se leu no arranque

    // O Store salta as gravações de um ficheiro que não se leu no arranque (outro programa tinha-o aberto). O Log dizia-o uma vez, a
    // janela não, e cada mudança nas definições perdia-se ao reiniciar.
    static void SettingsPorLer(Action<string, bool, string> check)
    {
        var dir = Temp("held");
        try
        {
            var path = Path.Combine(dir, AppIds.Files.Settings);
            File.WriteAllText(path, "{\"Language\":\"en\"}");
            Settings loaded;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                loaded = Store.Load(path, () => new Settings());
            var held = Store.IsHeld(path);
            var before = Store.HeldSaves;
            Store.Save(path, new Settings());
            var skipped = Store.HeldSaves == before + 1 && File.ReadAllText(path).Contains("\"en\"");
            var text = Store.HeldText(path);
            Store.Load(path, () => new Settings());   // lido no arranque seguinte: grava outra vez
            check("Definições: um settings.json que não se leu fica marcado (Store.IsHeld), as gravações saltam-se e o texto diz o ficheiro e o que fazer",
                loaded != null && held && skipped && text.Contains(AppIds.Files.Settings) && text.Contains("close Pickroute and open it again") && !Store.IsHeld(path),
                $"marcado {held}, saltou {skipped}, depois {Store.IsHeld(path)}");
        }
        finally { Drop(dir); }

        // Lido na fonte: o aviso é da janela
        var src = Path.Combine(SecurityTests.Repo(), "src");
        var files = Directory.GetFiles(Path.Combine(src, "Views"), "*.cs").Append(Path.Combine(src, "MainWindow.xaml.cs"))
            .Where(f => !f.EndsWith("MainWindow.Telemetry.cs", StringComparison.OrdinalIgnoreCase));
        var seen = files.Where(f => Regex.IsMatch(File.ReadAllText(f), @"Store\.IsHeld\(Paths\.File\(AppIds\.Files\.Settings\)\)")).Select(f => Path.GetFileName(f)).ToList();
        var main = Src("MainWindow.xaml.cs");
        check("Definições: um settings.json que não se leu no arranque diz na janela, até se fechar, que as mudanças não ficam guardadas (não só no Log)",
            seen.Count > 0 && main.Contains("Toast(Store.HeldText(Paths.File(AppIds.Files.Settings)), Tone.Error)"), string.Join(", ", seen));
    }

    // ------------------------------------------------------------ A lista de relays da Valve

    // Um relay ou um pop com o tipo errado (um número em vez de objeto, ipv4 em número, desc em número, geo em texto, revision em texto)
    // fica de fora ou lê-se como em falta, e o resto da lista lê-se, como um port_range mau. Antes deitava a lista inteira fora.
    static void ListaDaValve(Action<string, bool, string> check)
    {
        static string Sdr(string bad, string revision = "7") =>
            "{\"revision\":" + revision + ",\"pops\":{\"tst\":{\"desc\":\"Test City\",\"geo\":[-9.1,38.7],\"relays\":[{\"ipv4\":\"203.0.113.10\",\"port_range\":[27015,27060]}]},\"bad\":" + bad + "}}";
        var cases = new (string What, string Pop, string Revision)[]
        {
            ("relay em número", "{\"desc\":\"Bad\",\"relays\":[5]}", "7"),
            ("ipv4 em número", "{\"desc\":\"Bad\",\"relays\":[{\"ipv4\":3405803787,\"port_range\":[27015,27060]}]}", "7"),
            ("desc em número", "{\"desc\":7,\"relays\":[{\"ipv4\":\"203.0.113.11\",\"port_range\":[27015,27060]}]}", "7"),
            ("geo em texto", "{\"desc\":\"Bad\",\"geo\":[\"a\",\"b\"],\"relays\":[{\"ipv4\":\"203.0.113.12\",\"port_range\":[27015,27060]}]}", "7"),
            ("pop em texto", "\"x\"", "7"),
            ("revision em texto", "{\"desc\":\"Bad\",\"relays\":[]}", "\"7\""),
        };
        var broke = new List<string>();
        foreach (var (what, pop, revision) in cases)
        {
            try
            {
                var cfg = Regions.Parse(Sdr(pop, revision), DateTime.UnixEpoch);
                if (!cfg.Pops.Any(p => p.Code == "tst")) broke.Add(what + ": a cidade boa saiu");
            }
            catch (Exception ex) { broke.Add(what + ": " + ex.GetType().Name); }
        }
        check("Regiões: um relay ou pop com o tipo errado fica de fora e o resto da lista da Valve lê-se", broke.Count == 0, string.Join(" | ", broke));

        // O que fica de cada caso: o relay em número conta como deixado de fora, o desc em número dá o código, a geo em texto dá 0,0
        var desc = Regions.Parse(Sdr("{\"desc\":7,\"relays\":[{\"ipv4\":\"203.0.113.11\",\"port_range\":[27015,27060]}]}"), DateTime.UnixEpoch).Pops.FirstOrDefault(p => p.Code == "bad");
        var geo = Regions.Parse(Sdr("{\"desc\":\"Bad\",\"geo\":[\"a\",\"b\"],\"relays\":[{\"ipv4\":\"203.0.113.12\",\"port_range\":[27015,27060]}]}"), DateTime.UnixEpoch).Pops.FirstOrDefault(p => p.Code == "bad");
        var relay = Regions.Parse(Sdr("{\"desc\":\"Bad\",\"relays\":[5]}"), DateTime.UnixEpoch);
        check("Regiões: um desc de outro tipo dá o código do pop, uma geo de outro tipo fica 0,0 com os relays, um relay em número conta nos deixados de fora",
            desc?.Desc == "bad" && geo != null && geo.Lon == 0 && geo.Lat == 0 && geo.Relays.Count == 1 && relay.IgnoredRelays == 1 && relay.Pops.All(p => p.Code != "bad"),
            $"desc {desc?.Desc}, geo {geo?.Lon},{geo?.Lat}, deixados {relay.IgnoredRelays}");
    }
}
