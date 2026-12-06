using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using SRT;
using SRT.Core;

// O Discord sem fugas: a imagem enviada acaba onde a imagem acaba (nada do que um ficheiro leva depois: o vídeo de uma foto com
// movimento, uma segunda imagem com o seu EXIF, o XMP de um GIF); a imagem própria da pré-visualização só é pedida a endereços da
// internet (nunca este PC nem a rede de casa, mesmo com um nome que leva lá); o join da app esquece-se quando o console diz outro
// sítio; a página só pergunta ao site com o Discord ligado; e o aviso de reiniciar o CS2 sai com a leitura desligada.
// IPs de documentação (192.0.2.x, 198.51.100.x, 203.0.113.x).
static class DiscordSoParaForaTests
{
    public static void Run(Action<string, bool, string> check)
    {
        FimDaImagem(check);
        Enderecos(check);
        Ligacao(check).GetAwaiter().GetResult();
        JoinEConsole(check);
        PaginaEAviso(check);
    }

    static byte[] B(params object[] parts)
    {
        var ms = new MemoryStream();
        foreach (var p in parts)
            switch (p)
            {
                case byte[] b: ms.Write(b); break;
                case string s: ms.Write(Encoding.ASCII.GetBytes(s)); break;
                case int i: ms.WriteByte((byte)i); break;
            }
        return ms.ToArray();
    }

    static byte[] Le32(int n) => [(byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24)];
    static bool Has(byte[] b, string s) => Encoding.Latin1.GetString(b).Contains(s, StringComparison.Ordinal);
    static byte[] Seg(int m, string data) => B(0xFF, m, (data.Length + 2) >> 8, (data.Length + 2) & 0xFF, data);

    /// <summary>Um JPEG pequeno: JFIF, EXIF, tabela, um scan com um FF 00 (um byte de dados) e um reinício (FF D0) lá dentro, e o fim.</summary>
    static byte[] Jpeg(string exif = "Exif\0\0GPS 38.7 -9.1", string scan = "scan") =>
        B(0xFF, 0xD8, Seg(0xE0, "JFIF\0\x01\x01"), Seg(0xE1, exif), Seg(0xDB, "quant"),
            0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, scan, 0xFF, 0x00, "more", 0xFF, 0xD0, "rest", 0xFF, 0xD9);

    static void FimDaImagem(Action<string, bool, string> check)
    {
        // Uma foto com movimento: o JPEG e, logo a seguir, o vídeo (com o sítio onde foi feito)
        var video = B(0, 0, 0, 0x18, "ftypmp42", "moov....", "GPS 38.7164-9.1399", 0xFF, 0xD9, "MotionPhoto_Data");
        var j = DiscordUpload.Stripped(B(Jpeg(), video))!;
        check("Discord só para fora: o JPEG acaba no fim da imagem, o vídeo de uma foto com movimento não vai",
            j != null && j[^2] == 0xFF && j[^1] == 0xD9 && !Has(j, "ftyp") && !Has(j, "GPS") && !Has(j, "MotionPhoto") && Has(j, "scan") && Has(j, "more") && Has(j, "rest")
            && j.SequenceEqual(DiscordUpload.Stripped(Jpeg())!), j == null ? "null" : j.Length.ToString());

        // Duas imagens num ficheiro (MPF): a segunda traz o seu próprio EXIF
        var duas = B(Jpeg(), Jpeg("Exif\0\0SECOND 41.15 -8.61", "second-picture"));
        var m = DiscordUpload.Stripped(duas)!;
        check("Discord só para fora: de um JPEG com duas imagens vai só a primeira, sem o EXIF de nenhuma",
            m != null && !Has(m, "SECOND") && !Has(m, "second-picture") && !Has(m, "Exif") && m.SequenceEqual(DiscordUpload.Stripped(Jpeg())!), "");

        // Progressivo: vários scans com tabelas pelo meio, e um comentário entre eles
        var prog = B(0xFF, 0xD8, Seg(0xE0, "JFIF\0\x01\x01"), Seg(0xC2, "frame"), 0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, "one", Seg(0xC4, "huff"), Seg(0xFE, "note 38.7"),
            0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, "two", 0xFF, 0xD9, "tail");
        var p = DiscordUpload.Stripped(prog)!;
        check("Discord só para fora: um JPEG progressivo fica com todos os scans e tabelas, sem o comentário nem o que vem depois do fim",
            p != null && Has(p, "one") && Has(p, "huff") && Has(p, "two") && !Has(p, "note") && !Has(p, "tail") && p[^1] == 0xD9, "");

        check("Discord só para fora: um JPEG sem fim de imagem (ou sem imagem) não vai",
            DiscordUpload.Stripped(Jpeg()[..^2]) == null && DiscordUpload.Stripped(B(0xFF, 0xD8, Seg(0xE0, "JFIF\0\x01\x01"), Seg(0xDB, "quant"), 0xFF, 0xD9)) == null, "");

        // GIF: o XMP vai num bloco de aplicação (0x21 0xFF); o NETSCAPE2.0 é a animação e fica
        byte[] gif(params object[] blocks) => B("GIF89a", 1, 0, 1, 0, 0x00, 0, 0, B(blocks),
            0x21, 0xF9, 4, 0, 0, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x00, 2, 2, 0x44, 0x01, 0, 0x3B);
        var loop = B(0x21, 0xFF, 11, "NETSCAPE2.0", 3, 1, 0, 0, 0);
        var xmp = B(0x21, 0xFF, 11, "XMP DataXMP", 28, "<x:xmpmeta>GPS 38.7 -9.1</x>", 0);
        var icc = B(0x21, 0xFF, 11, "ICCRGBG1012", 4, "prof", 0);
        var g = DiscordUpload.Stripped(gif(loop, xmp, icc))!;
        check("Discord só para fora: o GIF perde o XMP e os outros blocos de aplicação, a animação (NETSCAPE2.0) fica",
            g != null && !Has(g, "xmpmeta") && !Has(g, "GPS") && !Has(g, "XMP Data") && !Has(g, "ICCRGBG") && Has(g, "NETSCAPE2.0") && g.SequenceEqual(gif(loop)), "");

        // WebP: o que vem depois do tamanho que o RIFF diz não é da imagem
        var body = B("WEBP", B("VP8L", Le32(6), "pixels"));
        var webp = B("RIFF", Le32(body.Length), body);
        var w = DiscordUpload.Stripped(B(webp, B("EXTR", Le32(12), "GPS 38.7-9.1")))!;
        check("Discord só para fora: o WebP acaba onde o RIFF diz, o que vem depois não vai",
            w != null && w.SequenceEqual(webp) && !Has(w, "GPS"), "");
        SoOQueDesenha(check);
    }

