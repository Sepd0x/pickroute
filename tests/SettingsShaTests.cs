using System.Globalization;
using System.IO;
using SRT.Core;

// O SHA das definições (Cs2Config.SettingsSha): igual quando o SameSettings diz que são as mesmas, diferente quando diz que não.
// Fica gravado no configs/state.json e é lido por outras versões, por isso os quatro exemplos têm o valor escrito aqui, calculado
// à parte a partir da lista das definições. Se um destes mudar, uma versão deixa de perceber o que a outra gravou.
static class SettingsShaTests
{
    static string Cfg(string dentro, params string[] linhas) => "\"config\"\n{\n\t\"" + dentro + "\"\n\t{\n" + string.Concat(linhas.Select(l => "\t\t" + l + "\n")) + "\t}\n}\n";
    static string Video(params string[] linhas) => "\"video.cfg\"\n{\n" + string.Concat(linhas.Select(l => "\t" + l + "\n")) + "}\n";

    static readonly string TeclasEx = Cfg("bindings", "\"MOUSE4\"\t\t\"+voicerecord\"", "\"e\"\t\t\"+use\"", "\"\\\"\t\t\"noclip\"", "\"1\"\t\t\"slot1\"", "\"f\"\t\t\"<unbound>\"");
    static readonly string ConvarsEx = Cfg("convars", "\"cl_crosshairgap\"\t\t\"-3.000000\"", "\"cl_crosshairsize\"\t\t\"2.5\"", "\"cl_crosshair_drawoutline\"\t\t\"true\"",
        "\"sensitivity\"\t\t\"0.8\"", "\"cl_clanid\"\t\t\"0\"", "\"name\"\t\t\"Ação é\"");
    static readonly string VideoEx = Video("\"Version\"\t\t\"16\"", "\"VendorID\"\t\t\"4318\"", "\"setting.defaultres\"\t\t\"1280\"", "\"setting.defaultresheight\"\t\t\"960\"",
        "\"setting.fullscreen\"\t\t\"1\"", "\"setting.mat_vsync\"\t\t\"false\"", "\"setting.refreshrate_numerator\"\t\t\"144\"");
    static readonly string MaquinaEx = Cfg("convars", "\"fps_max\"\t\t\"400\"", "\"volume\"\t\t\"0.350000\"", "\"mm_dedicated_search_maxping\"\t\t\"80\"", "\"snd_deathcamera_volume\"\t\t\"-0\"",
        "\"cachedvalue_count_x\"\t\t\"12\"", "\"ui_news_last_read_link\"\t\t\"a\"");

