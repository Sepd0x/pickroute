using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// O Discord à medida de cada um (src/Core/DiscordLook.cs): as duas linhas com marcadores, o que nunca passa (IP, Steam ID, caracteres
// de controlo), os limites do Discord (128 caracteres, 2 botões de 32, links até 512 e só https), as imagens do site, o ID próprio e a
// cópia de outra pessoa que traz o Discord desligado. IPs de documentação (192.0.2.x, 198.51.100.x, 203.0.113.x).
static class DiscordPersonalizadoTests
{
    static DateTime U(int h, int mi = 0) => new(2026, 12, 4, h, mi, 0, DateTimeKind.Utc);

    static readonly PresenceState Comunidade = new(true, U(20), true, PlayWhere.Community, "de_dust2", "Retakes EU");

    public static void Run(Action<string, bool, string> check)
    {
        Marcadores(check);
        MapaDaConsola(check);
        Limpeza(check);
        Limites(check);
        Botoes(check);
        IdProprio(check);
        Atividade(check);
        NuncaUmIp(check);
        Copia(check);
        Ligacoes(check);
        EscondeLogo(check);
        NomeProprio(check);
    }

    /// <summary>
    /// O nome em cima é de cada um: "name" na atividade (o Discord escreve-o em vez do nome da aplicação, também na lista de membros com
    /// status_display_type 0). Vazio fica o da aplicação. Limpo como as linhas; o logo nunca é obrigatório.
    /// </summary>
    static void NomeProprio(Action<string, bool, string> check)
    {
        var t = U(21, 5);
        var origem = DiscordText.Activity(Comunidade, new DiscordLook(), t)!;
        check("Discord: sem nome próprio a atividade não leva name (fica o nome da aplicação)",
            origem["name"] == null && origem["status_display_type"] == null && DiscordText.NameOf(new DiscordLook { Name = "   " }, Comunidade, t) == null, origem.ToJsonString());
        var meu = DiscordText.Activity(Comunidade, new DiscordLook { Name = "Ranked grind" }, t)!;
        check("Discord: o nome que a pessoa escreve vai em name, com status_display_type 0",
            (string)meu["name"] == "Ranked grind" && (int?)meu["status_display_type"] == 0, meu.ToJsonString());
        check("Discord: o nome aceita marcadores ({game} é Counter-Strike 2)",
            DiscordText.NameOf(new DiscordLook { Name = "{game}" }, Comunidade, t) == "Counter-Strike 2", "");
        var sujo = DiscordText.NameOf(new DiscordLook { Name = "Me 203.0.113.5 " + new string('x', 200) }, Comunidade, t);
        check("Discord: o nome é limpo como as linhas (sem IP, 128 no máximo; um só carácter não vai)",
            sujo != null && !sujo.Contains("203.") && sujo.Length <= DiscordText.MaxText && DiscordText.NameOf(new DiscordLook { Name = "x" }, Comunidade, t) == null, sujo ?? "");
        check("Discord: um nome próprio já não é o de origem", !new DiscordLook { Name = "Ranked grind" }.IsDefault && new DiscordLook { Name = " " }.IsDefault, "");
        var semLogo = DiscordText.Activity(Comunidade, new DiscordLook { Name = "Ranked grind", LargeImage = "none" }, t)!;
        // Sem large_image o Discord desenha o ícone da aplicação (o logo da Pickroute): No image manda uma imagem transparente
        check("Discord: No image manda a imagem transparente (nunca o logo nem o ícone da aplicação), sem texto ao passar o rato",
            (string)semLogo["assets"]?["large_image"] == DiscordText.SiteImages + "blank.png" && semLogo["assets"]?["large_text"] == null
            && !semLogo.ToJsonString().Contains("logo"), semLogo.ToJsonString());
        var transparente = Path.Combine(SecurityTests.Repo(), "src", "Assets", "Discord", "blank.png");
        var png = System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(File.ReadAllBytes(transparente)),
            System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
        var argb = new System.Windows.Media.Imaging.FormatConvertedBitmap(png, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var px = new byte[argb.PixelWidth * argb.PixelHeight * 4];
        argb.CopyPixels(px, argb.PixelWidth * 4, 0);
        check("Discord: a imagem de No image é toda transparente, 512 como as outras, e a do site é a mesma",
            argb.PixelWidth == 512 && argb.PixelHeight == 512 && px.Where((_, i) => i % 4 == 3).All(a => a == 0)
            && File.ReadAllBytes(transparente).SequenceEqual(File.ReadAllBytes(Path.Combine(SecurityTests.Repo(), "site", "img", "discord", "blank.png"))),
            $"{argb.PixelWidth}x{argb.PixelHeight}");
        var soEscudo = DiscordText.Activity(Comunidade, new DiscordLook { LargeImage = "none", SmallImage = "protection" }, t)!;
        var comEscudo = DiscordText.Activity(Comunidade, new DiscordLook { LargeImage = "route", SmallImage = "protection" }, t)!;
        check("Discord: a imagem pequena só vai com uma grande (com No image não vai; como a pré-visualização a mostra)",
            soEscudo["assets"]?["small_image"] == null && comEscudo["assets"]?["small_image"] != null, soEscudo.ToJsonString());
        check("Discord: na página, a imagem pequena fica desativada com No image",
            File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs")).Contains("DcSmallBox.IsEnabled = DiscordText.Large(l.LargeImage).Key != \"none\""), "");
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        check("Discord: na página, o Nome vem antes da primeira linha", xaml.IndexOf("x:Name=\"DcNameBox\"", StringComparison.Ordinal) is var n and > 0
            && n < xaml.IndexOf("x:Name=\"DcDetailsBox\"", StringComparison.Ordinal), "");
        var pagina = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs"));
        check("Discord: a pré-visualização e a linha de Shown as usam o nome escolhido",
            pagina.Contains("DcPvName.Text = (string)a?[\"name\"] ?? appName") && pagina.Contains("Loc.F(\"Playing {0} or Competing in {0}.\", DcPvName.Text)"), "");
    }