    static byte[] Be32(int n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];
    static byte[] PngChunk(string type, string data) => B(Be32(data.Length), type, data, Be32(0));
    static byte[] Riff(params object[] chunks) { var body = B("WEBP", B(chunks)); return B("RIFF", Le32(body.Length), body); }
    static byte[] WebpChunk(string type, params object[] data) { var d = B(data); return B(type, Le32(d.Length), d, (d.Length & 1) != 0 ? new byte[1] : []); }

    /// <summary>O PNG e o WebP ficam só com o que desenha a imagem: o resto sai, conhecido ou não.</summary>
    static void SoOQueDesenha(Action<string, bool, string> check)
    {
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        var fica = new[] { "IHDR", "PLTE", "tRNS", "gAMA", "cHRM", "sRGB", "acTL", "fcTL", "IDAT", "fdAT", "IEND" };
        var limpo = B(sig, PngChunk("IHDR", "0123456789abc"), PngChunk("PLTE", "pal"), PngChunk("tRNS", "tr"), PngChunk("gAMA", "gama"), PngChunk("cHRM", "chrm"),
            PngChunk("sRGB", "s"), PngChunk("acTL", "anim-ctl"), PngChunk("fcTL", "frame-ctl"), PngChunk("IDAT", "pixels"), PngChunk("fdAT", "frame"), PngChunk("IEND", ""));
        var sujo = B(sig, PngChunk("IHDR", "0123456789abc"), PngChunk("eXIf", "MM*GPS 38.7"), PngChunk("iTXt", "XML:com.adobe.xmp\0GPS 38.7"), PngChunk("PLTE", "pal"),
            PngChunk("tRNS", "tr"), PngChunk("gAMA", "gama"), PngChunk("cHRM", "chrm"), PngChunk("sRGB", "s"), PngChunk("iCCP", "profile-of-a-camera"),
            PngChunk("tEXt", "Author\0someone"), PngChunk("zTXt", "zipped-words"), PngChunk("tIME", "2026"), PngChunk("acTL", "anim-ctl"), PngChunk("fcTL", "frame-ctl"),
            PngChunk("IDAT", "pixels"), PngChunk("fdAT", "frame"), PngChunk("prVt", "a-program's-own GPS"), PngChunk("caBX", "made-with"), PngChunk("IEND", ""), "after-the-end");
        var p = DiscordUpload.Stripped(sujo)!;
        check("Discord só para fora: o PNG fica só com o que desenha a imagem (eXIf, iTXt, tEXt, zTXt, tIME, o perfil de cor e chunks próprios saem)",
            p != null && p.SequenceEqual(limpo) && fica.All(c => Has(p, c)) && !Has(p, "GPS") && !Has(p, "someone") && !Has(p, "prVt") && !Has(p, "after-the-end"),
            p == null ? "null" : p.Length + " / " + limpo.Length);

        var vp8x = WebpChunk("VP8X", 0x3E, 0, 0, 0, 1, 0, 0, 1, 0, 0);   // ICC, alpha, EXIF, XMP and animation
        var w = DiscordUpload.Stripped(Riff(vp8x, WebpChunk("ICCP", "camera-profile"), WebpChunk("ANIM", "abcdef"),
            WebpChunk("ANMF", "0123456789abcdef", WebpChunk("ALPH", "alpha"), WebpChunk("JUNK", "GPS in a frame"), WebpChunk("VP8 ", "frame-one")),
            WebpChunk("EXIF", "GPS 38.7"), WebpChunk("XMP ", "<x>GPS</x>"), WebpChunk("MKRN", "maker note GPS"), WebpChunk("ALPH", "top-alpha"), WebpChunk("VP8L", "pixels")))!;
        var esperado = Riff(WebpChunk("VP8X", 0x12, 0, 0, 0, 1, 0, 0, 1, 0, 0), WebpChunk("ANIM", "abcdef"),
            WebpChunk("ANMF", "0123456789abcdef", WebpChunk("ALPH", "alpha"), WebpChunk("VP8 ", "frame-one")), WebpChunk("ALPH", "top-alpha"), WebpChunk("VP8L", "pixels"));
        check("Discord só para fora: o WebP fica só com VP8, VP8L, VP8X, ALPH, ANIM e ANMF (o perfil de cor e chunks desconhecidos saem, também dentro de um frame; as marcas e os tamanhos acertam)",
            w != null && w.SequenceEqual(esperado) && !Has(w, "GPS") && !Has(w, "ICCP") && !Has(w, "MKRN") && !Has(w, "JUNK") && (w[20] & 0x2C) == 0 && (w[20] & 0x12) == 0x12
            && BitConverter.ToInt32(w, 4) == w.Length - 8, w == null ? "null" : w.Length + " / " + esperado.Length);
        check("Discord só para fora: um WebP só com chunks que não desenham nada, ou com um frame cortado, não vai",
            DiscordUpload.Stripped(Riff(WebpChunk("EXIF", "GPS 38.7"), WebpChunk("MKRN", "x"))) == null
            && DiscordUpload.Stripped(Riff(WebpChunk("ANMF", "short"))) == null, "");
    }

