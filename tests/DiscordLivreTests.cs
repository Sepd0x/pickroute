using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json.Nodes;
using SRT;
using SRT.Core;

// Mais liberdade no Discord (src/Core/DiscordLook.cs): imagens próprias por link (grande e pequena), o texto ao passar o rato, o link
// ao clicar na imagem grande, linhas diferentes no menu, em matchmaking e num servidor da comunidade, {round} e {gamemode}, o tempo
// desde o início da partida e as aparências guardadas. Uma verificação por mudança. IPs de documentação (192.0.2.x, 203.0.113.x).
static class DiscordLivreTests
{
    static DateTime U(int h, int mi = 0) => new(2026, 12, 6, h, mi, 0, DateTimeKind.Utc);

    static readonly PresenceState Menu = new(true, U(20), true, PlayWhere.Menu);
    static readonly PresenceState Partida = new(true, U(20), false, PlayWhere.Matchmaking, Score: "CT 8 : 5 T", Round: 14, GameMode: "premier", MatchSince: U(20, 40));
    static readonly PresenceState Comunidade = new(true, U(20), true, PlayWhere.Community, "de_mirage", "Retakes EU", Round: 9, GameMode: "casual", MatchSince: U(20, 30));

    public static void Run(Action<string, bool, string> check)
    {
        ImagemPropria(check);
        TextoERato(check);
        LinhasPorSitio(check);
        RondaEModo(check);
        TempoDaPartida(check);
        Aparencias(check);
        Copia(check);
        Pagina(check);
        Afinacoes(check);
        DesligarAntesDoReady(check).GetAwaiter().GetResult();
        RedirecionamentosVistosAntes(check).GetAwaiter().GetResult();
    }