    /// <summary>O mesmo texto em dígitos e pontos de largura total (feito aqui: no código, o teste do repositório público lê-os como um IP).</summary>
    static string Largo(string s) => string.Concat(s.Select(c => c is >= '0' and <= '9' ? (char)(c - '0' + 0xFF10) : c == '.' ? (char)0xFF0E : c));

    static string F(string t, PresenceState s, DiscordLook l = null, DateTime? now = null) => DiscordText.Fill(t, s, l ?? new DiscordLook(), now ?? U(21, 5));

    static void Marcadores(Action<string, bool, string> check)
    {
        check("Discord à medida: {game} e {mode}", F("{game}", Comunidade) == "Counter-Strike 2" && F("{mode}", Comunidade) == "Community server"
            && F("{mode}", Comunidade with { Where = PlayWhere.Matchmaking }) == "Matchmaking" && F("{mode}", Comunidade with { Where = PlayWhere.Menu }) == "In the menu", "");
        check("Discord à medida: {time} em minutos e horas", F("{time}", Comunidade) == "1 h 05 min" && F("{time}", Comunidade, now: U(20, 42)) == "42 min"
            && F("CS {time}", Comunidade, now: U(20)) == "CS" && F("CS {time}", Comunidade with { Cs2Since = null }) == "CS", F("{time}", Comunidade));
        check("Discord à medida: {protected} só diz Protected; sem proteção fica vazio", F("{protected}", Comunidade) == "Protected"
            && F("{protected}", Comunidade with { Protected = false }) == null && F("{mode} · {protected}", Comunidade with { Protected = false }) == "Community server", "");
        check("Discord à medida: {map} e {server} vazios sem o interruptor", F("{map}", Comunidade) == null && F("{server}", Comunidade) == null
            && F("On {map} at {server}", Comunidade) == "On  at".Replace("  ", " "), F("On {map} at {server}", Comunidade));
        var share = new DiscordLook { ShareMap = true, ShareServer = true };
        check("Discord à medida: {map} e {server} com o interruptor", F("{map} · {server}", Comunidade, share) == "Dust2 · Retakes EU", F("{map} · {server}", Comunidade, share));
        check("Discord à medida: maiúsculas nos marcadores servem", F("{GAME} {Mode}", Comunidade) == "Counter-Strike 2 Community server", "");
        check("Discord à medida: um marcador que não existe fica como foi escrito", F("{ip} {nope}", Comunidade) == "{ip} {nope}", "");
        check("Discord à medida: o separador vai com o marcador vazio", F("{mode} · {map}", Comunidade) == "Community server"
            && F("{map} | {mode}", Comunidade) == "Community server" && F("{mode} · {map} · {protected}", Comunidade) == "Community server · Protected",
            F("{mode} · {map} · {protected}", Comunidade));
        check("Discord à medida: os nomes dos mapas", DiscordText.MapName("de_dust2") == "Dust2" && DiscordText.MapName("workshop/123456/de_ancient_night") == "Ancient Night"
            && DiscordText.MapName("cs_office") == "Office" && DiscordText.MapName("maps\\de_mirage.vpk") == "Mirage"
            && DiscordText.MapName("192.0.2.1") == null && DiscordText.MapName("de dust") == null && DiscordText.MapName("") == null && DiscordText.MapName(new string('a', 41)) == null, "");
        check("Discord à medida: o mapa de origem é o de outro sítio que não o mapa ({map} com um IP fica vazio)",
            F("{map}", Comunidade with { Map = "203.0.113.9" }, share) == null, "");
    }

