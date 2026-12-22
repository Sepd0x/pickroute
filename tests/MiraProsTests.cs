using System.Globalization;
using System.IO;
using System.Text.Json;
using SRT;
using SRT.Core;

// A mira e o viewmodel de pros (src/Core/Steam/ProLook.cs): a lista embutida, o sorteio pelo SteamID64, o ficheiro que uma conta
// recebe (também sem ficheiro nenhum), a sincronização que guarda o aspeto de uma conta com pro e não o espalha, a fila com o CS2
// aberto, o Undo e as definições de um settings.json antigo. Pastas temporárias com um userdata inventado.
static class MiraProsTests
{
    const string Main = "76561198000000021", Alt = "76561198000000022", Novo = "76561198000000023", Outra = "76561198000000024";

    static string Convars(params (string K, string V)[] kv) =>
        Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n" + string.Concat(kv.Select(x => $"\t\t\"{x.K}\"\t\t\"{x.V}\"\n")) + "\t}\n}\n");

    static string Rel => Cs2Config.PathsOf(CfgPart.Convars).Local;

    static void Put(string ud, string id, string text)
    {
        var p = Path.Combine(ud, Cs2Config.Id32(id), "730", Rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static Dictionary<string, string> Get(string ud, string id) =>
        Cs2Config.Flatten(File.Exists(Path.Combine(ud, Cs2Config.Id32(id), "730", Rel)) ? File.ReadAllText(Path.Combine(ud, Cs2Config.Id32(id), "730", Rel)) : null, CfgPart.Convars);

    /// <summary>
    /// O ficheiro como o CS2 o grava depois de jogar: os interruptores da mira em "true"/"false" e os números com seis casas
    /// ("2.000000"), onde a app escreveu "1" e "2".
    /// </summary>
    static string ComoOCs2(string text)
    {
        var root = Vcfg.Parse(text);
        var d = root.Child("config").Child("convars");
        string[] flags = { "cl_crosshairdot", "cl_crosshair_t", "cl_crosshair_recoil", "cl_ironsight_usecrosshaircolor" };
        for (var i = 0; i < d.Items.Count; i++)
        {
            if (d.Items[i].Value is not string v) continue;
            var k = d.Items[i].Key;
            if (flags.Contains(k)) v = v is "1" or "true" ? "true" : "false";
            else if (ProLook.IsLookKey(k) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) v = n.ToString("0.000000", CultureInfo.InvariantCulture);
            d.Items[i] = new(k, v);
        }
        return Cs2Config.Crlf(Vcfg.Write(root));
    }

    /// <summary>The look keys of a pro as an account gets them.</summary>
    static Dictionary<string, string> LookOf(ProPlayer p) => Cs2Config.Flatten(ProLook.Apply(null, p), CfgPart.Convars);

    static bool HasLook(Dictionary<string, string> m, ProPlayer p) =>
        m != null && LookOf(p).All(kv => m.TryGetValue(kv.Key, out var v) && v == kv.Value);

    public static void Run(Action<string, bool, string> check)
    {
        Lista(check);
        Sorteio(check);
        Ficheiro(check);
        Contas(check);
        RestoDaPrincipal(check);
        DepoisDoCs2(check);
        ConfigsDesligada(check);
        Ciclos(check);
        Pagina(check);
        Textos(check);
        Definicoes(check);
    }

    /// <summary>
    /// Relatório #9: uma conta nova com pro recebe sempre o resto da principal (a sincronização das contas novas desligada, ou um modo
    /// sem de onde copiar), e a mira e o viewmodel do pro ficam.
    /// </summary>
    static void RestoDaPrincipal(Action<string, bool, string> check)
    {
        CfgJob Sync(string de, string para) => new() { SourceId = de, Target = para, Reason = CfgTrigger.New, Categories = new() { "crosshair", "video", "hud" } };
        bool Tudo(CfgJob x, string de, string para) => x.SourceId == de && x.Target == para && x.Reason == CfgTrigger.New && x.Categories.SequenceEqual(Cs2Config.Categories);
        // O caso do relatório: só crosshair, video e hud marcados; a conta com pro recebe tudo, numa cópia só, da fonte da sincronização.
        // A outra conta nova, sem pro, fica com o que estava marcado
        var j = MainWindow.WithProRest(new[] { Sync(Outra, Novo), Sync(Outra, Alt) }, new[] { Novo }, Main, null, null);
        check("Pros #9: com game desmarcado em Copy, a conta com pro recebe tudo da fonte da sincronização, numa cópia só; a sem pro só o marcado",
            j.Count == 2 && Tudo(j[0], Outra, Novo) && j[1].Target == Alt && j[1].Categories.Count == 3, string.Join(",", j.Select(x => x.Target + ":" + x.Categories.Count)));
        var semSync = MainWindow.WithProRest(null, new[] { Novo }, Main, new[] { Outra }, null);
        var semPrincipal = MainWindow.WithProRest(null, new[] { Novo }, null, new[] { Novo, Alt, Outra }, new[] { Alt });
        check("Pros #9: sem sincronização vem da principal; sem principal, da usada antes que não tenha a Sync desligada",
            semSync.Count == 1 && Tudo(semSync[0], Main, Novo) && semPrincipal.Count == 1 && Tudo(semPrincipal[0], Outra, Novo), "");
        check("Pros #9: nem de si própria, nem para ou de uma conta com Sync off, nem sem fonte",
            MainWindow.WithProRest(null, new[] { Main }, Main, null, null).Count == 0
            && MainWindow.WithProRest(null, new[] { Novo }, null, new[] { Outra }, new[] { Outra }).Count == 0
            && MainWindow.WithProRest(null, new[] { Novo }, Main, null, new[] { Novo }).Count == 0
            && MainWindow.WithProRest(null, new[] { Novo }, null, null, null).Count == 0, "");
        // Duas contas novas ao mesmo tempo, cada uma "a anterior" da outra: as duas só têm o pro, nenhuma serve de fonte
        var duas = MainWindow.WithProRest(new[] { Sync(Alt, Novo), Sync(Novo, Alt) }, new[] { Novo, Alt }, null, new[] { Outra }, null);
        check("Pros: duas contas novas com pro não copiam uma da outra: as duas recebem tudo da usada antes",
            duas.Count == 2 && Tudo(duas[0], Outra, Novo) && Tudo(duas[1], Outra, Alt), string.Join(",", duas.Select(x => x.SourceId + ">" + x.Target)));

        // Pelo ficheiro: pro primeiro (a marca), depois a cópia da principal: o resto é da principal, a mira e o viewmodel do pro
        var root = Path.Combine(Path.GetTempPath(), "srt-pro-resto-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        try
        {
            var p = ProLook.All[4];
            Put(ud, Main, Convars(("sensitivity", "2.5"), ("cl_righthand", "0"), ("volume", "0.3"), ("cl_crosshair_length", "9"), ("cl_crosshairstyle", "4"), ("viewmodel_fov", "54")));
            var own = new Dictionary<string, string>();
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => false, ProOf = id => own.GetValueOrDefault(id), MainId = () => null, Cs2StartedAt = () => null };
            store.ApplyPro(p, new[] { Novo }, "n1");
            own[Novo] = p.Nick;
            var copia = MainWindow.WithProRest(null, new[] { Novo }, Main, null, null).Single();
            var r = store.Push(copia, "n1");
            var n = Get(ud, Novo);

            // Com o CS2 aberto: o pro e a cópia esperam os dois, e um Sync now de menos coisas não tira a cópia da conta nova da fila
            var aberto = true;
            var fila = new Cs2ConfigStore(ud, Path.Combine(root, "fila")) { Cs2Running = () => aberto, ProOf = id => own.GetValueOrDefault(id), MainId = () => null, Cs2StartedAt = () => null };
            own[Alt] = p.Nick;
            fila.ApplyPro(p, new[] { Alt }, "f1");
            fila.Push(MainWindow.WithProRest(new[] { Sync(Main, Alt) }, new[] { Alt }, null, null, null).Single(), "f1");
            fila.Push(new CfgJob { SourceId = Main, Target = Alt, Reason = CfgTrigger.Manual, Categories = new() { "hud" }, At = DateTime.Now }, "f2");
            var naFila = fila.State.Pending.Count;
            aberto = false;
            fila.FlushPending("f3");
            var a = Get(ud, Alt);
            check("Pros #9: com o CS2 aberto a fila guarda o pro e a cópia inteira, também depois de um Sync now de menos coisas",
                naFila == 3 && a["sensitivity"] == "2.5" && a["volume"] == "0.3" && HasLook(a, p), naFila + " " + string.Join(",", a.Select(k => k.Key + "=" + k.Value)));
            check("Pros #9: a conta nova com pro fica com a sensibilidade, a mão e o volume da principal, e a mira e o viewmodel do pro",
                r.Outcome == CfgOutcome.Copied && n["sensitivity"] == "2.5" && n["cl_righthand"] == "0" && n["volume"] == "0.3" && HasLook(n, p),
                r.Outcome + " " + string.Join(",", n.Select(k => k.Key + "=" + k.Value)));

            // Sync posta em Off com o CS2 aberto: a cópia da conta com pro fica (vem também com a Sync em Off), a da conta sem pro sai
            Cs2ConfigStore Loja(string pasta, Func<bool> cs2) => new(ud, Path.Combine(root, pasta)) { Cs2Running = cs2, ProOf = id => own.GetValueOrDefault(id), MainId = () => null, Cs2StartedAt = () => null };
            const string TerceiraConta = "76561197960265999", QuartaConta = "76561197960266001";
            var jogo = true;
            var off = Loja("off", () => jogo);
            own[TerceiraConta] = p.Nick;
            off.ApplyPro(p, new[] { TerceiraConta }, "o1");
            off.Push(MainWindow.WithProRest(null, new[] { TerceiraConta }, Main, null, null).Single(), "o1");
            off.Push(Sync(Main, QuartaConta), "o1");
            var saiu = off.DropSyncQueue();
            jogo = false;
            off.FlushPending("o2");
            var t = Get(ud, TerceiraConta);
            check("Pros: pôr a Sync em Off com o CS2 aberto não tira o resto da conta com pro, só a cópia da que não tem",
                saiu == 1 && t["sensitivity"] == "2.5" && HasLook(t, p) && !Directory.Exists(Path.Combine(ud, Cs2Config.Id32(QuartaConta))), saiu + " " + string.Join(",", t.Select(k => k.Key + "=" + k.Value)));

            // App fechada com a cópia à espera e a conta jogada entretanto: as definições dela ficam. Na mesma execução a cópia entra
            foreach (var (outraVez, conta) in new[] { (true, "76561197960266003"), (false, "76561197960266005") })
            {
                var a1 = true;
                var antes = Loja("vez" + conta, () => a1);
                antes.Push(Sync(Main, conta), "v1");
                Thread.Sleep(30);
                Put(ud, conta, Convars(("sensitivity", "7")));
                a1 = false;
                var depois = outraVez ? Loja("vez" + conta, () => false) : antes;
                var v = depois.FlushPending("v2").Single();
                check(outraVez ? "Conta nova: uma cópia que ficou de outra execução não apaga o que se mudou no jogo desde então"
                        : "Conta nova: na mesma execução, a primeira config que o CS2 escreveu não trava a cópia",
                    v.Outcome == (outraVez ? CfgOutcome.Skipped : CfgOutcome.Copied) && depois.State.Pending.Count == 0, v.Outcome + " " + v.Detail);
            }
            // O mesmo para o visual do pro que ficou com ela: a mira escolhida no jogo entretanto fica
            const string ProAntigo = "76561197960266007";
            var cs2Aberto = true;
            Loja("pro-antigo", () => cs2Aberto).ApplyPro(p, new[] { ProAntigo }, "p1");
            Thread.Sleep(30);
            Put(ud, ProAntigo, Convars(("cl_crosshair_length", "9"), ("cl_crosshairstyle", "4")));
            cs2Aberto = false;
            var pa = Loja("pro-antigo", () => false).FlushPending("p2").Single();
            check("Conta nova: o visual do pro que ficou de outra execução não apaga a mira escolhida no jogo desde então",
                pa.Outcome == CfgOutcome.Skipped && Get(ud, ProAntigo)["cl_crosshair_length"] == "9", pa.Outcome + " " + pa.Detail);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>
    /// A mira e o pro aplicados na Crosshairs com o CS2 aberto e a parte Configs desligada: entram quando o CS2 fecha (ou ao abrir a
    /// app, se ela fechou antes), e a cópia de sync que estava na fila continua à espera da Configs.
    /// </summary>
    static void ConfigsDesligada(Action<string, bool, string> check)
    {
        const System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var root = Path.Combine(Path.GetTempPath(), "srt-pro-off-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        try
        {
            foreach (var id in new[] { Main, Alt, Novo, Outra }) Put(ud, id, Convars(("sensitivity", "2.5"), ("cl_crosshair_length", "9")));
            var aberto = true;
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => aberto, ProOf = _ => null, Cs2StartedAt = () => null };
            var donk = ProLook.Find("donk");
            var mira = ProLook.Find("ropz").Code;
            store.ApplyPro(donk, new[] { Alt }, "p1");
            store.ApplyCrosshair(mira, new[] { Novo }, "x1", "ropz");
            store.State.Pending.Add(new CfgJob { SourceId = Main, Target = Outra, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Manual, At = DateTime.Now });
            store.SaveState();

            MainWindow Janela()
            {
                var w = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                typeof(MainWindow).GetField("_s", inst)!.SetValue(w, new Settings { PartConfigs = false });
                typeof(MainWindow).GetField("_cfg", inst)!.SetValue(w, store);
                return w;
            }
            void Chama(MainWindow w, string m) { try { typeof(MainWindow).GetMethod(m, inst)!.Invoke(w, null); } catch { } }   // sem UI: o toast pode rebentar depois de escrever

            string Mira(string id) => CrosshairCode.FromAccount(store.Read(id));
            aberto = false;
            Chama(Janela(), "ConfigsCs2Closed");
            check("Pros: com a Configs desligada, o pro aplicado com o CS2 aberto entra quando ele fecha",
                ProLook.HasCrosshairOf(store.Read(Alt).Get(CfgPart.Convars), donk), Mira(Alt));
            check("Pros: com a Configs desligada, a mira aplicada com o CS2 aberto entra quando ele fecha",
                Mira(Novo) == CrosshairCode.ToCurrent(mira), Mira(Novo));
            check("Pros: com a Configs desligada, a cópia de sync da fila não é feita e continua à espera",
                store.State.Pending.Count == 1 && store.State.Pending[0].Target == Outra && Get(ud, Outra)["cl_crosshair_length"] == "9", store.State.Pending.Count.ToString());

            // a app fechou com a mira na fila: ao abrir (contas carregadas, CS2 fechado) ela entra; a cópia de sync continua à espera
            aberto = true;
            store.ApplyCrosshair(mira, new[] { Main }, "x2", "ropz");
            aberto = false;
            var w2 = Janela();
            typeof(MainWindow).GetField("_steamIds", inst)!.SetValue(w2, new List<string> { Main, Alt, Novo, Outra });
            Chama(w2, "ConfigsAccountsLoaded");
            check("Pros: com a Configs desligada, a mira que ficou na fila entra ao abrir a app",
                Mira(Main) == CrosshairCode.ToCurrent(mira) && store.State.Pending.Count == 1 && store.State.Pending[0].Target == Outra, Mira(Main));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    static void Lista(Action<string, bool, string> check)
    {
        var all = ProLook.All;
        check("Pros: a lista tem 15 a 25 jogadores", all.Count is >= 15 and <= 25, all.Count.ToString());
        check("Pros: nomes e códigos sem repetidos", all.Select(p => p.Nick.ToLowerInvariant()).Distinct().Count() == all.Count && all.Select(p => p.Code).Distinct().Count() == all.Count, "");
        var bad = new List<string>();
        foreach (var p in all)
        {
            if (!CrosshairCode.TryDecode(p.Code, out var x) || x.Format != XhFormat.Cs2V1) { bad.Add(p.Nick + ": código"); continue; }
            var c = CrosshairCode.Preview(x);
            var px = Cs2Config.CrosshairPixels(c);
            if (px.Thickness < 1 || !(px.Lines && px.Length >= 1 || px.Dot) || c.Alpha == 0) bad.Add(p.Nick + ": não se vê");
            if (CrosshairCode.Encode(x) != p.Code) bad.Add(p.Nick + ": não volta igual");
            var v = p.Viewmodel;
            if (v == null || v.Fov is < ProLook.FovMin or > ProLook.FovMax || Math.Abs(v.X) > ProLook.OffsetXMax || Math.Abs(v.Y) > ProLook.OffsetMax || Math.Abs(v.Z) > ProLook.OffsetMax)
                bad.Add(p.Nick + ": viewmodel");
            if (!DateTime.TryParseExact(p.Seen, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var seen) || seen < new DateTime(2026, 9, 30) || seen > DateTime.Today)
                bad.Add(p.Nick + ": data");
        }
        check("Pros: cada mira lê-se, vê-se, volta igual, com viewmodel nos limites e data depois da mira nova do CS2", bad.Count == 0, string.Join(", ", bad));
        check("Pros: o nome não se traduz", MainWindow.CfgProPicks().Skip(3).Select(t => t.Text).SequenceEqual(all.Select(p => p.Nick)), "");
    }

    static void Sorteio(Action<string, bool, string> check)
    {
        var ids = Enumerable.Range(0, 50).Select(i => (76561198000001000L + i).ToString()).ToList();
        check("Pros: a mesma conta tem sempre o mesmo pro", ids.All(id => ProLook.Pick(id) == ProLook.Pick(id)), "");
        var distinct = ids.Select(id => ProLook.Pick(id).Nick).Distinct().Count();
        check("Pros: 50 contas dão pelo menos 12 pros diferentes", distinct >= 12, distinct.ToString());
        var z = ProLook.All[3];
        check("Pros: Always dá sempre esse", ids.All(id => ProLook.Choose(ProLook.PickAlways + z.Nick, id) == z), "");
        var fav = new[] { ProLook.All[1].Nick, ProLook.All[5].Nick };
        check("Pros: favoritos só dá um dos marcados", ids.All(id => fav.Contains(ProLook.Choose(ProLook.PickFavourites, id, favourites: fav).Nick)), "");
        check("Pros: favoritos sem nenhum marcado sorteia de todos", ProLook.Choose(ProLook.PickFavourites, ids[0], favourites: Array.Empty<string>()) is not null, "");
        var used = ProLook.All.Skip(1).Select(p => p.Nick).ToList();
        check("Pros: diferente dá o que nenhuma conta tem", ProLook.Choose(ProLook.PickDifferent, ids[7], used) == ProLook.All[0], "");
        var todos = ProLook.All.Select(p => p.Nick).ToList();
        var esgotados = ids.Select(id => ProLook.Choose(ProLook.PickDifferent, id, todos)).ToList();
        check("Pros: diferente com todos já usados volta a escolher ao calhas, sem parar", esgotados.All(p => p != null) && esgotados.Select(p => p.Nick).Distinct().Count() >= 10,
            esgotados.Select(p => p?.Nick).Distinct().Count().ToString());
        var umaVez = todos.Concat(todos.Take(5)).ToList();
        check("Pros: diferente com a lista gasta uma vez escolhe dos que só foram usados uma vez", ids.All(id => !todos.Take(5).Contains(ProLook.Choose(ProLook.PickDifferent, id, umaVez).Nick)), "");
        var cur = ProLook.Pick(ids[2]).Nick;
        var seq = new List<string> { cur };
        for (var i = 0; i < 12; i++) seq.Add(ProLook.Another(ids[2], seq[^1], i.ToString()).Nick);
        check("Pros: Another nunca repete o que a conta tem e não fica entre dois", seq.Zip(seq.Skip(1)).All(t => t.First != t.Second) && seq.Distinct().Count() >= 5, string.Join(" > ", seq));
        check("Pros: modo desconhecido sorteia", ProLook.Choose("x", ids[0]) == ProLook.Pick(ids[0]) && ProLook.Choose(ProLook.PickAlways + "ninguém", ids[0]) == ProLook.Pick(ids[0]), "");
    }

    static void Ficheiro(Action<string, bool, string> check)
    {
        var p = ProLook.All[0];
        var antes = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pt-PT");
            var only = Cs2Config.Flatten(ProLook.Apply(null, p), CfgPart.Convars);
            check("Pros: sem ficheiro fica só com a mira e o viewmodel", only.Keys.All(ProLook.IsLookKey) && only.Keys.Count(ProLook.IsViewmodelKey) == 4
                && CrosshairCode.FromAccount(new CfgSet { Files = { [CfgPart.Convars] = ProLook.Apply(null, p) } }) == p.Code, string.Join(",", only.Keys));
            var x = new ProPlayer("t", p.Code, new(70, -3, 2.5, -1.5), "2026-12-01");
            var t = Cs2Config.Flatten(ProLook.Apply(null, x), CfgPart.Convars);
            check("Pros: viewmodel com ponto (pt-PT) e dentro dos limites do CS2", t["viewmodel_fov"] == "68" && t["viewmodel_offset_x"] == "-2.5" && t["viewmodel_offset_y"] == "2"
                && t["viewmodel_offset_z"] == "-1.5", string.Join(",", t.Where(k => ProLook.IsViewmodelKey(k.Key))));
        }
        finally { CultureInfo.CurrentCulture = antes; }
        // A conta com pro diz a mira na Configs como a lista Pro players a diz (o formato que o CS2 lê hoje, em píxeis), também
        // quando o ficheiro dela tinha as chaves antigas da mira
        var antigo = Convars(("cl_crosshairsize", "1.5"), ("cl_crosshairgap", "-3"), ("cl_crosshairthickness", "0.6"), ("cl_crosshairstyle", "4"));
        var resumos = ProLook.All.Where(x => CrosshairCode.TryDecode(x.Code, out _)).Select(x =>
        {
            CrosshairCode.TryDecode(x.Code, out var sx);
            var lista = Cs2Config.CrosshairSummary(CrosshairCode.Preview(sx));
            var conta = Cs2Config.CrosshairSummary(new CfgSet { Files = { [CfgPart.Convars] = ProLook.Apply(antigo, x) } });
            return (x.Nick, lista, conta);
        }).ToList();
        check("Pros: a linha da conta na Configs diz a mira como a lista Pro players (mesmas unidades)", resumos.All(t => t.lista == t.conta && t.conta.StartsWith("length ")),
            string.Join(" | ", resumos.Where(t => t.lista != t.conta).Select(t => $"{t.Nick}: {t.lista} / {t.conta}")));
        var mine = Convars(("sensitivity", "1.7"), ("viewmodel_fov", "60"), ("cl_crosshairstyle", "2"), ("cl_righthand", "1"));
        var put = Cs2Config.Flatten(ProLook.Apply(mine, p), CfgPart.Convars);
        check("Pros: com ficheiro só a mira e o viewmodel mudam", put["sensitivity"] == "1.7" && put["cl_righthand"] == "1" && HasLook(put, p), "");
        // Relatório #9: o pro muda só a mira e o viewmodel. Em todos os pros da lista, um ficheiro com o resto do jogo (sensibilidade,
        // mão, preset e bob do viewmodel, volume, HUD, rato) fica igual chave a chave, e nenhuma chave sai
        var cheio = Convars(("sensitivity", "1.25"), ("zoom_sensitivity_ratio", "1.1"), ("m_yaw", "0.022"), ("cl_righthand", "0"), ("viewmodel_presetpos", "2"),
            ("cl_bob_lower_amt", "5"), ("cl_bobamt_lat", "0.1"), ("volume", "0.3"), ("snd_menumusic_volume", "0"), ("cl_hud_color", "4"), ("hud_scaling", "0.85"),
            ("cl_radar_scale", "0.4"), ("fps_max", "400"), ("cl_autowepswitch", "0"), ("cl_crosshairstyle", "2"), ("viewmodel_fov", "60"));
        var outrasCheio = Cs2Config.Flatten(cheio, CfgPart.Convars).Where(k => !ProLook.IsLookKey(k.Key)).ToList();
        var mexeu = ProLook.All.Select(x => (x.Nick, Depois: Cs2Config.Flatten(ProLook.Apply(cheio, x), CfgPart.Convars)))
            .Select(x => (x.Nick, Mal: x.Depois == null ? new List<string> { "não aplicou" }
                : outrasCheio.Where(k => !x.Depois.TryGetValue(k.Key, out var v) || v != k.Value).Select(k => k.Key)
                    .Concat(x.Depois.Keys.Where(k => !ProLook.IsLookKey(k) && outrasCheio.All(o => o.Key != k))).ToList()))
            .Where(x => x.Mal.Count > 0).ToList();
        check("Pros: em todos os pros, o resto do ficheiro fica igual (só a mira e o viewmodel mudam)", mexeu.Count == 0,
            string.Join(" | ", mexeu.Select(x => x.Nick + ": " + string.Join(",", x.Mal))));
        check("Pros: ficheiro que não se lê inteiro não muda", ProLook.Apply("\"config\" { \"convars\" { \"a\" ", p) == null, "");
        var duas = Convars(("viewmodel_fov", "54"), ("sensitivity", "1"), ("viewmodel_fov", "60"));
        var umaSo = Cs2Config.Flatten(ProLook.Apply(duas, p), CfgPart.Convars);
        check("Pros: um viewmodel_fov repetido no ficheiro fica com o valor do pro", umaSo["viewmodel_fov"] == ProLook.Num(p.Viewmodel.Fov)
            && ProLook.Apply(duas, p).Split("viewmodel_fov").Length == 2, umaSo["viewmodel_fov"]);
        check("Pros: Apply to accounts mostra quem já tem e deixa a conta sem ficheiro mudar",
            MainWindow.XhProFitOf(new CfgSet(), p) == MainWindow.XhFit.Can
            && MainWindow.XhProFitOf(new CfgSet { Files = { [CfgPart.Convars] = ProLook.Apply(mine, p) } }, p) == MainWindow.XhFit.Has
            && MainWindow.XhProFitOf(new CfgSet { Files = { [CfgPart.Convars] = mine } }, p) == MainWindow.XhFit.Can, "");
    }

    static void Contas(Action<string, bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-pro-tests-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        try
        {
            var p = ProLook.All[2];
            var mainFile = Convars(("sensitivity", "2.5"), ("cl_crosshair_length", "9"), ("cl_crosshairstyle", "4"), ("viewmodel_fov", "54"), ("viewmodel_offset_x", "0"),
                ("viewmodel_offset_y", "0"), ("viewmodel_offset_z", "0"));
            Put(ud, Main, mainFile);
            Put(ud, Alt, Convars(("sensitivity", "1"), ("cl_crosshair_length", "3"), ("cl_crosshairstyle", "4")));
            var running = false;
            var own = new Dictionary<string, string>();
            string mainId = null;
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store"))
            {
                Cs2Running = () => running, ProOf = id => own.TryGetValue(id, out var nick) ? nick : null, MainId = () => mainId, Cs2StartedAt = () => null,
            };

            // Conta nova sem pasta nenhuma: recebe o ficheiro só com a mira e o viewmodel; Undo tira-o
            check("Pros: conta nova sem pasta não tem mira própria; a principal tem", !store.HasOwnCrosshair(Novo) && store.HasOwnCrosshair(Main), "");
            var r = store.ApplyPro(p, new[] { Novo }, "p1").Single();
            check("Pros: a conta nova sem ficheiro recebe a mira e o viewmodel", r.Outcome == CfgOutcome.Copied && HasLook(Get(ud, Novo), p) && Get(ud, Novo).Keys.All(ProLook.IsLookKey), r.Outcome + " " + r.Detail);
            check("Pros: cópia de segurança com a razão e o pro", store.Backups().Any(b => b.SyncId == "p1" && b.Reason == CfgTrigger.Pro && b.From == "pro player " + p.Nick), "");
            check("Pros: Undo last sync tira o ficheiro criado", store.UndoLast("u1") == 1 && Get(ud, Novo) == null, "");

            // donk, depois ropz, depois Undo: a conta volta a ter o donk (a mira, o viewmodel e o nome que a página mostra)
            var donk = ProLook.Find("donk"); var ropz = ProLook.Find("ropz");
            store.ApplyPro(donk, new[] { Novo }, "d1");
            store.ApplyPro(ropz, new[] { Novo }, "d2");
            var depois = ProLook.Match(store.Read(Novo).Get(CfgPart.Convars));
            check("Pros: Undo do pro seguinte repõe o anterior (donk, ropz, Undo = donk)", depois == ropz && store.UndoLast("u2") == 1
                && ProLook.Match(store.Read(Novo).Get(CfgPart.Convars)) == donk && HasLook(Get(ud, Novo), donk), depois?.Nick);
            // o 2.º Undo seguido não faz nada (a app nunca teve Undo de vários níveis); o backup de antes do donk deixa a conta sem pro
            check("Pros: um 2.º Undo seguido não faz nada", store.UndoLast("u3") == 0 && ProLook.Match(store.Read(Novo).Get(CfgPart.Convars)) == donk, "");
            check("Pros: o backup de antes do primeiro pro deixa a conta sem nenhum", store.Restore(store.Backups().First(b => b.SteamId == Novo && b.SyncId == "d1"), "r0")
                && ProLook.Match(store.Read(Novo).Get(CfgPart.Convars)) == null && Get(ud, Novo) == null, "");
            check("Pros: um ficheiro com outra mira não é de nenhum pro", ProLook.Match(Convars(("cl_crosshair_length", "3"))) == null && ProLook.Match(null) == null, "");

            // De novo, e a sincronização da principal: binds/sensibilidade vêm, a mira e o viewmodel do pro ficam
            store.ApplyPro(p, new[] { Novo }, "p2");
            own[Novo] = p.Nick;
            var sync = store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.New }, "s1");
            var n = Get(ud, Novo);
            check("Pros: a cópia da principal traz a sensibilidade e deixa a mira e o viewmodel do pro", sync.Outcome == CfgOutcome.Copied && n["sensitivity"] == "2.5" && HasLook(n, p)
                && n["viewmodel_fov"] != "54", sync.Outcome + " " + string.Join(",", n.Select(k => k.Key + "=" + k.Value)));
            var login = store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = new() { "crosshair", "game" }, Reason = CfgTrigger.Login }, "s2");
            check("Pros: no login seguinte a mira e o viewmodel ficam", login.Outcome == CfgOutcome.Same && HasLook(Get(ud, Novo), p), login.Outcome.ToString());

            // A última mudança ganha: a conta com pro não passa a mira nem o viewmodel às outras, passa o resto
            var closed = store.Push(new CfgJob { SourceId = Novo, Target = Alt, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Closed }, "s3");
            var alt = Get(ud, Alt);
            check("Pros: a conta com pro não espalha o aspeto", closed.Outcome == CfgOutcome.Copied && alt["cl_crosshair_length"] == "3" && alt["sensitivity"] == "2.5"
                && !alt.ContainsKey("viewmodel_fov"), string.Join(",", alt.Select(k => k.Key + "=" + k.Value)));

            // Uma Copy pedida pelo jogador continua a mudar
            var copy = store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = new() { "crosshair" }, Reason = CfgTrigger.Copy }, "c1");
            check("Pros: Copy à mão continua a mudar a mira", copy.Outcome == CfgOutcome.Copied && Get(ud, Novo)["cl_crosshair_length"] == "9", copy.Outcome.ToString());
            var mira = store.ApplyCrosshair(CrosshairCode.FromAccount(store.Read(Alt)), new[] { Novo }, "c2").Single();
            check("Pros: aplicar uma mira à mão continua a mudar", mira.Outcome == CfgOutcome.Copied && Get(ud, Novo)["cl_crosshair_length"] == "3", mira.Outcome.ToString());

            // A marca ficou, mas a mira já não é a do pro (mudada à mão, como no jogo): o login traz tudo da principal outra vez
            check("Pros: com outra mira, a marca deixa de contar", !store.HasProLook(Novo, store.Read(Novo).Get(CfgPart.Convars)), "");
            store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Login }, "s4");
            check("Pros: mira mudada depois do pro: a sincronização volta a ser a de sempre", Get(ud, Novo)["viewmodel_fov"] == "54" && Get(ud, Novo)["cl_crosshair_length"] == "9", "");

            // Copy só de "game" numa conta com pro: o viewmodel muda, a mira do pro fica e o login seguinte não a tira
            store.ApplyPro(p, new[] { Novo }, "g1");
            store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = new() { "game" }, Reason = CfgTrigger.Copy }, "g2");
            check("Pros: Copy só de game muda o viewmodel e deixa a mira do pro", Get(ud, Novo)["viewmodel_fov"] == "54" && store.HasProLook(Novo, store.Read(Novo).Get(CfgPart.Convars)), "");
            store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Login }, "g3");
            check("Pros: depois dessa Copy, o login não tira a mira do pro", ProLook.HasCrosshairOf(store.Read(Novo).Get(CfgPart.Convars), p), "");
            check("Pros: o pro reconhece-se pela mira mesmo com o viewmodel mudado", ProLook.Match(store.Read(Novo).Get(CfgPart.Convars), p.Nick) == p, "");

            // A principal com um pro, no modo da principal: passa-o às outras (foi escolhido para ela); fora desse modo não
            var principalAntes = File.ReadAllText(Path.Combine(ud, Cs2Config.Id32(Main), "730", Rel));
            store.ApplyPro(ropz, new[] { Main }, "m1");
            own[Main] = ropz.Nick;
            mainId = Main;
            store.Push(new CfgJob { SourceId = Main, Target = Alt, Categories = new() { "crosshair", "game" }, Reason = CfgTrigger.Login }, "m2");
            check("Pros: a principal com pro passa a mira dela no modo da principal", ProLook.HasCrosshairOf(store.Read(Alt).Get(CfgPart.Convars), ropz), "");
            Put(ud, Alt, Convars(("sensitivity", "1"), ("cl_crosshair_length", "3"), ("cl_crosshairstyle", "4")));
            mainId = null;
            store.Push(new CfgJob { SourceId = Main, Target = Alt, Categories = new() { "crosshair", "game" }, Reason = CfgTrigger.Login }, "m3");
            check("Pros: fora do modo da principal, a conta com pro não passa a mira", Get(ud, Alt)["cl_crosshair_length"] == "3" && Get(ud, Alt)["sensitivity"] == "2.5", "");
            own.Remove(Main);
            Put(ud, Main, principalAntes);

            // Sem a marca, a sincronização é a de antes (tudo da principal)
            own.Clear();
            store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Login }, "s5");
            check("Pros: sem a marca a cópia é a de sempre", Get(ud, Novo)["viewmodel_fov"] == "54" && Get(ud, Novo)["cl_crosshair_length"] == "9", "");

            // Um ficheiro grande demais para ler não é "conta sem ficheiro": nem conta como sem mira, nem é trocado por um só com o pro
            var grande = Convars(("sensitivity", "1"), ("cl_crosshair_length", "3")) + new string(' ', 1100 * 1024);
            Put(ud, Outra, grande);
            var gr = store.ApplyPro(p, new[] { Outra }, "big").Single();
            check("Pros: ficheiro de mais de 1 MiB fica como está", store.HasOwnCrosshair(Outra) && gr.Outcome == CfgOutcome.Failed && File.ReadAllText(Path.Combine(ud, Cs2Config.Id32(Outra), "730", Rel)) == grande,
                gr.Outcome + " " + gr.Detail);
            File.Delete(Path.Combine(ud, Cs2Config.Id32(Outra), "730", Rel));

            // O pro de uma conta nova que vai para a fila: o que o CS2 aberto escreveu antes não conta como config dela
            running = true;
            store.Cs2StartedAt = () => DateTime.Now.AddMinutes(-5);
            Put(ud, Outra, Convars(("cl_crosshair_length", "1"), ("cl_crosshairstyle", "4")));
            store.ApplyPro(p, new[] { Outra }, "hq");
            check("Pros: na fila, a config que o CS2 aberto escreveu não trava o pro", store.State.Pending.Single(j => j.Pro != null).TargetHadConfig == false, "");
            store.State.Pending.Clear();
            store.Cs2StartedAt = () => null;
            running = false;
            File.Delete(Path.Combine(ud, Cs2Config.Id32(Outra), "730", Rel));

            // CS2 aberto: o pro e a cópia vão para a fila, a cópia não tira o pro; ao fechar entram os dois por ordem
            own[Outra] = p.Nick;
            running = true;
            var q1 = store.ApplyPro(p, new[] { Outra }, "q1").Single();
            var q2 = store.Push(new CfgJob { SourceId = Main, Target = Outra, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.New }, "q2");
            check("Pros: com o CS2 aberto ficam na fila, a cópia não tira o pro", q1.Outcome == CfgOutcome.Queued && q2.Outcome == CfgOutcome.Queued && store.State.Pending.Count == 2
                && store.State.Pending[0].Pro == p.Nick, store.State.Pending.Count.ToString());
            check("Pros: desligar a sincronização não tira o pro da fila", store.DropQueued(_ => true) == 1 && store.State.Pending.Single().Pro == p.Nick, "");
            store.Push(new CfgJob { SourceId = Main, Target = Outra, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.New }, "q3");
            Put(ud, Outra, Convars(("cl_crosshair_length", "1"), ("cl_crosshairstyle", "4")));   // a 1.ª config que o CS2 escreveu
            running = false;
            var fl = store.FlushPending("f1");
            var o = Get(ud, Outra);
            check("Pros: ao fechar o CS2 entram o pro e a cópia", fl.Count == 2 && fl.All(x => x.Outcome == CfgOutcome.Copied) && HasLook(o, p) && o["sensitivity"] == "2.5",
                string.Join(" | ", fl.Select(x => x.Outcome + " " + x.Detail)));

            // Mira própria: com crosshair no ficheiro tem; só sensibilidade não tem; escrita pelo CS2 aberto agora não conta
            Put(ud, Alt, Convars(("sensitivity", "1")));
            check("Pros: ficheiro sem mira não conta como mira própria", !store.HasOwnCrosshair(Alt), "");
            Put(ud, Alt, Convars(("cl_crosshair_length", "3")));
            running = true;
            store.Cs2StartedAt = () => DateTime.Now.AddMinutes(-5);
            check("Pros: a config que o CS2 aberto acabou de escrever não é mira própria", !store.HasOwnCrosshair(Alt), "");
            running = false;
            check("Pros: com o CS2 fechado é mira própria", store.HasOwnCrosshair(Alt), "");

            // Só de leitura: fica
            var path = Path.Combine(ud, Cs2Config.Id32(Alt), "730", Rel);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            var ro = store.ApplyPro(p, new[] { Alt }, "r1").Single();
            File.SetAttributes(path, FileAttributes.Normal);
            check("Pros: ficheiro só de leitura fica como está", ro.Outcome == CfgOutcome.Skipped && ro.Detail.Contains("read-only"), ro.Detail);
            var ghost = store.ApplyPro(new ProPlayer("ninguém", p.Code, null, "2026-12-01"), new[] { Alt }, "r2").Single();
            check("Pros: um pro que não está na lista não mexe", ghost.Outcome == CfgOutcome.Failed && !store.Backups().Any(b => b.SyncId == "r2"), ghost.Detail);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>
    /// Depois de o CS2 gravar o ficheiro (true/false, 2.000000): a marca continua a contar e o login não tira o pro; o Undo de um
    /// restauro devolve a marca; as contas novas (pro e cópia) num só sync id saem todas num Undo.
    /// </summary>
    static void DepoisDoCs2(Action<string, bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-pro-cs2-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        try
        {
            Put(ud, Main, Convars(("sensitivity", "2.5"), ("cl_crosshair_length", "9"), ("cl_crosshairstyle", "4"), ("viewmodel_fov", "54")));
            var own = new Dictionary<string, string>();
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store"))
            {
                Cs2Running = () => false, ProOf = id => own.TryGetValue(id, out var nick) ? nick : null, Cs2StartedAt = () => null,
            };
            string Texto(string id) => store.Read(id).Get(CfgPart.Convars);
            var bad = new List<string>();
            foreach (var p in ProLook.All)
            {
                var gravado = ComoOCs2(ProLook.Apply(null, p));
                if (!ProLook.HasCrosshairOf(gravado, p) || ProLook.Match(gravado, p.Nick) != p) bad.Add(p.Nick);
            }
            check("Pros: com o ficheiro como o CS2 o grava (true/false, 2.000000), cada pro reconhece-se", bad.Count == 0, string.Join(", ", bad));

            // os irmãos: "Já tem" no Aplicar a contas (pro e mira), o pro escolhido entre miras iguais e o Comparar leem "false" como "0"
            var irmaos = new List<string>();
            foreach (var p in ProLook.All)
            {
                var gravado = ComoOCs2(ProLook.Apply(null, p));
                var set = new CfgSet { Files = { [CfgPart.Convars] = gravado } };
                if (MainWindow.XhProFitOf(set, p) != MainWindow.XhFit.Has) irmaos.Add(p.Nick + ": pro");
                if (CrosshairCode.TryDecode(p.Code, out var x) && MainWindow.XhFitOf(set, x) != MainWindow.XhFit.Has) irmaos.Add(p.Nick + ": mira");
                if (ProLook.Match(gravado) != ProLook.Match(ProLook.Apply(null, p))) irmaos.Add(p.Nick + ": match");
                if (!Cs2Config.SameSettings(CfgPart.Convars, gravado, ProLook.Apply(null, p))) irmaos.Add(p.Nick + ": comparar");
            }
            check("Pros: depois de o CS2 gravar, o Aplicar a contas, o Comparar e o pro escolhido veem o mesmo", irmaos.Count == 0, string.Join(", ", irmaos));

            // a conta nova recebe o donk, joga (o CS2 grava), e o login seguinte não tira o pro
            var donk = ProLook.Find("donk");
            store.ApplyPro(donk, new[] { Novo }, "n1");
            own[Novo] = donk.Nick;
            Put(ud, Novo, ComoOCs2(Texto(Novo)));
            check("Pros: depois de o CS2 gravar, a marca continua a contar", store.HasProLook(Novo, Texto(Novo)), "");
            store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Login }, "n2");
            check("Pros: depois de o CS2 gravar, o login seguinte não tira o pro", ProLook.HasCrosshairOf(Texto(Novo), donk) && Get(ud, Novo)["sensitivity"] == "2.5"
                && Get(ud, Novo)["viewmodel_fov"] != "54", string.Join(",", Get(ud, Novo).Where(k => ProLook.IsViewmodelKey(k.Key))));

            // restauro do backup de antes do donk: a marca fica mas não conta; Undo desse restauro: o donk volta e conta outra vez
            var b = store.Backups().First(x => x.SteamId == Novo && x.SyncId == "n1");
            store.Restore(b, "r1");
            MainWindow.ProMarksAfter(own, new[] { (Novo, Texto(Novo)) });
            check("Pros: depois do restauro de antes do pro, a marca não conta", Texto(Novo) == null && !store.HasProLook(Novo, Texto(Novo)) && own[Novo] == "donk", "");
            store.UndoLast("u1");
            MainWindow.ProMarksAfter(own, new[] { (Novo, Texto(Novo)) });
            check("Pros: o Undo do restauro devolve o donk, e a marca volta a contar", store.HasProLook(Novo, Texto(Novo)) && own[Novo] == "donk", "");
            store.Push(new CfgJob { SourceId = Main, Target = Novo, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.Login }, "n3");
            check("Pros: e o login seguinte não o tira", ProLook.HasCrosshairOf(Texto(Novo), donk), "");
            var marcas = new Dictionary<string, string> { [Novo] = "donk" };
            check("Pros: o Undo de um pro seguinte troca a marca para o do ficheiro", MainWindow.ProMarksAfter(marcas, new[] { (Novo, ProLook.Apply(null, ProLook.Find("ropz"))) })
                && marcas[Novo] == "ropz", "");

            // 20 contas novas: o pro e a cópia da principal no mesmo sync id; um Undo deixa-as todas como estavam
            var ids = Enumerable.Range(0, 20).Select(i => (76561198000003000L + i).ToString()).ToList();
            foreach (var id in ids)
            {
                store.ApplyPro(ProLook.Pick(id), new[] { id }, "lote");
                own[id] = ProLook.Pick(id).Nick;
                store.Push(new CfgJob { SourceId = Main, Target = id, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.New }, "lote");
            }
            var antes = ids.Count(id => ProLook.HasCrosshairOf(Texto(id), ProLook.Pick(id)) && Get(ud, id)["sensitivity"] == "2.5");
            check("Pros: 20 contas novas com pro e a cópia da principal", antes == 20, antes.ToString());
            check("Pros: um só Undo tira os pros e as cópias das 20", store.UndoLast("u2") == 20 && ids.All(id => Texto(id) == null), "");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>Ciclos seguidos de pro, Another one, Undo e Restore, numa conta com mira própria e noutra sem ficheiro; 60 contas.</summary>
    static void Ciclos(Action<string, bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-pro-ciclos-" + Guid.NewGuid().ToString("N")[..8]);
        var ud = Path.Combine(root, "userdata");
        try
        {
            var propria = Convars(("sensitivity", "1.4"), ("cl_crosshair_length", "6"), ("cl_crosshairstyle", "4"), ("viewmodel_fov", "60"));
            Put(ud, Main, propria);
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => false, Cs2StartedAt = () => null };
            string Texto(string id) => store.Read(id).Get(CfgPart.Convars);
            foreach (var (id, antes, nome) in new[] { (Main, propria, "com mira própria"), (Novo, (string)null, "sem ficheiro") })
            {
                var falhas = new List<string>();
                for (var i = 0; i < 4; i++)
                {
                    var p = ProLook.All[i * 5 % ProLook.All.Count];
                    store.ApplyPro(p, new[] { id }, $"{nome}{i}a");
                    if (ProLook.Match(Texto(id)) != p) falhas.Add($"{i}: pro");
                    var q = ProLook.Another(id, p.Nick, i.ToString());
                    store.ApplyPro(q, new[] { id }, $"{nome}{i}b");
                    if (q == p || ProLook.Match(Texto(id)) != q) falhas.Add($"{i}: another");
                    if (store.UndoLast($"{nome}{i}u") != 1 || ProLook.Match(Texto(id)) != p) falhas.Add($"{i}: undo");
                    var b = store.Backups().First(x => x.SteamId == id && x.SyncId == $"{nome}{i}a");
                    if (!store.Restore(b, $"{nome}{i}r")) falhas.Add($"{i}: restore");
                    var agora = Texto(id);
                    if (antes == null ? agora != null : !Cs2Config.SameText(agora, antes)) falhas.Add($"{i}: o de antes");
                    if (ProLook.Match(agora) != null) falhas.Add($"{i}: ficou pro");
                }
                check($"Pros: 4 ciclos de pro, Another one, Undo e Restore numa conta {nome} voltam sempre ao de antes", falhas.Count == 0, string.Join(", ", falhas));
            }
            check("Pros: a sensibilidade da conta com mira própria nunca se perdeu nos ciclos", Get(ud, Main)["sensitivity"] == "1.4", "");

            // 60 contas novas, "um que nenhuma conta tem": a lista reparte-se (cada pro no máximo 3 vezes) e cada ficheiro diz o seu pro
            var dado = new Dictionary<string, string>();
            var ids = Enumerable.Range(0, 60).Select(i => (76561198000002000L + i).ToString()).ToList();
            foreach (var id in ids)
            {
                var p = ProLook.Choose(ProLook.PickDifferent, id, dado.Values);
                if (store.ApplyPro(p, new[] { id }, "g" + id).Single().Outcome == CfgOutcome.Copied) dado[id] = p.Nick;
            }
            var vezes = dado.Values.GroupBy(n => n).Select(g => g.Count()).ToList();
            check("Pros: 60 contas recebem todas, cada pro no máximo 3 vezes", dado.Count == 60 && vezes.Max() <= 3 && vezes.Count == ProLook.All.Count, $"{dado.Count} contas, máx {vezes.Max()}");
            check("Pros: com 60 contas, cada ficheiro diz o pro que recebeu", ids.All(id => ProLook.Match(Texto(id))?.Nick == dado[id]), "");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>Os separadores: a pesquisa e o filtro dos pros, a data, o nome na Configs, e 100 miras guardadas só fazem as linhas à vista.</summary>
    static void Pagina(Action<string, bool, string> check)
    {
        var rows = ProLook.All.Select(p => new XhRow { Name = p.Nick, Pro = p, Favourite = p.Nick is "donk" or "ropz" }).ToList();
        check("Pros: a pesquisa dos pros procura pelo nome", MainWindow.XhProShown(rows, "ROP", false).Select(r => r.Name).SequenceEqual(new[] { "ropz" })
            && MainWindow.XhProShown(rows, "ro", false).Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "frozen", "ropz", "sh1ro" })
            && MainWindow.XhProShown(rows, "", false).Count == rows.Count, "");
        check("Pros: Starred mostra só os com estrela, e junta com a pesquisa", MainWindow.XhProShown(rows, null, true).Select(r => r.Name).OrderBy(n => n).SequenceEqual(new[] { "donk", "ropz" })
            && MainWindow.XhProShown(rows, "don", true).Single().Name == "donk", "");
        check("Pros: a data de cada pro vem da lista", MainWindow.XhSeenText(ProLook.Find("ropz")) == "Seen in a match: 11 Dec 2026"
            && ProLook.All.All(p => MainWindow.XhSeenText(p).StartsWith("Seen in a match: ")), MainWindow.XhSeenText(ProLook.Find("ropz")));
        check("Pros: na Configs diz Pro crosshair e o nome", MainWindow.ProTag("donk") == "Pro crosshair · donk", MainWindow.ProTag("donk"));

        // As estrelas sobrevivem a um reinício (o settings.json gravado e lido) e a uma sincronização (não são da config do CS2)
        var s = new Settings { XhProFavourites = new() { "donk", "ropz" } };
        var lido = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s));
        var depois = ProLook.All.Select(p => new XhRow { Name = p.Nick, Pro = p, Favourite = lido.XhProFavourites.Contains(p.Nick) }).ToList();
        check("Pros: as estrelas sobrevivem a um reinício", MainWindow.XhProShown(depois, "", true).Select(r => r.Name).OrderBy(n => n).SequenceEqual(new[] { "donk", "ropz" }), "");

        // 100 miras guardadas com pesquisa; 23 pros com pesquisa e Starred
        var cem = Enumerable.Range(1, 100).Select(i => new XhRow { Name = $"practice {i}", Summary = i % 2 == 0 ? "length 3 · gap 1 · green" : "length 5 · gap 2 · cyan", Code = "CS" + i }).ToList();
        check("Pros: com 100 miras a pesquisa encontra pelo nome e pela linha", cem.Count(r => MainWindow.XhMatches(r, "practice 1")) == 12 && cem.Count(r => MainWindow.XhMatches(r, "cyan")) == 50
            && cem.Count(r => MainWindow.XhMatches(r, "")) == 100, cem.Count(r => MainWindow.XhMatches(r, "practice 1")).ToString());
        check("Pros: pesquisa sem resultados nos pros e no Starred dá lista vazia, sem erro", MainWindow.XhProShown(rows, "zzz", false).Count == 0 && MainWindow.XhProShown(rows, "zzz", true).Count == 0, "");

        // 100 miras guardadas: a lista faz só as linhas à vista e só essas se desenham
        int made = -1, drawn = 0;
        var t = new Thread(() =>
        {
            var list = new System.Windows.Controls.ItemsControl();
            var scroll = new System.Windows.Controls.ScrollViewer { Content = new System.Windows.Controls.StackPanel { Children = { list } } };
            var w = new RowWindow<XhRow>(scroll, list, MainWindow.XhRowHeight) { Came = came => { foreach (var r in came) _ = r.Image; } };
            w.Show(Enumerable.Range(0, 100).Select(i => new XhRow { Name = "practice " + i, MakeImage = _ => { drawn++; return null!; } }));
            made = list.Items.Count;
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        var screen = (int)Math.Ceiling(System.Windows.SystemParameters.VirtualScreenHeight / MainWindow.XhRowHeight) + 2 * MainWindow.IdleRowBlock;
        check("Pros: com 100 miras guardadas a lista só faz e desenha as linhas à vista", made > 0 && made < 100 && made <= screen && drawn == made, $"{made} feitas, {drawn} desenhadas");
    }

    /// <summary>As frases novas usam, em cada língua, o nome que essa língua dá ao botão e às páginas; o interruptor remoto para as três escritas.</summary>
    static void Textos(Action<string, bool, string> check)
    {
        var langs = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Lang"), "*.json").Where(f => !f.EndsWith("countries.json")).ToList();
        string[] frases =
        {
            "Another pro's crosshair and viewmodel on this account. Undo last sync takes it back.",
            "{0} has {1}'s crosshair and viewmodel now. Configs > Undo last sync takes it back.",
            "A pro player's crosshair and viewmodel. Pick another for an account on the Crosshairs page",
        };
        var mal = new List<string>();
        foreach (var f in langs)
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f));
            foreach (var k in frases)
            {
                if (!d.TryGetValue(k, out var t)) { mal.Add($"{Path.GetFileName(f)}: falta"); continue; }
                foreach (var nome in new[] { "Undo last sync", "Configs", "Crosshairs" })
                    if (k.Contains(nome) && d.TryGetValue(nome, out var tn) && tn != nome && !t.Contains(tn)) mal.Add($"{Path.GetFileName(f)}: {nome}");
            }
        }
        check("Pros: as frases novas usam o nome traduzido do botão e das páginas", langs.Count == 6 && mal.Count == 0, string.Join(", ", mal));
        var br = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(langs.First(f => f.EndsWith("pt-BR.json"))));
        check("Pros: pt-BR diz \"em uma partida\" (não \"numa\")", br["Seen in a match: {0}"].StartsWith("Visto em uma partida")
            && !br.Where(kv => kv.Key.Contains("recent match") || kv.Key.StartsWith("Seen in a match")).Any(kv => kv.Value.Contains("numa partida")), "");

        // O interruptor remoto Crosshairs: Apply to accounts, as contas novas e Another one perguntam antes de escrever (XhOff)
        var cfg = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Configs.cs"));
        var xh = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Crosshairs.cs"));
        string Corpo(string src, string assinatura) { var i = src.IndexOf(assinatura); return i < 0 ? "" : src.Substring(i, Math.Min(900, src.Length - i)); }
        check("Pros: as três escritas param com o Crosshairs desligado pelo projeto", Corpo(cfg, "List<string> GiveProLooks(").Contains("if (XhOff(quiet: true)) return given;")
            && Corpo(cfg, "void CfgRowAnotherPro_Click(").Contains("XhOff()) return;") && Corpo(xh, "void XhApply_Click(").Contains("XhOff()) return;")
            && xh.Contains("if (ProjectSwitches.Off(sw) is not { } off) return false;"), "");
    }

    static void Definicoes(Action<string, bool, string> check)
    {
        // Sync status: numa conta com pro, só conta o que a sincronização muda (não a mira nem o viewmodel dela)
        var principal = new CfgSet { Files = { [CfgPart.Convars] = Convars(("sensitivity", "2"), ("cl_crosshair_length", "9"), ("viewmodel_fov", "54")) } };
        var comPro = new CfgSet { Files = { [CfgPart.Convars] = ProLook.Apply(Convars(("sensitivity", "2")), ProLook.All[0]) } };
        var dif = Cs2Config.Diff(principal, comPro);
        check("Pros: a conta com pro igual no resto não aparece como diferente", MainWindow.CfgSyncDiffs(dif, true) == 0 && MainWindow.CfgSyncDiffs(dif, false) > 0, dif.Count.ToString());
        var outra = new CfgSet { Files = { [CfgPart.Convars] = ProLook.Apply(Convars(("sensitivity", "3")), ProLook.All[0]) } };
        check("Pros: o que a sincronização muda continua a contar", MainWindow.CfgSyncDiffs(Cs2Config.Diff(principal, outra), true) == 1, "");
        var nova = new Settings();
        check("Pros: numa instalação nova o interruptor vem desligado", !nova.ConfigProOnNew && nova.ConfigProPick == ProLook.PickRandom && nova.ConfigOwnLook.Count == 0, "");
        // o settings.json que a 1.2.3 grava não tem as chaves novas
        var velho = JsonSerializer.Deserialize<Settings>("{\"ConfigMode\":\"main\",\"ConfigOnNewAccount\":true,\"ConfigOnLogin\":true,\"XhApplyTo\":[\"76561198000000021\"]}");
        check("Pros: settings da 1.2.3 abre com o interruptor desligado", !velho.ConfigProOnNew && velho.ConfigProPick == ProLook.PickRandom && velho.ConfigOwnLook.Count == 0
            && velho.XhProFavourites.Count == 0, "");
        var s = new Settings { ConfigProOnNew = true, ConfigProPick = ProLook.PickAlways + "ropz" };
        s.ConfigOwnLook[Alt] = "ropz";
        var back = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s));
        check("Pros: as definições guardam-se", back.ConfigProOnNew && back.ConfigProPick == "pro:ropz" && back.ConfigOwnLook[Alt] == "ropz", "");
        check("Pros: a escolha tem os três modos e cada pro", MainWindow.CfgProPicks() is var picks && picks.Count == 3 + ProLook.All.Count
            && picks[0].Tag == ProLook.PickRandom && picks.Skip(3).All(t => t.Tag.StartsWith(ProLook.PickAlways)), "");
        check("Pros: o pro fica na fila como uma mira e não conta como sincronização", CfgTrigger.Asked(CfgTrigger.Pro) && !CfgTrigger.IsSync(CfgTrigger.Pro)
            && CfgTrigger.IsSync(CfgTrigger.Manual) && !CfgTrigger.IsSync(CfgTrigger.Copy), "");
    }
}
