#nullable enable
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// 29 nov., a terceira auditoria externa à 1.1.0, a parte de Settings e
// das atualizações, um teste por achado, cada um falhava no main de antes (f390e7f):
// U1 uma procura que volta depois de mudar Get test versions (ou desligar Check for updates) já não grava a versão do canal antigo,
//    e a procura repete-se no canal novo (também a do Check now, que passa pelo mesmo caminho);
// U2 a lista do GitHub dá a versão mais recente que se pode instalar (exe, .sha256 e .sig), como o Worker (worker/stats/src/latest.js);
// S3 Open data folder e Get key dizem quando não abriram (e se o link ficou copiado);
// S6 a chave editada na caixa escondida não volta à antiga quando a caixa se esconde outra vez (Hide usernames);
// C2 Servers guarda e mostra a porta predefinida que usou (70000 dá 27015 nos três sítios).
// Os membros novos leem-se por reflexão, para o ficheiro compilar também no código de antes (e aí falhar).
static class SettingsAtualizacoesTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static string Body(string src, string start)
    {
        var i = src.IndexOf(start, StringComparison.Ordinal);
        if (i < 0) return "";
        var b = src[i..];
        var end = b.IndexOf("\n    }\n", StringComparison.Ordinal);
        return end < 0 ? b : b[..end];
    }

    public static void Run(Action<string, bool, string> check)
    {
        U1(check).GetAwaiter().GetResult();
        U2(check);
        S3(check);
        C2(check);
        S2(check);
        Exception? error = null;
        var t = new Thread(() => { try { S6(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Auditoria 3 Settings: o cenário da chave correu até ao fim", error == null, error?.ToString() ?? "");
    }

    // ---------------- U1: a resposta de uma procura feita noutro canal
    static async Task U1(Action<string, bool, string> check)
    {
        var take = typeof(MainWindow).GetMethod("TakeCheck", Stat);
        check("Auditoria 3 U1: há uma regra para aceitar ou largar a resposta de uma procura", take != null, "");
        var now = new DateTime(2026, 11, 29, 21, 0, 0);
        var beta = Updater.FromTag("v1.2.0-beta.1", test: true)!;

        // Get test versions ligado, a procura vai; desliga-se antes de o GitHub responder (o que TestVersions_Click faz)
        var s = new Settings { CheckUpdates = true, TestVersions = true };
        var answer = new TaskCompletionSource<Updater.Release>();
        bool? asked = null;
        var running = MainWindow.RunCheck(s, true, now, null, github: (test, ct) => { asked = test; return answer.Task; });
        s.TestVersions = false;
        s.UpdateLatest = null;
        s.UpdateLatestTest = false;
        answer.SetResult(beta);
        var res = await running;
        check("Auditoria 3 U1: a procura foi feita no canal de teste", asked == true && res?.Release == beta, asked?.ToString() ?? "null");
        if (take == null) return;
        bool Take(Settings x, bool test, Updater.CheckResult r) => (bool)take.Invoke(null, [x, test, r, now])!;

        check("Auditoria 3 U1: a resposta do canal de teste, chegada depois de o desligar, não se aceita", !Take(s, true, res!), "");
        check("Auditoria 3 U1: e a beta não fica como versão conhecida", s.UpdateLatest == null && !s.UpdateLatestTest && s.LastUpdateCheck == null,
            $"{s.UpdateLatest} {s.UpdateLatestTest} {s.LastUpdateCheck}");
        check("Auditoria 3 U1: o botão Update e o Check now não a anunciam", !(s.CheckUpdates && Updater.IsNewer(s.UpdateLatest, "1.1.0"))
            && MainWindow.CheckNowSays(null, null, s.UpdateLatest, s.UpdateLatestTest, "1.1.0") == "Not checked yet.", "");

        // Check for updates desligado a meio: também se larga
        var off = new Settings { CheckUpdates = false, TestVersions = false };
        check("Auditoria 3 U1: com Check for updates desligado a meio, a resposta também se larga",
            !Take(off, false, new(Updater.FromTag("v1.1.1")!, false)) && off.UpdateLatest == null, off.UpdateLatest ?? "");

        // no mesmo canal fica tudo como era
        var same = new Settings { CheckUpdates = true, TestVersions = false, UpdateLatest = "1.1.1" };
        var ok = Take(same, false, new(Updater.FromTag("v1.1.2")!, false));
        check("Auditoria 3 U1: no mesmo canal a resposta aceita-se como antes", ok && same.UpdateLatest == "1.1.2" && !same.UpdateLatestTest && same.LastUpdateCheck == now,
            $"{same.UpdateLatest} {same.LastUpdateCheck}");
        var kept = Take(same, false, new(null, true));
        check("Auditoria 3 U1: \"nada mais novo\" do Worker continua a deixar o que o GitHub disse", kept && same.UpdateLatest == "1.1.2", same.UpdateLatest ?? "");
        Take(same, false, new(null, false));
        check("Auditoria 3 U1: \"nada\" do GitHub continua a limpar a versão conhecida", same.UpdateLatest == null, same.UpdateLatest ?? "");

        var upd = Src("Views", "MainWindow.Update.cs");
        var body = Body(upd, "async Task<UpdateCheckResult> CheckForUpdates(");
        check("Auditoria 3 U1: a procura guarda o canal antes de perguntar e usa a regra depois",
            body.Contains("var test = _s.TestVersions;") && body.Contains("TakeCheck(_s, test, res, DateTime.Now)")
            && body.IndexOf("var test = _s.TestVersions;", StringComparison.Ordinal) < body.IndexOf("await RunCheck(", StringComparison.Ordinal), "");
        check("Auditoria 3 U1: um pedido com outra procura a correr repete-se no fim, no canal de agora",
            body.Contains("if (_checkingUpdate) { _checkAgain |= force;") && body.Contains("if (_checkAgain) { _checkAgain = false; _ = CheckForUpdates(force: true); }"), "");
        check("Auditoria 3 U1: o Check now passa pelo mesmo caminho", Body(upd, "async void CheckNow_Click(").Contains("await CheckForUpdates(force: true)"), "");
    }

    // ---------------- U2: a release mais recente que se pode instalar
    static void U2(Action<string, bool, string> check)
    {
        string A(string tag, string name) => $$"""{"name":"{{name}}","size":5,"browser_download_url":"https://github.com/Sepd0x/pickroute/releases/download/{{tag}}/{{name}}"}""";
        string Trio(string tag, string exe = "Pickroute.exe") => string.Join(",", A(tag, exe), A(tag, exe + ".sha256"), A(tag, exe + ".sha256.sig"));
        string R(string tag, bool pre, string assets) =>
            $$"""{"tag_name":"{{tag}}","prerelease":{{(pre ? "true" : "false")}},"html_url":"https://github.com/Sepd0x/pickroute/releases/tag/{{tag}}","assets":[{{assets}}]}""";

        // o cenário do relatório: 1.1.2 publicada sem ficheiros, 1.1.1 completa (o Worker dá a 1.1.1)
        var list = "[" + R("v1.1.2", false, "") + "," + R("v1.1.1", false, Trio("v1.1.1")) + "]";
        var p = Updater.PickLatest(list);
        check("Auditoria 3 U2: com uma 1.1.2 sem ficheiros, a app oferece a 1.1.1 completa (como o Worker)",
            p is { Version: "1.1.1", Asset: "Pickroute.exe" } && p.SigUrl != null && p.ShaUrl != null && MainWindow.NoInstallReason(p, true) == null, p?.Version ?? "null");

        // só o exe, ou exe e .sha256 sem a assinatura, também não é instalável
        var half = "[" + R("v1.1.3", false, A("v1.1.3", "Pickroute.exe") + "," + A("v1.1.3", "Pickroute.exe.sha256")) + "," + R("v1.1.1", false, Trio("v1.1.1")) + "]";
        check("Auditoria 3 U2: uma release sem a assinatura não ganha à anterior assinada", Updater.PickLatest(half)?.Version == "1.1.1", Updater.PickLatest(half)?.Version ?? "");

        // no canal de teste a mesma regra
        var test = "[" + R("v1.2.0-beta.2", true, "") + "," + R("v1.2.0-beta.1", true, Trio("v1.2.0-beta.1")) + "," + R("v1.1.1", false, Trio("v1.1.1")) + "]";
        var t = Updater.PickLatest(test, test: true);
        check("Auditoria 3 U2: no canal de teste, a beta completa mais nova", t is { Version: "1.2.0-beta.1", Test: true } && t.SigUrl != null, t?.Version ?? "");
        check("Auditoria 3 U2: e o canal estável continua na 1.1.1", Updater.PickLatest(test)?.Version == "1.1.1", Updater.PickLatest(test)?.Version ?? "");

        // as releases antigas, com o CS2IPChanger.exe assinado, continuam a contar como instaláveis
        var old = "[" + R("v1.0.2", false, "") + "," + R("v1.0.1", false, Trio("v1.0.1", "CS2IPChanger.exe")) + "]";
        check("Auditoria 3 U2: uma release com o CS2IPChanger.exe assinado continua instalável", Updater.PickLatest(old) is { Version: "1.0.1", Asset: "CS2IPChanger.exe" }, Updater.PickLatest(old)?.Version ?? "");

        // nenhuma instalável: a mais recente, como antes, para o Update abrir a página e dizer porquê
        var none = "[" + R("v1.1.2", false, "") + "," + R("v1.1.1", false, A("v1.1.1", "Pickroute.exe")) + "]";
        var n = Updater.PickLatest(none);
        check("Auditoria 3 U2: sem nenhuma instalável, a mais recente (o Update abre a página e diz porquê)",
            n?.Version == "1.1.2" && MainWindow.NoInstallReason(n, true) != null, n?.Version ?? "");

        // o mesmo critério do Worker: Pickroute.exe com .sha256 e .sha256.sig
        var worker = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "worker", "stats", "src", "latest.js"));
        check("Auditoria 3 U2: o Worker continua a pedir o exe, o .sha256 e o .sig", worker.Contains("[EXE, `${EXE}.sha256`, `${EXE}.sha256.sig`].every"), "");
        check("Auditoria 3 U2: o Update volta a perguntar ao GitHub com a mesma escolha", Body(Src("Views", "MainWindow.Update.cs"), "async void Update_Click(").Contains("Updater.Latest(_s.TestVersions"), "");
    }

    // ---------------- S3: Open data folder e Get key dizem quando não abriram
    static void S3(Action<string, bool, string> check)
    {
        var says = typeof(MainWindow).GetMethod("OpenUrlSays", Stat);
        check("Auditoria 3 S3: há um texto para um link que não abriu", says != null, "");
        if (says != null)
        {
            string Says(string url, string? why, bool copied) => (string)says.Invoke(null, [url, why, copied])!;
            const string Url = "https://steamcommunity.com/dev/apikey";
            check("Auditoria 3 S3: aberto, nada a dizer", says.Invoke(null, [Url, null, false]) == null, "");
            var copied = Says(Url, "Explorer's desktop isn't running", true);
            check("Auditoria 3 S3: não abriu mas copiou: diz porquê e que é só colar",
                copied == "Couldn't open the browser (Explorer's desktop isn't running). The link is copied: paste it into your browser.", copied);
            var neither = Says(Url, "Explorer's desktop isn't running", false);
            check("Auditoria 3 S3: nem abriu nem copiou: diz o link para abrir à mão",
                neither == "Couldn't open the browser (Explorer's desktop isn't running) or copy the link. Open " + Url + " by hand.", neither);
        }
        var set = Src("Views", "MainWindow.Settings.cs");
        var data = Body(set, "void OpenData_Click(");
        check("Auditoria 3 S3: Open data folder diz quando a pasta não abriu",
            data.Contains("is string why") && data.Contains("Toast(Loc.F(\"Couldn't open the data folder: {0}\", why), Tone.Error)"), data);
        var key = Body(set, "void ApiKeyLink_Click(");
        check("Auditoria 3 S3: Get key diz quando o link não abriu", key.Contains("OpenUrl(\"https://steamcommunity.com/dev/apikey\") is string why") && key.Contains("Toast(why, Tone.Warn)"), key);
        var open = Body(Src("Views", "MainWindow.Update.cs"), "static string OpenUrl(string url)");
        check("Auditoria 3 S3: o OpenUrl devolve o que aconteceu, também quando a cópia falha",
            open.Contains("copied = false") && open.Contains("return OpenUrlSays(url, why, copied);"), open);
    }

    // ---------------- C2: a porta predefinida guardada é a que se usou
    static void C2(Action<string, bool, string> check)
    {
        var of = typeof(MainWindow).GetMethod("DefaultPortOf", Stat);
        check("Auditoria 3 C2: há uma só leitura da porta predefinida", of != null, "");
        if (of != null)
        {
            int Of(string? x) => (int)of.Invoke(null, [x])!;
            check("Auditoria 3 C2: fora de 1 a 65535 é 27015", Of("70000") == 27015 && Of("0") == 27015 && Of("-5") == 27015 && Of("abc") == 27015 && Of("") == 27015 && Of(null) == 27015, Of("70000").ToString());
            check("Auditoria 3 C2: uma porta válida fica (com espaços também)", Of("27016") == 27016 && Of(" 27020 ") == 27020 && Of("1") == 1 && Of("65535") == 65535, Of(" 27020 ").ToString());
        }
        var srv = Src("Views", "MainWindow.Servers.cs");
        check("Auditoria 3 C2: adicionar usa essa leitura", Body(srv, "int ParseInto(").Contains("var port = DefaultPortOf(DefaultPortBox.Text);"), "");
        var add = Body(srv, "async Task AddFromText(");
        check("Auditoria 3 C2: guarda e mostra a mesma porta que usou",
            add.Contains("_s.DefaultPort = DefaultPortOf(DefaultPortBox.Text);") && add.Contains("DefaultPortBox.Text = _s.DefaultPort.ToString();")
            && !add.Contains("_s.DefaultPort = int.TryParse(DefaultPortBox.Text"), "");
        check("Auditoria 3 C2: um 70000 já guardado aparece como 27015 ao abrir",
            Src("Views", "MainWindow.Settings.cs").Contains("DefaultPortBox.Text = DefaultPortOf(_s.DefaultPort.ToString()).ToString();"), "");
    }

    // ---------------- S2 (o resto): ao abrir, Warn me after mostra o valor que o aviso usa
    // A sessão das regiões arredonda no DataWarnGbOf (0.04 passa a 0.1); quem tem 0.04 guardado pela 1.1.0 via "0" na caixa ao abrir as
    // Settings, até lhe mexer, e o aviso continuava ligado. Este teste vale com o DataWarnGbOf de antes e com o dela.
    static void S2(Action<string, bool, string> check)
    {
        var open = typeof(MainWindow).GetMethod("DataWarnOnOpen", Stat);
        check("Auditoria 3 S2: há uma leitura do aviso guardado ao abrir as Settings", open != null, "");
        if (open != null)
            foreach (var saved in new[] { 0.04, 0.3, 1.5, 0, 20000, -3, double.NaN })
            {
                var (gb, text) = ((double, string))open.Invoke(null, [saved])!;
                var same = gb == MainWindow.DataWarnGbOf(saved.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                check($"Auditoria 3 S2: guardado {saved}: a caixa mostra o valor que o aviso usa",
                    same && MainWindow.DataWarnGbOf(text) == gb && (text == "0") == (gb == 0), $"aviso={gb}, caixa={text}");
            }
        var body = Body(Src("Views", "MainWindow.Settings.cs"), "void ApplySettingsToUi(");
        check("Auditoria 3 S2: as Settings usam essa leitura para o valor e para a caixa",
            body.Contains("(_s.DataWarnGb, DataWarnBox.Text) = DataWarnOnOpen(_s.DataWarnGb);"), "");
    }

    // ---------------- S6: a chave editada na caixa escondida
    static void S6(Action<string, bool, string> check)
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        void Set(string name, object? v) => typeof(MainWindow).GetField(name, Inst)!.SetValue(w, v);
        void Call(string name, params object?[] a) => typeof(MainWindow).GetMethod(name, Inst)!.Invoke(w, a);
        var s = new Settings { SteamApiKey = "antiga", StreamerMode = false };
        Set("_s", s);
        // como na janela: a caixa da chave escondida à vista, a de texto fora, as duas com a chave guardada
        var box = new TextBox { Text = "antiga", Visibility = Visibility.Collapsed };
        var pwd = new PasswordBox { Password = "antiga", Visibility = Visibility.Visible };
        Set("ApiKeyBox", box);
        Set("ApiKeyPwd", pwd);
        Set("ApiKeyShowBtn", new Button());

        // edita-se na caixa escondida (o LostFocus guarda-a); depois liga-se Hide usernames, que esconde a caixa outra vez
        pwd.Password = "nova";
        s.StreamerMode = true;
        Call("ShowApiKey", false);
        check("Auditoria 3 S6: esconder a caixa já escondida não traz a chave antiga de volta", pwd.Password == "nova", pwd.Password);
        check("Auditoria 3 S6: e as duas caixas ficam com a chave nova", box.Text == "nova", box.Text);

        // mostrar e esconder continuam a levar a chave de uma caixa para a outra
        s.StreamerMode = false;
        Call("ShowApiKey", true);
        check("Auditoria 3 S6: Show mostra a chave da caixa escondida", box.Visibility == Visibility.Visible && box.Text == "nova", box.Text);
        box.Text = "outra";
        Call("ShowApiKey", false);
        check("Auditoria 3 S6: Hide leva a chave editada à vista para a caixa escondida", pwd.Visibility == Visibility.Visible && pwd.Password == "outra", pwd.Password);
        Call("ShowApiKey", false);
        check("Auditoria 3 S6: esconder duas vezes não muda nada", pwd.Password == "outra" && box.Text == "outra", box.Text);
    }
}
