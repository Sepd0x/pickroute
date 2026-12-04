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
        P2(check);
    }

    // P2: o passo do Remove depois de a app fechar corria PowerShell como admin com Wait-Process, Start-Sleep, Get-ItemProperty e
    // Set-ItemProperty. O PowerShell carrega o módulo desses comandos do PSModulePath, que começa nos Documentos do utilizador.
    static void P2(CheckFn check)
    {
        var l = new Uninstall.Leftovers();
        l.Files.Add(@"C:\Program Files\Pickroute\Pickroute.exe");
        l.Dirs.Add(@"C:\Program Files\Pickroute");
        var s = Uninstall.Script(1234, l) ?? "";
        var cmdlets = System.Text.RegularExpressions.Regex.Matches(s, @"\b[A-Za-z]+-[A-Z][A-Za-z]+\b").Select(m => m.Value).ToList();
        check("P2: o passo depois de fechar só usa .NET (nenhum comando Verbo-Nome)", s.Length > 0 && cmdlets.Count == 0, string.Join(", ", cmdlets));
        check("P2: espera pela app, dorme e escreve no registo pelo .NET", s.Contains("[Diagnostics.Process]::GetProcessById(1234).WaitForExit(600000)")
            && s.Contains("[Threading.Thread]::Sleep(500)") && s.Contains("[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey(") && s.Contains("RegistryValueKind]::MultiString"));

        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        psi.Environment["PSModulePath"] = @"C:\Users\Public\Documents\WindowsPowerShell\Modules";
        psi.Environment["PSExecutionPolicyPreference"] = "Bypass";
        Proc.SafePowerShell(psi);
        check("P2: o PowerShell admin só vê os módulos do Windows", psi.Environment["PSModulePath"] == Proc.WindowsModules && !psi.Environment.ContainsKey("PSExecutionPolicyPreference"));
        check("P2: o Proc.Run aplica-o a todo o PowerShell (Guard incluído)", Body(Src("Core/Util.cs"), "public static async Task<ProcResult> Run(").Contains("if (IsPowerShell(psi.FileName)) SafePowerShell(psi);")
            && Proc.IsPowerShell(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "POWERSHELL.EXE")) && !Proc.IsPowerShell(@"C:\x\netsh.exe"));
        check("P2: e o passo do Remove também", Body(Src("Core/Uninstall.cs"), "public static bool AfterExit(").Contains("Proc.SafePowerShell(psi);"));

        // A sério: um PowerShell arrancado assim não tem a pasta dos módulos do utilizador no caminho
        var mods = Tmp("modulos");
        Directory.CreateDirectory(mods);
        try
        {
            var run = new System.Diagnostics.ProcessStartInfo(psi.FileName) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = Environment.SystemDirectory };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", "$env:PSModulePath" }) run.ArgumentList.Add(a);
            run.Environment["PSModulePath"] = mods;
            Proc.SafePowerShell(run);
            using var p = System.Diagnostics.Process.Start(run)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30000);
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            check("P2: no PowerShell a sério, nem a pasta de fora nem os Documentos", output.Contains(Proc.WindowsModules, StringComparison.OrdinalIgnoreCase)
                && !output.Contains(mods, StringComparison.OrdinalIgnoreCase) && (docs.Length == 0 || !output.Contains(docs, StringComparison.OrdinalIgnoreCase)), output.Trim());
        }
        finally { try { Directory.Delete(mods, true); } catch { } }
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