    // O mapa que o Discord mostra vem do Cs2Console.Joined: entrar noutro servidor esquece o mapa do anterior
    static void MapaDaConsola(Action<string, bool, string> check)
    {
        check("Discord: entrar num servidor sem mapa ainda esquece o mapa antigo", DiscordText.MapAfterJoin(null) == null && DiscordText.MapAfterJoin("  ") == null, "");
        check("Discord: a linha do mapa guarda o mapa novo", DiscordText.MapAfterJoin(" de_mirage ") == "de_mirage", DiscordText.MapAfterJoin(" de_mirage "));
        var st = Comunidade with { Map = DiscordText.MapAfterJoin("de_mirage") };
        check("Discord: o mapa da consola chega ao {map}", DiscordText.MapName(st.Map) == "Mirage", DiscordText.MapName(st.Map));
    }

    static void Limpeza(Action<string, bool, string> check)
    {
        var casos = new[]
        {
            "Join 203.0.113.5:27015 now", "Join 203.0.113.5 now", "Join 203 . 0 . 113 . 5 now", "Join " + Largo("203.0.113.5") + " now", "Join 2001:db8::1 now",
            "Join [2001:db8:0:0:0:0:0:1]:27015 now", "Join 76561198000000021 now", "Join STEAM_1:0:12345 now", "Join [U:1:12345] now",
        };
        var maus = casos.Where(c => DiscordText.Clean(c) is not "Join now").ToList();
        check("Discord à medida: IPs (v4, v6, com porta, de largura total) e Steam IDs saem do texto", maus.Count == 0, string.Join(" | ", maus.Select(m => m + " => " + DiscordText.Clean(m))));
        check("Discord à medida: LooksPrivate apanha-os e deixa o resto", casos.All(DiscordText.LooksPrivate) && !DiscordText.LooksPrivate("Retakes EU 128 tick")
            && !DiscordText.LooksPrivate("Dust2 · 12:30") && !DiscordText.LooksPrivate("CS2 1.2.0"), "");
        var invisiveis = "a" + (char)0 + "b" + (char)0x202E + "c" + (char)10 + "d" + (char)0x200B + "e";
        check("Discord à medida: caracteres de controlo e invisíveis viram espaço", DiscordText.Clean(invisiveis) == "a b c d e", DiscordText.Clean(invisiveis));
        // A10: o nome que o servidor responde (A2S) é escrito por quem o gere: sem links, domínios nem convites
        var share = new DiscordLook { ShareServer = true, State = "{server}" };
        var nomes = new[] { "FREE KNIFE >> skins-drop.gg/claim", "Retakes | discord.gg/abc123", "Join https://example.com/x now", "Best " + string.Concat("scam.gg".Select(c => c == '.' ? (char)0xFF0E : (char)(c - 'a' + 0xFF41))) + " server" };
        var passou = nomes.Select(n => (string)DiscordText.Activity(Comunidade with { Server = n }, share, U(21))!["state"]).Where(s => s != null && Regex.IsMatch(s, @"\.gg|https?:|\.com|discord", RegexOptions.IgnoreCase)).ToList();
        check("Discord à medida: {server} com o nome A2S não leva links, domínios nem convites", passou.Count == 0
            && (string)DiscordText.Activity(Comunidade with { Server = "FREE KNIFE >> skins-drop.gg/claim" }, share, U(21))!["state"]! == "FREE KNIFE >>", string.Join(" | ", passou));
        check("Discord à medida: o nome do servidor sem o IP e cortado a 40", DiscordText.ServerName("198.51.100.7:27015 Retakes") == "Retakes"
            && DiscordText.ServerName(new string('x', 60))!.Length == DiscordText.MaxName && DiscordText.ServerName("198.51.100.7") == null, "");
    }

