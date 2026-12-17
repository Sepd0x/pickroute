using System.IO;
using SRT;
using SRT.Core;

// Change IP cortado pelo cabo nos segundos sem dados: o toast vermelho "liga à mão" sai quando o telemóvel volta e os dados são
// ligados, e o Log diz como a troca acabou e com que IP o telemóvel voltou. Comandos do telemóvel inventados: nada sai para um telemóvel.
static class TrocaIpCaboForaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string start)
    {
        var i = src.IndexOf(start);
        if (i < 0) return "";
        var end = src.IndexOf("\n    }\n", i);
        return end < 0 ? src[i..] : src[i..end];
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        // ---- (a) o toast de erro sai quando o telemóvel volta com os dados ligados
        var now = new DateTime(2026, 12, 7, 14, 32, 26);
        var stack = new ToastStack();
        var err = stack.Push(new ToastItem { Text = Loc.T(MainWindow.DataStillOffText), Tone = "Error", Sticky = true, Kind = NoticeKind.PhoneData, Until = now.AddSeconds(10) }, now);
        var back = stack.Push(new ToastItem { Text = MainWindow.PhoneBackText("svc data enable"), Tone = "Ok", Until = now.AddSeconds(21) }, now.AddSeconds(18));
        check("Cabo fora: o erro e o 'telemóvel de volta' estão os dois no ecrã antes de resolver", stack.Shown.Count == 2 && stack.Shown.Contains(err) && stack.Newest == back, "");
        check("Cabo fora: resolver os dados tira o erro e deixa o 'telemóvel de volta'",
            stack.Resolve(NoticeKind.PhoneData) && !stack.Shown.Contains(err) && stack.Newest == back && stack.Shown.Count == 1, string.Join(" | ", stack.Shown.Select(t => t.Text)));
        stack.Expire(now.AddSeconds(30));
        check("Cabo fora: depois do 'telemóvel de volta' acabar não fica nenhum toast velho", stack.Shown.Count == 0, string.Join(" | ", stack.Shown.Select(t => t.Text)));

        var other = new ToastStack();
        var prot = other.Push(new ToastItem { Text = "The phone connection dropped.", Tone = "Error", Sticky = true, Kind = NoticeKind.Protection, Until = now }, now);
        other.Push(new ToastItem { Text = Loc.T(MainWindow.DataStillOffText), Tone = "Error", Sticky = true, Kind = NoticeKind.PhoneData, Until = now }, now);
        check("Cabo fora: os dados de volta não tiram o aviso da proteção (só a proteção de volta o tira)",
            other.Resolve(NoticeKind.PhoneData) && other.Shown.Count == 1 && other.Newest == prot, "");
        check("Cabo fora: o tipo dos dados é outro que o da proteção", NoticeKind.PhoneData != NoticeKind.Protection && !string.IsNullOrEmpty(NoticeKind.PhoneData), "");

        var c = new NoticeCenter(null);
        var n = c.Add(NoticeArea.Connection, NoticeLevel.Error, MainWindow.DataStillOffText, now, kind: NoticeKind.PhoneData);
        check("Cabo fora: no sino o aviso dos dados fica 'Resolved' quando o telemóvel volta",
            c.Resolve(NoticeKind.PhoneData, now.AddSeconds(18)) == 1 && n.Resolved == now.AddSeconds(18) && n.Read, "");

        var phone = Src("Views", "MainWindow.Phone.cs");
        var core = Body(phone, "async Task RefreshPhoneCore(");
        check("Cabo fora: a leitura do telemóvel resolve o erro dos dados antes do toast de volta",
            core.Contains("ResolveToasts(NoticeKind.PhoneData); Notices.Resolve(NoticeKind.PhoneData);")
            && core.IndexOf("ResolveToasts(NoticeKind.PhoneData)") > core.IndexOf("await Adb.ResendPendingOn(info.Serial)")
            && core.IndexOf("ResolveToasts(NoticeKind.PhoneData)") < core.IndexOf("Toast(PhoneBackText(pending.On), true);"), "");
        var change = Body(phone, "async Task<bool> ChangeIp(bool confirm)");
        check("Cabo fora: o erro da troca com os dados por ligar vai com o tipo dos dados (para sair quando o telemóvel volta)",
            change.Contains("if (Adb.PendingOn is { } left)") && change.Contains("ToastKind(NoticeKind.PhoneData, CycleErrorText(run.Error, hotspot), Tone.Error);")
            && change.Contains("else Toast(CycleErrorText(run.Error, hotspot), Tone.Error);"), "");

        // ---- (b) o Log diz como acabou a troca cortada e com que IP o telemóvel voltou
        var (cycleErr, _) = await Adb.Cycle("adb.exe", "SER7", Adb.Method.MobileData, 0,
            shell: cmd => Task.FromResult(new ProcResult(0, "")),
            shellOn: cmd => Task.FromResult(new ProcResult(1, "error: device 'SER7' not found")));
        check("Cabo fora: a troca acaba com erro e o 'svc data enable' pendente", cycleErr != null && Adb.PendingOn is { Serial: "SER7", On: "svc data enable" }, Adb.PendingOn?.ToString() ?? "null");
        var line = MainWindow.ChangeCutText(Adb.PendingOn?.On);
        check("Log: a troca cortada diz que não acabou porque o telemóvel saiu e que os dados voltam a ser ligados",
            line.StartsWith("Change IP didn't finish: the phone left", StringComparison.Ordinal) && line.Contains("mobile data was off") && line.Contains("turns it back on"), line);
        var air = MainWindow.ChangeCutText("cmd connectivity airplane-mode disable");
        check("Log: com o modo de avião diz o modo de avião", air.Contains("airplane mode was on") && air.Contains("turns it off"), air);
        await Adb.ResendPendingOn("SER7", cmd => Task.FromResult(new ProcResult(0, "")));
        check("Cabo fora: o telemóvel volta e nada fica pendente", Adb.PendingOn == null, "");

        check("Log: sem troca cortada não diz nada", MainWindow.ChangeCutBack(false, "203.0.113.5", "203.0.113.9", false, false) == null, "");
        check("Log: sem resposta do IP ainda não diz nada", MainWindow.ChangeCutBack(true, "203.0.113.5", null, false, false) == null, "");
        check("Log: com outra troca a correr não diz nada (essa diz o seu)", MainWindow.ChangeCutBack(true, "203.0.113.5", "203.0.113.9", false, true) == null, "");
        var novo = MainWindow.ChangeCutBack(true, "203.0.113.5", "203.0.113.9", false, false);
        check("Log: o telemóvel volta com IP novo e diz o antes e o depois", novo is { Ok: true } && novo.Value.Line.Contains("new IP: 203.0.113.5 → 203.0.113.9"), novo?.Line ?? "null");
        var igual = MainWindow.ChangeCutBack(true, "203.0.113.5", "203.0.113.5", false, false);
        check("Log: o mesmo IP diz-se como o mesmo", igual is { Ok: false } && igual.Value.Line.Contains("same IP: 203.0.113.5"), igual?.Line ?? "null");
        var casa = MainWindow.ChangeCutBack(true, "203.0.113.5", "198.51.100.7", true, false);
        check("Log: o IP de casa diz-se como o de casa", casa is { Ok: false } && casa.Value.Line.Contains("home IP (198.51.100.7)"), casa?.Line ?? "null");
        var semAntes = MainWindow.ChangeCutBack(true, null, "203.0.113.9", false, false);
        check("Log: sem o IP de antes diz só o IP com que voltou", semAntes is { Ok: true } && semAntes.Value.Line.Contains("with the IP 203.0.113.9."), semAntes?.Line ?? "null");

        check("Log: a troca cortada fica marcada e diz a sua linha logo a seguir ao erro",
            change.Contains("(_changeCut, _changeCutFrom) = (true, first);") && change.Contains("Log.Warn(ChangeCutText(left.On));")
            && change.IndexOf("Log.Warn(ChangeCutText(left.On));") > change.IndexOf("Log.Error(run.Error);"), "");
        check("Log: uma troca nova apaga a marca da anterior", change.Contains("(_changeCut, _changeCutFrom) = (false, null);")
            && change.IndexOf("(_changeCut, _changeCutFrom) = (false, null);") > change.IndexOf("_changingIp = true;"), "");
        var ips = Body(Src("Views", "MainWindow.Protection.cs"), "async Task RefreshPublicIpsCore()");
        check("Log: a primeira resposta do IP do telemóvel depois da troca cortada diz o IP e apaga a marca",
            ips.Contains("ChangeCutBack(_changeCut, _changeCutFrom, e, same, _changingIp) is var (cutLine, cutOk)") && ips.Contains("(_changeCut, _changeCutFrom) = (false, null);")
            && ips.IndexOf("ChangeCutBack(") > ips.IndexOf("var same = SameAsHome("), "");

        // ---- (c) o cabo volta sem partilha USB: com a proteção ligada a app liga-a sozinha, uma vez
        check("Partilha USB após o cabo: o telemóvel saiu e voltou com a proteção ligada, liga-se sozinha", MainWindow.TetherAfterCable(true, true, false, false, false, false), "");
        check("Partilha USB após o cabo: sem o telemóvel ter saído (desligada à mão no telemóvel) não mexe", !MainWindow.TetherAfterCable(false, true, false, false, false, false), "");
        check("Partilha USB após o cabo: com a proteção desligada não mexe", !MainWindow.TetherAfterCable(true, false, false, false, false, false), "");
        check("Partilha USB após o cabo: no modo sem telemóvel não mexe", !MainWindow.TetherAfterCable(true, true, true, false, false, false), "");
        check("Partilha USB após o cabo: no hotspot não mexe", !MainWindow.TetherAfterCable(true, true, false, true, false, false), "");
        check("Partilha USB após o cabo: com o Wi-Fi do telemóvel ligado não mexe (partilhava o Wi-Fi de casa)", !MainWindow.TetherAfterCable(true, true, false, false, true, false), "");
        check("Partilha USB após o cabo: com o Change IP, outro comando ou o Phone setup a trabalhar espera", !MainWindow.TetherAfterCable(true, true, false, false, false, true), "");
        var core2 = Body(Src("Views", "MainWindow.Phone.cs"), "async Task RefreshPhoneCore(");
        check("Partilha USB após o cabo: a saída do telemóvel do ADB fica marcada só depois de o ter visto pronto",
            core2.Contains("if (info?.Ready == true) _adbSeenReady = true;") && core2.Contains("else if (info != null && _adbSeenReady) _phoneLeftAdb = true;"), "");
        var auto = core2.IndexOf("_ = TetherOnAfterCable();");
        check("Partilha USB após o cabo: pede-se uma vez (a marca sai antes de pedir) e só com a partilha desligada no telemóvel",
            auto > 0 && core2.LastIndexOf("_phoneLeftAdb = false;", auto) > core2.IndexOf("!await Adb.TetheringOn(_adb, info.Serial))", core2.IndexOf("TetherAfterCable(")), "");
        check("Partilha USB após o cabo: ligado outra vez (candidato ou adaptador do telemóvel) a marca sai sem pedir nada",
            core2.Contains("_last.Candidate != null || (_last.Adapters?.Any(a => a.IsPhone && a.Up && a.LocalIp != null) ?? false)) _phoneLeftAdb = false;"), "");
        check("Partilha USB após o cabo: depois de o pendente dos dados ser mandado (dados primeiro, partilha depois)",
            auto > core2.IndexOf("await Adb.ResendPendingOn(info.Serial)"), "");
        var after = Body(Src("Views", "MainWindow.Phone.cs"), "async Task TetherOnAfterCable()");
        check("Partilha USB após o cabo: faz o mesmo que o botão Turn on USB tethering e diz-o",
            after.Contains("await Tethering(() => TurnOnTethering(t => ProgressText.Text = t));") && after.Contains("Loc.F(\"USB tethering is on: Windows sees the phone as {0}.\", adapter.Name)")
            && after.Contains("Toast(why, false);") && after.Contains("Log.Info("), "");
    }
}
