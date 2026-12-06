#nullable enable
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// Privacidade: o interruptor das estatísticas com o settings.json bloqueado, Delete log files, Delete my stats sem gravar o ID novo,
// a máscara do IP de casa no Log, a escolha do hotspot recusada e What the app contacts.
// O que é novo lê-se por reflexão, para o ficheiro compilar no código de antes.
static class PrivacidadeTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    /// <summary>The body of a method in a source file, from its line to the next method at the same indent.</summary>
    static string Body(string src, string head)
    {
        var at = src.IndexOf(head, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }\n", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-privacidade-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            S1(check, tmp);
            S5(check, tmp);
            S8(check, tmp);
            Exception? error = null;
            var t = new Thread(() => { try { Window(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            check("Privacidade: os testes da janela correram até ao fim", error == null, error?.ToString() ?? "");
            S10(check);
            BarraLateral(check);
            IpsDoTelemovel(check);
            NomesDeRede(check);
            CartaoDaConta(check);
            ConfiancaCaduca(check);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    /// <summary>Um settings.json ilegível no arranque não é gravado; o interruptor das estatísticas tem de o dizer.</summary>
    static void S1(Action<string, bool, string> check, string tmp)
    {
        var path = Path.Combine(tmp, "settings.json");
        File.WriteAllText(path, """{"StatsAccepted":true,"StatsOff":false}""");
        Settings session;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            session = Store.Load(path, () => new Settings());
        session.StatsOff = true;
        var error = MainWindow.SwitchStats(true, () => Store.Save(path, session));
        var saved = Store.Peek<Settings>(path);
        check("A escolha das estatísticas persistiu ou a interface recebeu a falha", saved.StatsOff || error != null,
            $"persistiu={saved.StatsOff}, erro comunicado={error != null}");

        // Um ficheiro que se lê continua a gravar sem erro (o caminho de sempre não muda)
        var good = Path.Combine(tmp, "settings-ok.json");
        var s = new Settings { StatsAccepted = true };
        Store.Save(good, s);
        s.StatsOff = true;
        var ok = MainWindow.SwitchStats(true, () => Store.Save(good, s));
        check("Um settings.json normal grava e não dá erro", ok == null && Store.Peek<Settings>(good).StatsOff, ok?.Message ?? "");
    }

    /// <summary>Delete log files diz quais ficaram, e nunca "apagados" com um ainda lá.</summary>
    static void S5(Action<string, bool, string> check, string tmp)
    {
        var dir = Directory.CreateDirectory(Path.Combine(tmp, "logs")).FullName;
        var log = Path.Combine(dir, "registo.log");
        File.WriteAllText(log, "2026-11-29 19:00:00 Home IP 192.0.2.7\n");
        File.WriteAllText(Path.Combine(dir, "crash.txt"), "x");
        var m = typeof(Log).GetMethod("DeleteFiles", Any, new[] { typeof(string) });
        object? result = null;
        using (new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.Read))   // aberto noutro programa: não se apaga
            result = m?.Invoke(null, new object?[] { dir });
        var left = result?.GetType().GetField("Item2")?.GetValue(result) as List<string>;
        var deleted = result?.GetType().GetField("Item1")?.GetValue(result) as int? ?? -1;
        check("Delete log files diz o ficheiro que ficou", left != null && left.SequenceEqual(new[] { "registo.log" }) && deleted == 1
            && !File.Exists(Path.Combine(dir, "crash.txt")), m == null ? "sem DeleteFiles(string)" : $"apagados={deleted}, ficaram={string.Join(",", left ?? new())}");

        var say = typeof(MainWindow).GetMethod("DeleteLogsResult", Any);
        var (text, ok) = say?.Invoke(null, new object[] { 1, new List<string> { "registo.log" } }) is ValueTuple<string, bool> r ? r : ("", true);
        var (allText, allOk) = say?.Invoke(null, new object[] { 3, new List<string>() }) is ValueTuple<string, bool> a ? a : ("", false);
        check("Com um ficheiro ainda lá, a mensagem é de erro e nomeia-o", !ok && text.Contains("registo.log") && text != Loc.T("Log files deleted."), text);
        check("Tudo apagado continua a dizer apagados", allOk && allText == Loc.T("Log files deleted."), allText);
        File.Delete(log);
    }

    static void Call(string name)
    {
        var m = typeof(Telemetry).GetMethod(name, Any, Type.EmptyTypes) ?? throw new Exception("sem " + name);
        if (m.Invoke(null, null) is Task t) t.Wait(TimeSpan.FromSeconds(10));
    }

    static string IdIn(string file)
    {
        if (!File.Exists(file)) return "";
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), "\"Id\": \"([0-9a-f]{32})\"");
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>Delete my stats com o telemetry.json sem se deixar escrever: diz-se, e nada sai até o ID novo ficar gravado.</summary>
    static void S8(Action<string, bool, string> check, string tmp)
    {
        var tf = Path.Combine(tmp, "telemetry.json");
        var sent = new List<string>();
        var gate = new object();
        try
        {
            Telemetry.TestSend = (url, body) => { lock (gate) sent.Add(url[url.LastIndexOf('/')..]); return Task.FromResult(true); };
            Telemetry.LiveFrom(() => ("servers", true, true, false));
            Telemetry.WindowFrom(() => (1240, 1.0));
            Telemetry.Start(false, () => ("cs2open", "usb", new()), true, tf, off: false);
            var oldId = IdIn(tf);
            bool forgot, unsaved;
            List<string> whileHeld;
            using (new FileStream(tf, FileMode.Open, FileAccess.Read, FileShare.None))   // SRT_Dados sem se deixar escrever
            {
                forgot = Telemetry.Forget().GetAwaiter().GetResult();
                unsaved = typeof(Telemetry).GetProperty("IdUnsaved", Any)?.GetValue(null) is true;
                lock (gate) sent.Clear();
                Telemetry.Count("probe_held");
                Call("Send");
                Call("SendLive");
                lock (gate) whileHeld = sent.ToList();
            }
            check("O servidor apagou, mas a app sabe que o ID novo não ficou gravado", forgot && unsaved && IdIn(tf) == oldId,
                $"apagado={forgot}, por gravar={unsaved}, ID no disco igual ao antigo={IdIn(tf) == oldId}");
            check("Com o ID novo por gravar não sai nenhum relatório", whileHeld.Count == 0, string.Join(",", whileHeld));

            lock (gate) sent.Clear();
            Call("SendLive");
            var unsavedAfter = typeof(Telemetry).GetProperty("IdUnsaved", Any)?.GetValue(null) is true;
            var newId = IdIn(tf);
            check("Quando o ficheiro se deixa escrever, o ID novo grava e os envios voltam", !unsavedAfter && newId != "" && newId != oldId && sent.Contains("/live"),
                $"por gravar={unsavedAfter}, ID novo no disco={newId != oldId}, enviados={string.Join(",", sent)}");

            var ui = Body(Src("Views/MainWindow.Telemetry.cs"), "async void DeleteStats_Click");
            check("Delete my stats avisa quando o ID novo não ficou gravado", ui.Contains("Telemetry.IdUnsaved") && ui.Contains("Tone.Warn"), "");
        }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null!, null!, new()), false, Path.Combine(tmp, "reset.json"));
        }
    }

    /// <summary>A escolha do hotspot e a máscara do Log: só os controlos em memória (o construtor da janela iniciaria serviços reais).</summary>
    static void Window(Action<string, bool, string> check)
    {
        var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        void Set(string name, object value) => typeof(MainWindow).GetField(name, Any)!.SetValue(window, value);
        object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, Any)?.Invoke(window, args);
        var settings = new Settings { StreamerMode = true };
        Set("_s", settings);
        Set("_accounts", new List<AccountItem>());

        // Cancel na pergunta do hotspot volta a mostrar o adaptador guardado (USB automático)
        var box = new ComboBox();
        Set("EgressCombo", box);
        var adapters = new List<Adapter> { new() { Id = "wifi-teste", IsWifi = true, Up = true, LocalIp = "192.0.2.10", Ssid = "Exemplo" } };
        Call("FillEgressCombo", adapters);
        box.SelectedIndex = 1;   // a escolha recusada
        var undo = typeof(MainWindow).GetMethod("UndoEgressPick", Any);
        undo?.Invoke(window, new object[] { adapters });
        check("Depois de recusar o hotspot, a lista mostra o adaptador guardado", undo != null && box.SelectedIndex == 0,
            undo == null ? "sem UndoEgressPick" : $"índice mostrado={box.SelectedIndex}, esperado=0");
        settings.EgressAdapterId = "wifi-teste";
        box.SelectedIndex = 0;
        undo?.Invoke(window, new object[] { adapters });
        check("Com o hotspot guardado, a reposição mostra o hotspot", box.SelectedIndex == 1, $"índice={box.SelectedIndex}");
        settings.EgressAdapterId = null;
        var changed = Body(Src("Views/MainWindow.Protection.cs"), "async void EgressCombo_Changed");
        var refusals = changed.Split("UndoEgressPick(_last.Adapters);").Length - 1;
        check("Os dois caminhos de recusa (sem rede e Cancel) repõem a escolha", refusals == 2 && !changed.Contains("                FillEgressCombo(_last.Adapters);\n                return;"),
            $"reposições={refusals}");

        // Mudar o IP de casa conserva a máscara das linhas anteriores, no ecrã, no Copy all e no relatório de erro
        var entries = new ObservableCollection<LogEntry>();
        Set("_log", entries);
        settings.LastHomeIp = "192.0.2.7";
        Set("_homePublic", settings.LastHomeIp);
        var entry = new LogEntry { Text = "Joining 192.0.2.7:27015" };
        entries.Add(entry);
        Call("RemaskLog");
        var before = !entry.Shown?.Contains("192.0.2.7") ?? false;
        settings.LastHomeIp = "192.0.2.8";
        Set("_homePublic", settings.LastHomeIp);
        Call("RemaskLog");
        var copy = MainWindow.LogCopyText(entries);
        check("Mudar o IP de casa conserva a máscara das linhas anteriores", before && !copy.Contains("192.0.2.7"),
            $"mascarado antes={before}, cópia={copy}");
        var newer = new LogEntry { Text = "Home IP 192.0.2.8" };
        entries.Add(newer);
        Call("RemaskLog");
        check("O IP de casa novo também fica escondido", !(newer.Shown ?? newer.Text).Contains("192.0.2.8"), newer.Shown ?? "");
        var hide = Call("HomeIpsToHide") as string[];
        check("O relatório de erro esconde também o IP de casa de antes", hide != null && hide.Contains("192.0.2.7") && hide.Contains("192.0.2.8"),
            hide == null ? "sem HomeIpsToHide" : string.Join(",", hide));
        // 1.2.0: o que vai no .zip vem de ReportParts, o mesmo para Save bug report e o formulário Report a problem
        check("Save bug report usa essa lista", Body(Src("Views/MainWindow.Report.cs"), "async Task<(string Now").Contains("var hide = HomeIpsToHide().ToList();")
            && Body(Src("Views/MainWindow.Report.cs"), "async void ExportReport_Click").Contains("= await ReportParts();"), "");
        settings.StreamerMode = false;
        Call("RemaskLog");
        check("Com Hide usernames desligado o Log mostra tudo", entry.Shown == entry.Text, entry.Shown ?? "");
    }

    /// <summary>Remover a bandeira de um jogador seguido refaz What the app contacts, como desligar Follow.</summary>
    static void S10(Action<string, bool, string> check)
    {
        var remove = Body(Src("Views/MainWindow.Players.cs"), "void RemoveFlag(PlayerFlag f)");
        check("Remover uma bandeira seguida atualiza What the app contacts", remove.Contains("ShowContacts();"), remove.Length == 0 ? "sem RemoveFlag" : "");
    }

    /// <summary>
    /// A barra lateral está sempre no ecrã: com o telemóvel no Wi-Fi de casa, o IP do telemóvel é o de casa e tem de ficar escondido como
    /// na caixa de casa (meio escondido; todo com Hide usernames), nunca inteiro.
    /// </summary>
    static void BarraLateral(Action<string, bool, string> check)
    {
        var side = typeof(MainWindow).GetMethod("SideIpShown", Any);
        string Side(string? egress, bool isHome, bool show, bool streamer, bool reveal) =>
            side?.Invoke(null, new object?[] { egress, isHome, show, streamer, reveal }) as string ?? "<sem SideIpShown>";
        var casa = Side("198.51.100.23", isHome: true, show: true, streamer: false, reveal: false);
        check("Barra lateral: o IP de casa (telemóvel no Wi-Fi de casa) nunca aparece inteiro", side != null && !casa.Contains("198.51.100.23") && casa.Length > 0, casa);
        var oculto = Side("198.51.100.23", isHome: true, show: true, streamer: true, reveal: false);
        check("Barra lateral: com Hide usernames o IP de casa fica todo escondido", side != null && !oculto.Contains("198") && !oculto.Contains("23"), oculto);
        check("Barra lateral: o olho mostra-o, como na caixa de casa", Side("198.51.100.23", true, true, false, true) == "198.51.100.23", "");
        check("Barra lateral: o IP do telemóvel aparece sem Hide usernames", Side("203.0.113.5", false, true, false, false) == "203.0.113.5", "");
        var telemovel = Side("203.0.113.5", false, true, true, false);
        check("Barra lateral: com Hide usernames o IP do telemóvel também fica todo escondido; o olho mostra-o",
            !telemovel.Contains("203") && !telemovel.Contains("113") && telemovel.Length > 0 && Side("203.0.113.5", false, true, true, true) == "203.0.113.5", telemovel);
        check("Barra lateral: nada a meio de uma troca ou sem telemóvel", Side("203.0.113.5", false, false, false, false) == "" && Side(null, false, true, false, false) == "", "");
        check("Barra lateral: a janela usa SideIpShown", Body(Src("Views/MainWindow.Protection.cs"), "void ShowIps()").Contains("SideIp.Text = SideIpShown("), "");
    }

    /// <summary>
    /// Com Hide usernames (modo streamer), o IP de casa ficava escondido mas os IPs da operadora em Previous IPs, a caixa do IP, os toasts,
    /// o Log e as cópias mostravam-nos inteiros. Agora saem todos como •••.•••.•••.•••, com o olho a mostrá-los, e Copy IP só com ele.
    /// </summary>
    static void IpsDoTelemovel(Action<string, bool, string> check)
    {
        const string ip = "203.0.113.45";
        var entry = new IpHistoryEntry { Time = new DateTime(2026, 1, 2, 10, 30, 0), Ip = ip, Isp = "Exemplo Movel · Lisboa · Portugal", Reason = "trocado" };
        var shown = typeof(IpHistoryEntry).GetMethod("Shown", Any);
        var oculto = shown?.Invoke(entry, new object[] { true }) as IpHistoryEntry;
        check("Previous IPs: com Hide usernames a linha mostra o IP todo escondido e só a operadora",
            oculto != null && oculto.Ip == "•••.•••.•••.•••" && oculto.Isp == "Exemplo Movel" && !oculto.IspShort!.Contains("Lisboa")
            && oculto.ReasonText == entry.ReasonText && oculto.TimeText == entry.TimeText && entry.Ip == ip && entry.Isp!.Contains("Lisboa"),
            oculto == null ? "<sem IpHistoryEntry.Shown>" : $"{oculto.Ip} | {oculto.Isp}");
        check("Previous IPs: sem Hide usernames a linha fica como está", shown?.Invoke(entry, new object[] { false }) == entry, "");

        var mask = typeof(Fmt).GetMethod("MaskIps", Any);
        string Mask(string t) => mask?.Invoke(null, new object?[] { t }) as string ?? "<sem Fmt.MaskIps>";
        var linha = Mask("IP changed: 198.51.100.7 → 203.0.113.45. Same range (203.0.x.x) as 203.0.113.9. Server 192.0.2.10:27015 (v1.2.0)");
        check("Toasts e Log: todos os IPs e as faixas saem, o resto fica",
            !linha.Contains("198.51") && !linha.Contains("203.0") && !linha.Contains("192.0") && linha.Contains("•••.•••.x.x")
            && linha.Contains("IP changed: •••.•••.•••.••• → •••.•••.•••.•••.") && linha.Contains(":27015") && linha.Contains("v1.2.0"), linha);

        var phone = typeof(MainWindow).GetMethod("PhoneIpShown", Any);
        string Phone(bool streamer, bool reveal) => phone?.Invoke(null, new object?[] { ip, streamer, reveal }) as string ?? "<sem PhoneIpShown>";
        check("Caixa do IP: o IP do telemóvel todo escondido com Hide usernames, inteiro sem ele ou com o olho",
            Phone(true, false) == "•••.•••.•••.•••" && Phone(false, false) == ip && Phone(true, true) == ip, Phone(true, false));
        var isp = typeof(MainWindow).GetMethod("PhoneIspShown", Any);
        var info = new Net.IpInfo("Exemplo Movel", "Lisboa", "Portugal", true, false);
        var ispOculto = isp?.Invoke(null, new object?[] { info, true, false }) as string ?? "<sem PhoneIspShown>";
        check("Caixa do IP: com Hide usernames a linha de baixo não diz a cidade nem o país",
            ispOculto == "Exemplo Movel" && isp?.Invoke(null, new object?[] { info, false, false }) as string == info.Short, ispOculto);
        var copy = typeof(MainWindow).GetMethod("CopyIpShown", Any);
        bool Copy(bool streamer, bool reveal) => copy?.Invoke(null, new object[] { true, true, streamer, reveal }) is true;
        check("Copy IP: some com o IP escondido (a área de transferência levava-o), volta com o olho", copy != null && !Copy(true, false) && Copy(true, true) && Copy(false, false), "");

        var prot = Src("Views/MainWindow.Protection.cs");
        var ips = Body(prot, "void ShowIps()");
        check("Caixa do IP: a janela usa PhoneIpShown, PhoneIspShown e CopyIpShown",
            ips.Contains("isHome ? HomeIpShown(_egressPublic, streamer, _reveal) : PhoneIpShown(_egressPublic, streamer, _reveal)")
            && ips.Contains("onPhone ? PhoneIpShown(_egressPublic, streamer, _reveal)") && ips.Contains("PhoneIspShown(_egressInfo, streamer, _reveal)")
            && ips.Contains("CopyIpShown(_egressPublic != null, inUse, streamer, _reveal)") && Body(prot, "void CopyEgressIp_Click(").Contains("CopyIpShown("), "");
        check("Previous IPs: a lista passa por ShowHistory, ao abrir, a cada mudança, com Hide usernames e com o olho",
            Body(prot, "void ShowHistory()").Contains("h.Shown(true)") && Src("MainWindow.xaml.cs").Contains("_history.CollectionChanged += (_, _) => { if (History.ItemsSource != _history) ShowHistory(); };")
            && Body(Src("Views/MainWindow.Recording.cs"), "void ApplyHideLogins()").Contains("ShowHistory();") && Body(prot, "void Reveal_Click(").Contains("ShowHistory();"), "");
        var feedback = Src("Views/MainWindow.Feedback.cs");
        check("Toasts, diálogos, avisos e a caixa Status escondem os IPs no ecrã e na cópia",
            Body(feedback, "void Toast(string text, Tone tone)").Contains("text = Screen(text);") && feedback.Contains("DialogText.Text = Screen(Loc.T(text));")
            && Src("Views/MainWindow.Notices.cs").Contains("Text = Screen(Loc.T(n.Text))") && Src("Views/MainWindow.Notices.cs").Contains("Clipboard.SetText(Screen(Loc.T(n.Text)))")
            && Body(prot, "void SetHero(").Contains("HeroSub.Text = Screen(sub);") && Body(Src("Views/MainWindow.Recording.cs"), "void ApplyHideLogins()").Contains("RemaskHero();"), "");
        check("Log no ecrã (e Copy all): MaskLog esconde todos os IPs, não só o de casa", Body(Src("Views/MainWindow.Window.cs"), "void MaskLog(LogEntry e)").Contains("text = Fmt.MaskIps(text);"), "");
    }

    /// <summary>
    /// Com Hide usernames, os nomes de Wi-Fi saem do Log no ecrã (e do Copy all), da caixa do telemóvel e da pergunta do hotspot, como já
    /// saíam dos Checks: o SSID de casa encontra a casa em mapas públicos, e o hotspot de um iPhone tem muitas vezes o nome do dono.
    /// </summary>
    static void NomesDeRede(Action<string, bool, string> check)
    {
        var hide = typeof(MainWindow).GetMethod("HideNetworkNames", Any);
        string Hide(string text, params string[] names) => hide?.Invoke(null, new object[] { text, names }) as string ?? "<sem HideNetworkNames>";
        var agora = Hide("Phone connection: hotspot \"iPhone de Exemplo\" on Wi-Fi.", "iPhone de Exemplo");
        check("Log: o hotspot de agora sai como •••", hide != null && !agora.Contains("Exemplo") && agora.Contains("•••"), agora);
        var antes = Hide("The phone's Wi-Fi is on (connected to RedeAntiga). Turn it off before you turn on protection.");
        check("Log: um nome de rede de antes, nas linhas da app, também sai", !antes.Contains("RedeAntiga") && antes.Contains("(connected to •••)"), antes);
        var solto = Hide("Wi-Fi CasaExemplo5G dropped", "CasaExemplo5G", "ab", null!);
        check("Log: um nome conhecido sai onde estiver; nomes de 1 ou 2 letras não mexem no resto", !solto.Contains("CasaExemplo5G") && solto.Contains("dropped"), solto);
        var mask = Body(Src("Views/MainWindow.Window.cs"), "void MaskLog(LogEntry e)");
        check("Log: MaskLog esconde os nomes de rede", mask.Contains("HideNetworkNames(text, NetworkNames())"), "");
        check("Caixa do telemóvel: o Wi-Fi do telemóvel passa por NetShown", Src("Views/MainWindow.Phone.cs").Contains("Loc.F(\"Connected to {0}.\", NetShown(info.WifiSsid))"), "");
        check("Pergunta do hotspot: o nome passa por NetShown (Connection e Phone setup)", Src("Views/MainWindow.Protection.cs").Contains("HotspotAskText(NetShown(a.Ssid))")
            && Src("Views/MainWindow.Phone.cs").Contains("HotspotAskText(NetShown(ssid))") && !System.Text.RegularExpressions.Regex.IsMatch(Src("Views/MainWindow.Phone.cs") + Src("Views/MainWindow.Protection.cs"), @"HotspotAskText\((?!NetShown\(|string )"), "");
        check("Save bug report continua a escrever (hidden)", Report.HideSsids("x (connected to Casa) y") == "x (connected to (hidden)) y", "");
    }

    /// <summary>
    /// A confiança na ligação do telemóvel caduca quando o IP não responde: no USB do Android a chave (adaptador e IP local) fica igual
    /// quando o telemóvel passa para o Wi-Fi de casa, e uma confiança sem prazo deixava o CS2 sair com o IP de casa.
    /// </summary>
    static void ConfiancaCaduca(Action<string, bool, string> check)
    {
        var lapsed = typeof(MainWindow).GetMethod("TrustLapsed", Any);
        var t0 = new DateTime(2026, 12, 5, 20, 0, 0);
        bool L(string? verified, string? key, DateTime? since, int fails, bool cs2, DateTime now) => lapsed?.Invoke(null, new object?[] { verified, key, since, fails, cs2, now }) is true;
        // CS2 fechado: 2 minutos sem resposta
        check("Telemóvel, CS2 fechado: com a falha há menos de 2 min, a confiança fica", lapsed != null && !L("k1", "k1", t0, 1, false, t0.AddSeconds(119)), "");
        check("Telemóvel, CS2 fechado: 2 min sem resposta tiram a confiança", L("k1", "k1", t0, 2, false, t0.AddMinutes(2)), "");
        // CS2 aberto: 2 medições falhadas seguidas (cerca de 30 s), uma partida não começa nesse tempo
        check("Telemóvel, CS2 aberto: uma medição falhada ainda não tira a confiança", !L("k1", "k1", t0, 1, true, t0.AddSeconds(15)), "");
        check("Telemóvel, CS2 aberto: duas medições falhadas seguidas tiram a confiança, sem esperar 2 min", L("k1", "k1", t0, 2, true, t0.AddSeconds(15)), "");
        check("Telemóvel: o prazo com o CS2 aberto é de 2 medições e sem ele de 2 min",
            MainWindow.TrustLapseChecks == 2 && MainWindow.TrustLapse == TimeSpan.FromMinutes(2), "");
        check("Telemóvel: a responder (sem falha), nada caduca", !L("k1", "k1", null, 0, false, t0.AddHours(1)) && !L("k1", "k1", null, 0, true, t0.AddHours(1)), "");
        check("Telemóvel: nada a tirar sem confiança, ou noutra ligação", !L(null, "k1", t0, 9, true, t0.AddHours(1)) && !L("k0", "k1", t0, 9, true, t0.AddHours(1)), "");
        var src = Src("Views/MainWindow.Protection.cs");
        check("Telemóvel: as falhas seguidas contam-se e voltam a 0 com uma resposta", src.Contains("_noAnswerChecks = _noAnswerSince == null ? 0 : _noAnswerChecks + 1;"), "");
        check("Telemóvel: o Wi-Fi do telemóvel visto no adb tira a confiança logo", Src("Views/MainWindow.Phone.cs").Contains("Log.Warn(t); _verifiedKey = null; }"), "");
        var body = Body(Src("Views/MainWindow.Protection.cs"), "async Task RefreshPublicIpsCore(");
        var at = body.IndexOf("if (TrustLapsed(_verifiedKey, key, _noAnswerSince, _noAnswerChecks, Steam.Cs2Running, DateTime.Now))", StringComparison.Ordinal);
        check("Telemóvel: a medição tira a confiança e manda o Guard bloquear", at > 0 && body.IndexOf("_verifiedKey = null;", at, StringComparison.Ordinal) > at
            && body.IndexOf("SyncNow(force: true)", at, StringComparison.Ordinal) > at && at > body.IndexOf("_noAnswerSince = NoAnswerSince(", StringComparison.Ordinal), at < 0 ? "sem a verificação" : "");
        check("Telemóvel: o Log diz porquê e que fica bloqueado", MainWindow.TrustLapsedText(false).Contains("blocked") && !MainWindow.TrustLapsedText(true).Contains("blocked"), "");
    }

    /// <summary>
    /// O cartão e a dica de uma conta com Hide usernames: sem SteamID64 (leva ao perfil e liga as outras contas ao streamer) e sem o
    /// endereço dos servidores (onde joga). Sem Hide usernames, tudo como antes.
    /// </summary>
    static void CartaoDaConta(Action<string, bool, string> check)
    {
        var meta = new AccountMeta
        {
            LastServer = "198.51.100.40:27015", LastServerAt = DateTime.Now.AddMinutes(-5),
            ServerBans = new() { ["203.0.113.9:27015"] = new ServerBan { At = DateTime.Now.AddDays(-1) } },
        };
        var a = new AccountItem(new LocalAccount("76561198000000123", "login_exemplo", "Nome", false, 0), meta) { Streamer = true };
        var shown = string.Join("\n", a.Tip, a.LastServerText, a.ServerBansTip);
        check("Conta com Hide usernames: nem o SteamID64 nem os endereços dos servidores", !shown.Contains("76561198000000123") && !shown.Contains("198.51.100.40") && !shown.Contains("203.0.113.9"), shown);
        a.Streamer = false;
        var all = string.Join("\n", a.Tip, a.LastServerText, a.ServerBansTip);
        check("Conta sem Hide usernames: o SteamID64 e os endereços continuam lá", all.Contains("76561198000000123") && all.Contains("198.51.100.40") && all.Contains("203.0.113.9"), all);
    }
}
