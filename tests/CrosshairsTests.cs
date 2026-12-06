using System.IO;
using SRT;
using SRT.Core;

// Códigos de partilha da mira do CS2 (src/Core/Steam/CrosshairCodes.cs), a biblioteca (CrosshairLibrary.cs) e pôr uma mira em
// contas (Cs2ConfigStore.ApplyCrosshair). Os códigos são os da suite do csgo-sharecode 7.0.0 (MIT): os "cs2-v1" foram gerados pelo
// próprio CS2 da atualização de 30 set. 2026, menos os dois marcados como feitos à mão. Pastas temporárias com um userdata inventado.
static class CrosshairsTests
{
    const string A = "76561198000000011", B = "76561198000000012", N = "76561198000000013";

    static ShareCrosshair V1(double gap, double outline, int r, int g, int b, int a, int split, double fixedGap, int color, double inner, bool outlineOn,
        double outer, double ratio, double thick, bool dot, bool alphaOn, bool t, int style, double length, bool deployed, bool recoil) => new()
    {
        Format = XhFormat.LegacyV1, Gap = gap, Outline = outline, Red = r, Green = g, Blue = b, Alpha = a, SplitDistance = split, FixedGap = fixedGap,
        Color = color, InnerSplitAlpha = inner, OutlineMode = outlineOn ? 1 : 0, OuterSplitAlpha = outer, SplitSizeRatio = ratio, Thickness = thick,
        CenterDot = dot, AlphaEnabled = alphaOn, TStyle = t, Style = style, Length = length, DeployedWeaponGap = deployed, FollowRecoil = recoil,
    };

    static ShareCrosshair Px(XhFormat f, int style, bool recoil, int outline, bool dot, bool t, int r, int g, int b, int a, int gap, int len, int thick,
        int spread, int split, double inner, double outer, double ratio, int height) => new()
    {
        Format = f, Style = style, FollowRecoil = recoil, OutlineMode = outline, CenterDot = dot, TStyle = t, Red = r, Green = g, Blue = b, Alpha = a,
        Gap = gap, Length = len, Thickness = thick, DynamicSpreadLimit = spread, SplitDistance = split, InnerSplitAlpha = inner, OuterSplitAlpha = outer,
        SplitSizeRatio = ratio, ScreenHeight = height,
    };

    static ShareCrosshair Cs(int style, bool recoil, bool dot, bool t, int outline, int r, int g, int b, int a, int or, int og, int ob, int oa,
        int gap, int len, int thick, int spread, int split, double inner, double outer, double ratio, int height, double scope, bool scopeColor) => new()
    {
        Format = XhFormat.Cs2V1, Style = style, FollowRecoil = recoil, CenterDot = dot, TStyle = t, OutlineMode = outline, Red = r, Green = g, Blue = b, Alpha = a,
        OutlineRed = or, OutlineGreen = og, OutlineBlue = ob, OutlineAlpha = oa, Gap = gap, Length = len, Thickness = thick, DynamicSpreadLimit = spread,
        SplitDistance = split, InnerSplitAlpha = inner, OuterSplitAlpha = outer, SplitSizeRatio = ratio, ScreenHeight = height, ScopeDotScale = scope, ScopeDotUseCrosshairColor = scopeColor,
    };

    const XhFormat L3 = XhFormat.LegacyV3, L4 = XhFormat.LegacyV4;

