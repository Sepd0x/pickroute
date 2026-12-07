using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using SRT;
using SRT.Core;

// A imagem do PC para o Discord (src/Core/DiscordUpload.cs): só PNG, JPEG, GIF ou WebP até 8 MB, sem o que a imagem leva além dela
// (EXIF com o sítio da foto, comentários, XMP), com um nome neutro, para o catbox.moe só depois de Upload. Nunca envia de verdade:
// o catbox destes testes é falso.
static class DiscordFicheiroTests
{
    public static void Run(Action<string, bool, string> check)
    {
        Tipos(check);
        Links(check);
        Limpeza(check);
        Envio(check).GetAwaiter().GetResult();
        Pagina(check);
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

    static byte[] Be32(int n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];
    static byte[] Le32(int n) => [(byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24)];
    static bool Has(byte[] b, string s) => Encoding.ASCII.GetString(b).Contains(s, StringComparison.Ordinal);

    static readonly byte[] PngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    static byte[] Chunk(string type, string data) => B(Be32(data.Length), type, data, Be32(0));
    static byte[] Png() => B(PngSig, Chunk("IHDR", "0123456789abc"), Chunk("tEXt", "Comment\0GPS 38.7 -9.1"), Chunk("IDAT", "pixels"), Chunk("eXIf", "MM*GPS"), Chunk("IEND", ""));

    static byte[] Jpeg()
    {
        byte[] Seg(int m, string data) => B(0xFF, m, (data.Length + 2) >> 8, (data.Length + 2) & 0xFF, data);
        return B(0xFF, 0xD8, Seg(0xE0, "JFIF\0\x01\x01"), Seg(0xE1, "Exif\0\0GPS 38.7 -9.1"), Seg(0xFE, "made by someone"), Seg(0xDB, "quant"),
            0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, "scandata", 0xFF, 0xD9);
    }

    static byte[] Webp()
    {
        var vp8x = B("VP8X", Le32(10), 0x0C, 0, 0, 0, 1, 0, 0, 1, 0, 0);
        var img = B("VP8L", Le32(6), "pixels");
        var exif = B("EXIF", Le32(7), "GPS 387", 0);   // odd size: one padding byte
        var body = B("WEBP", vp8x, img, exif);
        return B("RIFF", Le32(body.Length), body);
    }

    static byte[] Gif() => B("GIF89a", 1, 0, 1, 0, 0x00, 0, 0,   // 1x1, no global table
        0x21, 0xFE, 6, "secret", 0,                                // comment
        0x21, 0xF9, 4, 0, 0, 0, 0, 0,                              // graphic control
        0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x00, 2, 2, 0x44, 0x01, 0,   // image
        0x3B);

    static void Tipos(Action<string, bool, string> check)
    {
        check("Discord ficheiro: o tipo vem dos primeiros bytes (PNG, JPEG, GIF, WebP), nunca do nome",
            DiscordUpload.KindOf(Png()) == "png" && DiscordUpload.KindOf(Jpeg()) == "jpg" && DiscordUpload.KindOf(Gif()) == "gif" && DiscordUpload.KindOf(Webp()) == "webp"
            && DiscordUpload.KindOf(Encoding.ASCII.GetBytes("<html>not a picture</html>")) == null && DiscordUpload.KindOf([1, 2]) == null, "");
        check("Discord ficheiro: vazio, maior que 8 MB ou outro tipo não vai, e diz porquê",
            DiscordUpload.Problem([]) != null && DiscordUpload.Problem(new byte[DiscordUpload.MaxBytes + 1]) != null
            && DiscordUpload.Problem(Encoding.ASCII.GetBytes("MZ executable here")) != null && DiscordUpload.Problem(Png()) == null, "");
    }

    static void Links(Action<string, bool, string> check)
    {
        check("Discord ficheiro: só se aceita a resposta do catbox que é um link de ficheiro dele",
            DiscordUpload.LinkFrom("https://files.catbox.moe/ab12cd.png\n") == "https://files.catbox.moe/ab12cd.png"
            && DiscordUpload.LinkFrom("https://files.catbox.moe/ab12cd.jpeg") != null, "");
        var maus = new[] { "http://files.catbox.moe/ab12cd.png", "https://files.catbox.moe.example.com/ab12cd.png", "https://files.catbox.moe/ab12cd.exe",
            "https://files.catbox.moe/../x.png", "https://files.catbox.moe/ab12cd.png?x=1", "<html>error</html>", "", null! };
        check("Discord ficheiro: um erro, outro site, http ou outro tipo nunca vira o link", maus.All(m => DiscordUpload.LinkFrom(m) == null), "");
    }

    static void Limpeza(Action<string, bool, string> check)
    {
        var j = DiscordUpload.Stripped(Jpeg())!;
        check("Discord ficheiro: o JPEG perde o EXIF (o sítio da foto) e os comentários, a imagem fica",
            j != null && !Has(j, "Exif") && !Has(j, "GPS") && !Has(j, "someone") && Has(j, "JFIF") && Has(j, "quant") && Has(j, "scandata") && DiscordUpload.KindOf(j) == "jpg", "");
        // O APP0 JFIF com miniatura (uma cópia pequena da foto antes de recortada) e um APP0 JFXX só com miniatura: o JFIF fica sem ela
        {
            byte[] Seg(int m, byte[] data) => B(0xFF, m, (data.Length + 2) >> 8, (data.Length + 2) & 0xFF, data);
            var thumb = B("THUMBTHUMBTHUMB");   // 2 x ... = 5 pixels RGB
            var jfif = Seg(0xE0, B("JFIF\0", 1, 2, 1, 0, 72, 0, 72, 5, 1, thumb));
            var jfxx = Seg(0xE0, B("JFXX\0", 0x13, 1, 1, "XTHUMB"));
            var withThumb = B(0xFF, 0xD8, jfif, jfxx, Seg(0xDB, B("quant")), 0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, "scandata", 0xFF, 0xD9);
            var t = DiscordUpload.Stripped(withThumb)!;
            var app0 = t == null ? Array.Empty<byte>() : t[2..20];
            check("Discord ficheiro: o JPEG perde a miniatura do JFIF e do JFXX (a foto antes de recortada), o cabeçalho JFIF fica sem ela",
                t != null && !Has(t, "THUMB") && !Has(t, "JFXX") && app0.SequenceEqual(B(0xFF, 0xE0, 0, 16, "JFIF\0", 1, 2, 1, 0, 72, 0, 72, 0, 0))
                && Has(t, "quant") && Has(t, "scandata") && t.Length == withThumb.Length - thumb.Length - jfxx.Length, t == null ? "null" : Convert.ToHexString(t));
        }
        var p = DiscordUpload.Stripped(Png())!;
        check("Discord ficheiro: o PNG perde os textos e o EXIF, a imagem fica", p != null && !Has(p, "GPS") && !Has(p, "tEXt") && Has(p, "IHDR") && Has(p, "IDAT") && Has(p, "IEND"), "");
        var w = DiscordUpload.Stripped(Webp())!;
        check("Discord ficheiro: o WebP perde o EXIF, a marca dele no VP8X e o tamanho certo do RIFF",
            w != null && !Has(w, "EXIF") && !Has(w, "GPS") && Has(w, "VP8L") && (w[20] & 0x0C) == 0 && BitConverter.ToInt32(w, 4) == w.Length - 8, "");
        var g = DiscordUpload.Stripped(Gif())!;
        check("Discord ficheiro: o GIF perde os comentários, o resto fica", g != null && !Has(g, "secret") && g[^1] == 0x3B && g.Length == Gif().Length - 10, "");
        check("Discord ficheiro: um ficheiro cortado não vai (nunca se envia o que não se leu)",
            DiscordUpload.Stripped(Jpeg()[..20]) == null && DiscordUpload.Stripped(Png()[..30]) == null && DiscordUpload.Stripped(Gif()[..20]) == null, "");
    }

    sealed class FakeCatbox(HttpStatusCode code, string answer, bool fail = false) : HttpMessageHandler
    {
        public int Calls;
        public string Body = "";
        public Uri To;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            To = r.RequestUri;
            Body = r.Content == null ? "" : Encoding.Latin1.GetString(await r.Content.ReadAsByteArrayAsync(ct));
            if (fail) throw new HttpRequestException("no route");
            return new HttpResponseMessage(code) { Content = new StringContent(answer) };
        }
    }

