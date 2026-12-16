#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// Play in <lugar> na Regions do CS2: liga só esse lugar e põe o ping máximo entre ele e o lugar de fora mais perto, sem esperar
// que o CS2 meça outra vez. Provado num PC real: só São Paulo + 228 pôs um Deathmatch em gru, a 213 ("eze 241 via gru" ficou acima).
// Os cenários usam a lista real da Valve (posições e typical_pings de 14 dez.; relays com IPs de documentação), pings de um jogador
// em Portugal e as tabelas reais do console.log do CS2.
static class JogarEmTests
{
    static readonly (string Code, string Desc, double Lon, double Lat, int Relays)[] Pops =
    {
        ("ams", "Amsterdam (Netherlands)", 4.9, 52.37, 1),
        ("atl", "Atlanta (Georgia)", -84.39, 33.76, 1),
        ("ctu", "Alibaba Cloud Chengdu (China)", 103.7, 30.7, 0),
        ("dfw", "Dallas (Texas)", -96.8, 32.77, 1),
        ("dxb", "Dubai (United Arab Emirates)", 55.3, 25.25, 1),
        ("eat", "Wenatchee (Washington)", -120.32, 47.47, 0),
        ("eze", "Buenos Aires (Argentina)", -58.38, -34.6, 1),
        ("fra", "Frankfurt (Germany)", 8.68, 50.12, 1),
        ("fsn", "Hetzner Falkenstein (Germany)", 12.37, 50.48, 0),
        ("gru", "Sao Paulo (Brazil)", -46.64, -23.53, 1),
        ("gum", "Guam", 144.794, 13.444, 1),
        ("hel", "Hetzner Helsinki (Finland)", 24.85, 60.11, 0),
        ("hkg", "Hong Kong", 113.92, 22.31, 1),
        ("iad", "Sterling (Virginia)", -77.43, 39.01, 1),
        ("jnb", "Johannesburg (South Africa)", 28, -26.2, 1),
        ("lax", "Los Angeles (California)", -118.25, 34.05, 1),
        ("lhr", "London (England)", -0.13, 51.51, 1),
        ("lim", "Lima (Peru)", -77.05, -12.06, 1),
        ("mad", "Madrid (Spain)", 3.34, 40.23, 1),
        ("ord", "Chicago (Illinois)", -87.69, 41.84, 1),
        ("par", "Paris (France)", 2.35, 48.86, 1),
        ("pek", "Alibaba Cloud Beijing (China)", 116.38, 39.91, 0),
        ("pvg", "Alibaba Cloud Shanghai (China)", 121.5, 31.2, 0),
        ("scl", "Santiago (Chile)", -70.47, -33.23, 1),
        ("sea", "Seattle (Washington)", -122.33, 47.61, 1),
        ("seo", "Seoul (South Korea)", 126.99, 37.56, 1),
        ("sgp", "Singapore", 103.83, 1.28, 1),
        ("sto", "Stockholm - Kista (Sweden)", 17.9, 59.4, 1),
        ("syd", "Sydney (Australia)", 151.21, -33.86, 1),
        ("tgd", "Tencent Guangzhou (China)", 113.3, 23.1, 0),
        ("tyo", "Tokyo Koto City (Japan)", 139.68, 35.68, 1),
        ("vie", "Vienna (Austria)", 16.22, 48.12, 1),
        ("waw", "Warsaw (Poland)", 21, 52.22, 1),
        ("bom2", "Mumbai (India)", 72.99, 19.18, 1),
        ("maa2", "Chennai - Ambattur (India)", 80.15, 13.11, 1),
        ("sto2", "Stockholm - Bromma (Sweden)", 17.87, 59.34, 1),
        ("dfra", "Datapacket Frankfurt (Germany)", 50.11, 8.68, 1),
        ("dvie", "Datapacket Vienna (Austria)", 48.21, 16.36, 1),
        ("ctum", "Alibaba Cloud Chengdu - Mobile (China)", 103.7, 30.7, 1),
        ("pekm", "Alibaba Cloud Beijing - Mobile (China)", 116.38, 39.91, 1),
        ("pvgm", "Alibaba Cloud Shanghai - Mobile (China)", 121.5, 31.2, 1),
        ("tgdm", "Tencent Guangzhou - Mobile (China)", 113.3, 23.1, 1),
        ("dsto", "Datapacket Stockholm (Sweden)", 37.62, 55.75, 0),
        ("dfjr", "Datapacket Fujairah (UAE)", 56.3414, 25.1164, 1),
        ("dlhr", "Datapacket London (England)", 51.51, 0.12, 1),
        ("ctut", "Alibaba Cloud Chengdu - Telecom (China)", 103.7, 30.7, 1),
        ("pekt", "Alibaba Cloud Beijing - Telecom (China)", 116.38, 39.91, 1),
        ("pvgt", "Alibaba Cloud Shanghai - Telecom (China)", 121.5, 31.2, 1),
        ("tgdt", "Tencent Guangzhou - Telecom (China)", 113.3, 23.1, 1),
        ("ctuu", "Alibaba Cloud Chengdu - Unicom (China)", 103.7, 30.7, 1),
        ("peku", "Alibaba Cloud Beijing - Unicom (China)", 116.38, 39.91, 1),
        ("pvgu", "Alibaba Cloud Shanghai - Unicom (China)", 121.5, 31.2, 1),
        ("tgdu", "Tencent Guangzhou - Unicom (China)", 113.3, 23.1, 1),
    };

    static readonly (string A, string B, int Ms)[] Typical =
    {
        ("ams", "dfra", 6), ("ams", "dlhr", 7), ("ams", "fra", 5), ("ams", "fsn", 11), ("ams", "jnb", 165), ("ams", "lhr", 5), ("ams", "sto2", 19), ("atl", "dfw", 16),
        ("atl", "fra", 99), ("atl", "iad", 13), ("atl", "lax", 49), ("atl", "ord", 20), ("bom2", "dxb", 27), ("bom2", "hkg", 80), ("bom2", "maa2", 17), ("bom2", "sgp", 49),
        ("ctu", "ctum", 0), ("ctu", "ctut", 0), ("ctu", "ctuu", 0), ("ctu", "hkg", 27), ("ctu", "sgp", 65), ("ctu", "tgd", 25), ("ctum", "ctut", 1), ("ctum", "ctuu", 1),
        ("ctum", "hkg", 57), ("ctum", "pekt", 36), ("ctum", "sgp", 121), ("ctut", "ctuu", 0), ("ctut", "dxb", 95), ("ctut", "hkg", 34), ("ctut", "tgdt", 32), ("ctuu", "dxb", 95),
        ("ctuu", "hkg", 36), ("ctuu", "tgdu", 33), ("dfjr", "dlhr", 56), ("dfjr", "dxb", 77), ("dfjr", "hkg", 106), ("dfjr", "par", 104), ("dfjr", "sgp", 72), ("dfra", "dlhr", 19),
        ("dfra", "dvie", 11), ("dfra", "fra", 0), ("dfra", "fsn", 5), ("dfra", "par", 9), ("dfra", "sto2", 19), ("dfra", "vie", 14), ("dfw", "eat", 51), ("dfw", "fra", 115),
        ("dfw", "iad", 29), ("dfw", "lax", 32), ("dfw", "ord", 21), ("dfw", "sea", 47), ("dlhr", "dvie", 36), ("dlhr", "dxb", 56), ("dlhr", "jnb", 122), ("dlhr", "lhr", 1),
        ("dlhr", "mad", 22), ("dlhr", "par", 7), ("dsto", "fra", 40), ("dsto", "hel", 17), ("dsto", "sto", 12), ("dsto", "sto2", 12), ("dsto", "waw", 23), ("dvie", "fra", 14),
        ("dvie", "sto2", 30), ("dvie", "vie", 0), ("dvie", "waw", 16), ("dxb", "hkg", 107), ("dxb", "maa2", 44), ("dxb", "pekm", 116), ("dxb", "peku", 116), ("dxb", "pvgu", 128),
        ("dxb", "sgp", 76), ("dxb", "tgdt", 116), ("dxb", "tgdu", 116), ("eat", "iad", 54), ("eat", "lax", 28), ("eat", "ord", 44), ("eat", "sea", 3), ("eat", "sto2", 150),
        ("eze", "gru", 28), ("eze", "iad", 142), ("eze", "lim", 49), ("eze", "ord", 160), ("eze", "scl", 20), ("fra", "fsn", 5), ("fra", "gru", 196), ("fra", "hel", 30),
        ("fra", "iad", 85), ("fra", "jnb", 173), ("fra", "lax", 149), ("fra", "lhr", 10), ("fra", "mad", 28), ("fra", "ord", 106), ("fra", "par", 9), ("fra", "sto", 21),
        ("fra", "sto2", 22), ("fra", "vie", 11), ("fra", "waw", 17), ("fsn", "lim", 178), ("fsn", "sto2", 20), ("fsn", "vie", 7), ("fsn", "waw", 14), ("gru", "iad", 115),
        ("gru", "lim", 82), ("gru", "ord", 168), ("gru", "scl", 53), ("gum", "hkg", 42), ("gum", "seo", 59), ("gum", "syd", 70), ("gum", "tyo", 29), ("hel", "sto", 7),
        ("hel", "sto2", 8), ("hel", "waw", 18), ("hkg", "maa2", 62), ("hkg", "pek", 39), ("hkg", "pekm", 46), ("hkg", "pekt", 38), ("hkg", "peku", 46), ("hkg", "pvg", 24),
        ("hkg", "pvgm", 31), ("hkg", "pvgt", 26), ("hkg", "pvgu", 36), ("hkg", "sea", 142), ("hkg", "seo", 36), ("hkg", "sgp", 30), ("hkg", "syd", 113), ("hkg", "tgd", 2),
        ("hkg", "tgdm", 17), ("hkg", "tgdt", 8), ("hkg", "tgdu", 8), ("hkg", "tyo", 49), ("iad", "ord", 20), ("iad", "scl", 167), ("jnb", "lhr", 160), ("jnb", "par", 168),
        ("jnb", "sgp", 173), ("lax", "ord", 46), ("lax", "sea", 23), ("lhr", "mad", 26), ("lhr", "par", 7), ("lhr", "sto2", 24), ("lim", "ord", 215), ("lim", "scl", 29),
        ("maa2", "sgp", 32), ("mad", "par", 19), ("mad", "sto2", 47), ("ord", "scl", 185), ("ord", "sea", 47), ("ord", "sto2", 128), ("par", "sto2", 29), ("pek", "pekm", 0),
        ("pek", "pekt", 0), ("pek", "peku", 0), ("pek", "seo", 19), ("pek", "sgp", 89), ("pekm", "pekt", 0), ("pekm", "peku", 0), ("pekm", "pvgm", 27), ("pekt", "peku", 0),
        ("pekt", "pvgm", 26), ("pekt", "pvgt", 25), ("pekt", "sgp", 158), ("peku", "pvgt", 26), ("peku", "pvgu", 27), ("pvg", "pvgm", 0), ("pvg", "pvgt", 0), ("pvg", "pvgu", 0),
        ("pvg", "seo", 17), ("pvg", "sgp", 76), ("pvgm", "pvgt", 4), ("pvgm", "pvgu", 3), ("pvgm", "sgp", 83), ("pvgm", "tyo", 40), ("pvgt", "pvgu", 6), ("pvgt", "sgp", 136),
        ("pvgu", "tyo", 32), ("seo", "sgp", 67), ("seo", "tyo", 30), ("sgp", "syd", 119), ("sgp", "tgd", 52), ("sgp", "tgdm", 81), ("sgp", "tyo", 81), ("sto", "sto2", 0),
        ("sto", "waw", 15), ("sto2", "vie", 26), ("sto2", "waw", 15), ("syd", "tyo", 99), ("tgd", "tgdm", 0), ("tgd", "tgdt", 0), ("tgd", "tgdu", 0), ("tgdm", "tgdt", 11),
        ("tgdm", "tgdu", 12), ("tgdt", "tgdu", 8), ("vie", "waw", 12),
    };