    public static void Run(Action<string, bool, string> check)
    {
        void Vale(string que, CfgPart p, string texto, string sha) => check($"SettingsSha: {que} de exemplo dá sempre o mesmo valor", Cs2Config.SettingsSha(p, texto) == sha, Cs2Config.SettingsSha(p, texto));
        Vale("as teclas", CfgPart.Keys, TeclasEx, "C7D9F6F98CEF576FDEB08286733252DF389DCB6E");
        Vale("os convars", CfgPart.Convars, ConvarsEx, "5A81163722D45D7260586D4F4AC5F5B010B4A003");
        Vale("o vídeo", CfgPart.Video, VideoEx, "3B667A03FC0CDA43D86E7A2C870DFDD1EFFC9BA2");
        Vale("a máquina", CfgPart.Machine, MaquinaEx, "9A8477B385601D16213540514EAB57274B56EA33");

        // Cada par de textos: o mesmo SHA se e só se o SameSettings os dá como iguais
        var textos = new Dictionary<CfgPart, string[]>
        {
            [CfgPart.Keys] = new[]
            {
                TeclasEx, Cs2Config.Crlf(TeclasEx), TeclasEx + "\n\n",
                Cfg("bindings", "\"1\"\t\t\"slot1\"", "\"\\\"\t\t\"noclip\"", "\"E\"\t\t\"+use\"", "\"mouse4\"\t\t\"+voicerecord\""),       // outra ordem, outra caixa, sem a tecla vazia
                Cfg("bindings", "\"1\"\t\t\"slot1\"", "\"\\\"\t\t\"noclip\"", "\"e\"\t\t\"+use\"", "\"MOUSE4\"\t\t\"+jump\""),              // uma tecla mudada
                Cfg("bindings", "\"1\"\t\t\"slot1\"", "\"\\\"\t\t\"noclip\"", "\"e\"\t\t\"+use\"", "\"MOUSE4\"\t\t\"\""),                   // uma tecla tirada
                Cfg("bindings", "\"1\"\t\t\"slot1\"", "\"\\\"\t\t\"noclip\"", "\"e\"\t\t\"+use\""),
                Cfg("bindings", "\"1\"\t\t\"1\""), Cfg("bindings", "\"1\"\t\t\"1.0\""), Cfg("bindings", "\"1\"\t\t\"true\""),                // nas teclas um número é um comando
                Cfg("bindings", "\"a\"\t\t\"<unbound>\""), Cfg("bindings", "\"b\"\t\t\"\""), Cfg("bindings"), "", "\0\0\0", "lixo", "lixo 2", "\"config\"\n{",
            },
            [CfgPart.Convars] = new[]
            {
                ConvarsEx, Cs2Config.Crlf(ConvarsEx),
                Cfg("convars", "\"name\"\t\t\"Ação é\"", "\"sensitivity\"\t\t\"0.800000\"", "\"cl_crosshair_drawoutline\"\t\t\"1\"", "\"cl_crosshairsize\"\t\t\"2.500000\"", "\"cl_crosshairgap\"\t\t\"-3\"", "\"cl_clanid\"\t\t\"false\""),
                Cfg("convars", "\"name\"\t\t\"Ação é\"", "\"sensitivity\"\t\t\"0.8001\"", "\"cl_crosshair_drawoutline\"\t\t\"1\"", "\"cl_crosshairsize\"\t\t\"2.5\"", "\"cl_crosshairgap\"\t\t\"-3\"", "\"cl_clanid\"\t\t\"0\""),
                Cfg("convars", "\"name\"\t\t\"Ação É\"", "\"sensitivity\"\t\t\"0.8\"", "\"cl_crosshair_drawoutline\"\t\t\"1\"", "\"cl_crosshairsize\"\t\t\"2.5\"", "\"cl_crosshairgap\"\t\t\"-3\"", "\"cl_clanid\"\t\t\"0\""),
                Cfg("convars", "\"a\"\t\t\"1\""), Cfg("convars", "\"A\"\t\t\"TRUE\""), Cfg("convars", "\"a\"\t\t\"true\""), Cfg("convars", "\"a\"\t\t\"0,5\""), Cfg("convars", "\"a\"\t\t\"0.5\""), Cfg("convars", "\"a\"\t\t\".5\""),
                Cfg("convars", "\"a\"\t\t\"-0.0\""), Cfg("convars", "\"a\"\t\t\"0\""), Cfg("convars", "\"a\"\t\t\"\""), Cfg("convars", "\"a\"\t\t\"nan\""), Cfg("convars", "\"a\"\t\t\"NaN\""), Cfg("convars", "\"a\"\t\t\"1e999\""), Cfg("convars", "\"a\"\t\t\"Infinity\""),
                Cfg("convars", "\"a\"\t\t\"1\"", "\"a\"\t\t\"2\""), Cfg("convars", "\"a\"\t\t\"2\""),                                      // a linha repetida: vale a última, como no Compare
                Cfg("convars", "\"ab\"\t\t\"c\""), Cfg("convars", "\"a\"\t\t\"bc\""), Cfg("convars", "\"b\"\t\t\"1\"", "\"a\"\t\t\"1\""),
                "", "\0\0\0", "lixo", ConvarsEx[..60], ConvarsEx[..(ConvarsEx.Length / 2)],                                                 // um ficheiro cortado
            },
            [CfgPart.Video] = new[]
            {
                VideoEx,
                Video("\"setting.fullscreen\"\t\t\"1.0\"", "\"setting.defaultresheight\"\t\t\"960\"", "\"setting.defaultres\"\t\t\"1280\"", "\"setting.mat_vsync\"\t\t\"0\"", "\"setting.refreshrate_numerator\"\t\t\"144\"", "\"DeviceID\"\t\t\"9\""),
                Video("\"setting.fullscreen\"\t\t\"1\"", "\"setting.defaultresheight\"\t\t\"960\"", "\"setting.defaultres\"\t\t\"1280\"", "\"setting.mat_vsync\"\t\t\"0\"", "\"setting.refreshrate_numerator\"\t\t\"60\""),
                Video("\"setting.fullscreen\"\t\t\"1\"", "\"setting.defaultresheight\"\t\t\"1080\"", "\"setting.defaultres\"\t\t\"1920\"", "\"setting.mat_vsync\"\t\t\"0\"", "\"setting.refreshrate_numerator\"\t\t\"144\""),
                Video("\"setting.fullscreen\"\t\t\"1\""), Video("\"setting.fullscreen\"\t\t\"true\"", "\"Version\"\t\t\"17\""),
                Video("\"Version\"\t\t\"16\""), Video("\"Version\"\t\t\"17\""), "",
            },
            [CfgPart.Machine] = new[]
            {
                MaquinaEx,
                Cfg("convars", "\"mm_dedicated_search_maxping\"\t\t\"80.0\"", "\"volume\"\t\t\"0.35\"", "\"snd_deathcamera_volume\"\t\t\"0\"", "\"fps_max\"\t\t\"400\"", "\"ui_news_last_read_link\"\t\t\"outra\""),
                Cfg("convars", "\"mm_dedicated_search_maxping\"\t\t\"81\"", "\"volume\"\t\t\"0.35\"", "\"snd_deathcamera_volume\"\t\t\"0\"", "\"fps_max\"\t\t\"400\""),
                Cfg("convars", "\"cachedvalue_count_x\"\t\t\"12\""), Cfg("convars", "\"cachedvalue_count_y\"\t\t\"1\"", "\"ui_news_last_read_link\"\t\t\"b\""), Cfg("convars"), "",
            },
        };
        foreach (var (p, lista) in textos)
        {
            var maus = new List<string>();
            int iguais = 0, diferentes = 0;
            for (var i = 0; i < lista.Length; i++)
                for (var j = i + 1; j < lista.Length; j++)
                {
                    var mesmo = Cs2Config.SameSettings(p, lista[i], lista[j]);
                    if (mesmo) iguais++; else diferentes++;
                    if ((Cs2Config.SettingsSha(p, lista[i]) == Cs2Config.SettingsSha(p, lista[j])) != mesmo) maus.Add($"{i} e {j}: SameSettings {mesmo}");
                }
            check($"SettingsSha: {p}, o mesmo valor só para o que o SameSettings dá como igual", maus.Count == 0 && iguais > 1 && diferentes > 5, $"{iguais} pares iguais, {diferentes} diferentes; {string.Join(" | ", maus)}");
        }
        check("SettingsSha: sem ficheiro não há SHA, e um texto que não se lê tem o do texto", Cs2Config.SettingsSha(CfgPart.Keys, null) == null && Cs2Config.SettingsSha(CfgPart.Keys, "lixo") == Cs2Config.Sha("lixo")
            && Cs2Config.SettingsSha(CfgPart.Machine, "\0\0") == Cs2Config.Sha("\0\0"), "");

        // A língua e o formato do Windows não mudam nada (em turco "i" e "I" não emparelham, e a vírgula separa os decimais)
        var antes = CultureInfo.CurrentCulture;
        try
        {
            foreach (var c in new[] { "tr-TR", "pt-PT", "de-DE", "ar-SA", "fa-IR", "sv-SE" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(c);
                check($"SettingsSha: igual num Windows em {c}", Cs2Config.SettingsSha(CfgPart.Convars, ConvarsEx) == "5A81163722D45D7260586D4F4AC5F5B010B4A003"
                    && Cs2Config.SettingsSha(CfgPart.Machine, MaquinaEx) == "9A8477B385601D16213540514EAB57274B56EA33" && Cs2Config.SettingsSha(CfgPart.Keys, TeclasEx) == "C7D9F6F98CEF576FDEB08286733252DF389DCB6E", "");
            }
        }
        finally { CultureInfo.CurrentCulture = antes; }
    }
}
