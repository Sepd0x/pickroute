#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// 1.1.2: as correções de segurança da revisão de 4 dez. que cabem na 1.1.x, cada uma com o seu teste (P4, P2, R2, S1, U1, U4, P6, R8, K1).
static class Protecao112Tests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Repo => SecurityTests.Repo();
    static string Src(string rel) => File.ReadAllText(Path.Combine(Repo, "src", rel)).Replace("\r\n", "\n");
    static string Tmp(string name) => Path.Combine(Path.GetTempPath(), $"pickroute-protecao-{Environment.ProcessId}-{name}");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    public static void Run(CheckFn check)
    {
        P4(check);
    }

    // P4: o adb (e o servidor que fica a correr) corria como admin com as variáveis do utilizador (HKCU\Environment, que qualquer programa
    // dele muda): ANDROID_ADB_LOG_PATH ou um TEMP numa junção punham o servidor admin a escrever onde esse programa quisesse.
    static void P4(CheckFn check)
    {
        const string adb = @"C:\ProgramData\CS2IPChanger\adb\adb.exe";
        var psi = new System.Diagnostics.ProcessStartInfo(adb, "devices");
        psi.Environment["ANDROID_ADB_LOG_PATH"] = @"C:\Users\Public\x.log";
        psi.Environment["android_user_home"] = @"C:\Users\Public";
        psi.Environment["ANDROID_ADB_SERVER_PORT"] = "5038";
        psi.Environment["ADB_TRACE"] = "all";
        psi.Environment["ADB_VENDOR_KEYS"] = @"C:\Users\Public\k";
        psi.Environment["TEMP"] = @"C:\Users\Public\t";
        psi.Environment["TMP"] = @"C:\Users\Public\t";
        const string tmp = @"C:\ProgramData\CS2IPChanger\adb\tmp";
        Adb.StartIn(psi, adb, tmp);
        var left = psi.Environment.Keys.Where(Adb.OwnVariable).ToList();
        check("P4: o adb não recebe nenhuma ANDROID_ nem ADB_ (maiúsculas ou não)", left.Count == 0, string.Join(", ", left));
        check("P4: o TEMP e o TMP do adb são a pasta só de admins", psi.Environment["TEMP"] == tmp && psi.Environment["TMP"] == tmp, psi.Environment["TEMP"] ?? "null");
        check("P4: o resto fica (pasta e PATH do A1)", psi.WorkingDirectory == @"C:\ProgramData\CS2IPChanger\adb" && psi.Environment["PATH"] == Environment.SystemDirectory);
        check("P4: ANDROID_ e ADB_ só esses (o resto do ambiente passa)", Adb.OwnVariable("ADB_X") && Adb.OwnVariable("Android_Sdk_Root") && !Adb.OwnVariable("ANDROIDX") && !Adb.OwnVariable("SystemRoot"));
        var src = Src("Core/Phone/Adb.cs");
        var start = Body(src, "public static void StartIn(");
        check("P4: como admin o TEMP vem do AdminTemp (pasta feita com SafeDir dentro da do adb)", start.Contains("temp ??= Elevated ? AdminTemp(psi.WorkingDirectory) : null;")
            && Body(src, "static string AdminTemp(").Contains("SafeDir(tmp);"));
        check("P4: o adb arranca sempre pelo StartIn", Body(src, "static async Task<ProcResult> Run(string adb, string args").Contains("setup: psi => StartIn(psi, adb)"));
    }
}
