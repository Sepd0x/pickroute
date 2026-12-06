using System.Diagnostics;
using System.IO;
using SRT;
using SRT.Core;

// Limpeza da Steam (src/Core/Steam/SteamCleanup.cs) numa pasta Steam falsa: só a lista fechada entra (appcache, depotcache, logs, dumps,
// htmlcache do LocalAppData, steamapps\shadercache de cada biblioteca); userdata, config, os jogos, workshop e downloading nunca; com a
// Steam aberta nada se mexe; links e junções no caminho ou lá dentro são recusados, também os que aparecem depois da pré-visualização.
// A Reciclagem é trocada por uma pasta "lixo" do teste: a verdadeira nunca recebe nada daqui.
static class LimpezaSteamTests
{
    static bool Mklink(string args, string made)
    {
        var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c mklink " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
        p.WaitForExit(10000);
        return p.ExitCode == 0 && Directory.Exists(made);
    }

    static void Put(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, new byte[bytes]);
    }

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-limpeza-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            ListaFechada(check, Path.Combine(tmp, "a"));
            SteamAberta(check, Path.Combine(tmp, "b"));
            Limpa(check, Path.Combine(tmp, "c"));
            Ligacoes(check, Path.Combine(tmp, "d"));
            Regras(check);
            Reciclagem(check);
            Pagina(check);
            Raiz(check, Path.Combine(tmp, "e"));
        }
        finally { try { SRT.Program.DeleteTree(tmp); } catch { } }
    }

    /// <summary>Uma Steam falsa com tudo: o que pode sair e o que nunca sai. Devolve a pasta da Steam, a do LocalAppData e a 2.ª biblioteca.</summary>
    static (string Steam, string Local, string Lib) Falsa(string root)
    {
        var steam = Path.Combine(root, "Steam");
        var local = Path.Combine(root, "Local", "Steam");
        var lib = Path.Combine(root, "Jogos");
        Put(Path.Combine(steam, "appcache", "httpcache", "3f", "a.bin"), 1000);
        Put(Path.Combine(steam, "appcache", "librarycache", "730_header.jpg"), 500);
        Put(Path.Combine(steam, "appcache", "appinfo.vdf"), 250);
        Put(Path.Combine(steam, "depotcache", "731_1.manifest"), 300);
        Put(Path.Combine(steam, "logs", "content_log.txt"), 120);
        Put(Path.Combine(steam, "dumps", "crash_steam.mdmp"), 4000);
        Put(Path.Combine(steam, "steamapps", "shadercache", "730", "fozpipelinesv6", "steamapp_pipeline_cache.foz"), 2048);
        Put(Path.Combine(lib, "steamapps", "shadercache", "570", "x.foz"), 64);
        Put(Path.Combine(local, "htmlcache", "Default", "Cache", "Cache_Data", "f_000001"), 700);
        // o que nunca sai
        Put(Path.Combine(steam, "userdata", "12345", "730", "local", "cfg", "cs2_user_keys.vcfg"), 10);
        Put(Path.Combine(steam, "userdata", "12345", "730", "remote", "save.dat"), 10);
        Put(Path.Combine(steam, "config", "loginusers.vdf"), 10);
        Put(Path.Combine(steam, "config", "htmlcache", "Cookies"), 10);
        Put(Path.Combine(steam, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "pak01_000.vpk"), 10);
        Put(Path.Combine(steam, "steamapps", "workshop", "content", "730", "1", "map.vpk"), 10);
        Put(Path.Combine(steam, "steamapps", "downloading", "730", "part"), 10);
        Put(Path.Combine(steam, "steamapps", "appmanifest_730.acf"), 10);
        Put(Path.Combine(steam, "steam.exe"), 10);
        Put(Path.Combine(lib, "steamapps", "common", "dota 2 beta", "game.vpk"), 10);
        return (steam, local, lib);
    }

    static readonly string[] Nunca =
    {
        @"userdata\12345\730\local\cfg\cs2_user_keys.vcfg", @"userdata\12345\730\remote\save.dat", @"config\loginusers.vdf", @"config\htmlcache\Cookies",
        @"steamapps\common\Counter-Strike Global Offensive\game\csgo\pak01_000.vpk", @"steamapps\workshop\content\730\1\map.vpk",
        @"steamapps\downloading\730\part", @"steamapps\appmanifest_730.acf", "steam.exe",
    };

    static bool NuncaTocados(string steam, string lib) =>
        Nunca.All(r => File.Exists(Path.Combine(steam, r))) && File.Exists(Path.Combine(lib, "steamapps", "common", "dota 2 beta", "game.vpk"));

    /// <summary>A Reciclagem do teste: a pasta vai inteira para "lixo" (como a de verdade, que a muda de sítio no mesmo disco).</summary>
    static Func<string, bool> Lixo(string root, List<string> moved) => p =>
    {
        var bin = Path.Combine(root, "lixo", moved.Count.ToString());
        Directory.CreateDirectory(Path.GetDirectoryName(bin));
        Directory.Move(p, bin);
        moved.Add(p);
        return true;
    };

    static void ListaFechada(Action<string, bool, string> check, string root)
    {
        var (steam, local, lib) = Falsa(root);
        var places = SteamCleanup.Places(steam, local, [steam, lib, @"\\servidor\partilha\Steam", @"..\..\Windows", "relativa", @"C:\a\..\..\Windows"]);
        var names = places.Select(p => Path.GetRelativePath(root, p.Path)).ToList();
        check("Limpeza: os sítios são só os da lista fechada", names.SequenceEqual(new[]
        {
            @"Steam\appcache", @"Steam\logs", @"Steam\dumps", @"Steam\depotcache", @"Steam\steamapps\shadercache", @"Jogos\steamapps\shadercache", @"Local\Steam\htmlcache",
        }), string.Join(", ", names));
        check("Limpeza: uma biblioteca de rede ou relativa fica de fora", places.All(p => p.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)), "");
        check("Limpeza: nunca userdata, config, common, workshop nem downloading", names.All(p =>
            !new[] { "userdata", "config", "common", "workshop", "downloading", "temp" }.Any(n => p.Split(Path.DirectorySeparatorChar).Contains(n, StringComparer.OrdinalIgnoreCase))), "");
        check("Limpeza: sem pasta da Steam não há nada", SteamCleanup.Places(null, local, [lib]).Count == 0 && SteamCleanup.Places("relativa", null, null).Count == 0, "");

        var items = SteamCleanup.Scan(places, _ => true);
        long Size(CleanupKind k) => items.Where(i => i.Kind == k).Sum(i => i.Bytes);
        check("Limpeza: a pré-visualização mede cada pasta", Size(CleanupKind.Appcache) == 1750 && Size(CleanupKind.Depotcache) == 300 && Size(CleanupKind.Logs) == 120
            && Size(CleanupKind.Dumps) == 4000 && Size(CleanupKind.ShaderCache) == 2112 && Size(CleanupKind.WebCache) == 700
            && items.Single(i => i.Kind == CleanupKind.Appcache).Files == 3, string.Join(", ", items.Select(i => i.Kind + "=" + i.Bytes)));
        check("Limpeza: todas podem ir (disco fixo, sem links)", items.Count == 7 && items.All(i => i.CanGo), string.Join(", ", items.Select(i => i.Refused)));
        check("Limpeza: medir não mexe em nada", Directory.Exists(Path.Combine(steam, "appcache")) && NuncaTocados(steam, lib), "");

        // uma pasta que não existe não aparece
        SRT.Program.DeleteTree(Path.Combine(steam, "depotcache"));
        check("Limpeza: uma pasta que não está lá não aparece", !SteamCleanup.Scan(places, _ => true).Any(i => i.Kind == CleanupKind.Depotcache), "");

        // noutro disco sem Reciclagem: recusada na pré-visualização e outra vez ao limpar
        var fora = SteamCleanup.Scan(places, _ => false);
        check("Limpeza: fora de um disco fixo é recusada", fora.All(i => i.Refused == SteamCleanup.NoRecycleBin), "");
        var moved = new List<string>();
        var r = SteamCleanup.Run(items.Where(i => i.Kind == CleanupKind.Logs), () => true, Lixo(root, moved), _ => false);
        check("Limpeza: o disco é visto outra vez antes de mover", r.Moved == 0 && moved.Count == 0 && r.Left.Single().Why == SteamCleanup.NoRecycleBin
            && Directory.Exists(Path.Combine(steam, "logs")), "");
    }

    static void SteamAberta(Action<string, bool, string> check, string root)
    {
        var (steam, local, lib) = Falsa(root);
        var items = SteamCleanup.Scan(SteamCleanup.Places(steam, local, [lib]), _ => true);
        var moved = new List<string>();
        var r = SteamCleanup.Run(items, () => false, Lixo(root, moved), _ => true);
        check("Limpeza: com a Steam aberta nada sai", r.SteamOpen && r.Moved == 0 && moved.Count == 0 && r.Left.Count == items.Count
            && r.Left.All(l => l.Why == SteamCleanup.SteamIsOpen) && items.All(i => Directory.Exists(i.Path)), "");
        check("Limpeza: sem quem diga se a Steam está fechada, nada sai", SteamCleanup.Run(items, null, Lixo(root, moved), _ => true).SteamOpen && moved.Count == 0, "");

        // a Steam abre durante a medição da primeira pasta (a 3.ª pergunta, logo antes da ida para a Reciclagem): nada sai
        var asks = 0;
        r = SteamCleanup.Run(items, () => ++asks <= 2, Lixo(root, moved), _ => true);
        check("Limpeza: a Steam que abre enquanto a pasta é medida deixa-a onde está", r.Moved == 0 && moved.Count == 0 && r.Left.Count == items.Count
            && r.Left.All(l => l.Why == SteamCleanup.SteamIsOpen) && items.All(i => Directory.Exists(i.Path)), $"{r.Moved} {r.Left.Count}");
        var code = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Steam", "SteamCleanup.cs")).Replace("\r\n", "\n");
        int link = code.IndexOf("if (LinkOnTheWay(item.Path)) { left.Add((item, LinkOnPath)); continue; }\n                // Measuring", StringComparison.Ordinal),
            again = code.IndexOf("if (!steamClosed()) { left.Add((item, SteamIsOpen)); continue; }\n                gone = recycle(item.Path);", StringComparison.Ordinal);
        check("Limpeza: a Steam é vista outra vez depois da medição, logo antes da Reciclagem", link > 0 && again > link
            && again > code.IndexOf("var (bytes, _, links) = Measure(item.Path);", StringComparison.Ordinal), "");

        // a Steam abre a meio: a primeira sai, o resto fica
        asks = 0;
        r = SteamCleanup.Run(items, () => ++asks <= 3, Lixo(root, moved), _ => true);
        check("Limpeza: a Steam que abre a meio para o resto", r.Moved == 1 && moved.Count == 1 && r.Left.Count == items.Count - 1
            && r.Left.All(l => l.Why == SteamCleanup.SteamIsOpen) && NuncaTocados(steam, lib), $"{r.Moved} {r.Left.Count}");
    }

    static void Limpa(Action<string, bool, string> check, string root)
    {
        var (steam, local, lib) = Falsa(root);
        var items = SteamCleanup.Scan(SteamCleanup.Places(steam, local, [lib]), _ => true);
        var picked = items.Where(i => SteamCleanup.OnByDefault(i.Kind)).ToList();
        check("Limpeza: de origem só appcache, logs e dumps", picked.Select(i => i.Kind).SequenceEqual(new[] { CleanupKind.Appcache, CleanupKind.Logs, CleanupKind.Dumps }), "");
        var moved = new List<string>();
        var r = SteamCleanup.Run(picked, () => true, Lixo(root, moved), _ => true);
        check("Limpeza: só as escolhidas vão para a Reciclagem", r.Moved == 3 && r.MovedBytes == 1750 + 120 + 4000 && r.Left.Count == 0
            && !Directory.Exists(Path.Combine(steam, "appcache")) && !Directory.Exists(Path.Combine(steam, "logs")) && !Directory.Exists(Path.Combine(steam, "dumps"))
            && Directory.Exists(Path.Combine(steam, "depotcache")) && Directory.Exists(Path.Combine(local, "htmlcache"))
            && Directory.Exists(Path.Combine(steam, "steamapps", "shadercache")), $"{r.Moved} {r.MovedBytes}");
        check("Limpeza: na Reciclagem ficam inteiras", File.Exists(Path.Combine(root, "lixo", "0", "httpcache", "3f", "a.bin")) && File.Exists(Path.Combine(root, "lixo", "2", "crash_steam.mdmp")), "");
        check("Limpeza: saves, configs, userdata e jogos ficam", NuncaTocados(steam, lib) && File.Exists(Path.Combine(steam, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "pak01_000.vpk")), "");

        // o resto, e outra vez: o que já saiu diz que não está lá
        r = SteamCleanup.Run(items, () => true, Lixo(root, moved), _ => true);
        check("Limpeza: o resto sai e o que já saiu não volta a contar", r.Moved == 4 && r.Left.Count == 3 && r.Left.All(l => l.Why == SteamCleanup.NotThere) && NuncaTocados(steam, lib),
            string.Join(", ", r.Left.Select(l => l.Why)));

        // a Reciclagem que falha (um ficheiro aberto, ou "não" na pergunta do Windows): fica, e diz porquê
        Put(Path.Combine(steam, "logs", "x.txt"), 5);
        var logs = SteamCleanup.Scan(SteamCleanup.Places(steam, local, []), _ => true).Where(i => i.Kind == CleanupKind.Logs);
        r = SteamCleanup.Run(logs, () => true, _ => false, _ => true);
        check("Limpeza: o que o Windows não mexeu fica e diz porquê", r.Moved == 0 && r.Left.Single().Why == SteamCleanup.NotMoved && File.Exists(Path.Combine(steam, "logs", "x.txt")), "");
        r = SteamCleanup.Run(logs, () => true, _ => throw new IOException("em uso"), _ => true);
        check("Limpeza: um erro ao mover não parte nada", r.Moved == 0 && r.Left.Single().Why == SteamCleanup.NotMoved, "");
    }

    static void Ligacoes(Action<string, bool, string> check, string root)
    {
        var (steam, local, lib) = Falsa(root);
        var fora = Path.Combine(root, "fora");
        Put(Path.Combine(fora, "importante.txt"), 50);

        // uma junção dentro de appcache: a pasta é recusada e o alvo fica
        var j = Path.Combine(steam, "appcache", "junc");
        var made = Mklink($"/J \"{j}\" \"{fora}\"", j);
        var items = SteamCleanup.Scan(SteamCleanup.Places(steam, local, [lib]), _ => true);
        var app = items.Single(i => i.Kind == CleanupKind.Appcache);
        check("Limpeza: uma junção lá dentro recusa a pasta", made && app.Refused == SteamCleanup.LinkInside && app.Bytes == 1750, app.Refused);
        var moved = new List<string>();
        var r = SteamCleanup.Run([app], () => true, Lixo(root, moved), _ => true);
        check("Limpeza: a recusada não sai e o alvo fica", r.Moved == 0 && moved.Count == 0 && File.Exists(Path.Combine(fora, "importante.txt")) && Directory.Exists(j), "");

        // a junção aparece depois da pré-visualização: vista outra vez antes de mover
        var logs = items.Single(i => i.Kind == CleanupKind.Logs);
        var jl = Path.Combine(steam, "logs", "depois");
        Mklink($"/J \"{jl}\" \"{fora}\"", jl);
        r = SteamCleanup.Run([logs], () => true, Lixo(root, moved), _ => true);
        check("Limpeza: uma junção que aparece depois também recusa", logs.CanGo && r.Moved == 0 && r.Left.Single().Why == SteamCleanup.LinkInside && Directory.Exists(Path.Combine(steam, "logs")), "");

        // a pasta da lista é ela própria uma junção (dumps trocada por uma junção para fora)
        SRT.Program.DeleteTree(Path.Combine(steam, "dumps"));
        var jd = Path.Combine(steam, "dumps");
        Mklink($"/J \"{jd}\" \"{fora}\"", jd);
        var dumps = SteamCleanup.Scan(SteamCleanup.Places(steam, local, []), _ => true).Single(i => i.Kind == CleanupKind.Dumps);
        check("Limpeza: uma pasta da lista que é junção é recusada", dumps.Refused == SteamCleanup.LinkOnPath, dumps.Refused);
        r = SteamCleanup.Run([dumps with { Refused = null }], () => true, Lixo(root, moved), _ => true);
        check("Limpeza: mesmo dada como boa, a junção não sai", r.Moved == 0 && moved.Count == 0 && File.Exists(Path.Combine(fora, "importante.txt")) && Directory.Exists(jd), "");

        // a pasta da Steam por uma junção (Steam mudada de disco com uma junção): tudo recusado, nada seguido
        var steamJ = Path.Combine(root, "SteamJunc");
        Mklink($"/J \"{steamJ}\" \"{steam}\"", steamJ);
        var viaJ = SteamCleanup.Scan(SteamCleanup.Places(steamJ, null, []), _ => true);
        check("Limpeza: pela pasta da Steam numa junção tudo é recusado", viaJ.Count > 0 && viaJ.All(i => i.Refused == SteamCleanup.LinkOnPath), string.Join(", ", viaJ.Select(i => i.Refused)));
        r = SteamCleanup.Run(viaJ.Select(i => i with { Refused = null }), () => true, Lixo(root, moved), _ => true);
        check("Limpeza: pela junção da Steam nada sai", r.Moved == 0 && moved.Count == 0, "");

        // um link simbólico (precisa de admin ou do modo de programador)
        var sl = Path.Combine(steam, "depotcache", "sym");
        if (!Mklink($"/D \"{sl}\" \"{fora}\"", sl)) Console.WriteLine("SALTO Limpeza: link simbólico (precisa de admin ou do modo de programador)");
        else
        {
            var dep = SteamCleanup.Scan(SteamCleanup.Places(steam, null, []), _ => true).Single(i => i.Kind == CleanupKind.Depotcache);
            check("Limpeza: um link simbólico lá dentro recusa a pasta", dep.Refused == SteamCleanup.LinkInside, dep.Refused);
        }

        // entre a verificação e a mudança para a Reciclagem, um programa sem admin troca a pasta de cima (a biblioteca, o
        // %LOCALAPPDATA%\Steam) por uma junção: as pastas de cima ficam presas enquanto a pasta sai, e soltam-se a seguir
        var shader = Path.Combine(lib, "steamapps", "shadercache");
        Put(Path.Combine(shader, "a.bin"), 10);
        var sc = SteamCleanup.Scan(SteamCleanup.Places(steam, null, [lib]), _ => true).Single(i => i.Kind == CleanupKind.ShaderCache && i.Path.StartsWith(lib, StringComparison.OrdinalIgnoreCase));
        var trocou = new List<string>();
        var bin = Lixo(root, new List<string>());
        r = SteamCleanup.Run([sc], () => true, p =>
        {
            foreach (var cima in new[] { Path.Combine(lib, "steamapps"), lib })
                try { Directory.Move(cima, cima + "-trocada"); trocou.Add(cima); Directory.Move(cima + "-trocada", cima); } catch (IOException) { }
            return bin(p);
        }, _ => true);
        var depois = Path.Combine(lib, "steamapps");
        var solta = false;
        try { Directory.Move(depois, depois + "-x"); Directory.Move(depois + "-x", depois); solta = true; } catch (IOException) { }
        check("Limpeza: as pastas de cima não mudam de nome enquanto a pasta sai", r.Moved == 1 && trocou.Count == 0 && !Directory.Exists(shader), string.Join(", ", trocou));
        check("Limpeza: e soltam-se logo a seguir", solta, "");
        check("Limpeza: HoldAbove recusa um caminho por uma junção", SteamCleanup.HoldAbove(Path.Combine(steamJ, "logs", "x")) == null, "");

        // uma lista mudada à mão: um item que diz Logs mas aponta para userdata não sai
        var userdata = new CleanupItem(CleanupKind.Logs, Path.Combine(steam, "userdata"), 0, 0, null);
        var config = new CleanupItem(CleanupKind.Appcache, Path.Combine(steam, "config"), 0, 0, null);
        var common = new CleanupItem(CleanupKind.ShaderCache, Path.Combine(steam, "steamapps", "common"), 0, 0, null);
        var cfgHtml = new CleanupItem(CleanupKind.WebCache, Path.Combine(steam, "config", "htmlcache"), 0, 0, null);
        r = SteamCleanup.Run([userdata, config, common, cfgHtml], () => true, Lixo(root, moved), _ => true);
        check("Limpeza: um item fora da lista fechada nunca sai", r.Moved == 0 && moved.Count == 0 && NuncaTocados(steam, lib)
            && !SteamCleanup.InClosedList(userdata) && !SteamCleanup.InClosedList(cfgHtml), "");
        // Steam não encontrada: a pasta escolhida à mão só serve se for real até ao fim e tiver um steam.exe a sério
        var pickedJ = Path.Combine(root, "EscolhidaJunc");
        Mklink($"/J \"{pickedJ}\" \"{steam}\"", pickedJ);
        Put(Path.Combine(root, "SemSteam", "x.txt"), 1);
        check("Limpeza: a pasta escolhida à mão tem de ter steam.exe e ser real", SteamCleanup.PickedProblem(steam) == null
            && SteamCleanup.PickedProblem(Path.Combine(root, "SemSteam")) == SteamCleanup.PickedNoSteam
            && SteamCleanup.PickedProblem(Path.Combine(root, "NaoExiste")) == SteamCleanup.PickedNotThere
            && SteamCleanup.PickedProblem(pickedJ) == SteamCleanup.PickedLinked
            && SteamCleanup.PickedProblem(@"\\servidor\partilha\Steam") == SteamCleanup.PickedNotLocal && SteamCleanup.PickedProblem("relativa") == SteamCleanup.PickedNotLocal,
            SteamCleanup.PickedProblem(pickedJ));
        // A pasta escolhida segue a mesma regra que a do Windows: um steam.exe posto numa pasta sem steamapps não chega
        Put(Path.Combine(root, "SoExe", "steam.exe"), 1);
        Put(Path.Combine(root, "SoExe", "logs", "x.txt"), 1);
        check("Limpeza: a pasta escolhida à mão também precisa de steamapps (a regra da raiz da Steam)",
            SteamCleanup.PickedProblem(Path.Combine(root, "SoExe")) == SteamCleanup.PickedNotSteam
            && SteamCleanup.PlacesHere(Path.Combine(root, "SoExe")).All(p => !p.Path.StartsWith(Path.Combine(root, "SoExe"), StringComparison.OrdinalIgnoreCase)), "");
        check("Limpeza: cada motivo da pasta escolhida tem as suas palavras", new[] { SteamCleanup.PickedNotLocal, SteamCleanup.PickedNotThere, SteamCleanup.PickedLinked, SteamCleanup.PickedNoSteam, SteamCleanup.PickedNotSteam }
            .Select(MainWindow.CleanPickedWhy).Distinct().Count() == 5 && MainWindow.CleanPickedWhy(null) == null, "");
        check("Limpeza: os nomes da lista fechada", SteamCleanup.InClosedList(new(CleanupKind.WebCache, Path.Combine(local, "htmlcache"), 0, 0, null))
            && SteamCleanup.InClosedList(new(CleanupKind.ShaderCache, Path.Combine(lib, "steamapps", "shadercache"), 0, 0, null))
            && !SteamCleanup.InClosedList(new(CleanupKind.ShaderCache, Path.Combine(lib, "shadercache"), 0, 0, null)), "");
    }

    /// <summary>
    /// Ataque: a pasta da Steam vem do HKCU (SteamPath), que qualquer programa teu sem admin muda. Com SteamPath = C:\Windows, a lista
    /// dava C:\Windows\Logs marcada de origem, para a Reciclagem como admin. Agora só uma instalação da Steam a sério serve de raiz.
    /// </summary>
    static void Raiz(Action<string, bool, string> check, string root)
    {
        var steam = Path.Combine(root, "Steam");
        Put(Path.Combine(steam, "steam.exe"), 10);
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        var semExe = Path.Combine(root, "SemExe");
        Directory.CreateDirectory(Path.Combine(semExe, "steamapps"));
        Directory.CreateDirectory(Path.Combine(semExe, "logs"));
        var lib = Path.Combine(root, "Lib");
        Directory.CreateDirectory(Path.Combine(lib, "steamapps"));
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        check("Limpeza: uma Steam a sério (steam.exe e steamapps) serve de raiz", SteamCleanup.RealSteam(steam), steam);
        check("Limpeza: uma pasta sem steam.exe não serve de raiz", !SteamCleanup.RealSteam(semExe), "");
        check("Limpeza: C:\\Windows, a raiz do disco, Program Files e o perfil nunca servem de raiz",
            !SteamCleanup.RealSteam(win) && !SteamCleanup.RealSteam(Path.GetPathRoot(win)) && !SteamCleanup.RealSteam(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
            && !SteamCleanup.RealSteam(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "");
        check("Limpeza: uma Steam dentro da pasta do Windows também não (steam.exe posto lá não chega)", !SteamCleanup.RealSteam(steam, windowsDir: root), "");
        // Um SteamPath antigo (a pasta ficou, sem steam.exe) não esconde a pasta escolhida à mão, e sem ela a página oferece o seletor
        check("Limpeza: a pasta antiga sem steam.exe não ganha à escolhida à mão", SteamCleanup.SteamFolder(semExe, steam) == Path.GetFullPath(steam), SteamCleanup.SteamFolder(semExe, steam));
        check("Limpeza: a pasta antiga sem steam.exe e nada escolhido conta como Steam não encontrada (com o seletor)",
            SteamCleanup.SteamFolder(semExe, null) == null && SteamCleanup.SteamFolder(win, null) == null && SteamCleanup.SteamFolder(null, null) == null
            && SteamCleanup.SteamFolder(semExe, semExe) == null, "");
        check("Limpeza: a Steam do Windows, quando é a sério, ganha à escolhida; sem ela, a escolhida serve",
            SteamCleanup.SteamFolder(steam, semExe) == Path.GetFullPath(steam) && SteamCleanup.SteamFolder(null, steam) == Path.GetFullPath(steam), "");
        check("Limpeza: uma biblioteca precisa de steamapps e nunca é uma pasta do Windows ou do sistema",
            SteamCleanup.RealLibrary(lib) && !SteamCleanup.RealLibrary(root) && !SteamCleanup.RealLibrary(win)
            && !SteamCleanup.RealLibrary(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)) && !SteamCleanup.RealLibrary(lib, windowsDir: root), "");
        var code = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Steam", "SteamCleanup.cs"));
        check("Limpeza: a lista deste PC só sai de uma raiz e de bibliotecas a sério",
            code.Contains("if (steam == null || !RealSteam(steam)) return new();") && code.Contains(".Where(l => RealLibrary(l))"), "");
        check("Limpeza: a lista deste PC escolhe a raiz pela mesma regra que a página", code.Contains("var steam = SteamFolder(Steam.InstallDir(), picked);"), "");
    }

    static void Regras(Action<string, bool, string> check)
    {
        var before = Loc.Lang;
        try
        {
            Loc.Init("en");
            check("Limpeza: tamanhos como o Explorador", SteamCleanup.SizeText(0) == "0 KB" && SteamCleanup.SizeText(1) == "1 KB" && SteamCleanup.SizeText(5 * 1024 * 1024 + 300_000) == "5.3 MB"
                && SteamCleanup.SizeText(84L * 1024 * 1024) == "84 MB" && SteamCleanup.SizeText(2_590_000_000) == "2.41 GB", SteamCleanup.SizeText(5 * 1024 * 1024 + 300_000));
        }
        finally { Loc.Init(before); }
        check("Limpeza: o disco C: do Windows é fixo", SteamCleanup.OnFixedDisk(Environment.SystemDirectory) && !SteamCleanup.OnFixedDisk(@"\\servidor\partilha\x"), "");
        check("Limpeza: a Reciclagem verdadeira não mexe em links nem no que não existe", !SteamCleanup.Recycle(Path.Combine(Path.GetTempPath(), "nao-existe-" + Guid.NewGuid().ToString("N"))), "");
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Steam", "SteamCleanup.cs"));
        check("Limpeza: nunca apaga de vez (ALLOWUNDO e o aviso do Windows antes de apagar)", src.Contains("0x40 | 0x10 | 0x4 | 0x4000") && !src.Contains("File.Delete(") && !src.Contains("Directory.Delete("), "");
    }

    /// <summary>
    /// Antes de limpar: o que vai para cada disco contra o espaço livre da Reciclagem desse disco. Se não cabe, o Windows apaga de vez
    /// os itens mais antigos da Reciclagem, por isso a página avisa. A Reciclagem é uma função do teste: a verdadeira nunca é lida aqui.
    /// </summary>
    static void Reciclagem(Action<string, bool, string> check)
    {
        const long G = 1024L * 1024 * 1024;
        var items = new List<CleanupItem>
        {
            new(CleanupKind.Appcache, @"C:\S\appcache", 7 * G, 10, null),
            new(CleanupKind.Logs, @"C:\S\logs", 1 * G, 2, null),
            new(CleanupKind.ShaderCache, @"d:\Jogos\steamapps\shadercache", 3 * G, 5, null),
            new(CleanupKind.Dumps, @"C:\S\dumps", 50 * G, 1, SteamCleanup.LinkInside),
        };
        var asked = new List<string>();
        SteamCleanup.BinRoom? Room(string root, SteamCleanup.BinRoom? c, SteamCleanup.BinRoom? d) { asked.Add(root); return root == @"C:\" ? c : root == @"D:\" ? d : null; }

        var tight = SteamCleanup.BinTooSmall(items, r => Room(r, new(17 * G, 12 * G), new(20 * G, 0)));
        check("Limpeza: 8 GB marcados no C: com 5 GB livres na Reciclagem não cabem", tight.Count == 1 && tight[0] == ("C:", 8 * G, 5 * G),
            string.Join(" | ", tight));
        check("Limpeza: cada disco é visto uma vez, e o D: (minúsculo no caminho) conta à parte", asked.Count == 2 && asked.Contains(@"C:\") && asked.Contains(@"D:\"), string.Join(",", asked));
        check("Limpeza: uma pasta recusada não conta para o espaço", SteamCleanup.BinTooSmall(items, r => Room(r, new(10 * G, 2 * G), null)).Count == 0, "");
        check("Limpeza: exatamente o espaço livre ainda cabe", SteamCleanup.BinTooSmall(items, r => Room(r, new(8 * G, 0), new(3 * G, 0))).Count == 0, "");
        var both = SteamCleanup.BinTooSmall(items, r => Room(r, new(8 * G, 8 * G), new(4 * G, 2 * G)));
        check("Limpeza: os dois discos cheios dizem-se os dois, pela ordem das pastas", both.Count == 2 && both[0].Disk == "C:" && both[1] == ("D:", 3 * G, 2 * G), string.Join(" | ", both));
        check("Limpeza: com mais na Reciclagem do que o máximo, o livre é zero", new SteamCleanup.BinRoom(5 * G, 9 * G).Free == 0
            && SteamCleanup.BinTooSmall([new(CleanupKind.Logs, @"C:\S\logs", 1, 1, null)], _ => new SteamCleanup.BinRoom(5 * G, 9 * G)).Count == 1, "");
        check("Limpeza: Reciclagem desconhecida (ou desligada) não avisa", SteamCleanup.BinTooSmall(items, _ => null).Count == 0
            && SteamCleanup.BinTooSmall(items, _ => throw new InvalidOperationException()).Count == 0 && SteamCleanup.BinTooSmall(null, _ => new(0, 0)).Count == 0, "");
        check("Limpeza: a Reciclagem de uma partilha de rede não se lê", SteamCleanup.BinRoomOf(@"\\servidor\partilha\") == null && SteamCleanup.BinRoomOf(null) == null, "");

        var before = Loc.Lang;
        try
        {
            Loc.Init("en");
            var text = MainWindow.CleanBinText(both);
            check("Limpeza: o aviso diz o disco, o marcado, o livre e o que o Windows faz", text.StartsWith("The ticked folders (8.00 GB) don't fit in the Recycle Bin on C:, which has 0 KB free.\n")
                && text.Contains("\nThe ticked folders (3.00 GB) don't fit in the Recycle Bin on D:, which has 2.00 GB free.\n\n")
                && text.EndsWith("delete the oldest items in the Recycle Bin for good, without asking. Restore anything you want to keep first."), text);
        }
        finally { Loc.Init(before); }

        var code = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Cleanup.cs")).Replace("\r\n", "\n");
        int bin = code.IndexOf("SteamCleanup.BinTooSmall(picked, SteamCleanup.BinRoomOf)", StringComparison.Ordinal), close = code.IndexOf("await Steam.Close(dir: steamDir)", StringComparison.Ordinal);
        check("Limpeza: o aviso da Reciclagem vem antes de fechar a Steam e de mexer, com Continuar ou Cancelar", bin > 0 && close > bin
            && code.Contains("Loc.T(\"Clean anyway\"), Loc.T(\"Cancel\"))) return;"), "");
        check("Limpeza: o que vem marcado de origem não mudou", SteamCleanup.OnByDefault(CleanupKind.Appcache) && SteamCleanup.OnByDefault(CleanupKind.Logs) && SteamCleanup.OnByDefault(CleanupKind.Dumps)
            && !SteamCleanup.OnByDefault(CleanupKind.ShaderCache) && !SteamCleanup.OnByDefault(CleanupKind.WebCache) && !SteamCleanup.OnByDefault(CleanupKind.Depotcache), "");
    }

    /// <summary>A página no grupo Steam: registo, parte, XAML, textos e o DESIGN.md.</summary>
    static void Pagina(Action<string, bool, string> check)
    {
        var e = PageRegistry.Find("Cleanup");
        check("Limpeza: a página no grupo Steam, depois de Achievements, com Accounts", e != null && e.Group == NavGroup.Steam && e.Order == 4 && e.Name == "Steam cleanup"
            && e.Module == "pickroute.accounts" && e.AutomationId == "NavCleanup" && e.Glyph == ((char)0xEA99).ToString() && e.Translated, "");
        // 1.2: parte sua (estava em Accounts); umas definições antigas seguem Accounts (InstaladorTests.cs)
        check("Limpeza: parte sua, ligada como Accounts de origem, e some sem ela", MainWindow.PartOfPage("Cleanup") == AppPart.Cleanup && MainWindow.NavShown(Parts.All, "Cleanup")
            && !MainWindow.NavShown(Parts.All.With(AppPart.Cleanup, false), "Cleanup") && MainWindow.NavShown(Parts.All.With(AppPart.Accounts, false), "Cleanup")
            && !MainWindow.NavShown(new Parts(true, false, true, true), "Cleanup"), "");
        var repo = SecurityTests.Repo();
        string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo }.Concat(p).ToArray())).Replace("\r\n", "\n");
        var nav = Read("src", "Views", "MainWindow.Nav.cs");
        var win = Read("src", "Views", "MainWindow.Window.cs");
        check("Limpeza: PageOf e ShowPage abrem-na", nav.Contains("\"Cleanup\" => PageCleanup") && nav.Contains("RadioButton NavCleanup => NavOf(\"Cleanup\");")
            && win.Contains("if (id == \"Cleanup\") ShowCleanupPage();"), "");
        check("Limpeza: Page settings leva à Steam and CS2", MainWindow.PageTitles["cleanup"] == "Cleanup" && MainWindow.PageSettingsAlso["cleanup"][0] == "Steam and CS2", "");
        var xaml = Read("src", "MainWindow.xaml");
        var at = xaml.IndexOf("x:Name=\"PageCleanup\"", StringComparison.Ordinal);
        var page = at < 0 ? "" : xaml[at..xaml.IndexOf("x:Name=\"PagePanelShade\"", StringComparison.Ordinal)];
        check("Limpeza: o XAML tem a página com a lista, o botão e o estado da Steam", page.Contains("x:Name=\"CleanList\"") && page.Contains("x:Name=\"CleanGoBtn\" Grid.Column=\"1\" Style=\"{StaticResource PrimaryFill}\"")
            && page.Contains("x:Name=\"CleanSteamBox\"") && page.Contains("Click=\"CleanCloseSteam_Click\"") && page.Contains("Click=\"CleanOpenBin_Click\""), "");
        var design = Read("docs", "DESIGN.md");
        check("Limpeza: o DESIGN.md tem a página", design.Contains("| Steam cleanup | `PageCleanup` |") && design.Contains("- **Steam cleanup:**"), "");
        var code = Read("src", "Views", "MainWindow.Cleanup.cs");
        check("Limpeza: o teclado chega à página e cada caixa diz o seu nome", code.Contains("FocusIfLost(PageCleanup, CleanAllBtn, CleanRefreshBtn, CleanPickBtn);")
            && page.Contains("AutomationProperties.Name=\"{Binding Name}\"") && page.Contains("local:Look.TrimTip=\"True\""), "");
        check("Limpeza: fecha a Steam como a troca de contas e volta a abri-la", code.Contains("await Steam.Close(dir: steamDir)") && code.Contains("Steam.Launch(") && code.Contains("SteamCleanup.Run(picked, () => Steam.Closed)"), "");
        // Com a pasta escolhida à mão (o Windows não a conhece), a Steam fecha e volta a abrir a partir dessa pasta
        var go = code.IndexOf("async Task CleanGo(bool closeOnly)", StringComparison.Ordinal);
        var dirAt = code.IndexOf("var steamDir = await Task.Run(() => SteamCleanup.SteamFolder(Steam.InstallDir(), pickedDir));", go, StringComparison.Ordinal);
        check("Limpeza: fecha e reabre a Steam da pasta escolhida à mão",
            go > 0 && dirAt > go && code.IndexOf("await Steam.Close(dir: steamDir)", StringComparison.Ordinal) > dirAt
            && code.IndexOf("Steam.Launch(_s.SteamSilent ? \"-silent\" : \"\", steamDir)", StringComparison.Ordinal) > dirAt, "");
        check("Limpeza: a medição usa a mesma regra da pasta", code.Contains("var dir = SteamCleanup.SteamFolder(Steam.InstallDir(), picked);"), "");
        check("Limpeza: o steam.exe sai da pasta dada", Steam.ExeIn(@"D:\Jogos\Steam") == @"D:\Jogos\Steam\steam.exe" && Steam.ExeIn(null) == null, "");
        var steamCode = Read("src", "Core", "Steam", "SteamAccounts.cs");
        check("Limpeza: Launch e o -shutdown abrem o steam.exe da pasta dada, ou o do Windows sem ela",
            steamCode.Contains("dir ??= InstallDir();\n        var err = ShellLaunch.OpenAsUser(ExeIn(dir), args ?? \"\", dir);")
            && steamCode.Contains("dir ??= InstallDir();\n        if (ShellLaunch.OpenAsUser(ExeIn(dir), \"-shutdown\", dir) is string err)")
            && steamCode.Contains("await CloseSteam(whileClosed, dir); return SteamClosedNow();"), "");

        var before = Loc.Lang;
        try
        {
            Loc.Init("en");
            check("Limpeza: o botão diz quantas e quanto, também com a Steam aberta", MainWindow.CleanButton(3, 5L * 1024 * 1024 * 1024, false) == "Send 3 to Recycle Bin (5.00 GB)"
                && MainWindow.CleanButton(1, 2048, false) == "Send 1 to Recycle Bin (2 KB)" && MainWindow.CleanButton(2, 2048, true) == "Close Steam and clean (2 KB)", MainWindow.CleanButton(2, 2048, true));
            check("Limpeza: as marcadas de origem vêm primeiro", SteamCleanup.Kinds.Take(3).All(SteamCleanup.OnByDefault) && !SteamCleanup.Kinds.Skip(3).Any(SteamCleanup.OnByDefault), "");
            check("Limpeza: o cache de shaders diz o disco", MainWindow.CleanName(new CleanupItem(CleanupKind.ShaderCache, @"D:\Jogos\steamapps\shadercache", 0, 0, null)) == "Shader cache (D:)"
                && MainWindow.CleanName(new CleanupItem(CleanupKind.Logs, @"C:\S\logs", 0, 0, null)) == "Logs" && MainWindow.CleanName(CleanupKind.WebCache) == "Steam web cache", "");
            check("Limpeza: a pergunta avisa do jogo, do download e do CS2", MainWindow.CleanAskText(false, true).Contains("download in progress stops") && MainWindow.CleanAskText(false, true).Contains("CS2 is open")
                && !MainWindow.CleanAskText(true, false).Contains("CS2 is open") && MainWindow.CleanAskText(true, false).Contains("Nothing moves yet"), "");
            check("Limpeza: ninguém promete que o login nunca muda", !Read("src", "MainWindow.xaml").Contains("sign-ins are never touched") && Read("src", "MainWindow.xaml").Contains("where you can restore it"), "");
            var items = new List<CleanupItem> { new(CleanupKind.Appcache, @"C:\S\appcache", 2048, 2, null), new(CleanupKind.Logs, @"C:\S\logs", 1024, 1, SteamCleanup.LinkInside) };
            check("Limpeza: a linha do título conta o que pode ir", MainWindow.CleanSummary(items, false) == "2 folders · 2 KB · Steam closed" && MainWindow.CleanSummary(items, true).EndsWith("Steam is open"), MainWindow.CleanSummary(items, false));
            check("Limpeza: onde fica, curto", MainWindow.CleanWhere(items[0], @"C:\S") == @"Steam\appcache" && MainWindow.CleanWhere(new(CleanupKind.WebCache, @"C:\U\AppData\Local\Steam\htmlcache", 0, 0, null), @"C:\S") == @"AppData\Local\Steam\htmlcache"
                && MainWindow.CleanWhere(new(CleanupKind.ShaderCache, @"D:\Jogos\steamapps\shadercache", 0, 0, null), @"C:\S") == @"D:\Jogos\…\shadercache", "");
            check("Limpeza: o resultado diz o que foi e o que ficou", MainWindow.CleanResultText(new CleanupResult(false, 2, 2048, new List<(CleanupItem, string)> { (items[1], SteamCleanup.LinkInside) }))
                == "2 folders (2 KB) moved to the Recycle Bin. You can restore them there. 1 stayed: see its row." && MainWindow.CleanResultText(new CleanupResult(true, 0, 0, [])) == "Nothing moved: Steam is open.", "");
            check("Limpeza: cada motivo tem as suas palavras", new[] { SteamCleanup.LinkOnPath, SteamCleanup.LinkInside, SteamCleanup.NoRecycleBin, SteamCleanup.NotThere, SteamCleanup.SteamIsOpen, SteamCleanup.NotMoved }
                .Select(MainWindow.CleanWhy).Distinct().Count() == 6 && MainWindow.CleanWhy(null) == null, "");
            check("Limpeza: só a recusada não fica marcada à partida", MainWindow.CleanTickFirst(items[0]) && !MainWindow.CleanTickFirst(items[1])
                && !MainWindow.CleanTickFirst(new(CleanupKind.WebCache, "x", 0, 0, null)), "");
            foreach (var lang in LocTests.Translated)
            {
                var t = Loc.Load(lang);
                var keys = SteamCleanup.Kinds.SelectMany(k => new[] { MainWindow.CleanName(k), MainWindow.CleanWhat(k) }).Append("Steam cleanup").ToList();
                check($"Limpeza: os textos em {lang}", keys.All(t.ContainsKey), string.Join(", ", keys.Where(k => !t.ContainsKey(k))));
            }
        }
        finally { Loc.Init(before); }
    }
}
