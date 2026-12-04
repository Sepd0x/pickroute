#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// A app, os testes e os três workflows no .NET 10 LTS (o .NET 8 deixou de ter suporte a 10 nov. 2026). O resto fica igual:
// single-file, self-contained, compressão, nativos extraídos, StartupHookSupport desligado, o exe Pickroute.exe e a atestação no
// Release.
static class Dotnet10Tests
{
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var app = Repo("src", "ServerRouteTool.csproj");
        var tests = Repo("tests", "Tests.csproj");
        check(".NET 10: a app é net10.0-windows", app.Contains("<TargetFramework>net10.0-windows</TargetFramework>"), "");
        check(".NET 10: os testes são net10.0-windows, como a app", tests.Contains("<TargetFramework>net10.0-windows</TargetFramework>"), "");
        check(".NET 10: os testes correm mesmo no runtime 10", Environment.Version.Major == 10, Environment.Version.ToString());

        foreach (var wf in new[] { "ci.yml", "release.yml", "virustotal-test.yml" })
        {
            var y = Repo(".github", "workflows", wf);
            check($".NET 10: {wf} instala o SDK 10.0.x e mais nenhum", y.Contains("dotnet-version: '10.0.x'") && !Regex.IsMatch(y, @"dotnet-version: '(?!10\.0\.x')"), "");
            check($".NET 10: {wf} não fala do .NET 8", !y.Contains(".NET 8") && !y.Contains("8.0.x"), "");
        }

        // o que o exe publicado era continua igual, agora com o nome Pickroute desde o build
        foreach (var keep in new[] { "<AssemblyName>Pickroute</AssemblyName>", "<RuntimeIdentifier>win-x64</RuntimeIdentifier>", "<StartupHookSupport>false</StartupHookSupport>",
            "<SelfContained>true</SelfContained>", "<PublishSingleFile>true</PublishSingleFile>", "<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>",
            "<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>", "<StartupObject>SRT.Program</StartupObject>", "<UseWPF>true</UseWPF>" })
            check(".NET 10: o csproj continua com " + keep, app.Contains(keep), "");
        var release = Repo(".github", "workflows", "release.yml");
        check(".NET 10: o Release publica Pickroute.exe sem renomear e atesta-o", release.Contains("dotnet publish src/ServerRouteTool.csproj -c Release -o out")
            && !release.Contains("Move-Item") && !release.Contains("out/CS2IPChanger") && release.Contains("actions/attest@") && release.Contains("subject-path: out/Pickroute.exe"), "");
        var vt = Repo(".github", "workflows", "virustotal-test.yml");
        check(".NET 10: o teste do VirusTotal envia o exe que o publish faz (out/Pickroute.exe)", vt.Contains("sha256sum out/Pickroute.exe") && vt.Contains("file=@out/Pickroute.exe")
            && !vt.Contains("CS2IPChanger"), "");

        // o shots.mjs abre o build Debug da pasta da versão certa
        var tfm = Regex.Match(app, "<TargetFramework>([^<]+)</TargetFramework>").Groups[1].Value;
        check(".NET 10: o shots.mjs abre o build Debug da pasta " + tfm, Repo("tools", "shots.mjs").Contains($"src/bin/Debug/{tfm}/win-x64/Pickroute.exe"), tfm);

        // O .NET 10 já não junta a pasta do exe single-file às pastas de DLLs nativas; a pasta do exe continua a não contar, e uma
        // pasta fora da base continua a contar contra
        var safe = Path.Combine(Path.GetTempPath(), "srt-net10-base");
        var appDir = Path.Combine(Path.GetTempPath(), "srt-net10-app");
        // Uma lista sem pasta extraída não diz de onde vieram as DLLs: não conta como segura (relança para a base)
        check(".NET 10: NativeDirSafe recusa uma lista vazia", !SRT.Program.NativeDirSafe(safe, "", appDir), "");
        check(".NET 10: NativeDirSafe recusa uma lista só com a pasta do exe (como o 8 a dava, sem a extraída)", !SRT.Program.NativeDirSafe(safe, appDir, appDir), "");
        // Uma pasta extraída dentro de uma base só de admins passa, com ou sem a pasta do exe na lista; como o .NET 10 a dá:
        // "<base>\<app>\<id>\;". Precisa de uma base real feita pela app como admin (a de agora ou a das cópias antigas).
        var bases = new[] { AppIds.ProgramDataDir, AppIds.LegacyProgramDataDir }.Select(d => Path.Combine(d, "net"));
        var real = bases.SelectMany(b => Directory.Exists(b) ? Directory.GetDirectories(b).SelectMany(Directory.GetDirectories).Select(x => (b, x)) : [])
            .FirstOrDefault(p => Adb.AdminOnly(p.b));
        if (real.x == null) Console.WriteLine("SALTO .NET 10: NativeDirSafe com uma pasta extraída real (nenhuma base em ProgramData neste PC)");
        else check(".NET 10: NativeDirSafe aceita a pasta extraída dentro da base só de admins", SRT.Program.NativeDirSafe(real.b, real.x + "\\;", appDir)
            && SRT.Program.NativeDirSafe(real.b, appDir + ";" + real.x + "\\;", appDir), real.x);
        check(".NET 10: NativeDirSafe recusa uma pasta de nativos fora da base", !SRT.Program.NativeDirSafe(safe, Path.Combine(Path.GetTempPath(), "outra", "x"), appDir), "");
    }
}
