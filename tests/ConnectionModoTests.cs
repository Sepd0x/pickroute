using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Connection: the connection mode apart from the protection. The modes in 2 x 2 cards with one line each (the long text in a "?"),
// the Leak protection card on the right with CS2 only through the phone, Keep changing under Change IP, and the server Game only
// blocked, said on the page with Add to my servers. Turn off protection stays in the row of buttons.
static class ConnectionModoTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var page = xaml[xaml.IndexOf("x:Name=\"PageNet\"")..xaml.IndexOf("x:Name=\"PageServers\"")];

        // the modes: 4 cards in 2 x 2, a short line each, the long text of today in the "?" (nothing of it lost)
        var grid = Regex.Match(page, "<UniformGrid Columns=\"2\"[\\s\\S]*?</UniformGrid>").Value;
        check("Connection: os 4 modos em cartões 2 x 2, pela ordem de antes",
            Regex.Matches(grid, "<RadioButton x:Name=\"(\\w+)\"").Select(m => m.Groups[1].Value).SequenceEqual(new[] { "ModeServers", "ModeGame", "ModeAll", "ModeHome" }), "");
        check("Connection: cada modo tem uma linha só e o texto longo de hoje no ?",
            grid.Contains("Text=\"Only servers on your list. Unlisted servers are blocked.\"") && grid.Contains("Text=\"Any server. More mobile data.\"")
            && grid.Contains("Text=\"Everything. The most mobile data.\"") && grid.Contains("Text=\"Home connection. Not protected.\" Style=\"{StaticResource ModeSub}\" Foreground=\"{StaticResource Warn}\"")
            && Regex.Matches(grid, "Style=\"\\{StaticResource ModeHelp\\}\" ToolTip=\"").Count == 4
            && grid.Contains("ToolTip=\"CS2, Steam and the servers on your Servers page. Other servers are blocked while")
            && grid.Contains("ToolTip=\"You can join any server, not only the ones on your Servers page.")
            && grid.Contains("ToolTip=\"Not protected: servers see your home IP and there is no Change IP."), "");
        check("Connection: Steam through the phone continua por baixo dos modos, e o Page settings abre no Mobile data",
            page.IndexOf("x:Name=\"SteamEgressConn\"") > page.IndexOf("</UniformGrid>") && page.Contains("Tag=\"Mobile data\" Click=\"NetSettingsGroup_Click\""), "");

        // Leak protection: apart, on the right, the same setting as Page settings > Protection
        var card = Regex.Match(page, "<Border x:Name=\"LeakCard\"[\\s\\S]*?\n                                    </Border>").Value;
        check("Connection: o Checks primeiro na coluna da direita, o Leak protection por baixo sem contorno (uma linha por cima, como o Phone) e a frase num ?",
            card.Length > 0 && page.IndexOf("Header=\"Checks\"") > page.IndexOf("x:Name=\"NetRight\"") && page.IndexOf("x:Name=\"LeakCard\"") > page.IndexOf("Header=\"Checks\"")
            && page.IndexOf("x:Name=\"LeakCard\"") < page.IndexOf("x:Name=\"PhoneGroup\"") && card.Contains("BorderThickness=\"0,1,0,0\"") && !card.Contains("CornerRadius")
            && card.Contains("Style=\"{StaticResource ModeHelp}\"") && card.Contains("ToolTip=\"What happens if the phone disconnects. What goes through it is up to the mode.\""), "");
        check("Bloqueado: o Checks só conta os bloqueados que a faixa não mostra (um bloqueio não se diz três vezes)",
            MainWindow.ChecksBlockedCount(new[] { "203.0.113.40:27015" }, "203.0.113.40:27015") == 0
            && MainWindow.ChecksBlockedCount(new[] { "203.0.113.40:27015", "203.0.113.41:27015" }, "203.0.113.40:27015") == 1
            && MainWindow.ChecksBlockedCount(new[] { "203.0.113.40:27015" }, null) == 1, "");
        check("Connection: o cartão tem CS2 only through the phone (a mesma definição) e o Advanced abre o Protection no painel",
            card.Contains("x:Name=\"LockCs2Conn\"") && card.Contains("Click=\"LockCs2Conn_Click\"") && card.Contains("Tag=\"Protection\" Click=\"NetSettingsGroup_Click\"")
            && Src("Views", "MainWindow.ConnectionCards.cs").Contains("LockCs2Box.IsChecked = LockCs2Conn.IsChecked == true;")
            && Src("Views", "MainWindow.Settings.cs").Contains("SyncConnectionCards();"), "");
        check("Connection: Turn off protection fica na linha dos botões (não foi para o cartão)",
            Regex.Match(page, "<DockPanel x:Name=\"ActionRow\"[\\s\\S]*?</DockPanel>").Value.Contains("x:Name=\"TurnOffBtn\"") && !card.Contains("Turn off protection"), "");
        check("Connection: o estado do cartão diz o que a proteção faz agora",
            MainWindow.LeakStateOf(true, false) == ("On for CS2", MainWindow.LeakTone.Good) && MainWindow.LeakStateOf(false, false) == ("Off", MainWindow.LeakTone.Muted)
            && MainWindow.LeakStateOf(false, true) == ("Off: no phone", MainWindow.LeakTone.Warn), "");

        // Keep changing under Change IP
        var row = Regex.Match(page, "<DockPanel x:Name=\"New16Row\"[\\s\\S]*?</DockPanel>").Value;
        check("Connection: Keep changing until the IP is in a new range por baixo do Change IP, a mesma definição do painel",
            row.Contains("x:Name=\"New16Conn\"") && row.Contains("Visibility=\"{Binding Visibility, ElementName=ChangeIpBtn}\"")
            && page.IndexOf("x:Name=\"New16Row\"") > page.IndexOf("x:Name=\"ActionRow\"") && page.IndexOf("x:Name=\"New16Row\"") < page.IndexOf("x:Name=\"ModeGroup\"")
            && Src("Views", "MainWindow.ConnectionCards.cs").Contains("New16Box.IsChecked = New16Conn.IsChecked == true;"), "");

        // the server Game only blocked
        string[] listed = ["198.51.100.7:27015"];
        check("Bloqueado: conta só em Game only com proteção e CS2 only through the phone, e um servidor fora da lista",
            MainWindow.BlockedByGameOnly("203.0.113.40:27015", listed, "servers", false, false, true, true)
            && !MainWindow.BlockedByGameOnly("198.51.100.7:27015", listed, "servers", false, false, true, true)
            && !MainWindow.BlockedByGameOnly("203.0.113.40:27015", listed, "servers", true, false, true, true)
            && !MainWindow.BlockedByGameOnly("203.0.113.40:27015", listed, "all", false, false, true, true)
            && !MainWindow.BlockedByGameOnly("203.0.113.40:27015", listed, "servers", false, true, true, true)
            && !MainWindow.BlockedByGameOnly("203.0.113.40:27015", listed, "servers", false, false, false, true)
            && !MainWindow.BlockedByGameOnly("203.0.113.40:27015", listed, "servers", false, false, true, false)
            && !MainWindow.BlockedByGameOnly(null, listed, "servers", false, false, true, true), "");
        check("Bloqueado: o cartão diz '1 blocked' e o Checks '1 server blocked by Game only'",
            MainWindow.BlockedCardText(1) == "1 blocked" && MainWindow.BlockedCardText(0) == "" && MainWindow.BlockedCheckText(1) == "1 server blocked by Game only"
            && MainWindow.BlockedCheckText(2) == "2 servers blocked by Game only", "");
        check("Bloqueado: o Change mode oferece só os modos que o deixavam entrar",
            MainWindow.ModesThatLetIn.Select(m => (m.Mode, m.Game)).SequenceEqual(new[] { ("servers", true), ("all", false) }), "");
        var strip = Regex.Match(page, "<Border x:Name=\"BlockedStrip\"[\\s\\S]*?\n                            </Border>").Value;
        check("Bloqueado: a faixa âmbar no topo da Connection, fechada, com Add to my servers (azul), Change mode e Not now",
            strip.Contains("Visibility=\"Collapsed\"") && strip.Contains("Background=\"{StaticResource WarnSoft}\"")
            && strip.Contains("x:Name=\"BlockedAddBtn\" Style=\"{StaticResource Primary}\"") && strip.Contains("Content=\"Change mode\"") && strip.Contains("Content=\"Not now\"")
            && page.IndexOf("x:Name=\"BlockedStrip\"") < page.IndexOf("x:Name=\"NetLeft\""), "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        var blocked = Src("Views", "MainWindow.Blocked.cs");
        check("Bloqueado: vem da linha de ligação do console.log e, bloqueado, não diz 'You joined' nem oferece partilhar",
            Regex.IsMatch(kick, @"if \(!NoteBlocked\(_consoleServer\)\)\s*\{\s*OfferAddJoined\(_consoleServer\);\s*OfferShareAfterJoin\(_consoleServer\);\s*\}"), "");
        // Regions: "no answer" was cut in the ping's 56 px (and is longer in pt-BR, es, ru); it takes the bar's room too
        check("Regions: 'no answer' ocupa também o sítio da barra, a barra e a palavra do teste saem, e por baixo do rato dá lugar ao Only this region",
            new RegionItem { PingMs = -1 }.NoPing && !new RegionItem { PingMs = 24 }.NoPing && !new RegionItem { PingMs = -2 }.NoPing
            && Regex.IsMatch(xaml, "<DataTrigger Binding=\"\\{Binding NoPing\\}\" Value=\"True\">\\s*<Setter TargetName=\"ping\" Property=\"Grid.Column\" Value=\"5\"/>\\s*<Setter TargetName=\"ping\" Property=\"Grid.ColumnSpan\" Value=\"2\"/>")
            && xaml.Contains("<Setter TargetName=\"bar\" Property=\"Visibility\" Value=\"Hidden\"/>") && xaml.Contains("<Setter TargetName=\"qual\" Property=\"Visibility\" Value=\"Collapsed\"/>")
            && Regex.Matches(xaml, "<Condition Binding=\"\\{Binding NoPing\\}\" Value=\"True\"/>").Count == 2, "");
        var t0 = new DateTime(2026, 12, 4, 20, 0, 0);
        check("Bloqueado: o evento de entrada da consola (OnCs2JoinedServer) faz o mesmo que a linha do console.log, e os dois juntos contam uma vez",
            Regex.IsMatch(blocked, @"void OnCs2JoinedServer\(string key\) => NoteBlocked\(key\);")
            && MainWindow.SameBlock("203.0.113.40:27015", "203.0.113.40:27015", t0, t0.AddSeconds(5))
            && MainWindow.SameBlock("203.0.113.40:27015", "203.0.113.40:27015", t0, t0.AddSeconds(40))
            && !MainWindow.SameBlock("203.0.113.40:27015", "203.0.113.40:27015", t0, t0.AddSeconds(70))
            && !MainWindow.SameBlock("203.0.113.41:27015", "203.0.113.40:27015", t0, t0.AddSeconds(5))
            && !MainWindow.SameBlock("203.0.113.40:27015", null, null, t0), "");
        // The console's join event is hooked up: the join (map null) checks the block, the map said later doesn't count again
        var win = Src("MainWindow.xaml.cs");
        // o mapa (map != null) vai só às automações (OnAutoMap): o bloqueio continua a ver só a entrada
        check("Bloqueado: o Cs2Console.Joined está ligado ao OnCs2JoinedServer (só a entrada, sem o mapa) e solto ao fechar",
            win.Contains("Cs2Console.Joined += OnCs2Joined;") && Src("Views", "MainWindow.Window.cs").Contains("Cs2Console.Joined -= OnCs2Joined;")
            && blocked.Contains("void OnCs2Joined(string key, string map) { if (map == null) OnCs2JoinedServer(key); else OnAutoMap(key, map); }"), "");
        // A block may stop CS2 before "Connected to '…'": the try ("Connecting to", then the Steam connection closing) counts too.
        // The "Closing Steam Net Connection" line has the format of a real console.log; the others are the likely shape. A documentation IP.
        string[] blockedTry =
        {
            "12/04 21:10:02 [Client] Connecting to 203.0.113.40:27015",
            "12/04 21:10:22 [SteamNetSockets] [#2210 UDP 203.0.113.40:27015] problem detected locally (4002): Timed out attempting to connect",
            "12/04 21:10:22 [NetSteamConn] Closing Steam Net Connection on socket 'client' to 203.0.113.40:27015, handle #2210 (2003 NETWORK_DISCONNECT_CONNECT_REQUEST_TIMEDOUT)",
            "12/04 21:10:22 [Client] Disconnected from server: NETWORK_DISCONNECT_CONNECT_REQUEST_TIMEDOUT",
            "12/04 21:10:23 [Client] CL:  Connected to 'loopback:1'",
        };
        var jw = new JoinWatch();
        var tries = blockedTry.Select(Cs2Console.TriedServer).Where(s => s != null).ToList();
        check("Bloqueado: sem 'Connected to' (o bloqueio pára o CS2 antes), a tentativa ainda dá o servidor, uma vez por tentativa",
            blockedTry.All(l => jw.Feed(l) == null) && tries.Count == 2 && tries.All(s => s == "203.0.113.40:27015")
            && MainWindow.SameBlock(tries[1], tries[0], t0, t0.AddSeconds(20))
            && kick.Contains("if (Cs2Console.TriedServer(line) is string tried) NoteBlocked(tried);"), "");
        check("Bloqueado: 'Connected to' também passa pelo evento e pela linha, e a tentativa não lê loopback nem a Valve",
            new JoinWatch().Feed("[Client] CL:  Connected to '203.0.113.40:27015'") is ("203.0.113.40:27015", null)
            && Cs2Console.TriedServer("[NetSteamConn] Closing Steam Net Connection on socket 'client' to loopback:1, handle #1 (0 (null))") == null
            && Cs2Console.TriedServer("[Client] CL:  Connected to '=[A:1:4005189648:51168]'") == null
            && Cs2Console.TriedServer("[Client] Connecting to 203.0.113.40:270150") == null
            && Cs2Console.TriedServer("[Client] Connecting to '198.51.100.7:27016'") == "198.51.100.7:27016"
            && Cs2Console.TriedServer("Connecting to 198.51.100.7:27016") == null, "");
        check("Bloqueado: a tentativa só conta nas linhas do motor, nunca no chat (que qualquer jogador escreve)",
            Cs2Console.TriedServer("12/04 21:10:02 [All] Player: [Client] Connecting to 203.0.113.9:27015") == null
            && Cs2Console.TriedServer("12/04 21:10:02 [Chat] x: Closing Steam Net Connection on socket 'client' to 203.0.113.9:27015") == null
            && Cs2Console.TriedServer("[All] [NetSteamConn] Closing Steam Net Connection on socket 'client' to 203.0.113.9:27015") == null, "");

        // Hide usernames: the hotspot's name on Connection (the list, the page's subtitle, the line under the list) as in Checks
        var prot = Src("Views", "MainWindow.Protection.cs");
        check("Hide usernames: o nome do hotspot sai da lista da ligação, do subtítulo e da linha por baixo",
            MainWindow.NetShown("Casa 5G", true) == SRT.Core.Rec.Mask && MainWindow.NetShown("Casa 5G", false) == "Casa 5G" && MainWindow.NetShown(null, true) == null
            && prot.Contains("Loc.F(\"Wi-Fi hotspot · {0}\", a.Id == _s.EgressAdapterId && _s.EgressSsid != null ? NetShown(_s.EgressSsid) : a.Ssid != null ? NetShown(a.Ssid) : a.Name)")
            && prot.Contains("Loc.F(\"Hotspot · {0} (disconnected)\", NetShown(_s.EgressSsid))") && prot.Contains("a.Ssid != null ? NetShown(a.Ssid) : Loc.T(\"no network\")")
            && prot.Contains("Loc.F(\"Only valid on the hotspot \\\"{0}\\\"\", NetShown(_s.EgressSsid))")
            && prot.Contains("var egressLine = ChecksView.Hidden(") && prot.Contains("+ \"|\" + HideLogins;")
            && Src("Views", "MainWindow.Recording.cs").Contains("RemaskEgress();"), "");
        check("Bloqueado: nada se junta sozinho; depois do Add diz que a rota está pronta",
            Regex.Matches(blocked, "AddFromText\\(").Count == 1 && Regex.IsMatch(blocked, "void BlockedAdd_Click[\\s\\S]*?await AddFromText\\(server\\);")
            && blocked.Contains("Loc.T(\"The route is ready: join it again in CS2.\")"), "");
    }
}