    /// <summary>Answers each request with what the test says, and keeps the addresses asked (no network).</summary>
    sealed class Respostas(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<Uri> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri);
            return Task.FromResult(answer(request.RequestUri));
        }
    }

    static HttpResponseMessage Para(string to)
    {
        var r = new HttpResponseMessage(System.Net.HttpStatusCode.Found);
        r.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
        return r;
    }

    /// <summary>
    /// A redirect of the preview's own image is checked before the next address is asked: the client doesn't follow redirects
    /// itself, a redirect to an IP, this PC or plain http is never asked, and no more than three are followed.
    /// </summary>
    static async Task RedirecionamentosVistosAntes(Action<string, bool, string> check)
    {
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "DiscordLook.cs"));
        var own = src[src.IndexOf("public static class DiscordOwnImages", StringComparison.Ordinal)..src.IndexOf("public static class DiscordSiteImages", StringComparison.Ordinal)];
        check("Discord livre: o cliente da imagem própria não segue redirecionamentos sozinho (cada destino é visto antes do pedido)",
            own.Contains("new HttpClient(PublicHosts.Handler())") && !PublicHosts.Handler().AllowAutoRedirect && !own.Contains("AllowAutoRedirect = true"), "");

        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
        foreach (var to in new[] { "https://192.0.2.7/x.png", "https://localhost/x.png", "http://i.example.com/x.png", "https://printer.local/x.png" })
        {
            var h = new Respostas(u => u.Host == "i.example.com" && u.Scheme == "https" ? Para(to) : new HttpResponseMessage { Content = new ByteArrayContent(png) });
            using var http = new HttpClient(h);
            var bytes = await DiscordOwnImages.Get("https://i.example.com/a.png", http);
            check("Discord livre: um redirecionamento da imagem para " + to + " nunca é pedido", bytes == null && h.Asked.Count == 1, string.Join(" ", h.Asked));
        }

        var boa = new Respostas(u => u.AbsolutePath == "/a.png" ? Para("/b.png") : u.Host == "i.example.com" ? Para("https://cdn.example.org/c.png")
            : new HttpResponseMessage { Content = new ByteArrayContent(png) });
        using (var http = new HttpClient(boa))
        {
            var bytes = await DiscordOwnImages.Get("https://i.example.com/a.png", http);
            check("Discord livre: redirecionamentos para sites https por nome (também relativos) chegam à imagem",
                bytes != null && bytes.SequenceEqual(png) && string.Join(" ", boa.Asked) == "https://i.example.com/a.png https://i.example.com/b.png https://cdn.example.org/c.png",
                string.Join(" ", boa.Asked));
        }

        var n = 0;
        var roda = new Respostas(_ => Para("https://i.example.com/" + ++n + ".png"));
        using (var http = new HttpClient(roda))
        {
            var bytes = await DiscordOwnImages.Get("https://i.example.com/a.png", http);
            check("Discord livre: no máximo três redirecionamentos da imagem são seguidos", bytes == null && roda.Asked.Count == 1 + DiscordOwnImages.MaxRedirects,
                roda.Asked.Count.ToString());
        }
    }

    /// <summary>Depois da avaliação: presets, Count from só com o tempo, a nota do Hide usernames, a pré-visualização que segue a página.</summary>
    static void Afinacoes(Action<string, bool, string> check)
    {
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        var cs = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs"));
        check("Discord livre: com Hide usernames ligado a página diz que {map}, {server}, {score}, {round} e o tempo vão vazios",
            xaml.Contains("x:Name=\"DcHiddenNote\"") && xaml.Contains("Hide usernames is on: {map}, {server}, {score}, {round}, {players} and the time stay empty on Discord")
            && cs.Contains("DcHiddenNote.Visibility = HideLogins ? Visibility.Visible : Visibility.Collapsed;"), "");
        check("Discord livre: Count from só aparece com Show time played ligado",
            xaml.Contains("x:Name=\"DcTimeFromRow\"") && cs.Contains("DcTimeFromRow.Visibility = l.ShowTime ? Visibility.Visible : Visibility.Collapsed;"), "");
        check("Discord livre: chamam-se presets, e a imagem própria Custom image (por link ou enviada do PC)",
            xaml.Contains("Text=\"Saved presets\"") && !xaml.Contains("Saved looks") && DiscordText.Large("url").Name == "Custom image", "");
        check("Discord livre: um preset mudado na página diz que tem mudanças por guardar",
            cs.Contains("\"{0} has changes that aren't saved. Press Save to keep them.\""), "");
        check("Discord livre: Lines for marca os sítios com linhas próprias, e a pré-visualização segue a página ao rolar",
            cs.Contains("Loc.F(\"{0} · own lines\"") && xaml.Contains("ScrollChanged=\"DcScroll_Changed\"") && xaml.Contains("x:Name=\"DcRightCol\""), "");
    }

    /// <summary>
    /// Desligar o Discord enquanto a ligação espera o READY: o pipe fecha-se e nada é publicado depois (antes a ligação só estava numa
    /// variável local até ao READY, o Dispose não a via e a atividade ia na mesma).
    /// </summary>
    static async Task DesligarAntesDoReady(Action<string, bool, string> check)
    {
        var prefix = "pickroute-test-ready-" + Guid.NewGuid().ToString("N")[..8] + "-";
        using var server = new System.IO.Pipes.NamedPipeServerStream(prefix + "0", System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        var hello = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var serverTask = Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await server.WaitForConnectionAsync(cts.Token);
            await DiscordPresence.ReadFrame(server, cts.Token);
            hello.TrySetResult();
            await release.Task;
            try
            {
                await server.WriteAsync(DiscordPresence.Frame(DiscordPresence.Op.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\"}"), cts.Token);
                var (_, body) = await DiscordPresence.ReadFrame(server, cts.Token);
                return body;   // something came after READY: published after being turned off
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or OperationCanceledException or ObjectDisposedException) { return null; }
        });
        var dp = new DiscordPresence("1234567890123456789", prefix, _ => true);
        var update = dp.Update(true, new PresenceState(true, U(20), true), U(21));
        var saw = await Task.WhenAny(hello.Task, Task.Delay(TimeSpan.FromSeconds(15))) == hello.Task;
        dp.Dispose();
        release.TrySetResult();
        await update.WaitAsync(TimeSpan.FromSeconds(15));
        var after = await serverTask.WaitAsync(TimeSpan.FromSeconds(20));
        check("Discord livre: desligar antes do READY fecha o pipe e nada é publicado depois", saw && after == null && !dp.Connected, after ?? "");
        await dp.Update(true, new PresenceState(true, U(20), true), U(22));
        check("Discord livre: depois de desligado, uma atualização atrasada não volta a abrir o pipe", !dp.Connected, "");
    }

    static void ImagemPropria(Action<string, bool, string> check)
    {
        var t = U(21);
        const string Link = "https://i.example.com/my/avatar.png";
        var a = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "url", LargeUrl = "  " + Link + " " }, t)!;
        check("Discord livre: a imagem grande própria vai pelo seu link https (sem espaços)", (string)a["assets"]?["large_image"] == Link, a.ToJsonString());
        check("Discord livre: a imagem própria sem texto escolhido não leva texto ao passar o rato", a["assets"]?["large_text"] == null, a.ToJsonString());
        var maus = new[]
        {
            "http://i.example.com/a.png", "https://203.0.113.5/a.png", "https://localhost/a.png", "https://" + "me" + ":" + "x" + "@" + "i.example.com/a.png",
            "https://i.example.com/203.0.113.5/a.png", "https://i.example.com/" + new string('a', DiscordText.MaxImageUrl), "https://i.example.com/a b.png", "",
        };
        var errados = maus.Where(u => DiscordText.ImageUrlProblem(u) == null).ToList();
        check("Discord livre: um link de imagem só passa com https, um nome de site, sem IP, sem nome e password, até 256", errados.Count == 0, string.Join(" | ", errados));
        var mau = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "url", LargeUrl = "http://i.example.com/a.png" }, t)!;
        check("Discord livre: com um link mau a imagem grande é o logo (o ícone da aplicação, sem large_image; nunca uma imagem partida nem o link)",
            mau["assets"]?["large_image"] == null && !mau.ToJsonString().Contains("i.example.com"), mau.ToJsonString());
        var pequena = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "route", SmallImage = "url", SmallUrl = "https://i.example.com/s.gif" }, t)!;
        var pequenaMa = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "route", SmallImage = "url", SmallUrl = "ftp://x" }, t)!;
        var semGrande = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "none", SmallImage = "url", SmallUrl = "https://i.example.com/s.gif" }, t)!;
        check("Discord livre: a imagem pequena própria vai pelo link; com um link mau, ou sem imagem grande, não vai",
            (string)pequena["assets"]?["small_image"] == "https://i.example.com/s.gif" && pequenaMa["assets"]?["small_image"] == null && semGrande["assets"]?["small_image"] == null,
            pequena.ToJsonString());
        check("Discord livre: os links de ficheiros enviados no Discord (que caducam) são avisados, os outros não",
            DiscordText.ExpiresSoon("https://cdn.discordapp.com/attachments/1/2/a.png?ex=6750&is=674f&hm=ab")
            && DiscordText.ExpiresSoon("https://media.discordapp.net/attachments/1/2/a.png?width=1&ex=6750")
            && !DiscordText.ExpiresSoon(Link) && !DiscordText.ExpiresSoon("https://cdn.discordapp.com/avatars/1/a.png"), "");
        check("Discord livre: a pré-visualização só entrega ao descodificador PNG, JPEG, GIF ou WebP (pelos primeiros bytes)",
            DiscordOwnImages.IsPicture([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]) && DiscordOwnImages.IsPicture([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0])
            && DiscordOwnImages.IsPicture("GIF89a......"u8) && DiscordOwnImages.IsPicture("RIFF\0\0\0\0WEBP"u8)
            && !DiscordOwnImages.IsPicture("<html><body>"u8) && !DiscordOwnImages.IsPicture("RIFF\0\0\0\0AVI "u8) && !DiscordOwnImages.IsPicture([0x89, 0x50]), "");
        check("Discord livre: um redirecionamento da imagem só é seguido para outro site https por nome (nunca um IP nem este PC)",
            DiscordOwnImages.GoodEnd(new Uri("https://cdn.example.org/a.png")) && !DiscordOwnImages.GoodEnd(new Uri("http://cdn.example.org/a.png"))
            && !DiscordOwnImages.GoodEnd(new Uri("https://192.0.2.7/a.png")) && !DiscordOwnImages.GoodEnd(new Uri("https://localhost/a.png"))
            && !DiscordOwnImages.GoodEnd(new Uri("https://printer.local/a.png")) && !DiscordOwnImages.GoodEnd(null), "");
        check("Discord livre: o link próprio também está no fim de cada lista de imagens",
            DiscordText.Images.Where(i => !i.Small).Last().Key == "url" && DiscordText.Images.Where(i => i.Small).Last().Key == "url"
            && DiscordText.Large("url").File == null, "");
        check("Discord livre: uma imagem própria (ou um texto de rato) já não é a aparência de origem",
            !new DiscordLook { LargeUrl = Link }.IsDefault && !new DiscordLook { LargeText = "hi" }.IsDefault && new DiscordLook().IsDefault, "");
    }

    static void TextoERato(Action<string, bool, string> check)
    {
        var t = U(21);
        var look = new DiscordLook { LargeImage = "route", LargeText = "Grinding {gamemode} 203.0.113.9", SmallImage = "logo", SmallText = "{round}", ShareScore = true };
        var a = DiscordText.Activity(Partida, look, t)!;
        check("Discord livre: o texto ao passar o rato é o da pessoa, com marcadores e limpo (sem IP)",
            (string)a["assets"]?["large_text"] == "Grinding Premier" && (string)a["assets"]?["small_text"] == "Round 14", a.ToJsonString());
        var origem = DiscordText.Activity(Partida, new DiscordLook { LargeImage = "route" }, t)!;
        check("Discord livre: sem texto escolhido fica o da imagem", ((string)origem["assets"]?["large_text"])?.StartsWith("Pickroute") == true, origem.ToJsonString());
        var link = DiscordText.Activity(Partida, new DiscordLook { LargeImage = "route", LargeLink = "https://twitch.tv/someone" }, t)!;
        var linkMau = DiscordText.Activity(Partida, new DiscordLook { LargeImage = "route", LargeLink = "javascript:alert(1)" }, t)!;
        var linkSemImagem = DiscordText.Activity(Partida, new DiscordLook { LargeImage = "none", LargeLink = "https://twitch.tv/someone" }, t)!;
        check("Discord livre: a imagem grande abre o link escolhido (large_url), só https e só com imagem",
            (string)link["assets"]?["large_url"] == "https://twitch.tv/someone" && linkMau["assets"]?["large_url"] == null && linkSemImagem["assets"]?["large_url"] == null
            && DiscordText.ImageLinkProblem("") == null && DiscordText.ImageLinkProblem("https://203.0.113.4/x") != null, link.ToJsonString());
    }

    static void LinhasPorSitio(Action<string, bool, string> check)
    {
        var t = U(21);
        var look = new DiscordLook { Details = "Playing {game}", State = "{mode}", MenuDetails = "Waiting in the menu", MatchState = "{gamemode} · {score}", CommunityDetails = "Retakes with friends", ShareScore = true };
        var menu = DiscordText.Activity(Menu, look, t)!;
        var mm = DiscordText.Activity(Partida, look, t)!;
        var com = DiscordText.Activity(Comunidade, look, t)!;
        check("Discord livre: o menu usa as suas linhas; a que falta é a de todo o lado",
            (string)menu["details"] == "Waiting in the menu" && (string)menu["state"] == "In the menu", menu.ToJsonString());
        check("Discord livre: em matchmaking a segunda linha é a sua, a primeira a de todo o lado",
            (string)mm["details"] == "Playing Counter-Strike 2" && (string)mm["state"] == "Premier · CT 8 : 5 T", mm.ToJsonString());
        check("Discord livre: num servidor da comunidade usa as suas linhas", (string)com["details"] == "Retakes with friends", com.ToJsonString());
        var escondido = DiscordText.Activity(Comunidade with { Hidden = true }, look, t)!;
        check("Discord livre: com Hide usernames, num servidor da comunidade valem as linhas de todo o lado (as da comunidade diriam onde estás)",
            (string)escondido["details"] == "Playing Counter-Strike 2" && !escondido.ToJsonString().Contains("Retakes"), escondido.ToJsonString());
        var l = new DiscordLook();
        l.SetLinesAt(PlayWhere.Matchmaking, "a1", "a2");
        check("Discord livre: escrever as linhas de um sítio não toca nas outras",
            l.MatchDetails == "a1" && l.MatchState == "a2" && l.Details == null && l.MenuDetails == null && l.LinesAt(PlayWhere.Matchmaking) == ("a1", "a2") && !l.IsDefault, "");
    }

    static void RondaEModo(Action<string, bool, string> check)
    {
        var t = U(21);
        var com = new DiscordLook { ShareScore = true };
        check("Discord livre: {round} escreve a ronda, só com Share the score ligado e sem Hide usernames",
            DiscordText.Fill("{round}", Partida, com, t) == "Round 14" && DiscordText.Fill("{round}", Partida, new DiscordLook(), t) == null
            && DiscordText.Fill("{round}", Partida with { Hidden = true }, com, t) == null && DiscordText.Fill("{round}", Menu, com, t) == null, "");
        check("Discord livre: {gamemode} escreve o modo como o CS2 o diz (Premier, Wingman); vazio fora de uma partida",
            DiscordText.Fill("{gamemode}", Partida, null, t) == "Premier" && DiscordText.Fill("{gamemode}", Partida with { GameMode = "scrimcomp2v2" }, null, t) == "Wingman"
            && DiscordText.Fill("{gamemode}", Menu, null, t) == null, "");
        check("Discord livre: os marcadores novos estão na lista", DiscordText.Markers.Contains("{round}") && DiscordText.Markers.Contains("{gamemode}"), "");
        var ext = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Extras.cs"));
        var gs = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.GameState.cs"));
        check("Discord livre: a app passa a ronda, o modo e o início da partida do Game State Integration ao Discord",
            ext.Contains("GameRound, GameModeNow, _match.InMatch ? _matchSince : null") && gs.Contains("_matchSince = DateTime.UtcNow;") && gs.Contains("_matchSince = null;"), "");
    }

    static void TempoDaPartida(Action<string, bool, string> check)
    {
        var t = U(21);
        long Start(JsonObject a) => (long)a["timestamps"]!["start"]!;
        var partida = DiscordText.Activity(Partida, new DiscordLook { TimeFrom = DiscordTimeFrom.MatchStarted }, t)!;
        var desdeCs2 = DiscordText.Activity(Partida, new DiscordLook(), t)!;
        var foraDePartida = DiscordText.Activity(Menu, new DiscordLook { TimeFrom = DiscordTimeFrom.MatchStarted }, t)!;
        check("Discord livre: o tempo pode contar desde o início da partida; fora de uma partida conta desde que o CS2 abriu",
            Start(partida) == new DateTimeOffset(U(20, 40)).ToUnixTimeSeconds() && Start(desdeCs2) == new DateTimeOffset(U(20)).ToUnixTimeSeconds()
            && Start(foraDePartida) == new DateTimeOffset(U(20)).ToUnixTimeSeconds() && !new DiscordLook { TimeFrom = DiscordTimeFrom.MatchStarted }.IsDefault, "");
    }

    static void Aparencias(Action<string, bool, string> check)
    {
        var list = new List<DiscordProfile>();
        var a = new DiscordLook { Name = "Ranked grind", Buttons = [new() { Label = "Stream", Url = "https://twitch.tv/x" }] };
        check("Discord livre: guardar uma aparência guarda uma cópia (mudar a página depois não a muda)",
            DiscordProfiles.Save(list, " Ranked ", a) && list.Count == 1 && list[0].Name == "Ranked" && list[0].Look.SameAs(a) && !ReferenceEquals(list[0].Look, a)
            && (a.Buttons[0].Label = "Other") != null && list[0].Look.Buttons[0].Label == "Stream", "");
        check("Discord livre: o mesmo nome (maiúsculas à parte) substitui no seu lugar",
            DiscordProfiles.Save(list, "Chill", new DiscordLook { Name = "Chill" }) && DiscordProfiles.Save(list, "RANKED", new DiscordLook { Name = "New" })
            && list.Count == 2 && list[0].Name == "RANKED" && list[0].Look.Name == "New", string.Join(",", list.Select(p => p.Name)));
        for (var i = 0; i < 20; i++) DiscordProfiles.Save(list, "Look " + i, new DiscordLook());
        check("Discord livre: no máximo 10 aparências guardadas", list.Count == DiscordProfiles.Max && !DiscordProfiles.Save(list, "One more", new DiscordLook()), list.Count.ToString());
        check("Discord livre: o nome de uma aparência tem de 1 a 32 caracteres, sem caracteres especiais",
            DiscordProfiles.NameProblem(" ") != null && DiscordProfiles.NameProblem(new string('x', 33)) != null && DiscordProfiles.NameProblem("a\u202Eb") != null
            && DiscordProfiles.NameProblem("Ranked 🎯") == null && !DiscordProfiles.Save(list, "", new DiscordLook()), "");
        check("Discord livre: a aparência igual à da página é a escolhida na lista",
            DiscordProfiles.Matching(list, new DiscordLook { Name = "Chill" })?.Name == "Chill" && DiscordProfiles.Matching(list, new DiscordLook { Name = "Nope" }) == null, "");
    }

    static void Copia(Action<string, bool, string> check)
    {
        JsonObject Look() => new() { ["Details"] = "x", ["LargeImage"] = "url", ["LargeUrl"] = "https://i.example.com/a.png", ["SmallUrl"] = "https://i.example.com/b.png", ["LargeLink"] = "https://example.com" };
        var settings = new JsonObject
        {
            ["Mode"] = "servers",
            ["DiscordLook"] = Look(),
            ["DiscordProfiles"] = new JsonArray(new JsonObject { ["Name"] = "Theirs", ["Look"] = Look() }),
        };
        var manifest = "{\"Kind\":\"pickroute-backup\",\"Format\":1,\"App\":\"Pickroute 1.2.0\"}";
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (n, txt) in new[] { ("pickroute-backup.json", manifest), ("settings.json", settings.ToJsonString()) })
                using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(txt);
        }
        ms.Position = 0;
        var plan = SettingsBackup.Inspect(ms);
        var vem = typeof(BackupPlan).GetField("Settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(plan) as JsonObject;
        var look = vem?["DiscordLook"] as JsonObject;
        var perfil = vem?["DiscordProfiles"]?[0]?["Look"] as JsonObject;
        check("Discord livre: uma cópia de outra pessoa nunca traz links de imagens, nem na aparência nem nas guardadas (as linhas e os nomes vêm)",
            plan.Ok && look != null && perfil != null && (string)look["Details"] == "x" && (string)vem["DiscordProfiles"][0]["Name"] == "Theirs"
            && new[] { look, perfil }.All(l => l["LargeUrl"] == null && l["SmallUrl"] == null && l["LargeLink"] == null)
            && plan.ComesBackOff.Any(x => x.Contains("image links")), string.Join(" | ", plan.Problems) + " / " + vem?.ToJsonString());
    }

    static void Pagina(Action<string, bool, string> check)
    {
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        var cs = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs"));
        int At(string name) => xaml.IndexOf("x:Name=\"" + name + "\"", StringComparison.Ordinal);
        check("Discord livre: na página, as aparências guardadas vêm primeiro e Lines for vem antes da primeira linha",
            At("DcProfileBox") > 0 && At("DcProfileBox") < At("DcNameBox") && At("DcPlaceBox") > At("DcNameBox") && At("DcPlaceBox") < At("DcDetailsBox"), "");
        check("Discord livre: na página, os marcadores {round} e {gamemode}, o link e o texto de cada imagem, e Count from",
            xaml.Contains("Tag=\"{}{round}\"") && xaml.Contains("Tag=\"{}{gamemode}\"") && At("DcLargeUrl") > 0 && At("DcSmallUrl") > 0
            && At("DcLargeText") > 0 && At("DcSmallText") > 0 && At("DcLargeLink") > 0 && At("DcTimeFromBox") > 0, "");
        check("Discord livre: a pré-visualização carrega a imagem própria só fora do demo, depois de parar de escrever",
            cs.Contains("if (!_demo && !_dcOwnFailed.Contains(url)") && cs.Contains("Interval = TimeSpan.FromMilliseconds(700)") && cs.Contains("DiscordOwnImages.Get(url)"), "");
        check("Discord livre: escolher uma aparência guardada sobre uma não guardada pergunta primeiro",
            cs.Contains("!Look.IsDefault && DiscordProfiles.Matching(list, Look) == null"), "");
    }
}
