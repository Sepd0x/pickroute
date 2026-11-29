#nullable enable
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// 29 nov., terceira auditoria externa à 1.1.0: S1, S5, S8, C4, C1 e S10, a parte da
// privacidade. Cada verificação falhava em f390e7f. O que é novo lê-se por reflexão, para o ficheiro compilar no código de antes.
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
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    /// <summary>S1: um settings.json ilegível no arranque não é gravado; o interruptor das estatísticas tem de o dizer.</summary>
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
        check("Auditoria 3 S1: a escolha das estatísticas persistiu ou a interface recebeu a falha", saved.StatsOff || error != null,
            $"persistiu={saved.StatsOff}, erro comunicado={error != null}");

        // Um ficheiro que se lê continua a gravar sem erro (o caminho de sempre não muda)
        var good = Path.Combine(tmp, "settings-ok.json");
        var s = new Settings { StatsAccepted = true };
        Store.Save(good, s);
        s.StatsOff = true;
        var ok = MainWindow.SwitchStats(true, () => Store.Save(good, s));
        check("Auditoria 3 S1: um settings.json normal grava e não dá erro", ok == null && Store.Peek<Settings>(good).StatsOff, ok?.Message ?? "");
    }

    /// <summary>S5: Delete log files diz quais ficaram, e nunca "apagados" com um ainda lá.</summary>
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
        check("Auditoria 3 S5: Delete log files diz o ficheiro que ficou", left != null && left.SequenceEqual(new[] { "registo.log" }) && deleted == 1
            && !File.Exists(Path.Combine(dir, "crash.txt")), m == null ? "sem DeleteFiles(string)" : $"apagados={deleted}, ficaram={string.Join(",", left ?? new())}");

        var say = typeof(MainWindow).GetMethod("DeleteLogsResult", Any);
        var (text, ok) = say?.Invoke(null, new object[] { 1, new List<string> { "registo.log" } }) is ValueTuple<string, bool> r ? r : ("", true);
        var (allText, allOk) = say?.Invoke(null, new object[] { 3, new List<string>() }) is ValueTuple<string, bool> a ? a : ("", false);
        check("Auditoria 3 S5: com um ficheiro ainda lá, a mensagem é de erro e nomeia-o", !ok && text.Contains("registo.log") && text != Loc.T("Log files deleted."), text);
        check("Auditoria 3 S5: tudo apagado continua a dizer apagados", allOk && allText == Loc.T("Log files deleted."), allText);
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

    /// <summary>S8: Delete my stats com o telemetry.json sem se deixar escrever: diz-se, e nada sai até o ID novo ficar gravado.</summary>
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
            check("Auditoria 3 S8: o servidor apagou, mas a app sabe que o ID novo não ficou gravado", forgot && unsaved && IdIn(tf) == oldId,
                $"apagado={forgot}, por gravar={unsaved}, ID no disco igual ao antigo={IdIn(tf) == oldId}");
            check("Auditoria 3 S8: com o ID novo por gravar não sai nenhum relatório", whileHeld.Count == 0, string.Join(",", whileHeld));

            lock (gate) sent.Clear();
            Call("SendLive");
            var unsavedAfter = typeof(Telemetry).GetProperty("IdUnsaved", Any)?.GetValue(null) is true;
            var newId = IdIn(tf);
            check("Auditoria 3 S8: quando o ficheiro se deixa escrever, o ID novo grava e os envios voltam", !unsavedAfter && newId != "" && newId != oldId && sent.Contains("/live"),
                $"por gravar={unsavedAfter}, ID novo no disco={newId != oldId}, enviados={string.Join(",", sent)}");

            var ui = Body(Src("Views/MainWindow.Telemetry.cs"), "async void DeleteStats_Click");
            check("Auditoria 3 S8: Delete my stats avisa quando o ID novo não ficou gravado", ui.Contains("Telemetry.IdUnsaved") && ui.Contains("Tone.Warn"), "");
        }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null!, null!, new()), false, Path.Combine(tmp, "reset.json"));
        }
    }

    /// <summary>C1 e C4: só os controlos em memória (o construtor da janela iniciaria serviços reais).</summary>
    static void Window(Action<string, bool, string> check)
    {
        var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        void Set(string name, object value) => typeof(MainWindow).GetField(name, Any)!.SetValue(window, value);
        object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, Any)?.Invoke(window, args);
        var settings = new Settings { StreamerMode = true };
        Set("_s", settings);
        Set("_accounts", new List<AccountItem>());

        // C1: Cancel na pergunta do hotspot volta a mostrar o adaptador guardado (USB automático)
        var box = new ComboBox();
        Set("EgressCombo", box);
        var adapters = new List<Adapter> { new() { Id = "wifi-teste", IsWifi = true, Up = true, LocalIp = "192.0.2.10", Ssid = "Exemplo" } };
        Call("FillEgressCombo", adapters);
        box.SelectedIndex = 1;   // a escolha recusada
        var undo = typeof(MainWindow).GetMethod("UndoEgressPick", Any);
        undo?.Invoke(window, new object[] { adapters });
        check("Auditoria 3 C1: depois de recusar o hotspot, a lista mostra o adaptador guardado", undo != null && box.SelectedIndex == 0,
            undo == null ? "sem UndoEgressPick" : $"índice mostrado={box.SelectedIndex}, esperado=0");
        settings.EgressAdapterId = "wifi-teste";
        box.SelectedIndex = 0;
        undo?.Invoke(window, new object[] { adapters });
        check("Auditoria 3 C1: com o hotspot guardado, a reposição mostra o hotspot", box.SelectedIndex == 1, $"índice={box.SelectedIndex}");
        settings.EgressAdapterId = null;
        var changed = Body(Src("Views/MainWindow.Protection.cs"), "async void EgressCombo_Changed");
        var refusals = changed.Split("UndoEgressPick(_last.Adapters);").Length - 1;
        check("Auditoria 3 C1: os dois caminhos de recusa (sem rede e Cancel) repõem a escolha", refusals == 2 && !changed.Contains("                FillEgressCombo(_last.Adapters);\n                return;"),
            $"reposições={refusals}");

        // C4: mudar o IP de casa conserva a máscara das linhas anteriores, no ecrã, no Copy all e no relatório de erro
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
        check("Auditoria 3 C4: mudar o IP de casa conserva a máscara das linhas anteriores", before && !copy.Contains("192.0.2.7"),
            $"mascarado antes={before}, cópia={copy}");
        var newer = new LogEntry { Text = "Home IP 192.0.2.8" };
        entries.Add(newer);
        Call("RemaskLog");
        check("Auditoria 3 C4: o IP de casa novo também fica escondido", !(newer.Shown ?? newer.Text).Contains("192.0.2.8"), newer.Shown ?? "");
        var hide = Call("HomeIpsToHide") as string[];
        check("Auditoria 3 C4: o relatório de erro esconde também o IP de casa de antes", hide != null && hide.Contains("192.0.2.7") && hide.Contains("192.0.2.8"),
            hide == null ? "sem HomeIpsToHide" : string.Join(",", hide));
        check("Auditoria 3 C4: Save bug report usa essa lista", Body(Src("Views/MainWindow.Report.cs"), "async void ExportReport_Click").Contains("var hide = HomeIpsToHide();"), "");
        settings.StreamerMode = false;
        Call("RemaskLog");
        check("Auditoria 3 C4: com Hide usernames desligado o Log mostra tudo", entry.Shown == entry.Text, entry.Shown ?? "");
    }

    /// <summary>S10: remover a bandeira de um jogador seguido refaz What the app contacts, como desligar Follow.</summary>
    static void S10(Action<string, bool, string> check)
    {
        var remove = Body(Src("Views/MainWindow.Players.cs"), "void RemoveFlag(PlayerFlag f)");
        check("Auditoria 3 S10: remover uma bandeira seguida atualiza What the app contacts", remove.Contains("ShowContacts();"), remove.Length == 0 ? "sem RemoveFlag" : "");
    }
}
