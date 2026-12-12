using System.IO;
using System.Text;
using SRT;
using SRT.Core;

// Correções das contas Steam: um nome "{" ou "}", os outros jogos (Dota 2, Deadlock) ao fechar o Steam, o idle do CS2 ao abrir o CS2,
// e a escrita do loginusers.vdf. Primeiro o comportamento; só se lê a fonte quando ele precisa da janela ou do Steam a sério.
static class Correcoes123ContasTests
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

    /// <summary><paramref name="first"/> aparece no texto, e antes de <paramref name="then"/>.</summary>
    static bool Before(string t, string first, string then) => t.IndexOf(first, StringComparison.Ordinal) is var a && a >= 0
        && t.IndexOf(then, StringComparison.Ordinal) is var b && b > a;

    public static void Run(Action<string, bool, string> check)
    {
        ChavetaNoNome(check);
        OutrosJogos(check);
        IdleDoCs2(check);
        LoginUsers(check);
        PaginaDeErroLimpaBan(check);
        LinkComDigitoAMais(check);
    }

    // Sem chave da API, o game ban só se lê no HTML do perfil (o XML público só tem o VAC). Qualquer resposta 200 contava como "bans
    // lidos", mesmo a página de erro ou de "muitos pedidos" do Steam: GameBans ficava 0 e a conta banida voltava a "Clean" e à rotação.
    static void PaginaDeErroLimpaBan(Action<string, bool, string> check)
    {
        const string id = "76561198000000071";
        string Page(string id64, string box) => "<html><script>g_rgProfileData = {\"url\":\"https:\\/\\/steamcommunity.com\\/profiles\\/" + id64
            + "\\/\",\"steamid\":\"" + id64 + "\",\"personaname\":\"ana\",\"summary\":\"\"};</script><div class=\"profile_ban_status\">" + box
            + "</div><span class=\"friendPlayerLevelNum\">12</span></html>";
        var banned = Steam.BansFromPage(Page(id, "1 game ban on record | 30 day(s) since last ban"), id);
        var clean = Steam.BansFromPage(Page(id, ""), id);
        var error = Steam.BansFromPage("<html><title>Steam Community :: Error</title><h3>An error was encountered while processing your request:</h3>"
            + "<a href=\"https://steamcommunity.com/login/home/?goto=profiles%2F" + id + "%2F\">Sign in</a></html>", id);
        var tooMany = Steam.BansFromPage("<html>Too Many Requests</html>", id);
        var other = Steam.BansFromPage(Page("76561198000000072", ""), id);
        check("Contas: a página do perfil só conta como bans lidos se for o perfil desta conta (uma página de erro não limpa o game ban)",
            banned is { GameBans: 1, DaysSinceLastBan: 30, Level: 12 } && clean is { GameBans: 0, VacBans: 0 } && error == null && tooMany == null && other == null,
            $"banido {banned}, limpo {clean}, erro {error}, muitos {tooMany}, outro {other}");

        // Lido na fonte: o FetchProfile usa o HttpClient estático e precisaria da rede
        var fetch = Body(Src("Core", "Steam", "SteamProfiles.cs"), "public static async Task<SteamProfile> FetchProfile(");
        check("Contas: o FetchProfile lê os bans da página só pelo BansFromPage, e só aí os dá por lidos",
            Before(fetch, "if (BansFromPage(html, steamId) is { } b)", "bansKnown = true;") && !fetch.Contains("BanCount(GameBanRe.Match(html))"), "");
    }

    // A expressão do link não estava ancorada ao fim do número: "…/profiles/765611980000000012" (18 dígitos, colado mal) lia os 17
    // primeiros, que são o SteamID de outra pessoa, e a marca ia para ela.
    static void LinkComDigitoAMais(Action<string, bool, string> check)
    {
        var mau = PlayerMatch.ParseProfile("https://steamcommunity.com/profiles/765611980000000012");
        var bom = PlayerMatch.ParseProfile("https://steamcommunity.com/profiles/76561198000000001/?l=english");
        var semBarra = PlayerMatch.ParseProfile("https://steamcommunity.com/profiles/76561198000000001");
        var comTexto = PlayerMatch.ParseProfile("steamcommunity.com/profiles/76561198000000001?tab=all");
        check("Jogadores: um link de perfil com um dígito a mais não dá o SteamID de outra pessoa (o certo continua a ler-se)",
            mau.SteamId == null && bom.SteamId == "76561198000000001" && semBarra.SteamId == "76561198000000001" && comTexto.SteamId == "76561198000000001",
            $"mau={mau.SteamId ?? "null"} bom={bom.SteamId ?? "null"}");
    }

    // Um PersonaName "{" ou "}" entre aspas é texto, como o Steam o lê: as contas a seguir continuam na lista e o loginusers.vdf dá a
    // volta igual (sem isso a troca de conta recusa escrever o ficheiro).
    static void ChavetaNoNome(Action<string, bool, string> check)
    {
        static string Users(string persona) => "\"users\"\n{\n\t\"76561198000000051\"\n\t{\n\t\t\"AccountName\"\t\t\"ana\"\n\t\t\"PersonaName\"\t\t\"" + persona
            + "\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n\t\"76561198000000052\"\n\t{\n\t\t\"AccountName\"\t\t\"bia\"\n\t\t\"PersonaName\"\t\t\"b\"\n\t}\n}\n";
        string Read(string persona)
        {
            var a = Steam.ParseAccounts(Users(persona));
            var ok = a.Count == 2 && a[0].PersonaName == persona && a[1].AccountName == "bia" && VdfNode.RoundTrips(Users(persona));
            return ok ? null : $"\"{persona}\": {a.Count} conta(s), ida e volta {VdfNode.RoundTrips(Users(persona))}";
        }
        var bad = new[] { Read("{"), Read("}") }.Where(x => x != null).ToList();
        check("Contas: um PersonaName \"{\" ou \"}\" entre aspas é texto: as contas a seguir leem-se e o loginusers.vdf dá a volta igual",
            bad.Count == 0, string.Join(" | ", bad));

        // A troca escreve-o: MarkForLogin marca a conta certa e o nome "{" fica igual
        var doc = VdfNode.Parse(Users("{"));
        Steam.MarkForLogin(doc.Child("users"), "76561198000000052", false, 1793308000);
        var after = Steam.ParseAccounts(doc.Write());
        check("Contas: com um nome \"{\" a troca marca a conta seguinte e o nome fica igual",
            after.Count == 2 && after[0].PersonaName == "{" && after[1].MostRecent && !after[0].MostRecent, string.Join(";", after.Select(x => $"{x.AccountName},{x.MostRecent}")));

        // O localconfig.vdf com um amigo chamado "{" ou "}": a conta recebe as launch options, só com a linha delas a mais, e lê-as no sítio
        static string Local(string friend) => "\"UserLocalConfigStore\"\n{\n\t\"friends\"\n\t{\n\t\t\"76561198000000053\"\n\t{\n\t\t\t\"name\"\t\t\"" + friend
            + "\"\n\t\t}\n\t}\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n"
            + "\t\t\t\t\t\t\"LastPlayed\"\t\t\"1764800000\"\n\t\t\t\t\t}\n\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n";
        const string line = "\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-condebug -conclearlog\"\n";
        string Launch(string friend)
        {
            var before = Local(friend);
            var p = Cs2LaunchOptions.Patch(before);
            var i = p.Text?.IndexOf(line, StringComparison.Ordinal) ?? -1;
            var ok = p.Changed && i > 0 && p.Text!.Remove(i, line.Length) == before && Cs2LaunchOptions.Of(VdfNode.Parse(p.Text)) == "-condebug -conclearlog";
            return ok ? null : $"\"{friend}\": {p.Why}";
        }
        var lo = new[] { Launch("{"), Launch("}") }.Where(x => x != null).ToList();
        check("Contas: um localconfig.vdf com um amigo chamado \"{\" ou \"}\" recebe as launch options, só com a linha delas a mais", lo.Count == 0, string.Join(" | ", lo));

        // As chavetas sem aspas continuam a abrir e fechar secções, e as que sobram continuam a recusar a escrita
        check("Contas: chavetas sem aspas a mais continuam a não dar a volta (o ficheiro não se escreve)",
            !VdfNode.RoundTrips("\"users\"\n{\n}\n}\n") && !VdfNode.RoundTrips("\"a\" \"{\" \"b\" \"c\" }"), "");
    }

    // A troca de conta fecha o Steam (-shutdown e, passados 20 s, Kill): só perguntava com o CS2 aberto, e o Dota 2 ou o Deadlock
    // abertos morriam sem pergunta, também numa automação "Next account".
    static void OutrosJogos(Action<string, bool, string> check)
    {
        var open = Steam.OtherGamesOpen(g => true);
        var none = Steam.OtherGamesOpen(g => g.AppId == RegionGames.Cs2.AppId);
        check("Outros jogos: o Dota 2 e o Deadlock abertos contam, o CS2 não (tem a sua pergunta)",
            open.SequenceEqual(new[] { "Dota 2", "Deadlock" }) && none.Count == 0, string.Join(",", open) + " | " + string.Join(",", none));
        check("Outros jogos: nenhum aberto, segue; abertos, pergunta-te; numa automação, nunca fecha o jogo",
            MainWindow.OtherGamesWhen(0, false) == MainWindow.OtherGamesStep.Go && MainWindow.OtherGamesWhen(0, true) == MainWindow.OtherGamesStep.Go
            && MainWindow.OtherGamesWhen(1, false) == MainWindow.OtherGamesStep.Ask && MainWindow.OtherGamesWhen(2, true) == MainWindow.OtherGamesStep.Refuse, "");

        // Lido na fonte: a pergunta é da janela e os jogos são processos a sério. Antes de fechar o CS2 ou o Steam, em cada caminho que
        // fecha o Steam a partir das contas e do Join.
        var acc = Src("Views", "MainWindow.Accounts.cs");
        var sw = Body(acc, "async Task<bool> SwitchTo(AccountItem a");
        var add = Body(acc, "async void AccAdd_Click(");
        var restart = Body(Src("Views", "MainWindow.Servers.cs"), "async Task<bool> RestartSteamAndConnect(");
        var may = Body(acc, "async Task<bool> OtherGamesMayClose(");
        check("Outros jogos: trocar de conta, Add account e Restart Steam perguntam antes de fechar o Steam (antes de fechar o CS2 na troca)",
            Before(sw, "OtherGamesMayClose(", "_cs2.Close(") && Before(sw, "OtherGamesMayClose(", "Steam.SwitchTo(")
            && Before(add, "OtherGamesMayClose(", "Steam.AddNew(") && Before(restart, "OtherGamesMayClose(", "Steam.Restart("), "");
        check("Outros jogos: a decisão vem do passo de automação (_autoStep), a recusa diz porquê e a pergunta tem Close Steam",
            may.Contains("OtherGamesWhen(open.Count, _autoStep.Value)") && may.Contains("Tone.Error") && may.Contains("Loc.T(\"Close Steam\")"), "");
        var quick = Body(acc, "Task<bool> QuickSwitch(string from)");
        var first = Body(acc, "async Task<bool> OtherGamesFirst(");
        var ban = Src("Views", "MainWindow.Kick.cs") is var kick && kick.IndexOf("Task<bool> RejoinAfterBan(string from)", StringComparison.Ordinal) is var bi && bi >= 0
            ? kick[bi..kick.IndexOf('\n', bi)] : "";
        check("Outros jogos: Next account e o rejoin depois de um ban perguntam (ou, numa automação, não correm) antes de mudar o IP, e a troca lá dentro não pergunta outra vez",
            Before(quick, "OtherGamesFirst(from, steps.Account,", "RunSwitch(") && Before(ban, "OtherGamesFirst(from, true,", "RunSwitch(")
            && Before(first, "OtherGamesMayClose(from)", "return await run();") && MainWindow.OtherGamesAccepted(true, false, new[] { "Dota 2" }) == "Dota 2"
            && may.Contains("_otherGamesOk.Value == string.Join(\",\", open)"), ban);

        // Steam cleanup e as launch options (botão e conta nova): a pergunta do Dota 2 e do Deadlock antes de fechar o Steam
        var clean = Body(Src("Views", "MainWindow.Cleanup.cs"), "async Task CleanGo(bool closeOnly)");
        var lo = Src("Views", "MainWindow.LaunchOptions.cs");
        var loNew = Body(lo, "async Task RestartSteamForLaunchOptions(string name)");
        var loBtn = Body(lo, "async void LaunchOpts_Click(");
        check("Outros jogos: Steam cleanup e as launch options (o botão e a conta nova) perguntam antes de fechar o Steam",
            Before(clean, "OtherGamesMayClose(\"Steam cleanup\")", "closed = true;") && Before(clean, "OtherGamesMayClose(", "Steam.Close(")
            && Before(loNew, "OtherGamesMayClose(", "if (!yes)") && Before(loNew, "OtherGamesMayClose(", "Steam.Close(")
            && Before(loBtn, "OtherGamesMayClose(", "reopen = true;") && Before(loBtn, "OtherGamesMayClose(", "Steam.Close("), "");
    }

    // Com o idle do 730 a correr o Steam recusa abrir o CS2 ao lado do helper: Join e Reopen param esse idle antes do Steam.Launch.
    static void IdleDoCs2(Action<string, bool, string> check)
    {
        static (uint, GameRunState) G(uint app, GameRunState s) => (app, s);
        check("Idle do CS2: um helper no 730 (a correr ou a arrancar) para antes de abrir o CS2; outros jogos e um 730 parado não",
            SteamGames.StopsBeforeCs2Opens(new[] { G(730, GameRunState.Running) }) && SteamGames.StopsBeforeCs2Opens(new[] { G(440, GameRunState.Running), G(730, GameRunState.Starting) })
            && !SteamGames.StopsBeforeCs2Opens(new[] { G(440, GameRunState.Running) }) && !SteamGames.StopsBeforeCs2Opens(new[] { G(730, GameRunState.Stopped), G(730, GameRunState.Failed) })
            && !SteamGames.StopsBeforeCs2Opens(Array.Empty<(uint, GameRunState)>()), "");

        // Lido na fonte: abrir o CS2 precisa do Steam e da janela
        var connect = Body(Src("Views", "MainWindow.Servers.cs"), "async Task<bool> Connect(ServerItem s");
        var reopen = Body(Src("Views", "MainWindow.Kick.cs"), "async Task ReopenCs2WithConsole()");
        var stop = Body(Src("Views", "MainWindow.SteamGames.cs"), "async Task StopCs2IdleBeforeLaunch()");
        check("Idle do CS2: Join e Reopen param o idle do 730 antes de o Steam abrir o CS2",
            Before(connect, "StopCs2IdleBeforeLaunch()", "Steam.Launch(Cs2Launch.SteamArgs)") && Before(reopen, "StopCs2IdleBeforeLaunch()", "Steam.Launch(Cs2Launch.SteamArgs)")
            && stop.Contains("StopBeforeCs2Opens()"), "");
    }

    /// <summary>Um ficheiro aberto onde a escrita falha (disco cheio): o que já tinha sido cortado fica cortado.</summary>
    sealed class FailingWrite : FileStream
    {
        public FailingWrite(string path) : base(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read) { }
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("There is not enough space on the disk.");
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("There is not enough space on the disk.");
    }

    // O WriteAll cortava o ficheiro (SetLength(0)) e só depois escrevia: uma escrita que falha deixava o loginusers.vdf vazio. E a cópia
    // .srt-backup de antes não ia ao disco (sem Flush(true)).
    static void LoginUsers(Action<string, bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-contas-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "loginusers.vdf");
            const string before = "\"users\"\n{\n\t\"76561198000000061\"\n\t{\n\t\t\"AccountName\"\t\t\"ana\"\n\t}\n}\n";
            string Fails(string next)
            {
                File.WriteAllText(path, before);
                try
                {
                    using var fs = new FailingWrite(path);
                    Steam.WriteAll(fs, Encoding.UTF8.GetBytes(next));
                }
                catch (IOException) { }
                return File.ReadAllText(path);
            }
            var same = Fails(before.Replace("ana", "bia"));
            var longer = Fails(before.Replace("ana", "a-much-longer-account-name"));
            check("Contas: uma escrita do loginusers.vdf que falha deixa o ficheiro como estava, nunca vazio (do mesmo tamanho e maior)",
                same == before && longer == before, $"{same.Length} e {longer.Length} caracteres");

            // A escrita que corre bem: maior e depois menor, sem restos do texto de antes
            File.WriteAllText(path, before);
            var big = before.Replace("ana", "a-much-longer-account-name");
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) Steam.WriteAll(fs, Encoding.UTF8.GetBytes(big));
            var grown = File.ReadAllText(path);
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) Steam.WriteAll(fs, Encoding.UTF8.GetBytes(before));
            check("Contas: o loginusers.vdf escreve-se inteiro, a crescer ou a encolher, sem restos", grown == big && File.ReadAllText(path) == before, "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // Lido na fonte: que a cópia chegou ao disco só se vê cortando a energia a meio
        var backup = Body(Src("Core", "Steam", "SteamAccounts.cs"), "static string BackupLoginUsers(");
        check("Contas: a cópia .srt-backup do loginusers.vdf vai ao disco (Flush(true)) antes de o ficheiro ser escrito",
            backup.Length > 0 && backup.Contains("Flush(true)"), "");
    }
}
