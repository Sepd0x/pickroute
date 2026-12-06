using System.IO;
using SRT;
using SRT.Core;

// O Discord a mostrar o que se passa: o logo da Pickroute sem depender do site (o ícone da aplicação), nenhuma imagem do site que ele
// ainda não serve (um "?" no Discord), e o sítio (menu, comunidade, partida) quando o CS2 abriu sem -condebug: o servidor que a app
// abriu e o mapa do Game State Integration. Uma verificação por mudança. IPs de documentação (192.0.2.x, 203.0.113.x).
static class DiscordEmJogoTests
{
    static DateTime U(int h, int mi = 0, int s = 0) => new(2026, 12, 6, h, mi, s, DateTimeKind.Utc);

    static readonly PresenceState Menu = new(true, U(20), true, PlayWhere.Menu);

    public static void Run(Action<string, bool, string> check)
    {
        LogoSemSite(check);
        SiteEmFalta(check);
        OndeEstas(check);
        JoinDaApp(check);
        EmPartida(check);
        Ligacoes(check);
        MarcadoresNovos(check);
    }

    static void MarcadoresNovos(Action<string, bool, string> check)
    {
        var t = U(21);
        var s = Menu with { Where = PlayWhere.Community, Map = "de_mirage", Server = "Retakes EU", Players = "8/10", Phase = MatchPhase.Live };
        var com = new DiscordLook { ShareServer = true };
        check("Discord em jogo: {players} diz quantos estão no servidor, só com Share the server's name",
            DiscordText.Fill("{players}", s, com, t) == "8/10 players" && DiscordText.Fill("{players}", s, new DiscordLook(), t) == null, "");
        check("Discord em jogo: {players} vazio com Hide usernames (o modo streamer)", DiscordText.Fill("{server} {players}", s with { Hidden = true }, com, t) == null, "");
        check("Discord em jogo: {players} só aceita a forma do servidor (8/10, nunca mais do que cabe)",
            DiscordText.PlayersOf("8/10") == "8/10" && DiscordText.PlayersOf(" 8 / 10 ") == "8/10" && DiscordText.PlayersOf("11/10") == null
            && DiscordText.PlayersOf("203.0.113.5") == null && DiscordText.PlayersOf("8/0") == null && DiscordText.PlayersOf(null) == null, "");
        check("Discord em jogo: {phase} diz a fase da partida e nada fora dela",
            DiscordText.Fill("{phase}", s, com, t) == "Live" && DiscordText.Fill("{phase}", s with { Phase = MatchPhase.Warmup }, com, t) == "Warmup"
            && DiscordText.Fill("{phase}", s with { Phase = MatchPhase.Intermission }, com, t) == "Half time" && DiscordText.Fill("{phase}", Menu, com, t) == null, "");
        check("Discord em jogo: os marcadores novos estão na lista e na página",
            DiscordText.Markers.Contains("{players}") && DiscordText.Markers.Contains("{phase}")
            && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml")).Contains("Tag=\"{}{players}\"")
            && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml")).Contains("Tag=\"{}{phase}\""), "");
        var page = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs"));
        check("Discord em jogo: por cima dos marcadores diz em que caixa entram (a última onde se escreveu)",
            page.Contains("Loc.F(\"Insert at the cursor in {0}:\"") && System.Text.RegularExpressions.Regex.Matches(page, @"DcShowMarkerTarget\(\);").Count >= 2, "");
        var extras = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Extras.cs"));
        check("Discord em jogo: os jogadores vêm do servidor da lista que respondeu, a fase do Game State Integration",
            extras.Contains("srv is { HasPlayers: true } && srv.Answered == true ? $\"{srv.PlayerCount}/{srv.MaxPlayers}\" : null") && extras.Contains("_match.Last?.Phase"), "");
    }

    static void LogoSemSite(Action<string, bool, string> check)
    {
        var t = U(21);
        var origem = DiscordText.Activity(Menu, new DiscordLook(), t)!;
        check("Discord em jogo: o logo sozinho vai sem large_image (o Discord desenha o ícone da aplicação, que é o logo, sem passar pelo site)",
            origem["assets"] == null, origem.ToJsonString());
        var comEscudo = DiscordText.Activity(Menu, new DiscordLook { SmallImage = "protection" }, t)!;
        check("Discord em jogo: com uma imagem pequena por cima o logo vai pelo ícone da aplicação no Discord (a pequena precisa de uma grande)",
            (string)comEscudo["assets"]?["large_image"] == DiscordText.AppIconUrl && (string)comEscudo["assets"]?["small_image"] == DiscordText.SiteImages + "shield-on.png",
            comEscudo.ToJsonString());
        check("Discord em jogo: o ícone da aplicação é um link https do próprio Discord, que passa na validação das imagens",
            DiscordText.AppIconUrl.StartsWith("https://cdn.discordapp.com/app-icons/" + DiscordPresence.ApplicationId + "/", StringComparison.Ordinal)
            && DiscordText.ImageUrlProblem(DiscordText.AppIconUrl) == null && !DiscordText.ExpiresSoon(DiscordText.AppIconUrl), "");
        var propria = DiscordText.Activity(Menu, new DiscordLook { OwnAppId = "123456789012345678" }, t)!;
        check("Discord em jogo: com um Application ID próprio o logo vai pelo site (o ícone dessa aplicação não é o da Pickroute)",
            (string)propria["assets"]?["large_image"] == DiscordText.SiteImages + "logo.png", propria.ToJsonString());
        var semEscudo = DiscordText.Activity(Menu with { Protected = false }, new DiscordLook { SmallImage = "protection" }, t)!;
        check("Discord em jogo: sem proteção o escudo não vai e o logo volta a ser o ícone da aplicação", semEscudo["assets"] == null, semEscudo.ToJsonString());
    }

    static void SiteEmFalta(Action<string, bool, string> check)
    {
        var t = U(21);
        Func<string, bool> nada = _ => false, tudo = _ => true;
        var rota = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "route", SmallImage = "protection" }, t, nada)!;
        check("Discord em jogo: uma imagem do site que ele não serve não vai (nem a pequena, que precisa da grande)", rota["assets"] == null, rota.ToJsonString());
        var dono = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "url", LargeUrl = "https://i.example.com/a.jpeg", SmallImage = "logo" }, t, nada)!;
        check("Discord em jogo: a imagem própria com o logo pequeno por cima, sem precisar do site (o caso do cartão sem logo)",
            (string)dono["assets"]?["large_image"] == "https://i.example.com/a.jpeg" && (string)dono["assets"]?["small_image"] == DiscordText.AppIconUrl, dono.ToJsonString());
        var outraApp = DiscordText.Activity(Menu, new DiscordLook { OwnAppId = "123456789012345678", LargeImage = "url", LargeUrl = "https://i.example.com/a.jpeg", SmallImage = "logo" }, t, nada)!;
        check("Discord em jogo: com outra aplicação o logo pequeno vem do site e espera por ele (nunca um link morto)",
            outraApp["assets"]?["small_image"] == null, outraApp.ToJsonString());
        var nenhuma = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "none" }, t, nada)!;
        check("Discord em jogo: No image sem a transparente no site não manda link nenhum", nenhuma["assets"] == null, nenhuma.ToJsonString());
        var igual = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "servers", SmallImage = "logo" }, t, tudo)!.ToJsonString()
            == DiscordText.Activity(Menu, new DiscordLook { LargeImage = "servers", SmallImage = "logo" }, t)!.ToJsonString();
        check("Discord em jogo: com o site a servir tudo, sai o mesmo que antes", igual, "");
        var so = DiscordText.Activity(Menu, new DiscordLook { LargeImage = "servers", SmallImage = "protection" }, t, f => f == "servers.png")!;
        check("Discord em jogo: cada imagem do site conta por si (a grande vai, a pequena em falta não)",
            (string)so["assets"]?["large_image"] == DiscordText.SiteImages + "servers.png" && so["assets"]?["small_image"] == null, so.ToJsonString());

        check("Discord em jogo: as imagens do site que uma aparência usa (o logo da Pickroute nunca: vem do Discord)",
            !DiscordSiteImages.FilesOf(new DiscordLook()).Any()
            && DiscordSiteImages.FilesOf(new DiscordLook { OwnAppId = "123456789012345678" }).SequenceEqual(["logo.png"])
            && !DiscordSiteImages.FilesOf(new DiscordLook { LargeImage = "servers", SmallImage = "logo" }).Contains("logo.png")
            && DiscordSiteImages.FilesOf(new DiscordLook { LargeImage = "none", SmallImage = "logo" }).SequenceEqual(["blank.png"])
            && DiscordSiteImages.FilesOf(new DiscordLook { LargeImage = "route", SmallImage = "protection" }).SequenceEqual(["route.png", "shield-on.png"])
            && !DiscordSiteImages.FilesOf(new DiscordLook { LargeImage = "url", LargeUrl = "https://i.example.com/a.png" }).Any(), "");
        DiscordSiteImages.Forget();
        var antes = !DiscordSiteImages.Has("logo.png") && !DiscordSiteImages.Missing("logo.png");
        DiscordSiteImages.Note("logo.png", true, t);
        DiscordSiteImages.Note("route.png", false, t);
        check("Discord em jogo: o que o site respondeu (por saber, tem, não tem)",
            antes && DiscordSiteImages.Has("logo.png") && !DiscordSiteImages.Missing("logo.png") && !DiscordSiteImages.Has("route.png") && DiscordSiteImages.Missing("route.png"), "");
        DiscordSiteImages.Forget();

        check("Discord em jogo: a página diz primeiro que o CS2 tem de reiniciar, depois que as imagens não estão no site",
            MainWindow.DiscordStateNote(true, true)!.StartsWith("Restart CS2") && MainWindow.DiscordStateNote(false, true)!.Contains("Pickroute's icon")
            && MainWindow.DiscordStateNote(false, false) == null, "");
    }

    static void OndeEstas(Action<string, bool, string> check)
    {
        check("Discord em jogo: o console.log manda (Valve é matchmaking, outro servidor é comunidade)",
            DiscordText.WhereNow(true, null, "203.0.113.5:27015", "de_dust2") == (PlayWhere.Matchmaking, null)
            && DiscordText.WhereNow(false, "192.0.2.10:27015", "203.0.113.5:27015", null) == (PlayWhere.Community, "192.0.2.10:27015"), "");
        check("Discord em jogo: sem console.log, o servidor que a app abriu é onde estás",
            DiscordText.WhereNow(false, null, "203.0.113.5:28018", "de_mirage") == (PlayWhere.Community, "203.0.113.5:28018"), "");
        check("Discord em jogo: só o mapa do CS2, sem saber onde: em partida (não no menu)",
            DiscordText.WhereNow(false, null, null, "de_mirage") == (PlayWhere.InMatch, null) && DiscordText.WhereNow(false, null, null, null) == (PlayWhere.Menu, null), "");
    }

    static void JoinDaApp(Action<string, bool, string> check)
    {
        const string srv = "203.0.113.5:28018";
        var j = new AppJoin();
        j.Joined(srv, U(16, 31));
        check("Discord em jogo: sem nada do Game State Integration, o join da app conta logo", j.Server(null, false, U(16, 31, 20)) == srv, "");
        j.Joined(srv, U(16, 31));
        var aCarregar = j.Server(null, true, U(16, 32)) == null;
        var noMapa = j.Server("de_mirage", true, U(16, 33)) == srv;
        var saiu = j.Server(null, true, U(16, 40)) == null && j.Server("de_mirage", true, U(16, 41)) == null;
        check("Discord em jogo: com o Game State Integration a falar, conta quando há mapa e esquece quando volta ao menu", aCarregar && noMapa && saiu, "");
        j.Joined(srv, U(17));
        var falhou = j.Server(null, true, U(17, 1)) == null && j.Server(null, true, U(17) + AppJoin.Wait + TimeSpan.FromSeconds(1)) == null
            && j.Server("de_dust2", true, U(17, 10)) == null;
        check("Discord em jogo: um join sem mapa ao fim de 3 minutos não aconteceu (um mapa depois disso não é dele)", falhou, "");
        j.Joined(srv, U(18));
        j.Forget();
        check("Discord em jogo: o CS2 fechou, o join esquece-se", j.Server("de_mirage", true, U(18, 1)) == null, "");
    }

    static void EmPartida(Action<string, bool, string> check)
    {
        var t = U(21);
        var s = Menu with { Where = PlayWhere.InMatch, Map = "de_mirage" };
        check("Discord em jogo: {mode} em partida diz \"In a match\"", DiscordText.Fill("{mode}", s, new DiscordLook(), t) == "In a match", "");
        var look = new DiscordLook { MenuDetails = "AFK", MenuState = "menu" };
        check("Discord em jogo: em partida (sítio por saber) valem as linhas de todo o lado, nunca as do menu",
            DiscordText.LinesFor(look, s) == (DiscordText.DefaultDetails, DiscordText.DefaultState), "");
        check("Discord em jogo: com Hide usernames, em partida não diz mais do que \"In a match\"",
            DiscordText.Fill("{mode} {map}", s with { Hidden = true }, new DiscordLook { ShareMap = true }, t) == "In a match", "");
    }

    static void Ligacoes(Action<string, bool, string> check)
    {
        string Src(params string[] p) => File.ReadAllText(Path.Combine([SecurityTests.Repo(), "src", .. p]));
        var extras = Src("Views", "MainWindow.Extras.cs");
        var gsi = Src("Views", "MainWindow.GameState.cs");
        var servers = Src("Views", "MainWindow.Servers.cs");
        var page = Src("Views", "MainWindow.Discord.cs");
        var presence = Src("Core", "DiscordPresence.cs");
        check("Discord em jogo: o Discord recebe só as imagens que o site serve, e a app pergunta-lhe",
            extras.Contains("new DiscordPresence(id) { SiteHas = DiscordSiteImages.Has }") && extras.Contains("DiscordSiteImages.Check(DiscordSiteImages.FilesOf(look), now);")
            && presence.Contains("var activity = Activity(state, look, t, SiteHas);"), "");
        check("Discord em jogo: a pré-visualização mostra o mesmo (o logo onde o Discord desenha o ícone da aplicação)",
            page.Contains("DiscordText.Activity(sample, l, now, _demo ? null : DiscordSiteImages.Has)")
            && page.Contains("if (large == null && a != null && DiscordText.AppIdFor(l) == DiscordPresence.ApplicationId) large = DiscordText.SiteImages + \"logo.png\";")
            && page.Contains("if (url == DiscordText.AppIconUrl) url = DiscordText.SiteImages + \"logo.png\";"), "");
        check("Discord em jogo: o sítio vem do console, do join da app e do mapa do CS2",
            extras.Contains("DiscordText.WhereNow(_kicks.OnValve, _kicks.Server, _appJoin.Server(gsiMap, _gsiHeard, DateTime.UtcNow), gsiMap)")
            && servers.Contains("_appJoin.Joined(s.Key, DateTime.UtcNow);") && extras.Contains("if (_dcCs2Was && !cs2) { _appJoin.Forget(); _gsiHeard = false; }"), "");
        check("Discord em jogo: o cfg escrito com o CS2 aberto pede para reiniciar o CS2, até ele arrancar ou falar",
            gsi.Contains("_gsiNeedsRestart = Steam.Cs2Running && !_gsiHeard;") && gsi.Contains("_gsiNeedsRestart = false; }")
            && gsi.Contains("_gsiHeard = true;") && page.Contains("Steam.Cs2Running && _gsiNeedsRestart"), "");
        check("Discord em jogo: num servidor sem fase que o CS2 nomeie (deathmatch, retakes) o mapa, a ronda e o modo vão na mesma",
            gsi.Contains("bool OnMap => _match.InMatch || _match.Last?.Map != null;") && gsi.Contains("string GameModeNow => OnMap ?"), "");
    }
}
