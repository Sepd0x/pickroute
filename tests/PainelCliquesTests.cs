using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;
using SRT;
using SRT.Core;

// O que as estatísticas de uma semana mostraram: o Refresh all clicado três vezes seguidas com a lista vazia, cliques que
// funcionavam e contavam como sem efeito (o mostrador das regiões, a pesquisa no topo, a sombra dos painéis), o IP grande que
// não copiava, o fim dos nomes à volta do mostrador, e o aviso de atualização que só dizia onde carregar.
static class PainelCliquesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Refresh(check);
        Atualizacao(check);
        Cliques(check);
    }

    static void Refresh(Action<string, bool, string> check)
    {
        var none = MainWindow.RefreshNothingText(0);
        check("Servers: sem servidores o Refresh diz como juntar um", none != null && none.Contains("IP:port") && MainWindow.RefreshNothingText(3) == null, none ?? "");
        check("Servers: o Refresh a correr diz que está a atualizar", MainWindow.RefreshLabel(0, false, busy: true) == "Refreshing…"
            && MainWindow.RefreshLabel(0, false) == "Refresh all" && MainWindow.RefreshLabel(2, true, busy: false) == "Refresh 2", MainWindow.RefreshLabel(0, false, true));
        var srv = Src("Views", "MainWindow.Servers.cs");
        var at = srv.IndexOf("async Task QueryServers(", StringComparison.Ordinal);
        var q = at < 0 ? "" : srv[at..];
        int Pos(string s) { var i = q.IndexOf(s, StringComparison.Ordinal); return i < 0 ? int.MaxValue : i; }
        check("Servers: a lista vazia responde antes do 'Already asking' e da falta de telemóvel",
            Pos("RefreshNothingText(") < Pos("if (_querying)") && Pos("RefreshNothingText(") < Pos("egress?.LocalIp == null"), "");
        check("Servers: o botão fica ocupado só no Refresh à mão e volta no fim",
            q.Contains("if (!quiet) { _queryBusy = true; ShowQueryBtn(); }") && q.Contains("if (_queryBusy) { _queryBusy = false; ShowQueryBtn(); }")
            && srv.Contains("QueryBtn.IsEnabled = !_queryBusy;"), "");
        check("Servers: a pesquisa e a seleção não tiram o 'Refreshing…' a meio",
            System.Text.RegularExpressions.Regex.Matches(srv, @"QueryBtn\.Content\s*=").Count == 1
            && srv.Contains("QueryBtn.Content = RefreshLabel(ServerList.SelectedItems.Count, !string.IsNullOrEmpty(ServerSearch.Text.Trim()), _queryBusy);"), "");
    }

    static void Atualizacao(Action<string, bool, string> check)
    {
        var toast = MainWindow.UpdateToast("1.2.1", false);
        check("Atualização: o aviso diz onde carregar, quanto demora e que as definições ficam",
            toast.StartsWith("Pickroute 1.2.1 is available. Click Update above the version number", StringComparison.Ordinal) && toast.Contains("few seconds") && toast.Contains("keeps your settings"), toast);
        // O botão Update está por cima da versão na barra lateral (o mesmo StackPanel vertical, o botão antes do texto da versão), e o
        // aviso, nas duas formas (estável e de teste) e em todas as línguas, diz por cima e nunca por baixo
        var side = XDocument.Parse(Src("MainWindow.xaml"));
        XNamespace xx = "http://schemas.microsoft.com/winfx/2006/xaml";
        var upBtn = side.Descendants().Single(e => (string)e.Attribute(xx + "Name") == "UpdateBtn");
        var kids = upBtn.Parent.Elements().ToList();
        var verIdx = kids.FindIndex(e => (string)e.Attribute(xx + "Name") == "VersionText");
        check("Atualização: na barra lateral o Update vem por cima da versão (o mesmo painel vertical, o botão antes)", upBtn.Parent.Name.LocalName == "StackPanel"
            && (string)upBtn.Parent.Attribute("Orientation") is null or "Vertical" && verIdx > kids.IndexOf(upBtn), verIdx.ToString());
        var where = new Dictionary<string, (string Above, string[] Under)>
        {
            ["en"] = ("above the version", new[] { "under", "below" }), ["pt-BR"] = ("acima do número", new[] { "embaixo", "abaixo", "sob " }),
            ["es"] = ("encima del número", new[] { "bajo ", "debajo" }), ["ru"] = ("над номером", new[] { "под " }),
            ["tr"] = ("üstündeki", new[] { "altındaki", "altında" }), ["de"] = ("über der Versionsnummer", new[] { "unter " }), ["pl"] = ("nad numerem", new[] { "pod " }),
        };
        var before = Loc.Lang;
        try
        {
            foreach (var code in Loc.Codes)
            {
                Loc.Init(code);
                foreach (var test in new[] { false, true })
                {
                    var said = MainWindow.UpdateToast("1.2.1", test);
                    var (above, under) = where[code];
                    check($"Atualização: o aviso{(test ? " de teste" : "")} em {code} diz que o Update está por cima da versão, nunca por baixo",
                        said.Contains(above, StringComparison.Ordinal) && !under.Any(u => said.Contains(u, StringComparison.OrdinalIgnoreCase)), said);
                }
            }
        }
        finally { Loc.Init(before); }
        var tip = MainWindow.UpdateTip("1.2.1", false);
        check("Atualização: a dica do botão diz que nada do que tens muda", tip.StartsWith("Version 1.2.1 is available.", StringComparison.Ordinal) && tip.EndsWith("Your settings, servers and accounts stay as they are.", StringComparison.Ordinal), tip);
        var on = MainWindow.UpdateQuestion("1.2.1", false, " (about 70 MB)", "", true);
        var off = MainWindow.UpdateQuestion("1.2.1", false, "", "", false);
        check("Atualização: a pergunta diz o que descarrega, que tudo fica, e o que acontece à proteção",
            on.StartsWith("Download version 1.2.1 (about 70 MB) from GitHub, check its SHA-256 and restart the app?", StringComparison.Ordinal)
            && on.Contains("\n\nYour settings, servers and accounts stay as they are.\n\n") && on.Contains("Protection stays on while it restarts.")
            && off.EndsWith("Protection stays off, as now.", StringComparison.Ordinal), on);
        check("Atualização: o Update_Click usa a pergunta nova (o mecanismo fica)", Src("Views", "MainWindow.Update.cs").Contains("UpdateQuestion(r.Version, r.Test, size, MobileDataNote(), _protOn)"), "");
    }

    static void Cliques(Action<string, bool, string> check)
    {
        bool hand = false, acts = false, plain = true, off = true, btn = false;
        Exception err = null;
        var t = new Thread(() =>
        {
            try
            {
                var root = new Grid();
                var a = new Border { Cursor = Cursors.Hand }; root.Children.Add(a);
                var b = new Border(); Telemetry.SetActs(b, true); root.Children.Add(b);
                var c = new Border(); root.Children.Add(c);
                var d = new Button { IsEnabled = false }; root.Children.Add(d);
                var e = new Button(); root.Children.Add(e);
                hand = Telemetry.Interactive(a, root);
                acts = Telemetry.Interactive(b, root);
                plain = Telemetry.Interactive(c, root);
                off = Telemetry.Interactive(d, root);
                btn = Telemetry.Interactive(e, root);
            }
            catch (Exception ex) { err = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        check("Mapa de calor: o que tem a mão (o mostrador, a pesquisa no topo) conta como clique que fez algo", err == null && hand && btn, err?.Message ?? "");
        check("Mapa de calor: a sombra de um painel (Acts) conta como clique que fez algo", err == null && acts, "");
        check("Mapa de calor: texto solto e um botão desligado continuam sem efeito", err == null && !plain && !off, "");

        // Every element of the main window with a mouse handler of its own is marked: the hand, a row style with the hand, a
        // shade in ClickShades, a pane over the page (not counted at all), or a hand put in code
        var x = XDocument.Parse(Src("MainWindow.xaml"));
        XNamespace xn = "http://schemas.microsoft.com/winfx/2006/xaml";
        var tel = Src("Views", "MainWindow.Telemetry.cs");
        var shadesAt = tel.IndexOf("ClickShades() =>", StringComparison.Ordinal);
        var shades = shadesAt < 0 ? "" : tel[shadesAt..tel.IndexOf(';', shadesAt)];
        var overlays = new[] { "Dialog", "IdeasPane", "FeedbackPane" };
        var unmarked = x.Descendants()
            .Where(el => el.Attribute("MouseLeftButtonUp") != null || el.Attribute("MouseLeftButtonDown") != null)
            .Where(el => (string)el.Attribute("Cursor") != "Hand" && (string)el.Attribute("Style") != "{StaticResource XhRowBox}" && !HandInOwnStyle(el))
            .Select(el => (string)el.Attribute(xn + "Name") ?? el.Name.LocalName)
            .Where(n => !shades.Contains(n + ",") && !shades.Contains(n + "]") && !overlays.Contains(n) && n != "EgressIp" && n != "History" && n != "HomeIp")
            .ToList();
        check("Mapa de calor: tudo o que tem um clique próprio na janela está marcado (mão, sombra ou painel por cima)", shades.Length > 0 && unmarked.Count == 0, string.Join(", ", unmarked));

        var prot = Src("Views", "MainWindow.Protection.cs");
        check("Connection: um clique no IP grande copia-o, como o botão ao lado, e só quando esse botão está lá",
            MainWindow.IpClickCopies(Visibility.Visible) && !MainWindow.IpClickCopies(Visibility.Collapsed)
            && prot.Contains("EgressIp.Cursor = IpClickCopies(CopyIpBtn.Visibility) ? Cursors.Hand : null;")
            && Src("MainWindow.xaml").Contains("MouseLeftButtonUp=\"EgressIp_Click\""), "");

        check("Regions: o fim de um nome comprido à volta do mostrador muda a região; entre nomes e fora não",
            RegionDial.InReach(200, 30) && RegionDial.InReach(300, 2) && !RegionDial.InReach(300, 8) && !RegionDial.InReach(330, 0) && !RegionDial.InReach(40, 0), "");

        Configs(check, x);
    }

    /// <summary>The element's own Style (Element.Style) sets the hand pointer.</summary>
    static bool HandInOwnStyle(XElement el) =>
        el.Elements().Where(c => c.Name.LocalName == el.Name.LocalName + ".Style").Descendants()
            .Any(s => s.Name.LocalName == "Setter" && (string)s.Attribute("Property") == "Cursor" && (string)s.Attribute("Value") == "Hand");

    // Configs: clicks fell beside the Auto-sync switch, on the Sync status, and the row lit up under the pointer with no action
    static void Configs(Action<string, bool, string> check, XDocument x)
    {
        check("Configs: um clique no estado do sync muda o Auto-sync; na conta principal (sem interruptor) não",
            MainWindow.CfgStatusFlips(new CfgAccountRow { IsMain = false }) && !MainWindow.CfgStatusFlips(new CfgAccountRow { IsMain = true }) && !MainWindow.CfgStatusFlips(null), "");
        var cfg = Src("Views", "MainWindow.Configs.cs");
        var at = cfg.IndexOf("void CfgStatus_Click(", StringComparison.Ordinal);
        var body = at < 0 ? "" : cfg[at..cfg.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        check("Configs: o clique no estado faz o mesmo que o interruptor (vira o Sync e passa pelo CfgOptOut_Click)",
            body.Contains("r.Sync = !r.Sync;") && body.Contains("CfgOptOut_Click(sender, e);") && body.IndexOf("r.Sync = !r.Sync;") < body.IndexOf("CfgOptOut_Click(sender, e);"), body);
        var status = x.Descendants().FirstOrDefault(el => (string)el.Attribute("MouseLeftButtonUp") == "CfgStatus_Click");
        check("Configs: o estado do sync é a coluna ao lado do interruptor, com a mão menos na conta principal",
            status != null && status.Name.LocalName == "DockPanel" && (string)status.Attribute("Grid.Column") == "8" && (string)status.Attribute("Background") == "Transparent"
            && HandInOwnStyle(status) && status.ToString().Contains("Binding IsMain"), "");
        var row = x.Descendants().FirstOrDefault(el => el.Name.LocalName == "Style" && el.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "CfgRowBox"));
        check("Configs: a linha já não acende ao passar o rato (a linha em si não faz nada)",
            row != null && !row.Descendants().Any(el => el.Name.LocalName == "Trigger") && !row.ToString().Contains("IsMouseOver"), "");
    }
}