    static void Limites(Action<string, bool, string> check)
    {
        var longa = DiscordText.Clean(new string('a', 300))!;
        check("Discord à medida: uma linha fica com 128 caracteres no máximo", longa.Length == DiscordText.MaxText, longa.Length.ToString());
        var emoji = DiscordText.Clean(new string('a', 127) + "😀😀")!;
        check("Discord à medida: o corte nunca parte um emoji ao meio", emoji.Length == 127 && !char.IsHighSurrogate(emoji[^1]), emoji.Length.ToString());
        check("Discord à medida: menos de 2 caracteres não vai (o Discord recusa)", DiscordText.Clean("a") == null && DiscordText.Clean("  ") == null && DiscordText.Clean("ab") == "ab", "");
        var a = DiscordText.Activity(Comunidade, new DiscordLook { Details = "x", State = "{map}" }, U(21))!;
        check("Discord à medida: uma linha vazia fica de fora em vez de ir vazia", !a.ContainsKey("details") && !a.ContainsKey("state"), a.ToJsonString());
        var cheia = DiscordText.Activity(Comunidade, new DiscordLook { Details = string.Concat(Enumerable.Repeat("{game} ", 40)) }, U(21))!;
        check("Discord à medida: marcadores que crescem também ficam em 128", ((string)cheia["details"]!).Length <= DiscordText.MaxText, "");
    }

    static void Botoes(Action<string, bool, string> check)
    {
        check("Discord à medida: um botão https bom passa", DiscordText.ButtonProblem("My stream", "https://example.com/live?x=1#a") == null, "");
        var maus = new (string L, string U)[]
        {
            ("Site", "http://example.com"), ("Site", "javascript:alert(1)"), ("Site", "ftp://example.com"), ("Site", "steam://run/730"),
            ("Site", "https://user:" + "pw@example.com"), ("Site", "https://203.0.113.5/"), ("Site", "https://[2001:db8::1]/"), ("Site", "https://localhost/"),
            ("Site", "https://printer.local/"), ("Site", "https://example"), ("Site", "https://example.com/a b"), ("Site", "https://exa\u0000mple.com"),
            ("Site", "https://example.com/" + new string('a', 600)), ("Site", "https://example.com/?join=203.0.113.5:27015"),
            ("Site", "https://example.com/id/76561198000000021"), ("Site", "https://exámple.com"), ("Site", ""), ("", "https://example.com"),
            (new string('a', 33), "https://example.com"), ("Join 203.0.113.5", "https://example.com"), ("a" + (char)0x202E + "b", "https://example.com"),
        };
        var passaram = maus.Where(b => DiscordText.ButtonProblem(b.L, b.U) == null).ToList();
        check("Discord à medida: botões recusados (só https, nome de site, sem IP, sem senha, sem espaços, 32 e 512)", passaram.Count == 0,
            string.Join(" | ", passaram.Select(p => p.L + " " + p.U)));
        check("Discord à medida: cada recusa diz porquê", maus.All(b => !string.IsNullOrWhiteSpace(DiscordText.ButtonProblem(b.L, b.U))), "");
        var bons = DiscordText.GoodButtons([
            new() { Label = "Mau", Url = "http://example.com" }, new() { Label = " Um ", Url = " https://example.com/1 " },
            new() { Label = "Dois", Url = "https://example.org/2" }, new() { Label = "Três", Url = "https://example.net/3" }, null,
        ]);
        check("Discord à medida: só os bons e no máximo 2", bons.Count == 2 && bons[0].Label == "Um" && bons[0].Url == "https://example.com/1" && bons[1].Label == "Dois", "");
    }

