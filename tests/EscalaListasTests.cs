#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Escala nas listas do ecrã: com 1 000 contas o Accounts fazia as 1 000 (cartões ou linhas) dentro do ScrollViewer da página
// (cerca de 5 s e 600 MB), o Profiles fazia 2 000 linhas (passo 2 e passo 3, este com as não escolhidas dobradas) e o Idle fazia a
// biblioteca outra vez em cada visita. E as contas que saíram da Steam ficavam para sempre no accounts.json, nos avatares, nas
// cópias das configs e dos perfis e nas sessões guardadas: agora contam-se e limpam-se com um clique, nunca sozinhas.
static class EscalaListasTests
{
    static string Src(params string[] rel) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(rel).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check, string tmp)
    {
        Sumidas(check, tmp);
        Linhas(check);
        Virtualizadas(check);
        Idle(check);
    }

    const string A = "76561198000000001", B = "76561198000000002", C = "76561198000000003";

    // ---------------- Contas que já não estão na Steam
    static void Sumidas(Action<string, bool, string> check, string tmp)
    {
        check("Fora da Steam: as do accounts.json que o loginusers.vdf não tem, pela ordem do accounts.json",
            GoneAccounts.Find(new[] { A, B, C }, new[] { B }).SequenceEqual(new[] { A, C }), "");
        check("Fora da Steam: sem lista da Steam (sem Steam, ou não lida) nenhuma conta conta como fora",
            GoneAccounts.Find(new[] { A, B }, Array.Empty<string>()).Count == 0 && GoneAccounts.Find(new[] { A }, null!).Count == 0
            && GoneAccounts.Find(new[] { A }, new[] { "lixo" }).Count == 0, "");
        check("Fora da Steam: só SteamID64 reais, sem repetidos", GoneAccounts.Find(new[] { "../x", A, A, "123" }, new[] { B }).SequenceEqual(new[] { A }), "");

        // Uma pasta de dados de teste: A saiu da Steam, B ficou
        var data = Path.Combine(tmp, "dados");
        var f = new GoneAccounts.Folders(Path.Combine(data, "avatars"), Path.Combine(data, "configs", "backups"),
            Path.Combine(data, "profiles", "snapshots"), Path.Combine(data, "profiles", "sessions"), tmp);
        void Put(string path, int size) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, new byte[size]); }
        foreach (var id in new[] { A, B })
        {
            Put(Path.Combine(f.Avatars, id + ".jpg"), 1000);
            Put(Path.Combine(f.Sessions, id + ".bin"), 100);
            Put(Path.Combine(f.ConfigBackups, SteamIds.Id32(id)!, "20261204-210000-000", "backup.json"), 2000);
            Put(Path.Combine(f.ConfigBackups, SteamIds.Id32(id)!, "20261204-210000-000", "cfg", "config.cfg"), 3000);
            Put(Path.Combine(f.ProfileSnapshots, id, "20261204-210000-000.json"), 400);
            Put(Path.Combine(f.ProfileSnapshots, id, "20261204-210000-000.jpg"), 500);
        }
        // Uma junção dentro das cópias de A que aponta para fora: nada lá é apagado nem contado
        var outside = Path.Combine(tmp, "fora");
        Put(Path.Combine(outside, "nao-apagar.txt"), 7);
        var junction = Path.Combine(f.ConfigBackups, SteamIds.Id32(A)!, "ligada");
        var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        made.WaitForExit();
        var hasJunction = Directory.Exists(junction);

        var size = GoneAccounts.Size(new[] { A }, f);
        check("Fora da Steam: o tamanho conta os 6 ficheiros da conta, nada da junção", size == 1000 + 100 + 2000 + 3000 + 400 + 500, size.ToString());
        var (deleted, left) = GoneAccounts.Clean(new[] { A }, f);
        check("Fora da Steam: limpar apaga avatar, sessão, cópias das configs e dos perfis da conta",
            deleted == 6 && left.Count == 0 && !File.Exists(Path.Combine(f.Avatars, A + ".jpg")) && !File.Exists(Path.Combine(f.Sessions, A + ".bin"))
            && !Directory.Exists(Path.Combine(f.ProfileSnapshots, A)), $"{deleted} apagados, {left.Count} com sobras");
        check("Fora da Steam: a outra conta fica inteira", GoneAccounts.FilesOf(B, f).Count() == 6, "");
        if (hasJunction)
            check("Fora da Steam: uma junção não é seguida (o ficheiro do outro lado fica)", File.Exists(Path.Combine(outside, "nao-apagar.txt")), "");
        else Console.WriteLine("SALTO Fora da Steam: junção (não foi possível criar)");

        check("Fora da Steam: o texto conta as contas e o espaço", GoneAccounts.Text(3, 12_000_000) == "No longer in Steam on this PC: 3 accounts (12 MB)"
            && GoneAccounts.Text(1, 0) == "No longer in Steam on this PC: 1 account" && GoneAccounts.Text(0, 5) == "", GoneAccounts.Text(3, 12_000_000));
        var ask = GoneAccounts.AskText(Enumerable.Range(1, 10).Select(i => "conta" + i).ToList(), 1_500_000);
        check("Fora da Steam: a pergunta nomeia até 8, diz o resto, o espaço e que a Steam não é tocada",
            ask.Contains("conta8 and 2 more") && !ask.Contains("conta9") && ask.Contains("1.5 MB") && ask.Contains("Steam and its files are not touched") && ask.Contains("can't be undone"), ask);

        // Nunca sozinho: só o clique em Clean up… limpa, e depois de perguntar
        var all = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar) && !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Select(File.ReadAllText));
        var acc = Src("Views", "MainWindow.Accounts.cs");
        var click = Regex.Match(acc, @"async void AccGone_Click\(.*?\n    \}", RegexOptions.Singleline).Value;
        check("Fora da Steam: GoneAccounts.Clean só no clique, depois do Ask, e tira as entradas do accounts.json",
            Regex.Matches(all, @"GoneAccounts\.Clean\(").Count == 1 && click.IndexOf("await Ask(", StringComparison.Ordinal) is var at && at > 0
            && click.IndexOf("GoneAccounts.Clean(", StringComparison.Ordinal) > at && click.Contains("_accMeta.Remove(id)") && click.Contains("SaveAccounts();"), "");
        check("Fora da Steam: contadas ao ler as contas (LoadAccounts chama ShowGone)", Regex.IsMatch(acc, @"_steamIds = locals\.Select\(l => l\.SteamId\)\.ToList\(\);\s*\n\s*ShowGone\(\);"), "");
        var gone = Src("Core", "Steam", "GoneAccounts.cs");
        check("Fora da Steam: cada ficheiro apagado passa pelo NoLink", gone.Contains("File.Delete(Paths.NoLink(file, f.Top))") && !Regex.IsMatch(gone, @"Directory\.Delete\([^)]*true"), "");
    }

    // ---------------- Linhas de cartões (Accounts) e de duas colunas (Profiles)
    static void Linhas(Action<string, bool, string> check)
    {
        var items = Enumerable.Range(0, 10).Select(i => "c" + i).ToList();
        var lines = new List<ListLine>();
        var made = MainWindow.Lines(lines, items, 4);
        check("Linhas: 10 cartões em linhas de 4 dão 3 linhas, a última com 2", made == 3 && lines.Count == 3 && lines[2].Items.Count == 2 && lines.All(l => l.Columns == 4)
            && lines.SelectMany(l => l.Items).Cast<string>().SequenceEqual(items), "");
        var first = lines[0];
        check("Linhas: a mesma lista não muda nenhuma linha (os cartões ficam no ecrã)", MainWindow.Lines(lines, items, 4) == 0 && ReferenceEquals(lines[0], first), "");
        items.RemoveAt(9);
        check("Linhas: tirar o último cartão só refaz a última linha", MainWindow.Lines(lines, items, 4) == 1 && ReferenceEquals(lines[0], first) && lines[2].Items.Count == 1, "");
        check("Linhas: outra largura (3 por linha) refaz todas", MainWindow.Lines(lines, items, 3) == 3 && lines.Count == 3 && lines.All(l => l.Columns == 3), "");
        check("Linhas: lista vazia não deixa linhas e 0 colunas conta como 1", MainWindow.Lines(lines, new List<string>(), 3) == 3 && lines.Count == 0
            && MainWindow.Lines(lines, new List<string> { "a", "b" }, 0) == 2 && lines.Count == 2, "");
        check("Linhas: 1 000 contas em cartões de 4 são 250 linhas, depressa", Stopwatch.StartNew() is var sw && MainWindow.Lines(new List<ListLine>(), Enumerable.Range(0, 1000).Select(i => "a" + i).ToList(), 4) == 250
            && sw.ElapsedMilliseconds < 200, "");
        check("Roda: à beira da lista a roda passa para a página", Look.WheelGoesOut(0, 300, 120) && !Look.WheelGoesOut(10, 300, 120) && Look.WheelGoesOut(300, 300, -120)
            && !Look.WheelGoesOut(100, 300, -120) && Look.WheelGoesOut(0, 0, -120), "");
    }

    // ---------------- As listas fazem só o que está no ecrã
    static void Virtualizadas(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        string Tag(string name) => Regex.Match(xaml, $@"<ItemsControl x:Name=""{name}""[^>]*>").Value;
        bool Virt(string tag) => tag.Contains("VirtualizingPanel.IsVirtualizing=\"True\"") && tag.Contains("VirtualizingPanel.VirtualizationMode=\"Recycling\"")
            && tag.Contains("ScrollViewer.CanContentScroll=\"True\"");
        // o que vem depois da etiqueta até ao fim desse ItemsControl: o seu próprio ScrollViewer e um VirtualizingStackPanel
        string Body(string name) { var at = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal); return xaml[at..xaml.IndexOf("</ItemsControl.ItemsPanel>", at, StringComparison.Ordinal)]; }
        bool Own(string name) => Body(name).Contains("<ScrollViewer") && Body(name).Contains("<VirtualizingStackPanel/>") && Body(name).Contains("CanContentScroll=\"True\"");
        check("Listas: Accounts faz só as linhas à vista (linhas ou linhas de cartões), com o seu próprio scroll", Virt(Tag("AccountsPanel")) && Own("AccountsPanel"), Tag("AccountsPanel"));
        bool InsideScroll(string name)
        {
            var at = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
            var before = xaml[..at];
            var chunk = before[before.LastIndexOf("<Grid x:Name=\"Page", StringComparison.Ordinal)..];
            return Regex.Matches(chunk, "<ScrollViewer[ >]").Count > Regex.Matches(chunk, "</ScrollViewer>").Count;
        }
        check("Listas: Accounts não está dentro de um ScrollViewer da página", !InsideScroll("AccountsPanel"), "");
        check("Listas: os cartões vão em linhas (ListLine), não numa grelha de todas as contas",
            xaml.Contains("<DataTemplate x:Key=\"AccountCardRow\">") && Regex.IsMatch(xaml, @"<UniformGrid Rows=""1"" Columns=""\{Binding Columns\}""")
            && !xaml.Contains("<UniformGrid Columns=\"4\" VerticalAlignment=\"Top\" Loaded=\"AccGrid_Loaded\"/>")
            && Src("Views", "MainWindow.Accounts.cs").Contains("AccountsPanel.ItemsSource = rows ? _accShown : _accCardRows;"), "");
        // Profiles: a página é um ScrollViewer com os 3 passos; as duas listas têm altura máxima e scroll próprio
        foreach (var name in new[] { "ProfList", "ProfReview" })
            check($"Listas: {name} faz só as linhas à vista, com altura máxima e a roda a passar para a página nas pontas",
                Virt(Tag(name)) && Own(name) && Regex.IsMatch(Tag(name), @"MaxHeight=""\d+""") && Tag(name).Contains("local:Look.WheelOut=\"True\""), Tag(name));
        check("Listas: ProfList mostra até 20 contas sem scroll (10 linhas de 42 px)", Tag("ProfList").Contains("MaxHeight=\"420\"")
            && xaml[xaml.IndexOf("x:Name=\"ProfList\"", StringComparison.Ordinal)..xaml.IndexOf("x:Name=\"ProfEmpty\"", StringComparison.Ordinal)].Contains("<Border Height=\"42\""), "");
        var prof = Src("Views", "MainWindow.Profiles.cs");
        check("Listas: o passo 3 lista só as escolhidas (já não faz uma linha por conta e dobra as outras)",
            prof.Contains("ProfReview.ItemsSource = _profPicked;") && Regex.IsMatch(prof, @"var picked = _profRows\.Where\(r => r\.Selected\)\.ToList\(\);\s*\n\s*SyncList\(_profPicked, picked\);")
            && !xaml.Contains("ItemsSource=\"{Binding ItemsSource, ElementName=ProfList}\""), "");
        check("Listas: o passo 2 em linhas de duas, refeitas quando as contas mudam", prof.Contains("ProfList.ItemsSource = _profLines;") && prof.Contains("Lines(_profLines, _profRows, 2);"), "");

        // Servers > Page settings > Player flags: com 20 000 marcas fazia um cartão por marca (38 s e 2 GB a abrir)
        // 1.2.0: a altura máxima segue o painel (FitFlagList); o número do XAML só vale até ao painel ser medido, e nunca falta
        check("Listas: FlagList faz só as linhas à vista, com altura máxima e a roda a passar para a página nas pontas",
            Virt(Tag("FlagList")) && Own("FlagList") && Regex.IsMatch(Tag("FlagList"), @"MaxHeight=""\d+""") && Tag("FlagList").Contains("local:Look.WheelOut=\"True\""), Tag("FlagList"));
        var players = Src("Views", "MainWindow.Players.cs");
        check("Listas: FlagList mostra uma vista da lista (a pesquisa filtra a vista, a lista fica inteira para encontrar os jogadores)",
            players.Contains("FlagList.ItemsSource = _flagView;") && players.Contains("_flagView = new System.Windows.Data.ListCollectionView(_flags);")
            && players.Contains("PlayerMatch.Index(_flags,"), "");
        var who = new PlayerFlag { Name = "kestrel", Persona = "Kes.CS", Label = "Staff", SteamId = "76561198000000042" };
        check("Marcados: a pesquisa encontra pelo nome, pelo nome da Steam, pela etiqueta e pelo SteamID, sem maiúsculas",
            MainWindow.FlagMatches(who, "KEST") && MainWindow.FlagMatches(who, "kes.cs") && MainWindow.FlagMatches(who, " staff ")
            && MainWindow.FlagMatches(who, "0000042") && !MainWindow.FlagMatches(who, "orbit") && MainWindow.FlagMatches(who, "")
            && !MainWindow.FlagMatches(null!, "x") && MainWindow.FlagMatches(new PlayerFlag { Name = "a" }, "a"), "");
        var en = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var all = MainWindow.FlagCountText(20_000, 20_000, false);
        var some = MainWindow.FlagCountText(12, 20_000, true);
        System.Globalization.CultureInfo.CurrentCulture = en;
        check("Marcados: o número por cima da lista diz quantas há, e com pesquisa quantas encontrou", all == "20,000 flags" && some == "12 of 20,000", all + " | " + some);
        // 1.2.0: a ordem, a etiqueta, Followed only, Select e o número a partir de 2 marcas; a pesquisa continua a partir de 12
        // depois: o ⋯ (Export e Import) fica sempre à vista; com 0 ou 1 marca não havia como importar
        check("Marcados: a pesquisa só aparece a partir de 12 marcas (ou com uma pesquisa escrita); a ordem, a etiqueta e o número a partir de 2; o ⋯ sempre",
            MainWindow.FlagSearchFrom == 12 && MainWindow.FlagToolsFrom == 2
            && players.Contains("var tools = _flags.Count >= FlagToolsFrom || searching || FlagPicking ? Visibility.Visible : Visibility.Collapsed;")
            && players.Contains("FlagSortBox.Visibility = FlagLabelFilter.Visibility = FlagCount.Visibility = tools;")
            && !players.Contains("FlagSearchRow.Visibility") && !players.Contains("FlagMoreBtn.Visibility")
            && players.Contains("FlagSearch.Visibility = _flags.Count >= FlagSearchFrom || !string.IsNullOrWhiteSpace(FlagSearch.Text) ? Visibility.Visible : Visibility.Collapsed;")
            && xaml.Contains("<StackPanel x:Name=\"FlagSearchRow\" Margin=\"0,0,0,8\">")
            && !Regex.IsMatch(Regex.Match(xaml, "<Button x:Name=\"FlagMoreBtn\"[^>]*>").Value, "Visibility="), "");
    }

    // ---------------- Idle: uma visita que não muda nada não refaz a biblioteca
    static void Idle(Action<string, bool, string> check)
    {
        IdleGameRow Row(uint id, bool picked = false, string? last = "3 d ago") => new() { AppId = id, Name = "Jogo " + id, Initials = "J", Hours = "2 h", Last = last, Picked = picked };
        var had = new List<IdleGameRow> { Row(10), Row(20) };
        check("Idle: as mesmas linhas contam como iguais", MainWindow.IdleSameRows(had, new List<IdleGameRow> { Row(10), Row(20) }), "");
        check("Idle: outra ordem, outro texto, outro tick ou outra contagem refaz",
            !MainWindow.IdleSameRows(had, new List<IdleGameRow> { Row(20), Row(10) }) && !MainWindow.IdleSameRows(had, new List<IdleGameRow> { Row(10), Row(20, last: "4 d ago") })
            && !MainWindow.IdleSameRows(had, new List<IdleGameRow> { Row(10, picked: true), Row(20) }) && !MainWindow.IdleSameRows(had, new List<IdleGameRow> { Row(10) })
            && !MainWindow.IdleSameRows(null!, had), "");
        check("Idle: ShowIdleLibrary só troca as linhas quando mudaram", Regex.IsMatch(Src("Views", "MainWindow.Idle.cs"),
            @"if \(!IdleSameRows\(_idleLib, shown\)\)\s*\n\s*\{\s*\n[^\n]*\n\s*_idleLib = shown;\s*\n\s*IdleRowsFit\(reset: true\);"), "");
    }
}
