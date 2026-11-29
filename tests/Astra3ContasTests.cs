#nullable enable
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// 29 nov., terceira auditoria do Astra (Codex) à 1.1.0, área Accounts, Configs e Settings > Steam: S4 e S7 (Hide usernames deixava ver
// logins), S9 (Settings lia os localconfig.vdf de todas as contas no fio da UI), A2 (Configs lia as contas no fio da UI) e A5 (Refresh
// deixava a conta ativa desatualizada). Cada verificação de uma correção falha no main de f390e7f; o que é novo lê-se por reflexão,
// para o ficheiro compilar no código de antes.
static class Astra3ContasTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const string Mask = "••••••••";
    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");
    static string Id(int i) => (76561198000000000L + i).ToString();

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-astra3-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Exception? error = null;
            var t = new Thread(() => { try { Logins(check, tmp); } catch (Exception ex) { error = ex.GetBaseException(); } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            check("Astra3 contas: os testes da máscara dos logins correram até ao fim", error == null, error?.ToString() ?? "");
            Active(check);
            LaunchOptions(check, tmp);
            Configs(check, tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static AccountItem Item(string id, string login, string? persona, string pixel) =>
        new(new LocalAccount(id, login, persona, false, 0), new AccountMeta { AvatarPath = pixel });

    // ---------------- S4 e S7: Hide usernames
    static void Logins(Action<string, bool, string> check, string tmp)
    {
        // A imagem local evita procurar avatares na instalação do Steam
        var pixel = Path.Combine(tmp, "pixel.png");
        File.WriteAllBytes(pixel, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII="));

        // S7: sem nome público (ou só o SteamID64 como nome) o título era o login, por cima da linha que o escondia
        var bare = Item(Id(1), "login-sem-nome", null, pixel);
        var id64 = Item(Id(2), "login-so-id", Id(2), pixel);
        var named = Item(Id(3), "login-com-nome", "nightfall", pixel);
        check("S7: com a máscara desligada, a conta sem nome continua a mostrar o login no título (controlo)", bare.Name == "login-sem-nome", bare.Name);
        var raised = new List<string?>();
        bare.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        foreach (var a in new[] { bare, id64, named }) a.Streamer = true;
        check("S7: com Hide usernames, uma conta sem nome público não mostra o login no título", bare.Name != bare.Login && !bare.Tip.Contains(bare.Login), $"título={bare.Name}");
        check("S7: o nome que é só o SteamID64 também não passa a login no título", id64.Name != id64.Login && !id64.Tip.Contains(id64.Login), $"título={id64.Name}");
        check("S7: uma conta com nome do Steam mostra o nome (controlo)", named.Name == "nightfall", named.Name);
        check("S7: ligar a máscara avisa o título e a inicial (o cartão aberto muda logo)", raised.Contains(nameof(AccountItem.Name)) && raised.Contains(nameof(AccountItem.Initial)), string.Join(",", raised));
        var row = new ProfileRow(bare);
        check("S7: a linha do Profiles também não mostra o login", row.Name != bare.Login, row.Name);
        bare.Streamer = false;
        check("S7: desligar a máscara volta a mostrar o login no título (controlo)", bare.Name == bare.Login, bare.Name);

        // S4: uma conta escondida com a máscara desligada ficava com o login à vista ao ligá-la (Show hidden volta a pô-la na lista)
        var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        void Set(string name, object? value) => typeof(MainWindow).GetField(name, Any)!.SetValue(window, value);
        var settings = new Settings { StreamerMode = false, AutoStreamer = false };
        var shown = Item(Id(10), "login-na-lista", null, pixel);
        var hidden = Item(Id(11), "login-escondido", null, pixel);
        hidden.Meta.Hidden = true;
        Set("_s", settings);
        Set("_accounts", new List<AccountItem> { shown });
        Set("_accHiddenItems", new List<AccountItem> { hidden });
        Set("_log", new ObservableCollection<LogEntry>());
        Set("ApiKeyBox", new TextBox());
        Set("ApiKeyPwd", new PasswordBox());
        Set("ApiKeyShowBtn", new Button());
        var rows = new ObservableCollection<ProfileRow> { new(shown) };
        Set("_profRows", rows);
        var rowNames = 0;
        rows[0].PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ProfileRow.Name)) rowNames++; };
        settings.StreamerMode = true;
        typeof(MainWindow).GetMethod("ApplyHideLogins", Any)!.Invoke(window, null);
        check("S4: ligar Hide usernames esconde o login das contas escondidas também", hidden.LoginShown == Mask && hidden.Name != hidden.Login && !hidden.Tip.Contains(hidden.Login),
            $"login={hidden.LoginShown}, título={hidden.Name}");
        check("S4: e o das contas na lista (controlo)", shown.LoginShown == Mask, shown.LoginShown);
        check("S4: as linhas do Profiles voltam a ler o nome (a conta sem nome deixa de mostrar o login)", rowNames > 0 && rows[0].Name != shown.Login, $"avisos {rowNames}, nome={rows[0].Name}");
        settings.StreamerMode = false;
        typeof(MainWindow).GetMethod("ApplyHideLogins", Any)!.Invoke(window, null);
        check("S4: desligar volta a mostrar o login da conta escondida (controlo)", hidden.LoginShown == hidden.Login, hidden.LoginShown);

        var acc = Src("Views/MainWindow.Accounts.cs");
        var rec = Src("Views/MainWindow.Recording.cs");
        check("S4: Hide usernames nas opções de Accounts passa pelo mesmo ApplyHideLogins (as escondidas também)",
            Body(acc, "void AccOpt_Click(").Contains("ApplyHideLogins();") && !Body(acc, "void AccOpt_Click(").Contains("foreach (var a in _accounts) a.Streamer"), "");
        check("S4: na versão de gravação, os logins das contas escondidas também se desfocam (PersonalWords)",
            Body(rec, "IEnumerable<string> PersonalWords(").Contains("foreach (var a in _accounts.Concat(_accHiddenItems)) { yield return a.Login;"), "");
    }

    // ---------------- A5: Refresh não pára a vigilância da conta em uso
    static void Active(Action<string, bool, string> check)
    {
        var acc = Src("Views/MainWindow.Accounts.cs");
        var watch = Body(acc, "void WatchSteamAccounts()");
        check("A5: durante o Refresh a vigilância continua a ler a conta em uso (antes saía logo)",
            watch.Contains("if (_demo || _switching) return;") && !watch.Contains("_switching || _refreshingAcc) return;"), "");
        check("A5: durante o Refresh só a releitura da lista espera por ele", watch.Contains("if (!_refreshingAcc && (written != _loginUsersAt"), "");
        check("A5: a marca \"In use\" vem de MarkActive, pelas contas escondidas também", watch.Contains("MarkActive(_accounts.Concat(_accHiddenItems), active)"), "");

        var mark = typeof(MainWindow).GetMethod("MarkActive", Any);
        var a = new AccountItem(new LocalAccount(Id(20), "a", "a", false, 0), new AccountMeta()) { Active = true };
        var b = new AccountItem(new LocalAccount(Id(21), "b", "b", false, 0), new AccountMeta());
        var changed = mark?.Invoke(null, new object[] { new[] { a, b }, Id(21) }) as bool?;
        check("A5: MarkActive passa \"In use\" para a conta em que o Steam entrou", changed == true && !a.Active && b.Active, $"mudou={changed}, a={a.Active}, b={b.Active}");
        var again = mark?.Invoke(null, new object[] { new[] { a, b }, Id(21) }) as bool?;
        check("A5: a mesma conta outra vez não muda nada", again == false, $"{again}");
    }

    // ---------------- S9: Settings > Steam conta as launch options fora do fio da UI
    static void LaunchOptions(Action<string, bool, string> check, string tmp)
    {
        var ud = Path.Combine(tmp, "userdata");
        string Vdf(string opts) => "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"" + opts + "\"\n\t\t\t\t\t}\n\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n";
        string File3(int n, string opts)
        {
            var d = Path.Combine(ud, n.ToString(), "config");
            Directory.CreateDirectory(d);
            var f = Path.Combine(d, "localconfig.vdf");
            File.WriteAllText(f, Vdf(opts));
            return f;
        }
        File3(111, "-condebug -conclearlog");
        File3(222, "-novid");
        File3(333, "-novid -condebug -conclearlog");
        var locked = File3(444, "-condebug -conclearlog");
        var all = typeof(Cs2LaunchOptions).GetMethod("CountAll", Any);
        object? counted;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            counted = all?.Invoke(null, new object[] { ud });
        check("S9: a contagem diz quantos ficheiros não se leram (um aberto em exclusivo pelo Steam)", counted?.ToString() == "(2, 4, 1)", $"{counted}");
        check("S9: Count dá o mesmo de antes (com, total)", Cs2LaunchOptions.Count(ud) is (3, 4), $"{Cs2LaunchOptions.Count(ud)}");
        var line = typeof(MainWindow).GetMethod("LaunchOptsLine", Any);
        string? Line((int, int, int)? c) => line?.Invoke(null, new object?[] { c }) as string;
        check("S9: a linha diz quantas contas não se leram", Line((2, 4, 1))?.Contains("couldn't be read") == true && Line((2, 4, 1))!.Contains('1'), Line((2, 4, 1)) ?? "");
        check("S9: sem ficheiros por ler, as linhas de antes (controlo)",
            Line((4, 4, 0)) == Loc.F("All {0} have it.", Fmt.Count(4, "account")) && Line((3, 4, 0)) == Loc.F("{0} of {1} accounts have it.", 3, 4)
            && Line((0, 0, 0)) == Loc.T("No account has opened Steam on this PC yet.") && Line(null) == "", Line((3, 4, 0)) ?? "");

        var lo = Body(Src("Views/MainWindow.LaunchOptions.cs"), "void ShowLaunchOptions()");
        check("S9: ShowLaunchOptions conta noutro fio e só escreve a linha do último pedido",
            lo.Contains("Task.Run(() => Cs2LaunchOptions.CountAll(SteamUserData))") && lo.Contains("if (ask == _launchOptsAsk)") && !lo.Contains("var c = Cs2LaunchOptions.Count("), "");

        // Medição: o que o fio da UI esperava antes em cada visita a Settings (Count de 40 e 150 contas, ficheiros de ~150 KB como os de uma conta usada)
        var big = new System.Text.StringBuilder();
        for (var i = 0; big.Length < 150_000; i++) big.Append("\t\t\t\t\"").Append(i).Append("\" { \"LastPlayed\" \"1700000000\" }\n");
        foreach (var n in new[] { 40, 150 })
        {
            var many = Path.Combine(tmp, "ud" + n);
            for (var i = 0; i < n; i++)
            {
                var d = Path.Combine(many, (1000 + i).ToString(), "config");
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "localconfig.vdf"), Vdf("-condebug -conclearlog").Replace("\t\t\t\t}\n\t\t\t}\n\t\t}", "\t\t\t\t}\n" + big + "\t\t\t}\n\t\t}"));
            }
            Cs2LaunchOptions.Count(many);
            var times = Enumerable.Range(0, 5).Select(_ => { var sw = Stopwatch.StartNew(); Cs2LaunchOptions.Count(many); return sw.Elapsed.TotalMilliseconds; }).OrderBy(x => x).ToList();
            Console.WriteLine($"     medida S9: Count de {n} contas (150 KB cada), mediana {times[2]:0} ms: o que cada visita a Settings esperava no fio da UI");
            check($"S9: a contagem de {n} contas lê-as todas (controlo da medida)", Cs2LaunchOptions.Count(many) is (int w, int t) && w == n && t == n, $"{Cs2LaunchOptions.Count(many)}");
        }
    }

    // ---------------- A2: Configs lê os ficheiros das contas fora do fio da UI
    static void Configs(Action<string, bool, string> check, string tmp)
    {
        var ud = Path.Combine(tmp, "cfg-ud");
        var store = new Cs2ConfigStore(ud, Path.Combine(tmp, "cfg-store")) { Cs2Running = () => false };
        var ids = Enumerable.Range(1, 40).Select(Id).ToList();
        var old = DateTime.UtcNow.AddHours(-1);
        foreach (var (id, i) in ids.Select((id, i) => (id, i)))
        {
            if (i == 39) continue;   // a última conta ainda sem config
            var cfg = Path.Combine(ud, Cs2Config.Id32(id), "730", "local", "cfg");
            Directory.CreateDirectory(cfg);
            var conv = Path.Combine(cfg, Cs2Config.PathsOf(CfgPart.Convars).Local[@"local\cfg\".Length..]);
            File.WriteAllText(conv, "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"sensitivity\"\t\t\"1." + i + "\"\n\t\t\"cl_crosshairsize\"\t\t\"" + (i % 5) + "\"\n\t}\n}\n");
            File.SetLastWriteTimeUtc(conv, old);
        }
        var read = typeof(MainWindow).GetMethod("ReadCfgDisk", Any);
        check("A2: há uma leitura das configs à parte da página (ReadCfgDisk)", read != null, "");
        if (read != null)
        {
            var written = new Dictionary<string, IReadOnlyDictionary<string, string>>();
            object? View() => read.Invoke(null, new object[] { store, ids, written });
            // Corre noutro fio, várias ao mesmo tempo, enquanto este também lê: as mesmas configs e sem exceções
            var errors = 0;
            var views = new System.Collections.Concurrent.ConcurrentBag<object?>();
            Parallel.For(0, 8, _ =>
            {
                try { views.Add(Task.Run(View).Result); foreach (var id in ids) store.Read(id); }
                catch { Interlocked.Increment(ref errors); }
            });
            static object? P(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o);
            var accounts = P(views.FirstOrDefault(), "Accounts") as System.Collections.IDictionary;
            var same = accounts != null && views.All(x => (P(x, "Accounts") as System.Collections.IDictionary)?.Count == 40)
                && ids.Take(39).All(id => (P(accounts[id], "Set") as CfgSet)?.Get(CfgPart.Convars) == store.Read(id).Get(CfgPart.Convars));
            check("A2: lida fora do fio da UI, 8 de uma vez, dá as mesmas configs que Read", errors == 0 && same, $"erros {errors}, contas {accounts?.Count}");
            var last = accounts?[ids[39]];
            check("A2: a conta sem config fica vazia e sem config (HasConfig)", (P(last, "Set") as CfgSet)?.Empty == true && P(last, "HasConfig") is false, "");
            check("A2: e as que têm, com config", P(accounts?[ids[0]], "HasConfig") is true && P(accounts?[ids[0]], "Linked") is false, "");
        }
        var three = typeof(Cs2ConfigStore).GetMethod("Changed", new[] { typeof(string), typeof(CfgSet), typeof(IReadOnlyDictionary<string, string>) });
        var set0 = store.Read(ids[0]);
        check("A2: Changed com uma cópia do que a app escreveu dá a mesma data (a lista da app pode mudar no fio da UI)",
            three != null && Equals(three.Invoke(store, new object?[] { ids[0], set0, null }), store.Changed(ids[0], set0)), "");

        var cfgs = Src("Views/MainWindow.Configs.cs");
        var ask = Body(cfgs, "void ShowConfigs()");
        var fill = Body(cfgs, "void ShowConfigs(CfgDiskView disk)");
        check("A2: ShowConfigs lê noutro fio e só mostra a leitura do último pedido",
            ask.Contains("Task.Run(() => ReadCfgDisk(store, ids, written))") && ask.Contains("if (ask != _cfgAsk) return;") && !ask.Contains("Cfg.Read("), "");
        check("A2: encher a página já não vai ao disco (Read, Changed, IsLinked, HasConfig, Snapshots, Backups)",
            fill.Length > 0 && !fill.Contains("Cfg.Read(") && !fill.Contains("Cfg.Changed(") && !fill.Contains("Cfg.IsLinked(") && !fill.Contains("Cfg.HasConfig(")
            && !fill.Contains("Cfg.Snapshots()") && !fill.Contains("Cfg.Backups()"), "");
        check("A2: Accounts > Copy config to põe a conta em From mesmo que a página ainda se esteja a encher",
            Body(cfgs, "void AccCfgCopy_Click(").Contains("_cfgFromWanted = a.SteamId;") && fill.Contains("_cfgFromWanted = null;"), "");
    }
}
