#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

// O smoke test da UI (tools/ui-smoke.ps1, docs/SMOKE.md): abre a build Debug sem admin, visita as páginas e falha numa página partida.
// Aqui fica o que se vê sem abrir a app: a sonda dentro da app só existe na build Debug, o teste não fala com a rede nem leva o
// src/Privado, não deixa processos, e a lista do que já se sabe não esconde erros nem o nome antigo.
// "--ui-smoke" corre o próprio smoke test (abre a app, cerca de um minuto; sem UAC).
static class UiSmokeTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Read(params string[] rel) => File.ReadAllText(Path.Combine([SecurityTests.Repo(), .. rel])).Replace("\r\n", "\n");

    public static void Run(CheckFn check)
    {
        var probe = Read("src", "Views", "UiSmoke.cs").Trim();
        check("UiSmoke: a sonda só existe na build Debug (o .cs inteiro dentro de #if DEBUG)",
            probe.StartsWith("#if DEBUG\n") && probe.EndsWith("\n#endif") && Regex.Matches(probe, @"^#if\b", RegexOptions.Multiline).Count == 1);
        var app = Read("src", "App.xaml.cs");
        check("UiSmoke: o App só a chama dentro de #if DEBUG",
            Regex.IsMatch(app, @"#if DEBUG\n\s*UiSmoke\.Start\(\);[^\n]*\n#endif") && Regex.Matches(app, @"UiSmoke\.").Count == 1);
        check("UiSmoke: só faz alguma coisa com SRT_UI_SMOKE, e a página partida só com SRT_UI_SMOKE_BREAK=1",
            probe.Contains("GetEnvironmentVariable(\"SRT_UI_SMOKE\")") && probe.Contains("if (string.IsNullOrEmpty(_file)) return;")
            && probe.Contains("GetEnvironmentVariable(\"SRT_UI_SMOKE_BREAK\") == \"1\""));
        check("UiSmoke: um texto cortado com dica própria (Look.TrimTip) não conta, e o arredondamento do layout (1 px) também não",
            probe.Contains("if (Look.GetTrimTip(d)) return false;") && probe.Contains("!Clipped(tb, ft) && !Overflows(tb, ft)")
            && probe.Contains("> tb.ActualWidth + 1") && probe.Contains("ft.MaxTextWidth = tb.ActualWidth + 1"));

        var csproj = Read("src", "ServerRouteTool.csproj");
        check("csproj: -p:NoPrivado=true deixa o src/Privado de fora (nem PRIVADO, nem o +dev, nem os ficheiros)",
            Regex.IsMatch(csproj, @"<PropertyGroup Condition=""'\$\(NoPrivado\)'=='true'"">\s*<DefineConstants>\$\(DefineConstants\.Replace\(';PRIVADO', ''\)\)</DefineConstants>\s*<InformationalVersion>\$\(Version\)</InformationalVersion>")
            && Regex.IsMatch(csproj, @"<ItemGroup Condition=""'\$\(NoPrivado\)'=='true'"">\s*<Compile Remove=""Privado\\\*\*"" />")
            && csproj.IndexOf("'$(NoPrivado)'=='true'", StringComparison.Ordinal) > csproj.IndexOf(";PRIVADO</DefineConstants>", StringComparison.Ordinal));

        var ps = Read("tools", "ui-smoke.ps1");
        check("ui-smoke.ps1: a build é Debug (asInvoker, sem UAC) e sem o src/Privado",
            ps.Contains("'-c', 'Debug'") && ps.Contains("'-p:NoPrivado=true'") && !Regex.IsMatch(ps, @"RunAs|-Verb|Release'", RegexOptions.IgnoreCase));
        check("ui-smoke.ps1: atualizações, estatísticas e ideias vão para 127.0.0.1:9",
            new[] { "SRT_UPDATE_URL", "SRT_TELEMETRY_URL", "SRT_IDEAS_URL" }.All(v => ps.Contains($"$env:{v} = 'http://127.0.0.1:9/'")));
        check("ui-smoke.ps1: a app corre num job do Windows que acaba com tudo no fim (KILL_ON_JOB_CLOSE)",
            ps.Contains("i.Basic.Flags = 0x2000") && ps.Contains("[SmokeJob]::Add($job, $proc.Handle)") && ps.Contains("[SmokeJob]::End($job)"));
        check("ui-smoke.ps1: só carrega em botões que fecham avisos (Don't send, Later), nunca num botão qualquer",
            Regex.Matches(ps, @"\.Invoke\(\)").Count == 1 && ps.Contains("'OtherBtn', 'DialogCancel', 'DoorLaterBtn'"));
        check("ui-smoke.ps1: as páginas saem da barra lateral (Nav...), não de uma lista fixa",
            ps.Contains("$_.Current.AutomationId -like 'Nav*'") && !Regex.IsMatch(ps, @"'NavNet'|'NavServers'|'NavSettings'\s*,"));
        check("ui-smoke.ps1: espera pelo trinco da instância única (o de AppIds), não pelos nomes dos processos (uma cópia --demo não conta)",
            ps.Contains($"$Lock = '{SRT.Core.AppIds.InstanceLock}'") && ps.Contains("[System.Threading.Mutex]::TryOpenExisting($Lock, [ref]$m)) { $m.Dispose()")
            && !ps.Contains("Get-Process -Name"));
        check("ui-smoke.ps1: a pasta de dados nova começa com Hide usernames ligado e a barra em lista, e não tira capturas",
            ps.Contains("'{ \"StreamerMode\": true, \"SideMode\": 1 }'") && (int)SRT.Core.SideMode.Expanded == 1
            && !Regex.IsMatch(ps, @"PrintWindow|CopyFromScreen|\.Save\(", RegexOptions.IgnoreCase));
        check("ui-smoke.ps1: cada janela da app vai para baixo das outras sem tirar o foco, e a janela não é maximizada",
            ps.Contains("SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10)") && ps.Contains("[SmokeJob]::Back([IntPtr]$h)") && !ps.Contains("Maximized"));
        check("ui-smoke.ps1: um grupo de uma página escolhido por UI Automation tem de mudar o que a página mostra (as secções das Settings)",
            ps.Contains("$before = Page-Texts $main") && ps.Contains("if (-not $was -and (Page-Texts $main) -eq $before) { Add-Finding \"a11y|$sub|picked from UI Automation, the page doesn't change\""));
        check("ui-smoke.ps1: nunca apaga nada (pasta nova em %TEMP% por corrida)",
            !Regex.IsMatch(ps, @"Remove-Item|\brm\b|\bdel\b|\.Delete\(", RegexOptions.IgnoreCase));

        // O exe da app pede admin: lançado pela shell (Start-Process, ShellExecute, start "") pede UAC e, numa pasta que tu mudas, abre
        // "Install Pickroute". Os guiões arrancam-no sem a shell (UseShellExecute=$false): sem admin falha com 740, nunca pede UAC.
        // Start-Process só para o cmd.exe do Worker local e para o PowerShell que o teste-real relança como admin (o UAC dele, um só).
        var tools = Path.Combine(SecurityTests.Repo(), "tools");
        var scripts = Directory.EnumerateFiles(tools, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)
                || f.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => Path.GetFileName(f), f => File.ReadAllText(f));
        var shellStarts = scripts.SelectMany(kv => Regex.Matches(kv.Value, @"Start-Process\s+(?:-FilePath\s+)?(\S+)", RegexOptions.IgnoreCase)
                .Select(m => (File: kv.Key, Target: m.Groups[1].Value)))
            .Where(s => !Regex.IsMatch(s.Target, @"^(cmd\.exe|powershell)$", RegexOptions.IgnoreCase)).ToList();
        check("tools: nenhum guião lança um exe com Start-Process (só o cmd.exe e o PowerShell do teste-real)", shellStarts.Count == 0,
            string.Join(", ", shellStarts.Select(s => s.File + ": " + s.Target)));
        check("tools: nenhum guião lança o Pickroute.exe pela shell (UseShellExecute, start \"\", Invoke-Item, shell: true)",
            !scripts.Any(kv => Regex.IsMatch(kv.Value, @"UseShellExecute\s*=\s*\$?true|Invoke-Item[^\n]*Pickroute|\bstart\s+""""[^\n]*Pickroute", RegexOptions.IgnoreCase)
                || kv.Value.Contains("Pickroute.exe", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(kv.Value, @"shell:\s*true[^\n]*Pickroute|Pickroute[^\n]*shell:\s*true")), "");
        var real = Read("tools", "teste-real.ps1");
        check("ui-smoke.ps1 e teste-real.ps1: o Pickroute.exe arranca sem a shell",
            ps.Contains("$psi = New-Object System.Diagnostics.ProcessStartInfo((Join-Path $App 'Pickroute.exe'))") && ps.Contains("$psi.UseShellExecute = $false")
            && ps.Contains("$proc = [System.Diagnostics.Process]::Start($psi)")
            && real.Contains("$psi = New-Object System.Diagnostics.ProcessStartInfo((Join-Path $AppDir 'Pickroute.exe'), '--restore')")
            && real.Contains("$r = [System.Diagnostics.Process]::Start($psi)"), "");

        // A lista do que já se sabe: chave<TAB>quantos, sem crashes nem o nome antigo (esses falham sempre)
        var known = File.ReadAllLines(Path.Combine(SecurityTests.Repo(), "tools", "ui-smoke-known.txt")).Where(l => l.Trim().Length > 0 && !l.StartsWith('#')).ToList();
        var bad = known.Where(l => !Regex.IsMatch(l, @"^(name|cut|binding|a11y)\|[^\t]+\t\d+$")).ToList();
        check("ui-smoke-known.txt: só name, cut, binding e a11y, cada linha chave<TAB>quantos", bad.Count == 0, string.Join(" | ", bad.Take(3)));
        check("ui-smoke-known.txt: sem chaves repetidas", known.Select(l => l.Split('\t')[0]).Distinct().Count() == known.Count);

        var doc = Read("docs", "SMOKE.md");
        check("SMOKE.md: explica o smoke test da UI, a prova e a lista do que já se sabe",
            doc.Contains("tools/ui-smoke.ps1") && doc.Contains("-Proof") && doc.Contains("tools/ui-smoke-known.txt") && doc.Contains("-Update"));
    }

    /// <summary>"--ui-smoke": corre tools/ui-smoke.ps1 (e com "--ui-smoke --proof", a prova). Devolve o código de saída dele.</summary>
    public static int Smoke(bool proof)
    {
        var psi = new ProcessStartInfo("powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{Path.Combine(SecurityTests.Repo(), "tools", "ui-smoke.ps1")}\"{(proof ? " -Proof" : "")}")
        { UseShellExecute = false };
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        return p.ExitCode;
    }
}
