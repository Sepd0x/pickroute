using System.IO;
using SRT;
using SRT.Core;

// Bugs lógicos achados no uso real e na varredura por áreas: um teste por correção.
static class BugsLogicosTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
        var servers = Src("Views", "MainWindow.Servers.cs");
        var phone = Src("Views", "MainWindow.Phone.cs");

        // O IP novo, já gravado como "detected" pela verificação que corre quando o telemóvel volta, não conta como faixa repetida dele próprio
        check("A faixa não se compara com o próprio IP novo", MainWindow.RangeSeen("203.0.113.7", ["203.0.113.7"]) == null, MainWindow.RangeSeen("203.0.113.7", ["203.0.113.7"]) ?? "");
        check("A faixa ainda apanha outro IP do mesmo /16", MainWindow.RangeSeen("203.0.113.7", ["203.0.113.7", "203.0.113.200"]) == "203.0.113.200", "");
        check("Faixa nova continua nova", MainWindow.RangeSeen("203.0.113.7", ["198.51.100.4"]) == null && MainWindow.RangeSeen("203.0.113.7", null) == null, "");
        check("O RangeNote usa a regra sem o próprio IP", phone.Contains("var seen = RangeSeen(ip, _history.Select(h => h.Ip));"), "");

        // Esperar vaga: entrar noutro servidor acaba a espera, e um comando a correr não a faz desistir
        check("Entrar noutro servidor acaba a espera pela vaga", MainWindow.SlotWaitEnds("198.51.100.1:27001", "198.51.100.1:27002") == "198.51.100.1:27001", "");
        check("Sem espera não há nada para acabar", MainWindow.SlotWaitEnds(null, "198.51.100.1:27002") == null, "");
        check("O JoinStarted acaba a espera", servers.Contains("if (SlotWaitEnds(_slotServer?.Key, s.Key) is string waited)"), "");
        check("Com um comando a correr a espera continua", MainWindow.SlotKeepsWaiting(autoOn: true, busy: true, dialogOpen: false), "");
        check("Com uma pergunta aberta não fica à espera calada", !MainWindow.SlotKeepsWaiting(true, true, true) && !MainWindow.SlotKeepsWaiting(true, false, false) && !MainWindow.SlotKeepsWaiting(false, true, false), "");
        check("A vaga usa a regra antes de desistir", servers.IndexOf("if (SlotKeepsWaiting(auto, CommandBusy", StringComparison.Ordinal) is var k and > 0
            && k < servers.IndexOf("if (SlotAutoJoins(auto, CommandBusy", StringComparison.Ordinal), "");

        // Remove: as pastas desempacotadas de cada versão vão inteiras ou ficam inteiras (uma DLL por carregar apagada fazia o WPF
        // fechar com DllNotFoundException)
        var root = Path.Combine(Path.GetTempPath(), "pr-bugs-" + Guid.NewGuid().ToString("N")[..8]);
        var v1 = Path.Combine(root, "net", "Pickroute", "v1");
        var v2 = Path.Combine(root, "net", "Pickroute", "v2");
        Directory.CreateDirectory(v1); Directory.CreateDirectory(v2);
        File.WriteAllText(Path.Combine(v1, "a.dll"), "a"); File.WriteAllText(Path.Combine(v1, "b.dll"), "b");
        File.WriteAllText(Path.Combine(v2, "c.dll"), "c");
        var left = new Uninstall.Leftovers();
        // UnpackedInUse directly: RemoveTree run as admin (as on CI) leaves alone a temp folder that isn't admin-only, on purpose
        using (new FileStream(Path.Combine(v1, "a.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Uninstall.UnpackedInUse(root, left);
        check("A pasta em uso fica inteira (a DLL por carregar não é apagada)", File.Exists(Path.Combine(v1, "a.dll")) && File.Exists(Path.Combine(v1, "b.dll")), "");
        check("O que ficou vai para depois de fechar", left.Files.Any(f => f.EndsWith("b.dll")) && left.Files.Any(f => f.EndsWith("a.dll")) && left.Dirs.Any(d => d.EndsWith("v1")), string.Join(";", left.Files));
        check("A pasta livre de outra versão vai inteira", !Directory.Exists(v2), "");
        try { SRT.Program.DeleteTree(root); } catch { }

        // Atualizar e Remove não correm um por baixo do outro
        var update = Src("Views", "MainWindow.Update.cs");
        check("O Update não arranca durante o Remove", update.Contains("if (_updating || _removing) return;") && update.Contains("if (_removing) { Log.Info($\"Update {r.Version} not installed"), "");
        check("O Remove não arranca durante o Update", Src("Views", "MainWindow.Tray.cs").Contains("if (_updating) { Toast(Loc.T(\"An update is installing"), "");

        // servers.json com uma entrada null não impede a app de abrir
        check("Entradas null da lista de servidores saem antes das contagens", servers.IndexOf("list = list.Where(s => s != null).ToList();", StringComparison.Ordinal) is var n and > 0
            && n < servers.IndexOf("var bad = list.Where(s => !ValidIp(s.Ip))", StringComparison.Ordinal), "");

        // loginusers.vdf lido a meio da escrita do Steam não passa por lista completa
        const string full = "\"users\"\n{\n\t\"76561197960265729\"\n\t{\n\t\t\"AccountName\"\t\t\"a\\\\b}\"\n\t}\n\t\"76561197960265730\"\n\t{\n\t\t\"AccountName\"\t\t\"c\"\n\t}\n}\n";
        check("O ficheiro inteiro lê-se", Steam.Complete(full) && Steam.ParseAccounts(full).Count == 2, "");
        check("Cortado a meio não conta", !Steam.Complete(full[..full.IndexOf("\"c\"", StringComparison.Ordinal)]) && !Steam.Complete("") && !Steam.Complete("\"users\""), "");
        // Marca de ban sem nome ganha o nome quando o servidor responde (deixa de apanhar outra comunidade no mesmo IP)
        var bans = new Dictionary<string, ServerBan> { ["198.51.100.9:27015"] = new ServerBan { At = DateTime.Now }, ["198.51.100.9:27016"] = new ServerBan { At = DateTime.Now, Name = "[A] Um" } };
        var filled = MainWindow.FillBanNames(bans, [("198.51.100.9:27015", "[B] Outro #1"), ("198.51.100.9:27016", "[A] Novo"), ("198.51.100.9:27017", null)]);
        check("A marca sem nome fica com o nome do servidor", filled == 1 && bans["198.51.100.9:27015"].Name == "[B] Outro #1" && bans["198.51.100.9:27016"].Name == "[A] Um", filled.ToString());
        check("Com nome, já não conta noutra comunidade do mesmo IP", !ServerNetwork.Same("198.51.100.9:27015", "[B] Outro #1", null, "198.51.100.9:27030", "[C] Terceira #2", null), "");
        check("Sem marcas não rebenta", MainWindow.FillBanNames(null, []) == 0, "");

        // Chat no formato de um plugin não é uma entrada de jogador marcado
        var bob = new SeenPlayer("AdminBob", "Staff");
        check("Chat de plugin com o nome não dispara", MainWindow.ConsoleJoin("11/06 21:43:13 [VIP] Bob: is AdminBob connected?", [bob]) == null
            && MainWindow.ConsoleJoin("11/06 21:43:13 Bob : AdminBob joined", [bob]) == null, "");
        check("A entrada dita pelo servidor continua a disparar", MainWindow.ConsoleJoin("11/06 21:43:13 [SM] AdminBob connected", [bob]) == bob
            && MainWindow.ConsoleJoin("AdminBob has joined the game", [bob]) == bob, "");

        // O tentar outra vez num servidor cheio não tira ninguém de um jogo da Valve
        var kick = Src("Views", "MainWindow.Kick.cs");
        check("Jogo da Valve acaba o tentar do servidor cheio", kick.Contains("|| (_fullServer != null && _kicks.OnValve)) _fullServer = null;")
            && kick.Contains("if (_fullServer == s.Key && !_kicks.OnValve && Steam.Cs2Running"), "");

        // Change IP: Cancel numa tentativa seguinte não dá como novo o IP da anterior
        var run = Src("Core", "Phone", "IpChangeRun.cs");
        check("Cada ciclo esquece o IP da tentativa anterior", run.IndexOf("got = null;\n            var (err, used) = await ops.Cycle(how, ct);", StringComparison.Ordinal) > 0, "");
        check("Desligar o Wi-Fi do telemóvel espera pelo Change IP", phone.Contains("if (IpChanging) { Toast(WifiBusyText, Tone.Warn); return; }") && phone.Contains("case PhoneStep.WifiOn when IpChanging:"), "");

        // Turn on que acaba depois de um Turn off não diz "ligada" nem abre o Phone setup
        var prot = Src("Views", "MainWindow.Protection.cs");
        check("Turn on pára se a proteção foi desligada a meio", prot.IndexOf("if (!_protOn) { Log.Info(\"Turn on protection stopped", StringComparison.Ordinal) is var t and > 0
            && t < prot.IndexOf("Log.Ok(\"Protection turned on.\");\n        _ = RefreshPublicIps();", StringComparison.Ordinal)
            && prot.Contains("if (CommandCancelled || !_protOn) return;"), "");

        // Achado 23: Join anyway num servidor que aparece cheio vai como opção de arranque do CS2 (o steam://connect ficava no Game Info do Steam)
        check("Cheio vai pelo rungame com +connect", MainWindow.ConnectUrl("198.51.100.1:27001", full: true) == "steam://rungame/730/76561202255233023/+connect%20198.51.100.1:27001", "");
        check("Com lugar continua o steam://connect", MainWindow.ConnectUrl("198.51.100.1:27001", full: false) == "steam://connect/198.51.100.1:27001", "");
        check("Nenhum steam://connect fica fora da regra", !servers.Contains("Steam.OpenUrl($\"steam://connect/{s.Key}\")"), "");
        // Só depois das mesmas verificações de proteção e rede do caminho antigo (entrar sem proteção mostra o IP de casa e dá ban)
        var open = servers.IndexOf("Steam.OpenUrl(ConnectUrl(s.Key, full));\n            JoinStarted(s);", StringComparison.Ordinal);
        check("Com o CS2 aberto o rungame sai depois da proteção, do IP banido e da rota",
            open > 0 && new[] { "if (!_protOn && !OnHome)", "if (!OnHome && (_distrust || _cDiff.Ok == false))", "if (!OnHome && s.Protected != true && !fullOk)",
                "if (IpBanOn(s) is { } ib && !await LeaveBannedIp(s, ib)) return false;", "if (ProtectionChanged(OnHome, _protOn, _distrust))" }
                .All(g => servers.IndexOf(g, StringComparison.Ordinal) is var i and > 0 && i < open), "");
        var menuOpen = servers.LastIndexOf("Steam.OpenUrl(ConnectUrl(s.Key, full));", StringComparison.Ordinal);
        check("Com o CS2 fechado o rungame sai depois de rever a proteção", menuOpen > open
            && servers.LastIndexOf("if (!OnHome && (!_protOn || _distrust)) { Log.Warn($\"Not joining {s.Key}: protection changed while CS2 was opening.", menuOpen, StringComparison.Ordinal) > 0, "");
        check("O tentar de 15 s passa pelo mesmo Join com as verificações", kick.Contains("await Join(s, fromSlotWait: true, full: true);"), "");
        check("O connect copiado avisa com a proteção desligada", MainWindow.JoinAnywayTip("X", copied: true, protectionOff: true).Contains("Protection is off")
            && !MainWindow.JoinAnywayTip("X", true, false).Contains("Protection is off") && MainWindow.Cs2ConsoleConnect("198.51.100.1:27001") == "connect 198.51.100.1:27001", "");

        check("O ReadAccounts recusa o ficheiro por acabar",Src("Core", "Steam", "SteamAccounts.cs").Contains("if (!Complete(text)) throw new InvalidDataException("), "");
    }
}