    static void Enderecos(Action<string, bool, string> check)
    {
        var fora = new[] { "192.0.2.7", "198.51.100.20", "203.0.113.9", "1.1.1.1", "8.8.8.8", "172.15.0.1", "172.32.0.1", "100.63.0.1", "100.128.0.1",
            "2001:db8::1", "2606:4700::1111", "::ffff:203.0.113.9", "64:ff9b::cb00:7109", "2002:cb00:7109::1" };
        var dentro = new[] { "127.0.0.1", "127.255.255.254", "0.0.0.0", "0.1.2.3", "10.0.0.1", "10.255.255.255", "172.16.0.1", "172.31.255.255", "192.168.1.1",
            "169.254.169.254", "100.64.0.1", "100.127.255.255", "198.18.0.1", "198.19.255.255", "224.0.0.1", "239.255.255.250", "240.0.0.1", "255.255.255.255",
            "::", "::1", "::127.0.0.1", "fc00::1", "fd12:3456::1", "fe80::1", "febf::1", "fec0::1", "ff02::1",
            "::ffff:127.0.0.1", "::ffff:192.168.1.1", "::ffff:10.0.0.1", "::ffff:169.254.169.254", "64:ff9b::7f00:1", "64:ff9b::c0a8:101", "2002:7f00:1::1", "2002:c0a8:101::1" };
        var mausFora = fora.Where(a => !PublicHosts.IsPublic(IPAddress.Parse(a))).ToArray();
        var mausDentro = dentro.Where(a => PublicHosts.IsPublic(IPAddress.Parse(a))).ToArray();
        check("Discord só para fora: endereços da internet contam como de fora (também dentro de um IPv6)", mausFora.Length == 0, string.Join(" ", mausFora));
        check("Discord só para fora: este PC, redes privadas, link-local, a gama das operadoras, multicast e reservados nunca contam (também dentro de um IPv6)",
            mausDentro.Length == 0 && !PublicHosts.IsPublic(null), string.Join(" ", mausDentro));
    }