    static readonly (string Code, ShareCrosshair X)[] Samples =
    {
        ("CSGO-Cn37R-YE7vo-pLCAL-aURmZ-z6zkG", V1(-1.3, 2, 175, 81, 213, 137, 6, 3, 5, 0.6, true, 0.4, 0.5, 1.2, true, true, true, 2, 4.6, true, false)),
        ("CSGO-LibdP-VCVEd-ESayK-rSivi-2UBtG", V1(1, 1, 50, 250, 50, 200, 7, 3, 1, 1, false, 0.5, 0.3, 0.5, false, false, false, 3, 5, false, false)),
        ("CSGO-9JzcN-4dZtA-DdXis-8qz5T-rCnkP", V1(1, 1, 50, 250, 50, 200, 7, 4.3, 5, 1, false, 0.5, 0.3, 0.5, true, true, false, 1, 5, true, false)),
        ("CSGO-fCUBz-CBHss-a74RP-SEdO8-mvZpG", V1(1, 1, 50, 250, 50, 200, 7, 4.3, 5, 1, false, 0.5, 0.3, 0.5, true, true, false, 2, 5, true, true)),
        ("CSGO-WsnnD-eHaMw-QNDf9-oxuDh-ydOUD", V1(-2.2, 1, 50, 250, 50, 200, 3, 3, 1, 0, true, 1, 1, 0.6, false, true, false, 2, 10, true, true)),
        ("CSGO-ZrEjo-yASEP-OAdce-Sf44w-rhK5O", V1(-1.2, 1, 232, 88, 227, 136, 7, 3, 5, 0.5, false, 0.6, 0.5, 1.5, true, false, true, 2, 7.2, false, true)),
        ("CSGO-MnUCC-89iG7-2cVar-wy7Yn-amCpF", Px(L3, 6, false, 1, true, false, 252, 15, 192, 255, 4, 8, 3, 255, 7, 1, 0.45, 0.3, 1080)),
        ("CSGO-tsJdC-2PFX6-fw8qD-6GDaX-rYCUM", Px(L3, 4, false, 0, true, false, 0, 40, 255, 255, 0, 0, 3, 181, 4, 1, 0.3, 0, 768)),
        ("CSGO-vcmKL-TWb8f-ddSDD-qM2Xx-T66VH", Px(L3, 4, true, 1, true, false, 172, 14, 61, 255, 0, 4, 5, 255, 3, 0, 1, 1, 1080)),
        ("CSGO-cA4U9-hiJwT-Wo9NA-YmTS8-WfH4C", Px(L3, 6, false, 1, false, false, 0, 255, 14, 255, 2, 2, 2, 227, 6, 1, 0.4, 0.3, 960)),
        ("CSGO-p4NqQ-mV2es-p2UF3-Q9HWe-fVmoE", Px(L3, 3, false, 1, false, false, 0, 255, 0, 255, 4, 8, 1, 255, 7, 1, 0.45, 0.3, 1080)),
        ("CSGO-hLbCn-69VT6-Bok83-9MOqW-SWzwQ", Px(L3, 4, false, 0, false, false, 50, 250, 50, 255, 4, 8, 2, 255, 7, 1, 0.4, 0.3, 1080)),
        ("CSGO-G8oAC-RyvWc-Hi3CZ-voSwn-QJbfE", Px(L4, 8, false, 1, true, false, 124, 57, 57, 255, 25, 7, 20, 181, 3, 1, 0.35, 0, 768)),
        ("CSGO-sP6xU-TSyN9-sZcO5-2D48M-UppkP", Px(L4, 2, true, 0, true, false, 255, 0, 0, 255, 0, 5, 1, 255, 3, 1, 0.3, 0, 768)),
        // Gerados pelo CS2 de 30 set. 2026: o mesmo, com a mira na cor do ponto da mira telescópica, e com o ponto a 0.55
        ("CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe", Cs(2, false, true, false, 0, 255, 0, 0, 255, 0, 0, 0, 255, 0, 5, 1, 181, 3, 1, 0.35, 0, 768, 1, false)),
        ("CSoYQNXCQtL5b44fPZKwPPZZCUpsywopyvJW3koh75uFih", Cs(2, false, true, false, 0, 255, 0, 0, 255, 0, 0, 0, 255, 0, 5, 1, 181, 3, 1, 0.35, 0, 768, 1, true)),
        ("CSHt3ObzKS3ikGJLRBVrKjPUrhOCikyke53na8cJFtNZKa", Cs(2, false, true, false, 0, 255, 0, 0, 255, 0, 0, 0, 255, 0, 5, 1, 181, 3, 1, 0.35, 0, 768, 0.55, true)),
        // Feito à mão: os campos que os de cima não mexem
        ("CSAB6Oby2JUDOrBRy4jRcsR6JOQdhbszKF9GuKQGhKVwAc", Cs(9, true, false, true, 2, 10, 20, 30, 200, 40, 50, 60, 128, -7, 255, 12, 64, 127, 0.29, 0.97, 0.63, 1440, 2, true)),
    };

