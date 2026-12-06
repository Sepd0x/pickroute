#nullable enable
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// O que sai do PC bate com o que a app e os docs dizem: o .zip do Report a problem (só as linhas de rede do console do CS2,
// IPv6 globais e nomes de Wi-Fi tapados), o aviso das estatísticas com o sinal de 5 minutos, as tabelas de serviços do README e do
// PRIVACY, a lista de ficheiros do .zip no TELEMETRY e o que o site guarda no browser. IPs de documentação.
static class PrivacidadeZipTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] rel) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(rel).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        // ---- O console do CS2 no .zip: só as linhas de rede do motor
        var console = string.Join("\r\n",
            "12/04 16:06:20 [Client] CL:  Connected to '203.0.113.20:27015'",
            "12/04 16:06:21  [ALL] OutroJogador: segredo do chat",
            "12/04 16:06:22 [Server] SV:  Sending full update to client JogadorLocal (reason:  initial update)",
            "12/04 16:06:23 [SignonState] Client 0 'JogadorDois' signon state SIGNONSTATE_FULL",
            "OutroJogador connected.",
            "12/04 16:06:24 [NetSteamConn] Closing Steam Net Connection on socket 'client' to 203.0.113.20:27015, handle #1 (1002)",
            "12/04 16:06:25 [Client] Disconnecting from server: NETWORK_DISCONNECT_EXITING",
            "");
        var only = Report.ConsoleNetworkOnly(console);
        check("Zip: o console do CS2 fica só com as linhas de rede do motor",
            only.Contains("[Client] CL:  Connected to '203.0.113.20:27015'") && only.Contains("[NetSteamConn] Closing Steam Net Connection")
            && only.Contains("NETWORK_DISCONNECT_EXITING"), only);
        check("Zip: sem chat nem nomes de outros jogadores do console",
            !only.Contains("OutroJogador") && !only.Contains("segredo") && !only.Contains("JogadorLocal") && !only.Contains("JogadorDois"), only);
        check("Zip: a 1.ª linha do console diz quantas linhas ficaram de fora", only.StartsWith("(Only CS2's network lines are kept here: 4 other lines left out", StringComparison.Ordinal), only);
        check("Zip: console vazio não parte", Report.ConsoleNetworkOnly(null).Contains("0 other lines") && Report.ConsoleNetworkOnly("").Contains("0 other lines"), "");

        var tmp = Path.Combine(Path.GetTempPath(), "srt-privzip-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var consoleFile = Path.Combine(tmp, "console.log");
            File.WriteAllText(consoleFile, console);
            var bytes = Report.Build("Pickroute test\n", "{ }", null, consoleFile, new[] { "198.51.100.7" });
            using var z = new ZipArchive(new MemoryStream(bytes));
            var inZip = new StreamReader(z.GetEntry("cs2/console.log")!.Open()).ReadToEnd();
            check("Zip: o .zip (Save bug report e Report a problem) leva o console já filtrado",
                inZip.Contains("NETWORK_DISCONNECT_EXITING") && !inZip.Contains("OutroJogador") && !inZip.Contains("segredo"), inZip);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // ---- IPv6 globais e nomes de Wi-Fi
        var v6 = Report.Clean("home 2001:db8:85a3::8a2e:370:7334 and 2a02:1:2:3:4:5:6:7 link fe80::1%12 loop ::1 at 12:30:45 mac 00:1a:2b:3c:4d:5e",
            Array.Empty<string>(), Array.Empty<string>());
        check("Zip: IPv6 globais tapados (2000::/3)", !v6.Contains("2001:db8") && !v6.Contains("2a02:") && v6.Split("global-ipv6").Length == 3, v6);
        check("Zip: link-local, ::1 e horas ficam", v6.Contains("fe80::1%12") && v6.Contains("::1") && v6.Contains("12:30:45"), v6);
        check("Zip: limpar duas vezes dá o mesmo", Report.Clean(v6, Array.Empty<string>(), Array.Empty<string>()) == v6, "");
        check("Zip: now.txt diz se está em Wi-Fi, nunca o nome da rede",
            Report.WifiOf("Casa Exemplo") == " · Wi-Fi (hidden)" && Report.WifiOf(null) == " · Wi-Fi -" && Report.WifiOf("") == " · Wi-Fi -", Report.WifiOf("Casa Exemplo"));
        var rep = Read("src", "Views", "MainWindow.Report.cs");
        check("Zip: a linha dos adaptadores usa Report.WifiOf e não escreve o SSID", rep.Contains("Report.WifiOf(a.Ssid)") && !rep.Contains("\" · Wi-Fi \" + (a.Ssid"), "");

        // ---- O .zip esconde o sítio como o relatório de erro: OneDrive da organização, \\servidor, SID, credenciais num URL,
        // nomes .local/.lan/.corp, o nome deste PC e do domínio
        string C(string s) => Report.Clean(s, Array.Empty<string>(), Array.Empty<string>());
        var od = C(@"12:00:00 OK  Bug report saved: C:\Users\Outra\OneDrive - Contoso Lda\Desktop\Pickroute-diagnostics.zip");
        check("Zip: o nome da organização do OneDrive sai", !od.Contains("Contoso") && od.Contains("OneDrive - (hidden)") && od.Contains("Pickroute-diagnostics.zip"), od);
        var unc = C(@"Bug report saved: \\NAS-EXEMPLO\partilha\a.zip");
        check("Zip: o servidor de uma partilha de rede sai", !unc.Contains("NAS-EXEMPLO") && unc.Contains(@"\\(hidden)\partilha"), unc);
        var json = C("{ \"Cs2Path\": \"C:\\\\Program Files (x86)\\\\Steam\\\\steamapps\" }");
        check("Zip: os caminhos escapados do settings.json ficam inteiros", json.Contains("C:\\\\Program Files (x86)\\\\Steam\\\\steamapps"), json);
        var jsonUnc = C("{ \"LastBackupFile\": \"\\\\\\\\NAS-EXEMPLO\\\\partilha\\\\a.zip\" }");
        check("Zip: uma partilha de rede no settings.json (escapada) também sai", !jsonUnc.Contains("NAS-EXEMPLO") && jsonUnc.Contains("partilha"), jsonUnc);
        var lineUnc = C("x\n\\\\NAS-EXEMPLO\\partilha");
        check("Zip: e no início de uma linha", !lineUnc.Contains("NAS-EXEMPLO"), lineUnc);
        // the user and password in the link built in parts, so the file itself doesn't read as one
        var misc = C("sid S-1-5-21-111-222-333-1001 url https://" + string.Join(":", "joao", "segredo") + "@example.com/x host nas-casa.local and srv.corp");
        check("Zip: SID, credenciais num URL e nomes .local/.corp saem",
            !misc.Contains("S-1-5-21-111") && !misc.Contains("segredo") && !misc.Contains("nas-casa") && !misc.Contains("srv.corp") && misc.Contains("example.com"), misc);
        var pc = Environment.MachineName;
        if (pc.Length >= 3) check("Zip: o nome deste PC sai", !C("PC " + pc + " here").Contains(pc), "");

        // ---- O aviso das estatísticas: o sinal ao vivo, nas 7 línguas. Desde a 1.2.0 sai de 15 em 15 minutos (era de 5 em 5)
        var tel = Read("src", "Core", "Telemetry.cs");
        const string shortKey = "If you choose to send usage stats, Pickroute sends them when it opens and closes and every 30 minutes while it's open, with a short signal of what is on every 15 minutes, so bugs get found and fixed. You can turn them off here or any time in Settings.";
        const string listKey = "•  the mode, how the phone is connected, minutes the app was open and on each screen, and every 15 minutes while it's open what is on (screen, CS2 open, protection on)";
        check("Aviso: o texto curto e a lista dizem o sinal de 15 minutos", tel.Contains(shortKey) && tel.Contains(listKey) && !tel.Contains("every few minutes"), "");
        foreach (var l in new[] { "de", "es", "pl", "pt-BR", "ru", "tr" })
        {
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Lang", l + ".json"))!;
            check($"Aviso {l}: o texto curto e a lista têm o 15", t.TryGetValue(shortKey, out var s) && s.Contains("15") && t.TryGetValue(listKey, out var li) && li.Contains("15"), l);
        }

        // ---- O formulário diz o que fica no .zip
        var xaml = Read("src", "MainWindow.xaml");
        check("Formulário: diz que vão as linhas de rede do CS2 e que outros IPs ficam",
            xaml.Contains("CS2's network lines. Your home IP, API key, usernames and Steam names are taken out. Other IPs a bug report needs (the phone's, servers') stay."), "");

        // ---- Docs: as tabelas de serviços e a lista do .zip
        var readme = Read("README.md");
        var a = readme.IndexOf("<summary><b>The services it talks to", StringComparison.Ordinal);
        var table = a < 0 ? "" : readme[a..readme.IndexOf("</details>", a, StringComparison.Ordinal)];
        foreach (var must in new[] { "catbox.moe", "sepd0x.github.io", "Report a problem", "Did Pickroute work on this phone" })
            check("README: a tabela de serviços tem " + must, table.Contains(must), "");
        var privacy = Read("docs", "PRIVACY-AND-SECURITY.md");
        var rows = privacy.Split('\n').Where(r => r.StartsWith("| ", StringComparison.Ordinal)).ToList();
        foreach (var must in new[] { "catbox.moe", "sepd0x.github.io", "| Report a problem", "| Did Pickroute work on this phone" })
            check("PRIVACY: a tabela de serviços tem " + must.TrimStart('|', ' '), rows.Any(r => r.Contains(must)), "");
        check("PRIVACY: o Report a problem avisa dos IPs de casa antigos", privacy.Contains("your current home IP") && privacy.Contains("older log lines can still hold a home IP you had before"), "");
        var telemetry = Read("docs", "TELEMETRY.md");
        var names = Regex.Matches(Read("src", "Core", "Report.cs"), @"Add(?:Text|Tail)\(""([^""]+)""").Select(m => m.Groups[1].Value)
            .Where(n => !n.EndsWith('/')).ToList();   // "app/" + AppIds.Files..., "steam/" + the file's name: checked below by name
        check("TELEMETRY: o .zip tem ficheiros conhecidos", names.Count >= 5, string.Join(", ", names));
        foreach (var n in names) check("TELEMETRY: a lista do .zip tem " + n, telemetry.Contains("`" + n + "`"), "");
        check("TELEMETRY: o settings.json e os ficheiros da app também estão", telemetry.Contains("`settings.json`") && telemetry.Contains("`app/servers.json`")
            && telemetry.Contains("`app/owned.json`") && telemetry.Contains("`steam/connection_log*.txt`"), "");

        // ---- O site: cada nome guardado no browser está no README
        var keys = new HashSet<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Repo, "site"), "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".html", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal)))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"(?:local|session)Storage\.(?:get|set)Item\('([^']+)'"))
                keys.Add(m.Groups[1].Value);
        check("Site: encontrou o que guarda no browser", keys.Contains("cs2-lang") && keys.Contains("cs2-3d-auto"), string.Join(", ", keys));
        foreach (var k in keys) check("README: o que o site guarda no browser inclui " + k, readme.Contains("`" + k + "`"), "");
    }
}
