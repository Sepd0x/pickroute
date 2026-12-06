using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SRT;
using SRT.Core;

// A roda das Regions: o botão do limite e o nome de um continente pareciam clicáveis e mudavam a cidade ao lado. O botão arrasta
// o "Ping under", o nome liga ou desliga o continente, e o resto da roda faz o que fazia.
static class CliquesRodaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static RegionItem Row(string id, string city, string continent, int ping, bool allowed = true) =>
        new() { Info = new RegionInfo(id, city, "", "", continent, new[] { id }, new[] { "192.0.2.1" }), PingMs = ping, Allowed = allowed };

    public static void Run(Action<string, bool, string> check)
    {
        Puros(check);
        NaRoda(check);
        Codigo(check);
        Connection(check);
        Dicas(check);
        BarraDeArrastar(check);
    }

    // The continent's tip, Add with the box empty, and the region buttons off until Valve's list comes
    static void Dicas(Action<string, bool, string> check)
    {
        check("Roda: o nome do continente diz o que o clique faz (bloquear todas quando estão todas ligadas, senão permitir)",
            RegionDial.ContinentTip("Europe", 8, true) == "Europe: block all 8 regions" && RegionDial.ContinentTip("Europe", 8, false) == "Europe: allow all 8 regions"
            && RegionDial.ContinentTip("Africa", 1, true) == "Africa: block its only region" && RegionDial.ContinentTip("Africa", 1, false) == "Africa: allow its only region"
            && RegionDial.ContinentTip("Europe", 0, true) == null && RegionDial.ContinentTip(null, 3, true) == null, RegionDial.ContinentTip("Europe", 8, true) ?? "");
        var dial = Src("Views", "RegionDial.cs");
        check("Roda: a dica segue o rato (só no nome de um continente, com o estado das suas regiões)",
            dial.Contains("var tip = rows == null ? null : ContinentTip(continent, rows.Count, rows.All(x => x.Allowed));") && dial.Contains("if (!Equals(ToolTip, tip)) ToolTip = tip;"), "");

        var none = MainWindow.AddEmptyText("");
        check("Servers: Add com a caixa vazia diz o que escrever; com texto não diz nada",
            none != null && none.Contains("IP:port") && MainWindow.AddEmptyText("   ") == none && MainWindow.AddEmptyText("1.2.3.4:27015") == null, none ?? "");
        var srv = Src("Views", "MainWindow.Servers.cs");
        var at = srv.IndexOf("async void AddServers_Click(", StringComparison.Ordinal);
        var add = at < 0 ? "" : srv[at..srv.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        check("Servers: com a caixa vazia o Add põe o cursor na caixa e não apaga nem junta nada",
            add.Contains("if (AddEmptyText(BulkInput.Text) is string empty) { Toast(empty, Tone.Info); BulkInput.Focus(); return; }")
            && add.IndexOf("AddEmptyText(", StringComparison.Ordinal) < add.IndexOf("BulkInput.Clear()", StringComparison.Ordinal), add);

        check("Regions: Closest 3, o continente e Block slower desligados dizem porquê",
            MainWindow.RegionsWaitTip(false) == "No regions yet: press Refresh when you're online." && MainWindow.RegionsWaitTip(true) == null, "");
        var x = Src("MainWindow.xaml");
        var reg = Src("Views", "MainWindow.Regions.cs");
        check("Regions: a dica aparece com o botão desligado e volta à de sempre quando a lista chega",
            new[] { "RegionsClosestBtn", "RegionsContinentBtn", "RegionsUnderBtn" }.All(n =>
            {
                var i = x.IndexOf($"x:Name=\"{n}\"", StringComparison.Ordinal);
                return i > 0 && x[i..x.IndexOf("/>", i, StringComparison.Ordinal)].Contains("ToolTipService.ShowOnDisabled=\"True\"")
                    && reg.Contains($"{n}.ToolTip = RegionsWaitTip(listHere) ?? ");
            }), "");

        var langs = new[] { "pt-BR", "es", "ru", "tr", "pl", "de" };
        var keys = new[] { "{0}: block its only region", "{0}: allow its only region", "{0}: block all {1}", "{0}: allow all {1}",
            "Type or paste a server's IP:port in the box first, like 1.2.3.4:27015. One or many at once, then Add." };
        var missing = langs.SelectMany(l =>
        {
            var j = System.Text.Json.JsonDocument.Parse(Src("Lang", l + ".json")).RootElement;
            return keys.Where(k => !j.TryGetProperty(k, out var v) || string.IsNullOrWhiteSpace(v.GetString())).Select(k => l + ": " + k);
        }).ToList();
        check("Os textos novos estão nas 6 línguas", missing.Count == 0, string.Join(" | ", missing));
    }

    // The top bar's empty part moves the window: a click there is not a click on the page that did nothing
    static void BarraDeArrastar(Action<string, bool, string> check)
    {
        string onBar = null, onBarButton = null, onPage = null;
        Exception err = null;
        var t = new Thread(() =>
        {
            try
            {
                var root = new System.Windows.Controls.Grid();
                var bar = new System.Windows.Controls.Border { Height = 40, VerticalAlignment = VerticalAlignment.Top };
                var btn = new System.Windows.Controls.Button { Width = 80, Height = 26, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
                btn.Click += (_, _) => { };
                var page = new System.Windows.Controls.Border { Margin = new Thickness(0, 40, 0, 0) };
                root.Children.Add(page); root.Children.Add(bar); root.Children.Add(btn);
                var w = new Window { Content = root, Width = 1240, Height = 800 };
                root.Measure(new Size(1240, 800)); root.Arrange(new Rect(0, 0, 1240, 800));
                Telemetry.HeatFrom(w, () => false);
                Telemetry.Activated();
                var later = DateTime.UtcNow.AddSeconds(2);
                onBar = Telemetry.HeatClick(w, bar, new Point(400, 20), true, later);
                onBarButton = Telemetry.HeatClick(w, btn, new Point(1200, 13), true, later);
                onPage = Telemetry.HeatClick(w, page, new Point(400, 60), true, later);
                Telemetry.HeatFrom(null, null);
            }
            catch (Exception e) { err = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        check("Mapa de calor: um clique no vazio da barra do topo (arrasta a janela) não conta; num botão dela e na página sim",
            err == null && onBar == null && onBarButton != null && onPage != null && Telemetry.InDragBar(10) && !Telemetry.InDragBar(40) && !Telemetry.InDragBar(-1),
            err?.Message ?? $"{onBar} | {onBarButton} | {onPage}");
    }

    // Connection: the dots of the home IP, the phone in the route and the lines of Previous IPs were clicked and did nothing
    static void Connection(Action<string, bool, string> check)
    {
        var x = Src("MainWindow.xaml");
        var prot = Src("Views", "MainWindow.Protection.cs");
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("Connection: um clique no IP de casa escondido mostra-o ou esconde-o, como o olho ao lado, nunca com Hide usernames",
            x.Contains("<TextBlock x:Name=\"HomeIp\"") && x.Contains("MouseLeftButtonUp=\"HomeIp_Click\"")
            && prot.Contains("if (TextClickShowsIp(HideLogins)) Reveal_Click(sender, e);")
            && prot.Contains("HomeIp.Cursor = TextClickShowsIp(HideLogins) ? Cursors.Hand : null;"), "");
        check("Connection: um clique no telemóvel da rota abre o Phone setup, como o botão à direita",
            x.Contains("<StackPanel x:Name=\"RoutePhoneNode\"") && x.Contains("Background=\"Transparent\" Cursor=\"Hand\" MouseLeftButtonUp=\"RoutePhone_Click\"")
            && phone.Contains("async void RoutePhone_Click(object sender, MouseButtonEventArgs e) => await RunPhoneSetup();"), "");
        check("Connection: uma linha dos IPs anteriores copia o seu IP; com Hide usernames nada, nem com o olho (sem mão)",
            MainWindow.TextClickShowsIp(false) && !MainWindow.TextClickShowsIp(true)
            && x.Contains("MouseLeftButtonUp=\"HistoryRow_Click\"") && prot.Contains("History.Cursor = TextClickShowsIp(HideLogins) ? Cursors.Hand : null;")
            && prot.Contains("if (!TextClickShowsIp(HideLogins)") && prot.Contains("Copy(h.Ip, Loc.T(\"IP copied.\"));"), "");
    }

    static void Puros(Action<string, bool, string> check)
    {
        // the knob of a 60 ms limit sits at 50 + 60 x 0.62 = 87.2 px, up on the right
        var lr = 50 + 60 * 0.62; var q = lr * 0.7071;
        var pill = new Rect(288 + q + 9, 288 - q - 24, 50, 18);
        check("Roda: o botão do limite e a pílula com o valor contam como o botão; o resto não",
            RegionDial.OnKnob(q, -q, lr, pill) && RegionDial.OnKnob(q + 8, -q + 8, lr, pill) && RegionDial.OnKnob(q + 9 + 20 , -q - 15, lr, pill)
            && !RegionDial.OnKnob(-q, q, lr, pill) && !RegionDial.OnKnob(q + 20, -q + 20, lr, pill) && !RegionDial.OnKnob(0, 0, lr, Rect.Empty), "");
        check("Roda: arrastar o limite dá 20 a 200 ms em passos de 5, como o slider",
            RegionDial.LimitAt(50 + 60 * 0.62) == 60 && RegionDial.LimitAt(50 + 62 * 0.62) == 60 && RegionDial.LimitAt(50 + 63 * 0.62) == 65
            && RegionDial.LimitAt(0) == 20 && RegionDial.LimitAt(400) == 200, RegionDial.LimitAt(50 + 63 * 0.62).ToString());
        check("Roda: o nome de um continente só a partir do sítio das letras e mais perto do nome que de um raio",
            RegionDial.OnContinentName(200, 1, 5) && RegionDial.OnContinentName(184, 0, 9) && !RegionDial.OnContinentName(150, 0, 9)
            && !RegionDial.OnContinentName(200, 6, 4) && !RegionDial.OnContinentName(330, 0, 9), "");

        var rows = new[] { Row("fra", "Frankfurt", "Europe", 24), Row("vie", "Vienna", "Europe", 30), Row("iad", "Ashburn", "North America", 110, false) };
        var allOn = MainWindow.ContinentToggled(new[] { "iad" }, rows, "Europe");
        var someOff = MainWindow.ContinentToggled(new[] { "iad", "vie" }, rows, "Europe");
        var allOff = MainWindow.ContinentToggled(new[] { "iad" }, rows, "North America");
        var unknown = MainWindow.ContinentToggled(new[] { "gone" }, rows, "Africa");
        check("Regions: o nome do continente desliga-o quando está todo ligado e liga-o quando não, sem mexer nos outros",
            allOn.SetEquals(new[] { "iad", "fra", "vie" }) && someOff.SetEquals(new[] { "iad" }) && allOff.Count == 0 && unknown.SetEquals(new[] { "gone" }),
            string.Join(",", allOn) + " | " + string.Join(",", someOff));
    }

    // The dial drawn for real (576 px, as in the 1240 x 800 window): where the knob, a continent's name and a spoke are now
    static void NaRoda(Action<string, bool, string> check)
    {
        string knob = null, name = null, spoke = null, centre = null;
        Exception err = null;
        var t = new Thread(() =>
        {
            try
            {
                var rows = new System.Collections.ObjectModel.ObservableCollection<RegionItem>
                {
                    Row("fra", "Frankfurt", "Europe", 24), Row("vie", "Vienna", "Europe", 30), Row("mad", "Madrid", "Europe", 52),
                    Row("iad", "Ashburn", "North America", 110, false), Row("ord", "Chicago", "North America", 128, false),
                    Row("syd", "Sydney", "Oceania", 296, false),
                };
                var dial = new RegionDial { ItemsSource = rows, Limit = 60, Width = 576, Height = 576 };
                dial.Measure(new Size(576, 576)); dial.Arrange(new Rect(0, 0, 576, 576));
                var bmp = new RenderTargetBitmap(576, 576, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dial);
                string Say((RegionItem S, string C, bool K) p) => p.K ? "knob" : p.C != null ? "continent:" + p.C : p.S != null ? "spoke:" + p.S.Id : "none";
                var lr = 50 + 60 * 0.62; var q = lr * 0.7071;
                knob = Say(dial.Pick(new Point(288 + q, 288 - q)));
                var (_, names) = RegionDial.Layout(rows);
                var eu = names.First(n => n.Continent == "Europe").Deg * Math.PI / 180;
                name = Say(dial.Pick(new Point(288 + 205 * Math.Cos(eu), 288 + 205 * Math.Sin(eu))));
                var (spokes, _) = RegionDial.Layout(rows);
                var fra = spokes.First(s => s.Item.Id == "fra").Deg * Math.PI / 180;
                // 150 px out: with these 6 regions Frankfurt is at -40 degrees, and at 120 px its line runs under the limit's pill
                spoke = Say(dial.Pick(new Point(288 + 150 * Math.Cos(fra), 288 + 150 * Math.Sin(fra))));
                centre = Say(dial.Pick(new Point(288, 288)));
            }
            catch (Exception ex) { err = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        check("Roda: no botão do limite já não muda a região do raio mais perto", err == null && knob == "knob", err?.Message ?? knob);
        check("Roda: no nome EUROPE muda a Europa, não a cidade ao lado", err == null && name == "continent:Europe", name ?? "");
        check("Roda: um raio continua a mudar a sua região e o centro continua sem efeito", err == null && spoke == "spoke:fra" && centre == "none", spoke + " " + centre);
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var dial = Src("Views", "RegionDial.cs");
        check("Roda: a mão aparece no raio, no nome do continente e no botão do limite (conta como clique com efeito)",
            dial.Contains("Cursor = r != null || continent != null || knob ? Cursors.Hand : null;"), "");
        check("Roda: o nome do continente acende sob o rato, como os seus raios",
            dial.Contains("hover == continent ? text : muted") && dial.Contains("HoverId = r?.Id ?? continent;"), "");
        check("Roda: o arrasto segura o rato e segue de onde se pegou (a pílula não salta 30 ms)",
            dial.Contains("_dragging = CaptureMouse();") && dial.Contains("_grab = DistOf(e.GetPosition(this)) - _limitR;") && dial.Contains("LimitAt(DistOf(e.GetPosition(this)) - _grab)"), "");
        var games = Src("Views", "MainWindow.RegionGames.cs");
        check("Regions: a página ouve o nome do continente e o arrasto do limite",
            games.Contains("RegionDialView.ContinentClicked += RegionDial_ContinentClicked;") && games.Contains("RegionDialView.LimitDragged += RegionDial_LimitDragged;"), "");
        var reg = Src("Views", "MainWindow.Regions.cs");
        check("Regions: o arrasto só mexe no slider (bloquear continua no Block slower) e o continente passa pelo SetBlocked",
            reg.Contains("void RegionDial_LimitDragged(int ms) => RegionsMaxPing.Value = Math.Clamp(ms, RegionsMaxPing.Minimum, RegionsMaxPing.Maximum);")
            && reg.Contains("_ = SetBlocked(ContinentToggled(_regionGame.Settings.BlockedRegions, _regionGame.Rows, continent), keepUnknown: true);"), "");
    }
}