    static async Task Envio(Action<string, bool, string> check)
    {
        var ok = new FakeCatbox(HttpStatusCode.OK, "https://files.catbox.moe/ab12cd.png");
        var (link, err) = await DiscordUpload.Send(DiscordUpload.Stripped(Png())!, ok);
        check("Discord ficheiro: o catbox responde com o link e ele vem", link == "https://files.catbox.moe/ab12cd.png" && err == null && ok.To?.ToString() == DiscordUpload.Endpoint, err ?? "");
        check("Discord ficheiro: vai como picture.png com reqtype=fileupload, sem o nome do ficheiro nem o que a imagem levava",
            ok.Body.Contains("fileupload") && ok.Body.Contains("filename=picture.png") && !ok.Body.Contains("GPS"), "");
        var mau = new FakeCatbox(HttpStatusCode.InternalServerError, "oops");
        var lixo = new FakeCatbox(HttpStatusCode.OK, "<html>Something went wrong</html>");
        var caiu = new FakeCatbox(HttpStatusCode.OK, "", fail: true);
        var r1 = await DiscordUpload.Send(Png(), mau);
        var r2 = await DiscordUpload.Send(Png(), lixo);
        var r3 = await DiscordUpload.Send(Png(), caiu);
        check("Discord ficheiro: o catbox a falhar (erro, resposta sem link, sem rede) dá um erro claro e nenhum link",
            r1.Link == null && r1.Error!.Contains("500") && r2.Link == null && r2.Error != null && r3.Link == null && r3.Error!.Contains("catbox.moe"), r1.Error + " | " + r2.Error + " | " + r3.Error);
        var nunca = new FakeCatbox(HttpStatusCode.OK, "https://files.catbox.moe/ab12cd.png");
        var r4 = await DiscordUpload.Send(Encoding.ASCII.GetBytes("MZ this is not a picture"), nunca);
        check("Discord ficheiro: o que não é uma imagem nem chega a sair", r4.Link == null && nunca.Calls == 0, "");
        // Uma resposta que manda para outro sítio não é seguida (a imagem iria outra vez para lá), e uma resposta enorme não é lida inteira
        var outro = new FakeCatbox(HttpStatusCode.TemporaryRedirect, "");
        var r5 = await DiscordUpload.Send(Png(), outro);
        check("Discord ficheiro: um redirecionamento do catbox é um erro e a imagem só sai uma vez", r5.Link == null && r5.Error!.Contains("307") && outro.Calls == 1, r5.Error ?? "");
        var grande = new FakeCatbox(HttpStatusCode.OK, new string('a', DiscordUpload.MaxAnswerBytes * 4));
        var r6 = await DiscordUpload.Send(Png(), grande);
        check("Discord ficheiro: uma resposta maior do que o teto é um erro, sem link", r6.Link == null && r6.Error != null && DiscordUpload.MaxAnswerBytes <= 4096, r6.Error ?? "");
        var envio = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "DiscordUpload.cs"));
        check("Discord ficheiro: o envio a sério não segue redirecionamentos e tem teto na resposta",
            envio.Contains("handler == null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true)")
            && envio.Contains("http.MaxResponseContentBufferSize = MaxAnswerBytes;"), "");
    }

    static void Pagina(Action<string, bool, string> check)
    {
        var page = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Discord.cs"));
        var xaml = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        var click = page[page.IndexOf("async void DcFile_Click", StringComparison.Ordinal)..];
        click = click[..click.IndexOf("\n    }", StringComparison.Ordinal)];
        int At(string s) => click.IndexOf(s, StringComparison.Ordinal);
        check("Discord ficheiro: nada sai sem o clique em Upload, e nada no demo",
            At("await Ask(Loc.T(\"Upload this picture?\")") > 0 && At("if (_demo)") > At("await Ask(") && At("DiscordUpload.Send(clean)") > At("if (_demo)")
            && At("DiscordUpload.Stripped(bytes)") < At("DiscordUpload.Send(") && click.Contains("anyone with its link can see it", StringComparison.OrdinalIgnoreCase), "");
        check("Discord ficheiro: um Upload image… ao lado de cada link de imagem própria",
            xaml.Contains("x:Name=\"DcLargeFile\"") && xaml.Contains("x:Name=\"DcSmallFile\"") && xaml.Contains("Click=\"DcFile_Click\"")
            && page.Contains("DcLargeUrl.Visibility = DcLargeFile.Visibility =") && page.Contains("DcSmallUrl.Visibility = DcSmallFile.Visibility ="), "");
        check("Discord ficheiro: o What the app contacts diz que o catbox.moe existe, para quê e quando",
            Contacts.All.Any(c => c.Hosts.Contains("catbox.moe") && c.What.Contains("only after you press Upload")), "");
    }
}