    /// <summary>The list as the app reads it from Valve's JSON (relays at documentation addresses).</summary>
    static SdrConfig Cfg(bool legs = true)
    {
        var i = 0;
        var pops = new List<Pop>();
        var unrelayed = new List<Pop>();
        foreach (var p in Pops)
            if (p.Relays == 0) unrelayed.Add(new Pop(p.Code, p.Desc, p.Lon, p.Lat, Array.Empty<Relay>()));
            else { i++; pops.Add(new Pop(p.Code, p.Desc, p.Lon, p.Lat, new[] { new Relay($"192.0.2.{i}", 27015, 27060) })); }
        var map = new Dictionary<string, int>();
        if (legs) foreach (var t in Typical) map[SdrConfig.LegKey(t.A, t.B)] = t.Ms;
        return new SdrConfig { Pops = pops, Unrelayed = unrelayed, Legs = map, FetchedAt = DateTime.Now };
    }

    /// <summary>A player in Portugal: the app's ping to each city (São Paulo 214, as the app measured it; CS2 said 213).</summary>
    static readonly Dictionary<string, int> FromPortugal = new()
    {
        ["Madrid"] = 14, ["Paris"] = 30, ["London"] = 36, ["Frankfurt"] = 40, ["Amsterdam"] = 42, ["Vienna"] = 50, ["Warsaw"] = 56, ["Stockholm"] = 60,
        ["Sterling"] = 105, ["Atlanta"] = 118, ["Chicago"] = 128, ["Dallas"] = 135, ["Los Angeles"] = 168, ["Seattle"] = 172,
        ["Sao Paulo"] = 214, ["Lima"] = 232, ["Buenos Aires"] = 248, ["Santiago"] = 262, ["Dubai"] = 118, ["Fujairah"] = 121, ["Johannesburg"] = 186,
        ["Mumbai"] = 142, ["Chennai"] = 151, ["Singapore"] = 182, ["Hong Kong"] = 205, ["Tokyo"] = 241, ["Seoul"] = 262, ["Guam"] = 280, ["Sydney"] = 296,
        ["Chengdu"] = 290, ["Beijing"] = 288, ["Shanghai"] = 284, ["Guangzhou"] = 270,
    };

    static Dictionary<string, int> Pings(IReadOnlyList<RegionInfo> regions, Dictionary<string, int> byCity, Func<string, int, int>? change = null) =>
        regions.ToDictionary(r => r.Id, r => byCity.TryGetValue(r.City, out var ms) ? change?.Invoke(r.City, ms) ?? ms : -1);

    // console-brasil, 14 dez. 14:24:05: só São Paulo ligado, max ping 228 (cortada a partir de Chicago)
    static readonly string[] Brasil =
    {
        "12/14 14:24:05 Measured RTT to 24 POPs.  mm_dedicated_search_maxping=228",
        "12/14 14:24:05 (This list may include POPs without any gameservers)",
        "12/14 14:24:05   gru: 213ms via direct route",
        "12/14 14:24:05   -- below this line ping exceeds mm_dedicated_search_maxping --",
        "12/14 14:24:05   eze: 241ms via gru (front=213ms, back=28ms)",
        "12/14 14:24:05   scl: 266ms via gru (front=213ms, back=53ms)",
        "12/14 14:24:05   iad: 327ms via gru (front=213ms, back=114ms)",
        "12/14 14:24:05   atl: 340ms via gru (front=213ms, back=127ms)",
        "12/14 14:24:05   dfw: 356ms via gru (front=213ms, back=143ms)",
        "12/14 14:24:05   lim: 448ms via gru (front=213ms, back=235ms)",
        "12/14 14:24:05 Obtained direct RTT measurements to relays in 1 POPs.  Closest 1 are:",
    };

    // console-teste, 14 dez. 14:16:45: net_print_sdr_ping_times typed in the menu, every region on (cortada); no China pop in it
    static readonly string[] Madrid =
    {
        "12/14 14:16:45 Measured RTT to 35 SDR points of presence.",
        "12/14 14:16:45 (This list may include POPs without any gameservers)",
        "12/14 14:16:45   mad: 14ms via direct route",
        "12/14 14:16:45   par: 33ms via mad (front=14ms, back=19ms)",
        "12/14 14:16:45   lhr: 40ms via mad (front=14ms, back=26ms)",
        "12/14 14:16:45   fra: 43ms via mad (front=14ms, back=29ms)",
        "12/14 14:16:45   sto: 62ms via mad (front=14ms, back=48ms)",
        "12/14 14:16:45   hel: 67ms via mad (front=14ms, back=53ms)",
        "12/14 14:16:45   iad: 110ms via mad (front=14ms, back=96ms)",
        "12/14 14:16:45   hkg: 194ms via mad (front=14ms, back=180ms)",
        "12/14 14:16:45   gru: 224ms via mad (front=14ms, back=210ms)",
        "12/14 14:16:45   sgp: 224ms via mad (front=14ms, back=210ms)",
        "12/14 14:16:45   seo: 232ms via mad (front=14ms, back=218ms)",
        "12/14 14:16:45   lim: 233ms via mad (front=14ms, back=219ms)",
        "12/14 14:16:45   tyo: 241ms via mad (front=14ms, back=227ms)",
        "12/14 14:16:45   eze: 250ms via mad (front=14ms, back=236ms)",
        "12/14 14:16:45   scl: 278ms via mad (front=14ms, back=264ms)",
        "12/14 14:16:45 Obtained direct RTT measurements to relays in 1 POPs.  Closest 1 are:",
    };

    // The 35 pops of that whole table: what CS2 rates from Portugal (no China pop, no Guam)
    static readonly string[] RatedMadrid =
    {
        "mad", "par", "dlhr", "lhr", "fra", "ams", "dfra", "fsn", "dvie", "vie", "waw", "dsto", "sto", "sto2", "hel", "iad", "atl", "ord", "dfw", "eat",
        "lax", "sea", "hkg", "jnb", "dfjr", "gru", "sgp", "seo", "lim", "tyo", "eze", "maa2", "bom2", "scl", "dxb",
    };

    static PlayPlace P(List<PlayPlace> places, string key) => places.First(p => p.Key == key);
    static string Show(PlayPlan p) => p == null ? "null" : $"{p.Fail} max {p.MaxPing} keep {p.Keep.Count} best {p.Best} worst {p.Worst} near {p.NearestOff} {p.NearestOffMs} via {p.NearestVia} est {p.Estimated} along {string.Join("+", p.Along)}";

