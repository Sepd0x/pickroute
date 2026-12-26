using System.IO;
using System.IO.Compression;
using System.Text;
using SRT;
using SRT.Core;

// Jogadores marcados (Servers > Page settings > Player flags) na 1.2.0: copiar e abrir o perfil, links das contas, ordem e filtros,
// nota, onde e quando foi visto, exportar e importar só as marcas, apagar com Undo e mudar várias. E o copiar o aspeto de um perfil
// por link (Profiles), mais fácil de encontrar. Tudo sem rede: só funções puras, ficheiros temporários e o texto do código.
static class JogadoresMarcadosTests
{
    const string A = "76561198000000101", B = "76561198000000102", C = "76561198000000103";
    static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0);

    public static void Run(Action<string, bool, string> check)
    {
        Links(check);
        Menus(check);
        OrdemEFiltros(check);
        Nota(check);
        Visto(check);
        ExportarImportar(check);
        ExportarSoMarcas(check);
        UndoEVarias(check);
        AspetoPorLink(check);
        NomesLimpos(check);
    }

    // ---------------- prova real: nomes de perfis com carateres escondidos e de direção chegavam ao Log e à UI ("[Ok] <tag U+E0073><RLI><RLI> sepd: Friend.")
    static void NomesLimpos(Action<string, bool, string> check)
    {
        const string Tag = "\U000E0073", Rli = "\u2067", Rlo = "\u202E", Zw = "\u200B";
        var dirty = Tag + Rli + Rli + " sepd" + Zw;
        check("Nomes: CleanName tira as marcas escondidas e de direção (também as tag acima de U+FFFF) e as quebras de linha",
            PlayerMatch.CleanName(dirty) == "sepd" && PlayerMatch.CleanName("a" + Rlo + "gpj.exe") == "agpj.exe" && PlayerMatch.CleanName("um\ndois") == "um dois"
            && PlayerMatch.CleanName(Rli + Tag) == "?" && PlayerMatch.CleanName(null!) == null && PlayerMatch.CleanName("") == "" && PlayerMatch.CleanName("Ação ★ 名前") == "Ação ★ 名前",
            PlayerMatch.CleanName(dirty));
        var f = new PlayerFlag { Name = dirty, Persona = Rlo + "nova" + Tag, Label = Rli + "Friend" };
        check("Nomes: uma marca guarda nome, nome da Steam e etiqueta limpos, e a dica e o título mostram-nos assim",
            f.Name == "sepd" && f.Persona == "nova" && f.Label == "Friend" && f.Title == "nova · Friend" && !f.Info.Any(c => c is '\u2067' or '\u202E' or '\u200B') && !f.Info.Contains(Tag), f.Title);
        var row = new PlayerRow { Name = Rlo + "sepd" + Tag };
        check("Nomes: o nome de um jogador vindo do servidor (A2S) fica limpo na linha e na dica", row.Name == "sepd" && !row.Tip.Contains(Rlo) && !row.Tip.Contains(Tag), row.Name);

        var tmp = Path.Combine(Path.GetTempPath(), "srt-nomes-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var file = Path.Combine(tmp, "flags.json");
            File.WriteAllText(file, "[{\"Name\":\"\\u2067\\u2067 sepd\",\"Persona\":\"\\uDB40\\uDC73x\",\"Label\":\"\\u202EFriend\"}]");
            var read = Store.Load(file, () => new List<PlayerFlag>());
            check("Nomes: um flags.json de antes com estes carateres lê-se limpo", read.Count == 1 && read[0].Name == "sepd" && read[0].Persona == "x" && read[0].Label == "Friend",
                read.FirstOrDefault()?.Name ?? "");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        var players = Src("Views", "MainWindow.Players.cs");
        check("Nomes: o nome da Steam é limpo antes de comparar e de ir para o Log (não conta como novo nome a cada leitura)",
            players.Contains("var persona = PlayerMatch.CleanName(x.Persona);") && players.Contains("Log.Info($\"Flagged player {f.Persona} is now called {persona}.\");")
            && players.Contains("persona = PlayerMatch.CleanName(x?.Persona);") && !players.Contains("is now called {x.Persona}"), "");
        check("Nomes: os jogadores de um servidor são comparados com as marcas pelo nome já limpo", players.Contains("rows?.ForEach(r => r.Flag = FlagFor(r.Name));"), "");
    }

    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    /// <summary>O corpo de um método pelo seu cabeçalho, até à primeira chaveta fechada na margem do método.</summary>
    static string Body(string src, string head)
    {
        var at = src.IndexOf(head, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    // ---------------- 1 e 2: o link do perfil, de uma conta e das contas mostradas
    static void Links(Action<string, bool, string> check)
    {
        check("Marcados: o link do perfil é o /profiles/ do SteamID64, e nada sem um válido",
            PlayerFlags.ProfileLink(A) == "https://steamcommunity.com/profiles/" + A && PlayerFlags.ProfileLink(null) == null
            && PlayerFlags.ProfileLink("123") == null && PlayerFlags.ProfileLink("https://evil.example/" + A) == null, PlayerFlags.ProfileLink(A) ?? "");
        var many = PlayerFlags.ProfileLinks(new[] { B, A, "lixo", B, null!, C });
        var lines = many.Split(Environment.NewLine);
        check("Contas: os links das contas mostradas, um por linha, pela ordem da lista, cada um uma vez, sem lixo",
            lines.Length == 3 && lines[0].EndsWith(B) && lines[1].EndsWith(A) && lines[2].EndsWith(C), many);
        check("Contas: sem contas não há links", PlayerFlags.ProfileLinks(Array.Empty<string>()) == "" && PlayerFlags.ProfileLinks(null!) == "", "");
        check("Contas: o aviso diz quantos links copiou", MainWindow.AccLinksCopiedText(1) == "1 profile link copied." && MainWindow.AccLinksCopiedText(4) == "4 profile links copied, one per line.", MainWindow.AccLinksCopiedText(4));
        var acc = Src("Views", "MainWindow.Accounts.cs");
        check("Contas: Copy profile links usa as contas que a lista mostra (pesquisa, filtros, Show hidden)",
            Body(acc, "void AccCopyLinks_Click").Contains("_accShown.Select(a => a.SteamId)"), "");
    }

    // ---------------- 1: Copy SteamID64, Copy profile link e Open Steam profile só com SteamID
    static void Menus(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var chip = xaml[xaml.IndexOf("<DataTemplate x:Key=\"PlayerChip\">", StringComparison.Ordinal)..];
        chip = chip[..chip.IndexOf("</DataTemplate>", StringComparison.Ordinal)];
        bool Item(string block, string header, string click) =>
            block.Contains($"<MenuItem Header=\"{header}\"") && block.Contains($"Click=\"{click}\" IsEnabled=\"{{Binding HasSteamId}}\"");
        check("Marcados: o clique direito de um jogador tem Copy SteamID64, Copy profile link e Open Steam profile, ativos só com SteamID",
            Item(chip, "Copy SteamID64", "PlayerCopyId_Click") && Item(chip, "Copy profile link", "PlayerCopyLink_Click") && Item(chip, "Open Steam profile", "PlayerOpenProfile_Click")
            && chip.Contains("Click=\"PlayerNote_Click\""), "");
        var flags = xaml[xaml.IndexOf("Header=\"Player flags\"", StringComparison.Ordinal)..];
        flags = flags[..flags.IndexOf("</HeaderedContentControl>", StringComparison.Ordinal)];
        check("Marcados: cada linha das marcas tem o mesmo menu (e a nota), ativo só com SteamID",
            Item(flags, "Copy SteamID64", "FlagCopyId_Click") && Item(flags, "Copy profile link", "FlagCopyLink_Click") && Item(flags, "Open Steam profile", "FlagOpenProfile_Click")
            && flags.Contains("Click=\"FlagNote_Click\"") && flags.Contains("ToolTip=\"{Binding Info}\""), "");
        var row = new PlayerRow { Name = "x" };
        var byName = new PlayerRow { Name = "x", Flag = new PlayerFlag { Name = "x" } };
        var withId = new PlayerRow { Name = "x", Flag = new PlayerFlag { Name = "x", SteamId = A } };
        check("Marcados: um jogador só tem SteamID com uma marca que o tem (o servidor só dá nomes)", !row.HasSteamId && !byName.HasSteamId && withId.HasSteamId, "");
        var accMenu = xaml[xaml.IndexOf("<ContextMenu x:Key=\"AccMenu\"", StringComparison.Ordinal)..];
        accMenu = accMenu[..accMenu.IndexOf("</ContextMenu>", StringComparison.Ordinal)];
        check("Contas: o menu da conta tem Copy profile link, Copy profile links of the accounts shown e Copy look from a profile link…",
            accMenu.Contains("Header=\"Copy profile link\" Tag=\"&#xE71B;\" Click=\"AccCopyLink_Click\"") && accMenu.Contains("Click=\"AccCopyLinks_Click\"")
            && accMenu.Contains("Header=\"Copy look from a profile link…\"") && accMenu.Contains("Click=\"AccLookFromLink_Click\"")
            && accMenu.IndexOf("Copy SteamID64", StringComparison.Ordinal) < accMenu.IndexOf("Copy profile link", StringComparison.Ordinal), "");
    }

    // ---------------- 3: ordem, etiqueta, Followed only, data Added
    static void OrdemEFiltros(Action<string, bool, string> check)
    {
        var a = new PlayerFlag { Name = "bravo", Label = "Staff", Added = Now.AddDays(-3) };
        var b = new PlayerFlag { Name = "alpha", Label = "Cheater", Added = Now.AddDays(-1), Follow = true, LastSeen = new FlagPlace { Server = "203.0.113.5:27015", At = Now.AddMinutes(-5) } };
        var c = new PlayerFlag { Name = "charlie", Label = "staff", Added = Now.AddDays(-2), LastSeen = new FlagPlace { Server = "203.0.113.5:27015", At = Now.AddHours(-2) } };
        var list = new List<PlayerFlag> { a, b, c };
        string Order(FlagSort s) { var l = list.ToList(); l.Sort((x, y) => PlayerFlags.Comparer(s).Compare(x, y)); return string.Join(",", l.Select(f => f.Name)); }
        check("Marcados: ordem Newest, Oldest, Name, Label e Last seen (nunca vistos no fim, empate pelo nome)",
            Order(FlagSort.Newest) == "alpha,charlie,bravo" && Order(FlagSort.Oldest) == "bravo,charlie,alpha" && Order(FlagSort.Name) == "alpha,bravo,charlie"
            && Order(FlagSort.Label) == "alpha,bravo,charlie" && Order(FlagSort.LastSeen) == "alpha,charlie,bravo",
            $"{Order(FlagSort.Newest)} | {Order(FlagSort.Oldest)} | {Order(FlagSort.Name)} | {Order(FlagSort.Label)} | {Order(FlagSort.LastSeen)}");
        check("Marcados: filtro por etiqueta (sem maiúsculas) e Followed only",
            list.Count(f => PlayerFlags.Shown(f, "", "STAFF", false)) == 2 && list.Count(f => PlayerFlags.Shown(f, null!, null!, true)) == 1
            && list.Count(f => PlayerFlags.Shown(f, "char", "Staff", false)) == 1 && !PlayerFlags.Shown(null!, "", null!, false), "");
        var labels = PlayerFlags.Labels(list);
        check("Marcados: o filtro oferece cada etiqueta uma vez", labels.Count == 2 && labels.Contains("Cheater") && labels.Any(l => l.Equals("staff", StringComparison.OrdinalIgnoreCase)), string.Join(",", labels));
        check("Marcados: a linha de baixo diz quando foi adicionada e quando foi vista",
            b.Detail.Contains("Added " + PlayerFlags.ShortDay(b.Added, AppClock.Now)) && b.Detail.Contains("Seen ") && !new PlayerFlag { Name = "x" }.Detail.Contains("Added"), b.Detail);
        var players = Src("Views", "MainWindow.Players.cs");
        check("Marcados: a vista ordena e filtra sem tocar na lista inteira (que encontra os jogadores)",
            players.Contains("_flagView.CustomSort = PlayerFlags.Comparer(sort);") && players.Contains("o => PlayerFlags.Shown(o as PlayerFlag, q, label, followed, nameOnly)"), "");

        // Relatório #7: as marcas só pelo nome perdem-se quando o jogador muda de nome; o filtro mostra-as para lhes juntar o perfil
        var comPerfil = new PlayerFlag { Name = "delta", Label = "Staff", SteamId = "76561198000000077" };
        var todas = new List<PlayerFlag> { a, b, c, comPerfil };
        check("Marcados #7: Name only mostra só as marcas sem perfil Steam, e junta-se à etiqueta",
            todas.Count(f => PlayerFlags.Shown(f, "", null!, false, nameOnly: true)) == 3 && !PlayerFlags.Shown(comPerfil, "", null!, false, nameOnly: true)
            && todas.Count(f => PlayerFlags.Shown(f, "", "Staff", false, nameOnly: true)) == 2 && todas.Count(f => PlayerFlags.Shown(f, "", "Staff", false)) == 3, "");
        check("Marcados #7: Flag as Staff ou Cheater só pelo nome diz que o nome não é só dele, que a marca se perde se o mudar e como a manter",
            new[] { MainWindow.QuickFlagText("x", "Staff"), MainWindow.QuickFlagText("x", "Cheater") }
                .All(t => t.Contains("by name only") && t.Contains("Others can use that name") && t.Contains("a name change loses the flag") && t.Contains("Add their Steam profile so it stays on this player"))
            && MainWindow.QuickFlagText("x", "Staff").Contains("Staff") && MainWindow.QuickFlagText("x", "Cheater").Contains("Cheater"), "");
    }

    // ---------------- 4: nota, e ficheiros antigos que continuam a ler-se
    static void Nota(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-marcados-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var old = Path.Combine(tmp, "flags.json");
            File.WriteAllText(old, "[{\"Name\":\"velho\",\"SteamId\":\"" + A + "\",\"Label\":\"Staff\",\"Color\":\"#F05A4F\",\"Follow\":true,\"Added\":\"2026-11-15T18:30:00Z\"}]");
            var read = Store.Load(old, () => new List<PlayerFlag>());
            check("Marcados: um flags.json de antes lê-se igual, sem nota nem lugares", read.Count == 1 && read[0].Name == "velho" && read[0].Follow && read[0].Note == null
                && read[0].AddedOn == null && read[0].LastSeen == null && !read[0].HasNote, read.Count.ToString());
            read[0].Note = "joga de AWP";
            read[0].LastSeen = new FlagPlace { Server = "203.0.113.5:27015", Name = "Retakes #1", At = Now };
            Store.Save(old, read);
            var again = Store.Load(old, () => new List<PlayerFlag>());
            check("Marcados: a nota e o último servidor ficam no ficheiro", again[0].Note == "joga de AWP" && again[0].LastSeen?.Name == "Retakes #1" && again[0].LastSeen.Server == "203.0.113.5:27015", "");
            check("Marcados: o Select (Picked) nunca vai para o ficheiro", !File.ReadAllText(old).Contains("Picked"), "");

            // cópia de segurança: a de antes, uma com nota no limite, uma com nota longa demais e uma com um lugar estragado
            BackupPlan Plan(string flagsJson)
            {
                var dir = Path.Combine(tmp, Guid.NewGuid().ToString("N")[..6]);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"Mode\":\"all\"}");
                // The backup is made from a good flags.json and then gets this one as it is: Build cuts and checks what it writes, and
                // here the restore's own check is tested, as with a file someone else made (no Sums, as before 1.2.0)
                File.WriteAllText(Path.Combine(dir, "flags.json"), "[{\"Name\":\"x\",\"Label\":\"y\"}]");
                var ms = new MemoryStream();
                ms.Write(SettingsBackup.Build(dir, Now, out _));
                using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
                {
                    zip.GetEntry("flags.json")!.Delete();
                    using (var w = new StreamWriter(zip.CreateEntry("flags.json").Open())) w.Write(flagsJson);
                    var m = zip.GetEntry(SettingsBackup.Manifest)!;
                    string text;
                    using (var r = new StreamReader(m.Open())) text = r.ReadToEnd();
                    m.Delete();
                    var manifest = System.Text.Json.Nodes.JsonNode.Parse(text)!.AsObject();
                    manifest.Remove("Sums");
                    using (var w = new StreamWriter(zip.CreateEntry(SettingsBackup.Manifest).Open())) w.Write(manifest.ToJsonString());
                }
                ms.Position = 0;
                return SettingsBackup.Inspect(ms);
            }
            bool HasFlags(BackupPlan p) => p.Ok && p.Parts.Any(x => x.Id == "flags");
            var before = Plan("[{\"Name\":\"cheater\",\"Label\":\"wall\"}]");
            var at500 = Plan("[{\"Name\":\"a\",\"Label\":\"b\",\"Note\":\"" + new string('n', PlayerFlag.MaxNote) + "\"}]");
            var at501 = Plan("[{\"Name\":\"a\",\"Label\":\"b\",\"Note\":\"" + new string('n', PlayerFlag.MaxNote + 1) + "\"}]");
            var badPlace = Plan("[{\"Name\":\"a\",\"Label\":\"b\",\"LastSeen\":{\"Server\":\"../../x\",\"At\":\"2026-12-01T00:00:00\"}}]");
            var goodPlace = Plan("[{\"Name\":\"a\",\"Label\":\"b\",\"AddedOn\":{\"Server\":\"198.51.100.4:27015\",\"Name\":\"Retakes\",\"At\":\"2026-12-01T00:00:00\"}}]");
            check("Marcados: cópias de segurança de antes e com nota até 500 restauram; nota maior ou lugar estragado não",
                HasFlags(before) && HasFlags(at500) && HasFlags(goodPlace) && !at501.Parts.Any(x => x.Id == "flags") && !badPlace.Parts.Any(x => x.Id == "flags"),
                $"{HasFlags(before)} {HasFlags(at500)} {HasFlags(goodPlace)} {at501.Parts.Any(x => x.Id == "flags")} {badPlace.Parts.Any(x => x.Id == "flags")}");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        check("Marcados: a nota escrita perde as marcas escondidas e corta em 500 sem partir um carácter",
            MainWindow.NoteInput("  ola\u202Emundo  ") == "olamundo" && MainWindow.NoteInput(new string('x', 600)).Length == PlayerFlag.MaxNote
            && MainWindow.NoteInput(new string('x', PlayerFlag.MaxNote - 1) + "😀").Length == PlayerFlag.MaxNote - 1 && MainWindow.NoteInput("") == "" && MainWindow.NoteInput(null!) == "",
            MainWindow.NoteInput("  ola\u202Emundo  "));
        var f = new PlayerFlag { Name = "x", Note = "linha um\nlinha dois" };
        check("Marcados: a nota numa linha por baixo do nome e inteira na dica", f.NoteLine == "linha um linha dois" && f.Info.Contains("Note: linha um\nlinha dois"), f.NoteLine ?? "");
    }

    // ---------------- 5: onde foi marcado e quando foi visto, sem martelar o disco
    static void Visto(Action<string, bool, string> check)
    {
        var f = new PlayerFlag { Name = "x" };
        var first = PlayerFlags.MarkSeen(f, "203.0.113.5:27015", "Retakes #1", Now);
        var soon = PlayerFlags.MarkSeen(f, "203.0.113.5:27015", "Retakes #1", Now.AddSeconds(30));
        var later = PlayerFlags.MarkSeen(f, "203.0.113.5:27015", "Retakes #1", Now.AddMinutes(2));
        var moved = PlayerFlags.MarkSeen(f, "203.0.113.6:27015", null!, Now.AddMinutes(3));
        check("Marcados: visto pela primeira vez muda de servidor; de novo no mesmo antes de 1 min não muda; depois só a hora; noutro muda",
            first == 2 && soon == 0 && later == 1 && moved == 2 && f.LastSeen!.Server == "203.0.113.6:27015" && f.LastSeen.Name == null && f.LastSeen.At == Now.AddMinutes(3), $"{first} {soon} {later} {moved}");
        check("Marcados: sem servidor não há visto", PlayerFlags.MarkSeen(f, null!, "x", Now) == 0 && PlayerFlags.MarkSeen(null!, "203.0.113.5:27015", "x", Now) == 0, "");
        check("Marcados: o visto grava no máximo a cada 10 min, ou a cada 1 min quando alguém mudou de servidor",
            !PlayerFlags.SeenSaveDue(false, Now, Now.AddMinutes(9)) && PlayerFlags.SeenSaveDue(false, Now, Now.AddMinutes(10))
            && !PlayerFlags.SeenSaveDue(true, Now, Now.AddSeconds(30)) && PlayerFlags.SeenSaveDue(true, Now, Now.AddMinutes(1))
            && PlayerFlags.SeenSaveDue(false, Now, Now.AddMinutes(-1)), "");
        check("Marcados: sem nome na lista o lugar diz \"a server in your list\", nunca o endereço",
            PlayerFlags.PlaceName(new FlagPlace { Server = "203.0.113.5:27015" }) == "a server in your list" && !f.Info.Contains("203.0.113"), f.Info);
        var players = Src("Views", "MainWindow.Players.cs");
        var note = Body(players, "void NoteSeen(ServerItem s, IEnumerable<PlayerFlag> seen)");
        check("Marcados: o visto vem das listas de jogadores e do perfil, e grava em segundo plano só quando é altura",
            players.Contains("if (rows != null) NoteSeen(s, rows.Select(r => r.Flag));") && players.Contains("if (byProfile != null) NoteSeen(byProfile, new[] { f });")
            && note.Contains("PlayerFlags.SeenSaveDue(_seenMoved, _seenSavedAt, now)") && note.Contains("Store.SaveInBackground(") && !note.Contains("SaveFlags()"), "");
        check("Marcados: ao fechar, o visto que falta vai para o disco (não depois de Remove)",
            Src("Views", "MainWindow.Window.cs").Contains("if (!_removing) { try { SaveSeenOnClose(); }"), "");
        check("Marcados: marcar pelo clique direito guarda o servidor onde foi marcado",
            players.Contains("f.AddedOn = new FlagPlace { Server = on.Key, Name = ServerShownName(on), At = now };") && players.Contains("NewFlag(p.Name, p.Server)"), "");
    }

    // ---------------- 6: exportar e importar só as marcas
    static void ExportarImportar(Action<string, bool, string> check)
    {
        var mine = new List<PlayerFlag>
        {
            new() { Name = "ana", SteamId = A, Label = "Staff", Added = Now.AddDays(-5) },
            new() { Name = "so nome", Label = "Cheater", Added = Now.AddDays(-4) },
            new() { Name = "rui", SteamId = B, Label = "Amigo", Added = Now.AddDays(-3), Note = "já tem" },
        };
        var json = PlayerFlags.ExportJson(mine);
        var back = PlayerFlags.Parse(Encoding.UTF8.GetBytes(json), Now, out var bad0);
        check("Importar: o ficheiro exportado tem o tipo e lê-se inteiro", json.Contains("\"kind\": \"player-flags\"") && back != null && back.Count == 3 && bad0 == 0 && back[2].Note == "já tem", json.Length.ToString());

        var other = "{\"app\":\"Pickroute\",\"kind\":\"player-flags\",\"version\":1,\"flags\":[" +
            "{\"Name\":\"ana outra vez\",\"SteamId\":\"" + A + "\",\"Label\":\"X\"}," +                    // o mesmo SteamID: já tens
            "{\"Name\":\"  SO   nome \",\"Label\":\"Y\",\"Note\":\"nota nova\"}," +                         // o mesmo nome sem SteamID: já tens, ganha a nota
            "{\"Name\":\"novo\",\"SteamId\":\"" + C + "\",\"Label\":\"Staff\",\"Follow\":true,\"Color\":\"red\"}," +
            "{\"Name\":\"novo duas\",\"SteamId\":\"" + C + "\",\"Note\":\"segunda\"}," +                  // duas vezes no ficheiro
            "{\"Name\":\"\\u202Eevil\",\"Label\":\"\\u200Bok\"}," +
            "{\"Name\":\"\"}," + "{\"Name\":\"mau id\",\"SteamId\":\"123\"}," + "{\"Name\":5}," + "\"texto\"," +
            "{\"Name\":\"" + new string('n', 201) + "\"}," + "{\"Name\":\"nota longa\",\"Note\":\"" + new string('n', 501) + "\"}," +
            "{\"Name\":\"lugar mau\",\"LastSeen\":{\"Server\":\"evil\",\"Name\":\"x\"},\"Added\":\"2099-01-01T00:00:00\"}]}";
        var found = PlayerFlags.Parse(Encoding.UTF8.GetBytes(other), Now, out var bad);
        var plan = PlayerFlags.Merge(mine, found!, bad);
        var novo = plan.New.FirstOrDefault(f => f.SteamId == C);
        var evil = plan.New.FirstOrDefault(f => f.Name == "evil");
        var lugar = plan.New.FirstOrDefault(f => f.Name == "lugar mau");
        check("Importar: junta sem duplicar pelo SteamID e, sem ele, pelo nome; duas vezes no ficheiro conta uma",
            plan.New.Count == 3 && plan.Already == 3 && plan.New.Count(f => f.SteamId == C) == 1 && novo?.Name == "novo" && novo.Note == "segunda", $"{plan.New.Count} {plan.Already} {string.Join(",", plan.New.Select(f => f.Name))}");
        check("Importar: as estragadas contam e ficam de fora (nome vazio ou longo, SteamID mau, tipo errado, nota longa)", bad == 6, bad.ToString());
        check("Importar: o que já tens fica como está; uma nota só entra onde não havia, e só depois do sim",
            mine[0].Name == "ana" && mine[0].Label == "Staff" && plan.Notes.Count == 1 && plan.Notes[0].Flag == mine[1] && plan.Notes[0].Note == "nota nova" && !mine[1].HasNote, plan.Notes.Count.ToString());
        check("Importar: Follow desligado, cor má passa a vermelho Staff, marcas escondidas fora, lugar estragado fora, data do futuro passa a agora",
            novo != null && !novo.Follow && novo.Color == PlayerFlag.StaffColor && evil?.Label == "ok" && lugar != null && lugar.LastSeen == null && lugar.Added == Now, "");
        check("Importar: a pergunta diz quantas novas, quantas já tens, notas e estragadas",
            PlayerFlags.ImportQuestion(plan).StartsWith("3 new, 3 you have already (kept as they are), notes for 1 you have that had none, 6 damaged (left out).", StringComparison.Ordinal), PlayerFlags.ImportQuestion(plan));

        var full = PlayerFlags.Merge(mine, new[] { new PlayerFlag { Name = "um" }, new PlayerFlag { Name = "dois" } }, 0, max: 4);
        check("Importar: com a lista cheia o resto não entra e diz-se", full.New.Count == 1 && full.NoRoom == 1 && PlayerFlags.ImportQuestion(full).Contains("1 don't fit"), PlayerFlags.ImportQuestion(full));
        check("Importar: um flags.json copiado de outro PC (só a lista) também serve", PlayerFlags.Parse(Encoding.UTF8.GetBytes("[{\"Name\":\"x\"}]"), Now, out _)?.Count == 1, "");
        check("Importar: outro ficheiro, JSON partido, vazio ou grande demais não é um ficheiro de marcas",
            PlayerFlags.Parse(Encoding.UTF8.GetBytes("{\"kind\":\"crosshairs\",\"flags\":[]}"), Now, out _) == null && PlayerFlags.Parse(Encoding.UTF8.GetBytes("[{"), Now, out _) == null
            && PlayerFlags.Parse(Array.Empty<byte>(), Now, out _) == null && PlayerFlags.Parse(new byte[PlayerFlags.MaxImportBytes + 1], Now, out _) == null
            && PlayerFlags.Parse(Encoding.UTF8.GetBytes("{\"kind\":\"player-flags\",\"Kind\":\"x\",\"flags\":[]}"), Now, out _) == null, "");
        var players = Src("Views", "MainWindow.Players.cs");
        var import = Body(players, "async void FlagImport_Click");
        check("Importar: pergunta antes de juntar, mede o ficheiro antes de o ler e junta a lista de uma vez",
            import.Contains("await Ask(Loc.T(\"Import player flags?\"), PlayerFlags.ImportQuestion(plan)") && import.Contains("PlayerFlags.MaxImportBytes")
            && import.Contains("ChangeFlags(") && Body(players, "void FlagExport_Click").Contains("SafeFile.WriteExport("), "");
    }

    // ---------------- 6b: teste numa build Debug: o ficheiro levava os servidores (IP:porta e nome) onde a marca foi posta e vista,
    // que são só deste PC, e o toast dizia "nothing else"; os acentos saíam escapados (o ç como código u00E7); e sem marcas ou com 1 não havia ⋯ para importar
    static void ExportarSoMarcas(Action<string, bool, string> check)
    {
        const string Ip = "203.0.113.5:27015", Srv = "Servidor do Zé";
        var place = new FlagPlace { Server = Ip, Name = Srv, At = Now.AddDays(-1) };
        var mine = new List<PlayerFlag>
        {
            new() { Name = "joão", SteamId = A, Label = "Batoteiro", Color = "#E3BF4B", Persona = "Açúcar", Note = "Ação: ç ã é\nsegunda linha", Added = Now.AddDays(-2), AddedOn = place, LastSeen = place, Follow = true },
            new() { Name = "só nome", Added = Now.AddDays(-1) },
        };
        var json = PlayerFlags.ExportJson(mine);
        var root = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        var flags = root["flags"]!.AsArray();
        var keys = flags.SelectMany(f => f!.AsObject().Select(p => p.Key)).Distinct().ToList();
        check("Exportar: o ficheiro não leva os servidores onde a marca foi posta ou vista (IP:porta e nome), nem o Follow",
            !json.Contains(Ip) && !json.Contains("203.0.113.5") && !json.Contains(Srv) && !json.Contains("AddedOn") && !json.Contains("LastSeen") && !json.Contains("Follow"), json);
        check("Exportar: cada marca leva só nome, SteamID, etiqueta, cor, nome da Steam, nota e dia; o ficheiro só app, kind, version e flags",
            keys.All(k => PlayerFlags.ExportFields.Contains(k)) && keys.Contains("Note") && keys.Contains("Added")
            && root.Select(p => p.Key).SequenceEqual(new[] { "app", "kind", "version", "flags" }) && flags.Count == 2, string.Join(",", keys));
        check("Exportar: acentos ficam como estão no ficheiro (ç, não \\u00E7)",
            json.Contains("\"Name\": \"joão\"") && json.Contains("Açúcar") && json.Contains("Ação: ç ã é\\nsegunda linha") && !json.Contains("\\u00", StringComparison.OrdinalIgnoreCase), json);
        var back = PlayerFlags.Parse(Encoding.UTF8.GetBytes(json), Now, out var bad);
        var j = back?.FirstOrDefault(f => f.SteamId == A);
        check("Exportar: o ficheiro lê-se de volta inteiro (nome, SteamID, etiqueta, cor, nome da Steam, nota, dia), sem lugares",
            back?.Count == 2 && bad == 0 && j != null && j.Name == "joão" && j.Label == "Batoteiro" && j.Color == "#E3BF4B" && j.Persona == "Açúcar"
            && j.Note == "Ação: ç ã é\nsegunda linha" && j.Added == Now.AddDays(-2) && j.AddedOn == null && j.LastSeen == null && !j.Follow
            && back.Any(f => f.Name == "só nome" && f.SteamId == null && f.Label == "Staff"), json);
        var old = "{\"app\":\"Pickroute\",\"kind\":\"player-flags\",\"version\":1,\"flags\":[{\"Name\":\"antigo\",\"SteamId\":\"" + B + "\",\"Label\":\"Staff\",\"Follow\":true," +
            "\"AddedOn\":{\"Server\":\"" + Ip + "\",\"Name\":\"x\",\"At\":\"2026-12-01T10:00:00\"},\"LastSeen\":{\"Server\":\"" + Ip + "\",\"At\":\"2026-12-02T10:00:00\"},\"Added\":\"2026-12-01T10:00:00\"}]}";
        var oldBack = PlayerFlags.Parse(Encoding.UTF8.GetBytes(old), Now, out var oldBad);
        check("Importar: um ficheiro exportado antes (com os servidores e o Follow) continua a entrar", oldBack?.Count == 1 && oldBad == 0 && oldBack[0].Name == "antigo" && !oldBack[0].Follow, old);

        var none = MainWindow.FlagMoreEnabled(0, false);
        var one = MainWindow.FlagMoreEnabled(1, false);
        var picking = MainWindow.FlagMoreEnabled(0, true);
        check("⋯ das marcas: sem marcas só Import (Export e Select desligados); com 1 Export e Select; os das escolhidas só a escolher",
            none == (false, false, false) && one == (true, false, true) && picking == (true, true, false) && MainWindow.FlagMoreEnabled(3, true) == (true, true, true), $"{none} {one} {picking}");
        var players = Src("Views", "MainWindow.Players.cs");
        var more = Body(players, "void FlagMore_Click");
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        check("⋯ das marcas: o menu usa FlagMoreEnabled no Export e no Select, e o Import não tem regra (está sempre ligado)",
            more.Contains("FlagExportItem.IsEnabled = export;") && more.Contains("FlagSelectItem.IsEnabled = select;")
            && xaml.Contains("<MenuItem x:Name=\"FlagExportItem\" Header=\"Export…\"") && xaml.Contains("<MenuItem Header=\"Import…\"") && !players.Contains("FlagImportItem"), more);
        check("Exportar: o toast continua a dizer que leva só as marcas e as notas (agora é verdade)",
            Body(players, "void FlagExport_Click").Contains("Loc.F(\"Exported to {0}. It has your player flags and their notes, nothing else.\", dlg.FileName)"), "");
    }

    // ---------------- 7: apagar com Undo, e escolher várias
    static void UndoEVarias(Action<string, bool, string> check)
    {
        var a = new PlayerFlag { Name = "a", SteamId = A };
        var b = new PlayerFlag { Name = "b" };
        var c = new PlayerFlag { Name = "c", SteamId = C };
        var now = new List<PlayerFlag> { c };
        var gone = new List<(PlayerFlag, int)> { (a, 0), (b, 1) };
        var back = MainWindow.FlagsToRestore(now, gone);
        check("Undo: volta tudo o que saiu, pela ordem e no mesmo lugar", back.Count == 2 && back[0].Flag == a && back[0].At == 0 && back[1].Flag == b, back.Count.ToString());
        var again = MainWindow.FlagsToRestore(new List<PlayerFlag> { new() { Name = "outra a", SteamId = A }, new() { Name = " B " } }, gone);
        check("Undo: o que foi marcado outra vez entretanto (mesmo SteamID ou mesmo nome) não fica a dobrar", again.Count == 0, again.Count.ToString());
        check("Undo: o que ainda lá está não volta a entrar", MainWindow.FlagsToRestore(new List<PlayerFlag> { a }, new List<(PlayerFlag, int)> { (a, 0) }).Count == 0, "");
        check("Undo: os textos de remover uma e várias", MainWindow.RemovedText(1, "ana") == "Flag removed from ana." && MainWindow.RemovedText(3, "ana") == "3 flags removed.", MainWindow.RemovedText(3, "ana"));
        var list = new List<PlayerFlag> { new() { Name = "x", Label = "Staff", Color = "#F05A4F", Note = "fica" }, new() { Name = "y", Label = "Amigo", Color = "#7CC95A" } };
        MainWindow.SetLabels(list, "Cheater", null!);
        var labelOnly = list.All(f => f.Label == "Cheater") && list[0].Color == "#F05A4F" && list[1].Color == "#7CC95A" && list[0].Note == "fica";
        MainWindow.SetLabels(list, "Cheater", "#5BA8F0");
        check("Várias: mudar a etiqueta (e a cor só se escolhida) não mexe no resto", labelOnly && list.All(f => f.Color == "#5BA8F0"), "");
        check("Várias: o texto do que está escolhido e do que mudou",
            MainWindow.PickedText(0) == "Tick the flags to change." && MainWindow.PickedText(1) == "1 selected" && MainWindow.LabelsText(2, "Cheater") == "2 flags are now Cheater.", MainWindow.PickedText(1));
        var players = Src("Views", "MainWindow.Players.cs");
        var remove = Body(players, "void RemoveFlags(IReadOnlyList<PlayerFlag> list)");
        check("Undo: remover (uma ou várias) deixa Undo no aviso, e muitas de uma vez sem uma volta da lista por marca",
            remove.Contains("Toast(RemovedText(gone.Count, gone[0].Flag.Shown), Tone.Info, Loc.T(\"Undo\")") && remove.Contains("FlagsToRestore(_flags, gone)")
            && remove.Contains("ChangeFlags(Out)") && remove.Contains("ShowContacts();") && players.Contains("void RemoveFlag(PlayerFlag f) => RemoveFlags(new[] { f });"), "");
        check("Várias: mudar a etiqueta também tem Undo", Body(players, "async void FlagPickLabel_Click").Contains("Loc.T(\"Undo\")"), "");
    }

    // ---------------- Profiles: copiar o aspeto de um perfil por link, mais fácil de encontrar, e honesto com perfis privados
    static void AspetoPorLink(Action<string, bool, string> check)
    {
        var priv = CommunitySession.ParseLook("<profile><steamID>n</steamID><privacyState>friendsonly</privacyState></profile>");
        var pub = CommunitySession.ParseLook("<profile><steamID>n</steamID><privacyState>public</privacyState></profile>");
        var none = CommunitySession.ParseLook("<profile><steamID>n</steamID></profile>");
        check("Aspeto por link: privado e só amigos contam como privados; público e sem estado não", priv.Private && !pub.Private && !none.Private, "");
        check("Aspeto por link: num perfil privado o aviso diz que só vieram o nome e a imagem",
            MainWindow.LinkCopiedText("Look of n", true, true, false).StartsWith("That profile is private: only its name and picture", StringComparison.Ordinal)
            && MainWindow.LinkCopiedText("T", false, true, false) == "Copied the profile's look into \"T\".", MainWindow.LinkCopiedText("T", true, true, false));
        // prova real: perfil privado com a imagem "?" do Steam; o aviso dizia "name and picture" e a prévia ficava sem imagem
        var privDefault = MainWindow.LinkCopiedText("T", true, false, true);
        var pubFailed = MainWindow.LinkCopiedText("T", false, false, false);
        check("Aspeto por link: sem imagem no modelo o aviso nunca diz que a imagem veio, e diz porquê",
            privDefault.StartsWith("That profile is private: only its name went into \"T\".", StringComparison.Ordinal) && privDefault.Contains("Steam's default picture")
            && !privDefault.Contains("picture went") && pubFailed.StartsWith("Copied the profile's look into \"T\", without the picture.", StringComparison.Ordinal)
            && pubFailed.Contains("couldn't be read"), privDefault + " | " + pubFailed);
        var profSrc = Src("Views", "MainWindow.Profiles.cs");
        check("Aspeto por link: o aviso vê se o modelo ficou com a imagem (o campo Avatar), não só se o perfil é privado",
            profSrc.Contains("(t.Fields & ProfileFields.Avatar) != 0") && profSrc.Contains("Toast(LinkCopiedText(t), true);") && profSrc.Contains("Toast(LinkCopiedText(t) + \" \" +"), "");
        check("Aspeto por link: /id/ e /profiles/ continuam a servir", ProfileLink.Path("https://steamcommunity.com/id/nightfall/") == "/id/nightfall"
            && ProfileLink.Path("steamcommunity.com/profiles/" + A) == "/profiles/" + A, "");
        var search = Src("Views", "MainWindow.Search.cs");
        var prof = Src("Views", "MainWindow.Profiles.cs");
        check("Aspeto por link: está na pesquisa da barra de cima (com Profiles ligado) e no menu da conta",
            search.Contains("Loc.T(\"Copy a look from a Steam profile link\")") && search.Contains("() => _ = LookFromLink(null)") && search.Contains("if (_s?.PartProfiles != false)")
            && prof.Contains("async void AccLookFromLink_Click(object sender, RoutedEventArgs e) { if (Acc(sender) is AccountItem a) await LookFromLink(a.SteamId); }"), "");
        var flow = Body(prof, "async Task LookFromLink(string forSteamId)");
        check("Aspeto por link: faz um modelo novo com essa conta escolhida e mostra a prévia; nada muda na Steam até ao Apply",
            flow.Contains("_templates.Add(it);") && flow.Contains("r.Selected = forSteamId != null && r.SteamId == forSteamId;") && flow.Contains("UpdatePreview();")
            && !flow.Contains("ApplyTemplate") && flow.Contains("if (!_s.PartProfiles)"), "");
    }
}