    static void IdProprio(Action<string, bool, string> check)
    {
        // A9: a pré-visualização mostra o nome verdadeiro da aplicação, lido do Discord e limpo
        check("Discord à medida: o nome da aplicação vem do endereço público do Discord, limpo e cortado",
            DiscordApps.Url("123456789012345678") == "https://discord.com/api/v10/applications/123456789012345678/rpc"
            && DiscordApps.NameIn("{\"id\":\"1\",\"name\":\"Minecraft\"}") == "Minecraft"
            && DiscordApps.NameIn("{\"name\":\"Free skins 203.0.113.5\"}") == "Free skins"
            && DiscordApps.NameIn("{\"name\":\"" + new string('x', 200) + "\"}")!.Length == DiscordApps.MaxName
            && DiscordApps.NameIn("{\"name\":5}") == null && DiscordApps.NameIn("nope") == null && DiscordApps.NameIn("{\"message\":\"Unknown Application\"}") == null, "");
        var dc = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs"));
        check("Discord à medida: com um ID próprio a pré-visualização escreve o nome real (ou o ID), nunca um nome inventado",
            dc.Contains("var appName = DcAppName(l);") && dc.Contains("?? appName;") && dc.Contains("DiscordApps.Known(id)") && !dc.Contains("Your application's name"), "");
        check("Discord à medida: o ID próprio vazio é o da Pickroute", DiscordText.AppIdProblem("") == null && DiscordText.AppIdProblem(null) == null
            && DiscordText.AppIdFor(new DiscordLook()) == DiscordPresence.ApplicationId, "");
        check("Discord à medida: um ID próprio são só números", DiscordText.AppIdProblem("123456789012345678") == null && DiscordText.AppIdProblem(" 123456789012345678 ") == null
            && DiscordText.AppIdProblem("12345") != null && DiscordText.AppIdProblem("12345678901234567a") != null && DiscordText.AppIdProblem("https://discord.com/x") != null, "");
        check("Discord à medida: o ID próprio válido é o que se usa, o mau volta ao da Pickroute",
            DiscordText.AppIdFor(new DiscordLook { OwnAppId = " 123456789012345678 " }) == "123456789012345678"
            && DiscordText.AppIdFor(new DiscordLook { OwnAppId = "abc" }) == DiscordPresence.ApplicationId, "");
    }

    static void Atividade(Action<string, bool, string> check)
    {
        var origem = DiscordText.Activity(Comunidade, new DiscordLook(), U(21))!;
        check("Discord à medida: de origem, Playing, o jogo, o sítio, o tempo e o logo", (int)origem["type"]! == 0 && (string)origem["details"]! == "Counter-Strike 2"
            && (string)origem["state"]! == "Community server" && origem["timestamps"] != null
            && (string)origem["assets"]!["large_image"]! == DiscordText.SiteImages + "logo.png" && origem["assets"]!["small_image"] == null && origem["buttons"] == null, origem.ToJsonString());
        check("Discord à medida: de origem nada de mapa, servidor nem proteção", !origem.ToJsonString().Contains("Dust") && !origem.ToJsonString().Contains("Retakes")
            && !origem.ToJsonString().Contains("rotected"), "");
        check("Discord à medida: uma DiscordLook nova é a de origem", new DiscordLook().IsDefault && !new DiscordLook { ShareMap = true }.IsDefault && new Settings().DiscordLook.IsDefault, "");
        var minha = DiscordText.Activity(Comunidade with { Protected = false }, new DiscordLook
        {
            Competing = true, ShowTime = false, LargeImage = "servers", SmallImage = "protection",
            Buttons = [new() { Label = "Watch", Url = "https://example.com/live" }],
        }, U(21))!;
        var protegida = DiscordText.Activity(Comunidade, new DiscordLook { SmallImage = "protection" }, U(21))!;
        check("Discord à medida: Competing, sem tempo, a imagem escolhida e o escudo só com proteção",
            (int)minha["type"]! == 5 && minha["timestamps"] == null && (string)minha["assets"]!["large_image"]! == DiscordText.SiteImages + "servers.png"
            && minha["assets"]!["small_image"] == null && !minha.ToJsonString().Contains("rotected")
            && (string)protegida["assets"]!["small_image"]! == DiscordText.SiteImages + "shield-on.png" && (string)protegida["assets"]!["small_text"]! == "Protected", minha.ToJsonString());
        check("Discord à medida: os botões vão como label e url", minha["buttons"] is JsonArray b && b.Count == 1 && (string)b[0]!["label"]! == "Watch" && (string)b[0]!["url"]! == "https://example.com/live", "");
        check("Discord à medida: uma imagem desconhecida é o logo, sem imagem é a transparente (sem ela o Discord mostrava o ícone da aplicação)",
            (string)DiscordText.Activity(Comunidade, new DiscordLook { LargeImage = "../../x" }, U(21))!["assets"]!["large_image"]! == DiscordText.SiteImages + "logo.png"
            && (string)DiscordText.Activity(Comunidade, new DiscordLook { LargeImage = "none" }, U(21))!["assets"]!["large_image"]! == DiscordText.SiteImages + "blank.png", "");
        check("Discord à medida: cada imagem leva o seu texto alternativo (o texto ao passar o rato no Discord); a transparente não tem nada para dizer",
            DiscordText.Images.Where(i => i.File != null && i.Key != "none").All(i => !string.IsNullOrWhiteSpace(i.Alt))
            && (string)origem["assets"]!["large_text"]! == "Pickroute logo" && (string)protegida["assets"]!["small_text"]! == "Protected"
            && (string)DiscordText.Activity(Comunidade, new DiscordLook { LargeImage = "route" }, U(21))!["assets"]!["large_text"]! == "Pickroute: a route from a phone tower to game servers", "");
        check("Discord à medida: todas as imagens são https do site e existem no repositório", DiscordText.Images.Where(i => i.File != null)
            .Select(i => i.File).All(f => (DiscordText.SiteImages + f).StartsWith("https://", StringComparison.Ordinal)
                && File.Exists(Path.Combine(SecurityTests.Repo(), "site", "img", "discord", f)) && File.Exists(Path.Combine(SecurityTests.Repo(), "src", "Assets", "Discord", f))), "");
    }

