#nullable enable
using System.IO;
using System.Reflection;
using System.Text.Json;
using SRT.Core;

// 1.2.0. Os primeiros passos depois do 1.º arranque, contados pela app uma vez por instalação (sim e quando, em faixas) e as voltas
// ao 2.º e ao 7.º dia, só com as estatísticas ligadas desde o 1.º arranque; e o pedido de estrela: uma linha no centro de avisos, uma
// vez na vida da instalação, a partir do 3.º dia de uso, depois de uma ação bem feita, nunca com o CS2 aberto nem como pop-up.
static class FunilEstrelaTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static readonly BindingFlags Priv = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static void Call(string name)
    {
        var m = typeof(Telemetry).GetMethods(Priv).FirstOrDefault(x => x.Name == name) ?? throw new Exception("sem " + name);
        var args = m.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        if (m.Invoke(null, args) is Task t) t.Wait(TimeSpan.FromSeconds(10));
    }

    static void Set(string field, object? value)
    {
        var st = typeof(Telemetry).GetField("_st", Priv)!.GetValue(null)!;
        st.GetType().GetProperty(field)!.SetValue(st, value);
    }

    static DateTime? FirstRunIn(string file) =>
        JsonDocument.Parse(File.ReadAllText(file)).RootElement.TryGetProperty("FirstRun", out var v) && v.ValueKind == JsonValueKind.String ? v.GetDateTime().ToUniversalTime() : null;

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-fe-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try { Passos(check, tmp); Desligadas(check, tmp); Estrela(check, tmp); Avisos(check); Codigo(check); }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null!, null!, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static (string, string, Dictionary<string, int>) Now() => ("game", "usb", new());

    static void Passos(Action<string, bool, string> check, string tmp)
    {
        check("Funil: as faixas do tempo até um 1.º passo (10 min, 1 h, 1 dia, 7 dias)",
            new[] { 0, 9.9, 10, 59.9, 60, 1439, 1440, 10079, 10080, 99999 }.Select(m => Telemetry.FirstBand(TimeSpan.FromMinutes(m))).SequenceEqual(
                new[] { "lt10", "lt10", "10_60", "10_60", "1_24h", "1_24h", "1_7d", "1_7d", "gt7d", "gt7d" }), "");
        var c = TelemetryTests.Contract().GetProperty("bands");
        List<string> Band(string f) => c.GetProperty(f).EnumerateArray().Select(x => x.GetString()!).ToList();
        check("Funil: o contrato do Worker tem as mesmas faixas e os mesmos passos",
            Telemetry.FirstSteps.All(s => Band(s).SequenceEqual(new[] { "lt10", "10_60", "1_24h", "1_7d", "gt7d" }))
            && Telemetry.BackSteps.SequenceEqual(Band("back").Select(b => "back_" + b)), "");

        var sent = new List<string>();
        Telemetry.TestSend = (url, body) => { lock (sent) if (url.EndsWith("/v1", StringComparison.Ordinal)) sent.Add(body); return Task.FromResult(true); };
        var nova = Path.Combine(tmp, "nova.json");
        Telemetry.Start(false, Now, true, nova);
        Telemetry.FirstRunNow();
        var first = FirstRunIn(nova) ?? DateTime.UtcNow;
        var prot = Telemetry.First("firstprot", first.AddMinutes(3));
        var protAgain = Telemetry.First("firstprot", first.AddMinutes(40));
        var ip = Telemetry.First("firstip", first.AddHours(30));
        var acc = Telemetry.First("firstacc", first.AddDays(9));
        check("Funil: cada 1.º passo conta uma vez, com o tempo desde o 1.º arranque", prot == "firstprot_lt10" && protAgain == null && ip == "firstip_1_7d" && acc == "firstacc_gt7d", $"{prot} {protAgain} {ip} {acc}");
        check("Funil: um passo que não é da lista não conta", Telemetry.First("firstmade", first) == null && Telemetry.First("tr", first) == null, "");

        var local = first.ToLocalTime();
        var mesmo = Telemetry.Back(local);
        var d2 = Telemetry.Back(local.Date.AddDays(1).AddHours(12));
        var d2b = Telemetry.Back(local.Date.AddDays(1).AddHours(20));
        var d5 = Telemetry.Back(local.Date.AddDays(4));
        var d7 = Telemetry.Back(local.Date.AddDays(6).AddHours(1));
        var d9 = Telemetry.Back(local.Date.AddDays(8));
        check("Funil: volta ao 2.º dia (o dia a seguir) e ao 7.º dia ou depois, cada uma uma vez, nunca no próprio dia",
            mesmo.Count == 0 && d2.SequenceEqual(new[] { "back_d2" }) && d2b.Count == 0 && d5.Count == 0 && d7.SequenceEqual(new[] { "back_d7" }) && d9.Count == 0,
            $"{string.Join(",", mesmo)}|{string.Join(",", d2)}|{string.Join(",", d2b)}|{string.Join(",", d5)}|{string.Join(",", d7)}|{string.Join(",", d9)}");

        Call("Send");
        string one; lock (sent) one = string.Join("\n", sent);
        check("Funil: os passos saem no relatório como contadores", one.Contains("\"firstprot_lt10\":1") && one.Contains("\"firstip_1_7d\":1") && one.Contains("\"firstacc_gt7d\":1")
            && one.Contains("\"back_d2\":1") && one.Contains("\"back_d7\":1"), one.Length > 400 ? one[..400] : one);
        check("Funil: o relatório não leva datas nem horas dos passos", !one.Contains(first.ToString("yyyy-MM-dd")) && !one.Contains("FirstRun") && !one.Contains("Firsts"), "");
        lock (sent) sent.Clear();
        Telemetry.Count("probe_fe");
        Set("LastSent", DateTime.MinValue);
        Call("Send");
        string two; lock (sent) two = string.Join("\n", sent);
        check("Funil: e não voltam a sair (ficam no telemetry.json)", two.Contains("probe_fe") && !two.Contains("firstprot") && !two.Contains("firstip") && !two.Contains("firstacc") && !two.Contains("back_"), two.Length > 300 ? two[..300] : two);
        Telemetry.SetOff(true);

        // uma volta ao 3.º dia: o 2.º passou sem a app, por isso back_d2 já não sai
        var salto = Path.Combine(tmp, "salto.json");
        Telemetry.Start(false, Now, true, salto);
        Telemetry.FirstRunNow();
        var l2 = (FirstRunIn(salto) ?? DateTime.UtcNow).ToLocalTime();
        var tres = Telemetry.Back(l2.Date.AddDays(2));
        var depois = Telemetry.Back(l2.Date.AddDays(1));
        check("Funil: sem a app no 2.º dia, o back_d2 nunca sai", tres.Count == 0 && depois.Count == 0, "");
        Telemetry.SetOff(true);

        // uma instalação de antes da 1.2.0 sem a hora do 1.º arranque: nada
        var antiga = Path.Combine(tmp, "antiga.json");
        File.WriteAllText(antiga, "{ \"Id\": \"0123456789abcdef0123456789abcdef\", \"Install\": true, \"FirstDay\": \"2026-11-01\" }");
        Telemetry.Start(false, Now, true, antiga);
        check("Funil: sem a hora do 1.º arranque (Don't send no início, ou antes da 1.1.0) nenhum passo sai",
            Telemetry.First("firstprot", DateTime.UtcNow) == null && Telemetry.Back(DateTime.Now.AddDays(10)).Count == 0, "");
        Telemetry.SetOff(true);
    }

    // Nada sai com as estatísticas desligadas, e o que acontece enquanto estão desligadas não sai depois
    static void Desligadas(Action<string, bool, string> check, string tmp)
    {
        var sent = new List<string>();
        Telemetry.TestSend = (url, body) => { lock (sent) sent.Add(url + " " + body); return Task.FromResult(true); };

        var nunca = Path.Combine(tmp, "nunca.json");
        Telemetry.Start(false, Now, true, nunca, off: true);
        Telemetry.FirstRunNow();
        var a = Telemetry.First("firstprot", DateTime.UtcNow);
        var b = Telemetry.Back(DateTime.Now.AddDays(1));
        Call("Send"); Call("SendLive");
        check("Funil: com Don't send nada é contado, guardado nem enviado", a == null && b.Count == 0 && !File.Exists(nunca) && sent.Count == 0, string.Join("\n", sent));

        var porResponder = Path.Combine(tmp, "por-responder.json");
        Telemetry.Start(false, Now, false, porResponder);
        Telemetry.FirstRunNow();
        Call("Send");
        check("Funil: antes de responder ao aviso nada sai", Telemetry.First("firstip", DateTime.UtcNow) == null && sent.Count == 0 && !File.Exists(porResponder), "");

        var desligou = Path.Combine(tmp, "desligou.json");
        Telemetry.Start(false, Now, true, desligou);
        Telemetry.FirstRunNow();
        var f = (FirstRunIn(desligou) ?? DateTime.UtcNow);
        Telemetry.SetOff(true);
        lock (sent) sent.Clear();
        var off1 = Telemetry.First("firstacc", f.AddMinutes(1));
        var off2 = Telemetry.Back(f.ToLocalTime().Date.AddDays(1));
        Call("Send");
        check("Funil: desligadas, nada conta e nada sai", off1 == null && off2.Count == 0 && sent.Count == 0, string.Join("\n", sent));
        Telemetry.SetOff(false);
        check("Funil: ligadas outra vez, o que podia ter acontecido enquanto estavam desligadas nunca sai",
            Telemetry.First("firstprot", f.AddMinutes(2)) == null && Telemetry.First("firstacc", f.AddMinutes(2)) == null
            && Telemetry.Back(f.ToLocalTime().Date.AddDays(1)).Count == 0 && Telemetry.Back(f.ToLocalTime().Date.AddDays(7)).Count == 0, "");
        Telemetry.SetOff(true);
    }

    static void Estrela(Action<string, bool, string> check, string tmp)
    {
        check("Estrela: o texto e os botões", StarAsk.Text == "Pickroute helps? A star on GitHub helps others find it." && StarAsk.Dismiss == "Dismiss"
            && StarAsk.StarButton == "Star on GitHub" && StarAsk.Url == "https://github.com/" + Updater.Repo && StarAsk.OnDay == 3, StarAsk.Url);

        var st = new StarAskState();
        var c = new NoticeCenter(null);
        var d1 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Local);
        StarAsk.NoteDay(st, d1);
        StarAsk.NoteDay(st, d1.AddHours(5));
        check("Estrela: o mesmo dia conta uma vez", st.Days.Count == 1, st.Days.Count.ToString());
        StarAsk.NoteDay(st, d1.AddDays(3));
        check("Estrela: no 2.º dia de uso ainda não (o 2.º dia de uso, não o 2.º do calendário)", StarAsk.Ask(c, st, false, d1.AddDays(3)) == null && !st.Asked && c.Items.Count == 0, "");
        StarAsk.NoteDay(st, d1.AddDays(5));
        check("Estrela: no 3.º dia de uso, com o CS2 aberto, não aparece nem fica marcado", StarAsk.Ask(c, st, true, d1.AddDays(5)) == null && !st.Asked && c.Items.Count == 0, "");
        check("Estrela: sem centro de avisos não aparece nem fica marcado", StarAsk.Ask(null!, st, false) == null && !st.Asked, "");
        var n = StarAsk.Ask(c, st, false, d1.AddDays(5));
        check("Estrela: no 3.º dia de uso, depois de uma ação bem feita e sem CS2, uma linha no centro de avisos",
            n != null && st.Asked && c.Items.Count == 1 && n.Ask == NoticeAsk.Star && n.Text == StarAsk.Text && n.Level == NoticeLevel.Info && !n.Read, "");
        check("Estrela: e nunca mais, nem no mesmo dia nem depois", StarAsk.Ask(c, st, false, d1.AddDays(5)) == null && StarAsk.Ask(c, st, false, d1.AddDays(40)) == null && c.Items.Count == 1, "");
        check("Estrela: Not now tira a linha e ela não volta", c.Remove(n!.Id) && c.Items.Count == 0 && StarAsk.Ask(c, st, false, d1.AddDays(41)) == null && c.Items.Count == 0 && !c.Remove(n.Id), "");
        check("Estrela: depois de pedida já não guarda dias", !StarAsk.NoteDay(st, d1.AddDays(50)) && st.Days.Count == 3, "");

        // a vida da instalação: o star.json guarda que já foi pedido, e uma app nova a lê
        var file = Path.Combine(tmp, StarAsk.FileName);
        Store.Save(file, st);
        var back = Store.Load(file, () => new StarAskState());
        var c2 = new NoticeCenter(Path.Combine(tmp, NoticeCenter.FileName));
        StarAsk.NoteDay(back, d1.AddDays(60));
        check("Estrela: depois de fechar e abrir a app, com o star.json, não volta", back.Asked && StarAsk.Ask(c2, back, false, d1.AddDays(60)) == null && c2.Items.Count == 0, "");
        var json = File.ReadAllText(file);
        check("Estrela: o star.json só tem os dias e o sim, nada mais", JsonDocument.Parse(json).RootElement.EnumerateObject().Select(p => p.Name).OrderBy(x => x).SequenceEqual(new[] { "Asked", "Days" }), json);

        // o pedido fica no centro, que guarda em notices.json, e lê-se de volta como pedido
        var st3 = new StarAskState { Days = new() { "2026-12-01", "2026-12-02", "2026-12-03" } };
        // Com a hora de hoje: o centro lido outra vez tira os avisos com mais de 14 dias, e uma data fixa deixava de passar com o tempo
        var n3 = StarAsk.Ask(c2, st3, false, AppClock.Now);
        var lido = new NoticeCenter(Path.Combine(tmp, NoticeCenter.FileName));
        check("Estrela: a linha guarda-se no notices.json com o Ask", n3 != null && lido.Items.Count == 1 && lido.Items[0].Ask == NoticeAsk.Star && lido.Items[0].Text == StarAsk.Text, "");

        // as 4 línguas
        foreach (var lang in LocTests.Translated)
        {
            var t = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Lang", lang + ".json"))!;
            check($"Estrela: {lang} tem a linha e os dois botões", t.TryGetValue(StarAsk.Text, out var a) && a.Contains("GitHub") && a.Contains("Pickroute")
                && t.TryGetValue(StarAsk.StarButton, out var s) && s.Contains("GitHub") && t.TryGetValue(StarAsk.Dismiss, out var nn) && nn != "", lang);
        }
    }

    static void Avisos(Action<string, bool, string> check)
    {
        var c = new NoticeCenter(null);
        var t0 = new DateTime(2026, 12, 3, 12, 0, 0);
        var a = c.AddAsk(NoticeArea.App, NoticeAsk.Star, "Same text", t0);
        var b = c.Add(NoticeArea.App, NoticeLevel.Info, "Same text", t0.AddMinutes(1));
        var a2 = c.AddAsk(NoticeArea.App, NoticeAsk.Star, "Same text", t0.AddMinutes(2));
        if (a == null || b == null || a2 == null) { check("Avisos: um aviso que pergunta é sempre uma linha sua, nunca junta com outro", false, "null"); return; }
        check("Avisos: um aviso que pergunta é sempre uma linha sua, nunca junta com outro", a.Id != b.Id && a2.Id != a.Id && c.Items.Count == 3
            && b.Ask == null && b.Times == 1 && a.Times == 1, c.Items.Count.ToString());
        check("Avisos: sem texto ou sem o que pergunta não entra", c.AddAsk(NoticeArea.App, NoticeAsk.Star, "  ") == null && c.AddAsk(NoticeArea.App, "", "x") == null && c.Items.Count == 3, "");
        var changed = 0;
        c.Changed += () => changed++;
        check("Avisos: Remove tira só essa linha e avisa o ecrã", c.Remove(a.Id) && c.Items.Count == 2 && c.Items.All(x => x.Id != a.Id) && changed == 1 && !c.Remove(999), "");
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var star = Read("src", "Views", "MainWindow.Star.cs");
        var went = star[star.IndexOf("void WentWell(", StringComparison.Ordinal)..];
        check("Estrela: a janela pede só pelo centro de avisos, com o CS2 fechado, nunca com toast, balão nem pergunta",
            went.Contains("StarAsk.Ask(Notices, st, Steam.Cs2Running)") && !went.Contains("Toast(") && !star.Contains("Balloon(") && !star.Contains("await Ask(") && !star.Contains("NoticeWindow"), "");
        check("Estrela: nunca no demo nem numa cópia só de leitura", star.Contains("_demo || Paths.ReadOnly ? null") && star.Contains("if (_demo) return;"), "");
        var list = Read("src", "Views", "MainWindow.Notices.cs");
        var show = list[list.IndexOf("void ShowNoticeList()", StringComparison.Ordinal)..list.IndexOf("void NoticePicked(", StringComparison.Ordinal)];
        var ask = show.IndexOf("if (n.Ask != null)", StringComparison.Ordinal);
        check("Estrela: na lista do sino, um aviso que pergunta leva os seus botões e a linha não abre nada (sem NoticePicked)",
            // each row is made by Add(n) (the list comes a block at a time): the row that asks ends with return, before NoticePicked
            ask > 0 && show.IndexOf("NoticeAskButtons(n)", ask, StringComparison.Ordinal) > ask && show.IndexOf("return;", ask, StringComparison.Ordinal) > ask
            && show.IndexOf("return;", ask, StringComparison.Ordinal) < show.IndexOf("NoticePicked(n.Id, page", StringComparison.Ordinal)
            && show.Contains("NoticeList.Children.Add(new Border {"), "");
        var btns = star[star.IndexOf("FrameworkElement NoticeAskButtons(Notice n)", StringComparison.Ordinal)..star.IndexOf("/// Something worked:", StringComparison.Ordinal)];
        check("Estrela: Star on GitHub abre a página do projeto e tira a linha; Not now só tira; nada mais",
            btns.Contains("if (n.Ask != NoticeAsk.Star) return null;")
            && btns.Contains("Content = Loc.T(StarAsk.StarButton), Style = (Style)FindResource(\"RowPrimary\")")
            && btns.Contains("if (OpenUrl(StarAsk.Url) is string why) { Toast(why, Tone.Warn); return; }\n            Notices.Remove(n.Id);")
            && btns.Contains("Content = Loc.T(StarAsk.Dismiss), Style = (Style)FindResource(\"RowBtn\")")
            && btns.Contains("later.Click += (_, _) => Notices.Remove(n.Id);")
            && !btns.Contains("Telemetry.") && !btns.Contains("x:Name") && !btns.Contains("Name ="), "");
        var tick = Read("src", "MainWindow.xaml.cs");
        check("Estrela: os dias de uso contam a cada tick", tick.Contains("WatchExtras();\n        WatchStar();"), "");
        var prot = Read("src", "Views", "MainWindow.Protection.cs");
        var acc = Read("src", "Views", "MainWindow.Accounts.cs");
        var reg = Read("src", "Views", "MainWindow.Regions.cs");
        check("Funil: os passos contam onde a coisa correu bem (Protected, IP novo, conta trocada, região escrita)",
            prot.Contains("if (kind == \"good\") { Telemetry.ProtectedNow(); if (!_demo) Telemetry.First(\"firstprot\"); }")
            && prot.Contains("if (reason == \"trocado\") { Telemetry.Count(\"ip_changed\"); if (!_changingIp) FlashNewIp(); WentWell(\"firstip\"); }")
            && prot.Contains("if (!_changingIp) FlashNewIp();   // mid-change it turns green once checked through the phone (ChangeIp's finally)\n            WentWell(\"firstip\");")
            && prot.Contains("if (_protOn) WentWell();")
            && acc.IndexOf("WentWell(\"firstacc\");", StringComparison.Ordinal) > acc.IndexOf("Log.Ok($\"Switched to {a.Name}\"", StringComparison.Ordinal)
            && reg.Contains("if (rule != null && !quiet) WentWell();"), "");
        var doc = Read("docs", "TELEMETRY.md");
        check("Funil: o TELEMETRY.md diz os passos e as voltas", doc.Contains("| `firstprot_<band>`, `firstip_<band>`, `firstacc_<band>` |") && doc.Contains("| `back_d2`, `back_d7` |"), "");
        var log = Read("CHANGELOG.md");
        var unrel = log[log.IndexOf("## [Unreleased]", StringComparison.Ordinal)..log.IndexOf("## [1.1.1]", StringComparison.Ordinal)];
        check("Funil e estrela: o CHANGELOG fala dos dois no [Unreleased]", unrel.Contains("A star on GitHub") && unrel.Contains("first steps"), "");
    }
}