    static Task<IPAddress[]> Dns(string host, IPAddress[] answer, List<string> asked)
    {
        asked.Add(host);
        return Task.FromResult(answer);
    }

    static async Task<bool> Recusa(Func<Task> f)
    {
        try { await f(); return false; }
        catch (HttpRequestException) { return true; }
    }

    static async Task Ligacao(Action<string, bool, string> check)
    {
        IPAddress[] Ips(params string[] a) => a.Select(IPAddress.Parse).ToArray();
        var asked = new List<string>();

        var boa = await PublicHosts.Resolve("cdn.example.org", (h, _) => Dns(h, Ips("203.0.113.9", "2001:db8::1"), asked));
        check("Discord só para fora: um nome que leva à internet dá os endereços a que a app se liga", boa.Length == 2 && asked.SequenceEqual(["cdn.example.org"]), "");
        foreach (var (nome, ips) in new[] { ("127.0.0.1.nip.io", Ips("127.0.0.1")), ("192-168-1-1.nip.io", Ips("192.168.1.1")), ("router.example.org", Ips("10.0.0.1")),
            ("meta.example.org", Ips("169.254.169.254")), ("v6.example.org", Ips("::1")), ("mapped.example.org", Ips("::ffff:127.0.0.1")),
            ("mixed.example.org", Ips("203.0.113.9", "127.0.0.1")), ("none.example.org", Ips()) })
            check("Discord só para fora: " + nome + " (" + string.Join(", ", ips.Select(i => i.ToString())) + ") é recusado",
                await Recusa(() => PublicHosts.Resolve(nome, (h, _) => Dns(h, ips, asked))), "");
        check("Discord só para fora: um IP escrito no lugar do nome é visto sem perguntar a ninguém",
            await Recusa(() => PublicHosts.Resolve("127.0.0.1", (_, _) => throw new InvalidOperationException("asked"))), "");

        // O caminho do cliente: um servidor deste PC; o cliente só lá chega se o endereço contar como permitido
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var ligacoes = 0;
        using var fim = new CancellationTokenSource();
        var servidor = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var c = await listener.AcceptTcpClientAsync(fim.Token);
                    Interlocked.Increment(ref ligacoes);
                    var s = c.GetStream();
                    var buf = new byte[2048];
                    _ = await s.ReadAsync(buf, fim.Token);
                    await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"), fim.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException or ObjectDisposedException) { }
        });
        try
        {
            // Como a app o usa: o nome resolve para este PC e o pedido nunca chega ao servidor
            foreach (var url in new[] { $"http://127.0.0.1.nip.io:{port}/a.png", $"http://127.0.0.1:{port}/a.png", $"http://localhost:{port}/a.png" })
            {
                asked.Clear();
                using var http = new HttpClient(PublicHosts.Handler((h, _) => Dns(h, Ips("127.0.0.1"), asked))) { Timeout = TimeSpan.FromSeconds(5) };
                var recusou = await Recusa(() => http.GetAsync(url));
                check("Discord só para fora: o cliente da imagem própria não se liga a " + new Uri(url).Host + " (este PC)", recusou && ligacoes == 0, ligacoes.ToString());
            }

            // Liga-se ao endereço que viu: o nome é resolvido uma vez, pela app, e a ligação vai para essa resposta (nada de segunda pergunta)
            asked.Clear();
            using (var http = new HttpClient(PublicHosts.Handler((h, _) => Dns(h, Ips("127.0.0.1"), asked), _ => true)) { Timeout = TimeSpan.FromSeconds(5) })
            {
                var body = await http.GetStringAsync($"http://pictures.example.org:{port}/a.png");
                check("Discord só para fora: o cliente liga-se ao endereço que verificou, resolvido uma só vez",
                    body == "ok" && ligacoes == 1 && asked.SequenceEqual(["pictures.example.org"]), ligacoes + " " + string.Join(" ", asked));
            }

            using (var http = new HttpClient(PublicHosts.Handler((h, _) => Dns(h, Ips("127.0.0.1"), asked))) { Timeout = TimeSpan.FromSeconds(5) })
            {
                var antes = ligacoes;
                var bytes = await DiscordOwnImages.Get("https://127.0.0.1.nip.io/a.png", http);
                check("Discord só para fora: a imagem própria de um nome que leva a este PC não vem, e nada é pedido", bytes == null && ligacoes == antes, "");
            }
        }
        finally
        {
            fim.Cancel();
            listener.Stop();
            await servidor;
        }

        using var h0 = PublicHosts.Handler();
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "DiscordLook.cs"));
        var own = src[src.IndexOf("public static class DiscordOwnImages", StringComparison.Ordinal)..src.IndexOf("public static class DiscordSiteImages", StringComparison.Ordinal)];
        check("Discord só para fora: o cliente da imagem própria é esse (sem redirecionamentos sozinho, sem proxy)",
            !h0.AllowAutoRedirect && !h0.UseProxy && h0.ConnectCallback != null && own.Contains("new HttpClient(PublicHosts.Handler())") && !own.Contains("new HttpClientHandler"), "");
    }

    static void JoinEConsole(Action<string, bool, string> check)
    {
        const string T = "12/06 21:10:05 ";
        const string srv = "203.0.113.5:28018", outro = "198.51.100.7:27015";
        var t = new DateTime(2026, 12, 6, 21, 0, 0, DateTimeKind.Utc);
        string Liga(string a) => T + $"[Client] CL:  Connected to '{a}'";
        // Sem Game State Integration (gsiHeard = false, sem mapa): o join da app é tudo o que há
        var j = new AppJoin();
        j.Joined(srv, t);
        j.ConsoleSaid(T + "[Client] Map: \"de_mirage\"");
        j.ConsoleSaid($"[ALL] Bob: Connected to '{outro}'");
        j.ConsoleSaid(Liga(srv));
        check("Discord só para fora: o console a dizer o servidor que a app abriu (ou outra linha qualquer) mantém o join",
            j.Server(null, false, t.AddMinutes(1)) == srv, "");
        j.ConsoleSaid(Liga("loopback"));
        var where = DiscordText.WhereNow(false, null, j.Server(null, false, t.AddMinutes(30)), null);
        check("Discord só para fora: de volta ao menu (loopback), sem Game State Integration, o join da app esquece-se e o Discord diz menu",
            j.Server(null, false, t.AddMinutes(30)) == null && where == (PlayWhere.Menu, null), where.ToString());
        j.Joined(srv, t);
        j.ConsoleSaid(Liga(outro));
        check("Discord só para fora: o console a dizer outro servidor esquece o join da app", j.Server(null, false, t.AddMinutes(1)) == null, "");
        j.Joined(srv, t);
        j.ConsoleSaid(Liga("=[A:1:4005189648:51168]"));
        check("Discord só para fora: o console a dizer um servidor da Valve esquece o join da app", j.Server(null, false, t.AddMinutes(1)) == null, "");
        var kick = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Kick.cs"));
        check("Discord só para fora: cada linha do console passa pelo join da app", kick.Contains("_appJoin.ConsoleSaid(line);"), "");
    }

    static void PaginaEAviso(Action<string, bool, string> check)
    {
        string Src(params string[] p) => File.ReadAllText(Path.Combine([SecurityTests.Repo(), "src", .. p]));
        var page = Src("Views", "MainWindow.Discord.cs");
        var semDiscord = Parts.All with { Discord = false };
        check("Discord só para fora: a página só pergunta ao site com Show CS2 on Discord ligado (e nunca na demo)",
            MainWindow.DiscordAsksSite(false, true, Parts.All) && !MainWindow.DiscordAsksSite(false, false, Parts.All)
            && !MainWindow.DiscordAsksSite(true, true, Parts.All) && !MainWindow.DiscordAsksSite(false, true, semDiscord)
            && page.Contains("var asks = DiscordAsksSite(_demo, _s.DiscordPresence, _s.Parts);") && page.Contains("if (asks) DiscordSiteImages.Check(")
            && !page.Contains("if (!_demo) DiscordSiteImages.Check("), "");
        var gsi = Src("Views", "MainWindow.GameState.cs");
        var stop = gsi[gsi.IndexOf("void StopGameState(bool removeCfg)", StringComparison.Ordinal)..gsi.IndexOf("void OnGameStatePost(", StringComparison.Ordinal)];
        check("Discord só para fora: desligar a leitura do CS2 tira o aviso de reiniciar o CS2",
            stop.Contains("_gsiNeedsRestart = false;") && stop.IndexOf("_gsiNeedsRestart = false;", StringComparison.Ordinal) < stop.IndexOf("if (!removeCfg) return;", StringComparison.Ordinal)
            && MainWindow.DiscordStateNote(false, false) == null && MainWindow.DiscordStateNote(true, false) != null, "");
    }
}
