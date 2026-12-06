#nullable enable
using System.IO;
using SRT.Core;

// A versão de testes automática (tools/teste-real.ps1). O que ela nunca
// pode fazer: apagar ficheiros, mexer em passwords ou deixar regras da app na Firewall.
static class TesteRealTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var path = Path.Combine(SecurityTests.Repo(), "tools", "teste-real.ps1");
        var ps = File.Exists(path) ? File.ReadAllText(path) : "";
        check("Teste real: o script existe e está no SMOKE.md", ps.Length > 0
            && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "SMOKE.md")).Contains("tools/teste-real.ps1"), "");
        check("Teste real: nunca apaga (a pasta de dados velha muda de nome)",
            !ps.Contains("Remove-Item") && !ps.Contains(" del ") && !ps.Contains("rmdir") && ps.Contains("Rename-Item $DataDir"), "");
        check("Teste real: não toca em passwords nem lê as contas",
            !ps.Contains("Password", StringComparison.OrdinalIgnoreCase) && !ps.Contains("loginusers"), "");
        check("Teste real: acaba sempre com --restore e conta as regras pelos três prefixos da app",
            ps.Contains("} finally {") && ps.IndexOf("Restore-Test $rulesBefore", ps.IndexOf("} finally {", StringComparison.Ordinal), StringComparison.Ordinal) > 0
            && ps.Contains("ProcessStartInfo((Join-Path $AppDir 'Pickroute.exe'), '--restore')") && ps.Contains($"'{AppIds.RulePrefix} - *', '{AppIds.FormerRulePrefix} - *', 'ServerRouteTool v9*'"), "");
        // A cópia do --restore nunca fica aberta, e a tarefa Start with Windows da instalação real volta
        check("Teste real: o --restore do teste fecha a sua cópia e repõe o Start with Windows da instalação real",
            ps.Contains("if (-not $r.HasExited) { try { $r.Kill()") && ps.Contains("$taskFile = Save-Task") && ps.Contains("Put-Task $taskFile")
            && !ps.Contains("WaitForExit(120000)"), "");
        check("Teste real: o aviso das estatísticas responde Don't send (nada é enviado) e o jogo só com -Jogo",
            ps.Contains("ByName $w \"Don't send\"") && ps.Contains("if ($Jogo -and $rows -gt 0)"), "");
        check("Teste real: os botões que carrega existem na janela",
            new[] { "TurnOnBtn", "TurnOffBtn", "ChangeIpBtn", "EgressIp", "SideState", "PhoneState", "QueryBtn", "ServerList", "OptStreamer", "NavSettings", "DoorLaterBtn", "TourSkipBtn" }
                .All(id => ps.Contains($"'{id}'") && (File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml")).Contains($"x:Name=\"{id}\"")
                    || SRT.Core.PageRegistry.All.Any(p => p.AutomationId == id))), "");
        // The tray steps used to fail because UI Automation finds Windows' popup menu but none of its lines; and Turn
        // off protection waited on its question ("Turn off protection?", MainWindow.Settings.cs) until the step timed out
        var turnOffs = System.Text.RegularExpressions.Regex.Matches(ps, @"'TurnOffBtn'\)\)[^\n]*").Select(m => m.Value).ToList();
        check("Teste real: a bandeja lê as linhas do próprio menu (MN_GETHMENU), não pelo UI Automation",
            ps.Contains("MenuLines(IntPtr menuWnd)") && ps.Contains("0x01E1") && ps.Contains("ClickMenuLine(")
            && !ps.Contains("$CT::MenuItem"), "");
        check("Teste real: cada Turn off protection responde à pergunta (DialogOk)",
            turnOffs.Count >= 2 && turnOffs.All(l => l.Contains("Confirm-TurnOff")) && ps.Contains("ById $script:Win 'DialogOk'")
            && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml")).Contains("x:Name=\"DialogOk\""), "");
        check("Teste real: o Open da bandeja que falha reabre a janela e repõe o Close to tray",
            ps.Contains("[W32]::ShowWindow($h, 9)") && ps.Contains("if (-not $hidden) { if (-not $wasOn)"), "");
    }
}
