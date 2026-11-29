#nullable enable
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using SRT;
using SRT.Core;

// 29 nov., o dono com 38 contas Steam: "com muitas contas pode lagar ou até quase crashar a app ao mudar entre Accounts, Configs e
// Profiles". Medido no demo com 40 e 150 contas (20 backups por conta): Accounts refazia todos os cartões em cada visita (Clear e
// Add), Configs lia todos os backup.json duas vezes e todos os ficheiros de cada conta em cada visita, Profiles abria cada sessão com
// DPAPI. Um teste por correção, cada um falhava em f9fbcda. O que é novo lê-se por reflexão, para o ficheiro compilar no código de antes.
static class ContasDesempenhoTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");
    static int Prop(object o, string name) => o.GetType().GetProperty(name, Any)?.GetValue(o) is int n ? n : -1;

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-contas-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Exception? error = null;
            var t = new Thread(() => { try { Accounts(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            check("Contas: os testes da lista de Accounts correram até ao fim", error == null, error?.ToString() ?? "");
            Backups(check, tmp);
            Reads(check, tmp);
            Sessions(check, tmp);
            AuditoriaExterna(check);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static int Sync(ObservableCollection<string> list, IReadOnlyList<string> target)
    {
        var m = typeof(MainWindow).GetMethod("SyncList", Any)?.MakeGenericMethod(typeof(string));
        return m == null ? -1 : (int)m.Invoke(null, new object[] { list, target })!;
    }

    // ---------------- Accounts: uma visita à página não volta a fazer os cartões que já estão no sítio
    static void Accounts(Action<string, bool, string> check)
    {
        var ids = Enumerable.Range(0, 150).Select(i => "conta" + i).ToList();
        var list = new ObservableCollection<string>(ids);
        var events = 0;
        list.CollectionChanged += (_, _) => events++;
        var same = Sync(list, ids.ToList());
        check("Contas: a mesma lista de 150 não mexe em nada (antes: Clear e 150 Add em cada visita)", same == 0 && events == 0 && list.SequenceEqual(ids), $"mudanças {same}, eventos {events}");

        // Os cartões (contentores) ficam os mesmos quando a ordem muda, e a lista acaba igual à pedida
        // A grelha dos cartões (UniformGrid), com um molde mínimo: sem Application não há o tema que dá ao ItemsControl o seu
        (ItemsControl Ic, ObservableCollection<string> Shown, Dictionary<string, DependencyObject> Before) Grid()
        {
            var ic = new ItemsControl
            {
                ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.UniformGrid))),
                ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(TextBlock)) },
                Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = new FrameworkElementFactory(typeof(ItemsPresenter)) },
            };
            var shown = new ObservableCollection<string>(ids.Take(40));
            ic.ItemsSource = shown;
            Layout(ic);
            return (ic, shown, shown.ToDictionary(s => s, s => ic.ItemContainerGenerator.ContainerFromItem(s)));
        }
        static void Layout(ItemsControl ic) { ic.Measure(new Size(1000, 4000)); ic.Arrange(new Rect(0, 0, 1000, 4000)); }
        static List<string> Remade(ItemsControl ic, IEnumerable<string> now, Dictionary<string, DependencyObject> before) =>
            now.Where(before.ContainsKey).Where(s => before[s] == null || !ReferenceEquals(before[s], ic.ItemContainerGenerator.ContainerFromItem(s))).ToList();

        // Como depois de Switch em Most recent: a conta usada sobe ao topo; e uma conta sai e outra entra
        var (ic, shown, before) = Grid();
        var target = new[] { shown[12] }.Concat(shown.Where((s, i) => i != 12 && s != "conta7")).Concat(new[] { "conta140" }).ToList();
        var n = Sync(shown, target);
        Layout(ic);
        var remade = Remade(ic, target, before);
        check("Contas: outra ordem, uma conta a menos e uma nova: a lista fica a pedida", n > 0 && shown.SequenceEqual(target), string.Join(",", shown.Take(5)));
        check("Contas: os cartões das contas que ficam não são feitos de novo", before.Values.All(c => c != null) && n > 0 && remade.Count == 0, $"mudanças {n}, refeitos {remade.Count}");
        // O controlo: o Clear e Add de antes refaz os 40 (o teste vê a diferença)
        var (ic2, shown2, before2) = Grid();
        var again = shown2.ToList();
        shown2.Clear();
        foreach (var s in again) shown2.Add(s);
        Layout(ic2);
        check("Contas: (controlo) Clear e Add refaziam todos os cartões", Remade(ic2, again, before2).Count == 40, $"{Remade(ic2, again, before2).Count}");

        var accounts = Src("Views/MainWindow.Accounts.cs");
        check("Contas: ApplyAccountFilter já não esvazia a lista para a encher outra vez",
            !accounts.Contains("_accShown.Clear();") && accounts.Contains("SyncList(_accShown, ids.Select(id => byId[id]).ToList());"), "");

        // Os cartões ficam feitos entre visitas: o "há 38 min" e a dica com "Checked há 2 h" dizem-se de novo ao voltar
        var a = new AccountItem(new LocalAccount("76561198000000777", "login777", "nome", false, 0),
            new AccountMeta { LastServer = "203.0.113.10:27015", LastServerAt = DateTime.Now.AddMinutes(-38) });
        var raised = new List<string>();
        a.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
        a.GetType().GetMethod("RefreshTimes", Any)?.Invoke(a, null);
        check("Contas: RefreshTimes diz outra vez a hora do último servidor e a dica", raised.Contains(nameof(AccountItem.LastServerText)) && raised.Contains(nameof(AccountItem.Tip)), string.Join(",", raised));
        check("Contas: ao voltar à página, os cartões que ficaram dizem as horas de novo",
            accounts.Contains("foreach (var a in _accShown) a.RefreshTimes();"), "");
    }

    static string Id(int i) => (76561198000000000L + i).ToString();

    // ---------------- Configs > Backups: cada backup.json lê-se uma vez, e só se desce até onde ele está
    static void Backups(Action<string, bool, string> check, string tmp)
    {
        var ud = Path.Combine(tmp, "ud");
        var root = Path.Combine(tmp, "store");
        var store = new Cs2ConfigStore(ud, root) { Cs2Running = () => false };
        var broot = Path.Combine(root, "backups");
        var t0 = new DateTime(2026, 11, 1, 12, 0, 0);
        // 40 contas com 20 backups cada (o máximo guardado), cada um com o seu local\cfg como os do Backup
        for (var a = 0; a < 40; a++)
            for (var k = 0; k < 20; k++)
            {
                var at = t0.AddMinutes(a * 20 + k);
                var dir = Path.Combine(broot, Cs2Config.Id32(Id(a)), $"{at:yyyyMMdd-HHmmss-fff}");
                Directory.CreateDirectory(Path.Combine(dir, "local", "cfg"));
                File.WriteAllText(Path.Combine(dir, "local", "cfg", "cs2_user_keys_0_slot0.vcfg"), "\"config\"\n{\n}\n");
                var b = new CfgBackup { SteamId = Id(a), At = at, Reason = CfgTrigger.Manual, SyncId = "s" + k, Files = new() { @"local\cfg\cs2_user_keys_0_slot0.vcfg" } };
                File.WriteAllText(Path.Combine(dir, "backup.json"), JsonSerializer.Serialize(b));
            }
        var first = store.Backups();
        var read1 = Prop(store, "BackupFilesRead");
        var sw = Stopwatch.StartNew();
        var second = store.Backups();
        var ms = sw.Elapsed.TotalMilliseconds;
        var read2 = Prop(store, "BackupFilesRead");
        check("Configs: 800 backups dão os mesmos 800 da segunda vez, com um Original por conta",
            first.Count == 800 && second.Count == 800 && second.Count(b => b.Original) == 40 && second.Select(b => b.Dir).SequenceEqual(first.Select(b => b.Dir)), $"{first.Count} / {second.Count}");
        check("Configs: a segunda vista dos backups não volta a ler nenhum backup.json (antes: os 800 em cada visita, duas vezes)",
            read1 == 800 && read2 == 800, $"lidos {read1} e depois {read2}");
        check("Configs: 800 backups vistos outra vez em menos de 75 ms (antes 150 ms com a máquina parada)", read2 == 800 && ms < 75, $"{ms:0} ms");

        // Um backup novo lê-se, um apagado sai, e o que se muda na lista devolvida não fica na seguinte
        second[0].Files.Add("x.txt");
        var newDir = Path.Combine(broot, Cs2Config.Id32(Id(3)), "20261129-120000-000");
        Directory.CreateDirectory(newDir);
        File.WriteAllText(Path.Combine(newDir, "backup.json"), JsonSerializer.Serialize(new CfgBackup { SteamId = Id(3), At = new DateTime(2026, 11, 29, 12, 0, 0), Reason = CfgTrigger.Copy }));
        var gone = first.First(b => b.SteamId == Id(5) && !b.Original).Dir;
        Directory.Delete(gone, true);
        var third = store.Backups();
        check("Configs: um backup novo aparece e um apagado sai, lendo só o novo",
            third.Count == 800 && third.Any(b => b.Dir == newDir && b.Reason == CfgTrigger.Copy) && !third.Any(b => b.Dir == gone) && Prop(store, "BackupFilesRead") == 801, $"{third.Count}, lidos {Prop(store, "BackupFilesRead")}");
        check("Configs: o que se muda num backup da lista não passa para a lista seguinte", !third.Any(b => b.Files.Contains("x.txt")), "");

        // Reescrito com Store.Save (o .tmp muda a hora da pasta): lê-se outra vez
        var redo = third.First(b => b.SteamId == Id(9));
        redo.Reason = CfgTrigger.Restore;
        Store.Save(Path.Combine(redo.Dir, "backup.json"), redo);
        check("Configs: um backup.json reescrito lê-se de novo", store.Backups().First(b => b.Dir == redo.Dir).Reason == CfgTrigger.Restore, "");

        // Uma pasta de backups que é uma junção não é seguida (como o Directory.GetFiles de antes)
        var outside = Path.Combine(tmp, "fora");
        var evilDir = Path.Combine(outside, "20261129-130000-000");
        Directory.CreateDirectory(evilDir);
        File.WriteAllText(Path.Combine(evilDir, "backup.json"), JsonSerializer.Serialize(new CfgBackup { SteamId = Id(99), At = DateTime.Now }));
        var junction = Path.Combine(broot, "junc");
        if (Mklink(junction, outside))
        {
            check("Configs: uma junção dentro dos backups não é seguida", !store.Backups().Any(b => b.SteamId == Id(99)), "");
            Directory.Delete(junction);
        }

        var cfgs = Src("Views/MainWindow.Configs.cs");
        check("Configs: Undo last sync vê a lista já lida, não lê os backups outra vez",
            cfgs.Contains("CfgUndoBtn.IsEnabled = Cfg.CanUndoWith(allBackups);") && !cfgs.Contains("Cfg.CanUndo;"), "");
    }

    static bool Mklink(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{target}\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
        p!.WaitForExit(10000);
        return Directory.Exists(link) && File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint);
    }

    // ---------------- Configs > Accounts: os ficheiros de cada conta só se leem outra vez quando mudam
    static void Reads(Action<string, bool, string> check, string tmp)
    {
        var ud = Path.Combine(tmp, "ud2");
        var store = new Cs2ConfigStore(ud, Path.Combine(tmp, "store2")) { Cs2Running = () => false };
        var a = Id(1);
        var cfg = Path.Combine(ud, Cs2Config.Id32(a), "730", "local", "cfg");
        Directory.CreateDirectory(cfg);
        var keys = Path.Combine(cfg, Cs2Config.PathsOf(CfgPart.Keys).Local[@"local\cfg\".Length..]);
        var conv = Path.Combine(cfg, Cs2Config.PathsOf(CfgPart.Convars).Local[@"local\cfg\".Length..]);
        File.WriteAllText(keys, "\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"+jump\"\n\t}\n}\n");
        File.WriteAllText(conv, "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"sensitivity\"\t\t\"1.25\"\n\t}\n}\n");
        var old = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(keys, old);
        File.SetLastWriteTimeUtc(conv, old);

        var r0 = Prop(store, "DiskReads");
        var s1 = store.Read(a);
        var s2 = store.Read(a);
        var r2 = Prop(store, "DiskReads");
        check("Configs: ler a mesma conta duas vezes sem nada mudado vai ao disco uma vez (antes: em cada visita)",
            r0 == 0 && r2 == 1 && s2.Get(CfgPart.Keys) == s1.Get(CfgPart.Keys) && s2.Get(CfgPart.Convars)!.Contains("1.25"), $"leituras {r0} e {r2}");
        s2.Files.Remove(CfgPart.Keys);
        check("Configs: mudar o que Read devolveu não muda a leitura seguinte", store.Read(a).Get(CfgPart.Keys) != null, "");

        // Escrito agora (o mesmo tamanho): lê-se de novo, com o texto novo
        File.WriteAllText(conv, "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"sensitivity\"\t\t\"2.50\"\n\t}\n}\n");
        check("Configs: um ficheiro mudado no jogo lê-se de novo", store.Read(a).Get(CfgPart.Convars)!.Contains("2.50"), "");

        // A data de "Changed in game" é a mesma com o texto já lido
        var withSet = typeof(Cs2ConfigStore).GetMethod("Changed", new[] { typeof(string), typeof(CfgSet) });
        check("Configs: Changed com a leitura já feita dá a mesma data que lendo outra vez",
            withSet != null && Equals(withSet.Invoke(store, new object?[] { a, store.Read(a) }), store.Changed(a)), "");

        // Guarda: a pasta trocada por uma junção depois de lida (os ficheiros do outro lado com a mesma hora e tamanho) não é lida
        File.SetLastWriteTimeUtc(conv, old);
        store.Read(a);
        store.Read(a);
        var outside = Path.Combine(tmp, "fora2");
        Directory.Move(cfg, outside);
        if (Mklink(cfg, outside))
        {
            check("Configs: depois de lida, a pasta trocada por uma junção não dá o que estava guardado nem o do outro lado", store.Read(a).Empty, "");
            Directory.Delete(cfg);
        }

        var cfgs = Src("Views/MainWindow.Configs.cs");
        check("Configs: a página lê cada conta uma vez por visita (Compare e a conta principal usam a mesma leitura)",
            cfgs.Contains("CfgSet SetOf(string id)") && cfgs.Contains("var set = SetOf(a.SteamId);") && cfgs.Contains("SetOf(i.SteamId).Get(CfgPart.Convars)")
            // Auditoria 3 A2 (29 nov.): a data de cada conta lê-se em ReadCfgDisk, fora do fio da UI, com o mesmo texto já lido
            && cfgs.Contains("store.Changed(id, set, "), "");
    }

    // ---------------- Profiles: cada sessão guardada só se abre (DPAPI) outra vez quando o ficheiro muda
    static string Jwt(string id, long exp)
    {
        static string B64(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "e30." + B64($"{{\"sub\":\"{id}\",\"exp\":{exp},\"aud\":[\"web\",\"derive\"]}}") + ".teste";
    }

    static void Sessions(Action<string, bool, string> check, string tmp)
    {
        var dir = Path.Combine(tmp, "sess");
        var ss = new SessionStore(dir);
        var a = Id(2);
        var exp1 = DateTimeOffset.UtcNow.AddDays(100).ToUnixTimeSeconds();
        ss.Save(a, Jwt(a, exp1));
        File.SetLastWriteTimeUtc(Path.Combine(dir, a + ".bin"), DateTime.UtcNow.AddHours(-1));
        var i1 = ss.Info(a);
        var i2 = ss.Info(a);
        check("Profiles: a mesma sessão pedida duas vezes abre-se uma (antes: DPAPI em cada visita, para cada conta)",
            i1 != null && i2 != null && i2.Expires == i1.Expires && Prop(ss, "InfoReads") == 1, $"aberturas {Prop(ss, "InfoReads")}");
        var exp2 = DateTimeOffset.UtcNow.AddDays(200).ToUnixTimeSeconds();
        ss.Save(a, Jwt(a, exp2));
        var i3 = ss.Info(a);
        check("Profiles: uma sessão guardada de novo dá a data nova", i3 != null && i3.Expires > i1!.Expires.AddDays(50), $"{i3?.Expires}");
        ss.Forget(a);
        check("Profiles: uma sessão apagada já não aparece", ss.Info(a) == null, "");
    }

    // ---------------- O que a auditoria externa (secção 2 do relatório) achou no mesmo percurso
    static void AuditoriaExterna(Action<string, bool, string> check)
    {
        var cfgs = Src("Views/MainWindow.Configs.cs");
        check("Configs (auditoria A4): All e None em Copy config dizem a contagem uma vez, não uma por conta",
            cfgs.Contains("ev.PropertyName == nameof(CfgAccountRow.Selected) && !_cfgBulk) ShowCfgToCount();") && cfgs.Contains("TickAll(_cfgToView.OfType<CfgAccountRow>(), true);")
            && cfgs.Contains("void CfgToNone_Click(object sender, RoutedEventArgs e) => TickAll(_cfgRows, false);") && cfgs.Contains("finally { _cfgBulk = false; }\n        ShowCfgToCount();"), "");
        check("Configs (auditoria): Copy config to enche a página uma vez (abrir a página já a enche)",
            cfgs.Contains("        if (NavConfigs.IsChecked == true) ShowConfigs();\n        else NavConfigs.IsChecked = true;") && !cfgs.Contains("NavConfigs.IsChecked = true;\n        ShowConfigs();"), "");
        check("Profiles (auditoria A3): voltar à página procura cada conta num conjunto, não numa lista",
            Src("Views/MainWindow.Profiles.cs").Contains("var ids = _accounts.Select(a => a.SteamId).ToHashSet();"), "");
    }
}