    public static void Run(Action<string, bool, string> check)
    {
        var cfg = Cfg();
        var regions = Regions.Group(cfg);
        var places = PlayIn.Places(regions, cfg);
        var pings = Pings(regions, FromPortugal);
        string Id(string city) => regions.First(r => r.City == city).Id;

        // ---------------- A lista de lugares
        check("Jogar em: o Brasil é um lugar (com São Paulo), e cada cidade também",
            places.Any(p => p.Key == "country:Brazil" && p.Regions.SequenceEqual(new[] { Id("Sao Paulo") })) && places.Any(p => p.Key == "city:" + Id("Sao Paulo")), "");
        var east = places.FirstOrDefault(p => p.Key == "area:us-east");
        var west = places.FirstOrDefault(p => p.Key == "area:us-west");
        check("Jogar em: EUA Leste e Centro tem Sterling, Atlanta, Chicago e Dallas e o Oeste Los Angeles e Seattle",
            east != null && east.Name == "USA, East and Central" && east.Regions.OrderBy(x => x).SequenceEqual(new[] { Id("Atlanta"), Id("Chicago"), Id("Dallas"), Id("Sterling") }.OrderBy(x => x))
            && west != null && west.Regions.OrderBy(x => x).SequenceEqual(new[] { Id("Los Angeles"), Id("Seattle") }.OrderBy(x => x)), "");
        check("Jogar em: os EUA inteiros e a Ásia (continente) também lá estão; Hong Kong e Singapura, cidade e país iguais, só como cidade",
            places.Any(p => p.Key == "country:United States" && p.Regions.Count == 6) && places.Any(p => p.Key == "continent:Asia")
            && !places.Any(p => p.Key == "country:Singapore") && places.Any(p => p.Key == "city:" + Id("Singapore")), "");
        check("Jogar em: um lugar guardado encontra-se pela chave; uma chave que já não existe dá nulo",
            PlayIn.Find(regions, "country:Brazil")?.Name == "Brazil" && PlayIn.Find(regions, "country:Atlantis") == null && PlayIn.Find(regions, null!) == null, "");

        // ---------------- Brasil a partir de Portugal: o valor provado
        var br = PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, null);
        check("Jogar em Brasil (Portugal, sem tabela do CS2): só São Paulo, ping máximo 228 (214 a 241), Buenos Aires a 242 por São Paulo fica de fora",
            br is { Ok: true, MaxPing: 228, Best: 214, NearestOff: "Buenos Aires", NearestOffMs: 242, NearestVia: "Sao Paulo", Estimated: false } && br.Keep.SequenceEqual(new[] { Id("Sao Paulo") }), Show(br));
        var brTable = MaxPing.ReadTable(Brasil);
        var brFresh = PlayIn.Plan(P(places, "country:Brazil"), regions, Pings(regions, FromPortugal, (c, ms) => c == "Sao Paulo" ? 213 : ms), cfg, brTable);
        check("Jogar em Brasil com a tabela real depois do bloqueio (gru 213, eze 241 via gru): 227, e o 228 provado está na margem segura",
            brFresh is { Ok: true, MaxPing: 227, NearestOff: "Buenos Aires", NearestOffMs: 241 } && 228 >= 213 + MaxPing.Margin && 228 <= 240 - MaxPing.Margin, Show(brFresh));
        check("Jogar em Brasil: a tabela real dá a mesma perna eze que o typical_pings da Valve (28)",
            PlayIn.Leg("gru", "eze", cfg, brTable, PlayIn.GeoOf(cfg)) is { Ms: 28, Estimated: false } && PlayIn.Leg("gru", "eze", cfg, null, null) is { Ms: 28 }, "");
        var brMad = PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, MaxPing.ReadTable(Madrid));
        check("Jogar em Brasil com a tabela de antes (tudo ligado, por Madrid): o mesmo 228; o cabeçalho do net_print_sdr_ping_times lê-se",
            MaxPing.ReadTable(Madrid)?.Pops.Count == 15 && brMad is { Ok: true, MaxPing: 228 }, Show(brMad));
        check("Jogar em Brasil: a linha do Log diz o lugar, o valor e o de fora mais perto, sem nomes de contas",
            PlayIn.LogLine(br) == "Play in Brazil: kept 1 region(s), ping 214 ms; closest outside Buenos Aires at 242 ms through Sao Paulo, CS2's max ping 228.", PlayIn.LogLine(br));

        // ---------------- EUA a partir da Europa
        var usa = PlayIn.Plan(P(places, "country:United States"), regions, pings, cfg, null);
        check("Jogar nos EUA (Portugal): ficam as quatro do Leste e Centro (105 a 135); Seattle, que fica desligada, a 162 por Sterling (estimativa), é o teto",
            usa is { Ok: true, Worst: 135, NearestOff: "Seattle", NearestOffMs: 162, Estimated: true } && usa.Keep[0] == Id("Sterling") && usa.Keep.Count == 4
            && usa.MaxPing >= usa.Worst + MaxPing.Margin && usa.MaxPing <= usa.NearestOffMs - 1 - MaxPing.Margin, Show(usa));
        check("Jogar nos EUA: a Costa Oeste (168 e 172) não cabe abaixo de Londres e fica desligada",
            usa.Dropped.OrderBy(x => x).SequenceEqual(new[] { Id("Los Angeles"), Id("Seattle") }.OrderBy(x => x)), Show(usa));
        check("Jogar em: sem typical entre Sterling e Los Angeles, a estimativa passa por Dallas (29 + 32 = 61), não pela distância (36)",
            PlayIn.Leg("iad", "lax", cfg, null, PlayIn.GeoOf(cfg)) is { Ms: 61, Estimated: true }, $"{PlayIn.Leg("iad", "lax", cfg, null, PlayIn.GeoOf(cfg))}");
        var usEast = PlayIn.Plan(east!, regions, pings, cfg, null);
        check("Jogar nos EUA Leste e Centro: as quatro cidades cabem", usEast is { Ok: true } && usEast.Keep.Count == 4 && usEast.Dropped.Count == 0, Show(usEast));
        var twoUs = PlayIn.Plan(new PlayPlace("x", "x", PlayKind.Area, new[] { Id("Sterling"), Id("Atlanta") }), regions, pings, cfg, null);
        check("Jogar em Sterling e Atlanta sem Chicago (a 20 de Sterling): não cabem as duas; fica Sterling, com Atlanta fora a 118",
            twoUs is { Ok: true, NearestOff: "Atlanta", NearestOffMs: 118 } && twoUs.Keep.SequenceEqual(new[] { Id("Sterling") }), Show(twoUs));
        var usWest = PlayIn.Plan(west!, regions, pings, cfg, null);
        check("Jogar nos EUA Oeste: Los Angeles e Seattle, com Wenatchee (sem relays, a 3 de Seattle) dentro do lugar; Dallas a 200 fica de fora",
            usWest is { Ok: true, MaxPing: 186, NearestOff: "Dallas", NearestOffMs: 200 } && usWest.Keep.Count == 2 && usWest.Place.Extra.Contains("eat"), Show(usWest));

        // ---------------- Ásia a partir da Europa
        var tyo = PlayIn.Plan(P(places, "country:Japan"), regions, pings, cfg, null, rated: RatedMadrid);
        check("Jogar no Japão (Portugal, com os pops que o CS2 mediu da última vez): Tóquio a 241, Seul a 271 por Tóquio fica de fora, valor entre os dois",
            tyo is { Ok: true, Best: 241, NearestOff: "Seoul", NearestOffMs: 271 } && tyo.MaxPing is >= 246 and <= 265, Show(tyo));
        var tyoBlind = PlayIn.Plan(P(places, "country:Japan"), regions, pings, cfg, null);
        check("Jogar no Japão sem saber o que o CS2 mede: Xangai, só com uma estimativa pela distância, não é dada como certa; pede uma procura",
            tyoBlind.Ok || tyoBlind is { Estimated: true } && PlayIn.FailText(tyoBlind)!.Contains("Queue once in CS2") && PlayIn.FailShort(tyoBlind)!.StartsWith("maybe too close"), Show(tyoBlind));
        var asia = PlayIn.Plan(P(places, "continent:Asia"), regions, pings, cfg, MaxPing.ReadTable(Madrid));
        check("Jogar na Ásia com a tabela do CS2: as cidades da China, fora da tabela, nunca ficam ligadas", asia is { Ok: true }
            && !asia.Keep.Any(id => regions.First(r => r.Id == id).Country == "China"), Show(asia));
        var shanghai = PlayIn.Plan(new PlayPlace("city:x", "Shanghai", PlayKind.City, new[] { Id("Shanghai") }), regions, pings, cfg, MaxPing.ReadTable(Madrid));
        check("Jogar em Xangai, que a tabela do CS2 não tem: não se aplica e diz porquê",
            shanghai is { Ok: false, Fail: PlayFail.NotInCs2 } && PlayIn.FailText(shanghai)!.Contains("doesn't list Shanghai"), Show(shanghai));

        // ---------------- Cidades vizinhas
        var sto = PlayIn.Plan(P(places, "country:Sweden"), regions, pings, cfg, null);
        check("Jogar em Estocolmo (Portugal, 60): Helsínquia (sem relays, a 7) vem junto; Varsóvia a 75 fica de fora; valor 67",
            sto is { Ok: true, MaxPing: 67, NearestOff: "Warsaw", NearestOffMs: 75 } && sto.Along.SequenceEqual(new[] { "Helsinki" }), Show(sto));
        var fra = PlayIn.Plan(P(places, "country:Germany"), regions, pings, cfg, null);
        check("Jogar em Frankfurt (40): Amesterdão a 45 por Frankfurt, perto demais para separar: não aplica e diz o vizinho",
            fra is { Ok: false, Fail: PlayFail.TooClose, NearestOff: "Amsterdam", NearestOffMs: 45 } && fra.MaxPing == null
            && PlayIn.FailShort(fra) == "too close to Amsterdam", Show(fra));
        var par = PlayIn.Plan(P(places, "country:France"), regions, pings, cfg, null);
        check("Jogar em Paris (30): Londres a 37 por Paris, perto demais", par is { Ok: false, Fail: PlayFail.TooClose, NearestOff: "London" }, Show(par));
        var mad = PlayIn.Plan(P(places, "country:Spain"), regions, pings, cfg, null);
        check("Jogar em Madrid (14): Paris a 33 por Madrid; o meio (23) sobe ao mínimo do CS2, 25, que ainda fica a 5 de Paris",
            mad is { Ok: true, MaxPing: 25, NearestOff: "Paris", NearestOffMs: 33 }, Show(mad));
        var madClose = PlayIn.Plan(P(places, "country:Spain"), regions, Pings(regions, FromPortugal, (c, ms) => c == "Madrid" ? 6 : ms), cfg, null);
        check("Jogar em Madrid a 6: Paris a 25 por Madrid; tudo o que separa fica abaixo de 25, o mínimo do CS2, e diz-se",
            madClose is { Ok: false, Fail: PlayFail.TooLow, NearestOff: "Paris" } && PlayIn.FailText(madClose)!.Contains("doesn't go that low"), Show(madClose));

        // ---------------- Telemóvel: o ping varia
        check("Jogar em: a margem é 5 num cabo, o dobro do jitter nos dados móveis, até 25",
            PlayIn.MarginFor(null) == 5 && PlayIn.MarginFor(1) == 5 && PlayIn.MarginFor(6) == 12 && PlayIn.MarginFor(40) == 25, "");
        var brPhone = PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, null, PlayIn.MarginFor(6));
        check("Jogar em Brasil pelo telemóvel com jitter 6: 228 ainda fica a 12 de cada lado", brPhone is { Ok: true, MaxPing: 228 }, Show(brPhone));
        var brShaky = PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, null, PlayIn.MarginFor(9));
        check("Jogar em Brasil com jitter 9 (margem 18): 214 a 241 só cabe com a margem curta: oferece 228 marcado como apertado",
            brShaky is { Ok: true, MaxPing: 228, Tight: true, NearestOff: "Buenos Aires" }, Show(brShaky));
        var fraShaky = PlayIn.Plan(P(places, "country:Germany"), regions, pings, cfg, null, PlayIn.MarginFor(9));
        check("Jogar em Frankfurt com jitter 9: nem com a margem curta cabe (Amesterdão a 5): continua perto demais, sem apertado",
            fraShaky is { Ok: false, Fail: PlayFail.TooClose, Tight: false }, Show(fraShaky));

        // ---------------- Sem dados, longe, sem typical
        var noPing = PlayIn.Plan(P(places, "country:Brazil"), regions, Pings(regions, FromPortugal, (c, ms) => c == "Sao Paulo" ? -1 : ms), cfg, null);
        check("Jogar em: sem resposta ao ping do lugar, não aplica e pede Refresh",
            noPing is { Ok: false, Fail: PlayFail.NoPing } && PlayIn.FailText(noPing) == "Brazil didn't answer the ping. Press Refresh and try again.", Show(noPing));
        var syd = PlayIn.Plan(P(places, "country:Australia"), regions, Pings(regions, FromPortugal, (c, ms) => c == "Sydney" ? 349 : ms), cfg, null);
        check("Jogar em Sydney a 349: acima do que o CS2 aceita (350 com margem), não aplica",
            syd is { Ok: false, Fail: PlayFail.TooFar }, Show(syd));
        var bare = Cfg(legs: false);
        var bareRegions = Regions.Group(bare);
        var brBare = PlayIn.Plan(PlayIn.Find(bareRegions, "country:Brazil", bare)!, bareRegions, Pings(bareRegions, FromPortugal), bare, null);
        check("Jogar em Brasil sem typical_pings nem tabela: a perna sai da distância (nunca maior que a real), e diz que é estimativa",
            brBare is { Estimated: true } && (!brBare.Ok || brBare.MaxPing < 242) && brBare.NearestOff == "Buenos Aires", Show(brBare));
        var geo = PlayIn.GeoOf(cfg);
        check("Jogar em: as posições trocadas da lista leem-se ao contrário (dfra a 50.11, 8.68 é Frankfurt, não a Somália); as certas ficam",
            geo("dfra") is { } dfra && PlayIn.Km(dfra, (8.68, 50.12)) < 10 && geo("dlhr") is { } dlhr && PlayIn.Km(dlhr, (-0.13, 51.51)) < 50
            && geo("lim") == (-77.05, -12.06) && geo("iad") == (-77.43, 39.01), $"{geo("dfra")} {geo("dlhr")}");
        check("Jogar em: sem typical entre dois pops, a estimativa passa por um do meio (sto2-lhr 24 + lhr-dlhr 1 = 25), nunca abaixo do chão dos gémeos (23)",
            PlayIn.Leg("sto2", "dlhr", cfg, null, geo) is { Ms: 25, Estimated: true }, $"{PlayIn.Leg("sto2", "dlhr", cfg, null, geo)}");
        var wen = PlayIn.Find(regions, "country:United States", cfg);
        check("Jogar em: Wenatchee (sem relays, nos EUA) conta como EUA; Helsínquia não conta como Suécia",
            wen?.Extra.Contains("eat") == true && PlayIn.Find(regions, "country:Sweden", cfg)?.Extra.Count == 0
            && PlayIn.Find(regions, "continent:Europe", cfg)?.Extra.Contains("hel") == true, string.Join(",", wen?.Extra ?? Array.Empty<string>()));
        check("Jogar em: a perna pela distância nunca passa a real nos pares que a Valve dá (1 ms por 100 km)",
            Typical.All(t => geo(t.A) is not { } a || geo(t.B) is not { } b || PlayIn.Km(a, b) < 300 || PlayIn.Km(a, b) / 100 <= t.Ms + 1 || t.A == "dsto" || t.B == "dsto"),
            string.Join(" ", Typical.Where(t => geo(t.A) is { } a && geo(t.B) is { } b && PlayIn.Km(a, b) >= 300 && PlayIn.Km(a, b) / 100 > t.Ms + 1 && t.A != "dsto" && t.B != "dsto")
                .Select(t => $"{t.A}-{t.B} {t.Ms} {PlayIn.Km(geo(t.A)!.Value, geo(t.B)!.Value):0}km")));

        // ---------------- Confirmar depois de o CS2 medir
        var brPlan = PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, null)!;
        check("Jogar em: com a tabela nova a dar o mesmo, o 228 posto mantém-se",
            PlayIn.Recheck(brPlan, 228, regions, Pings(regions, FromPortugal, (c, ms) => c == "Sao Paulo" ? 213 : ms), cfg, brTable) == null, "");
        var slower = MaxPing.ReadTable(Brasil.Select(l => l.Replace("eze: 241ms via gru (front=213ms, back=28ms)", "eze: 231ms via gru (front=213ms, back=18ms)")).ToArray());
        var re = PlayIn.Recheck(brPlan, 228, regions, Pings(regions, FromPortugal, (c, ms) => c == "Sao Paulo" ? 213 : ms), cfg, slower);
        check("Jogar em: se a tabela nova põe Buenos Aires a 231, o 228 já não serve e sai o valor novo (222)",
            re is { Ok: true, MaxPing: 222, NearestOffMs: 231 }, Show(re!));

        // ---------------- typical_pings lido da lista da Valve
        var json = "{\"response\":{\"revision\":1,\"pops\":{\"gru\":{\"desc\":\"Sao Paulo (Brazil)\",\"geo\":[-46.64,-23.53],\"relays\":[{\"ipv4\":\"198.51.100.7\",\"port_range\":[27015,27060]}]}},"
            + "\"typical_pings\":[[\"gru\",\"eze\",28],[\"eze\",\"gru\",30],[\"x\",5],[\"a\",\"b\",\"9\"],[\"a\",\"b\",-1],[\"GRU\",\"scl\",53]]}}";
        var parsed = Regions.Parse(json, DateTime.Now);
        check("Jogar em: o typical_pings lê-se nos dois sentidos, fica o menor de um par repetido e os pares estragados saem",
            parsed.Leg("eze", "gru") == 28 && parsed.Leg("gru", "eze") == 28 && parsed.Leg("scl", "gru") == 53 && parsed.Legs.Count == 2 && parsed.Leg("a", "b") == null, "");
        check("Jogar em: uma lista sem typical_pings lê-se na mesma, sem pernas",
            Regions.Parse(json.Replace(",\"typical_pings\":[[\"gru\",\"eze\",28],[\"eze\",\"gru\",30],[\"x\",5],[\"a\",\"b\",\"9\"],[\"a\",\"b\",-1],[\"GRU\",\"scl\",53]]", ""), DateTime.Now).Legs.Count == 0, "");

        // ---------------- Textos
        var four = new[] { "Sterling", "Atlanta", "Chicago", "Dallas" };
        check("Jogar em: onde se espera o servidor, numa cidade e em várias",
            PlayIn.ExpectedText(br.Best, br.Worst, new[] { "Sao Paulo" }) == "Expected server: Sao Paulo · ~214 ms"
            && PlayIn.ExpectedText(usEast.Best, usEast.Worst, four) == "Expected server: Sterling, Atlanta, Chicago or Dallas · 105 to 135 ms"
            && PlayIn.Cities(new[] { "a", "b", "c", "d", "e" }) == "5 cities", PlayIn.ExpectedText(usEast.Best, usEast.Worst, four));
        // 16 dez. (revisão de desenho): "Only Sao Paulo is allowed" soava a promessa; diz o que está ligado na Pickroute e que a Valve escolhe
        check("Jogar em: diz o que fica ligado, que a Valve escolhe o servidor e o que pode custar",
            PlayIn.AllowedText(new[] { "Sao Paulo" }) == "Only Sao Paulo is on in Pickroute. Valve still picks the server: matchmaking may take longer or find no match, and Premier may not follow it.", "");
        check("Jogar em: o limite posto, à espera do CS2 fechar, ou outro no CS2",
            MainWindow.PlayInPingText(MainWindow.PlayInPing.Set, 228, 3, 228) == "Matchmaking ping limit set to 228 ms · 3 accounts updated"
            && MainWindow.PlayInPingText(MainWindow.PlayInPing.Waiting, 228, 3, 150) == "CS2 is open. The new ping limit applies after you restart the game."
            && MainWindow.PlayInPingState(228, 228, 150) == MainWindow.PlayInPing.Waiting && MainWindow.PlayInPingState(228, null, 228) == MainWindow.PlayInPing.Set
            && MainWindow.PlayInPingState(228, null, 150) == MainWindow.PlayInPing.Other && MainWindow.PlayInCommand(228) == "mm_dedicated_search_maxping 228", "");

        // Nenhum texto promete o que o CS2 não garante (Premier, a Valve a mudar regras)
        var st = new PlayInState { Key = "country:Brazil", Name = "Brazil", Keep = new() { Id("Sao Paulo") }, MaxPing = 228, Best = 214, Worst = 214,
            NearestOff = "Buenos Aires", NearestOffMs = 242, NearestVia = "Sao Paulo", Estimated = true };
        var textos = new List<string>
        {
            PlayIn.ExpectedText(214, 214, new[] { "Sao Paulo" }), PlayIn.AllowedText(new[] { "Sao Paulo" }), PlayIn.TightText(14, 25, 16),
            MainWindow.PlayInHowText(st, "Sao Paulo"),
        };
        foreach (var ps in Enum.GetValues<MainWindow.PlayInPing>()) textos.Add(MainWindow.PlayInPingText(ps, 228, 3, 150));
        foreach (var fp in new[] { fra, par, fraShaky, noPing, syd, shanghai, madClose, tyoBlind }) textos.Add(PlayIn.FailText(fp) ?? "");
        // e os literais dos dois ficheiros (as linhas do cartão depois da partida estão lá)
        var repo = SecurityTests.Repo();
        foreach (var f in new[] { "src/Core/Network/PlayIn.cs", "src/Views/MainWindow.PlayIn.cs" })
            textos.AddRange(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(repo, f)), "Loc\\.[TF]\\(\"([^\"]+)\"").Select(m => m.Groups[1].Value));
        // e os do XAML do Play in (a dica do botão, o cartão)
        var xamlPlayIn = File.ReadAllLines(Path.Combine(repo, "src", "MainWindow.xaml")).Where(l => l.Contains("PlayIn") || l.Contains("Play in")).ToList();
        textos.AddRange(xamlPlayIn.SelectMany(l => System.Text.RegularExpressions.Regex.Matches(l, "(?:ToolTip|Text)=\"([^\"{]+)\"").Select(m => m.Groups[1].Value)));
        static bool Promete(string t) => System.Text.RegularExpressions.Regex.IsMatch(t,
            @"\b(always|guarantee[ds]?|every (next )?match|will stay|next match:|after each queue|keeps to it)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            // 16 dez.: "keep playing in" só com a ressalva do Premier ao lado
            || (t.Contains("keep playing in", StringComparison.OrdinalIgnoreCase) && !t.Contains("Premier may not follow it"));
        var promete = textos.Where(Promete).ToList();
        check("Jogar em: nenhum texto promete (always, guaranteed, every match, Next match:, after each queue, keeps to it, keep playing in sem o Premier), também no XAML",
            promete.Count == 0 && textos.Count > 30 && xamlPlayIn.Count > 5, string.Join(" | ", promete));
        check("Jogar em: \"keep playing in\" sem a ressalva do Premier conta como promessa; com ela não",
            Promete("Queue again to keep playing in {0}, or use Back to how it was.") && !Promete("Queue again to keep playing in {0} (Premier may not follow it), or use Back to how it was."), "");
        check("Jogar em: How it works diz que a Valve ainda decide e que a fila pode demorar ou não dar partida",
            textos[3].StartsWith("Pickroute limits the server regions CS2 can use. Valve still decides where your match is hosted. Some queues may take longer or find no match.")
            && textos[3].Contains("estimate"), textos[3]);

        // 16 dez. (ronda de desenho): o max ping fica alto o bastante para o CS2 considerar o lugar (não o "favorece" nem o "inclui"), e a
        // linha depois de uma partida no sítio diz o que fazer (fila outra vez, ou Back) em vez de prometer onde ficam as próximas
        const string incluir = "Pick a place: only it stays on, and CS2's max ping is set high enough to consider this region";
        const string linha = "Pick a place. Pickroute turns on only that place, and CS2's max ping is set high enough to consider this region. Valve still picks the server.";
        const string fila = "Queue again to keep playing in {0} (Premier may not follow it), or use Back to how it was.";
        var playInCs = File.ReadAllText(Path.Combine(repo, "src", "Views", "MainWindow.PlayIn.cs"));
        var xamlTodo = File.ReadAllText(Path.Combine(repo, "src", "MainWindow.xaml"));
        check("Jogar em: a dica do Play in e a linha da região dizem que o max ping fica alto o bastante para o lugar, e nenhum texto diz favour it nem include it",
            xamlTodo.Contains("ToolTip=\"" + incluir + "\"") && xamlTodo.Contains("Text=\"" + linha + "\"") && playInCs.Contains("Loc.T(\"" + linha + "\")")
            && !textos.Any(t => t.Contains("favour it") || t.Contains("include it")), "");
        check("Jogar em: depois de uma partida no sítio, fila outra vez ou Back, sem a promessa das próximas partidas",
            playInCs.Contains("inPlace ? Loc.F(\"" + fila + "\", where)") && !textos.Any(t => t.Contains("Next matches") || t.Contains("should stay in")), "");
        var semTraducao = new List<string>();
        foreach (var code in Loc.Codes.Where(c => c != "en"))
        {
            var d = Loc.Load(code);
            foreach (var k in new[] { incluir, fila, linha })
                if (!d.ContainsKey(k)) semTraducao.Add(code + ": " + k);
            // a linha nomeia o botão como ele se chama nessa língua
            if (!d.TryGetValue(fila, out var t) || !d.TryGetValue("Back to how it was", out var back) || !t.Contains(back) || !t.Contains("{0}")) semTraducao.Add(code + ": Back");
            if (d.Keys.Any(k => k.Contains("favour it") || k.Contains("include it") || k.StartsWith("Next matches should stay in"))) semTraducao.Add(code + ": texto antigo");
        }
        check("Jogar em: os textos novos do Play in nas 6 línguas, com o nome do Back de cada uma, e os antigos fora", semTraducao.Count == 0, string.Join(" | ", semTraducao));

        // ---------------- Madrid sozinho (um jogador a 14 ms; Paris 33 por Madrid): cabe em 25, o mínimo do CS2, só com folga curta
        var fromOwner = Pings(regions, FromPortugal, (c, ms) => c == "Madrid" ? 14 : ms);
        var madPhone = PlayIn.Plan(P(places, "country:Spain"), regions, fromOwner, cfg, null, PlayIn.MarginFor(4));
        check("Jogar em Madrid pelo telemóvel (margem 8): oferece 25 na mesma, marcado como apertado",
            madPhone is { Ok: true, MaxPing: 25, Tight: true, NearestOff: "Paris", NearestOffMs: 33 }, Show(madPhone));
        check("Jogar em Madrid: o aviso de apertado diz o limite, o ping do lugar e o de agora",
            PlayIn.TightText(madPhone.Worst, 25, 16) == "Tight: the limit is 25 ms and the place is at 14 ms. If your ping goes over the limit (mobile data moves), CS2 may find no match or use another place. Ping now: 16 ms.", "");
        check("Jogar em Madrid por cabo (margem 5): 25 sem aviso", mad is { Ok: true, MaxPing: 25, Tight: false }, Show(mad));

        // ---------------- Caso real (num PC de teste, 1.2.2): só Paris e 150, o CS2 jogou num servidor por trás do relay par (42 = 33 + 9)
        var parisReal = MaxPing.ReadTable(new[]
        {
            "12/14 18:26:01 Measured RTT to 7 POPs.  mm_dedicated_search_maxping=150",
            "12/14 18:26:01   par: 33ms via direct route",
            "12/14 18:26:01   lhr: 40ms via par (front=33ms, back=7ms)",
            "12/14 18:26:01   dlhr: 40ms via par (front=33ms, back=7ms)",
            "12/14 18:26:01   fra: 42ms via par (front=33ms, back=9ms)",
            "12/14 18:26:01   dfra: 42ms via par (front=33ms, back=9ms)",
            "12/14 18:26:01   ams: 43ms via par (front=33ms, back=10ms)",
            "12/14 18:26:01   mad: 52ms via par (front=33ms, back=19ms)",
        });
        var parisPings = Pings(regions, FromPortugal, (c, ms) => c == "Paris" ? 33 : ms);
        var parisPlan = PlayIn.Plan(P(places, "country:France"), regions, parisPings, cfg, parisReal);
        check("Jogar em Paris com a tabela real: Londres a 40 pela própria tabela do CS2, perto demais, não aplica (não promete Paris)",
            parisPlan is { Ok: false, Fail: PlayFail.TooClose, NearestOff: "London", NearestOffMs: 40, Estimated: false }, Show(parisPlan));
        // Mudado a 14 dez. (Paris só relay): este teste pedia um intervalo "apertado" de 33 a 39 a partir de Paris. Paris não tem servidores
        // do CS2 (só relay), por isso não há intervalo nenhum a partir dele: o botão continua sem valor e a dica diz para onde vai o jogo
        var parisRange = MaxPing.Range(regions.Select(r => new RegionPing(r.City, r.Codes, r.City == "Paris", parisPings[r.Id])).ToList(), parisReal);
        check("Jogar em Paris: o botão da 1.2.4 também não dá valor (Paris é só relay: sem intervalo a partir dele)",
            parisRange == null && MaxPing.SafeValue(parisRange) == null && MaxPing.FixValue(parisRange, 150) == null, $"{parisRange?.Low} {parisRange?.High}");

        ParisSoRelay(check, cfg, regions, Id);
        CopiaDeDefinicoes(check);

        // ---------------- Voltar ao que estava: sempre ao de antes do primeiro Play in, só no CS2
        var s = new Settings
        {
            BlockedRegions = new() { Id("Madrid") }, RegionsKeep = null,
            DotaRegions = new RegionSettings { BlockedRegions = new() { "dota-x" } }, DeadlockRegions = new RegionSettings { BlockedRegions = new() { "deadlock-y" }, RegionsKeep = new() { "deadlock-y" } },
        };
        var original = new Dictionary<string, int> { ["76561190000000001"] = 150, ["76561190000000002"] = 65 };
        void Go(PlayPlace place, Dictionary<string, int> now)
        {
            var plan = PlayIn.Plan(place, regions, pings, cfg, null);
            MainWindow.PlayInPrepare(s, plan, s.PlayIn == null ? now : null, DateTime.Now);
            s.BlockedRegions = Regions.AllExcept(regions, plan.Keep).OrderBy(x => x).ToList();   // o que o SetBlocked grava
            s.RegionsKeep = plan.Keep.ToList();
            s.PlayIn.Done = true;
        }
        Go(P(places, "country:Sweden"), original);
        Go(P(places, "country:Brazil"), new() { ["76561190000000001"] = 67, ["76561190000000002"] = 67 });
        Go(P(places, "country:Japan"), new() { ["76561190000000001"] = 228, ["76561190000000002"] = 228 });
        check("Jogar em: Estocolmo, depois Brasil, depois Japão: o de antes continua a ser o do início", s.PlayIn is { Key: "country:Japan" }
            && s.PlayIn.PrevBlocked.SequenceEqual(new[] { Id("Madrid") }) && s.PlayIn.PrevKeep == null && s.PlayIn.PrevMaxPing["76561190000000002"] == 65, "");
        s.BlockedRegions = new() { Id("Paris") };   // mudado à mão depois
        check("Jogar em: uma mudança à mão deixa de bater com o Play in, mas não estraga o de antes",
            !MainWindow.PlayInHolds(s.PlayIn, regions, s.BlockedRegions) && s.PlayIn.PrevBlocked.SequenceEqual(new[] { Id("Madrid") }), "");
        var (backBlocked, backKeep, backPings) = MainWindow.PlayInBackTo(s);
        check("Jogar em: Back repõe as regiões, o atalho e o ping máximo de cada conta do início, e acaba o Play in",
            backBlocked.SetEquals(new[] { Id("Madrid") }) && backKeep == null && backPings["76561190000000001"] == 150 && backPings["76561190000000002"] == 65 && s.PlayIn == null, "");
        // Uma cidade bloqueada antes do Play in que a Valve tirou da lista por uns dias: o Back guarda-a, como um toggle sozinho
        var comSumida = new Settings { BlockedRegions = new() { Id("Madrid"), "cidade-que-saiu" } };
        MainWindow.PlayInPrepare(comSumida, PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, null), new(), DateTime.Now);
        var (sumidaBack, _, _) = MainWindow.PlayInBackTo(comSumida);
        var guardadas = MainWindow.BlockedToSave(sumidaBack, regions, MainWindow.PlayInBackKeepsUnknown);
        check("Jogar em: Back guarda as regiões bloqueadas que não estão na lista de hoje (a Valve pode devolvê-las)",
            guardadas.SetEquals(new[] { Id("Madrid"), "cidade-que-saiu" }), string.Join(",", guardadas));
        check("Jogar em: um toggle sem guardar as desconhecidas continua a tirá-las (o resto da página não muda)",
            MainWindow.BlockedToSave(new HashSet<string> { Id("Madrid"), "cidade-que-saiu" }, regions, false).SetEquals(new[] { Id("Madrid") }), "");
        check("Jogar em: o Play in do CS2 não mexe no Dota 2 nem no Deadlock",
            s.DotaRegions.BlockedRegions.SequenceEqual(new[] { "dota-x" }) && s.DeadlockRegions.BlockedRegions.SequenceEqual(new[] { "deadlock-y" })
            && s.DeadlockRegions.RegionsKeep!.SequenceEqual(new[] { "deadlock-y" }) && typeof(RegionSettings).GetProperty("PlayIn") == null, "");
        var crash = new Settings { BlockedRegions = new() };
        var crashPlan = MainWindow.PlayInPrepare(crash, PlayIn.Plan(P(places, "country:Brazil"), regions, pings, cfg, null), new(), DateTime.Now);
        check("Jogar em: o estado guarda-se antes de mudar alguma coisa, por acabar (a app que fecha a meio oferece voltar no arranque)",
            crashPlan is { Done: false } && crash.PlayIn == crashPlan && crashPlan.PrevBlocked.Count == 0, "");

        // ---------------- Pesquisa no seletor
        bool Finds(string q, string key) => MainWindow.PlayInMatches(places.First(p => p.Key == key), regions, q);
        check("Jogar em: a pesquisa acha pelo país, pela cidade e sem acentos",
            Finds("bra", "country:Brazil") && Finds("sao", "country:Brazil") && Finds("São", "city:" + Id("Sao Paulo")) && Finds("paulo", "city:" + Id("Sao Paulo"))
            && !Finds("tok", "country:Brazil") && Finds("", "country:Brazil") && Finds("usa", "area:us-east") && Finds("united", "country:United States"), "");
    }

    // console.log real, 14 dez. 18:31:00 (Deathmatch): só Paris ligado, max ping 38. A partida foi para fra#, a 43 via par
    static readonly string[] ParisReal =
    {
        "12/14 18:31:00 Measured RTT to 35 POPs.  mm_dedicated_search_maxping=38",
        "12/14 18:31:00 (This list may include POPs without any gameservers)",
        "12/14 18:31:00   par: 34ms via direct route",
        "12/14 18:31:00   -- below this line ping exceeds mm_dedicated_search_maxping --",
        "12/14 18:31:00   lhr: 41ms via par (front=34ms, back=7ms)",
        "12/14 18:31:00   dlhr: 41ms via par (front=34ms, back=7ms)",
        "12/14 18:31:00   fra: 43ms via par (front=34ms, back=9ms)",
        "12/14 18:31:00   dfra: 43ms via par (front=34ms, back=9ms)",
        "12/14 18:31:00   ams: 44ms via par (front=34ms, back=10ms)",
        "12/14 18:31:00   fsn: 49ms via par (front=34ms, back=15ms)",
        "12/14 18:31:00   mad: 53ms via par (front=34ms, back=19ms)",
        "12/14 18:31:00   vie: 54ms via par (front=34ms, back=20ms)",
        "12/14 18:31:00   dvie: 54ms via par (front=34ms, back=20ms)",
        "12/14 18:31:00   waw: 61ms via par (front=34ms, back=27ms)",
        "12/14 18:31:00   dsto: 64ms via par (front=34ms, back=30ms)",
        "12/14 18:31:00   sto: 65ms via par (front=34ms, back=31ms)",
        "12/14 18:31:00   sto2: 65ms via par (front=34ms, back=31ms)",
        "12/14 18:31:00   hel: 72ms via par (front=34ms, back=38ms)",
        "12/14 18:31:00   iad: 111ms via par (front=34ms, back=77ms)",
    };

    // console.log real, 14 dez. 18:47:15: só Frankfurt ligado, max ping 63. Entram Amesterdão, Viena e Helsínquia; Estocolmo fica de fora
    static readonly string[] FrankfurtReal =
    {
        "12/14 18:47:15 Measured RTT to 31 POPs.  mm_dedicated_search_maxping=63",
        "12/14 18:47:15   dfra: 42ms via direct route",
        "12/14 18:47:15   fra: 47ms via direct route",
        "12/14 18:47:15   fsn: 52ms via fra (front=47ms, back=5ms)",
        "12/14 18:47:15   ams: 54ms via fra (front=47ms, back=7ms)",
        "12/14 18:47:15   par: 56ms via fra (front=47ms, back=9ms)",
        "12/14 18:47:15   lhr: 58ms via fra (front=47ms, back=11ms)",
        "12/14 18:47:15   vie: 59ms via fra (front=47ms, back=12ms)",
        "12/14 18:47:15   dlhr: 61ms via fra (front=47ms, back=14ms)",
        "12/14 18:47:15   dvie: 61ms via fra (front=47ms, back=14ms)",
        "12/14 18:47:15   hel: 63ms via dfra (front=42ms, back=21ms)",
        "12/14 18:47:15   -- below this line ping exceeds mm_dedicated_search_maxping --",
        "12/14 18:47:15   waw: 65ms via fra (front=47ms, back=18ms)",
        "12/14 18:47:15   dsto: 69ms via fra (front=47ms, back=22ms)",
        "12/14 18:47:15   sto: 69ms via fra (front=47ms, back=22ms)",
        "12/14 18:47:15   sto2: 70ms via fra (front=47ms, back=23ms)",
        "12/14 18:47:15   mad: 76ms via fra (front=47ms, back=29ms)",
        "12/14 18:47:15   iad: 133ms via fra (front=47ms, back=86ms)",
    };

    /// <summary>
    /// Paris só relay (14 dez.): Paris, Guam e Wenatchee não têm servidores do CS2. Uma região assim nunca é sítio de jogo: diz-se para
    /// onde o jogo vai por ela. O botão, a dica e o Play in contam só os datacenters que se alcançam pelos relays ligados.
    /// </summary>
    static void ParisSoRelay(Action<string, bool, string> check, SdrConfig cfg, IReadOnlyList<RegionInfo> regions, Func<string, string> Id)
    {
        check("Paris só relay: par, gum e eat sem servidores do CS2; fra, dfra, fsn e hel com servidores",
            new[] { "par", "gum", "eat", "PAR" }.All(c => !Cs2Sites.HasServers(c)) && new[] { "fra", "dfra", "fsn", "hel", "lhr" }.All(Cs2Sites.HasServers)
            && Cs2Sites.IsRelayOnly(regions.First(r => r.City == "Paris")) && Cs2Sites.IsRelayOnly(regions.First(r => r.City == "Guam"))
            && !Cs2Sites.IsRelayOnly(regions.First(r => r.City == "Frankfurt")), "");
        var paris = regions.First(r => r.City == "Paris");
        var through = Cs2Sites.Through(paris, cfg, MaxPing.ReadTable(ParisReal), regions);
        check("Paris só relay: pela tabela real, por Paris o jogo vai para Londres, Frankfurt ou Amesterdão (os mais perto do relay)",
            through.SequenceEqual(new[] { "London", "Frankfurt", "Amsterdam" }), string.Join(", ", through));
        // Captura de 16 dez.: com uma lista sem o pop "dlhr", o código aparecia como cidade ("go to dlhr, London or Frankfurt")
        var semDlhr = new SdrConfig { Pops = cfg.Pops.Where(p => p.Code != "dlhr").ToList(), Unrelayed = cfg.Unrelayed, Legs = cfg.Legs };
        var regSemDlhr = Regions.Group(semDlhr);
        var porParis = Cs2Sites.Through(regSemDlhr.First(r => r.City == "Paris"), semDlhr, MaxPing.ReadTable(ParisReal), regSemDlhr);
        var chegaSemDlhr = MaxPing.Reached(regSemDlhr.Select(r => new RegionPing(r.City, r.Codes, r.City == "Paris", r.City == "Paris" ? 34 : 30)).ToList(),
            MaxPing.ReadTable(ParisReal), code => Cs2Sites.CityOf(code, semDlhr, regSemDlhr));
        check("Paris só relay: um pop que a lista não nomeia nunca aparece como cidade (nem nos destinos nem no que entra)",
            porParis.SequenceEqual(new[] { "London", "Frankfurt", "Amsterdam" }) && chegaSemDlhr.All(x => x.City != "dlhr"),
            string.Join(", ", porParis) + " | " + string.Join(", ", chegaSemDlhr.Select(x => x.City)));
        var semTabela = Cs2Sites.Through(paris, cfg, null, regions);
        check("Paris só relay: sem tabela do CS2, pelos typical_pings da Valve, dá três cidades com servidores e nunca Paris",
            semTabela.Count == 3 && !semTabela.Contains("Paris"), string.Join(", ", semTabela));

        // ---- Caso real 1: só Paris e 38. O botão não tem valor; a dica diz só relay, os destinos e a regra da Valve
        var rows = regions.Select(r => new RegionItem { Info = r, Allowed = r.City == "Paris", PingMs = r.City == "Paris" ? 34 : 30, RelayOnly = Cs2Sites.IsRelayOnly(r) }).ToList();
        var pp = rows.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList();
        var tParis = MaxPing.ReadTable(ParisReal);
        var rParis = MaxPing.Range(pp, tParis);
        check("Caso Paris (só Paris, 38): sem datacenter ligado não há intervalo nem botão", rParis == null && MaxPing.FixValue(rParis, 38) == null, "");
        var aParis = MainWindow.MaxPingAdviceFor(rows, pp, rParis, tParis, 38, cfg);
        check("Caso Paris: a dica diz que Paris é só relay, sem servidores do CS2, e para onde vai o jogo por ele",
            aParis is { Alert: true } && aParis.Head == "Paris is relay only"
            && aParis.Detail.StartsWith("Paris has no CS2 servers. Matches may use London, Frankfurt or Amsterdam through its relay."), aParis?.Head + " | " + aParis?.Detail);
        check("Caso Paris: com 38 nada cabe, e diz a regra da Valve (vai para um dos mais perto), com os mais perto pela tabela real",
            aParis!.Detail.EndsWith("\n\nNo CS2 datacenter is within your 38 ms limit, so Valve still uses one of the closest: London 41 ms · Frankfurt 43 ms · Amsterdam 44 ms."), aParis.Detail);
        check("Caso Paris: nunca promete bloqueio nem Paris", !aParis.Detail.Contains("block", StringComparison.OrdinalIgnoreCase) && !aParis.Detail.Contains("always", StringComparison.OrdinalIgnoreCase)
            && !aParis.Detail.Contains("will only", StringComparison.OrdinalIgnoreCase), aParis.Detail);
        var parisRow = rows.First(r => r.City == "Paris");
        check("Caso Paris: a linha da região diz só relay (o país e a dica, com os destinos)",
            new RegionItem { Info = paris, RelayOnly = true, RelayTo = through } is { Country: "France", RelayBadge: "Relay only" }
            && new RegionItem { Info = paris, RelayOnly = true, RelayTo = through }.Tip.Contains("No CS2 servers here, only a relay. Matches may use London, Frankfurt, Amsterdam through it.")
            && !new RegionItem { Info = regions.First(r => r.City == "Frankfurt") }.Country.Contains("relay"), parisRow.Country);

        // ---- Caso real 2: só Frankfurt e 63. Entram Frankfurt, Falkenstein, Amesterdão, Londres, Viena e Helsínquia; Estocolmo fica de fora
        var rowsF = regions.Select(r => new RegionItem { Info = r, Allowed = r.City == "Frankfurt", PingMs = r.City == "Frankfurt" ? 47 : 30, RelayOnly = Cs2Sites.IsRelayOnly(r) }).ToList();
        var pf = rowsF.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList();
        var tFra = MaxPing.ReadTable(FrankfurtReal);
        var reached = MaxPing.Reached(pf, tFra, code => Cs2Sites.CityOf(code, cfg, regions));
        var inside = reached.Where(x => x.Ms <= 63).Select(x => x.City).ToList();
        check("Caso Frankfurt (só Frankfurt, 63): entram Frankfurt, Falkenstein, Amesterdão, Londres, Viena e Helsínquia, por esta ordem; Paris não conta",
            inside.SequenceEqual(new[] { "Frankfurt", "Falkenstein", "Amsterdam", "London", "Vienna", "Helsinki" }) && !reached.Any(x => x.City == "Paris"),
            string.Join(", ", reached.Select(x => $"{x.City} {x.Ms}")));
        check("Caso Frankfurt: Estocolmo (69) e Varsóvia (65) ficam acima de 63",
            reached.First(x => x.City == "Stockholm").Ms == 69 && reached.First(x => x.City == "Warsaw").Ms == 65, "");
        var lets = MaxPing.LetsInText(reached, 63);
        check("Caso Frankfurt: o texto diz quais entram e quais ficam de fora",
            lets == "Your 63 ms limit may let in: Frankfurt 42 ms · Falkenstein 52 ms · Amsterdam 54 ms · London 58 ms · Vienna 59 ms · Helsinki 63 ms.\nAbove 63 ms: Warsaw 65 ms · Stockholm 69 ms · Madrid 76 ms.", lets ?? "null");
        var rFra = MaxPing.Range(pf, tFra);
        var aFra = MainWindow.MaxPingAdviceFor(rowsF, pf, rFra, tFra, 63, cfg);
        check("Caso Frankfurt: o botão calcula sobre datacenters (Amesterdão a 54 é o mais perto desligado, Paris não) e a dica junta o que entra",
            rFra is { Slowest: "Frankfurt", Low: 47, NearestOff: "Amsterdam", NearestOffMs: 54 } && aFra != null && aFra.Detail.EndsWith(lets!),
            $"{rFra?.NearestOff} {rFra?.NearestOffMs} | {aFra?.Detail}");
        check("Caso Frankfurt com 50: entra só Frankfurt; Falkenstein (52) já fica de fora",
            MaxPing.LetsInText(reached, 50)!.StartsWith("Your 50 ms limit may let in: Frankfurt 42 ms.\nAbove 50 ms: Falkenstein 52 ms"), MaxPing.LetsInText(reached, 50) ?? "");

        // ---- Paris desligado não fecha o intervalo: com Londres ligado, Paris a +7 por Londres não é um sítio onde o jogo possa cair
        var rowsL = regions.Select(r => new RegionItem { Info = r, Allowed = r.City == "London", PingMs = r.City switch { "London" => 36, "Paris" => 30, _ => 60 } }).ToList();
        var tL = MaxPing.ReadTable(new[]
        {
            "12/14 19:00:00 Measured RTT to 4 POPs.  mm_dedicated_search_maxping=150",
            "12/14 19:00:00   lhr: 36ms via direct route",
            "12/14 19:00:00   par: 43ms via lhr (front=36ms, back=7ms)",
            "12/14 19:00:00   ams: 47ms via lhr (front=36ms, back=11ms)",
        });
        var rL = MaxPing.Range(rowsL.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList(), tL);
        check("Só relay: com Londres ligado, Paris (43 por Londres) não é o mais perto desligado; é Amesterdão (47)",
            rL is { NearestOff: "Amsterdam", NearestOffMs: 47 }, $"{rL?.NearestOff} {rL?.NearestOffMs}");

        // ---- Play in: Paris (e França) não se oferecem como lugar; a Europa não leva Paris; Paris não é vizinho de ninguém
        var places = PlayIn.Places(regions, cfg, Cs2Sites.RelayOnly);
        var pings = Pings(regions, FromPortugal);
        var pParis = PlayIn.Plan(P(places, "city:" + Id("Paris")), regions, pings, cfg, MaxPing.ReadTable(ParisReal), relayOnly: Cs2Sites.RelayOnly);
        check("Jogar em Paris: não se aplica (só relay) e diz para onde vai o jogo por ele",
            pParis is { Ok: false, Fail: PlayFail.RelayOnly, NearestOff: "London, Frankfurt or Amsterdam" } && pParis.MaxPing == null
            && PlayIn.FailText(pParis) == "Paris has no CS2 servers, only a relay: through it, matches go to London, Frankfurt or Amsterdam. Pick one of those instead."
            && PlayIn.FailShort(pParis) == "relay only", Show(pParis));
        var pFrance = PlayIn.Plan(P(places, "country:France"), regions, pings, cfg, null, relayOnly: Cs2Sites.RelayOnly);
        check("Jogar em França (só Paris): também só relay", pFrance is { Fail: PlayFail.RelayOnly }, Show(pFrance));
        check("Jogar em: a Europa não leva Paris (só relay), mas leva Londres e Frankfurt",
            P(places, "continent:Europe").Regions is var eu && !eu.Contains(Id("Paris")) && eu.Contains(Id("London")) && eu.Contains(Id("Frankfurt")), "");
        var pLondon = PlayIn.Plan(P(places, "country:United Kingdom"), regions, pings, cfg, null, relayOnly: Cs2Sites.RelayOnly);
        var pMadrid = PlayIn.Plan(P(places, "country:Spain"), regions, pings, cfg, null, relayOnly: Cs2Sites.RelayOnly);
        check("Jogar em Londres e Madrid: Paris nunca é o vizinho mais perto (não tem servidores onde o jogo possa cair)",
            pLondon.NearestOff != "Paris" && pMadrid.NearestOff != "Paris", Show(pLondon) + " || " + Show(pMadrid));
        var pGuam = PlayIn.Plan(new PlayPlace("city:" + Id("Guam"), "Guam", PlayKind.City, new[] { Id("Guam") }), regions, pings, cfg, null, relayOnly: Cs2Sites.RelayOnly);
        check("Jogar em Guam: só relay também", pGuam is { Fail: PlayFail.RelayOnly }, Show(pGuam));
    }

    // ---------------- O Play in é estado deste PC: uma cópia das definições não o leva nem o traz
    // Uma cópia feita durante um Play in (ou a de outra pessoa) trazia o cartão e um Back com os pings máximos e as regiões dela, e
    // os pops da tabela do CS2 de outro PC mudavam os planos daqui.
    static void CopiaDeDefinicoes(Action<string, bool, string> check)
    {
        const string plantado = "\"PlayIn\":{\"Key\":\"country:Brazil\",\"Name\":\"Brazil\",\"Keep\":[\"x\"],\"MaxPing\":228,\"Done\":false,"
            + "\"PrevBlocked\":[\"y\"],\"PrevMaxPing\":{\"76561198000000031\":30}},\"Cs2RatedPops\":[\"gru\"]";
        var tmp = Path.Combine(Path.GetTempPath(), "srt-jogar-em-copia-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            static byte[] Zip(params (string Name, string Text)[] files)
            {
                using var ms = new MemoryStream();
                using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                    foreach (var (n, t) in files) { using var s = z.CreateEntry(n).Open(); s.Write(System.Text.Encoding.UTF8.GetBytes(t)); }
                return ms.ToArray();
            }
            var aqui = Path.Combine(tmp, "aqui");
            Directory.CreateDirectory(aqui);
            File.WriteAllText(Path.Combine(aqui, "settings.json"), "{\"Language\":\"en\"}");
            var plan = SettingsBackup.Inspect(new MemoryStream(Zip(("pickroute-backup.json", "{\"Kind\":\"pickroute-backup\",\"Format\":1,\"App\":\"Pickroute 1.2.4\"}"),
                ("settings.json", "{\"Language\":\"tr\"," + plantado + "}"))));
            SettingsBackup.Restore(plan, aqui, DateTime.UtcNow);
            Store.TryParse<Settings>(File.ReadAllText(Path.Combine(aqui, "settings.json")), out var s);
            check("Jogar em: repor uma cópia das definições não traz o Play in nem os pops do CS2 de lá (o resto vem)",
                plan.Ok && s != null && s.PlayIn == null && s.Cs2RatedPops == null && s.Language == "tr", File.ReadAllText(Path.Combine(aqui, "settings.json")));

            var instala = Path.Combine(tmp, "instala");
            Directory.CreateDirectory(instala);
            File.WriteAllText(Path.Combine(instala, "settings.json"), "{\"Language\":\"tr\"," + plantado + "}");
            SettingsBackup.TameFile(Path.Combine(instala, "settings.json"));
            Store.TryParse<Settings>(File.ReadAllText(Path.Combine(instala, "settings.json")), out var si);
            check("Jogar em: as definições copiadas da pasta de onde se instala também chegam sem o Play in nem os pops do CS2",
                si != null && si.PlayIn == null && si.Cs2RatedPops == null && si.Language == "tr", File.ReadAllText(Path.Combine(instala, "settings.json")));
            check("Jogar em: uma cópia nova não leva o Play in nem os pops", SettingsBackup.SettingsLeftOut.Contains("PlayIn") && SettingsBackup.SettingsLeftOut.Contains("Cs2RatedPops"), "");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // O settings.json estragado ou mexido: lido como a app o lê ao abrir
        static Settings? Lido(string playIn) => Store.TryParse<Settings>("{\"PlayIn\":" + playIn + "}", out var s)
            ? Store.FillLists(s).ChangeIpInRange().PinnedKnown().PlayInChecked() : null;
        var nulos = Lido("{\"Key\":\"country:Brazil\",\"Name\":\"" + new string('x', 100_000) + "\",\"Keep\":null,\"Along\":null,\"MaxPing\":228,"
            + "\"PrevBlocked\":null,\"PrevKeep\":null,\"PrevMaxPing\":null}");
        var p = nulos?.PlayIn;
        Exception? erro = null;
        try { if (nulos != null) { MainWindow.PlayInHolds(p, Array.Empty<RegionInfo>(), nulos.BlockedRegions); MainWindow.PlayInBackTo(nulos); } }
        catch (Exception ex) { erro = ex; }
        check("Jogar em: um Play in lido com listas nulas e um nome enorme não rebenta o cartão nem o Back",
            p != null && p.Keep.Count == 0 && p.Along.Count == 0 && p.PrevBlocked.Count == 0 && p.PrevMaxPing.Count == 0 && p.Name.Length <= PlayInState.MaxText && erro == null,
            erro?.Message ?? "");
        check("Jogar em: um Play in com um ping máximo que o CS2 não aceita (999) não é lido",
            Lido("{\"Key\":\"country:Brazil\",\"Name\":\"Brazil\",\"MaxPing\":999}") is { PlayIn: null } && Lido("{\"Name\":\"Brazil\",\"MaxPing\":228}") is { PlayIn: null }, "");
        var antes = Lido("{\"Key\":\"country:Brazil\",\"Name\":\"Brazil\",\"MaxPing\":228,\"PrevMaxPing\":{\"76561198000000031\":150,\"76561198000000032\":999,\"..\\\\x\":60,\"76561198000000033\":3}}");
        check("Jogar em: o Back só põe de volta pings máximos que o CS2 aceita, em SteamIDs",
            antes?.PlayIn?.PrevMaxPing is { Count: 1 } m && m["76561198000000031"] == 150, string.Join(",", antes?.PlayIn?.PrevMaxPing?.Keys ?? Enumerable.Empty<string>()));
    }
}