    static string Convars(params (string K, string V)[] kv) =>
        Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n" + string.Concat(kv.Select(x => $"\t\t\"{x.K}\"\t\t\"{x.V}\"\n")) + "\t}\n}\n");

    static void Put(string ud, string id, string rel, string text)
    {
        var p = Path.Combine(ud, Cs2Config.Id32(id), "730", rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static string Get(string ud, string id, string rel)
    {
        var p = Path.Combine(ud, Cs2Config.Id32(id), "730", rel);
        return File.Exists(p) ? File.ReadAllText(p) : null;
    }

    public static void Run(Action<string, bool, string> check)
    {
        Codes(check);
        Comandos(check);
        Contas(check);
        Marcadas(check);
        Biblioteca(check);
    }

    static void Codes(Action<string, bool, string> check)
    {
        // Ida e volta em todos os formatos: o código dá a mira certa, e a mira dá o mesmo código
        var bad = Samples.Where(s => !CrosshairCode.TryDecode(s.Code, out var x) || x != s.X).Select(s => s.Code).ToList();
        check("Miras: os códigos conhecidos dão a mira certa", bad.Count == 0, string.Join(" ", bad));
        var badEnc = Samples.Where(s => CrosshairCode.Encode(s.X) != s.Code).Select(s => s.Code + " -> " + CrosshairCode.Encode(s.X)).ToList();
        check("Miras: a mira dá o mesmo código", badEnc.Count == 0, string.Join(" | ", badEnc));
        check("Miras: formato de cada código", CrosshairCode.Decode(Samples[0].Code).Format == XhFormat.LegacyV1 && CrosshairCode.Decode(Samples[6].Code).Format == XhFormat.LegacyV3
            && CrosshairCode.Decode(Samples[12].Code).Format == XhFormat.LegacyV4 && CrosshairCode.Decode(Samples[14].Code).Format == XhFormat.Cs2V1, "");
        check("Miras: o código novo tem CS e 44 caracteres, sem traços", Samples.Where(s => s.X.Format == XhFormat.Cs2V1).All(s => s.Code.Length == 46 && CrosshairCode.IsCs2(s.Code) && !CrosshairCode.IsLegacy(s.Code)), "");

        // Recusados: formato errado, caracteres fora do dicionário, um código de partida, versão 2 (nunca existiu), soma errada, altura 0
        var invalid = new[]
        {
            "CSGO-12345-12345-12345-12345-1234", "whateverCSGO-12345-12345-12345-12345-12345", "CSGO-12345-12345-12345-12345-12345", "CSGO-11111-22222-33333-44444-55555",
            "CSGO-L9spZ-ihuov-cyhtE-kxbqa-FkBAA", "CSGO-eRqP8-AkrwM-3Wsqh-pKDTh-eAPtQ", "CSuZhVyU8icUwjTjopBSVi6ctEbq5GiOXJBRdC6LNLKaFL",
            "CSkSCHQKunGr2yPsJr2U3RTd8ycMA2pEs9jWnxK5KjMmWL", "CSoQhciXBHZUKAbfexZBeMWFKxkrXL5MLumDLj3JYW4snP", "", null, "CS", "cl_crosshairsize 2",
        };
        var accepted = invalid.Where(c => CrosshairCode.TryDecode(c, out _)).ToList();
        check("Miras: códigos inválidos recusados", accepted.Count == 0, string.Join(" ", accepted));
        // O maior número de 44 caracteres não cabe em 32 bytes: recusado, sem rebentar
        check("Miras: número grande demais recusado", !CrosshairCode.TryDecode("CS" + new string('9', 44), out _), "");

        // Valores fora do intervalo: o mesmo que o CS2 aplica (altura no mínimo 240, folga entre -3840 e 3840)
        var clamped = CrosshairCode.Decode("CS7uw3wMkJBJ4rMDLEaYbyfTJFFPvkLAhOmBFi8zOM6H2d");
        check("Miras: valores fora do intervalo como o CS2", clamped == Cs(9, false, false, false, 2, 1, 2, 3, 4, 5, 6, 7, 8, -3840, 9, 32, 10, 5, 1, 1, 1, 240, 2, false), clamped.ToString());
        check("Miras: folga 32767 fica em 3840", CrosshairCode.Decode("CSDfPcMpj4e9NRxx6SGiVoFCHzYRYGmb34WHpbYHy6E6id").Gap == 3840, "");
        var wide = Samples[14].X with { Gap = -3000 };
        check("Miras: folga fora do slider vai e volta", CrosshairCode.Decode(CrosshairCode.Encode(wide)) == wide, "");

        // Colado com texto à volta, espaços ou numa linha de chat
        check("Miras: código encontrado no meio de texto", CrosshairCode.Find("my crosshair: CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe (new)") == Samples[14].Code
            && CrosshairCode.Find("old one CSGO-hLbCn-69VT6-Bok83-9MOqW-SWzwQ.") == "CSGO-hLbCn-69VT6-Bok83-9MOqW-SWzwQ"
            && CrosshairCode.Find("nada aqui") == null && CrosshairCode.TryDecode("  " + Samples[14].Code + "\r\n", out _), "");

        // Do código antigo para o novo: legacy-v3/v4 exatos (contorno preto, ponto da mira telescópica por defeito)
        var conv = CrosshairCode.Decode(CrosshairCode.ToCurrent("CSGO-G8oAC-RyvWc-Hi3CZ-voSwn-QJbfE"));
        check("Miras: legacy-v4 para o código novo sem perder nada", conv == Samples[12].X with { Format = XhFormat.Cs2V1 } && CrosshairCode.IsCs2(CrosshairCode.ToCurrent(Samples[12].Code)), conv.ToString());
        // legacy-v1 (sem píxeis): desenhado a 1080p como a Configs desenha a mira antiga (tamanho 4.6 = 10 px, espessura 1.2 = 3 px, folga 4 - 1.3)
        var old = CrosshairCode.ToCs2(Samples[0].X);
        check("Miras: legacy-v1 para o código novo, a 1080p", old.Format == XhFormat.Cs2V1 && old.Length == 10 && old.Thickness == 3 && old.Gap == 3 && old.ScreenHeight == 1080
            && old.Red == 175 && old.Alpha == 137 && old.OutlineMode == 1 && old.CenterDot && old.TStyle, old.ToString());
        var preset = CrosshairCode.ToCs2(Samples[1].X);
        check("Miras: legacy-v1 com cor pré-definida e sem alfa", preset.Red == 50 && preset.Green == 250 && preset.Alpha == 255 && preset.Style == 0, preset.ToString());
    }

    static void Comandos(Action<string, bool, string> check)
    {
        // Os comandos de cada mira, e de volta: o código novo sai igual a partir das chaves que escreve
        var x = Samples[17].X;
        var kv = CrosshairCode.ToConvars(x);
        var m = kv.ToDictionary(p => p.Key, p => p.Value);
        check("Miras: comandos do código novo", m["cl_crosshair_gap"] == "-7" && m["cl_crosshair_length"] == "255" && m["cl_crosshairoutline_a"] == "128"
            && m["cl_crosshair_dynamic_splitalpha_innermod"] == "0.29" && m["cl_ironsight_dot_scale"] == "2" && m["cl_ironsight_usecrosshaircolor"] == "1" && m["cl_crosshairstyle"] == "9"
            && kv.Count == 24, string.Join(" ", kv.Select(p => p.Key + "=" + p.Value)));
        var back = Samples.Where(s => s.X.Format == XhFormat.Cs2V1).Where(s => CrosshairCode.Encode(CrosshairCode.FromConvars(CrosshairCode.ToConvars(s.X).ToDictionary(p => p.Key, p => p.Value))) != s.Code).Select(s => s.Code).ToList();
        check("Miras: comandos de volta ao mesmo código", back.Count == 0, string.Join(" ", back));
        var oldKv = CrosshairCode.ToConvars(Samples[0].X).ToDictionary(p => p.Key, p => p.Value);
        check("Miras: comandos do código antigo nas chaves antigas", oldKv["cl_crosshairsize"] == "4.6" && oldKv["cl_crosshairgap"] == "-1.3" && oldKv["cl_fixedcrosshairgap"] == "3"
            && oldKv["cl_crosshairusealpha"] == "1" && !oldKv.ContainsKey("cl_crosshair_length"), "");
        var console = CrosshairCode.ConsoleText(Samples[14].X);
        check("Miras: linhas para a consola", console.Contains("cl_crosshair_length \"5\"") && console.Split('\n').Length == 24, console.Split('\n')[0]);

        // Uma conta com a mira antiga no ficheiro (antes de set. 2026): lida e convertida para o código novo
        var oldFile = Cs2Config.Flatten(Convars(("cl_crosshairsize", "2"), ("cl_crosshairgap", "-3"), ("cl_crosshairthickness", "0.5"), ("cl_crosshairstyle", "4"),
            ("cl_crosshaircolor", "4"), ("cl_crosshairdot", "false"), ("sensitivity", "1.2")), CfgPart.Convars);
        var fromOld = CrosshairCode.FromConvars(oldFile);
        check("Miras: ficheiro antigo dá um código novo", fromOld.Format == XhFormat.Cs2V1 && fromOld.Style == 4 && fromOld.Length == 4 && fromOld.Gap == 1 && fromOld.Thickness == 1
            && fromOld.Red == 50 && fromOld.Blue == 250 && !fromOld.CenterDot, fromOld.ToString());
        check("Miras: ficheiro sem chaves de mira não dá código", CrosshairCode.FromConvars(Cs2Config.Flatten(Convars(("sensitivity", "1")), CfgPart.Convars)) == null, "");

        // Pôr a mira num ficheiro: só as chaves da mira mudam, o resto e a ordem ficam
        var file = Convars(("sensitivity", "1.2"), ("cl_crosshair_gap", "9"), ("viewmodel_fov", "68"), ("cl_crosshairsize", "3"));
        var put = CrosshairCode.Apply(file, Samples[14].X);
        var f = Cs2Config.Flatten(put, CfgPart.Convars);
        check("Miras: aplicar mexe só na mira", f["sensitivity"] == "1.2" && f["viewmodel_fov"] == "68" && f["cl_crosshair_gap"] == "0" && f["cl_crosshair_length"] == "5"
            && f["cl_crosshairsize"] == "3" && put.IndexOf("sensitivity") < put.IndexOf("cl_crosshair_gap") && put.Contains("\r\n"), "");
        check("Miras: aplicar e ler dá o mesmo código", CrosshairCode.FromConvars(f) is ShareCrosshair rf && CrosshairCode.Encode(rf) == Samples[14].Code, "");
        check("Miras: ficheiro que o parser não guarda igual não é mexido", CrosshairCode.Apply("\"config\" { \"convars\" { x } ", Samples[14].X) == null && CrosshairCode.Apply(null, Samples[14].X) == null, "");

        // Pré-visualização: a mesma leitura da página Configs (CrosshairImage desenha este registo)
        var pv = CrosshairCode.Preview(Samples[17].X);
        check("Miras: pré-visualização com píxeis, cor e contorno", pv.Pixels && pv.Size == 255 && pv.Gap == -7 && pv.Thickness == 12 && pv.R == 10 && pv.Alpha == 200
            && pv.OutlineMode == 2 && pv.OutlineR == 40 && pv.OutlineA == 128 && pv.TStyle == true && pv.ScreenHeight == 1440, pv.ToString());
        var pvOld = CrosshairCode.Preview(Samples[0].X);
        check("Miras: pré-visualização de um código antigo mostra o que a conta recebe", pvOld.Pixels && pvOld.Size == 10, pvOld.ToString());
        var shapes = MainWindow.CrosshairShapes(CrosshairCode.Preview(Samples[14].X), 36);
        check("Miras: desenho da pré-visualização (barras e ponto)", shapes.Count == 5 && shapes.All(s => !s.Outline), shapes.Count.ToString());

        // O ponto da mira telescópica faz parte da mira (o CS2 põe-no no código): copiar só a mira leva-o, copiar só o jogo não
        check("Miras: ponto da mira telescópica é da mira", Cs2Config.IsCrosshairKey("cl_ironsight_dot_scale") && Cs2Config.IsCrosshairKey("cl_ironsight_usecrosshaircolor")
            && !Cs2Config.IsCrosshairKey("cl_ironsight_other"), "");
        var merged = Cs2Config.Flatten(Cs2Config.MergeConvars(Convars(("cl_ironsight_dot_scale", "0.5"), ("sensitivity", "2")), Convars(("cl_ironsight_dot_scale", "1"), ("sensitivity", "1")), true, false), CfgPart.Convars);
        check("Miras: copiar a mira leva o ponto da mira telescópica", merged["cl_ironsight_dot_scale"] == "0.5" && merged["sensitivity"] == "1", "");
    }

    static void Contas(Action<string, bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-crosshair-tests-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        try
        {
            var (cL, cC, cR) = Cs2Config.PathsOf(CfgPart.Convars);
            var fileA = Convars(("cl_crosshairsize", "2"), ("cl_crosshairstyle", "4"), ("sensitivity", "1.2"), ("cl_ironsight_dot_scale", "0.4"));
            Put(ud, A, cL, fileA); Put(ud, A, cR, Cs2Config.Lf(fileA)); Put(ud, A, "remotecache.vdf", "\"730\"\n{\n}\n");
            Put(ud, B, cL, Convars(("sensitivity", "3")));
            Put(ud, N, Cs2Config.PathsOf(CfgPart.Keys).Local, "\"config\"\r\n{\r\n\t\"bindings\"\r\n\t{\r\n\t}\r\n}\r\n");
            var running = false;
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => running };
            var code = Samples[16].Code;

            // Três contas de uma vez: as duas com ficheiro mudam, a que não tem fica como está com a razão
            var r = store.ApplyCrosshair(code, new[] { A, B, N }, "s1", "Ponto");
            check("Miras: aplicar a várias contas", r.Count == 3 && r[0].Outcome == CfgOutcome.Copied && r[1].Outcome == CfgOutcome.Copied && r[2].Outcome == CfgOutcome.Skipped
                && r[2].Detail.Contains("no game settings file"), string.Join(" | ", r.Select(x => x.Outcome + " " + x.Detail)));
            var a = Cs2Config.Flatten(Get(ud, A, cL), CfgPart.Convars);
            check("Miras: a conta fica com a mira do código e com o resto", a["sensitivity"] == "1.2" && a["cl_crosshair_length"] == "5" && a["cl_ironsight_dot_scale"] == "0.55"
                && a["cl_ironsight_usecrosshaircolor"] == "1" && a["cl_crosshairsize"] == "2", "");
            check("Miras: a cópia da nuvem segue (LF), sem criar a da conta sem nuvem", Get(ud, A, cR) is string remote && !remote.Contains('\r') && remote.Contains("cl_crosshair_length")
                && Get(ud, B, cR) == null && Get(ud, N, cL) == null, "");
            check("Miras: o código lido da conta é o mesmo", CrosshairCode.FromAccount(store.Read(A)) == code && CrosshairCode.FromAccount(store.Read(B)) == code, "");
            var backups = store.Backups().Where(b => b.SyncId == "s1").ToList();
            check("Miras: cópia de segurança antes, com a razão e o nome", backups.Count == 2 && backups.All(b => b.Reason == CfgTrigger.Crosshair && b.From == "crosshair Ponto"), string.Join(" ", backups.Select(b => b.Reason + "/" + b.From)));
            check("Miras: aplicar de novo não muda nada", store.ApplyCrosshair(code, new[] { A }, "s2").Single().Outcome == CfgOutcome.Same, "");

            // Undo last sync desfaz a mira posta
            check("Miras: Undo last sync volta a mira de antes", store.UndoLast("u1") == 2 && Cs2Config.SameText(Get(ud, A, cL), fileA) && Get(ud, B, cL).Contains("sensitivity") && !Get(ud, B, cL).Contains("cl_crosshair_length"), "");

            // Com o CS2 aberto fica na fila; desligar a sincronização não a tira; ao fechar o CS2 entra
            running = true;
            var q = store.ApplyCrosshair(Samples[14].Code, new[] { A }, "s3", "Vermelha");
            check("Miras: com o CS2 aberto fica na fila", q.Single().Outcome == CfgOutcome.Queued && store.State.Pending.Single().Crosshair == Samples[14].Code && Cs2Config.SameText(Get(ud, A, cL), fileA), "");
            check("Miras: desligar a sincronização não tira a mira da fila", store.DropQueued(_ => true) == 0 && store.State.Pending.Count == 1, "");
            running = false;
            var flushed = store.FlushPending("s4", Cs2ConfigStore.CrosshairLabel);
            check("Miras: ao fechar o CS2 a mira entra", flushed.Single().Outcome == CfgOutcome.Copied && CrosshairCode.FromAccount(store.Read(A)) == Samples[14].Code
                && store.Backups().Any(b => b.SyncId == "s4" && b.From == "crosshair Vermelha"), flushed.Single().Outcome.ToString());

            // Código mau: falha sem tocar em nada
            var badCode = store.ApplyCrosshair("CSGO-L9spZ-ihuov-cyhtE-kxbqa-FkBAA", new[] { B }, "s5").Single();
            check("Miras: código que não é de mira não mexe na conta", badCode.Outcome == CfgOutcome.Failed && !store.Backups().Any(b => b.SyncId == "s5"), badCode.Detail);

            // Ficheiro só de leitura: escolha do jogador, fica
            var bPath = Path.Combine(ud, Cs2Config.Id32(B), "730", cL);
            File.SetAttributes(bPath, FileAttributes.ReadOnly);
            var ro = store.ApplyCrosshair(code, new[] { B }, "s6").Single();
            File.SetAttributes(bPath, FileAttributes.Normal);
            check("Miras: ficheiro só de leitura fica como está", ro.Outcome == CfgOutcome.Skipped && ro.Detail.Contains("read-only"), ro.Detail);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>Apply to accounts abre só com a conta em uso marcada (ou as da última vez), nunca com todas.</summary>
    static void Marcadas(Action<string, bool, string> check)
    {
        const string C = "76561198000000014", D = "76561198000000015";
        var can = new[] { A, B, C, D };
        static string S(HashSet<string> s) => string.Join(",", s.OrderBy(x => x));
        check("Apply to accounts: com quatro contas, só a que está na Steam vem marcada",
            S(MainWindow.XhDefaultTicks(can, null, B, A, 4)) == B, S(MainWindow.XhDefaultTicks(can, null, B, A, 4)));
        check("Apply to accounts: sem nenhuma na Steam, a usada por último",
            S(MainWindow.XhDefaultTicks(can, null, null, C, 4)) == C, "");
        check("Apply to accounts: a conta em uso já tem a mira, nenhuma vem marcada (nem a usada por último)",
            MainWindow.XhDefaultTicks(new[] { A, C }, null, B, A, 4).Count == 0, "");
        check("Apply to accounts: sem conta em uso nem usada, nenhuma marcada; só com uma conta, essa",
            MainWindow.XhDefaultTicks(can, null, null, null, 4).Count == 0 && S(MainWindow.XhDefaultTicks(new[] { A }, null, null, null, 1)) == A
            && MainWindow.XhDefaultTicks(new[] { A }, null, null, null, 3).Count == 0, "");
        check("Apply to accounts: as marcadas no último Apply voltam marcadas (só as que podem mudar agora), à frente da conta em uso",
            S(MainWindow.XhDefaultTicks(new[] { A, B, C }, new[] { C, D }, B, null, 4)) == C, "");
        check("Apply to accounts: as da última vez que já não podem mudar não contam, vale a conta em uso",
            S(MainWindow.XhDefaultTicks(new[] { A, B }, new List<string> { D }, B, null, 4)) == B && MainWindow.XhDefaultTicks(null, null, B, null, 1).Count == 0, "");
        var code = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Crosshairs.cs"));
        check("Apply to accounts: as contas já não nascem marcadas, a escolha vem do XhDefaultTicks e o Apply lembra-a",
            !code.Contains("Tick = true,") && code.Contains("foreach (var a in _xhCan) a.Tick = ticks.Contains(a.SteamId);")
            && code.Contains("_s.XhApplyTo = targets.ToList();"), "");
    }

    static void Biblioteca(Action<string, bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-crosshair-lib-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var lib = new CrosshairLibrary(root);
            var a = lib.Add("  Main  ", "my code: " + Samples[14].Code);
            var b = lib.Add("main", Samples[6].Code, "atlas");
            check("Miras: biblioteca guarda com nome único", a.Name == "Main" && a.Code == Samples[14].Code && b.Name == "main (2)" && b.From == "atlas" && lib.Items.Count == 2, b?.Name);
            check("Miras: biblioteca recusa o que não é mira", lib.Add("x", "hello") == null && lib.Add("x", "CSGO-L9spZ-ihuov-cyhtE-kxbqa-FkBAA") == null && lib.Items.Count == 2, "");
            check("Miras: nome limpo e cortado", CrosshairLibrary.CleanName("a\tb\n") == "ab" && CrosshairLibrary.CleanName(new string('x', 90)).Length == CrosshairLibrary.MaxName
                && CrosshairLibrary.CleanName("   ") == "Crosshair", "");
            check("Miras: mudar o nome", lib.Rename("MAIN (2)", "Main") == "Main (2)" && lib.Rename("Main (2)", "Dot") == "Dot" && lib.Rename("nope", "x") == null, "");
            check("Miras: tirar da biblioteca", lib.Remove("dot") && !lib.Remove("dot") && lib.Items.Count == 1, "");

            var acc = new CfgSet();
            acc.Files[CfgPart.Convars] = Convars(CrosshairCode.ToConvars(Samples[16].X).ToArray());
            var fromAcc = lib.AddFromAccount("Da conta", acc, "nightfall");
            check("Miras: guardar a mira de uma conta", fromAcc?.Code == Samples[16].Code && lib.AddFromAccount("vazia", new CfgSet(), "x") == null, fromAcc?.Code);

            // Guardada no disco: outra instância lê o mesmo; uma entrada estragada à mão fica de fora
            var again = new CrosshairLibrary(root);
            check("Miras: biblioteca lida de novo", again.Items.Count == 2 && again.Get("main")?.Code == Samples[14].Code, again.Items.Count.ToString());
            File.WriteAllText(Path.Combine(root, "crosshairs.json"), "[{\"Name\":\"ok\",\"Code\":\"" + Samples[14].Code + "\"},{\"Name\":\"bad\",\"Code\":\"CSGO-xxx\"},{\"Name\":\"\",\"Code\":\"" + Samples[14].Code + "\"}]");
            var hand = new CrosshairLibrary(root);
            check("Miras: entrada estragada fica de fora", hand.Items.Count == 1 && hand.Items[0].Name == "ok", hand.Items.Count.ToString());
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