    static void NuncaUmIp(Action<string, bool, string> check)
    {
        // Tudo o que pode entrar, cheio de IPs e Steam IDs em todos os sítios: nada disso chega ao JSON
        var rnd = new Random(7);
        string[] veneno = ["203.0.113.5", "198.51.100.7:27015", Largo("203.0.113.5"), "2001:db8::42", "76561198000000021", "STEAM_0:1:777"];
        var falhas = new List<string>();
        for (var i = 0; i < 300; i++)
        {
            string P() => veneno[rnd.Next(veneno.Length)];
            var s = new PresenceState(true, U(20), rnd.Next(2) == 0, (PlayWhere)rnd.Next(3), rnd.Next(2) == 0 ? P() : "de_" + P(), P() + " " + "Retake " + P());
            var look = new DiscordLook
            {
                Details = $"{P()} {{map}} {P()} {{server}}", State = $"{{mode}} {P()} · {{time}}", ShareMap = true, ShareServer = true,
                Buttons = [new() { Label = "x " + P(), Url = "https://example.com/" + P() }, new() { Label = "ok", Url = "https://" + P() + "/" }],
            };
            var json = DiscordText.Activity(s, look, U(21))!.ToJsonString();
            if (Regex.IsMatch(json.Normalize(NormalizationForm.FormKC), @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}|7656119\d{10}|STEAM_|db8")) falhas.Add(json);
        }
        check("Discord à medida: 300 tentativas com IPs e Steam IDs em todo o lado, nenhum chega ao Discord", falhas.Count == 0, falhas.FirstOrDefault() ?? "");
    }

    static void Copia(Action<string, bool, string> check)
    {
        var settings = new JsonObject
        {
            ["Mode"] = "servers", ["DiscordPresence"] = true,
            ["DiscordLook"] = new JsonObject
            {
                ["Details"] = "x", ["Buttons"] = new JsonArray(new JsonObject { ["Label"] = "Free skins", ["Url"] = "https://example.com" }),
                ["OwnAppId"] = "123456789012345678", ["ShareServer"] = true, ["shareMap"] = true,
            },
        };
        var manifest = "{\"Kind\":\"pickroute-backup\",\"Format\":1,\"App\":\"Pickroute 1.2.0\"}";
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (n, t) in new[] { ("pickroute-backup.json", manifest), ("settings.json", settings.ToJsonString()) })
                using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(t);
        }
        ms.Position = 0;
        var plan = SettingsBackup.Inspect(ms);
        var vem = typeof(BackupPlan).GetField("Settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(plan) as JsonObject;
        check("Discord à medida: uma cópia de outra pessoa traz o Discord desligado, as linhas para veres e nunca os links, o ID nem o que partilhava",
            plan.Ok && vem?["DiscordPresence"] == null && (string)vem?["DiscordLook"]?["Details"] == "x" && vem?["DiscordLook"] is JsonObject dl && dl.Count == 1
            && plan.ComesBackOff.Any(x => x.Contains("Show CS2 on Discord")) && plan.ComesBackOff.Any(x => x.Contains("Discord's buttons")),
            string.Join(" | ", plan.Problems) + " / " + vem?.ToJsonString());
    }

    static void Ligacoes(Action<string, bool, string> check)
    {
        var ext = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Extras.cs"));
        check("Discord à medida: o servidor que vai é o nome da lista, nunca o endereço", ext.Contains("srv.Label") && ext.Contains("srv.ServerName")
            && !Regex.IsMatch(ext, @"new PresenceState\([^)]*_kicks\.Server\b"), "");
        check("Discord à medida: outro ID de aplicação faz uma ligação nova", ext.Contains("_discord.ClientId != id"), "");
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Discord à medida: na página, What it shares vem antes das imagens, Advanced recolhido e a pré-visualização diz quando é só pré-visualização",
            At("Text=\"What it shares\"") > At("x:Name=\"PageDiscord\"") && At("Text=\"What it shares\"") < At("Text=\"Images\" Style")
            && Regex.IsMatch(xaml, @"x:Name=""DcAdvancedBody""[^>]*Visibility=""Collapsed""") && xaml.Contains("Text=\"Preview only · not on Discord\""), "");
    }

    /// <summary>
    /// O OBS abre (Hide usernames liga-se): o mapa, o servidor e a hora saem do Discord logo, sem esperar os 15 s entre envios, e o tick
    /// vê o OBS antes de atualizar o Discord. Um Discord falso num pipe do próprio teste.
    /// </summary>
    static void EscondeLogo(Action<string, bool, string> check)
    {
        var prefix = "pickroute-test-ipc-" + Guid.NewGuid().ToString("N")[..8] + "-";
        var seen = new List<string>();
        using var server = new NamedPipeServerStream(prefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await server.WaitForConnectionAsync(cts.Token);
            await DiscordPresence.ReadFrame(server, cts.Token);
            await server.WriteAsync(DiscordPresence.Frame(DiscordPresence.Op.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\"}"), cts.Token);
            for (var i = 0; i < 2; i++)
            {
                var (_, body) = await DiscordPresence.ReadFrame(server, cts.Token);
                lock (seen) seen.Add(body);
                await server.WriteAsync(DiscordPresence.Frame(DiscordPresence.Op.Frame, "{\"cmd\":\"SET_ACTIVITY\",\"evt\":null}"), cts.Token);
            }
        });
        using var dp = new DiscordPresence("1234567890123456789", prefix, _ => true);
        var look = new DiscordLook { Details = "{mode} {map}", State = "{server}", ShareMap = true, ShareServer = true, ShowTime = true };
        var t = U(20, 30);
        dp.Update(true, Comunidade, t, look).GetAwaiter().GetResult();
        dp.Update(true, Comunidade with { Hidden = true }, t.AddSeconds(5), look).GetAwaiter().GetResult();
        var done = serverTask.Wait(TimeSpan.FromSeconds(20));
        string[] got;
        lock (seen) got = seen.ToArray();
        check("Discord: com o OBS a abrir, o estado escondido vai logo, sem esperar 15 s", done && got.Length == 2, $"envios={got.Length}");
        check("Discord: o primeiro envio tinha o mapa e o servidor", got.Length > 0 && got[0].Contains("Dust") && got[0].Contains("Retakes EU"), got.FirstOrDefault() ?? "");
        check("Discord: o envio escondido não tem mapa, servidor, hora nem Community server",
            got.Length == 2 && !got[1].Contains("Dust") && !got[1].Contains("Retakes") && !got[1].Contains("timestamps") && !got[1].Contains("Community"), got.ElementAtOrDefault(1) ?? "");
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml.cs")).Replace("\r\n", "\n");
        var tick = src.IndexOf("async Task OnTick()", StringComparison.Ordinal);
        var body = tick < 0 ? "" : src[tick..src.IndexOf("\n    }\n", tick, StringComparison.Ordinal)];
        check("O tick vê o OBS (WatchStreaming) antes de atualizar o Discord (WatchExtras)",
            body.IndexOf("WatchStreaming();", StringComparison.Ordinal) is var w and >= 0 && w < body.IndexOf("WatchExtras();", StringComparison.Ordinal), "");
    }
}
